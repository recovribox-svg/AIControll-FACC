# v0.5.80 review3 playtest review & review4 fixes (4 December 2026, Antigravity)

Review of the played `v0.5.80 review3` test build (`2ddd5e7`) across the author's Mastermind playtest sessions (`Playtest v0.5.80`), plus dominated-ally protection (companions & driven summons), `Aid Another` guards, and `Demoralize` already-shaken tightening on branch `antigravity/v0580-review3-playtest` at frozen source commit `65b66b9` (based on `8cf1ec2` on `claude/dreamy-pasteur-b9h3rn`).

**Not played (`gameplay: unplayed`).** Test package: `test-builds/AI-Control-FACC-v0.5.80-dev-review4-65b66b9-UMM-test.zip`, MVID `0640f130-fb7d-485f-92f5-7a5f482e678a`, UMM **0.5.80**. Verification receipt: [checks](competence/V0580_REVIEW3_PLAYTEST_CHECKS.json).

**Claude's review (4 December 2026): see [section 6](#6-claudes-review-and-review5-4-december-2026-claude).** The `review5` package
(code `b889137`) replaces the unplayed `review4`, which stays in git history at `57db692`.

---

## 1. Session & Logs (`review3`, `2ddd5e7`)

- **Played build:** `v0.5.80 review3` (`2ddd5e7`), startup module `bd57f847-a97d-44d8-90eb-dcd65d0548de`.
- **Log health:** **0 AI Control exceptions** across all three UMM logs (all unrelated errors were `WrathPatches` `ChannelPositiveHarm`: 2 in session 1, 2 in session 2 part 1, 0 in session 2 part 2):
  - `Log-session1-mastermindsave.txt`: 412 issued / 412 ended (`mode=TB 408`, `mode=RT 5`), `MobilityWalkFits` withheld Mobility 18x; `Shadow Demon` at `L205` no longer reported bare `Shadow Conjuration`/`Shadow Evocation` unread; `CL1` logged 0 friendly hits on dominated allies.
  - `Log-session2-part1-mastermindsave-manyturnskips+aidanother.txt`: 285 issued / 285 ended (`mode=TB 286`, `mode=RT 1`), `MobilityWalkFits` withheld Mobility 37x.
  - `Log-session2-part2-mastermind.txt`: 682 issued / 682 ended (`mode=RT 683`), `MobilityWalkFits` withheld Mobility 54x; `HealOrder` fired live (`L2791`: `Cure Moderate Wounds->Tripper(heal) (18, spell) before Item:Cure Critical Wounds->Tripper(heal) (21.9, potion) - spells, abilities, potions, scrolls, wands in that order`).

| Input file (not committed) | Size (bytes) | SHA-256 |
|---|---|---|
| `Log-session1-mastermindsave.txt` | 927,849 | `02c424b7ee161877b4e25c84b98b39f28218bbb750c31fa1e6002a54c751aaa9` |
| `Log-session2-part1-mastermindsave-manyturnskips+aidanother.txt` | 639,445 | `24f9bdf273107a4c40a659055d96962d3697e6694d642cc616c9f32b1e501ed8` |
| `Log-session2-part2-mastermind.txt` | 1,523,854 | `5d6b00b4f70309cca2466034b9ce8ff5e2df413c05ab1fd6c4ef59ad22503da5` |
| `CombatLog-session1-mastermindsave.txt` | 863,080 | `44eaa28eac8500e71e89d22ae3e63a75eb82e2c3e8bb5bb897ac72f73ee64d41` |
| `combatLog-session2.txt` | 1,788,263 | `52d1f741dd0e594b80478d28e82a3a047658e2adb838f973909ebfaabb9c5c49` |
| `feedback.txt` | 1,788 | `f4f32d4de1e215d9902a3afd821735c7190fb62e05b72735747b2a7bdb9ec0dc` |

---

## 2. Root-Cause Diagnosis

### 2.1 Turn skips (`s2p1` 66 `[SM...] => END TURN` lines)

