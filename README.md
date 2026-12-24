# ElNino Companion

Android app for PS5 jailbreak on firmware 14.00-14.23. No root required.

## What it does

Two features in one app:

**Host tab:** Runs a local HTTP server on your phone that serves the ElNino jailbreak page. Your PS5 browser connects directly to your phone instead of relying on DNS redirects. No ISP interference, no DNS tricks, works offline.

**Send tab:** Sends ELF payloads to your PS5 over TCP (port 9021). Pick a file, enter your PS5's IP, tap send.

## How to use

1. Install the APK from [Releases](../../releases)
2. Connect your PS5 to the same network as your phone (or use your phone's hotspot)
3. Open the app, go to the Host tab, tap **Start Server**
4. On your PS5 browser, navigate to the URL shown in the app (e.g. `http://172.20.10.1:8080`)
5. The jailbreak runs from your phone, no internet needed

To send a payload (e.g. the ElNino Autoloader installer), switch to the Send tab.

## Why this exists

Some ISPs hijack DNS queries, which breaks the standard "set your DNS to X" method for loading ElNino on your PS5. This app bypasses DNS entirely by hosting the page locally on your phone. It also helps people without a PC who need to send their first payload.

## Building

The APK is built automatically by GitHub Actions. To build locally:

```
gradle assembleDebug
```

Requires JDK 17 and the Android SDK.

## Credits

- [BreadJS](https://github.com/BreadJS/elnino) and Ascend for ElNino
- ElNino is bundled under GPL-3.0

## License

GPL-3.0 (ElNino is bundled and is itself GPL-3.0)
