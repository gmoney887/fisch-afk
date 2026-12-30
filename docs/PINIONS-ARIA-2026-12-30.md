# Pinion's Aria reel support

Source: `session_20261230_153637_564` (UTC), recorded in a 3440x1369 window with a test build of v1.0.37. It holds two reels
of the Pinion's Aria. The first was lost, the second was stopped with F6 at about 63% of the meter.

## Why both attempts went wrong

No reader knew the design. The ordinary readers took the right end of the pale rail for the fish and the bar, or reported that
the bar had disappeared, so the app steered away from the fish.

## What the recording shows

- The rail is pale pastel. The control bar is a taller capsule: cyan and violet with the fish inside, grey without it, red
  after a missed note and white after a caught one. A thin bright outline is there in every state.
- The marker is a thin stem that fades from cyan to violet, with a bird on top.
- The fill of the meter is white, orange, red or pink. Its empty part is always the same blue violet.
- Single and double music notes fall straight down at about one viewport height per second, one every 1.8 s. A note that lands
  beside the bar shrinks it to about 0.85x. One that lands inside widens it by 8 to 10% and adds about 5% of the meter.
- Without the fish in the bar the meter falls by about 13% per second.
- The bar accelerates faster than an ordinary rod's in the same window: about 2400 px/s^2 held and 2200 released, about 45 ms
  after the input. This was fitted to every decision of the live reel described below.

## What was added

- `PinionsAriaReelDetector` reads the stem, the capsule through its outline, the meter through its empty part, and the notes.
- `AriaNotes` follows what falls straight down between the top of the window and the reel, which is captured about every 40 ms
  after the frame's input was sent. Two sightings give the landing place and time. Once the speed is known, the bar starts at
  the first sighting, and gives up if the next looks do not confirm the note.
- **The note comes first.** The bar covers it together with the fish when both fit, and otherwise leaves the fish until the note
  has landed.
- A "Pinion's Aria" motion profile, scaled like the other profiles.
- Each recognized note is recorded as an `aria-note` event.

## The first live try

Source: `session_20261230_175839_816` (UTC), 3440x1369, one reel, lost after 26 s. That build let a note go when it could not
share the bar with the fish.

- The bar caught about 5 of 20 notes. Every miss shrank it, from 430 px to about 150, and then it could no longer hold the fish,
  which was outside for a third of the reel.
- Notes appear at the top of the window, but only the lower part was searched, so they were seen about 0.2 s late.
- So a note is worth more than its own meter gain, and the rule was turned around.

`PinionsAriaCatchesTheNotesOfTheLostReel` replays the fish and the notes of that reel (`live-reel.txt`) through the whole engine
with the measured bar motion. It catches 13 to 15 of the 20 notes at 3440x1369 (also mirrored), 1920x1080 and 1366x768, with the
fish inside about 80% of the time. Most misses in it are notes that land far across the rail.

## Checks and limits
- Every saved frame of both reels is read, except one in which the reel slides in and one in which it tilts away.
- The same frames were resized to 2560x1440, 2254x1353, 1920x1080, 1920x1009 and 1366x768. At 1366x768 one more frame, in the
  middle of a flash, is not read. Resized frames assume that the reel is sized by the window width like the others.
- In the simulation the fish repeats its recorded path. In the game it may move differently when the bar does.
- Not confirmed in live play: the note-first steering, and the notes' color over bright scenery.
