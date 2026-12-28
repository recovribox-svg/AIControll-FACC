# Audit of AI Control Changes Since `v1.0.0` (`311a9ad..f20c87c`)

- **Repository:** `recovribox-svg/CombatAIPWOTR`
- **Target Branch:** `claude/dreamy-pasteur-b9h3rn`
- **Reviewed Range:** `311a9ad..f20c87c` (tag `v1.0.0` to `v1.0.4-dev choices1`, 33 commits)
- **Checked Source:** `923ebc2` (`test-builds/AI-Control-FACC-v1.0.4-dev-choices1-923ebc2-UMM-test.zip`, SHA-256 `666d7e9b...`, MVID `f638e42d-f93b-4f9a-a964-a679867966ef`)
- **Scope:** Review only; zero mod code modified.

---

## Verification Summary

### Executed Checks & Results

| Check | Scope / Inputs | Outcome |
| --- | --- | --- |
| Release build | `dotnet build CompanionAI_Pathfinder.csproj -c Release` against WotR 2.7.0w `Managed` reference set | **Pass** — `0` warnings, `0` errors |
| Signature parity (`SigDump`) | Local `Release` `CompanionAI_Pathfinder.dll` vs packaged `923ebc2` test-build DLL (`MVID f638e42d-f93b-4f9a-a964-a679867966ef`) | **Pass** — `2,607` signatures, `0` diff lines |
| Game-independent unit tests | `dotnet test tests/CompanionAI.Tests -c Release` | **Pass** — `1,876` passed, `0` failed |
| Python script tests | `BlueprintInventory/test_inventory.py`, `InvocationLedger/test_ledger.py`, `ProfileAudit/test_audit.py` | **Pass** — `27`, `21`, and `3` tests passed (`0` failures) |
| `ProfileAudit` (stock + mod DLLs) | `44,822` stock blueprints + `185` stock supplements + `TabletopTweaks-Core.dll` (`0.7.15`) + updated `IsekaiMod.dll` (`MVID a020e9c7-9746-4e82-9af9-f07a7c6af4d6`) | **Pass** on `V100-RC` (`12/0`), `V101-REVIEW` (`31/0`, live TTT-Core & updated IsekaiMod immunity layouts verified), `V103-FEEDBACK` (`24/0`), `V103-MODS` (`12/0`), `V103-REVIEW4` (`15/0`), `V103-REVIEW5` (`19/0`), `V103-REVIEW6` (`18/0`), `V104-CHOICES` (`14/0`), `ITEM-READING` (`61/0`, `0` flat guesses), `FUSION-COVERAGE` (`14,789 / 15,494`, `0` reader errors), `BLOCKLIST`; exposed **Findings T1–T4** below (`V103-RELEASE` passes `13/0` and `UNREAD-REASONS` passes `2/0` once T1/T2 harness defects are accounted for) |
| `ToggleCosts.Native` | Stock blueprints + `Psionics.dll` (`--mod-dlls`) | **Pass at `f20c87c`** (`98/0`) after bypassing T1; **fails `96/2` at literal `checked_source` `923ebc2`** (**Finding T4**) |
| `TomeBurn.Native` | Stock blueprints + `TabletopTweaks-Core.dll` + `TomeOfTheFirebird.dll` | **Pass** (`14/0`) after bypassing T1 |
| `ToyBoxSpend.Native` | Stock blueprints + `ToyBox.dll` | **Pass** (`10/0`) after bypassing T1 |
| `ProfileAudit --mod-content` | `Psionics.dll` (`977` added blueprints) | **Ran** after fixing T3 (`--externals` on `UnityEngine.*Module.dll`): `96` valued, `36` toggle valued, `140` toggle not managed, `4` GUESSED, `2` toggle GUESSED (**Finding 13b**), `1` nothing, `1` NEVER OFFERED |

### Checks That Could Not Be Run

- **Live Unity / in-game execution:** Not available in the headless review environment. All runtime interactions were verified against decompiled `Assembly-CSharp.dll` (WotR 2.7.0w), stock `.jbp` blueprint dumps, and the native rulebook harnesses above.
- **Offline `--mod-content` blueprint generation for updated `IsekaiMod.dll`:** `IsekaiMod`'s `ModContext` / `BlueprintsCache.Init` patch requires `dnlib.dll` (`3.1.0.0`, shipped with UnityModManager in a full game install) which is absent from the compile reference pack; `18/19` runtime blueprint-injection steps skipped with `FileNotFoundException: dnlib`. All `46` `IsekaiMod.Components.*` types in the updated `IsekaiMod.dll` were instead inspected directly via IL decompilation and checked via `V101-REVIEW` and `V103-RELEASE`.
- **Unprovided third-party mod DLLs:** Binaries for `WorldCrawl`, `ExpandedContent`, `Chronomancy`, `Maiar 1.6.1`, and `AutoLevelUpPro` were not present in the environment; changes touching them (`48ad960`) were reviewed by static inspection against decompiled game types and AI Control's reflection/blueprint contracts only.

---

## Ranked Gameplay Findings

### 1. [High] `ArmorBondWorth` appraises active Sacred Armor / Arcane Armor pool enchantments without subtracting `present`, pricing `now = 0` and causing every-round bond re-cast ping-pong until daily charges run out

- **File:Line:** `Tactics/TacticalEngine.WeaponBond.cs:199-203`, `Tactics/TacticalEngine.WeaponBond.cs:277-296`
- **Introducing commit:** `923ebc2`
- **Mode:** `both`
- **Confidence:** `confirmed`
- **Failure scenario:**
  1. On Round 1, a Warpriest (`Sacred Armor`) or Magus/Eldritch Scion/Shaman with an armor/shield bond pool casts the swift-action bond ability (`SacredArmorEnchantSwitchAbility` / `SacredArmorShieldEnchantSwitchAbility`). `PlanBond` chooses e.g. `+3` Enhancement AC (`TemporaryArmorEnhancementBonus3`) or `+2` + `Fortification 25%` (`SacredArmorEnchantFortification25Switch`).
  2. When the ability executes, `ContextActionArmorEnchantPool` attaches those `BlueprintItemEnchantment`s to the worn armor/shield, immediately raising `unit.Stats.AC` (via `AddStatBonusEquipment(StatType.AC, ModifierDescriptor.Enhancement, ...)`) and adding active fortification/resistance facts (via `AddItemModifierUnique`) to `unit`.
  3. On Round 2 (`left = 9` rounds remaining, `covered = rounds`), `PlanBond` populates `present` with the active pool enchantments (`PresentBond`, line `153`) and computes `with = worthOf(set)` and `now = worthOf(present)` (line `199`).
  4. Unlike `WeaponBondWorth` (which calls `CombatMath.RepriceWeaponEffects` to subtract `active` enchantments before adding `wanted`), `ArmorBondWorth` (`lines 285-295`) calls `AppraiseParts` directly against `unit`'s live stats and facts with no exclusion of `present`.
  5. Inside `AppraiseParts`:
     - `Increment(unit, StatType.AC, 3, ModifierDescriptor.Enhancement)` sees `unit` already has `+3` Enhancement AC on that armor and returns **`0`**.
     - `FortificationGain` / `EnergyResistance` see `unit` already carries the active feature granted by `AddItemModifierUnique` and return **`0`**.
  6. Consequently `One(e) == 0f` for every `e` in `present` (`now = 0f` and `bare = 0f`), whereas any unchosen bond property (such as `Fortification 25%/50%` when Round 1 picked pure `+AC`, or `Energy Resistance` / `+AC` when Round 1 spent budget on `Fortification 50%`) still scores `o.Gain > 0.5f`.
  7. Line `202` checks `with <= now * 1.1f + 0.5f`, which collapses to `with <= 0.5f` and fails. The AI spends another swift action and another daily Sacred Armor charge on Round 2 to overwrite the armor bond with the unchosen property — removing the Round 1 enhancement in the process. On Round 3 the newly active property now scores `0f` while `+AC` scores `> 0.5f` again, flipping back and forth every round until all daily charges are spent.
