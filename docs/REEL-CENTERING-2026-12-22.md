# Reel centering and the burning progress meter (2026-12-22)

## What the recordings showed

Thirteen full reels recorded on v1.0.34 (Duskwire 207 px bar, ordinary 416 px bar)
kept the fish inside the bar in every reading, but the bar sat about 22 px left of
the fish in all of them. In the still stretches the button was held 50% of the time.
The Standard profile (pull 550, fall 410) expects 43%, and the controller only makes
up that difference once the bar is about 22 px off.

Separately, a fire effect on the fish fades the leading part of the progress fill to
orange. `MeasureReelProgressFill` counted only the white part, so progress appeared to
drop by half and pause for up to 2 seconds.

## Changes

- `ReelActuationPlan` learns a correction to the hover balance from lasting offsets in
  calm tracking, limited to 12 points of duty either way. It carries over between reels and
  resets with the rod profile. Darts, chases and edge recoveries do not teach it, and the
  stopping distances still use the profile values.
- `MeasureReelProgressFill` adds the bright orange run directly after the white fill.

A fixed 50% balance was tried first. It failed the centering tests for simulated rods
whose fall really is weaker than their pull. Raising the profile's fall value
instead made one of the darting Skeletal Leviathan replays worse.

## Replay results (closed loop, `LeviathanSteeringTests`)

| Path | Outside before | Outside after | Mean error before | Mean error after |
| --- | --- | --- | --- | --- |
| Leviathan 21:52 | 28.8% | 28.3% | 119 px | 107 px |
| Leviathan 21:53 | 38.2% | 30.0% | 130 px | 126 px |
| Ordinary A | 13.6% | 11.9% | 83 px | 71 px |
| Ordinary B | 0% | 0% | 43 px | 19 px |

Differences of about 5 points on the Leviathan paths are within run-to-run noise.
Each replay starts with nothing learned. In live use on December 23 and 24 (build `38bd4b5`), 567 reels on the PC took about 7 seconds each (median), the longest 32 seconds, and none reached the 35-second stall limit.
