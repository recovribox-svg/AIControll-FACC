// ★ v0.2.39: 버프 효과 분석 시스템
// BlueprintBuff의 Components를 파싱하여 실제 전투 가치 결정
using System;
using System.Collections.Generic;
using System.Reflection;
using Kingmaker.Blueprints;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.EntitySystem.Stats;
using UnityEngine;

namespace CompanionAI_Pathfinder.Analysis
{
    #region Enums

    /// <summary>
    /// ★ v0.2.39: 버프 효과 카테고리
    /// 버프가 제공하는 실제 전투 효과를 분류
    /// </summary>
    [Flags]
    public enum BuffEffectCategory
    {
        None = 0,

        // === 높은 전투 가치 (1.0) ===
        /// <summary>AC 보너스 (방어력)</summary>
        ACBonus = 1 << 0,
        /// <summary>공격 보너스 (명중률)</summary>
        AttackBonus = 1 << 1,
        /// <summary>데미지 보너스</summary>
        DamageBonus = 1 << 2,
        /// <summary>내성 보너스 (Will/Fort/Reflex)</summary>
        SaveBonus = 1 << 3,

        // === 좋은 전투 가치 (0.8) ===
        /// <summary>능력치 보너스 (STR/DEX/CON 등)</summary>
        StatBonus = 1 << 4,

        // === 중간 전투 가치 (0.6~0.7) ===
        /// <summary>임시 HP</summary>
        TempHP = 1 << 5,
        /// <summary>데미지 저항/면역</summary>
        DamageResistance = 1 << 6,
        /// <summary>주문 저항</summary>
        SpellResistance = 1 << 7,
        /// <summary>은폐/강화</summary>
        Concealment = 1 << 8,

        // === 낮은 전투 가치 (0.4) ===
        /// <summary>재생/빠른 치유</summary>
        FastHealing = 1 << 9,
        /// <summary>이동 속도 보너스</summary>
        SpeedBonus = 1 << 10,

        // === 최소 전투 가치 (0.1) ===
        /// <summary>스킬 보너스 (전투 무관)</summary>
        SkillBonus = 1 << 11,

        // === 유틸리티 (0.05) ===
        /// <summary>비전투 효과 (빛, 감지 등)</summary>
        Utility = 1 << 12,

        // === 복합 그룹 ===
        /// <summary>핵심 전투 효과</summary>
        CoreCombat = ACBonus | AttackBonus | DamageBonus | SaveBonus,
        /// <summary>방어 효과</summary>
        Defensive = ACBonus | DamageResistance | SpellResistance | Concealment | TempHP,
        /// <summary>공격 효과</summary>
        Offensive = AttackBonus | DamageBonus,
    }

    #endregion

    #region Analysis Result

    /// <summary>
    /// ★ v0.2.39: 버프 효과 분석 결과
    /// </summary>
    public class BuffEffectAnalysis
    {
        /// <summary>버프 GUID</summary>
        public string BuffGuid { get; set; } = "";

        /// <summary>버프 이름 (디버깅용)</summary>
        public string BuffName { get; set; } = "";

        /// <summary>검출된 효과 카테고리</summary>
        public BuffEffectCategory Categories { get; set; } = BuffEffectCategory.None;

        /// <summary>전투 가치 (0.05 ~ 1.0)</summary>
        public float CombatValue { get; set; } = 0.05f;

        /// <summary>검출된 컴포넌트 목록 (디버깅용)</summary>
        public List<string> DetectedComponents { get; } = new List<string>();

        /// <summary>★ v0.3.18 (test10): every effect it is valued for is a Strength bonus (Enlarge Person, Bull's
        /// Strength): worth little to a recipient that fights at range.</summary>
        public bool StrengthOnly { get; set; }
        /// <summary>★ v0.3.18 (test11): it also lowers Dexterity (Enlarge Person's -2): an archer loses to-hit.</summary>
        public bool DexterityPenalty { get; set; }
        internal int StrengthParts;
        /// <summary>★ v0.3.19 (test8): every effect it is valued for makes the recipient's spells stronger (caster level,
        /// DCs): nothing for a recipient that casts no spells.</summary>
        public bool SpellcastingOnly { get; set; }
        internal int SpellcastingParts;

