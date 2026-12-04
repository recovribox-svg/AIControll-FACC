# Playtest v0.6.0 (`review2`) Analysis and `v0.6.0-dev-review3` Fixes

- **Date:** 2026-12-04
- **Branch:** `antigravity/v060-review5-playtest` (Draft PR `#136`, base `32ae4fb` on `claude/dreamy-pasteur-b9h3rn`)
- **Playtest inputs:** Google Drive folder [`Playtest v0.6.0`](https://drive.google.com/drive/folders/1sUV1zU67KIROLHqtpzOrGWORDUgKn6js) (`raw_inputs_committed: false`)
  - `Log.txt`: `1,526,405` bytes, `6,628` lines, SHA-256 `82dfe1560ec5d546d013d289034bd089ffd17134c657e2c4fa3f8a9a1b0a8232`
  - `combatLog.txt`: `1,293,123` bytes, `34,622` lines via Python `.splitlines()` (`31,089` `\n`-lines due to mixed `\r`/`\n` line endings), SHA-256 `b516d35c58dc415ee073f3f7fa64a4a298b75354746e029d496e4e601356493e`
- **Build fixed in this pass:** `v0.6.0-dev-review3` (`fb1d351`, MVID `2a587fb6-a267-4940-9f7e-c9b664599e1d`, **`unplayed`**)
- **Claude's review:** `v0.6.0-dev-review4` (`3425ea8`, MVID `138670e9-a324-48ee-99b2-1b3715898fb2`, **`unplayed`**) replaces it; see [section 7](#7-claudes-review-and-review4-4-december-2026-claude).

---

## 1. Loaded Build & Session Overview

`Log.txt` confirms the playtest ran the intended `v0.6.0-dev-review2` (`9a29231`) binary cleanly:

- `Log.txt` L3: `[Build] v0.6.0 module=ee8a757f-b7b9-4e9d-bd2c-13c008e0cda1`
- `Log.txt` L4: `Settings loaded successfully`
- `Log.txt` L6–L25: all 13 Harmony patches active
- **Combat & command summary (`4` fights, `0` party deaths):**
  - **Fight 1 (`L180..1150`, TB):** `53` issued / `52` ended, `92` decisions
  - **Fight 2 (`L1252..2688`, TB):** `161` issued / `161` ended, `290` decisions
  - **Fight 3 (`L2791..4223`, RT):** `140` issued / `141` ended, `570` decisions
  - **Fight 4 (`L4317..6568`, RT):** `307` issued / `306` ended, `887` decisions
  - **Session totals:** `670` `ISSUED` (`661` combat: `447` RT / `214` TB, plus `9` OOC `RT ApplyPermanentBuffsOutOfCombat`); `668` `ENDED` (`486` `Success`, `175` `Interrupt`, `7` `Fail` — `660` combat + `8` OOC)
- **Exceptions & recoveries:** `0` AI Control exceptions (`2` unrelated `WrathPatches [Error]` logs on `ChannelPositiveHarm` at `L194` and `L1521`; `6` RT `Stuck command` cancellations handled cleanly at `L3628`, `L3701`, `L4844`, `L5593`, `L5619`, `L5708`).

---

## 2. Live Verification of `v0.6.0-dev-review2` (`9a29231`) Fixes

1. **`Detonate` self-harm guard:** `0` casts and `0` self-damage across the entire session; `Log.txt` `L4241` directly shows `best 0 (no positive effect)`.
2. **`Aid Another` & `Charge` target validation:** `36` `Aid Another` casts and `3` `Charge` casts all targeted real enemies.
3. **`review1 -> review2` performance comparison (`Log.txt` telemetry):**

| Metric | `v0.6.0-dev-review1` (`39fd7ae`) | `v0.6.0-dev-review2` (`9a29231`) |
|---|---:|---:|
| Slow decisions | `40` (`13,523 ms`) | `24` (`8,929 ms`) |
| Approaches planned | `1,137` (`4,249.6 ms`, `31.4%`) | `535` (`1,736.5 ms`, `19.4%`) |
| Spot searches | `583` (`2,583.3 ms`, `19.1%`) | `257` (`742.1 ms`, `8.3%`) |
| `Aid Another` slow hits | `13` (`1,224.2 ms`) | `3` (`154.6 ms`) |
| `Light` slow hits | `7` (`664.4 ms`) | `0` |
| Allies re-read | `45,896` (`4.1%` skipped; `24/40` zero-skipped) | `15,027` (`11.8%` skipped; `8/23` zero-skipped; e.g. `16/sk=400` in Fight 1) |

---

## 3. Bug #1 — Stale Post-Domination Friendly-on-Friendly Attacks of Opportunity (`19` AoOs, `158` FF HP)

### Evidence in `combatLog.txt`
Out of `20` `ours<->ours` AoOs logged in `combatLog.txt` (lines numbered on Python `.splitlines()`, 1-indexed):

- Only `1` AoO occurred while an actor was actively dominated (`CL22190`: dominated `arcan` vs `Bandit Alchemist`).
- The remaining **`19` AoOs were stale friendly-on-friendly AoOs** between allied party members/summons after domination expired or was dispelled, inflicting **`158` friendly-fire HP**:
  - **`135` HP on `Seelah[7335]`:** `Wenduag 45` (`CL27301`, `CL32995`, `CL34381`), `Derakni[3F452] 63` (`CL27303`, `CL32997`, `CL34383`), `Vrock[3F4CC] 19` (`CL27305`), `ShadowDemon[3F5C5] 8` (`CL27307`), causing `3` concentration failures (`CL27482`, `CL33105`, `CL34449`) right after `CL27294` (`casting defensively check failed`).
  - **`12` Sneak Attack HP on `arcan[23359]`:** `CL27907` / `CL27949` amidst `CL27903..27907` and `CL29568..29574`.
  - **`11` HP on allied `Babau[3E989]` from `Wenduag`:** `CL10896` (`7` dmg) and `CL13155` (`4` dmg) post-dispel.
  - **`3` friendly misses:** `CL4506` (`Wenduag -> Babau[3E9C1]`), `CL4508` (`Babau[3E9C1] -> Wenduag`), `CL26377` (`Seelah -> Wenduag`).

### Root Cause (`Assembly-CSharp.dll`)
Direct IL/decompilation inspection of `Assembly-CSharp.dll` confirmed:

1. `ChangeFaction.OnTurnOff` raises `IUnitFactionHandler.HandleFactionChanged` without clearing `m_EngagedUnits` or `m_EngagedBy` on `UnitCombatState`.
2. Neither `UnitEngagementExtension.IsEngage` nor `UnitCombatState.AttackOfOpportunity` checks `IsEnemy`, so stale engagement links from a temporary faction flip continue triggering friendly AoOs long after the actor returns to the player faction.

### Fix (`review3`, `fb1d351`)
- [`Tactics/TurnedAllyRules.cs`](../Tactics/TurnedAllyRules.cs): added `SkipNonEnemyOpportunityAttack(bool attackerIsEnemyOfTarget)` returning `!attackerIsEnemyOfTarget` (preserving existing 2-arg `SkipOpportunityAttack` for active-domination turned-ally rules).
- [`GameInterface/TurnedAllyPatch.cs`](../GameInterface/TurnedAllyPatch.cs):
  - Updated `TurnedAllyOpportunityAttackPatch.Prefix` to gate any non-enemy AoO (`!attacker.IsEnemy(target)`) with diagnostic logging via `SuppressNonEnemyAooLog`.
  - Added `ClearStaleNonEnemyEngagements(UnitEntityData)` scanning `CombatState.EngagedUnits` and `CombatState.EngagedBy` to call `UnitCombatState.Disengage` whenever `!unit.IsEnemy(other)`.
- [`GameInterface/CustomBrainPatch.cs`](../GameInterface/CustomBrainPatch.cs): subscribed `CombatEventHandler` to `IUnitFactionHandler.HandleFactionChanged` and invoked `TurnedAllyOpportunityAttackPatch.ClearStaleNonEnemyEngagements`.

---

## 4. Perf #2 — Heap Spikes (`+46.6 MB`), GC Pauses (`3`), Condition/SR Context Allocations & Cone Raycasts

### Evidence in `Log.txt`
- **Decision heap spikes:** up to `+46.6 MB` in single decisions (`L4798 +47,752 KB`, `L1731 +29,132 KB abHeap`, `L3158 +29,552 KB abHeap`).
- **`3` major GC pauses:** `L186 -180,996 KB`, `L778 -121,768 KB`, `L3181 -153,684 KB`.
- **Drivers:** repeated per-candidate `ConditionsChecker` evaluations and `AbilityExecutionContext` allocations (`Explosive Runes` / `Color Spray` `973` contexts at `L3158`, `Color Spray` `659` contexts at `L4798`, `Haste` `598` contexts at `L3181`, `Hypnotism` `453` contexts at `L1731`) plus `12,545` `SR_new` forecasts across the `24` slow decisions (up to `1,148` in `L4798`).
- **IL verification:** scanning `Assembly-CSharp.dll` confirmed `ContextConditionIsMainTarget` is the ONLY condition among the `44` `SafeConditions` that reads `MainTarget` or `ClickedTarget`.

### Fixes (`review3`, `fb1d351`)
- [`Tactics/AbilityProfile.cs`](../Tactics/AbilityProfile.cs):
  - Introduced aim-free `CheckerKey` caching for checkers where `!CheckerReadsMainTarget(checker)` and `!CheckerHasSharedHitDice(checker)`, sharing a single per-frame `ConditionContext` instead of allocating fresh `AbilityExecutionContext` instances per candidate spot/target.
  - Cleared shared `ConditionContexts` in `ClearConditionCache()`.
- [`Tactics/CombatMath.cs`](../Tactics/CombatMath.cs) & [`Analysis/HitChanceCalculator.cs`](../Analysis/HitChanceCalculator.cs):
  - Added shared per-frame `SrContext` cache (cleared in `ClearCombatCaches()` and `InfusionStateChanged()`).
  - Added zero-immunity non-SR fast-path using `UnitPartSpellResistance.Immunities` (`get_Immunities()`) in `HitChanceCalculator.CalculateSpellResistance`, while preserving the `readPenetrationWithoutResistance` path.
- [`Tactics/ProjectileCone.cs`](../Tactics/ProjectileCone.cs):
  - Guarded native sight raycasts inside `ProjectileCone.Query.Reaches` with a `HorizontalDistance` pre-check before invoking the raycast.

---

## 5. Verification Summary (`v0.6.0-dev-review3`, `fb1d351`)

All offline & static verification checks passed on the frozen commit `fb1d351` (`fb1d35190613f13e6f4371903bfee2c5d5a5e402`):

- **Unit tests:** `1400 passed, 0 failed, 0 skipped` (`+6` new test cases in `tests/CompanionAI.Tests/V060Review3Tests.cs`)
- **Script tests:** `27/21/3 passed` (`BlueprintInventory 27`, `InvocationLedger 21`, `ProfileAudit 3`)
- **Release build:** `0 Warning(s), 0 Error(s)` (`CompanionAI_Pathfinder.dll`, MVID `2a587fb6-a267-4940-9f7e-c9b664599e1d`, SHA-256 `c1577c572d15ebfc5134be1239528b7cfe60593e40cdd64dff88c68883a2e107`, size `1,576,960` B)
- **`ProfileAudit` (`44,819` blueprints, `1` allowed failure `AchaekekSacredWeaponFeature.jbp`, `4,808` abilities, `0` errors):** exit `0`, `0` `FAILED` lines; new `V060-REVIEW3 7/7`, plus `V060-REVIEW2 7/7`, `V060-REVIEW 7/7`, `V0580-REVIEW3 15/15`, `V0580-REVIEW2 24/24`, `V0580-REVIEW 28/28`, `AUDIT-V050 43/43`, `V0370-FEATURES5 10/10`, `GRAPPLE 58/0`, `GRIFFON-ATTACK 47/0`, `GRIFFON-MODES 29/0`, `STATIC-DEBUFF 17/17`, `COUP-REACH 32/32`, `TELEPORT-APPROACH 12/12`, `HD-POOL 26/26`, `FUSION-CONE 34/34`
- **Baseline diffs vs `v0.6.0-dev-review2` (`9a29231`):** `sigs.diff` shows only `+2` native refs (`UnitCombatState::Disengage(UnitEntityData)` and `UnitPartSpellResistance::get_Immunities()`), `0` removed; `fusion.diff` = `0` lines; `summon_kits.diff` = `0` lines; `report.diff` = `29` lines (`+V060-REVIEW3 7/7` and `BLOCKLIST` timing noise only; all `4,808` ability classifications byte-identical)
- **Native harnesses (`98/14/10` on first pass):** `ToggleCosts.Native 98/0` (`+ PSIONICS-SCOPE`), `TomeBurn.Native 14/0`, `ToyBoxSpend.Native 10/0`
- **In-game status:** **`unplayed`** (`gameplay_status: "unplayed"`); awaits live WotR playtest

---

## 6. Focused In-Game Test Steps (`v0.6.0-dev-review3`)

1. **Install & verify startup identity:** Install `test-builds/AI-Control-FACC-v0.6.0-dev-review3-fb1d351-UMM-test.zip` and verify `Log.txt` logs:
   `[Build] v0.6.0 module=2a587fb6-a267-4940-9f7e-c9b664599e1d`
2. **Post-domination AoO verification (TB & RT):**
   - Run an encounter with temporary domination/mind-control effects (`Dominate`, `Confusion` / `ChangeFaction`) on party members or allied summons while allies stand adjacent, then dispel or let the effect expire.
   - Verify `Log.txt` shows `[Faction] <unit>: cleared N stale non-enemy engagement(s) on faction change` when domination ends, and `[Tactics] <attacker> skipped stale non-enemy attack of opportunity against <unit> (first per fight)` if one is still tried; verify `combatLog.txt` shows `0` friendly-on-friendly AoOs once units return to the player faction. (Tag corrected by Claude in review4: there is no `[TurnedAlly]` line.)
3. **Allocation & SR telemetry check (TB & RT):**
   - Trigger multi-target cone/AoE evaluations (`Color Spray`, `Hypnotism`, `Haste`) in a multi-enemy fight and inspect `Log.txt` slow-decision diagnostics for reduced `abHeap` growth and `SR_new` forecast counts compared to `review2` (`+47,752 KB`, `12,545 SR_new`).

---

## 7. Claude's review and review4 (4 December 2026, Claude)

Claude reviewed PR #136 (review1, review2 and review3) against the decompiled game. The changes match the game, with
one defect, fixed here with three smaller changes. Code commit `3425ea8`, package `v0.6.0-dev-review4`. At the author's
request PR #136 was then merged into development (merge commit `d701281`; its tree equals the checked head `a2b0c91`).
**Not played.** Both modes.

### 7.1 Defect: same-level fusions taken for one ability (fixed)

The game's `AbilityData.Equals`, its `==` and its hash leave out `MagicHackData`. Two Magic Deceiver fusions of the same
level share the holder blueprint and spellbook slot, so they compare equal. Their school, descriptor, save, delivery and
payloads still differ: `AbilityData.SpellSchool` and `SpellDescriptor` read the fusion. Spell Focus
(`IncreaseSpellSchoolDC`) reads `evt.AbilityData.SpellSchool` in `RuleCalculateAbilityParams`, so even the DC can differ.

Review3's shared contexts are keyed by ability with the game's equality:
- the spell-resistance context (`CombatMath.SrContexts`);
- the condition context (`AbilityProfile.ConditionContexts`).

Within one frame, the second fusion of a level could reuse the first one's context, with the wrong school and descriptor
for spell resistance and immunity. The older caches had the same key:
- parameters (`CombatMath.ParamsCache`, v0.3.25);
- the damage context (`DamageContexts`, v0.3.28);
- line-up plans (`TacticalContext.LineUps`).

All five are now keyed by `SameCast` (`Tactics/AbilityKeys.cs`). `SameCast` is the game's equality plus three tests:
- `MagicHackData.IsSameHack` (the game's own fusion test);
- the extra area, which `IsSameHack` leaves out;
- the potion hand-over flag, which is in the game's hash but not in its equality.

Ordinary abilities that compare equal still share an entry, as these caches intend. The offline audit shows no value
change (no caster carries Spell Focus there). In play, the fix matters for a Magic Deceiver who holds two fusions of the
same level.

### 7.2 Changes

1. The faction-change cleanup (`ClearStaleNonEnemyEngagements`) now sets the game's own
   `PreventAttacksOfOpporunityNextFrame` on the unit while it disengages, and restores the previous value afterwards.
   - Native `Disengage` calls `AttackOfOpportunity(disengaging: true)` from the engager.
   - `AttackOfOpportunity` refuses when either side has the flag set, and the unit is one side of every pair cleared.
   - So the game itself refuses those swings, even if the prefix patch did not load.
   - The game clears the flag every tick (`UnitCombatEngagementController`). Restoring it at once leaves the unit's own
     attacks of opportunity later in the frame unchanged.
2. Replay step 2 above named a `[TurnedAlly]` line that the code never writes. The real lines are `[Faction] ... cleared
   N stale non-enemy engagement(s) on faction change` and `[Tactics] ... skipped stale non-enemy attack of opportunity`.
3. Packages:
   - the unplayed `v0.5.80 review5` package is removed (author approval; in git history at `2b70148`);
   - the unplayed `review3` package is removed, replaced by review4, which contains it (in git history at `6f5b264`).
4. Refactor: one shared `AbilityIdentity` comparer replaces the booster's private copy (same behaviour).

### 7.3 Checks on `3425ea8`

- Release build: 0 warnings, 0 errors. Tests: 1,400 unit and 27/21/3 script tests pass.
- ProfileAudit exit 0, with a new `V060-REVIEW4` check (7/7).
  - The check reproduces the game's equality gap on two stock fusions.
  - It proves `SameCast` keeps them apart, keeps an equal copy together, and is used by all five caches.
  - It confirms the cleanup reads, sets and restores the flag around `Disengage`.
- Against `fb1d351` on the same inputs, every other report line is identical (one added blank line), and the Fusion
  matrix and summon detail are byte-identical. The packaged DLL gives the same report.
- Native harnesses: 98/14/10.
- SigDump: 2,165 (`fb1d351`: 2,162). Three references were added, all in the supplied game assembly the build compiles
  against:
  - `UnitCombatState.PreventAttacksOfOpporunityNextFrame` get and set;
  - `MagicHackData.IsSameHack`.

Receipt: [V060_REVIEW4_CHECKS.json](competence/V060_REVIEW4_CHECKS.json).

### 7.4 Replay (review4)

1. Install `test-builds/AI-Control-FACC-v0.6.0-dev-review4-3425ea8-UMM-test.zip`. Check that `Log.txt` shows
   `[Build] v0.6.0 module=138670e9-a324-48ee-99b2-1b3715898fb2`.
2. Repeat steps 2 and 3 of section 6 (post-domination attacks of opportunity, allocation telemetry).
3. Magic Deceiver (arcan), both modes: hold two fusions of the same spell level from different schools. Check that each
   fusion's line in `[FusionValue]` and its cast match its own payloads, and that neither repeats the other's value.
