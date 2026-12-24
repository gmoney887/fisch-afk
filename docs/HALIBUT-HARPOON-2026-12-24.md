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

Not verified in live play. The game's exact landing time and whether the whole
disc or only its middle must be inside the bar are read from recordings with
one frame every 0.1-1 s.
