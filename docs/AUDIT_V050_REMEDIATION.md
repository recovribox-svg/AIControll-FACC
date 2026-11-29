# v0.5.0 Audit Remediation Programme

Living engineering log and plan for acting on [docs/AUDIT_V050.md](AUDIT_V050.md) and [docs/competence/AUDIT_V050_FINDINGS.json](competence/AUDIT_V050_FINDINGS.json), guided by [docs/ANTIGRAVITY_REMEDIATION_PROMPT.md](ANTIGRAVITY_REMEDIATION_PROMPT.md).

- **Programme base commit:** `8dc390c` (`claude/dreamy-pasteur-b9h3rn`, after PR #123)
- **Target version (`Info.json`):** `0.5.0` (unchanged; release numbers stay with the author)
- **Toolchain (Linux verification host):** `.NET SDK 10.0.115`, MSBuild `18.0.37+8e0f8ed23`, Roslyn `csc.dll` `5.0.0-2.26529.108 (8e0f8ed2)` (SHA-256 `85214bf2ae814c1010ab4fb0a2814690956de972215f817c5812887ee62cef3c`), Python `3.12`.

---

## 1. Baseline Verification at `8dc390c`

| Check | Baseline Result at `8dc390c` |
| --- | --- |
| `dotnet test tests/CompanionAI.Tests -c Release` | **1,196 passed, 0 failed** (`1` warning `CS0649` on `Tactics/UnusedState.cs:20`) |
| Python script suites (`BlueprintInventory` / `InvocationLedger` / `ProfileAudit`) | **27 / 21 / 3 passed, 0 failed** |
| Release build (`CompanionAI_Pathfinder.csproj -c Release`, real game assemblies) | **0 warnings, 0 errors** (`CompanionAI_Pathfinder.dll` SHA-256 `54ad3a3e3b62cfc11555ee0a0d2d18369ddce510d803d1a6107926feb18a578f`) |
| `SigDump` external member surface | **2,155 external signatures** (`0` diff vs `review2` `ffb3e0b`) |
| `ProfileAudit` (`44,819` blueprints + `TabletopTweaks-Core.dll` + BubblePrints `2.7.0x_0` supplement) | **Exit 0, 0 check failures** (`V0370-RELEASE-REVIEW` `9/9`; `FUSION-COVERAGE` `14,789` accepted / `705` withheld / `0` errors; `SUMMON-KITS` `165` creatures / `670` pairs) |
| Native harnesses (`ToggleCosts.Native` / `TomeBurn.Native` / `ToyBoxSpend.Native`) | **98/98**, **14/14**, **10/10 passed** |

---

## 2. Critical Pass Over the v0.5.0 Audit (All 19 Findings)

Every finding from [AUDIT_V050.md](AUDIT_V050.md) was re-verified against `8dc390c`, decompiled `Assembly-CSharp.dll`, and existing unit tests/ProfileAudit checks before writing any code. Corrections to the original audit are recorded explicitly:

| ID | Verdict | Re-verification Notes & Corrections |
| --- | --- | --- |
| `PERF-01` | **Corrected** | Defect is real (`Demoralize` `0ctx` up to `108 ms` in 19/34 slow rows; `Aid Another` `115 ms`; `ItemOnSummon` after `PlanApproach`). **Correction:** term-by-term proof of `ScoreAbility` showed `AbilityDisruptBonus` (`Disrupt.cs:344-345`) can *rise* when walking closer during an action cooldown (`ReadySeconds > walk` shortens `FlightSecondsTo`), `DemoralizeUpgrades` (`Martial.cs:351`) checks `HellknightFearsomeness` at `< 3 m`, and `RangedShotValue`/`VitalStrikeValue` (`Martial.cs:146,164`) price `AttackRollProvokeRisk` at current position. Hoisting `ItemOnSummon` is unconditionally safe; pre-approach scoring is only provably invariant when `!profile.IsProjectileArea && burst == null && !profile.IsWeaponAttack && !profile.HealsBurn && !HasCasterAura && !HellknightFearsomeness && !(IsRealTime && DealsDamage && CastingFor != null)`. |
| `PERF-02` | **Confirmed** | `ValueModel.PoisonDoses` allocates `laterRounds + 1` `float[]` arrays per call; `SnapshotOf` allocates `HashSet`/`List`/LINQ every 0.5 s quiet tick; `IsMountBeingRidden` scans `State.Units` `O(U)` instead of `UnitPartSaddled`. |
| `LOGIC-01` | **Corrected** | Repeated 10× OOC *Soul Power* loop and missing native `AbilityTargetsAround` gates (`EyePosition`, `checkLOS: true`, `!IsUntargetable`, `Targets`, `!CanTargetFriends`) plus `HarvestMayStart` clearing retries on `IsActed` without checking progress are **confirmed**. **Correction (Claude spot-check):** the original audit's "missing parentheses" claim on line 58 was wrong (`&&` binds tighter than `||`; parenthesising `(!IsInGame || !IsDead)` would have skipped living units). Fix directly uses native `GameHelper.GetTargetsAround(unit.EyePosition, ..., checkLOS: true, includeDead)` + `SoulHarvestRules`. |
| `LOGIC-02` | **Confirmed** | `ctx.TurnedAllies` leaked into `AddWeaponCandidates`, `AddWeaponSetCandidate` (`Target == null` bypassed `SparesTurnedAlly`), `OffenceOf`, `AddShifterFuryCandidates`, and `AddMobilityCandidate` (which also omitted `PolicyBlocks` and `PointlessAgainstHelpless`). |
| `LOGIC-03` | **Corrected** | Real issue, **refined to preserve the author's "slots before items" decision** (`docs/SUMMONS_CONSUMABLES_PLAN.md`): keep suppressing an item when an available, affordable, non-withheld spellbook copy is at least as fast and at least as strong (CL/DC); let the item through only when strictly better (higher CL/DC, faster action slot, or spellbook copy withheld by `Progressive`). |
| `LOGIC-04` | **Corrected** | `RiskMath.Clamp01` and `ValueModel.Clamp` pass `NaN` through; `RealTimePacing.ShouldWake` misses steep HP loss on still-conscious allies (`TacticalDriver.cs:693` lacks upper clamp). **Correction:** TB `TryPrepare` intentionally omits `LastAreaCrossing` (`REVIEW_86_89` R6) because `TacticalEngine.cs:6050,6090` and `tools/ProfileAudit/Coverage7FollowupCheck.cs:92` enforce `AddThroughAreaAdvance` / `AreaCrossing` as an explicitly author-approved **real-time-only** movement exception; do not expand to TB without explicit movement-policy approval. |
| `SUM-01` | **Corrected** | **Author Decision #2:** MC's pet stays under `ControlCompanions` (reject moving it to `ControlMainCharacter`; clarify in UI copy). **Author Decision #3:** keep driving summons of an unconscious summoner until the summoner is finally dead, leaves the party, or turns hostile. Pet-cast summons (`PartyAndPets` / `Master`) and `PotionForOther` using `PotionHealThresholdPercent` (specifically for `UsableItemType.Potion`, not scrolls/wands) are **confirmed**. |
| `SAFE-01` | **Confirmed** | Verified in `RealTimeController`, `TurnBasedController`, `CompleteTurn`, and `Assembly-CSharp` (`UnitCommand.CreatedByPlayer`, `IUnitCommandActHandler`). **Author Decision #1:** TB yields the remainder of the turn once a player command acts and NEVER force-ends a yielded turn; RT never cancels/replans over a player command and resumes one `DecisionInterval` after it finishes. |
| `SAFE-02` | **Confirmed** | Both `CompleteTurn` gaps verified: `COMMAND_MAX_WAIT` timed out without interrupting stuck running commands, and an idle unstarted command on `mount` fell through both branches. |
| `SAFE-03` | **Corrected** | `RealTimeController.ProcessPendingUnitsQueue` (`unit.HPLeft > 0` dropping Diehard units) and `PreBuffController.Tick` (missing cutscene/dialog/pause guard — using a new `OutOfCombatModeBlock()` so manual Pre-Buff still works when `AiRecastsSelfBuffs` is off!) are **confirmed** straight bugs (Batch 1). **Correction (Claude spot-check):** `unit.RiderPart != null` in `CommandDispatcher.cs:537` and `:828` is a documented limitation (`docs/MOVEMENT_AREA_EXITS.md`); moved to Batch 6 with a dedicated design note reading `SaddledUnitController` and `MountPathHandler`. |
| `MOD-01` | **Confirmed** | Confirmed even cleaner than audited: ALL 4 `[HarmonyPatch]` classes touched by `PatchAll` (`PlayerToggleSlotPatch`, `PlayerToggleItemPatch`, `PetItemsPatch`, `TrapAvoidancePatch`) are optional non-core patches; isolating each via `CreateClassProcessor(type).Patch()` prevents any optional clash from disabling combat AI. |
| `MOD-02` | **Corrected** | `CodexLib` `NoManual*` (`788704819..788704821`) toggle locks, `Int64` group-weight sum, and `ExecuteToggle` `SummonControl.ShouldDriveForIssue` check are **confirmed** (Batch 6). **Correction:** keep fail-closed single-version MVID pins on `TabletopTweaks-Core`/`TomeOfTheFirebird`/`Psionics` per engineering standards (add clear once-per-session mismatch logging instead of weakening MVID gating). Victim Grapple/SwallowWhole moves to Roadmap Batch 7. |
| `HYG-01` | **Corrected** | Static entity-cache clearing in `CombatMemory.ResetCombat()` is **confirmed**. **Correction (Claude spot-check):** `HitChanceCalculator.cs:541, 1414` already log `Main.Error` (not silent); `CommandDispatcher.PathEndVerdict` and `RealTimeWalkRefused` (`pathConstraint == null`) intentionally preserve fallbacks (`MOVEMENT_AREA_EXITS.md:43`) — keep their fallback and upgrade logging to once-per-fight `Main.Log` (`LogPathEndError` stays outside `PathEndVerdict` to keep `DiagnosticLogCheck` green). Flip only `TacticalEngine.Spots.CellFreeAt` to fail closed (matching `CellSpot`) with once-per-fight `Main.Log`. |
| `HYG-02` | **Confirmed** | Incremental pure `*Rules` extractions ride with each batch; 28 dead `GameAPI` methods & dead helpers pruned in Legacy Removal Stage 3; `TacticalEngine.cs` partial split deferred until behaviour fixes stabilize to keep diffs clean. |
| `LEG-01` | **Confirmed** | All 35 `LEGACY-ONLY` files, `Newtonsoft.Json` unknown-property proof, and the 3 `ProfileAudit` lockstep traps (`V0370FeatureReviewCheck:56`, `SummonControlCheck:77`, `DiagnosticLogCheck:54-58`) verified. **Author Decision #5:** remove the old-engine sentence from `ControlSummonsDesc` in lockstep with `SummonControlCheck:77`. |
| `UI-01` | **Confirmed** | `EnableDebugLogging` misses `ModSettings.Save()`, slider drags write non-atomically on every drag delta, `GetOrCreateSettings` throws `NRE` on `"id": null`, and `Load()` omits numeric clamps. |
| `UI-02` | **Confirmed** | Per-pass allocations (`GetPartyMembers`, `Enum.GetValues`), unscaled `PureMage` toggle, hardcoded Korean `PatchStatus`/`DrawErrorUI`, dead serialized `AiStartsToggles`/`AiSwitchesCombatModes`. **Author Decisions #2 & #4:** expose `HealAtHPPercent` and `AvoidFriendlyFire` with exact effect-based labels, and document MC pet control under `ControlCompanions`. |
| `DIAG-01` | **Corrected** | `BuildContext` missing `ObserveFaction(other, false, ctx.Unit)` is **confirmed**. **Correction on `UnusedState`:** reading `UnusedStateTests.TheLastDecisionsVerdictWins` proved cross-decision last-verdict overwrite is an explicit unit-tested contract. Keep `TheLastDecisionsVerdictWins`, prevent per-target `ItemOnSummon` from overwriting companion reasons (`NoGain`/`ItemBar`/`FriendlyFire`/`NoApproach`) within the same decision, and track `EverScored` so `UnusedWitness.Report` labels earlier positive scores as `(scored earlier, not chosen; last: ...)` instead of misattributing `best 127` to `(item on a summon)`. |
| `TEST-01` | **Confirmed** | `CS0649` on `UnusedState.Issued` fixed in Batch 1 via `UnusedState.NoteIssued()`; Debug-build `SummonControlCheck:139-141` IL length brittleness fixed in Batch 5; pure `*Rules` extractions added across Batches 1–6. |

---

## 3. Method Changes (Lead-Engineer Deviations & Additions)

1. **Split `SAFE-03` across Batch 1 and Batch 6:** Separated the two unambiguous bugs (`ProcessPendingUnitsQueue` Diehard `HPLeft > 0` check and `PreBuffController.Tick` mode guard via `OutOfCombatModeBlock()`) into Batch 1 while keeping mounted real-time path validation in Batch 6 with a dedicated design note (`SaddledUnitController` + `MountPathHandler`). *Why:* prevents a documented mounted limitation from delaying trivial safety bugfixes.
2. **Pulled `TEST-01` `CS0649` fix into Batch 1 (`UnusedState.NoteIssued()`):** Since Batch 1 already edits `UnusedState.cs` and `UnusedWitness.cs` for `DIAG-01`, adding `NoteIssued()` brings `dotnet test` to **0 warnings** immediately from PR #1 onward.
3. **Preserved `UnusedStateTests.TheLastDecisionsVerdictWins` contract (`DIAG-01`):** Rather than breaking an explicit tested invariant by freezing `Reason = Scored` forever across decisions, fixed same-decision `ItemOnSummon` clobbering and added `EverScored` wording in `UnusedWitness.Report`.
4. **Introduced `OutOfCombatModeBlock()` in `RealTimeController` for `PreBuffController.Tick` (`SAFE-03`):** Calling `QuiverModeBlock()` directly would have blocked manual "Pre-Buff Party" whenever `AiRecastsSelfBuffs == false`; splitting out `OutOfCombatModeBlock()` guards cutscenes/dialogue/pause/loading/combat without coupling manual pre-buff to the post-combat recast switch.
5. **Kept `review2` test package in `test-builds/` instead of deleting it:** `review2` (`1a48f45f`) was actually played by the author (8-fight audit session), so it is retained as a played historical package and new unplayed remediation packages replace each other cleanly.
6. **Preserved real-time-only `AreaCrossing` policy in `LOGIC-04` (`REVIEW_86_89` R6):** Inspecting `TacticalEngine.cs:6050,6090` and `tools/ProfileAudit/Coverage7FollowupCheck.cs:92` confirmed `AddThroughAreaAdvance` / `CombatMemory.AreaCrossing` is intentionally restricted to real-time mode and checked by `ProfileAudit`. Batch 3 fixes `NaN` guards and `RealTimePacing` critical-ally wakes without expanding through-area advances into Turn-Based mode.

---

## 4. Batch Plan & Order

Each batch lands as a focused draft pull request into `claude/dreamy-pasteur-b9h3rn` (stacked in order when prior PRs await review):

1. **Batch 1 — Safety, Correctness & Diagnostics (`antigravity/remediation-batch1-safety`):** `LOGIC-01`, `LOGIC-02`, `SAFE-01` (Author Decision #1), `SAFE-02`, `SAFE-03` (Diehard queue + PreBuff mode block), `MOD-01`, `DIAG-01`, `HYG-01`, `TEST-01` (`CS0649`), plus `AuditV050Check.cs`.
2. **Batch 2 — Performance (`antigravity/remediation-batch2-perf`):** `PERF-01` (hoisted `ItemOnSummon` + provably-invariant pre-approach scoring), `PERF-02` (`PoisonDoses` scratch buffers, allocation-free `SnapshotOf`, `O(1)` `IsMountBeingRidden`), with before/after measurements.
3. **Batch 3 — Consumables, Numeric Safety & Summons (`antigravity/remediation-batch3-consumables-summons`):** `LOGIC-03` (refined `BookCopyRules` + Progressive deferral), `LOGIC-04` (`NaN` guards, RT critical-ally wake, clamped `QuietSeconds`; TB R6 documented as intentional RT-only policy), `SUM-01` (unconscious summoner per Author Decision #3, pet-cast summons, `PotionForOther` threshold).
4. **Batch 4 — Legacy Real-Time Engine Removal (`antigravity/remediation-batch4-legacy-removal`):** Isolated `LEG-01` deletion of all 35 `LEGACY-ONLY` `.cs` files + mixed-file dead code pruning (`GameAPI` 28 dead methods, etc.) + lockstep updates to `V0370FeatureReviewCheck`, `SummonControlCheck` (Author Decision #5), `DiagnosticLogCheck`, and `SummonRulesTests`, plus legacy `settings.json` load test.
5. **Batch 5 — Settings, UI & Test Tooling (`antigravity/remediation-batch5-ui-settings`):** `UI-01` (`EnableDebugLogging` save, debounced atomic `Save()`, `GetOrCreateSettings` null guard, numeric clamping on `Load()`), `UI-02` (IMGUI caching, scaled `PureMage`, localized `PatchStatus`/`DrawErrorUI`, expose `HealAtHPPercent` & `AvoidFriendlyFire` per Author Decision #4, clarify MC pet under `ControlCompanions` per Author Decision #2, retire dead migration serialization), `TEST-01` (Debug-safe `SummonControlCheck` IL check).
6. **Batch 6 — Mod Interop & Mounted RT Movement (`antigravity/remediation-batch6-interop-mounted`):** `MOD-02` (`CodexLib` `788704819..788704821` locks + `Int64` weight sum + `ExecuteToggle` authority guard + MVID mismatch diagnostic), `SAFE-03` mounted RT walk design & implementation (`SaddledUnitController` + `MountPathHandler`).
7. **Batch 7+ — High-Value Roadmap Features (separate focused PRs, design note before code):** Victim Grapple / Swallow Whole, Death-Trigger Safety, Sightless-Archer Step & Crowd Backoff, Ability-Drain / Negative-Level Cliff & Death Ward / Restoration Triage, Shifter Pounce.

---

## 5. Roadmap Decisions

| # | Roadmap Item | Decision | Trigger / Reason |
| --- | --- | --- | --- |
| 1–7, 11 | Audit Remediation Findings (`LOGIC-01..04`, `PERF-01..02`, `SAFE-01..03`, `MOD-01..02`, `SUM-01`, `LEG-01`, `DIAG-01`, `HYG-01`, `UI-01..02`, `TEST-01`) | **Done (Batches 1–6)** | PRs #124–#127 merged in `d74b057`; PRs #128–#129 open draft; all 19 audit findings + `ee31585` `SAFE-01` follow-up complete. |
| 8 | Victim Grapple (`UnitPartGrappleTarget`) & Swallow Whole (`UnitPartSwallowWhole`) Break Free | **Done (Batch 7A)** | PR #130 (`83912c9`): grapple casting concentration, swallowed/pinned/grappled ally rescue `TargetWorth`, Bull Rush release. |
| 9 | Death-Trigger / Explode-on-Death Safety (`DEATH_TRIGGER_SAFETY_PROPOSAL.md`) | **Done (Batch 7B)** | PR #131 (`bd99830`): read-only live active-fact reader, incremental terminal-harm valuation, progress fallback (no movement policy). |
| 10 | Tight-crowd companion body-blocking & sightless-archer 5-ft step | **Done (Batch 7C)** | PR #132 (`f5fcd93`): bounded `<= 8` local clear-sight step (`FindLocalSightStep`) + TB `fiveFootOnly` / `PathEndVerdict` guard. |
| 12 | Shifter form Pounce credit (`MechanicsFeatureType.Pounce`) | **Done (Batch 7D)** | PR #133 (`8eae1fe`): `ShifterFormProjection.GrantsPounce` (buff + `Polymorph.Facts`, zero GUIDs) + `ShifterPounceCredit`. |
| 14 | Ability damage / negative level lethality cliff & *Death Ward* / *Restoration* triage | **Done (Batch 7D)** | PR #133 (`8eae1fe`): `CriticallyStatDrained` -> `BadlyHurt`, `RestorationRelief`, `EnergyDrainImmunity` in `BuffParts` + `TypedProtectionPerRound`. |
| 15 | Real-time Coup de Grace interruption discount | **Later** | Trigger: re-evaluate after next RT playtest (`0` CdG loops occurred in `v0.5.0` review2 logs). |
| 13 | Unread summon-kit (`8`) & item (`15/63/15/8`) tail | **Later** | Trigger: after Batches 1–6 and next playtest; 83% of summon kits and 86–92% of consumables are already read. |
| 16 | Unholy Nimbus expiry blast & `AbilityShadowSpell` variants | **Later** | Trigger: when Nalfeshnee/Shadow Demon playtest logs show missed casts worth the blueprint-reader complexity. |
| 17 | Remaining `705 / 15,494` withheld Magic Fusion configs | **Later** | Trigger: `95.45%` already accepted with `0` errors; remaining `4.55%` fail closed safely. |
| 18 | Reactive reveal for invisible enemies (*See Invisibility* / *Glitterdust*) | **Later** | Trigger: after sightless-archer / crowd movement settles and an invisible-ambush log gives calibration data. |
| 19 | `BurstWatch` moving-ally velocity projection (`REVIEW_86_89` R7) | **Later** | Trigger: `0` friendly-fire hits occurred across 5 RT fights in `v0.5.0`; only add if a future log shows fast-hasted walk-in hits. |
| 20 | Combat door opening (`docs/future/DOOR_OPENING.md`) | **Not doing** | Owlcat's native rules forbid door interaction in combat; bypassing it would break game-rule fidelity. |
| 21 | External danger added to freeing a held ally | **Not doing** | Rejected in `review2` and confirmed unnecessary in `v0.5.0` playtest logs; double-counts `SpotDrop` / CC removal value. |

---

## 6. Batch Log

### Batch 1 — Safety, Correctness & Diagnostics (`antigravity/remediation-batch1-safety`)

- **Findings addressed:** `LOGIC-01` (corrected), `LOGIC-02` (confirmed), `SAFE-01` (confirmed, Author Decision #1), `SAFE-02` (confirmed), `SAFE-03` straight bugs (Diehard pending queue + PreBuff mode block), `MOD-01` (confirmed), `DIAG-01` (corrected), `HYG-01` (corrected), `TEST-01` (`CS0649`).
- **New pure rule modules (unit-tested in `CompanionAI.Tests`):**
  - `Tactics/SoulHarvestRules.cs`: `SoulHarvestSnapshot`, `MadeProgress`, `ConditionsImproved`, `MayRetryAfterNoProgress`, `PassesCanTargetFriends`.
  - `Tactics/PlayerOrderRules.cs`: `TurnDecision`, `ShouldYieldTurn`, `ShouldSkipAutoEnd`, `RealTimeShouldStandAside`, `IsClearableLeftover`, `CanDropUnstarted`.
  - `Tactics/TurnCompletionRules.cs`: `Decide`, `CanInterruptStuck`.
- **Checked source commit:** `ed29c2d` (`ed29c2d086ca3dd7238b601967917b3106b26366`, clean worktree).
- **Verification ([receipt](competence/AUDIT_V050_BATCH1_CHECKS.json)):**
  - `dotnet test tests/CompanionAI.Tests -c Release`: **1,205 passed, 0 failed, 0 warnings** (+9 tests; `CS0649` eliminated).
  - Python script suites: **27 / 21 / 3 OK**.
  - Release build against real game assemblies: **0 warnings, 0 errors**.
  - `ProfileAudit` (`44,819` blueprints + `TabletopTweaks-Core` + `2.7.0x_0` supplement): **exit 0**, `AUDIT-V050` **13 checks, 0 failures**, `V0370-RELEASE-REVIEW` **9/9**; every unrelated report row unchanged; `fusion.json` and `summon_kits.txt` **byte-identical** vs `8dc390c`.
  - Native harnesses: `ToggleCosts.Native` **98/98**, `TomeBurn.Native` **14/14**, `ToyBoxSpend.Native` **10/10** (0 failures).
  - `SigDump`: **2,158 external signatures** (`+4 / -1` vs `8dc390c`: added `Harmony::CreateClassProcessor`, `PatchClassProcessor::Patch`, `AccessTools::GetTypesFromAssembly`, `GameHelper::GetTargetsAround`; removed `Harmony::PatchAll`).
- **Package:** `test-builds/AI-Control-FACC-v0.5.0-dev-audit1-ed29c2d-UMM-test.zip` (UMM `0.5.0`, startup MVID `1872d387-64db-4f7d-9acb-ab011d96ff62`, DLL SHA-256 `326bc628…`, ZIP SHA-256 `50942aaf…`, **unplayed**).

#### Batch 1 In-Game Replay Checklist

1. **Dark Elementalist post-combat Soul Power (`LOGIC-01`, RT):**
   - *Scenario:* End a real-time fight with Orvath carrying burn near dead summons behind a wall/corner or untargetable.
   - *Expected log:* No repeated `[Kinetic] Orvath: out of combat, Soul Power` cast loop; either no cast is issued (blocked corpses excluded by `GameHelper.GetTargetsAround`) or, if a cast completes without changing burn/Overflow/souls, a single `... completed without changing ... - stopped until conditions change or the next fight` line halts further casts.
   - *Regression:* Multiple consecutive OOC *Soul Power* casts with identical burn/souls.
2. **Dominated companion (`LOGIC-02` + `DIAG-01`, TB & RT):**
   - *Scenario:* Fight an enemy casting *Dominate Person*, then dispel/break it.
   - *Expected log:* Zero weapon attacks, weapon-set switches, Mobility switches, or Shifter's Fury activations aimed at or benchmarked on the dominated ally; `[Faction] <name>[...] turned ...` followed by `[Faction] <name>[...] back ...` once dispelled.
   - *Regression:* Weapon-set switch or Mobility toggle referencing the dominated ally, or missing `[Faction] ... back`.
3. **Manual player orders (`SAFE-01`, Author Decision #1, TB & RT):**
   - *Scenario (TB):* During an AI-controlled companion's turn, manually click a Move or Attack/Spell while actions remain. Verify AI prints `[TBController] <name>: player command acted (...) - yielding rest of turn to player`, does **not** spend remaining actions and does **not** auto-end the turn (`ForceToEnd`), then resumes control automatically on the next round.
     *Superseded 29 November 2026 (review3, author request): turn-based, a player order for an AI-driven character is now ignored; see [REVIEW3_PLAYTEST.md](REVIEW3_PLAYTEST.md).*
   - *Scenario (RT):* Manually order a companion to walk through a crowded doorway or cast a spell during combat. Verify AI does not cancel it as stuck or replan over it, and resumes one `RealTimeDecisionInterval` after it finishes.
   - *Regression:* Turn auto-ended while player still has actions, or manual RT walk interrupted by `[RT] ... Stuck command` / `dropping the commands that have not started`.
4. **Turn completion & mount safety (`SAFE-02`, TB):**
   - *Scenario:* Run 2–3 TB fights with mounted companions and summons; confirm zero stalled turns and normal `EndTurn` pacing.
5. **Diagnostics & Pre-Buff safety (`DIAG-01`, `SAFE-03`, `MOD-01`):**
   - *Scenario:* Check `[Unused]` rows at fight end (never pairing a high `best` score solely with `(item on a summon)` when companions were checked); trigger Pre-Buff Party and open a dialogue/pause to confirm queuing pauses cleanly; confirm all 4 optional patches load in startup log.

---

### Batch 2 — Performance (`antigravity/remediation-batch2-perf`, stacked on PR #124)

- **Findings addressed:** `PERF-01` (corrected), `PERF-02` (confirmed).
- **New pure rule module:** `Tactics/ApproachPruningRules.cs` (`CanScoreBeforeApproach`, `ShouldSkipApproach`), linked into `CompanionAI.Tests`.
- **Changes (both modes):**
  - `PERF-01`: Hoisted `ItemOnSummon` and `itemBar` above `PlanBurst`/`PlanApproach` in `TacticalEngine.EvaluateAbility`. For out-of-range targets where `ScoreAbility` is provably invariant to `castOrigin` and walk time (`!IsProjectileArea && burst == null && !IsWeaponAttack && !HealsBurn && !HasCasterAura && !HellknightFearsomeness && !rtDisruptPossible`), `EvaluateAbility` now scores once before `PlanApproach` / 16-ring `SpotSearch`, skips approach search on zero/sub-`itemBar` targets (`Demoralize` on shaken/immune targets, `Aid Another`, etc.), and reuses that exact score without a second `ScoreAbility` call when positive. Passed `castOrigin` into `DemoralizeUpgrades` (`Owlcat.Runtime.Core.Utils.GeometryUtils.MechanicsDistance(castOrigin, enemy.Position) < 3f`).
  - `PERF-02`: Reused static scratch buffers in `ValueModel.PoisonDoses` (`0 bytes` allocated over `10,000` warm calls vs `laterRounds + 1` `float[]` arrays per call); added allocation-free `AoeDangerAnalyzer.CountInsideDanger` and replaced LINQ/HashSet allocations in `RealTimeTactics.SnapshotOf`; replaced `O(U)` `State.Units` scan in `RealTimeController.IsMountBeingRidden` with `O(1)` `UnitPartSaddled.Rider`.
- **Checked source commit:** `252d0e3` (`252d0e34252e5bb0a008b0b9b7adae0e42b86809`, clean worktree).
- **Verification ([receipt](competence/AUDIT_V050_BATCH2_CHECKS.json)):**
  - `dotnet test tests/CompanionAI.Tests -c Release`: **1,208 passed, 0 failed, 0 warnings** (+3 tests in `AuditV050Batch2Tests`, including 0-byte GC assertion over 10,000 `PoisonDoses` calls).
  - Python script suites: **27 / 21 / 3 OK**.
  - Release build against real game assemblies: **0 warnings, 0 errors**.
  - `ProfileAudit`: **exit 0**, `AUDIT-V050` **17 checks, 0 failures** (+4 new `PERF-01`/`PERF-02` checks); every unrelated row unchanged; `fusion.json` and `summon_kits.txt` **byte-identical**.
  - Native harnesses: **98/14/10**, 0 failures.
  - `SigDump`: **2,157 external signatures** (`0` added, `1` removed: `UnitEntityData::DistanceTo(Vector3)`).
- **Package:** `test-builds/AI-Control-FACC-v0.5.0-dev-audit2-252d0e3-UMM-test.zip` (UMM `0.5.0`, MVID `f092cdeb-fbeb-4648-8242-689c33e8c9dc`, DLL SHA-256 `dd868e49…`, ZIP SHA-256 `b6e476a0…`, **unplayed**; replaces unplayed `audit1`).

#### Batch 2 In-Game Replay Checklist

1. **Crowded / undead Demoralize & Aid Another (`PERF-01`, TB & RT):**
   - *Scenario:* Run a fight with 10+ enemies (especially mind-affecting-immune undead or already-Shaken enemies) with party members carrying *Demoralize* / *Aid Another* and belt consumables alongside summons.
   - *Expected log:* `[Perf]` slow rows no longer show `PersuasionUseAbility (0ctx)` or `AidAnother` spending 30–115 ms on wasted approach searches; valid *Demoralize* and single-target spell approaches still issue identically.
   - *Regression:* Valid cone/line/burst/weapon-attack or real-time cast-disruption approaches skipped, or `PersuasionUseAbility (0ctx)` returning in top-3 slow rows.
2. **Real-time quiet waits & mounted pets (`PERF-02`, RT):**
   - *Scenario:* Run 2–3 real-time fights with poisoned weapons/enemies, riders on animal companions, and active AoEs; confirm smooth quiet waits, normal pet-rider delegation, and zero exceptions.

---

### Batch 3 — Consumables, Numeric Safety & Summons (`antigravity/remediation-batch3-consumables-summons`, stacked on PR #125)

- **Findings addressed:** `LOGIC-03` (corrected), `LOGIC-04` (corrected), `SUM-01` (corrected, Author Decisions #2 & #3).
- **New pure rule module:** `Tactics/BookCopyRules.cs` (`SlotCopyDominatesItem`, `HealThresholdFraction`), linked into `CompanionAI.Tests`.
- **Changes (both modes):**
  - `LOGIC-03`: `TacticalEngine.HasAvailableBookCopy` keeps "slots before items" when an affordable, no-slower spellbook copy with equal-or-higher CL and DC (`CombatMath.ParamsOf`) is available, while allowing items to compete when strictly stronger (higher CL/DC), faster (e.g., Move/Swift potion after Standard is spent), or when every matching book copy is subject to `SpellResourcePolicy.Progressive`. Progressive-scoped copies defer item filtering to `FilterDeferredBookCopyItems` immediately after `ApplyProgressive` so the item survives if Progressive withholds the spell slot.
  - `LOGIC-04`: Explicit `float.IsNaN` guards across `RiskMath` (`ChanceAtLeast`, `RoundDropChance`, `ExpectedTakenIfStillUp`, `Clamp01`) and `ValueModel.Clamp`; `RealTimePacing.Snapshot.CriticalAllies` (`< 40%` HP) wakes quiet waits immediately when a conscious ally drops critical; `QuietSeconds` clamped to `[0.2f, 3.0f]` with NaN guard. TB `AreaCrossing` (`REVIEW_86_89` R6) stays real-time-only per `TacticalEngine.cs:6050,6090` and `Coverage7FollowupCheck.cs:92`.
  - `SUM-01`: `SummonControl.SummonerActive` checks `!IsFinallyDead` (Author Decision #3: summons keep acting while their party summoner is unconscious, stopping on final death, party departure, or hostility); `SummonControl.InParty` recognizes `PartyAndPets` and pets whose `Master` is in party (e.g., Azata's Aivu); Author Decision #2 documented in `CustomBrainPatch.cs` (MC's pet remains under `ControlCompanions`, UI copy in Batch 5); `CombatMath.HealThreshold` applies `PotionHealThresholdPercent` to `UsableItemType.Potion` regardless of `target == caster` (`PotionForOther`), keeping scrolls/wands on `HealAtHPPercent + 20%` (min `35%`).
- **Checked source commit:** `b8f1f98` (`b8f1f9864e1fe8508dcbbebe76636d9cfd7e254c`, clean worktree).
- **Verification ([receipt](competence/AUDIT_V050_BATCH3_CHECKS.json)):**
  - `dotnet test tests/CompanionAI.Tests -c Release`: **1,213 passed, 0 failed, 0 warnings** (+5 tests in `AuditV050Batch3Tests`).
  - Python script suites: **27 / 21 / 3 OK**.
  - Release build against real game assemblies: **0 warnings, 0 errors**.
  - `ProfileAudit`: **exit 0**, `AUDIT-V050` **21 checks, 0 failures** (+4 new `LOGIC-03`/`LOGIC-04`/`SUM-01` checks); every unrelated row unchanged; `fusion.json` and `summon_kits.txt` **byte-identical**.
  - Native harnesses: **98/14/10**, 0 failures.
  - `SigDump`: **2,158 external signatures** (`+1` added: `UnitEntityData::get_Master()`, `0` removed).
- **Package:** `test-builds/AI-Control-FACC-v0.5.0-dev-audit3-b8f1f98-UMM-test.zip`, MVID `de6d7aee-a419-4208-bfb3-38722b2845c1`, UMM `0.5.0` (**unplayed**; replaces unplayed `audit2`; played `review2` preserved).

#### Batch 3 In-Game Replay Checklist

1. **Higher-CL scroll & Conservative slot deferral (`LOGIC-03`, TB & RT):**
   - *Scenario:* Give a low-CL caster on `Conservative` (Progressive) spell usage a scroll of a prepared spell at higher CL (or a Move/Swift potion alongside a Standard spell copy).
   - *Expected log:* Equal/weaker items still yield to ready slots ("slots before items"), while strictly higher-CL scrolls, faster-slot potions after Standard spend, and scrolls whose book copy was withheld by Progressive now appear as candidates and can be chosen.
   - *Regression:* Scroll burned when an identical-or-stronger ready book copy was available and allowed by Progressive.
2. **Real-time critical-ally wake (`LOGIC-04`, RT):**
   - *Scenario:* In RT with a healer on `RealTimeDecisionInterval >= 1.5 s`, let a frontliner take a heavy burst dropping below 40% HP while staying conscious during a quiet wait.
   - *Expected log:* Healer wakes immediately on the critical-HP transition (`Snapshot.CriticalAllies` increase) rather than waiting the full quiet interval.
3. **Unconscious summoner & pet-cast summons (`SUM-01`, TB & RT):**
   - *Scenario:* Let a party summoner drop unconscious (not finally dead) while their summons are alive; also test an Azata party where Aivu casts a summon spell.
   - *Expected log:* Summons remain under AI control while the summoner is unconscious and drop control only if the summoner dies permanently, leaves the party, or turns hostile; Aivu's summons are driven by AI using Aivu's settings.
4. **PotionForOther healing threshold (`SUM-01`, TB & RT):**
   - *Scenario:* With `PotionHealThresholdPercent` distinct from `HealAtHPPercent + 20` (e.g., potion threshold 60%, heal threshold 20%), check when a companion feeds a healing potion to an ally.
   - *Expected log:* Healing potions (self or other) use `PotionHealThresholdPercent`; healing scrolls/wands continue using `HealAtHPPercent + 20%` (min 35%).

---

### Batch 4 — Retired Legacy Real-Time Engine Removal (`antigravity/remediation-batch4-legacy-removal`, stacked on PR #126)

- **Findings addressed:** `LEG-01` (confirmed, Stages 1–3, Author Decision #5; isolated removal PR).
- **Changes (Real-Time + shared cleanup):**
  - Deleted all **35 `LEGACY-ONLY` `.cs` files** (`Scoring/**`, `Planning/MovementPlanner.cs`, `GameInterface/MovementAPI.cs`, `Core/DecisionEngine/**`, `Core/{CombatDataCache,FailedAbilityTracker,PlannedAction,TeamBlackboard,TurnPlan,TurnState}.cs`, `Analysis/{BattlefieldInfluenceMap,CombatRulesAnalyzer,CrowdControlAnalyzer,LineOfSightChecker,Situation,SituationAnalyzer,TargetAnalyzer,TargetImmunityChecker,TargetScorer}.cs`, `Abstraction/{IAbilityData,IGameUnit,PathfinderAbilityAdapter,PathfinderUnitAdapter}.cs`) — net **-19,478 lines**.
  - Removed `ModSettings.RealTimeLegacyEngine`, its localization keys, UI checkbox, `SummonFacts.LegacyRealTime`, unused `ICombatState.CurrentTurnUnit`, and all legacy branches/helpers from `RealTimeController`, `CustomBrainPatch`, `SummonControl`, and `TacticalEngine.AcceptSwitch`. Real-time combat dispatches directly to `Tactics.RealTimeTactics.Act`.
  - **Author Decision #5 + lockstep updates:** removed the old-real-time-engine caveat from `ControlSummonsDesc` (EN & KR) and updated `SummonControlCheck.cs`, `V0370FeatureReviewCheck.cs`, `DiagnosticLogCheck.cs`, and `SummonRulesTests.cs` in the same commit.
  - **Stage 3 MIXED cleanup:** pruned 28 dead methods from `GameAPI.cs`, unused factories from `ExecutionResult.cs`, `DangerAnalysis`/`AnalyzeUnit`/`LastReport`/`GetAllDangerousEffects` from `AoeDangerAnalyzer.cs`, legacy instance methods from `BattlefieldGrid.cs` (retaining static `CellAt`), `WouldBeEffective`/`IsMageArmorEffective`/`IsShieldSpellEffective` from `BuffStackingAnalyzer.cs`, dead `valuedByEffect == false` tail + `AnalyzeActionsForDebuffs` from `AbilityClassifier.cs`, and dead weapon/save/energy methods from `HitChanceCalculator.cs`.
  - **Settings migration safety:** verified in `AuditV050Check` that a legacy `settings.json` containing `"RealTimeLegacyEngine": true` loads cleanly without throwing and preserves all other global and per-character settings.
- **Checked source commit:** `5e90f27` (`5e90f27599d3c23bab97369bf13eb7b19b9cc6ed`, clean worktree).
- **Verification ([receipt](competence/AUDIT_V050_BATCH4_CHECKS.json)):**
  - `dotnet test tests/CompanionAI.Tests -c Release`: **1,214 passed, 0 failed, 0 warnings** (+1 test in `AuditV050Batch4Tests`).
  - Python script suites: **27 / 21 / 3 OK**.
  - Release build against real game assemblies: **0 warnings, 0 errors** (DLL size `-14.9%`, `1,736,192` -> `1,477,632` bytes).
  - `ProfileAudit`: **exit 0**, `AUDIT-V050` **24 checks, 0 failures** (+3 `LEG-01` checks), `DIAGNOSTIC-LOG` **19/19**, `V0370-FEATURE-REVIEW` **11/11**, `SUMMON-CONTROL` 0 failures; `fusion.json` and `summon_kits.txt` **byte-identical**.
  - Native harnesses: **98/14/10**, 0 failures.
  - `SigDump`: **2,111 external signatures** (`-47` net vs `2,158`; `0` external game/Unity/UMM signatures added).
- **Package:** `test-builds/AI-Control-FACC-v0.5.0-dev-audit4-5e90f27-UMM-test.zip`, MVID `2b7cee70-2b27-4140-bcb1-975bc20f8526`, UMM `0.5.0` (**unplayed**; replaces unplayed `audit3`; played `review2` preserved).

#### Batch 4 In-Game Replay Checklist (Stage 4 Smoke)

1. **Legacy `settings.json` upgrade (`LEG-01`, Startup & UI):**
   - *Scenario:* Start the game with an existing `settings.json` that still contains `"RealTimeLegacyEngine": true` (or `false`). Open Ctrl+F10.
   - *Expected:* Settings load cleanly with zero exceptions, existing global and per-character settings are intact, the old-engine checkbox is gone, and `ControlSummonsDesc` (EN & KR) no longer mentions the old real-time engine.
2. **Real-Time & Turn-Based smoke fights (`LEG-01`, RT & TB):**
   - *Scenario:* Run 2 RT fights (including summons, AoEs, and post-combat permanent buffs) and 1 TB fight.
   - *Expected:* Normal unified tactical decisions in both modes, zero `MissingMethodException`/`TypeLoadException` errors, and normal combat start/end cleanup.

---

### Batch 5 — Settings, UI & Test Tooling (`antigravity/remediation-batch5-ui-settings`, based on `ee31585`)

- **Findings addressed:** `UI-01` (confirmed), `UI-02` (confirmed, Author Decisions #2 & #4), `TEST-01` (confirmed; completes the `CS0649` fix from Batch 1).
- **New pure rule module:** `Settings/SettingsSanitizer.cs` (`ClampDecisionInterval`, `ClampPotionHealThreshold`, `ClampHealAtHpPercent`, `EffectiveHealSpellThresholdPercent`, `WriteAtomicText`), linked into `CompanionAI.Tests`.
- **Changes (Settings, UI & Verification Tooling):**
  - `UI-01`: Added `ModSettings.Sanitize()` (clamps `RealTimeDecisionInterval` `[0.2, 2.0]` with NaN/Inf guard, `PotionHealThresholdPercent` `[10, 90]`, every character's `HealAtHPPercent` `[5, 80]`, drops null `CharacterSettings` rows, and calls `NormalizeBlocklists()`); called `Sanitize()` in `ModSettings.Load()`; guarded null `CharacterSettings` and null entries in `GetOrCreateSettings`; switched `ModSettings.Save()` to atomic `.tmp` + flush-to-disk + `File.Replace`/`Move`; persisted `EnableDebugLogging` immediately on toggle; debounced slider writes until `GUIUtility.hotControl == 0` after release (`Used`/`Repaint`/`MouseUp`/`KeyUp`) or `Main.OnSaveGUI` (`MainUI.FlushPendingSave`).
  - `UI-02`: Static-cached all enum arrays in `MainUI` (zero per-frame `Enum.GetValues`); cached `GetPartyMembers()` for `0.25 s` refreshed only on `EventType.Layout` so IMGUI Layout/Repaint row counts always match; replaced unscaled raw `GUILayout.Toggle` on `PureMage` with scaled `DrawCheckbox`; localized `Main.PatchStatus` and UI error text (`133/133` keys verified for EN & KR via `Localization.HasAllLanguages`); suppressed re-serialization of retired `AiStartsToggles`/`AiSwitchesCombatModes` via `ShouldSerialize*` while preserving v0.3.19 `Load` migration; exposed per-character `HealAtHPPercent` (labeled by exact `value + 20%p`, min `35%`, default `30 = below 50% HP`, plus Pure Mage critical touch-heal note) and `AvoidFriendlyFire` (labeled by veto vs weighed harm and unconditional permanent-death/dominated-ally rules) per **Author Decision #4**; clarified main character's animal companion under `ControlCompanions` in EN/KR UI copy and `README.md` per **Author Decision #2**.
  - `TEST-01`: Replaced Release-only 9-byte IL assertion in `tools/ProfileAudit/SummonControlCheck.cs` with `CallsFreshTrueReadAuthority` IL instruction walker that accepts Debug `nop`/local-slot padding while verifying literal `ldc.i4.1` (`fresh = true`) to `SummonControl.ReadAuthority`.
- **Checked source commit:** `06f4f7f` (`06f4f7fe9d82533a350d16c5fc4c7fc20f5053f6`, clean worktree, directly off `ee31585` after PRs #124–#127 merged).
- **Verification ([receipt](competence/AUDIT_V050_BATCH5_CHECKS.json)):**
  - `dotnet test tests/CompanionAI.Tests -c Release`: **1,237 passed, 0 failed, 0 warnings** (+23 tests in `AuditV050Batch5Tests`).
  - Python script suites: **27 / 21 / 3 OK**.
  - Release build against real game assemblies: **0 warnings, 0 errors** (`1,484,800` bytes).
  - **Debug build + full `ProfileAudit` (`TEST-01` proof):** `CompanionAI_Pathfinder.csproj -c Debug` **0 warnings, 0 errors** -> `ProfileAudit` exited **0** (`SUMMON-CONTROL` **71/71**, `AUDIT-V050` **26/26**).
  - `ProfileAudit` (Release): **exit 0**, `AUDIT-V050` **26 checks, 0 failures** (+2 `UI-01`/`UI-02` checks), `SUMMON-CONTROL` **71/71**, `V0370-FEATURE-REVIEW` **11/11** (`0` fixed UI sizes left); `fusion.json` and `summon_kits.txt` **byte-identical**.
  - Native harnesses: **98/14/10**, 0 failures.
  - `SigDump`: **2,111 external signatures** (`+1` `UnityEngine.GUIUtility::get_hotControl()`, `-1` unstyled `GUILayout::Toggle(bool, string, GUILayoutOption[])`).
- **Package:** `test-builds/AI-Control-FACC-v0.5.0-dev-audit5-06f4f7f-UMM-test.zip`, MVID `33293fd1-05a3-4bca-bb22-f3b4d7d9b7c6`, UMM `0.5.0` (**unplayed**; replaces unplayed `audit4`; played `review2` preserved).

#### Batch 5 In-Game Replay Checklist

1. **UMM panel in English & Korean at 1.0x and 1.5x scale (`UI-02`, Author Decisions #2 & #4):**
   - *Scenario:* Open Ctrl+F10, switch between English and 한국어, test at 1.0x and 1.5x UMM UI scale, and select a party member.
   - *Expected:* Patch Status updates cleanly between `OK` and `성공`; `Pure Mage` checkbox scales properly; `Control Main Character` / `Control Companions` clearly describe animal companion ownership and riding; each character shows `Heal Spells & Scrolls Threshold` (showing `{0}% (heals allies below {1}% HP)`) and `Avoid Friendly Fire` with exact effect descriptions; zero IMGUI Layout/Repaint console errors when party/pets change.
2. **Slider persistence, Debug logging & settings.json cleanliness (`UI-01`):**
   - *Scenario:* Toggle `Enable Debug Logging`, drag `Real-Time Decision Interval`, `Drink healing potions below HP %`, and `Heal Spells & Scrolls Threshold`, then close Ctrl+F10 and inspect `settings.json`.
   - *Expected:* Values persist after closing/reloading; no `.tmp` file remains; retired `AiStartsToggles`/`AiSwitchesCombatModes` keys are absent from the saved file; smooth slider dragging without disk-write stutters.

---

### Batch 6 — Design Note (Pre-Implementation: Mounted RT Walk Validation, Mod Interop & Action-Bar Manual Orders)

Written before implementation on `antigravity/remediation-batch6-interop-mounted` (stacked on PR #128).

#### A. Mounted Real-Time Walk Validation (`SAFE-03`)
- **Decompiled native mechanism (`Kingmaker.Controllers.Units.SaddledUnitController.TickDelegateRiderToMount`):**
  - When a mounted rider (`unit.RiderPart != null`) issues a command requiring approach (`UnitMoveTo`, `UnitUseAbility`, `UnitAttack`), `SaddledUnitController` builds a `mountCmd` (`UnitMoveTo` or `UnitAttack` with `.AddRiderCommand(unitCommand)` and `mountCmd.NeedLoS = unitCommand.NeedLoS`) and runs it on `mount = unit.RiderPart.SaddledUnit`.
  - For `UnitMoveTo`, `UnitUseAbility`, and ranged `UnitAttack`, `mountCmd` stops at `command.ApproachRadius`. For a melee `UnitAttack` when the mount can attack and the rider's reach exceeds the mount's own weapon reach (`mountRange = (mount.GetFirstWeapon()?.AttackRange.Meters ?? MinWeaponRange) + mount.Corpulence + target.Corpulence`), `SaddledUnitController` creates `new UnitAttack(target)` so the mount advances all the way to `mountRange`.
  - During movement, `UnitPartSaddled` snaps the rider to the mount every tick: **both rider and mount** pass through every waypoint on the mount's navmesh walk (taking harmful AoEs affecting either actor) and **both** disengage from enemies along the path (`UnitCombatEngagementController.TickUnit`).
- **Existing code extended vs preserved:**
  - **Preserved untouched:** TB `CommandDispatcher.NeedsPrecomputedPath` (`if (unit.RiderPart != null) return false;`) and `MountPathHandler` (`IUnitRunCommandHandler` already attaches `ForcedPath` onto `mountCmd`); `TacticalEngine.AddThroughAreaAdvance` (`if (unit.RiderPart != null) return;`) and `AddLeaveAreaCandidate`'s unmounted `ExitPathCheck` (`MOVEMENT_AREA_EXITS.md` / `Coverage8ReviewCheck`).
  - **Extended:** `CommandDispatcher.RealTimeWalkRefused` removes the `unit.RiderPart != null` early return, resolves `mover = unit.RiderPart?.SaddledUnit ?? unit` (returning `false` if `RiderPart != null && SaddledUnit == null`), computes `effectiveRadius` via pure `MountedWalkRules.EffectiveApproachRadius`, queries `RealTimeWalk(mover.Position, command.ApproachPoint)`, checks harmful areas (`HarmfulAreaNear` + `PathEntersArea` along `WalkToArrival(mover, walk, command, effectiveRadius)`) against **both** `unit` (rider) and `mover` (mount), and checks AoOs (`EnemyNear` + `WalkProvokesMore`) along that exact arrival walk. `LastAreaCrossing` is set only for unmounted moves (`mover == unit`).
- **Per-decision cost:** Zero change for unmounted units. For mounted RT moves, uses the exact existing nearby-risk gate (area near rider/mount or enemy near line) and at most one `ABPath` query when gated.
- **What it will NOT do:** No TB `MountPathHandler` change, no mounted `AddThroughAreaAdvance` or `ExitPathCheck` expansion, no new movement/retreat policy.

#### B. Mod Interop — `CodexLib` Toggle Locks, `Int64` Weight Sum, `ExecuteToggle` Authority & MVID Diagnostics (`MOD-02`)
- **Mechanism:** `CodexLib`-based mods encode manual-switch locks in `BlueprintActivatableAbility.WeightInGroup` using sentinels `788704819` (`NoManualOn`), `788704820` (`NoManualOff`), and `788704821` (`NoManualAny`). Summing 3+ sentinel weights in `Int32` overflows negative and falsely passes `weight <= size`.
- **Implementation:** Pure `Tactics/ToggleLockRules.cs` (`CanSwitchOn`, `CanSwitchOff`, `FitsGroupWeight` using `Int64`) wired across every toggle candidate/write site (`TacticalEngine.Toggles.cs`, `Modes.cs`, `AcceptSwitch.cs`, `Infusions.cs`, `HeldStates.cs`, `Shifter.cs`, `CombatMemory.cs`, `CommandDispatcher.cs`). `ExecuteToggle` and `CommandDispatcher.Run` (infusions) also enforce fresh `SummonControl.ShouldDriveForIssue` authority before writing `toggle.IsOn`. Fail-closed single-version MVID pins in `ModdedBurnProperties.cs` and `TacticalEngine.Toggles.cs` are preserved verbatim with once-per-session `Main.Log` mismatch notices.

#### C. Action-Bar Cast Manual Orders Follow-Up (`SAFE-01`, Claude `ee31585` Review Limit)
- **Evidence (decompiled `Assembly-CSharp.dll`):** Ground moves (`ClickGroundHandler`) and enemy clicks (`ClickUnitHandler`) set `CreatedByPlayer = true`, but `ClickWithSelectedAbilityHandler.CreateCommand` (targeted spells/abilities/items) and `MechanicActionBarSlot{Spell,Ability,Item}.OnClick` (self-targeted casts) run `UnitCommands.Run(UnitUseAbility.CreateCastCommand(...))` without setting `CreatedByPlayer`.
- **Implementation:** `CommandTrace` implements `IUnitRunCommandHandler` and stores player-clicked commands in a read-only `ConditionalWeakTable<UnitCommand, object>` (never mutating native `UnitCommand.CreatedByPlayer`), fed by isolated optional patches in `GameInterface/PlayerOrderPatch.cs` (`ClickWithSelectedAbilityHandler.CreateCommand` postfix + `MechanicActionBarSlot{Spell,Ability,Item}.OnClick` prefix/finalizer scope). `CommandDispatcher.IsPlayerCommand` checks `CreatedByPlayer || RiderCommand.CreatedByPlayer || CommandTrace.IsPlayerClickCommand(command)`.

### Batch 6 — Mod Interop, Mounted RT Walks & Action-Bar Manual Orders (`antigravity/remediation-batch6-interop-mounted`, stacked on PR #128)

- **Findings addressed:** `MOD-02` (corrected), `SAFE-03` (corrected; completes Batch 1), plus `SAFE-01` action-bar cast follow-up from Claude's `ee31585` handover.
- **New pure rule modules (linked into `CompanionAI.Tests`):**
  - `Tactics/ToggleLockRules.cs` (`NoManualOn`, `NoManualOff`, `NoManualAny`, `CanSwitchOn`, `CanSwitchOff`, `CanSwitch`, `FitsGroupWeight` in `Int64`).
  - `Tactics/MountedWalkRules.cs` (`EffectiveApproachRadius` matching `SaddledUnitController.TickDelegateRiderToMount`).
- **Checked source commit:** `b5f5d25` (`b5f5d257f2519148c6ca6eb8629831344fedfe23`, clean worktree).
- **Verification ([receipt](competence/AUDIT_V050_BATCH6_CHECKS.json)):**
  - `dotnet test tests/CompanionAI.Tests -c Release`: **1,240 passed, 0 failed, 0 warnings** (+3 tests in `AuditV050Batch6Tests`).
  - Python script suites: **27 / 21 / 3 OK**.
  - Release build against real game assemblies: **0 warnings, 0 errors** (`1,490,432` bytes).
  - `ProfileAudit`: **exit 0**, `AUDIT-V050` **29 checks, 0 failures** (+3 new checks), `COVERAGE8-REVIEW` & `AREA-EXIT` **0 failures**; `fusion.json` and `summon_kits.txt` **byte-identical**.
  - Native harnesses: `ToggleCosts.Native` **98/98**, `TomeBurn.Native` **14/14**, `ToyBoxSpend.Native` **10/10** (0 failures).
  - `SigDump`: **2,113 external signatures** (`+2` added: `HarmonyFinalizer::.ctor()`, `UnitAttack::get_HasRangedAttack()`, `0` removed).
- **Package:** `test-builds/AI-Control-FACC-v0.5.0-dev-audit6-b5f5d25-UMM-test.zip`, MVID `1e8cd778-a5d9-4ed9-99bf-9c0450877690`, UMM `0.5.0` (**unplayed**; replaces unplayed `audit5`; played `review2` preserved).

#### Batch 6 In-Game Replay Checklist

1. **Mounted real-time walks near Grease / Web / Blade Barrier (`SAFE-03`, RT):**
   - *Scenario:* In Real-Time mode, place a mounted companion (e.g., Seelah on horse, or a rider with a glaive/fauchard reach weapon) across a harmful AoE (*Grease*, *Stinking Cloud*, *Blade Barrier*) from an enemy; also test when the rider has *Feather Step* / *Wings* but the mount does not.
   - *Expected log:* Mounted walks through harmful areas affecting either the rider or the mount are refused (`the path walks into ...` / `... (mount)`) and the rider detours or picks another option instead of riding straight through the hazard; TB mounted movement (`MountPathHandler`) continues normally.
2. **Manual action-bar spells, abilities & quick-slot items (`SAFE-01` follow-up, TB & RT):**
   - *Scenario (TB):* During a companion's turn, click a self-targeted buff/potion on the action bar OR cast a targeted spell via the action bar.
   - *Expected log:* `[TBController] <name>: player command acted (...) - yielding rest of turn to player`, remaining actions are left to the player, and turn is never force-ended; in RT, AI stands aside during the cast and resumes one `RealTimeDecisionInterval` after it ends.
     *Superseded 29 November 2026 (review3, author request): turn-based, a player order for an AI-driven character is now ignored; see [REVIEW3_PLAYTEST.md](REVIEW3_PLAYTEST.md).*
3. **Mod interop & toggle locks (`MOD-02`, TB & RT):**
   - *Scenario:* Confirm all 8 isolated optional patches log clean installation at startup (`PlayerToggle*`, `PlayerClickWithAbilityPatch`, `PlayerCast*SlotPatch`, `PetItemsPatch`, `TrapAvoidancePatch`). With DarkCodex/CodexLib or updated TTT-Core/Tome/Psionics installed, confirm manual-locked toggles are never flipped and any MVID mismatch prints a single `[Interop]` notice per session.

---

### Roadmap Batch 7A — Design Note (Pre-Implementation: Victim Grapple & Swallow Whole)

Written before implementation on `antigravity/roadmap-7a-victim-grapple-swallow` (stacked on PR #129).

- **Evidence & decompiled native mechanism (`Assembly-CSharp.dll`):**
  - **No manual Break Free command exists in WotR:** `UnitGrappleController.TickForTarget` and `UnitSwallowWholeController.TickOnUnit` -> `UnitPartSwallowed.TryToBreakFree` run automatic escape attempts every round (`6 s`). A swallowed victim has `UnitCondition.CantMove`, `UnitCondition.CantAct`, and `IsUntargetable` (cannot act at all).
  - **Exact grapple casting concentration check (`Kingmaker.UnitLogic.FactLogic.ShifterGrabTargetBuff.OnEventAboutToTrigger(RuleCastSpell)`):** triggers on **every** `RuleCastSpell` (spells, wands, and spell-like abilities alike) when the caster holds an active `ShifterGrabTargetBuff` and `UnitPartGrappleTarget`. Computes `DC = 10 + RuleCalculateCMB(initiator, owner, Grapple).Result + ParamsOf(spell).SpellLevel` and triggers `RuleCheckConcentration` (`d20 + Concentration >= DC`, no nat-1/nat-20 auto-result); failure sets `evt.ForceFail = true`. Currently `CombatMath.CastingConcentrationChance` checks only `Entangled` / `SpellCastingIsDifficult` / `SpellCastingIsVeryDifficult` and prices grappled casts at `100%` success.
  - **Exact ways allies free a held or swallowed teammate:**
    1. **Swallow Whole (`UnitPartSwallowWhole.HandleUnitDeath`):** calls `SpitOut(all: true)` **only** on death/destruction (stunning/paralyzing a swallower does not free swallowed allies).
    2. **Grapple (`UnitGrappleController.TickForTarget` & `TickForInitiator`):** drops the hold immediately when `!initiator.Descriptor.State.IsConscious` (killed or unconscious) OR when `initiator.HasMoved` (e.g., **Bull Rush** / Pushing Infusion).
- **Existing code extended:**
  - Pure `Tactics/VictimGrappleRules.cs` (linked into `CompanionAI.Tests`): `GrappleConcentrationDc`, `GrappleConcentrationChance`, `RescueWeight`, `HeldAllyRescueBonus`, `CapRescueBonus`, `BullRushReleaseStrength`.
  - `Tactics/CombatMath.Grapple.cs`: `GrappleConcentrationChance(caster, ability)`, `HeldAllyRescueBonus(enemy)`, `EnemyHoldsPartyAlly(enemy, out pinned, out isSummon)`. `GrappleState.Describe` stays untouched (`GrappleCheck:248`).
  - `Tactics/CombatMath.cs`: `CastingConcentrationChance` multiplies the `ShifterGrabTargetBuff` check (for all abilities) with the existing difficult-casting spell check; `TargetWorth(enemy)` adds `HeldAllyRescueBonus(enemy)` (not `ControlWorth`, because disabling a swallower does not spit out victims).
  - `Tactics/TacticalEngine.Martial.cs`: `CombatManeuver.BullRush` returns `VictimGrappleRules.BullRushReleaseStrength` when the enemy is grappling a party ally (in both TB and RT).
- **Per-decision cost:** Two `O(1)` part lookups (`Get<UnitPartGrappleTarget>()`, `Get<UnitPartSwallowWhole>()`, `Get<UnitPartGrappleInitiator>()`); **zero** extra rule queries or allocations when no unit is grappled or swallowed. When a caster is actively grappled, one `RuleCalculateCMB` per decision/ability (reusing existing `ManeuverValues` & `ParamsOf`).
- **What it will NOT do:** Does not invent a non-existent Break Free command, does not add external-danger double-counting to CC removal (Roadmap #21 remains Not Doing), does not add new movement policies or alter `GrappleState.Describe`.

### Roadmap Batch 7A — Victim Grapple & Swallow Whole (`antigravity/roadmap-7a-victim-grapple-swallow`, stacked on PR #129)

- **Checked source commit:** `83912c9` (`83912c9d8a9c84cdcef53068039dc09abcc15e8b`, clean worktree).
- **Verification ([receipt](competence/ROADMAP_7A_CHECKS.json)):**
  - `dotnet test tests/CompanionAI.Tests -c Release`: **1,244 passed, 0 failed, 0 warnings** (+4 tests in `Roadmap7aVictimGrappleTests`).
  - Python script suites: **27 / 21 / 3 OK**.
  - Release build against real game assemblies: **0 warnings, 0 errors** (`1,492,480` bytes).
  - `ProfileAudit`: **exit 0**, `AUDIT-V050` **32 checks, 0 failures** (+3 `ROADMAP-7A` native/route/value checks), `GRAPPLE` & `V0370-RELEASE-REVIEW` **0 failures**; `fusion.json` and `summon_kits.txt` **byte-identical**.
  - Native harnesses: `ToggleCosts.Native` **98/98**, `TomeBurn.Native` **14/14**, `ToyBoxSpend.Native` **10/10** (0 failures).
  - `SigDump`: **2,114 external signatures** (`+1` added: `UnitPartSwallowWhole::SwallowedUnits`, `0` removed).
- **Package:** `test-builds/AI-Control-FACC-v0.5.0-dev-audit7a-83912c9-UMM-test.zip`, MVID `0c0c416d-a9bc-4fed-b4b7-9c211ccbb261`, UMM `0.5.0` (**unplayed**; replaces unplayed `audit6`; played `review2` preserved).

#### Batch 7A In-Game Replay Checklist

1. **Grappled caster concentration (`ShifterGrabTargetBuff`, TB & RT):**
   - *Scenario:* Let a grappling monster (e.g., Grabber, Mimic, Giant Spider/Smilodon with Grab) grapple a party spellcaster.
   - *Expected:* High-level spells facing near-impossible concentration DCs (`10 + enemy CMB + spell level`) drop sharply in value instead of burning slots at `100%` expected hit; spells with realistic concentration pass rates or light/one-handed attacks compete naturally.
2. **Swallowed / pinned ally rescue focus (`UnitPartSwallowWhole` / `UnitPartGrappleInitiator`, TB & RT):**
   - *Scenario:* Fight a swallowing monster (e.g., Giant Frog, Bulette, Purple Worm, Retriever) alongside another enemy; let it swallow or pin a companion.
   - *Expected:* Party damage dealers switch focus onto the monster holding/swallowing the ally (including if it is stunned/disabled, since `SpitOut` runs only on death) rather than dispersing onto unencumbered enemies; companions with Bull Rush / Pushing Infusion prioritize shoving a grappler holding a teammate in both TB and RT.

---

### Roadmap Batch 7B — Design Note (Pre-Implementation: Death-Trigger Safety — Valuation & Live-Fact Reader Only)

Written before implementation on `antigravity/roadmap-7b-death-triggers` (stacked on PR #130). Addresses the gap documented in `docs/DEATH_TRIGGER_SAFETY_PROPOSAL.md` (where two dying Risen Followers dealt 485 of 501 enemy damage after dying in review2) **strictly within valuation and live active-fact reading — zero unapproved movement, retreat, corpse-escape, or commitment policies**.

- **Offline blueprint inventory (`44,819` game blueprints) & decompiled native mechanism (`Assembly-CSharp.dll`):**
  - Across the entire blueprint corpus there are **158** `DeathActions` components (`157` blueprints): `152` `OnUnitDeath`, `3` `OnUnitLifeState` + `m_WithUnconsciousLifeState`, `2` `OnUnitDeath` with unused flag, `1` `OnUnitLifeState` (death only); `2` `CheckResource`, `3` `OnlyOnParty`.
  - Direct actions inside `DeathActions.Actions`: `60` `DestroyUnit`, **`46` `ContextActionCastSpell`** (`0` `OverrideDC`, `0` `OverrideSpellLevel`, `0` `OverrideSpellbook`, `6` `CastByTarget`, `0` `OnlyOnParty`, `0` `CheckResource`), `26` `ContextActionApplyBuff`, `14` `Conditional`, `11` `ContextActionRemoveBuff`, `6` `ContextActionRemoveSelf`, `6` `ContextActionSpawnMonster`, `5` `LaunchProjectileFxAction`, `3` `RemoveFact`, `2` `ContextActionSpawnAreaEffect`.
  - **`Kingmaker.UnitLogic.Mechanics.Components.DeathActions`:** dispatches via `HandleUnitDeath` (`m_DeathTrigger == OnUnitDeath`) or `HandleUnitLifeStateChanged` (`m_DeathTrigger == OnUnitLifeState && (IsDead || (m_WithUnconsciousLifeState && IsUnconscious))`), then checks `entityData == Owner`, `!OnlyOnParty || PartyAndPets.Contains(entityData)`, `Fact is IFactContextOwner`, `!CheckResource || Owner.Resources.GetResourceAmount(Resource) > 0`, and `!OnlyNaturalDeath || !entityData.Descriptor.State.ForceKill`.
  - **`Kingmaker.UnitLogic.Mechanics.Actions.ContextActionCastSpell`:** resolves `sourceCaster = CastByTarget ? Target.Unit : Context.MaybeCaster`, constructs `new AbilityData(Spell, sourceCaster.Descriptor)`, applies optional overrides, and triggers `RuleCastSpell`. Reading `sourceCaster` distinguishes enemy death bombs (`ZombieDeathEffectElectroBuff` -> `TargetType.Enemy` hits party) from party-applied on-death debuffs (`FungalInfestationBuff` -> `sourceCaster` is a party ally, so `TargetType.Enemy` spares the party; `CorruptedBloodBuff` has `CastByTarget=true`, so the dying enemy casts it).
  - **Risen Follower fixtures (`DLC3_archpriestBoss`):** `ArchpriestBoss_ZombieStandardVar3` (`61cabd2ab6bf4699905407cf9e13a6eb`) difficulty-gates `ZombieDeathEffectSlashingBuff` (Core) and `ZombieDeathEffectDispelBuff` (Unfair); inner blasts `ZombieElectricExplosion` (10d6 electric + 6d6 unholy, Reflex half, fixed DC 30/CL 20, 10 ft `Enemy`), `ZombieSlashingExplosion` (10d6 slashing, Reflex half, DC 30/CL 20, 10 ft `Enemy`), and `ZombieDispelExplosion` (1 spell-buff dispel + 6d6 unholy, Reflex half, DC 30/CL 20, 10 ft `Any`).
- **Existing code extended:**
  - Pure `Tactics/DeathTriggerRules.cs` (linked into `CompanionAI.Tests`): `DeathTriggerKind`, `DeathPayloadStatus` (`None`, `DamageOnly`, `DamageAndNonDamage`, `Unknown`), `BlastRecipientSide`, `ShouldTrigger`, `AffectsPartyAlly`, `AllyBlastHarm` (conscious + downed + summon weights + combined drop risk), `DispelBlastRisk`, `IncrementalKillRisk` (marginal attribution when another ally already has an in-flight lethal attack), `ApplyTerminalHarm`, and `ProgressFallbackSelect` (last-enemy / unavoidable-harm progress guarantee).
  - `Tactics/TacticalEngine.DeathTriggers.cs`:
    - Blueprint metadata cache (`Dictionary<BlueprintScriptableObject, BlueprintDeathTrigger[]>`) storing only parsed `DeathActions` metadata (no entity/context retention).
    - Decision-local lazy enemy quotes (`ConditionalWeakTable<TacticalContext, DeathTriggerDecision>` + active `s_DeathCtx` cleared in `Decide`'s `finally` and `ClearCombatCaches`) scanning live active facts (`enemy.Facts.List` where `fact.Active && !fact.IsDisposed && fact is IFactContextOwner`) **once per living enemy per decision**.
    - Reuses `AbilityProfile.Get`, `CombatMath.ParamsOf`, `CombatMath.EstimateAbilityDamage`, and `CombatMath.EffectChance` (no rolls, no actor simulation, no resource spend; preserves `ContextSetAbilityParams` fixed DC/CL, Reflex half, Evasion, DR, energy immunity/resistance, SR, summons, downed allies, and faction). Accumulates per-ally damage across multiple active death triggers on the same enemy before computing `AllyBlastHarm` drop risk. Explicitly classifies dispel/non-damage components as `DamageAndNonDamage` (incomplete) and unread action types as `Unknown`.
    - Wires signed incremental terminal harm (`incrementalKill * partyBlastHarm`) into `TacticalEngine.DamageValue` (and instant-kill / Coup de Grace scoring), so nonlethal chip (`kill == 0`) takes zero penalty, multi-hit/multi-packet attacks count one blast, and mixed-target AoEs combine positive and negative targets honestly.
    - **Encounter-progress guarantee (no `Wait` deadlock):** `Candidate` records `DeathHarm` and `PreDeathValue` when a candidate's value was penalized by death triggers. Normal ranking lets any safer useful action (`>= MinMainValue`: another enemy, heal, protection buff, safe ranged finish, control) win cleanly. **Only** when `chosen == null` (no safer useful action exists at all) does `DeathTriggerProgressFallback` select the least-harmful affordable suppressed attack (validated through `PreflightMainCandidates` and `CommandDispatcher.Run`) and log one bounded `[DeathTrigger]` diagnostic per fight/enemy/outcome.
- **Per-decision cost:** One `O(facts)` blueprint-cache lookup per evaluated living enemy, returning a static empty array on 99%+ of facts. Zero AoE/damage quotes when no enemy carries an active `DeathActions` fact; when present, one quote per `(enemy, decision)` reused across all candidates.
- **What it will NOT do:** No new separation/escape/retreat/corpse-hazard movement policy, no command cancellation or commitment rewrite, no world scan, no rule rolls or resource spending, no cross-fight entity retention, and no claiming a damage-only quote is complete when dispel or unknown actions are present.

### Roadmap Batch 7B — Death-Trigger Safety (`antigravity/roadmap-7b-death-triggers`, stacked on PR #130)

- **Checked source commit:** `bd99830` (`bd9983089c5522fe727156bdd24a714d5d783b85`, clean worktree).
- **Verification ([receipt](competence/ROADMAP_7B_CHECKS.json)):**
  - `dotnet test tests/CompanionAI.Tests -c Release`: **1,250 passed, 0 failed, 0 warnings** (+6 tests in `Roadmap7bDeathTriggerTests`).
  - Python script suites: **27 / 21 / 3 OK**.
  - Release build against real game assemblies: **0 warnings, 0 errors** (`1,507,840` bytes).
  - `ProfileAudit`: **exit 0**, `AUDIT-V050` **36 checks, 0 failures** (+4 `ROADMAP-7B` checks: native IL on `DeathActions`/`ContextActionCastSpell`, real Risen Follower `Electro`/`Slashing`/`Dispel` + `ArchpriestBoss_ZombieStandardVar3` fixtures, compiled routes, and pure progress policy); `fusion.json` and `summon_kits.txt` **byte-identical**.
  - Native harnesses: `ToggleCosts.Native` **98/98**, `TomeBurn.Native` **14/14**, `ToyBoxSpend.Native` **10/10** (0 failures).
  - `SigDump`: **2,126 external signatures** (`+12` verified `Assembly-CSharp.dll` members, `0` removed).
- **Package:** `test-builds/AI-Control-FACC-v0.5.0-dev-audit7b-bd99830-UMM-test.zip`, MVID `99e1eed5-b996-4b87-8b17-a9ede5b862a2`, UMM `0.5.0` (**unplayed**; replaces unplayed `audit7a`; played `review2` preserved).

#### Batch 7B In-Game Replay Checklist

1. **Risen Follower at range vs with melee ally inside 10 ft (TB & RT):**
   - *Scenario:* Spawn a Risen Follower (`ArchpriestBoss_ZombieStandardVar3` or Electro/Slashing/Dispel variants) alongside a normal enemy.
   - *Expected log:* When no ally is inside 10 ft, ranged attacks finish the Risen Follower at full value (`0` penalty). When melee allies stand inside 10 ft, lethal attacks log `[DeathTrigger] ... avoided ... in favor of ...` and party members prefer another target, heal, or protection buff (`Protection from Energy`) over detonating the bomb on hurt teammates; nonlethal chip (`kill == 0`) stays unpenalized.
2. **Damage-immune ally & last explosive enemy progress guarantee (TB & RT):**
   - *Scenario:* Test with a companion carrying *Protection from Energy (Electricity)* (or immunity) beside an Electro Risen Follower, and test finishing the encounter when ONLY one or two Risen Followers remain next to the party with no heals/buffs left.
   - *Expected log:* Immune ally incurs `0` blast harm; when no safer useful action remains, `[DeathTrigger] ... no safer action left; proceeding with least-harmful finish ...` finishes the fight cleanly (picking single-blast over double-blast first) with zero `Wait` deadlocks.

---

### Roadmap Batch 7C — Design Note (Pre-Implementation: Sightless-Archer Local Clear-Sight 5-ft Step)

Written before implementation on `antigravity/roadmap-7c-sightless-archer` (stacked on PR #131). Authorized under lead-engineer mandate in `docs/ANTIGRAVITY_REMEDIATION_PROMPT.md` ("crowd body-blocking and the archer in range without sight").

- **Evidence & native mechanism (`Assembly-CSharp.dll`, `Tactics/TacticalEngine.cs`, `GameInterface/CommandDispatcher.cs`):**
  - When a ranged attacker (or melee reach attacker) is already within weapon reach (`dist <= reach`) of an enemy behind a pillar/corner (`!InRangeNow(unit, enemy.Position, reach, needLos: true)`):
    1. `StepGivesReach` (`TacticalEngine.cs:2816`) probes ONLY along the straight vector `enemy.Position - unit.Position` (`0°`), which runs straight into the obstacle — withholding `FullAttack+5ft` even when a 5-foot lateral step clears line of sight.
    2. `ApproachPoint(unit, target, range)` (`TacticalEngine.cs:2318`) clamps `Math.Min(away.magnitude, range * 0.9f)` and returns `unit.Position` when `dist <= range * 0.9f`, so `Move+Attack` walks straight into cover or gets rejected (`path ends without sight`), falling back to `FindSightSpot` (`80`-spot advance) which spends the Move action without attacking.
  - Native `CommandDispatcher.Run` (`CommandDispatcher.cs:1059`) already selects `TurnController.MovementLimit.FiveFootStep` automatically for any `UnitMoveTo` whose path length `<= turn.GetRemainingFiveFootStepRange(unit)`, and `CommandDispatcher.CanPrepare` / `Run` already enforce `fiveFootOnly` (`pathLength <= GetRemainingFiveFootStepRange(unit) + 0.05f`), preserving the Full-Round action in TB so the unit fires its full attack on the very next tick of the same turn.
- **Existing code extended:**
  - Pure `Tactics/ClearSightStepRules.cs` (linked into `CompanionAI.Tests`): defines `MaxLocalStepSpots = 8`, the 7 lateral offset angles (`±45°`, `±90°`, `±135°`, `180°` — at most `8` total spots including the existing `0°` straight probe), `ShouldSearchLateralStep`, `EffectiveStepRadius`, `ComputeStepOffset`, and `RequiresFiveFootOnlyGuard`.
  - `Tactics/TacticalEngine.cs`:
    - `FindLocalSightStep(TacticalContext ctx, UnitEntityData enemy, float reach, float stepRadius)`: invoked ONLY when `!inReach && !straightStep && dist <= reach && !ctx.NoMovementLeft` with a usable 5-ft step (`TB`: `ctx.CanFiveFoot ? ctx.FiveFootRange * 0.85f : 0f`; `RT`: `ctx.HasMove ? Math.Min(1.5f, ctx.MoveRange * 0.9f) : 0f`). Tests at most 7 lateral spots via exact `UnitCommand.IsUnitCloseEnough(..., needLos: true)`, body clearance (`SpotRules.Takes`), TB `CellFreeAt`, navmesh validity (`IsPositionValid`), and area safety (`EnteringDanger <= 0`), picking the lowest-risk spot nearest the enemy.
    - `AddWeaponCandidates`: when `sightStep.HasValue`, emits the `FullAttack` candidate (`+5ft(sight)`) and/or `Move+Attack` candidate (`+step(sight)`) with `MoveFirst = true`, `MovePoint = sightStep.Value`, `ApproachRadius = 0.15f`, `CheckPath = true`, and `FullAttackApproach = true` (on full attacks).
    - `TacticalEngine.ApproachValidation.cs` (`PreflightMainCandidates`) & `TacticalEngine.Execute`: pass `fiveFootOnly: ClearSightStepRules.RequiresFiveFootOnlyGuard(...)` (`true` in TB when `c.MoveFirst && c.FullAttack && c.FullAttackApproach`), so a lateral 5-ft full-attack step can NEVER accidentally consume a full Move action if the navmesh path around a corner exceeds `FiveFootRange`.
    - `CommandDispatcher.cs`: when `fiveFootOnly` is true on a `UnitMoveTo`, also validates `PathEndVerdict` so the step reaches `sightStep` rather than stopping early behind cover.
- **Per-decision cost:** **Zero** when `inReach` is true, when `dist > reach`, or when straight `StepGivesReach` already succeeds. Only when an enemy is strictly inside weapon reach yet blocked by LoS does it test at most **7** lateral spots (vs `80` in `FindSightSpot`), with zero `ABPath` queries until the candidate wins `SelectedApproachFilter` preflight.
- **What it will NOT do:** Does not touch straight forward steps, melee crowd `FreeSideWalk` (`SpotRules`), `FindSightSpot` long advances, general retreat/commitment policies, or Pure Mage weapon restrictions.

### Roadmap Batch 7C — Sightless-Archer Local Clear-Sight Step (`antigravity/roadmap-7c-sightless-archer`, stacked on PR #131)

- **Checked source commit:** `f5fcd93` (`f5fcd932f0e186870b410981b7a438cb142c1da1`, clean worktree).
- **Verification ([receipt](competence/ROADMAP_7C_CHECKS.json)):**
  - `dotnet test tests/CompanionAI.Tests -c Release`: **1,253 passed, 0 failed, 0 warnings** (+3 tests in `Roadmap7cClearSightStepTests`).
  - Python script suites: **27 / 21 / 3 OK**.
  - Release build against real game assemblies: **0 warnings, 0 errors** (`1,510,400` bytes).
  - `ProfileAudit`: **exit 0**, `AUDIT-V050` **38 checks, 0 failures** (+2 `ROADMAP-7C` route/value checks); `fusion.json` and `summon_kits.txt` **byte-identical**.
  - Native harnesses: `ToggleCosts.Native` **98/98**, `TomeBurn.Native` **14/14**, `ToyBoxSpend.Native` **10/10** (0 failures).
  - `SigDump`: **2,126 external signatures** (`0` added, `0` removed).
- **Package:** `test-builds/AI-Control-FACC-v0.5.0-dev-audit7c-f5fcd93-UMM-test.zip`, MVID `f87b3f22-69b8-42f2-ba51-87ddfb1c6058`, UMM `0.5.0` (**unplayed**; replaces unplayed `audit7b`; played `review2` preserved).

#### Batch 7C In-Game Replay Checklist

1. **Archer in range behind pillar/corner (TB & RT):**
   - *Scenario:* Place an archer (e.g., Lann or Aeiluvetar) within weapon range of an enemy behind a doorway/pillar so line of sight is blocked straight ahead, with a clear line of sight one 5-ft step sideways.
   - *Expected log:* In TB, chooses `FullAttack(...)->...+5ft(sight)` (`Approach: ...` via `FiveFootStep`), keeps the Full-Round action, and fires the full attack immediately on the next tick of the same turn (refusing if the navmesh detour exceeds 5 ft). In RT, sidesteps 1.5 m around the corner instead of walking straight into cover.

---

### Roadmap Batch 7D — Design Note (Pre-Implementation: Ability-Drain Cliff, Restoration & Death Ward Triage + Shifter Form Pounce Credit)

Written before implementation on `antigravity/roadmap-7d-drain-cliff-shifter-pounce` (stacked on PR #132).

- **Evidence & decompiled native mechanism (`Assembly-CSharp.dll`, `44,819` blueprints):**
  - **Ability-score lethality cliff (`ModifiableValueAttributeStat`):** any enabled ability score reduced to `<= 0` via `Damage + Drain` marks the unit for instant death (`UnitState.MarkedForDeath`) even at 100% HP. Currently `TacticalEngine.BadlyHurt` checks `HpPct` and `ValueModel.HalfDrained(ctx.Level, ctx.Drained)` (negative levels), omitting ability-score drain cliffs.
  - **Restoration triage (`ContextActionHealStatDamage`, `ContextActionHealEnergyDrain`):** `Restoration` (`Level4`), `RestorationLesser` (`Level2`), `RestorationGreater` (`Level7`), `KiRestoration`, and `KineticRestorationAbility` use `ContextActionHealStatDamage` (`m_HealType`: `Dice`/`FullHealOneStat`/`HealAllDamage`, `m_StatClass`: `Any`/`Physical`/`Mental`, `HealDrain`, `Value`) and `ContextActionHealEnergyDrain` (`TemporaryNegativeLevelsHeal`, `PermanentNegativeLevelsHeal`: `None`/`One`/`All`). Neither action is currently read by `AbilityProfile` or valued by `ScoreAbility` (Restoration currently earns only fatigue/exhaustion cleanse value).
  - **Death Ward (`AddImmunityToEnergyDrain`):** `DeathWardBuff` (`DeathWard` / `DeathWardCast`) currently reports `unread: AddImmunityToEnergyDrain` in `ProfileAudit`, earning zero protection value against energy-draining enemies (Spectres, Wights, Vampires, Nabassu, *Enervation*).
  - **Shifter Form Pounce (`AddMechanicsFeature { Feature: Pounce }`):** all 7 `ShifterWildShapeGriffon*Buff9/14` grant `AddMechanicsFeature(Pounce)` directly on the buff, and `ShifterWildShapeTigerBuff8/15` grant `Units/Monsters/Leopard/Pounce.jbp` inside `Polymorph.Facts`. `AppraiseShifterForm` currently leaves `Pounce` uncredited.
- **Existing code extended:**
  - Pure `Tactics/DrainAndPounceRules.cs` (linked into `CompanionAI.Tests`): `IsCriticallyStatDrained`, `StatRestorationValue`, `NegativeLevelRestorationValue`, `EnergyDrainRestoredCount`, and `ShifterPounceCredit`.
  - `Tactics/CombatMath.Drain.cs`: `IsCriticallyStatDrained(unit, out worstStat, out worstScore, out worstLoss)` and `OnHitEnergyDrainHp(attacker, victim)` (reusing `OnHitAffliction` + `ValueModel.EnergyDrainEquivalent`).
  - `Tactics/AbilityProfile.cs`: records `StatDamageHeals` (`ContextActionHealStatDamage`) and `EnergyDrainHeals` (`ContextActionHealEnergyDrain`) on `EffectSubject.Target`.
  - `Tactics/TacticalEngine.cs`: extends `BadlyHurt` with `ctx.CriticallyStatDrained` (computed once in `BuildContext` and shown in status summary); adds `RestorationRelief` inside the existing friendly cleanse block in `ScoreAbility` (also setting `outsideItemRestraint` so *Scroll of Restoration* / *Lesser Restoration* saves critically drained allies).
  - `Analysis/BuffParts.cs` + `Tactics/TacticalEngine.Buffs.cs` + `Tactics/TacticalEngine.TypedProtection.cs`: adds `BuffPartKind.EnergyDrainImmunity` for `AddImmunityToEnergyDrain` (moving `DeathWard` out of `unread`) and credits it in `TypedProtectionPerRound` against active energy-drain enemy casts (`OnlyEnergyDrain`) and on-hit energy-drain attackers (`OnHitEnergyDrainHp`) when `!CombatMath.EnergyDrainImmune(ally)`.
  - `Tactics/ShifterFormProjection.cs` + `Tactics/TacticalEngine.Shifter.cs`: adds `GrantsPounce(BlueprintBuff buff, Polymorph form)` (inspecting `buff.GetComponents<AddMechanicsFeature>()` and `form.Facts` with zero GUID hardcoding) and credits `DrainAndPounceRules.ShifterPounceCredit` in `AppraiseShifterForm` when `!ally.State.Features.Pounce` and the form is melee with multiple natural attacks.
- **Per-decision cost:** One 6-stat read in `BuildContext` (`IsCriticallyStatDrained`); `RestorationRelief` runs only on abilities carrying `StatDamageHeals` / `EnergyDrainHeals`; `EnergyDrainImmunity` runs inside the existing `TypedProtectionPerRound` (`<= 8` enemies) only when a buff grants `AddImmunityToEnergyDrain`; `GrantsPounce` inspects blueprint metadata once per appraised form.
- **What it will NOT do:** No new movement or retreat policy (reuses existing `BadlyHurt` caution/withdraw path), no GUID hardcoding for Pounce or Restoration, no crediting Death Ward when no enemy in the fight drains levels or when the ally is already immune, and no crediting Pounce when the caster already has Pounce or the form is ranged.

### Roadmap Batch 7D — Ability-Drain Cliff, Restoration & Death Ward Triage + Shifter Form Pounce (`antigravity/roadmap-7d-drain-cliff-shifter-pounce`, stacked on PR #132)

- **Checked source commit:** `8eae1fe` (`8eae1fef3cad44e1e9765e3555a5888d418f507b`, clean worktree).
- **Verification ([receipt](competence/ROADMAP_7D_CHECKS.json)):**
  - `dotnet test tests/CompanionAI.Tests -c Release`: **1,257 passed, 0 failed, 0 warnings** (+4 tests in `Roadmap7dDrainAndPounceTests`).
  - Python script suites: **27 / 21 / 3 OK**.
  - Release build against real game assemblies: **0 warnings, 0 errors** (`1,516,544` bytes).
  - `ProfileAudit`: **exit 0**, `AUDIT-V050` **41 checks, 0 failures** (+3 `ROADMAP-7D` checks verifying real `Restoration`/`Lesser`/`Greater`, `DeathWardBuff`, and `ShifterWildShapeGriffon*`/`Tiger8` fixtures, compiled routes, and pure rules); `abilities: 4,808, errors: 0` (`valued` **3,184 -> 3,185**, `GUESSED` **306 -> 305** via `WitchHexRegenerativeSinewRestorationAbility`, `DeathWard`/`DeathWardCast` gain `EnergyDrainImmunity` and drop `unread: AddImmunityToEnergyDrain`, zero unexplained rows); `fusion.json` **byte-identical** (`0` diff lines); `summon_kits.txt` shows 11 expected upgrade rows (`guessed` **33 -> 32**, `read with a guessed part` **29 -> 30**).
  - Native harnesses: `ToggleCosts.Native` **98/98**, `TomeBurn.Native` **14/14**, `ToyBoxSpend.Native` **10/10** (0 failures).
  - `SigDump`: **2,133 external signatures** (`+7` verified `Assembly-CSharp.dll` members, `0` removed).
- **Package:** `test-builds/AI-Control-FACC-v0.5.0-dev-audit7d-8eae1fe-UMM-test.zip`, MVID `3bccc0aa-f0e1-40f1-8463-4105b4fc0ca8`, UMM `0.5.0` (**unplayed**; replaces unplayed `audit7c`; played `review2` preserved).

#### Batch 7D In-Game Replay Checklist

1. **Shadow / Spectre ability-score cliff & Restoration triage (TB & RT):**
   - *Scenario:* Fight Shadows or Wights/Spectres with a party carrying *Lesser Restoration* / *Restoration* (spell or scroll) and *Death Ward*.
   - *Expected log:* When a companion's STR (or any enabled attribute) drops to `<= 4` (or half+ lost) even at high HP, `[Tactics]` logs `stat-drained` and `BadlyHurt` offers defensive caution/withdrawal; healers prioritize `Restoration` / `Lesser Restoration` (`restore` reason) on the critically drained ally and never cast it on healthy allies; *Death Ward* earns `EnergyDrainImmunity` protection credit against Spectres/Wights/*Enervation* and `0` drain credit when no enemy drains or the ally is already immune.
2. **Shifter / Ulbrig Pounce form appraisal (TB & RT):**
   - *Scenario:* Start combat with a level 9+ Griffonheart Shifter (Ulbrig) or Tiger Shifter who does not already have Pounce outside form, at > reach distance from enemies.
   - *Expected log:* `[Shifter]` / form appraisal includes `+Pounce ...` credit on Griffon 9/14 and Tiger forms (and omits it if the character already has Pounce or uses base level-4 Griffon).













