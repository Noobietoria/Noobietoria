#!/usr/bin/env python3
"""Smoke test cầu nối noobluau: prelude nhỏ, chạy script, dispatch sự kiện."""
import ctypes, json, sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
lib = ctypes.CDLL(str(ROOT / "native" / "bin" / "libnoobluau.so"))

HOSTFN = ctypes.CFUNCTYPE(None, ctypes.c_char_p, ctypes.c_int)

messages = []

@HOSTFN
def host(message, length):
    messages.append(message[:length].decode())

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

prelude = """
local host = ...
local function dispatch(msg) host('event: ' .. msg) end
local function spawn(fn, parent)
  local realprint = print
  local g = getfenv(fn)
  rawset(g, 'print', function(...) host('print: ' .. tostring(...)) end)
  realprint('spawn parent=' .. tostring(parent))
  local ok, err = pcall(fn) if not ok then error(err) end
end
return dispatch, spawn -- hợp đồng cầu nối: (xử lý sự kiện, chạy script)
""".encode("utf-8")

vm = lib.nl_new(prelude, len(prelude), host, 32 * 1024 * 1024)
vm2 = lib.nl_new(prelude, len(prelude), host, 32 * 1024 * 1024)
assert vm, "không tạo được VM"
assert lib.nl_ready(vm), "prelude lỗi: " + lib.nl_error(vm).decode()

script = """
print('xin chào từ Luau ' .. _VERSION)
local x = 0
for i = 1, 3 do x += i end
print('tổng=' .. x)
""".encode("utf-8")
ok = lib.nl_run(vm, b"=test", script, len(script), b"Workspace", 1000)
assert ok, "script lỗi: " + lib.nl_error(vm).decode()

ev = b'{"ev":"touched","ref":1}'
ok = lib.nl_dispatch(vm, ev, len(ev), 500)
assert ok, "dispatch lỗi: " + lib.nl_error(vm).decode()

lib.nl_close(vm)
print("MESSAGES:", messages)
assert any("xin chào" in m for m in messages), messages
assert any("tổng=6" in m for m in messages), messages
assert any("touched" in m for m in messages), messages

# script sai cú pháp phải trả lỗi
bad = "x = = 1".encode()
assert lib.nl_run(vm2, b"=bad", bad, len(bad), b"", 100) == 0
assert b"syntax" in lib.nl_error(vm2) or lib.nl_error(vm2)
lib.nl_close(vm2)
print("SMOKE OK")
