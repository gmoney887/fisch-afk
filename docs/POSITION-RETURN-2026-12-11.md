# Position loss detection and return-to-spot (2026-12-11)

Status: **implemented, not built or tested on Windows, not accepted live.** Written in a Linux
container without a .NET SDK; nothing here has been compiled. Return-to-spot is **off by default**.

## What already existed

`FishingViewGuard` + `FishingViewSafety` detect a persistent change of the fishing view and pause
for a 60 s cooldown. The guard relearns its landmarks after every confirmed catch, so it cannot
see slow drift that happens across catches, and nothing ever moved the character back.

## What this adds

| Piece | File | Role |
|---|---|---|
| Saved spot | `Vision/HomeSpotAnchor.cs` | Up to 8 textured landmark tiles (avatar, top menu, quest column and hotbar band excluded) saved from the first stable view after a confirmed catch. Kept for the whole Start; its images are refreshed for day/night and weather only while the view matches within 0.008 of height, and always keep their original positions so slow drift cannot drag the saved spot along. `Measure` finds where the landmarks are now (template match, ±24% of height, FOV zoom 0.80–1.20) and reports the consensus offset of at least half of them: `Home` (≤ 0.025 of height), `Displaced` (dx, dy) or `Unrecognized`. |
| Return policy | `Core/PositionReturn.cs` | `PositionReturnPlanner`: closed-loop W/A/S/D taps. First direction guessed from the offset, every tap re-measured after a 400 ms settle; a tap that does not reduce the offset by ≥ 0.006 is undone with the opposite key. Taps halve (160 → 80 → 50 ms) when no direction helps. Bounded: 16 taps, 3 s total key-down, 2 attempts between confirmed catches. Success needs two agreeing `Home` frames. `Unrecognized` gets **no** input. `PositionDriftMonitor`: two consecutive post-catch readings displaced by ≥ 0.05 before acting on drift. |
| Engine wiring | `Core/FishingEngine.cs` | (1) After each confirmed catch, once the view is stable: save/refresh the spot or record `position-drift`. (2) Drift confirmed while Casting/Luring → return. (3) `FishingViewSafety` change → return before the existing cooldown. A successful return relearns the view guard and allows one bounded fishing cycle via the existing `WaitForFishingRetry`; otherwise the existing 60 s cooldown runs unchanged. |
| Setting | `Core/Settings.cs` | `EnableReturnToSpot` (default `false`, JSON only, no UI yet). When off, only evidence is recorded: no settle delay, extra capture or input. |

Recorder events: `position-home-saved`, `position-drift`, `position-return` (reason, result,
start/final reading, taps, ms, per-step log). All outcomes are `Unknown`; only a later confirmed
catch (`position-revalidated`) counts as success.

## Known limits

- Image offset is not world position. The direction guess assumes the camera keeps its yaw;
  verification and undo cover a wrong guess, but rotation or a moving boat is untested.
- Recovery from water onto a boat may need a jump; none is attempted.
- Death/respawn/teleport: the saved spot is unrecognized, so nothing moves (by design).
- A single remembered spot per Start; no saved spots across sessions.

## Needs Windows verification

1. `dotnet build FischMacroCS.slnx -c Release` and `dotnet test` — new `PositionReturnTests`
   (planner policy, consensus, synthetic-scenery anchor) plus the full suite. The existing worker
   scenarios assert no W/A/S/D/Space edges; they should still pass because the setting is off.
2. Live, setting off: confirm `position-home-saved` appears after the first catch and that
   `position-drift`/`position-return` readings stay `Home` during normal fishing (no false drift
   from catch animations, day/night, other players).
3. Live, setting on, in an agreed trial: step a few studs off the spot by hand while the macro
   waits, then check that the return lines the view back up and a catch follows. Repeat on a boat
   and on shore, and once from the water.
4. Check that Stop during a return releases the held key immediately.
