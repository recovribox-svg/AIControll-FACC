# AI Control - Fully Autonomous Combat Companions v0.6.70

v0.6.0 plus one change, in both turn-based and real-time combat. If you are coming from v0.5.50, read the v0.6.0 notes too:
v0.6.70 contains everything in v0.6.0.

## Changed

- **Permanent afflictions on companions.** v0.6.0 never casts anything that could permanently cripple a companion
  (Petrification, Baleful Polymorph, Insanity, Blindness). That rule also blocked effects that wear off by themselves, which
  are ordinary crowd control and are now weighed like any other effect that catches an ally:
  - effects that end when the fight ends: Aslynn's Restless Slumber, the Mantis Zealot's Deadly Fascination, Sithhud's
    frozen petrification;
  - effects any heal removes: the Gallu's Rain of Blood.

  Paralysis that the game clears after combat (Vinetrap) only counts as temporary when the difficulty option "remove
  negative effects after combat" is on.
- Still never cast if a companion could be caught: Petrification, Baleful Polymorph, Insanity, Blindness, Sunburst,
  Sunbeam, Power Word Blind, Prismatic Spray. In this game a natural 1 always fails a saving throw, so a companion who can
  be caught always carries at least a 5 % risk. Summons are not protected by this rule (they vanish anyway).

## Install

Install or update the ZIP through Unity Mod Manager. UMM should show **0.6.70**. Existing settings remain under
`CompanionAI_Pathfinder`. The startup log identifies the package:

```text
[Build] v0.6.70 module=a86e42a9-2c26-4c05-8b01-2ba6edb3680b
```

The last played build is items2. v0.6.0's corrections and this change passed the automated checks but have not been played.
