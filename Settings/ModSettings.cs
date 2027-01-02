using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityModManagerNet;

namespace CompanionAI_Pathfinder.Settings
{
    /// <summary>
    /// 언어 옵션
    /// </summary>
    public enum Language
    {
        // ★ v0.8.0 localization: saved as a number in settings.json - append only, never reorder.
        English = 0,
        Korean = 1,
        Russian = 2,
        German = 3,
        French = 4,
        Chinese = 5,
        Spanish = 6,
        Portuguese = 7,
        Italian = 8,
        Japanese = 9,   // no official Japanese: the fan translation "WotR Japanese Localization"
    }

    /// <summary>
    /// 로컬라이제이션 시스템
    /// </summary>
    public static partial class Localization
    {
        public static Language CurrentLanguage { get; set; } = Language.English;

        private static readonly Dictionary<string, Dictionary<Language, string>> Strings = new()
        {
            // Header
            ["Title"] = new() { { Language.English, "AI Control - Fully Autonomous Combat Companions" }, { Language.Korean, "AI Control - Fully Autonomous Combat Companions" } },   // ★ v0.3.12: mod name
            ["Subtitle"] = new() { { Language.English, "Tactical AI for party companions" }, { Language.Korean, "파티 동료를 위한 전술 AI" } },

            // Global Settings
            ["GlobalSettings"] = new() { { Language.English, "Global Settings" }, { Language.Korean, "전역 설정" } },
            ["EnableDebugLogging"] = new() { { Language.English, "Enable Debug Logging" }, { Language.Korean, "디버그 로깅 활성화" } },
            ["Language"] = new() { { Language.English, "Language" }, { Language.Korean, "언어" } },

            // Unit Control Settings
            ["UnitControlSettings"] = new() { { Language.English, "Unit Control Settings" }, { Language.Korean, "유닛 제어 설정" } },
            // ★ v0.5.0 audit (SUM-01 / UI-02, Author Decision #2): clarify that the MC's pet follows Control Companions,
            // has its own per-character toggle row below, and moves with its rider while ridden.
            ["ControlMainCharacter"] = new() { { Language.English, "Control Main Character" }, { Language.Korean, "주인공 제어" } },
            ["ControlMainCharacterDesc"] = new() {
                { Language.English, "Let AI control the main character in combat (the main character's animal companion follows \"Control Companions\", has its own toggle row below, and moves with its rider while ridden)" },
                { Language.Korean, "전투에서 AI가 주인공을 제어합니다 (주인공의 동물 동료는 \"동료 제어\"를 따르며 아래에 개별 토글이 있고, 탑승 중에는 기수와 함께 이동합니다)" }
            },
            ["ControlCompanions"] = new() { { Language.English, "Control Companions" }, { Language.Korean, "동료 제어" } },
            ["ControlCompanionsDesc"] = new() {
                { Language.English, "Let AI control companion characters and party animal companions (including the main character's pet when unmounted; each pet has its own toggle row below and moves with its rider while ridden)" },
                { Language.Korean, "전투에서 AI가 동료 캐릭터와 파티 동물 동료(비탑승 상태의 주인공 펫 포함)를 제어합니다 (각 펫은 아래에 개별 토글이 있으며 탑승 중에는 기수와 함께 이동합니다)" }
            },

            // Combat Mode Settings
            ["CombatModeSettings"] = new() { { Language.English, "Combat Mode Settings" }, { Language.Korean, "전투 모드 설정" } },
            ["ControlSummons"] = new() { { Language.English, "Control Summoned Creatures" }, { Language.Korean, "소환수 제어" } },
            // ★ v0.3.70 features review (issue #115)
            ["SuggestFromBuild"] = new() { { Language.English, "Suggest from build" }, { Language.Korean, "빌드에서 추천" } },
            ["SuggestPartyFromBuild"] = new() { { Language.English, "Suggest roles for the whole party" }, { Language.Korean, "파티 전체 역할 추천" } },
            ["SuggestFromBuildDesc"] = new() {
                { Language.English, "Sets role and range from the character's build as it is now: a bow or crossbow, a blasting kineticist or a caster without weapon feats keeps its distance (Ranged); a weapon-trained full caster stays Mixed; others fight in melee; a melee fighter with a shield tanks, weapon-trained full casters and 6th-level hybrid casters stay Balanced, divine full casters Support, control/summon-focused arcane full casters take Controller, and pure strikers/blasters take DPS. Characters seen for the first time get this automatically; saved choices are never changed unless you press a button." },
                { Language.Korean, "캐릭터의 현재 빌드로 역할과 거리를 설정합니다: 활·석궁, 블래스트 키네티시스트, 무기 재주가 없는 시전자는 원거리, 무기 재주가 있는 9서클 시전자는 혼합, 그 외는 근접. 방패를 든 근접 전사는 탱커, 무기 재주 9서클 시전자와 6서클 혼합 시전자는 밸런스, 신성 9서클 시전자는 서포터, 제어·소환 특화 비전 9서클 시전자는 컨트롤러, 순수 딜러는 딜러. 처음 보는 캐릭터에는 자동으로 적용되며, 저장된 선택은 버튼을 누를 때만 바뀝니다." }
            },
            // ★ v0.5.0 audit (LEG-01, Author Decision #5): removed the old real-time engine caveat now that both modes share TacticalEngine.
            ["ControlSummonsDesc"] = new() {
                { Language.English, "In combat, AI Control also decides for the creatures summoned by characters it controls (not pets, not swarms, not a summon's own summons). They use their own abilities, their summoner's blocklist, friendly-fire rule and spell policy, and never the party's items. Off: the game's AI drives them, as before." },
                { Language.Korean, "전투 중 AI Control이 제어하는 캐릭터가 소환한 크리처(펫, 스웜, 소환수의 소환수 제외)도 AI Control이 결정합니다. 소환수는 자신의 능력과 소환자의 차단 목록, 아군 오사 방지 규칙, 주문 정책을 사용하며 파티의 아이템은 사용하지 않습니다. 끄면 기존처럼 게임 AI가 제어합니다." }
            },
            ["EnableInTurnBased"] = new() { { Language.English, "Enable in Turn-Based Mode" }, { Language.Korean, "턴제 모드에서 활성화" } },
            ["EnableInRealTime"] = new() { { Language.English, "Enable in Real-Time Mode" }, { Language.Korean, "실시간 모드에서 활성화" } },
            ["RealTimeDecisionInterval"] = new() { { Language.English, "Real-Time Decision Interval" }, { Language.Korean, "실시간 결정 간격" } },
            ["RealTimeDecisionIntervalDesc"] = new() {
                { Language.English, "How often AI makes decisions in real-time mode (seconds)" },
                { Language.Korean, "실시간 모드에서 AI가 결정을 내리는 간격 (초)" }
            },

            ["PureMage"] = new() { { Language.English, "Pure Mage (spells instead of physical attacks)" }, { Language.Korean, "순수 마법사 (물리 공격 대신 주문)" } },
            ["PureMageDesc"] = new() {
                { Language.English, "While Ranged: no ordinary weapon attacks or offensive melee touches. Spells, cantrips, native spell shots and verified energy buffs remain available. A critical touch heal may approach only through a safe route. With no useful cast, waits instead of attacking. Uses the shared tactical engine in both combat modes." },
                { Language.Korean, "원거리 설정에서 일반 무기 공격과 공격용 근접 접촉 주문을 사용하지 않습니다. 주문, 캔트립, 실제 주문 사격 및 검증된 에너지 피해 강화는 허용됩니다. 위급한 접촉 치유는 안전한 경로로만 접근합니다. 유용한 주문이 없으면 공격 대신 대기합니다. 두 전투 모드 모두 공통 전술 엔진을 사용합니다." }
            },

            // ★ v0.3.7: Progressive spell-resource policy
            ["SpellPolicy"] = new() { { Language.English, "Spell Use" }, { Language.Korean, "주문 사용" } },
            ["SpellPolicyDescHeader"] = new() {
                { Language.English, "How this character spends spell slots in fights" },
                { Language.Korean, "전투에서 주문 슬롯을 쓰는 방식" }
            },
            ["SpellPolicy_Standard"] = new() { { Language.English, "Standard" }, { Language.Korean, "기본" } },
            ["SpellPolicy_Progressive"] = new() { { Language.English, "Conservative" }, { Language.Korean, "절약" } },
            ["SpellPolicy_Aggressive"] = new() { { Language.English, "Aggressive" }, { Language.Korean, "적극적" } },
            ["SpellPolicyDesc_Aggressive"] = new() {
                { Language.English, "Chooses damage, control, summoning and teleport spells without saving spell slots for later fights. Still accounts for resistance, immunity, overkill, friendly fire and casting risks. Buffs, heals, items and non-spell resources keep their normal rules. Uses the shared tactical engine in both combat modes." },
                { Language.Korean, "다음 전투를 위해 주문 슬롯을 아끼지 않고 피해, 제어, 소환, 순간이동 주문을 선택합니다. 저항, 면역, 초과 피해, 아군 피해 및 시전 위험은 계속 고려합니다. 버프, 치유, 아이템 및 주문 외 자원은 기존 규칙을 따릅니다. 두 전투 모드 모두 공통 전술 엔진을 사용합니다." }
            },
            ["SpellPolicyDesc_Standard"] = new() {
                { Language.English, "Picks the most valuable spell. In easy fights it prefers weapons and cantrips and keeps the highest spell levels the most; in hard or long fights every level counts in full." },
                { Language.Korean, "가장 가치 있는 주문을 선택합니다. 쉬운 전투에서는 무기와 캔트립을 선호하고 높은 주문 레벨일수록 더 아낍니다. 어렵거나 긴 전투에서는 모든 레벨을 온전히 사용합니다." }
            },
            ["SpellPolicyDesc_Progressive"] = new() {
                { Language.English, "Uses the lowest spell level that has a damage or control spell good enough for the fight: in an easy fight almost any that works, in a hard one only a spell close to the best. Higher levels when lower ones are not enough, or against bosses. Cantrips, buffs, heals and items are unaffected." },
                { Language.Korean, "전투에 충분한 피해/제어 주문이 있는 가장 낮은 주문 레벨을 사용합니다. 쉬운 전투에서는 통하는 주문이면 거의 충분하고, 어려운 전투에서는 최선에 가까운 주문이어야 합니다. 높은 레벨은 낮은 레벨로 부족할 때나 보스에게만 사용합니다. 캔트립, 버프, 치유, 아이템은 영향받지 않습니다." }
            },
            ["ProgressiveBossBypass"] = new() { { Language.English, "Conservative: allow higher spell levels against bosses" }, { Language.Korean, "절약: 보스에게 높은 레벨 주문 허용" } },
            ["ProgressiveBossBypassDesc"] = new() {
                { Language.English, "Only enemies the game itself marks as bosses; only spells that would hit the boss." },
                { Language.Korean, "게임이 보스로 표시한 적에게만, 보스에게 닿는 주문에만 적용됩니다." }
            },
            ["MagicFusionOnly"] = new() {
                { Language.English, "Magic Fusion only (offensive spells)" },
                { Language.Korean, "마법 융합 전용 (공격 주문)" }
            },
            ["MagicFusionOnlyDesc"] = new() {
                { Language.English, "When casting offensive spells from a spellbook (including cantrips), use Magic Fusion spells only. Buffs, heals, cleanses, summons, ally dispels, items, weapon attacks, and non-spell abilities are unaffected. Uses the shared tactical engine in both combat modes." },
                { Language.Korean, "주문서의 공격·제어·디버프 주문(캔트립 포함)을 시전할 때 마법 융합 주문만 사용합니다. 버프, 치유, 정화, 소환, 아군 해제, 아이템, 무기 공격 및 비주문 능력은 영향을 받지 않습니다. 두 전투 모드 모두 공통 전술 엔진을 사용합니다." }
            },

            // ★ v0.3.19: one switch for activatable abilities (replaces the 0.3.18 pair)
            ["AiManagesToggles"] = new() { { Language.English, "AI manages activatable abilities (toggles)" }, { Language.Korean, "AI가 활성화 능력(토글) 관리" } },
            ["AiManagesTogglesDesc"] = new() {
                { Language.English, "On: in fights the AI switches the toggles it understands on and off by itself - bardic performances, Rage, shaman spirits, Power Attack and the other attack modes, Fighting Defensively, Mobility - and puts them back as you left them when the fight ends. Off: the AI never switches a toggle; they stay exactly as you or another mod (such as Buff It 2 The Limit) set them. Either way the AI fights with whatever is on." },
                { Language.Korean, "켜기: 전투 중 AI가 이해하는 토글(바드 공연, 격노, 샤먼 정령, 강타 등 공격 모드, 방어적 전투, 기동성)을 스스로 켜고 끄며, 전투가 끝나면 원래대로 돌려놓습니다. 끄기: AI는 토글을 전혀 바꾸지 않습니다. 직접 또는 다른 모드(예: Buff It 2 The Limit)가 설정한 그대로 둡니다. 어느 쪽이든 AI는 켜져 있는 효과를 반영해 싸웁니다." }
            },
            ["RespectPlayerToggles"] = new() { { Language.English, "Leave a toggle alone for the rest of the fight once you switch it yourself" }, { Language.Korean, "전투 중 직접 전환한 토글은 그 전투가 끝날 때까지 AI가 건드리지 않음" } },
            ["RespectPlayerTogglesDesc"] = new() {
                { Language.English, "Only while the AI manages toggles. When you click a companion's toggle on its action bar during a fight, the AI keeps its hands off that toggle until the fight ends. Changes made by other mods are not clicks: if a mod manages your toggles, switch the setting above off instead." },
                { Language.Korean, "AI가 토글을 관리할 때만 적용됩니다. 전투 중 동료의 액션 바에서 토글을 직접 클릭하면 그 전투가 끝날 때까지 AI가 그 토글을 건드리지 않습니다. 다른 모드의 변경은 클릭으로 인식되지 않으므로, 모드가 토글을 관리한다면 위 설정을 끄세요." }
            },
            ["KeepUnlimitedToggles"] = new() { { Language.English, "Leave songs, rages and other lasting toggles that cost nothing running after fights" }, { Language.Korean, "전투 후에도 비용이 없는 노래, 격노 등 지속형 토글을 켜 둠" } },
            ["KeepUnlimitedTogglesDesc"] = new() {
                { Language.English, "On by default. When a character's bardic performance, raging song, rage, aura or aspect costs nothing (Limitless Rage, or a mod's unlimited performances), it stays on after the fight instead of being switched off, so it is already running when the next one starts. Nothing is started outside fights, and switching it off by hand still ends it. Not kept: anything that spends uses, judgments, attack modes such as Power Attack or Fighting Defensively, songs that only affect enemies, a rage or song that stops the spells of a party member with a spellbook, and everything in capitals." },
                { Language.Korean, "기본으로 켜져 있습니다. 바드 공연, 격노의 노래, 격노, 오라, 상(相)에 비용이 들지 않으면(무한한 격노, 또는 모드의 무제한 공연) 전투가 끝나도 끄지 않으므로 다음 전투가 시작될 때 이미 켜져 있습니다. 전투 밖에서 새로 켜는 일은 없으며, 직접 끄면 그대로 꺼집니다. 유지하지 않는 것: 사용 횟수를 쓰는 능력, 심판, 강타나 방어적 전투 같은 공격 모드, 적에게만 작용하는 노래, 주문책이 있는 파티원의 주문을 막는 격노나 노래, 그리고 수도에서의 모든 것." }
            },
            ["AiRecastsSelfBuffs"] = new() { { Language.English, "After fights, AI companions recast their long-lasting self buffs" }, { Language.Korean, "전투 후 AI 동료가 지속 시간이 긴 자기 버프를 다시 시전" } },
            ["AiRecastsSelfBuffsDesc"] = new() {
                { Language.English, "Self buffs lasting hours or permanently that have run out (no items, no toggles), cast when out of combat. Switch off if you buff by hand or with a buff mod, so those spell slots stay yours." },
                { Language.Korean, "몇 시간 이상 또는 영구 지속되는 자기 버프가 사라졌을 때 전투 밖에서 다시 시전합니다(아이템, 토글 제외). 직접 또는 버프 모드로 버프한다면 꺼서 주문 슬롯을 남겨 두세요." }
            },
            // ★ v0.8.0: opt-in post-combat dismissal of lingering party-owned hazards
            ["AutoDismissPartyHazardsAfterCombat"] = new() { { Language.English, "After fights, AI companions dismiss their lingering harmful areas" }, { Language.Korean, "전투 후 AI 동료가 남아 있는 위험 지역 효과를 자동 해제" } },
            ["AutoDismissPartyHazardsAfterCombatDesc"] = new() {
                { Language.English, "On by default. Once combat ends, each AI-controlled party member with Dismiss Area Effect or Dismiss Infusion ends its own lingering harmful or difficult areas (Grease, Web, Cloudkill, Acid Fog, Pit, etc.) so the party does not walk through them after the fight. Mid-combat dismissal has its own switch below." },
                { Language.Korean, "기본값은 켜짐입니다. 전투가 끝나면 '지역 효과 해제(주문 해제)' 또는 '주입 해제'를 가진 AI 제어 동료가 자신이 남긴 위험·이동 방해 지역(그리스, 거미줄, 킬링 클라우드, 산성 안개, 구덩이 등)을 해제해 전투 후 파티가 그 안을 지나가지 않게 합니다. 전투 중 해제는 아래의 별도 설정을 따릅니다." }
            },
            // ★ v0.8.0 review2 (author request): mid-combat dismissal. ★ v1.0.0 (author request): on by default
            ["DismissPartyHazardsInCombat"] = new() { { Language.English, "During fights, AI companions may dismiss their own areas when it helps the party" }, { Language.Korean, "전투 중 파티에 도움이 될 때 AI 동료가 자신의 지역 효과를 해제" } },
            ["DismissPartyHazardsInCombatDesc"] = new() {
                { Language.English, "On by default. Dismissing takes an action, so it is chosen only when it beats the turn's other actions: the area hurts the allies inside it more than the enemies it holds, or it blocks allies who must cross it to reach the enemies and holds no enemy any more." },
                { Language.Korean, "기본값은 켜짐입니다. 해제에는 행동이 들기 때문에 그 턴의 다른 행동보다 나을 때만 선택합니다: 지역이 붙잡고 있는 적보다 안에 있는 아군을 더 해칠 때, 또는 적에게 가려면 지나가야 하는 아군을 막고 있고 안에 적이 더는 없을 때입니다." }
            },
            // ★ v0.3.20 (audit INT-001)
            ["SteerPlayerWalksAroundTraps"] = new() { { Language.English, "Steer my own walk orders around spotted traps" }, { Language.Korean, "내 이동 명령을 발견된 함정을 피해 우회" } },
            ["SteerPlayerWalksAroundTrapsDesc"] = new() {
                { Language.English, "When you order a party member to walk (real time or out of combat) and the way crosses a trap your party has spotted, the walk goes around it or stops short. Unspotted traps and turn-based moves are never changed. Switch off to walk exactly where you click." },
                { Language.Korean, "실시간 또는 전투 밖에서 파티원에게 이동을 명령했을 때 경로가 파티가 발견한 함정을 지나면, 함정을 우회하거나 그 앞에서 멈춥니다. 발견되지 않은 함정과 턴제 이동은 바뀌지 않습니다. 클릭한 곳으로 그대로 걷게 하려면 끄세요." }
            },
            // ★ v0.3.21
            ["WrathTacticsFirst"] = new() { { Language.English, "Real time: let Wrath Tactics act first; AI Control fills the gaps" }, { Language.Korean, "실시간: Wrath Tactics가 먼저 행동하고, AI Control이 빈틈을 채움" } },
            ["WrathTacticsFirstDesc"] = new() {
                { Language.English, "Only with the Wrath Tactics mod. When a companion that has Wrath Tactics rules becomes free, Wrath Tactics checks its rules first; AI Control acts only when no rule gives a command, a moment later. A rule whose action is \"Do nothing\" gives no command, so AI Control acts anyway. Turn-based combat and companions without rules are not affected." },
                { Language.Korean, "Wrath Tactics 모드가 있을 때만 적용됩니다. Wrath Tactics 규칙이 있는 동료가 행동할 수 있게 되면 Wrath Tactics가 먼저 규칙을 확인하고, 명령을 내리는 규칙이 없을 때만 잠시 후 AI Control이 행동합니다. \"아무것도 하지 않음\" 규칙은 명령을 내리지 않으므로 AI Control이 행동합니다. 턴제 전투와 규칙이 없는 동료에게는 영향이 없습니다." }
            },
            ["WrathTacticsDetected"] = new() { { Language.English, "Wrath Tactics is active." }, { Language.Korean, "Wrath Tactics가 활성화되어 있습니다." } },
            ["BuffItDetected"] = new() { { Language.English, "Buff It 2 The Limit is active. If it manages your companions' toggles or buffs, switch the matching setting above off so the two mods do not undo each other's work." }, { Language.Korean, "Buff It 2 The Limit이 활성화되어 있습니다. 그 모드가 동료의 토글이나 버프를 관리한다면, 두 모드가 서로의 작업을 되돌리지 않도록 위의 해당 설정을 끄세요." } },

            // ★ v0.3.0: Consumables
            ["ConsumableSettings"] = new() { { Language.English, "Consumables (quick-slot items)" }, { Language.Korean, "소모품 (퀵슬롯 아이템)" } },
            ["ConsumableSettingsDesc"] = new() {
                { Language.English, "Only items in a character's quick slots (belt) can be used in combat (game rule)." },
                { Language.Korean, "전투 중에는 퀵슬롯(벨트)에 있는 아이템만 사용할 수 있습니다 (게임 규칙)." }
            },
            // ★ v0.3.13
            ["PetsUseItems"] = new() { { Language.English, "Animal companions can use their belt items in combat" }, { Language.Korean, "동물 동료가 전투 중 벨트 아이템 사용 가능" } },
            ["PetsUseItemsDesc"] = new() {
                { Language.English, "Changes a game rule (also for you): the base game never lets animal companions use items in combat. Takes effect at once." },
                { Language.Korean, "게임 규칙을 바꿉니다 (플레이어 조작에도 적용): 기본 게임은 동물 동료의 전투 중 아이템 사용을 막습니다. 즉시 적용됩니다." }
            },
            ["UseConsumables"] = new() { { Language.English, "Use consumables in combat" }, { Language.Korean, "전투 중 소모품 사용" } },
            ["UsePotions"] = new() { { Language.English, "Potions" }, { Language.Korean, "물약" } },
            ["UseScrollsAndWands"] = new() { { Language.English, "Scrolls and wands" }, { Language.Korean, "두루마리 및 완드" } },
            ["UseThrownItems"] = new() { { Language.English, "Alchemical and thrown items (bombs, alchemist's fire, ...)" }, { Language.Korean, "연금술/투척 아이템 (폭탄, 연금술사의 불 등)" } },
            ["PotionHealThreshold"] = new() { { Language.English, "Drink healing potions below HP %" }, { Language.Korean, "체력 % 이하일 때 치유 물약 사용" } },
            ["UseResurrectionItems"] = new() { { Language.English, "Raise fallen companions in combat (spells and items, sparingly)" }, { Language.Korean, "전투 중 쓰러진 동료 부활 (주문 및 아이템, 매우 아껴서)" } },
            ["UseResurrectionItemsDesc"] = new() { { Language.English, "Off by default. Covers resurrection spells (Raise Dead, Resurrection) and items. When on, a key fallen companion is raised only in a hard fight, while the caster is safe and healing can follow. Items also follow the consumable switches above." }, { Language.Korean, "기본 비활성. 부활 주문(레이즈 데드, 부활)과 아이템 모두에 적용됩니다. 켜면 격전에서, 시전자가 안전하고 이후 회복이 가능할 때만 주요 동료를 부활시킵니다. 아이템은 위의 소모품 설정도 따릅니다." } },

            // Party Members
            ["PartyMembers"] = new() { { Language.English, "Party Members" }, { Language.Korean, "파티원" } },
            ["AI"] = new() { { Language.English, "AI" }, { Language.Korean, "AI" } },
            ["Character"] = new() { { Language.English, "Character" }, { Language.Korean, "캐릭터" } },
            ["Range"] = new() { { Language.English, "Range" }, { Language.Korean, "거리" } },
            ["NoCharacters"] = new() { { Language.English, "No characters available. Load a save game first." }, { Language.Korean, "사용 가능한 캐릭터가 없습니다. 먼저 세이브 파일을 불러오세요." } },

            // Range Preference
            ["RangePreference"] = new() { { Language.English, "Range Preference" }, { Language.Korean, "거리 선호" } },
            ["RangePreferenceDesc"] = new() { { Language.English, "How should this character engage enemies?" }, { Language.Korean, "이 캐릭터가 적과 어떻게 교전할까요?" } },

            // Range names
            ["Range_Mixed"] = new() { { Language.English, "Mixed" }, { Language.Korean, "혼합" } },
            ["Range_Melee"] = new() { { Language.English, "Melee" }, { Language.Korean, "근접" } },
            ["Range_Ranged"] = new() { { Language.English, "Ranged" }, { Language.Korean, "원거리" } },

            // Range descriptions
            ["RangeDesc_Mixed"] = new() {
                { Language.English, "Uses both melee and ranged attacks depending on situation." },
                { Language.Korean, "상황에 따라 근접과 원거리 공격을 모두 사용합니다." }
            },
            ["RangeDesc_Melee"] = new() {
                { Language.English, "Prefers close combat. Actively moves toward enemies." },
                { Language.Korean, "근접 전투를 선호합니다. 적에게 적극적으로 접근합니다." }
            },
            ["RangeDesc_Ranged"] = new() {
                { Language.English, "Prefers ranged combat. Maintains distance from enemies." },
                { Language.Korean, "원거리 전투를 선호합니다. 적과 거리를 유지합니다." }
            },

            // v0.2.3: AI Role
            ["Role"] = new() { { Language.English, "Role" }, { Language.Korean, "역할" } },
            ["RolePreference"] = new() { { Language.English, "AI Role" }, { Language.Korean, "AI 역할" } },
            ["RolePreferenceDesc"] = new() { { Language.English, "What role should this character play?" }, { Language.Korean, "이 캐릭터가 어떤 역할을 수행할까요?" } },

            // Role names
            ["Role_DPS"] = new() { { Language.English, "DPS" }, { Language.Korean, "딜러" } },
            ["Role_Tank"] = new() { { Language.English, "Tank" }, { Language.Korean, "탱커" } },
            ["Role_Support"] = new() { { Language.English, "Support" }, { Language.Korean, "서포터" } },
            ["Role_Balanced"] = new() { { Language.English, "Balanced" }, { Language.Korean, "밸런스" } },
            ["Role_Controller"] = new() { { Language.English, "Controller" }, { Language.Korean, "컨트롤러" } },

            // Role descriptions
            ["RoleDesc_DPS"] = new() {
                { Language.English, "Focus on damage output. Attacks enemies, uses debuffs." },
                { Language.Korean, "공격력에 집중합니다. 적을 공격하고 디버프를 사용합니다." }
            },
            ["RoleDesc_Tank"] = new() {
                { Language.English, "Focus on survival and frontline protection. Prioritizes self-buffs and engages enemies threatening allies." },
                { Language.Korean, "생존과 전위 보호에 집중합니다. 자기 버프를 우선하고 아군을 위협하는 적을 견제합니다." }
            },
            ["RoleDesc_Support"] = new() {
                { Language.English, "Focus on healing and buffing allies. Heals wounded party members." },
                { Language.Korean, "아군 치료와 버프에 집중합니다. 부상당한 파티원을 치료합니다." }
            },
            ["RoleDesc_Balanced"] = new() {
                { Language.English, "Adapts neutrally to the fight. Weighs damage, buffs, healing, control, and summons equally." },
                { Language.Korean, "전투 상황에 유연하게 대응합니다. 공격, 버프, 치유, 제어, 소환을 균형 있게 판단합니다." }
            },
            ["RoleDesc_Controller"] = new() {
                { Language.English, "Focus on crowd control and summoning. Prioritizes disabling enemies, battlefield hazards, and early summons." },
                { Language.Korean, "군중 제어와 소환에 집중합니다. 적 무력화, 전장 제어, 초반 소환을 우선합니다." }
            },

            // Status
            ["Status"] = new() { { Language.English, "Status" }, { Language.Korean, "상태" } },
            ["Enabled"] = new() { { Language.English, "Enabled" }, { Language.Korean, "활성화" } },
            ["Disabled"] = new() { { Language.English, "Disabled" }, { Language.Korean, "비활성화" } },
            ["TickBrainPatch"] = new() { { Language.English, "TickBrain Patch" }, { Language.Korean, "TickBrain 패치" } },
            ["CombatMode"] = new() { { Language.English, "Combat Mode" }, { Language.Korean, "전투 모드" } },
            ["CombatMode_TurnBased"] = new() { { Language.English, "Turn-Based" }, { Language.Korean, "턴제" } },
            ["CombatMode_RealTime"] = new() { { Language.English, "Real-Time" }, { Language.Korean, "실시간" } },
            ["CombatMode_None"] = new() { { Language.English, "Out of Combat" }, { Language.Korean, "전투 외" } },
            ["AITickCount"] = new() { { Language.English, "AI Tick Count" }, { Language.Korean, "AI Tick 횟수" } },
            ["ProcessedUnits"] = new() { { Language.English, "Processed Units" }, { Language.Korean, "처리된 유닛" } },

            // ★ v0.2.38: Pre-Buff
            ["PreBuffParty"] = new() { { Language.English, "Pre-Buff Party" }, { Language.Korean, "파티 버프 적용" } },
            ["PreBuffPartyDesc"] = new() {
                { Language.English, "Apply low-level buffs (level 1-2) to all party members" },
                { Language.Korean, "모든 파티원에게 저레벨 버프(1-2레벨)를 적용합니다" }
            },

            // ★ user-ability-blacklist: "Abilities AI must not use"
            ["BL_Title"] = new() { { Language.English, "Abilities AI must not use" }, { Language.Korean, "AI가 사용하지 않을 능력" } },
            ["BL_SharedTitle"] = new() { { Language.English, "Abilities AI must not use - every character" }, { Language.Korean, "AI가 사용하지 않을 능력 - 모든 캐릭터" } },
            ["BL_Boundary"] = new() {
                { Language.English, "AI Control never starts these by itself: in turn-based and real-time combat, and in its own buffing (after fights, Pre-Buff). This is not a game-wide ban. You can still use them by hand. Other mods (Wrath Tactics) and automatic effects (for example Dreadful Carnage's free Dazzling Display) are not affected. Buffs and toggles that are already on stay on, and orders already given are not interrupted." },
                { Language.Korean, "AI Control은 이 능력들을 스스로 사용하지 않습니다(턴제·실시간 전투, 전투 후 자동 버프, 사전 버프). 게임 전체에서 막는 기능은 아닙니다. 직접 사용하는 것은 계속 가능합니다. 다른 모드(Wrath Tactics)와 자동 효과(예: Dreadful Carnage의 무료 Dazzling Display)는 영향을 받지 않습니다. 이미 켜진 버프와 토글은 유지되고, 이미 내린 명령은 중단되지 않습니다." }
            },
            ["BL_SharedDesc"] = new() {
                { Language.English, "Applies to every character AI Control controls, in every campaign (saved with the mod's settings). A character's own list adds to it and cannot lift it. Add entries from a character's list in the party section, with \"Everyone\"." },
                { Language.Korean, "AI Control이 조종하는 모든 캐릭터에 적용되며, 모든 캠페인에 적용됩니다(모드 설정에 저장). 캐릭터별 목록은 여기에 더해질 뿐 해제할 수 없습니다. 파티 섹션의 캐릭터 목록에서 \"모두\"를 선택해 추가하세요." }
            },
            ["BL_CharacterDesc"] = new() {
                { Language.English, "Read when opened: press Refresh after a level-up, respec or equipment change. Entries follow this character in this playthrough." },
                { Language.Korean, "열 때 목록을 읽습니다. 레벨업, 리스펙, 장비 변경 후에는 새로고침을 누르세요. 이 캐릭터 목록은 현재 플레이에서 이 캐릭터에게 적용됩니다." }
            },
            ["BL_Count"] = new() { { Language.English, "{0} for this character, {1} for everyone" }, { Language.Korean, "이 캐릭터 {0}개, 모두 {1}개" } },
            ["BL_Search"] = new() { { Language.English, "Search" }, { Language.Korean, "검색" } },
            ["BL_Refresh"] = new() { { Language.English, "Refresh" }, { Language.Korean, "새로고침" } },
            ["BL_BlockedOnly"] = new() { { Language.English, "Show blocked only" }, { Language.Korean, "차단된 것만 보기" } },
            ["BL_HideBlocked"] = new() { { Language.English, "Hide blocked" }, { Language.Korean, "차단된 항목 숨기기" } },
            ["BL_BlockFor"] = new() { { Language.English, "New blocks apply to:" }, { Language.Korean, "새 차단 적용 대상:" } },
            ["BL_ThisCharacter"] = new() { { Language.English, "This character" }, { Language.Korean, "이 캐릭터" } },
            ["BL_Everyone"] = new() { { Language.English, "Everyone" }, { Language.Korean, "모두" } },
            ["BL_Block"] = new() { { Language.English, "Block" }, { Language.Korean, "차단" } },
            ["BL_BlockAllVariants"] = new() { { Language.English, "Block all variants" }, { Language.Korean, "모든 변형 차단" } },
            ["BL_UnblockHere"] = new() { { Language.English, "Unblock (this character)" }, { Language.Korean, "차단 해제 (이 캐릭터)" } },
            ["BL_UnblockShared"] = new() { { Language.English, "Unblock (everyone)" }, { Language.Korean, "차단 해제 (모두)" } },
            ["BL_UnblockFamilyHere"] = new() { { Language.English, "Unblock all variants (this character)" }, { Language.Korean, "모든 변형 차단 해제 (이 캐릭터)" } },
            ["BL_UnblockFamilyShared"] = new() { { Language.English, "Unblock all variants (everyone)" }, { Language.Korean, "모든 변형 차단 해제 (모두)" } },
            ["BL_BlockedHere"] = new() { { Language.English, "blocked for this character" }, { Language.Korean, "이 캐릭터에게 차단됨" } },
            ["BL_BlockedShared"] = new() { { Language.English, "blocked for everyone" }, { Language.Korean, "모두에게 차단됨" } },
            ["BL_BlockedFamily"] = new() { { Language.English, "blocked: all variants of {0}" }, { Language.Korean, "차단됨: {0}의 모든 변형" } },
            ["BL_VariantOf"] = new() { { Language.English, "variant of {0}" }, { Language.Korean, "{0}의 변형" } },
            ["BL_NotFound"] = new() {
                { Language.English, "Blocked for this character, but not on it now (respec, item gone, mod removed):" },
                { Language.Korean, "이 캐릭터에게 차단되어 있지만 지금은 없는 능력(리스펙, 아이템 없음, 모드 제거):" }
            },
            ["BL_Remove"] = new() { { Language.English, "Remove" }, { Language.Korean, "제거" } },
            ["BL_NoShared"] = new() { { Language.English, "Nothing is blocked for everyone." }, { Language.Korean, "모두에게 차단된 능력이 없습니다." } },
            ["BL_NoRows"] = new() { { Language.English, "No abilities match." }, { Language.Korean, "일치하는 능력이 없습니다." } },
            ["BL_NoUnit"] = new() { { Language.English, "This character is not in the game right now." }, { Language.Korean, "이 캐릭터는 지금 게임에 없습니다." } },
            ["BL_Page"] = new() { { Language.English, "Page {0}/{1}" }, { Language.Korean, "{0}/{1} 페이지" } },
            ["BL_Prev"] = new() { { Language.English, "◀ Previous" }, { Language.Korean, "◀ 이전" } },
            ["BL_Next"] = new() { { Language.English, "Next ▶" }, { Language.Korean, "다음 ▶" } },
            ["BL_KindSpell"] = new() { { Language.English, "spell" }, { Language.Korean, "주문" } },
            ["BL_KindAbility"] = new() { { Language.English, "ability" }, { Language.Korean, "능력" } },
            ["BL_KindToggle"] = new() { { Language.English, "toggle" }, { Language.Korean, "토글" } },
            ["BL_KindCharge"] = new() { { Language.English, "held charge" }, { Language.Korean, "유지 중인 접촉 주문" } },

            // ★ v0.5.0 audit (UI-02, Author Decision #4): per-character heal threshold and friendly-fire controls.
            ["HealAtHPPercent"] = new() { { Language.English, "Heal Spells & Scrolls Threshold" }, { Language.Korean, "치유 주문·스크롤 기준" } },
            ["HealAtHPPercentValue"] = new() {
                { Language.English, "{0}% (heals allies below {1}% HP)" },
                { Language.Korean, "{0}% (아군 HP {1}% 미만 시 치유)" }
            },
            ["HealAtHPPercentDesc"] = new() {
                { Language.English, "Heals allies below this value + 20 percentage points (minimum 35%; default 30 heals allies below 50% HP). Also sets Pure Mage's critical touch-heal threshold. Healing potions use the global potion threshold above." },
                { Language.Korean, "이 값에 20%p를 더한 수치(최소 35%, 기본값 30 = 아군 HP 50% 미만)보다 HP가 낮은 아군을 치유합니다. 순수 마법사의 위급 접촉 치유 기준도 함께 정합니다. 치유 물약은 위의 전역 물약 기준을 따릅니다." }
            },
            ["AvoidFriendlyFire"] = new() { { Language.English, "Avoid Friendly Fire" }, { Language.Korean, "아군 오사 방지" } },
            ["AvoidFriendlyFireDesc"] = new() {
                { Language.English, "On: any harm to an ally vetoes the cast. Off: ally harm is weighed against tactical gain. Permanent-death and dominated-ally protections apply either way." },
                { Language.Korean, "켬: 아군에게 피해가 가는 시전은 무조건 취소합니다. 끔: 아군 피해와 전술적 이득을 비교해 결정합니다. 영구 사망 방지와 지배된 아군 보호 규칙은 어느 쪽이든 적용됩니다." }
            },

            ["NoAllyHealing"] = new() { { Language.English, "Do Not Heal Allies" }, { Language.Korean, "아군을 치유하지 않음" } },
            ["NoAllyHealingDesc"] = new() {
                { Language.English, "On: restores hit points only to itself. No healing spells, abilities, scrolls, wands or potions for others, and it does not bring up downed allies. Area heals are used only when its own healing or the harm to undead enemies is worth the cast. Removing conditions, restoring drained abilities and buffs are still allowed. The threshold above still decides when it heals itself." },
                { Language.Korean, "켬: 자기 자신의 HP만 회복합니다. 다른 아군에게 치유 주문, 능력, 스크롤, 마법봉, 물약을 쓰지 않으며 쓰러진 아군을 일으키지도 않습니다. 광역 치유는 자신의 회복이나 언데드 적에게 주는 피해만으로 가치가 있을 때만 사용합니다. 상태 이상 제거, 능력치 피해 회복, 강화 효과는 그대로 사용합니다. 자신을 치유하는 시점은 위의 기준을 따릅니다." }
            },

            ["NoAllyBuffing"] = new() { { Language.English, "Do Not Buff Allies" }, { Language.Korean, "아군을 강화하지 않음" } },
            ["NoAllyBuffingDesc"] = new() {
                { Language.English, "On: strengthens only itself. No buff spells, abilities, scrolls, wands or potions for others, and songs and auras count only for what they give this character. Area buffs are used only when its own share is worth the cast. Protection given in advance (Protection from Evil, Freedom of Movement) counts as a buff. Healing, removing conditions, freeing a controlled or frightened ally and weakening enemies are still allowed." },
                { Language.Korean, "켬: 자기 자신만 강화합니다. 다른 아군에게 강화 주문, 능력, 스크롤, 마법봉, 물약을 쓰지 않으며, 노래와 오라는 이 캐릭터 자신에게 주는 효과만 계산합니다. 광역 강화는 자신의 몫만으로 가치가 있을 때만 사용합니다. 미리 걸어 두는 보호 효과(악으로부터의 보호, 이동의 자유)도 강화로 취급합니다. 치유, 상태 이상 제거, 지배되거나 공포에 빠진 아군의 해방, 적 약화는 그대로 사용합니다." }
            },

            ["MountUpOutsideFights"] = new() { { Language.English, "Mount Up Outside Fights" }, { Language.Korean, "전투 밖에서 자동으로 탑승" } },
            ["MountUpOutsideFightsDesc"] = new() {
                { Language.English, "On: this character gets on its own animal companion outside fights once the party stands still, wherever the game allows riding. It never replaces an order, and stays on foot after you dismount it until you mount it again or enter another area." },
                { Language.Korean, "켬: 전투 밖에서 파티가 멈춰 있으면 게임이 탑승을 허용하는 곳에서 이 캐릭터가 자신의 동물 동료에 올라탑니다. 내린 명령을 대신하지 않으며, 플레이어가 직접 내리게 하면 다시 태우거나 다른 지역에 들어갈 때까지 걸어 다닙니다." }
            },

            // ★ v0.5.0 audit (UI-02): localized patch status & UI error strings.
            ["PatchStatus_Pending"] = new() { { Language.English, "Pending" }, { Language.Korean, "대기 중" } },
            ["PatchStatus_Success"] = new() { { Language.English, "OK" }, { Language.Korean, "성공" } },
            ["PatchStatus_MissingTickBrain"] = new() { { Language.English, "Failed: TickBrain method not found" }, { Language.Korean, "실패: TickBrain 메서드 없음" } },
            ["PatchStatus_MissingPrefix"] = new() { { Language.English, "Failed: Prefix method not found" }, { Language.Korean, "실패: Prefix 메서드 없음" } },
            ["PatchStatus_Failed"] = new() { { Language.English, "Failed: {0}" }, { Language.Korean, "실패: {0}" } },
            ["UIError"] = new() { { Language.English, "UI Error: {0}" }, { Language.Korean, "UI 오류: {0}" } },
        };

