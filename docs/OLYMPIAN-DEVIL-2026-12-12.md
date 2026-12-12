# Olympian Devil hazard dodging (2026-12-12)

Source: the 2026-12-12 recordings on the user's PC (build 1.0.32, 3440x1369,
reel capture x=968 y=1013 1504x273). Session `..._162157_...` holds one full
Olympian Devil reel (frames 348-1355, about 100 s, caught); session
`..._161936_...` frame 731 shows a sun block landing on the bar.

## What the fight throws at the bar

| Obstacle | Telegraph | Hit | Handled |
| --- | --- | --- | --- |
| Violet beam | Translucent violet column across the rail for ~0.8 s (537-544, 603-611, 679-687) | Bright magenta beam in the same column (545-548, 612-615, 688-689). Frame 688: the bar overlapped and turned magenta | Yes |
| Lightning | Small blue "!" on the rail (536-539, 616-620, 700-703) | Strike at that x right after it fades; 621 and 705 show the bar hit (magenta, electric scribble) | Yes |
| Sun block | Harp icon on the rail, "DODGE!" text, then an orange block falls onto that x (692-697; 161936/731) | Orange block lands on the rail | Yes (block, not the harp) |
| Red sword | Vertical sword planted on the rail (648-656) | Not observed hitting | No |
| Coloured blocks | Orange / blue / yellow blocks on the rail (652, 660, 704) | Unknown | No |
| Visual noise | Red slashes, rail tilt, background flashes, whirlpools | Occlusion only | Existing tracking |

The pink/magenta control bar is the post-hit state, not a hazard.

## Implementation

- `Vision/OlympianHazardDetector` scans the same .74-.94 viewport band as the
  Hammerhead laser: paired violet-tint edges for the warning column, tall
  bright magenta / orange runs for the beam and sun block, and a stem-plus-dot
  blue glyph for "!" (reported as +/-.045 viewport height).
- `Core/ReelHazardAvoidance` holds each hazard for a bounded time after it was
  last seen (warning 500 ms, beam 350 ms, sun 600 ms, "!" 600 ms), computes the
  clear lanes for the whole bar, keeps the chosen lane while the hazard lasts and
  follows the fish inside it. With no lane wide enough it falls back to the fish.
- `FishingEngine` runs it only with a found bar and fish, after the laser escape
  (laser keeps priority), using the same escape/centering branch. Telemetry
  shows `Dodging <kinds>`. `Settings.EnableHazardDodge` (default on) disables it.

## Validation

`OlympianDevilHazardTests` uses 21 committed crops (no full frames) with
SHA-256 provenance. 35 detector/avoidance tests (plus the laser tests' helpers)
pass in a Linux net10.0 harness; Windows CI runs the full suite. No live
Olympian Devil run has been made with this build yet.
