# Testing

Run on Windows 10/11 with .NET Framework 4.8 after building:

```powershell
.\localization-tests.ps1
.\test.ps1
.\regressions.ps1
.\batch-tests.ps1
```

Fixtures are generated locally with the bundled FFmpeg. No personal media is needed. Outputs and logs go to ignored `checks/`. Core checks cover size budgets, trim, real encoding, cancellation and output protection. Regression checks cover audio mixing and volume, verified exports, lossless cuts and preferences. Batch checks cover discovery, duplicates, output naming, limits and cancellation. Localization checks cover the full catalog and preservation of filenames, paths and audio metadata.

Before a release, check RU → EN → RU and persistence after restart, playback with preview muted, trim and encoded sample, audio controls, and the batch window. Check window resizing, keyboard focus and display scaling. Native Windows file dialogs use the operating system's language. CI checks do not replace GUI checks.

UI tests use `VC_TEST_SILENT=1` to mute preview and position the main window on a secondary display. `VC_SETTINGS_PATH` can point to a separate settings file. Neither option changes encoded audio.
