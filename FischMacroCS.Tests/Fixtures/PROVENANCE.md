# Reviewed regression fixtures

## Privacy masking (2027-01-01)

This repository is public, so the full screenshots committed up to November 2026
are now blacked out wherever they could show chat, player names or account details.
This covers 121 full captures (120 at 3440x1369, one at 2240x1383), `crate_ui_14/15/16.png`
and `server_update_wait.png`. Where a note below or a `provenance.json` calls one of them
"unmodified", "unchanged", "original" or a full frame, that describes the capture before
this masking.

- Everything above 70% of the image height is black. The reel, catch captions and hotbar
  below it keep their recorded pixels and position.
- Kept above that line because tests read it: the top navigation strip in
  `aquarium_nov04_*` and `overnight-nov05`, the aquarium panel and its close button, and
  the Shake button in `shake_companion_*`.
- Also black: the version and account number in the bottom left corner, player names in
  catch captions, a friend's name on the Roblox home page, a desktop notification in
  `reel-stall-nov05`, and the names behind the aquarium and crate panels.
- In `crate_ui_15.png` the scenery around the "Open x1" line, which had names in it, is
  replaced by one flat dark colour. The lettering is the recorded one, but it is easier to
  read than it was over that scenery.
- SHA256 values of these files are those of the masked images. The source recordings are
  not changed.

Do not commit new full screenshots. Crop to the part a test needs, and check it for chat,
names and the account number.

`reel-stall-nov05`: unchanged full frames481..1012 from session
`session_20261106_023822_098_e79c439fed794eb68c646b9f137d040a`, viewport3440x1369,
preserved in `artifacts/overnight-fixes/live-20261105-203945`. They show a slow
active reel crossing the original35s timeout and its later Megalodon banner.
Source timestamps and hashes are in `reel-stall-nov05/provenance.json`. Worker
tests replay the first52seconds, then use a separately reviewed catch result;
the frozen-frame case deliberately holds the first frame. No candidate live-acceptance claim.

`disconnect-nov05`: unchanged full recorder frames for the November 5 error-279
outage and subsequent Roblox Home screen. Source session, paths and SHA256 are
in that directory's `provenance.json`; detailed review and template crop geometry
are in `docs/REGRESSION-2026-11-05-RECONNECT.md`. The held-out frame is later in the
same outage, not a separate PC. Resized test variants and worker sequencing are
controlled derivatives, not live recovery acceptance.

`Assets/catch_prefix.png` is the main catch phrase cropped from the existing `reel_catch_banner.png` fixture at (434,93,257,29), reference viewport height 1353. It excludes the companion's separate "Extra!" reward line. Scale tests derive from this same source and do not constitute independent captures at each resolution.

`reel_catch_live.png` is frame 699 from the local smoke test `session_20260919_190312_364_cb9ee378d290456cbb0747f63f881768`, viewport 2254 x 1353. It retains the central 1488 x 270 game ROI, excluding desktop, chat, usernames and inventory. The settled "You just caught a" phrase is smaller and brighter than the enlarged/fading earlier fixture. `Assets/catch_prefix_live.png` retains only (398,101,214,31) from this ROI. This fixture prevents the initial single-template implementation from marking every live catch unknown.

`hotbar_ultrawide_unequipped.png` replaces the ignored `user_screen_latest.png` dependency. The original 1024 x 425 geometry is preserved, but only the hotbar rectangle (390,375,240,45) is retained; the rest is neutral gray. Both full-frame and bottom-ROI assertions exercise the same unequipped slot. Raw desktop content is not required by CI.

`reel_active_recovery_21.png` and `reel_active_recovery_22.png` come from first-PC session `190827_923_c2dab293efc345879f4bf639831fea90`. They retain only the reel track, excluding usernames, currency, macro overlays and the rest of the desktop. Source viewport: 3424 x 1353; source frame: bottom 338 pixels; retained ROI: (968,0,1488,216), corresponding to viewport origin (968,1015). Both frames show an active reel while recovery was trying to equip a rod using the hidden hotbar.

These two frames belong to the same development session and PC, not an independent validation set. Replay establishes perception and the decision to avoid recasting; it does not establish live catch outcomes.

`reel_dim_bar_524.png` and `reel_dim_bar_525.png` retain only the central reel and progress region from session `session_20260919_173013_810_7aa2023c7a6c498c9fb841f7fbe32dc9`. Source viewport: 3440 x 1369; bottom capture origin: (0,1027); retained rectangle: (968,0,1504,260), so fixture viewport origin is (968,1027). The crops exclude the desktop, usernames, inventory and macro overlay. They reproduce a dark/translucent control bar with a visible fish needle and progress indicator. Scaled variants are generated in memory for geometry regression checks and are not independent live-resolution validation.

`reel_absent_edge_glow.png` is frame 754 from `session_20260919_182419_651_c4262421fa0b428c96a25911893ebfc0`. It retains the recorded central ROI (968,1013,1504,273) from a 3440 x 1369 viewport. It contains scenery and bait text, but no reel UI, desktop, usernames or inventory. AutoCalibrate falsely classified a clipped bright shape at the right capture edge as the control bar (absolute x2417..2472) with a fish at x2441. Regression assertions reject reel entry in all five theme modes.

