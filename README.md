# MikuSB

<strong>MikuSB</strong> is a server emulator of a certain dungeon anime game.   
`SdkServer`, `GameServer`, and an optional local HTTP/HTTPS proxy are started from a single `net10.0` application.  

[Discord](https://discord.gg/6MvWY774hX)

[English](README.md) | [日本語](README_jp.md)

## Scam Warning

MikuSB is completely free and open source.
If anyone sold you this server or charged money to provide it, that was a scam.
Request a refund immediately and report the seller to us on Discord with any relevant proof or purchase details.

## Overview

- `SdkServer`
  - Serves HTTP APIs and dispatch responses
  - Returns server lists, version queries, and fallback responses
  - Reports version `3.6.0` for that channel
- `GameServer`
  - Accepts TCP-based game connections
  - Handles `ReqCallGS` and the game packets behind the supported systems
- `Proxy`
  - Listens on `127.0.0.1:18888` when enabled
  - Redirects some Snowbreak-related domains to the local `SdkServer`
- `Common` / `Proto` / `TcpSharp`
  - Shared data, protobuf definitions, and networking infrastructure

## Project Layout

- [MikuSB](MikuSB): entry point
- [SdkServer](SdkServer): HTTP server and dispatch
- [GameServer](GameServer): main game server
- [Proxy](Proxy): local proxy
- [Common](Common): config, database, and shared utilities
- [Proto](Proto): protobuf definitions

## Requirements

- [.NET SDK 10.0](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)

## Running

1. Restore dependencies and build.
```powershell
dotnet build
```
2. Set `GamePath` in `Config.json` to the path of your game executable.
3. Start the server and run the `game` command.
4. Create an account in the server console.  
5. Enjoy.

### Local overrides

`Config/Config.json` is tracked by git, so keep machine-specific values (`GamePath`, `Arguments`, your LAN address) in `Config/Config.Local.json` instead. It is merged over `Config.json` at startup, and while it exists the server does not write back to `Config.json`.

## Building a release package

```powershell
pwsh -File build.ps1
```

Produces `build/MikuSB-win-x64/`, `build/MikuSB-win-x64.zip` and `build/MikuSB-win-x64.zip.sha256`. Debug symbols are dropped by default, because a locally built assembly records the absolute build path; pass `-WithSymbols` if you need them. On a machine without access to nuget.org, restore from a local cache with `-Source <folder>,<folder> -NoReadyToRun`.

## Testing

```powershell
pwsh -File tools/test.ps1
```

Runs the client-patch charset gate, the static era audit (`tests/EraAudit`), and the Lua execution
audit (`tests/EraAudit/lua/run.js`, needs `fengari`). When a server is listening on
`127.0.0.1:21000` it also runs `tests/EraSmoke` against a real login; otherwise that step is skipped
with a printed reason. `-Caps` additionally validates the client's `MIKU_CAP` block against
`tools/caps.json`. Results are written to `build/test-results.json`, and `build.ps1` copies them into
`BUILD-INFO.txt` so a package states what was actually run.

See [`docs/testing-automation.md`](docs/testing-automation.md) for layer boundaries, the GM Lua
channel, payload rules and troubleshooting.

Pinned eras need their banner list rebuilt inside the client, because no patch build ships a row
that is in-window for a past era. The roster format, the era-35 data and the verification commands
are in [`docs/gacha-era-roster.md`](docs/gacha-era-roster.md).

## Running a specific channel

This fork follows a specific channel of the client and carries fixes on top of upstream:

- DLC activity and era progression, including the client-side Lua payloads the server has to push for activities the client time-gates on its own
- Level-run settlement and per-difficulty clear counts for Defend, Repression and Rogue3D
- Wider packet coverage across activity, quest and shop flows

LAN / direct-host co-op was dropped. It is not part of this branch.

That channel needs more than a normal login does:

- **Client build 3.6.x.** The SDK handshake answers on channel `pc_jinshan` with SDK version `5.3.6`; newer builds of that channel need packet definitions this fork does not have.
- **The old official launcher only.** The CN route was tested against the 3.6.0 launcher from the official jinshan channel; newer launchers change the login handshake and will not get through. The setup wizard labels the CN card with that version and links the installer (`RegionOption.LauncherUrl`), so the exact build is one click away instead of something to hunt for. It is a note, not a gate: the server does not check which launcher you use.
- **The channel argument at launch.** The client only asks for a channel's SDK endpoints when `-ChannelID=jinshan` (CN) or `-channelid=seasun` (global) is on its command line, so the server cannot pick one for you: a fresh install ships `Loader.Arguments` with no channel at all, and `MikuSB.Loader` refuses to start the game until one is set. The admin panel's setup wizard writes the right one together with the region. Existing `Config.json` files that already carry a channel keep working, and `Loader.Region` wins when both are present.
- **Seven HTTPS ports.** Besides `HttpServer.Port` (21500) the server binds six more (443, 11443, 13443, 18443, 19443, 31443), because that channel's SDK talks to several fixed endpoints that each sit on their own port. Port 443 has to be free. Ports are probed first: anything already taken is reported in the console and in a dialog, and the remaining ports still come up. Only one instance may run — a second one exits immediately instead of fighting over the ports.
- **TLS.** Certificates are self-signed per host name and cached in `sdk-certs/`. If the profile refuses to import them, Kestrel logs `Failed to start the SDK/HTTP (dispatch) server` and login cannot finish.
- **Local proxy or the patch DLL.** With `Proxy.Enabled` and `Loader.SetAllProxy` (both on by default) the client's SDK traffic goes to `127.0.0.1:18888` and is forwarded to those ports. When the proxy is off, the CN build of the patch DLL (`Loader.CnLaunchMode=dll`, the default) redirects the eight SDK names inside the process, so no `hosts` entry and no administrator rights are needed.
- **`hosts` is the fallback route.** Only `Loader.CnLaunchMode=hosts` (or `/game-cn -hosts`) writes the fenced block that points those names at `127.0.0.1`; it needs an administrator, stays there for as long as the server runs, and is removed on a clean shutdown. Started unelevated, the command prints the block instead of writing it. If the server crashed or was killed and the block is still there, `/hosts-clean` in the console drops it, and `MikuSB --clean-hosts` does the same without starting the server (which would write the block again).
- **Resources.** The first start downloads `dubstream3/MikuSB-Resource` into `Resources/`. It tries the direct GitHub URL once, then each built-in mirror in `GitHubApi.Mirrors` in order; a source that cannot deliver 1 MB within 10 seconds is dropped and the next one is used, and every attempt logs its source, speed and progress. If none of the built-in mirrors meet the availability or speed floor, MikuSB fetches the dynamic node list from [MirrorHub](https://github.com/mihsian77/MirrorHub) (trying direct Pages/Raw and then the built-in mirrors to fetch `active-nodes.json`) and continues across the verified compatible fallback nodes before falling back to slow-source retry. The same release carries both channel builds of the patch DLL (`MikuSB-Patch.dll` and `MikuSB-Patch-cn.dll`); they are fetched next to the resources whichever region is selected, and again before each launch. Override the archive with `MIKUSB_RESOURCE_ARCHIVE`, each DLL with `MIKUSB_PATCH_URL` / `MIKUSB_CN_PATCH_URL`, the built-in mirror list (semicolon separated, each ending in `/`) with `MIKUSB_GITHUB_MIRRORS` (or `MIKUSB_RESOURCE_MIRRORS`), the MirrorHub feed URLs with `MIKUSB_MIRRORHUB_URLS`, or disable the dynamic fallback with `MIKUSB_MIRRORHUB_ENABLED=0`. Offline, put the files there by hand: `item/templates/card.json` and `item/templates/weapon.json` must exist or data loading stops. Fallback mirror nodes are provided by [MirrorHub](https://github.com/mihsian77/MirrorHub) (MIT).
- **.NET 10 with the ASP.NET Core runtime.** The published zip is framework-dependent.

The game server itself listens on `127.0.0.1:21000` (TCP).

## Feature List

* [x] Login and basic account entry
* [x] Inventory
* [x] Combat
* [x] Character
* [x] GM menu
* [x] Weapons
* [x] Support systems
* [x] Apocalypse
* [x] Actus
* [x] Neuronics
* [x] Character skins
* [x] Weapon skins
* [x] Gacha
* [x] Main story chapters
* [x] Dorm / base
* [x] Mini-games
* [x] Underground cleanup
* [x] Neuron simulation
* [x] Tactical assessment
* [x] Episode stories
* [x] Routine operations
* [x] Paradox maze
* [x] Lobby editing
* [x] Planet exploration
* [x] Dream picture book
* [x] DLC activities and era progression
* [ ] Multiplayer (LAN / direct-host co-op) — abandoned
* [x] Shop
* [x] Honor dispute

## Contributors
- [Naruse](https://github.com/DevilProMT)
- [Kei-Luna](https://github.com/Kei-Luna)

## License
This repository is licensed under the [MIT License](LICENSE).

## Notes on use
This software is intended for research and testing purposes in a local environment.  
It is not intended for unauthorized access to, interference with, or commercial use of official services.

## Legal Disclaimer
MikuSB was developed for educational and research purposes.  
- All trademarks, copyrights, and other intellectual property related to the original game and its associated franchise belong to their respective owners.  
- This repository does not include any copyrighted game assets, binaries, or master data.  
- Use this software at your own risk. The authors assume no responsibility for any damages or legal consequences resulting from its use.  

If you are a rights holder and have any concerns regarding this software, please contact `devilpromt` or `kei_luna_re` on Discord.
