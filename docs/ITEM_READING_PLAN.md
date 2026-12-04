# Item reading programme: read the real effects of unread items

**For:** Antigravity. **From:** Claude, at the author's request (4 December 2026). **Status:** plan; nothing implemented.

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

## Method changes

(Antigravity records its deviations from this plan here, each with its reason.)