- shake_lower_right.png: user-supplied Roblox screenshot, 2026-09-19, original 2240x1383. Required regression fixture for lower-right shake detection; translated button crops test both edges of a wide viewport.
- reel_live_false_exit.png: retained raw ROI frame 5202 from session_20260919_224102_986_9fd2c1ae3afe4ee1939573a3f0c5642e at the 971-second Unknown outcome. Viewport 2254x1353, ROI (383,1001,1488,270). Reviewed as active: compact progress strip and dim control bar. Required detector/worker regression; no visual edits.
- companion_bonus_only.png: raw bottom viewport strip from frame 102, session_20260919_230725_672_f654dfd13aa0447f9fe25289ac64f10a, 20-second Unknown outcome. Viewport 2254x1353, ROI (0,1015,2254,338). Shows Beak Bill bonus catch/bait notifications, not the normal player-catch prefix. Required negative catch fixture and worker replay.
- catch_maximized.png and catch_maximized_second.png: unmodified central ROI frames 1343 and 1438 from session_20260919_232711_998_b482295d3159485a89e63651bbc6c0bf, viewport3440x1369, ROI(968,1013,1504,273). Both visibly show player Mother Nature Deep-sea Hatchetfish catches (2.3kg and2.6kg), incorrectly finalized Unknown at frames1350 and1445. Assets/catch_prefix_maximized.png is the reviewed player prefix at(249,100,246,32) from frame1343. Frame1438 is a separate catch from the same session, not an independent-PC validation set.
- companion_maximized_only.png: raw frame1350 bottom strip (0,1027,3440,342) from that same session. Companion catch and bait notifications only; negative confirmation fixture. Scaled derivatives are generated in memory and are not independent resolution captures.
- server_update_wait.png: unmodified 2254x1353 client capture preserved as artifacts/last-context.png during the earlier interrupted AFK run. Visually reviewed: fish logo and "Game is shutting down for an update.. -Please stand by-", with no playable hotbar/reel and no Reconnect button. SHA256 8A0BC78EBCF9D3285A9ED7CA39BB6BBD17C05C2F3CE46948AE9148B4B0380CC6. Required actual-worker waiting/cancellation fixture; it is not a reconnect positive or proof of live rejoining.
- disconnect_idle_278.png: reviewed 401x250 dialog crop at (927,583) from the2256x1385 native Roblox window screenshot saved as artifacts/reconnect-idle-278.png after the UI/readiness testing pause. Client viewport2254x1353. Shows Disconnected, idle20 minutes/error278, Leave and Reconnect. Crop excludes desktop/macro overlay and player details. Assets/disconnected_title.png retains dialog rectangle(128,12,146,28); Assets/reconnect_button.png retains the complete button label and white interior at(248,201,94,24). Scale variants are synthetic derivatives, not independent captures at each resolution. Negative variants remove the title/button or replace Reconnect with the captured Leave control; these are deliberate test mutations.
- fisch_continue.png: reviewed408x320 crop at(926,498) from artifacts/reconnect-continue-screen.png, a2256x1385 native window capture during session_20260920_003418_722_307e7ddfedad4817b1b1eaf17398b9cf after automatic Reconnect. Client viewport2254x1353. Assets/fisch_loading_logo.png is crop(0,0,408,242); Assets/fisch_continue_prompt.png is crop(47,281,310,36) within this fixture. Recognition uses an HSV white mask to exclude the colored background and pointer glow, and requires both logo and complete prompt at the observed relative position. Synthetic resizes and erased-logo/prompt negatives do not establish independent live-resolution acceptance.

Required cast-region fixtures, visually reviewed on2026-09-19:

| Fixture | Original local screenshot | Original viewport | Raw crop (x,y,w,h) | Independent label |
|---|---|---|---|---|
| cast_absent_boat.png | RobloxScreenShot20260913_230717375.png | 3426x1360 | 1580,640,100,320 | No cast meter: spawn-shield edge over white boat hull |
| cast_full_bright.png | RobloxScreenShot20260914_222622072.png | 3440x1369 | 1870,450,40,300 | Real full cast meter, bright scene with overlapping game text |
| cast_partial_large.png | RobloxScreenShot20260914_222714368.png | 3440x1369 | 1947,505,40,420 | Real partially filled cast meter, larger apparent scale |
| cast_partial_small.png | RobloxScreenShot20260914_224729353.png | 3440x1369 | 1815,600,40,235 | Real partially filled cast meter, smaller apparent scale |

These are unmodified narrow crops, excluding desktop, chat, full player names and inventory. They preserve the original cap/fill pixels and local occlusions; no synthetic replacement or rescaling. Source files remain private/ignored. The full-screen local test previously assumed every filename except222731751 was a casting positive. Direct review showed230717375 has no cast meter, so its expected label was corrected; the test was not removed or disabled. The boat crop reproduces the same false100% detection, which used a sparse green arc over a white hull as a meter. These required crops make the three positives and this negative available in CI; they do not replace full-screen clutter coverage or an independent-PC validation set.

SHA256: cast_absent_boat.png=3059FE5371DB89EBC80A5E2C36720D107DE7617664076F7D6CAF315261368553; cast_full_bright.png=381F78DEFA9137B716D046EA78B936656B616C931B4087A9480CE6D10EAE43EB; cast_partial_large.png=65E3B10256A1FEE418F14E5C056D2531150D8A66CA7D832A8D2C22A95D96C236; cast_partial_small.png=2070EB394517E243F5DF113E78BA806DB75D4A88559480306E691F3A23D0773C.

### Stacked player, companion fish, and bait rewards

`catch_stacked_rewards.png` is the unmodified recorded frame 5000 from local session `session_20260920_012625_077_908560d8b2a64a5f82bc177edbdb49d5`. Viewport 2254x1353; capture rectangle (383,1001,1488,270). Direct review shows the player's Mother Nature Destroyed Fossil 3.6kg catch above companion fish and bait rewards. No player names, chat, or inventory are present. SHA256: `0DFCF7F3884E9DB2ACEB32394AA1B9B12C08834E9D49755BADD1D6E50766A908`.

The detector previously discarded the first eight rows at this viewport height, cutting the player prefix and producing Unknown. The required fixture regression fails before removing that inset and passes afterward; cropping away the player row retains a companion-only negative. The actual worker replay places the raw crop at its recorded client origin and requires a confirmed catch followed by the next cast.

### Overnight death screen

Production `Assets/death_wasted.png` is a byte-identical copy of the fixture described below. Detection extracts logo rectangle(275,30,290,150) and title rectangle(220,190,410,95) in memory and requires both at the recorded geometry. Positive scaled tests derive from this same capture; independent variants and live acceptance remain open.

`death_wasted.png` is unmodified frame252658 from session `session_20260920_042849_142_21fa82649a944a9e9a031ad8304263a3`. Viewport2254x1353, capture rectangle(708,406,838,541). Direct inspection shows the Fisch death logo, WASTED text and return-to-action subtitle; no player names or chat are present. SHA256 `EDAA338C9630653E2E861190BB7581E1D7AEFB4FF86934DA71FA255BEF2B7FBD`. It is a negative for Reconnect/Continue and a worker waiting/Stop fixture, not proof of server shutdown or automatic respawn.

### Consecutive reel-to-player-catch animation

`catch_sequence/` contains unmodified frames467..475 from session `session_20260920_015859_519_4c5a71f8c4fe430ba8b91b1204cd2f21` on the stacked-catch corrected build. All nine were directly inspected. Frames467..470 show the moving active reel,471 shows its downward exit animation,472..475 show the actual player Negative Scrap Metal3kg reward fading in. No chat or player identifiers are in these track crops. `sequence.json` retains each original frame ID, timestamp, capture/viewport geometry and SHA256; expected labels are from direct image review, not app outcomes. The test uses one VisionProcessor across the sequence, verifies no premature player catch, retains active reel detection before animation, and requires two separately recorded banner matches by the settled frames. It covers this chronological transition, not a whole cast/lure cycle or native input delivery.

