// ★ test1 scoring fixes: native cone recipient queries, scoped to one real scored aim.
// No geometry formula, angle search, Harmony hook, actor mutation or persistent mechanics-context cache.
using System;
using System.Collections.Generic;
using System.Reflection;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.Utility;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    internal static class ProjectileCone
    {
        private delegate bool ConeTarget(AbilityDeliverProjectile projectile, AbilityExecutionContext context,
            UnitEntityData caster, UnitEntityData recipient, Vector3 launchPosition, Vector2 direction, float distance);
        private delegate float ProjectileRange(AbilityDeliverProjectile projectile, AbilityExecutionContext context, bool reach);
        private delegate bool CanTarget(AbilityDeliverProjectile projectile, AbilityExecutionContext context, UnitEntityData unit);

        // Only blueprint components and API delegates survive an aim. Null caches a non-cone blueprint.
        private static readonly Dictionary<BlueprintAbility, AbilityDeliverProjectile> Components =
            new Dictionary<BlueprintAbility, AbilityDeliverProjectile>();
        private static readonly HashSet<string> ReportedFailures = new HashSet<string>();
        private static ConeTarget s_Target;
        private static ProjectileRange s_Range;
        private static bool s_BindingsSought;
        // ★ v0.3.29 test 5: the game's own "can this cone affect that unit" rule (Selective), for positions not yet reached.
        private static CanTarget s_CanTarget;
        private static bool s_CanTargetSought;

        private static bool BindCanTarget()
        {
            if (s_CanTargetSought) return s_CanTarget != null;
            s_CanTargetSought = true;
            try
            {
                var method = typeof(AbilityDeliverProjectile).GetMethod("CanTargetUnit", BindingFlags.Instance | BindingFlags.NonPublic,
                    null, new[] { typeof(AbilityExecutionContext), typeof(UnitEntityData) }, null);
                if (method == null || method.ContainsGenericParameters)
                    throw new MissingMethodException("Native cone target rule was not found");
                s_CanTarget = (CanTarget)Delegate.CreateDelegate(typeof(CanTarget), method);
            }
            catch (Exception ex)
            {
                s_CanTarget = null;
                Report("can-target", ex);
            }
            return s_CanTarget != null;
        }

        // F1: native slots own the cast; the selected delivery owns its footprint. Cache components, never actors.
        internal static AbilityDeliverProjectile DeliveryComponent(AbilityData ability, out BlueprintAbility blueprint)
        {
            blueprint = ability?.GetDeliverBlueprint() ?? ability?.Blueprint;
            return Component(blueprint);
        }

        internal static void Forget(BlueprintAbility blueprint) => Components.Remove(blueprint);

        private static AbilityDeliverProjectile Component(BlueprintAbility blueprint)
        {
            if (blueprint == null) return null;
            if (Components.TryGetValue(blueprint, out var component)) return component;
            component = ForgedEffects.EffectOf(blueprint).GetComponent<AbilityDeliverProjectile>();
            if (component?.Type != AbilityProjectileType.Cone) component = null;
            Components[blueprint] = component;
            return component;
        }

        private static bool BindQueries()
        {
            if (s_BindingsSought) return s_Target != null && s_Range != null;
            s_BindingsSought = true;
            try
            {
                var type = typeof(AbilityDeliverProjectile);
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var target = type.GetMethod("WouldTargetUnitCone", flags, null, new[]
                {
                    typeof(AbilityExecutionContext), typeof(UnitEntityData), typeof(UnitEntityData),
                    typeof(Vector3), typeof(Vector2), typeof(float)
                }, null);
                var range = type.GetMethod("GetProjectileRange", flags, null,
                    new[] { typeof(AbilityExecutionContext), typeof(bool) }, null);
                if (target == null || range == null || target.ContainsGenericParameters || range.ContainsGenericParameters)
                    throw new MissingMethodException("Native nongeneric cone/range query was not found");
                // These are ordinary read queries. Binding them does not replace or intercept any game method.
                s_Target = (ConeTarget)Delegate.CreateDelegate(typeof(ConeTarget), target);
                s_Range = (ProjectileRange)Delegate.CreateDelegate(typeof(ProjectileRange), range);
            }
            catch (Exception ex)
            {
                s_Target = null;
                s_Range = null;
                Report("bindings", ex);
            }
            return s_Target != null && s_Range != null;
        }

        /// <summary>
        /// One real context for this aim, reused only while querying its recipient set. The native unit query owns
        /// Selective filtering, caster exclusion, obstacle/corpulence checks and cone edge/range geometry.
        /// </summary>
        public static bool TryCreate(AbilityData ability, TargetWrapper actualAim, Vector3 plannedGroundOrigin, out Query query)
        {
            query = null;
            BlueprintAbility blueprint = null;
            try
            {
                var component = DeliveryComponent(ability, out blueprint);
                if (component == null || actualAim == null || ability.Caster?.Unit == null || !BindQueries()) return false;
                // Controlled projectiles can launch from their existing projectile, and subclasses may replace the
                // ordinary unit selector. Neither can safely be approximated by an ordinary caster-origin cone.
                if (component.GetType() != typeof(AbilityDeliverProjectile) || component.ControlledProjectileHolderBuff != null)
                    throw new NotSupportedException("Custom or controlled cone delivery has no ordinary launch origin");
                var caster = ability.Caster.Unit;
                Vector3 eye = plannedGroundOrigin + (caster.EyePosition - caster.Position);
                Vector3 direction = actualAim.Point - eye;
                direction.y = 0f;
                if (!Finite(eye) || !Finite(direction) || !(direction.sqrMagnitude > 0f))
                    throw new InvalidOperationException("Cone aim/origin has no finite direction");
                direction.Normalize();
                Vector3 launch = eye + direction * caster.Corpulence;
                var context = CombatMath.CreateContext(ability, actualAim);
                if (context == null) throw new InvalidOperationException("Native cone context could not be created");
                float distance = s_Range(component, context, context.HasMetamagic(Metamagic.Reach));
                // ★ mod compatibility: a forged cone has its own reach and may be narrower than the game's 90 degrees.
                var forged = ForgedEffects.SpecOf(blueprint);
                if (forged != null) distance = forged.ConeReach;
                if (!(distance > 0f) || float.IsInfinity(distance) || !Finite(launch))
                    throw new InvalidOperationException("Native cone range/origin is invalid");
                bool sparesAllies = ProjectileArea.SparesAllies(component, context);
                query = new Query(component, context, caster, plannedGroundOrigin, launch,
                    new Vector2(direction.x, direction.z), distance, blueprint.AssetGuid.ToString(), sparesAllies,
                    forged?.ConeHalfAngle ?? 0f);
                return true;
            }
            catch (Exception ex)
            {
                Report(blueprint?.AssetGuid.ToString() ?? "unknown", ex);
                return false;
            }
        }

        private static bool Finite(Vector3 point) =>
            !float.IsNaN(point.x) && !float.IsInfinity(point.x) &&
            !float.IsNaN(point.y) && !float.IsInfinity(point.y) &&
            !float.IsNaN(point.z) && !float.IsInfinity(point.z);

        private static void Report(string key, Exception ex)
        {
            if (ReportedFailures.Add(key + "|" + ex.GetType().Name))
                // ★ v0.3.28 (codex review): keep the reason from test 4. Aim/context/range checks, recipient state,
                // and native callees can fail; the old exception type alone cannot identify the cause.
                Main.Warning($"[Cone] native recipient query unavailable ({key}, {ex.GetType().Name}: {ex.Message}); cone candidate omitted");
        }

        internal sealed class Query : IProjectileArea
        {
            private readonly AbilityDeliverProjectile m_Projectile;
            private readonly AbilityExecutionContext m_Context;
            private readonly UnitEntityData m_Caster;
            private readonly Vector3 m_Launch;
            private readonly Vector2 m_Direction;
            private readonly string m_BlueprintKey;
            private readonly bool m_SparesAllies;
            /// <summary>★ mod compatibility: a cone narrower than the native one (degrees to each side); 0 = the native cone.</summary>
            private readonly float m_HalfAngle;

            /// <summary>The planned ground casting position, before the native eye/body launch offset.</summary>
            public Vector3 Origin { get; }
            public float Range { get; }
            public ProjectileFootprintKey FootprintKey { get; }
            public bool IsValid { get; private set; } = true;

            internal Query(AbilityDeliverProjectile projectile, AbilityExecutionContext context, UnitEntityData caster,
                Vector3 origin, Vector3 launch, Vector2 direction, float range, string blueprintKey, bool sparesAllies, float halfAngle = 0f)
            {
                m_Projectile = projectile;
                m_Context = context;
                m_Caster = caster;
                Origin = origin;
                m_Launch = launch;
                m_Direction = direction;
                Range = range;
                m_BlueprintKey = blueprintKey;
                m_SparesAllies = sparesAllies;
                m_HalfAngle = halfAngle > 0f && halfAngle < 45f ? halfAngle : 0f;
                FootprintKey = new ProjectileFootprintKey(isLine: false, sparesAllies, launch.x, launch.y, launch.z,
                    direction.x, direction.y, range, m_HalfAngle);
            }

            public bool WithAim(Vector3 aimPoint, out IProjectileArea area)
            {
                bool ok = WithAim(aimPoint, out Query reaimed);
                area = reaimed;
                return ok;
            }

            public bool WithAim(Vector3 aimPoint, out Query query)
            {
                query = null;
                if (!IsValid || m_Caster == null) return false;
                try
                {
                    Vector3 eye = Origin + (m_Caster.EyePosition - m_Caster.Position);
                    Vector3 direction = aimPoint - eye;
                    direction.y = 0f;
                    if (!Finite(eye) || !Finite(direction) || !(direction.sqrMagnitude > 0f)) return false;
                    direction.Normalize();
                    Vector3 launch = eye + direction * m_Caster.Corpulence;
                    if (!Finite(launch)) return false;
                    query = new Query(m_Projectile, m_Context, m_Caster, Origin, launch,
                        new Vector2(direction.x, direction.z), Range, m_BlueprintKey, m_SparesAllies, m_HalfAngle);
                    return true;
                }
                catch (Exception ex)
                {
                    Report(m_BlueprintKey, ex);
                    return false;
                }
            }

            /// <summary>
            /// Includes unconscious recipients like native delivery. Any native failure invalidates this whole aim;
            /// callers must not keep an earlier enemy result after an ally query fails.
            /// </summary>
            public bool Reaches(UnitEntityData recipient)
            {
                if (!IsValid) throw new InvalidOperationException("Cone recipient query was already invalidated");
                if (recipient == null || ReferenceEquals(recipient, m_Caster)) return false;
                try
                {
                    if (recipient.Descriptor?.State == null)
                        throw new InvalidOperationException("Cone recipient state is unavailable");
                    if (recipient.Descriptor.State.IsDead) return false;
                    // Native WouldTargetPointCone runs LineOfSightGeometry.HasObstacle before checking 2D distance.
                    // Match ReachesAt's conservative horizontal bound so far-away units never trigger sight raycasts.
                    if (recipient.View != null &&
                        TacticalEngine.HorizontalDistance(recipient.EyePosition, m_Launch) > Range + recipient.View.Corpulence + 0.5f)
                        return false;
                    if (m_HalfAngle > 0f && !WithinAngle(recipient.Position)) return false;
                    return s_Target(m_Projectile, m_Context, m_Caster, recipient, m_Launch, m_Direction, Range);
                }
                catch (Exception ex)
                {
                    IsValid = false;
                    Report(m_BlueprintKey, ex);
                    throw new InvalidOperationException("Native cone recipient query failed; discard this aim", ex);
                }
            }

            /// <summary>
            /// ★ v0.3.29 test 5: <paramref name="recipient"/> would be caught standing at <paramref name="at"/> - the game's own
            /// target rule (CanTargetUnit: Selective) and point test (WouldTargetPointCone: sight, the 45-degree edges, range,
            /// the body), the recipient's eye height carried over. For a walk it has not finished: a position that cannot be
            /// read is not caught, and it never invalidates the aim.
            /// </summary>
            public bool ReachesAt(UnitEntityData recipient, Vector3 at)
            {
                if (!IsValid || recipient == null || ReferenceEquals(recipient, m_Caster) || !BindCanTarget()) return false;
                try
                {
                    if (recipient.Descriptor?.State == null || recipient.Descriptor.State.IsDead) return false;
                    float body = recipient.View != null ? recipient.View.Corpulence : recipient.Corpulence;
                    Vector3 eye = at + (recipient.EyePosition - recipient.Position);
                    // Beyond the cone's range from its launch point no edge reaches it: no sight ray is cast for it.
                    if (TacticalEngine.HorizontalDistance(eye, m_Launch) > Range + body + 0.5f) return false;
                    if (m_HalfAngle > 0f && !WithinAngle(at)) return false;
                    return s_CanTarget(m_Projectile, m_Context, recipient) &&
                           m_Projectile.WouldTargetPointCone(m_Launch, eye, body, m_Direction, Range);
                }
                catch
                {
                    return false;
                }
            }

            /// <summary>The forged cone's own test: the angle from the caster to the unit's middle (SpellForge.Targets).</summary>
            private bool WithinAngle(Vector3 at)
            {
                var to = new Vector2(at.x - Origin.x, at.z - Origin.z);
                return to.sqrMagnitude <= 0.01f || Vector2.Angle(m_Direction, to) <= m_HalfAngle;
            }

            /// <summary>All-or-none selection; a failed ally/geometry query cannot silently disappear from the result.</summary>
            public bool TryRecipients(IEnumerable<UnitEntityData> pool, out List<UnitEntityData> reached)
            {
                reached = null;
                if (!IsValid || pool == null) return false;
                try
                {
                    var selected = new List<UnitEntityData>();
                    var seen = new HashSet<UnitEntityData>();
                    foreach (var unit in pool)
                        if (seen.Add(unit) && Reaches(unit)) selected.Add(unit);
                    reached = selected;
                    return true;
                }
                catch
                {
                    IsValid = false;
                    return false;
                }
            }
        }
    }
}
