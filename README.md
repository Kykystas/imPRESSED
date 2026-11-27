# imPRESSED
Vibecoded by Kykystas

[Русский](README.ru.md)

Local video compression for Windows 10/11. Compress to a chosen size, trim clips, choose AAC audio bitrate (64–320 kbps) and mix two audio tracks. Includes a folder queue and RU / EN interface.

Special usage - the program estimates the sizes and compresses your video with the best resolution, but limits it to be the desired size.
Best usage - compress videos for 20mb limit or for Sigame Question Packs

## Download

Get the Windows ZIP from Releases, extract everything and run **imPRESSED.exe**. Keep the included files together. Processing is offline.

## Build

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Requires .NET Framework 4.8. The build downloads and verifies FFmpeg. Windows N also needs the Media Feature Pack. See [testing](TESTING.md) and [dependencies](DEPENDENCIES.md).

MIT © 2026 Kykystas. Bundled FFmpeg has its own [license](THIRD-PARTY-NOTICES.md).
