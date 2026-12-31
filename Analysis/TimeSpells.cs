using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Buffs;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using UnityEngine;

namespace CompanionAI_Pathfinder.Analysis
{
    /// <summary>
    /// ★ v1.0.6 review2: Chronomancy's abilities that act on time itself, known by the mod's own components (read by name: the
    /// mod is optional, and nothing here runs without it). Read only.
    /// </summary>
    public static class TimeSpells
    {
        public enum Kind { None, BorrowSwift, Regress }

        /// <summary>The moment a Temporal Regression goes back to.</summary>
        internal struct Anchor
        {
            internal int HitPoints;
            internal Vector3 Position;
            internal TimeSpan StartedAt;
            internal bool Mythic;
        }

        private const string Space = "Chronomancy.";
        private static readonly Dictionary<BlueprintAbility, Kind> s_Kinds = new Dictionary<BlueprintAbility, Kind>();

        public static Kind KindOf(BlueprintAbility blueprint)
        {
            if (blueprint == null) return Kind.None;
            if (s_Kinds.TryGetValue(blueprint, out var kind)) return kind;
            kind = Kind.None;
            foreach (var c in blueprint.ComponentsArray)
            {
                string name = c?.GetType().FullName;
                if (name == Space + "BorrowRestriction") kind = Kind.BorrowSwift;
                else if (name == Space + "RegressionRestriction" && !blueprint.IsSpell) kind = Kind.Regress;   // not the spell that sets the anchor
            }
            s_Kinds[blueprint] = kind;
            return kind;
        }

        /// <summary>The mod's marker on an ability: a slot prepared after the rest (Retroactive Preparation) is the player's.</summary>
        public static bool IsState(BlueprintComponent component, out bool actsWhenItEnds)
        {
            actsWhenItEnds = false;
            var type = component?.GetType();
            if (type?.FullName != Space + "MythicChronomancyState") return false;
            actsWhenItEnds = AccessTools.Field(type, "HealOnExit")?.GetValue(component) is true ||
                             AccessTools.Field(type, "SlowOnExit")?.GetValue(component) is true;
            return true;
        }

        /// <summary>The anchor <paramref name="unit"/> can go back to; false when it has none or the mod's data cannot be read.</summary>
        internal static bool TryAnchor(UnitEntityData unit, out Anchor anchor)
        {
            anchor = default;
            if (unit?.Buffs == null) return false;
            foreach (var buff in unit.Buffs.RawFacts)
            {
                var component = buff?.Blueprint?.ComponentsArray.FirstOrDefault(c => c?.GetType().FullName == Space + "RegressionAnchor");
                if (component == null) continue;
                try
                {
                    var type = component.GetType();
                    var data = AccessTools.Method(type, "Read", new[] { typeof(Buff) })?.Invoke(null, new object[] { buff });
                    if (data == null) return false;
                    var kind = data.GetType();
                    anchor.HitPoints = (int)AccessTools.Field(kind, "HitPoints").GetValue(data);
                    anchor.Position = (Vector3)AccessTools.Field(kind, "Position").GetValue(data);
                    anchor.StartedAt = (TimeSpan)AccessTools.Field(kind, "StartedAt").GetValue(data);
                    anchor.Mythic = (bool)AccessTools.Field(kind, "Mythic").GetValue(data);
                    return true;
                }
                catch (Exception ex)
                {
                    Main.Verbose($"[Interop] Temporal Regression's anchor could not be read: {ex.Message}");
                    return false;
                }
            }
            return false;
        }

        /// <summary>
        /// A buff that takes its bearer out of the fight for good and out of everybody's reach (Temporal Stasis): it can neither act
        /// nor be hurt, and a fight with nobody else left does not end.
        /// </summary>
        internal static bool Suspends(BlueprintBuff buff) =>
            buff?.GetComponent<Kingmaker.UnitLogic.FactLogic.Untargetable>() != null &&
            buff.GetComponents<Kingmaker.UnitLogic.FactLogic.AddCondition>().Any(c => c.Condition == Kingmaker.UnitLogic.UnitCondition.CantAct);
    }
}
