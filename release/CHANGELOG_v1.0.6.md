# AI Control - Fully Autonomous Combat Companions v1.0.6

Everything since v1.0.5: two new settings, smarter use of effects that help and hurt, support for more mods, and many fixes from
playtests and a full audit of the code. All of it works in turn-based and real-time combat unless noted.

## New settings

- **Do Not Buff Allies** (per character, off): the character keeps its buffs to itself. Healing, curing and reviving are not touched.
- **Leave songs, rages and other lasting toggles that cost nothing running after fights** (on).

## Smarter play

- **Effects with a price.** Items and toggles that help and hurt at once (Crimson Banner, Sunset Belt, Come and Get Me and others) are
  weighed against the enemies that can reach the character right now, and switched off when they cost more than they give.
- **Curses** that make an enemy weak to an element or easier to hit count for what your party can do with them.
- **Gazes and auras** (Bodak, Nabasu, Vescavor and others):
  - They are judged by what they really do, so undead no longer fear a Bodak.
  - They no longer stop a character from attacking, and nobody walks step by step away from an enemy that follows.
- **Walls.** Channel Positive Energy, Fireball and other bursts no longer count enemies, or allies, behind a corner.

## Other mods

- **Kitchen Sink 0.9.0:** firearms with misfires, reloading and the gunslinger's deeds, Whirlwind, Blitz and Channel Smite.
- **Microscopic Content Expansion 1.22.0:** Flying Kick, Dimensional Assault, Startoss Comet and the Iron Tyrant's armour bond.
- **Wrath Tactics 1.45.1:** in real time your rules act first more reliably.
- **Chronomancy 1.2.5:** Borrow Swift, Regress, Sands of Time and more.
- **Expanded Content 0.14.01** and **Tabletop Tweaks-Core 0.7.17** were checked and work.
- **Custom NPC Portraits, Portraits All In One, UI Overhaul:** no conflict found.

## Fixed

- Poisoned weapons are no longer valued against enemies that are immune to poison.
- Weapon bonds: no property that costs the weapon what its enhancement already passes, and no second cast while the bond is on.
- Corruptor with Delay Poison: the party no longer flees its own poison clouds.
- A potion for an ally is judged by the ally that drinks it.
- Real time: characters that could not get anywhere kept walking on the spot.
- The confirmed findings of a full code audit. [The list](../docs/AUDIT_V104_REVIEW.md).

The [design log](../docs/TACTICAL_AI.md) has the details (§290-§293).

## Upgrading

Your settings are kept. Toggles that cost nothing now stay on after a fight; the second new setting above brings the old
behaviour back.

## Known limitations

- The changes to gazes, auras and walls passed the automated checks but are not yet played. The rest of the build was played: 22 fights in
  both modes, without an AI Control error.
- The support for Kitchen Sink, Microscopic Content Expansion and Wrath Tactics was checked on the mods' own files, not seen in a
  playtest. Firearms are the part to watch.
- The playtests ran with many mods installed. The game without other mods is covered by the automated checks on its own data.
- In narrow places some characters cannot get through and wait, and an archer without a clear shot may end a turn without acting.
- Very large fights can still take more than half a second for one companion's decision now and then.

## Install

Fully exit the game, then install the ZIP through Unity Mod Manager's **Mods** tab. UMM shows **1.0.6**, and the log's
first lines read:

```text
[Build] v1.0.6 module=f58dfe84-6ad8-4e3b-b7cb-02d96f332354
```