Aquarium fixtures `aquarium_1.png`, `aquarium_4.png`, `aquarium_5.png`, and `aquarium_9.png` derive from the correspondingly numbered frames of first-PC session `190214_817_e8156312e4e64b15a6cb675af27e9905` (3424 x 1353). They preserve only the top Aquariums control, Profit/Claim/balance region, close X, and central reward notification excerpt; other pixels are black. Desktop, macro preview, player list, and unrelated inventory are removed. Frame 4 is unclaimed; frame 5 has zero balance after the manual claim; frame 9 has the aquarium closed while the old redeemed toast remains. Assets/Workflows contains native-resolution control crops from frames 1, 4, and 5. Scaled/center-cropped variants are derived geometry regressions from this same development recording, not independent live validation.

### Seraphic Rod Tilted Catch Bar
`reel_seraphic_tilted_bar.png` is unmodified frame 29 from session `session_20260926_034650_040_30e89b1894a94c94860a42549f5dde63` (viewport 3440 x 1369, track ROI 968, 1013, 1504, 273). It captures the Seraphic Rod's 764px wide catch bar tilted at -5.8 degrees due to "The Divine Judgement" screen shake. Used in `ReelTrackingRegressionTests` to verify rotated rectangle (`Cv2.MinAreaRect`) detection under visual rotation without losing track.

### Cyan control bar, September 26

`reel_cyan_left.png` and `reel_cyan_center.png` are unmodified frames 160 and 172 from
`session_20260926_153223_142_af9f0c0fbc324f3db404bd36aa1e0caf`, app 1.0.17.0,
viewport 3440 x 1369, ROI (968, 1013, 1504, 273). Direct inspection shows a cyan
control bar, slate needle, and white progress meter over blue scenery. No chat or
player identifiers appear in these crops. The journal repeatedly reports
"Bar Disappeared / Concluding..." with zero bar bounds while the needle is tracked.
Frame 160 SHA256: `0DFAA119DDC3CC6E1EEF8D8AE024F40A44F1DB2CA38FBB33BBB84D146C437D4E`.
Frame 172 SHA256: `4A491014D4AE0F9261CC7575294105F69DEEA7DBBB54B7689C5C12F0FABA78EB`.
Negative variants erase the needle or progress meter. The worker replay resizes
frame 160 to its test viewport and verifies reeling presses and a subsequent catch;
this is simulated input verification, not a new live game run.
# Crate workflow fixtures (2026-09-26)

Loss/reel regressions (September 27, evening): `reel_streak_ended.png`, `reel_losing_control.png`, and `reel_losing_control_dim.png` are the captured reel-only strips from frames 840, 820, and 826 of session `session_20260928_002026_018_9b31c04ab81a47dbbdc1148819dfa842`. Their viewport is 3440x1369 and capture region is (968,1013,1504,273). They contain reel controls, bait text and a streak-ended message, with no player names or chat. `Assets/catch_loss_prefix.png` and `Assets/catch_loss_suffix.png` are crops (449,87,319,40) and (877,87,180,40) from the streak-ended strip. Scaled variants are synthetic recognition checks, not multi-device acceptance.

`crate_reward_long_name.png` preserves only the reward region (2750,945,690,115) from frame 78 of local session `session_20260927_192851_103_2ae0389d2aac419c9ecd06082477b4ca` (3440x1369). The frame visibly says Opened Sparkling Big Electric Bait Crate despite an unconfirmed workflow outcome. Other pixels are black. Compact prefix/suffix templates crop (3070,994,58,24) and (3368,993,57,26). Synthetic aspect-ratio/scale variants are regression probes, not real-device acceptance evidence.

`crate_ui_14.png`, `crate_ui_15.png`, and `crate_ui_16.png` retain UI regions from
the matching frames of local passive demonstration
`session_20260918_210223_377_bf9e92419b4e4db79dbab0632e2fbb1e` (3440 x 1369).
Other pixels are blacked out. These show selected inventory, quantity 1, and an
unobstructed manually opened Quality Bait Crate reward respectively.

`crate_wrong-filter.png`, `crate_quantity-two.png`, `crate_quantity-blank.png`, and
`crate_fish-search.png` retain central UI regions from frames 9, 21, 33, and 5 of
`session_20260918_190519_705_1b604b6d7aeb4bcfac19dfcd326bd8da` (3424 x 1353).
The wrong-filter frame searches `crates`, which is deliberately NOT accepted as
empty inventory. These are regression examples, not automated live acceptance.

Current inventory fixtures preserve the UI band (1200,950,1020,419) on a 3440x1369 canvas. crate_inventory_current.png comes from the September 26 computer-control screenshot (title bar removed); crate_inventory_native.png comes from frame 5 of the local live-scan-attempt recording. Current header and search templates are native crops (1413,985,91,15) and (1725,1026,43,18). Other pixels are masked; these are two captures of the current layout, not independent resolution validation.

Current reward fixture crate_reward_current.png retains (3100,960,324,100) from frame 7 of artifacts/live-fix6 (3424x1353). Current reward templates crop Opened (3220,984,59,20) and Crate (3348,982,54,21). crate_selected_current.png retains (1200,950,1020,403) from frame 2 of artifacts/live-fix7. These regression fixtures come from live app runs on September 26; all other pixels are masked.

crate_reward_mutated.png and crate_reward_silver.png are masked reward-only regions from local September 27 crate retries (artifacts/crate-speed-live/frame_00000006.jpg and artifacts/crate-speed-live3/frame_00000007.jpg). crate-opened-mutated.png is the Opened text crop at (3143,983)-(3201,1006) from the first frame. Player/chat content is excluded. These cover transparent reward text over changing game scenery.

`aquarium_nav_missed_click.png` retains only the 460x70 top-center navigation strip from frame 1 of local session_20260927_043417_927_7a772cc4e6eb46d999fcdc6dfdd6c208 (3440x1369). Navigation was recognized and clicked once, but all six recorded frames remained in gameplay. The strip contains no player names or chat. The regression protects recognition while the engine test verifies that aquarium clicks no longer enable duplicate window-message input and wait for pointer settling.

`crate_inventory_dense.png` retains only the inventory band (1260,910)-(2160,1369) from frame 103 of session_20260927_043459_187_30a7045798db40ccb4a50622b79c5c5f (3440x1369). The release reported no recognizable crate despite many visible stacks. The rest of the image is black. This reproduces the missed dense white labels without retaining player names or chat.

Aquarium claim animation fixtures 2�8: cropped controls and balance from the user�s local session_20260927_044137_594_ff27fd8daa454fb4b4dd6632510edd41 recording. All other pixels masked; retain native 3440�1369 coordinates. Frames 2�3 contain unclaimed rewards; frames 4�8 show zero cash/XP over changing scenery and reward animations.

