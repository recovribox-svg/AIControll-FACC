# Plan: Spell Dance and Flash Step (3 December 2026, Claude)

The plan for two teleports the v0.5.50 review left unread (see [V0550_PLAYTEST_REVIEW.md](V0550_PLAYTEST_REVIEW.md) §2.1):

- the Spell Dancer Magus's Spell Dance;
- the Stormwalker Ranger's Flash Step.

It also answers whether the teleport fixes reach summons (§1). Nothing in §2 and §3 is implemented yet.

All facts below come from the game's blueprints, read from the author's exports, and the decompiled game code.
Each slice keeps both combat modes and the existing teleport landing and safety checks.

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
    - when it starts, one choice buff for each dance talent the Magus has.
- **The choices.** Each choice buff only grants one swift ability:

  | Talent (level) | Choice buff | Ability it grants |
  |---|---|---|
  | Blur (5) | `SpellDanceAbilityBlurBuff` | Blur on itself (20 % concealment) |
  | Haste (5) | `SpellDanceAbilityHasteBuff` | Haste on itself, or ends a Slow on it |
  | Dimension Door (9) | `SpellDanceAbilityDoorBuff` | `SpellDanceDimensionDoorCasterOnly`: long range, swift, caster only |
  | Freedom of Movement (13) | `SpellDanceAbilityFreedomBuff` | Freedom of Movement on itself |

- **One choice per dance.** Each choice ability, when used, removes all four choice buffs (`ContextActionRemoveBuff`,
  `ToCaster`). The speed and AC buff stays. Using one choice gives up the others for the rest of this dance.
- **What the mod does now** (ProfileAudit):
  - Spell Dance itself is "GUESSED: buff by old quality". The AC against attacks of opportunity is unread.
  - Blur, Haste and Freedom of Movement are valued as buffs. Giving up the other choices is not priced.
  - The Door reads only as "removal", which the mod treats as a cleanse. Removing its own helpful buffs is worth 0, so it
    is never used.

### 2.2 Pricing the choice

The real cost of using one choice is the chance to use a choice later in the same dance. Charging the value of the best
*other* choice right now would count it twice: that choice competes in the same decision, the error just fixed for escapes.

- Every choice ability is charged the same **waiting value**: the most any held choice, itself included, would be worth
  if kept for a later round of this dance.
  - A choice used now gives that up. Anything else the Magus does now keeps it.
  - Between two choices the charge is equal, so the better one now still wins.
- Pure rule, unit-tested: `SpellDanceRules.WaitingValue(nowValues[], roundsLeft)`.
  - A choice's later value is its value now times (R − 1) / R.
  - R is the smaller of the dance's rounds left and the fight's expected rounds (`ValueModel`).
  - It is 0 when R ≤ 1: use it or lose it.
- **Where:** a post-pass after all candidates exist (as `PriceBurn` does): `PriceChoiceSets(ctx, candidates)`.
  - Each choice's value now is its best candidate this decision.
  - The Door's value comes from the teleport candidates, which are built late.
  - A choice with no candidate counts 0.

### 2.3 Slices

1. **SD1, reader** (`AbilityProfile`): a *choice set*.
   - What it recognises:
     - The ability's actions include only `ContextActionRemoveBuff` with `ToCaster` of buffs whose components are only
       `AddFacts` of abilities.
     - The ability's own effect stays as it is.
   - Recorded: `ConsumesChoices` (the choice buffs).
   - The teleport reader accepts the Door: a teleport whose only other action ends the choices.
2. **SD2, pricing:** `PriceChoiceSets`, as in §2.2, for the Door and for Blur, Haste and Freedom of Movement alike.
   - The decision line names the charge: `ends the dance's choices -N`.
3. **SD3, the dance itself.**
   - The AC against attacks of opportunity becomes a buff part (`ACBonusAgainstAttackOfOpportunity`). It is priced
     through the existing provoke model: the attacks of opportunity expected on this unit's moves and casts, and the hit
     chance they lose.
   - The dance is worth its speed, that AC, and the waiting value of the choices it grants.
     - The choices' values come from scoring the choice abilities as if granted (`AbilityData` on the blueprint, read only).
   - It spends an Arcane Pool point, so it takes the daily-use restraint. Arcane Pool is shared, so a point spent here is
     one fewer for Arcane Weapon and Spell Recall. Pricing that shared cost needs its own check during implementation.
   - Not cast while a dance is already running (`SpellDanceMainBuff` on the Magus).
   - Not cast out of combat: it lasts one minute.

**Checks:**

- Unit tests for `WaitingValue`:
  - one choice held: charge equals its later value;
  - R ≤ 1: 0;
  - two choices: the better one now still wins;
  - a decision with the Door worth 40 and Haste worth 30 picks the Door.
