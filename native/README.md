# Cầu Luau native (noobluau)

`noobluau.cpp` là cầu nối tối giản giữa C# và Luau (https://github.com/luau-lang/luau, MIT,
xem LUAU-LICENSE.txt): sandbox có giới hạn bộ nhớ + thời gian, prelude dựng toàn bộ API
kiểu Roblox bằng Luau (xem `Scripts/Game/LuauPrelude.cs`).

Bản đã build sẵn:
- `bin/libnoobluau.so` — Linux (x86-64)
- `bin/noobluau.dll` — Windows (x86-64)

Godot tự nạp qua `LuauRuntime` từ thư mục `res://native/bin`. Khi build lại Luau (tag 0.751)
hoặc sửa `noobluau.cpp`, dùng `./build.sh` (Linux) hoặc `build.cmd` (Windows, mingw-w64).
