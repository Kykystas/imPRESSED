# Dependencies / Зависимости

- Приложение: C# / WPF / .NET Framework 4.8, предоставляется Windows 10/11. Сборка штатным `csc.exe` Windows Framework. Без NuGet и дополнительных библиотек приложения.
- FFmpeg, ffprobe и ffplay: `9.0.2-essentials_build-www.gyan.dev`, статическая сборка Gyan Doshi, GPL v3. Pinned download: https://www.gyan.dev/ffmpeg/builds/packages/ffmpeg-9.0.2-essentials_build.zip .
- SHA-256 архива: `60f467265b1e312373dbcd92200c2618a74850f98d3d078e94296bb3fa2047ba`. Проверен против опубликованного `.sha256`. Архив и опубликованная сумма сохранены в `tools`.
- Точная ссылка на исходники FFmpeg из README поставщика: https://github.com/FFmpeg/FFmpeg/commit/946fcce07b .
- Лицензия и сведения поставщика включены в `release/FFmpeg-LICENSE.txt`, `release/FFmpeg-README.txt`, конфигурация — `release/FFmpeg-buildconf.txt`. Downloaded files in `tools/` are excluded from Git.

FFmpeg runs as a separate process. The application uses libx264 and AAC from this build. `build.ps1` downloads the pinned archive, verifies its SHA-256 and extracts binaries and notices. Offline builds accept `-FFmpegArchive 'path\to\ffmpeg.zip'`. A mismatched archive is rejected.

Исходники самого приложения разрешены к использованию, изменению и распространению по MIT; см. LICENSE.txt. Лицензия FFmpeg распространяется на включённые исполняемые файлы FFmpeg независимо от лицензии приложения.
