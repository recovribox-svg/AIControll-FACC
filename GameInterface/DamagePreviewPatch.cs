using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Kingmaker.Designers.Mechanics.Buffs;
using Kingmaker.UnitLogic.FactLogic;
using CompanionAI_Pathfinder.Tactics;

namespace CompanionAI_Pathfinder.GameInterface
{
    /// <summary>
    /// ★ v1.0.3 review6: a protection with a pool (Stoneskin, Protection from Arrows, Protection from Energy) is not used up by a
    /// damage estimate (Tactics/DamagePreview). The virtual OnSpendPool is patched, not SpendPool: that one is small enough to be
    /// compiled into its caller, out of a patch's reach.
    /// </summary>
    [HarmonyPatch]
    public static class DamagePreviewPatch
    {
        private const string Spend = "OnSpendPool", Replacements = "TabletopTweaks-Core";
        private static bool s_Covered;

        [HarmonyTargetMethods]
        public static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(AddDamageResistanceBase), Spend);
            yield return AccessTools.DeclaredMethod(typeof(WizardEnergyAbsorption), Spend);
        }

        [HarmonyPrefix]
        public static bool Prefix() => !DamagePreview.Running;

        /// <summary>Tabletop Tweaks replaces the game's damage-reduction components with its own, which spend their pools the same way.
        /// It may load after this mod: looked for once, at the first estimate.</summary>
        internal static void CoverReplacements()
        {
            if (s_Covered) return;
            s_Covered = true;
            CoverOneTimeEffects();
            try
            {
                var assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == Replacements);
                if (assembly == null || Main.HarmonyInstance == null) return;
                var prefix = new HarmonyMethod(AccessTools.Method(typeof(DamagePreviewPatch), nameof(Prefix)));
                int covered = 0;
                foreach (var spend in SpendersOf(assembly))
                {
                    Main.HarmonyInstance.Patch(spend, prefix: prefix);
                    covered++;
                }
                Main.Log($"[Interop] {Replacements}: {covered} damage-reduction pool method(s) kept out of damage estimates");
            }
            catch (Exception ex) { Main.Log($"[Interop] {Replacements}: its damage-reduction pools could not be covered ({ex.GetType().Name}: {ex.Message})"); }
        }

        /// <summary>Other mods' damage handlers that end their buff, or strike back, as soon as the damage rule has run: an estimate
        /// would use up a charge's bonus, or hurt the caster.</summary>
        public static readonly string[][] OneTimeEffects =
        {
            new[] { Replacements, "TabletopTweaks.Core.NewComponents.AddOutgoingWeaponDamageBonus" },
            new[] { "ExpandedContent", "ExpandedContent.Tweaks.Components.SpellDamageBonusWithRelect" }
        };

        private static void CoverOneTimeEffects()
        {
            foreach (var effect in OneTimeEffects)
                try
                {
                    var handler = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == effect[0])?.GetType(effect[1])
                        ?.GetMethod("OnEventDidTrigger", AccessTools.allDeclared);
                    if (handler != null && Main.HarmonyInstance != null)
                        Main.HarmonyInstance.Patch(handler, prefix: new HarmonyMethod(AccessTools.Method(typeof(DamagePreviewPatch), nameof(Prefix))));
                }
                catch (Exception ex) { Main.Log($"[Interop] {effect[1]} could not be kept out of damage estimates ({ex.GetType().Name}: {ex.Message})"); }
        }

        /// <summary>The methods of <paramref name="assembly"/> that spend a damage reduction's pool.</summary>
        public static IEnumerable<MethodInfo> SpendersOf(Assembly assembly) =>
            AccessTools.GetTypesFromAssembly(assembly).Where(t => t != null && t.IsClass && !t.IsGenericTypeDefinition)
                .Select(t => t.GetMethod(Spend, AccessTools.allDeclared)).Where(m => m != null && !m.IsAbstract);
    }
}
