// ★ v0.2.72: Hit Chance Calculator - 실제 적중 확률 계산 시스템
// ★ v0.2.73: Weapon Finesse 지원, Save DC 계산 추가
// ★ v0.2.74: Spell Resistance (SR) 돌파 확률 계산 추가
// ★ v0.2.75: 연속 공격 페널티 (Iterative Attacks) 지원
// ★ v0.2.76: Spell Penetration 피트 감지
// ★ v0.2.77: DR (Damage Reduction) 및 Energy Resistance 체크
using System;
using System.Collections.Generic;
using System.Linq;
using CompanionAI_Pathfinder.Core;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.Enums;
using Kingmaker.Enums.Damage;
using Kingmaker.Items;
using Kingmaker.RuleSystem;
using Kingmaker.RuleSystem.Rules;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Parts;
using Kingmaker.Utility;
using UnityEngine;

namespace CompanionAI_Pathfinder.Analysis
{
    /// <summary>
    /// 공격 타입 (어떤 AC를 사용할지 결정)
    /// </summary>
    public enum AttackACType
    {
        Normal,         // 일반 AC
        Touch,          // Touch AC (터치 공격)
        FlatFooted      // Flat-Footed AC (기습/CC 상태)
    }

    /// <summary>
    /// 적중 확률 계산 결과
    /// </summary>
    public class HitChanceResult
    {
        /// <summary>적중 확률 (0.0 ~ 1.0)</summary>
        public float HitChance { get; set; }

        /// <summary>크리티컬 확률 (0.0 ~ 1.0)</summary>
        public float CriticalChance { get; set; }

        /// <summary>공격자의 공격 보너스</summary>
        public int AttackBonus { get; set; }

        /// <summary>타겟의 AC (사용된 AC 타입)</summary>
        public int TargetAC { get; set; }

        /// <summary>사용된 AC 타입</summary>
        public AttackACType ACType { get; set; }

        /// <summary>적중에 필요한 D20 굴림</summary>
        public int NeedToRoll { get; set; }

        /// <summary>플랭킹 적용 여부</summary>
        public bool IsFlanking { get; set; }

        /// <summary>디버그 문자열</summary>
        public override string ToString()
        {
            return $"Hit={HitChance:P0} (Atk+{AttackBonus} vs AC{TargetAC}, need {NeedToRoll}+){(IsFlanking ? " [Flanking]" : "")}";
        }
    }

    /// <summary>
    /// ★ v0.2.74: Spell Resistance 체크 결과
    /// </summary>
    public class SpellResistanceResult
    {
        /// <summary>타겟의 SR 값</summary>
        public int TargetSR { get; set; }

        /// <summary>시전자의 Spell Penetration (CL + 보너스)</summary>
        public int SpellPenetration { get; set; }

        /// <summary>SR 돌파 확률 (0.0 ~ 1.0)</summary>
        public float PenetrationChance { get; set; }

        /// <summary>스펠이 SR의 영향을 받는지</summary>
        public bool AllowsSR { get; set; }

        /// <summary>타겟이 스펠 면역인지</summary>
        public bool IsImmune { get; set; }

        /// <summary>디버그 문자열</summary>
        public override string ToString()
        {
            if (IsImmune) return "Spell IMMUNE";
            if (!AllowsSR) return "Ignores SR";
            if (TargetSR <= 0) return "No SR";
            return $"SR{TargetSR} vs CL{SpellPenetration}, Penetrate={PenetrationChance:P0}";
        }
    }

    /// <summary>
    /// ★ v0.2.77: Damage Reduction (물리 DR) 체크 결과
    /// </summary>
    public class DamageReductionResult
    {
        /// <summary>타겟의 DR 값</summary>
        public int DRValue { get; set; }

        /// <summary>DR 우회 가능 여부</summary>
        public bool CanBypass { get; set; }

        /// <summary>DR 타입 (Cold Iron, Silver, Adamantine 등)</summary>
        public string DRType { get; set; } = "";

        /// <summary>예상 데미지 감소량</summary>
        public float EstimatedReduction { get; set; }

        /// <summary>데미지 효율 (1.0 = DR 없음, 0.5 = 50% 데미지)</summary>
        public float DamageEfficiency { get; set; } = 1.0f;