- ProfileAudit section `SPELL-DANCE`:
  - the four choice abilities read `ConsumesChoices` with the same four buffs;
  - the Door reads as a teleport;
  - the main buff's AC against attacks of opportunity reads as a buff part;
  - no other ability in the game data reads as a choice set by accident (the count is listed).

**Replay:** a Spell Dancer of level 9 or more.

- Spell Dance should be cast in a hard fight, not in an easy one.
- In the dance, at low HP with enemies near, the Door should escape: "teleport escape ... ends the dance's choices -N".
- Haste and Blur should still be chosen when no escape is needed.
- Only one choice is used per dance.

## 3. Flash Step (Stormwalker Ranger)

### 3.1 How the game does it

- **Ability** (`StormwalkerFlashStepAbility`, Ranger level 11):
  - Standard action, long range, aimed at a point, caster only.
  - No daily limit (no resource).
- **Delivery** (`AbilityCustomFlashStep`, a subclass of the Dimension Door delivery):
  1. It teleports exactly as Dimension Door does.
  2. If the teleport succeeded, it picks the enemy nearest the caster from the caster's *remembered* enemies
     (`Memory.Enemies`). Those can include one out of sight.
  3. It makes one **single** weapon attack on that enemy (`UnitAttack`, `IsSingleAttack`, the first weapon: melee or
     ranged).
- **Flash Shot** (Ranger level 19, `StormwalkerFlashShotFeature`): a second single attack, at the next nearest enemy if
  the first died.
- **What the mod does now:** "nothing: effect not understood". The teleport reader accepts only the exact Dimension Door
  type, not this subclass.

### 3.2 Slices

1. **FS1, reader:**
   - The teleport reader accepts `AbilityCustomFlashStep` (exact type) as a Dimension Door delivery, with
     `TeleportAttacks` = 1, or 2 when the caster has the Flash Shot fact.
   - The landing quote is the Dimension Door one (`RelaxPoints`, travellers by the native `GetTargets` with radius 0).
   - Its attacks are not passed through `TeleportStrike`: they are weapon attacks, not area damage.
2. **FS2, the attack.** A Flash Step's value is the teleport's (approach or escape) plus its attacks.
   - **Target:** the enemy nearest the landing among the remembered enemies, as the game picks.
     - The aim is only taken when that enemy is the one intended.
     - Never when it is a dominated ally (an enemy to the game).
     - Never when it is out of sight.
   - **Value:** the single-attack estimate from the landing spot (`WeaponAttackEstimate`: range, cover, concealment,
     mirror images), through `DamageValue`.
   - **Flash Shot:** the second attack hits the same enemy unless the first kills it. When it does, the second goes to the
     next nearest, weighted by the kill chance.
   - **Melee:** valued only when the landing is within reach of that enemy. Whether the game's single attack also strikes
     out of reach is not settled from the code (`UnitAttack.OnAction` runs from the animation); it is checked in play
     before any credit is given.
   - **Costs:**
     - It takes the standard action, so no full attack this turn.
     - A ranged attack made in an enemy's reach provokes (`ProvokeRisk` at the landing).
     - The landing's exposure.
3. **FS3, where it is offered:**
   - as an approach that replaces walk-and-attack, at landings next to or within range of the target;
   - as an escape, at the escape spots already priced, where the nearest enemy gets shot on the way.
   - Both are covered by the shared spot budget and the native landing check.

**Checks:**

- ProfileAudit:
  - `StormwalkerFlashStepAbility` reads as a teleport with 1 attack;
  - the Flash Shot fact is read from `m_FlashShot`;
  - the delivery's IL calls `Memory.Enemies` and `AbilityDeliverAttackWithWeapon`, so a game update that changes the
    rule fails the check.
- Unit tests for the nearest-enemy pick and the second attack's target after a kill.

**Replay:** a Stormwalker of level 11 or more, in both combat modes.

- Flash Step should appear as "teleport approach ... attacks 1" against an enemy out of walking reach.
- It should appear as an escape when hurt.
- In real time, the attack should land on the enemy the log names.

## 4. Order and size

- **FS1–FS3 first.** It reuses the existing teleport pipeline and the single-attack estimate, and its only new rule is
  the nearest-enemy pick. It is the smallest of the three; one test package.
- **SD1–SD2 next.** The choice-set reader and the waiting value make the Door usable and price all four choices honestly.
- **SD3 last.** Valuing the dance itself needs the AC-against-attacks-of-opportunity part and choice abilities scored as
  if granted.
  - The same "a buff that grants a teleport" valuation would let the AI cast **Walk through Space** (left out in the review).

No movement policy changes beyond the teleports' existing landing rules. Each slice is one commit with its audit section.
