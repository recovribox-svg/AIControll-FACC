// ★ v0.2.49: AoE 위험 지역 분석기
// ★ v0.2.59: NavMesh 검증 추가
// 유닛이 적대적 지역 효과(Grease, Entangle, 화염 지역 등) 안에 있는지 감지
// 이탈 필요 여부 및 안전한 방향 계산
using System;
using TurnBased.Controllers;
using System.Collections.Generic;
using System.Linq;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.View;
using UnityEngine;

namespace CompanionAI_Pathfinder.Analysis
{
    /// <summary>
    /// ★ v0.2.49: AoE 위험 지역 분석
    ///
    /// 감지 대상:
    /// - 적이 시전한 지역 효과 (화염, 산성, 독 등)
    /// - 이동 방해 효과 (Grease, Entangle, Web 등)
    /// - 지속 피해 지역 (Cloudkill, Blade Barrier 등)
    /// </summary>
    public static partial class AoeDangerAnalyzer
    {
        #region Constants


        #endregion

        #region Data Classes

        /// <summary>
        /// 개별 위험 효과 정보
        /// </summary>
        public class DangerousEffect
        {
            public AreaEffectEntityData AreaEffect { get; set; }
            public string Name { get; set; }
            public float DangerLevel { get; set; }
            public SpellDescriptor Descriptors { get; set; }
            public bool IsDamaging { get; set; }
            public bool IsMovementImpairing { get; set; }
            /// <summary>★ v0.3.17: chance the area affects the unit at all before it ends (its save, immunities, time).</summary>
            public float AffectChance { get; set; } = 1f;
            /// <summary>★ v0.3.18 (test11): rounds its effect lasts after a failed save, outside the area too (Stinking
            /// Cloud's nausea); 0 when it ends on leaving or is unknown.</summary>
            public float LingerRounds { get; set; }
            /// <summary>★ v1.0.6: the share of the danger the unit's spot avoids now, which walking into the area gives up: all of it
            /// for an area that stays where it is, less for one its bearer can bring along (AuraRules.AvoidedShare).</summary>
            public float EntryShare { get; set; } = 1f;
            /// <summary>★ v1.0.7 review3: the chance that an aura read from its own actions takes every action from a unit the
            /// moment it enters (a Vescavor's gibber): what the unit walked there for does not happen.</summary>
            public float EntryStop { get; set; }
            /// <summary>★ v1.0.7 review3: the chance that it then attacks whoever stands nearest (confusion).</summary>
            public float EntryTurn { get; set; }
            /// <summary>★ v1.0.6: what walking into it costs (<see cref="DangerLevel"/> times <see cref="EntryShare"/>).</summary>
            public float EntryDanger => DangerLevel * EntryShare;
        }

        #endregion

        #region Public Methods


        /// <summary>
        /// 특정 위치가 위험 지역인지 확인 (이동 계획용)
        /// </summary>
        public static bool IsPositionDangerous(UnitEntityData unit, Vector3 position)
        {
            if (unit == null)
                return false;

            try
            {
                var areaEffects = Game.Instance?.State?.AreaEffects;
                if (areaEffects == null)
                    return false;

                foreach (var aoe in areaEffects)
                {
                    if (!IsLive(aoe))
                        continue;

                    // 위치가 AoE 범위 안인지 확인
                    if (!Covers(aoe, position, unit.Corpulence))
                        continue;

                    // 유닛에게 위험한 AoE인지 확인
                    // ★ v1.0.6: an aura its foe carries around is a reason only when a round in it is a serious harm.
                    if (WalkingBearer(unit, aoe) != null ? AreaDangerOn(unit, aoe) >= 0.3f : IsEffectHarmfulToUnit(unit, aoe))
                        return true;
                }
            }
            catch (Exception ex)
            {
                Main.Error($"[AoeDanger] Error checking position: {ex.Message}");
            }

            return false;
        }

        /// <summary>
        /// ★ v0.3.14: the worst danger level (0..1) of the harmful areas a move from <paramref name="from"/> to
        /// <paramref name="to"/> would enter: the destination or a point on the straight path lies inside, and the unit
        /// is not already inside (entering is what triggers the save). Seelah walked into Orvath's Entangle to attack;
        /// turn-based moves never looked at areas. <paramref name="name"/> is the area's name for the decision log.
        /// </summary>
        public static float EnteringDanger(UnitEntityData unit, Vector3 from, Vector3 to, out string name) =>
            EnteringDanger(unit, from, to, out name, out _, out _);

        /// <summary>★ v0.8.0: also returns the worst entered area entity so blocked-lane dismissal can target that exact hazard.</summary>
        public static float EnteringDanger(UnitEntityData unit, Vector3 from, Vector3 to, out string name,
                                           out AreaEffectEntityData worstArea) =>
            EnteringDangerCore(unit, from, to, 0f, out name, out _, out _, out _, out _, out _, out _, out worstArea);

        /// <summary>★ v1.0.6: the same for areas that stay where they are. One that travels with a foe is no reason to refuse a walk:
        /// it comes to the unit wherever it goes (its danger is priced into the move, <see cref="DangerousEffect.EntryDanger"/>).</summary>
        public static float EnteringPlacedDanger(UnitEntityData unit, Vector3 from, Vector3 to, out string name,
                                                 out AreaEffectEntityData worstArea) =>
            EnteringDangerCore(unit, from, to, 0f, out name, out _, out _, out _, out _, out _, out _, out worstArea, placedOnly: true);

        /// <summary>
        /// ★ v0.3.15: also whether <paramref name="to"/> itself lies in the worst area (the unit would stay in it, saving
        /// every round) and the rounds that area has left.
        /// </summary>
        public static float EnteringDanger(UnitEntityData unit, Vector3 from, Vector3 to, out string name,
                                           out float roundsLeft, out bool endsInside) =>
            EnteringDanger(unit, from, to, out name, out roundsLeft, out endsInside, out _);

        /// <summary>
        /// ★ v0.3.17: also the chance an area that impedes movement (Grease, Entangle, Web) or applies hard control
        /// (Stinking Cloud's nausea) stops what the walk was for: its save failed, the unit falls, is held or cannot act. Seelah walked into Grease to
        /// attack the last Zombie, fell and never attacked; the price counted the rounds in the area, not the lost attack.
        /// </summary>
        public static float EnteringDanger(UnitEntityData unit, Vector3 from, Vector3 to, out string name,
                                           out float roundsLeft, out bool endsInside, out float stopChance) =>
            EnteringDanger(unit, from, to, out name, out roundsLeft, out endsInside, out stopChance, out _, out _, out _);

        /// <remarks>★ v0.3.18 (test10): <paramref name="movementOnly"/> - the worst area only hinders movement (Grease,
        /// Entangle, Web: no damage, no hard control, no poison, fear, stun, paralysis or death effect);
        /// <paramref name="affectChance"/> - the chance it affects the unit (its save, immunities, time left).</remarks>
        public static float EnteringDanger(UnitEntityData unit, Vector3 from, Vector3 to, out string name,
                                           out float roundsLeft, out bool endsInside, out float stopChance,
                                           out bool movementOnly, out float affectChance) =>
            EnteringDanger(unit, from, to, out name, out roundsLeft, out endsInside, out stopChance, out movementOnly, out affectChance, out _);

        /// <remarks>★ v0.3.18 (test11): <paramref name="lingerRounds"/> - how long the worst area's effect lasts after a
        /// failed save, outside it too (see <see cref="DangerousEffect.LingerRounds"/>).</remarks>
        public static float EnteringDanger(UnitEntityData unit, Vector3 from, Vector3 to, out string name,
                                           out float roundsLeft, out bool endsInside, out float stopChance,
                                           out bool movementOnly, out float affectChance, out float lingerRounds) =>
            EnteringDangerCore(unit, from, to, 0f, out name, out roundsLeft, out endsInside, out stopChance, out movementOnly,
                out affectChance, out lingerRounds, out _);

        /// <summary>★ v0.8.0: also returns the worst entered area entity alongside full entry danger parameters.</summary>
        public static float EnteringDanger(UnitEntityData unit, Vector3 from, Vector3 to, out string name,
                                           out float roundsLeft, out bool endsInside, out float stopChance,
                                           out bool movementOnly, out float affectChance, out float lingerRounds,
                                           out AreaEffectEntityData worstArea) =>
            EnteringDangerCore(unit, from, to, 0f, out name, out roundsLeft, out endsInside, out stopChance, out movementOnly,
                out affectChance, out lingerRounds, out worstArea);

        /// <summary>★ v0.6.70 review1: danger of a walk when checked with <paramref name="margin"/> metres of extra body clearance.</summary>
        public static float EnteringDanger(UnitEntityData unit, Vector3 from, Vector3 to, float margin, out string name) =>
            EnteringDangerCore(unit, from, to, margin, out name, out _, out _, out _, out _, out _, out _, out _);

