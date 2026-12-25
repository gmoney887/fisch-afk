# Casts that stalled, 2026-12-25

Source: 13 recordings from a second PC, 1920x1009, v1.0.36-preview.1. Cast timing itself was fine: 17 of 21 casts
were timed from the meter and stopped at 97-99%. The waits came from elsewhere.

| Cause | Seen in | Change |
| --- | --- | --- |
| The rod list was open with the Equipment Bag slot selected. Bright snow in the gap between slots looked like the white selection outline, so the app thought the rod was in hand and clicked on the menu. | 033843, 033937 | An unselected slot has a near-black edge; when a bright scene, that edge and the slot body follow each other, the slot is not selected. A solid white patch is not an outline either. |
| Another player, a pet or a closing menu changed the scene. Before the first catch that held all input and then waited 60 s, even with a Shake button on screen. | 033740, 033843, 033937 | A Shake button counts as proof of fishing for 20 s. The first unproven change is followed by one prompt cast (1 s); only if that brings no Shake button, reel progress or catch does the 60 s wait apply. |
| A visible Shake button at (1532, 782) was found but never clicked, most likely because the app's own window was over it (the recording does not say). | 033937 | Clicks an uncovered part of the button; if none is free, logs it and records `shake-covered`. |
| The reel was on screen but not recognized: Fabulous Rod, Lemonade Serenade. | 033544, 033821 | Not changed here; those rods need their own readers. |
| The app's window covered the game for the whole run. | 033042 | Not changed here. |
