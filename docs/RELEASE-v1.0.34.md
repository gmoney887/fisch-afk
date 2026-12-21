# Fisch AFK Pro v1.0.34

This release makes Appraise reliable on styled and glowing item names, keeps rolling until the wanted mutation appears, reads the reel progress meter on bright scenery, and steadies reeling against fast, darting fish such as the volcano's Skeletal Leviathan.

## Included improvements

- Appraise, reading the held item: the item name is found from the Kg weight line under it, so glowing, purple and outlined names that Windows OCR misses are read, including names partly covered by the `[AFK]` tag. After the first good look, the name's position is remembered and each later look takes well under half a second.
- Appraise, reading the mutation: the modifier line is read in several ways (padded, tinted, cream and outlined text) and assembled word by word, also when the Appraiser's "1. / 2. / 3." dialogue sits on top of it. Near-miss spellings of known modifiers are accepted, but a near-miss of the wanted mutation stops the run so nothing is rolled past by mistake. The undocumented "Alpha" mutation is known.
- Appraise, rolling: the run keeps rolling until the wanted mutation shows. A changing fee never stops it, and other mutations are ignored. The "appraise it again" choice is found under the NPC's text with or without its fee.
- Appraise, diagnostics: a run that stops saves what it saw to `%LOCALAPPDATA%\FischAFKPro\appraisal-debug\` for review.
- Reel progress meter: the meter is read on bright snow or haze backdrops, and ground won back after a low renews the reel's stall deadline, so fights are no longer reset mid-reel.
- Reeling fast fish: a brake or coast decision now wins over the emergency override, which stops the bar overshooting when the fish darts (Skeletal Leviathan, -80% progress). Recovery after a dropped mouse release and tracking for the Random Rod and Ruinous slash were also fixed.

## Requirements and installation

- Windows 10 version 2004 or later, or Windows 11, x64.
- Extract the ZIP and run **FischMacroCS.exe**. The .NET runtime is included.
- Appraisal requires Windows English OCR language support and English Roblox/Appraiser text.

## Validation

The appraisal fixes were tried live on a Frozen Pike rolling for Frozen, and every saved failure capture from those runs now reads correctly; a long live roll to the wanted mutation has not been confirmed yet. The volcano reel fix is validated against recorded Skeletal Leviathan reels (time with the fish outside the bar dropped from 47% to 29% on the lost reel) and needs more live time. Recorded-frame tests validate detection and workflow regressions; they do not guarantee a successful catch for every rod or encounter.
