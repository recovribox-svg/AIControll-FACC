# v0.6.0 items2 playtest, review of PRs #137–#140 and review6 (5 December 2026, Claude)

The author played `items2` (item reading slices 0–2) and asked Claude to review and integrate Antigravity's open draft PRs,
fix what the logs show, and release the result. Read with `docs/TACTICAL_AI.md` §257 and the
[receipt](competence/V060_REVIEW6_CHECKS.json).

## 1. Inputs

- `Log.txt` (5,127 lines, SHA-256 `482bb949…`) and `combatLog.txt` (15,525 lines, SHA-256 `1fe72a41…`). Private, not committed.
- Startup: `[Build] v0.6.0 module=bced2d6d-bc56-4b43-a1e1-247be01475fa`, the `items2` package (`b4f7a73`). A new settings file
  was created at start (defaults). 13 patches loaded.
- No AI Control exception. The only errors are WrathPatches' `OwnerBlueprint` lines, as before.

| Fight | Mode | Decisions | Commands issued / ended | Slowest decision |
|---|---|---|---|---|
| 1 | turn-based | 195 | 101 / 101 | 727 ms |
| 2 | real time | 1,047 | 190 / 192 | 543 ms |
| 3 | real time | 297 | 83 / 83 | 887 ms (Orvath, shadow scroll breaths) |

## 2. Diagnosis

### 2.1 Cloudkill scrolls did nothing (defect, fixed)

Seelah used `Item:Cloudkill` five times (values 16.2, 181.8, 115.8 and two more). The combat log has no Cloudkill save or
damage on any enemy; the only Cloudkill lines are six "immune" lines for the party's own Retriever, Coloxus and Omox.

- The enemies hit by the reading were mostly demons, immune to poison (`ImmunityToPoison`: `BuffDescriptorImmunity` Poison).
  Slice 2 reads that correctly: the decision rows show `Brimorak is IMMUNE to Cloudkill` and the same for Babau, the
  Mournful Shadow and the elemental.
- The remaining value came from the Cultists' Constitution damage (1d4 a round, Fortitude half), counted for the whole fight
  (4.7 rounds).
- But `CloudkillArea` drifts (`AbilityAreaEffectMovement`, 10 ft a round). The game moves it along its **main target's
  orientation** (`Quaternion.Euler(0, MainTarget.Orientation, 0) * forward`), in real time only. `TargetWrapper.Orientation`
  is a point target's explicit orientation, else the aimed unit's own facing. Seelah aimed at enemies who faced the party,
  so each cloud rolled off them towards the party, onto our poison-immune summons. Its buff (`AbilityAreaEffectBuff`) is
  removed when a unit leaves, and the Constitution damage ticks only after a round inside: nobody stayed that long.

### 2.2 A Dragon's Breath caught Camellia walking into it (defect, fixed)

