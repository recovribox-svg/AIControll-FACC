using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes;
using Kingmaker.UnitLogic.Class.Kineticist.Properties;
using Kingmaker.UnitLogic.Mechanics.Properties;

namespace CompanionAI_Pathfinder.Tactics
{
    // Inspected installed Tome Burn Resistance: sum(character-level burn, -2 * burn when the feat is owned).
    // Read the actual objects; never invoke a mod getter, condition, factory or initializer.
    internal static class ModdedBurnProperties
    {
        private const string Composite = "TabletopTweaks.Core.NewComponents.Properties.CompositeCustomPropertyGetter";
        private const string HasFeature = "TomeOfTheFirebird.New_Components.Properties.HasFeaturePropertyGetter";
        private static readonly Guid CoreModule = new Guid("cdfed43f-53a0-4186-a181-75496eecec8f");
        // ★ v1.0.6 review3: 0.7.17 - this getter and the toggle spend patch are the same code as in the version inspected first.
        private static readonly Guid CoreModule0717 = new Guid("d9431269-f4c0-4ac3-8774-fe50b9c36ad9");
        /// <summary>Whether a Tabletop Tweaks Core module is one whose burn getter and toggle spend patch were read and compared.</summary>
        internal static bool IsInspectedCore(Guid module) => module == CoreModule || module == CoreModule0717;
        private static readonly Guid TomeModule = new Guid("6b63b5c2-ba69-4676-992f-ec22b4b92cb7");
        private const BindingFlags Fields = BindingFlags.Public | BindingFlags.Instance;
        private static readonly System.Collections.Generic.HashSet<string> MvidNotices = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);

        // ★ v0.5.0 audit (MOD-02): keep fail-closed single-version MVID pins intact while surfacing mod updates once per session.
        private static void NoteMvidMismatch(string modLabel, Type type, Guid expected)
        {
            if (type == null) return;
            string key = $"{modLabel}|{type.FullName}|{type.Module.ModuleVersionId}";
            if (MvidNotices.Count < 32 && MvidNotices.Add(key))
                Main.Log($"[Interop] {modLabel} property '{type.FullName}' has module MVID {type.Module.ModuleVersionId} " +
                         $"(expected {expected}); staying fail-closed on burn-property reading until that version is verified");
        }

        private sealed class Layout
        {
            internal readonly FieldInfo Properties, Mode, Property, Bonus, Numerator, Denominator;
            internal Layout(Type type)
            {
                if (type.FullName != Composite) return;
                if (!IsInspectedCore(type.Module.ModuleVersionId))
                {
                    NoteMvidMismatch("TabletopTweaks-Core", type, CoreModule0717);
                    return;
                }
                Properties = type.GetField("Properties", Fields); Mode = type.GetField("CalculationMode", Fields);
                var entry = Properties?.FieldType.GetElementType();
                if (entry?.FullName != Composite + "+ComplexCustomProperty" || entry.Module != type.Module) return;
                Property = entry.GetField("Property", Fields); Bonus = entry.GetField("Bonus", Fields);
                Numerator = entry.GetField("Numerator", Fields); Denominator = entry.GetField("Denominator", Fields);
            }
        }
        private static readonly ConditionalWeakTable<Type, Layout> Layouts = new ConditionalWeakTable<Type, Layout>();

        internal static bool TryRead(PropertyValueGetter getter, Func<BlueprintFeatureBase, bool> ownsFeature,
            out KineticistBurnPropertyGetter basis, out bool composite, out int featureAdjustment)
        {
            basis = null; composite = false; featureAdjustment = 0;
            if (getter == null) return false;
            if (getter.GetType() == typeof(KineticistBurnPropertyGetter))
            { basis = (KineticistBurnPropertyGetter)getter; return true; }
            // ★ v1.0.8 review2: Dark Codex's own burn getter (CodexLib 1.8.3, read): the accepted burn, the same numbers as the game's getter
            // without multipliers. Elemental Embodiment's constant +1 does not change what more burn costs.
            if (getter.GetType().FullName == "CodexLib.PropertyKineticistBurn")
            { basis = new KineticistBurnPropertyGetter { Settings = getter.Settings }; return true; }
            // Native settings are applied to native burn below the property and rank layers. The inspected
            // optional composite contract still requires unchanged settings at every nested provider boundary.
            if (getter.Settings != null) return false;
            if (ownsFeature == null) return false;
            var layout = Layouts.GetValue(getter.GetType(), t => new Layout(t));
            if (layout.Property == null || layout.Bonus == null || layout.Numerator == null || layout.Denominator == null ||
                layout.Mode == null || Convert.ToInt32(layout.Mode.GetValue(getter)) != 0 ||
                !(layout.Properties?.GetValue(getter) is Array entries) || entries.Length != 2) return false;
            bool conditional = false;
            foreach (var entry in entries)
            {
                if (entry == null || (int)layout.Bonus.GetValue(entry) != 0 || (float)layout.Denominator.GetValue(entry) != 1f) return false;
                var property = layout.Property.GetValue(entry) as PropertyValueGetter;
                float numerator = (float)layout.Numerator.GetValue(entry);
                if (property?.GetType() == typeof(KineticistBurnPropertyGetter) && property.Settings == null && numerator == 1f)
                {
                    var burn = (KineticistBurnPropertyGetter)property;
                    if (basis != null || burn.MultiplyOnClassLevel || !burn.MultyplyOnCharacterLevel) return false;
                    basis = burn;
                    continue;
                }
                var type = property?.GetType();
                if (type?.FullName == HasFeature && type.Module.ModuleVersionId != TomeModule)
                {
                    NoteMvidMismatch("TomeOfTheFirebird", type, TomeModule);
                    return false;
                }
                if (conditional || type?.FullName != HasFeature || type.Module.ModuleVersionId != TomeModule || property.Settings != null || numerator != -2f ||
                    type.BaseType?.FullName != "TomeOfTheFirebird.New_Components.Properties.ConditionalPropertyGetter") return false;
                var nested = type.GetField("Property", Fields)?.GetValue(property) as KineticistBurnPropertyGetter;
                var feature = (type.GetField("featureBaseReference", Fields)?.GetValue(property) as BlueprintFeatureBaseReference)?.Get();
                if (nested?.GetType() != typeof(KineticistBurnPropertyGetter) || nested.Settings != null || nested.MultiplyOnClassLevel ||
                    nested.MultyplyOnCharacterLevel || feature == null) return false;
                featureAdjustment = ownsFeature(feature) ? -2 : 0;
                conditional = true;
            }
            composite = basis != null && conditional;
            return composite;
        }
    }
}
