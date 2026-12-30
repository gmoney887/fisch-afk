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
- `AriaNotes` follows everything that falls straight down between the top of the window and the reel, also several notes at once.
  The area is captured about every 40 ms after the frame's input was sent. A note counts from its first sight, and is dropped if
  the next looks do not confirm it.
- `AriaPlanner` steers. Every 16 ms it tries about 1,250 ways to press and release over the next second with the bar's measured
  motion, and takes the best one. **The notes come first**, then the fish, then a place from which the next note can be reached.
- A "Pinion's Aria" motion profile, scaled like the other profiles.
- Each recognized note is recorded as an `aria-note` event.

## The first live try

Source: `session_20261230_175839_816` (UTC), 3440x1369, one reel, lost after 26 s. That build let a note go when it could not
share the bar with the fish.

- The bar caught about 5 of 20 notes. Every miss shrank it, from 430 px to about 150, and then it could no longer hold the fish,
  which was outside for a third of the reel.
- Notes appear at the top of the window, but only the lower part was searched, so they were seen about 0.2 s late.
- So a note is worth more than its own meter gain, and the rule was turned around.

## The second live try

Sources: `session_20261230_183541_206`, `_183841_473` and `_195845_783` (UTC), 48 reels. Most notes were caught, but a megalodon
was lost: two of its three notes landed about 800 px apart and were missed.

- The steering learned a much too weak pull (about 700 px/s^2 instead of 2200), so it braked early and never went faster than
  about 700 px/s.
- Notes speed up while they fall, from about 1000 to 1500 px/s. The landing was predicted about 0.1 s too late.
- The bar sat on the fish at the far end of the rail when the next note appeared, too far away to reach the other end in time.
- The next note was only looked for after the last one had landed, although two can fall at once later in a reel.

`PinionsAriaCatchesTheNotesOfLiveReels` replays the fish and the notes of three live reels (`live-reel*.txt`) through the whole
engine with the measured bar motion: the first lost reel, the megalodon and the reel with the most notes. All notes are caught at
3440x1369, 1920x1080 and 1366x768. In a faster simulation of all 49 reels, with the pull, the delay, the reading noise and the
time of the first sight each changed on its own, 95 to 100% are caught.

This has a price: the fish is outside the bar for longer, 36 to 50% of the time in the megalodon reel and the longest one, where
it stays near one end while the notes land at the other. That costs progress against a slow fish.
## Checks and limits
- Every saved frame of both reels is read, except one in which the reel slides in and one in which it tilts away.
- The same frames were resized to 2560x1440, 2254x1353, 1920x1080, 1920x1009 and 1366x768. At 1366x768 one more frame, in the
  middle of a flash, is not read. Resized frames assume that the reel is sized by the window width like the others.
- In the simulation the fish repeats its recorded path. In the game it may move differently when the bar does.
- Not confirmed in live play: the planned steering, and the notes' color over bright scenery.
