// ★ v1.0.2 (v1.0.1 playtest review): an area that acts on those inside only through the buffs it gives is no danger to a unit
// immune to every one of those buffs. Native hooks, the area reading on the actual blueprints and the compiled route.
// Actor-free: no Game/Player, unit, context, Rulebook, cast or random roll.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Buffs.Blueprints;

namespace ProfileAudit
{
    internal static class V101ReviewCheck
    {
        private const BindingFlags Hidden = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static List<MemberInfo> Body(Type type, string name) => BuffSuppressCheck.BodyWithLambdas(type, name);

        internal static List<string> Run(IEnumerable<SimpleBlueprint> loaded, out int failures)
        {
            int checks = 0, bad = 0; var lines = new List<string>(); string info = "";
            void Check(bool ok, string why)
            {
                checks++;
                if (!ok) bad++;
                lines.Add("V101-REVIEW " + (ok ? "passed: " : "FAILED: ") + why);
            }
            try
            {
                // --- native hooks ---
                var areaBuff = typeof(Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AbilityAreaEffectBuff);
                Check(Body(areaBuff, "TryApplyBuff").Any(m => m.Name == "AddBuff"),
                    "native: an area buff goes on through AddBuff with the area's context (AbilityAreaEffectBuff.TryApplyBuff)");
                var byDescriptor = typeof(Kingmaker.UnitLogic.FactLogic.BuffDescriptorImmunity);
                Check(byDescriptor.GetMethods(Hidden).Any(m => m.Name == "IsImmune" &&
                          Body(byDescriptor, "IsImmune").Any(x => x.Name == "get_SpellDescriptor" || x.Name == "HasAnyFlag")),
                    "native: BuffDescriptorImmunity tests the buff context's descriptor");
                var context = typeof(Kingmaker.UnitLogic.Mechanics.MechanicsContext);
                Check(context.GetConstructors(Hidden).Any(c => c.GetMethodBody() != null &&
                          SaveBoostCheck.ReferencedMembers(c).Any(m => m.Name == "get_ParentContext") &&
                          SaveBoostCheck.ReferencedMembers(c).Any(m => m.Name == "set_SpellDescriptor")),
                    "native: a context's descriptor includes its parent's (the buff's context is the area's child)");

                // --- the actual areas ---
                var analyzer = typeof(AoeDangerAnalyzer);
                var buffsOnly = analyzer.GetMethod("BuffsOnlyOf", Hidden);
                BlueprintBuff[] Read(BlueprintAbilityAreaEffect area) => (BlueprintBuff[])buffsOnly.Invoke(null, new object[] { area });
                var areas = loaded.OfType<BlueprintAbilityAreaEffect>().ToList();
                var cloudkill = areas.FirstOrDefault(a => a.AssetGuid.ToString() == "6df1ac314d4e6e9418e34470b79f90d8");
                var cloudkillBuffs = cloudkill == null ? null : Read(cloudkill);
                Check(cloudkillBuffs != null && cloudkillBuffs.Length == 1 && cloudkillBuffs[0].name == "CloudkillBuff",
                    "Cloudkill's area acts only through CloudkillBuff");
                var grease = areas.FirstOrDefault(a => a.name == "GreaseArea");
                var greaseBuffs = grease == null ? null : Read(grease);
                Check(greaseBuffs != null && greaseBuffs.Length == 1 && greaseBuffs[0].name == "GreaseBuff",
                    "Grease's area acts only through GreaseBuff");
                // Stinking Cloud runs its save and nausea in its own actions, Acid Fog its damage, Incendiary Cloud its fire.
                var actingAreas = new[] { "StinkingCloudArea", "IncendiaryCloudArea", "AcidFogArea" };
                var foundActing = areas.Where(a => actingAreas.Contains(a.name)).ToList();
                Check(foundActing.Count == actingAreas.Length && foundActing.All(a => Read(a) == null),
                    "areas with actions of their own are not buff-only (" + string.Join(", ", foundActing.Select(a => a.name)) + ")");
                int buffOnly = 0, unread = 0;
                foreach (var area in areas)
                {
                    try { if (Read(area) != null) buffOnly++; }
                    catch { unread++; }
                }
                Check(unread == 0, $"every area blueprint reads without an error ({unread} errors)");
                info = $"{buffOnly} of {areas.Count} area blueprints act only through buffs";

                // --- compiled route ---
                var harmful = Body(analyzer, "IsEffectHarmfulToUnit");
                Check(harmful.Any(m => m.Name == "ImmuneToAreaBuffs"), "the area danger reader asks whether the unit is immune to the area's buffs");
                var immune = Body(analyzer, "ImmuneToAreaBuffs");
                Check(immune.Any(m => m.DeclaringType == typeof(CombatMath) && m.Name == "BuffImmune" &&
                                      m is MethodInfo mi && mi.GetParameters().Length == 4) &&
                      immune.Any(m => m.Name == "get_SpellDescriptor") && immune.Any(m => m.Name == "get_MaybeCaster"),
                    "it asks the game's buff immunity with the area context's caster and descriptor");
                var spellOverload = typeof(CombatMath).GetMethods(Hidden).FirstOrDefault(m => m.Name == "BuffImmune" &&
                    m.GetParameters().Length == 3 && m.GetParameters()[2].ParameterType == typeof(Kingmaker.UnitLogic.Abilities.AbilityData));
                Check(spellOverload != null && Body(typeof(CombatMath), "BuffImmune").Any(m => m.Name == "BuffImmune"),
                    "the spell overload forwards to the same rule (one immunity reading for casts and areas)");
            }
            catch (Exception ex)
            {
                Check(false, "check threw: " + ex.GetBaseException().Message);
            }
            lines.Insert(0, $"V101-REVIEW: {checks} checks, {bad} failures; {info}");
            failures = bad;
            return lines;
        }
    }
}
