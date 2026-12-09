# Task: localize the mod's settings panel into Simplified Chinese, Japanese, Russian and German

You are working in the AI Control (CompanionAI_Pathfinder) repository, a Unity Mod Manager mod for *Pathfinder: Wrath
of the Righteous*. Read `CLAUDE.md` and `CONTRIBUTING.md` first. Work on a task branch `claude/localization-6lang` from
development (`claude/dreamy-pasteur-b9h3rn`) with a draft PR into development. Do not touch `main`, tags or releases,
and do not change `Info.json`'s version. Commit and push your work; do not set reminders or watch the PR.

Companion file: [`docs/LOCALIZATION_GLOSSARY.md`](LOCALIZATION_GLOSSARY.md) (terminology, with its status per language).

## Goal

The settings panel today speaks English and Korean. Add Simplified Chinese, Japanese, Russian and German so that a
player can pick any of the six in the UMM menu, the choice survives a restart, and every visible string of the panel
(including the ability blocklist panels and status/error lines shown in the UI) is translated. Game terms must read like
the game's own text where the game has a translation.

## Facts already established (verify, do not re-derive from scratch)

These come from the repository and the decompiled game (`Assembly-CSharp`), as of development `b26d585`:

1. **Storage.** All UI strings live in one table, `Settings/ModSettings.cs` → `static class Localization`:
   `Dictionary<string, Dictionary<Language, string>> Strings`, about 143 keys, each with an English and a Korean entry.
   `Localization.Get(key)` resolves them; there are also helpers (`GetRoleName`, `GetRoleDescription`, `GetRangeName`,
   `GetSpellPolicyName`, `GetSpellPolicyDescription`, …). `UI/MainUI.cs` calls them through `L(key)`.
2. **Language enum.** `public enum Language { English, Korean }` in `Settings/ModSettings.cs`. `ModSettings.UILanguage`
   is serialized by Newtonsoft with default settings, i.e. **as an integer**. Appending values keeps old files valid;
   reordering or inserting would silently change saved languages. Append only: `English = 0, Korean = 1`, then the new
   four. Check `ModSettings.Sanitize()` / `Settings/SettingsSanitizer.cs`: an out-of-range integer must fall back to
   English, and the six valid values must round-trip unchanged.
3. **Switcher.** `UI/MainUI.cs` (around line 190) loops over `Enum.GetValues(typeof(Language))` and labels buttons with
   `lang == Language.English ? "English" : "한국어"`. That ternary must become a per-language native name.
4. **Not every string is in the table.** Grep `UI/` and the rest of the code for user-visible literals outside
   `L(...)` (e.g. `GUILayout.Label("…")`, `Button("…")`, `string.Format` templates shown in the panel,
   `Main.PatchStatus`, the blocklist UI). Log-file text (`Main.Log`, `[Tactics]` rows etc.) is **out of scope**: the
   logs stay English because the developers parse them.