crate_inventory_79_stacks.png retains only (1250,890,940,390) from frame_00000005.jpg of session_20260927_190341_077_203d3077cd734b618d545c47ecaa7218 (3424x1353). Everything outside the inventory panel is black; player/chat content is excluded. Assets/Workflows/crate-item-dense.png is the Bait Crate label crop (1410,1231,54,15); crate-search-dense.png is the exact crate filter including caret and right padding (1722,950,56,23). Both retain a 1353-pixel reference height. Source evidence is preserved locally under artifacts/crate-recognition-20260927. Tests include wrong-filter rejection and scaled 1353/1080/1009-height variants.

- aquarium_stalled_controls.png: claim/balance and panel close regions from local session 20260928_233009 frame 38013. All other pixels blacked out, including player list and gameplay. Reproduces scenery-sensitive close recognition.

- hotbar_stall_24276.png and hotbar_stall_24277.png: bottom 342-pixel strips immediately before/after rod unequip in session 20260929_175752. Reproduce loss of hotbar geometry when its selection outline disappears.

- catch_ultrawide_3424.png and catch_ultrawide_3424_next.png: bottom 338 pixels of frames 72 and 74 from session_20260930_030756_983_e243a180f14148fbaf4b080f503144d1 (3424x1353 viewport). The player Pelagic Cod catch is visible but afkfix.2 reported Unknown. First image is cropped at y=1015; second is the original recorded hotbar capture. Player-name and chat regions are excluded. Reproduces unchanged glyph size between 1369- and 1353-pixel viewport heights.

- aquarium_red_label_overlap.png: only close-button and claim/balance rectangles from frame 140293 of session_20260930_123055_602_6e297351b60f49c99b091edcde7c6313, native 3440x1369. All other pixels are black. Reproduces red world-label interference behind the aquarium close X. Player-name/chat regions excluded.

reel_false_coral.png: unchanged gameplay track crop, frame 3230 from session_20260930_172914_139_97e4f1425344462daf2dbaa5d4035663, desktop origin (968,1013), 1504x273, viewport3440x1369. Retains coral and rod-description text; no player names or chat. Reproduces a bar-shaped scenery candidate with no fish needle.

aquarium_navigation_1920.png: top navigation only from user-supplied son's-PC screenshot codex-clipboard-d924607e-fa84-4c31-bfd6-222a6aa990b4.png, confirmed release v1.0.21. Actual image width1919; fixture height1032. Everything outside rectangle(790,0,340,65) is masked black to remove player information. Tests retain native pixels and pad to1080 as a second capture-height case.

## October24 source625 Seraphic latency

Original application crops copied byte-for-byte from session_20261024_221716_409_2c651cc4f2af4b6fa46d7685e1e41e54, build1.0.26-local.20261024.625+a274d18, viewport3440x1369,DPI96. User identified poor centering; Herculean Seraphic and Krill visible. Source session starts2026-10-24T22:17:16.4101847Z (17:17CDT). ThemesAutoCalibrate,profileStandard,AFKPerformance/recordingtrue,preview/adaptationfalse. Actual application crops were adaptive.

| Frame | Capture origin | Size | Monotonic capture-completion timestamp | Reviewed body X | Target X |
|---|---|---|---|---|---|
|150|917,920|1607x382|7225914798289|1165..2276|1720|
|158|686,825|2015x544|7225930322024|1032..2144|1655|
|315|917,920|1607x382|7226789166739|1087..2199|1689|

Frequency10000000. Body bounds were reviewed from the visible original shoulders/walls, target from the capsule axis; original raster/tilt permits the stated4px body/3px target test tolerance. No resizes, palette changes, padding or rotations. Frame158 and315 retained clear body, needle and meter despite app vision latency4889.66/3139.35ms. Original625 offline frame158 took5071.84ms without tracing. These three nonconsecutive observations test geometry/cost, not a chronological catch or Perfect award. Complete raw journals and additional surviving frames remain private in the main ignored artifacts directory. The independent flow recording lacks a completion summary after interruption; do not certify it as complete video. Tests: Seraphic625RecordingTests.OriginalSlowFramesKeepReviewedGeometryAndBoundedRepeatedCost.

## Webweaver638

Ported reviewed evidence from archive e583ded; originals remain in ignored
artifacts/webreaver-review-20261021. Session
session_20261022_003331_788_db8de98de7ae48ad970e5dbb02fa1de9,
build1.0.26+4b35889c3dd6e379ad1f90763489d5389fdff0fa,
viewport3440x1369,DPI96,AutoCalibrate/Standard (profile does not identify rod).
All five webweaver PNGs are unchanged1760x569 crops at840,800. No transformations
were made when porting. Native reviewed body left/right-exclusive and target:
21=1354..1807/1611;24=1159..1612/1317;29=1481..1934/1724 (2px tolerance).
Frame16 has a currently observed marker1534 and meter but a hidden body endpoint;
it must not publish a bar. Frame25 visibly contains a player Haddock catch and a
separate Extra Webweaver Spider reward, with no live reel.

Original relative frame times (ms):16=0,21=5219.2672,24=8284.8082,
25=9369.2784,29=13675.6749. The worker uses21->24->25->29 with unchanged relative
differences. Sample holds at70/120ms and neutral35 padding outside retained pixels
are synthetic. They do not establish instantaneous acceleration, continuous
centering or Perfect. No pixels outside this retained ROI are represented as
known gameplay. The separate flow-video timeline is reference-only, not an added
recorded attempt or fixture in this candidate.

Six Assets/ReelShapes references are inherited unchanged from the same reviewed
archive. Pointed patch: frame21-relative754,220,34x126; left cap509,241,94x90;
right cap878,241,96x90. Each has an original grayscale reference and a stable edge
mask. These are local UI reference coordinates, not desktop detection positions.
Nomination requires original current tips, cap/shoulder evidence and an independent
meter. Ornamental ridges do not establish full TrackBounds.

regular_914.png,boat_catch_25.png,styx_6376.png are unchanged inherited archive
negatives for this pointed family. The regular914 source viewport is3440x1369,
crop origin968,1013; the needle erasure1105,80,40x140 is synthetic. Resizes to
720/1080/1369/2160 and grayscale preserve that absence. Boat/Styx source session
metadata is not duplicated in this port; archive e583ded retains its provenance.
Those images only assert that the pointed reader rejects other structures; they
do not certify baseline boat safety, Styx steering, or new ownership of missing
original metadata. File hashes are pinned in RegressionCatalog.json.