        /// <summary>핵심 전투 효과 보유 여부</summary>
        public bool HasCoreCombatEffect => (Categories & BuffEffectCategory.CoreCombat) != 0;

        /// <summary>방어 효과 보유 여부</summary>
        public bool HasDefensiveEffect => (Categories & BuffEffectCategory.Defensive) != 0;

        /// <summary>공격 효과 보유 여부</summary>
        public bool HasOffensiveEffect => (Categories & BuffEffectCategory.Offensive) != 0;

        /// <summary>★ v0.3.2: at least one component was recognised (the value is grounded, not a default).</summary>
        public bool Recognized { get; set; }

        /// <summary>★ v0.3.2: has components, none of which are recognised (effect unknown, not "known useless").</summary>
        public bool OnlyUnrecognized { get; set; }

        /// <summary>유틸리티 전용 버프 여부</summary>
        public bool IsUtilityOnly => Categories == BuffEffectCategory.Utility ||
                                      Categories == BuffEffectCategory.SkillBonus ||
                                      Categories == BuffEffectCategory.None;

        public override string ToString()
        {
            return $"[{BuffName}] Combat={CombatValue:F2}, Categories={Categories}, " +
                   $"Components=[{string.Join(", ", DetectedComponents)}]";
        }
    }

    #endregion

    /// <summary>
    /// ★ v0.2.39: 버프 효과 분석기
    /// BlueprintBuff의 ComponentsArray를 파싱하여 실제 전투 가치 결정
    /// </summary>
    public static class BuffEffectAnalyzer
    {
        #region Cache

        /// <summary>GUID 기반 분석 결과 캐시</summary>
        private static readonly Dictionary<string, BuffEffectAnalysis> _cache
            = new Dictionary<string, BuffEffectAnalysis>();

        /// <summary>캐시 클리어</summary>
        public static void ClearCache()
        {
            _cache.Clear();
            Main.Log("[BuffEffectAnalyzer] Cache cleared");
        }

        #endregion

        #region Public API

        /// <summary>
        /// 버프 효과 분석 (캐시 사용)
        /// </summary>
        public static BuffEffectAnalysis Analyze(BlueprintBuff buff)
        {
            if (buff == null)
            {
                return new BuffEffectAnalysis
                {
                    BuffName = "null",
                    CombatValue = 0.05f,
                    Categories = BuffEffectCategory.Utility
                };
            }

            string guid = buff.AssetGuid.ToString();

            // 캐시 확인
            if (_cache.TryGetValue(guid, out var cached))
                return cached;

            // 캐시 미스: 새로 분석
            var result = AnalyzeInternal(buff);
            _cache[guid] = result;

            Main.Verbose($"[BuffEffectAnalyzer] {result}");

            return result;
        }

        /// <summary>
        /// 버프의 전투 가치만 빠르게 조회 (0.05 ~ 1.0)
        /// </summary>
        public static float GetCombatValue(BlueprintBuff buff)
        {
            return Analyze(buff).CombatValue;
        }

        #endregion

        #region Internal Analysis