5. **The game has no official Japanese or Korean.** WotR's `Locale` / `UILocale` enums are `enGB, ruRU, deDE, frFR,
   zhCN, esES, ptBR, itIT`. Official Owlcat terminology therefore exists only for **en, ru, de, zh**. For **ja** there is
   none; the existing **ko** strings are the mod's own (the Korean community translation is a fan work). Do not claim
   ja/ko match "official Owlcat" text.
6. **Where official terms come from.** The game loads `Wrath_Data/StreamingAssets/Localization/<locale>.json`
   (`LocalizationManager.LoadPack`). Those files are **not** in the session's supplied inputs. ToyBox ships an
   `zh-CN.json` (a mod's own translation, useful as a second opinion only). If you need a term you cannot confirm, ask
   the author to upload `enGB.json`, `ruRU.json`, `deDE.json` and `zhCN.json` from their game folder; look terms up there
   by the English string (e.g. "Attack of Opportunity", "Coup de Grace", "Spell Resistance"). Never commit those files.

## Phase 1 — audit and stop

Do not change code yet. Report to the author, concisely:

1. Confirm or correct facts 1–6, with file:line references.
2. The full list of user-visible strings **outside** the table: file, line, text, and whether it is shown in the UI or
   only logged. Give counts per file.
3. Every format string in the table (`{0}`, interpolation holes, `<color=…>`, `<b>`, `<size=…>` and `UiScale.Size(...)`
   wrappers) — these are the strings whose placeholders and tags must survive translation.
4. Layout risks: fixed widths (`UiScale.W(...)`, constants such as `ROLE_BUTTON_WIDTH = 88f`, the 80-px language label),
   fixed heights and non-wrapping labels, with the strings most likely to overflow in German/Russian and the CJK
   line-height risk.
5. Proposed design (below is the default; argue only if you find a concrete problem):
   - Keep the single in-code table (no external files: the mod ships as one DLL plus `Info.json`).
   - Replace the per-key `Dictionary<Language,string>` initializers with a form that cannot drop a language silently,
     e.g. a helper `T(en, ko, zh, ja, ru, de)` that stores an array indexed by the enum. Missing → English fallback at
     runtime, and a unit test fails on any empty entry.
   - First-run default from the game: if no settings file exists, map `LocalizationManager.CurrentLocale`
     (zhCN→Chinese, ruRU→Russian, deDE→German, else English) once; never override a saved choice. Say how you would
     verify the property exists with that name in the supplied game assembly.
6. Anything that would need the author's decision (e.g. Japanese/Korean term choices with no official source).

Then **stop and wait for the author's go-ahead.**

## Phase 2 — implement (after approval)

1. Enum: append `ChineseSimplified, Japanese, Russian, German`. Sanitizer clamps unknown values to English.
2. Table: every key gets all six languages. Move every UI-visible literal found in Phase 1 into the table.
   English is the source; keep existing Korean unless it is inconsistent with the glossary, and list any Korean you
   change in the PR.
3. Switcher labels in native script, always: `English`, `한국어`, `简体中文`, `日本語`, `Русский`, `Deutsch`
   (these are not translated).
4. Terminology: use `docs/LOCALIZATION_GLOSSARY.md`. Entries marked *unverified* must be checked against the game's
   locale JSON before use (ask for the files if you have not got them); correct the glossary in the same PR and mark
   what you verified and from which file. Prefer the game's wording over a literal translation even when it differs
   from the glossary.
5. Placeholders: every `{n}`, interpolation hole and rich-text tag appears in every language exactly as in English
   (order of `{n}` may change; the set may not). Do not translate the mod name in `Title`.
6. Layout: fix the risks from Phase 1 so nothing truncates in German/Russian and CJK lines do not clip. Prefer letting
   labels wrap or size to content over shrinking fonts; keep `UiScale` everywhere. Do not change any behaviour or
   setting other than language.
7. Tests (`tests/CompanionAI.Tests/`; link only pure files into the test project, as done for `SettingsSanitizer`):
   - key parity: every key non-empty in all six languages, no orphans;
   - placeholder and tag parity per key;
   - enum: values 0 and 1 unchanged; settings JSON with each of the six values round-trips; an out-of-range value
     sanitizes to English; an old file with `"UILanguage": 1` still loads as Korean;
   - native names list has six entries in native script.
   If the table cannot be linked without game types, extract the pure table/lookup into its own file first.
8. Checks before pushing, all must pass and be reported with numbers:
   - Release build, 0 warnings (`dotnet build CompanionAI_Pathfinder.csproj -c Release`, with the supplied game
     references as the existing receipts describe);
   - all unit tests plus the 27/21/3 script tests;
   - ProfileAudit exit 0 on the full input set; any check that reads the Korean or English strings (e.g. `V070-ROLES`,
     `V080-DISMISS-AREA`, `V070-MAGIC-FUSION`, `AUDIT-V050`) must still pass — update it to the new table shape if needed,
     never weaken it;
   - SigDump: list added external references (expected: at most `LocalizationManager.CurrentLocale`).
9. Deliver: a UMM test package in `test-builds/` named `AI-Control-FACC-v0.8.0-dev-lang1-<sha>-UMM-test.zip` with
   identity JSON and `.sha256` like the existing ones, a `test-builds/README.md` entry, a receipt
   `docs/competence/LOCALIZATION_CHECKS.json`, a short design-log section in `docs/TACTICAL_AI.md`, and a handover at the
   top of `CLAUDE.md` with the commit range for review.
10. In the handover, include a replay for the author: switch through all six languages, restart the game to check the
    choice persists, open every panel (global, per character, blocklist) in German and in Chinese and look for
    truncation, and confirm an English or Korean settings file from v0.8.0 loads unchanged.

## Quality bar

- Translate meaning, not words; short UI labels stay short. Descriptions may be reworded for natural style.
- Consistent terms across all strings of one language (one word for "summon", one for "buff", …).
- Native speakers will read this: no machine-translation calques, no mixed scripts (e.g. no Hanja inside Korean, no
  kanji/kana mixups in Chinese).
- Name what you could not verify. Do not state that a translation matches the game unless you checked it in the game's
  file.
