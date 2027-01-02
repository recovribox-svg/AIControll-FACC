<a href="https://modholdmods.com/g/pathfinder-wotr/mods/340/ai-control-fully-autonomous-combat-companions"><img src="https://modholdmods.com/badge/m/340-dark.png" width="498" height="156" alt="Download AI Control on Modhold"></a>

<a href='https://ko-fi.com/Y6B02B4UCN' target='_blank'><img height='36' style='border:0px;height:36px;' src='https://storage.ko-fi.com/cdn/kofi6.png?v=6' border='0' alt='Buy Me a Coffee at ko-fi.com' /></a>  

# AI Control - Fully Autonomous Combat Companions

A [Unity Mod Manager](https://www.nexusmods.com/site/mods/21) mod for **Pathfinder: Wrath of the Righteous** that
replaces your companions' combat AI with a tactical one. Each companion estimates the effects and risks of its
supported attacks, spells, abilities, items and movement, then chooses among them. It works in **turn-based** and
**real-time** combat.

**Current repository package: v1.0.8** —
[download ZIP](release/CompanionAI_Pathfinder_v1.0.8.zip?raw=true) ·
[identity](release/CompanionAI_Pathfinder_v1.0.8.identity.json) ·
[checksums](release/CompanionAI_Pathfinder_v1.0.8.sha256) ·
[release notes](release/CHANGELOG_v1.0.8.md)

v1.0.8's last test build was played in both modes without an AI Control error. The fixes made after it passed the automated
checks and are not yet played. Validation results: [v1.0.8](docs/competence/V108_RELEASE_CHECKS.json).
Published tags and release assets are listed separately under [GitHub Releases](https://github.com/recovribox-svg/AIControll-FACC/releases).

---

## Contents

- [What it does](#what-it-does)
- [What's new in v1.0.8](#whats-new-in-v108)
- [Install](#install)
- [Settings](#settings)
- [Abilities AI must not use](#abilities-ai-must-not-use)
- [Compatibility](#compatibility)
- [Reporting a problem](#reporting-a-problem)
- [Versions and test builds](#versions-and-test-builds)
- [For developers](#for-developers)
- [Credits](#credits)

---

## What it does

**Fights by the game's own rules.**

- **Attacks:** single attacks, full attacks, charges and move-and-attack, judged with the game's attack, damage and
  damage-reduction rules.
- **Spells and abilities:** chosen by their real effect (damage, control, healing, buffs), the enemy's saves, spell
  resistance and immunities.
- **Buffs:** considers existing buffs, stacking and the benefit lost when a new buff replaces or moves an old one.

**Looks after the party.**

- Weighs healing, helping downed allies and removing harmful conditions against other useful actions.

**Moves sensibly.**

- Weighs attacks of opportunity and harmful areas (Grease, clouds) before moving.
- Steps out of melee to shoot or cast, and withdraws when badly hurt.

**Uses your items.**

- Potions, scrolls, wands and bombs **in quick slots**, when they are worth it.
- Metamagic rods: a rod goes on for the one cast it improves, and off again.

**Handles class features.** Some examples:

- performances, Rage, Smite;
- Power Attack and other combat modes;
- kineticist burn and infusions;
- psionic focus (Psionics mod);
- recognized Magus Spell Combat/Spellstrike mechanics, including ranged variants;
- Shifter forms with Shifter's Fury, and almost all Magic Deceiver fusions;
- grapples, the Grabber toggle and Release Grapple.

These examples describe supported mechanisms, not complete support for every class, archetype or modded ability.
Broader summons competence remains ongoing work.

**Lets you choose spell spending.** *Conservative* uses the lowest viable spell level; *Standard* balances normal
spending; *Aggressive* makes offensive spell slots more attractive. Target defenses, resource limits and risks still apply.

**Leaves you in control.**

- You can still give orders yourself.
- You choose which characters the AI controls, and which abilities it must never use.

---

## What's new in v1.0.8

- **New defaults:** no recasting of long self buffs after fights, no steering of your own walks around traps, healing potions below 60 %
  HP, and a decision interval of 0.3 s. Applied once to existing settings; numbers you chose yourself are kept.
- **Teleports in time:** casters and archers that can teleport leave before a group of melee enemies reaches them.
- **Shadow spells** (Shadow Conjuration, Shadow Evocation, Shades) are used again.
- **Real time:** a cone or line is cancelled if an ally gets in its way while it is cast, and a heal for an ally in danger comes first.
- **Mods:** Dark Codex, and Buff It 2 The Limit's toggles.

Details: [v1.0.8 notes](release/CHANGELOG_v1.0.8.md).

v1.0.7, since v1.0.6:

- **Auras:** a character immune to an enemy's aura ignores it. Others weigh the risk of confusion before walking in, but are not kept
  out all fight.
- **Self buffs** are really renewed after a fight, and weapon bonds are cast once instead of nearly every round.
- **Real time:** no sleep spells on enemies under attack, better timed Fireballs, and no long chases after a target that walks off.
- **Fixed:** the findings of a review of the whole mod, and part of the pauses in large fights.

Details: [v1.0.7 notes](release/CHANGELOG_v1.0.7.md).

v1.0.6, since v1.0.5:

- **Two settings:** "Do Not Buff Allies" per character, and lasting toggles that cost nothing stay on after a fight.
- **Effects that help and hurt** (Crimson Banner, Sunset Belt and others) are weighed against the enemies in reach.
- **Gazes and auras** are judged by what they do to each character, and nobody runs from an enemy that carries one along.
- **Walls:** bursts no longer count enemies or allies behind a corner.
- **Mods:** Kitchen Sink with its firearms, Microscopic Content Expansion, Chronomancy, and the latest Wrath Tactics, Expanded
  Content and Tabletop Tweaks-Core.
- **Fixed:** poison on immune enemies, weapon bonds, walking on the spot, and the confirmed findings of a full code audit.

Details: [v1.0.6 notes](release/CHANGELOG_v1.0.6.md).

v1.0.5, since v1.0.3:

- **Choices the AI now makes itself:** special arrows for each target, the properties of Divine Weapon Bond, Arcane Pool and
  similar bonds, Hampered for rogues, demon aspects, fighting styles, spell elements and other free switches.
- **Teleports** to get out of melee and to reach enemies too far to walk to.
- **Tough last enemies:** good damage or lasting control instead of the same short stun every round.
- **Spell use:** Standard, Conservative and Aggressive reviewed; no strong spells held back in hard fights.
- **Fixed:** damage buffs valued far too high, and Grease, Entangle and auras that stopped working in fights with Bandit Alchemists.

Details: [v1.0.5 notes](release/CHANGELOG_v1.0.5.md).

v1.0.3, since v1.0.1:

- **Settings:** "Do Not Heal Allies" and "Mount Up Outside Fights" per character (both off by default). The game's own AI
  button switches AI Control for the selected characters.
- **Mods:** WorldCrawl, Psionics, ExpandedContent, Chronomancy, Maiar and Isekai abilities are valued, and Tabletop Tweaks'
  changes are followed.
- **Better choices:** rages, quiver arrows, injuries and claws; Quarry and Bane; mounted combat; teamwork feats; protective
  buffs against the enemies' own spells; Death from Above; pits.
- **Damage estimates:** casters' own spell damage bonuses count, creatures that take no damage from a spell are left alone, and
  estimates no longer use up Stoneskin and similar protections.
- Fourteen player reports answered.

v1.0.1: **metamagic rods are used carefully.** Charges are kept for bosses, hard fights and big spells.

v1.0.0, since v0.6.70:

- **Roles:** two new roles, Balanced and Controller, and each character's role and range suggested from their build.
- **Metamagic rods:** all 46 base-game rods, used for the one cast each improves.
- **Items:** every usable item the mod could only guess at is read now, including shape-changing items, drawback items
  and an optional switch to raise fallen companions in combat.
- **Areas:** companions dismiss the party's lingering areas after a fight, and their own areas during a fight when those
  hurt or block allies (both on by default).
- **More reading:** Lingering Performance, Destructive Shockwave, Unholy Nimbus, Smite Evil, Enslave Soul, and team plays
  between casters.
- **Magic Fusion only** for Magic Deceivers, the panel in ten languages, and faster decisions in big fights.

Full list and known limitations: [v1.0.8 notes](release/CHANGELOG_v1.0.8.md) · [v1.0.7 notes](release/CHANGELOG_v1.0.7.md) · [v1.0.6 notes](release/CHANGELOG_v1.0.6.md) · [v1.0.5 notes](release/CHANGELOG_v1.0.5.md) · [v1.0.3 notes](release/CHANGELOG_v1.0.3.md) · [v1.0.1 notes](release/CHANGELOG_v1.0.1.md) · [v1.0.0 notes](release/CHANGELOG_v1.0.0.md).
The release archive includes a build identity and checksum. Packaging and automated checks do not establish that every
supported mechanic has been exercised in game.

---

## Install

1. Install [Unity Mod Manager](https://www.nexusmods.com/site/mods/21) for the game (the mod requires version 0.27.0 or newer).
2. Download [CompanionAI_Pathfinder_v1.0.8.zip](release/CompanionAI_Pathfinder_v1.0.8.zip?raw=true).
3. **Fully exit the game.** In Unity Mod Manager, open the *Mods* tab and drag the ZIP onto the window.
   - Or extract it to `<game>\Mods\CompanionAI_Pathfinder\`.
4. Start the game and press **Ctrl+F10** to open the settings.

Updating works the same way. Your settings are kept.

> **Tip:** put the potions, scrolls and wands you want companions to use into their **quick slots**. The game only
> lets characters use quick-slot items in combat.

---

## Settings

Open with **Ctrl+F10**. The defaults suit most players.

### Who and when

| Setting | Default | What it does |
|---|---|---|
| Control Companions | On | The AI fights for your companions and party animal companions (including the main character's pet when unmounted; each pet has its own toggle row below and moves with its rider while ridden). |
| Control Main Character | Off | The AI also fights for your main character (the main character's animal companion follows *Control Companions*). |
| Control Summoned Creatures | On | In combat, the AI also decides for creatures summoned by the characters it controls (not pets, swarms or a summon's own summons). They use their own abilities, their summoner's blocklist, friendly-fire rule and spell policy, and never the party's items. |
| Enable in Turn-Based / Real-Time Mode | On / On | Choose the combat modes the AI runs in. |
| Per character: AI on/off | On | Switch the AI off for single characters in *Party Members*. In turn-based combat a character whose AI is on ignores your orders. |

### Per character (click a name in *Party Members*)

| Setting | What it does |
|---|---|
| Role: DPS / Tank / Support / Balanced / Controller | What the character puts first: damage, protecting allies, healing and buffs, an even mix, or control and summons. |
| Range: Mixed / Melee / Ranged | Where the character prefers to fight. Ranged remains usable by noncasters and does not itself forbid weapon attacks. |
| Pure Mage (under Ranged) | Optional, off by default. Disables ordinary physical attacks in favor of spells/cantrips; supported exceptions and existing safety checks apply. Mixed/Melee suspend the setting. |
| Spell Use: Conservative / Standard / Aggressive | Controls offensive spell-slot spending. Conservative was previously labelled Progressive. Cantrips, buffs, heals and items retain their own policies. |
| Heal Spells & Scrolls Threshold | Default 30 (range 5–80). Heals allies below this value + 20 percentage points (minimum 35%; default 30 heals allies below 50% HP) with spells, abilities, scrolls, and wands, and sets Pure Mage's critical touch-heal threshold. Healing potions use the global potion threshold. |
| Do Not Heal Allies | Off. On: the character restores hit points only to itself, whatever the source (spells, abilities, scrolls, wands, potions), and does not bring up downed allies. Area heals are used only when its own healing or the harm to undead enemies is worth it. Removing conditions, restoring drained abilities and buffs are still allowed. |
| Mount Up Outside Fights | Off. Shown for characters who can ride. On: a rider the game took off its mount gets on again after the fight, once the party stands still. A character you dismount yourself stays on foot until you mount it again or enter another area. |
| Avoid Friendly Fire | Default On. On: any harm to an ally vetoes the cast. Off: ally harm is weighed against tactical gain. Permanent-death and dominated-ally protections apply either way. |
| Suggest from build (button) | Sets role and range from the character's weapons, feats and spellcasting. Characters seen for the first time get this automatically; *Suggest roles for the whole party* does it for everyone. Saved choices change only when you press a button. |
| Magic Fusion only | Off. Shown for characters with Magic Fusion: offensive spellbook spells are cast only as fusions. Buffs, heals, summons, items and weapon attacks are unaffected. |
| Abilities AI must not use | See [below](#abilities-ai-must-not-use). |

### Behaviour

| Setting | Default | What it does |
|---|---|---|
| AI manages activatable abilities (toggles) | On | The AI switches performances, Rage, Power Attack, Fighting Defensively and similar, and puts them back afterwards. Off: it never touches toggles. |
| Leave a toggle alone once you switch it yourself | On | A toggle you click stays as you set it for the rest of the fight. |
| After fights, recast long-lasting self buffs | Off | On: missing hour-long and permanent self buffs are recast. Leave it off if you buff by hand or with a buff mod. |
| Conservative: allow higher spell levels against bosses | On | Conservative casters may use stronger spells on bosses. |
| Steer my own walk orders around spotted traps | Off | On: your own walk orders avoid traps the party has spotted. |
| After fights, AI companions dismiss their lingering harmful areas | On | Companions with Dismiss Area Effect or Dismiss Infusion end their own Grease, Web, Cloudkill and similar areas once the fight is over. |
| During fights, AI companions may dismiss their own areas when it helps the party | On | A companion dismisses its own area when it hurts the allies inside more than the enemies it holds, or blocks allies who must cross it and holds no enemy. It takes an action, so it is chosen only when it beats the turn's other actions. |

### Items

| Setting | Default | What it does |
|---|---|---|
| Use consumables in combat | On | Master switch for quick-slot items. |
| Potions / Scrolls and wands / Alchemical and thrown items | On | Each item type separately. |
| Drink healing potions below HP % | 60 | When a companion drinks a healing potion. |
| Animal companions can use their belt items | On | Pets may use items in their belt slots. |
| Raise fallen companions in combat (spells and items, sparingly) | Off | Resurrection spells (Raise Dead, Resurrection) and items, used sparingly: a key companion, a hard fight, a safe caster and a heal to follow. |

### Other

- **Pre-Buff Party** (button): the AI-controlled casters put useful low-level buffs on the party before a fight.
- **Panel language:** English, Korean, Chinese, French, German, Italian, Japanese, Portuguese, Russian or Spanish. The
  panel follows Unity Mod Manager's UI scale.
- **Enable Debug Logging** (off): writes many extra lines to the log. Switch it on only when you are asked to.

---

## Abilities AI must not use

Each character's panel has a searchable list of its spells, abilities, quick-slot items and toggles.

- **Block** an entry for this character only, or for **everyone**.
  - Variant spells (Command, kineticist blasts, ...) can be blocked one variant at a time or all at once.
- A blocked entry is never used by the AI:
  - in turn-based and real-time combat;
  - after fights;
  - with Pre-Buff.
- **Unblock** at any time; it takes effect at once.
- The top-level panel lists the entries blocked for everyone.

What it does **not** change:
- you can still use the ability yourself;
- automatic effects (for example Dreadful Carnage's free Dazzling Display) still happen;
- other mods are not affected;
- buffs that are already on stay on.

---

## Compatibility

- **Requires Unity Mod Manager; no other mod is required.**
- **Tabletop Tweaks (Core/Base), IsekaiMod, Psionics, Mystical Mayhem, DarkCodex, Demonology and Tome of the Firebird:**
  development has inspected these mods' mechanics and used them in modded playtests. Native rule queries pick up
  many runtime changes, but custom components and generated abilities may need dedicated support. This is not a
  guarantee of full compatibility across all versions and settings. [Installed-version evidence](docs/competence/INSTALLED_MODS.md).
- **Wrath Tactics:** in real time its rules act first, and AI Control fills the gaps. You can switch this in the
  settings. A "Do nothing" rule gives no order, so AI Control acts anyway.
- **Buff It 2 The Limit:** the settings page reminds you when it is installed. If it manages toggles or buffs, switch
  off the matching AI Control setting.
- **WorldCrawl, Psionics, ExpandedContent, Kitchen Sink, Microscopic Content Expansion, Chronomancy, Maiar and IsekaiMod:** AI Control reads most of the combat spells,
  abilities and toggles they add and uses them like the game's own. A few stay the player's choice, such as Chronomancy's
  contingencies, wishes, and toggles that change a spell's damage type. Checked on the versions of December 2026.
- **Kitchen Sink firearms**: shots, misfires, reloading and the gunslinger's deeds follow the mod's own rules. Switches such as
  Deadeye and Steady Aim stay the player's.
- **Custom NPC Portraits, Portraits All In One and UI Overhaul:** no conflict found. They change none of the game code AI Control changes, and AI Control
  does not touch portraits. A white portrait usually means the save names a picture file that is no longer there. To check, switch AI Control off in
  Unity Mod Manager and load the same save.
- **AutoLevelUpPro:** works alongside. It does not touch combat decisions.
- Confused, dominated or panicked companions, and cutscenes, are left to the game.

---

## Reporting a problem

1. Describe what happened, the character/ability involved, the mode, and relevant mod versions/settings. Mention
   combat spawning, rests, manual orders or mode switches during the test.
2. Send `Log.txt` from the affected session:
   - where: `<game>\Wrath_Data\Managed\UnityModManager\Log.txt`, or the *Logs* tab in Unity Mod Manager;
   - its first lines identify your version, for example
     `[Build] v1.0.8 module=4a2e543b-2f36-4a4d-9a6f-6ea44264abd4`.
3. If you have an exported `combatLog.txt`, include the matching session's file to help compare decisions with
   actual outcomes. Keep different builds/sessions clearly labelled.
4. Debug logging is not needed unless asked for. When requested, enable it before reproducing the issue and retain
   the full startup identity. Do not assume two packages with the same version have the same DLL.

Selected actions are logged with candidate values; quiet real-time waits may be omitted. For example:

```text
[Tactics] Lann R2 HP100% [SMWF5] enemies=4 :: FullAttack(2)->Zombie=21.4 | Attack->Zombie=13.2 => FullAttack(2)->Zombie
```

---

## Versions and test builds

- **Repository packages:** [release folder](release/README.md), including v0.3.50–v1.0.7 and current v1.0.8,
  with identities, checksums and validation limits. Updating `main` does not create a GitHub Release.
- **Published releases:** [GitHub Releases](https://github.com/recovribox-svg/AIControll-FACC/releases).
- **Release notes:** [v1.0.8](release/CHANGELOG_v1.0.8.md) · [v1.0.7](release/CHANGELOG_v1.0.7.md) · [v1.0.6](release/CHANGELOG_v1.0.6.md) · [v1.0.5](release/CHANGELOG_v1.0.5.md) · [v1.0.3](release/CHANGELOG_v1.0.3.md) · [v1.0.1](release/CHANGELOG_v1.0.1.md) · [v1.0.0](release/CHANGELOG_v1.0.0.md) · [v0.6.70](release/CHANGELOG_v0.6.70.md) · [v0.6.0](release/CHANGELOG_v0.6.0.md) · [v0.5.50](release/CHANGELOG_v0.5.50.md) · [v0.3.70](release/CHANGELOG_v0.3.70.md) · [v0.3.60](release/CHANGELOG_v0.3.60.md) · [v0.3.29](release/CHANGELOG_v0.3.29.md) · [v0.3.28](release/CHANGELOG_v0.3.28.md) · [v0.3.27](release/CHANGELOG_v0.3.27.md) ·
  [v0.3.26](release/CHANGELOG_v0.3.26.md) · [v0.3.25](release/CHANGELOG_v0.3.25.md) ·
  [older](release/).
- **Test builds:** development builds for play-testing, in [test-builds](test-builds/README.md). They are not releases.
  Match each archive's identity/MVID to its log's startup line.
- The previous, more detailed version of this page (version-by-version notes) is
  [archived](docs/archive/README_until_v0.3.26.md).

---

## For developers

The mod is C# (.NET Framework 4.8) and builds against the game's own DLLs.

```powershell
.\Build.ps1                                     # finds the Steam install, builds, writes dist\CompanionAI_Pathfinder_v<version>.zip
.\Build.ps1 -GamePath "<...\Pathfinder Second Adventure>" -Deploy   # also copies the mod into the game's Mods folder
dotnet test tests/CompanionAI.Tests             # unit tests (no game needed)
```

Requirements: the game with Unity Mod Manager installed, and the [.NET SDK](https://dotnet.microsoft.com/download)
8 or newer for the current unit tests and tools. Visual Studio is not needed.

| Where | What |
|---|---|
| [CLAUDE.md](CLAUDE.md) | Architecture overview and the current handover |
| [docs/TACTICAL_AI.md](docs/TACTICAL_AI.md) | How decisions are made and valued |
| [CONTRIBUTING.md](CONTRIBUTING.md) | Branches, pull requests and releases |
| [tools/README.md](tools/README.md) | Offline verification tools |
| [docs/CLAUDE_KICKOFF_PROMPT.md](docs/CLAUDE_KICKOFF_PROMPT.md) | Starting instructions for the current Claude development work |
| [docs/CLAUDE_MASTER_PROMPT_V0351.md](docs/CLAUDE_MASTER_PROMPT_V0351.md) | Current ranked backlog, evidence and working principles; filename retained for existing links |

---

## Credits

- **MonsieurAndroid**: author. Direction, design decisions, play-testing and logs.
- **Claude** (Anthropic's AI coding assistant, via Claude Code): code, analysis and documentation. The mod is AI-coded.
- **Codex** (OpenAI): interim development, playtest audits, verification and documentation.
- Based on the original CompanionAI for Pathfinder by veria (seyelive5), which built on patterns from CompanionAI for
  Rogue Trader.

  ---

## Permissions

You are not allowed to upload this file to other sites under any circumstances. You must get permission from me before you are allowed to modify my files to improve it.
