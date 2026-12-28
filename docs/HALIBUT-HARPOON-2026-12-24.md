# Halibut Harpoon support

The Halibut Harpoon works as a rod and, after switching, as a harpoon gun.
Neither was recognized before: the reel reader found no bar on any of the
recorded reels, and Harpoon Assist only knew white lettering on a dark disc.

## Rod

`HalibutReelDetector` reads the gold-framed indigo track, the paler violet
control bar, the black harpoon used as the fish marker and the blue progress
meter (including the part an effect has set on fire). Auto detection picks it
up, and **Halibut Harpoon (Indigo / gold)** can be selected under **Minigame
Theme**.

A blue disc with a black "!" appears above the track for about a second.
Harpoons land there shortly after it fades and show "CRIT!" when the spot is
inside the control bar. `ReelMarkFollower` moves the bar just far enough to
cover the disc while the fish keeps its normal edge margin, and holds that
for 0.7 s after the disc was last seen. The fish has priority: a mark too far
away to share the bar with it is ignored. Dodging a beam or laser comes first.

## Harpoon gun

Its PULL! buttons are flat indigo discs with black lettering and a bright blue
rim once lit. `HarpoonButtonDetector` matches the same lettering inside such a
disc. Every one of these is good to press. The purple PULL! rule for the
Monstrous Cusk is unchanged: only a narrow blue hue with black lettering counts
as a Halibut button, so a purple one is still never pressed.

## Checks

- All 53 reel frames in the two rod recordings are read at 1369, 1080 and
  720 px heights, with positions within 2 px of each other. None of 462 other
  rod images is taken for this rod.
- All six clear gun buttons in the gun recording are found at 1369, 1080, 720
  and 600 px heights, with the two lit ones recognized as lit. A button fading
  in through the glow of the previous press is found only once the glow clears.
- In a closed-loop replay of the engine with four marks 250-330 px from the
  fish, every mark was covered while its harpoons landed and the fish never
  left the bar. Without following, a mark more than half a bar away is missed.

- Merged with the window-shape work (PR #12), the seven test frames also read
  correctly when redrawn for 1920x1080, 1920x1009, 2560x1440, 1366x768 and
  2254x1353 windows. At 1280x1024 the one frame with a red slash over the marker
  is missed.

The game's exact landing time and whether the whole
disc or only its middle must be inside the bar are read from recordings with
one frame every 0.1-1 s.

## Lost bar in live play (2026-12-27)

In two recordings (`session_20261228_045142` and `_050628`, UTC), 19 of 38 casts let go of the bar while the reel was still
running and were counted as Unknown. In 18 of them the app found the same reel again 1.5 to 4 s later, with the bar at the
far left, and caught the fish.

- **Cause:** slashes from the Empyrean (light blue) and Peppermint (red) effects go through the middle of the harpoon marker.
  A steep one covers its shaft for about half a second. The reader needed the marker to report anything, so the bar was lost
  with it, although it was in plain view, and after 450 ms the app started to verify a catch. The frames of two of these
  exits were kept (415 to 417 and 2845 to 2847), and both show this. The pictures of the others were already deleted.
- **Slashes:** a column of black and slash color now counts as the marker.
- **Marker not certain:** once the rod is known, the bar and meter are still reported, for example while a landing harpoon
  stands beside the marker. The app then steers by the last known fish position for up to a second.
- **Wrong dodges:** the app also dodged a "sun block" five times (220 readings) and in some of them drove the bar off a fish that
  stood still. That attack belongs to the Olympian Devil. Orange scenery or flames are the likely trigger, but no picture of
  those moments was kept. Sun blocks are now ignored on this rod, so a real one would not be dodged. The beam, lightning and
  laser dodges are unchanged.

All 54 checked frames that show the whole reel are read with the bar, and all but frame 433 with the marker.
The new test frames also read when redrawn for windows of 2560x1440, 2254x1353, 1920x1080, 1920x1009 and 1366x768. In the
closed-loop replay with the marker hidden for 0.7 s out of every 2 s, the old code left the reel five times and the fish was
outside the bar for 13 of 21 s; now neither happens.
