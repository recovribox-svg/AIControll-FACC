# Item reading programme: read the real effects of unread items

**For:** Antigravity. **From:** Claude, at the author's request (4 December 2026). **Status:** Slices 0–4b implemented (Milestone 2 `v0.7.50`, `28` → `0` flat guesses across all `1,407` items; combined `v0.7.50 items3` test package `unplayed`).

The worklist is [ITEM_READING_INVENTORY.json](competence/ITEM_READING_INVENTORY.json): every item and equipment use
power the mod does not read yet, with its ability, its current verdict, how the AI uses it today, and its slice.
Line numbers in this page are at PR #136's head (`6f5b264`).

## Mandate

- **Goal:** the AI-driven characters use an item when its real effect is worth it, and never on a guess.
  - Read the real effect of each unread item where that is worth the work.
  - Some items must stay unread on purpose (tomes, Pearls of Power, drugs, story items): the AI must never spend them.
- **Delivery:** small slices, each a draft pull request into `claude/dreamy-pasteur-b9h3rn`. Claude reviews and
  integrates them.
- **Do not:** merge, push to development or `main`, tag, or publish a release. `Info.json` stays **0.6.0**.
- **Your judgement:** you may reorder, split or merge slices, or skip an item whose reading costs more than it gives.
  Record each such choice and its reason under "Method changes" at the end of this page.
- **Questions:** ask the author only about player-facing preferences. Give your recommendation and keep working on the
  rest while you wait.
- **Standards:** the "Engineering standards", "Verification for every pull request", "Test builds and playtests" and
  "Fixed limits" sections of [ANTIGRAVITY_REMEDIATION_PROMPT.md](ANTIGRAVITY_REMEDIATION_PROMPT.md) apply. Package names
  use v0.6.0.

## Base branch