        /// <summary>디버그 문자열</summary>
        public override string ToString()
        {
            if (DRValue <= 0) return "No DR";
            if (CanBypass) return $"DR{DRValue}/{DRType} (Bypassed)";
            return $"DR{DRValue}/{DRType}, Efficiency={DamageEfficiency:P0}";
        }
    }

    /// <summary>
    /// ★ v0.2.72 / v0.5.0 audit (LEG-01 Stage 3): ability hit-chance, Spell Resistance, and physical DR helpers.
    /// Legacy weapon/save/energy methods removed with the retired real-time engine.
    /// </summary>
    public static class HitChanceCalculator
    {
        #region Cache

        private static readonly Dictionary<string, HitChanceResult> _cache = new();
        private const float CACHE_DURATION = 2.0f;
        private static float _lastCacheTime = 0f;

        #endregion

        #region Public API

        /// <summary>
        /// 능력(스펠) 공격의 적중 확률 계산
        /// </summary>
        public static HitChanceResult CalculateAbilityHitChance(
            UnitEntityData attacker,
            UnitEntityData target,
            AbilityData ability)
        {
            if (attacker == null || target == null || ability == null)
                return CreateDefaultResult();

            string cacheKey = $"A_{attacker.UniqueId}_{target.UniqueId}_{ability.Blueprint.AssetGuid}";
            if (TryGetCached(cacheKey, out var cached))
                return cached;

            var result = CalculateAbilityHitChanceInternal(attacker, target, ability);
            CacheResult(cacheKey, result);

            return result;
        }

        /// <summary>
        /// ★ v0.2.74: Spell Resistance 돌파 확률 계산
        /// SR 체크: D20 + CasterLevel >= SR
        /// ★ v0.3.14: the game's rule (RuleSpellResistanceCheck) read without triggering it (triggering rolls dice and runs
        /// on-resist triggers): the delivered blueprint decides whether SR applies (and not against allies when it says
        /// so); Primal Magic Essence and IgnoreSpellResistanceForSpells skip the roll; caster level is the cast's own
        /// (AbilityData.CalculateParams, so Arcane Reservoir / Eldritch Surge count), not the spellbook's base level;
        /// spell penetration comes from the game's components (GetSpellPenetrationBonus); a caster with
        /// UnitPartSpellResistanceCheckReplace uses its stat progression when that is higher; no natural 1 / 20 in this roll.
        /// </summary>
        /// <summary>★ v0.3.20: target/ability pairs whose immunity was already logged.</summary>
        private static readonly HashSet<string> ImmuneReported = new HashSet<string>();

        public static SpellResistanceResult CalculateSpellResistance(
            UnitEntityData caster,
            UnitEntityData target,
            AbilityData ability) => CalculateSpellResistance(caster, target, ability, null);

