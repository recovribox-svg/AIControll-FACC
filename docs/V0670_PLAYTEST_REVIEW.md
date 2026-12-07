# Playtest v0.6.70 Review and `v0.6.70-dev-review1` Fixes

- **Date:** 2026-12-06
- **Branch:** `antigravity/v0670-playtest-fixes` (based on `e7ead00` on `origin/claude/dreamy-pasteur-b9h3rn`)
- **Playtest inputs:** Google Drive folder `Playtest v0.6.70` (`raw_inputs_committed: false`)
  - `Log.txt`: `1,453,534` bytes, `6,747` lines, SHA-256 `b2ca7709ef3a3153b421ca47ab9bff14d09fb45015cf11099980b1b42ce625a9`
  - `combatLog.txt`: `1,245,120` bytes, `30,466` `\n`-lines (`34,403` lines via Python `.splitlines()` due to embedded `\r`), SHA-256 `e0aacaf9e97c5d0be7d0529665411df1e635c3a2c30f365aee0ec6bb205afd35`
  - `Crowd_control_conjuration_sorcerer.txt`: `1,307` bytes, `11` `\n`-lines, SHA-256 `55ff5816a7de58923755ccbaf2c745ceff3a74b37004f372cdf25136b104a293` (companion Conjuration playstyle reference for the AI Role investigation)
- **Build tested in session:** `v0.6.70` (`b83c498`, MVID `a86e42a9-2c26-4c05-8b01-2ba6edb3680b`, **played**)
- **Build fixed in this pass:** `v0.6.70-dev-review1` (code `55d7597`, MVID `cf45d159-0b5c-445e-bf1e-98cc4269ff72`, **`unplayed`**; `Info.json` remains `0.6.70`)

