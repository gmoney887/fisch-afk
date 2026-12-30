# Fights with no result, and names of missed fish (December 29 and 30, 2026)

Source: the missed-fish list, chat pictures and 37 clips from two evenings of play at 3440x1369, all written by build
1.0.37-TEST-open-items-missed-fish-f046ab2. The list has 74 entries: 13 confirmed losses and 61 fights with "No result seen".

## What happened in the 61 fights

24 of them, all before 10:24 AM on December 29, have a chat picture at most and no clip. What happened cannot be told.
The other 37 have a clip:

| Fights | What the clip shows | Status |
| --- | --- | --- |
| 15 | The reel was still up when the app gave it up and let go of the mouse. The fish was caught anyway. | fixed |
| 7 | The same, but the clip does not show how it ended. In one of them the reel tilts away, as after a loss. | fixed |
| 1 | The same, and the streak message came right after the app had stopped looking. | fixed |
| 6 | The reel tilts away, with no catch and no streak message. | open |
| 4 | No fight: an announcement line was read as a reel. | fixed |
| 1 | No fight: scenery was read as a reel for half a second. | open |
| 2 | Caught, and then the streak ended while the screen went black. | open |
| 1 | The reel was lost behind fire, and then the screen went black. | open |

"Fixed" means that the reader now reads the recorded frames. It has not yet played live.

## Why the reel was given up

The engine ends a reel after 450 ms without a bar.

- **Fairylight Line** had no reader of its own. When a bulb lights up, its marker, fish and meter turn gold, green or red,
  and the bar turns dark in the middle. The readers for other blue bars then found nothing.
- **Nate's Blade**: fire from the enchant covers the yellow fish. The reader for its red bar needs the fish, and the
  picture was passed on to readers for other rods.

## What was added

- `FairylightReelDetector` recognizes the rod by bar, marker and bulbs together. After that the bar alone keeps the reel,
  for up to 15 misses.
- `NatesBladeReelDetector` reads the flat red bar on its dark track, with the brightest gold or pale spot as the fish.
  It also needs the whole reel once, and is asked only after the older readers.
- A flat white block just above the track is an announcement line and not a bar.

No controller tuning changed.

## Open: losses without a message

In the 6 open fights the reel tilts away as in a loss. Every confirmed loss had a streak of 10 or more, so the game may
show no message for a shorter one. That is a guess. A clip that shows the streak counter before and after such a fight
would settle it. Until then these fights stay "No result seen".

## Names on bright snow

- Close looks at the message now also use local contrast, color and the plain picture, which help over snow and ice.
- A word is no longer corrected to a known one when several looks agree on another reading. "Coal Cod" was listed as
  "Coral Cod", and as certain.
- A name is certain only if every word was read exactly like that. A corrected one is marked as uncertain.
- The first loss of all is now listed even if its banner could not be read, but not as certain. Before that the app does
  not know the player's name and cannot tell whose message it is. The 4,994 streak on December 29 was probably dropped
  for this reason: its message is readable, but the banner was not saved, so that part is not proven.

Of the 13 losses, 12 names are now read right (11 of them as certain, "Pufferfish" as uncertain) and none is wrong and
certain. "Krampus Kraken" is still misread and marked uncertain. The results are the same
at 125% and 150% interface scale. At 200%, "Pufferfish" is misread as well, and marked uncertain.

## Checks and limits

- Fixtures are read at 3440x1369, 2560x1440, 2254x1353, 1920x1080, 1920x1009 and 1366x768. Those are resized frames.
- The pictures with chat stay out of the repository, so the committed name tests use made-up text.
- A few single frames with strong shaking or a flash are still misread.
