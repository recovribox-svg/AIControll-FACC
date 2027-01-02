# Contributing

## For players and outside contributors

- **Problems and ideas:** open an [issue](https://github.com/recovribox-svg/AIControll-FACC/issues/new/choose). `Log.txt` from the affected session helps most.
- **Code:** ask in an issue first. The [permissions](README.md#permissions) require the author's agreement before the mod is changed. Agreed work goes into a pull request against
  `claude/dreamy-pasteur-b9h3rn`, not `main`.
- **Security problems:** see [SECURITY.md](SECURITY.md).

The rest of this page is for the author and the AI assistants that work on the mod.

## Branches and ownership

| Branch | Purpose | Who updates it |
| --- | --- | --- |
| `main` | Public, latest released version. It also carries the test builds made since the release before | Release maintainer, currently Claude, when MonsieurAndroid authorizes a release |
| `claude/dreamy-pasteur-b9h3rn` | Shared development and integration; may contain unfinished work and test builds | Claude; reviewed Codex and Antigravity work is integrated here |
| `claude/<task>` | One focused Claude task, reviewed in a draft pull request before it is merged into development | Claude |
| `codex/<task>` | One focused Codex task | Codex |
| `antigravity/<task>` | One focused Antigravity task | Antigravity (Google Antigravity, interim reviewer and coder since 28 November 2026) |

Normal flow: Codex or Antigravity task branch -> pull request into development -> review and integration -> in-game testing of the combined build -> author-authorized release to main.

Claude's own work normally goes straight onto development, without a pull request (author decision, 3 December 2026). It
is reviewed after it lands; see [Reviewing Claude's work on development](#reviewing-claudes-work-on-development).

When Claude judges that review before merging is better, it may use a task branch and pull request instead, without asking
first (author permission, 3 December 2026). For example: a large or risky change, a change of movement or commitment
policy, or work another agent should check first. This works as follows:
- Claude works on a `claude/<task>` branch from the current development commit.
- It opens a draft pull request into development.
- Claude or another agent reviews it.
- Claude merges it into development after the review.
- Claude does not watch these pull requests for comments or set reminders about them. The author communicates in chat,
  and Claude says in chat when a pull request is open.

MonsieurAndroid sets priorities, supplies gameplay feedback and logs, and decides what is released. Claude continues working on its existing development branch and coordinates integration and releases. Codex and Antigravity implement and review assigned tasks on separate branches. No permanent integration branch of theirs is needed.
In this file and `AGENTS.md`, the rules written for Codex apply to Antigravity in the same way.

These are working conventions, not GitHub branch-protection rules.

Note (29 October 2026): at the author's instruction, `main` was brought to the reviewed development revision, which
includes test archives under `test-builds/` and changes still awaiting gameplay. Published releases are identified by
their tags and `release/` ZIPs, not by `main`. Later the same day, again at the author's instruction, `main` was moved to
the Recommendation A revision (repaired verification tooling and behaviour-preserving, unit-tested helpers). See
`docs/INTEGRATION_0322_FOLLOWUPS.md`.

## Starting and coordinating a task

1. Fetch current remote state and read this file, `AGENTS.md`, and `CLAUDE.md`. Check open pull requests for overlapping work.
2. Create `codex/<short-task-name>` (Antigravity: `antigravity/<short-task-name>`) from the current remote `claude/dreamy-pasteur-b9h3rn` commit. Record the starting commit in the pull request.
3. State the task scope and affected systems in the task chat or draft pull request. If Claude has unpushed overlapping work, the author should relay that information before either assistant integrates conflicting changes.
4. Use a separate checkout or worktree when assistants share a machine. Never switch branches beneath another assistant's active checkout.
5. Keep changes focused. Do not reset, force-push, or overwrite another contributor's branch.

Assistants do not automatically share chat history. Use pull requests and repository documentation as the durable handover. The author relays context from private chats when needed.

## Review and integration

- Target Codex and Antigravity pull requests at `claude/dreamy-pasteur-b9h3rn`, even though GitHub defaults to `main`.
- Explain the resulting behavior, affected systems, starting commit, checks performed, remaining limitations, and in-game test steps. Use the pull request template.
- Claude reviews and integrates Codex and Antigravity work into development. Opening a pull request does not authorize them to merge it or publish a release.
- If development has advanced, reconcile with its latest state without discarding others' work. Recheck the affected behavior after conflict resolution.
- Keep the task branch until its work is integrated; delete it only when no longer needed.

## Reviewing Claude's work on development

Claude commits its own work directly to `claude/dreamy-pasteur-b9h3rn`, so there is no pull request to review it in.
The author may ask Codex or Antigravity to review that work.
- **Finding the work.** The current handover at the top of `CLAUDE.md` (earlier ones: `docs/archive/HANDOVERS.md`) names:
  - the commit range (`<base>..<head>`) and the checked source commit;
  - the design or review page;
  - the receipt of checks;
  - the test package and its module identity.
- **Reviewing it.**
  - Diff the range: `git diff <base>..<head>`, or GitHub's compare view `<base>...<head>`.
  - Read the linked pages, and check the claims against the code and the game's own code.
  - Re-run the receipt's checks on the checked source commit where the inputs are available.
- **Reporting.**
  - Work on a `codex/review-<topic>` (or `antigravity/review-<topic>`) branch from the current development commit.
  - Add a review page under `docs/`. Give each finding with its evidence, and say what was checked and what could not be.
  - Add fixes on the same branch if the task includes them.
  - Open a draft pull request into development that names the reviewed range.
  - Claude reviews and integrates it like any other pull request.
- **Already on development.** A finding against work already on development is fixed by a follow-up commit. Never by
  rewriting development's history or force-pushing.
- **Release.** Unreviewed work reaches `main` only when the author authorizes a release.

## Verification and gameplay handover

Use checks appropriate to the change and report actual results separately:
- **Code review / static inspection:** what was examined.
- **Automated tests:** commands, results, or why they could not run.
- **Full mod build:** whether it compiled against the real game assemblies.
- **In-game test:** exact tested commit, build/package, scenarios, results, and logs supplied by the author.

Game-independent tests can run with .NET 8 without game DLLs:

```sh
dotnet test tests/CompanionAI.Tests
```

For a full mod build, follow the current README and `Build.ps1` instructions. Game DLLs and decompiled sources may exist only on the author's machine. Do not commit them. See `tools/README.md` for offline verification tools; stubs are not deployable game dependencies and do not establish in-game correctness.

For gameplay changes, supply a focused checklist covering the changed behavior and relevant turn-based and real-time regressions. Record the tested commit and package identity (ideally a SHA-256 checksum), since test builds may share a version number. Compilation or offline tests alone do not establish gameplay stability. Documentation-only changes do not need a game build or gameplay test.

Build receipts must also identify the toolchain and compiler inputs:
- Record the selected .NET SDK, MSBuild and host/OS versions (`dotnet --info`), the actual C# compiler version (`dotnet <selected-sdk>/Roslyn/bincore/csc.dll -version`, or the overridden compiler), and compiler hashes. Record any SDK pin or compiler override.
- Record the exact checked source commit, worktree HEAD/dirty state, effective build properties (including language version, target framework, optimization, deterministic/debug settings, CI and path mapping), and Source Link revision. A later documentation-only commit can change debug metadata and DLL identity despite identical C#.
- Record resolved package versions and reference-assembly hashes, build commands and the checked DLL/MVID/package hashes. Retain a private binary log when diagnosing reproducibility; cite its hash rather than committing it.
- Distinguish source/behavior equivalence from byte identity. The same compiler alone does not guarantee identical bytes across different source paths, line endings, debug metadata or references. Preserve validated packages; add a clearly dated supplement for missing historical provenance instead of rewriting prior evidence or substituting a new DLL.

The Fusion [provenance supplement](docs/competence/FUSION_BUILD_PROVENANCE.json) records SDK 8.0.426 / Roslyn 4.11 and successful local byte-for-byte replays. It does not pin or change the repository's supported SDKs.

## Releasing

1. MonsieurAndroid authorizes a release after the relevant in-game tests pass.
2. Claude checks the combined development revision and records the tested commit/package. Further behavior changes require relevant retesting.
3. Update version metadata and release notes as appropriate; ordinary task branches should not independently choose release versions.
4. Bring `main` to the approved release revision, preserving history. Create the release tag and publish the package from that revision.
5. Keep development consistent with the released revision so future task branches include it.
6. Remove the test builds of the previous release from `test-builds/` and say in its README which commit still holds them.

Do not move unfinished development to `main`, publish test packages as stable releases, or alter an existing release tag to substitute different code.
