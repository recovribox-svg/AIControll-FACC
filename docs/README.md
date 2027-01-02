# Documents

An index of this folder. Start with these:

- **Players:** the [project page](../README.md) and the [release notes](../release/README.md).
- **Architecture, rules for changes and the current handover:** [CLAUDE.md](../CLAUDE.md).
- **How the AI decides:** [TACTICAL_AI.md](TACTICAL_AI.md), the design log. It has numbered sections, the newest at the end.
- **Branches, reviews and releases:** [CONTRIBUTING.md](../CONTRIBUTING.md).

Folders: [competence](competence/) holds the receipts of checks, log fingerprints and the class and mechanic inventories; [archive](archive/README.md) holds
documents that no longer describe the mod; [audit](audit/) holds the reports behind the ability audit; [future](future/DOOR_OPENING.md) holds work saved for later.

Most documents below record the state of their date. Where one disagrees with TACTICAL_AI.md or CLAUDE.md, those two are right.

## Current design and reference

- [CASTER_POLICIES.md](CASTER_POLICIES.md) — Caster policies and native Magic Fusion
- [CLASS_COMPETENCE_CURRENT.md](CLASS_COMPETENCE_CURRENT.md) — Class competence programme — current register
- [COVERAGE_AUDIT.md](COVERAGE_AUDIT.md) — Ability coverage audit (0.3.21)
- [INVESTIGATION.md](INVESTIGATION.md) — Investigation log - CompanionAI_Pathfinder
- [INVOCATION_LEDGER.md](INVOCATION_LEDGER.md) — Profane Invocation transfer ledger (I1)
- [LOCALIZATION.md](LOCALIZATION.md) — Localization
- [MODFINDER.md](MODFINDER.md) — Listing on ModFinder
- [PROGRESSIVE_SPELLS.md](PROGRESSIVE_SPELLS.md) — Progressive spell-resource policy — audit, design and plan
- [STATUS_AWARE_PLAN.md](STATUS_AWARE_PLAN.md) — Status-aware companion AI: investigation and plan
- [SUMMON_KIT_INVENTORY.md](SUMMON_KIT_INVENTORY.md) — Summon-kit inventory (S1)
- [TACTICAL_AI.md](TACTICAL_AI.md) — Turn-based tactical AI (v0.3.0, revised in v0.3.1-v0.3.7)
- [UNREAD_ABILITIES.md](UNREAD_ABILITIES.md) — Abilities AI Control does not read, and why
- [V100_RELEASE_CANDIDATE.md](V100_RELEASE_CANDIDATE.md) — v1.0.0 release candidate 1

## Instructions written for AI assistants (dated)

- [ANTIGRAVITY_AUDIT_PROMPT.md](ANTIGRAVITY_AUDIT_PROMPT.md) — Systemic code, decision-logic and roadmap audit of AI Control (v0.5.0 review2)
- [ANTIGRAVITY_REMEDIATION_PROMPT.md](ANTIGRAVITY_REMEDIATION_PROMPT.md) — Remediation programme: act on the v0.5.0 audit
- [CLAUDE_KICKOFF_PROMPT.md](CLAUDE_KICKOFF_PROMPT.md) — Copy/paste prompt for Claude
- [CLAUDE_MASTER_PROMPT_V0351.md](CLAUDE_MASTER_PROMPT_V0351.md) — Claude master prompt: AI Control outstanding work after the v0.3.52 review
- [TACTICAL_EXPANSION_PLANNING_PROMPT.md](TACTICAL_EXPANSION_PLANNING_PROMPT.md) — Prompt for the advanced planner

## Code audits

