# AI Control - Fully Autonomous Combat Companions v1.0.5

Everything since v1.0.3 (v1.0.4 was never released): the AI now makes many choices that were left to you, uses teleports,
finishes tough last enemies better, and works around two faults of the game itself. All of it works in turn-based and
real-time combat unless noted.

## New: choices the AI makes itself

- **Special arrows.** Every quiver of the game is read. The AI picks the arrows for each target (bane, alignment, material,
  special effects), keeps charges in easy fights and spends them on bosses.
- **Divine Weapon Bond, Arcane Pool, Spirit Weapon, Sacred Weapon** and the armour versions. The best properties for the enemies
  in the fight are chosen before the cast, and the bond is only cast when it adds enough.
- **Hampered** for rogues, next to Disoriented and Bewildered: used on enemies that still have to reach somebody.
- **Free switches:** demon aspects, fighting styles, wings, sacred weapon dice and similar ones. An empty place is filled; a choice
  you made is not replaced by one the AI cannot judge.
- **Spell elements** for elemental casters: changed when the enemies resist the current one.
- **Fast Bombs, Shield Bash, Brutal Beating** and a sword saint's perfect strikes are used when they pay.

## Smarter play

- **Teleports** (Dimension Door, Greater Teleport, Dimensional Slide and others):
  - to get out of melee, when hurt, or when held;
  - to reach enemies too far to walk to;
  - no longer for a step or two that walking does for free.
- **Tough last enemies:** good damage or lasting control instead of the same short stun every round.
- **Spell use settings:**
  - *Standard* saves the highest spell levels most in easy fights and holds nothing back in hard ones.
  - *Conservative* no longer keeps strong spells back in hard fights.
  - *Aggressive* now frees summons and teleports too.

## Fixed

- **Buffs worth more than any attack.** A damage buff such as Bull's Strength could be valued as if its target hit almost 70 times
  a round, so casters buffed, or ran after, a summon instead of fighting.
- **Grease, Entangle, Inspire Courage and auras that stopped working in a fight.** The area left by Bandit Alchemists' Corrosive
  Bomb is broken in the game's data and stopped every area after it. It is now removed. This also replaces the workaround of
  v1.0.3.
- **Magic Fang** made the game write tens of thousands of errors into its log.
- **Speed:** less repeated work when many summons and enemies crowd around each other.

The [design log](../docs/TACTICAL_AI.md) has the details (§287-§289), and
[this list](../docs/UNREAD_ABILITIES.md) says what stays with the player and why.

## Upgrading

Your settings are kept. There are no new settings.

## Known limitations

- The last fixes (value of damage buffs, short teleports, speed) passed the automated checks but are not yet played. The rest of the
  build was played: 24 fights in both modes, without an AI Control error.
- Hampered has not yet been seen in a playtest.
- The playtests ran with many mods installed. The game without other mods is covered by the automated checks on its own data,
  not by a recent playtest.
- Many summons on one small enemy: when it dies, those still on their way to it stop and choose again. In narrow corridors some
  units cannot get through and wait.
- Very large fights can still take more than half a second for one companion's decision now and then.
- A bond is planned when it is cast, and is not cast again for another enemy while it lasts.

## Install

Fully exit the game, then install the ZIP through Unity Mod Manager's **Mods** tab. UMM shows **1.0.5**, and the log's
first lines read:

```text
[Build] v1.0.5 module=4832af3a-bd8d-4f02-9eba-4d421eaad9e1
```
