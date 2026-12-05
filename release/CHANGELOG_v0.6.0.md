# AI Control - Fully Autonomous Combat Companions v0.6.0

Everything since v0.5.50. Both turn-based and real-time combat, unless noted.

## Highlights

- **Items read by what they do.** Over 1,200 usable items and 200 equipment powers were checked against the game. Newly
  read:
  - shadow scrolls (Shadow Evocation, Shadow Conjuration, Shades), each kept as its own option;
  - Glitterdust, Faerie Fire, Symbol of Revelation, Cloudkill, Fester, Jolting Portent, Resonating Word, Instant Enemy;
  - the Briar rod and the Rovagug Spawn cloak (random effects);
  - Paralyzing Bomb, Nature's Agony and the Decaying Dagger (aimed at enemies);
  - Potion of Invincibility and Scroll of Instant Recovery, with their drawbacks.
- **Dominated allies.** An ally under an enemy's control is stopped, not killed:
  - no attacks of opportunity on them, no retargeting onto them mid-attack;
  - no Charge, Cleave, Whirlwind or leap onto them;
  - a grapple on a friendly ally is released;
  - no cast that could permanently afflict a companion (Petrification, Baleful Polymorph, Insanity, Blindness).
- **Healing.**
  - Heal sources in order: spells, abilities, potions, scrolls, wands.
  - Potion hand-overs: none to an ally who holds the same potion. A companion keeps its last healing potion, except for
    a downed ally.
  - Cure and Inflict items are read per recipient.
  - Area heals count as on their way to each ally they reach.
- **New class support.** Flash Step (Stormwalker Ranger) and Spell Dance (Spell Dancer Magus).
- **Teleports.**
  - More teleports recognised: Shrouded Step, Dimensional Slide, Demonic Charge.
  - Swift teleports are credited for the full attack after them.
  - An escape teleport is no longer charged twice.
- **Dispels.** Every Dispel Magic variant is aimed at enemies; Corrupt Magic is priced.
- **Mobility** is switched on only when the walk fits at its speed.
- **Faster:** quicker approach planning and swarm danger reads in large fights.

## Fixes

- A drifting cloud (Cloudkill) is aimed away from its caster, and valued only while it covers the enemy (real time). It
  had rolled towards the party.
- Real time: a companion no longer walks into a cone or line breath an ally is casting.
- Same-level Magic Deceiver fusions are no longer confused with one another.
- A dominated ally's return no longer provokes attacks of opportunity.
- Grasp Heart and other daily-use offensive abilities take the easy-fight restraint.
- Create High Tier Undead respects its two-summon cap.

## Install

Install or update the ZIP through Unity Mod Manager. UMM should show **0.6.0**. Existing settings remain under
`CompanionAI_Pathfinder`. The startup log identifies the package:

```text
[Build] v0.6.0 module=38605be9-fb24-408a-9a68-2f19be43ee90
```

The last played build is items2; this release adds two corrections from that playtest and one unplayed review (PR #137).
