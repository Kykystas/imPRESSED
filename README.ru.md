# imPRESSED

Vibecoded by Kykystas

[English](README.md)

Локальное сжатие видео для Windows 10/11. Сжатие до выбранного размера, обрезка клипов и микширование двух звуковых дорожек. Включает очередь папок и интерфейс на русском/английском языках.

Особое применение — программа оценивает размеры и сжимает видео с наилучшим разрешением, но ограничивает его до желаемого размера.
Оптимальное применение — сжатие видео до лимита в 20 МБ или для пакетов вопросов Sigame.

## Скачать

Скачайте Windows ZIP из Releases, распакуйте целиком и запустите **imPRESSED.exe**. Все файлы оставьте рядом. Обработка работает без интернета.

## Собрать

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Нужен .NET Framework 4.8. При сборке скачивается и проверяется FFmpeg. Для Windows N нужен Media Feature Pack. [Проверки](TESTING.md) · [Зависимости](DEPENDENCIES.md).

MIT © 2026 Kykystas. У FFmpeg отдельная [лицензия](THIRD-PARTY-NOTICES.md).

Vibecoded by Kykystas
