# v0.5.0 review4 playtest review and v0.5.50 release (29 November 2026, Claude)

Played build: review4, `15d698e`, startup module `7326c355-7004-4d81-83d9-86775afffeae` (header of the supplied
`Log.txt`). The logs are private and not committed; their SHA-256 values are in the
[checks receipt](competence/REVIEW4_PLAYTEST_CHECKS.json). The author asked for the result to be released as stable
**v0.5.50**.

## What the log shows

- **Fights:** 4. Fights 1–2 are turn-based, fights 3–4 are real time.
- **Commands:** 234 issued, each with an end row. 163 succeeded, 24 were interrupted after acting, 44 were interrupted
  before acting, and 3 failed after acting.
- **Errors:** no AI Control exception, and no party member died.
- **Review3 fixes seen working:**
  - Party toggles start: Inspired Rage, Griffon Aspect and Grabber, with summons declining Inspired Rage. No
    "not linked to a summoner" refusal remains.
  - The slowest decision fell from 1,154 ms to 679 ms: the refused toggle no longer forces a new decision.
  - No player order was given during an AI-driven turn-based turn, so the new turn-based rule is not yet seen in play.

## Finding and fix

### Melee characters stood idle when their walk was just over one move (both modes)

In turn-based fight 2, round 2, three companions ended full turns with every action unused against 7–11 enemies:

| Character | Move | Refused walks | Result |
|---|---|---|---|
| Seelah | 9.1 m | 9.6 m to Derakni | only Guidance and Light offered |
| Camellia | 6.1 m | 11.0 m and 13.2 m | only Remove Fear and Light offered |
| Bandit | – | – | its plain advances scored −2.6 and −3.6: crowded enemies inside the party's Grease |

- **Cause:** a turn-based preflight refusal ("longer than one move action") notes the target in `TurnMemory.TooFar`.
  The rule (v0.3.20) is that the next decision then offers an advance at a share of the refused option.
  - The idle-advance recovery runs inside the same decision and did not read that note. It tried only the ordinary
    three-target advances, which failed their value guards.
  - The turn then ended, so the next decision never came.
- **Fix:** the recovery and the ordinary movement candidates share `AddTooFarAdvances`. One advance per target is kept
  (the better of the two). The cost is bounded by the preflight's own three path checks.
- **Not changed:**
  - The Bandit's advances were negative on their own merits (crowded targets inside the party's Grease). The fix
    gives the refused-option advance a chance, but does not force a walk.
  - Movement policy, path search and the dispatcher are unchanged.
- **Check:** a new ProfileAudit line (`AUDIT-V050`, "v0.5.50 review") requires both routes to call the helper.

## Seen and left as designed

- **Real time:** four Dragon's Breath casts by the Shadow Demon, and casts by Orvath and the Knight Commander, were
  dropped before starting. A newly arrived enemy threatened the caster, or it stood in a harmful area. These are the intended
  re-decisions; each picked another action.
- **After fights:** Orvath's out-of-combat Soul Power harvest was interrupted four times while the party kept walking.
  The mod already waits for a still party before casting; the 6-second cast is cancelled by the next walk. This is
  harmless, so it was not changed.

## Checks

On the release revision `e35e087`:
- Release 0 warnings; 1,258 unit + 27/21/3 script tests.
- ProfileAudit exit 0, `AUDIT-V050` 43/43. The Fusion matrix and summon detail are byte-identical to review4.
- Native harnesses 98/14/10.
  - One harness line, `BUFF-CONTEXT` (an allocation measurement), read 4,608 bytes over 10,000 calls in one run.
  - It read 0 in 17 other runs of the same code, including all three reruns. This is a one-off runtime allocation in
    the offline host, not the code under test.
- SigDump 2,134, unchanged from review4.

## Release

`release/CompanionAI_Pathfinder_v0.5.50.zip`, MVID `0668f979-6c09-4af6-9a67-a529ca6107d8`, ZIP SHA-256 `86c047a1…`.
`Info.json` is 0.5.50. See the [release notes](../release/CHANGELOG_v0.5.50.md). The author creates tag `v0.5.50` on
`main` and the GitHub release, following the steps in `release/README.md`.