All **66** full-turn skips in `s2p1` (`[SM...] => END TURN`) occurred in legitimate low/zero-value situations:
1. **44 skips with sub-threshold candidates (`0.0–0.7`):** only low-value fallback casts (`Mirror Image=0.1–0.3`, `Flare->Kerdrin=0.4–0.5`, `Command->Greater Shadow Demon=0.2`, `Profane Invocation=0.7`) scored positively because weapon attacks were worth `0.0`:
   - `Kerdrin the Mutineer` reached **AC 32** (`CL2 L6523–6543`, Lann `+7` hit Bonus rolling against AC 32).
   - `Greater Shadow Demon` was **Incorporeal** (`CL2 L9342–9361` `(Immune): Incorporeal`, `s2p1 L610/L632/L1051/L1280/L2012/L2276/L2435` `IMMUNE | Immune to weapon damage` with non-magical Masterwork weapons).
2. **22 skips with empty candidate lists (`::  => END TURN`, e.g. `s2p1 L1518`, `L1661`, `L1666`, `L1724`):** crowded bottlenecks covered by `Corrosive Bomb` (23 issued casts) and `Grease` (4 issued casts) left melee attackers with no safe non-negative approach (`around Corrosive Bomb` / `[AoeDanger]` at 98%–100%).

### 2.2 `Aid Another` & `Demoralize` (`feedback.txt`)

- **Mod `Aid Another` debuffs:** the enemy-targeted variants (`Aid Another - Distracted Attacks`, `Aid Another - Distracted Defending`) apply `-2` Attack / `-2` AC with **0 stacking** across 38 `CL2` lines (`CL2 L4912`, `L5656`, etc.). Their mod components (`?ACBonusAgainstNotCaster`, `?AddTargetAttackRollTrigger`, `s2p1 L1241–1243`) lacked a `Harmful` flag and were unread by `BuffEffectAnalyzer`, causing `ScoreAbility` to treat them as unread `0.15` marks (e.g. `Vrock` picking `Aid Another->Greater Shadow=4.5` at `s2p1 L1239`, archer `Aeiluvetar` walking into melee at `s2p2 L5372–5373`, and `Shadow Demon` marking dominated `Camellia` at `s2p2 L5538`).
- **`Demoralize`:** native `Demoralize.RunAction()` only extends Shaken duration without stacking `-2`. Existing `ScoreAbility` scoring was already appropriate when real attacks were `0.0` (`Kerdrin`/`Greater Shadow Demon`), and already checked `enemy.Buffs.HasFact(b)` per blueprint, but missed `UnitCondition.Shaken`/`Frightened`/`Cowering` from other sources (`Dirge of Doom`, `Frightful Presence`, etc.) when no Demoralize upgrade existed.

### 2.3 Dominated companions & driven summons (`combatLog-session2.txt`)

