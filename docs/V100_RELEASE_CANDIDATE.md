# v1.0.0 release candidate 1

Milestone 5 of the road to v1.0.0 (Slice 5.1, hardening and the release gate), with the m4c playtest's one fix. Author
request, 11 December 2026: "once checked and bugfixes proceed with Milestone 5 (`v1.0.0`) and the rest of the roadmap as is
appropriate". Design log: `docs/TACTICAL_AI.md` §275. Receipt: [V100_RC1_CHECKS.json](competence/V100_RC1_CHECKS.json).

The roadmap's last step, the v1.0.0 release itself (release ZIP, notes, `main`, tag), is for the author to authorize after
the stress playtest below. This candidate does not take that step. `Info.json` already says 1.0.0, so a candidate the
author passes can be released unchanged.

**Outcome (11 December 2026):** the author played this candidate and asked for the release, with in-combat dismissal on by
default. No defect was found; v1.0.0 is this candidate plus that default (section 7, design log §276,
[release notes](../release/CHANGELOG_v1.0.0.md)).

## 1. What is in it

| Part | What |
|---|---|
| m4c playtest fix | A swift action taken first no longer drops a better spell quickened by a rod (section 2). |
| Release gate | ProfileAudit writes one `RELEASE-GATE` line over its whole report (section 3). |
| Hot rules | The 35 pure rule classes without an allocation check are checked: 0 bytes over 10,000 warm calls each. |
| Settings files | Files saved by v0.3.19, v0.5.50, v0.6.70 and v0.9.0 load through the real reader; checked choice by choice. |
| Settings panel | Every size goes through UMM's UI scale; every string exists in all ten languages. |
| Stress playtest | The checklist in section 5. |

## 2. m4c playtest (module `26805bc8`)

Nine fights (three turn-based, six real-time), 443 commands, each with an end row, and no AI Control exception.

- **Turn-based** is clean. Commands that failed went from 12 in m4b to 0, and commands that ended without acting from 14
  to 1. The wait for a unit's own projectile, chain or delayed cast to land runs before every decision after such a cast.
- **Real time.** 110 of 364 commands ended without acting, against 43 of 173 in m4b, the same share (30 % and 25 %).
  - The causes are targets dying (several units drop their order at the same moment) and the re-decisions the log names.
  - No defect was found among them.
