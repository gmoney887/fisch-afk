# Reels in other window shapes

The reel detectors measure everything against the window's height. The game
does not size the reel that way. Three captures from different windows show it
follows the width:

| Window | Rail width | Share of width | Share of height |
|---|---|---|---|
| 1920x1009 (`reel_1009_active`) | 776 px | .404 | .769 |
| 2254x1353 (`reel_live_false_exit`) | 910 px | .404 | .673 |
| 3440x1369 (`regular_914`) | 1390 px | .404 | 1.015 |

The meter width (.218 of the window's width), bar height and rail-to-meter
distance follow the width too. Only the vertical position follows the height.
The detectors were tuned at 3440x1369, so in a 16:9 window the reel is about
30% smaller than they accept.

`ReelLayout` maps a window onto the equivalent 3440x1369-shaped viewport, and
`VisionProcessor.ProcessReel` gives the unchanged detectors that view. Rod
speeds use the same width; at 1920x1080 they were assumed 41% too fast.
Windows as wide as 3440x1369 or wider keep their previous geometry exactly.

The rail sits .007 of the height lower in the 2254x1353 capture than in the
others, and that error alone loses about a third of the readings. While
waiting for a reel, the reader also tries slightly above and below, then uses
the white progress fill to place it exactly.

## Offline results

206 recorded 3440x1369 reel frames, redrawn as the game lays them out in each
window. A frame counts when bar, fish and meter are all read in the right place.

| Window | Before | After |
|---|---|---|
| 2560x1440 | 25% | 95% |
| 1920x1080 | 27% | 89% |
| 1920x1009 | 17% | 89% |
| 1366x768 | 26% | 80% |
| 1280x720 | 28% | 76% |

At 1920x1080 before / after: Duskwire 0 / 29 of 29, Glorp 0 / 20 of 20,
Wishkeeper 0 / 6 of 6, Random Rod 0 / 5 of 6, Ruinous-style bars 17 / 71 of 82,
ordinary white bars 38 / 48 of 52, Hammyshork 0 / 3 of 10. Idle scenery was
mistaken for a reel no more often than before in 1080p and 1440p windows.

These are resized pictures, not live play. Hammyshork relies on exact colours
that resizing blurs, so its result may be pessimistic.

## Not covered

- Windows wider than 3440x1369's shape (32:9): no capture exists.
- Ruinous Oath's dim red bar is unreliable below 1680 px wide.
- Shake and the catch banner follow the window's height and were already read
  at 1009-1383 px heights.
- Camera zoom does not change the reel. It does shrink the cast meter, which
  hangs in the world: the reader loses it at about half the recorded size.

Tests that placed an ultrawide reel in a 2254 px window now use a 3424 px one
(`Desktop.WideWidth`); the game never draws the former.
