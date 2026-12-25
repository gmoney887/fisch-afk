# Fisch AFK Pro v1.0.36

This release adds support for five rods and a Nate's Blade skin, times casts to the top of the power meter, and reads the reel in windows of more shapes. Shake clicks and crate opening are also much faster.

## Included improvements

- Window sizes: the reel is now read at its real size in 16:9 windows such as 1920x1080 and 2560x1440, where most rods failed before.
- Perfect casts: the app measures how fast each cast's meter climbs, releases so it stops at the top, and corrects itself from where the last one stopped. If it can't see the meter two casts in a row, it says once that it is using a timer instead.
- Shake: buttons are clicked much sooner after they appear. A button partly covered by a popup is clicked on its uncovered side.
- Oppressor: the guitar-neck reel is recognized automatically, and the spiked ball is parried with a right click. Right click must be the special action button in Fisch's settings.
- Halibut Harpoon, rod: recognized automatically. While the blue **!** is up, the bar is held over both the mark and the fish.
- Halibut Harpoon, gun: Harpoon Assist also clicks its blue **PULL!** circles.
- Fabulous Rod and Lemonade Serenade: both reels are recognized automatically. This was checked on recordings only, not in live play.
- Noiseform: recognized automatically. The app reads the shape that flashes on screen and holds the bar on the matching zone. This was checked on one recording only, not in live play.
- Nate's Blade: the Never After skin, with its dark plum bar, is now read. This was checked on one recording only, not in live play.
- Fewer stalls between casts: bright snow behind the hotbar no longer makes the app think the rod is in hand, and another player or pet walking by no longer causes a one-minute wait while a Shake button is showing.
- Doomsekkar: the bar is measured instead of assumed, so it is followed correctly with a high Control stat, behind pumpkin bombs and while dimmed.
- Open crates: a stack takes about 4 to 5 seconds instead of about 20. Lost clicks are repeated, and a crate that won't open is skipped and reported. A summary at the end lists the crates opened and the items obtained.
- Catch counting: catches over bright or busy scenery are no longer counted as Unknown because the text couldn't be read.

## Known limits

- Hammyshork, and the red bar of Ruinous Oath, can still be misread in windows less than about 1680 pixels wide. Monitors wider than 21:9 have not been tested.
- Doomsekkar, in windows smaller than 3440 pixels wide: a short piece of the bar beside a bomb can be cut off, and a dimmed bar can be missed.
- Casts use the timer when the camera is zoomed out so far that the meter is about 2 pixels wide, and when the game shows no meter.
- Oppressor: parrying a ball that comes back has not been seen in live play.
- Noiseform: only the square shape has been recorded, so the triangle and circle are assumed to look alike. The shape may not be readable over snow.
- Crate summary: items that can't be read are reported as missing or uncertain, not guessed.

## Requirements and installation

- Windows 10 version 2004 or later, or Windows 11, x64.
- Extract the ZIP and run **FischMacroCS.exe**. The .NET runtime is included.
- Appraisal and the crate summary require Windows English OCR language support and English Roblox text.

## Validation

Shake, crate opening, Oppressor reeling and parries, the Halibut Harpoon and cast timing were each tried live on one PC at 3440x1369. Support for other window sizes was checked on recorded frames redrawn at those sizes. Recorded-frame tests validate detection and workflow regressions; they do not guarantee a successful catch for every rod or encounter.