- **5 December 2026 (Claude):** slices 0–2 (PRs #138–#140) and PR #137 are merged into development with review6, released as
  v0.6.0 ([review](V060_ITEMS2_PLAYTEST_REVIEW.md)). Start Slice 3 on a task branch from development. An area buff whose
  area drifts (`AbilityProfile.AreaMetersPerRound`) is valued only while the moving circle covers the bearer
  (`MovingAreaRules.StayRounds`); reuse that rule for any area-applied buff you read.
- PR #136 (`antigravity/v060-review5-playtest`) is reviewed but not yet merged. Claude merges it, with its review fixes,
  when the author says go.
- Branch from development once PR #136 is merged.
- If you start earlier, stack on `antigravity/v060-review5-playtest` and say so in the pull request. Slice 1 builds on its
  review2 guard (`AbilityProfile.HasHarmfulFactActions` and the `harmfulFactActions` overload of
  `ValueModel.BuffFallbackQuality`).

## Where things stand

Counts from ProfileAudit at the PR #136 code (`fb1d351`), the author's blueprint exports and the missing-only stock fixtures:

| | Count |
|---|---|
| Usable items: potions, scrolls, wands, other | 1,204 |
| with no combat action (ingredients, story and rest items) | 111 |
| read | 943 |
| not read, or guessed | 150 |
| Equipment with a use power (armour, weapons, rings…) | 202, 19 not read |
| Weapon powers granted through a feature | Nature's Agony (listed) |
| **Used in play today on a flat guess** | **42** |

### How an item is valued today

1. **Discovery.** `AbilityDiscovery` lists each item's ability. It also expands shadow-spell conversions
   (`AbilityDiscovery.cs:77`).
2. **What it does.** `AbilityProfile` reads the ability's effects. Who it reaches comes from `HelpfulToAllies`,
   `AimsAtFriendsOnly`, `AimsAtEnemiesOnly` (`AbilityProfile.cs:386-407`) and `AppliesHarmfulBuffs`
   (`AbilityProfile.cs:691`).
3. **Buffs.** `TacticalEngine.AppraiseBuff` values a buff by the parts it can read (`Analysis/BuffParts.cs`).
   When it reads no part, `BuffQuality` (`TacticalEngine.cs:3568`) falls back to `ValueModel.BuffFallbackQuality`:
   - for an item, an unread buff is worth 0, and so is a recognised one below 0.5;
   - a recognised one at 0.5 or more keeps that flat value.
4. **Enemy debuffs.** A debuff with no readable penalty is worth a flat quarter of the target; a mark, 0.15.
5. **Decision.** An option worth 0 is dropped (`TacticalEngine.cs:4523`). Whatever is read keeps the spend restraint:
   `ConsumablePolicy` and the shared item price.

**The result:** an unread item is either never used (worth 0), or used on a flat guess that ignores the situation.
The inventory's `in_play_today` field says which. Examples of flat guesses in use:
- Beast Shape and Polymorph scrolls at 0.5, whoever reads them, casters included;
- Veil of Positive Energy at full value against any enemy;
- Disrupting Weapon at 0.8 against creatures it cannot affect;
- Glitterdust at a quarter of the target.

**Shared readers.** Most of these readers are shared with spells: the Glitterdust scroll casts the Glitterdust spell. A
reader fixed here also changes casters, summons and enemy-threat estimates. That is intended. Explain each changed line
in the audit diff.

## Rules for every slice

- **Read by mechanism:** component types and action graphs, in the game's own order. Never by item name or GUID.
- **Game rules:** use the game's own rule functions where it has them.
- **Fail closed:** a shape a reader does not cover is worth 0, with a named reason in `[Unused]` and the coverage log.
  Never a guess.
- **Both modes,** and per-recipient conditions (`AppliesTo`, `BuffAppliesTo`).
- **Performance:**
  - profile readings happen once per blueprint (the `AbilityProfile.Get` cache);
  - new per-decision work is bounded and reuses the existing quotes: enemy threat, weapon routines, drop chances.
- **Spend restraint:** keep it. A newly read item must still beat a reusable option in an easy fight.
- **Policy:** no movement, target-commitment or retreat change is expected. Ask the author if one turns out to be needed.

## Slice 0: audit accuracy and the worklist (no gameplay change)

The audit must show what happens in play before the slices are measured against it.

1. **Score items as items.** `tools/ProfileAudit/Audit.cs:395` passes `item: false` to `BuffFallbackQuality` for every
   ability. An item's unread buff therefore shows as 0.5 in the audit, although it is worth 0 in play. Score the ITEMS
   joins with the item rule.
2. **Align the audit with three engine readers.** 18 items show as guessed although the engine reads them:
   - **Mental stats.** The audit's `BuffVerdict` (`Audit.cs:372`) still treats a buff whose only read parts are mental
     stats as unread. The engine has read them since v0.3.30 (`TacticalEngine.Buffs.cs:223`, `TacticalEngine.StatLinks.cs`).
     Items: Eagle's Splendor, Owl's Wisdom, Fox's Cunning, Potion of Charisma.
   - **Magical Vestment.** Read by `ArmorEnchantParts` (`TacticalEngine.Buffs.cs:781`, v0.3.25).
3. **No combat action.** `ItemsCheck.cs:33` counts an item without an ability as unread. Count these 111 apart.
4. **Shadow scrolls.** `ItemsCheck` judges the `AbilityShadowSpell` container, which is never cast itself. Judge it by its
   conversions, as discovery does (slice 2a).
5. **Missing data.** 8 abilities are not in the exports:
   - items: Tidal Surge, Protection from Chaos/Evil Communal, the Dimension Door wand, Signet of House Vespertilio;
   - equipment: Bardiche Rod of Razors, Ring of Magic Devices, Runelord's Hateful Ranseur, Xavorn's Cross.

   Load them from the BubblePrints stock data (`tools/BubblePrintsData`) as missing-only fixtures, as earlier audits did,
   and classify them.
6. **Progress section.** Add an `ITEM-READING` section: per inventory group, the count read, on a flat guess, worth 0, and
   kept unread on purpose. Each slice then shows as a count change.
7. **Equipment triage.** Read the equipment rows the inventory leaves in slice 4 (Robe of Runes, Rovagug Spawn Cloak,
   Tangible Shadow, Blade of the Blood Knight, White Winds Cloak and the others). Put each in a slice or in "kept unread".

## Slice 1: misread attack items and items with a drawback

### 1a. Whom an area reaches

- **Paralyzing Bomb.** Its ability is flagged `EffectOnAlly = Helpful` and `CanTargetSelf`, so `HelpfulToAllies` is true
  and `AppliesHarmfulBuffs` false. Its paralysis is read as a helpful buff.
- **Nature's Agony.** Its range is Personal, so `AppliesHarmfulBuffs` requires `outwardControl`: any-target selection,
  hard control and an excluded fact. It is read as a self-buff.
- **Game:** `AbilityTargetsAround.Select` keeps only `caster.IsEnemy(unit)` when `Targets == Enemy`, and only
  `caster.IsAlly(unit)` when `Targets == Ally`. Nothing else in these abilities reaches anyone.
- **Change:** when an ability's recipients all come from an `AbilityTargetsAround` with `Targets == Enemy`, its buffs are
  on enemies, whatever `EffectOnAlly` and the range say. Do the same for `Ally`.
- **Expect** other abilities to change side. List and explain each one in the audit diff.

### 1b. Damage over time behind a nested save

- **Nature's Agony:** enemies within 30 ft of the wielder; Will DC 23 (custom), or 1d4 rounds of 3d6 sonic damage each
  round.
- **Decaying Dagger:** enemies within 30 ft of the target; Will (the item's DC), or 2d3 rounds of 1d4 fire damage each
  round. While it lasts, healing deals fire damage instead (`SufferFromHealing`).
- **Engine:** the periodic reader prices such carriers only on a root save. The audit's `PERIODIC` line lists the
  carriers "behind a save read on neither branch (older rule kept)": Touch of Slime, Caustic Eruption and Nature's
  Agony. `CarriersOnly` (`TacticalEngine.FusionPeriodic.cs:282`) refuses them.
- **Change:** price the ordinary periodic carrier through `AbilityProfile.TryNestedSave` and
  `CombatMath.NestedSaveFactor`, as the fusion path already does (`TacticalEngine.Fusion.cs:224-232`).
- **`SufferFromHealing`:** worth nothing; the party does not heal enemies. Name it as an unread part.

### 1c. Paralyzing Bomb

- **Game:**
  - a projectile with an attack roll;
  - enemies within 15 ft;
  - Reflex save, or paralysed for 1d3 rounds (`BuffStatusCondition`, removed when combat ends).
- **Change:** once 1a is in, the control readers value it (`BuffControl`).
- **Check:** compare the attack roll with the existing bomb handling (`AbilityProfile.cs:2458`). Read
  `AbilityDeliverProjectile.Deliver` to see what a miss does to the rest of the area.

### 1d. Invincibility potion

- **Game:**
  - `InvincibilityBuff` lasts 3 rounds (Stacking Replace).
  - `CompleteDamageImmunity` adds a total decline to every damage in `RuleCalculateDamage`. That covers HP damage only,
    not control or drain.
  - When the buff ends (`Deactivated`): Fortitude DC 35, or 10d10 negative energy damage (half on a save).
- **Value:**
  - **Gain:** the HP damage prevented over 3 rounds, from the enemy threat on the recipient (`ValueModel.PreventionValue`).
  - **Cost:** the end damage, and the chance it drops or kills the recipient at the HP expected when the buff ends
    (`RiskMath`).
  - A low-HP drinker gains most from the immunity and is also the one the end damage can kill. The value must see both.
- **Who:** Touch range, self only. The game's potion hand-over (`PotionForOther`) reaches an adjacent ally through the
  existing hand-over route.
- **Check:** how the game treats negative energy on an undead drinker.
- **Review2 guard:** it stays in place for buffs that remain unread.

### 1e. Instant Recovery scroll

- **Game:**
  - A free action. `AbilityTargetsAround` runs on each ally within 30 ft.
  - On each ally: `HealUnit` with `Target = AbilityTargetUnit` (the current target) and `ToFullHP`. It heals all the
    target's damage through `RuleHealDamage`.
  - Then on the reader (`ContextActionOnContextCaster`): `InstanRecoveryDamageBuff` (1 round; Stacking Ignore, so it
    applies once). Fortitude DC 35, or (the reader's level)d6 fire damage (`CasterProperty` Level), half on a save.
  - The reader is then Fatigued until rest.
- **Engine:** `HealUnit` is a `GameAction`, not the `ContextActionHealTarget` the heal reader knows, so the heal counts
  for nothing.
- **Change:** add `HealUnit` to the heal reader, as a full heal of the target's current damage. Count the other abilities
  that use `HealUnit` in the audit.
- **Value:**
  - **Gain:** the heal of every hurt ally in range, with the existing heal value.
  - **Cost:** the reader's fire damage (its drop chance), and Fatigued (−2 Strength and Dexterity) for the rest of the
    fight.
  - It is a free action, so it takes no action from the turn.

### Acceptance for slice 1

- **ProfileAudit:** `ITEM-READING` checks for each item above, with its native contract: component types, and IL routes
  where the engine calls game code.
- **Unit tests** for the drawback values:
  - the end damage on a low-HP drinker makes the potion worth less than nothing;
  - high threat on a healthy drinker makes it worth a lot;
  - the scroll is worth more with more hurt allies in range, and less as the reader's own HP falls.

## Slice 2: shadow scrolls and guessed debuffs

### 2a. Shadow scrolls (5)

- **Game:** `AbilityData.GetConversions` expands `AbilityShadowSpell` without a spellbook. It offers the spells of its
  school up to `MaxSpellLevel` in its own spell list, with `OverrideDC` set to the container's DC.
- **Engine:** discovery has expanded them since v0.5.80 (`AbilityDiscovery.cs:77`). With no spellbook, a conversion is
  kept only if `IsVisible()` (`AbilityDiscovery.cs:113`). Check that scroll conversions pass.
- **Likely little code:**
  - check that the conversions appear for a scroll holder;
  - check that they are priced with the shadow reality factor;
  - fix the audit (slice 0, item 4).
- **Replay:** a companion holding a Shadow Evocation scroll.

### 2b. Debuffs priced at a flat quarter of the target (14 items)

All are spells as well. Read each one by mechanism:

| Spell | Mechanism | Note |
|---|---|---|
| Glitterdust | blindness and a stealth penalty (`AddFactContextActions`) | High value. Hidden enemies already count it (§126); read the blindness. |
| Faerie Fire, Symbol of Revelation | `DoNotBenefitFromConcealment`, a stealth penalty | Concealment removal is priced (C06R3). Find why the verdict is still a guess. |
| Cloudkill | a spawned area (`ContextActionSpawnAreaEffect`) | Read the area's payload with the existing area readers. |
| Touch of Slime | periodic damage and `AddEnergyDamageTrigger` | In the nested-save list of 1b. |
| Resonating Word | a Fortitude save in round 2 against a buff, plus sonic damage (`BuffConditionCheckRoundNumber`) | |
| Jolting Portent | `AddOffensiveActionTrigger`: Fortitude, or 4d6 plus a bonus in electricity damage when the target acts offensively, once a round | |
| Instant Enemy | an empty buff: the target counts as the caster's favoured enemy | Worth something only to a caster with favoured enemies. |
| Fester, Mass Fester | `SpellResistanceAgainstSpellDescriptor` against healing | About 0 unless the enemy heals itself. |
| Briar | one of several controls at random (`ContextActionRandomize`) | Value the weighted controls. |

## Slice 3: shape-changing (22)

- **Items:**
  - Beast Shape I–IV, Polymorph, Greater Polymorph, Animal Shapes and the Shapechange forms (scrolls and wands);
  - Aspect of the Stag and the Animal Aspects;
  - Tiger Armor.
- **Today:** 14 of them are used on a flat 0.5, whoever reads them. A caster then loses its weapons and armour.
- **Game:** the `Polymorph` component (`Polymorph.OnActivate`) sets:
  - the natural limbs and the size;
  - `m_KeepSlots`: whether equipment is kept or replaced;
  - the `Facts` it grants;
  - `SilentCaster`, true by default: the form can still cast.
- **Engine:** `AppraiseBuff` sends only Shifter forms (`AllowDamageTransfer`) to `AppraiseShifterForm`
  (`TacticalEngine.Buffs.cs:239`). Other forms reach the parts reader, which leaves `Polymorph` unread.
- **Change:** send every `Polymorph` form that `ShifterFormProjection.Supports` to the form appraisal. Keep its bounds
  (8 forms a decision, one reference enemy) and its refusals.
- **Casters:** the appraisal refuses a new form for a caster ("spellcasting cost of a new form is not modelled"). With
  `SilentCaster`, the caster can still cast in form; the cost is its lost weapons and armour, which the projection
  already prices. Decide the caster case from evidence. Withholding forms from casters remains an acceptable result.
- **Animal Aspects** (`PolymorphBonuses`, `WeaponCategoryAttackBonus`): small numeric bonuses. Read them as buff parts.
- **Fail closed** for forms the projection does not support.

## Slice 4: buffs that act on hits, crits and defences (40)

Do the flat guesses used in play first.

| Group | Items | Game component | Value |
|---|---|---|---|
| Against undead or a fact | Disrupting Weapon (0.8 in play), Veil of Positive Energy (1.0 in play), Veil of Heaven | an on-hit enchantment against undead; `ACBonusAgainstFactOwner`, `SavingThrowBonusAgainstFact` | 0 when no enemy matches |
| Crits | Sharp Razor, Swift Death | `WeaponCriticalEdgeIncreaseStackable`, `AttackTypeCriticalMultiplierIncrease` | the change to the crit factor (`ValueModel.CritFactor`) on the recipient's routine |
| Retaliation and damage reduction | Shield of Dawn, Vampiric Shadow Shield, Sacred Nimbus, Profane Nimbus | `AddTargetAttackRollTrigger`, `AddTargetAttackWithWeaponTrigger`, `AddNimbusDamageDivisor` | attacks expected against the recipient × the trigger's effect; damage reduced |
| Offensive procs | Third Eye, Natural Rhythm, Hurricane Bow, Bomber's Eye, Targeted Bomb Admixture, Secret Ingredient, Minor Nightglass | `AddInitiatorAttackWithWeaponTrigger`, `AddCumulativeDamageBonus`, `RangedWeaponSizeChange`, `WeaponGroupAttackBonus`, `AutoMetamagic`, `AddAbilityUseTrigger` | the damage gained on the recipient's routine, or on its next spells (`TacticalEngine.Boosters.cs`) |
| Granted abilities | Cave Fangs (stalactites, stalagmites) | `AddFacts`, granting an attack ability the engine already values | that ability's value over the duration |
| Small or out of combat | Bestow Grace, Grace, Effortless Armor, Sense Vitals, Strand of the Tangled Knot, Goggles of Pure Sight, Life Kiss, Resourceful Rage, and the equipment rows | various | read where cheap; otherwise 0 with a named reason |

## Later: not in this programme yet

- **Resurrection (6):** the Raise Dead potion and scroll, Resurrection, Raise Animal Companion, Sarenrae's Life Source
  scalemail, Terendelev's scale.
  - Game: `ContextActionResurrect` and `AbilityCanTargetDead`. Sarenrae's scalemail raises an ally for 2d3 rounds and
    kills it again when the buff ends.
  - Party members usually fall unconscious; they die only under the game's death rules. Reading these needs dead allies
    as targets.
  - First check in the playtest logs how often a companion dies.
- **Movement and exploration (14):** Expeditious Retreat, Longstrider, Feather Step, Find Traps, Daylight, Mage Light
  and others. They have little value in a fight.
  - 4 of them are used today on a flat 0.5.
  - Replace that guess with 0, or with a speed reading (`BuffMovementSpeed`), in whichever slice is convenient.

## Kept unread on purpose (38)

Worth 0 is correct for these: the AI must not spend them.

- **Permanent features** (`ContextActionAddFeature`): the tomes, the manuals, Tome of Perfection, Elixir Masterpiece.
- **Spell-slot restores** (`AbilityRestoreSpellSlot`): Pearls of Power. The engine reads no slot restore; discovery skips
  conversions of this kind as bookkeeping.
- **Day-long buffs:** Lucky Dice. The existing day-long marker rule covers them.
- **Drugs and story items:** Flayleaf, Shadow Blood, Potion of Humanity, Atonement, Dark Lore, Mhakaracca's Malefic
  Manuscript, Resourceful Smite, Storasta's Wild Flower, Bloody Meat, Sacred Statuette, Seelah's wedding ring.
- **Skill buffs used out of combat:** Demonic Intimidation, Angelic Knowledge, Grand Owl of Wisdom.

Confirm each one by mechanism in slice 0. The audit then names them "kept unread", not gaps.

## Verification and delivery

- **Checks for every pull request** (from the remediation prompt):
  - a Release build with 0 warnings;
  - the unit tests (plus new ones) and the 27/21/3 script tests;
  - the ProfileAudit diff, with every changed line explained: ITEMS, ITEM-READING, the Fusion matrix and the summon detail;
  - the native harnesses at 98/14/10;
  - the SigDump diff;
  - a receipt, `docs/competence/ITEM_READING_<SLICE>_CHECKS.json`.
- **Package:** `test-builds/AI-Control-FACC-v0.6.0-dev-items<N>-<sha>-UMM-test.zip`, with its identity and sha256 files
  and a README entry. Replace an unplayed package rather than adding another.
- **Replay:** ToyBox can add items to a companion's inventory; put potions and scrolls in its quick slots. For each slice,
  list:
  - which item to give to whom;
  - the turn-based and real-time scenarios;
  - the log lines that show it working: decision rows naming the item, and `[Unused]` verdicts for the kept-unread ones;
  - what would count as a regression.
- **Documentation:**
  - a "Progress" section on this page, per slice;
  - a new `docs/TACTICAL_AI.md` section per behaviour change;
  - a short handover at the top of `CLAUDE.md`.

## Progress

### Slice 0: audit accuracy and the worklist (`3d03f3a`, `antigravity/item-reading-s0`, no gameplay change)

Offline `ProfileAudit` (`44,819` exports + `182` missing-only supplementary blueprints; `ITEM-READING` 4 checks, `0` failures) now evaluates usable items (`1,204`), equipment use powers (`202`), and feature-granted weapon powers (`1`) under the live item rule (`TacticalEngine.BuffQuality` with `isItem = true`), aligns with `MentalStat` and `BuffEnchantArmor`, removes the pre-`v0.3.70` teleport override, expands `AbilityVariants` and `AbilityShadowSpell` containers, separates null-ability `no combat action` items (`111`), confirms all `41` kept-unread items strictly by mechanism (`0` untracked items), and completes equipment triage.

| Group / corpus bucket | Baseline audit (`2fd808c`) | Slice 0 audit (`3d03f3a`) |
|---|---|---|
| Usable items (`1,204`) | `943` read, `100` guessed, `161` unread (incl. `111` null ability) | `969` read, `36` flat guess, `88` unread, `111` no combat action |
| Equipment use powers (`202`) | `183` read, `19` not read/guessed | `187` read, `6` flat guess, `6` worth `0`, `3` kept unread |
| Feature weapon power (`1`) | `0` read, `1` unread (`NaturesAgonyAbility`) | `0` read, `1` worth `0` (`S1-misread-attack`) |
| Worklist `S0-resolved` (`24`) | `18` stale guessed + `6` "not in exports" | `24` read (`0` flat guess, `0` worth `0`) |
| Worklist `S1-misread-attack` (`3`) | `1` guessed (`0.5`) + `2` worth `0` | `0` read, `0` flat guess, `3` worth `0` |
| Worklist `S1-drawback` (`2`) | `2` worth `0` | `0` read, `0` flat guess, `2` worth `0` |
| Worklist `S2-shadow` (`6`) | `5` scrolls + `1` equip `effect not understood` | `6` read via `AbilityShadowSpell` conversion expansion (live scroll-holder discovery & reality factor remain Slice 2a) |
| Worklist `S2-debuff` (`15`) | `14` debuffs (`0.25`) + `RovagugSpawnCloakItem` (was `S4`) | `0` read, `14` flat guess, `1` worth `0` |
| Worklist `S3-shape` (`23`) | `22` items + `StoicWolfLeathArmorItem` (was `S4`) | `0` read, `15` flat guess, `8` worth `0` |
| Worklist `S4-hit-crit-defence` (`34`) | `40` (before `6` equipment rows triaged out) | `0` read, `8` flat guess, `26` worth `0` |
| Worklist `later-resurrection` (`7`) | `6` + `BladeOfBloodKnightFalcionItem` (dead-target explosion) | `0` read, `0` flat guess, `7` worth `0` |
| Worklist `later-movement-exploration` (`15`) | `14` + `RoguesCompanionItem` (`ExpeditiousRetreat`) | `0` read, `5` flat guess, `10` worth `0` |
| Worklist `keep-unread` (`41`) | `38` + `RobeOfRunes` + `SignetOfHouseVespertilioItem` + `BardicheRodOfRazors` | `41` kept unread by mechanism (`0` read, `0` flat guess) |
| **Total worklist (`170`)** | `18` stale read, `8` missing, `42` in-play guesses | **`30` read (`S0-resolved` + `S2-shadow` containers), `42` flat guess, `57` worth `0`, `41` kept unread; `0` untracked** |

- **Receipt:** [ITEM_READING_S0_CHECKS.json](competence/ITEM_READING_S0_CHECKS.json).
- **Mod DLL / package:** zero changes to `Tactics/`, `Analysis/`, `UI/`, `Main.cs`, or `Info.json` (`0.6.0`); no UMM test package built.

### Slice 1: misread attack items and items with a drawback (`beac707`, `antigravity/item-reading-s1`, stacked on Draft PR `#138` `d06bc9b`)

Offline `ProfileAudit` (`44,819` exports + `182` supplementary blueprints; `ITEM-READING` `23` checks, `0` failures; `PERIODIC` `13` checks, `0` failures) and unit suite (`1,408` passed, including `8` tests in `ItemReadingSlice1Tests.cs`) verify Slice 1a–1e across both modes:
- `S1-misread-attack` (`3/3` read): `DecayingDaggerAbility` (`damage over time`), `NaturesAgonyAbility` (`damage over time`), `ParalyzingBombAbility` (`control Hard` with `SplashGatedEffectChance`).
- `S1-drawback` (`2/2` read): `PotionOfInvincibility` (`CompleteDamageImmunity` minus `Deactivated` Fort DC 35 `10d10` `NegativeEnergy`), `ScrollOfInstantRecovery` (Free `HealUnit(ToFullHP)` minus `Activated` Fort DC 35 `Level`d6 Untyped + permanent `Fatigued`).
- Secondary shared-reader resolutions: `TouchOfSlimeCast` (`ScrollOfTouchOfSlime`, `WandOfTouchOfSlime` in `S2-debuff` -> `damage over time`), `CausticEruption` (`damage, damage over time`), `RestoreUndead` (`heal`), `Revival` (`heal, cleanse, restore, dispel`), plus `11` mis-sided enemy AoEs (`OnlyAroundEnemies`).

| Group / corpus bucket | Slice 0 audit (`3d03f3a`) | Slice 1 audit (`beac707`) |
|---|---|---|
| Usable items (`1,204`) | `969` read, `36` flat guess, `50` worth `0`, `38` kept unread, `111` no combat action | `974` read, `34` flat guess, `47` worth `0`, `38` kept unread, `111` no combat action |
| Equipment use powers (`202`) | `187` read, `6` flat guess, `6` worth `0`, `3` kept unread | `188` read, `6` flat guess, `5` worth `0`, `3` kept unread |
| Feature weapon power (`1`) | `0` read, `1` worth `0` (`NaturesAgonyAbility`) | `1` read (`NaturesAgonyAbility`), `0` worth `0` |
| Worklist `S1-misread-attack` (`3`) | `0` read, `0` flat guess, `3` worth `0` | `3` read (`0` flat guess, `0` worth `0`) |
| Worklist `S1-drawback` (`2`) | `0` read, `0` flat guess, `2` worth `0` | `2` read (`0` flat guess, `0` worth `0`) |
| Worklist `S2-debuff` (`15`) | `0` read, `14` flat guess, `1` worth `0` | `2` read (`ScrollOfTouchOfSlime`, `WandOfTouchOfSlime`), `12` flat guess, `1` worth `0` |
| **Total worklist (`170`)** | **`30` read, `42` flat guess, `57` worth `0`, `41` kept unread** | **`37` read, `40` flat guess, `52` worth `0`, `41` kept unread; `0` untracked** |

- **Receipt:** [ITEM_READING_S1_CHECKS.json](competence/ITEM_READING_S1_CHECKS.json).
- **Design section:** [TACTICAL_AI.md](TACTICAL_AI.md) §254.
- **Archived test package:** `AI-Control-FACC-v0.6.0-dev-items1-beac707-UMM-test.zip` (`77674532-8ea5-4aa5-aeaf-a55288a54b98`, **unplayed**, replaced by `items2` in git history at `5cd673d`).

### Slice 2: shadow scroll conversion keys and guessed debuff readers (`b4f7a73`, `antigravity/item-reading-s2`, stacked on Draft PR `#139` `5cd673d`)

Offline `ProfileAudit` (`44,819` exports + `182` supplementary blueprints; `ITEM-READING` `46` checks, `0` failures; `CARRIERS` `29/0`; `PERIODIC` `13/0`) and unit suite (`1,415` passed, including `7` tests in `ItemReadingSlice2Tests.cs`) verify Slice 2a–2b across both modes:
- `S2-shadow` (`6/6` read): `ScrollOfShadowEvocation`, `ScrollOfShadowEvocationGreater`, `ScrollOfShadowConjuration`, `ScrollOfShadowConjurationGreater`, `ScrollOfShades`, and `DLC5_TangibleShadow`. `AbilityDiscovery.ConversionKey` adds shadow container blueprint GUID and `SourceItem.UniqueId` when `ShadowSpellSettings != null` so shadow scrolls and equipment stay separate options alongside `CombatMath.ShadowShare`, `OverrideDC`, and `AbilityCastRateUtils` charge tracking.
- `S2-debuff` (`15/15` read; `2` `TouchOfSlime` items resolved in Slice 1b + `13` resolved in Slice 2b): `Briar`, `RovagugSpawnCloakItem`, `ScrollOfCloudkill`, `ScrollOfFaerieFire`, `ScrollOfFester`, `ScrollOfFesterMass`, `ScrollOfGlitterdust`, `ScrollOfJoltingPortent`, `ScrollOfResonatingWord`, `ScrollOfSymbolOfRevelation`, `WandOfGlitterdust`, `WandOfInstantEnemyCL13`, `WandOfSymbolOfRevelation`.
- Secondary shared-reader resolutions in `report.txt`: `DLC5_CloudkillTrap` (`damage over time`), `FoxfireAbility` (`concealment removal (reveal)`), `StarbowAbility` (`damage, concealment removal (reveal)`), and `RobeOfMephistophelesAbility` (`attack-nearest redirect`); `CR16_ZombieLordFighter_Ranger_SarkorianLevel16_Juju`'s `InstantEnemy` moves to `valued: favored-enemy mark` in `summon_kits.txt`.

| Group / corpus bucket | Slice 1 audit (`beac707`) | Slice 2 audit (`b4f7a73`) |
|---|---|---|
| Usable items (`1,204`) | `974` read, `34` flat guess, `47` worth `0`, `38` kept unread, `111` no combat action | `986` read, `22` flat guess, `47` worth `0`, `38` kept unread, `111` no combat action |
| Equipment use powers (`202`) | `188` read, `6` flat guess, `5` worth `0`, `3` kept unread | `189` read, `6` flat guess, `4` worth `0`, `3` kept unread |
| Feature weapon power (`1`) | `1` read (`NaturesAgonyAbility`) | `1` read (`NaturesAgonyAbility`) |
| Worklist `S2-shadow` (`6`) | `6` read via container expansion | `6` read (live `ConversionKey` uniqueness + container expansion) |
| Worklist `S2-debuff` (`15`) | `2` read (`TouchOfSlime`), `12` flat guess, `1` worth `0` | `15` read (`0` flat guess, `0` worth `0`) |
| **Total worklist (`170`)** | **`37` read, `40` flat guess, `52` worth `0`, `41` kept unread** | **`50` read, `28` flat guess, `51` worth `0`, `41` kept unread; `0` untracked** |

- **Receipt:** [ITEM_READING_S2_CHECKS.json](competence/ITEM_READING_S2_CHECKS.json).
- **Design section:** [TACTICAL_AI.md](TACTICAL_AI.md) §255.
- **Test package (`unplayed`):** `test-builds/AI-Control-FACC-v0.6.0-dev-items2-b4f7a73-UMM-test.zip`, MVID `bced2d6d-bc56-4b43-a1e1-247be01475fa`, UMM `0.6.0`.

### Slice 3: shape-changing forms, animal aspects, and movement speed (`95af5e1`, `antigravity/item-reading-s3`, stacked on Draft PR `#144` `9f60027`)

Offline `ProfileAudit` (`44,820` loaded + supplementary fixtures; `ITEM-READING` `56` checks, `0` failures; `SHIFTER` `48/0`; `SHIFTER-FORMS` `21/0`; `FORM-REFERENCE` `14/0`; `BUFF-CONTEXT` `39/0`, `0` bytes warm) and unit suite (`1,547` passed, including `ItemReadingSlice3Tests.cs`) verify Slice 3 across both modes:
- `S3-shape` (`23/23` read, `0` flat guess, `0` worth `0`): `ShifterFormProjection.Supports` / `CombatMath.ShifterFormDamage` / `TacticalEngine.AppraiseShifterForm` handle general `Polymorph` forms (`AllowDamageTransfer == false`, `MainHand`/`OffHand` natural weapons, ally targets without calling `.FirstOrDefault()` and preserving `off.Caster` refusal); `Analysis/BuffParts.cs` reads `PolymorphBonuses` (`MasterShapeshifter` stat parts gated in `AppraiseParts` & `BuffContext`), `WeaponCategoryAttackBonus`, and positive `BuffMovementSpeed` for all `AnimalAspect*`, `AspectOfTheStag`, `AnimalShapes`, `BeastShapeI–IV`, `Polymorph*`, `Shapechange*`, and `Artifact_TigerArmorItem`.
- `later-movement-exploration` (`5` read, `0` flat guess, `10` worth `0`): `RoguesCompanionItem`, `ScrollOfExpeditiousRetreat`, `WandOfExpeditiousRetreat`, `ScrollOfLongstrider`, and `ScrollOfLongstriderGreater` resolve cleanly via `BuffPartKind.MovementSpeed` + `ItemReadingRules.MovementSpeedValue` (ranged or already-in-reach recipients get `0f`; negative slows stay unread).

| Group / corpus bucket | Slice 2 audit (`b4f7a73`) | Slice 3 audit (`95af5e1`) |
|---|---|---|
| Usable items (`1,204`) | `986` read, `22` flat guess, `47` worth `0`, `38` kept unread, `111` no combat action | `1,011` read, `5` flat guess, `39` worth `0`, `38` kept unread, `111` no combat action |
| Equipment use powers (`202`) | `189` read, `6` flat guess, `4` worth `0`, `3` kept unread | `192` read, `3` flat guess, `4` worth `0`, `3` kept unread |
| Feature weapon power (`1`) | `1` read (`NaturesAgonyAbility`) | `1` read (`NaturesAgonyAbility`) |
| Worklist `S3-shape` (`23`) | `0` read, `15` flat guess, `8` worth `0` | `23` read (`0` flat guess, `0` worth `0`) |
| Worklist `later-movement-exploration` (`15`) | `0` read, `5` flat guess, `10` worth `0` | `5` read (`0` flat guess, `10` worth `0`) |
| **Total worklist (`170`)** | **`50` read, `28` flat guess, `51` worth `0`, `41` kept unread** | **`78` read, `8` flat guess, `43` worth `0`, `41` kept unread; `0` untracked** |

- **Receipt:** [ITEM_READING_S3_CHECKS.json](competence/ITEM_READING_S3_CHECKS.json).
- **Design section:** [TACTICAL_AI.md](TACTICAL_AI.md) §263.
- **Package:** None for Slice 3 (`Info.json` stays `0.7.0`; Slice 4b packages the combined Milestone 2 `v0.7.50` test archive).

### Slice 4a: hit/crit upgrades, retaliation, Nimbus, Bestow Grace, Tangled Knot, Ring of Foe Focus, and fact-gated defences (`fd07972`, `antigravity/item-reading-s4a`, stacked on Draft PR `#145` `a872e94`)

Offline `ProfileAudit` (`44,820` loaded + supplementary fixtures; `ITEM-READING` `61` checks, `0` failures; `BUFF-CONTEXT` `39/0`, `0` bytes warm; `fusion.diff = 0`; `summon_kits.diff = 0`) and unit suite (`1,552` passed, including `5` new tests in `ItemReadingSlice4aTests.cs`) verify Slice 4a across both modes:
- `S4-hit-crit-defence` (`17` read, `2` flat guess, `15` worth `0`): `DisruptingWeapon` (`Potion`/`Scroll`), `VeilOfPositiveEnergy`, `VeilOfHeaven`, `KnightsEmblemSunsetShortswordItem`, `SharpRazor`, `SwiftDeath` (max across range-filtered `AttackTypeCriticalMultiplierIncrease`, never 4x summed), `ShieldOfDawn` (`Potion`/`Scroll`), `VampiricShadowShield` (`x2`), `SacredNimbus`/`WhiteWindsCloakItem`, `ProfaneNimbus`, `BestowGrace`, `StrandOfTheTangledKnot`, and `RingOfFoeFocusItem` (runtime already valued via `CasterMarkOf`; `Audit` aligned via `GetCasterSideMarkBuffs`).
- Only `2` flat guesses remain across the entire 1,407-item corpus (`GogglesOfPureSightItem` and `ScrollOfNaturalRythm`, scheduled for Slice 4b).

| Group / corpus bucket | Slice 3 audit (`95af5e1`) | Slice 4a audit (`fd07972`) |
|---|---|---|
| Usable items (`1,204`) | `1,011` read, `5` flat guess, `39` worth `0`, `38` kept unread, `111` no combat action | `1,025` read, `1` flat guess, `29` worth `0`, `38` kept unread, `111` no combat action |
| Equipment use powers (`202`) | `192` read, `3` flat guess, `4` worth `0`, `3` kept unread | `195` read, `1` flat guess, `3` worth `0`, `3` kept unread |
| Feature weapon power (`1`) | `1` read (`NaturesAgonyAbility`) | `1` read (`NaturesAgonyAbility`) |
| Worklist `S4-hit-crit-defence` (`34`) | `0` read, `8` flat guess, `26` worth `0` | `17` read, `2` flat guess, `15` worth `0` |
| **Total worklist (`170`)** | **`78` read, `8` flat guess, `43` worth `0`, `41` kept unread** | **`95` read, `2` flat guess, `32` worth `0`, `41` kept unread; `0` untracked** |

- **Receipt:** [ITEM_READING_S4A_CHECKS.json](competence/ITEM_READING_S4A_CHECKS.json).
- **Design section:** [TACTICAL_AI.md](TACTICAL_AI.md) §264.
- **Package:** None for Slice 4a (`Info.json` stays `0.7.0`; Slice 4b packages the combined Milestone 2 `v0.7.50` test archive).

### Slice 4b: offensive procs, granted traps, AoO/armor/sneak/dispel/metamagic/summon buffs, opt-in combat resurrection, and `0` flat guesses (`65506c9`, `antigravity/item-reading-s4b`, stacked on Draft PR `#146` `0d505b6`)

Offline `ProfileAudit` (`44,820` loaded + supplementary fixtures; `ITEM-READING` `61` checks, `0` failures; `BUFF-CONTEXT` `39/0`, `0` bytes warm; `DRAIN ok`; `DAMAGE-CONTEXT ok`; `fusion.diff = 0`; `summon_kits.diff = 80`) and unit suite (`1,558` passed, including `+6` tests across `ItemReadingSlice4bTests.cs` and `ResurrectionRulesTests.cs` with `0`-byte warm allocation checks) verify Slice 4b and Milestone 2 completion across both combat modes:
- `S4-hit-crit-defence` (`33` read, **`0` flat guess**, `1` intentional worth `0` — `ScrollOfResourcefulRageItem`): resolves all remaining `16` readable items (`GogglesOfPureSightItem` + `LawDomain`/`TrickFate`/`ZoneOfPredetermination`/`EdictOfPredetermination`/`AeonPowerOfLawGazeAbility` `GuaranteedDispel`, `ScrollOfNaturalRythm` `CumulativeHitDamage`, `Scroll/WandOfHurricaneBow` `WeaponDiceUp`, `ScrollOfBombersEye` `Attack` Insight, `ScrollOfTargetedBombAdmixture` `BombIntDamage`, `ScrollOfCaveFangsStalactites/Stalagmites` `GrantedTrapAbility`, `SecretIngredientItem` `ConsumableMetamagic`, `DLC5_MinorNightglassItem` `SummonInfusion`, `PotionOfLifeKiss` `DeathSaveNet`, `PotionOfThirdEye` `MissStackAttack`, `ScrollOfGrace` `AoOImmunity`, `ScrollOfEffortlessArmor` `ArmorSpeedImmunity`, and `Scroll/WandOfSenseVitals` `SneakAttack`).
- `later-resurrection` (`5` read, `0` flat guess, `2` worth `0`): adds `ModSettings.UseResurrectionItems` (default `false`, EN/KO toggle under Consumables with `UiScale`) and `ResurrectionRules`'s 7 tactical gates for `TerendelevScaleItem`, `PotionOfRaiseDead`, `ScrollOfRaiseDead`, `ScrollOfRaiseAnimalCompanion`, and `ScrollOfResurrection`; permanently withholds `SarenraeLifeSourceScalemailItem` (`BuffKillsOnDeactivate`) and `BladeOfBloodKnightFalcionItem` (`worth 0`).
- **Flat guesses across all `1,407` usable/equipment/feature items:** **`28` → `0`**.

| Group / corpus bucket | Slice 4a audit (`fd07972`) | Slice 4b / Milestone 2 audit (`65506c9`) |
|---|---|---|
| Usable items (`1,204`) | `1,025` read, `1` flat guess, `29` worth `0`, `38` kept unread, `111` no combat action | `1,045` read, **`0` flat guess**, `10` worth `0`, `38` kept unread, `111` no combat action |
| Equipment use powers (`202`) | `195` read, `1` flat guess, `3` worth `0`, `3` kept unread | `196` read, **`0` flat guess**, `3` worth `0`, `3` kept unread |
| Feature weapon power (`1`) | `1` read (`NaturesAgonyAbility`) | `1` read (`NaturesAgonyAbility`) |
| Worklist `S4-hit-crit-defence` (`34`) | `17` read, `2` flat guess, `15` worth `0` | `33` read, **`0` flat guess**, `1` worth `0` (`ScrollOfResourcefulRageItem`) |
| Worklist `later-resurrection` (`7`) | `0` read, `0` flat guess, `7` worth `0` | `5` read, `0` flat guess, `2` worth `0` (`SarenraeLifeSourceScalemailItem`, `BladeOfBloodKnightFalcionItem`) |
| **Total worklist (`170`)** | **`95` read, `2` flat guess, `32` worth `0`, `41` kept unread** | **`116` read, `0` flat guess, `13` worth `0`, `41` kept unread; `0` untracked** |

- **Receipt:** [ITEM_READING_S4B_CHECKS.json](competence/ITEM_READING_S4B_CHECKS.json).
- **Design section:** [TACTICAL_AI.md](TACTICAL_AI.md) §265.
- **Combined Milestone 2 test package (`unplayed`):** `test-builds/AI-Control-FACC-v0.7.50-dev-items3-65506c9-UMM-test.zip` (`Info.json` bumped `0.7.0` → `0.7.50`, MVID `ee9b8ef7-f46e-4c27-bf5d-959ca0e2bbe1`, ZIP SHA-256 `2eec4594c2891db82a071314058dfdb1390cb5306db13931cb433e9403443c06`).

## Method changes

(Antigravity records its deviations from this plan here, each with its reason.)

1. **Slice 0 item 5 (`S0-triage-missing-data`, 8 abilities) needed zero BubblePrints supplement fixtures:**
   - **Why:** Querying the author's blueprint exports showed that 7 of the 8 abilities (`DispelMagic`, `ProtectionFromEnergy`, `CreateUndeadBase`, `ProtectionFromChaosEvilCommunal`, `TidalSurge`, `DimensionDoorBase`, `SignetOfHouseVespertilioAbilityBase`) were already present in the exports; they only appeared "not in exports" in the offline join against `report.txt` because `Audit.Run` (`Audit.cs:65`) skips `HasVariants` parents. Expanding `AbilityVariants` in `ItemsCheck`/`ItemReadingCheck` resolved all 7 (`6` read into `S0-resolved`, `SignetOfHouseVespertilioItem`'s 11 pure skill-buff variants -> `keep-unread`).
   - Querying the full 236,660-record BubblePrints stock database (`tools/BubblePrintsData/.local/blueprints_raw_2.7.0x_0.binz`) via `BubblePrintsReader.dll` for the 8th item's GUID (`9e57bbe2a8d9cc84086b15f6355346e2`, referenced by `BardicheRodOfRazors`) returned `0` records (`"missing": ["9e57bbe2a8d9cc84086b15f6355346e2"]`), confirming its Kingmaker-era `"алебарда Ироветти"` ability does not exist in WotR 2.7.0x (`Ability == null` at runtime -> `keep-unread` / dangling missing ability ref).
2. **Removed stale pre-`v0.3.70` item-teleport override in `tools/ProfileAudit/ItemsCheck.cs:38`:**
   - **Why:** `ItemsCheck` still hardcoded `"nothing: item teleport approach unsupported"` whenever `TeleportDelivery != null`, even though `TacticalEngine.Teleport.cs:54-64` (`TeleportGate`, `v0.3.70` P3) supports item teleports (`Evading Steps` / `WandOfDimensionDoor`). Removing the override resolves `WandOfDimensionDoor` accurately.
3. **Aligned `Audit.ClassifyToggle` (`Audit.cs:182`) alongside `Audit.BuffVerdict` (`Audit.cs:372`):**
   - **Why:** `TacticalEngine.Buffs.cs:1457` uses `HasReadableParts` for toggles as well (`ForbidsSpells` is the only excluded part kind). Aligning `ClassifyToggle` keeps toggle auditing consistent with the engine without introducing extra toggle-report churn on current exports.
4. **Slice 0 item 7 equipment triage out of `S4-hit-crit-defence` (`40` -> `34`):**
   - `RobeOfRunes` (`AbilityRestoreSpellSlot`) -> `keep-unread` (`38` -> `41` with `SignetOfHouseVespertilioItem` and `BardicheRodOfRazors`).
   - `DLC5_TangibleShadow` (`ShadowEvocation`, `AbilityShadowSpell`) -> `S2-shadow` (`5` -> `6`).
   - `StoicWolfLeathArmorItem` (`BeastShapeI`) -> `S3-shape` (`22` -> `23`).
   - `RoguesCompanionItem` (`ExpeditiousRetreat`) -> `later-movement-exploration` (`14` -> `15`).
   - `BladeOfBloodKnightFalcionItem` (`RuinsRaidGalluBlastCorpseAbility`, corpse explosion) -> `later-resurrection` (`6` -> `7`, dead-target selection group).
   - `RovagugSpawnCloakItem` (`RovagugSpawnCloakCorruptAbility`, `100 ft` `TargetType.Any` Will-or-control `ContextActionRandomize`) -> `S2-debuff` (`14` -> `15`, randomized control alongside `Briar`).
   - Retained in `S4-hit-crit-defence`: `GogglesOfPureSightItem`, `KnightsEmblemSunsetShortswordItem`, `RingOfFoeFocusItem`, `WhiteWindsCloakItem`.
5. **No UMM test package built for Slice 0:**
   - **Why:** Slice 0 is audit- and documentation-only (`tools/ProfileAudit/`, `docs/`); the compiled mod DLL (`7bf5fe57-9016-4600-a47a-108e0697150b`) and `Info.json` (`0.6.0`) have zero source changes relative to `2fd808c` (the SDK/compiler metadata difference reflects the current VM toolchain vs review4's build). Gameplay packages start with Slice 1.
6. **`DecayingDaggerBuff` deals `1d4` Constitution `AbilityDamage` (`m_Type = AbilityDamage`), not Fire HP damage, and `SufferFromHealing` stays out of `Analysis/BuffParts.cs`:**
   - **Why:** Inspecting `DecayingDaggerBuff.jbp` (`c02cf40a76e60c34aae11492aae6d9a2`) showed `m_Type = AbilityDamage`, `AbilityType = Constitution` (its `"Energy": "Fire"` field is ignored by the game), which `CombatMath.Carriers` already prices via `DrainEquivalent`. Adding `SufferFromHealing` to `CombatMath.Carriers.ReadCarrier` (`hinders`) rather than `Analysis/BuffParts.cs` lets `DecayingDaggerBuff` classify as `CarrierKind.Damage` while leaving `SufferFromHealing` unnamed in buff-part appraisals so enemy penalties are never confused with ally buff value.
7. **`InstanRecoveryDamageBuff` deals `(CasterProperty Level)d6` Untyped damage, not Fire damage:**
   - **Why:** Inspecting `InstanRecoveryDamageBuff.jbp` (`a4eb6d7ae2a94300b72071032d5debf4`) and `DamageTypeDescription.CreateDamage` IL confirmed `Type = Untyped` ignores `Energy = Fire`. Evaluating through `CombatMath.AfterTargetReduction` avoids erroneously discounting the self-damage by Fire Resistance.
8. **Separate `ActionSaves` (`SavingThrowType.Unknown` root) and `StickyTouch.TouchDeliveryAbility` inheritance resolve `TouchOfSlimeCast` and `CausticEruption` in Slice 1b:**
   - **Why:** Instead of feeding action-level `ContextActionSavingThrow` nodes under `SavingThrowType.Unknown` into `NestedSaves` (which control/kill scoring multiplies after `profile.Save`), `AbilityProfile` stores them in a dedicated `ActionSaves` dictionary (`TryActionSave` / `CombatMath.ActionSaveFactor`), and enables fixed `Simple` custom DCs (e.g. `NaturesAgonyAbility` Will DC `23`) on non-fusion nested/action saves (`HasReadableSaveDC`). Including `StickyTouch.TouchDeliveryAbility` in `primaryRun` and pricing `nestedOnly` carriers resolves `TouchOfSlimeCast` (`ScrollOfTouchOfSlime`, `WandOfTouchOfSlime` from `S2-debuff`, anticipated in §2b) and `CausticEruption` as `damage over time` without touching `Fusion`.
9. **`ParalyzingBombAbility` splash attack gate verified against `AbilityExecutionProcess.ApplyEffect` IL (`SplashGatedEffectChance`):**
   - **Why:** Native IL confirms that one attack roll against the clicked target gates `AbilityTargetsAround` splash recipients (`ApplyEffect` skips to `AbilityEffectMiss` only when that component exists). `SplashGatedEffectChance` uses `SpellAttackHitChance(caster, aimedTarget, ability)` for non-aimed splash recipients only when `!profile.HasMissEffect`, preserving Alchemist bombs unchanged.
10. **`HealUnit(ToFullHP, AbilityTargetUnit)` calls `RuleHealDamage` directly and resolves `RestoreUndead` and `Revival` alongside `InstantRecovery`:**
    - **Why:** `HealUnit.RunAction` IL triggers `RuleHealDamage` directly on `Target.Damage` with no positive-energy restriction against undead. Updating `HealsRecipient` (`TacticalEngine.Handoff.cs`) and the heal scoring loop (`TacticalEngine.cs`) with `directUnitHeal` handles both living and undead recipients safely (`3/3` export scan: `InstantRecovery`, `Revival`, `RestoreUndead`).
11. **Guarded post-buff drawbacks (`Conditional`) skipped and non-permanent post-fight Fatigue separated in `DrawbackPlanOf` / `CasterDrawbackCost`:**
    - **Why:** Scanning all exported buffs showed `StandartRageBuff` / `BloodragerStandartRageBuff` place their post-rage penalties under `Conditional`, so stopping `WalkDrawbacks` at `Conditional` preserves Rage's dedicated rules. Passing `duration` into `DeactivatedDrawbackCost` skips temporary `Deactivated` Fatigue when the buff outlasts combat (e.g. `RageshaperDevastatingFormBuff`), `DrawbackItemRules.FatigueCost` adds `bool permanent = true`, and `ScoreAbility` passes `skipDeactivated: casterBuffsAppraised` into `CasterDrawbackCost` so modelled `CasterBuffs` never double-pay `Deactivated` costs.
12. **`ContextActionKill` in `CarrierDamageList` gated on `inHitDice` + `plan.Round != null` (`CloudkillBuff`), keeping `DisintegrateBuff` / `KillsOnStart` buffs untouched:**
    - **Why:** `DisintegrateBuff` (`Activated -> ContextActionKill`, guarded on the cast by `ContextConditionCompareTargetHP < 0`) and other `KillsOnStart` buffs are handled by `CombatMath.PermanentDeath` and `AbilityProfile.KillsOnStart`. Allowing bare `ContextActionKill` anywhere in `CarrierDamageList` pulled `DisintegrateBuff` (+14 other kill buffs) into `CarrierKind.Damage`; scoping `ContextActionKill` strictly inside `IsHitDiceChecker` branches paired with a non-empty `NewRound` periodic damage list (`CloudkillBuff` HD <= 3 kill / HD <= 6 Fort-or-kill) leaves `Disintegrate` and all `KillsOnStart` buffs unchanged.
13. **`TryFavoredEnemyMarkWorth` and `Audit` restrict empty-buff favored-enemy inspection to `AbilityType.Spell` (`!p.DealsDamage && p.Heals.Count == 0`):**
    - **Why:** In Wrath, `BlueprintAbility.IsSpell` returns `true` for `AbilityType.SpellLike`, so checking `IsSpell` alone misclassified `BloodlineCelestialHeavenlyFireAbility` (`SpellLike`, deals damage + heals + applies empty 24h cooldown buff) and risks non-Ranger empty-buff class abilities (`HuntersSurpriseAbility`, `ImminentAttackAbility`). Restricting favored-enemy empty-buff detection to `AbilityType.Spell` keeps `InstantEnemy` / `WandOfInstantEnemyCL13` handled accurately with zero collateral change to bloodline SLAs or class talents.
14. **`CloudkillBuff`, `ResonatingWordBuff`, and `JoltingPortentBuff` blueprints required three native-contract adjustments inside `CombatMath.Carriers`:**
    - **Why:** Export inspection showed (a) `CloudkillBuff` and `ResonatingWordBuff` place `ContextActionDealDamage(HalfIfSaved = true)` directly inside `ContextActionSavingThrow.Actions.Actions` without a wrapping `ContextActionConditionalSaved`; (b) `JoltingPortent` uses `ContextCalculateSharedValue` for `AddOffensiveActionTrigger` DC and damage bonus (`CustomDC`/`BonusValue` `ValueShared`) plus a harmless `ToCaster` bookkeeping buff in `Activated` (`CasterBookkeepingOnly`); and (c) `OnceARoundDamage` had only supported `has.Not == true`, whereas `JoltingPortentBuff` guards its 1-round cooldown buff with `!has.Not` (`IfFalse`). Supporting `Shared` values on carriers (`SharedCarrierValue` via `AbilityProfile.SharedValueRange`), direct `HalfIfSaved`, and both `OnceARoundDamage` polarity shapes handles all three cleanly without duplicating `Fusion`'s reader (`IsPureLinearCarrier` preserves `ReadPeriodicTick` for linear carriers).
15. **Reveal-only enemy utility (`OnlyRevealUtility`), `ActivatedControl`, and `BuffHasAttackNearestOnly` stay out of `BuffParts.cs` appraisals and preserve `GamekeeperOfTheFirstWorldBuff` / `SongOfDiscordGreater` / `Cloudkill_VordakaiTombTrap`:**
    - **Why:** `FaerieFire` and `SymbolOfRevelation` share `FaerieFireBuff` (`DoNotBenefitFromConcealment` + Stealth penalty + invisibility immunity, zero penalties or control), whereas `GlitterdustBuff` combines blindness control with conceal removal (`ActivatedControl` runs first so `Glitterdust` does not double-count `RevealCombatGain`) and `GamekeeperOfTheFirstWorldBuff` keeps its `AC -4` debuff reading. `BriarAbility` (`ContextActionRandomize` + `SongOfDiscordEnragedBuff`) and `RovagugSpawnCloakCorruptAbility` (`AbilityTargetsAround(100, Any)` `ContextActionRandomize`) share the non-area, non-fusion `RandomizedOutcomes` reader (with `CanReachOtherTargets` keeping the 3 `keep-unread` self-only randomizers at `0`); `SongOfDiscordGreater` has stat penalties read before `AttackNearestOnly`; and `Cloudkill_VordakaiTombTrap` uses its own non-standard trap area buff rather than `CloudkillBuff`.
16. **Milestone 2 (`v0.7.50`) Slice 3 resolves `later-movement-exploration` positive `BuffMovementSpeed` items (`5` items) alongside `S3-shape` (`23` items), and routes all `Polymorph` buffs cleanly through `AppraiseShifterForm`:**
    - **Why:** Resolving positive `BuffMovementSpeed` (ignoring negative slows and skipping ranged or already-in-reach targets) alongside `S3-shape` (`Polymorph`, `PolymorphBonuses` Master Shapeshifter gating, and `WeaponCategoryAttackBonus`) reduces flat guesses from `28` to `8` in one clean slice (`5` `ExpeditiousRetreat`/`Longstrider` items share `BuffMovementSpeed` with `AspectOfTheStag`/`AnimalAspectRaptor`), and aligns `Audit.BuffVerdict` 1:1 with `TacticalEngine.AppraiseBuff` for `Polymorph` abilities (preserving the `SHIFTER-REFERENCE` no-`.FirstOrDefault()` and `BUFF-CONTEXT` 0-byte invariants). Packaging is consolidated into a single Milestone 2 `v0.7.50` test archive at the end of Slice 4b under explicit author authorization (`Info.json` stays `0.7.0` in Slices 3 and 4a).
17. **Milestone 2 Slice 4a splits `S4-hit-crit-defence` into 4a (`17` items, `8 -> 2` flat guesses) + 4b (`16` read + `1` worth `0`, `2 -> 0`), handles unloaded offline `CheckedFact` references safely, and aligns `RingOfFoeFocus` in `Audit.cs`:**
    - **Why:** Splitting `S4-hit-crit-defence` keeps Slice 4a focused on fact-gated AC/save bonuses, weapon enchantments (`KnightsEmblem`, `DisruptingWeapon`), crit threat/multiplier upgrades, melee retaliation, Nimbus damage divisor, `BestowGrace`, `StrandOfTheTangledKnot`, and `RingOfFoeFocus`. Because `UndeadType` (`734a29...`) is absent from the offline 44,820-blueprint dump (while present at runtime), `ACBonusAgainstFactOwner*` and `SavingThrowBonusAgainstFact*` keep reading cleanly as `Conditional = true` when `CheckedFact == null` instead of dropping to `Unread` (with `Bonus`/`Value > 0` keeping negative `ShadowbloodAddictionDebuff` `-4` unread). `Audit.cs` indexes `ACBonusAgainstBuffOwner` (`GetCasterSideMarkBuffs`) to mirror `TacticalEngine.CasterMarkOf` accurately.
18. **Milestone 2 Slice 4b completes `28` → `0` flat guesses, adds opt-in `ModSettings.UseResurrectionItems` 7-gate triage, keeps `ScrollOfResourcefulRageItem` at `worth 0`, and ships combined `v0.7.50` package:**
    - **Why:** Pure resurrection detection (`AbilityProfile.IsResurrection`) requires `ContextActionResurrect` paired with `AbilityTargetIsDeadCompanion` or `AbilityCanTargetDead` and `!Dispels && !RemovesAnything && Heals.Count == 0`, and strips non-HP `EnergyDrain` negative levels from `Damage` on pure resurrection so `RaiseDead` is not misclassified as an offensive attack (moving `RaiseDead` cleanly out of `NEVER OFFERED` and `DRAIN`/`DAMAGE-CONTEXT`) while keeping `BreakEnchantment`, `StoneToFlesh`, and `TrueForm` at `IsResurrection = false`. Per author confirmation, `ModSettings.UseResurrectionItems` defaults to `false` under Consumables and enforces `ResurrectionRules`'s 7 gates (hard fight, key member, caster safety + living-ally triage, follow-up heal feasibility for partial-HP revives, pet-only constraint, plus permanent refusal of `Deactivated -> ContextActionKill` traps like `SarenraeLifeSourceScalemailAbility`). `IncreaseResourceAmount` (`ScrollOfResourcefulRageItem`) is intentionally kept unread (`worth 0`) because refueling a narrow class rage pool via consumable adds more complexity than tactical value. `Info.json` is bumped `0.7.0` → `0.7.50` under standing author authorization and packaged into the combined Milestone 2 test archive `test-builds/AI-Control-FACC-v0.7.50-dev-items3-65506c9-UMM-test.zip`.

