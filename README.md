<div align="center">

<picture>
    <source media="(prefers-color-scheme: light)" srcset="img/logofullwhite.svg">
    <img alt="Noobietoria Cover" src="img/logofullwhite.svg" width="600px">
</picture>

# Noobietoria

*A fully open-source, Polytoria/Roblox-style multiplayer game platform built with Godot 4.7 (C#), a native Luau scripting bridge, and a Cloudflare Workers backend API.*

[![Issues](https://img.shields.io/github/issues-raw/noobietoria/noobietoria?color=cd7a7b&label=issues&style=for-the-badge)](https://github.com/noobietoria/noobietoria/issues)
[![Pull Requests](https://img.shields.io/github/issues-pr-raw/noobietoria/noobietoria?color=cd7a7b&label=PRs&style=for-the-badge)](https://github.com/noobietoria/noobietoria/pulls)
[![Contributors](https://img.shields.io/github/contributors/noobietoria/noobietoria?color=cd7a7b&label=contributors&style=for-the-badge)](https://github.com/noobietoria/noobietoria/graphs/contributors)
[![Lines of Code](https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/Noobietoria/Noobietoria/refs/heads/main/.github/assets/loc.json?style=flat&logoColor=white&color=cd7a7b&style=for-the-badge)](https://github.com/noobietoria/noobietoria)
[![Commit Activity](https://img.shields.io/github/commit-activity/m/noobietoria/noobietoria?color=cd7a7b&label=commits&style=for-the-badge)](https://github.com/noobietoria/noobietoria/commits)
[![Last Commit](https://img.shields.io/github/last-commit/noobietoria/noobietoria?color=cd7a7b&label=last%20commit&style=for-the-badge)](https://github.com/noobietoria/noobietoria/commits)
[![License: MPL 2.0](https://img.shields.io/badge/license-MPL%202.0-cd7a7b?style=for-the-badge)](LICENSE)

</div>

---

## Features

- **Game Client (`Godot 4.7 / C# / .NET 8`)** — Authentication, session management, deeplink routing, world browsing, economy/wallet UI, avatar rendering (`Characters/pauly.glb`), and multiplayer play.
- **Built-in Studio (`Scripts/Studio/`)** — World creation and editing tools outputting `.npl` packages.
- **Luau Scripting Runtime (`native/`)** — Sandboxed native C++ bridge (`noobluau`) embedding [Luau](https://github.com/luau-lang/luau) (MIT) with memory and execution-time limits, plus prebuilt binaries for Windows (`noobluau.dll`) and Linux (`libnoobluau.so`).
- **Backend API (`server/`)** — Cloudflare Workers + TypeScript service using Durable Objects (`AccountsDO`, `MatchmakerDO`, `ServerRegistryDO`, `WorldServicesDO`) and R2 (`noobietoria-worlds`).
- **Multi-server matchmaking** — Dedicated servers register expiring leases; the API keeps each room on its assigned server and routes new rooms to servers with available capacity.

## Project Structure

```text
noobietoria/
├── Characters/          # 3D character assets (e.g., pauly.glb)
├── Fonts/               # UI fonts
├── Scenes/              # Godot scenes (Boot.tscn)
├── Scripts/             # C# source code
│   ├── Auth/            # Auth session & manager
│   ├── Core/            # Boot, config, scene router
│   ├── Deeplink/        # Deeplink handling
│   ├── Game/            # Gameplay, character & Luau runtime
│   ├── Network/         # HTTP/API client
│   ├── Server/          # Dedicated/local game server logic
│   ├── Studio/          # World studio tooling
│   └── UI/              # Client screens and widgets
├── native/              # Native C++ Luau bridge (noobluau) & prebuilt binaries
├── server/              # Cloudflare Workers backend (TypeScript)
│   ├── src/             # Workers & Durable Objects source
│   ├── test/            # End-to-end tests
│   └── .dev.vars.example
├── tools/               # Python utility & Luau smoke-test scripts
├── fetch/               # API & instance reference docs
├── project.godot        # Godot 4.7 project configuration
├── Noobietoria.csproj   # .NET 8 / Godot.NET.Sdk project
└── LICENSE              # Mozilla Public License 2.0
```

## Getting Started

### 1. Game Client (Godot 4.7 + .NET)

Prerequisites:
- [Godot 4.7 (.NET / Mono edition)](https://godotengine.org/)
- [.NET 8 SDK](https://dotnet.microsoft.com/) (and .NET 9 SDK if exporting for Android)
- [Git LFS](https://git-lfs.com/) to pull binary assets (`.glb`, `.png`, `.ttf`, `.dll`, `.so`)

Steps:
1. Clone the repository:
   ```bash
   git clone https://github.com/noobietoria/Noobietoria.git
   cd Noobietoria
   git lfs pull
   ```
2. Open `project.godot` in Godot 4.7 (.NET) and run `Scenes/Boot.tscn`.

### 2. Backend API (`server/`)

Prerequisites:
- [Node.js](https://nodejs.org/) and npm

Steps:
```bash
cd server
npm install
cp .dev.vars.example .dev.vars
```
Edit `server/.dev.vars` with your own random secrets (minimum 32 characters each). **Never commit `server/.dev.vars`.**

Common commands:
```bash
npm run dev      # Run locally with Wrangler
npm run check    # Type-check with TypeScript
npm run build    # Bundle with esbuild
npm test         # Run test suite (e2e, hub, services)
npm run deploy   # Deploy to Cloudflare Workers
```

#### Multi-server game fleet

Deploy the Worker with the `ServerRegistryDO` migration, then run one dedicated game-server process per public UDP endpoint. Each process needs a unique server ID; configure the public hostname/IP and UDP port that clients can reach:

```bash
NOOBIETORIA_SERVER_INSTANCE_KEY=<INSTANCE_SECRET> \
NOOBIETORIA_API_URL=https://api.example.com \
NOOBIETORIA_SERVER_ID=us-east-1-01 \
NOOBIETORIA_SERVER_HOST=games-east.example.com \
NOOBIETORIA_SERVER_CAPACITY=200 \
godot --headless --path . -- --server --port=7777
```

Configure `SERVER_INSTANCE_KEYS` in the Worker as a JSON map from each instance ID to a distinct secret (at least 32 characters). Never reuse an instance secret:

```bash
npx wrangler secret put SERVER_INSTANCE_KEYS
```

Set `NOOBIETORIA_SERVER_INSTANCE_KEY` to the matching secret, and use distinct `NOOBIETORIA_SERVER_ID`, `NOOBIETORIA_SERVER_HOST`, and UDP port for every process. `NOOBIETORIA_SERVER_CAPACITY` is the maximum concurrent players on that process (1–200). The server renews its registry lease every 30 seconds; servers that stop renewing are removed after 90 seconds. Rooms stay pinned to one server, and new rooms are assigned to a server with free capacity. `GAME_SERVER_HOST` and `GAME_SERVER_PORT` are retained for the legacy single-server fallback. Allow the configured UDP port through the host firewall.

Set `OPENAI_API_KEY` for moderation of chat and user-generated content. Moderation is fail-closed: submissions are rejected when the key is missing or the moderation API is unavailable. World scripts still execute on clients, so economy, inventory, trading, marketplace, and reward mutations are disabled through client service calls until trusted server-side Luau execution is available.

#### Current platform gaps

The project already has account/avatar, world creation and publishing, Luau scripts, social features, moderation hooks, and a basic economy/catalog. Compared with a mature UGC platform, creator analytics and revenue payouts, world version history/rollback, player-facing server browsing, and automated server provisioning/autoscaling are still absent. The new fleet registry routes to operators' running servers; it does not provision infrastructure.

### 3. Native Luau Bridge (`native/`)

Prebuilt binaries are included in `native/bin/`. To rebuild from source, see [native/README.md](native/README.md).

## Contributing

Contributions, issues, and pull requests are welcome!

## License

This project is licensed under the **Mozilla Public License Version 2.0 (MPL-2.0)** — see the [LICENSE](LICENSE) file for the full text.

Third-party components:
- [Luau](https://github.com/luau-lang/luau) in `native/` is licensed under the MIT License (see [native/LUAU-LICENSE.txt](native/LUAU-LICENSE.txt)).
