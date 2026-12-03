# v0.5.50 playtest review (3 December 2026, Claude)

Review of the played v0.5.50 build and of the code merged in PR #124 to #133. It answers the author's questions on teleports,
the Death Knight summon, Grasp Heart and potion hand-overs. Code: `05346f8` and `c2d8d60` (§2.5) on
`claude/dreamy-pasteur-b9h3rn`.

Not played. Test package: `test-builds/AI-Control-FACC-v0.5.50-dev-review2-c2d8d60-UMM-test.zip`, MVID
`1be8ae25-f2cf-4c2c-8aa4-5d12eec6b248`, UMM 0.5.50. It replaces the unplayed review1 (`05346f8`). Checks:
[receipt](competence/V0550_PLAYTEST_CHECKS.json). The v0.5.80 test build contains all of it and replaces it; see
[SPELL_DANCE_FLASH_STEP_PLAN.md](SPELL_DANCE_FLASH_STEP_PLAN.md).

## 1. Log

- **Build:** stable v0.5.50, module `0668f979-6c09-4af6-9a67-a529ca6107d8`.
- **Mastermind save:** fights 1 to 5. Fights 1 and 2 turn-based, fights 3 to 5 real time.
- **Overlord save:** fights 6 to 9. Fight 6 turn-based, fights 7 to 9 real time.
- **Commands:** 845 issued, 844 ended. The last one was still running when the log was copied.
- **AI Control exception:** one. At line 1735, Dispel Magic (Point) threw `NullReferenceException` while being valued (fixed, §3.6).
  The other errors in the log come from VisualAdjustments2.
- **Turn-based player-order rule (v0.5.50):** seen working at lines 6000 and 6066. The player's order is not run for a
  character AI Control drives.
- **Real-time interrupts:** 62 interrupted ability orders. Each one traced to a cause: the unit fell prone, the action was
  still on cooldown, or the unit re-decided. None is a loop.

## 2. The author's four questions

### 2.1 Teleports: Dimension Door and its variants, and the other teleports

The teleport machinery worked. The game's data reads correctly, the gate let the spell through, and the landing check
works. Three faults kept Dimension Door from being used or from showing up:

1. **Escapes were charged twice.** A standard-action escape teleport was charged the best main action of the turn. That
   main action also competes with the teleport in the same decision.
   - So the escape had to be worth more than twice the best attack.
   - Line 4499: Orvath at 31 % HP, standard action free, enemies near. Fan of Flames scored 140.8, the escape could not
     beat twice that, and he then dropped to 3 %.
   - Now (`ValueModel.TeleportEscapeWorth`): the teleport is charged the smaller of the main action and the best escape
     walk. The decision then takes the teleport exactly when it is worth more than the main action plus the walk.
     A unit test checks this.
2. **The [Unused] report dropped its verdict.** The report kept only 16 abilities per unit. Orvath's bar has 67, so the
   reason Dimension Door was not used never reached the log. It now keeps 128.
3. **The coverage line said the opposite of the engine.** Line 131 listed "Dimension Door, Single" as not understood,
   although the engine reads it as a teleport. Coverage now lists a recognised teleport as understood.

**Variants.** The game offers Dimension Door as two variants of one spell:

- Dimension Door: you and nearby allies.
- Dimension Door, Single: caster only.

The mod uses both, each priced with its own travellers. Your mastermind Orvath has only the Single variant.

**The game's teleports, checked one by one.** The new `V0550-REVIEW` audit runs the mod's own reader on every ability in
the game data that teleports: 80 in all, listed in the audit report.

| Ability | Read as | Use |
|---|---|---|
| Dimension Door, both variants | teleport | approach, cast spot, escape |
| Dimension Door, Mass (DLC) | teleport | same |
| Teleport (Demon mythic spell, move action) | teleport | same |
| Walk through Space: the move-action teleport the buff grants | teleport | used while the buff is on |
| Walk through Space: the spell itself (a buff) | not valued | **the AI does not cast it**; see §5 |
| Travel Domain greater power, both versions | teleport | same |
| Travel Blessing (Warpriest) | teleport | same |
| Abundant Step (Monk, Scaled Fist, Drunken Master) | teleport | same |
| Dimensional Steps (Conjuration school) | teleport | same |
| Hermit's Recluse's Stride | teleport | same |
| **Dimensional Slide (Arcanist exploit)** | **teleport (new)** | was refused: the game flags it harmful, though it only targets a point |
| **Shrouded Step (Witch of the Veil, level 8+)** | **teleport (new)** | swift action; its invisibility is not counted, so its value is a lower bound |
| **Demonic Charge (Demon path)** | **teleport strike (new)** | move action, at will; see below |
| Spell Dance teleport (Spell Dancer Magus) | not read | it uses up the Spell Dance buffs, which the mod cannot price yet; [plan](SPELL_DANCE_FLASH_STEP_PLAN.md) |
| Flash Step (Stormwalker Ranger) | not read | uses a different game teleport mechanism, which the reader does not handle; [plan](SPELL_DANCE_FLASH_STEP_PLAN.md) |

