# Perfect casts: meter reading and release timing (2026-12-24)

## What was wrong

Hold times from 1,211 casts in one day's log on a 3440×1369 window:

| Release | Casts |
|---|---:|
| Timed from the meter | 329 |
| Too early (under 450 ms) | 40 |
| Meter seen but never "full", released by the 1,050 ms cutoff | 289 |
| Meter never seen, fixed hold | 553 |

The old reader looked for a green blob above a bright column. On recorded frames it returned 100% for meters
that were at 86–87%, stuck at 60% beside bright sand while the meter went to 99% and back down, and found nothing
when the camera was zoomed out. The climb also differs per cast (0.125 to 0.19 %/ms), so a fixed hold cannot work.

## What the meter looks like

- A bright neutral fill between two black borders. The borders stay one pixel wide at every zoom; the body is about
  27 times as tall as it is wide.
- The top 6.5% is a green zone, (76, 175, 99), fading downward. Casts that stopped at 95.6–96.6% said PERFECT!;
  one at about 79% said Great!.
- It climbs at a steady speed, turns around at 100% and runs back down.
- After release it keeps moving for 33–60 ms, stands still until about 90 ms, then grows and changes color.

## What changed

- `CastMeterReader` finds the meter from its borders, bridges chat text and shadows, and removes the green tint.
- `CastReleasePredictor` fits the climb and aims at 99%, where there is room for error on both sides.
- After release the engine reads where the meter stopped and corrects `LearnedCastLeadMs` for the next cast.
- Each cast writes a `cast-release` event and a `[CAST]` log line with the power it reached.

## Limits

- Zoomed out until the meter has no body left between its borders (about 2 pixels wide), it cannot be read. Those
  casts, and any where the meter never appears, still use the last timed hold.
- Underwater casts in the recordings showed no meter at all.

## Notice

After two casts in a row on the timer, the app shows one dismissible notice under the title ("Can't read the cast
power meter…"). It appears at most once while the app is open (`CastTimerNotice`).
One miss alone is not reported: a cast swallowed by the lost-fish animation shows no meter either. The first live test
(2026-12-24) had two zoomed-out casts in a row on the timer, and the earlier limit of three stayed silent.
