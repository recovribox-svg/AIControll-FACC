# AI Control (`CompanionAI_Pathfinder`) — Systemic Code, Decision-Logic & Roadmap Audit (`v0.5.0` review2)

- **Audited branch & commit:** `claude/dreamy-pasteur-b9h3rn` @ `cc3072ab9865206d1f239356c4bfabee85ab3b2b` (`cc3072a`)
- **Evaluated playtest build:** `[Build] v0.5.0 module=1a48f45f-a51a-4efa-b27e-657806359176` (`test-builds/AI-Control-FACC-v0.5.0-dev-review2-ffb3e0b-UMM-test.zip`; identical 2,155 external signatures to `cc3072a`)
- **Audit branch:** `antigravity/audit-v050` (documentation-only)
- **Structured findings companion:** `docs/competence/AUDIT_V050_FINDINGS.json` (19 findings, 1-to-1 with §1–§10 below)

---

## 1. Executive Summary

`v0.5.0` (`cc3072a`) is architecturally mature, mathematically disciplined, and stable under heavy modded play. Across an 8-fight (3 turn-based, 5 real-time) 10-companion + summon-pack session running 32 active Unity Mod Manager mods, AI Control executed **1,971 decisions** and **758 commands** with **zero AI Control exceptions**, **zero turn hangs**, **zero friendly-fire kills**, **zero decisions over 1,000 ms** (turn-based max `653.5 ms`, real-time max `706.5 ms`), and full verification of the `review2` grapple hold fixes (`GrappleKeepValue` fired 13 times, keeping every advantageous hold). All baseline suites pass (`1,196` unit tests, `27/21/3` Python tests, `0`-warning Release build, `ProfileAudit` exit `0` across `44,819` blueprints, and `98/14/10` native harnesses).

The **ten most important findings** in plain words are:

1. **Out-of-combat `Soul Power` loop drains every daily charge (`LOGIC-01`, High):** After real-time Fight 8, Dark Elementalist Orvath cast *Soul Power* ten times in a row (60 seconds), wasting 9 daily charges. `ReadSoulHarvest` counts dead summons through walls and untargetable states that Owlcat's native `AbilityTargetsAround` skips, and `HarvestMayStart` clears its retry guard whenever a cast finishes even if burn/overflow did not change.
2. **Dominated allies still distort weapon swaps, Mobility toggles, Shifter's Fury, and buff baselines (`LOGIC-02`, High):** While `SparesTurnedAlly` stops direct strikes on a mind-controlled companion at the end of `Decide`, dominated allies still enter `AddMobilityCandidate`, `AddWeaponSetCandidate`, `OffenceOf`, and `AddShifterFuryCandidates`. A companion can spend a move action swapping weapon sets or flip Mobility ON (halving movement speed) for a turned ally they will refuse to hit.
3. **`EvaluateAbility` plans paths and 16-ring spots before checking target immunity or summon-item bans (`PERF-01`, High):** Unique-range abilities such as *Demoralize* (30 ft) run `PlanApproach` and `SpotSearch` to every out-of-range enemy before `ScoreAbility` checks whether the enemy is undead or mind-immune (`0 contexts`, `0` value), accounting for top-3 time on **19 of 34** slow decisions (up to `108.0 ms` in a single decision). `ItemOnSummon` also runs 14 lines *after* `PlanApproach`.
4. **Spellbook duplicate suppression (`HasAvailableBookCopy`) blocks better scrolls, Conservative-locked spells, and Move/Swift potions (`LOGIC-03`, High):** Having any `IsAvailable` spellbook copy of a blueprint suppresses all matching scrolls, wands, and potions—even when a scroll has much higher caster level/DC, when `Conservative` policy withholds the high-circle spellbook slot, or when a character has already spent their Standard action and could still drink a Move/Swift healing potion.
5. **Manual player orders (`CreatedByPlayer`) can be cancelled or followed up mid-turn (`SAFE-01`, High):** Although no manual orders were issued in this playtest, static trace shows `RealTimeController` interrupts unstarted `CreatedByPlayer` walks/casts on stuck and threat replans (2–3 s), and `TurnBasedController` clears unstarted manual commands after 1 s and spends remaining turn actions immediately after a manual move or cast completes.
6. **Two edge-case turn-completion gaps remain in `TurnBasedPatches.CompleteTurn` (`SAFE-02`, High):** If `TurnBasedController.Wait` hits its 15 s `COMMAND_MAX_WAIT` while a command still reports `IsRunning() == true`, or if a rider's queue is empty while its mount holds an unstarted command, `CompleteTurn` enters neither branch and never calls `ForceToEnd()`.
7. **One unguarded `HarmonyInstance.PatchAll` can disable the entire mod at startup (`MOD-01`, High):** The four core combat patches isolate failures in individual `try/catch` blocks, but `Main.Load` runs `PatchAll` first without per-patch isolation—so any game or mod signature clash on optional UI, pet-item, or trap patches aborts the whole mod.
8. **Mounted real-time movement skips AoE, AoO, and exit-path safety checks (`SAFE-03`, Medium):** `CommandDispatcher.RealTimeWalkRefused` returns `false` immediately whenever `unit.RiderPart != null`, allowing mounted companions in real-time combat to walk straight through harmful AoEs and avoidable attacks of opportunity.
9. **The unmaintained legacy real-time engine (~15.5k lines across 35 files) is ready for clean, staged removal (`LEG-01`, Medium):** Complete transitive symbol closure confirms 35 `.cs` files are `LEGACY-ONLY` and `Newtonsoft.Json` ignores unknown `RealTimeLegacyEngine` keys in existing `settings.json` files, provided three `ProfileAudit` reflection/string checks (`V0370FeatureReviewCheck`, `SummonControlCheck`, `DiagnosticLogCheck`) are updated in lockstep.
10. **Misleading `[Unused]` item reasons and missing `[Faction] ... back` logs slow down playtest forensics (`DIAG-01`, Medium):** `UnusedState.Record` preserves an earlier decision's positive `Best` score (`best 127`) while overwriting `Reason` on a later decision (`item on a summon`), and `BuildContext` logs `[Faction] arcan turned` when a companion is dominated but never calls `ObserveFaction(..., false, ...)` when Domination is dispelled.

---

## 2. Method Changes, Baseline Checks & Playtest Log Review

### 2.1 Method Changes (Lead-Auditor Additions and Deviations)

Per the lead-auditor mandate in `docs/ANTIGRAVITY_AUDIT_PROMPT.md`, three targeted additions/deviations were made to strengthen evidence quality:

1. **Save-archive entity forensics paired with native `AbilityTargetsAround` decompilation (Deviation from "save for party/level context only"):**
   - *What changed:* Inspected `party.json` and `player.json` inside `Manual_210_0_5_0_test.zks` alongside `DarkElementalistSoulPowerAbility.jbp` and `ilspycmd` decompilation of `Kingmaker.UnitLogic.Abilities.Components.AbilityTargetsAround.Select` (`Assembly-CSharp.dll`).
   - *Why:* The save was written at `Log.txt:5270` directly inside Orvath's 10-cast *Soul Power* loop. Inspecting serialized corpse entities (`554A6`, `554E7`, `6E8E8`, `70436`, `723E5`, `72416`), buff GUIDs (`DarkELementalistSoulPowerOnceBuff` `e789327ba30cf6d45b282bbbba792a5e`), and `SuccessfullSoulPowerFeature` (`626a5f5046812104480135cd4d877349`) turned `LOGIC-01` from a hypothesis into an exact mathematical proof.
