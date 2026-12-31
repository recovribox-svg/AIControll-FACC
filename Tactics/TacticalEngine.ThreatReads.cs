using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Kingmaker.Controllers.Combat;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    // ★ v1.0.5 (performance, choices2 log): a walk is checked for attacks of opportunity every 0.75 m against every enemy, and a
    // crowded approach prices up to 16 other sides of its target: a decision with 30 approaches asked "does it threaten this
    // spot" tens of thousands of times, and each time the game searched the enemy's threatening hand, its concealment entries
    // and conditions again. Only the distance and the line of sight depend on the spot; the rest is read once per pair and
    // decision, with the native test's own terms (UnitEngagementExtension.IsReach, UnitPartConcealment.Calculate).
    public static partial class TacticalEngine
    {
        private readonly struct ThreatPair : IEquatable<ThreatPair>
        {
            private readonly UnitEntityData m_Enemy, m_Unit;
            internal ThreatPair(UnitEntityData enemy, UnitEntityData unit) { m_Enemy = enemy; m_Unit = unit; }
            public bool Equals(ThreatPair other) => ReferenceEquals(m_Enemy, other.m_Enemy) && ReferenceEquals(m_Unit, other.m_Unit);
            public override bool Equals(object obj) => obj is ThreatPair other && Equals(other);
            public override int GetHashCode() => unchecked(RuntimeHelpers.GetHashCode(m_Enemy) * 397 ^ RuntimeHelpers.GetHashCode(m_Unit));
        }

        private static readonly Dictionary<ThreatPair, float> s_ThreatReach = new Dictionary<ThreatPair, float>();
        private static int s_ThreatFrame = -1;

        /// <summary>Forget the threat reads: a new decision, or a state changed for a preview (CombatMath.ClearAttackCache).</summary>
        internal static void ClearThreatReads() => s_ThreatReach.Clear();

        /// <summary>
        /// The distance within which <paramref name="enemy"/> threatens <paramref name="unit"/> now (bodies and weapon reach), 0 when it
        /// cannot act, holds nothing that threatens or cannot perceive it at all. A failed read is not kept: it throws as before.
        /// </summary>
        private static float ThreatReach(UnitEntityData enemy, UnitEntityData unit)
        {
            if (s_ThreatFrame != Time.frameCount) { s_ThreatFrame = Time.frameCount; s_ThreatReach.Clear(); }
            var key = new ThreatPair(enemy, unit);
            if (s_ThreatReach.TryGetValue(key, out float reach)) return reach;
            reach = 0f;
            if (enemy.Descriptor.State.CanAct)
            {
                var hand = enemy.GetThreatHand();
                if (hand != null && (Kingmaker.UnitLogic.Parts.UnitPartConcealment.Calculate(enemy, unit) != Kingmaker.Enums.Concealment.Total ||
                                     CombatMath.SensesWithin(enemy, unit, hand.Weapon.AttackRange.Meters)))
                    reach = enemy.View.Corpulence + unit.View.Corpulence + hand.Weapon.AttackRange.Meters;
            }
            s_ThreatReach[key] = reach;
            return reach;
        }
    }
}
