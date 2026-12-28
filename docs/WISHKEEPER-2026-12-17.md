# Santa's Wishkeeper reel support

The 17:46 attempt on 2026-12-17 (session `session_20261217_174613_857_...`)
ended Unknown. The decisions log shows the ordinary reader lost the bar from
frame 50 on ("Bar Disappeared / Concluding...") while the fish marker kept
moving. Before that it read a 115 px or 700 px "bar" that did not match the
real one.

Santa's Wishkeeper draws its control bar as a magenta-red capsule with a purple
top edge and a light-blue lower edge. A snow cap, a gift and a rope sit on top
of it and move with it. None of that matches the white-bar mask, so the
controller ran without a bar. The fish marker is the ordinary opaque slate
capsule.

`WishkeeperReelDetector` finds the marker by its exact slate fill (a vertical
opening, sized to the viewport), then reads the bar inside the marker's rows:
columns with magenta-red pixels and a light-blue lower edge, bridged across
the marker and the decorations. The progress meter is the ordinary white fill.
Auto detection picks it up, and **Santa's Wishkeeper (Red / blue)** can be
selected under **Minigame Theme**. No controller tuning changed.

Offline checks: every retained band frame 86–147 of that attempt reads the bar
and marker at 1369, 1080 and 720 px heights. None of the 441 existing fixture
images is claimed as Wishkeeper. `WishkeeperTests` covers the bar at the left
stop, moving under the snow cap, the marker over the bar, the reel leaving,
full-frame acquisition, the progress fill, missing marker/bar evidence, and
other red rods staying with their own readers.

Not yet verified in live gameplay. The reel's first frames (entry animation)
were not retained, so entry is covered only by the full-frame context test.

## Plain red bar (2026-12-28)

On build 1.0.37-TEST-all-fixes-0cc3589 the 1:31 and 1:32 PM sessions tracked
the bar, but the 2:36 and 2:38 PM sessions lost it in 81% and 84% of reel
decisions. In those sessions the Wishkeeper bar was plain red, without the
magenta tint and light-blue lower edge, and the reader required that blue
edge on half the bar. It now also accepts a plain red bar: at least a quarter
of the viewport height wide, saturated red in 80% of its columns, and the dark
red rim under at least half of it. Flat red bars of other rods (losing state,
Ruinous) have no rim and are still left to their own readers. All 627 fixture
images were checked: none outside the Wishkeeper sets is claimed.

## Gold bursts and fire (2026-12-28)

Gold bursts and fire effects can hide or tint the fish marker for a few
frames. The reader needs the marker's rows to find the bar, so it dropped the
bar too, although most of it stayed visible. It now remembers the last marker
for 40 frames (about one second) and reads the bar in those rows while the
marker is hidden. Such a reading has the bar but no fish. The engine then
carries the fish forward from its last motion for up to 1000 ms, as it already
does for the Halibut Harpoon's slashes. Without a recent marker a red bar
alone is never read as Wishkeeper.
