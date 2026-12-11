# AI Control - Fully Autonomous Combat Companions v1.0.1

v1.0.0 with one change: companions keep metamagic rod charges for hard fights and big spells. It works in both
turn-based and real-time combat. Coming from v0.6.70, read the [v1.0.0 notes](CHANGELOG_v1.0.0.md) too: v1.0.1
contains everything in them.

## Changed

- **Metamagic rods are used carefully.** A rod has a few charges a day, but v1.0.0 priced a charge like a spell slot, so
  any small gain spent one. In the v1.0.0 release candidate's log, Orvath used a Maximize charge on Cure Moderate Wounds
  (+8.9) and a Quicken charge on Magic Missile in fights that were nearly won. Now:
  - **Against a boss, or in a fight at least as dangerous as the party**, a charge is spent whenever the rod improves the
    cast.
  - **In easier fights** a charge is kept. The fewer charges the rod has left, the harder the fight must be before one is
    spent.
  - **Lower-level spells** need a harder fight than the caster's biggest spells: the further a spell is below the rod's
    top level (or the caster's highest spell level, if lower), the more is needed. A Greater Quicken rod is kept for the
    big spells.
  - A rod whose charges never come back on rest counts every charge as its last. A rod that spends nothing, and the rods
    of summoned creatures, are used freely.
  - Charges are read as the game spends them: the rod item's charges, or the ability resource the rod's toggle names.

On the release candidate's cases, the wasted charges are kept and the good uses (a quickened Controlled Fireball against
36 enemies, quickened heals and Grease in hard fights) still happen.

## Known limitations

- Mini-bosses have no marker in the game; they count only through how dangerous the fight is.
- v1.0.0's limitations still apply ([v1.0.0 notes](CHANGELOG_v1.0.0.md)).

## Install

Fully exit the game, then install the ZIP through Unity Mod Manager's **Mods** tab. UMM shows **1.0.1**, and the log's
first lines read:

```text
[Build] v1.0.1 module=1ab7ba5f-87c2-46ad-aadf-b1fed0ad11b2
```

Settings from earlier versions are kept.
