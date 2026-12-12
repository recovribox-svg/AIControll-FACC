// ★ v1.0.2: read-only reading of the buff immunities installed mods add to RuleCanApplyBuff, so the AI sees an immunity the
// game will apply: TabletopTweaks-Core's BuffDescriptorImmunityAgainstAlignment and SpellImmunityToSpellDescriptorAgainstAlignment,
// IsekaiMod's HostileBuffDescriptorImmunity, and TabletopTweaks-Core's UnitPartIgnoreBuffDescriptorImmunity, which its patch of
// BuffDescriptorImmunity.IsImmune subtracts. Components are matched by exact type name and field layout; their fields are
// read, never their methods run. An unknown component stays unread.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.EntitySystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Enums;
using Kingmaker.UnitLogic;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class ModdedBuffImmunity
    {
        public const int None = 0, TttBuffAgainstAlignment = 1, TttSpellAgainstAlignment = 2, IsekaiHostile = 3;

        public static readonly string[] KnownTypes =
        {
            null,
            "TabletopTweaks.Core.NewComponents.BuffDescriptorImmunityAgainstAlignment",
            "TabletopTweaks.Core.NewComponents.SpellImmunityToSpellDescriptorAgainstAlignment",
            "IsekaiMod.Components.HostileBuffDescriptorImmunity",
        };

        public const string IgnorePartName = "TabletopTweaks.Core.NewUnitParts.UnitPartIgnoreBuffDescriptorImmunity";

        private sealed class Layout
        {
            public int Kind;
            public FieldInfo Descriptor, Alignment, IgnoreFeature, CheckFact, FactToCheck;
        }

        private static readonly Dictionary<Type, Layout> Layouts = new Dictionary<Type, Layout>();
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>Which known modded immunity <paramref name="component"/> is (0: none or a layout that does not match).</summary>
        public static int KindOf(BlueprintComponent component) => component == null ? None : LayoutOf(component.GetType())?.Kind ?? None;

        private static Layout LayoutOf(Type type)
        {
            if (Layouts.TryGetValue(type, out var layout)) return layout;
            layout = null;
            try
            {
                int kind = Array.IndexOf(KnownTypes, type.FullName);
                if (kind > 0)
                {
                    var read = new Layout { Kind = kind, Descriptor = Field(type, "Descriptor", typeof(SpellDescriptorWrapper)) };
                    bool ok = read.Descriptor != null;
                    if (kind != IsekaiHostile)
                    {
                        read.Alignment = Field(type, "Alignment", typeof(AlignmentComponent));
                        read.IgnoreFeature = Field(type, "m_IgnoreFeature", typeof(BlueprintUnitFactReference));
                        read.CheckFact = Field(type, "CheckFact", typeof(bool));
                        read.FactToCheck = Field(type, "m_FactToCheck", typeof(BlueprintUnitFactReference));
                        ok &= read.Alignment != null && read.IgnoreFeature != null && read.CheckFact != null && read.FactToCheck != null;
                    }
                    if (ok) layout = read;
                    Report("layout|" + type.FullName, ok
                        ? $"[Interop] buff immunity component {type.FullName} ({type.Assembly.GetName().Name}) read for buff immunity"
                        : $"[Interop] buff immunity component {type.FullName} ({type.Assembly.GetName().Name}) has another layout; its immunity is not read");
                }
            }
            catch
            {
                layout = null;
            }
            Layouts[type] = layout;
            return layout;
        }

        private static FieldInfo Field(Type type, string name, Type fieldType)
        {
            var field = type.GetField(name, Fields);
            return field != null && field.FieldType == fieldType ? field : null;
        }

        /// <summary>
        /// The modded component refuses a buff on <paramref name="owner"/> from <paramref name="caster"/> whose context carries
        /// <paramref name="descriptor"/> (ModdedImmunityRules, the mods' own logic).
        /// </summary>
        public static bool Refuses(BlueprintComponent component, int kind, UnitEntityData owner, UnitEntityData caster,
                                     SpellDescriptor descriptor, SpellDescriptor ignored)
        {
            var layout = LayoutOf(component.GetType());
            if (layout == null || layout.Kind != kind) return false;
            try
            {
                long immuneTo = (long)((SpellDescriptorWrapper)layout.Descriptor.GetValue(component)).Value;
                bool hasCaster = caster != null;
                bool pierces = hasCaster && (bool)caster.State.Features.MythicReduceResistances;
                if (kind == IsekaiHostile)
                {
                    bool hostile = hasCaster && caster != owner && caster.IsEnemy(owner);
                    return ModdedImmunityRules.HostileRefuses(immuneTo, (long)descriptor, hasCaster, hostile, pierces);
                }
                if (kind == TttBuffAgainstAlignment) immuneTo &= ~(long)ignored;
                var alignment = (AlignmentComponent)layout.Alignment.GetValue(component);
                var ignore = ((BlueprintUnitFactReference)layout.IgnoreFeature.GetValue(component))?.Get();
                bool checkFact = (bool)layout.CheckFact.GetValue(component);
                var checkedFact = checkFact ? ((BlueprintUnitFactReference)layout.FactToCheck.GetValue(component))?.Get() : null;
                return ModdedImmunityRules.AgainstAlignmentRefuses(immuneTo, (long)descriptor, pierces, hasCaster,
                    hasCaster && ignore != null && caster.Descriptor.HasFact(ignore),
                    checkFact, hasCaster && checkedFact != null && caster.Descriptor.HasFact(checkedFact),
                    hasCaster && AlignmentExtension.HasComponent(caster.Descriptor.Alignment.ValueRaw, alignment),
                    (descriptor & SpellDescriptorOperations.GetAlignmentDescriptor(alignment)) != 0);
            }
            catch
            {
                return false;
            }
        }

        private static readonly Lazy<Func<UnitEntityData, object>> IgnorePart = new Lazy<Func<UnitEntityData, object>>(BindIgnorePart);
        private static FieldInfo s_Entries, s_EntryDescriptor;
        private static int s_IgnoredFrame = -1;
        private static readonly Dictionary<UnitEntityData, SpellDescriptor> s_Ignored = new Dictionary<UnitEntityData, SpellDescriptor>();

        /// <summary>
        /// The descriptors TabletopTweaks-Core's UnitPartIgnoreBuffDescriptorImmunity lists on <paramref name="unit"/> (its
        /// Descriptors entries; the patched BuffDescriptorImmunity.IsImmune leaves them out). None without the mod or the part.
        /// </summary>
        public static SpellDescriptor IgnoredDescriptors(UnitEntityData unit)
        {
            var get = IgnorePart.Value;
            if (get == null || unit == null) return SpellDescriptor.None;
            int frame = Time.frameCount;
            if (frame != s_IgnoredFrame) { s_Ignored.Clear(); s_IgnoredFrame = frame; }
            if (s_Ignored.TryGetValue(unit, out var known)) return known;
            var result = SpellDescriptor.None;
            try
            {
                var part = get(unit);
                if (part != null && s_Entries?.GetValue(part) is IList entries)
                    foreach (var entry in entries)
                        if (entry != null)
                        {
                            s_EntryDescriptor ??= entry.GetType().GetField("Descriptor", Fields);
                            if (s_EntryDescriptor?.GetValue(entry) is SpellDescriptor d) result |= d;
                        }
            }
            catch
            {
                result = SpellDescriptor.None;
            }
            s_Ignored[unit] = result;
            return result;
        }

        private static Func<UnitEntityData, object> BindIgnorePart()
        {
            try
            {
                Type type = null;
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (assembly.GetName().Name != "TabletopTweaks-Core") continue;
                    type = assembly.GetType(IgnorePartName, false);
                    if (type != null) break;
                }
                if (type == null || !typeof(EntityPart).IsAssignableFrom(type)) return null;
                s_Entries = type.GetField("Descriptors", Fields);
                if (s_Entries == null || !typeof(IList).IsAssignableFrom(s_Entries.FieldType))
                {
                    Report("ignore-layout", $"[Interop] {IgnorePartName} has another layout; its ignored immunities are not read");
                    return null;
                }
                var get = typeof(EntityDataBase).GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .Single(m => m.Name == "Get" && m.IsGenericMethodDefinition && m.GetGenericArguments().Length == 1 &&
                                 m.GetParameters().Length == 0)
                    .MakeGenericMethod(type);
                var unit = Expression.Parameter(typeof(UnitEntityData), "unit");
                return Expression.Lambda<Func<UnitEntityData, object>>(
                    Expression.Convert(Expression.Call(unit, get), typeof(object)), unit).Compile();
            }
            catch (Exception ex)
            {
                Report("ignore-bind", $"[Interop] {IgnorePartName} unavailable ({ex.GetType().Name}: {ex.Message})");
                return null;
            }
        }

        private static void Report(string key, string text)
        {
            try { AbilityDiscovery.ReportOnce("modded-immunity|" + key, text); }
            catch { }
        }
    }
}
