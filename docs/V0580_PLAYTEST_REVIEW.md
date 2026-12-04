# v0.5.80 playtest review (3 December 2026, Antigravity)

Review of the played `v0.5.80 dance1` test build (`4992c27`) across the author's Mastermind and Overlord sessions, plus fixes on branch `antigravity/v0580-playtest-review` at frozen source commit `c2e2d4e` (based on `5308c92` on `claude/dreamy-pasteur-b9h3rn`).

**Not played.** Test package: `test-builds/AI-Control-FACC-v0.5.80-dev-review1-c2e2d4e-UMM-test.zip`, MVID `e93cd901-82cb-427b-8814-24d31b8a073a`, UMM **0.5.80**. Verification receipt: [checks](competence/V0580_PLAYTEST_CHECKS.json).

> **4 December 2026 (Claude):** review1 is replaced, unplayed, by **review3** (`2ddd5e7`): Claude's review of this pull
> request, the author's decisions and the heal order (review2, [section 6](#6-review2-4-december-2026-claude)), then area
> heals and Mobility ([section 7](#7-review3-4-december-2026-claude)). The package is
> `test-builds/AI-Control-FACC-v0.5.80-dev-review3-2ddd5e7-UMM-test.zip`, MVID `bd57f847-a97d-44d8-90eb-dcd65d0548de`.
> Sections 1–5 describe review1 as Antigravity wrote it; where sections 6–7 change a rule (the back-line hand-over, the
> last potion, Mobility), they hold.

---

## 1. Session & Logs

- **Played build:** `v0.5.80 dance1` (`4992c27`), startup module `ec33488d-86c9-4150-a3df-7efb735cd0e3`.
- **Mastermind save:** 5 fights (`L45–1788` TB, `L1815–2398` TB, `L2420–3361` RT, `L3378–4827` RT, `L4843–5521` RT). 561 commands issued, 559 ended; **0 AI Control exceptions** (4 unrelated mod errors: 2 `WrathPatches` `ChannelPositiveHarm`, 1 `WrathPatches` `ClashingRocks`, 1 `VisualAdjustments2` NRE).
- **Overlord save:** 4 fights (`L8–1165` mixed TB/RT, `L1196–2189` RT, `L2197–2651` RT, `L2664–3933` TB where the author used a ToyBox kill-all cheat near the end to avoid a party wipe). 377 commands issued, 377 ended; **0 AI Control exceptions** (1 `VisualAdjustments2` NRE).
- **Combat log:** 42,334 lines (4 dispels by `CR6_BabauStandard`, 66 `Cure` entries, 3 `Shadow Demon` spawns; 0 logged casts of `Dimension Door`, `Corrupt Magic`, `Omox_Ability_LiquidLeap`, or `Shrouded Step`).

| Input file (not committed) | Size (bytes) | SHA-256 |
|---|---|---|
| `Log-mastermindsave.txt` | 1,252,276 | `abd4cc5c10bf87c8fd444d292ba04f46bbd10186d8ea2beab9422b19d785fc73` |
| `Log-overlordsave.txt` | 787,700 | `6559a07b6d1863ddb75ca3d54ba8b06831112553a491102595a8733ab4b63276` |
| `combatLog.txt` | 1,530,889 | `8e8e883c7d794c64b4586cad03b9643a1993d983646c841e790a04ad6d78628a` |
| `Playtest_feedback-concerns.txt` | 3,306 | `f0bfed77581eee7f1ae19f49324919a5c330144649da053c71e2a91abf7f0824` |

---

## 2. Author Feedback & Log Findings (both TB & RT)

### 2.1 Ally potion healing overhaul

**Evidence from the logs:** Across both saves (`=> Item:(heal)`: Mastermind 38 self / 29 ally; Overlord 7 self / 13 ally), two failure modes stood out:

1. **Squishy, ranged, and support companions walking into frontline danger:**
   - Mastermind `L915`: `Aeiluvetar` walked `12.2m` to touch-heal `Camellia` (`[AoO 2] [exposed]`).
   - Mastermind `L1000`: `Cambion Bard` walked `10.9m` to touch-heal `Camellia` (`[AoO 2] [its path: AoO 4]`).
   - Mastermind `L1141`: `Lann` walked `11.1m` (`[AoO 2]`) and `L1161` `Seelah` walked `11.1m` (`[AoO 1] [exposed]`) to heal `Bandit Alchemist`.
   - Mastermind `L4107`, `L4243`: `Bandit` walked `[into Grease]` to heal `Tripper` and `Camellia`.
   - Overlord `L3543` (`Woljif` `5.1m` `[exposed] -> Seelah`), `L3700` (`Lann` `6.1m` `[AoO 1, 10% down] -> Ulbrig`), and `L3711` (`Nenio` `7.4m -> Albedo`).
2. **Handing potions to allies who still held healing potions on their own belt:**
   - `v0.5.50` skipped hand-over only when the recipient held the *exact same* potion/ability (`SamePotion`). When `Bandit Alchemist` carried and drank `Cure Critical Wounds` (`L1252`, `L1437`), `Camellia` (`L1259`, `Cure Moderate Wounds`) and `Aeiluvetar` (`L1298`, `Cure Serious Wounds`) still walked up to hand him weaker/different cure potions.
   - Likewise `Cambion Bard` (`L1193`), `Bandit` (`L4277`), and `Wenduag` (`L4297`) handed cure potions to `Camellia` while she repeatedly drank her own `Cure Critical Wounds` (`L3643`, `L3977`, `L4310`, `L4329`).

**Fixes implemented (`Tactics/PotionHandoffRules.cs`, `Tactics/TacticalEngine.Handoff.cs`, `Tactics/TacticalEngine.cs`, `Tactics/UnusedState.cs`, `Tactics/UnusedWitness.cs`):**

1. **Reserve last quick-slot healing potion for self (`KeepLastHealPotionForSelf`, `CountQuickSlotHealingPotions`):**
   - Counts total charges of healing potions across the unit's quick slots (`IsHealingPotion`).
   - If `quickSlotHealPotions <= 1`, ally hand-over is withheld (`UnusedReason.LastHealPotionReserved`: `"kept last healing potion for self-emergency"`), keeping the last healing potion available for self-emergency.
2. **Any quick-slot healing potion blocks unnecessary hand-over (`RecipientDrinksOwn`, `IsHealingPotion`):**
   - When the offered hand-over is a healing potion and the conscious, able-to-drink recipient holds *any* quick-slot healing potion (not just an identical match), hand-over is skipped (`UnusedReason.RecipientHoldsOwn`: `"the ally holds a matching or healing potion and can drink it"`). Downed or incapacitated allies who cannot drink still receive help if safe.
3. **Avoid exposure & veto risky potion approaches (`PotionHandoffRules.AllowApproach`, `IsBacklineOrSquishyForHandoff`, `AllowPotionHandoffApproach`, `Approach.ExposureDetour`, `PlanApproach` / `PlanApproachMiss` `avoidExposure`):**
   - Healing potion hand-overs set `avoidExposure = true` in path planning so they prefer safe/unexposed spots around the ally when reachable within budget.
   - Pre-candidate (`EvaluateAbility`) and post-path (`RepriceRealPaths`) gates reject risky approaches (`UnusedReason.HandoffTooRisky`: `"walking to hand over a healing potion is too risky"`):
     - **Any unit:** blocks approaches entering harmful areas (`inArea`), approaches exceeding `RiskTolerance`, and non-downed approaches that provoke AoOs (`provokeAttacks > 0 && !targetDowned`) or stay exposed at high drop risk (`clampedDrop > RiskTolerance * 0.5f`).
     - **Backline / ranged / support / badly-hurt givers (`IsBacklineOrSquishyForHandoff`):** blocks *any* AoO (`provokeAttacks > 0`) or exposed landing spot (`exposed`, including landing adjacent to threatening enemies or positive exposure cost), even for a downed target.
   - `AddMobilityCandidate` also excludes healing potion hand-overs (`IsHealingPotionHandoff`) so toggling `Acrobatics (Mobility)` does not bypass the AoO safety gate.

---

### 2.2 Orvath's `Dimension Door, Single`

**Why Orvath never cast it in Mastermind or Overlord (no bug in ability execution or teleport reader):**

- **Recognized and offered:** `[Coverage]` lists `Dimension Door, Single (teleport: approach and escape)` in both Mastermind (`L64`) and Overlord (`L16`).
- **Mastermind `[Unused]` after every fight:**
  - `L1751` (F1): `best 0 (action unavailable)`
  - `L2369` (F2): `best 82.7 (scored earlier, not chosen; last: action unavailable)`
  - `L3331` (F3): `best 3 (scored earlier, not chosen; last: teleport route withheld (cost, mount, held charge or crowd))`
  - `L4797` (F4): `best 34.9 (scored earlier, not chosen; last: action unavailable)`
  - `L5493` (F5): `best 62.2 (scored earlier, not chosen; last: action unavailable)`
- **Why it lost:** `Dimension Door, Single` uses a **Standard action** (`Radius=0`). Whenever Orvath had a Standard action free in Mastermind, his offensive Standard blasts and crowd-control spells scored higher (e.g., `Torrent=182.0` at `L5230`, `Magma Blast=116.2` at `L5386`). When Orvath dropped hurt in RT (`L3845` HP 62%, `L4029` HP 54%, `L4097` HP 40%, `L4208` HP 57%), his action flags were `[-MW--]` — his Standard action was already on cooldown, leaving only a Move-action self-heal potion or walk.
- **Overlord:** Across all 26 decision rows for Orvath, his HP stayed `HP100%` (taking a free 5-ft step out of melee once at `L2941`), so neither an emergency escape nor a chasm teleport was needed.
- **Manual RT cast:** Manual casts worked cleanly because the game's teleport delivery itself had no defect.

---

### 2.3 Teleports (party companions + Demonology demons)

Audited teleport coverage across Demonology demons and companion classes:

- **Demonology demons:**
  - `CR10_DerakniStandard` (`DimensionDoorHell`): point-capable teleport (`approach and escape`).
  - `CR9_VrockStandard` (`Vrock_Ability_GreaterTeleport`): unit-targeted teleport (`approach`).
  - `CR12_OmoxStandard` (`Omox_Ability_LiquidLeap`): Swift unit-targeted teleport (`approach`).
- **Companion / Mythic abilities:** `Shrouded Step`, `Dimensional Slide`, `Demonic Charge`, `Spell Dance`, and `Flash Step` are all read and routed through the shared teleport engine.
- **Fixes implemented (`Tactics/TacticalEngine.Teleport.cs`, `Tactics/TacticalEngine.cs`, `Tactics/CoverageReport.cs`):**
  1. **Swift/Free teleport Full Attack credit (`Candidate.TeleportFullPayoff`):** Swift and Free teleports (`Omox_Ability_LiquidLeap`, `WitchOfTheVeilShroudedStepAbility8`, `SpellDanceDimensionDoorCasterOnly`) preserve the caster's Full-Round attack. `AddWeaponCandidates` (computed prior to `s_LastDeathHarm = 0f` for the single attack) and `AddAdvanceCandidate` now store `TeleportFullPayoff`, and `AddTeleportApproach` credits `TeleportFullPayoff` when `ctx.CanFullAttack` and the teleport slot is `Swift` or `Free`.
  2. **Accurate `[Coverage]` label:** Unit-targeted teleports (`!ability.CanTargetPoint`, e.g., Vrock and Omox) now report `(teleport: approach)` rather than claiming `(teleport: approach and escape)`; point-capable teleports continue reporting `(teleport: approach and escape)`.

---

### 2.4 All 5 Dispel Magic variants (companions & summons)

| Variant | Blueprint / Level | Prior state (`5308c92`) | Fix (`c2e2d4e`) | Verified status |
|---|---|---|---|---|
| **Dispel Magic (Target)** | `DispelMagicTarget` (Lv 3) | Read; targeted enemies & allies (`sides: enemy ally self`) | Verified via `V0580-REVIEW` | `valued: dispel [sides: enemy ally self]` |
| **Dispel Magic (Point)** | `DispelMagicPoint` (Lv 3) | Read; targeted area effects at point (`sides: enemy`) | Verified via `V0580-REVIEW` | `valued: dispel [sides: enemy ]` |
| **Dispel Magic, Greater (Target)** | `DispelMagicGreaterTarget` (Lv 6) | Read; targeted enemies & allies (`sides: enemy ally self`) | Verified via `V0580-REVIEW` | `valued: dispel [sides: enemy ally self]` |
| **Dispel Magic, Greater (Area)** | `DispelMagicGreaterArea` (Lv 6, 20-ft burst) | Blueprint has `EffectOnAlly=Helpful`, `EffectOnEnemy=None` -> `helpfulOnly=true` blocked enemy targeting (`sides: ally self`) | `helpfulOnly` in `TacticalEngine.cs` and `tools/ProfileAudit/Audit.cs` excludes `profile.Dispels` (`NeutralizePoison`, `RemoveCurse`, `BreakEnchantment` still have `CanTargetEnemies=false`) | `valued: dispel [sides: enemy ally self]`; Nalfeshnee & 4 other summons now use it against enemies |
| **Corrupt Magic** | `CorruptMagic` (Lich Lv 9) | Rejected at runtime by `DispelUnsupported` (`OnSuccess` runs `ContextActionChangeSharedValue(Damage, Add +1)`), and `CorruptMagicBuff` `Shared * -1` read as a positive buff + guessed mark | Negative `Multiplier` on non-Simple `ContextValue` classified as penalty; `DispelUnsupported` reads `ContextActionChangeSharedValue` `Add > 0`; `ValueModel.ExpectedDispelCount` + `DispelSharedDebuffWorth` score cumulative `-1` per dispelled buff to Attack, Damage, AC & Saves | `valued: debuff by its penalties, dispel [sides: enemy ]` |

- **Bonus improvements from the same `helpfulOnly` & `Multiplier < 0` fixes:**
  - `DivineDismissalDispelMagicGreaterArea`, `DivineDismissalDispelMagicGreaterTarget`, `DispelMagicRadianceAbility`, and `TricksterTrickeryTier1/2AbilityTarget` & `AbilityPoint` now target enemies properly (`TricksterTrickeryTier1/2AbilityPoint` moved out of `NEVER OFFERED`).
  - `CrushingBlowAbility` (`CrushingBlowBuff` uses the same `AddContextStatBonus` `Shared` `Multiplier=-1` layout) moved out of `nothing (unreadable buff)` to `valued: buff parts [parts: OnHitBuff 0 | sides: enemy ]`.

---

### 2.5 All 29 Demonology mod summons (`docs/competence/SUMMON_KITS_DEMONOLOGY_UNITS.txt`)

Audited every ability and toggle across all 29 units summoned by Demonology (`Demonic Art`) in `v0.5.80_review_c2e2d4e/summon_kits.txt` + game exports:

| # | Demon | Blueprint (`summon_kits.txt`) | Abilities (read/total) | Teleports / Dispels / Special notes |
|---|---|---|---|---|
| 1 | Dretch | `CR2_DretchStandard` | 2 / 2 read | All read |
| 2 | Cambion | `CR2_CambionStandard_Ranged` | 5 / 7 read | `SinfrenzyBasic` passive on-by-default toggle; `PointBlankShotAbility` off-by-default passive toggle |
| 3 | Quasit | `CR2_QuasitStandard` | 2 / 2 read | All read |
| 4 | Abricandilu | `CR3_AbrikandiluStandard` | 3 / 3 read | All read |
| 5 | Vermlek | `CR3_VermlekStandard` | 2 / 2 read | All read |
| 6 | Schir | `CR4_SchirStandard` | 2 / 3 read | `ExpeditiousRetreat` guessed 0.5 (`BuffMovementSpeed`) |
| 7 | Brimorak | `CR5_BrimorakStandard` | 4 / 4 read | `DispelMagicTarget`, `DispelMagicPoint` |
| 8 | Babau | `CR6_BabauStandard` | 2 / 2 read | `DispelMagicTarget`, `DispelMagicPoint` (used in Overlord `combatLog.txt`) |
| 9 | Incubus | `CR6_IncubusStandard` | 2 / 2 read | All read |
| 10 | ShadowDemon | `CR7_ShadowDemonStandard` | 1 / 3 blueprint facts | **Fixed:** `ShadowConjuration` & `ShadowEvocation` are `AbilityShadowSpell` containers (`Log-overlordsave.txt` L261); `AbilityDiscovery.AddOne` now expands only their native castable conversions (27 spells on bar in Overlord) and skips the uncastable bare containers |
| 11 | Succubus | `CR7_SuccubusStandard` | 3 / 3 read | All read |
| 12 | Nabasu | `CR8_NabasuStandard` | 4 / 5 read | `NabasuDeathStealingGazeAbility` on by default (game-managed aura) |
| 13 | Vrock | `CR9_VrockStandard` | 6 / 6 read | `Vrock_Ability_GreaterTeleport` (unit-targeted teleport approach) |
| 14 | Derakni | `CR10_DerakniStandard` | 4 / 4 read | `DimensionDoorHell` (point-capable teleport approach & escape) |
| 15 | Kalavakus | `CR10_KalavakusStandard` | 15 / 16 read | `Kalavakus_Ability_EnslaveSoul` read Soft CC + guessed 0.5 buff part |
| 16 | Gibrileth | `CR11_GibrilethStandard` | 10 / 10 read | All read |
| 17 | Retriever | `CR11_RetrieverStandard` | 4 / 5 read offline | `RetrieverEyerRay_Petrify` applies stock `Common/Petrified` (`ea0361160ee769242b6de33b4e82c093`); absent from offline export folder, loads natively in-game as Hard CC (`UnitCondition.Petrified`) |
| 18 | Coloxus | `CR12_ColoxusStandard` | 10 / 11 blueprint facts | **Fixed:** `ShadowEvocation` (`AbilityShadowSpell` bare container) skipped in `AbilityDiscovery` while keeping all castable conversions |
| 19 | Omox | `CR12_OmoxStandard` | 3 / 3 read | **Improved:** `Omox_Ability_LiquidLeap` (Swift unit-targeted teleport) now receives Full Attack payoff (`TeleportFullPayoff`) |
| 20 | Glabrezu | `CR13_GlabrezuStandard` | 8 / 8 read | `DispelMagicTarget`, `DispelMagicPoint` |
| 21 | Olioodro | `CR13_OolioddrooStandard` | 5 / 5 read | All read |
| 22 | Nalfeshnee | `CR14_NalfeshneeStandard` | 8 / 9 read | **Fixed:** `DispelMagicGreaterArea` now targets enemies (`[sides: enemy ally self]`) alongside `DispelMagicGreaterTarget`. `UnholyNimbusCast` intentionally withheld (1-round delayed expiration callback; `UnholyNimbusBlast` read as Hard CC) |
| 23 | Painajai | `CR14_PainajaiStandard` | 7 / 7 read | All read |
| 24 | Lilitu | `CR17_LilituStandard` | 3 / 4 read | `StaggeringCriticalToggleAbility` passive on-by-default toggle |
| 25 | Marilith | `CR17_MarilithStandard` | 2 / 3 read | `StaggeringCriticalToggleAbility` passive on-by-default toggle |
| 26 | Vavakia | `CR18_VavakiaStandard` | 8 / 9 read | `Vavakia_ToggleAbility_FrightfulPresence` on by default (game-managed aura) |
| 27 | Balor | `CR20_BalorStandard` | 2 / 2 read | All read |
| 28 | Gallu | `CR19_GalluStandard` | 10 / 12 read | `Gallu_ActivatableAbility_AuraOfHavoc` (game-managed aura) & `StaggeringCriticalToggleAbility` on by default |
| 29 | Vrolikai | `CR19_VrolikaiStanard` | 4 / 5 read | `Vrolikai_Ability_DeathStealingGaze` on by default (game-managed aura) |

---

### 2.6 Bonus log bug: `Acrobatics (Mobility)` `WithUnitCommand` pending `MoveRange` halving

- **Evidence (`Log-mastermindsave.txt` L996–1002):** `Cambion Bard` turned on `Acrobatics (Mobility)` (`L998`, `WithUnitCommand`) for a `10.9m` walk (`L1000`). When the toggle activated, the game halved movement speed, so the walk ended short at `6.8m` (`L1001`) while provoking 4 AoOs (HP 100% -> 38%), and the turn ended (`L1002`) without reaching the target.
- **Fix (`Tactics/ToggleLockRules.cs`, `Tactics/TacticalEngine.Modes.cs`, `Tactics/TacticalEngine.cs`, `GameInterface/CommandDispatcher.cs`):** Added `ToggleLockRules.EffectiveMoveRange` (clamped at `scale <= 1f` for Trickster `1.5f` safety) and `ApplyPendingMobilityMoveRange`, wired into `BuildContext` (TB/RT/fallback `MoveRange`) and `CommandDispatcher.TryPrepare` (`oneMove`), so movement budgeting accounts for the pending Mobility speed reduction whenever `toggle.IsOn && !toggle.IsStarted`.

---

## 3. Verification Summary (`c2e2d4e`, offline vs in-game)

- **In-game playtest (`review1`):** **Unplayed.** All runtime fixes above remain to be confirmed in-game.
- **Release build (`CompanionAI_Pathfinder.csproj`):** 0 warnings, 0 errors (`1,551,872` bytes, SHA-256 `f3765ebd...`, MVID `e93cd901-82cb-427b-8814-24d31b8a073a`).
- **Automated unit tests (`CompanionAI.Tests` Release):** **1,338 passed, 0 failed, 0 skipped** (extended `PotionHandoffTests`; added `V0580ReviewTests`).
- **Script tests:** **27 / 21 / 3 passed**.
- **ProfileAudit:** Exit **0** (`44,819` blueprints loaded, `1` allowed failure `AchaekekSacredWeaponFeature.jbp`; `4,808` abilities, `0` errors; `V0580-REVIEW` **28/28**, `DANCE-FLASH` **29/29**, `V0550-REVIEW` **44/44**, `AUDIT-V050` **43/43**, `TELEPORT-APPROACH` **12/12**).
- **Diffs vs `5308c92`:** `fusion.json` byte-identical (0 lines); `summon_kits.txt` only the 5 `DispelMagicGreaterArea` upgrade rows; `sigs.txt` 2,158 (`+1` verified `ContextActionChangeSharedValue::AddValue`, `0` removed).
- **Native harnesses:** **98 / 14 / 10** (`0` failures).

---

## 4. Limits

- `review1` (`c2e2d4e`) has not yet been playtested in Wrath of the Righteous.
- `Nalfeshnee_Ability_UnholyNimbusCast` remains withheld because `UnholyNimbusCast` applies a 1-round delayed expiration callback (`UnholyNimbusBlast` is read as Hard CC).
- `RetrieverEyerRay_Petrify` appears `unread` offline only because stock `Common/Petrified` (`ea0361160ee769242b6de33b4e82c093`) is missing from the offline export folder; in-game it loads and reads `UnitCondition.Petrified`.
- `ExpeditiousRetreat` on `Schir` keeps the 0.5 movement-speed guess; `Kalavakus_Ability_EnslaveSoul` reads Soft CC plus a 0.5 guessed buff part.

---

## 5. Replay / Focused In-Game Test Steps (TB & RT)

1. **Ally potion healing (TB & RT):**
   - Put a single `Cure` potion on a backline companion's belt and have a frontline ally injured while the ally still holds a different healing potion in its belt. Confirm `[Unused]` logs `"kept last healing potion for self-emergency"` or `"the ally holds a matching or healing potion and can drink it"`.
   - Injure an ally with an empty belt near enemies while a backline/ranged/support companion holds >= 2 healing potions and only exposed / AoO walks exist. Confirm `[Unused]` logs `"walking to hand over a healing potion is too risky"`, and that safe/unexposed paths still heal.
2. **All 5 Dispel Magic variants (especially `Dispel Magic, Greater (Area)` & `Corrupt Magic`):**
   - Fight buffed enemies with a Lich (`Corrupt Magic`), Nalfeshnee summon (`Dispel Magic, Greater (Area)`), and a caster with `Dispel Magic (Target/Point)` and `Dispel Magic, Greater (Target)`. Confirm enemy-targeted dispels are scored and cast, and `Corrupt Magic` values both stripped buffs and the cumulative penalty.
3. **Swift/Free teleports & Demonology summons:**
   - Summon `Omox` (`Liquid Leap`), `Derakni` (`Dimension Door`), `Vrock` (`Greater Teleport`), and `Nalfeshnee`; confirm `[Coverage]` shows `(teleport: approach)` for Vrock/Omox vs `(teleport: approach and escape)` for Derakni, and Omox uses `Liquid Leap` into a full attack when adjacent reach is worth it.
   - Summon `Shadow Demon` or `Coloxus` and confirm `[Coverage]` no longer reports bare `Shadow Conjuration` / `Shadow Evocation` as `effect not understood` while keeping their shadow spells usable.
4. **Pending `Acrobatics (Mobility)` walks:**
   - Have a companion toggle `Acrobatics (Mobility)` on before moving toward a distant target and confirm it respects the halved move distance rather than undershooting and wasting its turn after provoking AoOs.

---

## 6. Review2 (4 December 2026, Claude)

Claude reviewed this pull request against the decompiled game; the author then asked for the defects to be fixed, the
recommended hand-over rules, a heal order, the same walking rules for healing scrolls and wands, and a check that
non-healing potions and scrolls are unchanged. Code `e42586f`, both modes. **Not played.** Receipt:
[checks](competence/V0580_REVIEW2_CHECKS.json).

### 6.1 Review verdict

Sound overall. The dispel, Corrupt Magic, shadow-spell, Mobility and teleport changes match the game:

- Corrupt Magic adds 1 to the shared value on each successful dispel, and its buff applies minus that value.
- `ItemEntity.IsSpendCharges` is `GainAbility && SpendCharges`.
- `AbilityData.GetConversions` gives the shadow-spell conversions.

Two defects were fixed:

1. **A safer spot it never walks to.** When the straight spot to the ally was exposed, the unexposed-side search could
   still pick another exposed spot. That spot is not a detour, so the walk went straight to the ally. The hand-over was
   priced and judged at one spot and walked to another. Only an unexposed spot may now replace the straight one
   (`PlanApproachMiss`, `exposureOnly`).
2. **A full-attack read for every enemy.** The full-attack payoff for swift and free teleports read each enemy's full
   attack routine for every unit, every decision. It is now read only for a unit that holds a swift or free teleport
   (`HoldsQuickTeleport`).

### 6.2 Hand-over rules (author decisions)

- **The last healing potion goes to a downed ally.** A downed ally cannot drink its own potion, so the reserve no longer
  applies to it (`KeepLastHealPotionForSelf(…, recipientDowned)`). Whether the revive is worth the potion stays the
  revive price's question.
- **A back-line giver may revive from a spot in an enemy's reach.** A downed ally lies beside whoever dropped it, so the
  hand-over spot is nearly always in an enemy's reach. Back-line, ranged, support and badly hurt givers may now take that
  spot to revive a downed ally when:
  - the walk provokes no attack of opportunity;
  - the chance of going down there is at most a quarter of the unit's risk tolerance (`BacklineReviveDropShare`).
  
  They still never walk into an enemy's reach for a standing ally, never provoke, and never enter a harmful area.

### 6.3 Heal order (author request)

Healing a party member, an AI-controlled unit uses its **spells first, abilities second, potions third, scrolls fourth
and wands last** (`HealOrderRules`, `TacticalEngine.ApplyHealOrder`):

- The rule compares the heals one unit can give one recipient now, after every other rule: affordable, not failed, and
  past the Progressive and item policies.
- The earliest source whose best heal is worth at least half of the best heal from any source is used. The later
  sources' heals of that recipient wait.
- The chosen heal is ranked at the best heal's value, so healing still happens exactly when it would have before. Only
  the source changes.
- A heal worth under half the best is not a comparable heal. Example: a Cure Light Wounds slot against a Cure Critical
  Wounds potion for a dying ally. The stronger later source is then used.
- The next decision, a later source comes back once the earlier one is spent or no longer comparable.

Sources:

| Source | What counts |
|---|---|
| Spell | a spell from a spellbook |
| Ability | a class feature or spell-like ability, or an item whose uses come back with a rest or are never spent (the game's `ItemEntity.RestoreCharges` rule) |
| Potion | a potion, drunk or handed over, or another used-up item |
| Scroll | a scroll |
| Wand | a wand |

Limits:

- The order is per unit: one unit's spell does not hold back another unit's potion.
- Area heals are grouped together, as one recipient.
- The decision log names each choice once a round:
  `[Heal] <unit>: <heal> (<value>, spell) before <heal> (<value>, potion) - spells, abilities, potions, scrolls, wands in that order`.

### 6.4 Healing scrolls and wands walk like potion hand-overs (author request)

A healing scroll or wand used on an ally is a touch, like a potion handed over. It now takes the hand-over's walking
rules (`IsGuardedHealItemUse`, `AllowHealItemApproach`):

- It searches for an unexposed side of the ally.
- It is refused when the walk is too risky, both before and after the real path is priced.
- It never switches Mobility on.

Spellbook spells and class abilities are not gated this way; their walks keep the ordinary risk price. The `[Unused]`
reason now reads "walking to heal an ally with a potion, scroll or wand is too risky".

### 6.5 Undead companions (author question)

Healing is read per recipient, the way the heal value already reads it (`HealsRecipient`):

- A Cure item heals a living companion and is no heal for an undead one.
- An Inflict item heals an undead companion (a Lich, an undead ally) and is no heal for a living one.
- The branch is the game's own condition on each unit (`ContextConditionHasFact`, read per recipient). Inflict Wounds
  heals a unit with the undead type or negative-energy affinity (a dhampir); Cure Wounds heals a unit without the undead
  type.
- An undead or construct recipient needs a branch that says it heals them; a heal with no branch counts for the living
  only. Only two scrolls carry such a heal: Cleanse and Soothing Mud.

This reading applies to:

- the heal order;
- the last-potion reserve: an undead companion's Inflict potions are its healing potions, and a living companion's are
  not;
- "the ally holds its own healing potion": an undead ally holding an Inflict potion drinks its own;
- the walking rules.

Before review2, the hand-over rules counted any potion with a heal anywhere in it, so Inflict potions counted as healing
for the living.

What did not need changing:

- the heal value itself (`ScoreAbility` already read each recipient's branch);
- revives (`PartyCanRevive`);
- area friendly fire: a Mass Cure or Channel Positive Energy that would catch an undead companion is charged its damage
  to it, by each ally's own branch.

### 6.6 Non-healing potions, scrolls and wands are unchanged

Every rule in this pull request and in review2 that concerns potions, scrolls or wands keys on a heal:

- the reserve, "holds its own", the walking rules and the heal order all read `HealsRecipient`;
- `HealsRecipient` is false for an ability with no heal.

The other potion and scroll changes in this pull request are intended:

- dispel scrolls can now target enemies;
- shadow-spell scrolls keep their conversions.

Evidence (ProfileAudit `V0580-REVIEW2`, on the exported game data):

| Usable items | Heal | Heal on a branch the recipient decides | Do not heal |
|---|---:|---:|---:|
| Potions | 12 | 12 | 102 |
| Scrolls | 24 | 22 | 626 |
| Wands | 16 | 16 | 212 |
| Other and utility items | 0 | 0 | 101 |

- All 1,093 usable items were read, and each counts as healing exactly when its ability reads a heal.
- 22 named non-healing potions, scrolls and wands take none of the heal rules. Among them: Bull's Strength, Haste,
  Barkskin, Shield of Faith, Neutralize Poison, Dispel Magic, Restoration, Fireball, Mage Shield, Invisibility.
- The `ITEMS` audit lines are identical to the pull request's head.

### 6.7 Checks on `e42586f`

- Release build: 0 warnings, 0 errors.
- Unit tests: 1,363 pass (25 new: heal order, wands last, the hand-over rules). Script tests: 27/21/3.
- ProfileAudit: exit 0; `V0580-REVIEW2` 21/21 (new); `V0580-REVIEW` 28/28, with its pure-rule line updated for the
  back-line revive and its route names for the renamed gates.
  - Every other report line equals the pull request's head (`c2e2d4e`) on the same inputs.
  - The Fusion matrix and summon detail are byte-identical.
- Native harnesses: 98/14/10.
- SigDump: 2,159, one external reference added (`BlueprintItemEquipment.RestoreChargesOnRest`). It is defined in the
  supplied game assembly and is the field the game's own rest rule reads.
- Package: `test-builds/AI-Control-FACC-v0.5.80-dev-review2-e42586f-UMM-test.zip`, MVID
  `f12bd263-7eb1-4ac5-8cdd-954164e64165`, UMM 0.5.80. It replaces review1 (unplayed; in git history at `8925610`).

### 6.8 Replay (both modes)

1. **Heal order:**
   - Give a cleric Cure spells and a belt with Cure potions, scrolls and wands, and let an ally drop to half HP.
   - Confirm the spell is used first, and the `[Heal]` line names the source order.
   - Spend the slots and confirm the potion, then the scroll, then the wand.
2. **Not comparable:** let an ally fall near death while the healer has only a Cure Light Wounds slot and a Cure
   Critical Wounds potion. Confirm the potion is used.
3. **Scroll and wand walks:** have a back-line caster heal a front-line ally with a Cure scroll or wand while enemies
   threaten every side of the ally. Confirm `[Unused]` reads "walking to heal an ally with a potion, scroll or wand is
   too risky", and that a safe side is used when one exists.
4. **Downed ally:** let an ally drop next to an enemy. Have a back-line companion hold one healing potion. Confirm it
   revives the ally when its walk provokes nothing and the spot is not dangerous; it keeps the potion for a standing ally.
5. **Undead companion:** with an undead companion (or a Lich) in the party, give the healers Cure and Inflict potions.
   Confirm the undead companion gets Inflict potions and never Cure, and living companions get Cure and never Inflict.

---

## 7. Review3 (4 December 2026, Claude)

The author asked for two follow-ups after review2. Code `2ddd5e7`, on top of review2. **Not played.**

### 7.1 Area heals count as on their way (real time)

Since v0.5.50, a single-target heal ordered in real time is recorded with its expected HP while it runs. The other
companions' heals then count that HP as already on its way, so none of them heals the same ally a second time.

Area heals were left out. Two healers could both channel, or one could hand a potion to an ally a channel was about to
heal. Now an area heal, when ordered, records its expected heal for each hurt party member it reaches
(`AreaHealRecipients`, `CombatMemory.NotePendingHeals`). An ally counts when it:

- is inside the area's radius around where it is aimed;
- passes the area's target filter;
- is on a branch that heals it (an undead companion in a positive-energy burst is not counted);
- is missing HP, downed allies included.

Cone- and line-shaped heals are left out. Turn-based needs none of this: companions act one at a time.

### 7.2 Mobility only for a walk that fits (both modes)

Mobility is switched on before a walk that would provoke attacks of opportunity, when the walk still fits at
Mobility's (half) speed. That check measured the straight line to the spot. The real path around bodies and obstacles
can be much longer: in the v0.5.80 playtest the Cambion Bard switched Mobility on for a 10.9 m walk, stopped at 6.8 m
and took four attacks of opportunity.

Mobility is now switched on only when the walk's native path also fits at Mobility's speed (`MobilityWalkFits`,
`ToggleLockRules.MobilityWalkFits`):

- The path is prepared as the dispatcher would for the order, then released (`CommandDispatcher.CanPrepareMeasured`).
  This costs one path query, and only when Mobility is about to be switched on.
- A walk the dispatcher would refuse gets no Mobility either.
- The `[Modes]` line says why when it is withheld, for example "its real path (10.9m) would not fit at 50% speed (6.8m)".
- A Trickster's fast Mobility keeps full speed, as before.

### 7.3 Checks on `2ddd5e7`

- Release build: 0 warnings. Unit tests: 1,373 pass (10 new for `MobilityWalkFits`). Script tests: 27/21/3.
- ProfileAudit: exit 0; `V0580-REVIEW2` 24/24 (3 new); `V0580-REVIEW` 28/28; `COUP-REACH` 29/29.
  - `COUP-REACH` now accepts `CanPrepare` reaching the shared preparation through `CanPrepareMeasured`.
  - Every other report line equals the pull request's head (`c2e2d4e`); the Fusion matrix and summon detail are
    byte-identical.
- Native harnesses: 98/14/10. SigDump: 2,159, no external reference added since review2.
- Package: `test-builds/AI-Control-FACC-v0.5.80-dev-review3-2ddd5e7-UMM-test.zip`, MVID
  `bd57f847-a97d-44d8-90eb-dcd65d0548de`, UMM 0.5.80. It replaces review2 (unplayed; in git history at `c2ee4c8`).

### 7.4 Replay

1. **Area heal, real time:** let two allies take damage near each other while a cleric with Channel Positive Energy
   and another healer are free. Confirm the second healer does not heal an ally the channel is about to heal, and heals
   someone outside it instead.
2. **Mobility:** in turn-based, let a companion with Mobility walk to an enemy around a body or an obstacle, provoking
   on the way. With a long path, confirm the `[Modes]` line explains that Mobility was withheld; with a short one,
   confirm Mobility goes on and the walk reaches its target.

