# Fisch AFK Pro v1.0.37

This release adds the Fallen Divinity rod, keeps the Oppressor and the Halibut Harpoon reeling where the app used to give up, and stops Open crates from ending its own run.

## Included improvements

- Fallen Divinity: the angel and devil forms are recognized automatically, also while the slashes of the Empyrean enchant cover the sword.
- Oppressor: the parry spot is found in front of white scenery, and the parry is no longer pressed late when the spot covers one end of the bar. The bar is also read under the red **!** warning and while wrapped in chains, and the app keeps reeling while the reel is still up. When the next fish hooks itself right after a catch, the app takes over that reel in time for its first parry.
- Halibut Harpoon: the app keeps reeling when slash effects cover the harpoon marker. Before, it let go of the bar in the middle of many reels. It also no longer dodges a sun block that isn't there on this rod.
- Open crates no longer stops by itself after a few stacks. The app could mistake its own End key press for the emergency stop.
- Open crates recognizes a selected Thankful Bait Crate, which has a dark blue outline. Before, the run ended when it reached one.
- Open crates closes a crate dialog left open by a stopped run, instead of refusing to start.
- Crate summary: more items and amounts are read over bright daylight scenery, in long reward lists and for fish.

## Known limits

- Fallen Divinity: the devil form was checked on one recorded reel only, not in live play. Feathers are not chased.
- Oppressor: these fixes were checked on recordings only, and only one chained reel has been recorded. It is not known whether the red **!** can be avoided, so the app keeps the bar on the fish.
- Halibut Harpoon: the reeling fix was checked on recordings only.
- Open crates: the Thankful Bait Crate fix has not been tried in live play. Three crates in a row that can't be opened still end the run.
- Crate summary: some bait amounts from very big stacks are counted as 1 and marked uncertain. Rows covered by the game's news panel stay uncertain, so dismiss that panel first. In windows around 1080p, more rows are uncertain.
- If you press End within a tenth of a second of the app's own End press and Windows has dropped the app's keyboard hook, that press may be missed. Press it again.

## Requirements and installation

- Windows 10 version 2004 or later, or Windows 11, x64.
- Extract the ZIP and run **FischMacroCS.exe**. The .NET runtime is included.
- Appraisal and the crate summary require Windows English OCR language support and English Roblox text.

## Validation

The Fallen Divinity's angel form and longer Open crates runs were tried live on one PC at 3440x1369. Other window sizes were checked on recorded frames redrawn at those sizes. Recorded-frame tests validate detection and workflow regressions; they do not guarantee a successful catch for every rod or encounter.
