# Oppressor: the reel lost on 2026-12-27

Recorded on a test build that already had Fallen Divinity support, sessions `session_20261228_022504_122` and `session_20261228_022951_561`. 47 Oppressor reels were played and 46 were confirmed as caught. The lost one shows two things that had not been recorded before.

## What happened
1. **The landing spot was not seen.** The spot's white corners stood on a white background. The search took the outermost white pieces on the same rows as the ends of the reticle, and pieces of scenery on those rows made the two sides disagree. The bar stayed on the fish, the ball hit and the bar was stunned. The same thing happened on the next reel, which was still caught.
2. **A red "!" square appeared over the fish, and the bar then came back short and wrapped in chains.** The game showed "-65% Progress Speed". Neither the bar under the red glow nor the chained bar could be read, so 0.45 s later the app decided the reel had ended. It was about four fifths done. Nothing steered the bar after that, and the catch streak ended.

Another reel showed a third problem: the closed spot hid the bar's left end while a fret stood beside its right end. The bar read 109 px short, so the spot seemed uncovered and the press came about 0.14 s late. That parry failed.

Four reels opened right after a catch. The app read frets as a bar for up to 3 s because the bar was already dark, and a dark bar was not accepted for a rod that had not been identified on that reel. The frames of those reels were not kept, so this is inferred. A cold start on a recorded dark bar gives the same misreading.

## Changes
- The landing spot is built from corners that have a matching corner below, so other white shapes do not matter.
- Where the spot hides one end of the bar, the known width is measured from the other end.
- The bar is read under the red warning and in chains, bright or dark.
- While the neck can still be seen the app stays in the reel, for at most 3 s without a bar reading. The neck needs its pale top line, because a black shadow can pass for the fretboard.
- A new reel that starts with a dark bar is recognised when the rod was already identified earlier.

## Checks
- 2,317 saved frames: chains or the warning are read only on the lost reel, and no landing spot is found away from the neck.
- The replay test holds the recorded frames in order and stays in the reel to the end.

## Not known
- Whether the red "!" can be avoided, and what the game expects there. The app keeps the bar on the fish.
- Whether the chained bar is steered well live. Only one such reel has been recorded.
