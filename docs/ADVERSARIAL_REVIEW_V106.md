# Adversarial review of the whole mod (v1.0.6)

1 January 2027, Claude, at the author's request. Base `6fc9ea6` (v1.0.6). Fixes in `2d1c3ae`, on development as v1.0.7-dev review1. None has been played.

Method: assume each part is wrong and try to show it, against the decompiled game, the blueprint exports and the two v1.0.6 playtest sets. A suspicion
became a finding only with a path from a real caller to the wrong result. What could not be shown is listed as open or as a note.

## Confirmed and fixed

| # | Mode | Finding | Evidence | Fix |
|---|---|---|---|---|
| 1 | After a fight | Self buffs of units that were busy when the fight ended were queued and never cast; every other unit got one buff and no more; a toggle the AI had ended (a psionic trance) was not looked at again | `AiBrainController.ForceTick` skips groups out of combat, and the queue was read only from there. 4 units queued in the two logs, none served | `PreBuffUpdater` serves the queue: one buff at a time, each once a break, not in a dialogue, cutscene, pause or on the walk, not for summons. A new fight empties it |
| 2 | Real time | The end of a fight cancelled every command of a companion, also an order the player had just given | `HandleObjectLeaveCombat` called `InterruptAll()` | Only the AI's own commands |
| 3 | Both | A turned cone or a walk to line up a line that was tried and not taken left its friendly-fire veto, death-trigger cost and note on the decision; a gather spot left the veto | `ScoreAbility` writes them to the context; the straight result was kept without them | Put back when the try is not taken |
| 4 | Both | A party buff stopped after five allies, counting those who already had it, so later allies were not valued | The party-buff loop in `ScoreAbility` | Only recipients who still need it take one of the five places |
| 5 | Both | Critical range and multiplier were kept per weapon, not per wielder: in one frame a weapon seen on two units gave the first one's feats to the second | `CritStats` key | Keyed by wielder and weapon |
| 6 | Both | Attack modes of archer blasts ignored other mods' toggle locks | `ChooseBlastModes` skipped `ToggleLockRules` | It asks them, as all other routes do |
| 7 | Both | The best teleport aim was dropped when its one landing was taken or unsafe, although the next aim was good | Derakni's Dimension Door, "no verified safe teleport landing" | The best three aims are tried in order, for approaches and escapes |
| 8 | Both | Toggles the AI had ended in one save could be switched on in another loaded in the same session | `s_EndedIn` was static and never tied to a game | Forgotten when the player object changes |
| 9 | Out of combat | A conscious unit below 0 hit points (Diehard, Ferocity) was treated as down by the buff routines | `HPLeft <= 0` in seven places | The game's `IsConscious` |
| 10 | Real time | `Math.Abs(int.MinValue)` throws for one hash in four billion | `GetUnitPhaseOffset` | Masked |
| 11 | Both | The party's attacks on an enemy were priced again in every decision to value an armour penalty | Appraise Foe 46 ms and Aid Another 55 ms on average in slow decisions | Kept for the round while the enemy's armour class and the party stay the same |
| 12 | Log | Korean log texts in `Main` and the brain patches | Source | English |

## Looked at and sound

- **Entry points and commands:** all Harmony patches, event subscriptions, `CommandDispatcher`, `CommandTrace`, the turn-based and real-time drivers, summon control, mount
  handling, mod interop, settings loading, the panels.
- **Decision pipeline:** `TacticalEngine.cs` completely, the context, the drop model, and the partial classes for toggles, modes, rods, boosters, kineticist, Magus, maneuvers,
  death triggers, teleports, spots, reach, carriers, marks, pits, weapon effects, grapples, swarms, counter-buffs, approach checks, leaps.
- **Memory:** the lifetime of each per-frame, per-round and per-fight cache, and every static collection that is never cleared.
- **Everything changed since the last outside audit** (`65f3866` to `51364da`).
- **Patterns over all live code:** division by a possible zero, `Single` and `First` on possibly empty lists, mutated shared context, missing null checks on views, broad
  catches that hide a wrong value.

## Not read line by line

Scanned for the patterns above and covered by tests and the offline audit, but not read completely: the three `BuffParts` files, about half of `TacticalEngine.Buffs.cs`,
`CombatMath.Carriers`, the last parts of `WeaponBond`, `Shifter` and `Griffon`, and the type tables of `AbilityClassifier`.

## Open

- **Speed.** Orvath's decisions, with over 100 abilities, still take 200 to 500 ms at times (992 ms once, turn-based). Finding 11 takes out a known part. The rest is spread over many
  abilities at 5 to 15 ms each, without one cause.
- **Mod switched off during a fight:** toggles the AI had started stay on, and the end of that fight is not noticed.
- **Hand-edited settings:** the spell policy and range values are not checked against the allowed ones. The panel can only write valid ones.

## Notes, no wrong result shown

- `ExecuteToggle` switches the old toggle off before the new one is known to have started.
- `BuffStackingAnalyzer` leaves out the multiplier of `AddContextStatBonus`.
- Cleave is valued without asking whether the estimate came from a bow.
- In real time a group teleport waits while any passenger is moving.
- `AbilityClassifier.HasElementResistance` has no caller.
