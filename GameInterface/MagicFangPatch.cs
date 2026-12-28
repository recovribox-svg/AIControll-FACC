// ★ v1.0.4 choices2 (choices1 playtest, GameLogFull.txt): Magic Fang without an error on every natural attack's numbers.
//
// The game's Magic Fang buffs (MagicFangBuff, MagicFangGreaterBuff1-5; also a few others) carry EquipmentWeaponTypeEnhancement, a
// component written for items. On a creature it adds its enhancement and then asks its owner, as an item, for the wielder: "Specified
// cast is not valid". The bonus is in by then, but the game writes the error with its whole stack to its log. Every damage or attack
// reading of a natural weapon runs it, AI Control's estimates included: 30,064 errors in one session, 1.5 million log lines.
//
// On a creature's fact the patch does what the game completes before it fails, so every number stays the same. Items are untouched.
using System;
using HarmonyLib;
using Kingmaker.Designers.Mechanics.EquipmentEnchants;
using Kingmaker.EntitySystem;
using Kingmaker.Enums;
using Kingmaker.Items;
using Kingmaker.RuleSystem.Rules;

namespace CompanionAI_Pathfinder.GameInterface
{
    [HarmonyPatch(typeof(EquipmentWeaponTypeEnhancement), nameof(EquipmentWeaponTypeEnhancement.OnEventAboutToTrigger))]
    public static class MagicFangPatch
    {
        private static readonly Func<EquipmentWeaponTypeEnhancement, EntityFact> FactOf =
            AccessTools.MethodDelegate<Func<EquipmentWeaponTypeEnhancement, EntityFact>>(
                AccessTools.PropertyGetter(typeof(EquipmentWeaponTypeEnhancement), "Fact"));

        [HarmonyPrefix]
        public static bool Prefix(EquipmentWeaponTypeEnhancement __instance, RuleCalculateWeaponStats evt)
        {
            if (!Main.Enabled) return true;
            EntityFact fact;
            try { fact = FactOf(__instance); }
            catch { return true; }
            if (fact == null || fact.Owner is ItemEntity || evt?.Weapon?.Blueprint == null) return true;
            var weapon = evt.Weapon.Blueprint;
            if (Applies(__instance.AllNaturalAndUnarmed, weapon.IsNatural || weapon.IsUnarmed, weapon.Category == __instance.Category))
            {
                evt.Enhancement.AddModifier(new Modifier(__instance.Enhancement, fact,
                    __instance.IsStackable ? ModifierDescriptor.UntypedStackable : ModifierDescriptor.Enhancement));
                evt.EnhancementTotal += __instance.Enhancement;
            }
            return false;
        }

        /// <summary>EquipmentWeaponTypeEnhancement.CheckWeapon.</summary>
        public static bool Applies(bool allNaturalAndUnarmed, bool naturalOrUnarmed, bool sameCategory) =>
            allNaturalAndUnarmed && naturalOrUnarmed || sameCategory;
    }
}
