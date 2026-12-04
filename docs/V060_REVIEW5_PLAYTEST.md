# v0.5.80 review5 playtest review & v0.6.0 review1 fixes (4 December 2026, Antigravity)

Review of the author's `Playtest v0.5.80` Drive session (`Log.txt`, `combatLog.txt`, `feedback.txt`) after PR #135 (`v0.5.80 review5`, `b889137` / `32ae4fb`), plus fixes on branch `antigravity/v060-review5-playtest` at frozen source commit `39fd7ae` (`39fd7aedc825e956f8ea67473e7c563cf02c8e2c`, based on `32ae4fb` on `claude/dreamy-pasteur-b9h3rn`).

**Not played (`gameplay: unplayed`).** Author-requested UMM version **`0.6.0`**: test package `test-builds/AI-Control-FACC-v0.6.0-dev-review1-39fd7ae-UMM-test.zip`, MVID `785e18c1-0118-416b-ae4a-60b67e31eb33`, DLL SHA-256 `e4ae7b155715c214efa584537cbb95003e75fc716055b9cb8b38720fc6c4f18f` (`1,568,256` bytes). Verification receipt: [checks](competence/V060_REVIEW1_CHECKS.json).

---

## 1. Critical Finding: Uploaded Session Loaded `review3`, Not `review5`

- **Loaded DLL (`Log.txt` L6):**
  `[CompanionAI_Pathfinder] [Build] v0.5.80 module=bd57f847-a97d-44d8-90eb-dcd65d0548de`
- **Mismatch:** `bd57f847-a97d-44d8-90eb-dcd65d0548de` is **`v0.5.80 review3` (`2ddd5e7`)**, built before PR #135 (`review4` `0640f130` and `review5` `00ca4f94-0f6e-4846-8110-dbdac2429557`). Because `review3` and `review5` carried the same `"Version": "0.5.80"` in `Info.json`, UMM kept loading `review3` (`bd57f847`).
- **Why this build is `v0.6.0`:** Per the author's instruction (`"Next build should be named v0.6.0"`), `Info.json` `"Version"` is bumped from `"0.5.80"` to `"0.6.0"`. That also ensures UMM cleanly upgrades past `0.5.80`; confirm `[Build] v0.6.0 module=785e18c1-0118-416b-ae4a-60b67e31eb33` in `Log.txt` before evaluating in-game fixes.
- **Session health (`review3` `bd57f847`):** 6 fights (`Log.txt` `L48`, `L1439`, `L2232`, `L3393`, `L4505`, `L5391`), **516 commands issued / 516 ended** (`mode=TB` `249`, `mode=RT` `267`), **0 AI Control exceptions** (`4` unrelated `[WrathPatches]` blueprint owner errors at `L59`, `L60`, `L851`, `L2330`).

| Input file (not committed) | Size (bytes) | SHA-256 |
|---|---|---|
| `Log.txt` | 1,285,577 | `7e32256f23d6f03e85eb4e4fb0ccf4141c78d2392a4602ffaee411335b94d9aa` |
| `combatLog.txt` | 1,224,101 | `ca45b78c081ffc81edf9cd047094155ecc55f51f8c9b5e58e64b95769c8199d1` |
| `feedback.txt` | 289 | `0af4a53fe020f1a074a7a62ab8dd9dd1f85148eb1f22c4b1bccb12bf369a095a` |

Verbatim `feedback.txt`:
> Party attacked an eventually killed Camellia whilst she was turned. She was charged by seelah, eventually tripped at some point and whilst tripped didn't seem to be getting attacked anymore but upon standing was attacked again... there seems to be gaps that need resolved.

---

## 2. Trace of Reported `feedback.txt` Events (Fixed in `review4` / `review5`)

Every single incident described in `feedback.txt` occurred because `review3` (`bd57f847`) lacked PR #135's fixes (already merged into `review5` `b889137`):

