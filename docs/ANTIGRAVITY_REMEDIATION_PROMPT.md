# Remediation programme: act on the v0.5.0 audit

## Role and mandate

You are the **lead engineer** for this programme on **AIControll-FACC** (`CompanionAI_Pathfinder`, "AI Control - Fully
Autonomous Combat Companions", Pathfinder: Wrath of the Righteous). You wrote the v0.5.0 systemic audit. Now analyse it
critically, plan the work, and implement it.

**The author grants you:**
- **Code:** you may change any part of the mod's code without asking first. This includes decision logic, movement,
  targeting, commitment and retreat policy, the settings UI and the settings model.
- **The backlog:** you decide which outstanding limitations and unimplemented features are implemented, when, and how,
  from your own judgement of what is best for the mod.
- **When to ask:** ask the author only when you are genuinely unsure whether something is worth the effort, or when a
  choice is a player-facing preference with no clearly better answer. Batch such questions into one message, give your
  recommendation for each, and keep working on everything else while you wait.

**What stays the same:**
- **Review:** each piece of work is a draft pull request into development. Claude reviews and integrates it.
- **Branches:** do not merge, push to `claude/dreamy-pasteur-b9h3rn` or `main`, tag, or publish a release.
- **Version:** `Info.json` stays **0.5.0**. The author picks release numbers.

**How to use this document.** This document is a guide, and it is **secondary to your own judgement**. Everything in it
is a recommendation you may change, skip, reorder or go beyond whenever you judge that this will give a better result:
- the plan and the batch order;
- the engineering standards and the verification steps;
- the documentation and the reporting.

You may also do other work it does not mention, if that serves the mod better. Only three things are fixed:
- privacy;
- the review process (no merging, release or `main` changes);
- existing settings files must keep loading and keep the player's choices (see Fixed limits).

Each time you deviate or add something, record it in a "Method changes" list on the remediation page with a short
reason. Reviewers can then follow your choices; this is not a request for permission.

## Inputs

- **The audit**, merged into development with PR #123 (29 November 2026):
  - `docs/AUDIT_V050.md`;
  - `docs/competence/AUDIT_V050_FINDINGS.json`: 19 findings (`PERF-01`…`TEST-01`), the legacy removal plan (Chapter 4)
    and the scored roadmap (Chapter 5).
- **Branch base:** branch from the current remote `claude/dreamy-pasteur-b9h3rn`. It holds the audit and this prompt.
- **Project rules:**
  - `CLAUDE.md`: the current handover, Architecture and Development Guidelines;
  - `AGENTS.md` and `CONTRIBUTING.md`, including the Verification section and build-receipt rules;
  - `docs/TACTICAL_AI.md` §1–§5 (design) and its later sections, for why code exists.
- **Evidence:** the playtest files from the audit (`Log.txt`, `combatLog.txt`, `Manual_210_0_5_0_test.zks`,
  `general_settings.json`). Never commit them.
- **Resources:** the game and mod assemblies, the blueprint exports, the BubblePrints data and the decompiler tools you
  used for the audit.

## First: a critical pass over the audit

The audit is strong evidence, not ground truth. Before you fix a finding:
1. Re-verify it at the current head.
2. Record a verdict: **confirmed**, **corrected** (the defect is real but the diagnosis or fix changes) or **rejected**.

Claude's spot checks found these points:

- **`LOGIC-01` (Soul Power loop).**
  - The "missing parentheses" diagnosis does not hold as written. In
    `if (other == null || !other.IsInGame && !(…IsDead…)) continue;`, `&&` binds tighter than `||`. The line already
    means "skip a unit that is neither in the game nor dead". The suggested parenthesisation would skip every living unit.
  - The ability's own target filter (`profile.AreaReaches`) is applied on the next line.
  - The repeated casts and the retry guard that resets on `IsActed` are well evidenced. So are the missing native gates
    (line of sight, untargetable, the friend/foe rule). Fix those, and match the native `AbilityTargetsAround` selection
    exactly.
- **`SAFE-03` (mounted real-time walks).** The `RiderPart != null` early return is a **documented limitation**, not an
  oversight: `docs/MOVEMENT_AREA_EXITS.md` says "Mounted delegation and legacy dispatch are not expanded". The same
  check is at `CommandDispatcher.cs` line ~828 as well as ~537.
  - Read `GameInterface/MountPathHandler.cs` and how the mount executes the rider's walk before you change it.
  - Decide which unit's footprint, speed and attacks of opportunity count, and that the constraint reaches the command
    that actually moves.
- **`PERF-01` (score before path planning).** Pruning on a "zero-walk upper bound" is only safe if every term of
  `ScoreAbility` cannot increase when the unit walks first. Check each term that depends on position, time or cast origin:
  - provoke risk and defensive casting;
  - flanking;
  - real-time cast disruption timing;
  - cone and line aim, and burst landing;
  - friendly fire;
  - approach and exposure costs;
  - anything that reads `castOrigin`, `walk` or the target's distance.

  If any term can rise with walking, prune only on provable zeros: an immune target, `ItemOnSummon`, an unaffordable or
  blocked ability. Hoisting the `ItemOnSummon` check is safe on its own.
- **`LOGIC-03` (slot copies before items).** "Slots before items of the same spell" was an **author decision** (see
  `docs/SUMMONS_CONSUMABLES_PLAN.md`). Keep its intent: prefer the slot when it is at least as good. Let the item through
  when it is strictly better:
  - a higher caster level or DC;
  - a faster action slot;
  - a slot the spell policy withholds this fight.
- **`HYG-01` (fail-open catches).** Turning fail-open catch blocks into fail-closed ones can silently disable a whole
  class of options when an exception is systematic, not rare. Log the exception type once per fight when you change the
  default, so a regression is visible in the next playtest.
- **`SAFE-01` (manual orders).** The change is right in principle. How much of the turn to yield is a player-facing
  policy; see the author's decisions below.

Apply the same scrutiny to every other finding and to the roadmap items. Corrections to your own audit are expected and
welcome; record them.

## Author decisions on the audit's open questions

The author has answered the audit's five open questions (Chapter 7). Treat these answers as decided: they are
player-facing preferences, not engineering questions.

1. **Turn-based manual orders (`SAFE-01`): option (a).** When a player-issued command acts during a unit's turn, AI
   Control yields the rest of that unit's turn and takes it back next round.
   - **The yielded turn must not be force-ended.** Once yielded, the mod's turn-completion backstop
     (`TurnBasedPatches.CompleteTurn` / `ForceToEnd`) must not end that turn while the player is still giving orders.
     The game simply waits for the player, as for any unit the player controls.
   - **Real time:** there are no turns, so never cancel, replace or replan over a player-issued command (stuck checks,
     threat re-decisions and leftover clean-up included). Resume after it finishes, plus one decision interval.
2. **The main character's pet: under "Control Companions"**, as now. While it is ridden, it moves with its rider. Make
   the settings panel say so: the pet follows "Control Companions", has its own row to switch it off, and moves with
   its rider while ridden.
3. **Summons of an unconscious summoner: keep driving them**, with the summoner's settings. Stop when the summoner dies
   for good, leaves the party or turns hostile.
4. **Show both per-character settings in the UI, and keep "Heal at HP %".**
   - Label "Heal at HP %" by what it does: it is the healer's own setting. Its heals count only on allies below that
     value plus 20 percentage points (at least 35 %), so the default 30 means "heals allies below 50 %".
   - Label "Avoid friendly fire" by what it does: on, any harm to an ally vetoes the cast; off, the harm is weighed
     against the gain. The rules against killing an ally for good and harming a dominated ally apply either way.
5. **Remove the legacy-engine sentence** from the summon-control description, in the same commit that removes the
   engine and updates `SummonControlCheck`.

## Plan, then implement

1. **Re-baseline.** At the current head, run every check (list below) and record the results.
2. **Write a plan.** Create `docs/AUDIT_V050_REMEDIATION.md`, a living page you update with every pull request. It holds:
   - the verdict on each finding;
   - the batches and their order;
   - your decision on every roadmap item: **now**, **later** (with its trigger, for example "after the next playtest"),
     or **not doing** (with the reason).
3. **Implement in small, reviewable pull requests**, one concern each.
   - **Legacy removal is separate.** Keep the deletion (`LEG-01`) apart from behaviour changes, so each is easy to
     review and to bisect.
   - **Stacking.** Stacked PRs are fine; state the order in each PR.
   - **Suggested order** (change it if you see a better one, and say why):
     1. **Safety and correctness:** `SAFE-02`, `MOD-01`, `LOGIC-01`, `LOGIC-02`, `DIAG-01`, the `HYG-01` cache clearing,
        then `SAFE-01` once its policy is decided.
     2. **Performance:** `PERF-01`, `PERF-02`, with before-and-after measurements.
     3. **Consumables, numbers and summons:** `LOGIC-03`, `LOGIC-04`, `SUM-01`.
     4. **Legacy engine removal:** `LEG-01`, following its stages, with the three ProfileAudit lockstep updates and a
        settings round-trip test.
     5. **Settings and UI:** `UI-01`, `UI-02`, the `TEST-01` warning and the Debug-build brittleness.
     6. **Interop and mounted movement:** `MOD-02`, `SAFE-03`.
     7. **Roadmap features in your chosen order.** For example:
        - a party member held or swallowed by a monster;
        - enemies that explode or cast on death;
        - crowd body-blocking and the archer in range without sight;
        - drain and level-loss cliffs with Death Ward and Restoration triage;
        - Shifter Pounce;
        - the unread summon-kit and item tail;
        - real-time Coups de Grace;
        - invisible enemies;
        - Unholy Nimbus and shadow spells;
        - the remaining Fusion configurations.
4. **Large or medium features need a design note first.** Before the code, add a short design section to the
   remediation page:
   - the evidence;
   - the game mechanism (decompiled type and method);
   - the existing code it extends;
   - the per-decision cost;
   - what it will not do.

## Engineering standards

These come from `CLAUDE.md` and reflect lessons the project has learnt. Treat them as strong defaults. Depart from
one only with a stated reason that shows the alternative is better.

- **Both modes:** every change works in turn-based and real time, or says why it applies to only one.
- **Commands:** every unit command goes through `GameInterface/CommandDispatcher.Run`. Never write
  `TurnController.Status`, a unit's controllability, faction or group.
- **Game rules:** use the game's own rule functions and blueprint data, never copied tables. Other mods patch those
  functions.
- **Values:**
  - values are in damage-equivalent points;
  - shared formulas live in `Tactics/ValueModel.cs`, or in a pure `*Rules` class, with unit tests;
  - effects behind a `Conditional` are checked per target;
  - item use goes through `ConsumablePolicy`;
  - facts that must survive re-decisions live in `CombatMemory`;
  - a value of 0 for a verifiable effect means "not useful now" and never falls through to a fallback.
- **Reuse:** extend the existing mechanism; do not build a parallel one.
- **Optional mods:** readers of other mods' code fail closed when the mod's version changes.
- **Performance:**
  - no new allocations on the decision hot path;
  - bounded searches;
  - caches with a stated invalidation point;
  - diagnostics behind the existing gates (`VerboseOn`, `ReportOnce`, the bounded change logs).
- **Comments:** mark changes with a version comment in the existing style, for example `// ★ v0.5.0 audit (LOGIC-02): …`,
  and say why, not only what.
- **Testability:** move logic into pure, unit-tested `*Rules` classes when you touch it. The audit's `TEST-01` and
  `HYG-02` list the best candidates.

## Verification for every pull request

Report actual results; never report a check you did not run as passed.

- **Build:** Release against the real game assemblies, 0 warnings.
- **Tests:**
  - `dotnet test tests/CompanionAI.Tests`, all passing, plus new tests for the change;
  - the script tests (27/21/3).
- **ProfileAudit:**
  - Diff the report against your baseline, and explain every changed line.
  - Add checks for each fix to a new `AUDIT-V050` section, following the existing `tools/ProfileAudit/*Check.cs` pattern
    and its registration in `Program.cs`: native contracts by IL or reflection, the code route, and value cases.
  - Diff the Fusion matrix and the summon-kit detail, and explain any change.
- **Native harnesses:** 98/14/10, or an explained change.
- **SigDump:** diff against the baseline. Every added external member must exist in the supplied assemblies.
- **Receipt:** `docs/competence/<TOPIC>_CHECKS.json`, with the toolchain and identity fields `CONTRIBUTING.md` requires.

## Test builds and playtests

**Building a package.** When a pull request changes gameplay, build a test package for the author:
- the file: `test-builds/AI-Control-FACC-v0.5.0-dev-<label>-<shortsha>-UMM-test.zip`, containing only
  `CompanionAI_Pathfinder.dll` and `Info.json`;
- its `.identity.json` and `.sha256` files;
- an entry in `test-builds/README.md`.

Replace an unplayed package with the next one rather than piling them up.

**Replay checklist.** Give a short checklist per package:
- the scenarios, turn-based and real time;
- the exact log lines that show each fix working (`[Grapple]`, `[Perf]`, `[Unused]`, `[Faction]`, `[Harvest]` and so on);
- what would count as a regression.

**When logs come back,** review them as you did in the audit:
- identity first;
- counts, performance, the worst decisions, and fix verification;
- then decide the next step.

Compilation and offline checks never establish gameplay acceptance.

## Documentation

- **The remediation page** (`docs/AUDIT_V050_REMEDIATION.md`) is updated with each pull request: the verdict, the
  change, the evidence, the checks, and the replay steps.
- **Findings status:** add a `status` (`fixed`, `corrected`, `rejected`, `deferred`) and a `pr` field to each entry in
  `docs/competence/AUDIT_V050_FINDINGS.json`.
- **Design record:** add a new section to `docs/TACTICAL_AI.md` (from §231) for each behaviour change.
- **Handover:** add a short current handover at the top of `CLAUDE.md`, in the existing concise style, and move the
  previous one down to "Earlier handover".
- **README:** update it when settings, the UI or user-visible behaviour change. Once the legacy engine is removed,
  update the architecture notes in `CLAUDE.md` that describe it.

## At the end of each pull request

Report to the author:
- what changed and why (finding IDs);
- your verdict on each finding;
- the checks and their results;
- the test package and its replay steps;
- what is next.

Keep it short; the detail is in the remediation page.

## Fixed limits

These, with the review process above, are the only fixed rules. Everything else in this document is guidance.

- **Privacy:** never commit game DLLs, decompiled sources, raw logs, saves, blueprint dumps or other private inputs.
- **Settings compatibility: migrate, don't freeze.**
  - You may change the settings model freely. Existing `settings.json` files must keep loading and keep the player's
    choices: per-character roles and ranges, switches, and both ability blocklists.
  - Removing a key is free, because the JSON reader ignores unknown keys. Renaming or restructuring needs a small
    migration; the one-time summon-control switch-on (`SummonControlDefaultApplied`) is the existing pattern.
  - If a choice genuinely cannot carry over, keep a backup of the old file and say so once.
  - Prove each settings change with a load test on an old file.
- **No new dependencies:** no runtime LLM and no new third-party dependency.
