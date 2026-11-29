# v0.5.0 review3 playtest review (29 November 2026, Claude)

Played build: review3, `e76f913`, startup module `5569b276-dd11-441d-84e7-18459af36c4c` (the header of the supplied
`Log.txt`). The logs are private and not committed; their SHA-256 values are in the
[checks receipt](competence/REVIEW3_PLAYTEST_CHECKS.json).

## What the log shows

- **Fights:** 8. Fights 1–3 and 8 are turn-based, fights 4–7 are real time.
- **Commands:** 592 issued (591 in fights), each with an end row. 478 succeeded, 48 were interrupted after acting, 63 were interrupted
  before acting, and 3 failed after acting.
- **Errors:** no AI Control exception. The `[WrathPatches] [Error]` rows belong to another mod, about the Isekai and
  Runes blueprints.
- **Deaths:** Seelah (turn-based fight 2, drained by a Corpulent Spectre) and Wenduag (fight 8, a 21-damage hit from a
  Poisonous Shambling Mound at 65 % HP). Neither traces to a wrong AI Control choice in the log.
- **Seen working (new in Batches 5–7D):**
  - Orvath drank Greater Restoration while drained 4 of 10 levels (7D).
  - Tuvel drank Death Ward in real-time fight 5 (7D).
  - Three full attacks took a sideways 5-foot step to clear sight (`+5ft(sight)`, 7C).
  - Grapple concentration and release rows appear (7A).

## Findings and fixes

### 1. Party toggles never started (both modes, Batch 6 regression)

100 refusals read `could not be issued (not linked to a summoner)`:

| Character | Toggle | Refusals |
|---|---|---|
| Tuvel | Guarded Stance | 22 |
| Wenduag | Griffon Aspect | 18 |
| Tuvel | Song of Strength | 13 |
| Camellia, Tuvel | Inspired Rage | 13 |
| Tuvel | Battle Prowess | 3 |
| Orvath | Entangling Infusion | 1 |

Some of these rows are logged once per attempt and some once per toggle.

- **Cause:** Batch 6 (MOD-02) added `SummonControl.ShouldDriveForIssue` to the toggle, infusion and Shifter's Fury routes
  for every unit. That check is the summon-control authority: for a party member it always answers "not linked to a
  summoner". `CommandDispatcher.Run` calls it only for ordinary summons.
- **Cost:** each refused toggle made the unit decide again. Tuvel's slowest decisions (750–1,150 ms) were toggles that
  were then refused.
- **Fix:** `SummonControl.AllowsIssue` gates ordinary summons only, and the three routes call it.
- **Check:** a new ProfileAudit check (`AUDIT-V050`, "MOD-02 review3") requires the routes to use it and not the bare
  summon check. It fails on review3's code.

### 2. Turn-based: player orders for AI-driven characters are ignored (author request)

The author did not like the SAFE-01 rule that a player order, once acted, yields the rest of the turn. Fight 1 shows it:
`Herald of the Eighth Step: player command acted (UnitMoveTo) - yielding rest of turn to player`.

- **Change:** turn-based, a player order for a character AI Control drives is not run. The new
  `TurnBasedPlayerOrderPatch` is a prefix on `UnitCommands.Run`. It drops the command before the game runs it:
  - ground, unit and object clicks (the game sets `CreatedByPlayer` before `Run`);
  - a selected ability's target click (marked by the existing `ClickWithSelectedAbilityHandler.CreateCommand` postfix);
  - a self-targeted spell, ability or item clicked on the action bar (inside the existing `OnClick` scope).
- **Logging:** each ignored order is logged once per character, round and command type:
  `[TBController] X: player order ignored (...)`.
- **Left untouched:**
  - The game's simulated clicks (`PointerController.SimulatingClick`, the turn-based cursor's path and action preview).
    They run in a temporary command set and order nothing.
  - Every command AI Control or the game issues.
  - Characters whose AI is off, or with turn-based control off (`CustomBrainPatch.DrivesInTurnBased`, the same gates as
    the turn driver).
  - Toggles switched from the action bar: these are not commands. "Respect player toggles" still decides them.
- **Removed:** the yield (`CombatMemory.YieldTurnToPlayer`, `IsTurnYieldedToPlayer`, `TurnMemory.YieldedToPlayer`,
  `PlayerOrderRules.ShouldYieldTurn`). A player command that was already running, issued before the fight went
  turn-based or before AI Control took the character, is still waited for, and the turn is not auto-ended over it.
- **Real time:** unchanged (SAFE-01: AI Control stands aside during a player order and for one decision interval after).

## Not changed

- **Performance:** 61 slow decisions, the slowest 1,154 ms (Tuvel, a refused toggle). The fix above removes the
  repeated refused decisions; the rest is as in review2 (ability scoring, memory clean-ups).
- **63 commands interrupted before acting:** as in earlier builds; no single cause stands out in this log.

## Replay (review4)

1. **Turn-based:** during an AI-driven character's turn, click the ground, an enemy and an action-bar spell for it.
   Nothing should happen. The log shows `player order ignored`, and the AI's own command keeps running.
2. **Turn-based:** switch that character's AI off and repeat. The orders should run.
3. **Both modes:** a bard or skald (Inspired Rage, Song of Strength), Tuvel's Guarded Stance, Wenduag's Griffon Aspect
   and Orvath's infusions should start again. No `not linked to a summoner` refusal should appear.
4. **Real time:** a player order is still left to run, and AI Control resumes about one decision interval after it ends.

Package: `test-builds/AI-Control-FACC-v0.5.0-dev-review4-15d698e-UMM-test.zip`, MVID
`7326c355-7004-4d81-83d9-86775afffeae`, UMM 0.5.0, unplayed.
