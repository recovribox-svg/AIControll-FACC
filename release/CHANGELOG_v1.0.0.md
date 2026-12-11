# AI Control - Fully Autonomous Combat Companions v1.0.0

The first stable release since v0.6.70. Everything below works in both turn-based and real-time combat. It is the v1.0.0
release candidate the author played (eight fights, both modes, no error, no defect found), with one change: companions
may now dismiss their own areas during fights by default.

## New

- **Roles:**
  - Two new roles: **Balanced** (a neutral mix) and **Controller** (control and summons first, damage second).
  - Every role weighs its options by fixed rules: Tank its own buffs, Support heals and ally buffs, DPS damage. A Support
    with a melee weapon fights in melee.
  - Each character's role and range are suggested from their build, at first sight or with a button. Roles you saved
    are kept.
- **Magic Fusion only** (per character): a Magic Deceiver casts its offensive spells only as fusions.
- **Metamagic rods:**
  - All 46 base-game rods: Empower, Maximize, Persistent, Extend, Intensified, Quicken, Reach, Selective and Bolstered.
  - A rod goes on for the one cast it improves when that is worth a charge, and off again before anything else.
  - Rods you switched on yourself are left alone.
  - A spell quickened by a rod is weighed against a swift spell; the better turn is taken.
- **Items:** every usable item the mod could only guess at is now read by what it does.
  - Shape-changing items and animal aspects.
  - Buffs that act on hits, criticals and defences.
  - Drawback items (the Invincibility potion, the Instant Recovery scroll).
  - An optional switch to raise fallen companions in combat with spells and items, used sparingly (off by default).
- **Area dismissal:**
  - After a fight, companions dismiss the party's lingering harmful areas (Grease, Web, Cloudkill, Acid Fog, Pit...).
  - During a fight, a companion dismisses its own area when it hurts the allies inside it more than the enemies it holds,
    or when it blocks allies who must cross it and holds no enemy any more. Dismissing takes an action, so it is chosen
    only when it beats the turn's other actions.
  - Both are **on by default**. Each has its own switch in the panel.
- **Other combat reading:**
  - Lingering Performance.
  - Damage from missed attacks (Destructive Shockwave).
  - Unholy Nimbus under strict party-safety rules.
  - Smite Evil as a mark.
  - Kalavakus' Enslave Soul.
  - Team plays: a save-lowering debuff counts a partner caster's extra fail chance, using the partner's real DC with
    feats, spell slots and metamagic copies. A second ground area of the same kind on an enemy already held counts less.
- **Languages:** the settings panel in all the game's languages (English, Korean, Chinese, French, German, Italian,
  Portuguese, Russian, Spanish) and Japanese (the fan translation). It follows Unity Mod Manager's UI scale.
- **Speed:** per-decision memos for cones, lines, summon points and summon stats.

## Fixed (from the playtests)

- Coup de Grace against incorporeal enemies.
- Turn-based: a cast waits for the unit's own projectile, chain or delayed cast to land before the next decision.
- A swift action no longer takes the place of a better spell quickened by a rod.
- Many more; the [design log](../docs/TACTICAL_AI.md) lists them all (§260-§276).

## Upgrading

- Your settings are kept. A settings file from an earlier version has in-combat dismissal saved off, the old default; it
  is switched on once. The log says so:
  `Settings: in-combat dismissal of the party's own areas is on by default from this version (it can be switched off in
  the panel)`. Switch it off in the panel if you prefer; your choice is then kept.
- Settings files of v0.3.19, v0.5.50, v0.6.70 and v0.9.0 were checked to load with every choice kept.

## Known limitations

- Very large real-time fights (40 enemies and more) can still take up to about two seconds for one companion's decision
  now and then.
- Turn-based only: the wait for a unit's own projectile or delayed cast to land.
- An item counts as one use when a quickened cast and its follow-up are priced together.
- A rod option that walks to a spot is credited with the rod's gain before the walk.
- Enslave Soul: its save penalty counts only for the caster's own control abilities, and a passed save's stagger is
  priced like every stagger.
- Unholy Nimbus: a summon appearing inside the area during the delay, and teleporting allies, are not foreseen.
- Raise Dead's negative levels on the raised ally are not priced.
- Summon competence remains ongoing work.

## Install

Install or update the ZIP through Unity Mod Manager. UMM should show **1.0.0**. Existing settings remain under
`CompanionAI_Pathfinder`. The startup log identifies the package:

```text
[Build] v1.0.0 module=77fef904-e0df-46f8-a5cb-a344a422d317
```
