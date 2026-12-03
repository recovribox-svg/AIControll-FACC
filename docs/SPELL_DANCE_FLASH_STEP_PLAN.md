# Spell Dance and Flash Step (3 December 2026, Claude)

Two teleports the v0.5.50 review left unread (see [V0550_PLAYTEST_REVIEW.md](V0550_PLAYTEST_REVIEW.md) §2.1):

- the Spell Dancer Magus's Spell Dance;
- the Stormwalker Ranger's Flash Step.

This page started as the plan, at the author's request. At the author's request both are now **implemented in the v0.5.80
test build** (§2 and §3; not played). §1 answers whether the teleport fixes reach summons.

All facts below come from the game's blueprints, read from the author's exports, and the decompiled game code. Both combat
modes; the existing teleport landing and safety checks are kept.

## 1. Do the teleport fixes reach summons?

Yes. A summon that AI Control drives decides through the same engine as a companion: `TacticalEngine.Decide`, the same
teleport gate, landing check and escape pricing. What each fix means for summons:

| Fix | For summons |
|---|---|
| Escape teleports no longer pay twice for the main action | Applies to every summon with a teleport aimed at a point: the Derakni's Hell Dimension Door, a special Babau's Teleport, Aslynn's children's Dimension Door, the Wizard's Dimensional Steps, the Shadow Monk clone's Abundant Step. The Vrock's Greater Teleport and the Omox's Liquid Leap aim only at an enemy, so they are used to close in, not to escape. |
| [Unused] keeps 128 abilities; coverage lists teleports as understood | Applies: both report on every unit the engine decides for, summons included. |
| Shrouded Step, Dimensional Slide, Demonic Charge | No summon in the game data has them. Demonic Charge is a player mythic ability; the NPC copies put a buff on their target and stay unread. |
| Death Knight cap, summon pool | Applies to whoever casts the summon. Summons a summon casts are not driven. |
| Easy-fight restraint on daily uses | **Corrected for summons** (`c2d8d60`). |

On the last row: a summon's spell slots and uses per day vanish when it is dismissed and never return with a rest, so
there is no later fight to keep them for. The v0.5.50 review had widened the restraint to every daily-use ability a summon
has. Its slots, daily uses, its own summons and its teleports now take no restraint (`ResourcesEndWithUnit`).

## 2. Spell Dance (Spell Dancer Magus)

### 2.1 How the game does it

- **Spell Dance** (`SpellDanceAbility`):
  - Swift action, personal, from Magus level 1.
  - It costs **one Arcane Pool point**: the same pool as Arcane Weapon and Spell Recall.
  - It puts `SpellDanceMainBuff` on the Magus for 1 minute:
    - +10 to +50 ft speed;
    - +2 to +8 AC against attacks of opportunity (both by level);
    - when it starts, one choice buff for each dance talent the Magus has (children of the main buff, same duration).
    - The main buff names a fifth choice buff (`b4009a90…`) behind a fifth talent; neither exists in the game data, so that
      branch applies nothing.
- **The choices.** Each choice buff only grants one swift ability:

  | Talent (level) | Choice buff | Ability it grants |
  |---|---|---|
  | Blur (5) | `SpellDanceAbilityBlurBuff` | Blur on itself (20 % concealment) |
  | Haste (5) | `SpellDanceAbilityHasteBuff` | Haste on itself, or ends a Slow on it |
  | Dimension Door (9) | `SpellDanceAbilityDoorBuff` | `SpellDanceDimensionDoorCasterOnly`: long range, swift, caster only, ignores sight |
  | Freedom of Movement (13) | `SpellDanceAbilityFreedomBuff` | Freedom of Movement on itself |

- **One choice per dance.** Each choice ability, when used, removes all four choice buffs from the caster. The speed and AC
  buff stays. Using one choice gives up the others for the rest of this dance.
- **The game's rule for the AC:** `ACBonusAgainstAttackOfOpportunity` adds its bonus only to an attack of opportunity with a
  weapon (`RuleAttackWithWeapon.IsAttackOfOpportunity`), untyped.

### 2.2 What the mod does now

