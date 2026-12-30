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
- The bar accelerates faster than an ordinary rod's in the same window: about 2600 px/s^2 held and 2900 released, against 1700
  and 1350. The fit is rough, because the saved frames are about 0.1 s apart.

## What was added

- `PinionsAriaReelDetector` reads the stem, the capsule through its outline, the meter through its empty part, and the notes.
- `AriaNotes` follows what falls straight down in the area above the reel, which is captured about every 60 ms after the
  frame's input was sent. Two sightings give the landing place and time.
- The bar covers that spot together with the fish, with the same rule as for the Halibut Harpoon's "!". **The fish comes first:** a
  note too far away to share the bar with it is let go. Leaving the fish for half a second costs more than a note gives.
- `ReelMarkFollower` now tries to cover the inner half of a mark before it settles for its middle. This applies to the Halibut
  Harpoon too.
- A "Pinion's Aria" motion profile, scaled like the other profiles.
- Each recognized note is recorded as an `aria-note` event.

## Checks and limits

- Every saved frame of both reels is read, except one in which the reel slides in and one in which it tilts away.
- The same frames were resized to 2560x1440, 2254x1353, 1920x1080, 1920x1009 and 1366x768. At 1366x768 one more frame, in the
  middle of a flash, is not read. Resized frames assume that the reel is sized by the window width like the others.
- A closed-loop test drops eight notes at 3440x1369 and 1920x1080. The six that can share the bar with the fish are caught and
  the fish never leaves the bar.
- Not confirmed in live play: steering to notes, their color over bright scenery, and their speed later in a long reel.
