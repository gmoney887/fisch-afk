# Northstar starburst (2026-12-14)

**Recording:** session_20261214_005222 (Northstar Mistletoe Mullet), viewport 3440x1369, capture x=968 y=1013 1504x273.

## What goes wrong
Northstar-mutation fish flash a cream/pale-yellow starburst over their own needle several times per reel (frames 368, 372, 661, 667, 691). While the burst covers the needle, the needle search latches onto a false target near x=1120, about 680 px left of the fish. The existing teleport guard rejects that jump for only 250 ms, but the burst lasts about 0.6 s, so the false reading was then accepted. The controller ran "EMERGENCY LEFT" and dragged the bar off the fish. Bar readings under the burst also collapsed (for example, a width of 168 instead of 436, or no bar at all).

## Fix
- `Vision/StarburstGlowDetector.Find` counts warm-white pixels (R>225, G>215, 120<B<R-12) at step 2. It reports a burst only when at least (0.05 vh)^2 pixels match and the 10–90% span is at most 0.12 vh wide. Sunlit sand, snow, the Olympian sun block and the cool-white reel bar are all rejected. It costs under 0.1 ms per frame.
- `TryCorrectFish` replaces the needle reading with the burst centre only when all of these hold:
  - the burst sits within 15% of the track width of the last trusted fish;
  - the reading is missing, or is more than 5% of the track away from the burst and more than 10% of the track away from the last fish.
  
  A real needle moving smoothly past a lamp is therefore never overridden.
- In `FishingEngine`, a bar reading taken under the burst is dropped when its width differs from the last known width by more than 25%; the existing bar extrapolation covers the gap. The engine logs a `starburst-occlusion` event once per burst.
- The fix is gated by `EnableHazardDodge`.

## Validation
`NorthstarStarburstTests`:
- The burst is centred within 25 px of the fish on all 5 burst frames.
- There is no burst on 3 plain Northstar frames, on any Olympian Devil crop, or on any nov02 crop.
- The fish-correction rules are covered by their own tests.

## Follow-up (v4 run, 2026-12-14 02:15Z)
The fish correction worked: the control target followed the burst instead of the false x=1843. The bar was still lost. The halo washes out part of the bar, so the bar search clipped it (for example, width 159) or missed it for 2–3 frames. The bar extrapolation stopped after 300 ms, and "Bar Disappeared" released the mouse.

The fix:
- Any burst near the bar opens a 400 ms window, which each new sighting renews.
- Inside the window, a bar reading whose width differs from the last trusted width by more than 15% is dropped.
- The last bar is carried forward for up to 800 ms instead of 300 ms.

## Follow-up 2 (v5 run, 2026-12-14 15:01Z)
On a busy Northstar spot, 360 of 519 outcomes were Unknown. Bursts hid both the needle and the bar for longer than the 400 ms fish and 800 ms bar holds. Each time, the engine concluded the reel early ("Bar Disappeared"), the same fish was picked up again as an "existing reel", and one catch was split into several Unknowns. The warm halo also triggered false "Dodging SunBlock" (210 decisions).

The fix:
- Every burst sighting keeps the reel alive for 900 ms.
- During that window, the last fish and bar are held until a real reading returns, for at most 2 s without one.
- SunBlock hazards are ignored while a burst is active.
- Bar readings that change width by more than 8% are distrusted under a burst. The halo widened the bar by about 12%.
- The last trusted bar width is reset when each reel starts.

## Follow-up 3 (2026-12-16): read the bar through the burst

Garret: the bar still drifted off the fish on Northstar after the v6 build.
In the 2026-12-16 03:00Z session (29 reels, all bursts) the bar search lost
the bar on every burst frame for up to ~1 s, although the bar is plainly
visible, only washed pale (fixtures `northstar-dec16`). The engine held the
last bar position still, released, and the real bar fell from x~2090 to
~1300. A clipped half-bar read a frame before the burst was recognised also
threw the estimate ~300 px the wrong way.

- `StarburstGlowDetector.FindBar` reads the bar as the pale run on the dark
  track. An edge inside the burst is rebuilt from the other edge and the pale
  width measured on clear frames (`MeasureBarWidth`, 486 px at 1369 tall).
- Under a burst a blind bar estimate integrates the inputs actually sent
  (`ReelInputMotion`, history now 3 s) instead of freezing.
- A bar read that suddenly narrows by >15% is ignored until it persists 400 ms.
