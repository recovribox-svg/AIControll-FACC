# AI Control - Fully Autonomous Combat Companions v1.0.8

Everything since v1.0.7: fixes from four playtests, teleports used in time, shadow spells, and two more supported mods. All of it works in
turn-based and real-time combat unless noted.

## New defaults

These are applied once to existing settings too. A potion percentage or decision interval you changed yourself is kept, and everything can be changed back in the panel.

- "After fights, AI companions recast their long-lasting self buffs" is **off**.
- "Steer my own walk orders around spotted traps" is **off**.
- "Drink healing potions below HP %" is **60** instead of 50.
- "Real-Time Decision Interval" is **0.3 s** instead of 0.5 s, the pace of the game's own AI. A companion acts again sooner after a quick action. One that
  has nothing to do looks again no more often than before, so this should cost no extra performance.

## Teleports

- Casters and archers with Dimension Door, a dimensional slide or the like now leave **before** several melee enemies reach them, not after.
- Landing spots are no longer refused because of something on the way there.

## Shadow spells

- Shadow Conjuration, Shadow Evocation, Shades and similar spells are used again. They were dropped before the AI ever weighed them.

## Real time

- A cone or line (Lightning Bolt, Burning Hands) is checked again until it goes off, and cancelled if an ally has got in the way. Fireballs already had this.
  If Avoid Friendly Fire is off for the caster, it is only cancelled when hitting that ally would cost more than the spell is worth.
- A heal for an ally in danger of going down comes before free and swift actions.
- Two companions no longer cast the same buff on the same target when another mod or you ordered the first one.

## Also fixed

- Frightened characters were sent towards the enemies they run from.
- Magic Missile was cast again and again at a target behind Shield (with Tabletop Tweaks).
- A healthy rider could mount up as if close to death.
- Buffs are weighed against the enemy a character really attacks, not the nearest one.
- Spells turned to another element by the caster, and Mythic Spells' ordinary casts, were given the wrong damage.

## Mods

- **Dark Codex** is supported.
- **Buff It 2 The Limit:** a toggle that mod switches off after a fight stays off.

The [design log](../docs/TACTICAL_AI.md) has the details (§297-§300).

## Upgrading

Your settings are kept, apart from the new defaults above. There are no new settings.

## Known limitations

- The last test build was played in five fights in both modes without an AI Control error. The fixes made after it (the cone check, heals
  first, buffs by target and the new pace) passed the automated checks but are not yet played.
- Some casters with many abilities can still take up to half a second for a decision now and then.
- Teleports are planned for melee attackers, not for enemy spells or archers.
- In narrow places some characters cannot get through and wait, and an archer without a clear shot may end a turn without acting.

## Install

Fully exit the game, then install the ZIP through Unity Mod Manager's **Mods** tab. UMM shows **1.0.8**, and the log's
first lines read:

```text
[Build] v1.0.8 module=4a2e543b-2f36-4a4d-9a6f-6ea44264abd4
```