The game data has no player spell called "Teleport" apart from the Demon one.

**Demonic Charge** (move action, no daily limit, targets an enemy). Before teleporting, it deals (2 × mythic rank)d6
unholy damage to enemies within 10 feet of the caster's start and of the target. Its area also hits enemies the caster
lands among. Each enemy is hit once.

- `AbilityProfile.TeleportStrike` reads this structure. It checks that only enemies are hit; anything else stays off the
  teleport route.
- `TacticalEngine.TeleportStrike.cs` uses it in two ways:
  - as a move action on its own, aimed at the enemy whose surroundings it damages most;
  - added to a teleport approach that leads to an attack.
- Both go through the same landing and safety check as the other teleports. A dominated ally standing in reach blocks
  that aim.

### 2.2 Create High Tier Undead: Death Knight (overlord save)

The ability was recognised (line 6108 lists it as understood). Its price ignored the cap that limits how many Death
Knights can stand at once.

- Isekai's cap allows two. A new one dismisses the oldest (`ContextActionEnforceShadowExtractionCap`, FixedCap 2).
- In every overlord fight you already had two healthy Death Knights standing, so casting a third would only replace one.
  Not casting it was right.
- The new summon price (`TacticalEngine.SummonCaps.cs`, `SummonCapRules`) takes off what a dismissed Death Knight still
  had: its hit points left, times the share of its duration left.
- With two healthy ones standing, a cast is worth about 0. Once one has died or is badly hurt, it is worth casting again.
- The game's own summon-pool limit is read too: a full pool spawns nothing.

### 2.3 Grasp Heart (overlord save): valued correctly per cast, used too freely in easy fights

- **Per cast, the price is right.** The mod reads the damage, the save and the control from the spell's own data,
  checked against the game's rules.
- **What was missing:** spell slots get an easy-fight restraint, so a slot is not spent when little is at stake. Abilities
  that spend uses per day did not.
  - Grasp Heart (Isekai, 3 + Charisma uses a day) was the first choice in all 17 decisions where it was offered.
  - 7 of those were at difficulty 0.10 to 0.26, with one to three enemies left.
  - The spells it beat (Boneshaker, Blindness, Sleep) did carry the restraint.
- **Now:** every offensive ability that spends a daily resource gets the same restraint (`AbilityProfile.SpendsDailyResource`).
  - At difficulty 0.1, about 40 % of its value is held back.
  - It still often wins, which fits a strong spell with about ten uses a day.
  - The decision line shows `daily use -N`.

### 2.4 Handing potions to allies

Both requests are done:

- **The ally already has the same potion.** No hand-over if the ally has the same potion in its quick slots and can drink
  it itself (`TacticalEngine.Handoff.cs`).
  - "The same potion" means the same item, or another potion that casts the same spell.
  - "Can drink it": conscious, not helpless or panicked, and not paralysed, petrified, stunned, dazed, unable to act or
    nauseated. A prone ally can drink: it stands first.
  - Line 3853: Camellia, the Cambion Bard and Lann each handed Wenduag a Cure Critical Wounds within a moment. She was
    fighting and carried one herself.
  - [Unused] gives the reason: "the ally holds the same potion and can drink it".
- **The downed ally is likely to drop again.** A revive with a used-up item (a handed-over potion, a scroll, a wand
  charge) earns `ValueModel.SpentReviveChance`:
  - 0 when the chance the ally stays up is below even;
  - that chance squared above even.

  The chance the ally stays up was already computed (`ReviveStaysUp`): attacks of opportunity for standing up, then the
  next round. A spell slot still earns that chance unsquared. The decision line shows "(item x0.64)".
- **Real time:** three units handing Wenduag a potion at once was also a coordination fault. A heal another unit has
  ordered now counts as already on its way (`CombatMemory.NotePendingHeal` / `HealPendingByOthers`).
  - The amount is the expected heal.
  - It clears when that order ends or after 8 s.
  - A second heal is still chosen when the first will not be enough.

### 2.5 Summons (follow-up question)

