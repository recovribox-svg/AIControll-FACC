# AI Control - Fully Autonomous Combat Companions v1.0.7

Everything since v1.0.6: fixes from three playtests and a review of the whole mod. All of it works in turn-based and real-time combat
unless noted.

## Auras

- A character that is immune to an enemy's aura, or already passed its save, ignores it completely: it walks in and stays in.
- Walking into an aura that can confuse or stop a character counts that risk, also the harm a confused character may do to your own
  party. A summoned Vrock was sent at a Vescavor, got confused and struck Camellia.
- A character that is not immune does not stay away all fight. If nothing better comes up, it goes in.
- The Vescavor aura as Tabletop Tweaks changes it is understood too. Characters often ended their turns idle near it.

## Smarter play

- **Self buffs after a fight** are really renewed now, one after another.
- **Weapon bonds** are cast once and kept. With Tabletop Tweaks some were cast again nearly every round.
- **Lunge** and other reach, pounce and speed effects count for nothing while the character cannot attack.
- **Help with attacks** counts less for an ally that is confused or held.
- **Teleports:** if the best landing spot is taken or unsafe, the next best ones are tried.
- **Badly hurt characters** also look for a short way out, not only a far one.

## Real time

- No sleep spell on an enemy that an ally is already hitting.
- Fireballs and other bursts are timed by how fast each creature really casts.
- A character decides again when its target walks off, instead of following it across the field.
- An order you give as a fight ends is carried out.

## Also fixed

- Party buffs could stop after five allies who already had them.
- Conscious characters below 0 hit points (Diehard, Ferocity) were skipped by the buff routines.
- Toggles remembered from one save could be switched on in another.
- Part of the pauses in large fights is gone.

The [design log](../docs/TACTICAL_AI.md) has the details (§294-§296), and [the review](../docs/ADVERSARIAL_REVIEW_V106.md) lists its findings.

## Upgrading

Your settings are kept. There are no new settings.

## Known limitations

- The aura changes passed the automated checks but are not yet played. The rest of the build was played: 18 fights in both modes,
  without an AI Control error.
- With some ToyBox versions, drinking the last potion of a stack writes an error to the game's log, and the turn goes on as if nothing was
  drunk. The healing still works. AI Control does not cause this.
- In narrow places some characters cannot get through and wait, and an archer without a clear shot may end a turn without acting.
- Very large fights can still take more than half a second for one companion's decision now and then.

## Install

Fully exit the game, then install the ZIP through Unity Mod Manager's **Mods** tab. UMM shows **1.0.7**, and the log's
first lines read:

```text
[Build] v1.0.7 module=496f2a7c-d6e5-4e96-8e03-ce0b5296e858
```
