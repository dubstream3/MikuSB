# MikuSB on Linux (Steam / Proton)

[English](README.md) | [日本語](README_jp.md)

Running MikuSB on Linux uses the Windows patch DLLs natively inside Proton via a lightweight `version.dll` proxy—**no `proton-injector`, no `mingw-w64` compilation, no `certutil` root CA import, and no `setcap` required.**

---

## Quick Start (Steam + Proton)

### 1. Extract MikuSB

Unpack `MikuSB-linux-x64.zip` into a directory of your choice (for example `~/Games/MikuSB`) and ensure the binaries are executable:

```bash
chmod +x ./MikuSB ./steam-launch.sh
```

### 2. Install the Patch DLLs into the Game Folder

Copy `version.dll` and `MikuSB-Patch.dll` from `Patch/` into the game's `Win64` directory:

```text
<SNOWBREAK_DIR>/Game/Binaries/Win64/
  ├── Game.exe
  ├── version.dll
  └── MikuSB-Patch.dll
```

*(For the CN channel, copy `MikuSB-Patch-cn.dll` instead of `MikuSB-Patch.dll` and set `MIKUSB_CHANNEL=cn` in Steam Launch Options.)*

### 3. Configure Steam Launch Options

In Steam, right-click **Snowbreak: Containment Zone** -> **Properties** -> **General** -> **Launch Options**, and set:

```bash
"/path/to/MikuSB/steam-launch.sh" %command%
```

*(Replace `/path/to/MikuSB` with your actual MikuSB folder path.)*

What `steam-launch.sh` does automatically:
- Sets `WINEDLLOVERRIDES="version=n,b"` so Proton loads your `version.dll` proxy (which loads `MikuSB-Patch.dll`).
- Clears host `HTTP_PROXY` / `HTTPS_PROXY` / `ALL_PROXY` variables so `MikuSB-Patch.dll`'s in-process redirects are not bypassed.
- Starts `./MikuSB` in the background if it is not already running, waits for ports `21500` and `21000`, launches the game, and gracefully stops `./MikuSB` when the game exits.

> **Note on port 443:** On Linux, non-root processes cannot bind privileged port `443`. `MikuSB-Patch.dll` automatically detects Wine/Proton and redirects `127.0.0.1:443` traffic to `127.0.0.1:13443`, so `sudo setcap 'cap_net_bind_service=+ep' ./MikuSB` is **not** needed.

---

## Alternative: Manual Launch (Without `steam-launch.sh`)

If you prefer keeping `./MikuSB` running in its own terminal (e.g. for console commands or keeping the Web Admin Panel open between restarts):

1. Start the server in a terminal:
   ```bash
   ./MikuSB
   ```
2. Set Steam Launch Options to:
   ```bash
   WINEDLLOVERRIDES="version=n,b" %command%
   ```
3. Launch the game from Steam. `steam-launch.sh` (if used) also detects an already-running `./MikuSB` and will leave it running after the game exits.

### Web Admin Panel

While `./MikuSB` is running, open `http://127.0.0.1:21400` in your browser (the admin token is printed in the console and saved to `Config/admin-token.txt`).

---

## Troubleshooting

- **Patch did not load**: Check `<SNOWBREAK_DIR>/Game/Binaries/Win64/Patch.log`. If the file is missing, verify `version.dll` and `MikuSB-Patch.dll` are in `Game/Binaries/Win64/` and `WINEDLLOVERRIDES="version=n,b"` is active.
- **Server logs**:
  - `Config/Logs/Server.log` — main server log
  - `Config/Logs/steam-launcher.log` — output when started via `steam-launch.sh`
- **Custom ports**: If you changed `HttpServer.Port` or `GameServer.Port` in `Config/Config.json`, pass `MIKUSB_HTTP_PORT=<port>` / `MIKUSB_GAME_PORT=<port>` to `steam-launch.sh`.
- **Granting port 443 (optional)**: Only needed if you run without `MikuSB-Patch.dll`'s `:443 -> :13443` redirect:
  ```bash
  sudo setcap 'cap_net_bind_service=+ep' ./MikuSB
  ```

---

## Development & Building from Source

```bash
# Restore and build
dotnet build

# Run
dotnet run --project ./MikuSB

# Release publish (linux-x64)
dotnet publish ./MikuSB/MikuSB.csproj -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -p:DebugType=none -p:DebugSymbols=false -p:MikuDev=false --property:PublishDir=../publish
```
