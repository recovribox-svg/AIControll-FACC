# Playtest v0.7.0 review1 Analysis and `v0.7.0-dev-review2` Fixes

- **Date:** 2026-12-07
- **Branch:** `antigravity/v070-playtest-review1` (based on `d96007d` on `origin/claude/dreamy-pasteur-b9h3rn`)
- **Playtest inputs:** Google Drive folder `Playtest v0.7.0 review 1` (`raw_inputs_committed: false`)
  - `Log.txt`: `2,057,809` bytes, `9,347` lines, SHA-256 `25b8f303501199c722bbe5b74ac5ed45961e77bf341ca92fee808d6a898e0626`
  - `combatLog.txt`: `1,457,703` bytes, `35,380` `\n`-lines (`40,306` lines via Python `.splitlines()` due to embedded `\r`), SHA-256 `b85d482335b9145da4bd7d58fda8e89837ada51be128dfa4c17da7e0021790ad`
- **Build tested in session:** `v0.7.0 review1` (`5b5b41f`, MVID `cc2a33af-e2b1-4227-9bc5-adbfba0e9939`, **played**)
- **Build fixed in this pass:** `v0.7.0-dev-review2` (code `6201de4`, MVID `baebbf1b-1cd9-47a1-8bc1-84898a68da12`, DLL SHA-256 `4c14443c4cfb7d62061894ac863ef64faaffe4bb41df648c6bf31f50cebb7677`, **`unplayed`**; `Info.json` remains `0.7.0`)