1. **Reader** (`AbilityProfile.Choices.cs`), by structure, never by name:
   - A *choice buff* is a buff whose every component is `AddFacts` of abilities.
   - A *choice ability* removes at least two choice buffs from its caster, one of which grants it: `ConsumesChoices`.
   - The dance is an ability whose buff hands out choice buffs behind talents when it starts: `GrantsChoices`,
     `ChoiceCarrier`.
   - The Door's only action is ending the choices (`OnlyEndsChoices`), so the teleport reader now accepts it: it is used to
     approach, to reach a casting spot and to escape, like Dimension Door.
2. **Choice price** (`TacticalEngine.PriceChoiceSets`, after every candidate exists, `SpellDanceRules.Charge`):
   - A choice is charged the most any **other** held choice would still be worth in a later round of this dance: its best
     value this decision times (R − 1) / R, where R is the smaller of the dance's rounds left and the fight's expected
     rounds. 0 when R ≤ 1.
   - **Changed from the plan:** the plan also charged the choice's own later use. A choice used now moves that use, it does
     not lose it, and with the engine's 2-point bar for swift actions a lone Haste would have been held back round after
     round until late in the dance. A lone choice now pays nothing, so a Spell Dancer with one talent uses it as before.
   - The other choices' values *now* are not charged: they compete in the same decision. With the Door worth 40 and Haste
     30, the Door pays 27 (Haste later) and Haste pays 36 (the Door later): the Door wins, and Haste wins whenever no escape
     is needed (the Door is then worth 0 and charges nothing).
   - The decision line names it: `(ends the dance's other choices -N)`.
3. **The dance itself** (`AddSpellDanceCandidates`, `SpellDanceRules.OptionValue`):
   - Worth the best choice the unit's talents unlock, usable from the next round (one swift action a round): × (R − 1) / R.
   - Each choice is valued as if granted: its buff on the unit by the shared buff appraisal (`AppraiseBuff`). The Door is
     worth nothing in advance: an escape cannot be foreseen.
   - Its Arcane Pool point takes the daily-use restraint (`LimitedUseDiscount`), as every daily use does. A summon pays none.
   - Not while a dance runs. The decision engine runs in combat only; the separate pre-buff routine is unchanged.
   - The line shows each choice: `Spell Dance (choices: Haste 30.0, Blur 12.0; from next round x0.90, daily use -N)`.
   - It no longer takes the guessed "old quality" value.
4. **AC against attacks of opportunity** (`CombatMath.AttackOfOpportunityArmorBonus`, `ValueModel.HitAfterArmorBonus`):
   every attack-of-opportunity price (walking out of reach, casting, shooting in melee, standing up) now lowers the enemy's
   hit chance by the unit's active bonus, 5 % a point, a natural 20 still hitting. This covers every fact with that
   component, not only the dance. The game data has three:
   - the dance's buff (+2 to +8);
   - the Shifter's Woodland Grace (+2);
   - the Hermit's Recluse's Stride (+20). This buff removes itself when the first attack of opportunity is made, hit or
     miss (`AddTargetAttackWithWeaponTrigger`, `ContextActionRemoveSelf`), so its bonus counts for the first attacker only.

### 2.3 Limits

- The dance's speed is not valued.
- Its AC against attacks of opportunity is not part of the dance's value when deciding to start it; it counts in every
  move and cast once the dance runs.
- The Arcane Pool is shared with Arcane Weapon and Spell Recall; only the general daily-use restraint prices that.
- A choice's later value is its value now scaled by the rounds left; a Door that is worth nothing now (no escape needed) is
  taken as worth nothing later.
- Recluse's Stride's one-time bonus goes to the first attacker in the price's list. The game gives it to whichever
  attack of opportunity comes first.

## 3. Flash Step (Stormwalker Ranger)

### 3.1 How the game does it

- **Ability** (`StormwalkerFlashStepAbility`, Ranger level 11): standard action, long range, aimed at a point, caster
  only, no daily limit. The only ability in the game data with this delivery.