        // ★ v0.8.0 localization: the game's own languages besides English (Korean stays in the table above).
        private static readonly Dictionary<Language, Dictionary<string, string>> Tables = new()
        {
            [Language.Russian] = Russian,
            [Language.German] = German,
            [Language.French] = French,
            [Language.Chinese] = Chinese,
            [Language.Spanish] = Spanish,
            [Language.Portuguese] = Portuguese,
            [Language.Italian] = Italian,
            [Language.Japanese] = Japanese,
        };

        public static bool HasAllLanguages(out string missing)
        {
            foreach (var kv in Strings)
            {
                if (!kv.Value.ContainsKey(Language.English)) { missing = kv.Key + " (English)"; return false; }
                if (!kv.Value.ContainsKey(Language.Korean)) { missing = kv.Key + " (Korean)"; return false; }
                foreach (var t in Tables)
                {
                    if (!t.Value.TryGetValue(kv.Key, out var text)) { missing = kv.Key + " (" + t.Key + ")"; return false; }
                    // A format placeholder lost or added in a translation would break string.Format at run time.
                    for (int i = 0; i < 3; i++)
                    {
                        string slot = "{" + i + "}";
                        if (kv.Value[Language.English].Contains(slot) != text.Contains(slot))
                        { missing = kv.Key + " (" + t.Key + ", placeholder " + slot + ")"; return false; }
                    }
                }
            }
            foreach (var t in Tables)
                foreach (var key in t.Value.Keys)
                    if (!Strings.ContainsKey(key)) { missing = key + " (" + t.Key + ", unknown key)"; return false; }
            missing = null;
            return true;
        }

