# Playtest v0.6.0 Review and v0.6.0 Review2 Fixes (4 December 2026)

## Playtest Inputs

Google Drive folder [`Playtest v0.6.0`](https://drive.google.com/drive/folders/1sUV1zU67KIROLHqtpzOrGWORDUgKn6js) (reviewed locally in scratch, not committed; `raw_inputs_committed: false`):

| File | Size (B) | Lines | SHA-256 |
| --- | ---: | ---: | --- |
| `Log.txt` | 2,064,080 | 9,178 | `bf7d057f3456df855ba51e906c0cae910c177015797e072fa99c542064c01cb9` |
| `combatLog.txt` | 1,969,830 | 53,784 | `6af6e53192ca3a306d109b45fb9facf6952aee3d93268244f9a4d2a1e28912ef` |

## Session Summary (`v0.6.0-dev-review1` Live Verification)

1. **Loaded build & startup configuration:**
   - `Log.txt` L3 confirms `[Build] v0.6.0 module=785e18c1-0118-416b-ae4a-60b67e31eb33` (`v0.6.0-dev-review1`, commit `39fd7ae`), confirming UMM cleanly upgraded off `v0.5.80`.
   - `Log.txt` L4 records `Settings file not found, creating default` (default settings active for the session, so `AvoidFriendlyFire=false`).
   - All 13 Harmony patches loaded cleanly (`Log.txt` L6–L25).
2. **Session scale & stability:**
   - `7` fights: Fight 1 (`L106..1217`, TB), Fight 2 (`L1289..2761`, TB + RT cleanup), Fight 3 (`L2827..4440`, RT), Fight 4 (`L4506..5583`, RT), Fight 5 (`L5640..6715`, RT), Fight 6 (`L6780..8131`, RT), Fight 7 (`L8202..9129`, RT), plus `11` out-of-combat `Orvath: ISSUED UnitUseAbility 'RT ApplyPermanentBuffsOutOfCombat'` casts.
   - `914` combat commands issued (`RT=731`, `TB=183`), `911` ended (`Success: 652`, `Interrupt: 246`, `Fail: 13`).
   - All `13` command failures were native spell failures: `3` Arcane Spell Failure losses (`10%`) on `Seelah` (`Mage Armor` L372/CL415, L7269/CL42464; `Divine Zap` L2178/CL9411) and `10` native concentration/cast failures on `Shadow Demon` (`Dragon's Breath` L3172, L3257, L3727, L3742, L4756, L5878, L7182; `Detonate - Cold/Acid` L6632, L7620) and `arcan` (`Snowball / Sleep` L6228).
   - `0` AI Control exceptions (`0` party deaths; only `2` unrelated `WrathPatches` `[Error]` lines on `ChannelPositiveHarm` at L1383 and L3246). Three RT `Stuck command` cancellations occurred cleanly without stalls (`Wenduag` L6257/L6428, `Shadow Demon` L6309).
3. **Dominated-ally & `v0.5.80 review5` / `v0.6.0 review1` safety checks verified in play:**
   - Six teammate dominations occurred across Fights 2, 3, and 6: `Bandit Alchemist[1E2A6]` (F2 `L1537..2623`, F6 `L7323`—remained dominated after `Babau` failed its dispel at `CL44445`), `arcan[23359]` (F2 `L1621..2668`), `Bandit[223DE]` (F3 `L3525..4396`), `Camellia[7470]` (F6 `L7209..7849`), and `Seelah[7335]` (F6 `L7474..8013`).
   - Across those 6 events, logs recorded `11` skipped AoOs against dominated allies, `9` redirected full-attack follow-ups, `3` stopped full-attack follow-ups, `0` Charges onto dominated allies (all `4` issued Charges targeted enemies), and `0` `Aid Another` casts targeting dominated allies (all `8` `Aid Another` `ISSUED` lines involving `Camellia`, `Seelah`, or `Bandit` were cast *by* those units onto enemies `Kerdrin the Mutineer` or `Lascivious Succubus` while non-dominated).
   - `Babau[40747]` prioritized `Dispel Magic (Target)` onto dominated allies in Fight 6 (L7423–7453), dispelling `Dominate Person` off `Camellia[7470]` (`CL47848`) and `Seelah[7335]` (`CL47923`).

## Diagnosed Findings

### Bug #1: `Shadow Demon` repeated self-buff casts of `Detonate - Acid` / `Detonate - Cold`

1. **Observed behavior (`Log.txt` & `combatLog.txt`):**
   - `Shadow Demon` issued `Detonate - Acid` (`926d65bd40204961a5d5a01393fbd0bd`) `9` times and `Detonate - Cold` (`d2fa502326cc41dd8402ebf0c824a16d`) `2` times (`11` total casts) across Fights 1, 3, 4, 5, and 6 (`L943, L953, L4356, L4360, L4366, L5437, L6569, L6624, L7318, L7434, L7530`).
   - Profile logs at L941/L944/L946 show why: `Detonate - Acid` profiled as `Components=[?AddFactContextActions, ?ReplaceAbilityParamsWithContext]` (`Combat=0.05, Categories=Utility`), attached `DetonateAcidBuff` (`unsupported periodic contract (unread or non-local fact actions)`), and still received `+0.7..+7.5` on issued casts (up to `7.7` in Fight 2 L1412) via `ValueModel.BuffFallbackQuality`: `effect not read (quality 0.5 x level, 60 % on a main action)`. In Fight 6 (`L7315, L7432, L7528`), this guessed fallback score (`7.5`, `7.3`, `4.2`) beat `Dragon's Breath (Black)` (`4.4`, `4.8`) and `Demoralize (Persuasion)` (`3.0`).
   - When `DetonateAcidBuff` expired/triggered (`7d8` Energy Reflex half), the blast hit nearby allies and the caster:
     - **Fight 1 (`CL2684..2696`):** `9` damage to `Orvath` (`StartGame_Player_Unit[03139643]`).
     - **Fight 4 (`CL29509..29764`):** `157` ally friendly-fire damage across all `10` party members (`Orvath 11`, `Aeiluvetar 8`, `Seelah 33`, `Camellia 33`, `Lann 8`, `Wenduag 8`, `Bandit Alchemist 16`, `Drow Magus 8`, `Bandit 16`, `arcan 16`; `Vrock` `0` resisted, wolf evaded `CL29710`), plus `6` self-damage to `Shadow Demon[3E4B3]` (`CL29763`).
     - **Fight 5 (`CL38312..38444`):** `6` ally friendly-fire damage across `6` allies (`1` each to `Aeiluvetar`, `Seelah`, `Lann`, `Wenduag`, `Bandit Alchemist`, `arcan`; `Orvath 0`, `Cairn Wight` evaded), totaling `172` ally HP + `6` self HP across the session.
2. **Root cause:**
   - Unread self/ally buffs carrying `AddFactContextActions` with damaging, saving-throw, condition-inflicting, or harmful-area `GameAction`s (`Activated` / `Deactivated` / `NewRound`) fell straight into `BuffFallbackQuality`'s generic `unread` fallback (`0.5 * casterLevel * mainActionScale`), pricing a ticking time-bomb self-blast as a helpful buff.
3. **Fix (`9a29231`):**
   - [`AbilityProfile.HasHarmfulFactActions(BlueprintBuff)`](../Tactics/AbilityProfile.cs): thread-safe cached check (`s_HarmfulFactActions`) inspecting `AddFactContextActions` (`Activated`, `Deactivated`, `NewRound`) for harmful actions (`ContextActionDealDamage`, `ContextActionSavingThrow`, `ContextActionApplyBuff` negative/harmful/undetermined, `ContextActionCombatState`, `ContextActionKill`, `ContextActionDispelMagic`, `ContextActionConditionalSaved`, or `ContextActionSpawnAreaEffect` whose `AreaEffect` is harmful via `AreaIsHarmful`) while ignoring clearly benign self-only effects and preserving `recognized` buffs (e.g., `StandartRageBuff` keeps quality `0.9`).
   - [`ValueModel.BuffFallbackQuality(..., bool harmfulFactActions)`](../Tactics/ValueModel.Resources.cs): new 7-argument overload returns `0f` when `!recognized && !enchants && harmfulFactActions`, keeping the 6-argument overload intact for existing callers.
   - Wired into [`TacticalEngine.BuffQuality`](../Tactics/TacticalEngine.cs), [`TacticalEngine.ToggleValue`](../Tactics/TacticalEngine.Toggles.cs), and [`ProfileAudit` (`BuffVerdict`)](../tools/ProfileAudit/Audit.cs).
   - Verified in full blueprint audit (`9a29231`): all `9` unreadable harmful-`AddFactContextActions` buffs (plus `MaskTransfromGolemAbility`'s unread secondary buff down-weighted to marker `0.05`) moved off `unread 0.5` -> `nothing: unreadable buff with harmful fact actions (worth 0)`, while `6/6` stock helpful `AddFactContextActions` buffs (`StandartRageBuff`, etc.) were preserved cleanly.

### Performance Bottleneck #2: Slow Decision Spikes from Approach Planning and Swarm `DropTable` Invalidation

1. **Observed behavior (`Log.txt`):**
   - `40` `[Perf] slow decision:` warnings exceeded `250 ms` (`min=251 ms`, `max=737 ms` at `L222` `Orvath R1`, sum `13,523 ms` across `Orvath 16`, `arcan 8`, `Camellia 6`, `Shadow Demon 4`, `Drow Magus 3`, `Bandit 1`, `Vrock 1`, `Seelah 1`).
   - `approaches planned` consumed `4,249.6 ms` (`31.4%` of slow-decision time), including `2,583.3 ms` in `spot searches`.
   - Low-value single-target touch/mark abilities dominated the costliest per-ability traces because they ran `FindApproach` across crowded melees even when in-range candidates already held much higher net scores:
     - `Aid Another - Distracted Attacks`: `1,224.2 ms` (`13` slow hits, max `220.9 ms`)
     - `Light`: `664.4 ms` (`7` slow hits, max `208.5 ms`)
     - `Displacement`: `125.0 ms` (`1` hit)
     - `Cure Critical Wounds`: `100.4 ms` (`1` hit)
     - `Resistance`: `94.8 ms` (`4` hits, max `31.8 ms`)
     - `Guidance`: `39.3 ms` (`1` hit)
   - Concurrently, `DropModel` re-read `45,896` allies for walks vs `1,982` skipped (`0` allies skipped in `24/40` slow decisions) because any swarm set `DropTable.HasSwarm` and forced `MoverChangedRows` to return `null` on every move/approach spot.
2. **Root cause:**
   - `EvaluateAbility` called `FindApproach` eagerly per target without comparing a movement-free upper bound against the best candidate already found on the same ability or against `minWalkBar`.
   - `DropTable.HasSwarm` treated ordinary non-casting area swarms (`Cast == null`, readable inner circle) the same as unreadable/`Cast != null` swarms, invalidating the entire moved-ally row diff on every candidate move.
3. **Fix (`9a29231`):**
   - [`ApproachPruningRules`](../Tactics/ApproachPruningRules.cs) + 2-pass branch-and-bound in [`TacticalEngine.EvaluateAbility`](../Tactics/TacticalEngine.cs):
     - **Pass 0:** evaluates all targets that do not need `FindApproach` immediately so `bestCandidate` establishes a tight lower bound first, while targets needing `FindApproach` are deferred only when `!ShouldSkipWalkBelowBar(upperBound, minWalkBar)` (guarded by `!(ctx.DeathTriggerHarm > 0f)` so death-trigger/safety tradeoffs are never skipped prematurely).
     - **Pass 1:** sorts deferred walks descending by `WalkUpperBound` (via `DeferredWalk` / `CompareDeferredWalks`) and re-checks `CanImproveWalkTargets(upperBound, bestCandidate.NetValue, minWalkBar)` right before calling `FindApproach`, stopping early once remaining targets can no longer beat the incumbent or bar.
   - [`CombatMath.InSwarmInnerCircle`](../Tactics/CombatMath.Swarms.cs), [`ValueModel.SwarmRowChanged` / `SwarmRowTouchesAlly`](../Tactics/ValueModel.Walk.cs), and [`TacticalEngine.DropModel.cs`](../Tactics/TacticalEngine.DropModel.cs):
     - Tracks ordinary readable area swarms per row (`SwarmWaits`, `SwarmCovered`) in `RowDiff` so only allies whose inner-circle wait/cover state actually changed across `(from, to)` are re-read, while preserving `DropTable.HasSwarm` full invalidation whenever a swarm is unreadable or has `Cast != null` (preserving all `V0370-FEATURES5` invariants).

## Verification on Frozen Source `9a29231` (`v0.6.0-dev-review2`)

- **Release build:** `0` warnings, `0` errors (`CompanionAI_Pathfinder.dll`, `1,574,400` B, MVID `ee8a757f-b7b9-4e9d-bd2c-13c008e0cda1`, SHA-256 `5c3ed6d88f7dd9e4e06c74b1734cc0b631095182fbd79757a539b7c5fc90c896`).
- **Unit tests (`dotnet test tests/CompanionAI.Tests -c Release`):** `1,394` passed, `0` failed, `0` skipped (`+11` new tests in [`tests/CompanionAI.Tests/V060Review2Tests.cs`](../tests/CompanionAI.Tests/V060Review2Tests.cs)).
- **Script tests:** `27` (`BlueprintInventory`), `21` (`InvocationLedger`), `3` (`ProfileAudit`), all passed (`0` failures).
- **ProfileAudit (`tools/ProfileAudit`):** exit `0` (`44,819` blueprints loaded, `1` allowed failure `AchaekekSacredWeaponFeature.jbp`; `4,808` abilities, `0` errors); `V060-REVIEW2` `7/7`, `V060-REVIEW` `7/7`, `V0580-REVIEW3` `15/15`, `AUDIT-V050` `43/43`, `V0370-FEATURES5` `10/10`, and all existing gates `0` failures.
- **Baselines vs `v0.6.0-dev-review1` (`39fd7ae`):** SigDump `2,160` (`sigs.diff = 0`), `fusion.diff = 0`, `summon_kits.diff = 0`, `report.diff = 147` diff lines (strictly the `9` harmful-`AddFactContextActions` abilities, `MaskTransfromGolemAbility`, `ITEMS` summary counts, `V060-REVIEW2 7/7`, and `BLOCKLIST` timing noise).
- **Native harnesses (first pass, 0 failures):** `ToggleCosts.Native` `98/0` (+ `PSIONICS-SCOPE`), `TomeBurn.Native` `14/0`, `ToyBoxSpend.Native` `10/0`.
- **Packaged UMM build:** [`test-builds/AI-Control-FACC-v0.6.0-dev-review2-9a29231-UMM-test.zip`](../test-builds/AI-Control-FACC-v0.6.0-dev-review2-9a29231-UMM-test.zip) (`640,325` B, ZIP SHA-256 `9c94d08ff9828926cf6d3fa39dbd2f5a79c5bc1a30cfdd4bde3e726121ac909c`, `gameplay_status: "unplayed"`).

## Unresolved Limits & Next In-Game Replay Checks

- `v0.6.0-dev-review2` (`9a29231`) is `unplayed` in-game.
- When replaying in both **Turn-Based** and **Real-Time**:
  1. Confirm `Log.txt` starts with `[Build] v0.6.0 module=ee8a757f-b7b9-4e9d-bd2c-13c008e0cda1`.
  2. Have `Shadow Demon` (or an ally with `Detonate - Acid/Cold/Fire/Electricity`) fight while buffed/grouped with party members and confirm `[Buff] ... Detonate` / `Detonate->... (buff)` no longer casts onto the caster as a helpful buff in TB or RT.
  3. Replay a dense melee/swarm fight (e.g., `Corrupted Rat Swarm` / `Fiendish Tick Swarm` / multi-caster `Light`/`Aid Another`) in TB and RT and inspect `[Perf] slow decision:` lines to confirm lower `approaches planned` / `spot searches` latency and non-zero `allies re-read for walks (... skipped N)` savings.
