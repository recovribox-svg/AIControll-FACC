// ★ v1.0.6 review3: compatibility with Wrath Tactics 1.45.1, Expanded Content 0.14.01, Kitchen Sink 0.9.0, Microscopic Content
// Expansion 1.22.0 and TabletopTweaks-Core 0.7.17 - the routes on the compiled mod, and with --mod-assembly every name AI Control asks
// those mods for, bound on their real DLLs. No Game/Player, unit, context, Rulebook, cast or random roll. Not tactical competence.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.ElementsSystem;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Mechanics.Actions;

namespace ProfileAudit
{
    internal static class V106Review3Check
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static bool ModdedBurnPinned(Guid module) => (bool)typeof(AbilityProfile).Assembly.GetType("CompanionAI_Pathfinder.Tactics.ModdedBurnProperties", true)
            .GetMethod("IsInspectedCore", Hidden).Invoke(null, new object[] { module });

        internal static List<string> Run(IEnumerable<SimpleBlueprint> loaded, IReadOnlyList<string> modAssemblies, out int failures)
        {
            int checks = 0, bad = 0;
            var lines = new List<string>();
            void Check(bool ok, string why)
            {
                checks++;
                if (!ok) bad++;
                lines.Add("V106-REVIEW3 " + (ok ? "passed: " : "FAILED: ") + why);
            }
            bool Uses(Type type, string method, params string[] names)
            {
                var body = BuffSuppressCheck.BodyWithLambdas(type, method);
                return names.All(n => body.Any(m => m.Name == n));
            }
            try
            {
                var engine = typeof(TacticalEngine);
                var math = typeof(CombatMath);
                var firearms = typeof(AbilityProfile).Assembly.GetType("CompanionAI_Pathfinder.Tactics.ModdedFirearms", true);
                var uses = (Dictionary<string, ModUse>)typeof(AbilityProfile).GetField("ModUses", Hidden).GetValue(null);

                // ---- the base game is untouched ----
                var abilities = loaded.OfType<BlueprintAbility>().ToList();
                var odd = abilities.Select(AbilityProfile.Get).Where(p => p != null && (p.ModUse != ModUse.None || p.GunShot != GunShotKind.None)).ToList();
                Check(abilities.Count > 4000 && odd.Count == 0, $"none of the game's {abilities.Count} abilities is read as another mod's action");
                bool present = AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "KitchenSink");
                Check((bool)firearms.GetProperty("Installed", Hidden).GetValue(null) == present, $"firearms are asked for exactly when Kitchen Sink is loaded ({(present ? "loaded" : "not loaded")} here)");

                // ---- the routes ----
                Check(Uses(typeof(RealTimeController), "WrathHadItsTurn", "AskAgain", "RequestWrathTick"),
                    "Wrath Tactics: an unanswered request is made again");
                Check(Uses(typeof(CommandDispatcher), "Run", "WrathManages", "set_AiCanInterruptMark"), "Wrath Tactics: a walk of AI Control does not read as the player's order");
                Check(Uses(math, "ReadRoutineCore", "AttackTypeOf", "GunOf") && Uses(math, "EstimateWithWeapon", "AttackTypeOf", "GunOf") && Uses(math, "SpellAttackRoll", "AttackTypeOf"),
                    "firearms: every attack estimate asks which armour class the shot is made against, and the misfire range");
                Check(Uses(math, "ExpectedWeaponLine", "MaxHit") && Uses(math, "ClearAttackCache", "ClearReads"), "firearms: a misfire caps the hit chance, and nothing is remembered past a change");
                Check(Uses(engine, "DamageValue", "GunExtras") && Uses(engine, "GunExtras", "Cone", "ShotRisk"), "firearms: the cone of a scatter weapon and the risk of a broken gun are in the attack's worth");
                Check(Uses(typeof(RealTimeController), "IsNextCommandTimeReady", "LeavesReload") && Uses(typeof(RealTimeController), "SetNextCommandTime", "IsReloading") &&
                      Uses(typeof(RealTimeController), "LeavesReload", "CountInsideDanger"), "firearms: the reload is waited for, unless the unit is hurt or stands in a harmful area");
                Check(Uses(math, "DeliveryChance", "GunShotDelivery") && Uses(engine, "ScoreAbility", "GunShotValue", "MenacingShotValue", "QuickClearValue", "ChannelSmiteValue"),
                    "gunslinger deeds and Channel Smite are valued, and a deed's effects need its shot to hit");
                Check(Uses(engine, "WeaponAbilityValue", "ModAttackValue") && Uses(engine, "ModAttackValue", "LandingCost", "WhirlwindValue", "StartossCometValue") &&
                      Uses(engine, "LandingCost", "HealthyExposure", "ExposureCost", "EnteringDanger", "DefenseValue"),
                    "the mods' leaps and teleport attacks pay for where they land");

                // ---- against the installed mods ----
                bool ks = false, mce = false, wrath = false, ttt = false;
                foreach (var path in modAssemblies ?? Array.Empty<string>())
                {
                    Assembly assembly;
                    try { assembly = Assembly.LoadFrom(path); }
                    catch (Exception ex) { Check(false, $"mod assembly {Path.GetFileName(path)} loads ({ex.GetType().Name}: {ex.Message})"); continue; }
                    string name = assembly.GetName().Name;
                    bool Has(string type, params string[] fields)
                    {
                        var found = assembly.GetType(type, false);
                        return found != null && fields.All(f => found.GetField(f, BindingFlags.Public | BindingFlags.Instance) != null);
                    }
                    if (name == "KitchenSink")
                    {
                        ks = true;
                        string wrong = null;
                        try { if (firearms.GetMethod("Bind", Hidden, null, new[] { typeof(Assembly) }, null).Invoke(null, new object[] { assembly }) == null) wrong = "nothing bound"; }
                        catch (Exception ex) { wrong = (ex.InnerException ?? ex).Message; }
                        Check(wrong == null, "Kitchen Sink: every firearm function has the shape AI Control asks for" + (wrong == null ? "" : " - " + wrong));
                        var known = uses.Keys.Where(k => k.StartsWith("KitchenSink.")).ToList();
                        Check(known.Count == 4 && known.All(k => assembly.GetType(k, false) != null) &&
                              Has("KitchenSink.Gunslinger.ContextActionGunShot", "Mode", "RespectSneakImmunity", "OnHit") &&
                              Has("KitchenSink.Gunslinger.ContextActionTargetingEffect", "Effect") && Has("KitchenSink.Gunslinger.ContextActionMenacingShot", "Feet"),
                            "Kitchen Sink: Whirlwind, Blitz and the gunslinger's deeds have the names and fields AI Control reads");
                        var kinds = assembly.GetType("KitchenSink.Gunslinger.ContextActionGunShot")?.GetField("Mode")?.FieldType;
                        Check(kinds != null && kinds.IsEnum && Enum.GetNames(kinds).All(k => Enum.TryParse(k, out GunShotKind _)), "Kitchen Sink: every way a deed fires is known");
                        var source = assembly.GetType("KitchenSink.ChannelSmiteSource", false);
                        var smite = assembly.GetType("KitchenSink.ChannelSmite", false);
                        Check(source != null && smite != null && Has("KitchenSink.ChannelSmiteSource", "Positive") && Has("KitchenSink.GreaterChannelSmitePool", "m_Focus") &&
                              assembly.GetType("KitchenSink.ChannelSmiteCharge", false) != null && source.GetMethod("Channel") != null && source.GetMethod("HasUses") != null &&
                              smite.GetMethod("Dice", Hidden) != null && smite.GetMethod("Harms", Hidden) != null, "Kitchen Sink: Channel Smite and its greater version answer what AI Control asks");
                    }
                    else if (name == "MicroscopicContentExpansion")
                    {
                        mce = true;
                        var known = uses.Keys.Where(k => k.StartsWith("MicroscopicContentExpansion.")).ToList();
                        Check(known.Count == 4 && known.All(k => assembly.GetType(k, false) != null) &&
                              Has("MicroscopicContentExpansion.NewComponents.AbilityCustomStartossComet", "m_MythicBlueprint", "m_RowdyFeature", "m_StartossShower", "m_StarossCometMythic",
                                  "m_VitalStrike", "m_VitalStrikeImproved", "m_VitalStrikeGreater"), "Microscopic: the leap, the teleport attacks and Startoss Comet have the names and fields AI Control reads");
                        var type = assembly.GetType("MicroscopicContentExpansion.NewComponents.ContextActionArmorEnchantPoolMCE", false);
                        var bond = type == null ? null : StockComponents.ActionOf((GameAction)Activator.CreateInstance(type)) as ContextActionArmorEnchantPool;
                        Check(bond != null && bond.EnchantPool.ToString().Length > 0, "Microscopic: the Iron Tyrant's armour bond is read as the game's armour enchantment pool");
                    }
                    else if (name == "WrathTactics")
                    {
                        wrath = true;
                        var bind = typeof(ModInterop).GetMethod("BindWrath", Hidden, null, new[] { typeof(Assembly), typeof(string) }, null);
                        Check(bind != null && (bool)bind.Invoke(null, new object[] { assembly, "audit" }), "Wrath Tactics: every member the hand-off uses binds");
                        var guard = assembly.GetType("WrathTactics.Engine.PlayerCommandGuard", false);
                        Check(guard != null && guard.GetMethods(Hidden).Where(m => m.DeclaringType == guard)
                                  .Any(m => BuffSuppressCheck.BodyWithLambdas(guard, m.Name).Any(x => x.Name == "get_AiCanInterruptMark")),
                            "Wrath Tactics: the player's walks are told from others by the mark AI Control sets");
                    }
                    else if (name == "TabletopTweaks-Core")
                    {
                        ttt = true;
                        var known = ((System.Collections.IDictionary)typeof(StockComponents).GetField("Known", Hidden).GetValue(null)).Keys.Cast<string>()
                                         .Where(k => k != "ModifyD20Once").ToList();   // CodexLib's
                        Type[] types;
                        try { types = assembly.GetTypes(); } catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray(); }
                        var missing = known.Where(k => types.All(t => t.Name != k)).ToList();
                        Check(known.Count > 15 && missing.Count == 0, $"TabletopTweaks-Core: all {known.Count} replacement components AI Control reads as the game's are in it" +
                              (missing.Count > 0 ? "; missing: " + string.Join(", ", missing) : ""));
                        Check(ModdedBurnPinned(assembly.ManifestModule.ModuleVersionId), $"TabletopTweaks-Core: module {assembly.ManifestModule.ModuleVersionId} is one whose burn getter and toggle spend patch were inspected");
                    }
                }
                Check(modAssemblies == null || modAssemblies.Count == 0 || ttt, "TabletopTweaks-Core was among the supplied mod assemblies");
                if (ks || mce || wrath) Check(ks && mce && wrath, "Kitchen Sink, Microscopic Content Expansion and Wrath Tactics were all among the supplied mod assemblies");
                else lines.Add("V106-REVIEW3 not checked: the mods' own DLLs (pass --mod-assembly with KitchenSink.dll, MicroscopicContentExpansion.dll and WrathTactics.dll)");
            }
            catch (Exception ex)
            {
                Check(false, $"section crashed: {ex}");
            }
            failures = bad;
            lines.Insert(0, $"V106-REVIEW3 checks: {checks}, failures: {bad}");
            return lines;
        }
    }
}
