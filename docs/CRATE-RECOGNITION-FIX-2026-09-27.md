# Crate recognition fix — September 27

The user reported that the rod-reset build could not open even one crate despite a visibly populated filtered inventory. The five-frame session `session_20260927_190341_077_203d3077cd734b618d545c47ecaa7218` is preserved under ignored `artifacts/crate-recognition-20260927/`. Its final outcome was `No recognizable crate or verified empty result grid was found.`

The last frame independently reproduces recognition failure with a 357-item / 79-stack inventory. The existing filter template also failed on this frame's caret rendering. Added reviewed native-resolution variants for the dense Bait Crate label and exact crate filter, with its caret and trailing padding. Preserved the existing confidence thresholds and older recognition variants. The filter uses a grayscale fallback to preserve antialiasing when scaled; white-text matching handles varying item backgrounds. A tight word-only filter crop was rejected during testing because it also matched the wrong filter `crates`.

The regression retains only the inventory region; player/chat content is masked. It verifies recognition and an item point inside the result grid at 1353, 1080, and 1009 viewport heights. Existing wrong-filter, fish-search, empty-inventory, quantity, selection, reward, cancellation, and workflow deadline checks remain passing.

Validation: 38 targeted tests passed (CrateWorkflowTests, RodResetGuardTests, and ManualCrateFailureCreatesOneRecordingWithSettingsAndOutcome). The self-contained build is `artifacts/crate-label-fix-20260927/FischMacroCS.exe`, containing the rod-reset fix and the pre-existing reward workflow changes. This is recorded-image and simulated-workflow validation, not a live opening or exhaustive support for every crate label/layout. The running executable was not replaced.

## Follow-up: native crash after selecting a crate

The next live attempt (14:11:31 local) terminated with Windows Application Error 1000 / .NET Runtime 1026, exception `c0000005`, in `OpenCvSharp.Internal.NativeMethods.imgproc_GaussianBlur`, called from `CrateVision.Match` while `CloseBag` waited for inventory closure. Its incomplete three-frame recording is preserved in `artifacts/crate-full-fix/session_20260927_191128_270_9bf3e3f051664dd9988ff4fe55a913d4`. Selection alone was not an opening.

Crate matching now uses a separate, owned destination for managed 3x3 smoothing, removing the native GaussianBlur call from this path. Resized/smoothed template variants and successful dimensions are cached across stacks, and invalidated when viewport height changes. Confidence thresholds and full workflow checks remain unchanged. This targets redundant recognition work; live speed improvement has not yet been measured.

The self-contained candidate is `artifacts/crate-complete-fix/FischMacroCS.exe`. Its `--verify-crates 1` option runs the production workflow with a 90-second cancellation budget and writes `crate-verification.json`; the requested batch limit is clamped to 1–3. It does not establish success independently of the normal visual confirmation checks.

Validation: the original 38 targeted tests pass; a further repeated-closure/cache-invalidation test alternates viewport heights and forces collection between matches. All 34 crate tests pass with this test included. The attempted live verification at 14:18 captured the desktop instead of the game and returned `Inventory did not open after G`. No live opening or end-to-end speed claim is justified yet. Waiting for the user to restore the client before another live run. No release was published.

## Completed live verification

The second desktop-only capture was traced to the hidden diagnostic launch and `ForceSetForegroundWindow` calling synchronous `ShowWindow(SW_SHOW)`. Its first-call startup override can use the diagnostic launch's hidden setting. Replaced these two calls with `ShowWindowAsync`. The same Roblox process (PID 12284) then regained its window and the next verification succeeded; no new Roblox crash event was found. This activation correction is separate from the earlier native crate-recognition crash.

At 14:25, one stack completed in 13.787 seconds including rod restoration. At 14:26, three consecutive stacks completed in 33.571 seconds including rod restoration, with three distinct `ConfirmedSuccess` outcomes. Independently inspected saved frames show rewards for Big Electric, Fossilized, Darkened, and Scorched Bait Crates. Evidence is preserved under `artifacts/crate-full-fix/`, including `three-stack-result.json` and `reward-evidence.jpg`. These are four confirmed stack-opening operations, not a measured individual-crate count or overnight endurance result. Current repeated throughput is about 11.2 seconds per stack; no comparable pre-fix successful baseline exists for a percentage speedup claim.

The candidate executable remains `artifacts/crate-complete-fix/FischMacroCS.exe`; no release was published.

## Sustained failure invalidates release readiness

Session `session_20260927_192851_103_2ae0389d2aac419c9ecd06082477b4ca` ran for 130 seconds before reporting unconfirmed reward. Frame 78 independently shows an opened Sparkling Big Electric Bait Crate. The prefix falls left of the fixed notification column. A blank white mask from a colored template could also produce meaningless normalized correlation results. The full earlier release suite passed 527 tests with one skipped, but this live failure still blocks publication; the locally generated v1.0.19 ZIP is stale and must not be uploaded.