Read with [`docs/TACTICAL_AI.md`](TACTICAL_AI.md#266-v070-review2-playtest-v070-review-1-fixes-7-december-2026-antigravity) §266 and [the competence receipt](competence/V070_REVIEW2_CHECKS.json). Both combat modes unless noted.

---

## 1. Author Feedback, Missing Toggles & Session Overview

### Answers to missing-option questions
1. **`Combat resurrection` toggle absent from Mod Settings:** this option (`Use resurrection items in combat (sparingly)` / `ModSettings.UseResurrectionItems`, nested inside `Use consumables in combat`, default `false`) lives on open Draft **PR `#147`** (`antigravity/item-reading-s4b`, completing Milestone 2 `v0.7.50`), which has not yet been reviewed and merged into `claude/dreamy-pasteur-b9h3rn` — so it was not present in `v0.7.0 review1` (`5b5b41f`).
2. **`Post-Combat Hazard Dismissal` toggle absent from Mod Settings:** this option (`ModSettings.AutoDismissPartyHazardsAfterCombat`, default `false`) is scheduled for **Milestone 3 (`v0.8.0`, Slice 3.1 `antigravity/dismiss-area-awareness`)** following Milestone 2 (`v0.7.50`), and has not been implemented yet.

### Confirmed working in `v0.7.0 review1`
- **`Magic Fusion only` toggle (`arcan`):** visible only on the Magic Deceiver, withheld every unfused offensive/control spell (`Daze`, `Flare`, `Lullaby`, `Sleep`, `Corrosive Touch`, `Snowball`, `Incendiary Runes`, `Peer Into Energy Resistance`, `Burning Hands`, `Shocking Grasp`, `Color Spray`, `Ray of Sickening`, `Explosive Runes`, `Acid Arrow`, `Peer Into Reflexes`, `Hideous Laughter`, `Frigid Touch`, `Molten Orb`, `Boneshaker`, `Blindness`, `Excruciating Deformation`, `Haunting Mists` tagged `Magic Fusion only` at `L1115`, `L2867`, `L3469`) while issuing zero unfused offensive casts and preserving fused spells, buffs, potions, and cleanses.
- **`Balanced` and `Controller` roles + build suggestions (`L40..L51`):** `Camellia`, `Bandit Alchemist`, `Cambion Bard`, `arcan`, and `Drow Magus` were suggested `Balanced` (`6th-level hybrid caster`), while `Seelah`, `Orvath`, `Aeiluvetar`, `Lann`, `Wenduag`, `Bandit`, and `Tripper` stayed `DPS`.
- **`Drow Magus` Spell Combat (`L485, L487, L500..L504`):** native toggle state and `Ranged Spell Combat` casts ran cleanly without redundant toggle-off loops.
- **`Seelah` 10% Arcane Spell Failure math (`L399..L410`, `L5004, L5364, L8065, L8649`):** appraisals accurately applied `x0.90` (`4` of `21` resolved arcana failed due to native 10% ASF at `combatLog.txt` `\n`-lines `19680`, `20722`, `30937`, `33582`).
- **Burst friendly-fire cancellation (`L7404, L7427`):** `arcan` aimed `Incendiary Runes/Color Spray` cleanly and aborted before casting once `Wenduag` walked into the landing zone.

### Combat & command telemetry (`5` fights: `3` TB + `2` RT)
- `Log.txt` `L3..L4`: `[Build] v0.7.0 module=cc2a33af-e2b1-4227-9bc5-adbfba0e9939`, `Settings loaded successfully`.
- **Fight 1 (`L68..L1106`, TB):** `114` decisions (`R1-5`), median `23.8 ms`, `95% 98.5 ms`, slowest `725.3 ms` (`Orvath: Grease->Lascivious Succubus(debuff)`), total `4,449 ms`, `2` `[Perf] slow decision` traces (`7` enemies -> `878` party dmg, `0` enemy dmg).
- **Fight 2 (`L1175..L2863`, TB):** `342` decisions (`R1-14`), median `23.5 ms`, `95% 120.0 ms`, slowest `341.1 ms` (`Orvath: Item:Dragon's Breath (Green)->Treasure-Hunting Necromancer(dmg)`), total `12,465 ms`, `2` `[Perf] slow decision` traces (`10` enemies -> `1,153` party dmg, `294` enemy dmg).
- **Fight 3 (`L2948..L3454`, TB):** `85` decisions (`R1-3`), median `30.4 ms`, `95% 122.7 ms`, slowest `200.0 ms` (`Orvath: Grease->Ferocious Schir(debuff)`), total `3,437 ms`, `0` `[Perf] slow decision` traces (`9` enemies -> `709` party dmg, `117` enemy dmg).
- **Fight 4 (`L3524..L6751`, RT):** `2,011` RT decisions (`RT1-20`, `898` skipped on cooldown), median `17.2 ms`, `95% 81.0 ms`, slowest `752.1 ms` (`Orvath: nothing`), total `56,831 ms`, `20` `[Perf] slow decision` traces (`3` initial + reinforcements -> `1,464` party dmg, `29` enemy dmg).
- **Fight 5 (`L6839..L9295`, RT):** `913` RT decisions (`RT1-15`, `582` skipped on cooldown), median `22.7 ms`, `95% 107.1 ms`, slowest `396.1 ms` (`Orvath: Item:Dragon's Breath (Blue)->Kerdrin the Mutineer(dmg) [turned -13 deg along 8 enemies]`), total `32,640 ms`, `5` `[Perf] slow decision` traces (`10` enemies -> `1,939` party dmg, `1,076` enemy dmg).
- **Commands & failures:** `793` `ISSUED` (`510 RT`, `177 TB/Preparing`, `106 TB/Acting`), `792` `ENDED` (`577 Success`, `205 Interrupt`, `10 Fail`; `1` unclosed `Derakni` `Enervation` left combat at `L7991/L8039`). All `10` `Fail` commands are accounted for: `4` `Aeiluvetar` 0% UMD `Item:Summon Monster VIII` (`L2188, L4001, L7250, L8523`), `4` `Seelah` 10% ASF (`L5004, L5364, L8065, L8649`), `1` `arcan` defensive concentration (`16 vs DC 30` at `L1641..L1642`), `1` `Cambion Bard` hit-concentration (`24 vs DC 26` at `L7437` / `combatLog.txt` `\n`-line `26719`).
- **Errors & perf:** `0` AI Control exceptions; `1` non-mod `[WrathPatches] [Error]` on `ChannelPositiveHarm` at `L1369`; `29` `[Perf] slow decision` traces total (`[2, 2, 0, 20, 5]`).

---

## 2. Diagnosed Findings & Fixes in `v0.7.0-dev-review2` (`6201de4`)

### Finding #1 — Zero-chance Use Magic Device scroll attempts (`Item:Summon Monster VIII`)

- **Observed behavior (`Log.txt` `L2185..L2188`, `L3978..L4001`, `L6895..L7250`, `L8482..L8523`):**
  - `Aeiluvetar` spent **4 whole actions** across Fights 2, 4, and 5 attempting to read `Item:Summon Monster VIII` against `DC 37` with `+9`/`+10` total UMD modifier (`combatLog.txt` `\n`-lines `7451` `[15 vs DC 37]`, `14830` `[19 vs DC 37]`, `25164` `[10 vs DC 37]`, `33081` `[17 vs DC 37]`). Every attempt failed (`result=Fail`) because Pathfinder/Wrath UMD skill checks have no natural-20 auto-success (`max d20 + bonus = 30 < 37`).
- **Root cause (verified in native IL of `Assembly-CSharp.dll`):**
  - [`CombatMath.UseMagicDeviceChance`](../Tactics/CombatMath.cs#L2511-L2528) previously clamped `(21 + skill - dc) / 20f` to a **`0.05f` floor**, ignoring both that skill checks cannot auto-succeed on a natural 20 (`RuleSkillCheck.CalculateChances`: no nat-20 floor), `RuleSkillCheck.AdjustDCByDifficulty(dc.Value, out _)` scaling, and `FoolMagicFeature` substituting `SkillPersuasion` for UMD. An impossible `0%` DC-37 scroll kept receiving `5%` of high-tier summon value (`~6–20` points).
- **Fix (`6201de4`):**
  - Reuses the exact `[0, 1]` native skill-roll probability in [`ValueModel.SkillCheckChance`](../Tactics/ValueModel.Grapple.cs#L158) (no natural-20 floor; `0f` whenever `bonus + 20 < dc`).
  - [`CombatMath.UseMagicDeviceChance`](../Tactics/CombatMath.cs#L2511-L2528) now adjusts `dc.Value` through `RuleSkillCheck.AdjustDCByDifficulty(dc.Value, out _)`, reads `SkillPersuasion` when `unit.State.Features.FoolMagicFeature` is active (`ActualSkillUseMagicDevice` otherwise), and returns `ValueModel.SkillCheckChance(skill, effectiveDc)`.

### Finding #2 — `Coup de Grace` on crit-immune / incorporeal targets (`Shadow Demon`) and double-counted DR risk

- **Observed behavior (`Log.txt` `L1591`, `L1666`, `L1737`, `L1867`, ..., `L4592`):**
  - Across the session, **`48` `Coup de Grace->Shadow Demon` commands** were issued (`Vrock 21`, `Tripper 9`, `Wenduag 5`, `Cambion Bard 5`, `Camellia 4`, `Seelah 2`, `Derakni 1`, `Bandit 1`; `36 Success`, `12 Interrupt`), regularly scoring `39.4..46.0`. At `L1666`, wounded `Seelah` (`55% HP`) prioritized `Coup de Grace->Shadow Demon [casting provokes 1]` (`46.0`) over healing herself (`18.1`), provoked a Scimitar AoO (`combatLog.txt` `\n`-line `4923`), and died (`\n`-line `5269`).
- **Root cause:**
  - [`CombatMath.EstimateCoupDeGrace`](../Tactics/CombatMath.cs#L650-L694) only checked `AbilityClassifier.IsUndeadOrConstruct(target)` instead of consulting native weapon-hit readings (`ReadHitOnTarget`: `hit.Read`, `hit.CritImmune`, `hit.PhysicalFactor`) and `ImmuneToPrecision(target)`. Consequently it multiplied non-magic and incorporeal damage by the critical multiplier + sneak dice against crit-immune incorporeal `Shadow Demon`s (even when `hit.PhysicalFactor == 0f` dealt `0` damage!). It also evaluated DR via raw probe damage before `ReadHitOnTarget`, risking double-deducting DR on critical hits when using native hit readings.
- **Fix (`6201de4`):**
  - [`ValueModel.CoupDeGraceEstimate`](../Tactics/ValueModel.cs#L439-L485): pure zero-alloc helper handling native `hit.Read`, `critImmune`, `precisionImmune`, `fortKillImmune`, `physicalFactor`, and single DR subtraction across critical + sneak damage (`drUsedOnFirst = Min(dr, phys * pf)`).
  - [`CombatMath.EstimateCoupDeGrace`](../Tactics/CombatMath.cs#L650-L694): reads `ReadHitOnTarget` (`hit.CritImmune`, `hit.PhysicalFactor`, `hit.Damage`), `ImmuneToPrecision`, and delegates to `ValueModel.CoupDeGraceEstimate`.

### Finding #3 — Shadow buff disbelief and melee-only retaliation overvaluation (`Item:Fire Shield (Warm)/(Cold)`)

- **Observed behavior (`Log.txt` `13` `[Buff]` lines at `L1570`, `L1934`, `L2057`, `L2172`, `L2628`, `L2719`, `L4492`, `L7424`; `combatLog.txt` `\n`-lines `4285`, `6381`, `7422`, `9706`, `10090`, `16923`, `19230`, `21877..21895`, `30152`, `31226`, `32051`):**
  - Ranged back-liner `Cambion Bard` repeatedly spent combat rounds casting `Item:Fire Shield (Warm)/(Cold)` (a Shadow Evocation copy) valued at `retaliation ~12.5/hit` (`7.1..22.7`, up to `27.4` raw). In actual combat:
    1. `Cambion Bard` rolled his own **Will disbelief save on cast** (`10` logged saves, `4` succeeded / disbelieved);
    2. When `CR7_ShadowDemonStandard` struck `Cambion Bard` (`\n`-lines `21877..21895`), the demon ALSO succeeded on its Will save against the shield **and** halved + resisted the remaining fire down to **`0` Fire damage** (`(1d6+9) x 0.5 [Incorporeal] - 2 [Fire Resistance 10] = 0`);
    3. Backline/expected-threat callers without real melee pressure still credited at least `0.5` incoming hits (`ItemReadingRules.RetaliationValue`'s `0.5f` hit floor and `<= 0f -> 1f` fallback), and pre-contact / in-contact `DefenceOf` mixed ranged pressure into melee-only retaliation estimation.
- **Fix (`6201de4`):**
  - [`Tactics/TacticalEngine.cs`](../Tactics/TacticalEngine.cs#L6135-L6264): applies `CombatMath.ShadowShare(ability, ally)` cleanly inside the buff scoring loop (preserving `AppraiseHeldBuff` and formatting shadow share when `< 1`).
  - [`Tactics/TacticalEngine.Buffs.cs`](../Tactics/TacticalEngine.Buffs.cs#L85-L101): separates `Defence.MeleeAttackIncoming`, `Defence.MeleeAttackPerHit`, `Defence.TopAttacker`, and `Defence.MeleeAttacker` in `DefenceOf` (excluding ranged weapon threat and pre-contact `PureMage` allies), adds `CombatMath.AfterTargetReduction(attacker, deal, mean, ability)` + `CombatMath.ShadowShare(ability, attacker)` in `EstimateRetaliationDamage`, and preserves `BuffPart.RetaliationOnlyMelee` + `def.AttackQuote` references in `AppraiseParts`.
  - [`Tactics/ItemReadingRules.cs`](../Tactics/ItemReadingRules.cs#L77-L87): removes both the `0.5f` hit floor and the `<= 0f -> 1f` per-hit fallback in `RetaliationValue` (`0f` whenever `meleeIncomingPerHit <= 0f`).

### Finding #4 — Zero-distance `MoveFirst` casting-spot loops (`moved=0.0m after 0.0s`)

- **Observed behavior (`Log.txt` `L8303..L8306`, `L8346..L8349`, `L8364..L8367`, `L8394..L8396`, `L8406`, `L8411..L8413`, `L8422`, `L8786`, `L8798`, `L8811`):**
  - Across Fight 5, **`10` `UnitMoveTo` walk commands** (`9` on `Orvath` for `Item:Dragon's Breath (Black/Blue/Brass)`, `1` on `Cambion Bard` `L8413`) were issued with `approachR=0.3` and `[walks to its casting spot first]`, completing immediately with **`result=Success acted=True moved=0.0m after 0.0s`** because `PlanApproach` placed the straight approach point within `0.3 m` of the caster's feet even though `InRangeNow(..., needLos: true)` had failed (line of sight blocked while already inside horizontal cone range). The caster immediately re-ran the same zero-distance step on the next frame instead of finding an actual clear-sight spot.
- **Fix (`6201de4`):**
  - [`Tactics/ClearSightStepRules.cs`](../Tactics/ClearSightStepRules.cs#L23-L57): adds `DefaultMoveFirstArrival = 0.3f`, `MoveFirstEffectiveMargin = 0.05f`, `TightMoveFirstArrival = 0.1f`, `IsEffectiveMoveFirst`, and `NeedsAbilitySightSpot`.
  - [`Tactics/TacticalEngine.cs`](../Tactics/TacticalEngine.cs#L285-L2969): adds per-decision `TacticalContext.SightSpots` cache, `Approach.SightDetour`, `CachedSightSpot`, `ResolveAbilityApproach` (substituting a verified clear-sight spot from `FindSightSpot` with `TightMoveFirstArrival = 0.1f` when `NeedsAbilitySightSpot` fires, or rejecting with `UnusedReason.NoApproach` when no clear spot exists), `DeferredWalk.{AimAt,NeedLoS}`, direct `PlanApproach` handoff in `EvaluateAbility` pass 0 & pass 1 (keeping `AUDIT-V050 PERF-01` ordering intact), and local `moveFirst` / `approachArrival` enforcement (never mutating cached `ctx.Approaches`).

---

## 3. Investigated & Intentionally Left Unchanged

- **`AreaQuoteRules.MaxPathSeconds` (`6f`):** remains valid; burst path checks and hazard avoidance behaved as intended in Fights 1–5 (`L7427` cleanly aborted a burst when `Wenduag` walked in).
- **`Seelah` 10% Arcane Spell Failure (`L399..L410`, `4` failures across `21` resolved casts):** native ASF math matches game behavior accurately; the 4 failed casts were expected 10% variance.
- **`arcan` defensive casting concentration (`16 vs DC 30` at `L1641..L1642`):** expected risky close cast roll.
- **`Orvath` slow decisions (`29` `[Perf]` lines across Fights 1–5):** `130+`-ability kineticist footprint/tier optimization remains slated for **Milestone 3 (`v0.8.0`, Slice 3.2 `antigravity/decision-perf-memo`)**.

---

## 4. Offline Verification Summary (`6201de4`)

All checks ran cleanly on committed `6201de4` (`6201de4ba35b9eed8494114d83d6c4dc58f85e0a`), diffed against baseline `d96007d` (`origin/claude/dreamy-pasteur-b9h3rn`, supplemented privately with `Petrified.ea036116.jbp`, `SubtypeOutsider.9054d398.jbp`, `SubtypeEvil.5279fc83.jbp`, `UndeadType.734a29b6.jbp` from the repo's local raw stock archive):

- **Unit tests (`dotnet test tests/CompanionAI.Tests -c Release --nologo`):** `1,557` passed, `0` failed, `0` skipped (`+5` in [`tests/CompanionAI.Tests/V070PlaytestReviewTests.cs`](../tests/CompanionAI.Tests/V070PlaytestReviewTests.cs), incl. `0` bytes warm over `10,000` calls).
- **Script tests:** `27/21/3` passed (`BlueprintInventory 27, InvocationLedger 21, ProfileAudit 3`).
- **Release build:** `0 Warning(s), 0 Error(s)` (`CompanionAI_Pathfinder.dll`, `1,654,272` B, MVID `baebbf1b-1cd9-47a1-8bc1-84898a68da12`, SHA-256 `4c14443c4cfb7d62061894ac863ef64faaffe4bb41df648c6bf31f50cebb7677`).
- **`ProfileAudit` (`44,822` loaded, `1` allowed failure `AchaekekSacredWeaponFeature`):** **exit `0`**, `0` failures across all `41` summary blocks, including [`V070-PLAYTEST-REVIEW1`](../tools/ProfileAudit/V070PlaytestReviewCheck.cs) `5/0`, `V070-REVIEW 4/0`, `V070-ROLES 7/0`, `V070-MAGIC-FUSION 7/0`, `ITEM-READING 61/0`, `AUDIT-V050 43/0`, `BUFF-CONTEXT 39/0` (`0` bytes warm), `V0670-AFFLICTION 9/0`, `V0670-REVIEW1 5/0`, `SHIFTER 48/0`, `SUMMON-CONTROL 71/0`.
- **Baseline diffs vs `d96007d`:** `sigs.diff` = `+1` (`UnitMechanicFeatures::FoolMagicFeature`, `2,220 -> 2,221`, `0` removed), `fusion.diff` = `0` lines, `summon_kits.diff` = `0` lines, `report.diff` = `27` lines (`+V070-PLAYTEST-REVIEW1 5/0` + `BLOCKLIST` timing noise).
- **Native harnesses:** `PSIONICS-SCOPE` passed, `TOGGLE-COST 98/0`, `TOME-BURN 14/0`, `TOYBOX-SPEND 10/0`.
- **Packaged UMM test archive (`gameplay_status: "unplayed"`):** `test-builds/AI-Control-FACC-v0.7.0-dev-review2-6201de4-UMM-test.zip` (removed unplayed when v0.8.0 review1 replaced it; in git history at `25eaefe`) (`673,211` B, ZIP SHA-256 `3a8cb3d5bdf2ebb7ab06abd90d8206437c75670fff0b365d2756d8606b9c3d15`, UMM `0.7.0`; unzipped DLL/manifest confirmed byte-identical and audited with `ProfileAudit` exit `0`). Retains played `v0.7.0-dev-review1-5b5b41f` and `v0.6.70-dev-test1-b83c498`.

---

## 5. Unresolved Limits & Focused In-Game Replay (`6201de4`)

- `v0.7.0-dev-review2` (`6201de4`) is **`unplayed`** in-game (`gameplay_status: "unplayed"`).
- **Replay in both Turn-Based and Real-Time:**
  1. **Startup identity:** install `test-builds/AI-Control-FACC-v0.7.0-dev-review2-6201de4-UMM-test.zip` and verify `Log.txt` records `[Build] v0.7.0 module=baebbf1b-1cd9-47a1-8bc1-84898a68da12`.
  2. **0% UMD scroll gating:** keep `Item:Summon Monster VIII` (or another DC-37 high-level scroll) on a low-UMD archer (`Aeiluvetar`) in TB & RT; confirm it is never issued while max `d20 + UMD < adjusted DC` (whereas a character with `FoolMagicFeature` uses `Persuasion`).
  3. **`Coup de Grace` on crit-immune / incorporeal targets:** test against `Shadow Demon` (and undead/swarms/elementals) with non-magic vs magic weapons; confirm `[Tactics]` no longer inflates crit/sneak kill value on `Shadow Demon`, avoiding provoking low-HP suicidal `Coup de Grace` walks (`Seelah` R3).
  4. **Shadow buff & melee-only retaliation (`Item:Fire Shield` / `Shield of Dawn`):** watch `Cambion Bard` (Shadow Evocation) and ranged backliners; verify `[Buff]` log notes reflect ally `shadow` scaling, target resistance/immunity (`AfterTargetReduction` + attacker `ShadowShare`), and drop inflated retaliation scores when not under melee attack pressure.
  5. **Clear-sight `MoveFirst` (`Dragon's Breath` behind pillars/obstacles):** replay Fight 5-style cornered `Dragon's Breath` casts in RT; confirm `[Cmd]` logs never emit `ENDED UnitMoveTo ... moved=0.0m after 0.0s` `Approach:` loops and instead step to a valid clear-sight spot (`for a clear line of sight`) or skip with `NoApproach`.

---

## 6. Claude's review (8 December 2026)

Merged into development with PRs #147, #149 and #150 and corrected; play
[v0.8.0 review1](../test-builds/README.md) instead of review2 ([design log §270](TACTICAL_AI.md#270-v080-review-prs-147-150-merged-with-corrections-8-december-2026-claude),
[receipt](competence/V080_REVIEW_CHECKS.json)). Findings 1, 3 and 4 are kept as written. Finding 2 is corrected:
- The Shadow Demon is incorporeal. Incorporeal creatures lose criticals and precision damage through
  `GhostCriticalAndPrecisionImmunity`, which never sets the crit-immunity flag `ReadHitOnTarget` read, so review2 still
  counted the critical. The reading now counts it as crit-immune unless the weapon is ghost touch.
- Undead and constructs are not crit- or precision-immune in this game (only the Fortitude kill does not apply to them).
- Sneak attack now counts on a crit-immune target that is not precision-immune.