Fight 3, real time: a Shadow Demon's `Dragon's Breath (Green)->Nabasu` was issued turned past Omox, Coloxus and the
Retriever; Camellia was not in the cone then. 0.5 s before the breath went off, Camellia was sent to a Coup de Grace on the
Succubus and walked 13.6 m through it (24 acid, failed Reflex). Real time shared pending bursts and lasting areas with other
walkers, but not cones or lines being cast.

### 2.3 Other friendly damage (no change)

- Fight 2: another Dragon's Breath on Camellia (27) was issued turned past her one decision before she was dominated; the
  Coloxus' disease ticks on dominated Camellia (2/3/4 stat damage) are what PR #137's turned-ally stat-damage cost now
  prices; dominated Camellia hit Wenduag (6) while the enemy controlled her.
- The Bandit's Bomb of Paralysis on dominated Camellia is control on a turned ally, allowed by design.

### 2.4 What worked

- Turned-ally protections held: follow-up attacks on dominated Camellia stopped, attacks of opportunity skipped.
- Bomb of Paralysis (22 throws): 30 failed enemy saves.
- Orvath's Greater Shadow Evocation scroll breaths (8 casts) as separate options.
- `[Unused]` verdicts: 45 rows, all healing potions not needed at the time.
- Not exercised: Potion of Invincibility and Scroll of Instant Recovery (not carried).

## 3. Review of PRs #137–#140

All four were reviewed against the game's code (decompiled `Assembly-CSharp`) and the blueprint exports, and merged on a local
branch: the code merged cleanly, only the docs needed reconciling.

- **#138–#140 (item reading slices 0–2):** the readers match the game. Checked in detail:
  - the Hit Dice condition (`ContextConditionHitDice`: character level at most the bound, no shared value), the kill only in a
    round list, and the kill priced at the hit points left;
  - `HalfIfSaved` only inside a save's own list (as `ContextActionDealDamage` halves only when that save passed);
  - shared-value DCs and bonuses through `SharedValueRange`;
  - Paralyzing Bomb's splash gated by the attack on the aimed target (no miss effect);
  - `HealUnit(ToFullHP)` heals undead too.
- **70 readings changed** in the audit, all from the slices' readers: e.g. Glitterdust (activated control), Fester (anti-heal),
  Faerie Fire and Symbol of Revelation (reveal), Resonating Word (scheduled rounds), the Cauldron Witch and Azata mental-stat
  buffs (buff parts). Personal abilities that act on the enemies around their caster (`AbilityTargetsAround` Enemy, e.g. One
  with the Wild's Demoralize) are no longer counted as helpful. Fusion matrix byte-identical; 41 of 41 keep-unread items stay
  unread.
- **#137 (review5):** correct. Note: its permanent-affliction veto (Petrification, Baleful Polymorph, Insanity, Blindness)
  refuses a cast that can reach a companion at any chance, stricter than the 1 % rule for permanent death. Summons are exempt.
  Followed up in v0.6.70 (`docs/TACTICAL_AI.md` §258): the threshold is kept (a natural 1 always fails a save, so the
  1 % rule refuses the same casts); effects that end with the fight or on any heal no longer count as permanent.
- **Defect:** the Cloudkill valuation (2.1). Fixed in review6.

## 4. Corrections (review6, `549d28f`)

1. **Drifting areas** (both modes for the aim, real time for the value):
   - `MovingAreaAim`: a cast whose area drifts is aimed at the same spot as a point facing away from its caster, so the cloud
     moves through the enemies beyond instead of along an enemy's facing.
   - `MovingAreaRules.StayRounds`: its area buff counts only the rounds the moving circle covers the bearer (a unit at the
     centre: 2 rounds; just behind it: 0). Turn-based keeps the area's duration: the game moves it only between turns.
2. **Pending cones and lines** (real time): a cone or line being cast is registered as a pending area with the native
   recipient query of its aim (`AoeDangerAnalyzer.RegisterPendingProjectile`). Other AI units' walks price walking into it;
   it is kept 1 s after the cast acts. Units it cannot affect (Selective, enemy-only) are left out by the same query.

## 5. Checks (`549d28f`)

- Release 0 warnings; 1,436 unit tests (+10 `MovingAreaRulesTests`) and 27/21/3 script tests.
- ProfileAudit exit 0 on the packaged DLL: 84 sections, 2,083 checks, 0 failures. New `V060-REVIEW6` 6/6. `ITEM-READING`
  46/46, `CARRIERS` 29, `PERIODIC` 13, `BUFF-CONTEXT` 39 with 0 bytes on 10,000 warm calls. Every other line equals the merged
  PRs; the Fusion matrix is byte-identical to development.
- Harnesses 98/14/10. SigDump 2,176: +11 references, all in the supplied game assembly.

## 6. Replay

Install `release/CompanionAI_Pathfinder_v0.6.0.zip`; the log must show
`[Build] v0.6.0 module=38605be9-fb24-408a-9a68-2f19be43ee90`.

**Real time**
1. Give a companion Cloudkill scrolls (or a Cloudkill caster) against non-demon enemies. The cloud should drift away from the
   caster, through the enemies; enemies inside take Constitution damage or saves. Against demons the scroll should not be
   chosen for its poison.
2. With a dragon-breath summon (Shadow Demon) and melee companions, watch for a companion walking into a breath being cast:
   its walk should go around it or wait (`... (being cast)` in the walk notes).

**Turn-based**
3. Cloudkill on a group: the cloud stays put during turns; check its ticks on the enemies' turns.
4. Repeat the items2 checks: Paralyzing Bomb splash, Greater Shadow Evocation scrolls, Glitterdust, Fester, Faerie Fire.

Send `Log.txt` and `combatLog.txt`.

## 7. Next

- The author plays v0.6.0.
- Antigravity resumes the item reading plan at **Slice 3** (shape-changing), from development after `549d28f`.
