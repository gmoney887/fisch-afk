# Fisch AFK Pro v1.0.35

This release adds Harpoon Assist, which clicks the **PULL!** circles for you while you aim and fire the harpoon yourself. It also centers the reel bar on the fish and reads the progress meter through fire effects.

## Included improvements

- Harpoon Assist, starting it: click **Harpoon Assist** under **Game View**, then aim and fire. The app minimizes and clicks the **PULL!** and **CURSE!** circles. F6 or End stops it, and so does switching away from Roblox or resizing its window. It never casts or reels, and it does not change your fishing stats.
- Harpoon Assist, timing: the pointer moves onto a circle and presses as soon as its rim lights up, whatever color your harpoon gun uses. It follows circles that drift across the screen, and it sees the icy circles of the Frost Biter.
- Harpoon Assist, priorities: **PULL!** always comes first. **CURSE!** is clicked only when no **PULL!** is waiting, at most five times per circle.
- Harpoon Assist, Monstrous Cusk: purple **PULL!** circles cost progress, so they are never pressed.
- Reeling: the bar learns how your rod hovers and settles on the fish instead of sitting slightly to its left.
- Reel progress meter: a fire effect that turns part of the meter orange no longer makes progress appear to drop or pause.

## Requirements and installation

- Windows 10 version 2004 or later, or Windows 11, x64.
- Extract the ZIP and run **FischMacroCS.exe**. The .NET runtime is included.
- Appraisal requires Windows English OCR language support and English Roblox/Appraiser text.

## Validation

Harpoon Assist was tuned over several live sessions on one PC at 3440x1369, with two or more harpoon guns. The purple color of the Monstrous Cusk's circles is an estimate, because no recording shows one yet, so watch the first few. The reeling changes ran live for several hundred catches without a reel reaching the 35-second stall limit. Recorded-frame tests validate detection and workflow regressions; they do not guarantee a successful catch for every rod or encounter.
