// ★ v1.0.4 choices2 (playtest of choices1): damage against a last enemy, teleports, the three spell uses, areas without a shape and
// Magic Fang - on the game's blueprints and the compiled routes. Actor-free: no Game/Player, unit, context, Rulebook, cast or random
// roll. Not tactical competence.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Tactics;
using HarmonyLib;
using Kingmaker.Blueprints;
using Kingmaker.Controllers;
using Kingmaker.Designers.Mechanics.EquipmentEnchants;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.View.MapObjects;

namespace ProfileAudit
{
    internal static class V104Choices2Check
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        internal static List<string> Run(IEnumerable<SimpleBlueprint> loaded, out int failures)
        {
            int checks = 0, bad = 0;
            var lines = new List<string>();
            void Check(bool ok, string why)
            {
                checks++;
                if (!ok) bad++;
                lines.Add("V104-CHOICES2 " + (ok ? "passed: " : "FAILED: ") + why);
            }
            bool Uses(Type type, string method, params string[] names)
            {
                var body = BuffSuppressCheck.BodyWithLambdas(type, method);
                return names.All(n => body.Any(m => m.Name == n));
            }
            bool Patches(Type patch, Type target, string method)
            {
                var info = patch.GetCustomAttributes(typeof(HarmonyPatch), false).OfType<HarmonyPatch>().Single().info;
                return info.declaringType == target && info.methodName == method && target.GetMethod(method, Hidden) != null;
            }
            try
            {
                var list = loaded.ToList();
                var engine = typeof(TacticalEngine);
                var values = typeof(ValueModel);

                // Damage and control against the last enemies.
                Check(Uses(engine, "BuildContext", "ProgressShare", "PartyObserved") && Uses(engine, "TryFusionValuesOf", "s_ProgressShare") &&
                      Uses(engine, "DamageValue", "s_ProgressShare"),
                    "damage on a last enemy counts the rounds it spares, for ordinary and fused spells and weapons");
                float slow = ValueModel.ProgressShare(1, 6f), quick = ValueModel.ProgressShare(1, 1f), crowd = ValueModel.ProgressShare(8, 6f);
                Check(slow > quick && slow > crowd && crowd == ValueModel.MinProgressShare,
                    $"one enemy nobody can finish quickly: damage counts {slow:0.##} of its worth, {quick:0.##} when it is nearly down, {crowd:0.##} in a crowd");

                // Teleports.
                Check(Uses(engine, "AddPressureEscapes", "PressureRelief", "SpotDrop", "IncomingDamage", "IsPositionDangerous", "NoteEscape"),
                    "a pressed back-liner, a badly hurt or a held unit is offered spots out of its enemies' reach, by the danger taken off over the fight");
                Check(Uses(engine, "TeleportTargets", "EstimateWeaponAttack", "TurnedAllies") && Uses(engine, "TeleportArrival", "WalkAttackLoss", "TeleportArrivalWorth"),
                    "a fighter may land beside enemies its walk cannot reach this turn, for the full attacks saved");
                Check(Uses(engine, "TeleportAnchorAt", "WalkClaim"), "real time: a walking enemy is met where its walk ends");
                var doors = list.OfType<BlueprintAbility>().Where(a => a.GetComponent<AbilityCustomDimensionDoor>() != null).ToList();
                Check(doors.Count > 0 && Uses(engine, "TeleportNeedsWalking", "get_TeleportDelivery"),
                    $"a held caster may still use a teleport of the game's own kind ({doors.Count}, {doors.Count(a => a.GetComponent<AbilityRequirementCanMove>() != null)} of them ask for free movement)");

                // The three spell uses.
                foreach (var route in new[] { ("ScoreAbility", "damage, control and summons"), ("EvaluatePureSummonTiers", "summons of one spell"), ("TeleportReserve", "teleports") })
                    Check(Uses(engine, route.Item1, "RestDiscount"), "the spell use sets the price of a slot for " + route.Item2);
                Check(Uses(engine, "RestDiscount", "SpellSlotDiscount", "LimitedUseDiscount", "EffectiveSlotLevel") && Uses(engine, "ApplyProgressive", "NeededShare", "SlotDifficulty"),
                    "a slot's price follows its level and the fight; Conservative asks more of a low level in a hard fight");
                float low = ValueModel.SpellSlotDiscount(0.1f, 1f, 1, 9), high = ValueModel.SpellSlotDiscount(0.1f, 1f, 9, 9),
                      saved = ValueModel.SpellSlotDiscount(0.1f, ValueModel.ConservativeRestraint, 9, 9);
                Check(low > 0f && low < high && high < saved && ValueModel.SpellSlotDiscount(0.1f, 0f, 9, 9) == 0f && ValueModel.SpellSlotDiscount(1.2f, 1f, 9, 9) == 0f,
                    $"easy fight: a first-level slot keeps {1 - low:0.##}, a ninth {1 - high:0.##}, Conservative {1 - saved:0.##}, Aggressive all; hard fight: all");
                Check(SpellTierPolicy.NeededShare(0.1f) < SpellTierPolicy.NeededShare(1f) && SpellTierPolicy.NeededShare(5f) <= 0.7f, "Conservative: enough is little in an easy fight and most of the best in a hard one");

                // Lasting areas without a shape.
                var areas = list.OfType<BlueprintAbilityAreaEffect>().ToList();
                var shapeless = areas.Where(a => !AreaEntry.CanHoldUnits(a)).ToList();
                var bomb = list.OfType<BlueprintAbility>().FirstOrDefault(a => a.name == "CorrosionBombAbility");
                Check(shapeless.Any(a => a.name == "CorrosionBombArea") && shapeless.Count < areas.Count / 10 && bomb != null &&
                      !AbilityProfile.Get(bomb).SpawnedAreas.Any() && !AbilityProfile.Get(bomb).DealsDamage,
                    $"{shapeless.Count} of {areas.Count} areas have no shape the game can build ({string.Join(", ", shapeless.Select(a => a.name).OrderBy(n => n, StringComparer.Ordinal).Take(4))}...): nobody is ever inside, so the bomb is worth nothing");
                Check(Uses(typeof(AreaEffectView), "Contains", "get_Shape") && Uses(typeof(AreaEffectEntityData), "HandleEnd", "UpdateViewAndUnits", "MarkForDestroy") &&
                      Uses(typeof(AreaEffectsController), "EffectTick", "Tick"),
                    "game: an area asks its shape who is inside, also when it ends, and one loop updates all areas");
                Check(Patches(typeof(AreaTickGuardPatch), typeof(AreaEffectEntityData), "Tick") && Uses(typeof(AreaTickGuardPatch), "Prefix", "WithoutShape", "MarkForDestroy") &&
                      Uses(typeof(AreaTickGuardPatch), "Finalizer", "get_IsEnded", "MarkForDestroy") && AreaTickGuardPatch.TopFrames("a\n b\n c", 2) == "a < b",
                    "an area without a shape is removed at its first update; any other that fails no longer stops the areas behind it, and is named");

                // Magic Fang.
                var onUnits = list.OfType<BlueprintBuff>().Where(b => b.GetComponent<EquipmentWeaponTypeEnhancement>() != null).ToList();
                var native = typeof(EquipmentWeaponTypeEnhancement).GetMethod("OnEventAboutToTrigger", Hidden);
                var body = BuffSuppressCheck.BodyWithLambdas(typeof(EquipmentWeaponTypeEnhancement), "OnEventAboutToTrigger").Select(m => m.Name).ToList();
                Check(onUnits.Count > 0 && native != null && body.IndexOf("AddModifier") >= 0 && body.IndexOf("AddModifier") < body.IndexOf("get_Owner"),
                    $"game: an item's component on {onUnits.Count} creature buffs ({string.Join(", ", onUnits.Select(b => b.name).OrderBy(n => n, StringComparer.Ordinal).Take(3))}...) adds its bonus before it asks an item for its wielder and fails");
                Check(Patches(typeof(MagicFangPatch), typeof(EquipmentWeaponTypeEnhancement), "OnEventAboutToTrigger") &&
                      typeof(MagicFangPatch).GetField("FactOf", Hidden).GetValue(null) != null && Uses(typeof(MagicFangPatch), "Prefix", "AddModifier", "Applies") &&
                      MagicFangPatch.Applies(true, true, false) && MagicFangPatch.Applies(false, false, true) && !MagicFangPatch.Applies(true, false, false) && !MagicFangPatch.Applies(false, true, false),
                    "Magic Fang: the same bonus on the same weapons, without the error on every reading");
            }
            catch (Exception ex)
            {
                Check(false, "threw " + ex.GetType().Name + ": " + ex.Message + " " + ex.StackTrace?.Split('\n').FirstOrDefault());
            }
            lines.Insert(0, $"V104-CHOICES2 checks: {checks}, failures: {bad}");
            failures = bad;
            return lines;
        }
    }
}