Read with [`docs/TACTICAL_AI.md`](TACTICAL_AI.md#259-v0670-review1-playtest-v0670-review--fixes-6-december-2026-antigravity) §259 and [the competence receipt](competence/V0670_REVIEW1_CHECKS.json). Both combat modes unless noted.

---

## 1. Loaded Build & Session Overview

`Log.txt` confirms the playtest ran stable `v0.6.70` (`b83c498`):

- `Log.txt` `L3`: `[Build] v0.6.70 module=a86e42a9-2c26-4c05-8b01-2ba6edb3680b`
- `Log.txt` `L4`: `Settings loaded successfully`
- **Combat & command summary (`6` fights: `3` TB + `3` RT, `0` AI Control errors/exceptions):**
  - **Fight 1 (`L100..L1398`, TB):** `155` decisions, median `25.5 ms`, `95% 132.7 ms`, slowest `659.8 ms` (`arcan: Explosive Runes/Hideous Laughter->Bandit Necromancer`), total `6,598 ms`; `4` `[Perf] slow decision` traces.
  - **Fight 2 (`L1462..L2581`, TB):** `155` decisions, median `38.7 ms`, `95% 186.2 ms`, slowest `536.1 ms` (`Orvath: 5ft step out of melee`), total `9,706 ms`; `6` `[Perf] slow decision` traces (`2` summons).
  - **Fight 3 (`L2682..L3620`, TB):** `140` decisions, median `31.1 ms`, `95% 227.1 ms`, slowest `485.1 ms` (`Orvath: Grease->Deskari's Executioner`), total `9,117 ms`; `7` `[Perf] slow decision` traces.
  - **Fight 4 (`L3674..L4524`, RT):** `475` RT decisions, median `23.9 ms`, `95% 79.1 ms`, slowest `298.7 ms` (`Orvath: Item:Dragon's Breath (Black)->Vescavor Swarm`), total `14,210 ms` (`207` skipped on cooldown) + `1` initial TB transition decision (`71.1 ms`); `3` `[Perf] slow decision` traces.
  - **Fight 5 (`L4561..L5437`, RT):** `357` RT decisions, median `30.2 ms`, `95% 136.5 ms`, slowest `453.3 ms` (`Orvath: Grease->Brimorak`), total `16,418 ms` (`216` skipped on cooldown); `5` `[Perf] slow decision` traces.
  - **Fight 6 (`L5486..L6702`, RT):** `442` RT decisions, median `24.8 ms`, `95% 130.7 ms`, slowest `604.2 ms` (`Orvath: Item:Dragon's Breath (Black)->Nimble Goblin Archer`), total `18,466 ms` (`310` skipped on cooldown); `4` summons driven, `5` `[Perf] slow decision` traces.
  - **Session totals:** `526` `ISSUED` (`519` combat: `103` `TB/Acting` + `141` `TB/Preparing` + `275` `RT`; plus `7` out-of-combat `RT ApplyPermanentBuffsOutOfCombat`) and `525` `ENDED`.
  - **Errors:** `0` AI Control exceptions; `47` non-mod `[WrathPatches] [Error]` entries on `ClashingRocks` / `OracleGodclawFinalRevelationAbility` at startup.
  - **Perf traces:** `30` `[Perf] slow decision` lines across the 6 fights.
- **Note on v0.6.0/v0.6.70 features in play:** `Aid Another` / turn-based and real-time Magus follow-ups, Griffon Shifter aspects, Demon mythic summon kits, and `AreaCrossing` avoidance (`30` `[Approach] ... withheld before issue/boost (the path walks into ...)` lines) all exercised cleanly without crashes.

---

## 2. Diagnosed Findings & Fixes in `v0.6.70-dev-review1` (`55d7597`)

### Finding #1 — Magus `Spellstrike` / `Spell Combat` silent toggle-off no-op & wasted re-evaluation cascade

- **Observed behavior (`Log.txt` `L981..L987`, `L1268`):**
  - On Turn 3 (`L981`), `Drow Magus` tried `Disable Spellstrike for Scorching Ray->Kerdrin the Mutineer` (`13.4`), logged `[Toggle] Drow Magus: Spellstrike off` (`L982`), then immediately fell through to `Disable Spell Combat` (`L983..L984`) and **still** executed `Scorching Ray->Kerdrin the Mutineer(dmg) [native Ranged Spell Combat]` (`L985..L987`). On Turn 5 (`L1268`), `Disable Spellstrike` again remained in the option list against `FullAttack(2)`.
- **Root cause (verified in native IL of `Assembly-CSharp.dll`):**
  - `AddMagusMechanicPart.OnActivate()` unlocks `UnitPartMagus.Feature` (`SpellCombat`/`Spellstrike`) and sets `m_Active = true` immediately on equipping/activating the archetype feature, even before its `ActivatableAbility` has `IsStarted == true` or an `AppliedBuff`.
  - Native `ActivatableAbility.OnDidTurnOff()` returns immediately when `!IsStarted`, and `SetMagusFeatureActive.OnTurnOff()` fires only when `Stop()` removes `AppliedBuff` with `DeactivateImmediately`. Thus setting `toggle.IsOn = false` silently left `feature.Active == true`, while `TacticalEngine.Toggles.ExecuteToggle` recorded the toggle off (`CombatMemory.RecordToggle`) without checking `magusFeature.Active` or invalidating cached `Magus` state (`MagusStateChanged()`).
- **Fix (`55d7597`):**
  - [`Tactics/MagusToggleRules.cs`](../Tactics/MagusToggleRules.cs): added pure rule `CanChangeNow(featureActive, isOn, isStarted, hasAppliedBuff, deactivateImmediately)`. Switching an active mode off now requires `isOn && isStarted && hasAppliedBuff && deactivateImmediately`; switching on requires `!isOn`.
  - [`Tactics/TacticalEngine.Magus.cs`](../Tactics/TacticalEngine.Magus.cs): `AddMagusCastPlansCore` gates candidate generation through `MagusToggleRules.CanChangeNow(...)`.
  - [`Tactics/TacticalEngine.Toggles.cs`](../Tactics/TacticalEngine.Toggles.cs): `ExecuteToggle` checks `magusFeature.Active` after setting `toggle.IsOn = false`, failing cleanly (`"the game kept the Magus mode active"`) without recording a false toggle-off or logging `[Toggle] ... off`, and invokes `MagusStateChanged()` on both Magus toggle-off and toggle-on.

### Finding #2 — Preflight `LastAreaCrossing` handoff & detour lateral clearance margin

- **Observed behavior (`Log.txt` `L468`, `L507`, `L919..L921`, `L2060..L2062`, `L2434..L2438`, etc.):**
  - `30` `[Approach] ... withheld before issue/boost (the path walks into ...)` lines occurred across the 6 fights.
  - At `L2434..L2438` (`Tripper R5`), `PreflightMainCandidates` withheld `Aid Another` and `Bull Rush` because native pathfinding clipped `Cloudkill` (`CommandDispatcher.CanPrepare` set `CommandDispatcher.LastAreaCrossing`), yet `PreflightMainCandidates` neither forwarded `LastAreaCrossing` to `CombatMemory.NoteAreaCrossing` nor checked whether `PlanApproachMiss` detour spots hugged the hazard boundary tightly enough for a navmesh curve to clip back into it. `Tripper` fell through `IdleAdvanceCandidates` (`idle advance unavailable`) and ended its turn idle (`END TURN`) even with `Aid Another` worth `1.9`.
- **Root cause:**
  - `SelectedApproachFilter.Apply` evaluates its `rejected` callback before `IdleAdvanceCandidates` runs (`TacticalEngine.ApproachValidation.cs`), so `TacticalDriver`'s late `NoteAreaCrossing` arrived too late for the current decision's `AddAdvanceCandidate` (`[through X]`) fallback.
  - `PlanApproachMiss` (`TacticalEngine.cs`) accepted any detour point whose straight approach segment stayed at radius `> 0f` without preferring spots with extra lateral clearance around `directArea`, letting short spots that graze the area boundary beat cleaner wide detours.
- **Fix (`55d7597`):**
  - [`Tactics/TacticalEngine.ApproachValidation.cs`](../Tactics/TacticalEngine.ApproachValidation.cs): clears `CommandDispatcher.LastAreaCrossing` before `CommandDispatcher.CanPrepare` and, in `rejected` on `WalksIntoAreaFailure`, calls `CombatMemory.NoteAreaCrossing(ctx.Unit, c.Target, crossing.From, crossing.To)` when `crossing != null && crossing.Unit == ctx.Unit` on enemy targets with `(c.CheckPath || c.MoveFirst)`.
  - [`Tactics/SpotRules.cs`](../Tactics/SpotRules.cs): added `DetourAreaMargin = 0.75f`, `GrazingDetourPenalty = 1.5f`, and `DetourCost(riskCost, walk, grazedArea)`.
  - [`Analysis/AoeDangerAnalyzer.cs`](../Analysis/AoeDangerAnalyzer.cs): added `margin` overloads `EnteringDanger(unit, from, to, float margin, out string name)`, `EnteringDangerCore(..., float margin)`, `PendingCovers(..., float margin)`, and `PendingOnWay(..., float margin)` while keeping existing 3-arg signatures untouched.
  - [`Tactics/TacticalEngine.cs`](../Tactics/TacticalEngine.cs): `PlanApproachMiss` probes `AoeDangerAnalyzer.EnteringDanger(unit, unit.Position, point, SpotRules.DetourAreaMargin, out _)` when `directArea != null` and ranks candidate spots with `SpotRules.DetourCost`.

### Finding #3 — Cone/Line aim `AbilityExecutionContext` allocation storm

- **Observed behavior (`Log.txt` `L1851`, `L2093`, `L2098`, `L6701`):**
  - Cones and lines were major contributors to `Orvath`'s `30` slow decisions (`up to 604.2 ms` at `L6701` and `485..536 ms` in TB Fights 2–3):
    - `L2098` (`Orvath R3`): `Dragon's Breath (Black)` inspected **`79` `AbilityExecutionContext`s** (`43.0 ms`, `+1,568 KB`, `29 damage estimates`), followed by `Blue` (`79` contexts, `25.0 ms`, `+1,260 KB`) and `Brass` (`79` contexts, `21.4 ms`, `+1,128 KB`).
    - `L2093` (`Orvath R3`): `Torrent` built **`24` contexts** (`34.4 ms`); `Dragon's Breath (Black)` **`73` contexts** (`27.5 ms`, `+1,236 KB`).
- **Root cause:**
  - `ScoreAbility`, `ConeAimPastAllies` (6 turned angles), and `LineAimAlong` constructed a brand-new native `AbilityExecutionContext` via `ProjectileArea.TryCreate` / `ProjectileCone.TryCreate` / `ProjectileLine.TryCreate` on every target and turned aim even when casting from the exact same `castOrigin` (`!needsMove`), allocation-churning `70+` contexts per spell per decision.
- **Verified native contract:**
  - Inspected IL of `AbilityDeliverProjectile.WouldTargetUnitCone`, `WouldTargetUnitLine`, `CanTargetUnit`, and `GetProjectileRange` in `Assembly-CSharp.dll`: none read `context.MainTarget` or `context.ClickedTarget` (only `MaybeCaster`, `Params`, `Ability`, and explicit `launchPosition`/`direction`/`distance` parameters).
- **Fix (`55d7597`):**
  - [`Tactics/ProjectileLine.cs`](../Tactics/ProjectileLine.cs) & [`Tactics/ProjectileCone.cs`](../Tactics/ProjectileCone.cs): added `Vector3 Origin { get; }` and `bool WithAim(Vector3 aimPoint, out IProjectileArea area)` to `IProjectileArea` plus typed `WithAim` methods on `ProjectileCone.Query` and `ProjectileLine.Query` reusing the existing native `AbilityExecutionContext`, `Range`, `Blueprint`, and `CanTargetUnit` state at fixed origin.
  - [`Tactics/TacticalEngine.ConeAim.cs`](../Tactics/TacticalEngine.ConeAim.cs) & [`Tactics/TacticalEngine.LineAim.cs`](../Tactics/TacticalEngine.LineAim.cs): added optional `baseCone` / `baseLine` parameters so turned cone aims (`6` `ConeTurns`) and line aims reuse the already-constructed same-origin query (`HashSet` membership checks in `ConeAimPastAllies`).
  - [`Tactics/TacticalEngine.cs`](../Tactics/TacticalEngine.cs) & [`Tactics/TacticalEngine.Magus.cs`](../Tactics/TacticalEngine.Magus.cs): kept a single `ScoreAbility` method signature (avoiding reflection `AmbiguousMatchException` in audit checks) with `ref IProjectileArea reusableArea`, sharing a local `sameOriginArea` across `!needsMove` casts and turned aims in `EvaluateAbility` while keeping `0` new fields on `TacticalContext` (`BUFF-CONTEXT` remains `0` bytes).

### Finding #4 — `DefenceOf` spellcaster-threat inflation on AC buffs

- **Observed behavior (`Log.txt` `L726..L727`, `L1579`, `L5527`, `L5622`, `L5897..L5898`):**
  - Defensive AC buffs (`Mage Armor`, `Shield of Faith`, `Shield`) were overstated when casting/necromancer enemies (`Bandit Necromancer`, `Bandit Conjurer`, `Skeletal Spellcaster`) drove the fight's threat total:
    - `L726..L727`: `Seelah R1` priced `Mage Armor->Tripper` at `16.2` (`attack defences use 10.8/rd at 55%`) against casters/swarms, beating `Item:Cloudkill` (`9.7`) and `Enlarge Person->Wenduag` (`9.6`).
    - `L5897..L5898`: `Drow Magus RT2` priced `Item:Shield of Faith->Drow Magus` (`AC +2`, `takes 20.1/rd`) at `5.5` over `4.6` rounds when facing multiple spellcasters.
- **Root cause:**
  - `TacticalEngine.Buffs.DefenceOf` excluded swarm AoE damage (`SwarmSpaceOf`), but counted spell-heavy casters in `attackThreat`, `attackWeight`, and `top` as if 100% of their damage arrived as weapon attack rolls mitigated by AC and Mirror Image. A spellcaster whose threat is `90–100%` spells/heals could even become `top`, supplying its weak backup staff/crossbow `EnemyHitChance` (`FirstHitChance`) to price AC mitigation for the whole incoming damage budget.
- **Fix (`55d7597`):**
  - [`Tactics/ValueModel.cs`](../Tactics/ValueModel.cs): added pure rule `AttackThreatShare(float weaponOffence, float spellOrHealOffence)` (returns `1f` if unassessed/non-casting or `weapon >= spell`, `0f` if pure caster, else `weapon / (weapon + spell)`).
  - [`Tactics/EnemyThreat.cs`](../Tactics/EnemyThreat.cs): added O(1) dictionary lookup `AttackThreatShare(UnitEntityData enemy)` reading the already-computed `Assessed` record.
  - [`Tactics/TacticalEngine.Buffs.cs`](../Tactics/TacticalEngine.Buffs.cs): `DefenceOf` scales each enemy's `attackThreat` / `attackWeight` contribution and selects `attackTop` separately by `EnemyThreat.AttackThreatShare(enemy)`, keeping pure casters out of AC/image mitigation while leaving `TryArmorProtectionFromQuote`, total `Incoming`, DR, and energy/save danger unchanged.

### Finding #5 — Non-control `AreaBuff` (`Cloudkill`) mobile stay cap & RT tick weighting

- **Observed behavior (`Log.txt` & `combatLog.txt`):**
  - `Item:Cloudkill` was issued **`16` times (`7` TB + `9` RT)** with **`14` completed casts (`7` TB + `7` RT, `acted=True`)**, often scoring `118.6..400.5` (`L1511`, `L1579`, `L1894`, `L4625`, `L5527`).
  - Across all `14` completed casts in Fight 2–6, **`combatLog.txt` records `0` enemy Cloudkill saves or damage ticks** — enemies simply walked out before `NewRound` fired (`AbilityAreaEffectBuff` removes `CloudkillBuff` on `OnUnitExit`, and `Activated` does nothing above `6` HD).
  - Meanwhile, lingering friendly `Cloudkill` between Fight 3 and Fight 4 killed allied `Bandit` (`CR5_Bandit_Human_RogueMelee_Male`, `<=6` HD) and `Tripper` (`AnimalCompanionUnitWolf`, `<=6` HD) out of combat (`combatLog.txt` `\n`-lines `15713..15769`: 5 Fortitude saves, failing at `5` and `15` vs DC `17` just before `[AutoDismissSpell]` cleared `CloudkillArea` at `Log.txt` `L3666..L3667` and Fight 4 initialized at `L3674`/`15771`).
- **Root cause:**
  - In TB (`!realTime`), `MovingAreaRules.StayRounds` returned the full fight horizon (`<= 6` rounds), so `TryPeriodicDamage` (`TacticalEngine.FusionPeriodic.cs`) credited up to 6 rounds of `Cloudkill` Constitution drain on mobile `>6` HD enemies even though `Cloudkill` provides zero movement control (`ControlStrength == ControlStrength.None`, `Pit == null`).
  - In RT, mobile enemies still received full `NewRound` periodic weight despite the 6-second interval before the first tick and immediate buff removal on exit.
- **Fix (`55d7597`):**
  - [`Tactics/MovingAreaRules.cs`](../Tactics/MovingAreaRules.cs): added `AreaBuffMobileStay(float rounds, bool recipientHeld, bool areaControls)` (caps mobile units in non-control area buffs to `Math.Min(rounds, 1f)`) and `MobileAreaBuffTickWeight(bool recipientHeld, bool areaControls, bool realTime)` (`0.35f` in RT for unheld mobile targets in non-control area buffs; `1f` otherwise).
  - [`Tactics/TacticalEngine.FusionPeriodic.cs`](../Tactics/TacticalEngine.FusionPeriodic.cs): inside `TryPeriodicDamage`'s `AreaBuffs` loop (after `MovingAreaStay` and **strictly gated on `!assumeUnknown`** so companion friendly-fire safety keeps full unreduced horizon), caps `rounds` and weights scheduled/periodic tick damage (`roundWeight` parameter on `PeriodicCarrierDamage` and `CarrierDamage`), leaving `Activated` instant kills (`<=6` HD) unscaled and held/controlled targets (`CombatMath.IsDisabled` or `CantMove`/`MovementBan`/`Prone`/`!CanMove`) untouched.

---

## 3. Notable Observation Left Out of Scope (Follow-up Candidate)

- **Lingering friendly ground hazards after combat (`Bandit` & `Tripper` deaths, `combatLog.txt` `15713..15769`):** even with the external `AutoDismissSpell` mod installed (`Log.txt` `L1396`, `L2578`, `L3618`, `L3666..L3668`), allies crossed a lingering friendly `CloudkillArea` between Fight 3 and Fight 4 before dismissal completed. Adding in-combat or post-combat `Dismiss Spell` awareness when an active party hazard harms/blocks allies with no enemies inside is a clean future feature candidate, kept separate from this bugfix pass.

---

## 4. Offline Verification Summary (`55d7597`)

All checks below ran on the clean, committed worktree at `55d7597` (`55d7597df6e1d523e3654f1c4e5dca4b342d5f57`), diffed against clean baseline `e7ead00` (`origin/claude/dreamy-pasteur-b9h3rn`, `v0.6.70`):

- **Unit tests (`dotnet test tests/CompanionAI.Tests -c Release --nologo`):** `1,458` passed, `0` failed, `0` skipped (`+15` new tests in [`tests/CompanionAI.Tests/V0670PlaytestFixesTests.cs`](../tests/CompanionAI.Tests/V0670PlaytestFixesTests.cs)).
- **Script tests:** `27/21/3` passed (`BlueprintInventory 27`, `InvocationLedger 21`, `ProfileAudit 3`).
- **Release build:** `0 Warning(s), 0 Error(s)` (`CompanionAI_Pathfinder.dll`, `1,624,064` B, MVID `cf45d159-0b5c-445e-bf1e-98cc4269ff72`, SHA-256 `0594982a284aa174c17409b2b42dd5b7a8a55fa9f23fd1ec01c6c9265e724257`).
- **`ProfileAudit`:** `exit 1` solely from **`1` pre-existing blueprint-export gap** identical to `e7ead00` baseline:
  - `V0670-AFFLICTION` `8/9` (`RetrieverEyerRay_Petrify=wrong`: `Common/Petrified` `ea0361160ee769242b6de33b4e82c093` is absent from the offline 44,819-blueprint dump; present in Claude's 45,244-blueprint dump).
  - **All other sections passed with `0` failures (`2,050` standard-summary checks across `85` sections + `ITEM-READING` `46/46`):** including **`V0670-REVIEW1 5/5`**, `V060-REVIEW6 6/6`, `V060-REVIEW5 7/7`, `AUDIT-V050 43/43`, `BUFF-DEFENCE 19/0`, `COVERAGE7-FOLLOWUPS 20/0`, `COVERAGE8-REVIEW 25/0`, `BUFF-CONTEXT 39/0` (`0` bytes on `10,000` warm calls), `FUSION-CONE 34/0` (`0` bytes), `LINE 22/0`, `CARRIERS 29/0`, `PERIODIC 13/0`, `MAGUS 32/0`, `ELDRITCH-ARCHER 29/0`, `SUMMON-KITS 8/0`, `ITEM-READING 46/0` (`50 read, 28 flat guess, 51 worth 0, 41 kept unread`).
- **Baselines vs `e7ead00`:**
  - `SigDump`: `2,179` references (`e7ead00`: `2,179`); **`sigs.diff` = `0` lines**.
  - **`fusion.diff` = `0` lines** (byte-identical).
  - **`summon_kits.diff` = `0` lines** (byte-identical).
  - **`report.diff` = `27` lines**: ONLY `+V0670-REVIEW1 5/5` (7 lines) and `BLOCKLIST` timing noise.
- **Native harnesses (`ToggleCosts.Native`, `TomeBurn.Native`, `ToyBoxSpend.Native`):**
  - All three compiled with `0` errors against `55d7597`, ran their initial `ProfileAudit` call (`loaded 44819, failed 1, allowed 1`), and exited `1` before their `98 / 14 / 10` assertions because `V0670-AFFLICTION` returned `audit != 0` on the missing `Common/Petrified` blueprint. **Blocked offline (`blocked_by_dump_gap`); ask Claude to run `ProfileAudit` + `98/14/10` harnesses against the 45,244-blueprint dump.**
- **Packaged UMM test build (`gameplay_status: "unplayed"`):** `test-builds/AI-Control-FACC-v0.6.70-dev-review1-55d7597-UMM-test.zip` (removed unplayed when [v0.7.0 review1](../test-builds/AI-Control-FACC-v0.7.0-dev-review1-5b5b41f-UMM-test.zip), which contains it, replaced it; in git history at `5b5b41f`) (`663,004` B, ZIP SHA-256 `4c20385e3ed262c10ab3560a5f88516806771890f8213dd32364c31fd2efc94d`, UMM `0.6.70`). Played [`test-builds/AI-Control-FACC-v0.6.70-dev-test1-b83c498-UMM-test.zip`](../test-builds/AI-Control-FACC-v0.6.70-dev-test1-b83c498-UMM-test.zip) is retained.

---

## 5. Unresolved Limits & Focused In-Game Test Steps (`55d7597`)

- `v0.6.70-dev-review1` (`55d7597`) is **`unplayed`** in-game (`gameplay_status: "unplayed"`), and offline native harnesses are `blocked_by_dump_gap` pending Claude's 45,244-blueprint run.
- Replay in both **Turn-Based** and **Real-Time**:
  1. **Startup identity:** install `test-builds/AI-Control-FACC-v0.6.70-dev-review1-55d7597-UMM-test.zip` and verify `Log.txt` logs:
     `[Build] v0.6.70 module=cf45d159-0b5c-445e-bf1e-98cc4269ff72`.
  2. **Magus toggles:** test a Magus (`Drow Magus` or `Regill`/custom Magus) in TB and RT when switching between ranged rays (`Scorching Ray`) and weapon attacks; confirm `[Toggle] ... Spellstrike/Spell Combat off` never fires redundantly twice in the same round without changing `Feature.Active`, and `ExecuteToggle` cleanly skips unstarted toggles.
  3. **Area crossings & detours:** fight in fights with `Acid Fog` / `Cloudkill` / `Grease` between melee allies (`Tripper`, `Wenduag`, `Bandit`) and enemies; confirm preflight-refused approaches trigger `[through ...]` / clean detour spots instead of falling through `idle advance unavailable` to `END TURN`.
  4. **Cone/line context reuse & latency:** repeat multi-enemy encounters with `Orvath` (`Dragon's Breath`, `Torrent`, `Fan of Flames`) and compare `[Perf] slow decision` allocations/contexts against `v0.6.70` (`79` contexts / `+1,568 KB` at `L2098`; `604.2 ms` at `L6701`).
  5. **`DefenceOf` vs casters:** in early rounds against caster/mixed packs (`Bandit Necromancer`, `Conjurer`, `Skeletal Spellcaster`), confirm `Mage Armor` / `Shield of Faith` scores remain sensible and no longer spike solely off spellcasters' threat.
  6. **Cloudkill mobile valuation:** test `Item:Cloudkill` (on `Seelah` / `Orvath`) against mobile `>6` HD enemies vs held/disabled/`<=6` HD targets in TB and RT; confirm mobile non-controlled enemies no longer inflate `Cloudkill` to `200..400+`, while allied `AvoidFriendlyFire` protection and `<=6` HD instant kill valuation remain intact.

---

## 6. Claude's review (7 December 2026)

PR #141 was reviewed against the supplied game assembly and merged into development (merge `01c15af`; its tree equals the PR
head `cdf280c`). No code was changed. The detailed findings are in [`docs/TACTICAL_AI.md`](TACTICAL_AI.md) §259 (Review).

- **The five fixes match the game.** The Magus guard matches the native toggle lifecycle of the two stock Magus toggles. The
  crossing is read for the candidate just refused. The cone and line queries never read the aim. The Cloudkill cap reaches
  enemies only; allies keep the uncapped friendly-fire estimate.
- **One calibration, not a rule:** the real-time Cloudkill tick weight of 0.35 comes from this playtest (14 casts, no enemy
  tick). Replay step 6 checks it.
- **The checks blocked offline now pass** on the full stock data (45,244 blueprints):
  - ProfileAudit exit 0: `V0670-AFFLICTION` 9/9, `V0670-REVIEW1` 5/5. Every other line equals v0.6.70; the Fusion matrix and
    summon detail are byte-identical.
  - The packaged DLL gives the same report.
  - Native harnesses 98/14/10.
  - SigDump 2,179, identical to v0.6.70.
- **The package is unchanged:** `test-builds/AI-Control-FACC-v0.6.70-dev-review1-55d7597-UMM-test.zip`, MVID
  `cf45d159-0b5c-445e-bf1e-98cc4269ff72`. The replay steps in section 5 stand.