        internal static SpellResistanceResult CalculateSpellResistance(UnitEntityData caster, UnitEntityData target,
            AbilityData ability, ICollection<Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff> excludedBypassSources,
            bool readPenetrationWithoutResistance = false)
        {
            var result = new SpellResistanceResult();

            if (caster == null || target == null || ability == null)
                return result;

            try
            {
                var deliver = ability.GetDeliverBlueprint() ?? ability.Blueprint;
                // ★ mod compatibility: Maiar's area spells make their own check behind a blueprint that says none.
                result.AllowsSR = (deliver?.SpellResistance ?? false) ||
                                  (CompanionAI_Pathfinder.Tactics.ForgedEffects.SpecOf(deliver)?.OwnSpellResistance ?? false);
                // ★ v0.3.18 (C2): the game's order (RuleSpellResistanceCheck.IsSpellResisted): Primal Magic Essence and
                // IgnoreSpellResistanceForSpells let the spell through, immunity included; otherwise an immune target
                // (UnitPartSpellResistance: spell immunity, descriptor immunity such as an airborne creature against
                // ground effects) resists it whether or not the spell allows spell resistance; only then the roll.
                // The immunity check sat behind the "no spell resistance" shortcut, so a spell without SR (Grease) never
                // saw it.
                if ((bool)caster.Descriptor.State.Features.PrimalMagicEssence || IgnoresSpellResistance(caster, ability, excludedBypassSources))
                {
                    // ★ v1.0.8 review3: with Tabletop Tweaks' rule an immunity holds against such a caster too (Magic Missile on
                    // Shield, nine casts for nothing); the game's own rule says which of the two applies.
                    if (ImmuneTo(caster, target, ability, out var context) && ImmunityHoldsAgainstBypass(context, target))
                    {
                        NoteImmune(target, ability);
                        result.IsImmune = true;
                        result.PenetrationChance = 0f;
                        return result;
                    }
                    result.PenetrationChance = 1.0f;
                    if (readPenetrationWithoutResistance) result.AllowsSR = false;
                    return result;
                }

                var srPart = target.Get<Kingmaker.UnitLogic.Parts.UnitPartSpellResistance>();
                // ★ v0.3.18 (review): with the cast's context, as RuleSpellResistanceCheck asks: the blueprint overloads
                // leave out SR bonuses (AddBonusToResistance), SR penalties, Piercing metamagic and descriptors the cast
                // carries.
                // ★ v0.6.0 review3: when SR does not apply and target has no SpellImmunities, skip native context creation;
                // otherwise share one per-(ability, frame) SrContext across non-self targets (preserve readPenetrationWithoutResistance).
                bool srApplies = result.AllowsSR && !(deliver != null && deliver.IgnoreSpellResistanceForAlly && !caster.IsEnemy(target));
                if (!srApplies && (srPart == null || srPart.Immunities.Count == 0))
                {
                    result.PenetrationChance = 1.0f;
                    return result;
                }
                var srContext = srPart != null
                    ? (ReferenceEquals(target, caster)
                        ? CompanionAI_Pathfinder.Tactics.CombatMath.CreateContext(ability, new Kingmaker.Utility.TargetWrapper(target))
                        : CompanionAI_Pathfinder.Tactics.CombatMath.SrContext(ability))
                    : null;
                bool immune = srPart != null && (srContext != null ? srPart.IsImmune(srContext) : srPart.IsImmune(ability.Blueprint, caster));
                if (immune)
                {
                    result.IsImmune = true;
                    result.PenetrationChance = 0f;
                    NoteImmune(target, ability);
                    return result;
                }

                if (!result.AllowsSR || (deliver.IgnoreSpellResistanceForAlly && !caster.IsEnemy(target)))
                {
                    result.PenetrationChance = 1.0f;
                    return result;
                }

                result.TargetSR = srPart == null ? 0 : srContext != null ? srPart.GetValue(srContext) : srPart.GetValue(ability.Blueprint, caster);
                // ★ v1.0.3 review6: Tabletop Tweaks' own Piercing Spell takes 5 off in the check itself, which the part does not know.
                if (srContext != null && srContext.HasMetamagic((Kingmaker.UnitLogic.Abilities.Metamagic)Tactics.MetamagicRodRules.TweaksPiercing) &&
                    !srContext.HasMetamagic(Kingmaker.UnitLogic.Abilities.Metamagic.Piercing))
                    result.TargetSR -= Tactics.MetamagicRodRules.PiercingResistance;
                if (result.TargetSR <= 0 && !readPenetrationWithoutResistance)
                {
                    result.PenetrationChance = 1.0f;
                    return result;
                }

                int casterLevel = CompanionAI_Pathfinder.Tactics.CombatMath.ParamsOf(ability)?.CasterLevel ?? ability.Spellbook?.CasterLevel ?? caster.Progression?.CharacterLevel ?? 1;
                int bonus = GetSpellPenetrationBonus(caster, ability);
                int penetration = casterLevel + bonus;
                var replace = caster.Get<UnitPartSpellResistanceCheckReplace>();
                if (replace?.Progression != null)
                {
                    int byStat = replace.Progression.CalculateValue(caster.Stats.GetStat(replace.StatType).ModifiedValue);
                    if (byStat > casterLevel) penetration = byStat + bonus;
                }
                result.SpellPenetration = penetration;

                // Resisted when SR > penetration + d20, i.e. the spell passes on a d20 of (SR - penetration) or more
                // (★ v0.3.18: the rule itself is Tactics/ResistanceRule, unit-tested).
                result.PenetrationChance = CompanionAI_Pathfinder.Tactics.ResistanceRule.PassChance(
                    bypass: false, immune: false, allowsSR: true, allyIgnores: false, result.TargetSR, penetration);

            }
            catch (Exception ex)
            {
                Main.Error($"[HitChanceCalculator] CalculateSpellResistance error: {ex.Message}");
                result.PenetrationChance = 0.8f;  // 폴백
                if (readPenetrationWithoutResistance) result.AllowsSR = false;
            }

            return result;
        }