- **Evidence:**
  - Stock `TemporaryArmorEnhancementBonus1..5.jbp` use `AddStatBonusEquipment` (`Descriptor: Enhancement, Stat: AC, Value: 1..5`), not `ArmorEnhancementBonus` (so `own` on lines `155-156` stays equal to the item's permanent enhancement, while `unit.Stats.AC` holds the live `Enhancement` modifier).
  - Stock `Fortification25Enchant.jbp`, `Fortification50Enchant.jbp`, and `AcidResistance10Enchant.jbp` apply active unit features via `AddItemModifierUnique` (`Fortification25Feature`, etc.).
  - `TacticalEngine.InstantToggles.cs:271-297` (`HeldToggleValue` / `s_ToggleAsAbsent`) specifically exists to keep `AppraiseParts` from scoring an already-active toggle at `0`; `ArmorBondWorth` has no equivalent exclusion for `present`'s `ItemEnchantment` facts or armor `AddStatBonusEquipment` modifiers.
- **Smallest fix:** In `ArmorBondWorth`, exclude `present`'s `ItemEnchantment` facts (and the unit facts added by their `AddItemModifierUnique` components) from `AppraiseParts`'s existing-modifier / existing-fact baseline (parallel to `s_ToggleAsAbsent` in `TacticalEngine.InstantToggles.cs`), so `One(e)` measures each property against the bare unbonded armor rather than the currently bonded state.

---

### 2. [High] `Stormlord's Resolve` and `Elementalist*Ability` (`Group == None`) co-activate without mutual exclusion, and `StormlordsResolveActivatableAbility` (`DeactivateImmediately == false`) can never be turned off once the AI turns it on

- **File:Line:** `Tactics/TacticalEngine.StandingToggles.cs:132-133`, `Tactics/TacticalEngine.StandingToggles.cs:178-183`, `Tactics/TacticalEngine.InstantToggles.cs:236`, `Tactics/TacticalEngine.InstantToggles.cs:246`
- **Introducing commit:** `923ebc2`
- **Mode:** `both`
- **Confidence:** `confirmed`
- **Failure scenario:**
  - **Part A (`Stormlord's Resolve` one-way trap):** `StormlordsResolveActivatableAbility.jbp` (the standard Act 3 caster bracers worn by spontaneous casters such as Ember or Daeran) has `ActivationType: Immediately`, `Group: None`, `DeactivateImmediately: false`, `DeactivateIfCombatEnded: false`, and `StormlordsResolveBuff` carries `ChangeSpellElementalDamage(Electricity)`. `IsInstantToggle` classifies it as `InstantKind.Element`. Whenever Electricity beats the spell's own element on one fight or target (e.g. a non-demon undead/cultist), `AddToggleCandidates` switches `StormlordsResolveActivatableAbility` ON (`toggle.IsOn = true`). On the very next fight against Demons (100% immune to Electricity across Wrath of the Righteous), `AddElementOff` (`TacticalEngine.StandingToggles.cs:180`) checks `if (!toggle.IsOn || !toggle.Blueprint.DeactivateImmediately) return;` and exits immediately. Because `DeactivateIfCombatEnded` is also `false`, the AI **never** turns `Stormlord's Resolve` off for the rest of the session, locking every elemental spell on the wearer into `0`-damage Electricity unless the player manually intervenes.
  - **Part B (`Elementalist*Ability` stacking & broken `switchOn: false` pricing):** All four Elemental Specialist toggles (`ElementalistFireAbility`, `ElementalistColdAbility`, `ElementalistAcidAbility`, `ElementalistElectricityAbility`) also have `Group: None`. In `InstantValue` (`TacticalEngine.InstantToggles.cs:236`), `if (p.Instant == InstantKind.Element) return ElementValue(...);` returns before the sibling replacement loop (and line `246` skips `Group == None` anyway), leaving `replaces = null`. When `ElementalistFireAbility` is ON and the AI turns `ElementalistColdAbility` ON, Owlcat's `ActivatableAbility.OnDidTurnOn` does not deactivate `ElementalistFireAbility` (`Group == None`), so **both** toggles remain `IsOn == true` (`UnitPartChangeSpellElementalDamage.Elements = [Fire, Cold]`). Later:
    1. The AI cannot switch back to `Fire` via `AddToggleCandidates`, because `ElementalistFireAbility.IsOn` is already `true`.
    2. `AddElementOff` evaluates turning `ElementalistColdAbility` (or `ElementalistFireAbility`) off via `ElementValue(..., switchOn: false)` (`StandingToggles.cs:132`), which sets `then = null` — pricing turning one toggle off as restoring the spell's own blueprint element (`null`), when turning `Cold` off actually falls back to `Fire` and turning `Fire` off leaves `Cold` active (`Elements.Last() == Cold`, zero actual change).
- **Evidence:**
  - Stock `StormlordsResolveActivatableAbility.jbp`: `m_ActivateWithUnitCommand: Free`, `ActivationType: Immediately`, `Group: None`, `WeightInGroup: 1`, `DeactivateImmediately: false`, `DeactivateIfCombatEnded: false`; `StormlordsResolveBuff.jbp`: single component `ChangeSpellElementalDamage { m_Element: Electricity }`, so `CombatMath.ElementOf` (`CombatMath.ElementChange.cs:79-84`) returns `DamageEnergyType.Electricity`.
  - Stock `ElementalistFireAbility.jbp` / `Cold` / `Acid` / `Electricity`: `Group: None`, `DeactivateImmediately: true`.
  - Decompiled `Kingmaker.UnitLogic.Parts.UnitPartChangeSpellElementalDamage`: stores `List<DamageEnergyType> Elements` and returns `Elements.Last()`; decompiled `ActivatableAbility.SetIsOn(false)` is always legal when `DeactivateImmediately == false` (it clears `m_IsOn` immediately and stops the buff on `OnNewRound()`).
- **Smallest fix:**
  1. Either exclude `!bp.DeactivateImmediately` toggles from `InstantKind.Element` (leaving `Stormlord's Resolve` player-owned like `SnowcasterToggleAbility`), or allow `AddElementOff` to set `IsOn = false` on `!DeactivateImmediately` element toggles (noting the buff clears on `OnNewRound()`).
  2. Treat all AI-managed `InstantKind.Element` toggles as a virtual single-choice group: set `c.Replaces` when switching another `InstantKind.Element` toggle on, and in `ElementValue(..., switchOn: false)` compute `then` as the remaining active `ChangeSpellElementalDamage` element on `ctx.Unit` after excluding ` buff` (not unconditionally `null`).

---

### 3. [High] Active `BrilliantEnergy` on a weapon cancels `change.Misses` (`-1 + 1 = 0`) against Undead/Constructs and double-penalizes `bare` AC, trapping Paladins and Magi in 100% auto-misses

- **File:Line:** `Tactics/CombatMath.WeaponEffects.cs:446-450`, `Tactics/CombatMath.WeaponEffects.cs:587-590`, `Tactics/CombatMath.cs:484`
- **Introducing commit:** `923ebc2`
- **Mode:** `both`
- **Confidence:** `confirmed`
- **Failure scenario:**
  1. A Paladin (`Weapon Bond`) or Magus (`Arcane Weapon`) activates `Brilliant Energy` in a fight against armored living enemies (e.g. Demon cultists/knights), or enters a mixed fight with `Brilliant Energy` still active (`left` minutes/rounds remaining on the weapon).
  2. Next, only Undead or Constructs remain (or the next fight within the bond's minute-per-level duration is against Undead/Constructs). In the game's combat rules, `BrilliantEnergy` carries `MissAgainstFactOwner` for `UndeadType` and `ConstructType` — every attack with the weapon automatically misses.
  3. On the Paladin's/Magus's turn, `PlanBond` (`TacticalEngine.WeaponBond.cs:180-202`) calls `WeaponBondWorth` to compare `now = worthOf(present)` (keeping `BrilliantEnergy`) against `with = worthOf(set)` (re-casting Weapon Bond to replace `BrilliantEnergy` with `Holy` / `Flaming` / `+5`).
  4. `ReadRoutineCore` (`CombatMath.cs:484`) reads baseline AC via `Rulebook.Trigger(new RuleCalculateAC(unit, target, weapon.Blueprint.AttackType))` — with `evt.Reason.Item == null` — and never checks `MissAgainstFactOwner`. Decompiled `Kingmaker.Designers.Mechanics.WeaponEnchants.BrilliantEnergy.OnEventAboutToTrigger(RuleCalculateAC)` returns without removing armor/shield AC whenever `evt.Reason.Item != base.Owner && !m_UseCurrentWeaponAsReasonItem`. Therefore, `line.ArmorClass` and `line.AttackBonus` in the baseline `AttackRoutine` **do not contain** `BrilliantEnergy`'s AC drop or its Undead/Construct auto-miss, even while `BrilliantEnergy` is currently active on `weapon`!
  5. However, `ReadWeaponChange` (`CombatMath.WeaponEffects.cs:446-450`) omits `if (!present)` on `if (e.Brilliant)`:
     - When `present == true`, it returns `ArmorDrop = +ArmourAgainstBrilliant(target)` and `Misses = +1`.
     - When `present == false`, it also returns `ArmorDrop = +ArmourAgainstBrilliant(target)` and `Misses = +1`.
  6. In `RepriceWeaponEffects` (`lines 587-590`):
     - When `active && wanted` (evaluating `now = worthOf(present)` with `BrilliantEnergy` kept on): line `588` adds `-1 * present` (`ArmorDrop = -armour`, `Misses = -1`) and line `590` adds `+1 * notPresent` (`ArmorDrop = +armour`, `Misses = +1`). **`change.Misses` cancels to `0` (`WeaponEffectRules.Line` checks `if (change.Misses > 0) return 0f;`), and `change.ArmorDrop` cancels to `0`!** Thus `now` prices the currently-active `BrilliantEnergy` weapon against an Undead/Construct as hitting for full normal damage instead of `0`!
     - When `active && !wanted` (evaluating `bare` or replacing `BrilliantEnergy` with non-brilliant properties): line `588` adds `-1 * present` (`ArmorDrop = -ArmourAgainstBrilliant(target)`, `Misses = -1`), which **adds** the target's armor/shield AC a second time onto `line.ArmorClass` (`known.ArmorClass - (-armour) = line.ArmorClass + armour`)!
  7. Because `now` is falsely high (`Misses == 0`, normal AC) while `with` (without `BrilliantEnergy`) suffers a phantom `+ArmourAgainstBrilliant(target)` AC penalty, `with <= now * 1.1f + 0.5f` holds and `PlanBond` reports `"nothing to gain (already on)"` — leaving `BrilliantEnergy` on the weapon while every swing auto-misses in game.
- **Evidence:**
  - Decompiled `BrilliantEnergy.OnEventAboutToTrigger(RuleCalculateAC)`: checks `if (evt.Reason.Item == base.Owner || (m_UseCurrentWeaponAsReasonItem && ...))` (`BrilliantEnergy.jbp` has `m_UseCurrentWeaponAsReasonItem: false`).
  - Decompiled `MissAgainstFactOwner.OnEventAboutToTrigger(RuleAttackRoll)`: sets `evt.AutoMiss = true` during `RuleAttackRoll`, which `ReadRoutineCore` never triggers.
  - Contrast `CombatMath.WeaponEffects.cs:451` right below line `450`: `if (e.IgnoresConcealment && !present) change.IgnoresConcealment = 1;` properly guards on `!present` because concealment ignore is likewise absent from the baseline `line`, whereas lines `446-450` omitted `&& !present`.
- **Smallest fix:** Change line `446` of `Tactics/CombatMath.WeaponEffects.cs` from `if (e.Brilliant)` to `if (e.Brilliant && !present)`.

---

### 4. [High] `AddShieldBashChoice` can never turn `ShieldBashAbility` OFF (`DeactivateImmediately == false`), contradicting `§287` and `V104-CHOICES`, and skips `IsAvailable` / `CanSwitchOn` when turning ON; turning OFF also does not take effect until `OnNewRound()`

- **File:Line:** `Tactics/TacticalEngine.StandingToggles.cs:221-234`, `Tactics/TacticalEngine.StandingToggles.cs:239-265`
- **Introducing commit:** `923ebc2`
- **Mode:** `both`
- **Confidence:** `confirmed`
- **Failure scenario:**
  1. `ShieldBashAbility.jbp` has `IsOnByDefault: true`, `ActivationType: Immediately`, `Group: None`, `DeactivateImmediately: false`, and `Components: []` (no `DeactivateImmediatelyIfNoAttacksThisRound`).
  2. When a shield-bearing character (e.g. Seelah or Valerie-style Fighter/Paladin with a heavy/spiked shield and no Two-Weapon Fighting feat) prepares a full attack against a high-AC enemy, `ShieldBashAbility` starts ON by default (`on == true`), imposing the `-4` main-hand / `-8` off-hand TWF penalty on every swing.
  3. `AddShieldBashChoice` calls `OwnToggle(ctx, InstantKind.ShieldBash, out bool free)` (`line 242`). On line `230`, `OwnToggle` computes:
     `free = !CombatMemory.PlayerOwnsToggle(ctx.Unit, t) && !CombatMemory.ToggleSwitchedThisRound(ctx.Unit, t) && (on ? t.Blueprint.DeactivateImmediately : UserAbilityPolicy.SourceOf(ctx.Blocks, t) == BlockSource.None);`
  4. Because `ShieldBashAbility.DeactivateImmediately` is `false`, **`free` is unconditionally `false` whenever `on == true`**. Line `244` (`if (toggle == null || !free ...) return;`) exits immediately. The entire `"Stop Shield Bash"` path (`if (on) feature.Release()`, `SwitchCandidate(toggle, !on, ...)`) is unreachable dead code on the sole stock `InstantKind.ShieldBash` blueprint.
  5. Conversely, when `on == false`, `AddShieldBashChoice` omits `!toggle.IsAvailable` (which `ChooseFastBombs` checks at line `200`) and `!ToggleLockRules.CanSwitchOn(toggle.Blueprint.WeightInGroup)`.
  6. Furthermore, in decompiled `ActivatableAbility.OnDidTurnOff()`, because `ShieldBashAbility` has neither `DeactivateImmediately` nor `DeactivateImmediatelyIfNoAttacksThisRound`, setting `toggle.IsOn = false` clears `m_IsOn` immediately but **leaves `ShieldBashBuff` (`State.Features.ShieldBash`) active until `OnNewRound()`** — so turning `ShieldBashAbility` off does not remove the TWF penalty from the current turn's full attack, only from the next round onward.
- **Evidence:**
  - Stock `ShieldBashAbility.jbp` (`b13825673518697429534306076054c2`): `DeactivateImmediately: false`, `IsOnByDefault: true`, `Components: []`.
  - `docs/TACTICAL_AI.md` `§287` claims: *"Shield Bash: ... If the full attack is worth clearly more the other way, it switches Shield Bash first."*
  - `tools/ProfileAudit/V104ChoicesCheck.cs:112-113` missed this because it only inspects `AddShieldBashChoice`'s IL method references (`Retain`, `Release`) rather than calling `OwnToggle` against `ShieldBashAbility.jbp` (**Finding T4**).
- **Smallest fix:**
  1. When `!on`, require `toggle.IsAvailable && ToggleLockRules.CanSwitchOn(toggle.Blueprint.WeightInGroup)`.
  2. Allow `AddShieldBashChoice` to emit `SwitchCandidate(toggle, false, ...)` when `on && ToggleLockRules.CanSwitchOff(toggle.Blueprint.WeightInGroup)` even though `DeactivateImmediately == false` (validating that `ctx.ExpectedRounds > 1f`, since Owlcat's `ActivatableAbility` keeps `ShieldBashBuff` active until `OnNewRound()`, and guarding `!toggle.IsOn && toggle.IsStarted` so it does not re-issue `Stop` while deactivation is already pending).

---

### 5. [Medium-High] `PartyMarkGain` evaluates `CombatMath.AttackMarkGain` against `off.Enemy` (each ally's nearest enemy) instead of `target`, mispricing `Mark of Justice` / `Freebooter's Bane` / `Hunter's Bond` on bosses

- **File:Line:** `Tactics/TacticalEngine.Marks.cs:110-115`
- **Introducing commit:** `48ad960`
- **Mode:** `both`
- **Confidence:** `confirmed`
- **Failure scenario:**
  1. A Paladin (`Mark of Justice`, `BypassesReduction = true`, `+CHA` attack, `+PaladinLevel` damage, `+CHA` deflection AC) or Freebooter/Ranger (`Freebooter's Bane`, `Hunter's Bond`) evaluates which enemy in a boss encounter should receive the party-wide mark (`mark.ForParty == true`).
  2. `OffenceOf(ctx, ally)` (`TacticalEngine.Buffs.cs:1799-1801`) sets `off.Enemy` to the **nearest** conscious enemy to `ally` — typically a low-AC, `0`-DR frontline minion standing in front of the high-AC, `DR 15/good` or `DR 15/cold iron` Demon Boss.
  3. When `OwnAttackMarkWorth` evaluates marking `target = Boss`, `PartyMarkGain` (`TacticalEngine.Marks.cs:110-115`) runs:
     ```csharp
     var off = OffenceOf(ctx, ally);
     if (off?.Enemy == null || !(off.DamagePerRound > 0f)) continue;
     float share = off.Enemy == target ? 1f : 0.33f;
     if (off.Caster) share *= 0.5f;
     gain += share * CombatMath.AttackMarkGain(ally, off.Enemy, true, attack, damage, mark.BypassesReduction, onlyRange);
     ```
  4. Line `114` passes **`off.Enemy` instead of `target`**! As a result:
     - Every ally whose nearest enemy is the trash minion computes its `+CHA` hit-chance gain and `mark.BypassesReduction` DR-bypass gain against the **minion's** AC and `0` DR (where `+CHA` attack adds almost nothing if the ally already hits on a `2+`, and `BypassesReduction` adds `0` because the minion has no DR), ignoring the Boss's high AC and `DR 15` completely.
     - Conversely, the minion itself receives `share = 1.0f` (`3x` the weight) while every non-nearest enemy in the room receives the exact same `0.33f * AttackMarkGain(ally, off.Enemy)` offensive score regardless of its AC, DR, concealment, or immunity — causing `Mark of Justice` either to fail the limited-use threshold on the Boss or to be Preferentially spent on the nearest frontline minion if its guard/standing weight edges out `0.33x`.
- **Evidence:**
  - `Tactics/TacticalEngine.Marks.cs:98-100` XML summary explicitly states the intended rule: *"An ally that attacks the marked enemy gains in full; one busy with another enemy counts a third, for the chance that it turns to this one."* Turning to `target` means attacking `target`, not `off.Enemy`.
  - `CombatMath.AttackMarkGain(attacker, target, ...)` reads `target`'s AC, `UnitPartDamageReduction`, concealment, and physical factor.
- **Smallest fix:** Replace `off.Enemy` with `target` on `Tactics/TacticalEngine.Marks.cs:114`:
  `gain += share * CombatMath.AttackMarkGain(ally, target, true, attack, damage, mark.BypassesReduction, onlyRange);`

---

### 6. [Medium-High] `ElementValue` fails to re-price point-aimed and ground-aimed elemental AoEs (`c.Target == null`) and single-target elemental spells whose current damage is `0` (`dealt == 0f`)

- **File:Line:** `Tactics/TacticalEngine.StandingToggles.cs:137-154` (with `Tactics/TacticalEngine.cs:5397`)
- **Introducing commit:** `923ebc2`
- **Mode:** `both`
- **Confidence:** `confirmed`
- **Failure scenario:**
  - **Case A (Point-aimed / ground-aimed AoE spells — `Fireball`, `Controlled Fireball`, `Cone of Cold`, `Lightning Bolt`, `Dragon's Breath`, `Sirocco`, `Ice Storm`, `Volcanic Storm`):**
    1. In `TacticalEngine.cs:5397`, `candidate.Target = wrapper.Unit`, which is **`null`** for every point-targeted AoE (`CanTargetPoint && !CanTargetEnemies`, or ground-aimed burst via `GroundAimBurst` such as an un-Selective `Fireball` aimed between two demons to spare an ally).
    2. Suppose an Elemental Specialist Wizard has `ElementalistFireAbility` ON (`now = Fire`) and evaluates switching to `ElementalistColdAbility` (`then = Cold`) or turning `Fire` OFF (`then = null`), while `others` contains a `Controlled Fireball` or `Cone of Cold` hitting 4 Fire-immune Brimoraks/Babaus (`c.Target == null`), OR hitting 4 Cold-immune enemies while a non-elemental / single-target spell has lower `c.Value`:
       - If `c.Value > 0f` (e.g. `Sirocco` / `Ice Storm` / `Volcanic Storm` valued for knockdown/slow/bludgeoning even while its fire/cold portion is `0`, or a currently-effective `Fireball` scoring `160f` across 4 enemies when testing whether switching to `Acid` hurts it): Loop 1 (`StandingToggles.cs:139-149`) sets `before = Math.Max(before, c.Value)` (`160f`), then skips `if (c.Target != null && TurnsWithElement(c.Ability))` because `c.Target == null`, leaving `value = c.Value` (`after = 160f`) **unchanged** even if switching to `then` reduces the AoE's damage to `0`!
       - Conversely, when `Fire` is currently ON against 4 Fire-immune demons (`Fireball` scored `0` in `others`), Loop 2 (`lines 151-163`) evaluates `Fireball` on **only a single `enemy`** (`1x` target instead of the 4-enemy cluster), often failing `StandingToggleRules.WorthChanging(after, before)` against any single-target or buff candidate in `before`.
  - **Case B (`c.Target != null` spell with `dealt == 0f` and `c.Value > 0f`, e.g. `Snowball` stagger or ray with rider against an enemy immune to the active element):**
    1. In Loop 1 (`lines 141-148`), `c.Target != null && TurnsWithElement(c.Ability)` is `true`. `read.Add(c.Ability)` marks the spell as already read.
    2. `dealt` is `0f` (immune to current element) while `changed` is `> 0f` (vulnerable/unresisted in `then`), and `c.Value > 0f` from the spell's non-damage stagger/debuff effect.
    3. Line `147` (`if (dealt > 0f) value *= Mathf.Clamp(changed / dealt, 0f, 4f);`) does **nothing** when `dealt == 0f`, leaving `value == c.Value` (`after == before`), and Loop 2 skips the spell because `read.Contains(a)` is `true`! `ElementValue` returns `0f` and refuses to switch off the immune element.
- **Evidence:**
  - `Tactics/TacticalEngine.cs:5397`: `Target = wrapper.Unit` (`TargetWrapper.Unit` is `null` whenever a `TargetWrapper` wraps a `Vector3` point).
  - `Tactics/TacticalEngine.cs:208` stores the actual multi-target AoE hit list on `Candidate.GeometryRecipients` (or `c.Burst`), which `ElementValue` ignores.
- **Smallest fix:**
  1. In `ElementValue` Loop 1, re-price across `c.GeometryRecipients` when `c.Target == null && c.GeometryRecipients != null && c.GeometryRecipients.Count > 0` (summing `dealt` and `changed` across enemy recipients).
  2. When `dealt <= 0f && changed > 0f`, add `DamageValue(recipient, changed * chance, 0.8f, false) * RoleWeight(ctx, RoleCategory.Damage)` to `value` rather than leaving `value = c.Value`.

---

### 7. [Medium-High] Replacing an active `CombatStyle` toggle (`DeactivateImmediately == false`) via `c.Replaces` fails to start the new style in Real-Time and in Turn-Based whenever `ExecutedAttackNumber > 0`

- **File:Line:** `Tactics/TacticalEngine.InstantToggles.cs:250-268`, `Tactics/TacticalEngine.Toggles.cs:1077-1084`
- **Introducing commit:** `923ebc2`
- **Mode:** `real time` (always) and `turn-based` (after any attack or AoO in the round)
- **Confidence:** `confirmed`
- **Failure scenario:**
  1. All six `ActivatableAbilityGroup.CombatStyle` toggles (`CraneStyleToggleAbility`, `DragonStyleToggleAbility`, `PummelingStyleToggleAbility`, `BoarStyleToggleAbility`, `ShaitanStyleToggleAbility`, `DivaStyleActivatableAbility`) have `Group: CombatStyle` (group size `1`), `ActivationType: Immediately`, `DeactivateImmediately: false`, and component `DeactivateImmediatelyIfNoAttacksThisRound`.
  2. When one style is active (e.g. `CraneStyleToggleAbility`, `IsOn == true, IsStarted == true`) and `InstantValue` decides another style (e.g. `DragonStyleToggleAbility` or `PummelingStyleToggleAbility`) beats it by `InstantToggleRules.WorthSwitching(value, worst)`, `InstantValue` emits a free-action toggle candidate with `c.Replaces = CraneStyleToggleAbility`.
  3. `ExecuteToggle` (`TacticalEngine.Toggles.cs:1077-1078`) executes:
     ```csharp
     if (c.Replaces != null && (c.Replaces.IsOn || c.Replaces.IsStarted)) c.Replaces.IsOn = false;
     toggle.IsOn = true;
     ```
  4. In decompiled `Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbility.OnDidTurnOff()`:
     ```csharp
     if (Blueprint.DeactivateImmediately) Stop(forceRemovedBuff: true);
     else if (CombatController.IsInTurnBasedCombat())
         EventBus.RaiseEvent((IActivatableAbilityTryStopHandler h) => h.HandleTryStop(this));
     ```
     And `DeactivateImmediatelyIfNoAttacksThisRound.HandleTryStop` only calls `ability.Stop(forceRemovedBuff: true)` when `Owner.CombatState.ExecutedAttackNumber <= 0`.
  5. Therefore, in **Real-Time** (always) and in **Turn-Based** whenever the unit has already made an attack or Attack of Opportunity this round (`ExecutedAttackNumber > 0`), setting `c.Replaces.IsOn = false` leaves `c.Replaces.IsStarted == true`!
  6. Immediately setting `toggle.IsOn = true` invokes `ActivatableAbility.OnDidTurnOn()` -> `UnitPartActivatableAbility.OnActivatedWithGroup`:
     - `OnActivatedWithGroup` only turns off other toggles in the group where **`item.IsOn`** is `true` (`c.Replaces.IsOn` is already `false`, so it is not stopped).
     - `ActivatableAbility.TryStart()` then sums `WeightInGroup` across all group facts where **`rawFact.IsStarted || rawFact.IsOn`**: `c.Replaces.IsStarted` (`1`) + `toggle.IsOn` (`1`) = `2 > GetGroupSize(CombatStyle)` (`1`), so **`TryStart()` aborts without starting `toggle`'s buff**!
  7. Because `toggle.IsOn` remains `true`, line `1082` (`if (!toggle.IsOn)`) does not detect the failure, records the switch as succeeded, and immediately attacks in the same turn under the **old** style buff while believing the **new** style buff is active.
- **Evidence:**
  - Decompiled `Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbility.OnDidTurnOff` and `TryStart` in `Assembly-CSharp.dll`.
  - Decompiled `Kingmaker.UnitLogic.ActivatableAbilities.DeactivateImmediatelyIfNoAttacksThisRound.HandleTryStop`: gated by `CombatController.IsInTurnBasedCombat()` in caller and `ExecutedAttackNumber <= 0` in handler.
  - Verified across all 6 stock `*Style*Ability.jbp` files in `ActivatableAbilityGroup.CombatStyle`.
- **Smallest fix:** In `InstantValue` (`TacticalEngine.InstantToggles.cs:252-266`), if an active group sibling `t` (`t.IsStarted`) has `!t.Blueprint.DeactivateImmediately`, only allow `replaces = t` when `TurnBasedHelper.IsTurnBased` (`CombatController.IsInTurnBasedCombat()`), `t.Blueprint.GetComponent<Kingmaker.UnitLogic.ActivatableAbilities.DeactivateImmediatelyIfNoAttacksThisRound>() != null`, and `(ctx.Unit.CombatState?.ExecutedAttackNumber ?? 0) <= 0`.

---

### 8. [Medium] Turning a character OFF via the action-bar AI button in Turn-Based leaves native Real-Time `m_AiEnabled == true`, handing the character to Owlcat's vanilla AI upon switching to Real-Time

- **File:Line:** `GameInterface/AiButtonPatch.cs:56-64`, `Settings/AiSwitch.cs:18`, `Settings/AiSwitch.cs:27-42`
- **Introducing commit:** `21e454f` (with `89915b7`)
- **Mode:** `both` (Turn-Based → Real-Time transition)
- **Confidence:** `confirmed`
- **Failure scenario:**
  1. Decompiled `UnitEntityData.IsAIEnabled` maintains **two separate backing booleans** switched by `SettingsRoot.Game.TurnBased.EnableTurnBasedMode`:
     - `m_AiEnabled` (Real-Time; defaults to **`true`** on party companions).
     - `m_AiEnabledInTurnBased` (Turn-Based; defaults to **`false`**).
  2. While playing in **Turn-Based** mode, the player selects a companion (e.g. Lann or Ember) and clicks the game's action-bar AI button to turn AI Control **OFF** so they can control that companion manually.
  3. `AiButton.Set(units, on: false)` (`GameInterface/AiButtonPatch.cs:56-63`) executes:
     - `unit.IsAIEnabled = false;` — because the game is currently in Turn-Based mode, Owlcat's setter writes **`m_AiEnabledInTurnBased = false`** and leaves **`m_AiEnabled == true`** untouched!
     - `AiSwitch.Set(..., on: false)` — writes `CharacterSettings[unit.UniqueId].EnableCustomAI = false`, which disables AI Control in **both** Turn-Based and Real-Time.
  4. Later (either mid-fight via the `T` hotkey / HUD mode switch, or in the next trash fight played in Real-Time), the player switches to **Real-Time**:
     - `CharacterSettings[unit].EnableCustomAI` is `false`, so AI Control's `CustomBrainPatch` steps aside (`return true`) to let the player control the unit.
     - However, `unit.IsAIEnabled` now reads `m_AiEnabled`, which is still **`true`**!
     - Owlcat's vanilla `UnitBrain.Tick` (`BlueprintAiAction` — auto-attack / auto-cast cantrips / run forward) immediately takes control of the companion, and `AiButton.IsLit` (`AiSwitch.Lit(false, true, turnBased: false)` -> `true`) lights the action-bar AI icon back up as ON!
- **Evidence:**
  - Decompiled `Kingmaker.EntitySystem.Entities.UnitEntityData.IsAIEnabled` getter/setter in `Assembly-CSharp.dll` (`SettingsRoot.Game.TurnBased.EnableTurnBasedMode ? m_AiEnabledInTurnBased : m_AiEnabled`).
  - Contradicts `GameInterface/AiButtonPatch.cs:11-12` and `docs/TACTICAL_AI.md` `§281`: *"The button now sets the character's 'AI Control' row (Settings/AiSwitch.cs) and the game's value with it, so 'off' hands the character to the player and not to the game's own AI."*
- **Smallest fix:** In `AiButton.Set` (`GameInterface/AiButtonPatch.cs:56`), write both native fields (`m_AiEnabled` and `m_AiEnabledInTurnBased`, via `AccessTools.FieldRefAccess<UnitEntityData, bool>`) whenever `AiButton.Active` owns both modes (or when `on == false` and `settings.EnableInRealTime` is `true`, clear `m_AiEnabled = false` as well so turning AI Control off in Turn-Based does not fall through to Owlcat's vanilla Real-Time brain).

---

### 9. [Medium] `WithSpellBonuses` and `PacketFactor` roll live `Dice.D(...)` on the game's stateful RNG during damage estimation, and `WithSpellBonuses` ignores active `ChangeSpellElementalDamage`

- **File:Line:** `Tactics/CombatMath.SpellBonus.cs:50-55` (`716627a`), `Tactics/CombatMath.PacketDefences.cs:78-80` (`e0046f9`)
- **Introducing commit:** `716627a` and `e0046f9` (interacting with `923ebc2`)
- **Mode:** `both`
- **Confidence:** `confirmed`
- **Failure scenario:**
  1. **Stateful RNG mutation & roll jitter during previews:**
     - Decompiled `Kingmaker.RuleSystem.Rules.Damage.RuleCalculateDamage.CalculateDamageValue` invokes `Roll(modifiedValue, UnitsCount, damage.CalculationType)`, which calls `Kingmaker.RuleSystem.Dice.D(damageFormula)` whenever `damage.CalculationType` is default (`Normal`, i.e. neither `Minimized` nor `Maximized`) and `modifiedValue != DiceFormula.Zero`.
     - `PacketFactor` (`CombatMath.PacketDefences.cs:78-80`) creates `PreparedPacket(..., new DiceFormula(1, DiceType.D6))` without setting `CalculationType` to `Minimized`/`Maximized`, advancing global `UnityEngine.Random` / `PFStatefulRandom` state on every distinct `(caster, target, weapon, damageType)` previewed.
     - `WithSpellBonuses` (`CombatMath.SpellBonus.cs:50-54`) creates `dmg.DamageType.CreateDamage(dice, 0)` with the spell's full dice formula (e.g. `15d6`) and default `CalculationType`, advancing global RNG `15` times per `(spell, target)` estimate. While lines `62-63` compute `extraDice` deterministically from `damage.Dice.ModifiedValue`, any handler that adds a rolled value to `damage.AddModifier(...)` or triggers random sub-calculations inside `OnEventAboutToTrigger(RuleCalculateDamage)` sees non-deterministic rolls during scoring.
  2. **`WithSpellBonuses` uses unconverted `dmg` instead of `AsDealt(ability, dmg)`:**
     - In `CombatMath.cs` (`EstimateAbilityDamageRaw`), `WithSpellBonuses` is called with the blueprint's raw `ContextActionDealDamage dmg` (`Fire`, `Cold`, etc.) before `AfterTargetReduction` calls `AsDealt(ability, dmg)` (`CombatMath.ElementChange.cs:66`).
     - Inside `WithSpellBonuses` (`CombatMath.SpellBonus.cs:52`), `var damage = dmg.DamageType.CreateDamage(dice, 0);` carries the **unconverted** element, and `DamagePreview.Calculate` runs without `UnitPartChangeSpellElementalDamage` (which hooks `RulePrepareDamage`, not `RuleCalculateDamage`), and with `context.SpellDescriptor` still holding the unconverted elemental descriptor.
     - Consequently, an Elemental Specialist Wizard or Sorcerer with `DraconicBloodlineArcana` (e.g. Red/Gold Dragon `+1/die` on `SpellDescriptor.Fire` or `EnergyDamageBonus(Fire)`) converting `Cone of Cold` (`Cold`) into `Fire` gets **`0` Draconic / elemental spell bonus** in `WithSpellBonuses`, while converting `Fireball` (`Fire`) into `Cold` falsely **keeps** the `+1/die` Fire bonus that the game will not apply once `ChangeSpellElementalDamage` swaps the packet and descriptor to `Cold` in `RulePrepareDamage`!
- **Evidence:**
  - Decompiled `RuleCalculateDamage.Roll` and `UnitPartChangeSpellElementalDamage.OnEventAboutToTrigger(RulePrepareDamage)` (note: `UnitPartChangeSpellElementalDamage` also strips the old elemental `SpellDescriptor` and adds the new element's `SpellDescriptor` on `evt.ParentRule.Reason.Context` during `RulePrepareDamage`).
  - Contrast `CombatMath.WeaponEffects.cs:506-513` (`PacketDamage`), which explicitly sets `DamageCalculationType.Minimized` / `Maximized` to avoid rolling `Dice.D`.
- **Smallest fix:**
  1. Set `damage.CalculationType.Set(DamageCalculationType.Maximized, null)` in `PacketFactor` (`PacketDefences.cs:78`, since `Decline` / `Immune` / `Vulnerability` are invariant to the `1d6` roll) and in `WithSpellBonuses` (`SpellBonus.cs:53`, since `WithSpellBonuses` reads `damage.Dice.ModifiedValue`, `damage.TotalBonus`, `damage.BonusPercent`, and `ParentRule.ModifierBonus`, none of which depend on the rolled value).
  2. In `WithSpellBonuses`, build `damage` from `AsDealt(ability, dmg).DamageType` and, when `SpellElementOf(caster)` differs from `dmg.DamageType.Energy` on an energy spell, evaluate `RuleCalculateDamage` with a cloned/scoped `SpellDescriptor` matching `UnitPartChangeSpellElementalDamage`'s descriptor swap.

---

### 10. [Medium] Three weapon-toggle pricing defects in `923ebc2`: (a) `SwordSaintPerfectStrike*` over-charged per swing instead of per hit/crit, (b) `ThugBrutalBeatingAbility` delayed deactivation priced as immediate, (c) off-hand/natural `WeaponEffectActive` vs `WeaponEffectReaches` asymmetry & `Speed` + `Haste` subtraction

- **File:Line:**
  - **(a)** `Tactics/TacticalEngine.WeaponToggles.cs:95-99`, `Tactics/TacticalEngine.WeaponToggles.cs:211`
  - **(b)** `Tactics/TacticalEngine.WeaponToggles.cs:87-88`, `Tactics/TacticalEngine.WeaponToggles.cs:225-228`
  - **(c)** `Tactics/CombatMath.WeaponEffects.cs:587-591`, `Tactics/CombatMath.WeaponEffects.cs:694-695`, `Tactics/CombatMath.WeaponEffects.cs:734`
- **Introducing commit:** `923ebc2`
- **Mode:** `both`
- **Confidence:** `confirmed`
- **Failure scenario:**
  - **(a) `SwordSaintPerfectStrikeAbility` (`AttackHit`) and `SwordSaintPerfectStrikeCritAbility` (`AttackCrit`) actively switched OFF:**
    1. Both toggles have `IsOnByDefault: true`. Decompiled `ActivatableAbilityResourceLogic` spends `1` Arcane Pool point on **`SpendType.AttackHit`** (`Perfect Strike`: maximize weapon damage) and **`SpendType.AttackCrit`** (`Perfect Strike Critical`: `+1` crit multiplier, spending **only on a confirmed critical hit** — typically `0.05–0.30` points per full attack!).
    2. `WeaponOptionsOf` (`WeaponToggles.cs:98`) sets `option.Cost = 1` regardless of `logic.SpendType`, and `PaidWorth` (`line 211`) passes `needed = o.Cost * Math.Max(1, est.Attacks)` to `ArrowRules.Share`.
    3. For a hasted mid/high-level Sword Saint making `4–6` attacks per full attack with `4–5` Arcane Pool points left (`o.Left < needed`), `ArrowRules.Share` returns **`0f`** (`if (left < needed) return 0f;` or steep reserve discount in normal fights), setting `spendsForNothing` / `wasted = true` and **actively switching the Sword Saint's default-on `Perfect Strike (Critical)` OFF** even though a full attack only expects `~0.25` pool points spent!
  - **(b) `ThugBrutalBeatingAbility` delayed deactivation credited immediately:**
    1. `ThugBrutalBeatingAbility.jbp` has `DeactivateImmediately: false` and no `DeactivateImmediatelyIfNoAttacksThisRound`.
    2. When `ThugBrutalBeatingAbility` is currently ON (`ThugBrutalBeatingBuff` active, sacrificing `1d6` sneak attack to sicken on sneak hit), `WeaponStateWorth` (`lines 225-228`) prices the `set = {}` (toggle OFF) candidate as immediately regaining `+1d6` sneak attack (`+3.5 * SneakHits(quote)`) on **this turn's** attack. In game, turning `ThugBrutalBeatingAbility` off leaves `ThugBrutalBeatingBuff` active until `OnNewRound()`, so this turn's attack still loses `1d6` sneak attack (unlike `TacticalEngine.Toggles.cs` `StaysUntilRoundEnd`, `WeaponOptionsOf` has no `DeactivateImmediately` check).
  - **(c) Off-hand / natural-attack subtraction asymmetry and `Speed` + `Haste` extra-attack loss in `RepriceWeaponEffects`:**
    1. For any buff-sourced weapon toggle whose `ReadEnchantingActions` adds a worn enchantment (`e.Blueprints.Count > 1`, e.g. `HelmetFullplateDwarvenAbility` or `MidnightArrowQuiver*Buff`), on attack lines `i > 0` where `line.Weapon != routine.FirstWeapon` (off-hand weapon, shield bash, bite/gore), `WeaponEffectActive(e, unit, line.Weapon)` (`line 364`: `unit.Buffs.HasFact(buff)`) returns **`true`** (so line `588` subtracts `present: true`), while `WeaponEffectReaches` (`line 695`: `ReferenceEquals(weapon, first) || e.Blueprints.Count == 1 && e.Source is BlueprintBuff`) returns **`false`** (so line `589` skips adding `present: false` back even when `wanted == true`)!
    2. In `ExtraAttacksOf` (`line 734`): `if (e.Haste && !active && HasteAttacks(unit) > 0) continue;` only guards `!active`. When a `Speed` weapon enchantment is currently `active == true` on a wielder who **also** has the `Haste` spell (`HasteAttacks(unit) == 1`), pricing `!wanted` (`bare` in `PlanBond`!) executes `more += -1f * e.ExtraAttacks`, falsely subtracting `1` full-BAB attack from `bare` even though the `Haste` buff still provides the haste attack without `Speed` — overpricing `Speed` by an entire phantom extra attack on hasted martials!
- **Evidence:**
  - Stock `SwordSaintPerfectStrikeAbility.jbp` (`SpendType: AttackHit, IsOnByDefault: true`), `SwordSaintPerfectStrikeCritAbility.jbp` (`SpendType: AttackCrit, IsOnByDefault: true`), `ThugBrutalBeatingAbility.jbp` (`DeactivateImmediately: false`).
  - `Tactics/ArrowRules.cs`: `if (left < needed) return 0f;` when `needed = o.Cost * est.Attacks`.
  - Decompiled `Speed.OnEventAboutToTrigger(RuleCalculateAttacksCount)` and `BuffExtraAttack.OnEventAboutToTrigger(RuleCalculateAttacksCount)` both call `evt.AddExtraAttacks(1, haste: true)`, where `RuleCalculateAttacksCount` takes `Math.Max` over haste attacks (`1` total when both `Speed` and `Haste` are active).
- **Smallest fix:**
  - **(a)** Store `SpendType` on `WeaponOption` and compute `needed` in `PaidWorth` from expected hits (`Math.Max(1, (int)Math.Round(est.LineHits.Sum()))`) for `AttackHit` and `1` (scaling reserve cost by expected crits `Math.Max(0.05f, est.LineCrits.Sum())`) for `AttackCrit`.
  - **(b)** Treat `!toggle.Blueprint.DeactivateImmediately && toggle.IsStarted` weapon toggles as `StaysUntilRoundEnd` for this turn's `WeaponStateWorth` (or `option.Fixed = true` when no multi-round comparison applies).
  - **(c)** Gate `CombatMath.WeaponEffects.cs:588` on `if (active && WeaponEffectReaches(e, line.Weapon, routine.FirstWeapon))`, and in `ExtraAttacksOf` (`line 734`) check whether another non-`e` haste source on `unit` (`BuffExtraAttack { Haste == true }` or `Haste` weapon enchant outside `e.Blueprints`) remains active before subtracting `e.ExtraAttacks` when `e.Haste && active && !wanted`.

---

### 11. [Medium] Three pit & shield-bond edge defects: (a) `s_PitWaitRound` never resets for a second pit in the same fight, (b) `AreaEntry.Admits(unit, ability, area)` omits `PitTakes` for pending Real-Time casts, (c) `ContextActionShieldArmorEnchantPool` wasted when unarmored

- **File:Line:**
  - **(a)** `Tactics/TacticalEngine.Pits.cs:18`, `Tactics/TacticalEngine.Pits.cs:99-103` (`93437e0` / `38241e4`, mode: `both`)
  - **(b)** `Tactics/AreaEntry.cs:33-52` & `Analysis/AoeDangerAnalyzer.cs:374` (`38241e4`, mode: `real time`)
  - **(c)** `Tactics/TacticalEngine.WeaponBond.cs:84` (`923ebc2`, mode: `both`)
- **Introducing commit:** `93437e0`, `38241e4`, and `923ebc2`
- **Mode:** (a) `both`, (b) `real time`, (c) `both`
- **Confidence:** `confirmed`
- **Failure scenario:**
  - **(a) Premature dismissal of a second pit in the same fight:** `ReleasePit` (`TacticalEngine.Pits.cs:99`) records `s_PitWaitRound = ctx.Round` **only** when `s_PitWaitFight != CombatMemory.Fight`. If an early pit briefly held the last enemies in Round 2 (before expiring, being dismissed, or reinforcements spawning) and a second damaging pit (`Spiked Pit` / `Acid Pit` / `Hungry Pit`) traps the last tough enemy in Round 7 while the party is badly hurt (`fit == false`), `waited = 7 - 2 = 5 >= PitRules.HealRounds` (`3`), so `PitRules.ShouldRelease` returns `true` on the very round the new pit was cast — cutting short both the healing pause and the damaging pit's ticks.
  - **(b) Pending friendly pit treated as dangerous to `Huge`/winged allies in Real-Time:** Live `AreaEntry.Admits(unit, area)` (`AreaEntry.cs:61-62`) checks `var pit = PitOf(area.Blueprint); if (pit != null && !PitTakes(pit, unit)) return false;`. However, `AreaEntry.Admits(unit, ability, area)` (`lines 33-46`), which `AoeDangerAnalyzer.PendingSpares` (`AoeDangerAnalyzer.cs:374`) calls while an ally's pit spell is mid-cast in Real-Time, omits `PitTakes`! For up to `8s` during a Real-Time pit cast, a `Huge` frontline ally (e.g. `Legendary Proportions` martial or `Huge` animal companion above `CreatePitArea`'s `MaxUnitSize = Large`) or an ally carrying one of `pit.EvadingImmunityFacts` treats the pending friendly pit as an active hazard and aborts/reroutes melee approaches even though it cannot fall into the pit once spawned.
  - **(c) `SacredArmorShieldEnchantSwitchAbility` wasted on unarmored shield-bearers:** Decompiled `Kingmaker.UnitLogic.Mechanics.Actions.ContextActionShieldArmorEnchantPool.RunAction()` begins with:
    `if (!RestrictionsHelper.CheckHasArmor(maybeCaster)) return;`
    (checking body armor via `unit.Body.Armor.HasArmor` before enchanting `unit.Body.SecondaryHand.MaybeShield.ArmorComponent`!). `BondPool.ItemOf` (`TacticalEngine.WeaponBond.cs:84`) checks only `body.SecondaryHand.MaybeShield?.ArmorComponent`. If an unarmored character carrying a shield (e.g. Monk-dip / `Archmage Armor` Warpriest) has `SacredArmorShieldEnchantSwitchAbility`, `PlanBond` scores the shield enchantments as positive and casts the ability, spending the swift action and daily Sacred Armor charge while `RunAction()` silently no-ops.
- **Evidence:**
  - `Tactics/TacticalEngine.Pits.cs:18, 99-103` and `Tactics/PitRules.cs`.
  - Compare `Tactics/AreaEntry.cs:33-46` vs `55-66`.
  - Decompiled `ContextActionShieldArmorEnchantPool.RunAction` in `Assembly-CSharp.dll`: `RestrictionsHelper.CheckHasArmor(maybeCaster)` returns `unit.Body.Armor.HasArmor`.
- **Smallest fix:**
  - **(a)** Also track `s_PitWaitLastRound` (resetting `s_PitWaitRound = ctx.Round` whenever `ctx.Round > s_PitWaitLastRound + 1` or when `pits[0]` is a different `AreaEffectEntityData` instance).
  - **(b)** Add `var pit = PitOf(area); if (pit != null && !PitTakes(pit, unit)) return false;` after line `42` of `Tactics/AreaEntry.cs`.
  - **(c)** In `BondPool.ItemOf` (`TacticalEngine.WeaponBond.cs:84`), change `default:` (`Place.Shield`) to `return body.Armor.HasArmor ? body.SecondaryHand.MaybeShield?.ArmorComponent : null;`.

---

### 12. [Low-Medium] (a) `RodCastLevels` drops higher-level metamagic-prepared copies of a spell on prepared casters, and (b) `GatherSpots` treats a mounted caster's own mount as a blocking `other` unit while using rider `Corpulence`

- **File:Line:**
  - **(a)** `Tactics/TacticalEngine.Rods.cs:187-196` (`7baf07c`, mode: `both`)
  - **(b)** `Tactics/TacticalEngine.GatherCast.cs:71-79` (`459da97`, mode: `both`)
- **Introducing commit:** `7baf07c` and `459da97`
- **Mode:** `both`
- **Confidence:** `confirmed`
- **Failure scenario:**
  - **(a) Prepared metamagic slots omitted from `RodCastLevels`:**
    1. Decompiled `Spellbook.GetAvailableForCastSpellCount(AbilityData spell)` indexes `m_MemorizedSpells[GetSpellLevel(spell)]` and counts memorized slots matching `spell` **only at `spell`'s metamagic-adjusted `SpellLevel` `l`**.
    2. In `RodCastLevels` (`TacticalEngine.Rods.cs:195-196`), deduplication for non-spontaneous spellbooks uses `HashSet<(Spellbook, BlueprintAbility)>` without `l`:
       `else if ((counted ??= new HashSet<(Spellbook, BlueprintAbility)>()).Add((book, a.Blueprint))) casts[l] += n;`
    3. When a prepared caster (Wizard, Cleric, Druid, Witch, Shaman — e.g. Nenio) memorizes 1 base `Fireball` at level 3 and 3 Selective/Bolstered/Empowered `Fireball`s at levels 4–6 (which remain eligible for a Maximize/Quicken/Reach rod), visiting the level-3 `AbilityData` records `(book, Fireball)` and **skips all higher-level memorized copies** (`casts[4..6] += 0`). Undercounting `bigger` and `top` lowers `MetamagicRodRules.ChargeKeep` / `HardFightKeep`, causing the AI to spend scarce rod charges on low-level spells instead of saving them for the caster's higher-level prepared slots.
  - **(b) Mounted caster rejected from short `GatherCast` steps by its own mount:**
    1. In `GatherSpots` (`TacticalEngine.GatherCast.cs:71`), `var others = ctx.Allies.Concat(ctx.Enemies).Where(u => u != unit).ToList();` excludes `unit` (the rider) but **leaves `ctx.Mount` inside `others`** at `unit.Position`!
    2. On line `76`, `others.Any(u => Vector3.Distance(u.Position, spot) < (u.Corpulence + unit.Corpulence) * 0.9f)` checks distance against `ctx.Mount` (`Corpulence` `0.8–1.2m` + rider `0.5m` -> `~1.5m` dead zone around the caster's own starting position!), rejecting every short `0.5–1.5m` gather step that a mounted Cleric/Paladin/Oracle/Bard (e.g. mounted Seelah or Sosiel with animal companion) needs to catch a nearby ally in `Channel Positive Energy`, `Haste`, or `Bless`.
    3. Conversely, for spots beyond `1.5m`, lines `76–78` test body overlap with `unit.Corpulence` (`0.5m`) instead of `(ctx.Mount ?? unit).Corpulence` (`1.2m`) and call `AoeDangerAnalyzer.EnteringDanger(unit, ...)` without checking `ctx.Mount` (contrast `TacticalEngine.Spots.cs:103`).
- **Evidence:**
  - Decompiled `Kingmaker.UnitLogic.Spellbook.GetAvailableForCastSpellCount(AbilityData)` in `Assembly-CSharp.dll` (note: Arcanist `BlueprintSpellbook.IsArcanist` has `Spontaneous == false` in stock blueprints and `GetAvailableForCastSpellCount` returns `GetSpontaneousConversionSpells(spellLevel)` per level `l`, so keying on `(book, l)` for `IsArcanist` and `(book, a.Blueprint, l)` — or `(book, a)` — for memorized casters is exact).
  - Contrast `Tactics/TacticalEngine.GatherCast.cs:71-78` with `Tactics/TacticalEngine.Spots.cs:96-112` (which uses `mover = ctx.Mount ?? unit` and excludes both `unit` and `ctx.Mount`).
- **Smallest fix:**
  - **(a)** Key prepared-slot deduplication on `(book, a)` (or `(book, a.Blueprint, l)` when `!book.Blueprint.IsArcanist`, and route `book.Blueprint.Spontaneous || book.Blueprint.IsArcanist` through the `spontaneous` `(book, l)` branch so an Arcanist with 3 prepared spells at level `l` does not sum `3 * dailySlots[l]`).
  - **(b)** In `GatherSpots` (`GatherCast.cs:71-78`), exclude `u == ctx.Mount` from `others`, use `var mover = ctx.Mount ?? unit;` for `Corpulence`, and check `EnteringDanger` for `mover` (and `unit` when mounted).

---

### 13. [Low] (a) Four post-`v1.0.0` static caches retain `UnitEntityData` / `MechanicsContext` across combat end (`HYG-01` regression, plus stale same-frame `s_Hasted`), and (b) two `Psionics.dll` CMB trances fall back to `toggle GUESSED`

- **File:Line:**
  - **(a)** `Tactics/CombatMath.SpellBonus.cs:82-84` (`716627a`), `Tactics/CombatMath.PacketDefences.cs:27` (`e0046f9`), `Tactics/CombatMath.WeaponEffects.cs:549` (`923ebc2`), `Tactics/CombatMath.cs:375-405`
  - **(b)** `Analysis/BuffParts.Extras.cs:462-484` (`48ad960`)
- **Introducing commit:** `e0046f9`, `48ad960`, `716627a`, and `923ebc2`
- **Mode:** `both`
- **Confidence:** `confirmed`
- **Failure scenario:**
  - **(a) Uncleared static entity caches:**
    1. `CombatMath.ClearCombatCaches()` (`CombatMath.cs:395-405`, called at combat end from `CombatMemory.cs:645`) drops static entity/context dictionaries so unloaded scene graphs are not pinned in memory.
    2. Four static dictionaries added since `v1.0.0` were omitted from `ClearCombatCaches()` (and from `ClearAttackCache()`):
       - `SpellDamageCasters` (`Dictionary<UnitEntityData, (bool, MechanicsContext)>`, `CombatMath.SpellBonus.cs:82-83`) and `SpellDamageTargets` (`Dictionary<UnitEntityData, bool>`, line `84`) — cleared only when `AnswersSpellDamage` runs on a newer `Time.frameCount`; after the last fight in an area ends, they retain every queried `UnitEntityData` and `MechanicsContext` across scene unload until the next fight casts a damaging spell.
       - `PacketFactors` (`Dictionary<PacketKey, float>`, `CombatMath.PacketDefences.cs:27`) — holds `(UnitEntityData Caster, UnitEntityData Target, ItemEntityWeapon Weapon, DamageTypeDescription Type)`; likewise retained across scene unload after combat ends, and not cleared in `ClearAttackCache()` during same-frame state previews.
       - `s_Hasted` (`Dictionary<UnitEntityData, KeyValuePair<int, int>>`, `CombatMath.WeaponEffects.cs:549`) — **not** cleared on frame change (only when `s_Hasted.Count > 64`), not cleared in `ClearWeaponEffectReads()` / `ClearAttackCache()` (so a free haste-granting toggle switched within the same `Time.frameCount` leaves `HasteAttacks(unit)` stale for the immediately chained decision), and not cleared in `ClearCombatCaches()`.
  - **(b) Unread `Psionics` Psychic Warrior CMB trances:**
    1. Commit `48ad960` added readers in `Analysis/BuffParts.Extras.cs:468-483` for 4 of `Psionics.dll`'s 6 Psychic Warrior path trances (`WeaponmasterTranceBuff`, `FeralWarriorTranceBuff`, `DervishTranceBuff`, `MindKnightTranceBuff`).
    2. Running `ProfileAudit --mod-content` on `Psionics.dll` shows the remaining 2 path trances — `BrawlerTranceBuff` and `GladiatorTranceBuff` (`AddContextStatBonus(StatType.AdditionalCMB)` paired with `Psionics`'s custom component) — are still flagged `toggle GUESSED: buff by old quality` (alongside `4` active abilities `GUESSED` and `PWDisintegrate` properly `NEVER OFFERED` because `Psionics.dll` forgot `CanTargetEnemies` on its blueprint).
- **Evidence:**
  - `Tactics/CombatMath.cs:375-405` (`ClearAttackCache` and `ClearCombatCaches`).
  - `ProfileAudit --mod-content Psionics.dll` output (`977` blueprints added: `2` toggle GUESSED, `4` GUESSED).
- **Smallest fix:**
  - **(a)** Clear `s_Hasted`, `PacketFactors` (`s_PacketFrame = -1`), `SpellDamageCasters`, and `SpellDamageTargets` (`s_SpellDamageFrame = -1`) inside `CombatMath.ClearAttackCache()` (which `ClearCombatCaches()` also calls).
  - **(b)** Handle `BrawlerTrance*` / `GladiatorTrance*` in `Analysis/BuffParts.Extras.cs:463` alongside the other four Psychic Warrior trances (or mark their bookkeeping component quiet if standard `AddContextStatBonus(AdditionalCMB)` already carries the mechanical bonus).

---

## Tooling, Harness & Receipt Findings

### T1. [Medium — Tooling] `V103ReleaseCheck` calls `Assembly.GetTypes()` without handling `ReflectionTypeLoadException`, crashing `V103-RELEASE` and aborting all three native harnesses on `RefStubGen` / partial `Managed` folders

- **File:Line:** `tools/ProfileAudit/V103ReleaseCheck.cs:71`
- **Introducing commit:** `716627a`
- **Mode:** offline audit & native harnesses (`ToggleCosts.Native`, `TomeBurn.Native`, `ToyBoxSpend.Native`)
- **Confidence:** `confirmed`
- **Failure scenario & Evidence:** `typeof(RuleCalculateDamage).Assembly.GetTypes()` throws `ReflectionTypeLoadException` whenever optional external assemblies referenced by unrelated types in `Assembly-CSharp.dll` (e.g. `GalaxyCSharp`, `Steamworks`, `UniRx`, UI/Analytics modules) are absent from `<ManagedDir>` (such as a `RefStubGen` reference folder). Because `V103ReleaseCheck.Run` catches the exception at line `105` and increments `failures`, `ProfileAudit.Program.Main` returns exit code `1` (`RELEASE-GATE FAILED`), and all three native harnesses (`tools/ToggleCosts.Native/Program.cs:27`, `tools/TomeBurn.Native/Program.cs`, `tools/ToyBoxSpend.Native/Program.cs`) immediately abort at `if (audit != 0) return audit;`. When wrapped with `catch (ReflectionTypeLoadException ex) { return ex.Types.Where(t => t != null); }` (the pattern already used elsewhere in reflection scans), `V103-RELEASE` passes **`13/13` checks (`0` failures)** — including all 3 updated `IsekaiMod.dll` spell-damage components (`IncreaseSpellDamage`, `IncreaseSpellDamagePerDie`, `IsekaiDescriptorSpellDamageBonus`) — and all three native harnesses run to completion.
- **Smallest fix:** Replace `typeof(RuleCalculateDamage).Assembly.GetTypes()` at `tools/ProfileAudit/V103ReleaseCheck.cs:71` with a `SafeTypes(Assembly)` helper returning `ex.Types.Where(t => t != null)` on `ReflectionTypeLoadException`.

---

### T2. [Low-Medium — Tooling] `UnreadReasons` fails on `22` monster/NPC abilities when `ProfileAudit` is invoked with per-category `<ExportsDir>/Units` arguments as documented in `tools/README.md`

- **File:Line:** `tools/ProfileAudit/UnreadReasons.cs:90` vs `tools/README.md`
- **Introducing commit:** `38241e4`
- **Mode:** offline audit (`UNREAD-REASONS`)
- **Confidence:** `confirmed`
- **Failure scenario & Evidence:** `tools/README.md` instructs running `ProfileAudit` with the 14 category folders under `<ExportsDir>`, including `"$EXPORTS/Units"`. `ProfileAudit` computes each blueprint's relative path against the argument root passed on the command line: passing `"$EXPORTS/Units"` produces relative paths `"Monsters/..."` and `"NPC/..."` (stripping the leading `"Units/"`), so `UnreadReasons.cs:90` (`path: "Units/(Monsters|NPC)/"`) fails to match `22` monster/NPC abilities (`UNREAD-REASONS: 2 checks, 1 failures`). Passing the parent `"$EXPORTS"` folder instead preserves `"Units/Monsters/..."` and passes `2/2` (`0` failures, `749` abilities across `62` reasons).
- **Smallest fix:** Match `path: "(^|/)?(Units/)?(Monsters|NPC)/"` at `tools/ProfileAudit/UnreadReasons.cs:90` so both `<ExportsDir>` and `<ExportsDir>/Units` invocations behave identically.

---

### T3. [Low-Medium — Tooling] `tools/ProfileAudit/run.sh` omits `--externals` when stubbing `UnityEngine.*Module.dll`, crashing `--mod-content` with `SecurityException: ECall methods must be packaged into a system module`

- **File:Line:** `tools/ProfileAudit/run.sh:16-21` (affecting `tools/ProfileAudit/ModContentCheck.cs:143, 154`)
- **Introducing commit:** `48ad960`
- **Mode:** offline audit (`--mod-content`)
- **Confidence:** `confirmed`
- **Failure scenario & Evidence:** `run.sh` runs `RunnableStubs` on `UnityEngine.*Module.dll` without `--externals`, leaving `InternalCall` (`ECall`) methods (`UnityEngine.Application::get_persistentDataPath`, `Application::get_dataPath`, `ScriptableObject::CreateInstance`, `Sprite`, `DebugLogHandler`) marked as native `InternalCall` inside non-system assemblies in `$OUT`. Invoking `--mod-content <ModDll>` hits those `ECall` methods during `prepare` / `BlueprintsCache.Init` and throws `System.Security.SecurityException: ECall methods must be packaged into a system module` (and `AchaekekSacredWeaponFeature.jbp` also fails deserialization without `--externals`). Running `RunnableStubs --externals` on `UnityEngine.*Module.dll` eliminates every `ECall` crash (`0` stock blueprint load failures across `44,823` `.jbp` files, and `Psionics.dll` `--mod-content` executes `120/123` steps cleanly).
- **Smallest fix:** Pass `--externals` to `stub` on lines `16` and `19-21` of `tools/ProfileAudit/run.sh`.

---

### T4. [Low — Receipt & Gate] `V104_CHOICES1_CHECKS.json` claims `"harnesses": "98/14/10"` for `"checked_source": "923ebc2"` where `ToggleCosts.Native` fails `96/2`, and `V104ChoicesCheck` validates Shield Bash via shallow IL string presence

- **File:Line:** `docs/competence/V104_CHOICES1_CHECKS.json:3, 17-20`, `tools/ProfileAudit/V104ChoicesCheck.cs:112-113`
- **Introducing commit:** `923ebc2` / `f20c87c`
- **Mode:** offline gate & receipt
- **Confidence:** `confirmed`
- **Failure scenario & Evidence:**
  1. At literal commit `923ebc2` (`checked_source`), `tools/ToggleCosts.Native/Program.cs` still asserts the pre-`923ebc2` expectation that `SwordSaintPerfectStrikeAbility` and `SwordSaintPerfectStrikeCritAbility` are *not* managed weapon toggles, failing `2` checks (`96/2`, exit code `1`). Commit `f20c87c` updated `ToggleCosts.Native/Program.cs` together with the receipt (`98/14/10`) and noted in prose that the harness change landed in the docs commit after `923ebc2`.
  2. `V104ChoicesCheck.cs:112-113` verifies Shield Bash purely by checking `Uses(engine, "AddShieldBashChoice", "EstimateWeaponAttack", "Retain", "Release", "ClearAttackCache")` on the compiled IL, passing `14/14` even though `OwnToggle` (`TacticalEngine.StandingToggles.cs:230`) rejects `ShieldBashAbility.jbp` (`DeactivateImmediately == false`) before `Release` can ever be reached (**Finding 4**).
- **Smallest fix:** Have `V104ChoicesCheck` assert against the loaded `ShieldBashAbility` blueprint (`DeactivateImmediately == false`) that both `on == true` and `on == false` satisfy the eligibility predicate in `AddShieldBashChoice`, and keep harness updates in the same commit as the `checked_source` build they certify.

---

## Areas Reviewed With No Findings

Every subsystem below was traced against decompiled `Assembly-CSharp.dll` (WotR 2.7.0w), stock `.jbp` exports, and available third-party mod binaries (`TabletopTweaks-Core.dll` `0.7.15`, updated `IsekaiMod.dll` `a020e9c7`, `Psionics.dll`, `TomeOfTheFirebird.dll`, `ToyBox.dll`):

- **Area-tick stall detection (`716627a`):** `CastOutcome.Areas.cs` and `AreaDeliveryRules.cs` verified against decompiled `AreaEffectsController.Tick`, `MixedTickProlongationEntityPool`, and `TickProlongationEntityPool`. Every newly spawned in-combat `AreaEffectEntityData` updates `m_LastTickFrame = Time.frameCount` on its first `ForceTick` / `Tick` when healthy; out-of-combat areas are filtered out before tracking so exploration pauses never trip `AreasStalled`; direct+area hybrid spells (`Fireball`, `Ice Storm`, `Flame Strike`) keep `OnlyThroughArea == false` and are not withheld when areas stall.
- **Target damage-decline & `DamagePreview` pool preservation (`e0046f9`):** `DamagePreview.cs` and `DamagePreviewPatch.cs` verified against vanilla `AddDamageResistanceEnergy` (`Protection from Energy`, `Resist Energy`, `Stoneskin`) and `TabletopTweaks-Core`'s `TTAddDamageResistanceEnergy` (`IgnorePool` inside `DamagePreview.IsActive`) and `ChargeBuff` removal guard. Neither vanilla protection pools nor TTT pools/charge buffs are consumed or mutated during `DamagePreview.Calculate`.
- **Tabletop Tweaks stock-equivalent translation & mod damage reduction / suppression / immunity (`38241e4`, `7baf07c`, `64885c3`):** `Analysis/StockComponents.cs` (all 17 TTT component mappings and zero-allocation fast path for vanilla components), `Tactics/ModdedDamageReduction.cs`, `Tactics/ModdedSuppression.cs`, and `Tactics/ModdedBuffImmunity.cs` verified against live `TabletopTweaks-Core.dll` (`0.7.15`) and the updated `IsekaiMod.dll` (`46` component types inspected in IL; `V101-REVIEW` `31/31` and `V103-RELEASE` `13/13` passed with both live DLLs loaded).
- **Griffon `Death from Above`, counter-buffs, harmful unit auras, and push hazards (`93437e0`, `38241e4`):**
  - `TacticalEngine.Griffon.cs` and `GriffonAttackRules.cs`: landing ring sampling, `MaxUnitSize` / area avoidance, pounce/charge parity with `AbilityCustomFlyAttack` / `BuffAbilityCustomCharge` in decompiled `Assembly-CSharp.dll`.
  - `TacticalEngine.CounterBuffs.cs` and `CounterBuffRules.cs`: `SuppressBuffs` / spell-immunity counter-buffs (`Protection from Evil` vs `Dominate Person` mind control, `Freedom of Movement`, `Remove Fear`, d20 save/AC shift pricing).
  - `TacticalEngine.HarmfulAreas.cs`: enemy aura saves, damage, and `Fascinate` valuation.
  - `TacticalEngine.Pushes.cs` and `PushRules.cs`: push vector geometry into friendly/hostile hazards and pits.
- **Mount keeping, combat mounting, mounted walks, and claws (`93437e0`, `38241e4`, `48ad960`, `da2332a`, `5d24829`):** `MountKeeper.cs`, `TacticalEngine.Mounting.cs`, `TacticalEngine.Mounted.cs`, `CommandDispatcher.MountedWalks.cs`, `RideSafety.cs` / `RideSafetyRules.cs`, `TacticalEngine.Claws.cs`, `WeaponSetRules.cs`, `RoleRules.cs`, and `SuggestedSettings.cs`. Verified null-safety on dead/missing/unsaddled pets, size compatibility (`Rider < Mount`), viewless units, and weapon-set preservation.
- **Weapon-bond toggle rollback on failed/refused casts (`923ebc2`):** `BondStates` and `RestoreBondStates` (`TacticalEngine.WeaponBond.cs:298-315`) and `CommandDispatcher` integration put `AddBondProperty` toggles back in false-before-true order (respecting group capacity) whenever a bond cast is refused or fails to dispatch.
- **Fast Bombs & Rogue Debilitating Injury (`Hampered`) (`923ebc2`):** `ChooseFastBombs` (`TacticalEngine.StandingToggles.cs:194-218`) verified against decompiled `FastBombs.HandleUnitCommandDidAct` (`AddToQueueFirst` full-attack bomb queueing, BAB + haste throw count, bomb reserve budgeting); `Hampered` (`DebilitatingInjuryHamperedActive`) verified via `SlowedTurnShare`.
- **Per-character `HealsOthers` ("Heal allies") & settings migration (`aa5c633`):** `TacticalEngine.AllyHealing.cs` (`MayHeal`) verified across every direct heal, channel/AoE heal, potion handoff, combat resurrection, status cure, and out-of-combat recovery path (`self`-healing preserved when `HealsOthers == false`), and `ModSettings.FromJson` backward compatibility verified for older pre-`v1.0.3` settings files (`default = true`).
- **Conditional alignment bonuses, prospective teamwork flank, and control-hold preservation (`89915b7`, `af547d8`):** `TacticalEngine.ConditionalBonus.cs`, `CombatMath.Teamwork.cs` (`Outflank` / `Precise Strike` prospective melee flank), and `TacticalEngine.ControlHold.cs` (recurring save decay & coup-de-grace / sleep wake thresholds).

---

## Areas Not Reviewed

- **Live runtime assembly layout of five unprovided third-party content/utility mods (`48ad960`):** `WorldCrawl`, `ExpandedContent`, `Chronomancy`, `Maiar 1.6.1`, and `AutoLevelUpPro` DLLs were not available in this environment. Their integration in `ForgedEffects.cs`, `AbilityProfile.ModEffects.cs`, and `BuffParts.Extras.cs` was reviewed statically against AI Control's reflection guards and unit tests, not against live third-party DLL binaries.
- **Runtime-injected `IsekaiMod` blueprints requiring `dnlib.dll`:** Because `dnlib.dll` (`3.1.0.0`) was not present in the offline reference set, `IsekaiMod`'s `BlueprintsCache.Init` blueprint generator could not materialize its synthetic `.jbp` instances under `--mod-content` (though all `46` `IsekaiMod.Components.*` C# classes in the updated `IsekaiMod.dll` were decompiled and audited directly).
- **Pre-`v1.0.0` code outside `311a9ad..f20c87c`:** Only reviewed where called by or interacting with changes in `311a9ad..f20c87c`.

---

## What Needs a Playtest to Settle

1. **Multi-round Sacred Armor / Arcane Armor & Weapon Bond fights (Findings 1, 3, 11c):**
   - Test a Warpriest (`Sacred Armor` + `Sacred Weapon`) and a Paladin/Magus (`Weapon Bond` / `Arcane Weapon` with `Brilliant Energy` unlocked) across a 4+ round fight against armored cultists followed immediately by Undead or Constructs, confirming (after fixes) that armor bonds cast once and hold for their duration without spending a swift action every round, and that `Brilliant Energy` is replaced as soon as only Undead/Constructs remain.
2. **Elemental Specialist & `Stormlord's Resolve` switching in mixed Demon encounters (Findings 2, 6, 9):**
   - Run an Elemental Specialist Wizard (or spontaneous caster wearing `Stormlord's Resolve`) with `Fireball` / `Controlled Fireball` / `Cone of Cold` + Draconic Bloodline Arcana from a cultist fight into a Brimorak/Babau Demon fight in both Turn-Based and Real-Time, verifying multi-target AoE element selection and clean deactivation when the spell's native element is superior.
3. **Delayed-deactivation toggles (`CombatStyle`, `ShieldBashAbility`, `ThugBrutalBeatingAbility`) in Turn-Based vs Real-Time (Findings 4, 7, 10b):**
   - Verify in-game `OnNewRound()` buff-removal timing for `ShieldBashAbility`, Monk style switches (`Crane Style` ↔ `Dragon/Pummeling Style` before vs after an AoO), and `Brutal Beating`, confirming `IsStarted` vs `IsOn` transitions do not leave the character without a style buff or re-toggling every tick in Real-Time.
4. **Sword Saint `Perfect Strike` / `Perfect Strike (Critical)` pool conservation (Finding 10a):**
   - Observe a level 9+ Sword Saint (4+ attacks on full attack, 4–6 Arcane Pool points remaining) in a non-boss fight to confirm `Perfect Strike (Critical)` stays ON rather than being switched off by per-swing cost overestimation.
5. **Action-bar AI button across Turn-Based ↔ Real-Time transitions (Finding 8):**
   - Turn a companion's AI button OFF during Turn-Based combat, press `T` to switch to Real-Time, and verify the companion stands still awaiting player orders rather than running Owlcat's vanilla `BlueprintAiAction` brain.
6. **`CastOutcome.AreasStalled` fallback under a live broken area effect (`716627a`):**
   - Confirm in live Unity runtime that if an exception inside `AreaEffectsController.Tick` halts area ticking mid-fight, pure-area spells (`Grease`, `Web`, `Cloudkill`) pause cleanly after `>1.0s` and `30` frames while direct-damage AoEs (`Fireball`, `Flame Strike`) continue casting, and area spells resume once ticking recovers.
7. **Griffon `Death from Above` (`93437e0`) & mounted `GatherCast` (`459da97`, Finding 12b) in tight geometry:**
   - Playtest Ulbrig (`Death from Above`) in narrow indoor doorways/crowds (`LandingOverlap = 0.5f` vs Owlcat's navmesh landing snap) and a mounted divine/arcane buffer (`Channel Positive Energy` / `Haste`) stepping `1–2m` to include a trailing companion.
