#!/usr/bin/env python3
"""Test tích hợp prelude Noobietoria qua cầu noobluau:
init thế giới -> chạy script -> heartbeat (task.wait) -> Touched -> Instance.new."""
import ctypes, json, re, sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]

# 1. Trích prelude từ LuauPrelude.cs (gộp 3 phần: SourceCore + Services + SourceDispatch)
def raw_block(text, name):
    m = re.search(name + r' = """\n(.*?)"""', text, re.S)
    assert m, "không tìm thấy " + name
    return m.group(1)

cs = (ROOT / "Scripts" / "Game" / "LuauPrelude.cs").read_text(encoding="utf-8")
sv = (ROOT / "Scripts" / "Game" / "LuauServicesPrelude.cs").read_text(encoding="utf-8")
prelude = (
    raw_block(cs, "SourceCore").rstrip()
    + "\n"
    + raw_block(sv, "Source").rstrip()
    + "\n"
    + raw_block(cs, "SourceDispatch").rstrip()
).encode()

# 2. Nạp cầu
lib = ctypes.CDLL(str(ROOT / "native" / "bin" / "libnoobluau.so"))
messages = []

HOSTFN = ctypes.CFUNCTYPE(None, ctypes.c_char_p, ctypes.c_int)

@HOSTFN
def host(message, length):
    messages.append(json.loads(message[:length].decode()))

lib.nl_new.restype = ctypes.c_void_p
lib.nl_new.argtypes = [ctypes.c_char_p, ctypes.c_int, HOSTFN, ctypes.c_int]
lib.nl_error.restype = ctypes.c_char_p
lib.nl_error.argtypes = [ctypes.c_void_p]
lib.nl_ready.restype = ctypes.c_int
lib.nl_ready.argtypes = [ctypes.c_void_p]
lib.nl_run.restype = ctypes.c_int
lib.nl_run.argtypes = [ctypes.c_void_p, ctypes.c_char_p, ctypes.c_char_p, ctypes.c_int, ctypes.c_char_p, ctypes.c_int]
lib.nl_dispatch.restype = ctypes.c_int
lib.nl_dispatch.argtypes = [ctypes.c_void_p, ctypes.c_char_p, ctypes.c_int, ctypes.c_int]
lib.nl_close.argtypes = [ctypes.c_void_p]

def err(vm):
    e = lib.nl_error(vm)
    raise AssertionError("lỗi Luau: " + (e.decode() if e else "?"))

vm = lib.nl_new(prelude, len(prelude), host, 64 * 1024 * 1024)
assert vm and lib.nl_ready(vm), err(vm)

def dispatch(obj, ms=500):
    data = json.dumps(obj).encode()
    if lib.nl_dispatch(vm, data, len(data), ms) == 0: err(vm)

def run(name, source, parent="", ms=1000):
    s = source.encode()
    if lib.nl_run(vm, name.encode(), s, len(s), parent.encode(), ms) == 0: err(vm)

# 3. init thế giới
parts = [
    {"id": 1, "name": "San", "type": "block", "pos": [0, -1, 0], "size": [20, 2, 20], "color": "#558855", "collide": True},
    {"id": 2, "name": "Hồ", "type": "water", "pos": [8, 0, 0], "size": [6, 2, 6], "color": "#4a90d9", "collide": True},
    {"id": 3, "name": "Nut", "type": "block", "pos": [0, 1, -5], "size": [2, 2, 2], "color": "#ff5555", "collide": True},
]
dispatch({"ev": "init", "player": "Tester", "parts": parts})

# 4. Script 1: API toàn cục + Instance.new + đặt thuộc tính
run("=s1", """
print('Chào ' .. game.Players.LocalPlayer.Name)
local nut = game.Workspace:FindFirstChild('Nut')
assert(nut ~= nil, 'không tìm thấy Nut')
assert(nut.Position.X == 0 and nut.Position.Y == 1, 'sai vị trí Nut')
local cap = Instance.new('Part', game.Workspace)
cap.Name = 'Cap'
cap.Position = Vector3.new(1, 5, 2)
cap.Size = Vector3.new(2, 1, 2)
cap.Color = Color3.fromHex('#ffd76a')
cap.Transparency = 0.5
cap.CanCollide = false
assert(cap.ClassName == 'Part')
assert(nut:IsA('BasePart'), 'IsA Part')
local childCount = #game.Workspace:GetChildren()
assert(childCount >= 4, 'thiếu con trong Workspace: ' .. childCount)
print('script 1 OK')
""")

# 5. Script 2: Touched + task.wait loop trong task.spawn
run("=s2", """
local nut = game.Workspace:WaitForChild('Nut')
nut.Touched:Connect(function(hit)
    print('CHẠM bởi ' .. hit.Name)
end)
local runService = game:GetService('RunService')
local ticks = 0
runService.Heartbeat:Connect(function(dt)
    ticks += 1
    if ticks == 3 then
        print('3 nhịp tim, dt=' .. dt)
    end
end)
task.spawn(function()
    task.wait(0.1)
    print('dậy sau 0.1 giây ảo')
end)
print('script 2 OK')
""")

# 6. Chạy heartbeat và Touched
for i in range(5):
    dispatch({"ev": "heartbeat", "dt": 0.05})
dispatch({"ev": "touched", "id": 3})

# 7. Script 3: huỷ khối và lỗi chủ động phải lên host
run("=s3", """
game.Workspace.Nut:Destroy()
print('đã xoá Nut')
""")

lib.nl_close(vm)

texts = [m.get("text", "") for m in messages if m.get("t") in ("print", "warn", "error")]
print("HOST MESSAGES:")
for m in messages:
    print("  ", m)

def must(text):
    assert any(text in t for t in texts), f"thiếu thông điệp: {text}\n{texts}"

must("Chào Tester")
must("script 1 OK")
must("script 2 OK")
must("CHẠM bởi")
must("3 nhịp tim, dt=0.05")
must("dậy sau 0.1 giây ảo")
must("đã xoá Nut")

creates = [m for m in messages if m.get("t") == "create"]
assert creates, "không có message create"
sets = [m for m in messages if m.get("t") == "set"]
setprops = {}
for m in sets:
    if m.get("id") == creates[0]["id"]:
        setprops.update(m.get("props", {}))
assert setprops.get("Name") == "Cap", setprops
assert setprops.get("Position") == [1, 5, 2], setprops
assert setprops.get("Color") == "#ffd76a", setprops
assert setprops.get("Transparency") == 0.5, setprops
assert setprops.get("CanCollide") is False, setprops
destroys = [m for m in messages if m.get("t") == "destroy"]
assert destroys and destroys[0]["id"] == 3, destroys

print("PRELUDE OK")
