#!/usr/bin/env python3
"""Tạo thế giới Studio "Khoai Tây Nóng" qua API: POST /v1/worlds.

Dùng: NOOB_API_TOKEN=<access token> py -3 tools/create-hot-potato-world.py
Token lấy từ POST /v1/auth/login (trường accessToken) hoặc /v1/auth/refresh.

Mã Luau lấy trực tiếp từ HotPotatoScript trong Scripts/Game/Worlds.cs, nên chỉ có một nguồn.
Thêm --dry-run để chỉ dựng dữ liệu và in kích thước, không gọi API.
"""
import json
import os
import re
import sys
import urllib.request

API = os.environ.get("NOOB_API_URL", "https://noobietoria-api.noobiegg.workers.dev")
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
NAME = "Khoai Tây Nóng"
DESCRIPTION = "Bản đồ Luau đầu tiên: chạm quả khoai và chuyền nó đi trước khi nổ."


def local_script():
    path = os.path.join(ROOT, "Scripts", "Game", "Worlds.cs")
    with open(path, encoding="utf-8") as f:
        text = f.read()
    m = re.search(r'HotPotatoScript = """\n(.*?)""";', text, re.S)
    if not m:
        raise SystemExit("Không tìm thấy HotPotatoScript trong Worlds.cs")
    # Bỏ 8 dấu cách thụt lề của khối raw string C#.
    return "\n".join(line[8:] if line.startswith("        ") else line for line in m.group(1).split("\n"))


def part(name, x, y, z, w, h, d, color, kind="block", collide=True, transparency=0.0):
    return {
        "guid": f"hp-{name.lower().replace(' ', '-')}",
        "name": name,
        "className": "SpawnLocation" if kind == "spawn" else "Part",
        "type": kind,
        "shape": "Block",
        "parent": "Workspace",
        "pos": [x, y, z],
        "size": [w, h, d],
        "orientation": [0, 0, 0],
        "color": color,
        "transparency": transparency,
        "collide": collide,
        "anchored": True,
        "climbSpeed": 8,
    }


def world_data():
    parts = [
        part("Sàn", 0, -1, 0, 48, 2, 48, "#4a342c"),
        part("Than", 0, -2.1, 0, 56, 0.8, 56, "#cf4a22", collide=False, transparency=0.25),
        part("Tường Tây", -22, 1.5, 0, 4, 5, 48, "#6d4636"),
        part("Tường Đông", 22, 1.5, 0, 4, 5, 48, "#6d4636"),
        part("Tường Bắc", 0, 1.5, -22, 48, 5, 4, "#6d4636"),
        part("Tường Nam", 0, 1.5, 22, 48, 5, 4, "#6d4636"),
        part("Bếp", 0, 0.3, 0, 7, 0.6, 7, "#2b2b30"),
        part("Lửa", 0, 0.9, 0, 4, 0.6, 4, "#ff8a3d"),
        part("Spawn", 0, 0.3, 8, 6, 0.6, 6, "#ffd76a", kind="spawn"),
    ]
    for x in (-11, 11):
        for z in (-11, 11):
            parts.append(part("Cột", x, 3, z, 2, 6, 2, "#8a5a3c"))
            parts.append(part("Đuốc", x, 6.4, z, 1.4, 1.4, 1.4, "#ffb257", transparency=0.1))
    return {
        "sky": "#2b1b26",
        "spawn": [0, 3, 8],
        "parts": parts,
        "scripts": [{
            "guid": "hp-khoaitaynong",
            "name": "KhoaiTayNong",
            "kind": "ClientScript",
            "parent": "StarterPlayerScripts",
            "enabled": True,
            "source": local_script(),
        }],
        "ui": [],
        "audios": [],
        "networkEvents": [],
        "lighting": {
            "timeOfDay": "18:30:00",
            "weather": "Clear",
            "weatherIntensity": 0,
            "ambient": "#ffd0a6",
            "fogEnabled": True,
            "fogColor": "#43202a",
            "fogStart": 60,
            "fogEnd": 220,
        },
    }


def main():
    data = world_data()
    payload = {"name": NAME, "description": DESCRIPTION, "data": data, "published": True}
    # NOOB_WORLD_ID=w-... để lưu đè thế giới đã có thay vì tạo thế giới mới.
    if os.environ.get("NOOB_WORLD_ID"):
        payload["id"] = os.environ["NOOB_WORLD_ID"]
    body = json.dumps(payload).encode()
    size = len(json.dumps(data).encode())
    print(f"Dữ liệu thế giới: {size} byte, {len(data['parts'])} khối, 1 script.")
    if "--emit" in sys.argv:
        out = sys.argv[sys.argv.index("--emit") + 1]
        with open(out, "w", encoding="utf-8") as f:
            json.dump(data, f, ensure_ascii=False)
        print("Đã ghi dữ liệu thế giới vào", out)
    if "--dry-run" in sys.argv:
        return
    token = os.environ.get("NOOB_API_TOKEN", "")
    if not token:
        raise SystemExit("Thiếu NOOB_API_TOKEN (access token của tài khoản).")
    req = urllib.request.Request(
        API + "/v1/worlds",
        data=body,
        method="POST",
        headers={
            "Content-Type": "application/json",
            "Authorization": "Bearer " + token,
            # Cloudflare chặn chữ ký trình duyệt lạ (lỗi 1010): gửi User-Agent bình thường.
            "User-Agent": "NoobietoriaWorldTool/1.0",
            "Accept": "application/json",
        },
    )
    try:
        with urllib.request.urlopen(req, timeout=60) as res:
            reply = json.loads(res.read())
    except urllib.error.HTTPError as e:
        detail = e.read().decode("utf-8", "replace")
        raise SystemExit(f"API từ chối ({e.code}): {detail}")
    world = reply.get("world") or reply.get("value") or reply
    print("Đã tạo thế giới:", json.dumps(world, ensure_ascii=False)[:300])


if __name__ == "__main__":
    main()
