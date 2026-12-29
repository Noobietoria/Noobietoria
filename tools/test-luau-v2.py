#!/usr/bin/env python3
"""Test tính năng mới của prelude: CFrame quay, Raycast, Changed, TweenService:Create,
Humanoid (Health/WalkSpeed/Died), TouchEnded, PlayerAdded, Enum, Basis."""
import ctypes, json, re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]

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
lib.nl_close.restype = None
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

parts = [
    {"id": 1, "name": "San", "type": "block", "pos": [0, -1, 0], "size": [20, 2, 20], "color": "#558855", "collide": True},
    {"id": 2, "name": "Cot", "type": "block", "pos": [4, 1, 0], "size": [2, 4, 2], "color": "#ff5555", "collide": True},
    {"id": 3, "name": "SpawnDiem", "type": "spawn", "pos": [0, 1, 3], "size": [4, 1, 4], "color": "#cccccc", "collide": True},
]
dispatch({"ev": "init", "player": "Tester", "parts": parts})

# --- Script 1: CFrame quay + Basis + Changed + GetPropertyChangedSignal + Enum + Kill method tồn tại
run("=s1", """
local part = game.Workspace.Cot
assert(part ~= nil, 'thiếu Cot')

-- CFrame.Angles quay quanh Y 90 độ
local cf = CFrame.Angles(0, math.rad(90), 0) + Vector3.new(1, 2, 3)
part.CFrame = cf
local look = cf.LookVector
assert(math.abs(look.X - (-1)) < 1e-4, 'LookVector sai: ' .. tostring(look))
assert(math.abs(cf.Position.X - 1) < 1e-4 and math.abs(cf.Position.Z - 3) < 1e-4, 'CFrame.Position sai')

-- CFrame.lookAt
local c2 = CFrame.lookAt(Vector3.new(0, 0, 0), Vector3.new(0, 0, -10))
assert(math.abs(c2.LookVector.Z - (-1)) < 1e-4, 'lookAt phải nhìn về -Z')

-- CFrame * Vector3 biến đổi điểm
local p = c2 * Vector3.new(1, 0, 0)
assert(math.abs(p.X - 1) < 1e-4, 'CFrame * Vector3 sai')

-- Changed + GetPropertyChangedSignal
local changedProp = nil
local conn = part.Changed:Connect(function(prop) changedProp = prop end)
local gpSigFired = false
local gpSig = part:GetPropertyChangedSignal('Color')
gpSig:Connect(function() gpSigFired = true end)
part.Color = Color3.fromRGB(255, 0, 0)
assert(changedProp == 'Color', 'Changed không fire: ' .. tostring(changedProp))
assert(gpSigFired, 'GetPropertyChangedSignal không fire')
conn:Disconnect()

-- Enum trả chuỗi có nghĩa
local mat = Enum.Material.Plastic
assert(type(mat) == 'string' and mat:find('Plastic'), 'Enum sai: ' .. tostring(mat))
print('script 1 OK')
""")

# --- Script 2: Raycast (bất đồng bộ qua hostRequest) + TouchEnded + Humanoid + TweenService:Create
run("=s2", """
local hits = 0
task.spawn(function()
    local result = game.Workspace:Raycast(Vector3.new(0, 5, 0), Vector3.new(0, -10, 0))
    assert(result ~= nil, 'Raycast phải trúng San')
    assert(result.Instance.Name == 'San', 'Raycast trúng sai: ' .. result.Instance.Name)
    assert(result.Distance > 0, 'Distance phải > 0')
    hits += 1
end)

local ended = false
local cot = game.Workspace.Cot
cot.TouchEnded:Connect(function() ended = true end)

-- Humanoid
local hum = game.Players.LocalPlayer.Character.Humanoid
assert(hum ~= nil, 'thiếu Humanoid')
assert(hum.Health == 100 and hum.MaxHealth == 100, 'Humanoid mặc định sai')
local diedFired = false
hum.Died:Connect(function() diedFired = true end)
hum.WalkSpeed = 30
hum:TakeDamage(40)
assert(hum.Health == 60, 'TakeDamage sai: ' .. hum.Health)
hum.Health = 0
assert(diedFired, 'Died không fire')

-- TweenService:Create kiểu Roblox
local tw = TweenService:Create(cot, TweenInfo.new(0.1, 'Linear', 'Out'), { Transparency = 1 })
assert(tw ~= nil and tw.Completed ~= nil, 'TweenService:Create sai')
tw:Play()
print('script 2 OK')
""")

# heartbeat để tween chạy xong + raycast trả lời sẽ đến qua host messages
for i in range(8):
    dispatch({"ev": "heartbeat", "dt": 0.05})

# Trả lời Raycast: host phải đã gửi message req kind=raycast
reqs = [m for m in messages if m.get("t") == "req" and m.get("kind") == "raycast"]
assert reqs, "host không nhận được yêu cầu raycast: " + json.dumps(messages[:5])
rid = reqs[0]["reqId"]
origin = reqs[0]["args"]["origin"]
assert origin == [0, 5, 0], origin
dispatch({"ev": "req_reply", "reqId": rid, "ok": True,
          "value": {"id": 1, "pos": [0, 0, 0], "normal": [0, 1, 0], "dist": 6}})

