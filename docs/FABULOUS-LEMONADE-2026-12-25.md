# Fabulous Rod and Lemonade Serenade reel support

Two sessions recorded on 2026-12-25 with v1.0.36-preview.1 in a 1920x1009 window
(`session_20261225_033544_245_...` and `session_20261225_033821_599_...`) never
left Luring while a reel was on screen. No reader recognized either design, so
the bar was never controlled. Window size was not the cause: the frames also
failed when enlarged to 3440 wide.

## Fabulous Rod

A pink needle in one exact color, and a bar that fades from pink to pale cyan.
While the needle is outside the bar, the bar becomes a see-through panel that
was brown at the start and dark red later on. `FabulousReelDetector` looks for
the needle color first, then for bar columns that are pink above and cyan below
the center line, then for the panel by its saturation against the gray rail.
Small triangles in the panel's color sit just outside both ends of the rail and
are left out.

## Lemonade Serenade

Everything is yellow and white, and a cat covers the middle of the rail. The bar
is found by the orange outlines of its two round ends, the marker by its white
core between two yellow outlines. If the marker covers one end of the bar, the
bar is taken to end at the marker's center. The bar was 373 to 418 px wide
during the recording, so its width is measured in every frame.

## Both

Each has its own progress fill reader. A black slash effect can cross the marker
and the meter, and both readers bridge it. They are picked automatically, or can
be selected under **Minigame Theme**. No controller tuning changed.

## Checks and limits

- 62 frames of the two sessions were compared at window widths 1366, 1600, 1920,
  2560 and 3440. Fabulous was read in every settled reel frame at every size.
  Lemonade Serenade was read in all of them from 1600 up; at 1366 its marker was
  missed in 4 of 32.
- `PaintedReelTests` covers lit and dimmed bars, the slash, the marker over the
  end of the bar, frames without a reel, and other rods' fixtures.
- Other sizes are resized recordings, not live captures. Each rod was seen in one
  session, over one background, and never under the app's control.
- The panel of the Fabulous Rod was only seen while progress was low. Hues up to
  yellow are accepted in case it looks different at higher progress.
