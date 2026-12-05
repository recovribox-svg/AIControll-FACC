# Playtest v0.6.0 (`review4`) Analysis and `v0.6.0-dev-review5` Fixes

- **Date:** 2026-12-04
- **Branch:** `antigravity/v060-review4-playtest` (based on `2fd808c` on `origin/claude/dreamy-pasteur-b9h3rn`, after PR `#136` merge `d701281`)
- **Playtest inputs:** Google Drive folder [`Playtest v0.6.0`](https://drive.google.com/drive/folders/1sUV1zU67KIROLHqtpzOrGWORDUgKn6js) (`raw_inputs_committed: false`)
  - `Log.txt`: `1,885,710` bytes, `8,929` lines (`\n` and Python `.splitlines()`), SHA-256 `513f3a9f2d29f2eff3a1465478e43162ec677ebae17bce9c703643aaa47c1e55`
  - `combatLog.txt`: `1,593,743` bytes, `43,830` lines via Python `.splitlines()` (`38,644` `\n`-lines due to mixed `\r`/`\n` line endings), SHA-256 `81c02a9b05bd3ee1a79bce32e20215c2304cf7f096f32c561b01777770b3ed8e`
- **Build tested in session:** `v0.6.0-dev-review4` (`3425ea8`, MVID `138670e9-a324-48ee-99b2-1b3715898fb2`, **played**)
- **Build fixed in this pass:** `v0.6.0-dev-review5` (`f09027c`, MVID `a9ebcd36-6a8b-4be0-b86a-69f37fd53f7e`, **`unplayed`**)

---

## 1. Loaded Build & Session Overview

`Log.txt` confirms the playtest ran the intended `v0.6.0-dev-review4` (`3425ea8`) build cleanly:

- `Log.txt` `L3`: `[Build] v0.6.0 module=138670e9-a324-48ee-99b2-1b3715898fb2`
- `Log.txt` `L4`: `Settings loaded successfully`
- `Log.txt` `L6..L25`: all 13 Harmony patches active (`AiBrainController.TickBrain`, `CombatController.StartTurn`, `TurnController.Tick`, `TurnController.Prepare`, `UnitCombatState.AttackOfOpportunity`, etc.)
- **Combat & command summary (`7` fights: `4` TB + `3` RT, `0` named companion deaths):**
  - **Fight 1 (`L1338`, TB):** `145` decisions, median `16.6 ms`, `95% 91.9 ms`, slowest `894.4 ms` (`Orvath: Grease->Greater Monitor Lizard`), total `4,381 ms` (`13` summons)
  - **Fight 2 (`L2249`, TB):** `119` decisions, median `26.5 ms`, `95% 132.8 ms`, slowest `283.5 ms` (`Orvath: Fan of Flames->Bandit Necromancer`), total `4,928 ms` (`8` summons)
  - **Fight 3 (`L3925`, TB):** `290` decisions, median `15.8 ms`, `95% 120.9 ms`, slowest `290.4 ms` (`arcan: Explosive Runes/Frigid Touch->Vescavor Swarm`), total `9,976 ms` (`8` summons)
  - **Fight 4 (`L5135`, TB):** `222` decisions, median `31.0 ms`, `95% 144.4 ms`, slowest `358.1 ms` (`Orvath: Use Burning Infusion`), total `10,228 ms` (`7` summons)
  - **Fight 5 (`L6158`, RT):** `305` decisions, median `16.1 ms`, `95% 134.2 ms`, slowest `316.8 ms` (`Tripper: nothing`), total `11,389 ms`; `123` skipped on cooldown (`7` summons)
  - **Fight 6 (`L7243`, RT):** `376` decisions, median `14.2 ms`, `95% 159.4 ms`, slowest `510.2 ms` (`Orvath: Eruption->Lascivious Succubus`), total `14,417 ms`; `202` skipped on cooldown (`7` summons)
  - **Fight 7 (`L8866`, RT):** `1,191` decisions, median `13.5 ms`, `95% 55.9 ms`, slowest `318.5 ms` (`Orvath: Entangle->Bandit Necromancer`), total `22,478 ms`; `439` skipped on cooldown (`7` summons)
  - **Session totals:** `841` `ISSUED` (`831` combat + `10` OOC `ApplyPermanentBuffsOutOfCombat`; `RT=393`, `TB/Acting=289`, `TB/Preparing=159`), `841` `ENDED` (`Success=602`, `Interrupt=236`, `Fail=3`: native concentration failures at `L4789` `Kalavakus` `19 vs DC 26` and `L5653` `Shadow Demon` `12 vs DC 15`, plus `L7713` `Seelah` `Mage Armor->Tripper`).
- **Exceptions, recoveries & companion outcomes:** `0` AI Control exceptions (`2` unrelated `[WrathPatches] [Error]` entries on `ChannelPositiveHarm` at `L2445` and `L2501`), `0` `Stuck command` recoveries, `0` named party member deaths (`AnimalCompanionUnitWolf[2779F]` died twice at `CL3742` and `CL10130`), `0` `Detonate` casts, `23` `Aid Another` casts.

---

## 2. Live Verification of `review3` and `review4` (`3425ea8`) Fixes

1. **Post-domination friendly-on-friendly Attacks of Opportunity eliminated (`0` vs `19`):**
   - Across all `81` `attack of opportunity` lines in `combatLog.txt`, **`0`** were stale friendly-on-friendly AoOs after domination expired (down from `19` AoOs / `158` FF HP in `review2`).
   - `Log.txt` recorded `3` native engagement cleanups via `[Faction]`:
     - `L4398`: `[Faction] Bandit Necromancer: cleared 3 stale non-enemy engagement(s) on faction change`
     - `L5121`: `[Faction] arcan: cleared 1 stale non-enemy engagement(s) on faction change`
     - `L8293`: `[Faction] Seelah: cleared 1 stale non-enemy engagement(s) on faction change`
   - Active-domination weapon protection also fired cleanly (`L7716`: `Drow Magus redirected remaining attacks to Kerdrin the Mutineer instead of dominated ally Lann`).
2. **Claude's `SameCast` fusion separation verified (`L365..L385`):**
   - All `10` distinct Magic Deceiver fusions evaluated on `Vescavor Swarm` in `L365..L385` (`Incendiary Runes/Color Spray`, `Snowball/Shocking Grasp`, `Explosive Runes/{Blindness, Frigid Touch, Hideous Laughter, Sleep, Color Spray, Excruciating Deformation}`, `Incendiary Runes/Frigid Touch`, and `Snowball / Sleep`) kept their own `SpellSchool`, shared save, fail probability, conditional damage, and control envelope without cross-contamination.
3. **Allocation, SR caching & walk-pruning telemetry (`23` slow decisions, `7,902 ms` total):**
   - `approaches planned`: `499` (`1,137.0 ms`, `14.4%` of slow-decision time); `spot searches`: `128` (`314.7 ms`, `4.0%`).
   - `allies re-read for walks`: `8,721` re-read, `4,685` skipped (`34.9%` skipped; `6/23` zero-skipped decisions).
   - `SR forecasts`: `11,530` new, `2,809` reused (`14,339` total).
   - `4` stage heap clean-up drops (`L174`, `L1960`, `L5545`, `L5901`); peak decision heap spike dropped to `+30,764 KB` (`L6462` `arcan R1`).

---

## 3. Diagnosed Findings & Fixes in `v0.6.0-dev-review5` (`f09027c`)

### Bug #1 — Permanent debilitating afflictions on non-summon companions (`Retriever` `Eye Rays (Petrification)` on dominated `Seelah`)

- **Observed behavior (`Log.txt` `L8256..L8258`, `combatLog.txt` `CL42112..CL42133`):**
  - While `Seelah_Companion[7335]` was dominated in Fight 7, allied `Retriever` targeted her directly (`L8256`): `Eye Rays (Petrification)->Seelah(cc)=10.1`. `Retriever` hit touch AC `14` (`23`, `CL42112`) and `Seelah` only stayed unpetrified by rolling `19+3=22 vs DC 17` (`CL42128`).
- **Root cause:**
  - `RetrieverEyerRay_Petrify` (`37f9878f552f62f44b6eb5153f16a99a`) applies `Permanent: true` `Petrified` buff (`!bp_ea0361160ee769242b6de33b4e82c093`). `PermanentDeathVetoes` only inspected `ContextActionKill` and kill-on-activation buffs (`CombatMath.PermanentDeath.cs`), leaving permanent debilitating afflictions (`Petrified`, `BalefulPolymorphBuff`, `InsanityBuff`, `BlindnessBuff`) unvetoed against dominated or AoE-caught non-summon companions.
- **Fix (`f09027c`):**
  - [`Tactics/AbilityProfile.cs`](../Tactics/AbilityProfile.cs):
    - Added `HasPermanentAfflictions`, lazy `m_PermanentAfflictionApps`, `RecordPermanentAffliction`, `IsPermanentAfflictionBuff`, `BuffEndsOnRoundSave` (checks `BuffStatusCondition.SaveEachRound`, `AddFactContextActions.NewRound` `ContextActionSavingThrow` -> `ContextActionConditionalSaved` -> `ContextActionRemoveSelf`, and `ContextActionBreakFree` -> `Success` -> `ContextActionRemoveSelf`), `IsPermanentDebilitatingCondition` (covering permanent debilitating conditions including `UnitCondition.CanNotAttack` for `BalefulPolymorphBuff` without false-positiving benign Bloodrager `Polymorph` forms), plus `ScanRandomPermanentAfflictions`/`ScanPermanentAfflictionActions` so `ContextActionRandomize.m_Actions` (e.g., `PrismaticSpray`) is scanned without altering existing ability classifications or Fusion matrices.
    - Added `AppliesPermanentAffliction(AbilityData, UnitEntityData)` checking spell resistance, branch guards (`ba.Applies`), `CombatMath.BuffImmune`, and `UnitState.HasConditionImmunity`.
  - [`Tactics/TurnedAllyRules.cs`](../Tactics/TurnedAllyRules.cs): added pure rule `VetoPermanentAfflictionOnCompanion(bool isNonSummonCompanion, bool appliesPermanentAffliction)`.
  - [`Tactics/TacticalEngine.cs`](../Tactics/TacticalEngine.cs): vetoed casts in `ScoreAbility` whenever a non-summon companion (dominated or caught in AoE) could be permanently afflicted (`FriendlyFireVeto = true`, `ReportOnce` diagnostic).
  - [`Tactics/BurstWatch.cs`](../Tactics/BurstWatch.cs): added `PermanentAfflictionTo` and prevented the known-ally fast skip from bypassing fresh permanent-affliction checks in `Evaluate`, reusing the unconditional cancel path (`BurstRules.Verdict.AllyPermanentDeath`).

### Bug #2 — Turned-ally stat-damage scoring in `ScoreAbility`

- **Observed behavior & code defect (`TacticalEngine.cs`):**
  - In `ScoreAbility`'s control/debuff loop, `CombatMath.PoisonHpLoss(ability, b, enemy, ctx.ExpectedRounds)` was only evaluated after `SkipEnemyBuffOnTurnedAlly`, and whenever `SkipEnemyBuffOnTurnedAlly` allowed a cast onto a dominated ally (e.g. a buff carrying stat damage alongside another effect or control), `poisonHp` still credited positive offense via `DamageValue(..., onHitUtility: p * poisonHp)` instead of penalizing friendly-fire harm.
  - Note also from the log: at `L7851..7853` (`arcan RT2`), `Explosive Runes/Excruciating Deformation` caught `Seelah[7335]` when she walked into the ground burst during its `4.0 s` delay (`CL39691..39718`: `22` Force, `1 Dex` + `1 Con` damage, periodic `2d6` Direct at `CL39718`), reflecting real-time movement rather than target scoring (periodic damage on `ExcruciatingDeformationBuff` is already handled via `CombatMath.Carriers` and `turnedCost`).
- **Fix (`f09027c`):**
  - [`Tactics/TurnedAllyRules.cs`](../Tactics/TurnedAllyRules.cs): added pure `TurnedAllyStatDamageCost(float expectedStatDamageHpEquivalent, float hpLeft, float allyWorth)`.
  - [`Tactics/TacticalEngine.cs`](../Tactics/TacticalEngine.cs): computed `turnedEnemy` and `poisonHp` before `SkipEnemyBuffOnTurnedAlly`, added `TurnedAllyStatDamageCost(p * poisonHp, enemy.HPLeft, AllyWorth(ctx, enemy))` into `allyControlCost` when `turnedEnemy`, and guarded positive `poisonValue` credit with `!turnedEnemy`.

### Perf #3 — Unmemoized `EstimateFusionDamage` & `DamageAimFlag`

- **Observed behavior (`Log.txt` `L4188`, `L6462`):**
  - `EstimateAbilityDamage` used per-frame `DamageMemo`, whereas `EstimateFusionDamage` (`CombatMath.Fusion.cs`) had no memoization and recomputed fused damage outcomes for every candidate spot/aim on the same target in the same frame:
    - `L4188` (`arcan R0`, `+18,448 KB`): `Incendiary Runes/Frigid Touch` ran `181 damage estimates` across `3 contexts` (`+1,832 KB`), `Explosive Runes/Excruciating Deformation` ran `181 damage estimates` across `20 contexts`.
    - `L6462` (`arcan R1`, peak `+30,764 KB`): `Incendiary Runes/Frigid Touch` (`+1,596 KB`) and `Incendiary Runes/Color Spray` (`+876 KB`) each ran `99 damage estimates` across `3 contexts`.
- **Fix (`f09027c`):**
  - [`Tactics/AbilityProfile.cs`](../Tactics/AbilityProfile.cs): added `DamageReadsMainTarget` (true only when any damage action's guard reads `ContextConditionIsMainTarget`) and `DamageAimFlag(AbilityProfile, UnitEntityData)` (`0` when aim-independent, `2` when target is main target / unscoped, `1` for splash / ground aim).
  - [`Tactics/CombatMath.EstimateMemo.cs`](../Tactics/CombatMath.EstimateMemo.cs): added `FusionDamageEntry`, `FusionDamageMemo` (cleared in `ClearEstimateMemo`), and `RememberFusion`.
  - [`Tactics/CombatMath.cs`](../Tactics/CombatMath.cs): keyed `EstimateAbilityDamage` with `DamageAimFlag`.
  - [`Tactics/CombatMath.Fusion.cs`](../Tactics/CombatMath.Fusion.cs): memoized `EstimateFusionDamage` via `FusionDamageMemo` and `DamageAimFlag`, replaying stored `FusionDamageRead` fields and `s_ResistanceScope.FusionChances` when populated (`s_ResistanceScope == null || profile?.Fusion == null || entry.HasDamageChance`).

---

## 4. Offline Verification Summary (`f09027c`)

All checks ran cleanly on frozen Commit 1 `f09027c` (`f09027ccb8f5339e48dd068beb626ab72222a767`), diffed against baseline `2fd808c` (`origin/claude/dreamy-pasteur-b9h3rn`, `v0.6.0-dev-review4`):

- **Unit tests (`dotnet test tests/CompanionAI.Tests -c Release --nologo`):** `1,411` passed, `0` failed, `0` skipped (`+11` new tests in [`tests/CompanionAI.Tests/V060Review5Tests.cs`](../tests/CompanionAI.Tests/V060Review5Tests.cs)).
- **Script tests:** `27/21/3` passed (`BlueprintInventory 27`, `InvocationLedger 21`, `ProfileAudit 3`).
- **Release build:** `0 Warning(s), 0 Error(s)` (`CompanionAI_Pathfinder.dll`, `1,584,128` B, MVID `a9ebcd36-6a8b-4be0-b86a-69f37fd53f7e`, SHA-256 `a893a264d279a3e37650bb4b7d13b92d3228deb2b7f9cdf476f3bd33e5618660`).
- **`ProfileAudit`:** `exit 0` (`44,819` blueprints loaded, `1` allowed failure `AchaekekSacredWeaponFeature.jbp`; `4,808` abilities, `0` errors); **`V060-REVIEW5 7/7`**, `V060-REVIEW4 7/7`, `V060-REVIEW3 7/7`, `V060-REVIEW2 7/7`, `V060-REVIEW 7/7`, `V0580-REVIEW3 15/15`, `V0580-REVIEW2 24/24`, `V0580-REVIEW 28/28`, `AUDIT-V050 43/43`, `0 FAILED` lines.
- **Baselines vs `2fd808c`:**
  - `SigDump`: `2,166` (`2fd808c`: `2,165`); `sigs.diff` `10` lines (`+ContextActionBreakFree::Success` only, `0` removed).
  - `fusion.diff`: `0` lines; `summon_kits.diff`: `0` lines.
  - `report.diff`: `29` lines (`+V060-REVIEW5 7/7` block and `BLOCKLIST` timing noise only; all `4,808` ability classifications byte-identical).
- **Native harnesses (`98/14/10` on first pass):** `ToggleCosts.Native 98/0` (`+ PSIONICS-SCOPE`), `TomeBurn.Native 14/0`, `ToyBoxSpend.Native 10/0`.
- **Packaged UMM test build (`gameplay_status: "unplayed"`):** [`test-builds/AI-Control-FACC-v0.6.0-dev-review5-f09027c-UMM-test.zip`](../test-builds/AI-Control-FACC-v0.6.0-dev-review5-f09027c-UMM-test.zip) (`644,488` B, ZIP SHA-256 `36969d99acbeac2aa1a5662c4c6c6e30a4311746022b79d8f83034040398fefc`). Note the played `v0.6.0-dev-review4` (`3425ea8`) archive is retained in `test-builds/`. **Removed unplayed when review6 (`549d28f`) replaced it; in git history at `2e2b075`** (Claude, 5 December 2026).

Receipt: [`docs/competence/V060_REVIEW5_CHECKS.json`](competence/V060_REVIEW5_CHECKS.json).

---

## 5. Unresolved Limits & Focused In-Game Test Steps (`v0.6.0-dev-review5`)

- `v0.6.0-dev-review5` (`f09027c`) is **`unplayed`** in-game (`gameplay_status: "unplayed"`).
- Replay in both **Turn-Based** and **Real-Time**:
  1. **Verify startup module identity:** install `test-builds/AI-Control-FACC-v0.6.0-dev-review5-f09027c-UMM-test.zip` and confirm `Log.txt` logs:
     `[Build] v0.6.0 module=a9ebcd36-6a8b-4be0-b86a-69f37fd53f7e`.
  2. **Permanent affliction veto on dominated / caught allies:** repeat an encounter with `Retriever` (`Eye Rays (Petrification)`) or `Baleful Polymorph` / `Insanity` / `Blindness` / `Prismatic Spray` while a non-summon companion is dominated or stands inside an AoE; confirm `Log.txt` logs `could permanently afflict <ally>` and never targets the companion directly (while summons may still use normal friendly-fire rules).
  3. **Turned-ally stat-damage cost & fusion damage telemetry:** with a Magic Deceiver (`arcan`) casting fused Runes/Spells in multi-target fights, inspect `[Perf] slow decision:` traces in `Log.txt` for reduced fusion `damage estimates` counts and heap growth compared to `review4` (`181` estimates / `+1,832 KB` at `L4188`; `+30,764 KB` at `L6462`), and verify stat-damaging debuffs do not score positively against dominated allies.
