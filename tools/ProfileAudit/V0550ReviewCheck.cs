using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Mechanics.Actions;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.5.50 playtest review (docs/V0550_PLAYTEST_REVIEW.md): the native contracts and compiled routes of the fixes -
    /// potion hand-over and pending heals, the daily-use restraint (Grasp Heart), the summon cap (Death Knight), the
    /// escape-teleport worth and coverage (Dimension Door), the point-dispel shape guard and the [Unused] capacity.
    /// </summary>
    internal static class V0550ReviewCheck
    {
        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int failed = 0;
            void Check(bool valid, string detail)
            {
                if (!valid) failed++;
                lines.Add("V0550-REVIEW " + (valid ? "passed: " : "FAILED: ") + detail);
            }

            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            IEnumerable<MemberInfo> Members(Type owner, string method)
            {
                if (owner == null) yield break;
                string tag = "<" + method + ">";
                foreach (var m in owner.GetMethods(all).Where(m => m.Name == method || m.Name.Contains(tag)))
                    foreach (var r in SaveBoostCheck.ReferencedMembers(m)) yield return r;
                foreach (var nested in owner.GetNestedTypes(all))
                {
                    if (nested.Name.StartsWith(tag, StringComparison.Ordinal))
                    {
                        foreach (var m in nested.GetMethods(all))
                            foreach (var r in SaveBoostCheck.ReferencedMembers(m)) yield return r;
                    }
                    else if (nested.Name.StartsWith("<>c", StringComparison.Ordinal))
                    {
                        foreach (var m in nested.GetMethods(all).Where(m => m.Name.Contains(tag)))
                            foreach (var r in SaveBoostCheck.ReferencedMembers(m)) yield return r;
                    }
                }
            }
            bool Calls(Type owner, string method, string name) => Members(owner, method).Any(member => member.Name == name);
            var engine = typeof(TacticalEngine);
            object TeleportOf(AbilityProfile profile) => profile == null ? null : SummonEffectsCheck.Property(profile, "TeleportDelivery");
            BlueprintAbility StrikeOf(AbilityProfile profile) =>
                profile == null ? null : SummonEffectsCheck.Property(profile, "TeleportStrike") as BlueprintAbility;
            var memory = typeof(CombatMemory);

            // --- Native contracts ---
            var view = typeof(Kingmaker.View.MapObjects.AreaEffectView);
            var contains = view.GetMethod("Contains", new[] { typeof(UnityEngine.Vector3) });
            Check(contains != null && SaveBoostCheck.ReferencedMembers(contains).Any(m => m.Name == "get_Shape"),
                  "native AreaEffectView.Contains(point) reads Shape (null for a shape InitShape does not build)");
            var dispelRun = typeof(ContextActionDispelMagic).GetMethod("RunAction", all);
            Check(dispelRun != null && SaveBoostCheck.ReferencedMembers(dispelRun).Any(m => m.Name == "Contains" && m.DeclaringType == view),
                  "native point dispel calls AreaEffectView.Contains on each listed area");
            var spawnRun = typeof(ContextActionSpawnMonster).GetMethod("RunAction", all);
            var spawnRefs = spawnRun == null ? new List<MemberInfo>() : SaveBoostCheck.ReferencedMembers(spawnRun).ToList();
            Check(spawnRefs.Any(m => m.Name == "UseLimitFromSummonPool") && spawnRefs.Any(m => m.Name == "GetPool") &&
                  spawnRefs.Any(m => m.Name == "get_Count"),
                  "native ContextActionSpawnMonster.RunAction: a full summon pool with UseLimitFromSummonPool spawns nothing");
            var quickSlots = typeof(Kingmaker.Items.UnitBody).GetField("QuickSlots", all);
            Check(quickSlots?.FieldType == typeof(Kingmaker.Items.Slots.UsableSlot[]), "native UnitBody.QuickSlots is the belt (UsableSlot[])");

            // --- Blueprint readings ---
            var abilities = blueprints.OfType<BlueprintAbility>().ToLookup(a => a.name, StringComparer.Ordinal);
            BlueprintAbility Blueprint(string name) => abilities[name].FirstOrDefault();
            var single = Blueprint("DimensionDoorCasterOnly");
            Check(single != null && TeleportOf(AbilityProfile.Get(single)) != null && !AbilityProfile.Get(single).HasDetectableEffect,
                  "Dimension Door, Single is read as a teleport, with no other effect");
            // ★ teleport inventory (author question): what the reader makes of every teleport a party can have.
            string[] teleports =
            {
                "DimensionDoor", "DimensionDoorCasterOnly", "DimensionDoorMassDLC", "DemonTeleport", "WalkThroughSpaceBuffAbility",
                "TravelDomainGreaterAbility", "TravelDomainGreaterAbilitySeparatist", "TravelBlessingMajorAbility", "KiAbudantStep",
                "DrunkenKiAbudantStep", "ScaledFistAbudantStep", "ConjurationDimensionalStepsAbility",
                "ArcanistExploitDimensionalSlideAbility", "HermitRevelationReclusesStride10Ability", "UncertanityPrincipleTeleport",
                "WitchOfTheVeilShroudedStepAbility8"
            };
            foreach (var name in teleports)
            {
                var bp = Blueprint(name);
                var profile = bp == null ? null : AbilityProfile.Get(bp);
                Check(TeleportOf(profile) != null && StrikeOf(profile) == null, name + " is read as a teleport");
            }
            foreach (var name in new[] { "DemonChargeMainAbility" })
            {
                var bp = Blueprint(name);
                var profile = bp == null ? null : AbilityProfile.Get(bp);
                var strike = StrikeOf(profile);
                Check(TeleportOf(profile) is Kingmaker.UnitLogic.Abilities.Components.AbilityCustomTeleportation &&
                      strike?.name == "DemonChargeAoEAbility" && AbilityProfile.Get(strike).AoERadius > 3f &&
                      AbilityProfile.Get(strike).DealsDamage,
                      name + " is read as a teleport strike: DemonChargeAoEAbility's damage on the enemies within 10 feet");
            }
            foreach (var name in new[] { "CloakOfMortaAbility", "ShadowMonkTeleportAbility", "MantisZealotTeleportToEnemyAbility",
                                         "DarkLurkerBladeFromShadowsAbility", "EmergencyHelpAbility", "WalkThroughSpace",
                                         "DLC4_Shifter_Ability_DemonCharge" })
            {
                var bp = Blueprint(name);
                Check(bp != null && TeleportOf(AbilityProfile.Get(bp)) == null, name + " stays off the teleport route (another effect)");
            }
            var shroud = Blueprint("WitchOfTheVeilShroudedStepAbility8");
            Check(shroud != null && shroud.ActionType == Kingmaker.UnitLogic.Commands.Base.UnitCommand.CommandType.Swift && shroud.CanTargetPoint,
                  "Shrouded Step: a swift point teleport (escapes too); its invisibility is not credited");
            var inventory = blueprints.OfType<BlueprintAbility>()
                .Where(a => a.GetComponent<Kingmaker.UnitLogic.Abilities.Components.AbilityCustomDimensionDoor>() != null ||
                            a.GetComponent<Kingmaker.UnitLogic.Abilities.Components.AbilityCustomTeleportation>() != null)
                .Select(a => (name: a.name, profile: AbilityProfile.Get(a)))
                .OrderBy(e => e.name, StringComparer.Ordinal)
                .Select(e => e.name + (StrikeOf(e.profile) != null ? "=strike" : TeleportOf(e.profile) != null ? "=teleport" : "=not read"))
                .ToList();
            lines.Add("V0550-REVIEW info: teleport components " + inventory.Count + ": " + string.Join(", ", inventory));

            var smite = Blueprint("SmiteEvilAbility");
            var fireball = Blueprint("Fireball");
            Check(smite != null && AbilityProfile.Get(smite).SpendsDailyResource && fireball != null &&
                  !AbilityProfile.Get(fireball).SpendsDailyResource,
                  "SpendsDailyResource: Smite Evil spends a daily resource, Fireball a spell slot");

            // --- Compiled routes ---
            Check(Calls(engine, "PointDispelValue", "PointQueryThrows") && Members(typeof(AoeDangerAnalyzer), "DispelCoversPoint").Any(m => m.Name == "get_Shape"),
                  "point dispel stops where the native scan throws and never calls Contains on a shapeless view");
            Check(Calls(engine, "EvaluateAbility", "RecipientDrinksOwn") && Calls(engine, "RecipientDrinksOwn", "CanDrinkOwnPotion") &&
                  Members(engine, "RecipientDrinksOwn").Any(m => m.Name == "QuickSlots"),
                  "potion hand-over refused when the ally holds the same potion in its quick slots and can drink it");
            Check(Calls(engine, "ScoreAbility", "HealPendingByOthers") && Calls(engine, "Execute", "NotePendingHeal") &&
                  Calls(engine, "NotePendingWalk", "NotePendingHeal") && Calls(engine, "NotePendingHeal", "NotePendingHeal") &&
                  engine.GetMethod("HealGain", all)?.GetParameters().Any(p => p.Name == "pending") == true,
                  "real time: heals already ordered by others count in the heal valuation and HealGain");
            Check(Calls(memory, "HealPendingByOthers", "get_IsFinished") && Calls(memory, "ResetCombat", "Clear"),
                  "pending heals end with their command and are cleared with the fight");
            Check(Calls(engine, "ScoreAbility", "SpentReviveChance") && Calls(engine, "ScoreAbility", "IsSpentItem"),
                  "a used-up item reviving a downed ally earns ValueModel.SpentReviveChance");
            Check(Calls(engine, "ScoreAbility", "get_SpendsDailyResource"),
                  "the easy-fight restraint covers offensive abilities that spend a daily resource");
            Check(Calls(engine, "SummonWorth", "SpawnPoolFull") && Calls(engine, "SummonWorth", "SummonCapLoss") &&
                  Calls(engine, "SummonCapLoss", "GetPool") && Calls(engine, "SummonCapLoss", "CountToDismiss"),
                  "summon worth reads the native pool limit and the dismiss-oldest cap");
            var worth = typeof(ValueModel).GetMethod("TeleportEscapeWorth", all);
            Check(worth?.GetParameters().Length == 6 && Calls(engine, "AddTeleportEscape", "TeleportEscapeWorth"),
                  "escape teleport takes off the smaller of main action and escape walk");
            Check(Calls(engine, "Decide", "AddTeleportStrike") && Calls(engine, "AddTeleportApproach", "TeleportStrikeValue") &&
                  Calls(engine, "AddTeleportStrike", "QuoteTeleportLanding") && Calls(engine, "StrikeValuesOf", "EstimateAbilityDamage"),
                  "a teleport strike is offered alone and adds its damage to a teleport approach, through the native landing quote");
            Check(Members(typeof(CoverageReport), "ReportAbilities").Any(m => m.Name == "get_TeleportDelivery"),
                  "coverage lists a recognised teleport as understood");
            var cap = engine.Assembly.GetType("CompanionAI_Pathfinder.Tactics.UnusedWitness")?.GetField("MaxEntries", all);
            Check(cap != null && (int)cap.GetRawConstantValue() == 128, "[Unused] keeps 128 abilities a unit");

            // --- Pure values ---
            Check(ValueModel.SpentReviveChance(0.49f) == 0f && Math.Abs(ValueModel.SpentReviveChance(0.8f) - 0.64f) < 1e-4f &&
                  ValueModel.SpentReviveChance(1f) == 1f, "SpentReviveChance: 0 below even, squared above");
            Check(SummonCapRules.ResolveCap(2, 5) == 2 && SummonCapRules.ResolveCap(0, 12) == 2 &&
                  SummonCapRules.CountToDismiss(3, 2, true) == 1 && SummonCapRules.CountToDismiss(2, 2, true) == 0 &&
                  Math.Abs(SummonCapRules.DismissedShare(1f, 10f, 4f) - 1f) < 1e-4f,
                  "Death Knight cap: a third with two healthy standing replaces one whole (worth nothing)");

            failures = failed;
            return lines;
        }
    }
}
