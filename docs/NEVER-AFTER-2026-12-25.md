# Nate's Blade with the Never After skin

Session `session_20261225_033740_933_...` (v1.0.36-preview.1, 1920x1009). The
reel started at 3.2 s and the app gave up at 5.9 s with "Bar Disappeared". The
outcome was Unknown although the reel went on and caught the fish.

The skin replaces what the ordinary Nate's reader looks for:

| Part | Ordinary look | Never After |
| --- | --- | --- |
| Bar | red body | dark plum gradient in a thin black outline |
| Fish | gold glyph | white fish shape |
| Meter | light fill | plum fill over opaque black |

The old reader found no bar at first, then followed pieces of the drawing behind
the reel. It took snow at the edge of the track for the fish, 350 px from the
real one, and steered the bar away from the fish.

`NeverAfterReelDetector` reads:

- the meter by its plum start and opaque black rest. Highlights run over the
  fill, so the fill ends where the black begins;
- the bar by its two black outlines and the flat columns between them. It also
  handles the red tint after a missed slash and slashes across the bar;
- the fish by its whole shape, white inside and not white right around it.

A bar, fish and meter together start the reel. After that, a hidden bar or fish
does not end it while the meter is visible. The rod uses the same steering
values as the ordinary Nate's Blade. The ordinary reader is unchanged.

Checked offline: all 32 staged reel frames after the entry animation (21-50, 56
and 60) read at 1920x1009 and resized to 3440x1369, 2560x1369, 2254x1353,
1600x861, 1366x705 and 1280x720, within 4 px of each other. None of the 515
existing fixture images is claimed by the new reader.

Not verified in live play. The fish stayed in one place during the only recorded
reel, so a moving fish with this skin is untested. When the fish covers the very
end of the bar, that end can read up to one fish width short.