        public static string Get(string key)
        {
            if (Tables.TryGetValue(CurrentLanguage, out var table) && table.TryGetValue(key, out var translated))
                return translated;
            if (Strings.TryGetValue(key, out var translations))
            {
                if (translations.TryGetValue(CurrentLanguage, out var text))
                    return text;
                if (translations.TryGetValue(Language.English, out var fallback))
                    return fallback;
            }
            return key;
        }

        /// <summary>★ v0.8.0: each language's name in its own script, for the language buttons.</summary>
        public static string NativeName(Language lang) => lang switch
        {
            Language.Korean => "한국어",
            Language.Russian => "Русский",
            Language.German => "Deutsch",
            Language.French => "Français",
            Language.Chinese => "简体中文",
            Language.Spanish => "Español",
            Language.Portuguese => "Português (BR)",
            Language.Italian => "Italiano",
            Language.Japanese => "日本語",
            _ => "English",
        };

        /// <summary>★ v0.8.0: the panel language matching a game locale name (enGB, ruRU, ...); English otherwise.</summary>
        public static Language FromGameLocale(string locale) => locale switch
        {
            "ruRU" => Language.Russian,
            "deDE" => Language.German,
            "frFR" => Language.French,
            "zhCN" => Language.Chinese,
            "esES" => Language.Spanish,
            "ptBR" => Language.Portuguese,
            "itIT" => Language.Italian,
            // The Japanese fan translation adds locale number 9 (its LocaleIntegration.JapaneseSystem), which has no
            // name in the game's enum, so ToString() gives "9".
            "jaJP" or "9" => Language.Japanese,
            _ => Language.English,
        };