for i in range(8):
    dispatch({"ev": "heartbeat", "dt": 0.05})

# Chạy thêm 3 giây ảo để hồi sinh sau chết (2s) kịp hoạt động
for i in range(60):
    dispatch({"ev": "heartbeat", "dt": 0.05})

# --- PlayerAdded / PlayerRemoving
run("=s3", """
local added, removed = nil, nil
game.Players.PlayerAdded:Connect(function(p) added = p.Name end)
game.Players.PlayerRemoving:Connect(function(p) removed = p.Name end)
print('script 3 OK')
""")
dispatch({"ev": "player_joined", "name": "BanTroi"})
dispatch({"ev": "player_left", "name": "BanTroi"})
dispatch({"ev": "touch_ended", "id": 2})

texts = [m.get("text", "") for m in messages if m.get("t") in ("print", "warn", "error")]
for m in messages:
    print("  ", json.dumps(m, ensure_ascii=False)[:160])

def must(text):
    assert any(text in t for t in texts), f"thiếu thông điệp: {text}\n{texts}"

must("script 1 OK")
must("script 2 OK")
must("script 3 OK")

# Humanoid đồng bộ WalkSpeed sang host
humans = [m for m in messages if m.get("t") == "humanoid"]
assert humans and any(h.get("walkSpeed") == 30 for h in humans), humans

# Teleport hồi sinh sau khi chết
teleports = [m for m in messages if m.get("t") == "teleport"]
assert any(abs(p["pos"][1] - 3) < 0.01 for p in teleports), teleports

# Tween: Transparency của Cot chạy tới 1
sets = [m for m in messages if m.get("t") == "set" and m.get("id") == 2]
trans = [s["props"].get("Transparency") for s in sets if "Transparency" in s.get("props", {})]
assert trans and abs(max(trans) - 1) < 1e-3, trans

# Basis gửi lên host khi set CFrame
basis_sets = [m for m in messages if m.get("t") == "set" and "Basis" in m.get("props", {})]
assert basis_sets, "không có Basis khi set CFrame"
b = basis_sets[0]["props"]["Basis"]
# quay Y 90 độ: right vector hướng về -Z? cột X của quay Y 90°: (cos90, 0, -sin90)? Kiểm tra ma trận quay Y:
# Ry(90) = [[0,0,1],[0,1,0],[-1,0,0]]
assert abs(b[0]) < 1e-4 and abs(b[2] - 1) < 1e-4, b
assert abs(b[6] - (-1)) < 1e-4 and abs(b[8]) < 1e-4, b

# ---------- Phần 3: service mới + mouse ----------
run("=s4", """
assert(type(Debris) == 'table' and type(Debris.AddItem) == 'function', 'Debris thiếu')
assert(type(SoundService) == 'table' and SoundService.GetVolume() == 1, 'SoundService thiếu')
assert(type(ContextActionService) == 'table' and type(ContextActionService.BindAction) == 'function', 'ContextActionService thiếu')
assert(type(StarterGui) == 'table' and StarterGui.CanSetCore() == true, 'StarterGui thiếu')
assert(type(CollectionService) == 'table', 'CollectionService thiếu')
local nut = game.Workspace:FindFirstChild('Cot')
CollectionService.AddTag(nut, 'DoiThu')
assert(CollectionService.HasTag(nut, 'DoiThu') == true, 'AddTag/HasTag hỏng')
assert(#CollectionService.GetTagged('DoiThu') == 1, 'GetTagged hỏng')
assert(#CollectionService.GetTags(nut) == 1, 'GetTags hỏng')
CollectionService.RemoveTag(nut, 'DoiThu')
assert(CollectionService.HasTag(nut, 'DoiThu') == false, 'RemoveTag hỏng')
Debris:AddItem(nut, 0.01)
StarterGui.SetCoreGuiEnabled('Chat', false)
assert(StarterGui.GetCoreGuiEnabled('Chat') == false, 'SetCoreGuiEnabled hỏng')
InputService.OnMouseMove('me', function(x, y) gotMouse = x .. ',' .. y end)
InputService.GetMouseLocation()
TweenService.Create(game.Workspace.Cot, TweenInfo.new(0.1), { Position = Vector3.new(5, 5, 5) }):Play()
task.wait(0.15)
print('script 4 OK')
""")
dispatch({"ev": "heartbeat", "dt": 0.05})
dispatch({"ev": "heartbeat", "dt": 0.05})
dispatch({"ev": "mouse_move", "x": 120, "y": 200})
dispatch({"ev": "heartbeat", "dt": 0.05})
assert any(m.get("t") == "set" and m.get("id") == 2 and m.get("props", {}).get("Position") == [5, 5, 5] for m in messages), "TweenService:Create không chạy"
print("PRELUDE V2 (services/mouse) OK")

lib.nl_close(vm)
print("PRELUDE V2 OK")
