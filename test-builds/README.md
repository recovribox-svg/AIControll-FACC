# Test builds

Development builds for play-testing. They are not releases; those are in [release](../release/README.md) and on
[GitHub Releases](https://github.com/recovribox-svg/AIControll-FACC/releases). Match a build to its log by the `[Build]` line at
the top of `Log.txt`.

Only the builds made since the previous release are kept here. The older ones, with their checksums and notes, are in the Git history. The
last commit that holds all of them is `08b8d43`, for example:

```sh
git show 08b8d43:test-builds/README.md
git checkout 08b8d43 -- test-builds/<file>     # a copy of one file; do not commit it again
```

## v1.0.8-dev review3: review2 playtest fixes, on top of review2 (2 January 2027, Claude)

[UMM ZIP](AI-Control-FACC-v1.0.8-dev-review3-c5a7313-UMM-test.zip?raw=true) · [Identity](AI-Control-FACC-v1.0.8-dev-review3-c5a7313-UMM-test.identity.json) · [SHA-256](AI-Control-FACC-v1.0.8-dev-review3-c5a7313-UMM-test.sha256)
 · Design log §299 in [TACTICAL_AI.md](../docs/TACTICAL_AI.md) · [Checks](../docs/competence/V108_REVIEW3_CHECKS.json).

UMM **1.0.8**, checked source `c5a7313` on development, startup module `ff33fb56-da63-44d6-9066-6b7fdfc1d99e`, **played** (findings in design log §300); contained in [v1.0.8](../release/README.md). It contains review1 and review2.
Release 0 warnings; 2,077 unit + 27/21/3 script tests; ProfileAudit exit 0, `V108-REVIEW3` 9/9 and `RELEASE-GATE passed`; harnesses 98/14/10; SigDump 2,701.

## v1.0.8-dev review2: shadow spells, Dark Codex and Buff It 2 The Limit, on top of review1 (1 January 2027, Claude)

[UMM ZIP](AI-Control-FACC-v1.0.8-dev-review2-7af0377-UMM-test.zip?raw=true) · [Identity](AI-Control-FACC-v1.0.8-dev-review2-7af0377-UMM-test.identity.json) · [SHA-256](AI-Control-FACC-v1.0.8-dev-review2-7af0377-UMM-test.sha256)
 · Design log §298 in [TACTICAL_AI.md](../docs/TACTICAL_AI.md) · [Checks](../docs/competence/V108_REVIEW2_CHECKS.json).

UMM **1.0.8**, checked source `7af0377` on development, startup module `a46f3ea6-6611-43bf-b5bb-cd3464f2c306`, **played** (findings in design log §299); contained in review3. It contains review1 (teleports before a melee burst lands, §297), whose unplayed package it replaces (in git history at `4a1c342`).
Release 0 warnings; 2,070 unit + 27/21/3 script tests; ProfileAudit exit 0, `V108-SHADOW` 28/28 and `RELEASE-GATE passed`; harnesses 98/14/10; SigDump 2,698.