        public static string GetRangeName(RangePreference range) => Get($"Range_{range}");
        public static string GetSpellPolicyName(SpellResourcePolicy policy) => Get($"SpellPolicy_{policy}");
        public static string GetSpellPolicyDescription(SpellResourcePolicy policy) => Get($"SpellPolicyDesc_{policy}");
        public static string GetRangeDescription(RangePreference range) => Get($"RangeDesc_{range}");

        // v0.2.3: AI Role localization
        public static string GetRoleName(AIRole role) => Get($"Role_{role}");
        public static string GetRoleDescription(AIRole role) => Get($"RoleDesc_{role}");
    }

    /// <summary>
    /// 거리 선호도
    /// </summary>

    /// <summary>★ v0.3.7: how a caster spends spell slots on offensive spells (orthogonal to role and range).</summary>
    public enum SpellResourcePolicy
    {
        Standard = 0,
        // Persisted numeric AND textual settings must keep working. The UI calls this Conservative.
        Progressive = 1,
        Aggressive = 2
    }


    /// <summary>
    /// 개별 캐릭터 설정
    /// </summary>
    public class CharacterSettings
    {
        public string CharacterId { get; set; } = "";
        public string CharacterName { get; set; } = "";
        public bool EnableCustomAI { get; set; } = true;
        public RangePreference RangePreference { get; set; } = RangePreference.Mixed;
        /// <summary>★ pure-mage: opt-in casting discipline, active only with the Ranged preference.</summary>
        public bool PureMage { get; set; } = false;
        public AIRole Role { get; set; } = AIRole.DPS;
        /// <summary>
        /// ★ v0.3.70 features review (issue #115): made this session and not yet given the role and range its build suggests
        /// (Settings/SuggestedSettings.cs). False for every entry of an older settings file, so saved choices are kept.
        /// </summary>
        public bool SuggestionPending { get; set; } = false;