Tests: WebweaverRecordingTests, FishingEngineReplayTests.PointedLayoutAcquiresOutsideLegacyCropAndKeepsGuardedInput,
FishingEngineReplayTests.PointedRecordedOrderConfirmsPlayerCatchAndReentersNextReel,
and ReelTimingInstrumentationTests. Repeated benchmark clones are fresh image
observations, not additional game attempts. No personal recordings ship.

The returning-marker regression translates the same frame21 to origin840,625
(-175px vertically), erases only the marker rectangle744,214,52x142, and exercises
four fresh original observations then four bar-only observations. Missing stays
missing. The next measured capture must retain the original marker reference
extent754,220,34x126; restoring the original pixels must reacquire the unchanged
body1354..1807 and target1611. Padding outside the retained crop is neutral35,
not known gameplay. This is a synthetic geometry/reacquisition test, not a new
attempt or measured acceleration. The original failing crop849..1286 and red TRX
remain in returning-marker-red; no coordinate or timing expectation was loosened.

## November 2 reel exit and catch cooldown

`nov02/sequence.json` records original source session, frame ID, monotonic timestamp
(10,000,000 ticks/second), viewport, crop coordinates, and SHA256 for every PNG.
The renamed PNGs are byte-identical to the local recordings. They are required
fixtures: missing files or changed hashes fail the tests. These gameplay fixtures
are test inputs only and are excluded from the application package.

The `oath` sequence is from `session_20261103_021009_646_7b18ee3bfb6141a7832be94b49d453ca`
(November 2, 8:10 PM Central). Frame 176 shows the reel entrance animation with its
meter below the normal capture band. Frames 177–212 show the continuing reel;
the live app incorrectly transitioned to PostCatch at 198 and recorded Unknown
at 212. Frame 194 has a pink body at approximately 1509–1937 and marker 1720;
frame 208 has an olive body at approximately 1056–1588 and marker 1720. Tests allow
10px boundary tolerance and 4px marker tolerance. Frame 201 has a dark effect
crossing the marker and meter and a low-contrast control boundary; current
fish+meter evidence must preserve the reel even when body geometry is unavailable.

The `catch` sequence is from `session_20261103_021658_192_5359b16c59ee416faf6145c6312a2393`
(November 2, 8:16 PM Central). Full context includes the camera change that
triggered scene recovery during catch verification. Frame 99 visibly shows a
Clownfish player catch although the recorded summary reported zero catches.
`Assets/catch_prefix_sand.png` is the unscaled 246x32 prefix at full-frame
coordinate 1414,1113 in frame 99. The caption test excludes 99 and requires two
consecutive other recorded frames to match; active-reel frames must not match.
The existing 0.78 matching threshold remains unchanged.

The worker replay advances by original timestamps, independent of worker state.
All recorded full-context frames from the catch session are included, including
frames 11 and 12 during camera-baseline learning.
It holds sparse saved pixels until the next recording and retains the previous
full context outside subsequent ROIs. Those holds are synthetic; no missing
intermediate gameplay or closed-loop physics is claimed. The catch is replayed
at 20ms and 70ms capture costs and must count exactly once, return to Casting,
and stop with all inputs released. The active-reel sequence must never enter
PostCatch or recast after entering Reeling. This is regression evidence, not a
replacement for live validation.

`November02DelayedCatchDuringSceneChangeFinishesVerificationBeforeRecovery`
separately tests the timing boundary: full recorded frames 74 and 99 supply the
reel and catch pixels, synthetic landmark textures change at 5s, the reel
disappears at 10s, and the caption appears at 11.2s. The 1.2s empty transition
and scene textures are explicitly synthetic. Removing only the PostCatch scene
guard makes this worker test report zero catches; restoring it must count one
and resume Casting. The unmodified-timeline tests alone did not expose removal
of that guard after the detector fixes, so this boundary test is required too.

The `nov04-reel` fixtures are unmodified 1504 × 273 track crops from the
November 4 evening run of `1.0.30-nov04fix`. The `blade` frames came from
the 00:39:18 UTC session on November 5 and the `oath` frames from 00:39:57
UTC. The filename suffix is the recorder frame ID. The sequence tests check
the visible fish and both bar ends against annotated absolute coordinates
with the original capture offset (968, 1013). The worker tests also check the
actual held input on the misleading scenery and slash frames.

`aquarium_nov04_96.png` and `aquarium_nov04_99.png` are unmodified
3440 × 1369 frames from
`session_20261105_033210_179_4f1b81e3291440b59f709e8a17c2a960`.
The Claim lettering is enclosed by a border of the same color. Both frames
show an unclaimed 545.2K C$ and 30.5K XP balance. Tests require the click
to land inside the visible Claim button and reject the uncleared balance.
The workflow test switches to the existing independent cleared-balance
capture only after a claim click, then removes the panel only after a
close click. Its failure variant retains the original unclaimed balance.
The empty-outline negative masks only the lettering in the recorded image.

`shake_companion_18.png` and `shake_companion_26.png` are unmodified
3440 × 1369 frames from
`session_20261105_034628_686_6131ee49851544d2badbfeb03549cba3`.
They show a Shake button near (2616, 475) while a companion reward caption
was incorrectly classified as a reel. The reviewed prefix template
`Assets/companion_catch_prefix.png` is the rectangle (1265, 1113, 168, 31)
from frame 1 of the later 03:46:36 UTC session. Neither test image supplied
the template. The worker test supplies a synthetic equipped hotbar while
retaining the recorded game view and verifies the actual Shake click.

`idle_stats_18.png`, `idle_stats_84.png`, and `idle_stats_111.png` are
unmodified 3440 × 1369 full frames from
`session_20261105_050025_082_c0c29ec171e5490ba040554162a0a6eb`.
The user reported the first cast never happened. Rod-stat lettering below the
idle avatar supplied false paired meter edges while water supplied a false
needle. Tests require both full-context and track detection to reject a reel.
The worker replays frame 18 unchanged, including its equipped hotbar, and must
dispatch an actual 721ms cast hold/release then reach Luring, with dynamic
release both enabled and disabled. No live game response is simulated.

## November 5 overnight acceptance regressions

`overnight-nov05/frame_*.png` are unmodified copies from session
`session_20261105_051105_847_8de46ee3cd9646dbb4c1ae614f096225`, running
`1.0.30-nov04stability`. Frames68679,122050,122060,174184,174219,200836,
200874,213756,213799,226397,226432 are full3440x1369 context captures;
122054-122059 and122061-122062 are1504x273 track captures at(968,1013).
The corresponding timestamped logs and process/build manifests are preserved
under artifacts/overnight-nov04. The stationary needle annotation is1720 +/-8px
across122050-122062; this is independent of the recorded detector output.
Player banners213756,226397,226432,174219 are positive catches;200836 is a
companion-only banner and213799 is idle. Navigation68679 is an earlier held-out
night capture. See docs/REGRESSION-2026-11-05.md for sequence construction,
red/green evidence, and limits. No fixture alone establishes live acceptance.

