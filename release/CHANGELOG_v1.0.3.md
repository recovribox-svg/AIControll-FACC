# AI Control - Fully Autonomous Combat Companions v1.0.3

Everything since v1.0.1 (v1.0.2 was never released): fourteen player reports answered, new character settings, the game's
AI button, support for more content mods and for Tabletop Tweaks, and many corrections from six playtests. All of it works
in turn-based and real-time combat unless noted.

## New

- **"Do Not Heal Allies"** per character, off by default. The character still heals itself, removes conditions and buffs. Its
  summons follow it.
- **The game's AI button now switches AI Control** for the selected characters, with mouse and controller. The settings
  panel shows the same choice.
- **"Mount Up Outside Fights"** per character, off by default and shown only to characters who can ride. In a fight, a rider
  who was thrown off or has a long way to go can mount again.
- **More content mods are read:** WorldCrawl, Psionics, ExpandedContent, Chronomancy, Maiar (its forged spells too) and
  Isekai. Their spells, abilities, toggles and buffs are valued like the game's own.
- **Tabletop Tweaks (Core and Base):** its reworked damage reduction, energy resistance, buff suppression, Cleave, Piercing
  Spell and the components it replaces are followed. The mod does not need Tabletop Tweaks.

## Smarter play

- **Toggles that start without an action** are chosen by value: Bloodrage and other rages, special quiver arrows,
  debilitating injuries, free automatic metamagic, Metakinesis, Shifter Claws.
- **Quarry, Bane and marks:** a mark that costs something stays while its target can fight; the bane is chosen for the enemies in
  the fight.
- **Mounted characters** use the mount's movement and keep their own full attack. Enlarge Person and similar buffs are not
  cast on a rider or mount when they would end the ride.
- **Teamwork feats:** Outflank, Pack Tactics and Precise Strike count when an attack makes the flank.
- **Protective buffs** look at the enemies' own spells: save bonuses, energy protection, protection against domination.
  Protection from Evil and its kind count only what they add to bonuses the ally already has.
- **Death from Above** is used more often and better: more landing spots, archers and casters preferred. Harmful areas are no
  obstacle when the leaper is immune or the area spares allies.
- **Pits:** none on flying or incorporeal creatures, fewer wasted ones, and the caster ends its own pit when it holds the last
  enemies.
- **Natural claws** are weighed against the weapon in hand (Melee and Mixed range).
- **Party buffs** centred on the caster may be cast from a spot that reaches more allies. Shoves count harmful areas.
- **Metamagic rods:** in hard fights charges go to the bigger spells first.
- **Roles and ranges:** casters with nothing to fight with in melee keep their distance on Mixed; Melee and Ranged switch to the
  weapon the setting asks for; a Ranged character with only a melee weapon fights with it as a last resort.

## Fixed

- Command Undead and Demoralize cast again and again.
- **Damage spells on creatures that take no damage from them,** such as Rigor Mortis or an earth blast on ghosts.
- **Damage estimates used up Stoneskin, Protection from Arrows and Protection from Energy.** They no longer do.
- **A caster's own spell damage bonuses were not counted:** draconic and other bloodlines, Intense Spells, domain powers, items,
  and the same kind of bonus from mods. Such casters' damage spells are now valued at what they really deal.
- **Lasting areas that do nothing.** In one playtest the game stopped applying lasting areas (Grease, Entangle) for two fights,
  and the AI kept casting them. It now notices this and uses other spells until the areas work again.
- Areas a character is immune to (Cloudkill, Stinking Cloud, Grease) no longer push it out or block its way.
- Badly hurt casters placed bursts on themselves.
- Undead allies are healed by what heals undead.
- Weapon materials and alignments count against damage reduction.
- Idle turns after a refused advance; archers without sight; repeated walks into the same crowd in real time.
- Summons, forms, on-hit poisons and stuns are priced by what the game does with them.

About 800 lines of unused code were removed. Every ability the mod still does not read has its
[reason written down](../docs/UNREAD_ABILITIES.md). The [design log](../docs/TACTICAL_AI.md) has the details (§278-§286).

## Upgrading

Your settings are kept. The new character settings are off.

## Known limitations

- The last two fixes (spell damage bonuses, areas that do nothing) passed the automated checks but are not yet played. The rest
  of the build was played: eleven fights in both modes, without an AI Control error.
- The playtests ran with many mods installed. The game without other mods is covered by the automated checks on its own data,
  not by a recent playtest.
- When the game stops applying lasting areas, the mod works around it but cannot repair it. A save and reload may help.
- Bonuses to shadow spells' damage are not counted.
- Very large fights (20 enemies and more) can take over a second for one companion's decision now and then.
- Left to the player: Divine Weapon Bond and Arcane Pool properties, Gather Power, Animal Focus, and what
  [the list of unread abilities](../docs/UNREAD_ABILITIES.md) names.

## Install

Fully exit the game, then install the ZIP through Unity Mod Manager's **Mods** tab. UMM shows **1.0.3**, and the log's
first lines read:

```text
[Build] v1.0.3 module=6340ea6d-add9-41f4-a295-2b59ce031b8e
```