        /// <summary>
        /// 실제 분석 수행
        /// </summary>
        private static BuffEffectAnalysis AnalyzeInternal(BlueprintBuff buff)
        {
            var result = new BuffEffectAnalysis
            {
                BuffGuid = buff.AssetGuid.ToString(),
                BuffName = buff.Name ?? buff.name ?? "Unknown",
                Categories = BuffEffectCategory.None,
                CombatValue = 0.05f  // 기본값: 유틸리티
            };

            try
            {
                // ComponentsArray 분석
                var components = buff.ComponentsArray;
                if (components == null || components.Length == 0)
                {
                    result.Categories = BuffEffectCategory.Utility;
                    result.DetectedComponents.Add("NoComponents");
                    return result;
                }

                float maxCombatValue = 0f;
                int unrecognized = 0, meta = 0, valued = 0;

                foreach (var component in components)
                {
                    if (component == null) continue;

                    int before = result.DetectedComponents.Count;
                    float componentValue = AnalyzeComponent(component, result);
                    maxCombatValue = Mathf.Max(maxCombatValue, componentValue);
                    if (componentValue > 0f) valued++;
                    if (result.DetectedComponents.Count == before)
                    {
                        // ★ v0.3.2: keep the names of components we do not know, for the log.
                        if (IsMetaComponent(component.GetType().Name)) meta++;
                        else { unrecognized++; result.DetectedComponents.Add("?" + component.GetType().Name); }
                    }
                }

                result.Recognized = maxCombatValue > 0f;
                result.StrengthOnly = result.StrengthParts > 0 && result.StrengthParts == valued;
                result.SpellcastingOnly = result.SpellcastingParts > 0 && result.SpellcastingParts == valued;
                result.OnlyUnrecognized = !result.Recognized && unrecognized > 0;

                // 최종 전투 가치 결정
                if (maxCombatValue > 0f)
                {
                    result.CombatValue = maxCombatValue;
                }
                else
                {
                    // 인식된 컴포넌트가 없으면 유틸리티
                    result.Categories = BuffEffectCategory.Utility;
                    result.CombatValue = 0.05f;
                }
            }
            catch (Exception ex)
            {
                Main.Error($"[BuffEffectAnalyzer] Analyze error for {buff.Name}: {ex.Message}");
                result.Categories = BuffEffectCategory.Utility;
                result.CombatValue = 0.3f;  // 에러 시 중간값
            }

            return result;
        }

