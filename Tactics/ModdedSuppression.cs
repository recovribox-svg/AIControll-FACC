// ★ v1.0.3 review6 (Tabletop Tweaks compatibility): with Tabletop Tweaks the suppression of buffs has a part of its own
// (UnitPartBuffSupressTTT) beside the game's: a change of shape suppresses size changes (Enlarge Person on a formed ally),
// and the effects it fixed (Unbreakable Heart, Remove Fear) suppress through it. Read only: its standing entries, by the
// names of their fields; nothing is created on the unit.
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.EntitySystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Buffs.Blueprints;

namespace CompanionAI_Pathfinder.Tactics
{
    internal static class ModdedSuppression
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private sealed class Binding
        {
            internal Func<UnitEntityData, object> Get;
            internal FieldInfo Entries, Buffs, Schools, Descriptor;
            internal Type Listed, Size;
        }

        // Bound at the first appraisal of a fight, after every mod is loaded.
        private static readonly Lazy<Binding> Api = new Lazy<Binding>(Bind);

        /// <summary>The unit's own Tabletop Tweaks suppression part; null without the mod or the part.</summary>
        internal static object PartOf(UnitEntityData unit) => Api.Value?.Get(unit);

        /// <summary>UnitPartBuffSupressTTT.IsSuppressedContinuously for a buff about to arrive.</summary>
        internal static bool Suppresses(object part, BlueprintBuff buff, SpellDescriptor descriptor, SpellSchool school)
        {
            var api = Api.Value;
            if (part == null || api == null || buff == null || !(api.Entries.GetValue(part) is IEnumerable entries)) return false;
            foreach (var entry in entries)
            {
                if (entry == null) continue;
                if (api.Size.IsInstanceOfType(entry))
                {
                    if ((descriptor & SpellDescriptor.Polymorph) == 0 && buff.GetComponent<Kingmaker.Designers.Mechanics.Buffs.ChangeUnitSize>() != null) return true;
                }
                else if (api.Listed.IsInstanceOfType(entry))
                {
                    if (api.Descriptor.GetValue(entry) is SpellDescriptor against && (against & descriptor) != 0 ||
                        api.Schools.GetValue(entry) is SpellSchool[] schools && schools.Contains(school) ||
                        api.Buffs.GetValue(entry) is BlueprintBuffReference[] buffs && buffs.Any(b => b != null && b.Guid == buff.AssetGuid)) return true;
                }
            }
            return false;
        }

        private static Binding Bind()
        {
            try
            {
                var assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "TabletopTweaks-Core");
                var part = assembly?.GetType("TabletopTweaks.Core.NewUnitParts.UnitPartBuffSupressTTT");
                if (part == null) return null;
                var listed = part.GetNestedType("ContinuousSuppressionEffectEntry", Any | BindingFlags.Static);
                var get = typeof(EntityDataBase).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .Single(m => m.Name == "Get" && m.IsGenericMethodDefinition && m.GetGenericArguments().Length == 1 && m.GetParameters().Length == 0)
                    .MakeGenericMethod(part);
                var binding = new Binding
                {
                    Get = (Func<UnitEntityData, object>)Delegate.CreateDelegate(typeof(Func<UnitEntityData, object>), get),
                    Entries = part.GetField("ContinuousSuppressionEntries", Any), Listed = listed,
                    Size = part.GetNestedType("ContinuousSuppressionPolymorphEntry", Any | BindingFlags.Static),
                    Buffs = listed?.GetField("Buffs", Any), Schools = listed?.GetField("Schools", Any), Descriptor = listed?.GetField("Descriptor", Any)
                };
                if (binding.Entries == null || binding.Size == null || binding.Buffs == null || binding.Schools == null || binding.Descriptor == null)
                    throw new MissingMemberException("the suppression part has changed");
                return binding;
            }
            catch (Exception ex)
            {
                Main.Log($"[Interop] Tabletop Tweaks' buff suppression could not be read ({ex.Message}); buffs it suppresses are not recognized");
                return null;
            }
        }
    }
}