        // 전투 행동
        public int HealAtHPPercent { get; set; } = 30;
        /// <summary>★ v0.3.7: default Standard, so existing settings files behave exactly as before.</summary>
        public SpellResourcePolicy SpellPolicy { get; set; } = SpellResourcePolicy.Standard;
        /// <summary>★ v0.7.0: restrict offensive spellbook casts (including cantrips) to Magic Fusion spells only.</summary>
        public bool MagicFusionOnly { get; set; } = false;
        public bool AvoidFriendlyFire { get; set; } = true;
        /// <summary>★ v1.0.3 review2 (author request): restores hit points to nobody but itself (Tactics/TacticalEngine.AllyHealing.cs).</summary>
        public bool NoAllyHealing { get; set; } = false;
        /// <summary>★ v1.0.6 review2 (player request): buffs nobody but itself (Tactics/TacticalEngine.AllyBuffing.cs).</summary>
        public bool NoAllyBuffing { get; set; } = false;
        /// <summary>★ v1.0.3 review4 (feedback brief 2): gets back on its own mount outside fights (GameInterface/MountKeeper.cs).</summary>
        public bool MountUpOutsideFights { get; set; } = false;

        /// <summary>
        /// ★ user-ability-blacklist: abilities and toggles AI Control must not start for this character, on top of the
        /// shared list (<see cref="ModSettings.SharedBlockedAbilities"/>). Empty by default; older files have none.
        /// </summary>
        public List<AbilityBlockEntry> BlockedAbilities { get; set; } = new List<AbilityBlockEntry>();
    }

