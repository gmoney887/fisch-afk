# Oppressor reel support (2026-12-24)

Source: `session_20261224_174828_324_...` on build 1.0.34-TEST-reel-harpoon-38bd4b5,
3440x1369, 10 reels in 67 s, 6 of them ended Unknown.

## What went wrong

The Oppressor draws the reel as a guitar neck. The ordinary reader took a fixed
fret at the right end (x 2238) for the fish on nearly every frame and held right
("EMERGENCY RIGHT") while the real blade marker sat in the middle of the bar. When
the reading dropped out it declared the reel finished while it was still running.
Frames 336-346 show the reel still running after the app had moved on.

The rod also throws a spiked ball at the neck. Frames 235, 236 and 238 show one
missed parry: the reticle closes and glows (t), the ball lands (t+218 ms), the reel
is red and tilted (t+510 ms).

## Changes

- `OppressorReelDetector`: the bar is an unbroken vertical run of its own steel
  blue; the blade is the pale run that continues above and below the neck, where
  there are no frets. Bar and blade together identify the rod. Afterwards the bar,
  the meter or the red stun keeps other readers off the frets until the reel ends.
- Progress fill: steel blue plus the blue slash and orange fire highlights.
- `OppressorParryDetector` and `OppressorParry`: find the white reticle, keep the
  bar over it as close to the fish as possible, and send one right click when it
  glows. The returned ball's new reticle allows another press. The existing
  hazard dodge setting turns this off.
- A stunned reel no longer counts as finished.
- **Oppressor (Guitar neck)** under Minigame Theme. Auto recognizes the rod.

Parry rules (Fischipedia, 2026-12-24): press the special action, Shift or right
click by default, while the landing spot glows with the bar on it. First parry
+25% progress, returned ball +10%, a miss stuns the bar for 2 s.

## Limits

- Not yet tested in a live game. No recording shows a successful parry, so the
  length of the glow and the right-click press are unproven.
- Only one glowing frame and one stunned frame were retained.
- Rod kinetics stay on the Standard profile. The rod's bar moves 1.3x faster, and
  no retained frames show enough motion to measure it.
- A changed special action key is not detected.

## Test results

Full suite: 1,435 passed, 4 skipped, 1 failed. The failure,
`ChangedViewDuringOrAfterCatchAllowsProductiveFishing(changeAfterCatch: True)`,
hits its 30 s host timeout on the unchanged base 38bd4b5 as well.