The new candidate pairs notification words on the same row, searches left of the detected suffix for long names, and rejects constant masks. White masks are now generated after template resizing, matching capture preprocessing. Prepared images are cached; high-resolution captures are normalized for recognition with returned coordinates mapped back. The compact rendered text variant comes from the failed-run reward only. All 42 crate tests pass, including the five synthetic long-notification display cases (1280x720, 1920x1080, 2560x1440, 3440x1440, and 3840x2160). These transformed images are not proof of different DPI settings or actual hardware support.

Missing confirmation now gets a second observation window. A still-visible, valid dialog can receive one verified Yes retry. A closed dialog is never clicked again at stale coordinates; the engine reacquires inventory and selects from fresh evidence, allowing at most two consecutive inventory retries before stopping unresolved. Unconfirmed attempts stay logged as Unknown. Missed-Yes and persistent-dialog simulations exercise both outcomes.

New candidate: `artifacts/crate-confirmation-fix-20260927/FischMacroCS.exe`. The bounded `--verify-crates` harness now supports up to 25 stacks and a maximum 600-second cancellation deadline. Sustained live acceptance of this candidate, full-suite revalidation, and real multi-PC/DPI validation remain outstanding. Old macro process was detected; waiting for it to be stopped before the sustained retest. Publication remains on hold.

## Speed and mid-run failures, December 24

Reported: about 20 seconds per crate, with frequent failures after a few opens. No crate run was left in the local logs or recordings, so this is measured on fixtures laid over real 3440x1369 gameplay frames, not on a recorded failure.

- Looking for the `Opened ... Crate` notification cost 0.5 to 2.7 seconds per look when none was visible (Linux container, 4 cores). Every stack needed several such looks: two to see the old notification clear, one before Yes, and more after it.
- At that rate the 8-second confirmation window held only a few looks and needed two hits in a row. A missed notification cost another 8 seconds, and three misses in a row ended the run.

The workflow no longer consults the notification. A stack counts as opened when its verified Yes closes the dialog, and the next look at the inventory, needed anyway for the next stack, must show that the visible stacks changed. Three unchanged inventories in a row stop the run. Crates are picked by occupied cell under the confirmed filter instead of by label. A lost key or click is repeated, and a crate that will not open is skipped and reported.

Still to be confirmed live: the time per stack, and that selecting the quantity with Home, Shift+End is reliable in the game's field (a retry uses the slower clear).

## Summary misreads, 2026-12-24

Garret's 23-stack run (`session_20261224_212849`) reported 88 crates instead of 49, several spellings of
the same crate, "+185 cs" as an item and two unread stacks. Causes and fixes:

- The prompt's opening bracket was read as one more digit ("x1 [Common" as "x11Common"). The bracket is now
  required, a view with soft edges is read first, and two readings must agree.
- "C$" can be read as "cs", which now counts as money.
- Crate and bait names within a quarter of their letters of one known name are corrected to it. Other names are kept.
- The game's event window ("Guide Me" / "Are you sure?") shows its text right behind the rewards. Item names
  are colored and that text is not, so such rows are read one at a time by color. An amount that is still
  covered counts as 1 and the summary says so. Closing that window before a run avoids this.

## Runs that stopped by themselves, 2026-12-26

Five live runs on v1.0.36 stopped after 7 to 72 stacks, each 0.8 to 1.4 ms after the app pressed End to select
the old quantity. End is also the emergency stop hotkey. The app ignored its own End only when the hotkey message
had exactly the same time, and the Windows clock can tick in between (5 of 171 presses).

- The hotkey message is now ignored within 100 ms of an injected press. A real press still arrives through the
  keyboard hook, which can tell the two apart.
- Home and End are sent as the navigation keys. As number pad keys, Num Lock turned Home into a digit and could
  take away the Shift of Shift+End, which made it match the End hotkey.
- An emergency stop is written to the log.
- A dialog left open by a stopped run is closed with No when the next run starts.

## Missing text in daylight, 2026-12-27

A run of 305 stacks marked 381 item lines as uncertain. All 81 recorded stacks were compared with their pictures.
At night every last look was read correctly. In daylight 42 of 113 rows were read for sure, although nothing covered them.

- Scenery is as bright as the lettering by day. A new view measures each letter against its own dark outline and removes
  scenery showing between letters by its color. It replaces weaker views.
- Several of one fish ("x2 White Bass") counted as one.
- A list of 24 rows reached above the area that was read, which lost the whole stack. The area now has room for about 30 rows.
- The lowest row always has the same height above the bottom and rows have a fixed distance, so the place of the heading
  tells how many rows there are. Lost rows are now reported as unread, and text between rows is ignored.
- Rows that the latest look leaves uncertain are completed from the earlier look at the same stack.
- An amount is only certain when differently prepared views agree on it.

On the same recording 112 of the 113 daylight rows are now read for sure and the other one is right but marked uncertain.
Rows under the text of the game's event window are not read better than before. Smaller windows were only tested on
shrunken pictures, which are blurrier than the game's own small text.