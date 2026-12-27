// ★ v1.0.2 (v1.0.1 playtest review): an area is no danger to a unit immune to everything it does to it: the buffs it gives
// and the damage it deals, through its own action lists too. The buff immunities installed mods add (TabletopTweaks-Core,
// IsekaiMod) are read with the game's. In a hard or boss fight a rod charge goes to bigger spells first. Native hooks, the
// area reading on the actual blueprints, the modded components against the installed mod assemblies, and the compiled
// routes. Actor-free: no Game/Player, unit, context, Rulebook, cast or random roll.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.UnitLogic.Abilities.Blueprints;

namespace ProfileAudit
{
    internal static class V101ReviewCheck
    {
        private const BindingFlags Hidden = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static List<MemberInfo> Body(Type type, string name) => BuffSuppressCheck.BodyWithLambdas(type, name);
        private static bool Calls(List<MemberInfo> body, Type type, string name) => body.Any(m => m.DeclaringType == type && m.Name == name);

        internal static List<string> Run(IEnumerable<SimpleBlueprint> loaded, IReadOnlyList<string> modAssemblies, out int failures)
        {
            int checks = 0, bad = 0; var lines = new List<string>(); var info = new List<string>();
            void Check(bool ok, string why)
            {
                checks++;
                if (!ok) bad++;
                lines.Add("V101-REVIEW " + (ok ? "passed: " : "FAILED: ") + why);
            }
            void CheckAll(string detail, params bool[] parts) =>
                Check(parts.All(p => p), parts.All(p => p) ? detail : detail + " [" + string.Concat(parts.Select(p => p ? "T" : "F")) + "]");
            try
            {
                // --- native hooks ---
                var areaBuff = typeof(Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AbilityAreaEffectBuff);
                Check(Body(areaBuff, "TryApplyBuff").Any(m => m.Name == "AddBuff"),
                    "native: an area buff goes on through AddBuff with the area's context (AbilityAreaEffectBuff.TryApplyBuff)");
                var runAction = typeof(Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AbilityAreaEffectRunAction);
                Check(Body(runAction, "OnUnitEnter").Any(m => m.Name == "GetDataScope") &&
                      Body(runAction, "OnRound").Any(m => m.Name == "GetDataScope"),
                    "native: an area's own actions run in the area's context (AbilityAreaEffectRunAction: GetDataScope)");
                var apply = typeof(Kingmaker.UnitLogic.Mechanics.Actions.ContextActionApplyBuff);
                Check(Body(apply, "RunAction").Any(m => m.Name == "AddBuff") && apply.GetField("IgnoreParentContext") != null,
                    "native: ContextActionApplyBuff puts its buff on with the running context as parent, unless IgnoreParentContext");
                var byDescriptor = typeof(Kingmaker.UnitLogic.FactLogic.BuffDescriptorImmunity);
                var isImmune = Body(byDescriptor, "IsImmune");
                Check(isImmune.Any(m => m.Name == "get_SpellDescriptor") && isImmune.Any(m => m.Name == "HasAnyFlag") &&
                      isImmune.Any(m => m.Name == "MythicReduceResistances"),
                    "native: BuffDescriptorImmunity tests the buff context's descriptor, and a caster's Mythic reduce-resistances bypasses it");
                var specific = typeof(Kingmaker.UnitLogic.FactLogic.SpecificBuffImmunity);
                Check(!specific.GetMethods(Hidden).Where(m => m.DeclaringType == specific && m.GetMethodBody() != null)
                          .SelectMany(m => SaveBoostCheck.ReferencedMembers(m)).Any(m => m.Name == "MythicReduceResistances"),
                    "native: SpecificBuffImmunity has no Mythic bypass (the mod's buff immunity applies the bypass to descriptors only)");
                var context = typeof(Kingmaker.UnitLogic.Mechanics.MechanicsContext);
                Check(context.GetConstructors(Hidden).Any(c => c.GetMethodBody() != null &&
                          SaveBoostCheck.ReferencedMembers(c).Any(m => m.Name == "get_ParentContext") &&
                          SaveBoostCheck.ReferencedMembers(c).Any(m => m.Name == "set_SpellDescriptor")),
                    "native: a context's descriptor includes its parent's (the buff's context is the area's child)");

                // --- the actual areas ---
                var analyzer = typeof(AoeDangerAnalyzer);
                var areas = loaded.OfType<BlueprintAbilityAreaEffect>().ToList();
                AoeDangerAnalyzer.AreaEffects Read(BlueprintAbilityAreaEffect area) => AoeDangerAnalyzer.AreaEffectsOf(area);
                string Show(AoeDangerAnalyzer.AreaEffects e) => e == null ? "(unread)" :
                    "[" + string.Join(", ", e.Buffs.Select(b => b.name).Concat(e.Damage.Select(d =>
                        (d.DamageType.Type == Kingmaker.RuleSystem.Rules.Damage.DamageType.Energy ? d.DamageType.Energy.ToString() : d.DamageType.Type.ToString()) +
                        " damage"))) + "]";
                AoeDangerAnalyzer.AreaEffects Named(string name) { var a = areas.FirstOrDefault(x => x.name == name); return a == null ? null : Read(a); }

                var cloudkill = areas.FirstOrDefault(a => a.AssetGuid.ToString() == "6df1ac314d4e6e9418e34470b79f90d8");
                var ck = cloudkill == null ? null : Read(cloudkill);
                Check(ck != null && ck.Buffs.Length == 1 && ck.Buffs[0].name == "CloudkillBuff" && ck.Damage.Length == 0,
                    "Cloudkill's area acts only through CloudkillBuff " + Show(ck));
                var grease = Named("GreaseArea");
                Check(grease != null && grease.Buffs.Length == 1 && grease.Buffs[0].name == "GreaseBuff" && grease.Damage.Length == 0,
                    "Grease's area acts only through GreaseBuff " + Show(grease));
                // Areas that act through their own action lists (the review1 limit): Stinking Cloud's save and nausea, Acid
                // Fog's acid, Incendiary Cloud's fire. Each is read now.
                var stinking = Named("StinkingCloudArea");
                Check(stinking != null && stinking.Buffs.Length > 0,
                    "Stinking Cloud's area is read through its own actions " + Show(stinking));
                var acid = Named("AcidFogArea");
                Check(acid != null && acid.Damage.Any(d => d.DamageType.Type == Kingmaker.RuleSystem.Rules.Damage.DamageType.Energy &&
                                                           d.DamageType.Energy == Kingmaker.Enums.Damage.DamageEnergyType.Acid),
                    "Acid Fog's area is read with its acid damage " + Show(acid));
                var incendiary = Named("IncendiaryCloudArea");
                Check(incendiary != null && incendiary.Damage.Length > 0 &&
                      incendiary.Damage.All(d => d.DamageType.Type == Kingmaker.RuleSystem.Rules.Damage.DamageType.Energy &&
                                                 d.DamageType.Energy == Kingmaker.Enums.Damage.DamageEnergyType.Fire),
                    "Incendiary Cloud's area is read with its fire damage " + Show(incendiary));
                int read = 0, withActions = 0, errors = 0;
                foreach (var area in areas)
                {
                    try
                    {
                        var e = Read(area);
                        if (e == null) continue;
                        read++;
                        var run = area.GetComponent<Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AbilityAreaEffectRunAction>();
                        if (run != null && ((run.UnitEnter?.HasActions ?? false) || (run.Round?.HasActions ?? false) ||
                                            (run.UnitMove?.HasActions ?? false) || (run.UnitExit?.HasActions ?? false)))
                            withActions++;
                    }
                    catch { errors++; }
                }
                Check(errors == 0, $"every area blueprint reads without an error ({errors} errors)");
                Check(withActions > 0, $"{withActions} read areas act through their own action lists (review1 read none of them)");
                info.Add($"{read} of {areas.Count} area blueprints read, {withActions} of them through their own actions");

                // An area doing something unread stays on the old reading: a buff given without the area's context, an action
                // the reader does not know. Synthetic blueprints, so the rule holds whatever the dumps contain.
                var someBuff = ck != null && ck.Buffs.Length > 0 ? ck.Buffs[0] : null;
                if (someBuff != null)
                {
                    BlueprintAbilityAreaEffect Synthetic(params Kingmaker.ElementsSystem.GameAction[] round)
                    {
                        var bp = (BlueprintAbilityAreaEffect)FormatterServices.GetUninitializedObject(typeof(BlueprintAbilityAreaEffect));
                        var component = new Kingmaker.UnitLogic.Abilities.Components.AreaEffects.AbilityAreaEffectRunAction
                        {
                            UnitEnter = new Kingmaker.ElementsSystem.ActionList(), UnitExit = new Kingmaker.ElementsSystem.ActionList(),
                            UnitMove = new Kingmaker.ElementsSystem.ActionList(), Round = new Kingmaker.ElementsSystem.ActionList { Actions = round },
                        };
                        bp.ComponentsArray = new BlueprintComponent[] { component };
                        return bp;
                    }
                    Kingmaker.UnitLogic.Mechanics.Actions.ContextActionApplyBuff Give(bool ignoreParent)
                    {
                        var a = new Kingmaker.UnitLogic.Mechanics.Actions.ContextActionApplyBuff { IgnoreParentContext = ignoreParent };
                        typeof(Kingmaker.UnitLogic.Mechanics.Actions.ContextActionApplyBuff).GetField("m_Buff", Hidden)
                            .SetValue(a, someBuff.ToReference<BlueprintBuffReference>());
                        return a;
                    }
                    var withContext = Read(Synthetic(Give(false)));
                    var withoutContext = Read(Synthetic(Give(true)));
                    var unknown = Read(Synthetic(Give(false), new Kingmaker.UnitLogic.Mechanics.Actions.ContextActionHealTarget()));
                    CheckAll("a buff the area's actions give is read; one given without the area's context, or an action the reader " +
                             "does not know, leaves the area on the old reading",
                        withContext != null && withContext.Buffs.Length == 1, withoutContext == null, unknown == null);
                }
                else Check(false, "no Cloudkill buff to build the synthetic areas with");

                // --- compiled routes ---
                var harmful = Body(analyzer, "IsEffectHarmfulToUnit");
                Check(Calls(harmful, analyzer, "ImmuneToAreaEffects"), "the area danger reader asks whether the unit is immune to the area's effects");
                var immune = Body(analyzer, "ImmuneToAreaEffects").Concat(Body(analyzer, "ImmuneToEffects")).ToList();
                CheckAll("it asks the game's buff immunity with the area context's caster and descriptor, and the energy immunity " +
                         "for each damage packet",
                    immune.Any(m => m.DeclaringType == typeof(CombatMath) && m.Name == "BuffImmune" && m is MethodInfo mi && mi.GetParameters().Length == 4),
                    immune.Any(m => m.Name == "get_SpellDescriptor"), immune.Any(m => m.Name == "get_MaybeCaster"),
                    Calls(immune, typeof(CombatMath), "ImmuneToDamagePacket"));
                var change = Body(analyzer, "DamageMayChange");
                var elemental = typeof(Kingmaker.UnitLogic.Mechanics.Components.ChangeSpellElementalDamage);
                CheckAll("a damage packet counts only when nothing can change its type: no metamagic beyond the game's flags (a " +
                         "mod's Elemental Spell), no caster damage handler (the Elemental bloodline's ChangeSpellElementalDamage, " +
                         "its half-untyped variant, Deskari's aspect, a mod's)",
                    Calls(immune, analyzer, "DamageMayChange"), change.Any(m => m.Name == "get_Params"),
                    change.Any(m => m.Name == "Facts" || m.Name == "get_Facts"), Body(elemental, "OnEventAboutToTrigger").Any(m => m.Name == "ReplaceEnergy"),
                    typeof(Kingmaker.PubSubSystem.IInitiatorRulebookHandler<Kingmaker.RuleSystem.Rules.Damage.RulePrepareDamage>).IsAssignableFrom(elemental),
                    Enum.GetValues(typeof(Kingmaker.UnitLogic.Abilities.Metamagic)).Cast<int>().All(v => (v & ~0xFFF) == 0));
                var packet = Body(typeof(CombatMath), "ImmuneToDamagePacket");
                CheckAll("a damage packet counts as immune by the energy immunities the cast valuation reads (component, damage-" +
                         "reduction part, TTT's part)",
                    Calls(packet, typeof(CombatMath), "HasEnergyDamageImmunity"), packet.Any(m => m.Name == "IsImmune"),
                    packet.Any(m => m.Name == "TryEstimate"));
                var spellOverload = typeof(CombatMath).GetMethods(Hidden).FirstOrDefault(m => m.Name == "BuffImmune" &&
                    m.GetParameters().Length == 3 && m.GetParameters()[2].ParameterType == typeof(Kingmaker.UnitLogic.Abilities.AbilityData));
                Check(spellOverload != null && Body(typeof(CombatMath), "BuffImmune").Any(m => m.Name == "BuffImmune"),
                    "the spell overload forwards to the same rule (one immunity reading for casts and areas)");

                // --- the mods' buff immunities ---
                var modded = typeof(ModdedBuffImmunity);
                var buffImmune = Body(typeof(CombatMath), "BuffImmune");
                CheckAll("the buff immunity reads the mods' components and TTT's ignored descriptors (casts and areas alike)",
                    Calls(Body(typeof(CombatMath), "BuffImmunities"), modded, nameof(ModdedBuffImmunity.KindOf)),
                    Calls(buffImmune, modded, nameof(ModdedBuffImmunity.Refuses)),
                    Calls(buffImmune, modded, nameof(ModdedBuffImmunity.IgnoredDescriptors)));
                var refuses = Body(modded, nameof(ModdedBuffImmunity.Refuses));
                CheckAll("the components' own logic (ModdedImmunityRules): alignment from the game's helpers, hostility from IsEnemy",
                    Calls(refuses, typeof(ModdedImmunityRules), nameof(ModdedImmunityRules.AgainstAlignmentRefuses)),
                    Calls(refuses, typeof(ModdedImmunityRules), nameof(ModdedImmunityRules.HostileRefuses)),
                    refuses.Any(m => m.Name == "GetAlignmentDescriptor"), refuses.Any(m => m.Name == "HasComponent"),
                    refuses.Any(m => m.Name == "IsEnemy"));
                const long Poison = (long)Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.Poison;
                const long Evil = (long)Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.Evil;
                CheckAll("TTT's alignment immunity: an evil caster's poison is refused, a neutral one's not unless the effect is evil; " +
                         "the ignore feature and Mythic bypass let it through. Isekai's: only a hostile caster's",
                    ModdedImmunityRules.AgainstAlignmentRefuses(Poison, Poison, false, true, false, false, false, true, false),
                    !ModdedImmunityRules.AgainstAlignmentRefuses(Poison, Poison, false, true, false, false, false, false, false),
                    ModdedImmunityRules.AgainstAlignmentRefuses(Poison, Poison | Evil, false, true, false, false, false, false, true),
                    !ModdedImmunityRules.AgainstAlignmentRefuses(Poison, Poison, false, true, true, false, false, true, false),
                    !ModdedImmunityRules.AgainstAlignmentRefuses(Poison, Poison, true, true, false, false, false, true, false),
                    ModdedImmunityRules.HostileRefuses(Poison, Poison, true, true, false),
                    !ModdedImmunityRules.HostileRefuses(Poison, Poison, true, false, false),
                    ModdedImmunityRules.HostileRefuses(Poison, Poison, false, false, false));

                // Against the installed mods: the component types and the ignore part match the layouts the mod reads. Loaded
                // last, after every other section, so nothing else in the report sees these assemblies.
                var seen = new HashSet<int>();
                foreach (var path in modAssemblies ?? Array.Empty<string>())
                {
                    Assembly assembly;
                    try { assembly = Assembly.LoadFrom(path); }
                    catch (Exception ex) { Check(false, $"mod assembly {Path.GetFileName(path)} loads ({ex.GetType().Name}: {ex.Message})"); continue; }
                    var name = assembly.GetName().Name;
                    for (int kind = 1; kind < ModdedBuffImmunity.KnownTypes.Length; kind++)
                    {
                        Type type;
                        try { type = assembly.GetType(ModdedBuffImmunity.KnownTypes[kind], false); }
                        catch (Exception ex) { Check(false, $"{name}: {ModdedBuffImmunity.KnownTypes[kind]} loads ({ex.GetType().Name})"); continue; }
                        if (type == null) continue;
                        var instance = (BlueprintComponent)FormatterServices.GetUninitializedObject(type);
                        Check(ModdedBuffImmunity.KindOf(instance) == kind, $"{name}: {type.FullName} matches the layout the mod reads");
                        seen.Add(kind);
                    }
                    if (name == "TabletopTweaks-Core")
                    {
                        var bind = modded.GetMethod("BindIgnorePart", Hidden).Invoke(null, null);
                        Check(bind != null && modded.GetField("s_Entries", Hidden).GetValue(null) != null,
                            $"{name}: {ModdedBuffImmunity.IgnorePartName} binds (its Descriptors list is read)");
                    }
                }
                if (modAssemblies != null && modAssemblies.Count > 0)
                    Check(seen.Count == ModdedBuffImmunity.KnownTypes.Length - 1,
                        $"every known modded immunity component was found in the supplied mod assemblies ({seen.Count} of {ModdedBuffImmunity.KnownTypes.Length - 1})");
                else info.Add("modded immunity layouts not checked (pass --mod-assembly with TabletopTweaks-Core.dll and IsekaiMod.dll)");

                // --- rods in hard fights ---
                var engine = typeof(TacticalEngine);
                var keep = Body(engine, "RodChargeKeep");
                CheckAll("rod charges in a hard or boss fight: the spell level against the highest the caster can still cast with " +
                         "the rod, the bigger casts left and the rounds expected",
                    Calls(keep, engine, "RodCastLevels"), keep.Any(m => m.Name == "ExpectedRounds"),
                    Calls(keep, typeof(MetamagicRodRules), nameof(MetamagicRodRules.ChargeKeep)));
                var levels = Body(engine, "RodCastLevels");
                CheckAll("castable copies per level by the game's count (prepared slots, spontaneous slots), the rod's metamagic and level",
                    levels.Any(m => m.Name == "GetAvailableForCastSpellCount"), levels.Any(m => m.Name == "HasMetamagic"),
                    levels.Any(m => m.Name == "MaxSpellLevel" && m.DeclaringType == typeof(Kingmaker.Designers.Mechanics.Facts.MetamagicRodMechanics)), levels.Any(m => m.Name == "get_IsAvailableForCast"));
                CheckAll("a boss: a level-3 spell, with a level-6 top, 4 bigger casts and 2 charges, keeps less than the level-6 spell; " +
                         "with 1 bigger cast, a 2-round fight or the top spell, everything; a level-1 spell nothing",
                    MetamagicRodRules.ChargeKeep(0.3f, true, 2, 3, 3, 6, true, 4, 6f) < 1f,
                    MetamagicRodRules.ChargeKeep(0.3f, true, 2, 3, 6, 6, true, 0, 6f) == 1f,
                    MetamagicRodRules.ChargeKeep(0.3f, true, 2, 3, 3, 6, true, 1, 6f) == 1f,
                    MetamagicRodRules.ChargeKeep(0.3f, true, 2, 3, 3, 6, true, 4, 2f) == 1f,
                    MetamagicRodRules.ChargeKeep(0.3f, true, 2, 3, 1, 6, true, 4, 6f) == 0f,
                    MetamagicRodRules.ChargeKeep(1.2f, false, 2, 3, 3, 6, true, 4, 6f) ==
                        MetamagicRodRules.ChargeKeep(0.3f, true, 2, 3, 3, 6, true, 4, 6f));
                CheckAll("as in the v1.0.1 log's quickened Grease (level 1) on Kerdrin, a boss: held while bigger casts can take every " +
                         "charge; an easy fight keeps its earlier rule",
                    MetamagicRodRules.ChargeKeep(0.32f, true, 3, 3, 1, 6, true, 8, 5f) == 0f,
                    MetamagicRodRules.ChargeKeep(0.13f, false, 3, 3, 2, 6) == 0f);
            }
            catch (Exception ex)
            {
                Check(false, "check threw: " + ex.GetBaseException().GetType().Name + ": " + ex.GetBaseException().Message);
            }
            lines.Insert(0, $"V101-REVIEW: {checks} checks, {bad} failures; " + string.Join("; ", info));
            failures = bad;
            return lines;
        }
    }
}
