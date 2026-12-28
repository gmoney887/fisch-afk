# Fallen Divinity reel support

Source: `session_20261227_052116` (UTC), recorded with v1.0.36 in a 3424x1353 window. It holds one reel of the Fallen
Divinity in its angel form, played by hand. The app stayed in Luring for the whole reel, because no reader knew the design.

## What the recording shows

- The control bar is a pale capsule in a thick gold rim, on a white rail with gold spirals over both ends. It was 869 px wide.
- The marker is a thin silver sword with a gold outline.
- The reel is larger than other rods' and sits higher: the rail is at .819 of the window height instead of .852, and the
  white progress meter at .965 instead of .928. That is below the area the app captures for other rods.
- Feathers fall onto the rail and burst into a ring, which can cover part of the bar.

## What was added

- `FallenDivinityReelDetector` finds the two level gold lines of the rim, then the bar's two solid gold ends between them,
  and the sword by the exact color of its silver core. If the sword covers one end, the bar is taken to end at the sword.
- Once the rod is recognized, the captured area reaches down to its meter, so progress is measured.
- If bar and sword are both hidden, up to 30 frames count as a miss before other readers may look at the picture.
- The rod is picked automatically, or with **Fallen Divinity (White / gold)** under **Minigame Theme**.

No controller tuning changed.

## Checks and limits

- All 45 recorded frames of the reel are read, from sliding in to sliding out, and the catch banner is seen right after it.
- Fixtures are read at 3440x1369, 2560x1440, 2254x1353, 1920x1080, 1920x1009 and 1366x768. Those are resized frames, which
  assume that this reel is sized by the window width like the others.
- First live play, 2026-12-27: see below.
- The devil form ("Devil's Temptation") has not been recorded, so it is not supported.
- Feathers are not chased. Guides say one that lands on the bar gives 5% progress, one beside it 2%.

## Effects over the sword (live play on 2026-12-27)

Garret reported misses while the slashes of the Empyrean enchant were active. The recordings (`session_20261228_012010`,
`_012936`, `_013940`) show why: each slash is a light blue line through the middle of the sword that stays for half a second.
A steep one left only 40% of the sword's core visible, the reader then reported no reel at all, and after 450 ms the app let
go of the bar and started to verify a catch. Frames 330 to 335 of `_013940` show this on a reel counted as Unknown.

- Silver and slash blue in the same column now count as the sword. An upright slash that hides the core is taken as the sword,
  because the slashes go through its middle.
- When the sword cannot be seen at all, for example under a feather that bursts on it, the bar and the meter are still
  reported, so the reel goes on.
- Fire and sparks on the leading part of the meter no longer shorten the measured progress.

An upright slash has not been recorded. The longer series of Unknown results around 19:25 and 19:30 local time looks the same
in the log, but no frames of it were kept.
