# ElNino Companion

A single 23MB Windows exe for PS5 jailbreak on firmware 14.00-14.23. No install, no extra files, no internet needed after first run.

## What it does

- **DNS Server** on port 53: intercepts `manuals.playstation.net` and redirects it to your PC. Bypasses ISP DNS hijacking since the redirect stays on your local network.
- **HTTPS Server** on port 443: serves ElNino's jailbreak page with a self-signed TLS certificate. The PS5 User Guide loads it directly.
- **Landing Page** with two options: "Jailbreak + Payload Manager" (runs the chain then auto-sends Payload Manager) or "Jailbreak Only".
- **Auto Payload Manager**: when you pick "Jailbreak + Payload Manager", the app detects your PS5's IP and automatically sends Payload Manager over TCP once the jailbreak succeeds.
- **Payload Sender**: sends ELF payloads to your PS5 over TCP (port 9021). Press `S` in the app to use it.

## How to use

1. Download `ElNinoCompanion.exe` from [Releases](../../releases)
2. Double-click it and accept the UAC prompt (it auto-elevates to admin)
3. On your PS5: Settings > Network > Set Up Internet Connection > your connection > Advanced Settings
4. Set DNS to Manual, Primary DNS = your PC's IP (shown in the app)
5. On your PS5: Settings > User's Guide/Helpful Info > User Guide
6. Pick "Jailbreak + Payload Manager" on the landing page

Press `S` to send a payload, `Q` to quit.

## Why does it ask for admin?

DNS needs port 53 and HTTPS needs port 443. Both are privileged ports on Windows. The app auto-elevates on launch so you just need to accept the UAC prompt once.

## Building

Requires .NET 9 SDK or later.

```
cd src/ElNinoCompanionCli
dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:PublishTrimmed=true
```

## Credits

- [BreadJS](https://github.com/BreadJS/elnino) and Ascend for ElNino
- ElNino is bundled under GPL-3.0

## License

GPL-3.0 (ElNino is bundled and is itself GPL-3.0)