## November 6 Duskwire

`duskwire-nov06/frame_*.png` are fifteen unmodified3440x1369 full frames from
`session_20261106_152812_841_3f5b95cef5364fa1b6b9cb5516297d7c`, build
`1.0.30-nov05reelrecovery`. The user explicitly identified this9:28AM recording
as Duskwire. `provenance.json` records source frame IDs, timestamps and SHA256.
Ten frames show its black/gradient body and white capsule;1/11/53/69/80 are
idle or vanished-reel negatives. Pixel annotations are independent of recorded
telemetry.720/1080 variants are generated scaling checks, not separate captures.
Component-removal tests copy idle pixels over one control in memory; they are
explicit controlled negatives. No recorded player catch succeeded in this clip.

## November 6 Duskwire pool failure

Three unmodified3440x1369 frames768/769/770 from session
`session_20261106_163043_380_b7282b2309f042b59f2b63895d55750f`
are saved in `duskwire-pool-nov06`. Frames768/769 show a70px body while
the installed macro remained Luring;770 shows the reel gone. Hashes and
timestamps are in provenance.json. Earlier pool attempt reel images expired,
so its identical cause is not independently proven. Tests check measured
geometry, disappearance and real worker entry/input. Scaled variants are
synthetic resolution checks.

## November 6 Megalodon pool

`duskwire-megalodon-nov06` contains ten unchanged frames from session
`session_20261106_164941_702_ca49fb7d1e8f41c99e499113dced1dac`, running
the original Duskwire build. It shows an ongoing reel at a Megalodon pool,
while the macro repeatedly concluded and re-entered it.1507/1536/1555/1580/
1597/1617 are full3440x1369.1566/1620 are1504px active track captures at
(968,1013);1574 is3440x342 at(0,1027), captured during PostCatch.1821 is
unavailable gameplay. Dimensions, actual offsets, timestamps and SHA256 are
in provenance.json. Eight geometry cases use manual pixel annotations;
the worker sequence uses these full frames at controlled700ms intervals,
not a continuous live clip or proof of a completed Megalodon catch.

`duskwire-live-failures-nov07`: four unchanged November 7 failure originals.
Frame 226511 preserves the short capture that cuts off the meter while retaining
the bar/marker; 226508 has no reel, 226524 includes the shifted meter, and 143238
shows a bar far left of the fish before loss. Exact sessions, SHA256, regions
and independently reviewed coordinates are in its provenance.json. Worker
replay positions a two-second clipped interval at entry and after twenty seconds,
and repeats an unresponsive image to test recovery. These controlled scenarios
do not establish delivered live input or an Apex catch.

`duskwire-dual-meter-nov07`: six unchanged full frames from the reported Greater
White Shark failure on November7. At35.0062188seconds, no accepted progress
had been recorded and the macro released input for recovery. Independent RGB
annotations locate the upper fill at x1346 and row1265, growing170..444px.
The saturated dark red left end was excluded by the old low-saturation mask.
The replay uses original timestamps and a deliberate1.6x slow playback to
exercise64seconds of continued progress; a frozen original still times out.
All sources, regions and hashes are in provenance.json. This is controlled
replay evidence, not a reconstructed continuous catch or Apex acceptance.

`random-rod`: reel-region crops at (968, 1013) on a 3440×1369 viewport.
Frames 26, 28, 40, 45, 54, 59 and 62 are from
`session_20261116_024836_363_9d610db806794f3dba6885f2ef82a82a`. They cover
entry, the black marker crossing an arrow, the dark red bar at the left stop,
and the reel leaving the screen. The binary right-arrow reference comes from
frame 28. Frame 324 is a wider, single-arrow bar from
`session_20261116_022519_210_ed117f18e7da462a87a2d89bafe89e84`.
Frames 405, 436 and 440 are narrow-bar failure crops (~201–202 px bar width) from
`session_20261126_184201_095_75285db74660450f8ba5adadee90e08f` (white bar with
centered marker, white bar with marker on right edge, and dark-red escaped bar).
Auto detection measured both the fish and the bar on every frame from 26
through 59 of the last reel. Frames 23–25 and 60–64 did not report a live reel.

`ruinous_hotbar.png` shows the equipped rod in the November 16 dragon session
`session_20261116_170635_354_4faa9b2b8a7448f2a04a3502bd658c57`. It is the
720 × 90 crop at (1360, 1279) in viewport coordinates from frame 744. The
reference `Assets/ruinous_hotbar_label.png` is the 44 × 11 crop at
(1423, 1335) from frame 735 of the same recording.
## Appraisal captures, November 16, 2026

The appraisal PNGs are cropped from the user's local Moosewood Appraiser session, with permission to test paid re-appraisals. Small-window references use an 800 × 600 client. Maximized references use a 3440 × 1369 client.

- appraisal-held and appraisal-choice record plain Driftwood and the repeat dialogue.
- appraisal-hexed-held records the equipped Hexed item before a paid roll removed the mutation.
- appraisal-cash and appraisal-cash-*-large record the cash counter around paid rolls.
- appraisal-held-large and appraisal-choice-large record the maximized layout.
- appraisal-poisoned-held records the winning Poisoned Driftwood under overlapping NPC dialogue.

Assets/Workflows/appraise-*.png contains text crops from these observations. The Poisoned reference was captured again after closing the NPC dialogue. The full desktop images are excluded from the release source.

`wishkeeper`: Santa's Wishkeeper reel-region crops at (968, 1013) on a
3440×1369 viewport, frames 86, 100, 113, 118, 124, 131, 145 and 148 of
`session_20261217_174613_857_719285f7f856415d85c17fe4297b76d2`. They cover the
bar at the left stop, the bar moving under its snow cap, the marker over the
bar and the reel sliding away (148). The installed reader found no bar on
frames 72–147 of this attempt and ended it Unknown. The new reader measures
the bar and marker on every retained frame from 86 through 147.