    /// <summary>
    /// 전역 모드 설정
    /// </summary>
    public class ModSettings
    {
        public static ModSettings Instance { get; private set; }
        private static UnityModManager.ModEntry _modEntry;

        // 로깅
        // ★ v0.2.119: off by default - verbose logging writes several lines per frame in turn-based mode
        public bool EnableDebugLogging { get; set; } = false;
        public Language UILanguage { get; set; } = Language.English;
        /// <summary>★ v0.8.0: a first install takes the game's language once the game has set it (never saved;
        /// a saved choice is never changed).</summary>
        [JsonIgnore] public bool LanguageFromGamePending { get; set; }

        // 유닛 제어 설정
        public bool ControlMainCharacter { get; set; } = false;
        public bool ControlCompanions { get; set; } = true;
        /// <summary>
        /// ★ summon control: AI Control also drives the summoned creatures of the characters it drives (in combat, the
        /// tactical engine). ★ v0.3.70 features review (author decision): on by default. A settings file from before is
        /// switched on once (<see cref="SummonControlDefaultApplied"/>); switched off afterwards, it stays off.
        /// </summary>
        public bool ControlSummons { get; set; } = true;
        /// <summary>★ v0.3.70 features review: the one-time switch of summon control to its new default has been made.</summary>
        public bool SummonControlDefaultApplied { get; set; } = true;

        // 전투 모드 설정
        public bool EnableInTurnBased { get; set; } = true;
        public bool EnableInRealTime { get; set; } = true;
        public float RealTimeDecisionInterval { get; set; } = SettingsSanitizer.DefaultDecisionInterval;

        // ★ v0.3.0: 소모품 (퀵슬롯 아이템) 사용 설정
        public bool UseConsumables { get; set; } = true;
        public bool UsePotions { get; set; } = true;
        public bool UseScrollsAndWands { get; set; } = true;
        public bool UseThrownItems { get; set; } = true;
        public int PotionHealThresholdPercent { get; set; } = SettingsSanitizer.DefaultPotionHealPercent;
        public bool UseResurrectionItems { get; set; } = false;
        /// <summary>★ v0.3.13: lift the game's "animal companions cannot use items in combat" rule (GameInterface/PetItemsPatch).</summary>
        public bool PetsUseItems { get; set; } = true;

        /// <summary>★ v0.3.7: Progressive casters may use higher spell levels on enemies the game marks as bosses.</summary>
        public bool ProgressiveBossBypass { get; set; } = true;