- [ADVERSARIAL_REVIEW_V106.md](ADVERSARIAL_REVIEW_V106.md) — Adversarial review of the whole mod (v1.0.6)
- [AI_TUNING_AUDIT.md](AI_TUNING_AUDIT.md) — AI tuning, balancing and refactoring audit (0.3.17 cycle): analysis and plan
- [AI_TUNING_AUDIT_APPENDIX.md](AI_TUNING_AUDIT_APPENDIX.md) — Appendix to AI_TUNING_AUDIT.md: audit reports (read-only, 0.3.17 cycle)
- [AUDIT_V050.md](AUDIT_V050.md) — AI Control (`CompanionAI_Pathfinder`) — Systemic Code, Decision-Logic & Roadmap Audit (`v0.5.0` review2)
- [AUDIT_V050_REMEDIATION.md](AUDIT_V050_REMEDIATION.md) — v0.5.0 Audit Remediation Programme
- [AUDIT_V104.md](AUDIT_V104.md) — Audit of AI Control Changes Since `v1.0.0` (`311a9ad..4e4ddb5`, `v1.0.0` → `v1.0.5`)
- [AUDIT_V104_REVIEW.md](AUDIT_V104_REVIEW.md) — Review of the v1.0.0 to v1.0.5 audit (PR #151)
- [CLASS_COMPETENCE_AUDIT.md](CLASS_COMPETENCE_AUDIT.md) — Class competence audit - Stage A (current state), 0.3.19-test12
- [LIVE_CODE_AUDIT.md](LIVE_CODE_AUDIT.md) — AI Control - live-code audit (v0.3.20)
- [LIVE_CODE_AUDIT_V0325.md](LIVE_CODE_AUDIT_V0325.md) — Live-code audit, v0.3.25 (test1 playtest → test2)
- [SHORT_BUFFS_AUDIT.md](SHORT_BUFFS_AUDIT.md) — Short combat buffs - Phase A audit (as-is), 0.3.19-test10

## Magic Fusion

- [FUSION2G1B_PLAYTEST_REVIEW.md](FUSION2G1B_PLAYTEST_REVIEW.md) — Fusion2g1b playtest review (15 November 2026, Claude)
- [FUSION2G1_PLAYTEST_REVIEW.md](FUSION2G1_PLAYTEST_REVIEW.md) — Fusion2 + G1 playtest review (15 November 2026, Claude)
- [FUSION2_PLAYTEST_REVIEW.md](FUSION2_PLAYTEST_REVIEW.md) — Fusion1 playtest review and Fusion2 valuation
- [FUSION_COVERAGE_C6_C8.md](FUSION_COVERAGE_C6_C8.md) — Fusion coverage C6 and C8: carrier buffs, and Hit Dice pools that kill
- [FUSION_COVERAGE_PROGRAMME.md](FUSION_COVERAGE_PROGRAMME.md) — Magic Fusion: the full-coverage programme
- [FUSION_COVERAGE_REST.md](FUSION_COVERAGE_REST.md) — Fusion coverage: the remaining groups (lines, dispels, nested saves, lingering areas, Vampiric Touch)
- [FUSION_IMPLEMENTATION.md](FUSION_IMPLEMENTATION.md) — Magic Fusion implementation
- [FUSION_MAIN_TARGET_DOT.md](FUSION_MAIN_TARGET_DOT.md) — Fusion coverage C1: Molten Orb's main target and damage over time
- [FUSION_OUTCOME_EFFECTS.md](FUSION_OUTCOME_EFFECTS.md) — Fusion F4: effects on a passed save or on both outcomes (slices A and B)
- [FUSION_OUTCOME_EFFECTS_PLAN.md](FUSION_OUTCOME_EFFECTS_PLAN.md) — Next feature plan: fused spells whose effects land on every save outcome (Fusion F4)
- [FUSION_POOL_METAMAGIC.md](FUSION_POOL_METAMAGIC.md) — F7 review correction: effective shared-pool metamagic
- [FUSION_POOL_SAFETY.md](FUSION_POOL_SAFETY.md) — Superseded review candidate
- [FUSION_SLEEP_POOL.md](FUSION_SLEEP_POOL.md) — Fusion F7: Sleep fusions and the shared Hit Dice pool
- [INFUSION_SELECTION_PLAN.md](INFUSION_SELECTION_PLAN.md) — Infusion selection and Test[2] review
- [INFUSION_SELECTION_TEST2_REVIEW.md](INFUSION_SELECTION_TEST2_REVIEW.md) — Test[2]: infusion selection and log review
- [INFUSION_VALUE_TEST1_REVIEW.md](INFUSION_VALUE_TEST1_REVIEW.md) — Infusion-value Test[1]: budget-laptop log review
- [MAGIC_FUSION_PLAN.md](MAGIC_FUSION_PLAN.md) — AI Control: Magic Fusion research and implementation plan
- [MAGIC_FUSION_PLAN_REVIEW.md](MAGIC_FUSION_PLAN_REVIEW.md) — Assessment of the independent Magic Fusion plan review

## Playtest and release reviews, integrations

- [C06R2_PLAYTEST_REVIEW.md](C06R2_PLAYTEST_REVIEW.md) — C06R2 playtest review and C06R3 corrections
- [C06R4_PLAYTEST_REVIEW.md](C06R4_PLAYTEST_REVIEW.md) — C06R4 playtest review and C06R5 performance fixes
- [C06_PLAYTEST_CANDIDATE.md](C06_PLAYTEST_CANDIDATE.md) — C06R1 combined playtest candidate
- [C06_PLAYTEST_REVIEW.md](C06_PLAYTEST_REVIEW.md) — C06 playtest review, 9 November 2026
- [CASTER1_PLAYTEST_REVIEW.md](CASTER1_PLAYTEST_REVIEW.md) — Caster1 playtest review
- [CODEX_REVIEW_KINETIC_SHARPSHOOTER.md](CODEX_REVIEW_KINETIC_SHARPSHOOTER.md) — Codex task: review the Kinetic Sharpshooter investigation and fixes (v0.3.28 test 4)
- [CODEX_REVIEW_KINETIC_SHARPSHOOTER_RESULTS.md](CODEX_REVIEW_KINETIC_SHARPSHOOTER_RESULTS.md) — Kinetic Sharpshooter independent audit — 5 November 2026
- [COVERAGE2_BUILD.md](COVERAGE2_BUILD.md) — coverage2: the build to play next
- [COVERAGE2_REVIEW.md](COVERAGE2_REVIEW.md) — coverage2 playtest: review and fixes
- [COVERAGE3_REVIEW.md](COVERAGE3_REVIEW.md) — coverage3 playtest: review and fixes
- [COVERAGE4_FOLLOWUPS.md](COVERAGE4_FOLLOWUPS.md) — coverage4 follow-ups: freeing a dominated ally, swarm exits, Fusion C6a
- [COVERAGE7_FOLLOWUPS.md](COVERAGE7_FOLLOWUPS.md) — Coverage7 follow-ups (coverage8)
- [COVERAGE7_FOLLOWUP_PROPOSALS.md](COVERAGE7_FOLLOWUP_PROPOSALS.md) — Coverage7 follow-up proposals: performance and movement
- [COVERAGE7_PLAYTEST_REVIEW.md](COVERAGE7_PLAYTEST_REVIEW.md) — Coverage7 playtest review and corrections
- [COVERAGE8_PLAYTEST_REVIEW.md](COVERAGE8_PLAYTEST_REVIEW.md) — Coverage8 playtest and PR #104 review
- [DECISION_CONTEXT_PLAYTEST.md](DECISION_CONTEXT_PLAYTEST.md) — 0.3.22 follow-up: condition work during scored casts
- [EXIT1_PLAYTEST_REVIEW.md](EXIT1_PLAYTEST_REVIEW.md) — Exit1 TB / real-time playtest review
- [GAPS1_PLAYTEST_REVIEW.md](GAPS1_PLAYTEST_REVIEW.md) — gaps1 playtest review and Release Grapple repair
- [GAPS2_PLAYTEST_REVIEW.md](GAPS2_PLAYTEST_REVIEW.md) — gaps2 playtest review: release execution and Invocation evidence
- [INTEGRATION_0322_FOLLOWUPS.md](INTEGRATION_0322_FOLLOWUPS.md) — Integration of the v0.3.22 follow-ups (PR #13–#15) and main update
- [INTEGRATION_HANDOVER.md](INTEGRATION_HANDOVER.md) — Integration handover — 25 October 2026
- [KINETICIST_PLAYTEST_STUTTER.md](KINETICIST_PLAYTEST_STUTTER.md) — 0.3.22-test1 playtest: decision stalls
- [OUTCOME1_INTEGRATION.md](OUTCOME1_INTEGRATION.md) — outcome1 review and integration of PRs #74-79
- [OUTCOME1_PLAYTEST_REVIEW.md](OUTCOME1_PLAYTEST_REVIEW.md) — outcome1 playtest review
- [OUTCOME2_PLAYTEST_REVIEW.md](OUTCOME2_PLAYTEST_REVIEW.md) — outcome2 playtest review and pooled-fusion area safety
- [RELEASE_0322_FIXES2_REVIEW.md](RELEASE_0322_FIXES2_REVIEW.md) — Review of the "v0.3.22 Release Version-fixes2" logs (30 October 2026, Claude)
- [RELEASE_0322_FIXES_REVIEW.md](RELEASE_0322_FIXES_REVIEW.md) — v0.3.22 fixes playtest: native spell failure and Seelah navigation evidence
- [RELEASE_0322_FIXES_REVIEW_PLAN.md](RELEASE_0322_FIXES_REVIEW_PLAN.md) — v0.3.22 fixes playtest review scope
- [RELEASE_0322_LOG2_REVIEW.md](RELEASE_0322_LOG2_REVIEW.md) — v0.3.22 follow-up: second playtest review and observer corrections
- [RELEASE_0322_LOG2_REVIEW_PLAN.md](RELEASE_0322_LOG2_REVIEW_PLAN.md) — Released v0.3.22 follow-up: second playtest review scope
- [RELEASE_0322_LOG_REVIEW.md](RELEASE_0322_LOG_REVIEW.md) — Released v0.3.22: resistance-provider compatibility and reach-standoff evidence
- [RELEASE_0322_LOG_REVIEW_PLAN.md](RELEASE_0322_LOG_REVIEW_PLAN.md) — Released v0.3.22 log review
- [RELEASE_0323_BUILD2_REVIEW.md](RELEASE_0323_BUILD2_REVIEW.md) — Review of the "v0.3.23-dev-build2" logs (31 October 2026, Claude)
- [RELEASE_0323_BUILD3_REVIEW.md](RELEASE_0323_BUILD3_REVIEW.md) — Review of the "v0.3.23-dev-build3" logs and play-test notes (31 October 2026, Claude)
- [RELEASE_0323_BUILD5_REVIEW.md](RELEASE_0323_BUILD5_REVIEW.md) — Review of the "v0.3.23-dev-build5" logs (1 November 2026, Claude)
- [RELEASE_0_3_22_HANDOVER.md](RELEASE_0_3_22_HANDOVER.md) — v0.3.22 release preparation and development integration
- [REVIEW1_SWARM_PLAYTEST.md](REVIEW1_SWARM_PLAYTEST.md) — v0.3.50 review1: swarm and mixed-combat review
- [REVIEW2_PLAYTEST.md](REVIEW2_PLAYTEST.md) — Review2 playtest: findings and corrections
- [REVIEW3_PLAYTEST.md](REVIEW3_PLAYTEST.md) — v0.5.0 review3 playtest review (29 November 2026, Claude)
- [REVIEW4_PLAYTEST.md](REVIEW4_PLAYTEST.md) — v0.5.0 review4 playtest review and v0.5.50 release (29 November 2026, Claude)
- [REVIEW5_PLAYTEST_REVIEW.md](REVIEW5_PLAYTEST_REVIEW.md) — Review5 TB/RT playtest review and paired form estimates
- [REVIEW5_RECOVERY_KEYS.md](REVIEW5_RECOVERY_KEYS.md) — Review5: do not re-create an already-refused recovery move
- [REVIEW_81_84.md](REVIEW_81_84.md) — Review of PRs #81–84
- [REVIEW_86_89.md](REVIEW_86_89.md) — Review of PRs #86–89
- [REVIEW_92_99.md](REVIEW_92_99.md) — Review of PRs #92–99
- [SHIFTER1_PLAYTEST_REVIEW.md](SHIFTER1_PLAYTEST_REVIEW.md) — Shifter1 mixed-mode playtest review
- [TEST1_SCORING_FIXES.md](TEST1_SCORING_FIXES.md) — Test1 scoring fixes — implementation and validation plan
- [TEST3_REVIEW.md](TEST3_REVIEW.md) — Test[3]: infusion execution, damage evidence and real-time movement
- [TEST3_REVIEW_PLAN.md](TEST3_REVIEW_PLAN.md) — Test[3] review and surgical bug fixes
- [TEST4_REVIEW.md](TEST4_REVIEW.md) — Test[4]: successful infusions, spell coordination and measured performance work
- [TEST4_REVIEW_PLAN.md](TEST4_REVIEW_PLAN.md) — Test[4] review scope and verification
- [TEST5_REVIEW.md](TEST5_REVIEW.md) — Test[5]: concentration failures, Sleep aim evidence and preserved performance
- [TEST5_REVIEW_PLAN.md](TEST5_REVIEW_PLAN.md) — Test[5] review scope
- [V0324_BUILD1_LOGS_REVIEW.md](V0324_BUILD1_LOGS_REVIEW.md) — Review of the v0.3.24-dev-build1 logs (1 November 2026, Claude)
- [V0324_BUILD1_REVIEW.md](V0324_BUILD1_REVIEW.md) — v0.3.24 build 1: v0.3.23 log review and Psionics (1 November 2026, Claude)
- [V0325_TEST1.md](V0325_TEST1.md) — v0.3.25 test 1: Unraveling and Chain Arrows, psionic focus, potions
- [V0350_INTEGRATION_REVIEW.md](V0350_INTEGRATION_REVIEW.md) — v0.3.50: review and integration of PRs #46–#51
- [V0350_PLAYTEST_REVIEW.md](V0350_PLAYTEST_REVIEW.md) — v0.3.50 integration1 playtest review
- [V0351_PLAYTEST_REVIEW.md](V0351_PLAYTEST_REVIEW.md) — v0.3.50 playtest review and v0.3.51 follow-up
- [V0352_PLAYTEST_REVIEW.md](V0352_PLAYTEST_REVIEW.md) — v0.3.51 live playtest review and stable v0.3.52 follow-up
- [V0370_FEATURES.md](V0370_FEATURES.md) — v0.3.70 features: reposition, weapon sets, summon choice, far escape teleports (26 November 2026, Claude)
- [V0370_FEATURES3_REVIEW.md](V0370_FEATURES3_REVIEW.md) — v0.3.70 features3 playtest: review and fixes (27 November 2026, Claude)
- [V0370_FEATURES5_REVIEW.md](V0370_FEATURES5_REVIEW.md) — v0.3.70 features5 playtest: review and fixes (27 November 2026, Claude)
- [V0370_FEATURES6_REVIEW.md](V0370_FEATURES6_REVIEW.md) — v0.3.70 features6 playtest: review and fixes (27 November 2026, Claude)
- [V0370_FEATURES_REVIEW.md](V0370_FEATURES_REVIEW.md) — v0.3.70 features1 playtest: review and fixes (27 November 2026, Claude)
- [V0370_PLAYTEST_REVIEW.md](V0370_PLAYTEST_REVIEW.md) — v0.3.70 playtest review (26 November 2026, Claude)
- [V0370_RELEASE_REVIEW.md](V0370_RELEASE_REVIEW.md) — v0.3.70 release playtest: review and fixes (28 November 2026, Claude)
- [V0550_PLAYTEST_REVIEW.md](V0550_PLAYTEST_REVIEW.md) — v0.5.50 playtest review (3 December 2026, Claude)
- [V0580_PLAYTEST_REVIEW.md](V0580_PLAYTEST_REVIEW.md) — v0.5.80 playtest review (3 December 2026, Antigravity)
- [V0580_REVIEW3_PLAYTEST.md](V0580_REVIEW3_PLAYTEST.md) — v0.5.80 review3 playtest review & review4 fixes (4 December 2026, Antigravity)
- [V060_ITEMS2_PLAYTEST_REVIEW.md](V060_ITEMS2_PLAYTEST_REVIEW.md) — v0.6.0 items2 playtest, review of PRs #137–#140 and review6 (5 December 2026, Claude)
- [V060_REVIEW1_PLAYTEST.md](V060_REVIEW1_PLAYTEST.md) — Playtest v0.6.0 Review and v0.6.0 Review2 Fixes (4 December 2026)
- [V060_REVIEW2_PLAYTEST.md](V060_REVIEW2_PLAYTEST.md) — Playtest v0.6.0 (`review2`) Analysis and `v0.6.0-dev-review3` Fixes
- [V060_REVIEW4_PLAYTEST.md](V060_REVIEW4_PLAYTEST.md) — Playtest v0.6.0 (`review4`) Analysis and `v0.6.0-dev-review5` Fixes
- [V060_REVIEW5_PLAYTEST.md](V060_REVIEW5_PLAYTEST.md) — v0.5.80 review5 playtest review & v0.6.0 review1 fixes (4 December 2026, Antigravity)
- [V0670_PLAYTEST_REVIEW.md](V0670_PLAYTEST_REVIEW.md) — Playtest v0.6.70 Review and `v0.6.70-dev-review1` Fixes
- [V070_PLAYTEST_REVIEW.md](V070_PLAYTEST_REVIEW.md) — Playtest v0.7.0 review1 Analysis and `v0.7.0-dev-review2` Fixes
- [V0_3_22_POSTMORTEM.md](V0_3_22_POSTMORTEM.md) — v0.3.22 withdrawal, rollback and failure analysis

## Plans and proposals

- [ACTIVE_ABILITY_PLAN.md](ACTIVE_ABILITY_PLAN.md) — Active abilities: reading and using them (plan)
- [BURST_AIM_AND_TACTICS_PLAN.md](BURST_AIM_AND_TACTICS_PLAN.md) — Plan: delayed-burst ground aim, and three tactical features
- [C06R2_ATTACHED_DAMAGE_PROPOSAL.md](C06R2_ATTACHED_DAMAGE_PROPOSAL.md) — Proposed follow-up: damage already attached to a recipient
- [C06_SWARM_PROPOSAL.md](C06_SWARM_PROPOSAL.md) — C06 swarm investigation and movement proposal
- [DEATH_TRIGGER_SAFETY_PROPOSAL.md](DEATH_TRIGGER_SAFETY_PROPOSAL.md) — Proposal: anticipate an enemy's death effects without stopping combat progress
- [FEATURE_BRIEF_PLAN.md](FEATURE_BRIEF_PLAN.md) — Feature brief: findings and plan (27 December 2026, Claude)
- [ITEM_READING_PLAN.md](ITEM_READING_PLAN.md) — Item reading programme: read the real effects of unread items
- [REVIEW_FOLLOWUPS_PLAN.md](REVIEW_FOLLOWUPS_PLAN.md) — Follow-ups to the PR #81–85 review
- [R_ITEMS_PLAN.md](R_ITEMS_PLAN.md) — R1–R7 from the #86–#89 review: assessment and work order
- [SPELL_DANCE_FLASH_STEP_PLAN.md](SPELL_DANCE_FLASH_STEP_PLAN.md) — Spell Dance and Flash Step (3 December 2026, Claude)
- [SUMMONS_CONSUMABLES_PLAN.md](SUMMONS_CONSUMABLES_PLAN.md) — Summon abilities and combat consumables: final plan
- [SUMMON_CONTROL_PLAN.md](SUMMON_CONTROL_PLAN.md) — Summon control: implementation plan for Claude
- [TACTICAL_EXPANSION_INVESTIGATION.md](TACTICAL_EXPANSION_INVESTIGATION.md) — Tactical improvements inspired by WorldCrawl and CompanionAI v3

## Features and mechanisms

- [BUFF_SUPPRESSION.md](BUFF_SUPPRESSION.md) — Suppressed buffs (slice C)
- [BURST_GROUND_AIM.md](BURST_GROUND_AIM.md) — Burst ground aim (slice A)
- [BURST_PATH_FORECAST.md](BURST_PATH_FORECAST.md) — Burst forecast along the game's paths, control on walk-in allies, and the watch's capacity (review follow-ups A-R1, A3, A-P1)
- [C06_ATTACHED_DAMAGE.md](C06_ATTACHED_DAMAGE.md) — C06R4: damage already attached to a companion
- [C06_DRAIN_THREATS.md](C06_DRAIN_THREATS.md) — C06 playtest: stat/level-drain threat and native death limits
- [C06_NATIVE_VIEW_GUARD.md](C06_NATIVE_VIEW_GUARD.md) — C06 playtest: native view query guard
- [C06_PSIONICS_COST_SCOPE.md](C06_PSIONICS_COST_SCOPE.md) — C06 playtest: confined Psionics resource-cost changes
- [C06_SWARM_IMPLEMENTATION.md](C06_SWARM_IMPLEMENTATION.md) — C06R2: approved swarm coverage and exits
- [C06_TOME_BURN_PROPERTY.md](C06_TOME_BURN_PROPERTY.md) — C06 playtest: inspected Tome nonlethal burn property
- [C07_MAGUS.md](C07_MAGUS.md) — C07: native melee Magus actions
- [CAST_DISRUPTION.md](CAST_DISRUPTION.md) — Cast disruption (slice B)
- [CLEANSE_HORIZON.md](CLEANSE_HORIZON.md) — A suppressed debuff's cleanse, valued within the fight horizon (review follow-up F3)
- [COUP_DE_GRACE_REACH.md](COUP_DE_GRACE_REACH.md) — Coup de Grace: use the delivering weapon
- [DISRUPT_MARGINAL.md](DISRUPT_MARGINAL.md) — Cast disruption after allies' ordered hits, on the native attack schedule (review follow-up F2)
- [EA_CORRELATED_SAMPLING.md](EA_CORRELATED_SAMPLING.md) — Eldritch Archer damage-sample identity
- [ELDRITCH_ARCHER.md](ELDRITCH_ARCHER.md) — Eldritch Archer tactical support
- [FLANK_ENGAGEMENT.md](FLANK_ENGAGEMENT.md) — Flank prediction from the game's engagement rules (review follow-up F1)
- [FOCUSED_SHOT.md](FOCUSED_SHOT.md) — Focused Shot: prospective bonus on one ranged weapon attack
- [FRIENDLY_TREATMENT_COORDINATION.md](FRIENDLY_TREATMENT_COORDINATION.md) — Coordinate an in-flight friendly treatment
- [GRABBER_G2.md](GRABBER_G2.md) — G2: the engine decides when to grab and when to let go (15 November 2026, Claude)
- [GRAPPLE_G1.md](GRAPPLE_G1.md) — G1: grapple state awareness
- [GRAPPLE_GAP_ASSESSMENT.md](GRAPPLE_GAP_ASSESSMENT.md) — Grapple gaps and Frigid Touch selection
- [JOINT_SPELL_COSTS.md](JOINT_SPELL_COSTS.md) — Spell boosts: check the activation costs of the proposed sequence
- [KINETICIST_COMPETENCE_PHASE0.md](KINETICIST_COMPETENCE_PHASE0.md) — Kineticist competence: Phase 0 baseline and implementation design
- [KINETICIST_COMPETENCE_TESTING.md](KINETICIST_COMPETENCE_TESTING.md) — Kineticist competence: review and gameplay handover
- [LEAP_GRAB_MODES.md](LEAP_GRAB_MODES.md) — Death from Above: Grabber-aware cached mode pricing
- [MOVEMENT_AREA_EXITS.md](MOVEMENT_AREA_EXITS.md) — Native reachable endpoints for area escapes
- [MOVEMENT_EXIT_BOUNDS.md](MOVEMENT_EXIT_BOUNDS.md) — Area exits: native entity bounds
- [MOVEMENT_STEP_PREFLIGHT.md](MOVEMENT_STEP_PREFLIGHT.md) — Selected-path validation for step-and-full-attack plans
- [PERIODIC_DAMAGE.md](PERIODIC_DAMAGE.md) — Damage over time on ordinary spells
- [REJECTED_APPROACH_ADVANCE.md](REJECTED_APPROACH_ADVANCE.md) — Advance recovery after rejected attack approaches
- [RELIEF_SPELLS.md](RELIEF_SPELLS.md) — Relief spells: Dispel Magic, Break Enchantment, Remove Fear, Unbreakable Heart
- [SHIFTER_FORM_DECISIONS.md](SHIFTER_FORM_DECISIONS.md) — Shifter forms: when to shift, which form, and Shifter's Fury (15 November 2026, Claude)
- [SHIFTER_SUPPORT.md](SHIFTER_SUPPORT.md) — Shifter combat forms, aspects and Fury
- [SNEAK_FLANKING.md](SNEAK_FLANKING.md) — Sneak attack: fortification and flanking (slice D)
- [TASK_BOMBS_CARNAGE_QUIVER.md](TASK_BOMBS_CARNAGE_QUIVER.md) — Alchemist bombs, Dazzling Display / Dreadful Carnage, Kinetic Sharpshooter quiver (31 October 2026, Claude)
- [TASK_CHARACTER_CATALOGUE_HIDE_BLOCKED.md](TASK_CHARACTER_CATALOGUE_HIDE_BLOCKED.md) — Character catalogue: Hide blocked
- [TASK_USER_ABILITY_BLACKLIST.md](TASK_USER_ABILITY_BLACKLIST.md) — User ability blacklist ("Abilities AI must not use")