`bright-meter`: reel-region crops at (968, 1013) on a 3440×1369 viewport from
2026-12-19: frames 1800, 1850 and 1890 of
`session_20261219_162425_789_b1d72f0e168a4f0b8c6cbca132fe5b2e` and frames 2318,
2380 and 3000 of `session_20261219_162911_626_bafa92bf618d46799e7a69ee8c25bb36`
(an Olympian Devil fight and a later plain reel). The bright snow/haze backdrop
around the progress meter reads V 200–215, so the installed 210+ white mask
merged it with the fill and no progress was measured; 10 of 12 reels in the
first session ended Unknown or hit the stall timeout. Expected fill widths are the
240+ white run measured on each crop.
### Ruinous Oath slash VFX occlusion (`ruinous-slash/`)
`ruinous-slash/frame_00040340.png` and `ruinous-slash/frame_00040344.png` are unmodified recorded central track crops at `(968, 1013, 1504, 273)` on a `3440×1369` viewport from `session_20261205_160319_953_05ee0e96b5b545eb96e2baa1779468c4` (11:19 AM local time). Both frames capture the shrunk 208 px red Ruinous Oath control bar being bisected by a dark slash VFX while the progress meter remains visible (`BarWidth` ~208 px; `FishX` occluded).
- `frame_00040340.png` SHA256: `E2E62E650354738EB499D30F2C24AD7918847D4C7E2F819FF25D18036E71DF10`
- `frame_00040344.png` SHA256: `AA3E6F03561E8EFCA959B28BE91A82ACCA9A58C18A7A619F72680A4C174625B0`

### Oppressor (`oppressor/`)
Crops at `(968, 1027, 1504, 259)` on a `3440x1369` viewport, frames 235, 236, 238, 252, 264, 344, 345, 346, 348, 349 and 350 of `session_20261224_174828_324_a3d5d3bb36ad40768f8bcf9c7425de08`. They cover the neck sliding in and out, the still start of a reel, a slash over the blade, the parry reticle open, nearly closed and glowing, the spiked ball, the red stun after a missed parry, and the catch text.

Frames 299, 380, 388, 391, 394, 396, 397, 398, 399, 401, 402, 418, 438, 440, 446 and 448 use the same crop from `session_20261224_193724_705_21bbc4f49bb74efc83304441e92d9bad` (build 1316fc6). They cover the reel lost to an unpressed parry, with the bar drawn dark while the fish is outside it, the reel over bright water, a second landing spot, a stunned red reel (299), and frames without a reel. `parry_*` 355, 358, 420, 424, 429 and 431 are the same crop from `session_20261224_195447_569` (build 19ff743): the reticle over either end of the bar, and the ball's hit after a live parry (431).

`halibut`: Halibut Harpoon reel-region crops at (968, 1013) on a 3440×1369
viewport from 2026-12-24. `frame_*` are frames 17, 26, 28, 33 and 47 of
`session_20261224_200844_904_bb2751649e784d13b786f4533041ba10` (PNG source).
`play_*` are frames 8 and 40 of
`session_20261224_200751_367_bfd6bca8e35b4888b8f64defa4c4673b` (JPEG source).
They cover the "!" disc bright and dim, the harpoons landing, a red slash over
the marker, a burning progress fill and the marker outside the bar.
`slash_00000415`, `slash_00000417` and `landing_00000433` are the same crop of
`session_20261228_050628`, `slash_00002846` and `slash_00002847` of
`session_20261228_045142` (both 3440×1369, PNG): blue and red slashes over the
marker, and a harpoon landing beside it. No player names or chat. The gun's
buttons are drawn from measured colors in `HalibutHarpoonTests` because its
recorded frames show chat and player names.

### Crate summary (`crate_summary_*.png`)
From Garret's 13-stack run, `session_20261224_201355_470_63962ebd70274850a15e734aa68b0e44` (3440x1369, JPEG frames).
`two`, `bait`, `money` and `cosmetic` are the reward rows (2824,930,616,130) of frames 10, 14, 24 and 44, with the game's
own changelog buttons behind them. `prompt` is the dialog question (1570,600,300,34) of frame 46. No player names or chat.

`overlap_long` (3090,805,350,255), `overlap_mixed` (3090,890,350,160) and `overlap_heading` (3090,965,350,85) are frames 94, 36
and 43 of the 23-stack run `session_20261224_212849_936_c483248af4944ef9bb05710331f799aa`: rewards drawn over the text and
buttons of the game's event window. No player names or chat.

## Covered Shake button, 2026-12-24

`shake_covered.png` is an unmodified 260x200 crop at (1720, 900) of a 3440x1369 live
luring frame (`session_20261224_201736`, frame 706). A caught-fish popup hides all of the
word except "KE". It holds no chat or player names.

`cast-meter`: tight crops around the cast power meter on a 3440×1369 viewport, 2026-12-24.
`water-*` from `session_20261224_195447_569` (frames 312, 381), `dusk-*` from `session_20261224_200324_622`
(180, 181; the second was taken 81 ms after release, so the meter had stopped), `sand-*` from
`session_20261224_174828_324` (321, 322) and `zoomed-out-*` from `session_20261224_180304_581`
(44101, 44103). The previous reader returned 100, 81, 100, 100, 69, 60, nothing and nothing for them.

`doom_control_195.png`, `doom_control_214.png`, `doom_control_300.png` and `doom_control_335.png` are unchanged reel crops (frames 195, 214, 300, 335) from Doomsekkar session `session_20261224_200324_622_c4bd9bea6236445aa4a685fbf6db9872`, viewport 3440 x 1369, crop origin (968,1013), 1504 x 273. They hold only the reel track and progress meter. The rod has a high Control stat, so its bar is about 1030 px wide; pumpkin bombs cover parts of the bar, its right end runs past the capture, and in frame 300 the bar is dimmed because the fish is outside it. One session and PC, not independent validation.

## Hotbar on snow, 2026-12-25

`hotbar-snow`: 640x73 crops at (640, 936) of a 1920x1009 viewport. `bag-selected` is frame 1 of
`session_20261225_033937_788`, `bag-selected-rod-colored` is the 3.8 s frame of `session_20261225_033843_370`,
`rod-selected` is the 6.6 s frame of the first session. The rod check called slot 9 selected in all three.

### Noiseform (`noiseform/`)
Unmodified crops at `(406, 746, 1108, 202)` of a 1920x1009 window, frames 104, 146, 152, 155, 157, 166 and 173 of
`session_20261225_033633_977_392ef2065b514d0cb5aa0804a272dcd0` (v1.0.36-preview.1, PNG frames). They cover the bar under and
away from the marker, a slash along the marker, the three zones, the bar after a wrong zone, and (104) a snowflake over dark
clothing that was read as a reel. No player names or chat. The announcement over the middle of the window is drawn from measured
colors in `NoiseformTests`, because its only recorded frame shows a player name. One reel on one PC, not independent validation.