AI-driven summons already go through `TacticalEngine` (`TurnedAllies`), EXCEPT **five gaps** led to friendly damage against dominated `Aeiluvetar` (**161** damage in `CL2`, fatal at `L36280`) and dominated `Camellia` (**142** melee/summon/AoO/Spores damage + **24** from `Aeiluvetar`'s bow = **166** total):
1. Native `UnitAttack.UpdateTarget()` auto-retargeted remaining iterative swings onto an adjacent dominated ally when the original target died (`CL2 L35765`, `L35951`, `L41544`, `L41762`, `L44527`).
2. Native `UnitCombatState.AttackOfOpportunity()` automatically struck dominated companions on movement/provocation (`CL2 L31951–36272`, `L42340–42433`).
3. Enemy `-AC` / unread marks hit dominated allies (`Shadow Demon`'s `Aid Another - Distracted Defending->Camellia` at `s2p2 L5538`, reducing Camellia's AC at `CL2 L44543`).
4. `EvaluateCharge`, `SparesTurnedAlly` (`IsCharge`), `AddClosingCandidates`, and `AddTooFarAdvances` did not filter `ctx.TurnedAllies`.
5. `Vrock` `Spores` caught dominated `Camellia` (`s2p2 L3610`, `L5431`, `L5442`) via Claude's `coverage3` `turnedCost` AoE rule — **explicitly kept per author decision #3**.

---

## 3. Fixes Implemented (`65b66b9`)

### Author decisions resolved
1. **Mid-Full-Attack retargeting (`UnitAttack.UpdateTarget`) — YES:** added `TurnedAllyAttackRetargetPatch` (`GameInterface/TurnedAllyPatch.cs`, `TurnedAllyRules.BlockFollowUpRetarget`) for non-player commands on units driven by `CustomBrainPatch.DrivesUnitNow` (party companions and AI-driven summons). When `UpdateTarget()` switches `Target` onto an `IsTurnedAlly` unit, postfix redirects to the nearest conscious non-sleeping non-turned enemy in reach or returns `false` to stop remaining swings.
2. **Attacks of Opportunity (`UnitCombatState.AttackOfOpportunity`) — YES (author revised):** added `TurnedAllyOpportunityAttackPatch` (`GameInterface/TurnedAllyPatch.cs`, `TurnedAllyRules.SkipOpportunityAttack`). Fast-paths on `TacticalEngine.IsTurnedAlly(target)` and skips AoOs (`__result = false`) when `CustomBrainPatch.DrivesUnitNow(attacker)` is true (both TB & RT, companions & AI-driven summons).
3. **Harmful AoEs catching dominated companions — NO (keep Claude's `coverage3` rule):** `TacticalEngine.cs:5144` `turnedCost` rule preserved untouched.
4. **`Aid Another` & `Demoralize` — YES / selective:**
   - **Marks & `-AC` debuffs (`EnemyMarkRules`, `TurnedAllyRules.SkipEnemyBuffOnTurnedAlly`, `TacticalEngine.Buffs.cs`, `TacticalEngine.cs`):**
     - Exposed `DebuffShareOfWithPenalties` / `DebuffShareInWithPenalties` (keeping unique `DebuffShareOf` for `StaticDebuffCheck`) so readable enemy marks read their true penalties.
     - Skipped pure `-AC` debuffs and unread marks on `ctx.TurnedAllies`, while keeping crowd control and `-Attack`/`-Damage`/`-Saves` debuffs.
     - Capped costless, unread Standard/FullRound marks at `CostlessStandardMarkShare` (`0.06` per round, `0.03` when no other party unit engages that target) and `1` round (`EnemyMarkRules.UnreadStandardMarkShare`, `UnreadStandardMarkRounds`), guarding against double unengaged halving.
     - Blocked ranged companions from walking into melee (`<= 2.5 m`) solely for a mark or minor 1-shot debuff (`EnemyMarkRules.BlockRangedMeleeMarkWalk`), and blocked teleport approaches solely for costless enemy marks (`EnemyMarkRules.AllowTeleportForMark`).
   - **`Demoralize` (`DemoralizeRules.SkipAlreadyShaken`, `TacticalEngine.Martial.cs`, `TacticalEngine.cs`):**
     - Added `AlreadyShakenOrWorse` (`UnitCondition.Shaken`, `Frightened`, `Cowering`) and `HasDemoralizeUpgrade` (`HellknightFearsomeness` within 3 m, `FrighteningThug`, `ShatterConfidence`, `TricksterPersuasionParalyze`) so bare `Shaken` is skipped when the enemy already has Shaken or worse from any source and no upgrade can apply.

### Straight bugfixes (`TurnedAllies`)
- Skipped `ctx.TurnedAllies` in `EvaluateCharge`, `AddClosingCandidates`, and `AddTooFarAdvances`, and included `profile.IsCharge` in `SparesTurnedAlly` (`TacticalEngine.TurnedAllies.cs`, `TacticalEngine.cs`).

---

## 4. Verification on `65b66b9`

- **Release build (`CompanionAI_Pathfinder.dll`):** `0 Warning(s)`, `0 Error(s)`, `1,566,208` bytes, MVID `0640f130-fb7d-485f-92f5-7a5f482e678a`, SHA-256 `862a8e746bc1d6509c52434c076426311df7b0f27d49adaa89f09aa92fcefa2a`.
- **Unit tests (`CompanionAI.Tests`, Release):** **1,381 passed, 0 failed, 0 skipped** (`+8` new tests in `tests/CompanionAI.Tests/V0580Review3Tests.cs`).
- **Script tests:** `BlueprintInventory` 27, `InvocationLedger` 21, `ProfileAudit` 3 — all OK.
- **ProfileAudit (`44,819` loaded, `1` allowed failure `AchaekekSacredWeaponFeature.jbp`, `4,808` abilities, `0` errors):**
  - `V0580-REVIEW3`: **14/14 checks, 0 failures** (`tools/ProfileAudit/V0580Review3Check.cs`).
  - Existing suites: `V0580-REVIEW2` 24/24, `V0580-REVIEW` 28/28, `DANCE-FLASH` 29/29, `V0550-REVIEW` 44/44, `AUDIT-V050` 43/43, `STATIC-DEBUFF` 17/17, `COUP-REACH` 32/32, `TELEPORT-APPROACH` 12/12; 0 `FAILED` lines across all outputs.
  - Baseline diffs vs `8cf1ec2`: `fusion.diff` 0 lines, `summon_kits.diff` 0 lines, `report.diff` only `+V0580-REVIEW3` block plus minor `BLOCKLIST cost` timing variance (`4,808` ability rows byte-identical).
- **Native harnesses:** `ToggleCosts.Native` 98/0 (+ `PSIONICS-SCOPE`), `TomeBurn.Native` 14/0, `ToyBoxSpend.Native` 10/0.
- **SigDump:** `2,160` signatures (`+1` `Assembly-CSharp` field `Kingmaker.Controllers.Combat.UnitCombatState::Unit`, `0` removed).
- **Package:** `test-builds/AI-Control-FACC-v0.5.80-dev-review4-65b66b9-UMM-test.zip` (`637,748` bytes, SHA-256 `09583292a617e8d8efba6e9e8e4ac591db250fff3729e0afd7be071e596ae512`, `gameplay_status: "unplayed"`).

---

## 5. In-Game Replay Steps (TB & RT, unplayed)

1. **Dominated ally AoO & full-attack retarget (companions & driven summons):**
   - Let an enemy Dominate a party companion next to another real enemy and melee companions/driven summons (e.g. `Vrock`, `Shadow Demon`).
   - Kill the real enemy mid-full-attack: confirm the attacker either redirects remaining attacks to another real enemy in reach (`redirected remaining attacks...`) or stops remaining swings (`stopped remaining follow-up attacks...`), never hitting the dominated ally.
   - Move the dominated ally past AI-driven companions and driven summons: confirm AoOs are skipped (`skipped attack of opportunity against dominated ally...`), while `Vrock` `Spores` still weighs `turnedCost` as before.
2. **`Aid Another` & `-AC` marks:**
   - Have a ranged archer (e.g. `Aeiluvetar`) and driven `Shadow Demon` hold `Aid Another - Distracted Attacks/Defending`: confirm `Aeiluvetar` no longer walks into melee just to use `Aid Another`, neither uses `Aid Another` against a dominated companion, and attackers prefer real attacks over `0.03–0.06` unread `Aid Another` marks.
3. **`Demoralize` with existing Shaken:**
   - Apply `Shaken` from another source (e.g. `Dirge of Doom`) on an enemy without Fearsome/Thug/Shatter Confidence/Trickster paralysis on the caster: confirm AI skips redundant bare `Demoralize` and uses useful attacks/debuffs instead.

---

## 6. Claude's review and review5 (4 December 2026, Claude)

Code `b889137` over `65b66b9`, author-approved; both modes; **not played**. Package
`test-builds/AI-Control-FACC-v0.5.80-dev-review5-b889137-UMM-test.zip`, MVID `00ca4f94-0f6e-4846-8110-dbdac2429557`, UMM **0.5.80**. It replaces the
unplayed `review4` (in git history at `57db692`).

### 6.1 Review against the game

- **Attacks of opportunity:** the game's `UnitCombatState.AttackOfOpportunity` has one overload. The prefix leaves it
  alone unless the target is a dominated party member (original faction the player's, current faction changed) and the
  attacker is a unit AI Control drives now. Units the player controls, enemies and the dominated ally keep their attacks
  of opportunity. The engine's own path-risk queries (`simulate: true`) aim at the party's own units, so they are unchanged.
- **Retargeting:** the game's `UnitAttack.UpdateTarget` runs before each iterative attack and on every tick between
  them. When the target dies, falls unconscious or leaves reach, it picks the nearest conscious, non-sleeping, targetable
  remembered enemy within 5 ft of reach. The postfix repeats that search without dominated allies, with the same
  turn-based reach rule, and otherwise ends the attack the way the game does. An attack the player ordered is left alone.
- **Demoralize:** the game's `Demoralize.RunAction` only extends its own Shaken buff. The penalty comes from the Shaken
  condition, so a second source adds none, and Tabletop Tweaks adds no fear stacking. Hellknight Fearsomeness's 3 m is
  `UnitEntityData.DistanceTo`, which is `GeometryUtils.MechanicsDistance`, as used here.
- **Marks read by their penalties:** of the 67 stock marks in the audit report, only the Assassin's Death Attack has a
  readable penalty (-2 attack). Its share moves from 0.15 to 0.17.
- **Checks on `65b66b9` reproduced:**
  - Release 0 warnings; 1,381 unit tests.
  - Audit report equal to `8cf1ec2` apart from the new section; Fusion matrix and summon detail byte-identical.
  - Harnesses 98/14/10, after one re-run of the known BUFF-CONTEXT allocation flake (3,760 bytes in the offline host).
  - SigDump +1 (`UnitCombatState::Unit`).
- **Package:** the DLL matches its identity file and gives the same audit report as a local build of `65b66b9`. It was
  built with SDK 10 (Roslyn 5), whose iterator code decompiles differently from SDK 8 builds.

### 6.2 Changes (review5)

1. **The mark cap covers one-round marks only (author-approved).**
   - Before: the 0.06 cap reached every costless unread Standard mark, and its one-round duration limit cut lasting
     ones. Shaman hexes (Beckoning Chill, Metal Curse, Flame Curse) and the Assassin's Mark of Death fell from up to
     0.15 a round over three rounds to 0.06 for one.
   - The played Aid Another variants are read as "lasts 1 round" (the `[Profile]` lines in the session 1 and session 2 part 1 logs), so the
     duration limit did nothing for them.
   - Now `EnemyMarkRules.UnreadStandardMarkShare` takes `oneShot` (`AbilityProfile.IsOneShot`), and
     `UnreadStandardMarkRounds` is removed. Aid Another is worth 0.06 a round, or 0.03 when no other ally fights that
     enemy (0.1 and 0.05 before PR #135). Lasting unread marks keep their earlier value.
2. **Speed:** the engagement scan runs only for one-round marks, the only ones that use it. The Demoralize upgrade is
   read only for an enemy already Shaken or worse.
3. **One debuff reader:** `DebuffShareOf` forwards to `DebuffShareOfWithPenalties`. `STATIC-DEBUFF` inspects the latter.

### 6.3 Checks on `b889137`

- Release 0 warnings; 1,381 unit tests (one-round and lasting cases for `UnreadStandardMarkShare`; the duration test
  went with its rule) + 27/21/3 script tests.
- ProfileAudit exit 0: `V0580-REVIEW3` 15/15 (new: the stock Shaman hexes and Mark of Death read as lasting marks);
  `STATIC-DEBUFF` 17/17. Every other line equals `65b66b9`; Fusion matrix and summon detail byte-identical to `8cf1ec2`.
- Harnesses 98/14/10. SigDump 2,160, equal to `65b66b9`.
- Package: DLL SHA-256 `0623097d142e7d1f03540fe007f6487fdd11fb6492de7e8a26a5589ab780fbbd`, ZIP SHA-256
  `1c7ad2be90a48cd160c6a08d1f3d42183fe615bdba5d8bedefa3d1465ca0c663`, built with .NET SDK 8.0.428.

### 6.4 Replay

Section 5 applies. Also:
- A Shaman (Camellia) with Beckoning Chill, Metal Curse or Flame Curse still uses them when nothing better is on offer.
- Aid Another stays at 0.06 at most per round.

