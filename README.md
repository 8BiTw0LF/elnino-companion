# ElNino Companion

Windows app for PS5 jailbreak on firmware 14.00-14.23. Run it, set your PS5 DNS, open User Guide, done.

## What it does

Three features in one app:

**DNS Server:** Runs a local DNS server on your PC that redirects `manuals.playstation.net` to your PC. When your PS5 opens the User Guide, it loads ElNino instead. Bypasses ISP DNS hijacking since the redirect happens on your local network.

**HTTP Server:** Serves the full ElNino jailbreak page from your PC. No internet connection needed after setup, works fully offline.

**Payload Sender:** Sends ELF payloads to your PS5 over TCP (port 9021). Pick a file, enter your PS5's IP, hit send.

## How to use

1. Download `ElNinoCompanion-win-x64.zip` from [Releases](../../releases)
2. Extract the zip and run `ElNinoCompanion.exe` (right-click > Run as administrator)
3. Click **Start Server**
4. On your PS5: Settings > Network > Set Up Internet Connection > your connection > Advanced Settings
5. Set DNS to Manual, Primary DNS = your PC's IP (shown in the app)
6. On your PS5: Settings > User's Guide/Helpful Info > User Guide
7. The jailbreak page loads automatically

To send a payload, use the Send Payload section at the bottom.

## Why run as administrator?

The DNS server needs port 53, which Windows reserves for system use. Running as administrator lets the app bind to that port. The HTTP server on port 80 also needs it.

## Why this exists

Some ISPs hijack DNS queries, which breaks the standard "set your DNS to X" method for loading ElNino on your PS5. This app runs the DNS server locally on your own network, so your ISP never sees the query. It also bundles the payload sender for convenience.

## Building

Requires .NET 9 SDK or later.

```
cd src/ElNinoCompanion
dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
```

The output goes to `publish/`.

## Credits

- [BreadJS](https://github.com/BreadJS/elnino) and Ascend for ElNino
- ElNino is bundled under GPL-3.0

## License

GPL-3.0 (ElNino is bundled and is itself GPL-3.0)