The teleport fixes reach every summon AI Control drives: it decides through the same engine, gate, landing check and
escape price. The escape fix matters for summons with a teleport aimed at a point (the Derakni, a special Babau,
Aslynn's children, the Wizard, the Shadow Monk clone). The Vrock's and Omox's teleports aim only at an enemy, so they
close in. Details: [the plan's §1](SPELL_DANCE_FLASH_STEP_PLAN.md#1-do-the-teleport-fixes-reach-summons).

One correction (`c2d8d60`): the daily-use restraint of §2.3 also held back a summon's own slots, daily uses, summons and
teleports. They end with the summon, so there is no later fight to keep them for. A summoned creature now takes no
easy-fight restraint (`TacticalEngine.ResourcesEndWithUnit`). Items keep their own restraint.

## 3. Other fixes from the log and the code review

1. **Point dispel.** The game checks each area by its shape. An area whose shape the game never built throws, and the
   rest of the dispel stops (`AreaEffectView.Contains`, `ContextActionDispelMagic.RunAction`). The valuation threw in the
   same place (line 1735). Both the value and the aim now stop where the game's own check would stop
   (`AoeDangerAnalyzer.PointQueryThrows`).
2. **Exception lines.** "Not evaluated" lines now say where in the mod the exception was thrown.

## 4. The potion-giving principles document

Its aims are sound, and most are already met by pricing rather than fixed thresholds:

| Principle | In the mod |
|---|---|
| Downed allies first; critical HP | Revive and heal values: HP needed, chance to drop, what the ally is worth. No fixed 20–25 % cut-off, which would ignore the danger. |
| Ally cannot heal itself | Done for the same potion (your request). Any other own potion is not checked: it may be weaker. |
| Prefer a dedicated healer | Spell slots before items for the same spell (C3). Real time: heals already ordered count. Turn-based has no "healer has not acted yet" rule, because turn order already decides who can act. |
| Attacks of opportunity, range | The walk and its attacks of opportunity are priced; the touch must be within one move. |
| Who gives it | Each unit compares the hand-over with its own best action, so the support unit with the least to lose gives it. This replaces a fixed ranking such as "never main DPS". |
| Not waking a target into a knock-down | Done (§2.4). |
| Self-only items | The game's own check (`PotionForOther`) offers only potions that can be given. |
| Real-time lock on one rescue | Done by pending heals: an HP amount rather than a lock, so a second heal still goes in when needed. |
| Drink a second potion while prone | Not done. The game stands the unit up itself; staying prone would need a new movement policy. |

## 5. Limits

- Walk through Space: the AI does not cast the spell itself. The buff's value is the teleports it allows, which the mod
  cannot forecast. When the buff is on, the teleport it grants is used.
- Shrouded Step's invisibility, and the follow-up attack after a strike teleport, are not counted in the teleport's value.
- Demonic Charge's damage area is placed around the target, not the exact landing spot. Line of sight to each enemy is not
  checked.
- The hand-over check looks only for the same potion.
- Teleports added by other mods at run time (DarkCodex, Isekai, Tabletop Tweaks, Tome of the Firebird, Psionics) are read
  only if they use the game's own teleport components. The exports have none of them, so they are not checked.
- Spell Dance and Flash Step are not read yet; see the [plan](SPELL_DANCE_FLASH_STEP_PLAN.md).
- Turn-based fight 2: Tripper ended rounds 4 to 11 without acting. The Babau, Vrock and Ravenous Greater Shadow resisted
  almost everything: Lann's full attack on the Babau was worth 3.6, and Tripper's bite about 0. Staying out of their reach
  was the model's choice, not a defect.

## 6. Replay

1. **Mastermind save, turn-based and real time:** let Orvath drop below a third of his HP with enemies around him.
   - Dimension Door, Single should appear as "teleport escape" and win when a safe spot beats his best attack plus his
     best walk.
   - The [Unused] line should name Dimension Door with a reason in every decision it was not used.
2. **Overlord save:** with two Death Knights standing, the summon line should read "cap 2: 2 standing, dismisses 1
   (worth ...)".
   - Let one die: the next cast should be offered.
   - In fights with one to three weak enemies, Grasp Heart should show `daily use -N` and sometimes give way to an attack.
3. **Potions:** give a fighting ally a Cure potion in its quick slot. Nobody should hand it the same potion.
   - In real time, a downed ally gets one heal at a time, unless that heal is not enough.
   - No used-up item should revive an ally lying next to an enemy that will knock it down again.
4. **Summons with a teleport** (a Derakni or Babau from Demonic Art, with summon control on): a hurt summon may escape by
   teleport, and in an easy fight it still uses its own spells and teleports freely.
5. **Demon path, Arcanist Dimensional Slide or Witch of the Veil**, if you have one:
   - Demonic Charge should appear as "teleport strike: N enemies".
   - The slide and Shrouded Step should appear as teleport approaches or escapes.

Send `Log.txt` and `combatLog.txt`; the first line gives the module identity.
