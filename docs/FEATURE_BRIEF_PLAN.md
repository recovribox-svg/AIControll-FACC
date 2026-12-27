# Feature brief: findings and plan (27 December 2026, Claude)

The author's brief asks for four features, with the feasibility checked first and the scope confirmed before any code.
This page is that check. **Batch A (features 1 and 2) is implemented** in `21e454f` ([TACTICAL_AI.md](TACTICAL_AI.md) §281), not
played; batches B and C wait for the author's approval. Everything was read from the game's code, the stock blueprints and
AI Control's source at `aa5c633`; nothing was tried in game.

| Feature | Feasible | Size | Risk | Recommendation |
| --- | --- | --- | --- | --- |
| 1. Switch: no healing of allies | Yes | Small | Low | Do it as asked |
| 2. AI on/off from the game's screen | Yes, with the game's own AI button | Small | Low to medium | Reuse the button; build no new one |
| 3. Switching to claws | Yes | Medium | Medium | Extend the weapon-set switch that exists |
| 4. Reading enemies, counter-buffs | Mostly there already | Small to medium | Medium (values change for everyone) | Close three gaps; no new scanner |

## 1. No healing of allies

**Design**
- One switch per character, off by default. It is a new field in the character settings, so older files load unchanged.
- When it is on, the character restores hit points to nobody but itself. This covers spells, scrolls, wands, class abilities
  (Lay on Hands, Healing Hex, channels), potions handed over, and healing a dying companion.
- The test sits where the engine asks whether a heal applies to a recipient, so every route goes through it.

**Cases to settle, with my choice**
- *Area heals:* still allowed when they pay for themselves. Only the character's own healing and any harm to undead count;
  allies' healing counts as nothing.
- *Heal threshold slider:* stays visible and active, because it also decides when the character heals itself. This is why
  a 0 % slider cannot replace the switch.
- *Removing conditions, restoring drained stats, buffs with fast healing:* still allowed. They are not hit-point healing.
- *Raising the dead:* keeps its own switch.
- *Summons:* follow their summoner.

## 2. AI on/off from the game's screen

**What the game has**
- The action bar's AI button (`ControlCharactersVM.OnAiClick`) acts on the **selected characters**. It is not one global switch.
- It flips `UnitEntityData.IsAIEnabled` for each of them. The button's look is read again every frame from the same value
  (`IsInAiState`).
- The controller interface goes through `PartyCharacterVM.SetAi`.
- Today the button does not switch AI Control off. AI Control replaces the brain before the game looks at that value.
- The game stores the value twice, once for real time and once for turn-based.

**Options**

| | Use the game's button | Draw a new button |
| --- | --- | --- |
| Appearance and tooltips | Already there, on mouse and controller | Needs art, layout and interface scaling |
| Loading, area changes, resolution | Handled by the game | Must be rebuilt by the mod each time |
| Clash with other interface mods | Low | Higher |
| Per character | By selection | Could sit on each portrait |

**Recommendation: use the game's button.**
- A click changes each selected character's "AI Control" setting, the one in the mod's panel, and saves it. The button
  shows that same setting, so panel and button cannot disagree.
- Switching off also clears the game's own value for that character. The game's autopilot then does not take over; the
  player does. A command already under way finishes.
- Pets are selected like anyone else, so they work the same way. Summons keep the summon setting.
- For the main character, switching on also turns on "Control main character" if it is off. Otherwise the button would
  light up and do nothing.
- Each game method is patched separately and is optional: if one is missing, the rest of the mod still loads.

**To check in game:** the click in turn-based mode during a turn, and the look with several characters selected in
different states. The game shows "on" only when all of them are on.

## 3. Switching to claws

**What exists**
- "Mixed" characters already switch between melee and ranged sets, with a price for the move action and a two-round hold.
- Empty sets and natural weapons are skipped on purpose.
- v1.0.3 already prices a claw routine by the game's rules: two full attacks instead of a main hand with later, weaker ones.

**The game's rules**
- Changing sets is a move action in both modes. A melee character therefore gives up its full attack that turn in
  turn-based mode, and the switch has to earn that back.
- Claws are the "empty hand" weapon (`EmptyHandWeaponOverride`, on 113 stock features and buffs, among them monk strikes).
  They count only with nothing in the hands.
- A character has four weapon sets, so most characters have an empty one.
- Changing sets is forbidden in a form that replaces the equipment (`IsEquipmentSetChangeForbidden`).

**Design**
- The empty set becomes one more set to compare: for "Melee" against the held melee set, for "Mixed" against both.
  "Ranged" is unchanged.
- It is offered only when real claws are active, or a free claw toggle can switch them on in the same turn. Bare fists
  never qualify.
- The comparison uses each side's own damage, attack count, critical range and damage reduction on the actual target.
  A lost shield is charged at what its armour class is worth now.
- The existing hold stays. When claws end, the character goes back to its best set without waiting for the hold.
- Not offered in a full form, or while Spell Combat is in use.

**Main risk:** flapping between sets, or dropping a magic weapon whose special abilities the price does not fully read. The
estimate for the inactive side errs low, so claws must win clearly.

## 4. Reading enemies and counter-buffs

**Most of this runs today.** Each round AI Control lists every enemy's usable spells with uses left, picks the most
harmful, and prices buffs against it.

| Brief asks for | State |
| --- | --- |
| Threat summary, cached per round | Exists (`EnemyThreat`) |
| Resist and Protection from Energy against known elemental spells | Exists; v1.0.3 made chain spells count their jumps |
| Death Ward, Freedom of Movement, Remove Fear, Delay Poison, See Invisibility, True Seeing | Read and priced by what the enemies can do |
| Protection from Evil and the like | Armour and saves are priced. **The immunity to domination is not read** |
| Mind Blank, Unbreakable Heart | Priced by the share of enemies with such effects, **not by how dangerous those spells are** |
| Lowering an enemy's armour class when the party keeps missing | Read, but at a **flat 4 % a point whatever the party's hit chance** |

**Proposed changes**
1. *Domination:* Protection from an alignment blocks Dominate Person, Dominate Monster and similar spells from casters of
   that alignment. When such an enemy has one ready, count the chance of losing the ally times what that loss is worth.
2. *Save bonuses:* price them against the enemies' actual spells: how much less often the ally fails, times the spell's
   harm. The part for typed protections already works this way.
3. *Armour class:* price a point by how much more often the party's weapon users would hit. At a 30 % hit chance a point is
   worth about twice what it is at 60 %. It is worth nothing where only a natural 20 hits even after the penalty. The same
   figure covers the brief's "hit chance below 35 to 40 %" without a hard limit.

**Not recommended**
- *A fixed bonus for a character who is the only one with the counter.* It would raise a buff above its real worth.
- *A separate urgency factor.* The three prices above already rise with the danger.

## Order of work

Each batch is separate, tested and playable on its own:
1. **Batch A:** features 1 and 2. They change no combat values. Done in `21e454f`.
2. **Batch B:** feature 4's three prices. Done in `93437e0` (`docs/TACTICAL_AI.md` §283).
3. **Batch C:** claws. Done in `93437e0`.

Batches B and C change decisions. The author played v1.0.3 review3 before them; review4 has both.
