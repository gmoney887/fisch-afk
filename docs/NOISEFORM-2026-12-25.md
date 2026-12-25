# Noiseform support

Source: `session_20261225_033633`, recorded at 1920x1009 with v1.0.36-preview.1. It holds one Noiseform reel of about 7 seconds. The
old readers found no bar for its first 5 seconds and then read the decoration as the bar, so the mouse was never held and the fish
was lost. The cast before it was lost to a snowflake that was read as a reel.

## What the recording shows

- The control bar is see-through: green while the marker is on it, reddish grey when it is not. Its two black arrows and black right
  edge are opaque. It was 231 px wide on a 782 px rail.
- The marker is a dark green capsule in a bright green outline and reaches beyond the rail on both sides.
- The progress fill is pale green on a grey meter.
- A large white shape with a "!" flashed over the middle of the window (a square, seen in one frame at 21.65 s).
- Three striped zones appeared at 22.0 s, marked with a triangle, a square and a circle. Beams struck all three at 24.1 s.
- The bar was on the triangle, not the square. It then shrank to 0.72 of its width.

Online guides describe the same rule: the bar must be on the zone with the flashed shape. The right zone gives 20% progress, a wrong
one costs 28% control, and four wrong ones end the reel. The guides also mention falling arrows worth 2% progress each. None were
recorded, and they are not handled.

## What was added

- `NoiseformReelDetector` finds the bar from its arrows. While the marker hides one arrow it uses the other one and the last width.
- During a Noiseform reel the engine also captures the middle of the window about every 80 ms to read the flashed shape.
- `NoiseformZones` keeps the shape seen most often. Once the zones are up, the bar covers the matching zone, on the side nearest the
  fish, until the zones are gone. If no shape was read, the bar stays on the fish.
- Zones come before the fish because about 2 seconds away from it cost 8% progress in the recording, less than the 20% gained. A fish
  that is about to be lost could still be lost this way.
- A white bar narrower than 6% of the reel's viewport height no longer counts as a reel without its progress meter (the snowflake).
- "Hazard dodge" turns the zone handling off, as it does for the Oppressor's parry.

## Checks and limits

- 41 of the 43 frames of the reel are read at 1920x1009, 1920x1080, 2254x1353, 1366x768 and 1280x720, 40 at 2560x1440 and 39 at
  3440x1369. The two missed everywhere are the reel sliding in. Sizes other than 1920x1009 are resized frames.
- In a simulated reel driven by the engine's own presses, at 1920x1009 and 3440x1369, the bar was on the announced zone at all four
  strikes and never left the fish outside them.
- Not tried in live play.
- Only the square announcement has been recorded. The triangle and circle are assumed to be drawn the same way, as the zone markers are.
- Over snow or another white background the announcement may not be readable.
- `noiseform-warning` and `noiseform-zones` events in a recording show what was read.
