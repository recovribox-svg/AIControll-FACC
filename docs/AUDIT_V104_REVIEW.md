# Review of the v1.0.0 to v1.0.5 audit (PR #151)

31 December 2026, Claude. The audit is `docs/AUDIT_V104.md` in draft PR #151 (branch `antigravity/audit-v104`, commit `b72c7dd`); it is not
merged. Each finding was first tried to be disproved against the current code, the decompiled game, the blueprint exports and the mods' DLLs.
All fixes are in commit `65f3866` on development. None has been played.

## Findings

| # | Verdict | Evidence | What was done |
|---|---|---|---|
| 1 | Partially confirmed | `ArmorBondWorth` priced the enchantments that are on against stats that already hold them, so changing them looked like a gain. The second half needs `TabletopTweaks-Base`: the stock +N armour enchantments have no `ArmorEnhancementBonus`, TTT-Base puts one in. | Present enchantments are appraised as absent; a bond is cast again only for what the new cast gains (`BondRules.CastWorth`). Works for both forms of the +N. |
| 2 | Confirmed | `DimensionDoor.jbp` lists the group form first (radius over 2 m) and the first equal offer won. | The form that takes nobody along is asked first and keeps a tie. Passengers cost the danger they are put in and the melee attacks they lose. |
| 3 | Confirmed | `Group == None` on both kinds; `StormlordsResolveActivatableAbility` has `DeactivateImmediately == false`, and the switch-off asked for true. | One element at a time; the one that goes off is named; what is left after it is the next element, not the spell's own; a late end is priced from the next round. |
| 4 | Confirmed | Brilliant energy was taken out of an active weapon's misses although the estimate never held them. | It is only added when it is not on. |
| 5 | Confirmed | Same condition as 3 on `ShieldBashAbility`; the switch-on skipped `IsAvailable` and the lock. | `MayStop` / `MayStart`; the off is priced from the next round. |
| 6 | Confirmed | Chronomancy's `ContingencyCapture.TrySelect` takes the next self-targeted spellbook spell from any command without a game `AiAction`; AI Control's commands have none. | The seven spells have no value for the AI. While one waits, the AI casts no spell that it would take (`ModInterop.ContingencyWouldTake`), in and out of combat. |
| 7 | Confirmed | `AttackMarkGain` was asked about each ally's nearest enemy. | Asked about the marked enemy. |
| 8 | Confirmed | A ground-aimed area has no target of its own, and damage 0 could not be scaled. | Summed over up to eight enemies reached; damage a target took none of counts as new. |
| 9 | Partially confirmed | A style that attacked ends at the unit's next round. The new one then starts, so it is late and not lost. | The gain counts only the rounds that are left. |
| 10 | Confirmed | The game keeps one AI switch for each combat mode; the button wrote the current one. | Both are written. |
| 11 | Confirmed | The dice were only ever switched on, and the gain was applied to every attack. | Switched off when the weapon's own dice are better; priced per weapon by the game's own rule (deity's weapon or Weapon Focus). |
| 12 | Confirmed | `CalculateDamage` rolls dice on the game's generator, and the spell bonuses ignored the caster's element. | The preview is set to maximum, which rolls nothing, and carries the element the spell arrives with. |
| 13a | Confirmed | `SwordSaintPerfectStrike` spends on a hit, the second form on a critical hit. | Charges are counted by hits or critical hits that land. |
| 13b | **Disproven** | `ApplyModes` calls `TurnOffImmediately()`, so an AI switch is immediate. Only the player's own click waits a round. | Nothing to fix. |
| 13c | Confirmed | An active effect was subtracted from attacks it is not in. | Its reach is asked before; haste from a second source keeps its attack. |
| 14a | Confirmed | The pit's waiting time started once a fight. | It starts again after a round without trapped-only enemies. |
| 14b | Confirmed | The pending-cast test left out the size rule. | `AreaEntry.Admits` asks `PitTakes`. |
| 14c | Confirmed | The game puts nothing on a shield without body armour. | Asked before a shield bond is offered. |
| 15 | Partially confirmed | Not new in `f251dde`: concealment was never asked at the priced spot. The blindsight limit is real. | Blindsight, echolocation and the like count by distance to the spot (`SensesWithin`). |
| 16a, 16b | Confirmed | Copies of a spell at different levels shared one key; the mount counted as somebody in the way of its rider. | The key has the level; spots use the mount's body. |
| 17a | Confirmed | The caches kept units and contexts after a fight. | Forgotten with `ClearAttackCache`. |
| 17b | Confirmed | Psionics' Brawler and Gladiator trances and Isekai's fixed d20 were guessed or read in part. | Combat maneuver bonuses and a fixed roll on attacks and saves are read. |
| T1 | Confirmed | `Assembly.GetTypes()` throws on partial folders. | The loadable types are used. |
| T2 | Confirmed | The monster and NPC test needed `Units/` in the path. | Both folder forms pass. |
| T3 | Confirmed | `run.sh` left engine methods throwing. | `--externals` on the engine modules, `MOD_LIBRARIES` for the mods' libraries. This also cures the one blueprint that never loaded (Achaekek). |
| T4 | Confirmed | The check looked for two names in the compiled code. | It asks the real rule about the loaded `ShieldBashAbility`. |

Nothing is "unverifiable here". What only a running game can show is in the playtest list below.

## Playtest

Both modes unless noted.

1. A caster with both forms of Dimension Door: the single form when only the caster has a reason to go. Front-liners stay in melee.
2. A paladin, warpriest or magus with a weapon, armour or shield bond in a fight of five rounds or more, with and without `TabletopTweaks-Base`: one
   cast, no new one each round. A +3 weapon against a demon keeps its +3. No bond on a shield without body armour.
3. Stormlord's Resolve with an elementalist's switches against demons: one element on, a change when the enemies resist it.
4. A shield bash or combat style: switched off and on without flicker; a new style starts by the next round.
5. A warpriest who takes up a greatsword: Sacred Weapon goes off.
6. Chronomancy: the AI never casts Contingency or Temporal Regression. With the player's own Contingency waiting, it does not lose a self buff to it.
7. The AI button off in turn-based, then real time: the character waits for the player.
8. Sword Saint: Perfect Strike lasts longer than before.
9. A second pit in the same fight; a large enemy beside a pit being cast in real time.
10. An invisible character near an enemy with blindsight does not walk past it freely. A mounted archer or caster finds a quiet spot.

## Decisions for the author

1. **Stormlord's Resolve.** The AI now uses it and switches it off when another element is better; the game ends it a round later, and the price counts that. The alternative is to leave it to the player.
2. **Contingency.** The AI leaves the choice of the stored spell to the player and gives the spell no value.
3. **The player's own clicks** on such switches still wait a round, as in the game.