- **Rods:**
  - Used: 21 casts with Quicken, Empower, Lesser Empower and Maximize rods.
  - The Reach rod was weighed on heals, touches and control areas, and lost each time to better options.
  - A quickened cast is followed by the standard action it was priced with (Chain Lightning, then Finger of Death).
  - Items and kinetic blasts now count as that follow-up (Mud Blast 21 times, Dragon's Breath 16 times).
- **Enslave Soul** was cast 24 times: 9 bonds, 15 passed saves. An enemy that passed against a Kalavakus is immune to that
  Kalavakus only, as the game rules it. The second Kalavakus bound the Fiendish Minotaur that had resisted the first.
- **Defect, fixed.** The decision takes a swift or free action that clears its bar first, because it leaves the main
  action free. A rod's Quicken makes its spell a swift action too, but that option is filed as a standard action, so the
  two never met.
  - vlad cast Cold Ice Strike (236, swift) over a quickened Chain Lightning with Stormbolts after it (2,404). The swift
    action he spent took the Quicken with it.
  - This happened in 8 of the 22 decisions where a quickened cast was the best option (m4c), and in 4 of 15 in m4b.
  - Now a swift action that clears its bar is weighed against the best quickened cast. The two turns compared are the
    quickened cast with the standard action it leaves, and the swift action with the best main action left without it
    (`MetamagicRodRules.QuickenedTurnWins`, `TacticalEngine.QuickenedOverSwift`).
  - Orvath's swift Grease (412) and then Eruption (488) still beat a quickened Blindness (557).
  - A free action never competes, because the quickened cast still follows it. A next-spell boost is free, so it is
    unchanged.
- **Priced as before:** a passed save against Enslave Soul staggers for a round, priced as 0.4 of the target's round like
  every stagger. That is high for a caster, who keeps its standard-action spells. Changing it would move every staggering
  spell, so it is noted, not changed.

## 3. The release gate

`RELEASE-GATE` (ProfileAudit, after every section) passes when:
- no section has a failure and no line of the report reads FAILED;
- no more blueprints fail to load than allowed;
- every section the roadmap names is present: `ITEM-READING` (with 0 flat guesses), `FUSION-COVERAGE`, `SUMMON-KITS`,
  `V070-ROLES`, `V080-DISMISS-AREA`, `V090-M4`, `V090-M4B`, `V090-M4C` and `V100-RC`;
- rods, Lingering Performance, on-miss triggers and the team plays are reported.

The gate counts only on the full audit, the one given `--fusion-coverage`. The native harnesses run the audit without the
Fusion matrix and print "RELEASE-GATE not run" instead.

The rest of the gate runs outside ProfileAudit, each against its last result:
- the Release build;
- the unit and script tests;
- SigDump;
- the native harnesses (`ToggleCosts.Native` 98, `TomeBurn.Native` 14, `ToyBoxSpend.Native` 10);
- the packaged DLL's own audit.

Results on `ca49ab6` (the receipt's `checks`):
- Release 0 warnings; 1,696 unit + 27/21/3 script tests.
- ProfileAudit exit 0 on 45,244 blueprints, `V100-RC` 9/9, and `RELEASE-GATE passed`. Against m4c the report changes only
  by the new section and the gate line; the Fusion matrix and the summon detail are byte-identical.
- The packaged DLL gives the same report.
- Harnesses 98/14/10 on the packaged DLL; SigDump 2,269, identical to m4c.

## 4. Settings and panel compatibility

- **Settings files.** `ModSettings.Load` reads the file through `ModSettings.FromJson`: the file's choices, the one-time
  default changes, then `Sanitize`. The `V100-RC` section reads one file of each shape:
  - **v0.3.19:**
    - The old pair of toggle switches is read as one; one was off, so the AI manages none.
    - Summon control and after-combat dismissal are switched on once.
    - Roles 0, 1 and 2 stay DPS, Tank and Support.
    - Out-of-range numbers are clamped (heal threshold 200 to 80, interval -1 to 0.2 s, potion threshold 5 to 10).
    - An unknown role becomes DPS, a row without an id takes its key, and a null row is dropped.
  - **v0.5.50:**
    - Summon control saved off after its default changed stays off.
    - Pure Mage, a pending suggestion and the trap and Wrath Tactics switches are kept.
    - An invalid blocklist entry is dropped.
  - **v0.6.70:** the Aggressive spell policy and a Support in melee are kept.
  - **v0.9.0:**
    - A save and a load keep Balanced, Controller, Magic Fusion only, the dismissal switches and resurrection items.
    - A newer file's unknown language falls back to English and its unknown role to DPS.
- **Panel at 0.8x to 1.5x.**
  - Every size, font size and rich-text size goes through `UiScale`, UMM's factor: text and boxes grow together, and a
    label that fits at 1x fits at any scale.
  - The audit finds no fixed `GUILayout` size in the panel and no font size set without `UiScale.Font`.
  - Every string exists in all ten languages with the same format placeholders (`Localization.HasAllLanguages`).
  - How the panel looks at those scales is on the checklist: a long translation could still wrap where English does not.

## 5. Stress playtest checklist (both modes)

Install [`test-builds/AI-Control-FACC-v1.0.0-rc1-ca49ab6-UMM-test.zip`](../test-builds/AI-Control-FACC-v1.0.0-rc1-ca49ab6-UMM-test.zip?raw=true)
over the current install, keeping `settings.json`. UMM should show **1.0.0**, and the log starts with
`[Build] v1.0.0 module=375ca6fe-b015-4519-b2ff-81bc2129ad9d`.

Party: six companions and six to eight summons (summon control is on by default), every role at least once:
- Tank: a shield melee;
- DPS: a martial or a blaster;
- Support: a divine caster;
- Balanced: a part-caster or Camellia;
- Controller: an arcane caster.

Play some fights in turn-based mode and some in real time.

| # | What to do | What to look for |
|---|---|---|
| 1 | Fights with each role set | Tank holds the front line; Support heals and buffs before damage; Controller opens with control and summons; Balanced mixes. No `[Tactics] ... error`. |
| 2 | A caster with a Quicken rod and a swift spell (vlad: rod and Cold Ice Strike) | A `[Rod] ... (swift with the rod and the standard action it leaves) over ...` line when the quickened turn is better; the swift spell when it is not. |
| 3 | Empower, Maximize, Reach, Selective or Bolstered rods | `[Rod] X: <rod> on for <spell>`; the rod off again before the next order. |
| 4 | A Skald or Bard with Lingering Performance | The song goes off once started when restarting is cheap; it is not left running for nothing. |
| 5 | Destructive Shockwave (mythic) | Misses still count for damage in the choice of target. |
| 6 | Magic Deceiver (arcan) with Frigid Touch fusions | Fusions cast; `[FusionValue]` rows; no fusion aimed at a dominated ally. |
| 7 | A Nalfeshnee (Unholy Nimbus) | The glow only when every ally in reach is certainly out of the blast; never the blast alone. |
| 8 | Polymorph scrolls (Beast Shape, Elemental Body) on a non-Shifter | Read and used when the form is worth more than the character's own attacks. |
| 9 | In-combat dismissal on, then after-combat dismissal | The party's own Cloudkill or Grease dismissed in a fight only when it blocks or hurts allies; after the fight, lingering party areas go. |
| 10 | Kalavakus (Enslave Soul) | Bonds kept; an enemy immune to that caster is not tried again. |
| 11 | Settings panel at UMM UI scale 0.8 and 1.5, English and Korean (and one more language) | Nothing cut off or overlapping; role buttons readable. |
| 12 | Resurrection items switch on (optional) | Raise Dead only on a key ally in a hard fight, with a heal to follow. |
| 13 | Large fights (20+ enemies) | No frame drops worse than before; `[Perf] slow decision` rows below about one second. |

Send `Log.txt` and `combatLog.txt`, and say which steps you could not try. When the candidate passes, the release step is:
1. ZIP, identity and checksum under `release/`;
2. `release/CHANGELOG_v1.0.0.md` from section 6;
3. `release/README.md` and the main README;
4. `main` brought to the release revision;
5. the author creates tag `v1.0.0` and the GitHub release.

## 6. Release notes draft (since v0.6.70, the last stable release)

- **Roles** (v0.7.0):
  - Two new roles: Balanced (a neutral mix) and Controller (control and summons first, damage second).
  - Every role weighs its options by fixed rules: Tank its own buffs, Support heals and ally buffs, DPS damage. A Support
    with a melee weapon fights in melee.
  - Each character's role and range are suggested from their build, at first sight or by a button.
  - Saved roles are kept.
- **Magic Fusion only** (per character): a Magic Deceiver casts its offensive spells only as fusions.
- **Items** (v0.7.50): every usable item the mod could only guess at is read now.
  - Shape-changing items and animal aspects.
  - Buffs that act on hits, criticals and defences.
  - Drawback items (the Invincibility potion, the Instant Recovery scroll).
  - An optional switch for resurrection items and spells in combat, used sparingly.
- **Area dismissal** (v0.8.0):
  - After a fight, the party's lingering areas are dismissed (on by default).
  - In a fight, an area that blocks or hurts allies is dismissed (off in this candidate; on by default in v1.0.0).
- **Speed:** per-decision memos for cones, lines, summon points and summon stats.
- **Languages:** the panel in the game's eight languages besides English, and Japanese (the fan translation).
- **Metamagic rods** (v0.9.0):
  - All 46 base-game rods: Empower, Maximize, Persistent, Extend, Intensified, Quicken, Reach, Selective and Bolstered.
  - A rod goes on for the one cast it improves when that is worth a charge, and off again before anything else.
  - Rods the player switched on are left alone.
- **Other combat reading:**
  - Lingering Performance.
  - Damage from missed attacks (Destructive Shockwave).
  - Unholy Nimbus under strict party-safety rules.
  - Smite Evil as a mark.
  - Kalavakus' Enslave Soul.
  - Team plays: a save-lowering debuff counts a partner caster's extra fail chance, by the partner's real DC with feats,
    slots and metamagic copies; a second ground area of the same kind on an enemy already held counts less.
- **Fixes from the playtests:**
  - Coup de Grace against incorporeal enemies.
  - Turn-based: a cast waits for the unit's own projectile, chain or delayed cast to land.
  - A swift action no longer takes the place of a better quickened cast.
  - Many more; the design log lists them all.

## 7. Played and released

- **Playtest** (module `375ca6fe`): 8 fights (5 turn-based, 3 real time, up to 41 enemies), 564 commands each with an end
  row, no AI Control exception, no party death. The quickened-cast fix of section 2 chose the quickened turn 4 times.
  No defect was found; the details are in design log §276.
- **Change:** in-combat area dismissal is on by default (author request). An older settings file is switched on once;
  a file saved by v1.0.0 keeps the player's choice.
- **Release:** [`release/CompanionAI_Pathfinder_v1.0.0.zip`](../release/CompanionAI_Pathfinder_v1.0.0.zip?raw=true),
  startup `[Build] v1.0.0 module=77fef904-e0df-46f8-a5cb-a344a422d317`, notes
  [CHANGELOG_v1.0.0.md](../release/CHANGELOG_v1.0.0.md), checks
  [V100_RELEASE_CHECKS.json](competence/V100_RELEASE_CHECKS.json). `main` is at the release revision; the author creates
  tag `v1.0.0` and the GitHub release.