- **Delivery** (`AbilityCustomFlashStep`, a subclass of the Dimension Door delivery):
  1. It teleports exactly as Dimension Door does.
  2. If the teleport succeeded, it picks the enemy nearest the caster from the caster's group's *remembered* enemies
     (`SelectTarget` on `Memory.Enemies`).
     - That list holds every enemy unit still in the game seen in the last 9 seconds, **corpses included**
       (`UnitGroupMemory.Enemies` checks `IsInGame` and the enemy group, never death). A corpse nearer the landing than
       any living enemy takes the attack, and nothing lands.
     - A dominated ally counts as an enemy there.
  3. It makes one **single** weapon attack on that enemy (`AbilityDeliverAttackWithWeapon`: `UnitAttack`,
     `IsSingleAttack`, the first weapon, melee or ranged).
     - **The attack never walks:** `UnitCommand.Start` interrupts a command whose target is not already within reach and
       sight. This settles the plan's open question: a melee Flash Step attacks only when it lands in reach.
- **Flash Shot** (Ranger level 19, `StormwalkerFlashShotFeature`): a second single attack. After a kill the game picks
  again, and the corpse is still the nearest, so the second attack only lands when the first did not kill.

### 3.2 What the mod does now

1. **Reader:** the teleport reader accepts `AbilityCustomFlashStep` (exact type) as a Dimension Door delivery
   (`AbilityProfile.FlashStep`). Its landing quote is Dimension Door's.
2. **The attack** (`TacticalEngine.FlashStep.cs`):
   - The target is found as the game finds it: the nearest of the caster's remembered enemies to the landing, in the
     game's order on a tie (`FlashStepRules.NearestIndex`).
   - **Never at a dominated ally:** when the game would attack one, the teleport is not offered at that spot.
   - Zero when the target is a corpse, or out of the first weapon's reach or sight from the landing (the native check,
     `UnitCommand.IsUnitCloseEnough`).
   - Otherwise valued as the decision values a single attack (`DamageValue`, `AttackWeight`, `WakeFactor`), with Flash
     Shot's second attack on the same target (overkill lost) and the provoke of a ranged attack made in an enemy's reach.
3. **Where it is offered:** as a teleport approach (to an attack or a casting spot) and as an escape, at the spots those
   already price, through the shared spot budget and native landing check. The attack is priced at the planned spot, then
   again at the landing the native relaxation gives. The line ends with `attacks <enemy> N`, or says the attack would not
   land.
4. **Pure Mage:** never Flash Steps, since its attack is a weapon attack.

### 3.3 Limits

- No Flash Step offered only for its attack, from a spot no approach or escape prices.
- The second attack is credited on the same target; a retarget after a kill is not (it lands on the corpse in the
  game).

## 4. Checks

- Unit tests: `FlashStepRulesTests`, `SpellDanceRulesTests` (charge, option value, the d20 shift).
- ProfileAudit section `DANCE-FLASH`, 29 checks:
  - the native rules above, by the game code's own calls (target pick, corpses kept, attack started in place, the AC's
    trigger);
  - the readings on the game data: Flash Step, Flash Shot, the four choice abilities, the Door, the dance's four grants;
  - no other ability reads as a choice set;
  - Recluse's Stride's bonus lasts one attack of opportunity; the dance's and Woodland Grace's last;
  - the compiled routes and the pure values.
- Every other audit line equals v0.5.50 review2, apart from the two abilities now read as teleports (Flash Step and the
  dance's Door). The Fusion matrix and the summon detail are byte-identical.

## 5. Replay (both combat modes)

1. **Stormwalker of level 11 or more:**
   - Against an enemy out of walking reach: "teleport approach ..., attacks <enemy> N".
   - When hurt and in melee: "teleport escape ..." with the shot named.
   - In real time, the attack should land on the enemy the log names. If a corpse lies nearer the landing, the line should
     say the attack would not land.
2. **Spell Dancer of level 9 or more:**
   - Spell Dance should be started in a hard fight, with its choices listed; in an easy fight the daily-use restraint shows.
   - In the dance, Haste or Blur should be chosen when no escape is needed.
   - At low HP with enemies near, the Door should escape: "teleport escape ... (ends the dance's other choices -N)".
   - Only one choice per dance.
3. **Moves and casts in melee** while dancing: the attack-of-opportunity price should be lower than without the dance.

Send `Log.txt` and `combatLog.txt`; the first line gives the module identity.