        private static readonly DiagnosticChangeLog<int> PenetrationLog = new DiagnosticChangeLog<int>();

        /// <summary>
        /// ★ v0.3.14: the spell penetration the game adds to the caster's roll, from the components it uses for that
        /// (RuleSpellResistanceCheck handlers): SpellPenetrationBonus (Spell Penetration, Greater, items, buffs; typed
        /// bonuses do not stack, by the game's own stacking rule), SpellPenetrationMythicBonus and AlliedSpellcaster.
        /// v0.2.76 matched feat names ("spellpenetration") and gave +2 for any buff whose name contained it.
        /// Bonuses from other mods' own component types are not seen, but for Tabletop Tweaks' replacements (StockComponents).
        /// </summary>
        public static int GetSpellPenetrationBonus(UnitEntityData caster, AbilityData ability = null)
        {
            if (caster == null)
                return 0;

            int stackable = 0;
            var typed = new Dictionary<ModifierDescriptor, int>();
            int mythic = 0, allied = 0;
            try
            {
                foreach (var fact in caster.Facts.List)
                {
                    if (fact?.Blueprint == null || !fact.Active) continue;
                    foreach (var component in fact.Blueprint.ComponentsArray)
                    {
                        switch (StockComponents.Of(component))
                        {
                            case Kingmaker.Designers.Mechanics.Facts.SpellPenetrationBonus pen:
                            {
                                if (pen.CheckFact && pen.RequiredFact != null && !caster.Descriptor.HasFact(pen.RequiredFact)) break;
                                int value = fact.MaybeContext != null ? pen.Value.Calculate(fact.MaybeContext) : pen.Value.Value;
                                if (ModifierDescriptorHelper.IsStackable(pen.Descriptor)) stackable += value;
                                else typed[pen.Descriptor] = Math.Max(typed.TryGetValue(pen.Descriptor, out int v) ? v : 0, value);
                                break;
                            }
                            case Kingmaker.Designers.Mechanics.Facts.SpellPenetrationMythicBonus myth:
                            {
                                int level = caster.Progression?.MythicLevel ?? 0;
                                mythic = Math.Max(mythic, myth.Greater != null && caster.HasFact(myth.Greater) ? level : level / 2);
                                break;
                            }
                            case Kingmaker.Designers.Mechanics.Facts.AlliedSpellcaster ally:
                            {
                                float radius = ally.Radius.Feet().Meters;
                                bool solo = (bool)caster.Descriptor.State.Features.SoloTactics;
                                if (solo || Kingmaker.Game.Instance.Player.Party.Any(u => u != caster && !u.IsEnemy(caster) &&
                                        u.Descriptor.HasFact(ally.AlliedSpellcasterFact) &&
                                        Vector3.Distance(u.Position, caster.Position) <= radius))
                                    allied = 2;
                                break;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Main.Error($"[HitChanceCalculator] GetSpellPenetrationBonus error: {ex.Message}");
            }

            int bonus = stackable + typed.Values.Sum() + mythic + allied;
            // ★ v0.3.52: this same +4 line appeared 261 times in one supplied log. Observe only the computed
            // result; still calculate every forecast normally. Silent zero permits a later positive change to log.
            if (Main.VerboseOn && PenetrationLog.Observe(Tactics.CombatMemory.Fight, caster.UniqueId, bonus) && bonus > 0)
                Main.Verbose($"[HitChance] SpellPen: {caster.CharacterName} has +{bonus} spell penetration");
            return bonus;
        }

        /// <summary>The target has an immunity that covers this spell (not asked of a caster's own spell on itself).</summary>
        private static bool ImmuneTo(UnitEntityData caster, UnitEntityData target, AbilityData ability,
            out Kingmaker.UnitLogic.Mechanics.MechanicsContext context)
        {
            context = null;
            if (ReferenceEquals(caster, target)) return false;
            var part = target.Get<Kingmaker.UnitLogic.Parts.UnitPartSpellResistance>();
            if (part == null || part.Immunities.Count == 0) return false;
            context = CompanionAI_Pathfinder.Tactics.CombatMath.SrContext(ability);
            return context != null && part.IsImmune(context);
        }

        private static readonly System.Reflection.MethodInfo SetTargetIsImmune =
            HarmonyLib.AccessTools.PropertySetter(typeof(RuleSpellResistanceCheck), nameof(RuleSpellResistanceCheck.TargetIsImmune));

        /// <summary>
        /// ★ v1.0.8 review3: whether an immune target stops a spell that ignores spell resistance. The base game lets it through; Tabletop
        /// Tweaks' "SpellImmunity" fix changes RuleSpellResistanceCheck.IsSpellResisted so that it does not. Asked of that property
        /// itself on a check that is never triggered (no roll, no event), so it follows whatever rule is in force.
        /// </summary>
        internal static bool ImmunityHoldsAgainstBypass(Kingmaker.UnitLogic.Mechanics.MechanicsContext context, UnitEntityData target)
        {
            if (SetTargetIsImmune == null || context?.MaybeCaster == null) return false;
            var check = new RuleSpellResistanceCheck(context, target) { IgnoreSpellResistance = true };
            SetTargetIsImmune.Invoke(check, new object[] { true });
            return check.IsSpellResisted;
        }

        /// <summary>★ v0.3.20: once per target and ability (asked on every decision: the same line hundreds of times).</summary>
        private static void NoteImmune(UnitEntityData target, AbilityData ability)
        {
            if (!Main.VerboseOn) return;
            if (ImmuneReported.Count > 512) ImmuneReported.Clear();
            if (ImmuneReported.Add($"{target.UniqueId}|{ability.Blueprint.AssetGuid}"))
                Main.Verbose($"[HitChance] SR: {target.CharacterName} is IMMUNE to {ability.Name}");
        }

        /// <summary>★ v0.3.14: an IgnoreSpellResistanceForSpells component on the caster covers this ability (or its parent).</summary>
        private static bool IgnoresSpellResistance(UnitEntityData caster, AbilityData ability,
            ICollection<Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff> excludedSources = null)
        {
            try
            {
                var bp = ability.GetDeliverBlueprint() ?? ability.Blueprint;
                foreach (var fact in caster.Facts.List)
                {
                    if (fact?.Blueprint == null || !fact.Active) continue;
                    if (fact.Blueprint is Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff buff && excludedSources?.Contains(buff) == true) continue;
                    foreach (var c in fact.Blueprint.ComponentsArray.OfType<Kingmaker.Designers.Mechanics.Facts.IgnoreSpellResistanceForSpells>())
                        if (c.AllSpells || c.AbilityList.Contains(bp) || (bp.Parent != null && c.AbilityList.Contains(bp.Parent)))
                            return true;
                }
            }
            catch
            {
            }
            return false;
        }

        /// <summary>
        /// ★ v0.2.77: 타겟의 물리 Damage Reduction 확인
        /// DR/- (모든 물리), DR/Magic, DR/Cold Iron 등
        /// </summary>
        public static DamageReductionResult CalculateDamageReduction(
            UnitEntityData attacker,
            UnitEntityData target,
            ItemEntityWeapon weapon = null,
            float estimatedDamage = 20f,
            Kingmaker.RuleSystem.Rules.Damage.PhysicalDamage weaponDamage = null)
        {
            var result = new DamageReductionResult();

            if (target == null)
                return result;

            try
            {
                var drPart = target.Get<UnitPartDamageReduction>();
                if (drPart == null)
                {
                    result.DamageEfficiency = 1.0f;
                    // ★ v1.0.3 review6: Tabletop Tweaks keeps damage reduction in a part of its own; asked with the same weapon damage.
                    int modded = Tactics.ModdedDamageReduction.ReductionAgainst(target, weaponDamage, weapon ?? attacker?.GetFirstWeapon());
                    if (modded > 0)
                    {
                        result.DRValue = modded;
                        result.DRType = "Tabletop Tweaks";
                        result.CanBypass = false;
                        result.EstimatedReduction = Math.Min(modded, estimatedDamage);
                        if (estimatedDamage > 0) result.DamageEfficiency = Math.Max(0f, estimatedDamage - modded) / estimatedDamage;
                    }
                    return result;
                }

                // 무기 정보 가져오기
                weapon ??= attacker?.GetFirstWeapon();

                // 모든 DR 소스에서 가장 높은 DR 찾기
                int highestDR = 0;
                string drType = "-";
                bool canBypass = true;

                foreach (var drSource in drPart.AllSources)
                {
                    if (drSource?.Settings == null)
                        continue;

                    int currentDR = drSource.GetCurrentValue();
                    if (currentDR <= 0)
                        continue;

                    // 물리 DR인지 확인
                    var physicalDR = drSource.Settings as AddDamageResistancePhysical;
                    if (physicalDR != null)
                    {
                        // DR 우회 가능 여부 확인
                        // (무기의 재질, 마법 보너스, 정렬 등)
                        bool bypassed = false;

                        // ★ v0.3.25 (audit A5): the game's own rule (AddDamageResistancePhysical.Hit) on the weapon's
                        // physical damage as the game describes it (RuleCalculateWeaponStats: form, material, enhancement;
                        // the weapon's material and alignment enchantments: CombatMath.WeaponDamageProbe). Before, any +1
                        // weapon got through a reduction that also needs cold iron or good (the "and" form), and no material
                        // or alignment counted (a holy or cold-iron weapon against a demon's DR/good or DR/cold iron).
                        if (weaponDamage != null && weapon != null)
                        {
                            try { bypassed = !physicalDR.Hit(drSource, weaponDamage, weapon); }
                            catch { bypassed = false; }
                        }
                        else if (weapon != null)
                        {
                            // No damage description: magic alone only where it is the reduction's only bypass or an "or" one.
                            bool magicOnly = !(physicalDR.BypassedByMaterial || physicalDR.BypassedByForm || physicalDR.BypassedByAlignment ||
                                               physicalDR.BypassedByReality || physicalDR.BypassedByWeaponType ||
                                               physicalDR.BypassedByMeleeWeapon || physicalDR.BypassedByEpic);
                            if (physicalDR.BypassedByMagic && (physicalDR.Or || magicOnly) &&
                                weapon.EnchantmentValue >= physicalDR.MinEnhancementBonus)
                                bypassed = true;
                        }

                        if (!bypassed && currentDR > highestDR)
                        {
                            highestDR = currentDR;
                            drType = GetDRTypeString(physicalDR);
                            canBypass = false;
                        }
                    }
                }

                result.DRValue = highestDR;
                result.DRType = drType;
                result.CanBypass = canBypass;
                result.EstimatedReduction = canBypass ? 0 : Math.Min(highestDR, estimatedDamage);

                // 데미지 효율 계산
                if (estimatedDamage > 0 && !canBypass)
                {
                    float afterDR = Math.Max(0, estimatedDamage - highestDR);
                    result.DamageEfficiency = afterDR / estimatedDamage;
                }
                else
                {
                    result.DamageEfficiency = 1.0f;
                }

                if (highestDR > 0)
                {
                    if (Main.VerboseOn) Main.Verbose($"[HitChance] DR: {target.CharacterName} has {result}");
                }
            }
            catch (Exception ex)
            {
                Main.Error($"[HitChanceCalculator] CalculateDamageReduction error: {ex.Message}");
                result.DamageEfficiency = 0.8f;
            }

            return result;
        }

        /// <summary>
        /// ★ v0.2.77: DR 타입 문자열 생성
        /// </summary>
        private static string GetDRTypeString(AddDamageResistancePhysical drSettings)
        {
            if (drSettings == null)
                return "-";

            var types = new List<string>();

            if (drSettings.BypassedByMagic)
                types.Add("Magic");
            if (drSettings.BypassedByMaterial)
            {
                if ((drSettings.Material & PhysicalDamageMaterial.ColdIron) != 0)
                    types.Add("Cold Iron");
                if ((drSettings.Material & PhysicalDamageMaterial.Silver) != 0)
                    types.Add("Silver");
                if ((drSettings.Material & PhysicalDamageMaterial.Adamantite) != 0)
                    types.Add("Adamantine");
            }
            if (drSettings.BypassedByAlignment)
            {
                if ((drSettings.Alignment & DamageAlignment.Good) != 0)
                    types.Add("Good");
                if ((drSettings.Alignment & DamageAlignment.Evil) != 0)
                    types.Add("Evil");
                if ((drSettings.Alignment & DamageAlignment.Lawful) != 0)
                    types.Add("Lawful");
                if ((drSettings.Alignment & DamageAlignment.Chaotic) != 0)
                    types.Add("Chaotic");
            }
            if (drSettings.BypassedByEpic)
                types.Add("Epic");

            return types.Count > 0 ? string.Join(" or ", types) : "-";
        }

        /// <summary>
        /// 타겟의 AC 가져오기 (타입별)
        /// </summary>
        public static int GetTargetAC(UnitEntityData target, AttackACType acType)
        {
            if (target == null)
                return 10;

            try
            {
                var stats = target.Stats;
                if (stats?.AC == null)
                    return 10;

                // CC 상태면 Flat-Footed AC 사용
                bool isFlatFooted = IsTargetFlatFooted(target);

                switch (acType)
                {
                    case AttackACType.Touch:
                        return stats.AC.Touch;

                    case AttackACType.FlatFooted:
                        return stats.AC.FlatFooted;

                    case AttackACType.Normal:
                    default:
                        // CC 걸린 상태면 Flat-Footed AC 사용 (더 낮음)
                        if (isFlatFooted)
                            return stats.AC.FlatFooted;
                        return stats.AC.ModifiedValue;
                }
            }
            catch (Exception ex)
            {
                Main.Error($"[HitChanceCalculator] GetTargetAC error: {ex.Message}");
                return 15; // 기본값
            }
        }

        /// <summary>
        /// 적중 확률을 0.0~1.0 범위로 계산
        /// </summary>
        public static float CalculateHitProbability(int attackBonus, int targetAC)
        {
            // 필요 굴림 = AC - 공격보너스
            int needToRoll = targetAC - attackBonus;

            // 자연 1 = 항상 실패 (5%)
            // 자연 20 = 항상 성공 (5%)
            if (needToRoll <= 1)
                return 0.95f;  // 1을 제외한 모든 굴림 성공
            if (needToRoll >= 20)
                return 0.05f;  // 20만 성공

            // (21 - 필요값) / 20
            // 예: need 10 = (21-10)/20 = 11/20 = 55%
            return (21 - needToRoll) / 20f;
        }

        #endregion

        #region Internal Calculation

        private static HitChanceResult CalculateAbilityHitChanceInternal(
            UnitEntityData attacker,
            UnitEntityData target,
            AbilityData ability)
        {
            var result = new HitChanceResult();

            try
            {
                var blueprint = Tactics.SpellDelivery.AttackBlueprint(ability);

                // 1. 공격 타입 확인 (Touch/Ranged Touch/Normal)
                bool reachTouch = Tactics.SpellDelivery.IsReachTouch(ability);
                bool isTouch = blueprint.GetComponent<AbilityDeliverTouch>() != null && !reachTouch;
                bool isRangedTouch = reachTouch || blueprint.GetComponent<AbilityDeliverProjectile>() != null &&
                                     IsRangedTouchAbility(blueprint);

                // 2. AC 타입 결정
                if (isTouch || isRangedTouch)
                {
                    result.ACType = AttackACType.Touch;
                }
                else if (IsTargetFlatFooted(target))
                {
                    result.ACType = AttackACType.FlatFooted;
                }
                else
                {
                    result.ACType = AttackACType.Normal;
                }

                // 3. 스펠이 공격 굴림을 요구하는지 확인
                bool requiresAttackRoll = isTouch || isRangedTouch ||
                                          blueprint.GetComponent<AbilityEffectRunAction>() != null &&
                                          HasAttackRollAction(blueprint);

                if (!requiresAttackRoll)
                {
                    // 세이브 기반 스펠 - 적중률 개념 없음 (100%)
                    result.HitChance = 1.0f;
                    result.AttackBonus = 0;
                    result.TargetAC = 0;
                    result.NeedToRoll = 0;
                    return result;
                }

                // 4. 터치 공격 보너스 계산
                // BAB + DEX (원거리 터치) 또는 BAB + STR (근접 터치)
                int bab = attacker.Stats.BaseAttackBonus?.ModifiedValue ?? 0;
                int additional = attacker.Stats.AdditionalAttackBonus?.ModifiedValue ?? 0;
                int abilityMod = isRangedTouch
                    ? (attacker.Stats.Dexterity?.Bonus ?? 0)
                    : (attacker.Stats.Strength?.Bonus ?? 0);

                result.AttackBonus = bab + abilityMod + additional;

                // 5. 타겟 AC 가져오기
                result.TargetAC = GetTargetAC(target, result.ACType);

                // 6. 적중 확률 계산
                result.NeedToRoll = result.TargetAC - result.AttackBonus;
                result.HitChance = CalculateHitProbability(result.AttackBonus, result.TargetAC);

                // 7. 스펠 크리티컬 없음 (대부분)
                result.CriticalChance = 0f;

                if (Main.VerboseOn) Main.Verbose($"[HitChance] Ability({(isTouch ? "Touch" : "Ranged")}): {ability.Name} " +
                           $"{attacker.CharacterName} vs {target.CharacterName} - {result}");
            }
            catch (Exception ex)
            {
                Main.Error($"[HitChanceCalculator] CalculateAbilityHitChance error: {ex.Message}");
                result.HitChance = 0.75f; // 스펠 기본값 높게
                result.AttackBonus = 15;
                result.TargetAC = 10;
            }

            return result;
        }

        #endregion

        #region Helper Methods

        /// <summary>
        /// 타겟이 Flat-Footed 상태인지 (CC 등)
        /// </summary>
        public static bool IsTargetFlatFooted(UnitEntityData target)
        {
            if (target == null)
                return false;

            try
            {
                var state = target.Descriptor?.State;
                if (state == null)
                    return false;

                // Flat-footed 조건들 (행동 불가 상태)
                return state.HasCondition(Kingmaker.UnitLogic.UnitCondition.Stunned) ||
                       state.HasCondition(Kingmaker.UnitLogic.UnitCondition.Paralyzed) ||
                       state.HasCondition(Kingmaker.UnitLogic.UnitCondition.Sleeping) ||
                       state.HasCondition(Kingmaker.UnitLogic.UnitCondition.Unconscious) ||
                       state.HasCondition(Kingmaker.UnitLogic.UnitCondition.Prone) ||
                       state.HasCondition(Kingmaker.UnitLogic.UnitCondition.Helpless);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 원거리 터치 공격인지 확인
        /// </summary>
        private static bool IsRangedTouchAbility(BlueprintAbility blueprint)
        {
            // SpellDescriptor나 이름으로 판별
            string name = blueprint.name?.ToLowerInvariant() ?? "";
            return name.Contains("ray") ||
                   name.Contains("scorching") ||
                   name.Contains("disintegrate") ||
                   name.Contains("enervation") ||
                   name.Contains("polar");
        }

        /// <summary>
        /// 능력이 공격 굴림을 요구하는지
        /// </summary>
        private static bool HasAttackRollAction(BlueprintAbility blueprint)
        {
            // 대부분의 터치/레이 스펠은 공격 굴림 필요
            // 세이브 기반 스펠은 불필요
            var runAction = blueprint.GetComponent<AbilityEffectRunAction>();
            if (runAction?.Actions?.Actions == null)
                return false;

            // ContextActionMeleeAttack, ContextActionRangedAttack 등이 있으면 true
            foreach (var action in runAction.Actions.Actions)
            {
                string typeName = action?.GetType().Name ?? "";
                if (typeName.Contains("Attack") || typeName.Contains("Touch"))
                    return true;
            }

            return false;
        }

        private static HitChanceResult CreateDefaultResult()
        {
            return new HitChanceResult
            {
                HitChance = 0.5f,
                CriticalChance = 0.05f,
                AttackBonus = 10,
                TargetAC = 15,
                ACType = AttackACType.Normal,
                NeedToRoll = 5
            };
        }

        #endregion

        #region Cache Management

        private static bool TryGetCached(string key, out HitChanceResult result)
        {
            float currentTime = Time.time;
            if (currentTime - _lastCacheTime > CACHE_DURATION)
            {
                _cache.Clear();
                _lastCacheTime = currentTime;
            }

            return _cache.TryGetValue(key, out result);
        }

        private static void CacheResult(string key, HitChanceResult result)
        {
            _cache[key] = result;
        }

        #endregion
    }
}