`never-after`: unchanged reel captures at (406, 746), 1108 x 202, on a 1920 x 1009 viewport:
frames 16, 24, 42, 46, 47, 50, 56 and 60 of `session_20261225_033740_933_0f48c0575ad84e8faef08b029683d950`,
Nate's Blade with the Never After skin. Frame 16 is the scenery before the reel. The installed
v1.0.36-preview.1 read no correct bar on any of them. They hold no chat or player names.
One reel on one PC, not independent validation.

`fabulous` and `lemonade-serenade`: unchanged reel crops at (406, 746), 1108x202, on a 1920x1009 viewport, from
`session_20261225_033544_245_32d6cfcce88f4ae6b46b8ccc9ec93e8f` and `session_20261225_033821_599_c431f8ca9ca54b0da54832f8f9b5349d`
(PNG source). They cover the lit and dimmed Fabulous bar, a slash over the marker and the meter, the Lemonade Serenade
marker over the end of its bar and outside it, and one frame of each without a reel. No player names or chat.


### Crate rewards in daylight (`crate_summary_sand`, `_two_fish`, `_money_day`, `_long_list`)
Unchanged crops of the reward rows only, from Garret's 305-stack run,
`session_20261228_014116_966_7facc5a71d7a43bb87a181f24a52deaa` (3424x1353, JPEG frames): frames 303 at (3104,832),
156 at (3104,916), 223 at (3104,976) and 160 at (3184,518). No player names or chat. One run on one PC, not independent validation.

### Selected crates (`crate_selected_limited`, `_limited_white`, `_quality`, `_common`)
Unchanged 660x300 crops of the inventory panel only (JPEG frames). From `session_20261228_044312_410_b08fefd85f57467682d3fc3f4b0a1bb5`
(3440x1369) at (1390,915): frames 219, 215 and 37. From `session_20261227_032143_979_1e42ea816d9648b9a53fe2fef38c9c9c`
(3424x1353) at (1382,895): frame 212. No player names or chat.

### Crate rewards over snow (`crate_summary_snow`, `_moving`)

Reward rows only, cut at x 3090 (350 wide) from y 535 and y 560 down to 1040 of frames 119 and 135 of local session
`session_20261228_044312_410_b08fefd85f57467682d3fc3f4b0a1bb5` (3440x1369, JPEG). No chat or player names. The expected items were read by eye.

### Holiday and Shady crate rewards (`crate_summary_holiday_three`, `_holiday_two`, `_gingerbread`, `_barnacle`, `_shady_list`, `_shady_money`, `_dim_baits`)

Unchanged crops of the reward rows only, from local session `session_20261228_192442_597_3e8b7edb70bf4b5399026b5e13ad1922` (3440x1369, JPEG):
frames 42, 9, 16, 101, 97, 58 and 115, each at the place that its test gives. No chat or player names. The expected items were read by eye.

`fallen-divinity`: Fallen Divinity (angel form) on a 3424x1353 viewport, from `session_20261227_052116_286_4eae536d4f0b4a71b8d9bc580aa77326`
(PNG source). Frames 49, 62 and 69 are unchanged reel captures at (968, 1001), 1488x270. Frames 36, 42, 53, 58, 67 and 73 are
crops of full frames at the same corner, 1488x332, so that they include the meter. Frame 36 is the reel about to slide in.
They cover the sword over both ends of the bar and a feather's ring over the bar. No player names or chat.
One reel on one PC, not independent validation.
`slash-267`, `slash-331` and `fire-359` are frames 267, 331 and 359 of `session_20261228_013940_080_32bc65f5afe54093ba0134a9d0863507`,
`burst-1544` is frame 1544 of `session_20261228_012936_193_af5113ccab754cca9b6a704184c386cb`, all 1488x327 at the same corner:
Empyrean slashes over the sword, fire on the meter, and a feather bursting on the sword. No player names or chat.
`devil-20`, `devil-28`, `devil-30`, `devil-slash-35` and `devil-37` are frames of `session_20261228_021914_870_8e46be1a78984342b5f14b54230ca8ba`,
the rod's devil form, at the same corner: 28 and 35 unchanged 1488x270 captures, the others 1488x327 crops of full frames with the meter.
`slash-upright-182` is frame 182 of `session_20261228_020425_442_5adfad4a81904f638ae7e5b006010110`, `slash-upright-138` frame 138 of
`session_20261228_021831_241_8b5510e1659244f5a220dace1e11b884`: upright slashes in the angel form. No player names or chat.

`wishkeeper-plain`: Santa's Wishkeeper with the plain red bar (no magenta or
blue tint), reel-region crops at (968, 1013) on a 3440×1369 viewport. `a_*`
are frames 441, 451, 469 and 487 of
`session_20261228_203637_429_6edba18e7d8846dc8d5cffd79901eb61` and `b_*` are
frames 99, 143 and 165 of
`session_20261228_203805_237_b60db94e791246408d90f7cdc68c883d`. Build
1.0.37-TEST-all-fixes-0cc3589 read the bar in none of these sessions' saved
frames because it required the blue edge. Of the 75 saved band frames from
both sessions, the new reader misses two: one where a glow burst hides the
marker and one where fire covers its upper half.
`a_00000491` (a gold burst hides the marker) and `b_00000166` (fire covers the
marker's upper half) come from the same two sessions. They test that the bar
keeps being read in the last marker's rows while the marker is hidden.

`openable_workshop_presents.png`: the inventory panel (662 x 374) of a screenshot
Garret took on December 28, 2026, with 36 stacks found by "workshop present".
The hotbar, side menus and scenery around it are left out. No player names or chat.
Tests place it in the middle of a window and derive the other sizes from it.
`openable_holiday_scrolled.png` is the same part of a screenshot from December 29,
2026: "holiday present" found 28 stacks, and the list was scrolled down.

`reel-effects`: 1504x273 crops at (968, 1013) of frames from Garret's clips of fights that ended as "No result seen" on
December 29 and 30, 2026, on a 3440x1369 viewport, recorded by build 1.0.37-TEST-open-items-missed-fish-f046ab2.
Each clip is named after its local time (`incident_20261229_162716_...`):
`fairylight-clear` frame 27028 and `fairylight-gold` 27041 of 162716, `fairylight-dim-gold` 27169 of 162735,
`fairylight-dim-green` 30390 of 163536, `fairylight-fire` 31963 of 163943, `fairylight-dim-red` 34590 of 164559,
`blade-clear` 1989 of 170523, `blade-fire` 371 of 170136, `blade-slash` 1005 of 20261230_020552 and
`announcement` 4856 of 173257. In `fairylight-gold`, `fairylight-dim-gold`, `fairylight-dim-green` and `blade-slash` the
recorder kept rows 1027 and below, so the 14 rows above repeat the first one. Other window sizes are resized from these.
Only the reel and the game's own announcement. No player names or chat.