        /// <summary>
        /// ★ v0.3.19: one owner for activatable abilities (toggles). On: the AI switches the ones it can value -
        /// performances, Rage and spirits (AA-2), attack modes and Mobility (AA-3) - and puts back after the fight what it
        /// switched. Off: the AI switches no toggle at all, on or off, in or out of combat: they are the player's, or another
        /// mod's (Buff It 2 The Limit sets IsOn itself, at combat start, after a round limit and when combat ends). The AI
        /// still sees what is on. Replaces AiStartsToggles and AiSwitchesCombatModes (read once to migrate, see Load).
        /// </summary>
        public bool AiManagesToggles { get; set; } = true;

        /// <summary>★ v0.3.18 (AA-2), legacy since 0.3.19: read only to migrate to <see cref="AiManagesToggles"/>.</summary>
        public bool AiStartsToggles { get; set; } = true;
        // ★ v0.5.0 audit (UI-02): keep deserializing older files for v0.3.19 migration, but stop re-serializing retired keys.
        public bool ShouldSerializeAiStartsToggles() => false;

        /// <summary>★ v0.3.18 (AA-3), legacy since 0.3.19: read only to migrate to <see cref="AiManagesToggles"/>.</summary>
        public bool AiSwitchesCombatModes { get; set; } = true;
        public bool ShouldSerializeAiSwitchesCombatModes() => false;

        /// <summary>
        /// ★ v0.3.19: after a fight (and while out of combat in real time) AI-controlled characters cast their missing
        /// long-lasting self buffs (RealTimeController.ApplyPermanentBuffsOutOfCombat). Off for players whose buffing is
        /// done by hand or by a buff mod (Buff It 2 The Limit), which may have planned those spell slots. ★ v1.0.8 (author
        /// request): off by default; a settings file from before is switched off once (<see cref="V108DefaultsApplied"/>).
        /// </summary>
        public bool AiRecastsSelfBuffs { get; set; }
        /// <summary>★ v1.0.8 (author request): the one-time change of older files to the defaults of this version has been made.</summary>
        public bool V108DefaultsApplied { get; set; } = true;

        /// <summary>★ v0.8.0: after combat ends, AI-controlled party members with Dismiss Area Effect / Dismiss Infusion
        /// automatically end their own lingering harmful or difficult areas. ★ v0.8.0 review2 (author request): on by
        /// default; a settings file from before is switched on once (<see cref="AfterCombatDismissDefaultApplied"/>).</summary>
        public bool AutoDismissPartyHazardsAfterCombat { get; set; } = true;
        /// <summary>★ v0.8.0 review2: the one-time switch of after-combat dismissal to its new default has been made.</summary>
        public bool AfterCombatDismissDefaultApplied { get; set; } = true;

        /// <summary>
        /// ★ v0.8.0 review2 (author request): AI companions may cast Dismiss Area Effect / Dismiss Infusion during a fight, on
        /// their own area that hurts the party or blocks its melee, when that beats the turn's other actions
        /// (TacticalEngine.EvaluateAreaDismiss). Before, in-combat dismissal ran whatever this panel said. ★ v1.0.0 (author
        /// request): on by default; a settings file from before is switched on once (<see cref="InCombatDismissDefaultApplied"/>).
        /// </summary>
        public bool DismissPartyHazardsInCombat { get; set; } = true;
        /// <summary>★ v1.0.0: the one-time switch of in-combat dismissal to its new default has been made.</summary>
        public bool InCombatDismissDefaultApplied { get; set; } = true;

        /// <summary>★ v0.3.19: a toggle the player clicks during a fight is left as they set it until the fight ends.</summary>
        public bool RespectPlayerToggles { get; set; } = true;

        /// <summary>
        /// ★ v1.0.6 review2 (player request): a lasting toggle that costs nothing (an unlimited song or rage) stays on after the
        /// fight (TacticalEngine.UnlimitedToggles.cs). On by default, also for a file from before it existed.
        /// </summary>
        public bool KeepUnlimitedToggles { get; set; } = true;

        /// <summary>
        /// ★ v0.3.20 (audit INT-001): the player's own walk orders (real time and out of combat) are steered around traps the
        /// party has spotted (GameInterface/TrapAvoidancePatch). It was always on, with no switch. ★ v1.0.8 (author
        /// request): off by default, as above. Turn-based moves are never changed.
        /// </summary>
        public bool SteerPlayerWalksAroundTraps { get; set; }

        /// <summary>
        /// ★ v0.3.21: real time with the Wrath Tactics mod - an idle companion that has Wrath Tactics rules is offered to
        /// Wrath Tactics first and AI Control decides once it gave no command (Tactics/WrathHandoff). Does nothing
        /// without Wrath Tactics; turn-based is never affected.
        /// </summary>
        public bool WrathTacticsFirst { get; set; } = true;

        // 캐릭터별 설정
        public Dictionary<string, CharacterSettings> CharacterSettings { get; set; } = new();

        /// <summary>
        /// ★ user-ability-blacklist (docs/TASK_USER_ABILITY_BLACKLIST.md): abilities and toggles AI Control must not start
        /// for any character it controls. A character's own list adds to it and cannot lift it. Saved in the mod folder,
        /// so it applies in every campaign. Empty by default.
        /// </summary>
        public List<AbilityBlockEntry> SharedBlockedAbilities { get; set; } = new List<AbilityBlockEntry>();

        /// <summary>★ user-ability-blacklist: counts list edits (and loads), so the compiled lookup sets know they are out
        /// of date (Tactics/UserAbilityPolicy). Not saved (internal).</summary>
        internal int BlocklistEdits => _blocklistEdits;
        private int _blocklistEdits;

        /// <summary>
        /// ★ user-ability-blacklist: every list made valid after loading (Settings/AbilityBlocklist.Normalize): missing lists
        /// become empty, malformed GUIDs are left out and logged, duplicates merged. Entries the game cannot find stay.
        /// </summary>
        internal void NormalizeBlocklists()
        {
            var rejected = new List<string>();
            SharedBlockedAbilities = AbilityBlocklist.Normalize(SharedBlockedAbilities, rejected);
            if (CharacterSettings == null) CharacterSettings = new Dictionary<string, CharacterSettings>();
            foreach (var character in CharacterSettings.Values)
                if (character != null) character.BlockedAbilities = AbilityBlocklist.Normalize(character.BlockedAbilities, rejected);
            if (rejected.Count > 0)
                Main.Log($"[Blocklist] {rejected.Count} entr{(rejected.Count == 1 ? "y" : "ies")} without a valid blueprint GUID ignored: " +
                         string.Join(", ", rejected));
            _blocklistEdits++;
        }

        /// <summary>
        /// ★ user-ability-blacklist: blocks or unblocks one ability or toggle on the shared list or a character's list, and
        /// saves once when something changed. Returns whether the list changed.
        /// </summary>
        public bool SetBlocked(bool shared, string characterId, string characterName, string guid, string name, string kind, bool blocked)
        {
            List<AbilityBlockEntry> list;
            if (shared)
            {
                if (SharedBlockedAbilities == null) SharedBlockedAbilities = new List<AbilityBlockEntry>();
                list = SharedBlockedAbilities;
            }
            else
            {
                if (string.IsNullOrEmpty(characterId)) return false;
                var character = GetOrCreateSettings(characterId, characterName);
                if (character.BlockedAbilities == null) character.BlockedAbilities = new List<AbilityBlockEntry>();
                list = character.BlockedAbilities;
            }
            bool changed = blocked ? AbilityBlocklist.Add(list, guid, name, kind) : AbilityBlocklist.Remove(list, guid);
            if (!changed) return false;
            _blocklistEdits++;
            Save();
            Main.Log($"[Blocklist] {(blocked ? "blocked" : "unblocked")} {(string.IsNullOrEmpty(name) ? guid : name)} " +
                     (shared ? "for every character" : $"for {characterName ?? characterId}"));
            return true;
        }

        /// <summary>
        /// ★ summon control: the character's row when it has one - read only, nothing is created. For checks about a
        /// unit that must not get a row of its own (a summon's summoner is looked up, a summon never is).
        /// </summary>
        public CharacterSettings PeekSettings(string characterId) =>
            !string.IsNullOrEmpty(characterId) && CharacterSettings != null &&
            CharacterSettings.TryGetValue(characterId, out var settings) ? settings : null;