        /// <summary>
        /// 개별 컴포넌트 분석
        /// </summary>
        private static float AnalyzeComponent(BlueprintComponent component, BuffEffectAnalysis result)
        {
            if (component == null) return 0f;

            string typeName = component.GetType().Name;

            // ★ v0.3.2: immunity to a movement nuisance (difficult terrain: Feather Step) is not a combat effect.
            if (component is Kingmaker.UnitLogic.FactLogic.AddConditionImmunity immunity &&
                immunity.Condition == Kingmaker.UnitLogic.UnitCondition.DifficultTerrain)
            {
                result.Categories |= BuffEffectCategory.Utility;
                result.DetectedComponents.Add("Immunity(DifficultTerrain)=Utility");
                return 0.1f;
            }

            // ★ v0.3.19 (test8): a buff that only grants other facts (Searing Flesh: AddFacts of its effect feature) does
            // what they do: read them, two levels deep at most.
            if (component is Kingmaker.UnitLogic.FactLogic.AddFacts addFacts)
                return AnalyzeAddedFacts(addFacts, result);
            // ★ v0.3.19 (test11): a buff that puts another buff on its owner when it starts (AddFactContextActions /
            // AddBuffActions, Activated): Haste's HasteBuff only switches on HasteBuffEffect (extra attack, +1 attack,
            // +1 dodge AC and Reflex), so Haste read as "effect unknown" (Spells/Level3/HasteBuff).
            if (component is Kingmaker.UnitLogic.Mechanics.Components.AddFactContextActions contextActions)
            {
                var children = ChildBuffs(contextActions);
                if (children.Count > 0) return AnalyzeChildBuffs(children, result);
            }

            switch (typeName)
            {
                // ★ v0.3.19 (test8): the recipient's spells get stronger - caster level or save DCs (Arcane Reservoir,
                // mythic abilities, bloodline powers). Worth something only to a caster (SpellcastingOnly).
                case "AddCasterLevelForAbility":
                case "AddCasterLevelForSpellbook":
                case "IncreaseCasterLevel":
                case "IncreaseSpellDescriptorCasterLevel":
                case "IncreaseSpellSpellbookDC":
                case "IncreaseAllSpellsDC":
                case "IncreaseSpellDescriptorDC":
                case "IncreaseSpellDC":
                    result.SpellcastingParts++;
                    result.DetectedComponents.Add($"Casting({typeName})");
                    return 0.4f;

                // ★ v0.3.19 (test8): critical hits and damage reduction - the recipient's weapon attacks get through or
                // hit harder (All According to Plan, bane-like effects).
                case "CriticalConfirmationBonus":
                case "InitiatorCritAutoconfirm":
                    result.Categories |= BuffEffectCategory.DamageBonus;
                    result.DetectedComponents.Add($"Critical({typeName})");
                    return 0.4f;
                case "IgnoreDamageReductionOnAttack":
                case "IgnoreTargetDR":
                    result.Categories |= BuffEffectCategory.DamageBonus;
                    result.DetectedComponents.Add($"IgnoreDR({typeName})");
                    return 0.4f;

                // ★ v0.3.2: save bonuses only against one kind of effect (poison, disease, a school, an alignment...).
                case "SavingThrowBonusAgainstDescriptor":
                case "SavingThrowBonusAgainstSchool":
                case "SavingThrowBonusAgainstSchoolAbilityValue":
                case "SavingThrowBonusAgainstAlignment":
                case "SavingThrowBonusAgainstAlignmentDifference":
                case "SavingThrowBonusAgainstFact":
                case "SavingThrowBonusAgainstFactMultiple":
                case "SavingThrowBonusAgainstSpecificSpells":
                case "SavingThrowBonusAgainstSpellType":
                case "SavingThrowBonusAgainstAbilityType":
                case "SavingThrowBonusAgainstAllies":
                    result.Categories |= BuffEffectCategory.SaveBonus;
                    result.DetectedComponents.Add($"ConditionalSave({typeName})");
                    return 0.2f;

                // ★ v0.3.2: roll-twice / reroll effects on d20 rolls (Perfect Strike, fortune effects).
                case "ModifyD20":
                    result.Categories |= BuffEffectCategory.AttackBonus;
                    result.DetectedComponents.Add($"Reroll({typeName})");
                    return 0.7f;

                // ★ v0.3.2: weapon / armor enchantment buffs (Spirit Weapon Enchantment, Magic Weapon...).
                case "BuffEnchantAnyWeapon":
                case "BuffEnchantWornItem":
                case "BuffEnchantSpecificWeaponWorn":
                case "BuffEnchantArmor":
                    result.Categories |= BuffEffectCategory.AttackBonus;
                    result.DetectedComponents.Add($"Enchant({typeName})");
                    return 0.8f;

                // ═══════════════════════════════════════════════════════════════
                // AC 관련 (전투 가치: 1.0)
                // ═══════════════════════════════════════════════════════════════
                case "AcAddAcBuff":
                case "ACBonusAgainstAttacks":
                case "ACBonusAgainstFactOwner":
                case "ACBonusAgainstWeaponCategory":
                    result.Categories |= BuffEffectCategory.ACBonus;
                    result.DetectedComponents.Add($"AC({typeName})");
                    return 1.0f;

                // ═══════════════════════════════════════════════════════════════
                // 공격 보너스 관련 (전투 가치: 1.0)
                // ═══════════════════════════════════════════════════════════════
                case "AttackBonusAgainstTarget":   // ★ v0.3.4: Smite Evil and similar marks
                case "AddAttackBonus":
                case "AttackBonusAgainstFactOwner":
                case "AttackBonusAgainstAlignment":
                case "AttackBonusAgainstSize":
                    result.Categories |= BuffEffectCategory.AttackBonus;
                    result.DetectedComponents.Add($"Attack({typeName})");
                    return 1.0f;

                // ═══════════════════════════════════════════════════════════════
                // 데미지 보너스 관련 (전투 가치: 1.0)
                // ═══════════════════════════════════════════════════════════════
                case "DamageBonusAgainstTarget":   // ★ v0.3.4
                case "AddOutgoingDamageBonus":
                case "AddCumulativeDamageBonus":
                case "AddBonusWeaponDamage":
                case "WeaponDamageBonus":
                case "AddAdditionalWeaponDamage":
                case "AddOutgoingPhysicalDamageProperty":
                    result.Categories |= BuffEffectCategory.DamageBonus;
                    result.DetectedComponents.Add($"Damage({typeName})");
                    return 1.0f;

                // ═══════════════════════════════════════════════════════════════
                // 스탯 보너스 - StatType에 따라 가치 다름
                // ═══════════════════════════════════════════════════════════════
                case "AddStatBonus":
                case "AddContextStatBonus":
                case "AddGenericStatBonus":
                case "AddStatBonusAbilityValue":
                case "AddStatBonusIfHasFactFeature":
                    return AnalyzeStatBonus(component, result);

                // ═══════════════════════════════════════════════════════════════
                // 데미지 저항/면역 (전투 가치: 0.6)
                // ═══════════════════════════════════════════════════════════════
                case "AddDamageResistancePhysical":
                case "AddDamageResistanceEnergy":
                case "AddDamageResistanceForce":
                case "AddDamageResistanceHardness":
                case "AddEnergyDamageImmunity":
                case "AddEnergyImmunity":
                    result.Categories |= BuffEffectCategory.DamageResistance;
                    result.DetectedComponents.Add($"DR({typeName})");
                    return 0.6f;
                // ★ v0.3.19 (test11): saves are saves, skills are skills (both read as damage resistance 0.6 before).
                case "BuffAllSavesBonus":
                    result.Categories |= BuffEffectCategory.SaveBonus;
                    result.DetectedComponents.Add($"Save({typeName})");
                    return 0.6f;
                case "BuffAllSkillsBonus":
                    result.Categories |= BuffEffectCategory.SkillBonus;
                    result.DetectedComponents.Add($"Skill({typeName})");
                    return 0.1f;

                // ═══════════════════════════════════════════════════════════════
                // 주문 저항 (전투 가치: 0.6)
                // ═══════════════════════════════════════════════════════════════
                case "AddSpellResistance":
                case "SpellResistanceAgainstAlignment":
                    result.Categories |= BuffEffectCategory.SpellResistance;
                    result.DetectedComponents.Add($"SR({typeName})");
                    return 0.6f;

                // ═══════════════════════════════════════════════════════════════
                // 은폐/강화 (전투 가치: 0.6)
                // ═══════════════════════════════════════════════════════════════
                case "AddConcealment":
                case "AddFortification":
                case "SetAttackerMissChance":
                    result.Categories |= BuffEffectCategory.Concealment;
                    result.DetectedComponents.Add($"Conceal({typeName})");
                    return 0.6f;

                // ═══════════════════════════════════════════════════════════════
                // 임시 HP (전투 가치: 0.7)
                // ═══════════════════════════════════════════════════════════════
                case "TemporaryHitPointsConstitutionBased":
                case "TemporaryHitPointsEqualCasterLevel":
                case "TemporaryHitPointsFromAbilityValue":
                case "TemporaryHitPoints":
                case "AddTemporaryHP":
                    result.Categories |= BuffEffectCategory.TempHP;
                    result.DetectedComponents.Add($"TempHP({typeName})");
                    return 0.7f;

                // ═══════════════════════════════════════════════════════════════
                // 재생/빠른 치유 (전투 가치: 0.4)
                // ═══════════════════════════════════════════════════════════════
                case "AddEffectFastHealing":
                case "AddEffectRegeneration":
                    result.Categories |= BuffEffectCategory.FastHealing;
                    result.DetectedComponents.Add($"Regen({typeName})");
                    return 0.4f;

                // ═══════════════════════════════════════════════════════════════
                // 이동 속도 (전투 가치: 0.5)
                // ═══════════════════════════════════════════════════════════════
                case "AddSpeedModifier":
                case "BuffMovementSpeed":
                    result.Categories |= BuffEffectCategory.SpeedBonus;
                    result.DetectedComponents.Add($"Speed({typeName})");
                    return 0.5f;

                // ═══════════════════════════════════════════════════════════════
                // 면역 계열 (전투 가치: 0.6~0.7)
                // ═══════════════════════════════════════════════════════════════
                case "AddConditionImmunity":
                case "AddImmunityToCriticalHits":
                case "AddImmunityToPrecisionDamage":
                case "AddImmunityToAbilityScoreDamage":
                case "AddImmunityToEnergyDrain":
                case "SpellImmunityToSpellDescriptor":
                    result.Categories |= BuffEffectCategory.DamageResistance;
                    result.DetectedComponents.Add($"Immunity({typeName})");
                    return 0.7f;

                // ═══════════════════════════════════════════════════════════════
                // 특수 전투 효과 (전투 가치: 0.8)
                // ═══════════════════════════════════════════════════════════════
                case "AddMirrorImage":
                case "Displacement":
                case "Blink":
                    result.Categories |= BuffEffectCategory.Concealment;
                    result.DetectedComponents.Add($"Special({typeName})");
                    return 0.8f;

                // ═══════════════════════════════════════════════════════════════
                // 명시적 유틸리티 / 무시
                // ═══════════════════════════════════════════════════════════════
                case "SpellDescriptorComponent":
                case "RemoveWhenCombatEnded":
                case "NotDispelable":
                case "SetBuffOnsetDelay":
                case "SummonedUnitBuff":
                case "AddAreaEffect":
                    // 메타 컴포넌트 - 전투 가치 없음
                    return 0f;

                default:
                    // 인식되지 않은 컴포넌트 - 가치 부여 안함
                    return 0f;
            }
        }

