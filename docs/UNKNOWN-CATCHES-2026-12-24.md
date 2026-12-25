# Catches counted as Unknown (2026-12-24)

One session counted 153 of 472 catches as Unknown, nearly all of them in its first
hour. The reels and their timing looked normal; the catch text was simply not found within the
1.5 s allowed.

## Cause
The search compared the brightness of the text and of whatever lies behind it. The same
"You just caught a" scored 0.54 to 0.80 over water, snow, sand and wood, against a pass
mark of 0.78. Banners later in that session scored right at the mark.

The frames of the Unknown catches themselves had already been rotated out, so this is
inferred from the frames that were kept. The text had the same size and place in every
session, so camera zoom matters only through the scenery it puts behind the text.

## Change
The search first compares only the thin bright strokes of the letters, across the whole
banner area. "You just" and "caught a" must each match, so a pet's "Your Beak Bill caught a" and
loot such as "You just got" do not count. The earlier search still runs when this
one finds nothing. The new search does not wait for the older check for bright letters, because text that is fading in is too dim to pass it.

## Check
On 1,646 saved frames from 12 sessions, the new rule matched 341 and took about 10 ms a
frame. A sample of 26 matches was checked by eye: 25 showed a player catch, and the other
was loot, which led to the "caught a" rule. That rule removed the six loot frames and nothing else.

Not yet tested live.