1. **Fight 3 — `Camellia[7470]` & `Bandit[223DE]`:**
   - `Camellia` was dominated at `Log L2467–2468`. `Seelah` charged `Camellia` (`Log L2548–2550`, `combatLog L10744–10761` `11` dmg -> fixed in `review4`/`review5` by `EvaluateCharge` & `SparesTurnedAlly`).
   - `Tripper[2779F]` tripped `Camellia` twice (`Log L2671` / `CL L12118` and `Log L2836` / `CL L13615`). While prone she did not provoke movement/stand-up AoOs; on standing up, AI-driven party companions and driven summons swung **Attacks of Opportunity** (`CL L13470–13565`: `Seelah 19` + `Derakni 17` + `Greater Shadow 8 Str`; `CL L14505–14705`: `Seelah 12` + `Wenduag 12` + `Tripper 8` + `Derakni 10` + `Shadow Demon 4` = `46` HP dmg, killing `Camellia` at `CL L14705` -> fixed in `review4`/`review5` by `TurnedAllyOpportunityAttackPatch`).
   - `Bandit[223DE]` was dominated (`Log L2469–2470`), hit by `Derakni` AoO (`CL L15539–15560` `13` dmg), and marked with `Aid Another` (`Log L3298–3316`), while archer `Aeiluvetar` still scored `Aid Another = 5.4` (`Log L3275`, also `L2720`, `L3134` -> fixed by `EnemyMarkRules`, `TurnedAllyRules.SkipEnemyBuffOnTurnedAlly`, and `review5`'s one-round mark cap).
2. **Fight 4 — `arcan[23359]`:**
   - `arcan` was dominated at `Log L3977–3978`. `Drow Magus[1EA8D]` killed `Vescavor Swarm[3FB68]` (`CL L20387`/`20409`) and `Ferocious Schir[3FAC8]` (`CL L21459`/`21644`) on iterative arrow 1/3 (`Ranged Spell Combat`), and native `UnitAttack.UpdateTarget()` auto-retargeted arrows 2–3 onto `arcan` (`CL L20459–20478` `10` dmg, `CL L20620–20638` `10` dmg, `CL L21807–21826` `13` dmg -> fatal at `CL L21845` -> fixed in `review4`/`review5` by `TurnedAllyAttackRetargetPatch`), alongside AoOs (`CL L19348–19386`, `L20937–21034`, `L21528–21596`).
3. **Clarification on `CL L24403`:** `CR7_ShadowDemonStandard[3E474]` dealing `3` Acid damage to `Camellia` was an **enemy** Shadow Demon (`[3E474]`), distinct from Orvath's summon `CR7_ShadowDemonStandard[3E4B1]`.

---

## 3. Four Unfixed Gaps Found in Fight 4 & `review5` Code Audit (`39fd7ae`)

Auditing Fight 4 and the `review5` codebase (`32ae4fb`) uncovered four genuine gaps not yet handled in `review5`:

### 3.1 Friendly & damaging turned-ally grapple holds (`GrappleReleaseValue`)
- **Live evidence (Fight 4):**
  - `Bandit Alchemist[1E2A6]` was dominated at `Log L3884–3885`. `Wenduag[77C2]` hit an AoO Claw (`CL L16066–16114`, `17` dmg) that triggered Grabber's `Grapple` (`CL L16125`, critical success).
  - At `Log L3924`, `GrappleReleaseValue` scored: `Wenduag: keeping the hold is preferred: Bandit Alchemist held, keep +32.0 (victim 26.2, holder 28.0 per round, ..., free natural hit 14.3, a later round +12.5, lasts 90%/round)`.
  - Maintain + automatic Claw attacks hit `Bandit Alchemist` in rounds 2–3 for `15` (`CL L17379`/`17447`) and `12` (`CL L18249`/`18421`).
  - At `Log L3983`, domination ended: `[Faction] Bandit Alchemist[1E2A6] back (seen by Bandit): faction Player, original Player, player faction True, directly controllable True, switched by none`.
  - **Root cause:** Decompilation confirms `ShifterGrabInitiatorBuff.HandleNewRound()` calls `Owner.Commands.AddToQueue(new UnitGrappleInitiatorAttack(value))` without checking `Owner.IsEnemy(value)` or Domination. Because `GrappleReleaseValue` only checked enemy hold value and never checked `!unit.IsEnemy(victim)` or `IsTurnedAlly(victim)`, `Wenduag` kept pinning and clawing her now-friendly ally for another `13` damage (`CL L19503`/`19553`; **`40` maintenance-attack damage across 3 rounds**, `57` total with the grab AoO). `Camellia` (`Log L4053`) and `Seelah` (`Log L4065`, `L4145`) spent 3 `Cure Light Wounds` casts while `Release Grapple` stayed `best 0` (`Log L4453`).
- **Fix (`TurnedAllyRules.NonEnemyGrappleReleaseValue`, `CombatMath.GrappleVictim`, `CombatMath.HasDamagingGrappleHold`, `TacticalEngine.GrappleReleaseValue`):**
  - Checks `CombatMath.GrappleVictim(unit)` directly from reciprocal grapple parts (`UnitPartGrappleInitiator` / `UnitPartGrappleTarget`) regardless of victim consciousness or buff component:
    - When holding a **friendly ally** (`!unit.IsEnemy(rawVictim)`): returns positive release offer `>= 10` (`reason = "release friendly ally"`), classified as neither `IsPureBuff` nor `IsOffensive`.
    - When holding a **dominated companion** (`IsTurnedAlly(rawVictim)`) with an automatic-damage grapple buff (`ShifterGrabInitiatorBuff` or `FreeDamage > 0`): returns positive release offer (`reason = "release damaging hold on turned ally"`), upholding *"stopped, not killed"*.
    - Non-damaging holds on dominated allies and ordinary enemy holds fall through cleanly to the existing `GrappleKeepValue` / `GrappleReleaseValue` contract (`GrappleCheck` & `V0370ReleaseReviewCheck` preserved).

### 3.2 `Cleave` / `Great Cleave`, `OnlyMeleeAttack` AoEs (`Blade Whirlwind`), and `SelectNewTarget` strikes (`TacticalEngine.Martial.cs`)
- `CleaveValue` mirrored native `AbilityCustomCleave` over `unit.Memory.Enemies` (which includes `TurnedAllies`) and added positive `DamageValue` for every chain hit — rewarding cleaves into dominated companions and even letting `Cleave` target one directly.
- `WeaponAbilityValue`'s `OnlyMeleeAttack && IsAoE` loop (`Blade Whirlwind`) called `MeleeAttackValue` on all `UnitsAround(ctx.Enemies, ...)` including `TurnedAllies`, crediting positive damage for hitting dominated companions.
- `MeleeAttackValue` (`SelectNewTarget`) picked the nearest non-dead enemy in reach without checking `ctx.TurnedAllies`.
- **Fix (`TurnedAllyRules.TurnedAllyDamageCost`, `TacticalEngine.Martial.cs`):**
  - `CleaveValue`: returns `0` (`why = "spares turned ally"`) if `target` is in `ctx.TurnedAllies`; keeps dominated allies in the simulated native chain and charges `TurnedAllyRules.TurnedAllyDamageCost(reached * est.ExpectedDamage, enemy.HPLeft, AllyWorth(ctx, enemy)) * scale` (matching `ScoreAbility`'s `coverage3` `turnedCost` rule: `2 × damage` capped at HP left plus `AllyWorth` if lethal).
  - `WeaponAbilityValue` (`OnlyMeleeAttack && IsAoE`): uses `MeleeExpectedDamage` + `TurnedAllyDamageCost` for dominated allies in reach instead of crediting positive weapon value.
  - `MeleeAttackValue` (`SelectNewTarget`): returns `0` (`why = "would strike turned ally"`) if the natively picked target in reach is a dominated companion.

### 3.3 `EvaluateGriffonAttack` (`Death from Above`, `TacticalEngine.Griffon.cs`)
- Iterated `ctx.Enemies` without filtering `ctx.TurnedAllies`, consuming bounded `budget.TryLanding()` / `budget.TryWeaponQuote()` slots on dominated companions before `SparesTurnedAlly` later discarded those candidates in `Decide`.
- **Fix:** Added `if (ctx.TurnedAllies.Contains(enemy)) continue;` at loop start ahead of `CanTarget` and budget queries while keeping all `GriffonAttackCheck` / `GriffonModesCheck` ordering invariants intact.

### 3.4 Ranged 5-foot step-out follow-up (`AddMovementCandidates`, `TacticalEngine.cs`)
- When pricing a 5-foot step out of melee for a ranged companion (`ctx.HasRangedWeapon && ctx.PureMageWeapon && !castsInMelee`), `shotRange`, `keepsTarget`, and the `followUp` loop iterated all `ctx.Enemies` without excluding `ctx.TurnedAllies`.
- **Fix:** Filtered `!ctx.TurnedAllies.Contains(e)` in `shotRange`, `keepsTarget`, and the `followUp` valuation loop so ranged companions never step solely to shoot a dominated companion.

---

## 4. Verification on `39fd7ae`

- **Release build (`CompanionAI_Pathfinder.dll`):** `0 Warning(s)`, `0 Error(s)`, `1,568,256` bytes, MVID `785e18c1-0118-416b-ae4a-60b67e31eb33`, SHA-256 `e4ae7b155715c214efa584537cbb95003e75fc716055b9cb8b38720fc6c4f18f`.
- **Unit tests (`CompanionAI.Tests`, Release):** **1,383 passed, 0 failed, 0 skipped** (`+2` new tests in `tests/CompanionAI.Tests/V060ReviewTests.cs`).
- **Script tests:** `BlueprintInventory` 27, `InvocationLedger` 21, `ProfileAudit` 3 — all OK.
- **ProfileAudit (`44,819` loaded, `1` allowed failure `AchaekekSacredWeaponFeature.jbp`, `4,808` abilities, `0` errors):**
  - `V060-REVIEW`: **7/7 checks, 0 failures** (`tools/ProfileAudit/V060ReviewCheck.cs`).
  - Existing suites: `V0580-REVIEW3` 15/15, `V0580-REVIEW2` 24/24, `V0580-REVIEW` 28/28, `DANCE-FLASH` 29/29, `V0550-REVIEW` 44/44, `AUDIT-V050` 43/43, `GRAPPLE` 58/0, `GRIFFON-ATTACK` 47/0, `GRIFFON-MODES` 29/0, `STATIC-DEBUFF` 17/17, `COUP-REACH` 32/32, `TELEPORT-APPROACH` 12/12; `0` `FAILED` lines.
  - Baseline diffs vs `32ae4fb`: `fusion.diff` `0` lines, `summon_kits.diff` `0` lines, `report.diff` only `+V060-REVIEW` (`+9` lines with blank separator) and benign `BLOCKLIST cost` microsecond timing jitter (`4` lines).
- **Native harnesses:** `ToggleCosts.Native` 98/0 (+ `PSIONICS-SCOPE`), `TomeBurn.Native` 14/0, `ToyBoxSpend.Native` 10/0 (re-ran once cleanly after the known `BUFF-CONTEXT` offline GC allocation flake documented in [docs/V0580_REVIEW3_PLAYTEST.md](V0580_REVIEW3_PLAYTEST.md#63-checks-on-b889137)).
- **SigDump:** `2,160` (`sigs.diff` `0` lines added, `0` removed vs `32ae4fb`).
- **Package:** `test-builds/AI-Control-FACC-v0.6.0-dev-review1-39fd7ae-UMM-test.zip` (`638,485` bytes, SHA-256 `bd4fbd171a84628d1eec92fb3bd2d6f6dfb2c18596248fac108bebf985fdc71d`, `gameplay_status: "unplayed"`).

---

## 5. In-Game Replay & Verification Checklist (TB & RT, Unplayed)

1. **Confirm clean UMM upgrade first:** Check `Log.txt` startup for `[CompanionAI_Pathfinder] [Build] v0.6.0 module=785e18c1-0118-416b-ae4a-60b67e31eb33` (confirming `review3`'s `bd57f847` is no longer active).
2. **Replay dominated companion encounters (Fight 3 `Camellia` / Fight 4 `arcan`, TB & RT):**
   - Confirm no `Charge` onto a dominated ally, no Attacks of Opportunity (`skipped attack of opportunity against dominated ally...`), no mid-full-attack `UpdateTarget` swings (`redirected remaining attacks...` / `stopped remaining follow-up attacks...`), no `-AC` / `Aid Another` marks aimed at dominated allies, and no unprovoked `Cleave` / `Blade Whirlwind` / `Death from Above` / ranged step-out commits against dominated allies.
3. **Friendly & dominated-ally grapple release (`Wenduag` Grabber):**
   - Have a Grabber unit hold a dominated party ally, or hold one until Domination expires (`[Faction] ... back`): confirm `Release Grapple` triggers immediately (`release offer ...: release damaging hold on turned ally` or `release friendly ally`), preventing repeated `ShifterGrabInitiatorBuff` maintenance Claw attacks on friendly allies.