        [ThreadStatic] private static int _addFactsDepth;

        /// <summary>
        /// ★ v0.3.19 (test8): what the facts an AddFacts component grants do (their components, read the same way); the
        /// names of what is not recognised there go into the log line.
        /// </summary>
        private static float AnalyzeAddedFacts(Kingmaker.UnitLogic.FactLogic.AddFacts addFacts, BuffEffectAnalysis result)
        {
            if (_addFactsDepth >= 2) return 0f;
            _addFactsDepth++;
            try
            {
                float best = 0f;
                var unknown = new List<string>();
                foreach (var fact in addFacts.Facts)
                {
                    var components = fact?.ComponentsArray;
                    if (components == null) continue;
                    foreach (var component in components)
                    {
                        if (component == null) continue;
                        int before = result.DetectedComponents.Count;
                        best = Mathf.Max(best, AnalyzeComponent(component, result));
                        if (result.DetectedComponents.Count == before && !IsMetaComponent(component.GetType().Name))
                            unknown.Add(component.GetType().Name);
                    }
                }
                if (best <= 0f)
                    result.DetectedComponents.Add("?AddFacts" + (unknown.Count > 0 ? $"({string.Join(",", unknown)})" : ""));
                return best;
            }
            catch
            {
                return 0f;
            }
            finally
            {
                _addFactsDepth--;
            }
        }

