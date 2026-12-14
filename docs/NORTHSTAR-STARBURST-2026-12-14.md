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
