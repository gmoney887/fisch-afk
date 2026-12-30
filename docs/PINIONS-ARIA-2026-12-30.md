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
## The third live try

Sources: `session_20261230_205157_096`, `_205410_185` and `_205921_217` (UTC), the first 31 reels with 137 notes. One note was clearly
missed, and one caught fish was reported as missed.

- **Resonance.** After seven notes in a row the fish follows the bar by itself and the bar shrinks by about 5% of the rail per
  second, until a note is missed. The guides describe it, and the recordings show it to the note. The bar still chased the fish
  then, and at 235 px it missed a note at the far end. `AriaPlanner.FishFollows` now recognizes the even shrinking, and only the
  notes count while it lasts. It was found in the one long reel that had it on record, twice, and in none of the other reels.
- Notes fall up to a fifth faster late in a reel, which left only 0.57 s for that note. They are now found while they are still
  coming into view at the top, about 0.09 s earlier, and the place to wait depends on the current speed.
- The steering held back when a note could only just be reached. Now it goes for it.
- A fish's stab shrinks the bar as well. That is not a missed note and does not end the row.
- After a catch, the violet name in "You just caught a ..." was taken for the bar for 4 s, so the catch was not counted. A bar
  without its marker now needs the rail beside it. In 440 saved frames with the marker the rail is always seen.

The rest of `_205921_217` holds two more long reels, one of them with 29 notes. Three notes were missed there with the same
build, again in Resonance, when the bar was down to about 160 to 270 px.

- The shrinking can pause for 0.7 s, so only a jump in width or a longer standstill ends the state.
- With such a narrow bar the plan gave up on a note at the edge of its reach, to be ready for the next one. Now that costs more.

In a simulation of the 48 earlier reels every note is caught with the measured values. In the 29-note reel it is about 99%, and
97% with an input delay that is 10 ms longer: there the notes land up to 640 px and less than a second apart. In the whole
engine one of its notes is missed at 3440x1369 and none at 1366x768.
## Checks and limits
- Every saved frame of both reels is read, except one in which the reel slides in and one in which it tilts away.
- The same frames were resized to 2560x1440, 2254x1353, 1920x1080, 1920x1009 and 1366x768. At 1366x768 one more frame, in the
  middle of a flash, is not read. Resized frames assume that the reel is sized by the window width like the others.
- In the simulation the fish repeats its recorded path. In the game it may move differently when the bar does.
- Not confirmed in live play: the planned steering, and the notes' color over bright scenery.