        /// <summary>★ v0.3.19 (test11): the buffs an AddFactContextActions puts on its owner when the fact starts.</summary>
        public static List<BlueprintBuff> ChildBuffs(Kingmaker.UnitLogic.Mechanics.Components.AddFactContextActions component)
        {
            var list = new List<BlueprintBuff>();
            try
            {
                foreach (var action in component?.Activated?.Actions ?? new Kingmaker.ElementsSystem.GameAction[0])
                    if (action is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionApplyBuff apply && apply.Buff != null && !apply.ToCaster)
                        list.Add(apply.Buff);
            }
            catch { }
            return list;
        }

        private static float AnalyzeChildBuffs(List<BlueprintBuff> children, BuffEffectAnalysis result)
        {
            if (_addFactsDepth >= 2) return 0f;
            _addFactsDepth++;
            try
            {
                float best = 0f;
                foreach (var child in children)
                    foreach (var component in child.ComponentsArray ?? new BlueprintComponent[0])
                        if (component != null) best = Mathf.Max(best, AnalyzeComponent(component, result));
                return best;
            }
            catch
            {
                return 0f;
            }
            finally
            {
                _addFactsDepth--;
            }
        }

        /// <summary>★ v0.3.2: bookkeeping components that never carry a combat effect.</summary>
        private static bool IsMetaComponent(string typeName)
        {
            switch (typeName)
            {
                case "SpellDescriptorComponent":
                case "RemoveWhenCombatEnded":
                case "NotDispelable":
                case "SetBuffOnsetDelay":
                case "SummonedUnitBuff":
                case "RemoveBuffOnAttack":
                case "RemoveBuffIfCasterIsMissing":
                case "UniqueBuff":
                case "SpellComponent":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 스탯 보너스 컴포넌트 상세 분석
        /// StatType에 따라 전투 가치가 다름
        /// </summary>
        private static float AnalyzeStatBonus(BlueprintComponent component, BuffEffectAnalysis result)
        {
            try
            {
                // Reflection으로 Stat 필드 접근
                var type = component.GetType();

                // "Stat" 필드 찾기 (다양한 이름 가능)
                FieldInfo statField = type.GetField("Stat", BindingFlags.Public | BindingFlags.Instance)
                                    ?? type.GetField("m_Stat", BindingFlags.NonPublic | BindingFlags.Instance);

                if (statField == null)
                {
                    // Stat 필드가 없으면 중간값 반환
                    result.DetectedComponents.Add("Stat(Unknown)");
                    return 0.3f;
                }

                var statValue = statField.GetValue(component);
                if (statValue == null)
                {
                    result.DetectedComponents.Add("Stat(Null)");
                    return 0.3f;
                }

                // StatType enum을 문자열로 변환
                string statName = statValue.ToString();

                // ★ v0.3.18 (test10): a penalty is not a benefit. Enlarge Person's -2 Dexterity counted like a +2 (0.8),
                // and Enlarge was cast on Orvath, who shoots, four times.
                var valueField = type.GetField("Value", BindingFlags.Public | BindingFlags.Instance);
                var amount = valueField?.GetValue(component);
                int? sign = amount is int n ? Math.Sign(n)
                          : amount is Kingmaker.UnitLogic.Mechanics.ContextValue cv && cv.ValueType == Kingmaker.UnitLogic.Mechanics.ContextValueType.Simple
                              ? Math.Sign(cv.Value) : (int?)null;
                // AddContextStatBonus multiplies the value (a Multiplier of -1 turns a bonus into a penalty).
                // ★ v0.5.80 review: non-Simple ContextValues (such as CorruptMagicBuff's Shared bonus) also turn into
                // penalties when Multiplier is negative.
                int? multiplier = type.GetField("Multiplier", BindingFlags.Public | BindingFlags.Instance)?.GetValue(component) is int mult
                    ? mult : (int?)null;
                if (sign.HasValue && multiplier.HasValue)
                    sign = sign.Value * Math.Sign(multiplier.Value);
                else if (!sign.HasValue && multiplier.HasValue && multiplier.Value < 0)
                    sign = -1;
                if (sign.HasValue && sign.Value < 0)
                {
                    result.DetectedComponents.Add($"Stat({statName})=Penalty");
                    if (statName == "Dexterity") result.DexterityPenalty = true;
                    return 0f;
                }
                if (statName == "Strength") result.StrengthParts++;

                return ClassifyStatType(statName, result);
            }
            catch (Exception ex)
            {
                Main.Verbose($"[BuffEffectAnalyzer] StatBonus analysis error: {ex.Message}");
                result.DetectedComponents.Add("Stat(Error)");
                return 0.3f;
            }
        }

        /// <summary>
        /// StatType 분류 및 전투 가치 결정
        /// </summary>
        private static float ClassifyStatType(string statName, BuffEffectAnalysis result)
        {
            // ═══════════════════════════════════════════════════════════════
            // 전투 핵심 스탯 (1.0)
            // ═══════════════════════════════════════════════════════════════
            if (statName.Contains("AC") ||
                statName == "BaseAttackBonus" ||
                statName.Contains("AdditionalAttackBonus") ||
                statName.Contains("AdditionalDamage"))
            {
                result.Categories |= BuffEffectCategory.ACBonus | BuffEffectCategory.AttackBonus;
                result.DetectedComponents.Add($"Stat({statName})=Combat");
                return 1.0f;
            }

            // ═══════════════════════════════════════════════════════════════
            // 내성 (0.9)
            // ═══════════════════════════════════════════════════════════════
            if (statName.Contains("Save") ||
                statName == "SaveWill" ||
                statName == "SaveFortitude" ||
                statName == "SaveReflex")
            {
                result.Categories |= BuffEffectCategory.SaveBonus;
                result.DetectedComponents.Add($"Stat({statName})=Save");
                return 0.9f;
            }

            // ═══════════════════════════════════════════════════════════════
            // 물리 능력치 (0.8)
            // ═══════════════════════════════════════════════════════════════
            if (statName == "Strength" ||
                statName == "Dexterity" ||
                statName == "Constitution")
            {
                result.Categories |= BuffEffectCategory.StatBonus;
                result.DetectedComponents.Add($"Stat({statName})=Physical");
                return 0.8f;
            }

            // ═══════════════════════════════════════════════════════════════
            // 정신 능력치 (0.7)
            // ═══════════════════════════════════════════════════════════════
            if (statName == "Intelligence" ||
                statName == "Wisdom" ||
                statName == "Charisma")
            {
                result.Categories |= BuffEffectCategory.StatBonus;
                result.DetectedComponents.Add($"Stat({statName})=Mental");
                return 0.7f;
            }

            // ═══════════════════════════════════════════════════════════════
            // 이동 속도 (0.5)
            // ═══════════════════════════════════════════════════════════════
            if (statName == "Speed" || statName.Contains("Speed"))
            {
                result.Categories |= BuffEffectCategory.SpeedBonus;
                result.DetectedComponents.Add($"Stat({statName})=Speed");
                return 0.5f;
            }

            // ═══════════════════════════════════════════════════════════════
            // 스킬 (전투 무관: 0.1)
            // ═══════════════════════════════════════════════════════════════
            if (statName.Contains("Skill") ||
                statName.Contains("Check") ||
                IsSkillStat(statName))
            {
                result.Categories |= BuffEffectCategory.SkillBonus;
                result.DetectedComponents.Add($"Stat({statName})=Skill");
                return 0.1f;
            }

            // ═══════════════════════════════════════════════════════════════
            // 알 수 없는 스탯 (0.3)
            // ═══════════════════════════════════════════════════════════════
            result.DetectedComponents.Add($"Stat({statName})=Unknown");
            return 0.3f;
        }

        /// <summary>
        /// 스킬 스탯인지 확인
        /// </summary>
        private static bool IsSkillStat(string statName)
        {
            // 패스파인더의 스킬 목록
            string[] skills = new[]
            {
                "Mobility", "Athletics", "Perception", "Persuasion",
                "Stealth", "UseMagicDevice", "KnowledgeArcana", "KnowledgeWorld",
                "LoreNature", "LoreReligion", "Trickery", "CheckBluff",
                "CheckDiplomacy", "CheckIntimidate"
            };

            foreach (var skill in skills)
            {
                if (statName.Contains(skill))
                    return true;
            }

            return false;
        }

        #endregion
    }
}
