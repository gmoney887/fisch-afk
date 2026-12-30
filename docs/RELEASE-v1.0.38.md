# Fisch AFK Pro v1.0.38

This release opens any inventory item by search text, lists the fish that got away, and lets you choose where recordings and clips are stored.

## Included improvements

- **Open items…**, next to **Open crates**, asks for a text such as `present`, `workshop present` or `strongbox`. It searches the inventory for it, opens every stack it finds, and shows a summary at the end. The run ends if the first two stacks don't bring up the game's open dialog.
- **Missed fish** lists each fish that got away with its name, time and streak. The name is read from the game's own chat message, and a picture of that line is kept on your PC. A clip of about 20 seconds before each loss is saved too.
- **Recording options > Change folder** moves new recordings, clips, missed fish, appraisal pictures and logs to a folder you choose, for example on another drive. It applies after a restart. Files that are already saved are not moved.
- Old files are now deleted automatically, oldest first: clips above 2 GB in each clip folder (512 MB when the disk has under 5 GB free), exported reports above 256 MB, and all but the 20 newest appraisal problem folders. Reports from the last day are kept.
- Open crates skips crates that can't be opened, instead of ending the run after three in a row.
- Open crates finds the inventory over bright snow, and selects the right row when the list is still scrolled from an earlier search.
- Summary: reads S$ amounts, holiday baits, Peppermints and other present rewards, dark item names, and bait amounts from very big stacks more reliably.
- Santa's Wishkeeper: the bar is also tracked when it is plain red, and while gold bursts or fire hide the fish marker.

## Known limits

- Open items: use a text that only finds items the game asks to open. Clicking some other items, such as totems, uses them up.
- Open items: a few present rewards can still show as "Unread item" when they slide in over a bright scene.
- Missed fish: names were read correctly on recorded losses, but this has not been confirmed on a loss in live play yet. The storage folder setting has not been tried in live play either.
- Crate summary: S$ amounts and holiday baits were checked on recordings only. Rows covered by the game's news panel stay uncertain, so dismiss that panel first. In windows around 1080p, more rows are uncertain.
- When crates can't be opened, only the first three inventory rows are tried.

## Requirements and installation

- Windows 10 version 2004 or later, or Windows 11, x64.
- Extract the ZIP and run **FischMacroCS.exe**. The .NET runtime is included.
- Appraisal, Open items, Missed fish and the crate summary require Windows English OCR language support and English Roblox text.

## Validation

Open items was tried live on one PC with a 3440-wide screen, where it opened 35 of 35 present stacks in one run. Other window sizes were checked on recorded frames redrawn at those sizes. Recorded-frame tests validate detection and workflow regressions; they do not guarantee a successful catch for every rod or encounter.
