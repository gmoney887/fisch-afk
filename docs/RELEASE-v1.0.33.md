# Fisch AFK Pro v1.0.33

This release adds reel handling for the Olympian Devil and Santa's Wishkeeper, keeps the Northstar bar tracked through its starburst, an opt-in return to the fishing spot when the character drifts, and a green Windows CI.

## Included improvements

- Olympian Devil: detect the telegraphed violet beam column, magenta beam strike, falling sun block and blue "!" lightning mark in the reel band, and keep the control bar in a clear lane while following the fish. Laser escape keeps priority. On by default (`EnableHazardDodge`).
- Northstar: recognize the starburst glow during reeling, and keep reading the bar through the burst. The pale bar is read on the dark track and rebuilt from its other edge when the burst hides one side; while the bar is hidden, its estimate follows the inputs actually sent instead of freezing, and a sudden narrow read is ignored until it persists.
- Catch end: stop an extra cast from firing right after a catch.
- Santa's Wishkeeper: a dedicated reader for the red and blue decorated reel bar, with a matching reel theme.
- Position loss: after the first confirmed catch the app saves the view of the fishing spot and records when the character has moved off it.
- Return to spot (experimental, off by default): when enabled, the app taps W/A/S/D in short verified steps to walk back to the saved spot, undoing any step that does not help, and never moves when it does not recognize the place. Turn it on by setting `"EnableReturnToSpot": true` in `%LOCALAPPDATA%\FischAFKPro\config.json` while the app is closed. There is no UI toggle yet.
- Tests: the Windows CI suite runs serially, real-time latency gates run in a separate uninstrumented pass, and worker hang guards scale under coverage.

## Requirements and installation

- Windows 10 version 2004 or later, or Windows 11, x64.
- Extract the ZIP and run **FischMacroCS.exe**. The .NET runtime is included.
- Appraisal requires Windows English OCR language support and English Roblox/Appraiser text.

## Validation

The Windows CI regression suite passed on the release commit. The Olympian Devil and Wishkeeper changes were tested live before merging. The Northstar burst fix is validated against frames recorded on 2026-12-16 and has not had a live test yet. Return to spot has passed its recorded-frame tests but has not had a live trial with the setting on, which is why it ships disabled. Recorded-frame tests validate detection and workflow regressions; they do not guarantee a successful catch for every rod or encounter.