        private static float EnteringDangerCore(UnitEntityData unit, Vector3 from, Vector3 to, float margin, out string name,
                                                out float roundsLeft, out bool endsInside, out float stopChance,
                                                out bool movementOnly, out float affectChance, out float lingerRounds,
                                                out AreaEffectEntityData worstArea, bool placedOnly = false)
        {
            lingerRounds = 0f;
            movementOnly = false;
            affectChance = 0f;
            bool otherKind = false;   // ★ (review) another entered area does more than hinder movement
            name = null;
            roundsLeft = 0f;
            endsInside = false;
            stopChance = 0f;
            worstArea = null;
            float worst = 0f;
            if (unit == null) return 0f;
            float extra = Math.Max(0f, margin);
            float body = unit.Corpulence + extra;
            try
            {
                var areaEffects = Game.Instance?.State?.AreaEffects;
                if (areaEffects == null) return 0f;
                float length = Vector3.Distance(from, to);
                int samples = Math.Max(1, Mathf.CeilToInt(length / 1f));
                foreach (var aoe in areaEffects)
                {
                    if (!IsLive(aoe)) continue;
                    if (IsUnitInsideEffect(unit, aoe)) continue;
                    bool enters = false;
                    for (int i = 1; i <= samples && !enters; i++)
                        enters = Covers(aoe, Vector3.Lerp(from, to, i / (float)samples), body);
                    if (!enters || placedOnly && WalkingBearer(unit, aoe) != null) continue;
                    var danger = EvaluateEffectDanger(unit, aoe, quiet: true);
                    // Hard control (Stinking Cloud's nausea, sleep, paralysis) also takes away the attack after the walk.
                    if (danger != null && danger.DangerLevel > 0f &&
                        (danger.IsMovementImpairing || ControlOf(aoe) == CompanionAI_Pathfinder.Tactics.ControlStrength.Hard))
                        stopChance = 1f - (1f - stopChance) * (1f - Mathf.Clamp01(danger.AffectChance));
                    // ★ v1.0.7 review3: and an aura that confuses whoever enters it, also one its bearer can bring along: later
                    // is not now, and now the action is lost. Priced by what staying out avoids (a tenth, a metre before the
                    // edge), a Vrock walked into a gibber it failed to resist 60 % of the time and turned on its own side.
                    else if (danger != null && danger.DangerLevel > 0f && danger.EntryStop > 0f)
                        stopChance = 1f - (1f - stopChance) * (1f - Mathf.Clamp01(danger.EntryStop));
                    if (danger != null && danger.DangerLevel > 0f && !IsMovementOnly(danger, aoe)) otherKind = true;
                    if (danger == null) continue;
                    float entryDanger = danger.EntryStop > 0f ? Math.Max(danger.EntryDanger, 0.01f) : danger.EntryDanger;
                    if (entryDanger <= worst) continue;
                    worst = entryDanger;
                    worstArea = aoe;
                    name = aoe.Context?.SourceAbilityContext?.Ability?.Name ?? danger.Name;
                    endsInside = Covers(aoe, to, body);
                    roundsLeft = RoundsToStay(unit, aoe);
                    movementOnly = IsMovementOnly(danger, aoe);
                    affectChance = Mathf.Clamp01(danger.AffectChance);
                    lingerRounds = danger.LingerRounds;
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[AoeDanger] entering check {unit.CharacterName}: {ex.Message}");
            }
            if (otherKind) movementOnly = false;
            // ★ v0.3.18 (test10): an ally's area that is about to land (real time).
            var pending = extra > 0f ? PendingOnWay(unit, from, to, extra) : PendingOnWay(unit, from, to);
            if (pending != null && pending.Danger * 0.5f > worst)
            {
                // The save is not known yet: half the danger and half a stop chance, as for an even save.
                worst = pending.Danger * 0.5f;
                worstArea = null;
                name = pending.Name + (pending.Burst ? " (about to land)" : " (being cast)");
                endsInside = extra > 0f ? PendingCovers(pending, unit, to, extra) : PendingCovers(pending, unit, to);
                roundsLeft = pending.Burst || pending.Shape != null ? 1f : 10f;   // ★ burst aim: a burst strikes once (a cone too)
                movementOnly = pending.MovementOnly;
                affectChance = 0.5f;
                if (pending.MovementOnly) stopChance = 1f - (1f - stopChance) * 0.5f;
            }
            return worst;
        }

        /// <summary>
        /// ★ v0.3.28 test 7: the chance the areas <paramref name="unit"/> stands in hold it this round - knock it down or
        /// keep it in place (Grease, Entangle, Web) or take its actions (hard control): its failed save, as for a unit
        /// walking in (<see cref="EnteringDanger(UnitEntityData, Vector3, Vector3, out string, out float, out bool, out float)"/>),
        /// which leaves out the areas a unit is already inside. Asked of enemies: one in the party's Grease must stay up to
        /// walk out of it and attack. <paramref name="name"/>: the area that holds it most.
        /// </summary>
        public static float HeldInsideChance(UnitEntityData unit, out string name)
        {
            name = null;
            float held = 0f, most = 0f;
            if (unit == null) return 0f;
            try
            {
                var areaEffects = Game.Instance?.State?.AreaEffects;
                if (areaEffects == null) return 0f;
                foreach (var aoe in areaEffects)
                {
                    if (!IsLive(aoe) || !IsUnitInsideEffect(unit, aoe)) continue;
                    var danger = EvaluateEffectDanger(unit, aoe, quiet: true);
                    if (danger == null || !(danger.DangerLevel > 0f)) continue;
                    if (!danger.IsMovementImpairing && ControlOf(aoe) != CompanionAI_Pathfinder.Tactics.ControlStrength.Hard) continue;
                    float chance = Mathf.Clamp01(danger.AffectChance);
                    held = 1f - (1f - held) * (1f - chance);
                    if (chance > most)
                    {
                        most = chance;
                        name = aoe.Context?.SourceAbilityContext?.Ability?.Name ?? danger.Name;
                    }
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[AoeDanger] held-inside check {unit.CharacterName}: {ex.Message}");
            }
            return held;
        }

        /// <summary>
        /// ★ v0.3.19 (test9): the worst harmful area <paramref name="unit"/> would newly overlap where it stands with a
        /// body of <paramref name="corpulence"/> - an area holds a unit by its body (AreaEffectView.Contains: Shape.Contains
        /// with the unit's Corpulence, which grows with its size). Camellia's Enlarge Person on Seelah, who stood at the edge
        /// of Orvath's Grease, put her in it: the Grease knocked her down at the start of her next two turns and she was
        /// beaten unconscious where she lay (0.3.19-test8 turn-based log). Out values as for <see cref="EnteringDanger"/>.
        /// </summary>
        public static float GrowingDanger(UnitEntityData unit, float corpulence, out string name, out float roundsLeft,
                                          out bool movementOnly, out float affectChance, out float lingerRounds)
        {
            name = null;
            roundsLeft = 0f;
            movementOnly = false;
            affectChance = 0f;
            lingerRounds = 0f;
            float worst = 0f;
            if (unit == null || corpulence <= unit.Corpulence + 0.01f) return 0f;
            try
            {
                var areaEffects = Game.Instance?.State?.AreaEffects;
                if (areaEffects == null) return 0f;
                foreach (var aoe in areaEffects)
                {
                    if (!IsLive(aoe) || IsUnitInsideEffect(unit, aoe)) continue;
                    if (!Covers(aoe, unit.Position, corpulence)) continue;
                    var danger = EvaluateEffectDanger(unit, aoe, quiet: true);
                    if (danger == null || danger.DangerLevel <= worst) continue;
                    worst = danger.DangerLevel;
                    name = aoe.Context?.SourceAbilityContext?.Ability?.Name ?? danger.Name;
                    roundsLeft = RoundsLeft(aoe);
                    movementOnly = IsMovementOnly(danger, aoe);
                    affectChance = Mathf.Clamp01(danger.AffectChance);
                    lingerRounds = danger.LingerRounds;
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[AoeDanger] growing check {unit.CharacterName}: {ex.Message}");
            }
            return worst;
        }

        /// <summary>
        /// ★ v0.3.18 (test10): area spells a party member has been ordered to cast in real time and that have not landed
        /// yet. Real time decides for everyone at once: Camellia walked at the Forsaken Kobold Archer 12 lines after Orvath
        /// was ordered to put Grease on it, before the area existed, and lay prone for nearly the whole fight. While the
        /// cast's command runs (at most 8 s), its circle counts as the area it will be. Turn-based never has one: only
        /// one unit acts at a time and its cast lands before the next decides.
        /// </summary>
        private sealed class PendingArea
        {
            public Vector3 Point;
            public float Radius;
            public string Name;
            public float Danger;
            public bool MovementOnly;
            public Kingmaker.UnitLogic.Commands.Base.UnitCommand Command;
            public double Until;
            /// <summary>★ burst aim: a burst that lands after its cast goes off - kept until it lands, not until the
            /// command ends (TacticalEngine.Burst.cs, BurstWatch); it strikes once.</summary>
            public bool Burst;
            /// <summary>★ v0.6.0 review6 (items2 playtest): a cone or line being cast - the native recipient test of its aim
            /// (ProjectileArea) instead of a circle. It strikes once, as its projectile sweeps; kept a moment after the cast.</summary>
            public CompanionAI_Pathfinder.Tactics.IProjectileArea Shape;
            /// <summary>★ v1.0.3 review5 (author): whom the cast does nothing to, asked once per unit (<see cref="PendingSpares"/>).</summary>
            public readonly Dictionary<UnitEntityData, bool> Spares = new Dictionary<UnitEntityData, bool>();
            public double ActedAt = double.NaN;
        }

        /// <summary>★ v0.6.0 review6: how long a cone or line stays pending after its cast has acted (its projectile's sweep).</summary>
        private const double ShapeSettleSeconds = 1.0d;

        /// <summary>
        /// ★ v0.6.0 review6 (items2 playtest): a cone or line an AI unit has been ordered to cast in real time. The other AI
        /// units' walks price walking into it (PendingOnWay) with the native recipient test of its aim, which leaves out
        /// whoever the cast cannot affect (Selective, enemy-only). In the items2 log Camellia was sent to a Coup de Grace
        /// 0.5 s before a Shadow Demon's Dragon's Breath went off and walked into it (24 acid). Real time only.
        /// </summary>
        internal static void RegisterPendingProjectile(CompanionAI_Pathfinder.Tactics.IProjectileArea shape, Vector3 origin, string name,
                                                       bool damaging, bool controls, Kingmaker.UnitLogic.Commands.Base.UnitCommand command)
        {
            if (shape == null || command == null || !shape.IsValid || !(shape.Range > 0f) || CombatController.IsInTurnBasedCombat()) return;
            Prune();
            Pending.Add(new PendingArea
            {
                Point = origin, Radius = shape.Range, Name = name, Command = command, Until = Now + 8d, Shape = shape,
                Danger = Math.Max(0.3f, (damaging ? 0.6f : 0f) + (controls ? 0.4f : 0f)), MovementOnly = false
            });
        }

        /// <summary>
        /// ★ v1.0.3 review5 (author): an area on its way does nothing to a unit it will not take in (flying over a pit or Grease,
        /// immune to its descriptor) or that is immune to everything it does - the test the areas already lying there have. The
        /// ones that spare allies (Selective, enemies only) are never shared.
        /// </summary>
        private static bool PendingSpares(PendingArea area, UnitEntityData unit)
        {
            if (area.Spares.TryGetValue(unit, out bool known)) return known;
            bool spares = false;
            try
            {
                var ability = (area.Command as Kingmaker.UnitLogic.Commands.UnitUseAbility)?.Ability;
                var profile = ability != null ? CompanionAI_Pathfinder.Tactics.AbilityProfile.Get(ability) : null;
                if (profile != null && profile.Fusion == null)
                {
                    var context = CompanionAI_Pathfinder.Tactics.CombatMath.SrContext(ability);
                    var caster = ability.Caster?.Unit;
                    bool Harmless(AreaEffects effects) => effects != null && ImmuneToEffects(unit, effects, context, caster);
                    var areas = profile.SpawnedAreas.ToList();
                    if (areas.Count > 0)
                        spares = !profile.DealsDamage && areas.All(a =>
                            !CompanionAI_Pathfinder.Tactics.AreaEntry.Admits(unit, ability, a) || Harmless(AreaEffectsOf(a)));
                    else
                    {
                        var buffs = new List<Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff>();
                        var damage = new List<Kingmaker.UnitLogic.Mechanics.Actions.ContextActionDealDamage>();
                        var run = Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<Kingmaker.UnitLogic.Abilities.Components.AbilityEffectRunAction>(ability.Blueprint);
                        if (run != null && ReadAreaActions(run.Actions, buffs, damage, 0) && buffs.Count + damage.Count > 0)
                            spares = Harmless(new AreaEffects { Buffs = buffs.ToArray(), Damage = damage.ToArray() });
                    }
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[AoeDanger] {area.Name} on its way: whom it spares not read - {ex.Message}");
            }
            area.Spares[unit] = spares;
            return spares;
        }

        /// <summary>The pending area covers <paramref name="unit"/> standing at <paramref name="at"/>.</summary>
        private static bool PendingCovers(PendingArea area, UnitEntityData unit, Vector3 at)
        {
            if (area.Shape != null) return area.Shape.ReachesAt(unit, at);
            Vector3 d = at - area.Point;
            d.y = 0f;
            return d.magnitude <= area.Radius + unit.Corpulence;
        }

        private static bool PendingCovers(PendingArea area, UnitEntityData unit, Vector3 at, float margin)
        {
            if (area.Shape != null) return area.Shape.ReachesAt(unit, at);
            Vector3 d = at - area.Point;
            d.y = 0f;
            return d.magnitude <= area.Radius + unit.Corpulence + Math.Max(0f, margin);
        }

        private static readonly List<PendingArea> Pending = new List<PendingArea>();

        private static double Now => Game.Instance?.TimeController?.GameTime.TotalSeconds ?? 0d;

        public static void RegisterPending(Vector3 point, float radius, string name, bool damaging, bool controls, bool movementOnly,
                                           Kingmaker.UnitLogic.Commands.Base.UnitCommand command)
        {
            if (command == null || radius <= 0f || CombatController.IsInTurnBasedCombat()) return;
            Prune();
            Pending.Add(new PendingArea
            {
                Point = point, Radius = radius, Name = name, Command = command, Until = Now + 8d,
                Danger = Math.Max(0.3f, (damaging ? 0.6f : 0f) + (controls ? 0.4f : 0f)),
                MovementOnly = movementOnly && !damaging
            });
        }

        /// <summary>
        /// ★ burst aim (A4, author-approved): a burst an AI unit has been ordered to cast, which can hurt allies and lands
        /// <paramref name="seconds"/> from now at <paramref name="point"/> (its walk, cast, delay and flight). The other AI
        /// units' walks price it as an area about to land (PendingOnWay) until it has landed. Real time only.
        /// </summary>
        public static void RegisterPendingBurst(Vector3 point, float radius, string name, bool damaging, bool controls,
                                                Kingmaker.UnitLogic.Commands.Base.UnitCommand command, float seconds)
        {
            if (command == null || radius <= 0f || CombatController.IsInTurnBasedCombat()) return;
            Prune();
            float keep = Math.Min(CompanionAI_Pathfinder.Tactics.BurstRules.MaxPendingSeconds,
                                  Math.Max(0f, seconds) + CompanionAI_Pathfinder.Tactics.BurstRules.LandingMarginSeconds);
            Pending.Add(new PendingArea
            {
                Point = point, Radius = radius, Name = name, Command = command, Until = Now + keep, Burst = true,
                Danger = Math.Max(0.3f, (damaging ? 0.6f : 0f) + (controls ? 0.4f : 0f)), MovementOnly = false
            });
        }

        /// <summary>★ burst aim: the burst of <paramref name="command"/> went off and lands <paramref name="seconds"/> from now.</summary>
        /// <returns>False when no pending burst of <paramref name="command"/> is kept any more (the caller registers it again).</returns>
        public static bool PendingBurstLandsIn(Kingmaker.UnitLogic.Commands.Base.UnitCommand command, float seconds)
        {
            if (command == null) return true;
            double until = Now + Math.Min(CompanionAI_Pathfinder.Tactics.BurstRules.MaxPendingSeconds,
                                          Math.Max(0f, seconds) + CompanionAI_Pathfinder.Tactics.BurstRules.LandingMarginSeconds);
            bool found = false;
            foreach (var p in Pending)
                if (p.Burst && ReferenceEquals(p.Command, command)) { p.Until = until; found = true; }
            return found;
        }

        public static void ClearPending() => Pending.Clear();

        /// <summary>
        /// ★ (review) a live area harmful to <paramref name="unit"/>, or a pending one, lies within <paramref name="radius"/>
        /// of <paramref name="center"/>: only then is a real-time walk worth checking.
        /// </summary>
        public static bool HarmfulAreaNear(UnitEntityData unit, Vector3 center, float radius)
        {
            try
            {
                Prune();
                foreach (var p in Pending)
                    if (Vector3.Distance(p.Point, center) <= radius + p.Radius) return true;
                var areaEffects = Game.Instance?.State?.AreaEffects;
                if (areaEffects == null) return false;
                foreach (var aoe in areaEffects)
                {
                    if (!IsLive(aoe)) continue;
                    float size = 10f;
                    try { size = aoe.Blueprint.Size.Meters; } catch { }
                    if (Vector3.Distance(aoe.Position, center) > radius + size) continue;
                    if (IsEffectHarmfulToUnit(unit, aoe)) return true;
                }
            }
            catch
            {
                return true;   // unsure: check the walk
            }
            return false;
        }

        private static void Prune()
        {
            double now = Now;
            // ★ burst aim: a burst's command ends when it goes off; its burst stays pending until it lands. One that ended
            // without going off (cancelled, failed) is dropped.
            // ★ v0.6.0 review6: a cone or line that has acted stays a moment longer, while its projectile sweeps.
            foreach (var p in Pending)
                if (p.Shape != null && p.Command != null && p.Command.IsActed && double.IsNaN(p.ActedAt))
                {
                    p.ActedAt = now;
                    p.Until = Math.Min(p.Until, now + ShapeSettleSeconds);
                }
            Pending.RemoveAll(p => p.Command == null || now > p.Until ||
                                   p.Command.IsFinished && !((p.Burst || p.Shape != null) && p.Command.IsActed) ||
                                   p.Shape != null && !p.Shape.IsValid);
        }

        /// <summary>The pending area <paramref name="from"/> → <paramref name="to"/> walks into (real time), or null.</summary>
        private static PendingArea PendingOnWay(UnitEntityData unit, Vector3 from, Vector3 to)
        {
            if (Pending.Count == 0 || CombatController.IsInTurnBasedCombat()) return null;
            Prune();
            float length = Vector3.Distance(from, to);
            int samples = Math.Max(1, Mathf.CeilToInt(length / 1f));
            foreach (var area in Pending)
            {
                if (PendingCovers(area, unit, from) || PendingSpares(area, unit)) continue;   // already inside: entering is what matters
                for (int i = 1; i <= samples; i++)
                    if (PendingCovers(area, unit, Vector3.Lerp(from, to, i / (float)samples))) return area;
            }
            return null;
        }

        private static PendingArea PendingOnWay(UnitEntityData unit, Vector3 from, Vector3 to, float margin)
        {
            if (Pending.Count == 0 || CombatController.IsInTurnBasedCombat()) return null;
            Prune();
            float length = Vector3.Distance(from, to);
            int samples = Math.Max(1, Mathf.CeilToInt(length / 1f));
            foreach (var area in Pending)
            {
                if (PendingCovers(area, unit, from) || PendingSpares(area, unit)) continue;
                for (int i = 1; i <= samples; i++)
                    if (PendingCovers(area, unit, Vector3.Lerp(from, to, i / (float)samples), margin)) return area;
            }
            return null;
        }

        /// <summary>★ v0.3.18 (test10): an area whose only harm is to movement (a fall, being held in place).</summary>
        private static bool IsMovementOnly(DangerousEffect danger, AreaEffectEntityData aoe)
        {
            const SpellDescriptor other = SpellDescriptor.Death | SpellDescriptor.Poison | SpellDescriptor.Stun |
                                          SpellDescriptor.Paralysis | SpellDescriptor.Fear;
            if (!danger.IsMovementImpairing || danger.IsDamaging || (danger.Descriptors & other) != 0) return false;
            var profile = SourceProfile(aoe);
            // ★ (review) the spawning ability's own analysis decides when it is known: no damage of any kind (Spike Growth's
            // piercing damage has no damage descriptor), no hard control, and nothing but a fall (not Entangle or Web, which
            // hold a unit for rounds; not a blinding or sickening cloud).
            if (profile == null) return ControlOf(aoe) != CompanionAI_Pathfinder.Tactics.ControlStrength.Hard;
            return !profile.DealsDamage && profile.ControlStrength != CompanionAI_Pathfinder.Tactics.ControlStrength.Hard &&
                   profile.OnlyKnocksDown;
        }

        /// <summary>★ v0.3.14: the harmful areas a unit stands in (<see cref="InsideDanger"/>).</summary>
        public sealed class AreasInside
        {
            public readonly List<AreaEffectEntityData> Areas = new List<AreaEffectEntityData>();
            /// <summary>Worst area's danger level plus a quarter of the others' (0 when none).</summary>
            public float Danger;
            /// <summary>The worst area's name, for the decision log.</summary>
            public string Name;
            /// <summary>★ v0.3.18 (review): rounds the worst area still lasts (as for entering one).</summary>
            public float RoundsLeft;
            /// <summary>★ v0.3.18 (test10): the worst area only hinders movement (see EnteringDanger).</summary>
            public bool MovementOnly;
            /// <summary>★ v0.3.18 (test10): the chance the worst area affects the unit.</summary>
            public float AffectChance;

            /// <summary>Logical body radius for legacy shape forecasts; cylinder/box exits read the actual sphere collider.</summary>
            public float Corpulence;

            /// <summary>
            /// Legacy shape forecast against the logical body (AreaEffectView.Contains). Scoped exits instead use
            /// ReadExitSpace: native cylinder/box membership comes from the physics-bound query. ★ test5: centre distance
            /// without the body sent Orvath out of a Stinking Cloud in three walks (3.3 m, 1.6 m, 1.0 m).
            /// </summary>
            public bool IsOutside(Vector3 point) => Areas.All(a => !Covers(a, point, Corpulence));

            /// <summary>Registered area membership can lag a move. Only the scoped exit search sets this.</summary>
            internal bool ExitCurrentClear;

            /// <summary>★ v1.0.6: one for each of <see cref="Areas"/>: its danger, and the foe it travels with when that one can
            /// walk after the unit.</summary>
            internal readonly List<KeyValuePair<float, UnitEntityData>> Carried = new List<KeyValuePair<float, UnitEntityData>>();

            /// <summary>★ v1.0.6: the share of the danger leaving to <paramref name="spot"/> really avoids: all of an area on the
            /// ground, and of one that travels with a foe what that foe cannot bring back with its next move; weighed as
            /// <see cref="Danger"/> adds them (the worst in full, a quarter of the others).</summary>
            public float AvoidedAt(Vector3 spot, UnitEntityData unit)
            {
                int worst = -1;
                for (int i = 0; i < Carried.Count; i++)
                    if (worst < 0 || Carried[i].Key > Carried[worst].Key) worst = i;
                float all = 0f, avoided = 0f;
                for (int i = 0; i < Carried.Count; i++)
                {
                    float danger = Carried[i].Key * (i == worst ? 1f : 0.25f);
                    all += danger;
                    avoided += Carried[i].Value == null ? danger : danger * AvoidedShare(Areas[i], Carried[i].Value, unit, spot);
                }
                return all > 0f ? avoided / all : 1f;
            }
        }

        /// <summary>
        /// ★ v0.3.14: the harmful areas <paramref name="unit"/> is standing in, rated like <see cref="EnteringDanger"/>
        /// (same danger levels), without logging. Turn-based moves only priced walking into an area; nothing ever
        /// considered walking out of the one the unit stood in (Orvath, nauseated in a Stinking Cloud).
        /// </summary>
        public static AreasInside InsideDanger(UnitEntityData unit)
        {
            var result = new AreasInside();
            if (unit == null) return result;
            result.Corpulence = unit.Corpulence;
            try
            {
                var areaEffects = Game.Instance?.State?.AreaEffects;
                if (areaEffects == null) return result;
                float worst = 0f, rest = 0f;
                foreach (var aoe in areaEffects)
                {
                    if (!IsLive(aoe)) continue;
                    if (!IsUnitInsideEffect(unit, aoe)) continue;
                    var danger = EvaluateEffectDanger(unit, aoe, quiet: true);
                    if (danger == null || danger.DangerLevel <= 0f) continue;
                    result.Areas.Add(aoe);
                    result.Carried.Add(new KeyValuePair<float, UnitEntityData>(danger.DangerLevel, WalkingBearer(unit, aoe)));
                    if (danger.DangerLevel > worst)
                    {
                        rest += worst;
                        worst = danger.DangerLevel;
                        result.Name = aoe.Context?.SourceAbilityContext?.Ability?.Name ?? danger.Name;
                        result.RoundsLeft = RoundsToStay(unit, aoe);
                        result.MovementOnly = IsMovementOnly(danger, aoe);
                        result.AffectChance = Mathf.Clamp01(danger.AffectChance);
                    }
                    else rest += danger.DangerLevel;
                }
                result.Danger = worst + 0.25f * rest;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[AoeDanger] inside check {unit.CharacterName}: {ex.Message}");
            }
            return result;
        }

        /// <summary>
        /// ★ v0.5.0 audit (PERF-02): allocation-free count of live harmful areas <paramref name="unit"/> currently
        /// stands in, used by RealTimeTactics.SnapshotOf every 0.5 s quiet tick without building AreasInside/HashSet.
        /// </summary>
        public static int CountInsideDanger(UnitEntityData unit)
        {
            if (unit == null) return 0;
            int count = 0;
            try
            {
                var areaEffects = Game.Instance?.State?.AreaEffects;
                if (areaEffects == null) return 0;
                foreach (var aoe in areaEffects)
                {
                    if (!IsLive(aoe)) continue;
                    if (!IsUnitInsideEffect(unit, aoe)) continue;
                    var danger = EvaluateEffectDanger(unit, aoe, quiet: true);
                    if (danger != null && danger.DangerLevel > 0f) count++;
                }
            }
            catch { }
            return count;
        }

        #endregion

        #region Private Methods

        /// <summary>
        /// ★ v0.3.14 (test5): an area that still acts: in the game, not ended, with its view (its shape) loaded. An ended
        /// area can stay in the state's list for a while with its last list of units inside.
        /// </summary>
        private static bool IsLive(AreaEffectEntityData aoe)
        {
            try
            {
                return aoe != null && aoe.IsInGame && !aoe.IsEnded && CompanionAI_Pathfinder.Tactics.AreaEntry.CanHoldUnits(aoe.Blueprint) &&
                       (aoe.View != null || aoe.Blueprint?.Shape == AreaEffectShape.AllArea);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>The unit is inside the area now (the game's own list, live areas only).</summary>
        private static bool IsUnitInsideEffect(UnitEntityData unit, AreaEffectEntityData aoe)
        {
            if (!IsLive(aoe)) return false;
            try
            {
                return aoe.InGameUnitsInside?.Contains(unit) ?? false;
            }
            catch
            {
                return Covers(aoe, unit.Position, unit.Corpulence);
            }
        }

        /// <summary>
        /// coverage7 follow-ups: how much <paramref name="aoe"/> works against <paramref name="unit"/> each round it stays inside
        /// (EvaluateEffectDanger's level: its content times the chance it affects the unit, 0..1); 0 when it does not.
        /// </summary>
        public static float AreaDangerOn(UnitEntityData unit, AreaEffectEntityData aoe)
        {
            if (unit == null || !IsLive(aoe)) return 0f;
            try { return EvaluateEffectDanger(unit, aoe, quiet: true)?.DangerLevel ?? 0f; }
            catch { return 0f; }
        }

        /// <summary>The exact point predicate used by ContextActionDispelMagic.RunAction, without the movement
        /// planner's body-size or missing-view radius fallback.</summary>
        public static bool DispelCoversPoint(AreaEffectEntityData aoe, Vector3 point) =>
            IsLive(aoe) && aoe.Blueprint?.Shape != AreaEffectShape.AllArea && aoe.View?.Shape != null && aoe.View.Contains(point);

        /// <summary>
        /// ★ v0.5.50 review: ContextActionDispelMagic.RunAction's point branch calls areaEffect.View.Contains(point) on every
        /// area in the game's list that is not AllArea; AreaEffectView.Contains reads Shape, which InitShape leaves null for
        /// a shape it does not build (a modded area's unset shape logs "invalid shape, cannot create view"). The native scan
        /// throws there and GameAction.Run ends the action: no later area is reached. The v0.5.50 log's
        /// "Dispel Magic (Point): not evaluated - NullReferenceException" (Babau, with Grease and a bomb's area out).
        /// </summary>
        public static bool PointQueryThrows(AreaEffectEntityData aoe)
        {
            try
            {
                if (aoe?.Blueprint == null || aoe.Blueprint.Shape == AreaEffectShape.AllArea) return false;
                return aoe.View == null || aoe.View.Shape == null;
            }
            catch { return true; }
        }

        /// <summary>
        /// ★ v0.8.0: true when a live caster-owned area is harmful or a movement-impairing pit that should be
        /// dismissed when the opt-in post-combat cleanup toggle is enabled. Spares helpful party buffs, Selective-safe
        /// non-pit areas, AllArea ambient zones, and unit-attached auras.
        /// </summary>
        public static bool IsPartyHazardForPostCombatDismiss(AreaEffectEntityData aoe, UnitEntityData caster)
        {
            if (caster == null || !IsLive(aoe)) return false;
            try
            {
                if (aoe.Blueprint == null || aoe.Blueprint.Shape == AreaEffectShape.AllArea) return false;
                if (aoe.View?.Shape == null || aoe.View.OnUnit) return false;
                if (IsEffectHarmfulToUnit(caster, aoe)) return true;
                return aoe.Blueprint.AffectEnemies &&
                       Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AreaEffectPit>(aoe.Blueprint) != null;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>coverage7 follow-ups: the unit stands in some live area now (the game's own list of units inside).</summary>
        public static bool InAnyLiveArea(UnitEntityData unit)
        {
            try
            {
                var areaEffects = Game.Instance?.State?.AreaEffects;
                if (unit == null || areaEffects == null) return false;
                foreach (var aoe in areaEffects)
                    if (IsLive(aoe) && aoe.Blueprint?.Shape != AreaEffectShape.AllArea && IsUnitInsideEffect(unit, aoe)) return true;
            }
            catch { }
            return false;
        }

        /// <summary>★ v0.3.28 test 15: <see cref="Covers"/> for a live area the caller found itself (a swarm's space,
        /// CombatMath.SwarmStrikes).</summary>
        public static bool CoversPoint(AreaEffectEntityData aoe, Vector3 point, float corpulence) => IsLive(aoe) && Covers(aoe, point, corpulence);

        /// <summary>
        /// ★ v0.3.14 (test5): a body of radius <paramref name="corpulence"/> standing at <paramref name="point"/> overlaps
        /// the area: the legacy shape forecast (AreaEffectView.Contains uses Shape.Contains(position, corpulence)).
        /// Cylinder/box native membership instead uses entity-bounds queries; scoped exit planning handles that separately.
        /// Falls back to the blueprint's radius.
        /// </summary>
        private static bool Covers(AreaEffectEntityData aoe, Vector3 point, float corpulence)
        {
            try
            {
                if (aoe.Blueprint?.Shape == AreaEffectShape.AllArea) return true;
                var shape = aoe.View?.Shape;
                if (shape != null) return shape.Contains(point, corpulence);
                Vector3 center = aoe.Position;
                return Vector3.Distance(point, center) <= (aoe.Blueprint?.Size.Meters ?? 0f) + corpulence;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// AoE가 유닛에게 위험한지 판단
        /// </summary>
        private static bool IsEffectHarmfulToUnit(UnitEntityData unit, AreaEffectEntityData aoe)
        {
            try
            {
                var context = aoe.Context;
                if (context == null)
                    return false;

                // ★ v0.3.28 test 15: a swarm's space is priced by the swarm's own model where it strikes (CombatMath.Swarms.cs,
                // the danger at a spot); read here too by its descriptor, it would count twice and hold units off it as an area.
                if (CompanionAI_Pathfinder.Tactics.CombatMath.IsSwarmTargetArea(aoe.Blueprint))
                    return false;

                // 시전자 확인
                var caster = context.MaybeCaster;
                var blueprint = aoe.Blueprint;

                // ★ v0.8.0 review2: sides by the game's own target rule (AreaEffectEntityData.IsSuitableTargetType): a unit is
                // the caster's foe when the caster counts it as an enemy or it is neutral, and a foe is reached only when the
                // area targets enemies (m_TargetType != Ally); a friend only when it targets allies (m_TargetType != Enemy)
                // and Selective left allies in (m_CanAffectAllies). Before, sides were compared by IsPlayerFaction and an
                // enemy's area that targets only its enemies (Eyes of the Bodak, Frightful Presence, Repulsion, Death Knell,
                // the Sithhud seals - 76 stock areas) read as safe for the party, while an enemy's ally-only aura read as
                // harmful. The same reading made the party's enemy-only areas count as harming no enemy inside them.
                // ★ v1.0.2 (v1.0.1 playtest): an area does nothing to a unit immune to every buff it gives and every damage it
                // deals (RuleCanApplyBuff: BuffDescriptorImmunity, SpecificBuffImmunity and the mods' read ones; energy immunity).
                // The party was immune to Seelah's Cloudkill (Poison; the combat log: "immune to Cloudkill"), and allies still
                // walked out of it 23 times and were held back by it 18 times.
                if (ImmuneToAreaEffects(unit, aoe))
                    return false;
                // ★ v1.0.3 review5: nor to a unit it never takes in (flying over a pit or Grease, immune to its descriptor).
                if (!CompanionAI_Pathfinder.Tactics.AreaEntry.Admits(unit, aoe))
                    return false;

                if (caster != null && blueprint != null)
                {
                    bool foe = caster.IsEnemy(unit) || (unit.Faction?.Neutral ?? false);
                    if (foe)
                        return blueprint.CanTargetEnemies;

                    // A friend's area: only an offensive one that reaches allies and does harm counts.
                    if (!blueprint.AffectEnemies || !blueprint.CanTargetAllies)
                        return false;
                    // ★ v0.3.14: Selective, as the game applied it when the area spawned (Tabletop Tweaks keeps lasting
                    // areas affecting allies).
                    if (!CompanionAI_Pathfinder.Tactics.SelectiveRule.LiveAreaAffectsAllies(aoe))
                        return false;
                    Content(aoe, out bool damaging, out bool impairing);
                    return damaging || impairing;
                }

                // 시전자 없음 (환경 효과 등) - SpellDescriptor로 판단
                var descriptor = context.SpellDescriptor;
                return IsDamagingDescriptor(descriptor) || IsMovementImpairingDescriptor(descriptor);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// ★ v1.0.2: what an area does to the units in it, read once per blueprint: the buffs it gives (AbilityAreaEffectBuff,
        /// ContextActionApplyBuff) and the damage it deals (ContextActionDealDamage), through its own action lists, conditions,
        /// saves and saved branches. Null when it does anything else or something unread: then its danger is read as before.
        /// </summary>
        public sealed class AreaEffects
        {
            public Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff[] Buffs;
            public Kingmaker.UnitLogic.Mechanics.Actions.ContextActionDealDamage[] Damage;
        }

        private static readonly Dictionary<BlueprintAbilityAreaEffect, AreaEffects> AreaEffectsRead =
            new Dictionary<BlueprintAbilityAreaEffect, AreaEffects>();

        public static AreaEffects AreaEffectsOf(BlueprintAbilityAreaEffect blueprint)
        {
            if (blueprint == null) return null;
            if (AreaEffectsRead.TryGetValue(blueprint, out var cached)) return cached;
            AreaEffects result = null;
            try
            {
                var buffs = new List<Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff>();
                var damage = new List<Kingmaker.UnitLogic.Mechanics.Actions.ContextActionDealDamage>();
                bool read = true;
                foreach (var component in blueprint.ComponentsArray)
                {
                    if (component == null) continue;
                    var type = component.GetType();
                    if (type == typeof(Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AbilityAreaEffectBuff))
                    {
                        var buff = ((Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AbilityAreaEffectBuff)component).Buff;
                        if (buff == null) { read = false; break; }
                        buffs.Add(buff);
                    }
                    else if (type == typeof(Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AbilityAreaEffectRunAction))
                    {
                        var run = (Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AbilityAreaEffectRunAction)component;
                        if (!ReadAreaActions(run.UnitEnter, buffs, damage, 0) || !ReadAreaActions(run.UnitExit, buffs, damage, 0) ||
                            !ReadAreaActions(run.UnitMove, buffs, damage, 0) || !ReadAreaActions(run.Round, buffs, damage, 0))
                        { read = false; break; }
                    }
                    else if (!IsAreaSetupComponent(type)) { read = false; break; }
                }
                if (read && buffs.Count + damage.Count > 0)
                    result = new AreaEffects { Buffs = buffs.ToArray(), Damage = damage.ToArray() };
            }
            catch
            {
                result = null;
            }
            AreaEffectsRead[blueprint] = result;
            return result;
        }

        /// <summary>Components that set an area up without acting on the units in it.</summary>
        internal static bool IsAreaSetupComponent(Type type) =>
            type == typeof(Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AbilityAreaEffectMovement) ||
            type == typeof(Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AbillityAreaEffectRoundFX) ||
            type == typeof(SpellDescriptorComponent) ||
            type == typeof(Kingmaker.UnitLogic.Mechanics.Components.ContextRankConfig) ||
            type == typeof(Kingmaker.UnitLogic.Mechanics.Components.ContextCalculateSharedValue) ||
            type == typeof(Kingmaker.UnitLogic.Mechanics.Components.ContextCalculateAbilityParams) ||
            type == typeof(Kingmaker.UnitLogic.Mechanics.Components.ContextCalculateAbilityParamsBasedOnClass) ||
            type == typeof(Kingmaker.UnitLogic.Mechanics.Components.ContextSetAbilityParams) ||
            type == typeof(Kingmaker.UnitLogic.FactLogic.UniqueAreaEffect);

        /// <summary>
        /// The buffs and damage in an action list, through conditions (both branches), saves and saved branches. Removing a
        /// buff, the area ending itself and effects do nothing to the unit. Anything else, a buff given to the caster or one put
        /// on without the area's context, is unread (false).
        /// </summary>
        private static bool ReadAreaActions(Kingmaker.ElementsSystem.ActionList list,
            List<Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff> buffs,
            List<Kingmaker.UnitLogic.Mechanics.Actions.ContextActionDealDamage> damage, int depth)
        {
            if (list?.Actions == null) return true;
            if (depth > 8) return false;
            foreach (var action in list.Actions)
            {
                if (action == null) continue;
                var type = action.GetType();
                if (type == typeof(Kingmaker.Designers.EventConditionActionSystem.Actions.Conditional))
                {
                    var conditional = (Kingmaker.Designers.EventConditionActionSystem.Actions.Conditional)action;
                    if (!ReadAreaActions(conditional.IfTrue, buffs, damage, depth + 1) ||
                        !ReadAreaActions(conditional.IfFalse, buffs, damage, depth + 1)) return false;
                }
                else if (type == typeof(Kingmaker.UnitLogic.Mechanics.Actions.ContextActionSavingThrow))
                {
                    if (!ReadAreaActions(((Kingmaker.UnitLogic.Mechanics.Actions.ContextActionSavingThrow)action).Actions, buffs, damage, depth + 1))
                        return false;
                }
                else if (type == typeof(Kingmaker.UnitLogic.Mechanics.Actions.ContextActionConditionalSaved))
                {
                    var saved = (Kingmaker.UnitLogic.Mechanics.Actions.ContextActionConditionalSaved)action;
                    if (!ReadAreaActions(saved.Succeed, buffs, damage, depth + 1) || !ReadAreaActions(saved.Failed, buffs, damage, depth + 1))
                        return false;
                }
                // ★ v1.0.7 review3: one of several outcomes: each of them is asked.
                else if (type == typeof(Kingmaker.UnitLogic.Mechanics.Actions.ContextActionRandomize))
                {
                    var branches = CompanionAI_Pathfinder.Tactics.AbilityProfile.RandomBranchesOf((Kingmaker.UnitLogic.Mechanics.Actions.ContextActionRandomize)action);
                    if (branches.Count == 0) return false;
                    foreach (var branch in branches)
                        if (!ReadAreaActions(branch.Key, buffs, damage, depth + 1)) return false;
                }
                else if (type == typeof(Kingmaker.Designers.EventConditionActionSystem.Actions.RandomAction))
                {
                    foreach (var outcome in ((Kingmaker.Designers.EventConditionActionSystem.Actions.RandomAction)action).Actions)
                        if (!ReadAreaActions(outcome.Action, buffs, damage, depth + 1)) return false;
                }
                // ★ v1.0.7 review3: a cast that only leaves a marker does nothing to the unit (Tabletop Tweaks' gibber).
                else if (type == typeof(Kingmaker.UnitLogic.Mechanics.Actions.ContextActionCastSpell))
                {
                    if (!CompanionAI_Pathfinder.Tactics.CombatMath.CastOnlyMarks(((Kingmaker.UnitLogic.Mechanics.Actions.ContextActionCastSpell)action).Spell, 0)) return false;
                }
                else if (type == typeof(Kingmaker.UnitLogic.Mechanics.Actions.ContextActionApplyBuff))
                {
                    var apply = (Kingmaker.UnitLogic.Mechanics.Actions.ContextActionApplyBuff)action;
                    // A buff put on without the area's context (IgnoreParentContext) carries neither its caster nor its
                    // descriptor: the immunity question would be another one, so it stays unread.
                    if (apply.Buff == null) return false;
                    if (apply.ToCaster) continue;   // ★ v1.0.7 review3: the area's own caster, not the unit in it
                    if (CompanionAI_Pathfinder.Tactics.CombatMath.IsMarkerBuff(apply.Buff)) continue;   // ★ v1.0.7 review3
                    if (apply.IgnoreParentContext) return false;
                    buffs.Add(apply.Buff);
                }
                else if (type == typeof(Kingmaker.UnitLogic.Mechanics.Actions.ContextActionDealDamage))
                    damage.Add((Kingmaker.UnitLogic.Mechanics.Actions.ContextActionDealDamage)action);
                else if (type != typeof(Kingmaker.UnitLogic.Mechanics.Actions.ContextActionRemoveBuff) &&
                         type != typeof(Kingmaker.UnitLogic.Mechanics.Actions.ContextActionRemoveBuffSingleStack) &&
                         type != typeof(Kingmaker.UnitLogic.Mechanics.Actions.ContextActionRemoveSelf) &&
                         type != typeof(Kingmaker.UnitLogic.Mechanics.Actions.ContextActionSpawnFx))
                    return false;
            }
            return true;
        }

        private static int s_ImmuneFrame = -1;
        private static readonly Dictionary<(UnitEntityData, AreaEffectEntityData), bool> s_ImmuneThisFrame =
            new Dictionary<(UnitEntityData, AreaEffectEntityData), bool>();

        private static int s_ChangeFrame = -1;
        private static readonly Dictionary<UnitEntityData, bool> s_ChangesDamage = new Dictionary<UnitEntityData, bool>();

        /// <summary>
        /// ★ v1.0.2: the area's damage may land as another type than its blueprint's. Two sources can change it:
        /// - a metamagic beyond the game's own flags on the spell (a mod's, such as TabletopTweaks' Elemental Spell, whose
        ///   global RulePrepareDamage handler changes the energy by those flags);
        /// - the caster's own damage handlers: the game's ChangeSpellElementalDamage (the Elemental bloodline's arcana,
        ///   through UnitPartChangeSpellElementalDamage), ChangeSpellElementalDamageHalfUntyped, DeskariAspect, or any mod
        ///   component on the caster that handles RulePrepareDamage.
        /// The caster is read once per frame.
        /// </summary>
        internal static bool DamageMayChange(Kingmaker.UnitLogic.Mechanics.MechanicsContext context, UnitEntityData caster)
        {
            try
            {
                if (((int)context.Params.Metamagic & ~0xFFF) != 0) return true;
            }
            catch
            {
                return true;
            }
            if (caster == null) return false;
            int frame = Time.frameCount;
            if (frame != s_ChangeFrame) { s_ChangesDamage.Clear(); s_ChangeFrame = frame; }
            if (s_ChangesDamage.TryGetValue(caster, out bool known)) return known;
            bool changes;
            try
            {
                changes = caster.Get<Kingmaker.UnitLogic.Parts.UnitPartChangeSpellElementalDamage>() != null;
                var game = typeof(Kingmaker.Blueprints.BlueprintComponent).Assembly;
                foreach (var fact in caster.Facts.List)
                {
                    if (changes) break;
                    var components = fact?.Blueprint?.ComponentsArray;
                    if (components == null || !fact.Active) continue;
                    foreach (var component in components)
                    {
                        if (!(component is Kingmaker.PubSubSystem.IInitiatorRulebookHandler<Kingmaker.RuleSystem.Rules.Damage.RulePrepareDamage>)) continue;
                        if (component is Kingmaker.UnitLogic.Mechanics.Components.ChangeSpellElementalDamage ||
                            component is Kingmaker.UnitLogic.Mechanics.Components.ChangeSpellElementalDamageHalfUntyped ||
                            component is Kingmaker.UnitLogic.Mechanics.Components.DeskariAspect ||
                            component.GetType().Assembly != game)
                        { changes = true; break; }
                    }
                }
            }
            catch
            {
                changes = true;
            }
            if (s_ChangesDamage.Count > 256) s_ChangesDamage.Clear();
            s_ChangesDamage[caster] = changes;
            return changes;
        }

        /// <summary>
        /// ★ v1.0.2 (v1.0.1 playtest): the unit is immune to everything an area does to it (AreaEffectsOf): every buff it gives,
        /// asked under the area's context (AbilityAreaEffectBuff.TryApplyBuff and ContextActionApplyBuff put it on with that
        /// context, so its descriptor is the area context's and the buff's own; RuleCanApplyBuff asks the immunities with it),
        /// and every damage packet it deals (energy the unit is immune to). Once per frame for a unit and an area.
        /// </summary>
        internal static bool ImmuneToAreaEffects(UnitEntityData unit, AreaEffectEntityData aoe)
        {
            if (unit == null || aoe == null) return false;
            var effects = AreaEffectsOf(aoe.Blueprint);
            if (effects == null && !(aoe.View != null && aoe.View.OnUnit)) return false;
            int frame = Time.frameCount;
            if (frame != s_ImmuneFrame) { s_ImmuneThisFrame.Clear(); s_ImmuneFrame = frame; }
            if (s_ImmuneThisFrame.TryGetValue((unit, aoe), out bool known)) return known;
            bool immune;
            try
            {
                immune = effects != null && ImmuneToEffects(unit, effects, aoe.Context, aoe.Context?.MaybeCaster) ||
                         // ★ v1.0.7 review3 (author: a unit immune to an enemy's aura need not worry about it): nor what an aura read
                         // from its own actions does to it as it is now (immune to the condition, the drain, its save passed before).
                         aoe.View != null && aoe.View.OnUnit &&
                         CompanionAI_Pathfinder.Tactics.CombatMath.AuraDanger(unit, aoe, IsUnitInsideEffect(unit, aoe), out float stop, out _) is float harm &&
                         harm <= 0f && stop <= 0f;
            }
            catch
            {
                immune = false;
            }
            if (s_ImmuneThisFrame.Count > 512) s_ImmuneThisFrame.Clear();
            s_ImmuneThisFrame[(unit, aoe)] = immune;
            return immune;
        }

        /// <summary>The unit is immune to every buff and every damage packet in <paramref name="effects"/>.</summary>
        private static bool ImmuneToEffects(UnitEntityData unit, AreaEffects effects, Kingmaker.UnitLogic.Mechanics.MechanicsContext context,
                                            UnitEntityData caster)
        {
            var descriptor = context?.SpellDescriptor ?? SpellDescriptor.None;
            foreach (var buff in effects.Buffs)
                if (!CompanionAI_Pathfinder.Tactics.CombatMath.BuffImmune(unit, buff, caster, descriptor) &&
                    // ★ v1.0.7 review3: or it gives only conditions the unit is immune to.
                    !CompanionAI_Pathfinder.Tactics.AbilityProfile.OnlyImmuneConditions(buff, unit) &&
                    // ★ v1.0.6 review2: or suppressed by the area's school.
                    !CompanionAI_Pathfinder.Tactics.BuffSuppression.Blocks(unit, buff, descriptor, context?.SpellSchool ?? SpellSchool.None)) return false;
            // The blueprint's damage type counts only when nothing can change it before it lands.
            if (effects.Damage.Length > 0 && DamageMayChange(context, caster)) return false;
            foreach (var packet in effects.Damage)
                if (!CompanionAI_Pathfinder.Tactics.CombatMath.ImmuneToDamagePacket(unit, packet)) return false;
            return true;
        }

        /// <summary>
        /// 지역 효과의 위험도 평가
        /// </summary>
        private static DangerousEffect EvaluateEffectDanger(UnitEntityData unit, AreaEffectEntityData aoe, bool quiet = false)
        {
            if (!quiet) return EvaluateEffectDangerCore(unit, aoe, false);
            // ★ v1.0.5 (performance): asked for every spot a walk is priced at, though only whether the area covers the spot
            // depends on it. Its danger to this unit (save, immunities, control, time left) is worked out once a decision.
            if (s_DangerFrame != Time.frameCount) { s_DangerFrame = Time.frameCount; s_DangerReads.Clear(); }
            if (!s_DangerReads.TryGetValue(unit, out var known)) s_DangerReads[unit] = known = new Dictionary<AreaEffectEntityData, DangerousEffect>();
            if (!known.TryGetValue(aoe, out var danger)) known[aoe] = danger = EvaluateEffectDangerCore(unit, aoe, true);
            return danger;
        }

        /// <summary>★ v1.0.7 review3: the chance that entering <paramref name="aoe"/> sets <paramref name="unit"/> on whoever stands nearest.</summary>
        internal static float EntryTurnChance(UnitEntityData unit, AreaEffectEntityData aoe) =>
            unit == null || aoe == null ? 0f : EvaluateEffectDanger(unit, aoe, quiet: true)?.EntryTurn ?? 0f;

        /// <summary>★ v1.0.5: per unit and area, what <see cref="EvaluateEffectDangerCore"/> found this decision (null: no danger).
        /// Callers only read it.</summary>
        private static readonly Dictionary<UnitEntityData, Dictionary<AreaEffectEntityData, DangerousEffect>> s_DangerReads =
            new Dictionary<UnitEntityData, Dictionary<AreaEffectEntityData, DangerousEffect>>();
        private static int s_DangerFrame = -1;

        /// <summary>Forget them: a new decision, or a state changed for a preview (CombatMath.ClearAttackCache).</summary>
        internal static void ClearDangerReads() => s_DangerReads.Clear();

        private static DangerousEffect EvaluateEffectDangerCore(UnitEntityData unit, AreaEffectEntityData aoe, bool quiet)
        {
            if (!IsEffectHarmfulToUnit(unit, aoe))
                return null;

            var result = new DangerousEffect
            {
                AreaEffect = aoe,
                Name = aoe.Blueprint?.name ?? "Unknown"
            };

            try
            {
                var context = aoe.Context;
                var descriptor = context?.SpellDescriptor ?? SpellDescriptor.None;
                result.Descriptors = descriptor;

                // 피해 유형 확인
                Content(aoe, out bool damaging, out bool impairing);
                result.IsDamaging = damaging;
                result.IsMovementImpairing = impairing;

                // 위험도 계산
                float dangerLevel = 0f;

                // 직접 피해 효과 (Fire, Acid, Electricity 등)
                if (result.IsDamaging)
                    dangerLevel += 0.6f;

                // 이동 방해 (Entangle, Grease, Web)
                if (result.IsMovementImpairing)
                    dangerLevel += 0.4f;

                // 특수 위험 효과
                if ((descriptor & SpellDescriptor.Death) != 0)
                    dangerLevel += 0.8f;
                if ((descriptor & SpellDescriptor.Poison) != 0)
                    dangerLevel += 0.3f;
                if ((descriptor & SpellDescriptor.Stun) != 0)
                    dangerLevel += 0.5f;
                if ((descriptor & SpellDescriptor.Paralysis) != 0)
                    dangerLevel += 0.6f;
                if ((descriptor & SpellDescriptor.Fear) != 0)
                    dangerLevel += 0.3f;

                // ★ v0.3.14: what the area applies, from the analysis of the ability that spawned it. Stinking Cloud's
                // descriptor says only Poison (0.3, under the 0.5 escape level), yet it nauseates: no actions at all.
                // Orvath, Camellia and Seelah stood in one for a whole fight (887 checks, never "ShouldEscape").
                switch (ControlOf(aoe))
                {
                    case CompanionAI_Pathfinder.Tactics.ControlStrength.Hard: dangerLevel = Math.Max(dangerLevel, 0.3f) + 0.5f; break;
                    case CompanionAI_Pathfinder.Tactics.ControlStrength.Soft: dangerLevel = Math.Max(dangerLevel, 0.4f); break;
                }

                // 최대 1.0으로 제한
                // ★ v0.3.14 (test5): weighted by the chance the area affects this unit at all before it ends (its save,
                // its immunities, the time left). Camellia (good Fortitude) left a Stinking Cloud past two attacks of
                // opportunity, was stopped by the first and stayed inside anyway.
                result.AffectChance = AffectChance(unit, aoe);
                result.DangerLevel = Mathf.Clamp01(dangerLevel) * result.AffectChance;
                result.LingerRounds = LingerRounds(unit, aoe);
                // ★ v1.0.6: an aura no spell of its own explains: what its actions do to this unit in a round, if all are read.
                if (aoe.View != null && aoe.View.OnUnit && SourceProfile(aoe) == null &&
                    CompanionAI_Pathfinder.Tactics.CombatMath.AuraDanger(unit, aoe, IsUnitInsideEffect(unit, aoe), out float entryStop, out float entryTurn) is float aura)
                {
                    result.DangerLevel = aura * result.AffectChance;
                    result.EntryStop = entryStop * result.AffectChance;
                    result.EntryTurn = entryTurn * result.AffectChance;
                    if (Main.VerboseOn && CompanionAI_Pathfinder.Tactics.CombatMemory.FirstThisFight($"aura|{unit.UniqueId}|{aoe.Blueprint?.AssetGuid}"))
                        Main.Verbose($"[AoeDanger] {unit.CharacterName}: a round in {result.Name} is a danger of {result.DangerLevel:F2}, read from what it does");
                }
                var bearer = WalkingBearer(unit, aoe);
                // ★ v1.0.7 review3: less each round the unit already lost by keeping out of it (AuraRules.Patience).
                if (bearer != null) result.EntryShare = AvoidedShare(aoe, bearer, unit, unit.Position) *
                                                        CompanionAI_Pathfinder.Tactics.AuraRules.Patience(CompanionAI_Pathfinder.Tactics.CombatMemory.RoundsKeptOut(unit, aoe));

                if (!quiet)
                {
                    Main.Verbose($"[AoeDanger] Effect '{result.Name}': Danger={result.DangerLevel:F2}, " +
                        $"Desc={descriptor}, Damaging={result.IsDamaging}, MovImpair={result.IsMovementImpairing}");
                }
            }
            catch (Exception ex)
            {
                Main.Error($"[AoeDanger] Error evaluating effect: {ex.Message}");
                result.DangerLevel = 0.3f;  // 알 수 없는 효과는 중간 위험도
            }

            return result;
        }

        /// <summary>★ v0.3.19 (test7): party members' near-certain area effects, reported once each (see AffectChance).</summary>
        private static readonly HashSet<string> SureReported = new HashSet<string>();

        /// <summary>
        /// ★ v0.3.14 (test5): the nearest spot within <paramref name="maxDistance"/> where the unit would stand outside all
        /// the areas in <paramref name="inside"/>, without walking into another one, reachable on the navmesh. Shared by
        /// the tactical engine's "Leave <area>" and real time's emergency escape. With <paramref name="prefer"/> (e.g.
        /// "keeps an enemy in reach"), a slightly longer way out that satisfies it wins over the nearest one.
        /// </summary>
        public static Vector3? FindExit(UnitEntityData unit, AreasInside inside, float maxDistance,
                                        Func<Vector3, bool> prefer, out bool preferred)
        {
            preferred = false;
            if (unit == null || inside == null || inside.Areas.Count == 0) return null;
            inside.ExitCurrentClear = false;
            Vector3? best = null;
            float bestScore = float.MinValue;
            try
            {
                var space = ReadExitSpace(unit, inside);
                if (space == null)
                {
                    if (CombatMemory.FirstThisFight($"exit-bounds-unavailable:{unit.UniqueId}"))
                        Main.Log($"[AreaExit] {unit.CharacterName}: complete native exit geometry unavailable; no escape credit");
                    return null;
                }
                NoteExitBounds(unit, space);
                // Do not price another leave action when the native geometry already places this body outside.
                // Keep the game's registered membership/danger untouched; it may update later in this frame.
                if (space.IsOutside(unit.Position, 0f)) { inside.ExitCurrentClear = true; return null; }
                var enemies = unit.CombatState?.EngagedBy?.Where(e => e != null).ToList() ?? new List<UnitEntityData>();
                var start = ObstacleAnalyzer.GetNearestNode(unit.Position, null);
                if (start.node == null) return null;
                foreach (float ring in new[] { 1.5f, 3f, 4.5f, 6f, 9f })
                {
                    if (ring > maxDistance) break;
                    for (int i = 0; i < 16; i++)
                    {
                        float angle = i * 22.5f * Mathf.Deg2Rad;
                        // The native inside-navmesh test ignores Y. Sample this actor's walkable surface, then
                        // test the projected/traced endpoint, rather than a point at its current visual height.
                        var requested = new Vector3(unit.Position.x, start.position.y, unit.Position.z) +
                            new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * ring;
                        if (!TryProjectExit(start, requested, maxDistance, space, out var point)) continue;
                        if (EnteringDanger(unit, unit.Position, point, out _) > 0f) continue;
                        bool keeps = prefer?.Invoke(point) ?? false;
                        // Shortest way out; away from whoever engages the unit as a tie-break.
                        float away = enemies.Count > 0 ? Math.Min(10f, enemies.Min(e => Vector3.Distance(point, e.Position))) : 0f;
                        float score = (keeps ? 10f : 0f) - ring + 0.1f * away;
                        if (score > bestScore)
                        {
                            bestScore = score;
                            best = point;
                            preferred = keeps;
                        }
                    }
                    if (best.HasValue && (prefer == null || preferred)) break;
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[AoeDanger] exit search {unit.CharacterName}: {ex.Message}");
            }
            return best;
        }

        /// <summary>
        /// ★ v0.2.59: 위치가 유효하고 도달 가능한지 확인
        /// ★ v0.3.14: public - real-time back-off points use it too (Tactics.TacticalEngine.FindRetreatPoint).
        /// </summary>
        public static bool IsPositionValid(Vector3 from, Vector3 to)
        {
            try
            {
                // 1. 목표 위치가 NavMesh 위에 있는지 확인
                if (!ObstacleAnalyzer.IsPointInsideNavMesh(to))
                {
                    // NavMesh 밖이면 가장 가까운 유효 위치로 스냅
                    var nearest = ObstacleAnalyzer.GetNearestNode(to, null);
                    if (nearest.node == null)
                        return false;

                    // 스냅된 위치가 원래 위치에서 너무 멀면 무효
                    if (Vector3.Distance(to, nearest.position) > 2f)
                        return false;
                }

                // 2. 경로가 막혀있는지 확인
                // ★ v0.3.29 test 7: from the nearest point of the navmesh. ObstacleAnalyzer.TraceAlongNavmesh returns its start's
                // nearest navmesh point at once when the start is off the mesh by more than 1 cm (no linecast at all), so a unit
                // standing just off it found every spot farther than 1 m "blocked": in every free-side search with unwalkable
                // spots in the v0.3.29 test-4/6 real-time logs (38 of 76), all the remaining spots were unwalkable together.
                var start = ObstacleAnalyzer.GetNearestNode(from, null);
                Vector3 blocked = ObstacleAnalyzer.TraceAlongNavmesh(start.node != null ? start.position : from, to);
                float pathBlocked = Vector3.Distance(blocked, to);

                // 목표 지점과 막힌 지점 차이가 1m 이상이면 경로 막힘
                if (pathBlocked > 1f)
                    return false;

                return true;
            }
            catch
            {
                return true;  // 오류 시 기존 동작 유지
            }
        }

        private static readonly System.Reflection.FieldInfo CreationField =
            HarmonyLib.AccessTools.Field(typeof(AreaEffectEntityData), "m_CreationTime");
        private static readonly System.Reflection.FieldInfo DurationField =
            HarmonyLib.AccessTools.Field(typeof(AreaEffectEntityData), "m_Duration");

        /// <summary>
        /// ★ v0.3.14 (test5): chance a lasting area does anything to <paramref name="unit"/> in the next round:
        /// - immune by descriptor, the game's own test for who the area affects (UnitPartSpellResistance.IsImmune with
        ///   spellDescriptorOnly, as AreaEffectEntityData.ShouldUnitBeInside): 0;
        /// - immune to the control it applies and dealing no damage: 0;
        /// - otherwise the chance to fail the area's save (its live DC against the unit's save; damage halved on a save
        ///   still counts half), 1 when the area has no save;
        /// - times the share of a round the area still lasts.
        /// </summary>
        private static float AffectChance(UnitEntityData unit, AreaEffectEntityData aoe)
        {
            float result = AffectChanceRaw(unit, aoe, out string how);
            // ★ v0.3.19 (test7): Orvath's revive of Camellia inside his Grease was priced as a walk that never arrives
            // ("the walk x0.00") for 17 rounds; the inputs say whether that was the save or something unread.
            try
            {
                if (result >= 0.9f && unit.IsPlayerFaction && SureReported.Add($"{unit.UniqueId}|{aoe.Blueprint?.AssetGuid}"))
                    CompanionAI_Pathfinder.Main.Log($"[AoeDanger] {unit.CharacterName}: {aoe.Context?.SourceAbilityContext?.Ability?.Name ?? aoe.Blueprint?.name} " +
                                                    $"affects it at {result:P0} ({how})");
                if (SureReported.Count > 256) SureReported.Clear();
            }
            catch { }
            return result;
        }

        private static float AffectChanceRaw(UnitEntityData unit, AreaEffectEntityData aoe, out string how)
        {
            how = "no save known";
            try
            {
                var context = aoe.Context;
                if (unit.Get<Kingmaker.UnitLogic.Parts.UnitPartSpellResistance>()?.IsImmune(context, spellDescriptorOnly: true) ?? false)
                    return 0f;
                float chance = 1f;
                var profile = SourceProfile(aoe);
                if (profile != null)
                {
                    if (!profile.DealsDamage && profile.Control != CCType.None && AbilityClassifier.HasCCImmunity(unit, profile.Control))
                        return 0f;
                    int dc = context?.Params?.DC ?? 0;
                    // ★ v0.3.19 (test9): a save the analysis cannot see (Grease's, in its area buff) as the game rolled it.
                    var save = profile.Save != Kingmaker.EntitySystem.Stats.SavingThrowType.Unknown ? profile.Save
                             : CompanionAI_Pathfinder.Tactics.SaveObserver.SaveTypeOf(context?.SourceAbilityContext?.Ability?.Blueprint);
                    if (save != Kingmaker.EntitySystem.Stats.SavingThrowType.Unknown && dc > 0)
                    {
                        int bonus;
                        switch (save)
                        {
                            case Kingmaker.EntitySystem.Stats.SavingThrowType.Fortitude: bonus = unit.Stats.SaveFortitude.ModifiedValue; break;
                            case Kingmaker.EntitySystem.Stats.SavingThrowType.Reflex: bonus = unit.Stats.SaveReflex.ModifiedValue; break;
                            case Kingmaker.EntitySystem.Stats.SavingThrowType.Will: bonus = unit.Stats.SaveWill.ModifiedValue; break;
                            default: bonus = int.MinValue; break;
                        }
                        if (bonus != int.MinValue)
                        {
                            float fail = Mathf.Clamp((dc - bonus - 1) / 20f, 0.05f, 0.95f);
                            chance = profile.DealsDamage && profile.HalfOnSave ? 0.5f + 0.5f * fail : fail;
                            how = $"{save} {bonus:+#;-#;0} vs DC {dc}" + (save != profile.Save ? " (save as seen)" : "");
                        }
                    }
                    else how = $"save {save}, DC {dc}";
                }
                if (CreationField != null && DurationField != null && DurationField.GetValue(aoe) is TimeSpan duration)
                {
                    var created = (TimeSpan)CreationField.GetValue(aoe);
                    double left = (created + duration - Game.Instance.TimeController.GameTime).TotalSeconds;
                    chance *= Mathf.Clamp01((float)(left / 6.0));
                }
                return chance;
            }
            catch (Exception ex)
            {
                how = "unreadable: " + ex.Message;
                return 1f;
            }
        }

        private static readonly System.Reflection.FieldInfo AreaTargetField =
            HarmonyLib.AccessTools.Field(typeof(AreaEffectEntityData), "m_Target");

        /// <summary>
        /// ★ v1.0.6: the foe of <paramref name="unit"/> that carries the area with it (a gaze, a stench, an aura) and can walk after
        /// the unit; null for an area on the ground, a friend's, and one whose bearer is down, held or rooted.
        /// </summary>
        public static UnitEntityData WalkingBearer(UnitEntityData unit, AreaEffectEntityData aoe)
        {
            try
            {
                if (unit == null || aoe?.View == null || !aoe.View.OnUnit) return null;
                var bearer = (AreaTargetField?.GetValue(aoe) as Kingmaker.Utility.TargetWrapper)?.Unit;
                var state = bearer?.Descriptor?.State;
                return state != null && bearer != unit && bearer.IsEnemy(unit) && state.IsConscious && state.CanMove &&
                       bearer.CurrentSpeedMps > 0.1f ? bearer : null;
            }
            catch
            {
                return null;
            }
        }

        private static float AvoidedShare(AreaEffectEntityData aoe, UnitEntityData bearer, UnitEntityData unit, Vector3 spot)
        {
            float radius = 10f;
            try { radius = aoe.Blueprint.Size.Meters; } catch { }
            Vector3 d = spot - bearer.Position;
            d.y = 0f;
            // One move action: 3 s of walking, as the engine counts a unit's own move.
            return CompanionAI_Pathfinder.Tactics.AuraRules.AvoidedShare(d.magnitude - radius - unit.Corpulence, bearer.CurrentSpeedMps * 3f, true);
        }

        /// <summary>★ v1.0.6: the rounds of an area a move into it or a stay in it answers for: one for an area that comes along with
        /// its bearer (the next round is decided again, wherever the unit stands), else the rounds it has left.</summary>
        private static float RoundsToStay(UnitEntityData unit, AreaEffectEntityData aoe) =>
            WalkingBearer(unit, aoe) != null ? Math.Min(1f, RoundsLeft(aoe)) : RoundsLeft(aoe);

        /// <summary>★ v0.3.15: rounds the area has left (an area without a known end: 10, longer than a fight).</summary>
        public static float RoundsLeft(AreaEffectEntityData aoe)
        {
            try
            {
                if (CreationField != null && DurationField != null && DurationField.GetValue(aoe) is TimeSpan duration &&
                    duration > TimeSpan.Zero)
                {
                    var created = (TimeSpan)CreationField.GetValue(aoe);
                    double left = (created + duration - Game.Instance.TimeController.GameTime).TotalSeconds;
                    return Math.Max(0f, (float)(left / 6.0));
                }
            }
            catch
            {
            }
            return 10f;
        }

        /// <summary>
        /// ★ v0.3.18 (test11): how long what the area puts on a unit lasts once applied, from the spawning ability's
        /// analysis: a buff given a duration (Stinking Cloud's nausea goes on for 1d4 rounds after the unit leaves). An
        /// area buff that only lasts while inside has no duration and gives 0. Orvath walked a step into his Dretch's
        /// Stinking Cloud for a Color Spray and lost three turns to nausea outside it; the walk was priced as one round.
        /// </summary>
        private static float LingerRounds(UnitEntityData unit, AreaEffectEntityData aoe)
        {
            try
            {
                var profile = SourceProfile(aoe);
                if (profile == null) return 0f;
                float rounds = profile.EffectRoundsOn(aoe.Context?.SourceAbilityContext?.Ability, unit);
                return rounds > 0f ? Math.Min(rounds, 10f) : 0f;
            }
            catch
            {
                return 0f;
            }
        }

        /// <summary>★ v0.3.14: how strongly the area controls those inside (from the spawning ability's analysis).</summary>
        private static CompanionAI_Pathfinder.Tactics.ControlStrength ControlOf(AreaEffectEntityData aoe)
        {
            try
            {
                var profile = SourceProfile(aoe);
                return profile?.ControlStrength ?? CompanionAI_Pathfinder.Tactics.ControlStrength.None;
            }
            catch
            {
                return CompanionAI_Pathfinder.Tactics.ControlStrength.None;
            }
        }

        /// <summary>★ v0.3.14: the profile of the ability that spawned this area, if the area is one of its own.</summary>
        private static CompanionAI_Pathfinder.Tactics.AbilityProfile SourceProfile(AreaEffectEntityData aoe)
        {
            var source = aoe.Context?.SourceAbilityContext?.Ability;
            if (source == null) return null;
            var profile = CompanionAI_Pathfinder.Tactics.AbilityProfile.Get(source);
            return profile != null && profile.SpawnedAreas.Contains(aoe.Blueprint) ? profile : null;
        }

        /// <summary>
        /// ★ v0.3.14: what the area does, from its descriptor or, when the descriptor says nothing, from the turn-based
        /// engine's analysis of the ability that spawned it (an area with damage, control or a debuff in its actions).
        /// </summary>
        private static void Content(AreaEffectEntityData aoe, out bool damaging, out bool impairing)
        {
            var descriptor = aoe.Context?.SpellDescriptor ?? SpellDescriptor.None;
            damaging = IsDamagingDescriptor(descriptor);
            impairing = IsMovementImpairingDescriptor(descriptor);
            if (damaging || impairing) return;
            try
            {
                var profile = SourceProfile(aoe);
                if (profile == null) return;
                damaging = profile.DealsDamage;
                impairing = profile.ControlStrength != CompanionAI_Pathfinder.Tactics.ControlStrength.None || profile.AppliesHarmfulBuffs;
            }
            catch
            {
            }
        }

        /// <summary>
        /// 피해 관련 SpellDescriptor 확인
        /// </summary>
        private static bool IsDamagingDescriptor(SpellDescriptor descriptor)
        {
            // 피해 유형 디스크립터들
            return (descriptor & (
                SpellDescriptor.Fire |
                SpellDescriptor.Cold |
                SpellDescriptor.Acid |
                SpellDescriptor.Electricity |
                SpellDescriptor.Sonic |
                SpellDescriptor.Force |
                SpellDescriptor.Death
            )) != 0;
        }

        /// <summary>
        /// 이동 방해 SpellDescriptor 확인
        /// </summary>
        private static bool IsMovementImpairingDescriptor(SpellDescriptor descriptor)
        {
            return (descriptor & (
                SpellDescriptor.MovementImpairing |
                SpellDescriptor.Ground |
                SpellDescriptor.Paralysis |
                SpellDescriptor.Stun
            )) != 0;
        }

        #endregion
    }
}