        /// <summary>
        /// ★ v0.5.0 audit (UI-01): clamp numeric bounds, discard null CharacterSettings rows, and normalize blocklists
        /// after deserializing settings.json so hand-edited or corrupted values cannot produce NaN/negative intervals or
        /// NullReferenceException on lookup.
        /// </summary>
        public void Sanitize()
        {
            RealTimeDecisionInterval = SettingsSanitizer.ClampDecisionInterval(RealTimeDecisionInterval);
            PotionHealThresholdPercent = SettingsSanitizer.ClampPotionHealThreshold(PotionHealThresholdPercent);
            // ★ v0.8.0: a language number this version does not know (a newer file) falls back to English.
            if (!Enum.IsDefined(typeof(Language), UILanguage)) UILanguage = Language.English;

            if (CharacterSettings == null)
            {
                CharacterSettings = new Dictionary<string, CharacterSettings>();
            }
            else
            {
                List<string> nullKeys = null;
                foreach (var kv in CharacterSettings)
                {
                    if (kv.Value == null)
                    {
                        if (nullKeys == null) nullKeys = new List<string>();
                        nullKeys.Add(kv.Key);
                        continue;
                    }
                    if (string.IsNullOrEmpty(kv.Value.CharacterId)) kv.Value.CharacterId = kv.Key;
                    kv.Value.HealAtHPPercent = SettingsSanitizer.ClampHealAtHpPercent(kv.Value.HealAtHPPercent);
                    kv.Value.Role = SettingsSanitizer.SanitizeRole(kv.Value.Role);
                }
                if (nullKeys != null)
                {
                    foreach (var k in nullKeys) CharacterSettings.Remove(k);
                    Main.Log($"[Settings] Removed {nullKeys.Count} null character settings entr{(nullKeys.Count == 1 ? "y" : "ies")}");
                }
            }

            NormalizeBlocklists();   // ★ user-ability-blacklist
        }

        /// <summary>
        /// 캐릭터 설정 가져오기 (없으면 생성)
        /// </summary>
        public CharacterSettings GetOrCreateSettings(string characterId, string characterName = null)
        {
            if (string.IsNullOrEmpty(characterId))
                return new CharacterSettings();

            // ★ v0.5.0 audit (UI-01): hand-edited JSON can set CharacterSettings or an individual row to null.
            if (CharacterSettings == null)
                CharacterSettings = new Dictionary<string, CharacterSettings>();

            if (!CharacterSettings.TryGetValue(characterId, out var settings) || settings == null)
            {
                settings = new CharacterSettings
                {
                    CharacterId = characterId,
                    CharacterName = characterName ?? characterId,
                    EnableCustomAI = true,
                    RangePreference = RangePreference.Mixed,
                    SuggestionPending = true   // ★ issue #115: role and range from its build at first sight
                };
                CharacterSettings[characterId] = settings;
            }

            if (!string.IsNullOrEmpty(characterName))
                settings.CharacterName = characterName;

            return settings;
        }

        #region Save/Load

        private static string GetSettingsPath()
        {
            return Path.Combine(_modEntry.Path, "settings.json");
        }

        /// <summary>
        /// ★ v1.0.0 RC (M5.1): a settings file's text as this version reads it - the file's own choices, the one-time
        /// changes of defaults for a file saved before them, then the bounds (Sanitize). Null for text that holds no
        /// settings. <see cref="Load"/> reads the file through this, and the release audit reads files of older versions.
        /// </summary>
        public static ModSettings FromJson(string json)
        {
            var settings = JsonConvert.DeserializeObject<ModSettings>(json);
            if (settings == null) return null;
            // ★ v0.3.19: the toggle settings became one. A file from before keeps the user's choice: the AI
            // manages toggles only if both old switches were on (one switched off = the user wanted control).
            try
            {
                if (json.IndexOf("\"" + nameof(AiManagesToggles) + "\"", StringComparison.Ordinal) < 0)
                    settings.AiManagesToggles = settings.AiStartsToggles && settings.AiSwitchesCombatModes;
            }
            catch { }
            // ★ v0.3.70 features review (author decision): summon control is on by default now. It was an
            // experimental opt-in, saved off in every older file; such a file is switched on once.
            try
            {
                if (SettingsSanitizer.SavedBefore(json, nameof(SummonControlDefaultApplied)))
                {
                    settings.ControlSummons = true;
                    settings.SummonControlDefaultApplied = true;
                    Main.Log("Settings: summon control is on by default from this version (it can be switched off in the panel)");
                }
            }
            catch { }
            // ★ v0.8.0 review2 (author request): after-combat dismissal is on by default now. A file from
            // before saved it off (the old default); such a file is switched on once.
            try
            {
                if (SettingsSanitizer.SavedBefore(json, nameof(AfterCombatDismissDefaultApplied)))
                {
                    settings.AutoDismissPartyHazardsAfterCombat = true;
                    settings.AfterCombatDismissDefaultApplied = true;
                    Main.Log("Settings: after-combat dismissal of the party's lingering areas is on by default from this version (it can be switched off in the panel)");
                }
            }
            catch { }
            // ★ v1.0.0 (author request): in-combat dismissal is on by default now. A file from before saved it off
            // (the old default); such a file is switched on once.
            try
            {
                if (SettingsSanitizer.SavedBefore(json, nameof(InCombatDismissDefaultApplied)))
                {
                    settings.DismissPartyHazardsInCombat = true;
                    settings.InCombatDismissDefaultApplied = true;
                    Main.Log("Settings: in-combat dismissal of the party's own areas is on by default from this version (it can be switched off in the panel)");
                }
            }
            catch { }
            // ★ v1.0.8 (author request): new defaults - no recasting of long self buffs after fights, no steering of the player's own
            // walks, healing potions below 60 % and a shorter decision interval. Applied to a file from before once; a number
            // the player had moved off its old default stays.
            try
            {
                if (SettingsSanitizer.SavedBefore(json, nameof(V108DefaultsApplied)))
                {
                    settings.AiRecastsSelfBuffs = false;
                    settings.SteerPlayerWalksAroundTraps = false;
                    settings.PotionHealThresholdPercent = SettingsSanitizer.NewPotionDefault(settings.PotionHealThresholdPercent);
                    settings.RealTimeDecisionInterval = SettingsSanitizer.NewIntervalDefault(settings.RealTimeDecisionInterval);
                    settings.V108DefaultsApplied = true;
                    Main.Log("Settings: new defaults from this version - recasting long self buffs after fights and steering your own walks around " +
                             $"traps are off, healing potions below {settings.PotionHealThresholdPercent} %, decision interval " +
                             $"{settings.RealTimeDecisionInterval:0.0} s (all can be changed in the panel)");
                }
            }
            catch { }
            settings.Sanitize();   // ★ v0.5.0 audit (UI-01): bounds + null rows + blocklists
            return settings;
        }

        public static void Load(UnityModManager.ModEntry modEntry)
        {
            _modEntry = modEntry;
            try
            {
                string path = GetSettingsPath();
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path);
                    var settings = FromJson(json);
                    if (settings != null)
                    {
                        Instance = settings;
                        Main.Log("Settings loaded successfully");
                    }
                    else
                    {
                        Instance = new ModSettings();
                    }
                }
                else
                {
                    Main.Log("Settings file not found, creating default");
                    Instance = new ModSettings { LanguageFromGamePending = true };
                    Save();
                }
            }
            catch (Exception ex)
            {
                Main.Error($"Failed to load settings: {ex.Message}");
                BackUpUnreadableSettings();
                Instance = new ModSettings();
            }
        }

        /// <summary>
        /// ★ v0.3.12: the next Save overwrites settings.json with defaults; keep the unreadable file so per-character
        /// settings can be recovered by hand (settings.json.unreadable-yyyyMMdd-HHmmss).
        /// </summary>
        private static void BackUpUnreadableSettings()
        {
            try
            {
                string path = GetSettingsPath();
                if (!File.Exists(path)) return;
                string backup = $"{path}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}";
                File.Copy(path, backup, overwrite: false);
                Main.Error($"Unreadable settings kept as {Path.GetFileName(backup)}; defaults are used");
            }
            catch (Exception ex)
            {
                Main.Error($"Could not back up unreadable settings: {ex.Message}");
            }
        }

        public static void Save()
        {
            if (Instance == null || _modEntry == null) return;

            try
            {
                string path = GetSettingsPath();
                // Bind only to overloads that the game's own Newtonsoft.Json build (8.0.0.0, Owlcat) provably
                // exposes: Assembly-CSharp itself calls SerializeObject(object, Formatting, JsonSerializerSettings).
                string json = JsonConvert.SerializeObject(Instance, Formatting.Indented, new JsonSerializerSettings());
                // ★ v0.5.0 audit (UI-01): atomic temp-file write + replace so crashes cannot truncate settings.json.
                SettingsSanitizer.WriteAtomicText(path, json);
                Main.Verbose("Settings saved");
            }
            catch (Exception ex)
            {
                Main.Error($"Failed to save settings: {ex.Message}");
            }
        }

        #endregion
    }
}
