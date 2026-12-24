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

## Second live test (build 1316fc6, session_20261224_193724_705)

Seven reels, three Unknown, and no parry was pressed in any of them.

- **Dark bar.** While the blade is outside the bar the game draws the bar as a dark
  see-through panel. Chasing a far landing spot causes exactly that. In frames 396
  and 397 the bar covered the spot and the spot glowed, but the bar was not read,
  so nothing was pressed. The ball stunned the bar and the app left the reel.
- **Six frames a second.** The blade range also matched bright water, so the blade
  was often rejected. Each such frame ran the full catch-banner search, about
  140 ms, close to the length of the glow. The rod art has hue 103-105, the water
  108-109; the ranges are now that narrow, and the banner search waits until the
  bar is gone.
- **Bar too wide.** Frets tinted by the reticle were joined to the bar (frames 391
  and 438), and the corrected width was then distrusted for 400 ms.
- The parry no longer depends on reading the bar in the same frame, the bar shrinking
  to 0.85x after a miss is accepted, and the reel is followed while it is red.

Guides (fischgame.wiki, fischcalculator.com) add: a new ball every 8-15 s, and a
miss costs 0.85x Control and 0.88x progress besides the 2 s stun.

## Third live test (build 19ff743, session_20261224_195447_569)

Six reels, three parry presses, two reels counted Unknown.

- **Right click parries, whatever the Special Action Keybind says.** The setting was on
  Shift. After the third press the ball bounces off with a pale flash and no red (frame
  431). After the second, progress went from about 53% to about 74% before the
  returned ball hit two seconds later. So no key setting is needed. This rests on two
  presses in one session.
- **The bar was let go after each parry.** The hit shakes, tilts and flashes the reel.
  The reader lost it, other readers took the frets for fish and bars at about 6-15 looks a
  second, and the mouse was released, so the returned ball was missed. The neck
  is now found by its pale top line at any small tilt and turned level before reading.
  While nothing can be read after a press, the bar hovers and the app stays in the reel.
- **Too slow to the spot.** Normal centring aims to close a gap in about a second. A
  spot 330 px away closed in 1.45 s with the bar 85 px short, and no press was made
  (frames 346-361). Covering a spot now closes at three times that rate.
- **Reticle over the bar's end.** The hidden end was cut off, so the bar's centre was read
  up to 90 px wrong. The known width is measured from the visible end instead.
- Frames after a parry are now kept in recordings. The first two had been rotated out.
## Fourth live test (build 1d22d8e, session_20261224_201136_439)

11 reels, 11 confirmed catches, none Unknown. Seven parries were pressed, and the
game's own "PARRY!" text shows after both presses whose frames were kept (frames 600 and 675).
Every fish was landed before a parried ball came back.

## Limits
- Only frames 431 and 432 show the reel right after a parry. Other tilts are tested on sheared
  copies of real frames. Parrying the returned ball is unproven live.
- Only one glowing frame and one stunned frame were retained.
- Rod kinetics stay on the Standard profile. The rod's bar moves 1.3x faster, and
  no retained frames show enough motion to measure it.
- If the game ever stops accepting right click, the key setting would have to be supported.

## Test results

Full suite on the first build (1316fc6): 1,435 passed, 4 skipped, 1 failed. The failure,
`ChangedViewDuringOrAfterCatchAllowsProductiveFishing(changeAfterCatch: True)`,
hits its 30 s host timeout on the unchanged base 38bd4b5 as well.