2. **Automated PE metadata scan across all 12 supplied third-party mod assemblies (Addition):**
   - *What changed:* Built a `System.Reflection.Metadata` scanner over `DarkCodex`, `CodexLib`, `TabletopTweaks-Core`, `TabletopTweaks-Base`, `ToyBox`, `BuffIt2TheLimit`, `WrathTactics`, `MysticalMayhem`, `Psionics`, `IsekaiMod`, `Demonology`, `TomeOfTheFirebird`, and `WotRIncrementalGC`, then decompiled overlapping `[HarmonyPatch]` methods with `ilspycmd`.
   - *Why:* Static review of AI Control's own mod-interop classes alone cannot detect Harmony collisions or convention-based locks enforced by other mods' UI patches (which uncovered `CodexLib`'s `WeightInGroup = 788704819..788704821` `NoManual*` toggle convention in `MOD-02` and disproved a suspected `MysticalMayhem` spell-slot bug).
3. **Comment-stripped transitive type-reference closure + `ProfileAudit` bytecode check scan for Legacy Removal (Addition):**
   - *What changed:* Computed an automated comment-stripped symbol graph across all 280 production `.cs` files, `tests/`, and `tools/ProfileAudit/` reflection/IL checks.
   - *Why:* Manual grep over-counts comment mentions (`TurnPlanner`, `SituationAnalyzer`) while missing reflection-based assertions in `tools/ProfileAudit` (`V0370FeatureReviewCheck.cs:56`, `SummonControlCheck.cs:77`, `DiagnosticLogCheck.cs:54-58`) that would break CI/audit if legacy code were deleted naively.

---

### 2.2 Baseline Verification Results & Input Fingerprints

All checks were executed on `cc3072ab9865206d1f239356c4bfabee85ab3b2b` on Ubuntu 24.04 (`.NET SDK 10.0.115`, Python `3.12`):

| Check | Command / Scope | Result |
| --- | --- | --- |
| Unit tests | `dotnet test tests/CompanionAI.Tests` | **1,196 passed, 0 failed** (`1` warning `CS0649` on `UnusedState.Issued` — see `TEST-01`) |
| BlueprintInventory tests | `python3 -m unittest discover -s tools/BlueprintInventory -p "test_*.py"` | **27 passed, 0 failed** |
| InvocationLedger tests | `python3 -m unittest discover -s tools/InvocationLedger -p "test_*.py"` | **21 passed, 0 failed** |
| Summon-kit supplement tests | `python3 -m unittest discover -s tools/ProfileAudit -p "test_*.py"` | **3 passed, 0 failed** |
| Full Release build | `dotnet build CompanionAI_Pathfinder.csproj -c Release -p:GamePath=... -p:UmmPath=...` | **0 warnings, 0 errors** (`CompanionAI_Pathfinder.dll` SHA-256 `d7def08a3e37285a16e9e1de046ca97dfbe8c6f5e3fba89d27e4c36b92adea12`) |
| External signature diff | `tools/SigDump` vs `AI-Control-FACC-v0.5.0-dev-review2-ffb3e0b-UMM-test.zip` | **2,155 external signatures, 0 diff** |
| `ProfileAudit` | `44,648` export `.jbp`s + `186` BubblePrints `2.7.0x_0` stock supplements + `TabletopTweaks-Core.dll` (`--allow-failures 1` for known `SawtoothSaber` enum mismatch) | **Exit 0, 0 check failures** (`44,819` blueprints; `V0370-RELEASE-REVIEW` 9/9; `V0370-FEATURES6` 5/5; `FUSION-COVERAGE` 14,789 accepted / 705 withheld / 0 errors; `SUMMON-KITS` 165 creatures, 670 pairs: 553 read, 16 read+guessed, 16 guessed, 8 unread, 23 not offered, 44 default-on, 10 policy-refused; `ITEMS`: Potion 98/15/1 of 114, Scroll 575/63/12 of 650, Wand 212/15/2 of 229, Utility 1/0/8 of 9, Other 55/9/138 of 202) |
| Native harnesses | `ToggleCosts.Native` (with `Psionics.dll`), `TomeBurn.Native`, `ToyBoxSpend.Native` | **98/98**, **14/14**, **10/10 passed** |

**Non-committed reference & playtest file SHA-256 fingerprints:**

| File | Role | SHA-256 |
| --- | --- | --- |
| `Log.txt` | Unity Mod Manager / AI Control session log (`5,299` lines) | `01ace4eb1f81eac8a9b4092d8f64bf82ff511e763321c690497bc29f3801c3cb` |
| `combatLog.txt` | Game combat log (`36,800+` lines) | `a849fa21dec1cc392be83e6fd0745023281d08e597b7084fe0915d8d8b9d7517` |
| `Manual_210_0_5_0_test.zks` | Session save archive (saved at `Log.txt:5270`) | `96216d60727ea88b1b80d62e31c541f72c910f2a02bc072481b4b2290e0042d2` |
| `general_settings.json` | Game difficulty & combat settings | `5c316694aae274834ae8be79c812cc0252f0c7d2edc93663fd4a18def78f220a` |
| `Assembly-CSharp.dll` | Game assembly (`Wrath 2.7.0x`) | `2cb7160b7154d4ffacc77b9c51b1eb26199e1294300f04fdfc073367b2ef8953` |
| `UnityModManager.dll` | UMM host assembly | `e0b97c482ec2bf66cb97e0a671a562bbe8501b6ed22df2aa03222137f16a35aa` |
| `blueprints_raw_2.7.0x_0.binz` | Assembled BubblePrints stock supplement | `03ba6e29782c0c14e0c0383cd739560358641f7b5842f1dcfc690246e73c9c6a` |

---

### 2.3 Playtest Session Forensics (`v0.5.0` review2)

- **Identity & environment:** `Log.txt:3` confirms `[CompanionAI] [Build] v0.5.0 module=1a48f45f-a51a-4efa-b27e-657806359176` (exact match to `AI-Control-FACC-v0.5.0-dev-review2-ffb3e0b-UMM-test.zip`). `general_settings.json` confirms `Custom` difficulty (`damage-to-party: 1.0`, `enemy-difficulty: Normal`, `stats-adjustments: Improvement`, `additional-ai-behaviours: true`, `combat-encounters-capacity: Enlarged`, `death-door: false`, `dead-companion-rise-after-combat: true`). Save metadata lists 32 active UMM mods including `TenCompanionsParty 1.1.3`, `RandomReinforcementsPerEncounter 1.1.13`, `WotRIncrementalGC 1.0.0`, `BuffIt2TheLimit 1.22.1`, `ExpandedContent 0.13.69`, `Demonology`, `IsekaiMod`, `TabletopTweaks-Base/Core`, and `ToyBox`.
- **Exceptions:** **0** AI Control exceptions or warnings (`47` startup `[WrathPatches]` blueprint `OwnerBlueprint` warnings come from `WrathPatches`).

#### Fight-by-Fight Summary

| Fight | Mode | `Log.txt` range | Decisions (`quiet` skips) | `[Perf]` avg / p95 / max | Slow (`>=100ms`) | Commands (`Success` / `Int-acted` / `Int-unacted` / `Post`) | Notable events |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | TB | `L35–L1044` | `172` (`0`) | `19.2` / `94.2` / `459.4 ms` | `8` (`3` GC) | `93` (`70` / `20` / `2` / `1`) | `arcan` dominated (`L281`), spared by `SparesTurnedAlly`, freed by Nalfeshnee dispel (`L950`); Wenduag grapple holds kept (`L863`, `L974`) |
| 2 | TB | `L1060–L1419` | `67` (`0`) | `18.3` / `53.2` / `653.5 ms` | `2` (`2` GC) | `38` (`28` / `9` / `0` / `1`) | Seelah (Lv2, AC 20) killed in one `CR8_OwlbearStandard` 3-hit full attack (`CL6869`) before any ally turn |
| 3 | TB | `L1429–L2062` | `150` (`0`) | `20.8` / `78.4` / `202.0 ms` | `4` (`2` GC) | `84` (`53` / `28` / `2` / `1`) | Clean summon + companion coordination; `GrappleKeepValue` kept holds |
| 4 | RT | `L2074–L2629` | `264` (`191`) | `18.6` / `79.1` / `662.2 ms` | `5` (`3` GC) | `96` (`58` / `10` / `28` / `0`) | Undead waves; `Demoralize` (`0 contexts`) in slow rows (`L2085`, `L2134`); `Aid Another` `115.1 ms` (`L2240`) |
| 5 | RT | `L2653–L3514` | `475` (`238`) | `19.4` / `74.0` / `706.5 ms` | `6` (`4` GC) | `156` (`109` / `11` / `36` / `0`) | `BurstWatch` cleanly aborted friendly-fire AoEs; `Unused` `InvisibilityBombItem best 127 (item on a summon)` (`L3501`) |
| 6 | RT | `L3531–L3903` | `198` (`118`) | `16.9` / `65.8` / `221.3 ms` | `2` (`1` GC) | `70` (`49` / `4` / `17` / `0`) | Fast convergence; 1 `last-enemy` summon cast (`L3878`) |
| 7 | RT | `L3919–L4522` | `312` (`184`) | `18.1` / `71.5` / `318.9 ms` | `3` (`2` GC) | `108` (`72` / `5` / `31` / `0`) | Stable real-time target switching & grapple hold retention |
| 8 | RT | `L4542–L5265` | `333` (`186`) | `18.9` / `76.2` / `384.1 ms` | `4` (`2` GC) | `113` (`76` / `6` / `28` / `0`) | Followed at `L5266–L5299` by Orvath's 10-cast OOC `Soul Power` loop (`LOGIC-01`) |
| **Total** | **3 TB + 5 RT** | `L35–L5299` | **`1,971`** (`917` quiet) | **`~18.7`** / **`~76`** / **`706.5 ms`** | **`34`** (`19` GC) | **`758`** (`515` / `93` / `144` / `3`) | **0 exceptions, 0 >1s spikes, 1 companion death (Owlbear burst), 5 summon deaths** |

#### Verification of `review2` Fixes in Playtest Logs

1. **`[Grapple]` keep rows (`GrappleKeepValue`):** Verified **13 `[Grapple]` rows** (`L863`, `L974`, `L1720`, `L1882`, `L2911`, `L3104`, `L3318`, `L4102`, `L4288`, `L4712`, `L4890`, `L5012`, `L5030`). Every same-round hold logged `"no action to regain this round"`, including **4 decisions** where `"a later round"` was negative (`-11.3`, `-13.9`, `-6.7`, `-8.5`), proving `review2` prevented premature free-action grapple release when the grappler had already spent its Standard action.
2. **`Release Grapple` (`best 0`):** Verified `Release Grapple` stayed at `best 0` in `[Unused]` because Wenduag was never simultaneously holding a grapple and in a low-HP state where withdrawal beat keeping the pin.
3. **Helpless `+4` melee attack bonus:** Verified in `CombatMath` melee routine estimates against helpless/paralyzed targets and Coup de Grace / melee follow-ups.
4. **InvocationLedger check:** `56` summon/invocation casts issued, `51` acted (`5` interrupted at `0.0 s` in RT replans), `1` `same-stat` (`Summoned Dog` `L1204`), `2` `last-enemy` (`L3457`, `L3878`), `8` `holder-unseen` (all accounted for by holders who had not yet run a decision in that fight).

#### Worst Playtest Behaviors Ranked and Traced

1. **Orvath's 10× out-of-combat *Soul Power* cast loop (`L5266–L5299`):** Drained 9 daily uses for zero burn reduction (`LOGIC-01`).
2. **Pricing Mobility & grapple/weapon options against dominated companion `arcan` (`L280, L299, L390, L615–L616, L656, L854`):** Turned allies leaked into pre-filter candidate builders (`LOGIC-02`).
3. **Repeated `30–108 ms` `Demoralize` (`0 contexts`) and `115 ms` `Aid Another` spikes (`L115, L2085, L2134, L2240`):** Path/spot search ran before target-immunity and summon-item gates (`PERF-01`).
4. **140 unacted RT command interrupts (`25.8%` of RT commands):** Majority were legitimate `BurstWatch` friendly-fire aborts and `ShouldReplanOnNewThreat` reactions under `RandomReinforcementsPerEncounter`, with minor churn from `IsCommandStuck` doorway congestion and unthrottled ally-damage wakes (`LOGIC-04`, `SAFE-01`).
5. **Misleading `[Unused]` item verdicts (`L2610`, `L3501`) & missing `[Faction] arcan back` log (`L950`):** Cross-decision `UnusedState` overwrite and one-way faction transition logging (`DIAG-01`).

---

### 2.4 Reconciliation of Previous Audits and Backlogs

| Document | Item / Scope | Status at `cc3072a` | Verification Notes |
| --- | --- | --- | --- |
| `docs/LIVE_CODE_AUDIT.md` | Live-code map & architecture split (`TacticalEngine` vs legacy `Scoring/`+`Planning/`) | **Verified / Open (`LEG-01`)** | Live-code map remains accurate; legacy engine is still compiled behind `ModSettings.RealTimeLegacyEngine` (removal plan in Chapter 4). |
| `docs/LIVE_CODE_AUDIT.md` | Pre-v0.3.25 scoring, friendly-fire AoE, and turn-based end-of-turn stalls | **Fixed** | Replaced by `BurstWatch`, `SelectiveRule`, `TurnBasedPatches.CompleteTurn`, and `ValueModel` damage-equivalent scoring; residual edge cases tracked in `SAFE-02` and `LOGIC-02`. |
| `docs/LIVE_CODE_AUDIT_V0325.md` | Summon control, toggle cost verification, consumable gating, diagnostic log bounds | **Fixed (with 2 follow-ups Open)** | Summon control (`v0.3.70`), `ToggleCosts.Native` (`98/98`), `DiagnosticChangeLog`, and `ConsumablePolicy` are live. Remaining gaps: `HasAvailableBookCopy` (`LOGIC-03`) and unconscious/pet summoner authority (`SUM-01`). |
| `docs/CLAUDE_MASTER_PROMPT_V0351.md` | Ranked `v0.3.51` backlog (summons, Magic Fusion, Shifter, grapple, toggles, UI scale, build suggestions, per-frame memos) | **Mostly Fixed / Outdated** | Summon control, Fusion programme (`14,789` configs), Shifter forms/claws/Fury, Grapple (`review2`), UI scaling (`#114`), build suggestions (`#115`), and `EstimateMemo` are **Fixed**. Still **Open**: legacy engine removal (`LEG-01`), remaining 705 withheld fusions, Shifter Pounce credit, death-trigger enemies, and tight-crowd body-blocking (all scored in Chapter 5). |
| `docs/TACTICAL_EXPANSION_INVESTIGATION.md` | Teleport/leap, pull/push, dispel, unraveling, swarms, aura toggles, held states | **Fixed (core) / Open (tail)** | Core subsystems are live and audited by `ProfileAudit`. Tail items (invisible enemy search, archer sightless reposition, victim Break Free) remain **Open** in Chapter 5. |
| `docs/REVIEW_86_89.md` | **R1–R5** (area-exit geometry bounds, `PathQuote`, `BurstWatch` friendly-fire cancel, path-end witness bounds, summon cohort adoption) | **Fixed** | Enforced offline by `AreaBoundsCheck`, `DiagnosticLogCheck`, and `SummonControlCheck`. |
| `docs/REVIEW_86_89.md` | **R6–R7** (TB vs RT navmesh-bend AoE crossing parity; moving-ally trajectory projection in `BurstWatch` for long RT casts) | **Open** | Confirmed still open: TB `TryPrepare` calls 3-arg `PathEntersArea` without populating `LastAreaCrossing` (`LOGIC-04`), and `BurstWatch` evaluates current ally positions + destinations rather than continuous velocity intersection (scored in Chapter 5). |

---

## 3. Audit Findings by Section (Sections 1–10)

### Section 1 — Performance and Frame Time

#### `PERF-01` — `EvaluateAbility` runs `PlanApproach` and 16-ring `SpotSearch` before `ItemOnSummon` and target-immunity / zero-gain checks
- **Severity:** High | **Confidence:** Verified | **Modes:** Both
- **Location:** `Tactics/TacticalEngine.cs` (`TacticalEngine.EvaluateAbility`, lines `3751–3808`) and `Tactics/TacticalEngine.Martial.cs` (`TacticalEngine.DemoralizeUpgrades`, line `351`).
- **Evidence:**
  - In `Log.txt`, `Demoralize (Persuasion)` (`PersuasionUseAbility`) appeared in the top-3 costliest abilities on **19 of 34** `[Perf] slow decision` rows, including `PersuasionUseAbility=108.0ms(0ctx)` (`L115`), `51.0ms(0ctx)` (`L2134`), and `28.4ms(0ctx)` (`L2085`); `Aid Another` cost `115.1ms` (`L2240`).
  - At `Tactics/TacticalEngine.cs:3751–3793`, `if (!InRangeNow(...))` invokes `PlanApproach(ctx, target.Position, range, needLos: true, out walk, out castOrigin, ...)` (`:3778`) **before** `if (item != null && SummonControl.IsOrdinarySummon(target))` (`:3792`) and **before** `ScoreAbility` (`:3808`).
- **Issue & Impact on play:**
  - Abilities with unique ranges (`Demoralize` = 30 ft, touch items = 2–5 ft) miss `ctx.Approaches` cache hits populated by weapon/spell ranges and trigger fresh A*/grid approach + 16-ring `SpotSearch` (`O(E × 16)` LoS/grid probes) against every out-of-range enemy—even when all enemies in the fight are undead/mind-immune (`ScoreAbility == 0`, producing `0ctx`) or when `item != null` targets an out-of-reach summon (`:3792`).
  - Across all partials of `TacticalEngine`, `ScoreAbility` only depends on `castOrigin` for `profile.IsProjectileArea`, `burst != null`, and real-time `AbilityDisruptBonus` (where `walk == 0f` is a strict upper bound). Notably, `DemoralizeUpgrades` (`Tactics/TacticalEngine.Martial.cs:351`) checks `caster.DistanceTo(enemy.Position) < 3f` (current position) rather than `castOrigin`.
- **Recommended fix:**
  1. Hoist the `ItemOnSummon` check (`:3792`) above `InRangeNow` (`:3751`).
  2. For unit-targeted abilities where `!profile.IsProjectileArea && burst == null` (and excluding `HellknightFearsomeness` unless radius-padded), evaluate `ScoreAbility` at `ctx.Unit.Position` with `walk = 0f` before calling `PlanApproach`; if `upperBound <= 0f` (or `<= MinSpentItemValue` for spent items), skip `PlanApproach` completely and record `NoGain`. Pass `castOrigin` into `DemoralizeUpgrades` once `PlanApproach` succeeds.
  - *Reuses:* Existing `ScoreAbility` and `UnusedState.Record`. *Per-decision cost:* Saves `30–115 ms` on crowded/undead fights; zero extra cost when `InRangeNow` is true. *Risk:* Low (provably preserves scores for non-area unit abilities).
- **Verification & Effort:** Add unit/audit check verifying `ItemOnSummon` precedes `PlanApproach` and replay undead/crowded fights checking `[Perf]` rows for `PersuasionUseAbility`. **Effort:** `S`.

---

#### `PERF-02` — Per-decision heap allocations in `ValueModel.PoisonDoses`, 0.5 s `RealTimePacing.SnapshotOf` allocations, and `O(U)` mount scan
- **Severity:** Medium | **Confidence:** Verified | **Modes:** Both (`PoisonDoses`), Real time (`SnapshotOf`, `IsMountBeingRidden`)
- **Location:**
  - `Tactics/ValueModel.cs` (`ValueModel.PoisonDoses`, lines `351–370`)
  - `Tactics/TacticalDriver.cs` (`RealTimeTactics.SnapshotOf`, lines `642–659`) & `Analysis/AoeDangerAnalyzer.cs` (`HarmfulAreaNear`, lines `425–456`)
  - `GameInterface/RealTimeController.cs` (`RealTimeController.IsMountBeingRidden`, lines `1330–1349`)
- **Evidence:**
  - `19 of 34` slow decisions in `Log.txt` coincided with Mono GC collections (`gc+1`), even with `WotRIncrementalGC` installed.
  - `ValueModel.PoisonDoses` (`:355–363`) allocates `var stay = new float[saves]` on entry and `var next = new float[saves]` inside the `for (int r = 0; r < laterRounds; r++)` loop (`laterRounds + 1` heap arrays per poison evaluation), unlike `RiskMath.FullAttackDropChance` (`Tactics/RiskMath.cs:37–39`) which reuses `[ThreadStatic]`/static scratch buffers.
  - `SnapshotOf` ran `917` times across 5 RT fights (every 0.5 s quiet tick per unit), allocating a `new HashSet<string>` (`AreasAround`), `InsideDanger` list, and LINQ closure each tick.
  - `IsMountBeingRidden` (`RealTimeController.cs:1335`) iterates all `Game.Instance.State.Units` (`O(U)`) per pet tick instead of `O(1)` `unit.Get<UnitPartSaddled>()?.Rider != null` (already used in `SummonControl.cs:145`).
- **Issue & Impact on play:** Unnecessary young-gen churn during large summon-pack RT fights increases incremental/stop-the-world Mono GC frequency, turning `40 ms` decisions into `450–706 ms` GC-coincident spikes.
- **Recommended fix:**
  - Reuse static scratch `float[]` buffers (for `saves <= 8`) in `ValueModel.PoisonDoses` matching `RiskMath.FullAttackDropChance`; replace `AreasAround`'s `HashSet<string>` in `SnapshotOf` with a direct allocation-free count over `Game.Instance.State.AreaEffects`; replace `IsMountBeingRidden`'s `State.Units` loop with `unit.Get<UnitPartSaddled>()?.Rider != null`.
  - *Cost:* Zero extra work; strictly reduces time and GC bytes. *Risk:* Minimal (main-thread / `ThreadStatic` safe).
- **Verification & Effort:** Existing `ValueModel` PoisonDoses unit tests + allocation check in `CompanionAI.Tests`. **Effort:** `S`.

---

### Section 2 — Decision Logic and Scoring Integrity

#### `LOGIC-01` — Out-of-combat *Soul Power* harvest loop drains all daily charges
- **Severity:** High | **Confidence:** Verified | **Modes:** Real time (out-of-combat transition)
- **Location:** `Tactics/TacticalEngine.SoulPower.cs` (`TacticalEngine.ReadSoulHarvest`, lines `56–71`) and `GameInterface/RealTimeController.cs` (`RealTimeController.HarvestMayStart`, lines `1528–1602`).
- **Evidence:**
  - `Log.txt:5266–5299`: Immediately after Fight 8 ended, Orvath logged 10 consecutive `[Harvest] Orvath -> Soul Power (burn 1, overflow +1/+2 -> +2/+4, souls 47/10 from 5 unit(s))` commands (`Command #534..#543`), each completing with `Success` after 6.0 s while `burn 1`, `overflow +1/+2`, and `souls 47/10 from 5 unit(s)` never changed.
  - Save `Manual_210_0_5_0_test.zks` (saved at `L5270`) + `DarkElementalistSoulPowerAbility.jbp` + `ilspycmd` on `Kingmaker.UnitLogic.Abilities.Components.AbilityTargetsAround.Select` / `GameHelper.GetTargetsAround`:
    1. `ReadSoulHarvest` (`SoulPower.cs:58`) writes `if (other == null || other == unit || !other.IsInGame && !(other.Descriptor?.State?.IsDead ?? false)) continue;` — missing parentheses around `||` causes `!other.IsInGame` to be ignored for every dead unit, and `ReadSoulHarvest` omits three native `AbilityTargetsAround.Select` gates: `LineOfSightGeometry.Instance.HasObstacle(unit.EyePosition, other.Position)` (`checkLOS: true`), `!other.Descriptor.State.Features.IsUntargetable`, and `(!CanTargetFriends -> other.IsPlayerFaction || unit.CanAttack(other))` plus `MechanicsDistance` vs center-to-center `Vector3.Distance`.
    2. In `party.json`, dead summons `554A6`, `554E7`, and `70436` lacked `DarkELementalistSoulPowerOnceBuff` (`e789327ba30cf6d45b282bbbba792a5e`) because native `AbilityTargetsAround.Select` rejected them (blocked LoS / untargetable), leaving Orvath stuck at `SuccessfullSoulPowerFeature` rank `1`, while `ReadSoulHarvest` kept summing their `47` HD (`>= 10` pool).
    3. In `RealTimeController.cs:1592`, `if (t.Command.IsActed) { Harvests.Remove(id); return true; }` resets the per-unit retry cap (`HarvestMaxTries = 2`) whenever the cast animation finishes, without checking whether burn or overflow rank actually changed!
- **Issue & Impact on play:** Whenever dead units within 30 ft are behind obstacles or untargetable after combat, a Dark Elementalist repeats *Soul Power* every 6 s until all daily charges are exhausted.
- **Recommended fix:**
  1. In `ReadSoulHarvest`, parenthesize `!other.IsInGame || !(...)` and call `GameHelper.GetTargetsAround(unit.EyePosition, profile.AoERadius, checkLOS: true, includeDead: true)` (filtering `!other.Descriptor.State.Features.IsUntargetable` and the `CanTargetFriends` faction rule) so the reader matches `AbilityTargetsAround.Select` 1-to-1.
  2. In `RealTimeController.HarvestTry`, snapshot `(AcceptedBurn, OverflowRank, Units)` at issue time; if `t.Command.IsActed` finishes with identical state, increment `Tries` instead of calling `Harvests.Remove(id)` so `HarvestMaxTries` halts futile recasts until the next fight.
  - *Reuses:* Native `GameHelper.GetTargetsAround` and `RealTimeController.HarvestTry`. *Cost:* Runs only once out-of-combat when burn > 0. *Risk:* Low.
- **Verification & Effort:** `ProfileAudit` IL check on `ReadSoulHarvest` (`GetTargetsAround`) + unit test on `HarvestTry` no-progress cap + in-game Dark Elementalist post-fight test. **Effort:** `S`.

---

#### `LOGIC-02` — Dominated allies (`TurnedAllies`) leak into `AddMobilityCandidate`, `AddWeaponSetCandidate`, `OffenceOf`, and `AddShifterFuryCandidates`
- **Severity:** High | **Confidence:** Verified | **Modes:** Both
- **Location:**
  - `Tactics/TacticalEngine.cs` (`Decide` lines `480–526`, `AddWeaponCandidates` line `2889`)
  - `Tactics/TacticalEngine.Modes.cs` (`AddMobilityCandidate`, lines `981–986`)
  - `Tactics/TacticalEngine.WeaponSets.cs` (`AddWeaponSetCandidate`, lines `79–95, 132–139`)
  - `Tactics/TacticalEngine.Buffs.cs` (`OffenceOf`, lines `1212–1214`)
  - `Tactics/TacticalEngine.Shifter.cs` (`AddShifterFuryCandidates`, lines `235–259`)
- **Evidence:**
  - In Fight 1 (`Log.txt:280, 299, 390, 615–616, 656, 854`), while companion `arcan` was dominated (`[Faction] arcan turned`), companions and summons repeatedly priced `Move+Attack->arcan` inside Mobility evaluation and `[Grapple] Wenduag -> arcan` before `SparesTurnedAlly` discarded direct attacks at `TacticalEngine.cs:525`.
  - Inspection of candidate generators running *before* `:525` confirms:
    1. `AddMobilityCandidate` (`Modes.cs:981`) builds `takeable` without `!SparesTurnedAlly(ctx, c)`, taking `.Take(3)` (`:986`) — starving real enemies out of the top-3 sample or emitting a self-targeted `CandidateKind.Mode` (`Target == null`) that bypasses `SparesTurnedAlly` and toggles Mobility ON (50% speed penalty) for an attack `Decide` will discard.
    2. `AddWeaponSetCandidate` (`WeaponSets.cs:93, 135`) prices `ctx.Enemies` without skipping `ctx.TurnedAllies` and emits `CandidateKind.WeaponSet` (`Target == null`), **bypassing `SparesTurnedAlly`** to spend a Move action swapping weapon sets to hit a dominated companion.
    3. `OffenceOf` (`Buffs.cs:1212`) picks the nearest `ctx.Enemies` unit—typically the dominated companion standing inside the party backline—skewing buff/toggle/Shifter appraisals and letting `AddShifterFuryCandidates` (`Shifter.cs:235`) toggle Shifter's Fury ON with zero real enemies in reach.
- **Issue & Impact on play:** Whenever an enemy lands *Dominate Person*, party members can waste move actions swapping weapons, halve their speed via Mobility, or misprice offensive buffs against their own dominated teammate.
- **Recommended fix:**
  - Skip `ctx.TurnedAllies.Contains(enemy)` at the top of `AddWeaponCandidates`, `AddWeaponSetCandidate`, `OffenceOf`, and `AddShifterFuryCandidates` (keeping `SparesTurnedAlly` at `:525` as a safety net for abilities/grapples), and add `!SparesTurnedAlly(ctx, c) && !PolicyBlocks(ctx, c) && !PointlessAgainstHelpless(ctx, c, false)` to `AddMobilityCandidate`'s `takeable` predicate.
  - *Reuses:* `ctx.TurnedAllies` (`HashSet<UnitEntityData>`, `O(1)` lookup). *Cost:* Saves work when allies are turned. *Risk:* Very low (hostile CC/dispel abilities still see `ctx.Enemies` via `EvaluateAbility`).
- **Verification & Effort:** `ProfileAudit` member-reference check on `AddWeaponSetCandidate`/`AddMobilityCandidate`/`OffenceOf` + Fight 1 Dominate replay. **Effort:** `S`.

---

#### `LOGIC-03` — `HasAvailableBookCopy` suppresses higher-CL/DC scrolls & wands, `Conservative`-blocked spellbook slots, and Move/Swift potions
- **Severity:** High | **Confidence:** Verified | **Modes:** Both
- **Location:** `Tactics/TacticalEngine.cs` (`TacticalEngine.DiscoverItemAbilities` lines `3470–3506` and `HasAvailableBookCopy` lines `3608–3609`).
- **Evidence:**
  - `TacticalEngine.cs:3498`: `if (HasAvailableBookCopy(ctx, ability, item.Kind)) { NoteUnused(..., UnusedReason.SlotCopy); continue; }` where `HasAvailableBookCopy` (`:3608–3609`) checks `(kind == UsableItemType.Potion || kind == UsableItemType.Scroll || kind == UsableItemType.Wand) && ctx.Unit.Abilities.Enumerable.Any(a => a?.Data != null && a.Data.Blueprint == item.Blueprint && a.Data.IsAvailable)`.
- **Issue & Impact on play:**
  1. **Caster-level / DC blindness:** A level 7 cleric holding a CL 15 *Scroll of Greater Dispel Magic* or high-DC scroll is forbidden from using the scroll if they prepared one CL 7 copy in their spellbook—even against a boss whose dispel check fails at CL 7 and succeeds at CL 15.
  2. **`Conservative` (`Progressive`) policy dead-end:** Under `SpellResourcePolicy.Progressive`, `ApplyProgressive` withholds top-circle spellbook slots on trash/normal fights, yet `HasAvailableBookCopy` only checks `a.Data.IsAvailable`—blocking the wand/scroll before scoring *and* withholding the spellbook slot afterwards.
  3. **Action-slot mismatch on Potions (e.g., Drinking Swift / Underground Chemist / Fast Bombs / Move-action potions):** After a character spends their Standard action (`ctx.HasStandard == false`), `a.Data.IsAvailable` on their Standard-action *Cure Serious Wounds* spell is still `true` (action affordability is checked by `Affordable(ctx, slot)`), so `HasAvailableBookCopy` blocks a Move- or Swift-action healing potion they could drink right now to survive!
- **Recommended fix:**
  - Narrow `HasAvailableBookCopy(ctx, item, kind)` to return `true` only when a spellbook `copy` satisfies: (a) `Affordable(ctx, SlotOf(copy))` and `SlotOf(copy)` is no slower than `SlotOf(item)`, (b) `copy.CasterLevel >= item.CasterLevel` (and `copy.SpellLevel >= item.SpellLevel`), and (c) `copy` is not currently withheld by `ProgressiveGate` for `ctx`.
  - *Reuses:* Existing `SlotOf`, `Affordable`, and `ProgressiveGate`. *Cost:* Negligible (`O(abilities)` only on belt items). *Risk:* Low (`ConsumableWorth` / `MinSpentItemValue` still prevents wasteful item spend).
- **Verification & Effort:** Extract pure `BookCopyRules.SuppressesItem(...)` into `Tactics/` with unit tests in `CompanionAI.Tests` covering CL upgrade, `Progressive` gate, and Swift potion with `HasStandard == false`. **Effort:** `S`.

---

#### `LOGIC-04` — `NaN` passthrough in `RiskMath`/`ValueModel` clamps, missing ally-HP wake in `RealTimePacing`, and TB vs RT AoE-crossing retry asymmetry
- **Severity:** Medium | **Confidence:** Verified | **Modes:** Both (`RiskMath`/`ValueModel`), Real time (`RealTimePacing`), Turn-based (`PathEntersArea`)
- **Location:**
  - `Tactics/RiskMath.cs` (`Clamp01` lines `16–21`, `RoundDropChance` lines `91–97`, `ExpectedTakenIfStillUp` lines `105–112`) & `Tactics/ValueModel.cs` (`Clamp` line `404`)
  - `Tactics/RealTimePacing.cs` (`ShouldWake`, lines `30–48`) & `Tactics/TacticalDriver.cs` (`Act`, line `693`)
  - `GameInterface/CommandDispatcher.cs` (`TryPrepare` lines `357–362` vs `RealTimeWalkRefused` lines `560–566`) & `Core/TurnBased/TurnBasedController.cs` (lines `99–101`)
- **Evidence & Issues:**
  1. **`NaN` propagation:** `RiskMath.Clamp01(float v)` (`:19`: `v < 0f ? 0f : v > 1f ? 1f : v`) and `ValueModel.Clamp` (`:404`) return `NaN` when `v` is `NaN` (unlike `FullAttackDropChance` `:46` which safely writes `!(perHit > 0f)` and `RepositionGain` which guards `float.IsNaN`). If any upstream modded damage/stat query yields `NaN`, `RoundDropChance` propagates `NaN` into candidate scores, making `<`/`>` comparisons false.
  2. **Silent ally-crisis during RT quiet wait:** `RealTimePacing.ShouldWake` (`:30–48`) wakes a unit early on `current.Hp < then.Hp` (self damage) or `current.Allies < then.Allies` (ally already unconscious/dead), but **not** when a conscious teammate drops from 100% to 10% HP—delaying emergency heals (`Lay on Hands`, `Quick Channel`, *Heal*) by up to `RealTimeDecisionInterval` (`2.0 s`). Also `TacticalDriver.cs:693` passes `ModSettings.Instance?.RealTimeDecisionInterval ?? 0.5f` into `QuietSeconds` without an upper `3.0f` clamp.
  3. **TB AoE-crossing retry gap (`REVIEW_86_89` R6):** When a navmesh path bends through a live AoE in RT, `RealTimeWalkRefused` (`:560–566`) sets `LastAreaCrossing` and `TacticalDriver.cs:738–748` calls `CombatMemory.NoteAreaCrossing(...)` so attempt #2 prices `[through X]`. In TB, `TryPrepare` (`:357`) calls the 3-arg `PathEntersArea` overload that discards `enterFrom`/`enterTo`, dropping the advance for the entire turn without pricing the crossing.
- **Recommended fix:**
  - Guard `if (float.IsNaN(v)) return 0f;` (or `lo`) in `RiskMath.Clamp01` and `ValueModel.Clamp` and use `!(danger > 0f)` in `RiskMath`; add `CriticalAllies` (count of conscious allies below `0.40f` HP) to `RealTimePacing.Snapshot` and clamp `QuietSeconds` to `[0.2f, 3.0f]`; wire `LastAreaCrossing` + `CombatMemory.NoteAreaCrossing` into TB `TryPrepare` / `TurnBasedController.ProcessTurn`.
  - *Cost:* `O(1)` per check. *Risk:* Low.
- **Verification & Effort:** Unit tests in `RiskMathTests`, `ValueModelTests`, and `RealTimePacingTests`. **Effort:** `S`.

---

### Section 3 — Summons, Pets and Companion Parity

#### `SUM-01` — Unconscious summoner drops living summons, pet-cast summons (e.g., Aivu) are refused, MC's pet uses `ControlCompanions`, and `PotionForOther` ignores `PotionHealThresholdPercent`
- **Severity:** Medium | **Confidence:** Verified | **Modes:** Both
- **Location:**
  - `GameInterface/SummonControl.cs` (`Read` line `155`, `InParty` lines `165–172`) & `Tactics/SummonRules.cs` (`ShouldDrive` lines `82–83`)
  - `GameInterface/CustomBrainPatch.cs` (`ShouldControlUnit`, lines `174–185`)
  - `Tactics/CombatMath.cs` (`HealThreshold`, lines `181–187`)
- **Evidence & Issues:**
  1. **Unconscious summoner abandons pack:** `SummonControl.Read` (`:155`) sets `SummonerConscious = summoner.IsInGame && summoner.Descriptor?.State != null && summoner.Descriptor.State.IsConscious`, and `SummonRules.ShouldDrive` (`:82`) refuses `!f.SummonerConscious`. The instant Nenio or Orvath drops below 0 HP, all of their living summons revert to vanilla AI (breaking Selective AoE / `SparesTurnedAlly` / `BurstWatch` discipline right when the party needs smart play most).
  2. **Pet-cast summons refused:** `SummonControl.InParty` (`:165–172`) checks `Game.Instance.Player.PartyCharacters` (`UnitReference` list of non-pet companions), which excludes Azata's dragon companion **Aivu** and any modded pet with summon spells (`InParty(summoner) == false`).
  3. **MC pet toggle mismatch:** `CustomBrainPatch.ShouldControlUnit` (`:174–185`) checks `unit.IsMainCharacter` before falling into `ControlCompanions`, so a player with `ControlMainCharacter = false, ControlCompanions = true` has AI Control drive their mounted/unmounted animal companion unless manually disabled per row (and vice versa).
  4. **`PotionForOther` threshold mismatch:** `CombatMath.HealThreshold` (`:184`) checks `if (item != null && target == caster)` for `PotionHealThresholdPercent`, so `Infusion` / `PotionForOther` belt handovers use `Math.Max(0.35f, HealAtHPPercent / 100f + 0.2f)` (`50%` default) instead of the slider `PotionHealThresholdPercent` (`65%` default).
- **Recommended fix:**
  - Replace `SummonerConscious` with `SummonerInPartyAndPresent` (`summoner.IsInGame && !summoner.Descriptor.State.IsFinallyDead` or keep driving while `summoner.IsPlayerFaction` using `PeekSettings(summoner)`), allow `summoner.IsPet && InParty(summoner.Master)` in `SummonControl.InParty`, align MC unmounted/mounted pet default gate with `Master.IsMainCharacter` (see Open Questions), and drop `&& target == caster` on healing potions in `CombatMath.HealThreshold`.
  - *Cost:* `O(1)`. *Risk:* Low (update `SummonRulesTests` for unconscious-summoner expectation).
- **Verification & Effort:** Unit tests in `SummonRulesTests` + `ValueModel` threshold tests. **Effort:** `S`.

---

### Section 4 — Safety and Fail-Safes

*(Note on verified invariants: Across the entire codebase, **nothing** writes `TurnController.Status`, `SwitchFactions`, `GroupId`, or `IsDirectlyControllable`, and every issued combat action routes through `CommandDispatcher.Run` aside from free/instant activatable `toggle.IsOn` flips noted in `MOD-02`.)*

#### `SAFE-01` — Player-issued manual orders (`UnitCommand.CreatedByPlayer`) can be interrupted in Real-Time and followed up / cleared in Turn-Based
- **Severity:** High | **Confidence:** Verified | **Modes:** Both
- **Location:**
  - `GameInterface/RealTimeController.cs` (`ProcessUnit` line `330`, `IsCommandStuck` lines `352–395`, `DropUnstartableWhileNauseated` line `858`)
  - `Core/TurnBased/TurnBasedController.cs` (`ProcessTurn` lines `64–103`, `Wait` line `171`, `IsClearableLeftover` lines `230–236`)
- **Evidence:**
  - `TrapAvoidancePatch.cs:71` explicitly checks `if (moveCmd.CreatedByPlayer) return true;` to preserve manual player commands.
  - Neither `RealTimeController` nor `TurnBasedController` checks `cmd.CreatedByPlayer`:
    1. In Real-Time, if the player manually clicks a companion to walk through a doorway (`UnitMoveTo`, `CreatedByPlayer == true`) and congestion slows start/progress for `2.0 s`, `IsCommandStuck` (`RealTimeController.cs:383`) calls `currentCmd.Interrupt()` and AI Control overwrites the player's order. Similarly, `ShouldReplanOnNewThreat` / `ShouldReplanMove` (`:322–335`) interrupts unacted `CreatedByPlayer` commands when a reinforcement spawns.
    2. In Turn-Based, if a player queues an unstarted command (`!cmd.IsStarted`), `IsClearableLeftover` (`TurnBasedController.cs:230–236`) treats it as a leftover and `Wait` (`:171`) interrupts it after `1.0 s`; and once a player's manual move or standard action finishes, `ProcessTurn` (`:64–103`) immediately takes over the rest of that unit's turn unless AI is toggled off for that character.
- **Issue & Impact on play:** Players who keep AI Control enabled while giving occasional tactical overrides (kiting a boss, pulling a lever, pre-positioning) will have their manual commands interrupted in RT or immediately followed by unwanted AI actions in TB.
- **Recommended fix:**
  - Add a shared `CommandDispatcher.IsPlayerCommand(UnitCommand cmd)` (`cmd != null && cmd.CreatedByPlayer`) helper (matching `WrathTactics.Engine.PlayerCommandGuard`):
    - In `RealTimeController`, never `Interrupt()` or replan over a running/queued `CreatedByPlayer` command (wait until it finishes + 1 decision interval).
    - In `TurnBasedController`, exclude `CreatedByPlayer` from `IsClearableLeftover` (and optionally yield the remainder of the current turn if a `CreatedByPlayer` command acted this turn — see Open Questions).
  - *Reuses:* Native `UnitCommand.CreatedByPlayer` property (verified in `Assembly-CSharp.dll` and `TrapAvoidancePatch.cs:71`). *Cost:* 1 boolean read. *Risk:* Low.
- **Verification & Effort:** Pure `PlayerOrderRules` unit tests + TB/RT manual-click playtest. **Effort:** `S`.

---

#### `SAFE-02` — Two turn-completion hang gaps in `TurnBasedPatches.CompleteTurn` (15 s running-command timeout and idle mount command)
- **Severity:** High | **Confidence:** Verified | **Modes:** Turn-based
- **Location:** `GameInterface/CustomBrainPatch.cs` (`TurnBasedPatches.CompleteTurn`, lines `364–392`) and `Core/TurnBased/TurnBasedController.cs` (`Wait`, lines `180–186`).
- **Evidence:**
  - `TurnBasedController.Wait` (`:180–186`) returns `ExecutionResult.EndTurn("Wait timeout")` at `COMMAND_MAX_WAIT` (`15.0 s`) **without** interrupting the stuck command, setting `memory.Finished = true`.
  - `TurnBasedPatches.CompleteTurn` (`CustomBrainPatch.cs:370–391`) then checks:
    - `bool noCommands = unit.Commands.Empty && (mount == null || mount.Commands.Empty);` (`:370`)
    - `if (noCommands) { ... ForceToEnd(); }` (`:371–384`)
    - `else if (!unit.Commands.Empty && !unit.Commands.IsRunning()) { ... unit.Commands.InterruptAll(); }` (`:385–391`)
  - **Gap A:** If a command gets stuck in animation/pathing with `unit.Commands.IsRunning() == true` past 15 s, `noCommands` is `false` AND `!unit.Commands.IsRunning()` is `false` — neither branch runs, and because `memory.Finished` is already `true`, `ProcessTurn` never runs again, stalling the turn forever until the player toggles TB off.
  - **Gap B:** If `unit.Commands.Empty` is `true` while `mount != null && !mount.Commands.Empty && !mount.Commands.IsRunning()`, `noCommands` is `false` AND `!unit.Commands.Empty` is `false` — again hitting neither branch forever.
- **Issue & Impact on play:** Rare animation/mount command stalls in Turn-Based combat softlock turn progression instead of recovering after the 15 s cap.
- **Recommended fix:**
  1. In `TurnBasedController.Wait` (`:180–186`), interrupt non-cutscene commands on `unit` (and `unit.GetSaddledUnit()`) when `COMMAND_MAX_WAIT` triggers.
  2. In `CompleteTurn` (`:385`), broaden the cleanup branch to also fire when `mount != null && !mount.Commands.Empty && !mount.Commands.IsRunning()` (interrupting `mount.Commands.InterruptAll()` as well) and enforce a hard post-`Finished` wall-clock backstop (`> 5 s`) that interrupts stuck running commands (excluding `UnitCutscene` / `UnitAreaTransition`) so `noCommands` is reached on the next tick.
  - *Reuses:* Existing `CompleteTurn` → `ForceToEnd()` flow (still zero writes to `TurnController.Status`). *Cost:* `O(1)`. *Risk:* Low.
- **Verification & Effort:** Extract pure `TurnCompletionRules` into `CompanionAI.Tests` covering all `(riderEmpty, riderRunning, mountEmpty, mountRunning, timedOut)` combinations + `ProfileAudit` IL check. **Effort:** `S`.

---

#### `SAFE-03` — Mounted units in Real-Time bypass `RealTimeWalkRefused` AoE/AoO safety checks, `ProcessPendingUnitsQueue` drops conscious Diehard units, and `PreBuffController.Tick` lacks cutscene/dialog guards
- **Severity:** Medium | **Confidence:** Verified | **Modes:** Real time & Out-of-combat
- **Location:**
  - `GameInterface/CommandDispatcher.cs` (`RealTimeWalkRefused`, line `537`)
  - `GameInterface/RealTimeController.cs` (`ProcessPendingUnitsQueue`, line `572`)
  - `GameInterface/PreBuffController.cs` (`Tick`, lines `263–292`)
- **Evidence & Issues:**
  1. **Mounted RT AoE/AoO bypass:** `CommandDispatcher.RealTimeWalkRefused` (`:537`) starts with `if (CombatController.IsInTurnBasedCombat() || !unit.IsInCombat || unit.RiderPart != null) return false;`. Because `RealTimeWalk(start, goal)` queries an independent navmesh path without mutating the rider's or mount's `Seeker`, returning `false` on `unit.RiderPart != null` needlessly disables `PathEntersArea`, `WalkProvokesMore`, and `pathConstraint` for every mounted companion (Seelah on Iomedae's steed, Lann/Wenduag pets, Bismuth riders) in Real-Time!
  2. **Diehard pending-queue drop:** `RealTimeController.ProcessPendingUnitsQueue` (`:572`) checks `if (unit == null || !unit.IsInGame || unit.Descriptor.State.IsDead || unit.HPLeft <= 0) continue;` — leftover from before v0.3.14 (`IsConscious` replaced `HPLeft <= 0` in `ProcessUnit` `:160`, so a queued Diehard/Orc Ferocity companion at `0` or negative HP is silently dropped from `_pendingUnitsQueue`).
  3. **Out-of-combat Pre-Buff cutscene/dialog guard:** `PreBuffController.Tick` (`:263–292`) issues spell commands without checking `RealTimeController.QuiverModeBlock()` (`CutsceneLock.Active`, `DialogController`, `IsPaused`), risking interrupted/lost pre-buff slots if a cutscene triggers mid-queue.
- **Recommended fix:**
  - In `RealTimeWalkRefused`, remove `|| unit.RiderPart != null` and evaluate geometry using `var mover = unit.GetSaddledUnit() ?? unit;` (passing `mover` for footprint/AoO reach while checking AoE danger on both `unit` and `mover`); replace `unit.HPLeft <= 0` at `RealTimeController.cs:572` with `!unit.Descriptor.State.IsConscious`; exit/pause `PreBuffController.Tick` when `RealTimeController.QuiverModeBlock() != null`.
  - *Cost:* 1 navmesh query per mounted RT move (same as unmounted). *Risk:* Low.
- **Verification & Effort:** `ProfileAudit` check + mounted RT AoE playtest. **Effort:** `S`.

---

### Section 5 — Functionality Gaps and Mod Compatibility

#### `MOD-01` — Unisolated `HarmonyInstance.PatchAll` in `Main.Load` aborts the entire mod if any optional attribute patch fails
- **Severity:** High | **Confidence:** Verified | **Modes:** Both (mod startup)
- **Location:** `Main.cs` (`Main.Load`, lines `49` and `98–102`).
- **Evidence:**
  - `Main.Load` (`:49`) executes `HarmonyInstance.PatchAll(Assembly.GetExecutingAssembly());` inside a single outer `try/catch` (`:98–102`) that sets `Enabled = false` and returns `false` on any exception.
  - Meanwhile, the four core combat patches (`PatchTickBrainManually`, `PatchStartTurnManually`, `PatchTurnControllerTickManually`, `PatchTurnControllerPrepareManually`, lines `54–70`) were carefully built with individual `try/catch` isolation so partial patch failures degrade gracefully!
  - `PatchAll` discovers optional `[HarmonyPatch]` classes (`PetItemsPatch`, `PlayerToggleSlotPatch`, `PlayerToggleItemPatch`, `TrapAvoidancePatch`, `CombatPatches`, `TurnBasedPatches.EndTurn`). If an Owlcat hotfix or UI overhaul mod alters `MechanicActionBarSlotActivableAbility` or `ActionBarSlotVM`, `PatchAll` throws before line `54` and kills all combat AI.
- **Issue & Impact on play:** Single point of startup fragility across optional non-combat patches.
- **Recommended fix:**
  - Replace `HarmonyInstance.PatchAll(Assembly.GetExecutingAssembly())` with a loop over `HarmonyInstance.CreateClassProcessor(type).Patch()` wrapped in per-type `try/catch` blocks: keep `CombatPatches` and `TurnBasedPatches` required for their modes, and degrade optional patches (`PetItemsPatch`, `PlayerToggle*Patch`, `TrapAvoidancePatch`) with a clear warning in `Main.Log` + `Main.PatchStatus`.
  - *Cost:* Startup-only (`< 2 ms`). *Risk:* Very low.
- **Verification & Effort:** `ProfileAudit` reflection check verifying `Main.Load` does not call bulk `PatchAll(Assembly)`. **Effort:** `S`.

---

#### `MOD-02` — Third-party mod interop gaps (`CodexLib` `NoManual*` toggle lock bypass & `int` sum overflow, exact single-version MVID pins, `ExecuteToggle` authority bypass, and unmodeled victim Grapple/SwallowWhole states)
- **Severity:** Medium | **Confidence:** Verified | **Modes:** Both
- **Location:**
  - `Tactics/TacticalEngine.Toggles.cs` (`ModToggleProvider` lines `310–311`, `ToggleGroupRoom` lines `780–790`, `ExecuteToggle` line `884`)
  - `Tactics/ModdedBurnProperties.cs` (lines `15–76`) & `Tactics/ToggleSpendOverride.cs` (lines `6–58`)
  - `Tactics/TacticalEngine.HeldStates.cs` & `Tactics/TacticalEngine.Grapple.cs` (grappler-only modeling)
- **Evidence (from PE metadata + `ilspycmd` scan across all 12 supplied mod DLLs):**
  1. **`CodexLib` (`DarkCodex`) `NoManual*` convention:** Decompiling `CodexLib.Patch_ActivatableActionBar` (`CodexLib.dll`) reveals `CodexLib.Const` encodes `WeightInGroup = 788704819` (`NoManualOn`), `788704820` (`NoManualOff`), and `788704821` (`NoManualAny`) to forbid manual toggling in `MechanicActionBarSlotActivableAbility.OnClick`. Because `ExecuteToggle` (`Toggles.cs:884`) sets `toggle.IsOn = true` directly on `ActivatableAbility`:
     - Ungrouped (`Group == ActivatableAbilityGroup.None`) `CodexLib` controller/internal toggles bypass `OnClick` and can be switched on/off directly by AI Control!
     - If two `CodexLib` toggles share a non-`None` group, `Toggles.cs:785` sums `WeightInGroup` in 32-bit `int` (`788,704,819 * 3 > int.MaxValue`), risking signed overflow!
  2. **Single-version MVID pins:** `Toggles.cs:310–311` and `ModdedBurnProperties.cs:20–24` pin exact `ModuleVersionId` GUIDs for `TabletopTweaks-Core`, `TomeOfTheFirebird`, and `Psionics`. While fail-closed safety is intentional (`docs/TACTICAL_AI.md`), any minor rebuild of those mods silently drops burn/toggle-spend readers to unknown/withheld even when the target method IL and field layout are 100% unchanged.
  3. **`ExecuteToggle` skips `SummonControl.ShouldDriveForIssue`:** Unlike `CommandDispatcher.Run` (`CommandDispatcher.cs:45–55`), `ExecuteToggle` (`Toggles.cs:884`) mutates `toggle.IsOn` directly without calling `SummonControl.ShouldDriveForIssue(unit)` or `SummonControl.AbilityRefusal(...)`.
  4. **Victim `UnitPartGrappleTarget` & `UnitPartSwallowWhole` (`Devoured`):** `TacticalEngine.Grapple.cs` prices the *grappler's* hold (`UnitPartGrappleInitiator`), while a companion *pinned/grappled* by a monster (`UnitPartGrappleTarget`) or swallowed whole (`UnitPartSwallowWhole`) does not yet evaluate *Break Free* / concentration / light-weapon escape options.
- **Recommended fix:**
  - Treat `WeightInGroup` in `788704819..788704821` as engine-off-limits (`NoManualOn` blocks starting; `NoManualOff`/`NoManualAny` blocks stopping) and use `long` when summing `WeightInGroup` in `Toggles.cs:785`; add `SummonControl.ShouldDriveForIssue` check at entry to `ExecuteToggle`; replace or supplement exact MVID pins with deterministic method-body IL + field-signature hashes (so harmless rebuilds keep working while structural changes still fail closed). Score victim Break Free / SwallowWhole in Roadmap (`Chapter 5`).
  - *Cost:* `O(1)` integer check per toggle. *Risk:* Low.
- **Verification & Effort:** Add `CodexLib` `788704819..788704821` cases to `ToggleCosts.Native` / `CompanionAI.Tests` + `ProfileAudit` check on `ExecuteToggle`. **Effort:** `S` (`CodexLib` + `ExecuteToggle`), `M` (structural IL hashes / victim grapple).

---

### Section 6 — Code Hygiene, Coupling and Testability

#### `HYG-01` — Post-combat static entity retention across area unloads and fail-open `catch` blocks on preflight/math paths
- **Severity:** Medium | **Confidence:** Verified | **Modes:** Both
- **Location:**
  - `Tactics/CombatMemory.cs` (`ResetCombat`, lines `483–514`), `GameInterface/CustomBrainPatch.cs` (`OnPartyCombatEnd`, lines `500–553`), `Tactics/CombatMath.cs` (`ClearAttackCache` lines `362–377`, `DamageContexts` line `984`, `DeliveryWeapons` line `2346`), `Tactics/TacticalEngine.cs` (`s_ActiveEnemies`/`s_CoupDeGraceAllies` lines `1098–1100`, `ReleaseAbilities` line `2640`)
  - `GameInterface/CommandDispatcher.cs` (`PathEndVerdict` lines `462–466`, `RealTimeWalkRefused` lines `570–578`), `Tactics/TacticalEngine.Spots.cs` (`CellFreeAt` line `143`), `Analysis/HitChanceCalculator.cs` (`CalculateSpellResistance` lines `539–544`, `CalculateAbilityHitChanceInternal` lines `1412–1418`)
- **Evidence & Issues:**
  1. **Post-combat entity retention:** `OnPartyCombatEnd` calls `CombatMemory.ResetCombat()`, which clears tactical histories, **but never calls `CombatMath.ClearAttackCache()`** or clears `DamageContexts`, `ReleaseAbilities`, `s_Strikes` (`TacticalEngine.Strikes.cs:25`), `s_ChainDamage` (`TacticalEngine.Ricochet.cs:97`), or `s_ActiveEnemies`. Those static collections hold strong references to destroyed/unloaded `UnitEntityData`, `MechanicsContext`, and `AreaEffectEntityData` graphs across save loads and area transitions until the next fight starts. `CombatMath.DeliveryWeapons` (`:2346`) is never cleared for the process lifetime.
  2. **Fail-open `catch` blocks:** Out of 950 `catch` blocks in the mod, most safety boundaries rightly fail closed (`BurstWatch.PermanentDeathTo`, `SelectiveRule`, `HasLivingSummon`), but four live paths **fail open**:
     - `CommandDispatcher.PathEndVerdict` (`:462–466`) returns `SpotRules.PathEnd.InReach` on exception;
     - `CommandDispatcher.RealTimeWalkRefused` (`:570–578`) returns `false` (walk *allowed*) on exception when `pathConstraint == null`;
     - `TacticalEngine.Spots.CellFreeAt` (`:143`) returns `true` (cell *free*) on exception (whereas `CellSpot` `:164` returns `false`);
     - `HitChanceCalculator` (`:543, :1417`) fabricates optimistic `0.80f` SR penetration and `0.75f` hit chance on exception instead of `0f` + once-per-fight warning.
- **Recommended fix:**
  - Call `CombatMath.ClearAttackCache()` and clear `DamageContexts`, `DeliveryWeapons`, `ReleaseAbilities`, `s_Strikes`, `s_ChainDamage`, `s_ActiveEnemies`, and `s_CoupDeGraceAllies` inside `CombatMemory.ResetCombat()`; flip the four fail-open `catch` blocks to fail closed (`OutOfReach` / `true` / `false` / `0f`) with `CombatMemory.ReportOnce` logging.
  - *Cost:* Runs once at combat end / on exception only. *Risk:* Low.
- **Verification & Effort:** `ProfileAudit` check asserting `ResetCombat` clears `CombatMath` caches + static review of `catch` defaults. **Effort:** `S`.

---

#### `HYG-02` — Partial-class concentration (`6,610`-line `TacticalEngine.cs`), 90%-dead `GameAPI.cs`, live EventBus raise during scoring, and game-coupled rules extractable to `CompanionAI.Tests`
- **Severity:** Low | **Confidence:** Verified | **Modes:** Both
- **Location:**
  - `Tactics/TacticalEngine.cs` (`1–6610`; `ScoreAbility` `4289–5589` = `1,301` lines; `EvaluateAbility` `3549–4100` = `552` lines)
  - `GameInterface/GameAPI.cs` (`1–596`), `GameInterface/CustomBrainPatch.cs` (`_tickCounter` line `31`, `CombatModePatches.CheckModeChange` lines `560–578`), `GameInterface/TrapAvoidancePatch.cs` (`FindNearestSafePosition` lines `129–160`)
  - `Tactics/TacticalEngine.SummonChoice.cs` (`ExpectedCount`, line `112`: `EventBus.RaiseEvent<ICalculateSummonUnitsCount>`)
- **Evidence & Concrete Testability Extractions:**
  - **Dead code in live files:** `28 of 31` `public static` methods in `GameInterface/GameAPI.cs` have **zero callers** anywhere in the repository; `CombatModePatches.CheckModeChange`, `TrapAvoidancePatch.FindNearestSafePosition`, and `Abstraction/{IAbilityData,IGameUnit,PathfinderAbilityAdapter,PathfinderUnitAdapter}` are completely dead.
  - **Scoring purity:** `TacticalEngine.SummonChoice.ExpectedCount` (`:112`) raises live `EventBus.RaiseEvent<ICalculateSummonUnitsCount>` during candidate scoring; caching per `(caster, abilityBlueprint, casterLevel)` for the decision avoids repeated global EventBus dispatch against modded subscribers.
  - **Five concrete extractions to `CompanionAI.Tests` (pure `*Rules.cs`):**
    1. `CommandOutcomeRules` from `Tactics/TacticalDriver.cs:31–59, 78–105` (`LearnFromLastCommand` & `RecordRejected` outcome/rejection mapping);
    2. `PathBudgetRules` from `GameInterface/CommandDispatcher.cs:283–385` (TB 5-ft step lock, `actsAfterWalk` single-move cap, `ForceFullAttack` >5 ft rejection);
    3. `MovementBudgetRules` extending `Tactics/ActionRules.cs` from `Tactics/TacticalEngine.cs:1002–1043` (surprise round, post-5-ft clamp, RT 6 s vs 3 s horizon);
    4. Decouple `Tactics/ConsumablePolicy.cs` from `Kingmaker.*` `using`s (`:4–6`) so `IsAllowed` is directly linked in `CompanionAI.Tests.csproj`;
    5. `TurnWaitRules` from `Core/TurnBased/TurnBasedController.cs:116–188, 230–236` (nauseated move-only override, idle/foreign timeouts).
- **Recommended fix:** Prune the 28 dead `GameAPI` methods and dead helpers alongside legacy removal; split `TacticalEngine.cs` (`ScoreAbility` / `EvaluateAbility` / `AddMovementCandidates` / `Execute`) into focused partials (`TacticalEngine.Scoring.cs`, `TacticalEngine.Evaluate.cs`, `TacticalEngine.Movement.cs`, `TacticalEngine.Execute.cs`); extract the 5 pure `*Rules` classes incrementally.
- **Verification & Effort:** `SigDump` + `CompanionAI.Tests` expansion. **Effort:** `M`.

---

### Section 7 — Legacy Real-Time Engine

#### `LEG-01` — Unmaintained legacy real-time engine (~15,500 lines across 35 `.cs` files) remains compiled behind `ModSettings.RealTimeLegacyEngine` with three `ProfileAudit` lockstep dependencies
- **Severity:** Medium | **Confidence:** Verified | **Modes:** Real time
- **Location:** `Settings/ModSettings.cs:66–70, 378`, `UI/MainUI.cs:248–252`, `GameInterface/RealTimeController.cs:168–179, 265–282, 308, 320, 374–378, 420–430, 904–1116, 1214–1299`, `GameInterface/CustomBrainPatch.cs:467–468, 514, 526, 536, 541`, `GameInterface/SummonControl.cs:122, 133`, `Tactics/SummonRules.cs:21, 66`, `Tactics/TacticalEngine.AcceptSwitch.cs:98`, 35 `LEGACY-ONLY` files across `Scoring/`, `Planning/`, `Core/`, `Analysis/`, `GameInterface/MovementAPI.cs`, `Abstraction/`, plus `tools/ProfileAudit/{V0370FeatureReviewCheck.cs:56, SummonControlCheck.cs:77, DiagnosticLogCheck.cs:54–58}`.
- **Summary:** Full dependency graph, file-by-file classification (`SHARED-LIVE` / `MIXED` / `LEGACY-ONLY`), pre-refactors, `Newtonsoft.Json` compatibility proof, and 4-stage deletion plan are detailed in **Chapter 4** below.
- **Verification & Effort:** Build + `CompanionAI.Tests` + `ProfileAudit` + native harnesses + `SigDump` + RT replay at every stage. **Effort:** `M`.

---

### Section 8 — Settings UI and UX (`UI/`, `Settings/`)

#### `UI-01` — `EnableDebugLogging` omits `ModSettings.Save()`, slider drags write `settings.json` non-atomically every mouse-move event, `GetOrCreateSettings` throws `NRE` on `"id": null`, and `Load()` lacks numeric clamping
- **Severity:** Medium | **Confidence:** Verified | **Modes:** Both (Settings & UI)
- **Location:**
  - `UI/MainUI.cs` (`DrawGlobalSettings` line `182`, `DrawCombatModeSettings` lines `258–261, 318–321`, `DrawConsumableSettings` lines `354–363`)
  - `Settings/ModSettings.cs` (`GetOrCreateSettings` lines `508–524`, `Load` lines `543–569`, `Save` lines `610–627`)
- **Evidence & Issues:**
  1. **Unsaved checkbox (`MainUI.cs:182`):** `ModSettings.Instance.EnableDebugLogging = DrawCheckbox(...)` is the **only** toggle in `MainUI` that never calls `ModSettings.Save()` when changed—toggling debug logging and closing the game loses the setting unless another option is clicked afterward.
  2. **Slider drag disk-write spam & non-atomic overwrite:** Dragging `RealTimeDecisionInterval` (`:258–261, 318–321`) or `PotionHealThresholdPercent` (`:354–363`) calls `ModSettings.Save()` → `File.WriteAllText(path, json)` (`ModSettings.cs:620`) synchronously on **every mouse-drag event** (`> 0.01f` / `1%`). A crash mid-write truncates `settings.json` in place rather than writing `settings.json.tmp` and replacing atomically.
  3. **Null dictionary value `NRE` (`ModSettings.cs:513–522`):** If `settings.json` contains `"CharacterSettings": { "id": null }`, `CharacterSettings.TryGetValue(characterId, out var settings)` returns `true` with `settings == null`, throwing `NullReferenceException` at `:522` (`settings.CharacterName = characterName`).
  4. **Missing numeric clamping on `Load()`:** `ModSettings.Load` (`:543–569`) does not clamp `PotionHealThresholdPercent` (`[5, 95]`), `RealTimeDecisionInterval` (`[0.2f, 3.0f]`), or `CharacterSettings.HealAtHPPercent` (`[5, 90]`); `CombatMath.HealThreshold` (`CombatMath.cs:185`) divides `PotionHealThresholdPercent / 100f` unclamped.
- **Recommended fix:**
  - Call `ModSettings.Save()` when `EnableDebugLogging` changes (`:182`); mark settings dirty during `HorizontalSlider` drags and flush once on `EventType.MouseUp` / `Main.OnSaveGUI`, writing via `settings.json.tmp` → atomic replace; change `ModSettings.cs:513` to `if (!CharacterSettings.TryGetValue(characterId, out var settings) || settings == null)`; clamp numeric fields in `ModSettings.Load()`.
  - *Cost:* Eliminates dozens of synchronous disk writes per slider drag. *Risk:* Very low.
- **Verification & Effort:** Unit tests on `ModSettings` deserialization (`null` character row, out-of-range numbers, atomic round-trip). **Effort:** `S`.

---

#### `UI-02` — Per-pass IMGUI allocations (`GetPartyMembers`, `UiScale.Size`), unscaled `PureMage` toggle, hardcoded Korean `PatchStatus`/`DrawErrorUI`, dead serialized booleans, and hidden per-character `AvoidFriendlyFire` & `HealAtHPPercent`
- **Severity:** Low | **Confidence:** Verified | **Modes:** Both (UI & Localization)
- **Location:**
  - `UI/MainUI.cs` (`DrawStatusSection` line `113`, `DrawPartyMembersSettings` line `390`, `DrawRangePreferenceSelection` line `589`, `GetPartyMembers` lines `599–666`), `UI/UiScale.cs` (lines `33–36`)
  - `Main.cs` (`PatchStatus` lines `28, 122, 144, 156, 164`, `DrawErrorUI` line `265`)
  - `Settings/ModSettings.cs` (`HealAtHPPercent` line `337`, `AvoidFriendlyFire` line `340`, `AiStartsToggles`/`AiSwitchesCombatModes` lines `403–406`)
- **Evidence & Positive Findings:**
  - *What works well:* `Localization.Strings` (`ModSettings.cs:25–280`) has **100% English/Korean parity across all 124 keys** (0 missing translations, 0 placeholder mismatches, 0 unreferenced keys). `UI/AbilityBlocklistUI.cs` (`:145–193`) caches `s_Rows` and `s_View`, re-filtering/sorting **only** on `EventType.Layout` when search/filter/revision changes and paginating at `PageSize = 30`—so large modded spellbooks scale cleanly! Also `V0370FeatureReviewCheck` confirms `0` unscaled `GUILayout.Width`/`Height`/`Space` calls remain.
  - *Remaining gaps:*
    1. `MainUI.GetPartyMembers()` (`:599–666`) allocates a fresh `List<CharacterInfo>`, `HashSet<string>`, and formatted pet strings on **every IMGUI pass** while `_showPartyConfig` is open; `Enum.GetValues` (`:164, 522, 547, 571`) boxes enum arrays every pass.
    2. `PureMage` (`MainUI.cs:589`) uses raw `GUILayout.Toggle` (unscaled tiny checkbox) instead of `DrawCheckbox(...)` (`:669–676`).
    3. `Main.PatchStatus` (`Main.cs:28` `"미시도"`, `:122` `"성공 ..."`) and `Main.DrawErrorUI` (`:265` `"로드 실패! 로그를 확인하세요."`) render hardcoded Korean strings even when `UILanguage == Language.English`.
    4. `CharacterSettings.AvoidFriendlyFire` (`:340`) and `HealAtHPPercent` (`:337`) are **live in `TacticalEngine` / `BurstWatch` / `CombatMath`** (and inherited by summons!) yet have **no controls in `UI/`**—forcing JSON hand-edits. Conversely, `ProgressiveBossBypass` (`MainUI.cs:266`) and `WrathTacticsFirst` (`:304`) lack conditional applicability hints when no character uses `Conservative` or `WrathTactics` is absent, and legacy `AiStartsToggles`/`AiSwitchesCombatModes` (`:403–406`) lack `[JsonIgnore]` (re-saving dead keys on every `Save()`).
- **Recommended fix:** Cache `GetPartyMembers()` for `0.25 s` or per `Time.frameCount` and static-cache `Enum.GetValues` arrays; switch `PureMage` (`:589`) to `DrawCheckbox`; localize `PatchStatus`/`DrawErrorUI`; mark legacy migration setters `[JsonProperty]`-private or `ShouldSerialize* => false`; expose `AvoidFriendlyFire` and `HealAtHPPercent` in `DrawCharacterConfigPopup` (pending author confirmation).
- **Verification & Effort:** `ProfileAudit` UI check (`V0370FeatureReviewCheck` stays green) + UMM panel visual check at `1.0x` and `1.5x` UI scale. **Effort:** `S`.

---

### Section 9 — Diagnostics and Logging

#### `DIAG-01` — `[Unused]` cross-decision `Best` vs `Reason` desync (`best 127 (item on a summon)`) and missing `[Faction] <unit> back` log when Domination ends
- **Severity:** Medium | **Confidence:** Verified | **Modes:** Both
- **Location:**
  - `Tactics/UnusedState.cs` (`UnusedState.Record`, lines `24–37`)
  - `Tactics/TacticalEngine.cs` (`BuildContext`, lines `1064` and `1089–1091`)
- **Evidence:**
  - **Bug A (`[Unused]` desync):** `Log.txt:3501` printed `Bandit Conjurer: Item:InvisibilityBombItem/Bomb of Greater Invisibility best 127 (item on a summon)` and `L2610` printed `ScrollOfInflictLightWounds best 2 (item on a summon)`.
    - In `UnusedState.Record(int decision, UnusedReason reason, float value)` (`UnusedState.cs:24–37`):
      - On Decision 1, the item scored `127` on a companion (`Best = 127`, `Reason = Scored`, `scoredIn = 1`), losing to an even higher-scoring action.
      - On Decision 5 (`decision != scoredIn`), all companions already had invisibility (`NoGain` recorded first in `targets`), and the last target iterated in `ctx.Allies` was a summon (`ItemOnSummon`). Because `scoredIn != 5`, line `26` did **not** return early, keeping `Best = 127` from Decision 1 while overwriting `Reason = ItemOnSummon` from Decision 5's last loop iteration!
      - Even within a single un-scored decision (`Best == 0`), iterating a summon last in `ctx.Allies` overwrites `NoGain` from 9 companions with `ItemOnSummon`, misleading reviewers into thinking the item was *only* considered on summons.
  - **Bug B (One-way `[Faction]` log):** In Fight 1 (`Log.txt:281`), `[Faction] arcan turned (Faction=...)` was logged via `ObserveFaction(other, true, ctx.Unit)` (`TacticalEngine.cs:1079`). At `L950`, Nalfeshnee dispelled *Dominate Person* on `arcan`. `[Faction] arcan back` (implemented inside `ObserveFaction` at `TacticalEngine.DiagnosticLog.cs`!) was **never printed** because `BuildContext`'s ally branch (`TacticalEngine.cs:1064, 1089–1091`) never calls `ObserveFaction(other, false, ctx.Unit)`!
  - **Logging overhead when `EnableDebugLogging == false`:** Verified clean on hot paths (`DiagnosticLogCheck` enforces `VerboseOn` and `WriteDecision` gates before `StringBuilder`/interpolation).
- **Recommended fix:**
  1. In `UnusedState.Record`: once `Best > 0f` (`Reason == UnusedReason.Scored`) in any decision of the fight, never overwrite `Reason` with a non-`Scored` reason on later decisions (optionally track `LastBlockReason` separately if desired), and within an un-scored decision rank companion-relevant reasons (`ItemBar`, `NoGain`, `NoSlot`) ahead of `ItemOnSummon`.
  2. In `TacticalEngine.BuildContext` (`:1064, :1091`), call `ObserveFaction(other, false, ctx.Unit)` (gated by a fast `s_TurnedObserved` check so normal allies cost 0 dictionary allocations).
  3. *High-value log addition for playtest reviews:* Append `runnerUp=<name>(<score>)` to `LogDecision` when the margin between `#1` and `#2` is `< 5.0` pts, and log `createdByPlayer=1` whenever AI Control yields to a manual command (`SAFE-01`).
  - *Cost:* `O(1)`. *Risk:* None (diagnostics only).
- **Verification & Effort:** Add unit tests to `UnusedStateTests.cs` (`CompanionAI.Tests`) reproducing Decision-1 `Scored(127)` → Decision-2 `ItemOnSummon` and companion `NoGain` + summon `ItemOnSummon`. **Effort:** `S`.

---

### Section 10 — Verification Infrastructure

#### `TEST-01` — Coverage blind spot over `GameInterface/` & `TurnBasedController` state machines, Debug-hostile IL byte-length assertion in `SummonControlCheck`, and `CS0649` test-build warning
- **Severity:** Medium | **Confidence:** Verified | **Modes:** Both (Test & Audit Tooling)
- **Location:**
  - `tests/CompanionAI.Tests/CompanionAI.Tests.csproj` (lines `8–85`) & `Tactics/UnusedState.cs` (line `20`)
  - `tools/ProfileAudit/SummonControlCheck.cs` (lines `137–141`)
  - `tools/ProfileAudit/{V0370FeatureReviewCheck.cs:56, DiagnosticLogCheck.cs:54–58}`
- **Evidence & Assessment:**
  1. **What is well-covered:** Pure math, scoring models, rules (`ValueModel`, `RiskMath`, `SpotRules`, `BurstRules`, `SummonRules`, `UserAbilityPolicy`, `AbilityBlocklist`, `SuggestedSettingsRules`) have strong unit coverage (`1,196` tests); blueprint classification, Fusion (`15,494` pairs), summon kits (`670` pairs), and native mod IL readers (`ToggleCosts` `98`, `TomeBurn` `14`, `ToyBoxSpend` `10`) have unusually thorough offline verification.
  2. **Primary coverage blind spot:** `GameInterface/` (`RealTimeController`, `CommandDispatcher`, `CustomBrainPatch`, `SummonTurnBridge`, `PreBuffController`) and `Core/TurnBased/TurnBasedController.cs` have **zero unit tests** because their decision/wait/completion branching is coupled directly to `UnitEntityData` and `TurnController`. That exact gap hid `LOGIC-01` (`HarvestTry`), `SAFE-01` (`CreatedByPlayer`), `SAFE-02` (`CompleteTurn`), and `SAFE-03` (`RiderPart` RT walk bypass).
  3. **Brittleness in `ProfileAudit`:**
     - `SummonControlCheck.cs:139–141` asserts `finalIl.Length == 9 && finalIl[0] == 0x02 && finalIl[1] == 0x03 && finalIl[2] == 0x17 && finalIl[3] == 0x28 && finalIl[8] == 0x2a` on `SummonControl.ShouldDriveForIssue`—which **fails on any `Debug` build** because Roslyn emits `nop` (`0x00`) and return-local opcodes! Checking the opcode sequence skipping `nop`/`stloc.0`/`br.s`/`ldloc.0` preserves the exact `ldc.i4.1` (`fresh = true`) contract across both `Debug` and `Release`.
     - `V0370FeatureReviewCheck.cs:56` (`get_RealTimeLegacyEngine`), `SummonControlCheck.cs:77` (`"old real-time engine"`), and `DiagnosticLogCheck.cs:54–58` (legacy `HitChanceCalculator` methods) pin legacy symbols by reflection.
  4. **Compiler warning in `CompanionAI.Tests`:** `Tactics/UnusedState.cs:20` (`internal bool Issued;`) triggers `CS0649` during `dotnet test` because `UnusedState.cs` is linked into `CompanionAI.Tests.csproj` without `UnusedWitness.cs`.
- **Recommended fix:**
  - Extract pure state-machine rule structs (`TurnCompletionRules`, `HarvestProgressRules`, `PlayerOrderRules`, `PathBudgetRules`, `CommandOutcomeRules`) into `Tactics/` and test them in `CompanionAI.Tests`; relax `SummonControlCheck.cs:139–141` to ignore Debug `nop`/return-local padding while still verifying `ldarg.0, ldarg.1, ldc.i4.1, call ReadAuthority`; add `UnusedState.MarkIssued()` (or link `UnusedWitness` pure part) to achieve **0 warnings** in `dotnet test`.
- **Verification & Effort:** `dotnet test` (0 warnings) + `ProfileAudit` on both `Debug` and `Release` builds. **Effort:** `M`.

---

## 4. Legacy Real-Time Engine Removal Plan (Section 7)

### 4.1 Transitive Dependency Graph

```mermaid
flowchart TD
    Settings["ModSettings.RealTimeLegacyEngine + MainUI Checkbox"] --> RTC["RealTimeController (MIXED)"]
    Settings --> SC["SummonControl / SummonRules (MIXED)"]
    Settings --> AS["TacticalEngine.AcceptSwitch.AiDecidesFor (MIXED)"]
    CBP["CustomBrainPatch (MIXED: 5 cache resets)"] --> FAT["Core/FailedAbilityTracker (LEGACY-ONLY)"]
    CBP --> CPD["Core/DecisionEngine/CombatPhaseDetector (LEGACY-ONLY)"]
    CBP --> PAT["Core/DecisionEngine/PendingActionTracker (LEGACY-ONLY)"]
    CBP --> CRA["Analysis/CombatRulesAnalyzer (LEGACY-ONLY)"]

    RTC --> CDC["Core/CombatDataCache (LEGACY-ONLY)"]
    RTC --> TBB["Core/TeamBlackboard (LEGACY-ONLY)"]
    RTC --> UDE["Core/DecisionEngine/UnifiedDecisionEngine (LEGACY-ONLY)"]
    RTC --> SA["Analysis/SituationAnalyzer (LEGACY-ONLY)"]
    RTC --> MP["Planning/MovementPlanner (LEGACY-ONLY)"]
    RTC --> FAT
    RTC --> PAT

    UDE --> SA
    UDE --> CPD
    UDE --> PAT
    UDE --> FAT
    UDE --> MP
    UDE --> US["Scoring/UtilityScorer + Scoring/** (11 files, LEGACY-ONLY)"]
    UDE --> TS["Core/TurnState (LEGACY-ONLY)"]

    TBB --> TP["Core/TurnPlan (LEGACY-ONLY)"]
    TP --> PA["Core/PlannedAction (LEGACY-ONLY)"]
    SA --> SIT["Analysis/Situation (LEGACY-ONLY)"]
    SA --> TScorer["Analysis/TargetScorer (LEGACY-ONLY)"]
    SA --> TA["Analysis/TargetAnalyzer + TargetImmunityChecker + LineOfSightChecker (LEGACY-ONLY)"]
    SA --> BIM["Analysis/BattlefieldInfluenceMap + CrowdControlAnalyzer (LEGACY-ONLY)"]
    MP --> MAPI["GameInterface/MovementAPI (LEGACY-ONLY)"]
    US --> CRA

    PAudit["ProfileAudit Checks (3 Lockstep Updates)"] -.->|"IL / String / Reflection"| AS
    PAudit -.->|"ControlSummonsDesc"| Settings
    PAudit -.->|"HitChanceCalculator"| HCC["Analysis/HitChanceCalculator (MIXED)"]
```

---

### 4.2 Complete File-by-File Classification

Every candidate folder/file outside `Tactics/` (`203` files, `100% SHARED-LIVE` except the single `RealTimeLegacyEngine` read in `TacticalEngine.AcceptSwitch.cs:98` and `SummonRules.LegacyRealTime` in `SummonRules.cs:21,66`) was classified by comment-stripped symbol closure:

| Path | Lines | Classification | Live Callers / What Must Stay vs What Can Go |
| --- | --- | --- | --- |
| `Scoring/*.cs` + `Scoring/Scorers/*.cs` (**11 files**) | `5,153` | **`LEGACY-ONLY`** | **Delete all 11 files** (`ActionCandidate`, `ResponseCurves`, `UtilityScorer`, `AttackScorer`, `BuffScorer`, `DebuffScorer`, `MovementScorer`, etc.). Zero live callers. |
| `Planning/MovementPlanner.cs` (**1 file**) | `657` | **`LEGACY-ONLY`** | **Delete entire `Planning/` directory.** Called only by `UnifiedDecisionEngine` and legacy/dead methods in `RealTimeController`. |
| `GameInterface/MovementAPI.cs` (**1 file**) | `678` | **`LEGACY-ONLY`** | **Delete file.** Called only by `MovementPlanner` and `SituationAnalyzer`. |
| `Core/DecisionEngine/UnifiedDecisionEngine.cs` | `1,091` | **`LEGACY-ONLY`** | **Delete file.** Called only by `RealTimeController.ExecuteAIDecision` (`:909`). |
| `Core/DecisionEngine/CombatPhaseDetector.cs` | `328` | **`LEGACY-ONLY`** | **Delete file** after removing 2 reset calls in `CustomBrainPatch.cs:468, 541`. |
| `Core/DecisionEngine/PendingActionTracker.cs` | `188` | **`LEGACY-ONLY`** | **Delete file** after removing `CustomBrainPatch.cs:526` and legacy `RealTimeController.cs:1043`. |
| `Core/CombatDataCache.cs` | `228` | **`LEGACY-ONLY`** | **Delete file** after removing legacy `RealTimeController.cs:173, 1224`. |
| `Core/FailedAbilityTracker.cs` | `251` | **`LEGACY-ONLY`** | **Delete file** after removing `CustomBrainPatch.cs:467, 536` and legacy `RealTimeController.cs:376, 1005, 1032`. |
| `Core/TeamBlackboard.cs` | `743` | **`LEGACY-ONLY`** | **Delete file** after removing legacy `RealTimeController.cs:176, 1227, 1237–1284`. |
| `Core/TurnPlan.cs` | `216` | **`LEGACY-ONLY`** | **Delete file.** Called only by `TeamBlackboard` & `TurnState`. |
| `Core/PlannedAction.cs` | `254` | **`LEGACY-ONLY`** | **Delete file.** Called only by `TurnPlan`, `TurnState`, `ActionCandidate`. |
| `Core/TurnState.cs` | `388` | **`LEGACY-ONLY`** | **Delete file.** Called only by `UnifiedDecisionEngine`, `SituationAnalyzer`, `RealTimeController.cs:909`. |
| `Core/TurnBased/TurnBasedController.cs` | `245` | **`SHARED-LIVE`** | **Keep.** Live TB driver (`CustomBrainPatch`, `SummonTurnBridge`). |
| `Core/DiagnosticChangeLog.cs` & `Core/PathEndDiagnosticLog.cs` | `107` | **`SHARED-LIVE`** | **Keep.** Live bounded logging gates (`TacticalEngine`, `CommandDispatcher`, `DiagnosticLogCheck`). |
| `Core/ExecutionResult.cs` | `165` | **`MIXED`** | **Keep** `Waiting`, `EndTurn`, `Failure`, `Type`, `Reason` (`TurnBasedController`, `BurstWatch`, `TimelineObserver`). Prune unused `CastAbility*`, `BasicAttack`, `MoveTo`, `Continue`. |
| `Analysis/SituationAnalyzer.cs` | `1,289` | **`LEGACY-ONLY`** | **Delete file** after removing write-only `_analyzer` field in `RealTimeController.cs:129, 140`. |
| `Analysis/TargetScorer.cs` | `1,029` | **`LEGACY-ONLY`** | **Delete file.** Called only by `SituationAnalyzer` and `Scoring/Scorers/*`. |
| `Analysis/Situation.cs` | `282` | **`LEGACY-ONLY`** | **Delete file.** Legacy data transfer object only. |
| `Analysis/CombatRulesAnalyzer.cs` | `1,303` | **`LEGACY-ONLY`** | **Delete file** after removing `CustomBrainPatch.cs:514` (`ClearCache()`). |
| `Analysis/BattlefieldInfluenceMap.cs` | `713` | **`LEGACY-ONLY`** | **Delete file.** |
| `Analysis/CrowdControlAnalyzer.cs` | `541` | **`LEGACY-ONLY`** | **Delete file.** |
| `Analysis/TargetAnalyzer.cs` | `704` | **`LEGACY-ONLY`** | **Delete file.** |
| `Analysis/TargetImmunityChecker.cs` | `240` | **`LEGACY-ONLY`** | **Delete file.** |
| `Analysis/LineOfSightChecker.cs` | `96` | **`LEGACY-ONLY`** | **Delete file.** |
| `Analysis/AoeDangerAnalyzer*.cs` (**4 files**) + `AreaExitGeometry.cs` | `1,445` | **`SHARED-LIVE` / `MIXED`** | **Keep all 5 files.** Only `AnalyzeUnit` (`:78–128`), `DangerAnalysis` (`:43–51`), and `GetAllDangerousEffects` (`:570–592`) in `AoeDangerAnalyzer.cs` are legacy-only and can be pruned in Stage 3. |
| `Analysis/BattlefieldGrid.cs` | `381` | **`MIXED`** | **Keep `CellAt(Vector3)` (`:127–138`)** (`TacticalEngine.Spots.cs`, `CommandDispatcher.cs`, `ApproachSpotCheck.cs`). All instance grid methods (`:24–120, 140–379`) are legacy-only. |
| `Analysis/AbilityClassifier.cs` | `2,344` | **`MIXED`** | **Keep** `CCType`, `AnalyzeCCTypeFromDescriptor`, `HasCCImmunity`, `IsUndeadOrConstruct`, `IsChargeAbility`, `IsBlacklistedForCombat(ability, valuedByEffect: true)`, and OOC/PreBuff `Classify`/`GetUnappliedPermanentBuffs`. Prune `:1544–1948`, `:1964–2142`, and `:2192–2340` (`valuedByEffect == false` tail) in Stage 3. |
| `Analysis/HitChanceCalculator.cs` | `1,536` | **`MIXED`** | **Keep** `CalculateSpellResistance`, `CalculateDamageReduction`, `CalculateAbilityHitChance` (`CombatMath.cs:458, 649, 2163, 2265`). Prune weapon/save/energy methods only in lockstep with `DiagnosticLogCheck.cs:54–58`. |
| `Analysis/{BuffEffectAnalyzer,BuffParts,BuffStackingAnalyzer,PolymorphFacts,PreBuffAnalyzer,TrapAwarenessController}.cs` (**6 files**) | `3,815` | **`SHARED-LIVE`** | **Keep all 6 files** (prune only `BuffStackingAnalyzer.WouldBeEffective` `:148–184` in Stage 3). |
| `Abstraction/{IAbilityData,IGameUnit,PathfinderAbilityAdapter,PathfinderUnitAdapter}.cs` (**4 files**) | `452` | **`LEGACY-ONLY`** | **Delete all 4 files** after removing unused `IGameUnit CurrentTurnUnit` (`:16` / `:29–37`) from `ICombatState.cs` & `PathfinderCombatStateAdapter.cs` (which stay for `MainUI.cs:140`). |

**Total `LEGACY-ONLY` safe file deletions:** **35 `.cs` files (~15,500 lines)**, plus ~500 lines of legacy branches in `RealTimeController.cs` and ~1,800 lines of dead methods in `MIXED` files (`Stage 3`). Note: `Tactics/ConsumablePolicy.cs`, `Tactics/TacticalDriver.cs`, and `Tactics/AbilityDiscovery.cs` are **100% `SHARED-LIVE`** (only comments mention `SituationAnalyzer`).

---

### 4.3 Saved Settings Compatibility (`Newtonsoft.Json` Proof)

- `Settings/ModSettings.cs:543` loads user settings via `JsonConvert.DeserializeObject<ModSettings>(json)` with **default `JsonSerializerSettings`** and **no `[JsonObject(ItemRequired = ...)]`** attributes.
- Decompiling the game's `Newtonsoft.Json.dll` (`8.0.0.0`) and inspecting test `Newtonsoft.Json` (`13.0.1`) confirms `JsonSerializerSettings.DefaultMissingMemberHandling == MissingMemberHandling.Ignore` (`0`).
- **Effect on existing players:** Any existing `settings.json` containing `"RealTimeLegacyEngine": false` or `"RealTimeLegacyEngine": true` deserializes cleanly with zero errors, never triggers `BackUpUnreadableSettings()`, and silently drops the obsolete key on the next `ModSettings.Save()`.

---

### 4.4 Three `ProfileAudit` & Test Lockstep Traps (Critical for Zero-Breakage Execution)

1. **`tools/ProfileAudit/V0370FeatureReviewCheck.cs:56`:** Uses IL inspection `Calls(engine, "AiDecidesFor", "get_RealTimeLegacyEngine")`. Must be updated in the same commit that removes `RealTimeLegacyEngine` from `TacticalEngine.AcceptSwitch.AiDecidesFor` (`:98`).
2. **`tools/ProfileAudit/SummonControlCheck.cs:77`:** Asserts `Localization.Get("ControlSummonsDesc").Contains("old real-time engine")`. Must be updated in the same commit if `ModSettings.cs:60–61` updates `ControlSummonsDesc`.
3. **`tools/ProfileAudit/DiagnosticLogCheck.cs:54–58`:** Reflects over `HitChanceCalculator` for `CalculateFullAttackHitChance`, `CalculateSaveDC`, `CalculateEnergyResistance`, `CalculateWeaponHitChanceInternal`, and `CalculateAbilityHitChanceInternal`. Keep those methods untouched in Stages 1–2, and update `DiagnosticLogCheck.cs:54–58` in Stage 3 if pruning `HitChanceCalculator`.
4. **`tests/CompanionAI.Tests/SummonRulesTests.cs:13, 46–50`:** References `SummonFacts.LegacyRealTime`. Update in the same commit that removes `SummonRules.LegacyRealTime`.

*(Note: `CompanionAI_Pathfinder.csproj` uses SDK-style implicit compile globs and `CompanionAI.Tests.csproj` links none of the 35 `LEGACY-ONLY` files, so **zero `.csproj` edits** are required.)*

---

### 4.5 Staged Removal & Verification Plan

1. **Stage 1 — Disconnect runtime branches (keep setting & checks green or update in lockstep):**
   - Strip legacy branches, `_analyzer`, `ExecuteAIDecision..ExecuteMoveAction`, `ClearCache..CleanupDeadUnits`, and `_abilityCooldowns` from `GameInterface/RealTimeController.cs`, and remove the 5 legacy cache-reset calls from `GameInterface/CustomBrainPatch.cs`.
   - *Gate:* Release build (0 warnings), `dotnet test` (1,196 pass), `ProfileAudit` (exit 0), native harnesses (98/14/10).
2. **Stage 2 — Delete all 35 `LEGACY-ONLY` `.cs` files + setting/UI/check cleanup:**
   - Delete `Scoring/**` (11), `Planning/MovementPlanner.cs` (1), `GameInterface/MovementAPI.cs` (1), `Core/{DecisionEngine/*,CombatDataCache,FailedAbilityTracker,PlannedAction,TeamBlackboard,TurnPlan,TurnState}.cs` (9), `Analysis/{SituationAnalyzer,TargetScorer,Situation,CombatRulesAnalyzer,BattlefieldInfluenceMap,CrowdControlAnalyzer,TargetAnalyzer,TargetImmunityChecker,LineOfSightChecker}.cs` (9), and `Abstraction/{IAbilityData,IGameUnit,PathfinderAbilityAdapter,PathfinderUnitAdapter}.cs` (4).
   - Remove `ModSettings.RealTimeLegacyEngine`, its UI checkbox (`MainUI.cs:248–252`), `SummonRules.LegacyRealTime`, and `AiDecidesFor`'s legacy check—updating `SummonRulesTests.cs`, `V0370FeatureReviewCheck.cs:56`, and `SummonControlCheck.cs:77` in the **same commit**, plus a new `ModSettings` test deserializing `{"RealTimeLegacyEngine":true}` cleanly.
   - *Gate:* Release build, `dotnet test`, `ProfileAudit`, native harnesses, `SigDump`.
3. **Stage 3 — Prune dead legacy methods inside `MIXED` files:**
   - Prune dead methods from `GameAPI.cs` (28 methods), `ExecutionResult.cs`, `AoeDangerAnalyzer.AnalyzeUnit`, `BattlefieldGrid` instance methods, `BuffStackingAnalyzer.WouldBeEffective`, `AbilityClassifier` (`valuedByEffect == false` tail), and `HitChanceCalculator` (updating `DiagnosticLogCheck.cs:54–58` in lockstep).
   - *Gate:* Full offline suite + `SigDump` verifying remaining external signature surface shrunk cleanly.
4. **Stage 4 — In-game Real-Time + Turn-Based smoke replay:**
   - Run 2 RT fights + 1 TB fight with summons and existing `settings.json`, verifying `[Build]`, `0` exceptions, and clean `ModSettings` round-trip.

---

## 5. Outstanding Limitations & Prioritised Roadmap

### 5.1 Consolidated Scored Backlog (All Prompt-Listed Items + New Audit Findings)

| # | Item / Source | Impact on Play (Frequency & Severity) | Cost & Perf Cost | Dependencies | Testability | Tier |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | **`LOGIC-01`: OOC *Soul Power* loop fix** (New — `Log.txt:5266`) | **High:** Drains 100% of daily Soul Power uses whenever dead summons lack LoS/targetability | `S` / `0 ms` in combat | None | Unit + `ProfileAudit` + RT post-fight | **Top 10 (#1)** |
| 2 | **`LOGIC-02`: Turned-ally leak in modes, weapon sets, `OffenceOf`, Shifter's Fury** (New — `Log.txt:280..854`) | **High:** Wastes move actions / halves speed / skews buffs whenever an ally is dominated | `S` / `< 0 ms` (saves work) | None | `ProfileAudit` + Dominate replay | **Top 10 (#2)** |
| 3 | **`PERF-01` + `PERF-02`: Pre-approach immunity/`ItemOnSummon` gate & `PoisonDoses`/`SnapshotOf` allocs** (New + Prompt GC spikes) | **High:** Cuts `30–115 ms` wasted approach searches (`19/34` slow rows) and reduces Mono GC spikes | `S` / **`-30..115 ms`** on slow turns | None | Unit + `ProfileAudit` + `[Perf]` log | **Top 10 (#3)** |
| 4 | **`SAFE-01` + `SAFE-02` + `MOD-01`: `CreatedByPlayer` respect, `CompleteTurn` hang backstops, isolated startup patching** (New) | **High:** Prevents manual-order overrides, rare TB 15 s/mount turn hangs, and total mod abort on 1 patch clash | `S` / `0 ms` | Author confirm on TB yield (`Q1`) | Unit (`*Rules`) + `ProfileAudit` + playtest | **Top 10 (#4)** |
| 5 | **`LEG-01`: Legacy Real-Time Engine removal** (Prompt §7) | **Medium-High:** Removes ~15.5k lines of unmaintained code & broken summon/safety split | `M` / `0 ms` | Lockstep update of 3 `ProfileAudit` checks | Offline suite + `SigDump` + RT replay | **Top 10 (#5)** |
| 6 | **`LOGIC-03`: `HasAvailableBookCopy` CL/DC, `Conservative`, and Move/Swift potion fix** (New) | **High:** Unblocks high-CL dispel scrolls, `Conservative` wand/scroll fallback, and Swift/Move potions | `S` / `0 ms` | None | Unit (`BookCopyRules`) + `ProfileAudit` | **Top 10 (#6)** |
| 7 | **`SAFE-03` + `LOGIC-04`: Mounted RT `RealTimeWalkRefused` + TB `LastAreaCrossing` (`R6`) + RT ally-crisis wake** (New + `REVIEW_86_89` R6) | **Medium-High:** Restores AoE/AoO path safety to all mounted RT units; fixes TB AoE-bend advance & RT emergency saves | `S` / `1` path check per mounted move | None | Unit + `ProfileAudit` + mounted RT test | **Top 10 (#7)** |
| 8 | **Victim Grapple / Pin (`UnitPartGrappleTarget`) & Swallow Whole (`UnitPartSwallowWhole`) Break Free vs Cast/Attack** (Prompt + `MOD-02`) | **Medium-High:** Common in Act 3–5 monster fights (retrievers, carnivorous crystals, worms); pinned companions currently lack Break Free valuation | `M` / `< 0.2 ms` (only when `GrappleTarget != null`) | None | Pure `VictimGrappleRules` + `ProfileAudit` + playtest | **Top 10 (#8)** |
| 9 | **Death-trigger / explode-on-death enemies (`DEATH_TRIGGER_SAFETY_PROPOSAL.md`, Risen Followers, Balors, Vescavors)** | **Medium-High:** Re-assessed — lethal in melee-heavy parties on Core/Unfair when companions dogpile a low-HP exploding enemy instead of letting ranged finish or spacing out | `M` / `< 0.1 ms` (cached blueprint death-action reader on `AbilityProfile` / unit fact cache) | Blueprint reader for `DeathActions` / `AddFactContextActions.Deactivated` | `ProfileAudit` over `44,819` blueprints + unit tests | **Top 10 (#9)** |
| 10 | **Tight-crowd companion body-blocking & archer in-range-without-LoS step** (Prompt) | **Medium:** Frequent with 10 companions + summons (`TenCompanionsParty`); backliners idle or queue blocked walks behind frontliners; archers in nominal range without LoS miss 5-ft clear-sight steps | `M` / Bounded (`<= 8` local sight spots when `InRange && !HasLoS`) | Existing `SpotSearch` & `BattlefieldGrid.CellAt` | Unit (`SpotRules`) + doorway playtest | **Top 10 (#10)** |
| 11 | **`DIAG-01` + `UI-01` + `SUM-01` + `MOD-02` (`CodexLib` `NoManual*`) polish bundle** (New) | **Medium:** Fixes misleading `[Unused]`/`[Faction]` logs, `EnableDebugLogging` save, atomic slider saves, unconscious-summoner summons, and `CodexLib` locks | `S` / `0 ms` | None | Unit + `ProfileAudit` | Quick win |
| 12 | **Shifter form facts not yet credited (Pounce / `AddMechanicsFeature.MechanicsFeatureType.Pounce` & aspect minor riders)** (Prompt) | **Medium:** Under-credits Wolverine/Tiger/Manticore full-attack-on-charge value before shifting | `S–M` / `0 ms` (cached on `BuffParts`) | `BuffParts` + `Charge` valuation | `ProfileAudit` Shifter check + unit tests | Medium |
| 13 | **Summon kits & consumables unread tail (`ProfileAudit`: `8` unread + `16` guessed summon pairs; `15` potions / `63` scrolls / `15` wands / `8` utility items)** (Prompt) | **Medium:** Incremental breadth; `83%` of summon pairs (`553/670`) and `86–92%` of potions/scrolls/wands already read cleanly | `M` / `0 ms` (cached per blueprint) | `AbilityProfile` / `SUMMON_KIT_INVENTORY.md` | `ProfileAudit` coverage counters (100% offline) | Medium |
| 14 | **Ability damage / negative level lethality & *Death Ward* / *Restoration* triage** (Prompt) | **Medium:** Important vs shadows, nabasu, and enervation casters; currently approximated linearly rather than stat-to-0 / HD-to-0 drop cliff | `M` / `< 0.1 ms` per afflicted ally | `BuffParts` stat-drain reader + `ValueModel` cliff curve | Unit (`ValueModelTests`) + `ProfileAudit` | Medium |
| 15 | **Real-time Coups de Grace interrupted before acting** (Prompt) | **Low-Medium:** Full-round 6 s RT wind-up often interrupted when another ally kills the helpless target first or a new threat appears; noted `0` loops in `v0.5.0` session | `S` / `0 ms` | Discount RT CdG when allies already target helpless enemy or prefer normal melee hit in RT | Unit (`ValueModel`) + RT playtest | Quick win |
| 16 | **Unholy Nimbus expiry blast & Shadow-spell (`AbilityShadowSpell`) variants** (Prompt) | **Low-Medium:** Niche high-level spells; delayed self-centered blast and shadow sub-spell wrappers | `M` / `0 ms` (cached profile) | `AbilityProfile` shadow unwrapping + delayed-blast self/ally penalty | `ProfileAudit` blueprint check | Medium |
| 17 | **Magic Fusion remaining `705 / 15,494` withheld configs (*Curse of Magic Negation*, HD pools in cones/lines)** (`FUSION_COVERAGE_PROGRAMME.md`) | **Low-Medium:** `95.45%` (`14,789`) already accepted with `0` errors; remaining `4.55%` fail closed safely | `M` / `< 0.1 ms` on Magic Deceiver only | `TacticalEngine.Fusion.cs` | `ProfileAudit --fusion-coverage` (100% offline) | Medium |
| 18 | **Searching for invisible enemies (*See Invisibility* / *Glitterdust* / *True Seeing* / *Echolocation* trigger)** (Prompt) | **Low-Medium:** Reactive reveal buffs/dust when `Memory` has unseen combatants or stealthed hit sources | `M` / `< 0.1 ms` when unseen enemy flagged | `CombatMemory` unseen-attacker witness | Unit + invisibility playtest | Large |
| 19 | **Geometry quote & `BurstWatch` moving-ally velocity projection (`REVIEW_86_89` R7)** | **Low:** `BurstWatch` already prevented every friendly-fire hit across 5 RT fights (`0` ally hits); velocity projection only helps fast-hasted allies crossing mid-cast | `M` / `< 0.1 ms` per active burst | `BurstWatch.cs` | Unit (`BurstRulesTests`) + RT playtest | Large |
| 20 | **Combat door opening (`docs/future/DOOR_OPENING.md`)** | **Low (Blocked by native rule):** Owlcat's interaction system forbids combat door interaction without rule-breaking workarounds | `L` / N/A | Requires author policy shift (violates native rule fidelity) | Playtest only | Deferred |
| 21 | **Held ally's external danger added to freeing value** (Prompt — rejected in `review2`) | **Keep closed:** Re-checked against `v0.5.0` playtest — no evidence of allies left pinned in lethal AoEs; double-counts `SpotDrop` / CC removal value | N/A | Re-open only if a future log shows an avoidable pinned death | N/A | Closed |

---

### 5.2 Ranked Top 10 Roadmap Items

1. **`LOGIC-01`** — Fix `ReadSoulHarvest` native `AbilityTargetsAround` parity + `HarvestTry` no-progress cap (`S`).
2. **`LOGIC-02`** — Exclude `ctx.TurnedAllies` from `AddWeaponCandidates`, `AddMobilityCandidate`, `AddWeaponSetCandidate`, `OffenceOf`, and `AddShifterFuryCandidates` (`S`).
3. **`PERF-01` + `PERF-02`** — Gate `PlanApproach` behind `ItemOnSummon` & zero-walk `ScoreAbility` upper bound; eliminate `PoisonDoses` / `SnapshotOf` / `IsMountBeingRidden` hot allocations (`S`).
4. **`SAFE-01` + `SAFE-02` + `MOD-01`** — Respect `CreatedByPlayer` manual orders, close both `CompleteTurn` turn-hang gaps, and isolate optional Harmony attribute patches in `Main.Load` (`S`).
5. **`LEG-01`** — Execute the 4-stage Legacy Real-Time Engine removal (~15.5k lines, 35 files) with lockstep `ProfileAudit` check updates (`M`).
6. **`LOGIC-03`** — Fix `HasAvailableBookCopy` to compare CL/DC, respect `Conservative` gating, and allow Move/Swift potions after Standard action spend (`S`).
7. **`SAFE-03` + `LOGIC-04`** — Enable `RealTimeWalkRefused` on mounted RT units, wire TB `LastAreaCrossing` (`R6`), clamp/NaN-guard `RiskMath` & `ValueModel`, and wake RT quiet waits on heavy ally HP loss (`S`).
8. **Victim Grapple / Swallow Whole (`UnitPartGrappleTarget` / `UnitPartSwallowWhole`)** — Value *Break Free* vs spell/light-weapon options when a party member is held or swallowed (`M`).
9. **Death-Trigger / Explode-on-Death Safety (`DEATH_TRIGGER_SAFETY_PROPOSAL.md`)** — Credit on-death burst danger (`DeathActions`) so melee companions step clear or defer last hits to ranged allies (`M`).
10. **Tight-Crowd Body-Blocking & Sightless-Archer Reposition** — Bounded clear-LoS step search when `InRangeNow && !HasLoS` + doorway congestion backoff (`M`).

---

### 5.3 Phased Roadmap (Acceptance Criteria & Playtest Scenarios)

#### Phase 1 — Quick Wins (`Effort: S`, High Stability & Immediate Play Value)
- **Bundle 1A — Critical Bug & Safety Fixes (`LOGIC-01`, `LOGIC-02`, `SAFE-01`, `SAFE-02`, `SAFE-03`, `MOD-01`):**
  - *Acceptance criteria:* Zero OOC recast after a no-progress *Soul Power* cast; `0` weapon-set or Mobility candidates generated solely from `TurnedAllies`; `CreatedByPlayer` commands never interrupted by `IsCommandStuck`/`IsClearableLeftover`; `CompleteTurn` terminates within cap for all `(rider, mount)` command states; `Main.Load` isolates every optional patch; mounted RT walks refuse AoE/extra-AoO paths.
  - *Playtest scenario:* (1) Dark Elementalist ending an RT fight near dead summons behind walls; (2) Fight against *Dominate Person* caster; (3) Issuing manual RT move and TB spell mid-fight; (4) Mounted Seelah in RT vs *Grease*/*Web*/*Blade Barrier*.
- **Bundle 1B — Performance, Consumables, Diagnostics & UI Polish (`PERF-01`, `PERF-02`, `LOGIC-03`, `LOGIC-04`, `DIAG-01`, `UI-01`, `UI-02`, `SUM-01`, `MOD-02` `CodexLib`, RT CdG discount):**
  - *Acceptance criteria:* `PersuasionUseAbility` drops out of `[Perf]` slow rows (`0` `PlanApproach` calls against immune undead); `0` heap array allocations inside `PoisonDoses` for `saves <= 8`; `[Unused]` never pairs positive `Best` with `item on a summon`; `[Faction] <unit> back` logs on dispel; `EnableDebugLogging` persists immediately; `dotnet test` emits `0` warnings.
  - *Playtest scenario:* 10-companion + summon-pack RT undead wave fight (`Fight 4` equivalent) + CL 15 scroll vs high-DC buff + dominated ally dispelled.

#### Phase 2 — Medium Structural & Tactical Uplifts (`Effort: M`)
- **2A — Legacy Real-Time Engine Removal (`LEG-01`, Stages 1–4):**
  - *Acceptance criteria:* All 35 `LEGACY-ONLY` files deleted; `CompanionAI.Tests`, `ProfileAudit`, native harnesses (`98/14/10`), and `SigDump` pass at every stage; legacy `settings.json` with `"RealTimeLegacyEngine": true` loads without error or backup.
  - *Playtest scenario:* 2 RT + 1 TB fights with existing user `settings.json` and active summons.
- **2B — Victim Grapple / Swallow Whole & Death-Trigger Safety:**
  - *Acceptance criteria:* `ProfileAudit` enumerates all stock/export `DeathActions` explosions (`0` reader exceptions) and verifies `VictimGrapple` candidate generation; unit tests verify ranged-finish preference when melee lethal hit triggers fatal death burst.
  - *Playtest scenario:* TB + RT fights vs Risen Followers / Vescavor Swarms / Balor and vs Carnivorous Crystal / Purple Worm / Retriever grab.
- **2C — Shifter Pounce, Ability-Drain / *Death Ward* Cliff Triage, & Unread Summon/Item/Fusion Tail:**
  - *Acceptance criteria:* `ProfileAudit` summon-kit `unread` drops from `8` toward `0`, item `unread` drops by `>= 50%`, Shifter Pounce credited on charge-capable forms, and `ValueModel` prices near-0 stat/negative-level cliffs non-linearly.
  - *Playtest scenario:* Ulbrig Tiger/Wolverine charge turn + fight vs Shadows / Nabasu with *Death Ward* & *Restoration* scrolls.

#### Phase 3 — Large Tactical Horizons (`Effort: L`)
- **3A — Tight-Crowd Body-Blocking, Sightless-Archer Step, Invisible-Enemy Reveal, & Pure `*Rules` Harness Expansion (`HYG-02`, `TEST-01`):**
  - *Acceptance criteria:* Bounded `<= 8`-spot LoS step for ranged units with `InRangeNow && !HasLoS`; reactive *See Invisibility*/*Glitterdust*/*True Seeing* scoring upon unseen-enemy witness; `TacticalEngine.cs` split below `2,500` lines per partial; all 5 pure `*Rules` extractions covered in `CompanionAI.Tests`.
  - *Playtest scenario:* Narrow dungeon corridor with 10 companions + summons and stealthed/invisible ambushers (*Greater Invisibility* Babau / Shadow Demon).

---

### 5.4 Prioritised Action Plan — Top 5 Fixes First (Zero Test or `ProfileAudit` Breakage)

Execute these five tasks in exact order; each task keeps all `1,196`+ unit tests, `ProfileAudit`, and `98/14/10` native harnesses green at every commit:

1. **Task 1 (`LOGIC-01` + `DIAG-01` + `CS0649` cleanup):** Fix `ReadSoulHarvest` (`GameHelper.GetTargetsAround(..., checkLOS: true, includeDead: true)` + parentheses) and `RealTimeController.HarvestTry` state-progress guard; fix `UnusedState.Record` cross-decision `Best`/`Reason` overwrite + `ObserveFaction(..., false, ...)` in `BuildContext`; resolve `UnusedState.Issued` `CS0649` warning. *(Adds unit tests; touches zero existing `ProfileAudit` assertions.)*
2. **Task 2 (`LOGIC-02` + `LOGIC-03`):** Filter `ctx.TurnedAllies` at entry in `AddWeaponCandidates`, `AddMobilityCandidate`, `AddWeaponSetCandidate`, `OffenceOf`, and `AddShifterFuryCandidates`; narrow `HasAvailableBookCopy` (`BookCopyRules`) for CL/DC, `Conservative` policy, and Move/Swift potions. *(All existing `GrappleCheck`, `SummonControlCheck`, and `V0370*` checks stay 100% green.)*
3. **Task 3 (`PERF-01` + `PERF-02` + `LOGIC-04` NaN guards):** Hoist `ItemOnSummon` and non-area `ScoreAbility` zero-walk upper bound above `PlanApproach` in `EvaluateAbility`; reuse static scratch arrays in `ValueModel.PoisonDoses`, drop `HashSet` allocation in `SnapshotOf`, use `UnitPartSaddled` in `IsMountBeingRidden`, and NaN-guard `RiskMath.Clamp01` / `ValueModel.Clamp`. *(Preserves all method signatures checked by `ProfileAudit`.)*
4. **Task 4 (`SAFE-01` + `SAFE-02` + `SAFE-03` + `MOD-01`):** Isolate optional attribute patches in `Main.Load`; add `CreatedByPlayer` guards in `RealTimeController` & `TurnBasedController`; close the 15 s running-timeout and idle-mount branches in `TurnBasedPatches.CompleteTurn` (continuing to end exclusively via `ForceToEnd()` with zero `TurnController.Status` writes, keeping `SummonControlCheck:179–190` green); enable `RealTimeWalkRefused` for mounted RT units.
5. **Task 5 (`LEG-01` Stages 1–2):** Remove legacy branches from `RealTimeController` and `CustomBrainPatch` (Stage 1), then delete all 35 `LEGACY-ONLY` `.cs` files together with `ModSettings.RealTimeLegacyEngine`, updating `SummonRulesTests.cs`, `V0370FeatureReviewCheck.cs:56`, and `SummonControlCheck.cs:77` in the **same atomic commit** (Stage 2) while leaving `HitChanceCalculator`'s methods intact until Stage 3 updates `DiagnosticLogCheck.cs:54–58`.

---

## 6. Considered and Rejected

Do **not** spend future cycles retrying these ideas without new counter-evidence:

1. **Suspected `MysticalMayhem` Warlock free-spell slot bug (`WarlockMechanicsFreeSpell`):** *Rejected after decompiling `MysticalMayhem.dll`.* Its Harmony prefix patches `AbilityData.SpendOneSpellCharge` (actual consumption), **not** `CanBeCastByCaster` or `Spellbook.GetAvailableForCastSpellCount`. AI Control's availability reads are completely unaffected.
2. **Suspected `PlayerTogglePatch` exception-safety leak:** *Rejected after inspecting `GameInterface/PlayerTogglePatch.cs:18–37`.* It uses Harmony's per-invocation `out bool __state` local rather than a static depth counter; an exception inside the patched method cannot leave player-toggle tracking stuck on.
3. **Treating Seelah's Fight 2 death (`Log.txt:1192`, `combatLog.txt:6869`) as a healing or positioning bug:** *Rejected after turn-order trace.* Level 2 Seelah (AC 20) ended Round 1 at `83%` HP (`19/23`, well above every heal threshold) and was killed from `83% → dead` inside a single `CR8_OwlbearStandard` 3-hit full attack before any companion received a turn.
4. **Suspected double-penalty between `SummonBodyShare` and `SummonCrowdShare` (`Tactics/ValueModel.cs`):** *Rejected after mathematical verification.* `SummonBodyShare` paces **party-wide** summon count relative to enemy count (`enemies` cap), while `SummonCrowdShare` paces **one caster's** repeated summon-slot expenditure across rounds. When `enemies > summons / 2`, their regimes are orthogonal and prevent one summoner from dumping 4 spell slots in 4 rounds while enemies are already outnumbered.
5. **Adding external AoE/attack danger on a held ally to the freeing value of *Liberating Command* / *Freedom of Movement*:** *Rejected (`review2` decision upheld).* `SpotDrop` and helpless/pinned state loss already price the held condition; adding external danger again double-counts and inflates low-odds dispel gambles over killing the grappler.
6. **Aggressive cross-frame memoization of `ScoreAbility` or `PlanApproach` across RT frames:** *Rejected.* `CombatMath`'s per-frame `EstimateMemo` (`Time.frameCount` + `ClearAttackCache` on every buff/infusion preview) is sound precisely because Unity positions, buffs, and cooldowns cannot mutate mid-frame except during explicit previews. Cross-frame score caching in RT risks stale LoS/AoE/cooldown reads for negligible gain once `PERF-01` skips `PlanApproach` on zero-gain targets.
7. **Replacing `TacticalEngine`'s damage-equivalent single-horizon evaluator with multi-ply MCTS / behavior trees:** *Rejected.* Multi-ply search over 10 companions + 15 summons × 40 enemies × modded Owlcat rules cannot meet a `< 20 ms` real-time frame budget without copying game math (which `CLAUDE.md` rightly forbids because TabletopTweaks/DarkCodex patch native rule triggers).

---

## 7. Open Questions for the Author

1. **Turn-Based manual-order policy (`SAFE-01`):** When a player manually issues a move or spell during a companion's Turn-Based turn while that companion's AI toggle is ON, should AI Control **(a)** yield the remainder of that companion's current turn after a `CreatedByPlayer` command acts (resuming next round), or **(b)** protect only in-flight/queued `CreatedByPlayer` commands from `IsClearableLeftover` and continue spending leftover actions once the manual command finishes? *(Recommended: **(a)** — matches player intuition when manually positioning a character.)*
2. **Main Character's pet/mount ownership (`SUM-01`):** Should an animal companion whose `Master.IsMainCharacter == true` default its top-level gate to `ControlMainCharacter` rather than `ControlCompanions` when unmounted (matching mounted rider control), or stay under `ControlCompanions`?
3. **Unconscious summoner's living summons (`SUM-01`):** Confirm that living player-faction summons should remain under AI Control (`SummonControl`) when their party summoner falls unconscious mid-fight (reading the summoner's cached `PeekSettings` row), stopping only if the summoner leaves the party or turns hostile.
4. **Hidden per-character settings (`UI-02`):** `CharacterSettings.AvoidFriendlyFire` (default `true`) and `CharacterSettings.HealAtHPPercent` (default `30%`) are active in `TacticalEngine`, `BurstWatch`, `CombatMath`, and `SummonControl` inheritance, but have no UI widgets. Should we expose both inside each character's expandable configuration panel, or retire `HealAtHPPercent` in favor of a single unified threshold?
5. **Legacy `ControlSummonsDesc` copy (`LEG-01`):** When `ModSettings.RealTimeLegacyEngine` is removed in Stage 2, confirm removing the sentence *"Real time needs the current engine: the old real-time engine does not drive summons."* (and its Korean equivalent) from `Localization.Strings["ControlSummonsDesc"]` alongside `SummonControlCheck.cs:77`.
