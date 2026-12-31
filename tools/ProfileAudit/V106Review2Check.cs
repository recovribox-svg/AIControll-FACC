// ★ v1.0.6 review2: the review1 playtest log and the foundational valuation brief - the rules and readers on the game's own
// blueprints, the routes on the compiled mod. No Game/Player, unit, context, Rulebook, cast or random roll. Not tactical competence.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Settings;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Facts;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;

namespace ProfileAudit
{
    internal static class V106Review2Check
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
                lines.Add("V106-REVIEW2 " + (ok ? "passed: " : "FAILED: ") + why);
            }
            void Each(string why, params (string Name, bool Ok)[] cases)
            {
                var wrong = cases.Where(c => !c.Ok).Select(c => c.Name).ToList();
                Check(cases.Length > 0 && wrong.Count == 0, why + " (" + cases.Length + " cases" + (wrong.Count > 0 ? "; wrong: " + string.Join(", ", wrong) : "") + ")");
            }
            bool Uses(Type type, string method, params string[] names)
            {
                var body = BuffSuppressCheck.BodyWithLambdas(type, method);
                return names.All(n => body.Any(m => m.Name == n));
            }
            try
            {
                var list = loaded.ToList();
                var engine = typeof(TacticalEngine);
                var math = typeof(CombatMath);
                var toggles = list.OfType<BlueprintActivatableAbility>().Where(t => t.Buff != null).ToList();
                BlueprintActivatableAbility Toggle(string name) => toggles.FirstOrDefault(t => t.name == name);

                // ---- the log ----
                Check(Uses(typeof(RealTimeController), "IsCommandStuck", "HoldsWalk"), "real time: a walk is judged stuck by what holds a walk, not by what delays the action after it");
                Check(Uses(engine, "ResolveAbilityApproach", "WithSight") && Uses(engine, "EvaluateAbility", "WalkEndFor", "RealTimeWalk"), "real time: a walk for a line of sight is priced like any other walk");
                Check(Uses(typeof(TurnedAllyOpportunityAttackPatch), "Prefix", "get_IsDisposed"), "a unit that left the scene is not asked for its group");

                // ---- "Do not buff allies" ----
                var older = Newtonsoft.Json.JsonConvert.DeserializeObject<CharacterSettings>("{\"CharacterId\":\"a\",\"HealAtHPPercent\":40}");
                Check(!new CharacterSettings().NoAllyBuffing && !older.NoAllyBuffing &&
                      Newtonsoft.Json.JsonConvert.DeserializeObject<CharacterSettings>(Newtonsoft.Json.JsonConvert.SerializeObject(new CharacterSettings { NoAllyBuffing = true })).NoAllyBuffing,
                    "ally buffs: the switch is off by default and in older files, and is saved");
                Each("ally buffs: every route that helps somebody else asks the switch",
                    ("spells, abilities, items and areas", Uses(engine, "ScoreAbility", "MayBuff")),
                    ("targets offered, hand-overs", Uses(engine, "EvaluateAbility", "OnlyWithheldBuff")),
                    ("extensions of running buffs", Uses(engine, "ExtensionValue", "MayBuff")),
                    ("gathering allies for a cast", Uses(engine, "GathersParty", "get_NoAllyBuffing")),
                    ("songs and auras", Uses(engine, "ToggleValue", "MayBuff") && Uses(engine, "AuraValue", "MayBuff")),
                    ("buffing before a fight", Uses(typeof(PreBuffController), "CollectSmartBuffRequests", "get_NoAllyBuffing")));
                var one = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Kingmaker.EntitySystem.Entities.UnitEntityData));
                var may = engine.GetMethod("MayBuff", Hidden);
                bool Buffs(CharacterSettings row, object recipient) => (bool)may.Invoke(null, new[] { row, one, recipient });
                var withheld = new CharacterSettings { NoAllyBuffing = true };
                Check(Buffs(withheld, one) && !Buffs(withheld, null) && Buffs(new CharacterSettings(), null) && Buffs(null, null),
                    "ally buffs: with the switch on a unit's own buffs count and nobody else's do");

                // ---- Corruptor and Delay Poison ----
                var delay = list.OfType<BlueprintBuff>().FirstOrDefault(b => b.name == "DelayPoisonBuff");
                var suppress = delay?.GetComponent<Kingmaker.UnitLogic.FactLogic.SuppressBuffs>();
                var immunity = delay?.GetComponent<Kingmaker.UnitLogic.FactLogic.BuffDescriptorImmunity>();
                Check(suppress != null && (suppress.Descriptor.Value & Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.Poison) != 0 && immunity?.IgnoreFeature != null,
                    "game: Delay Poison is immunity a Corruptor passes (" + immunity?.IgnoreFeature?.name + ") and suppression nobody passes");
                Check(math.GetMethods(Hidden).Where(m => m.Name == "BuffImmune").All(m => BuffSuppressCheck.Body(m).Any(c => c.Name == "Blocks" || c.Name == "BuffImmune")) &&
                      Uses(typeof(AoeDangerAnalyzer), "ImmuneToEffects", "Blocks") && Uses(math, "ClearAttackCache", "ClearReads"),
                    "a buff that would arrive suppressed counts as refused: in a cloud, in a cast and for the enemies");

                // ---- unlimited toggles ----
                var facts = engine.GetMethod("KeepFactsOf", Hidden);
                var free = engine.GetMethod("IsFreeFor", Hidden);
                bool Free(BlueprintActivatableAbility t, Func<BlueprintUnitFact, bool> owns) => (bool)free.Invoke(null, new object[] { t, owns });
                string Why(BlueprintActivatableAbility t, Func<BlueprintUnitFact, bool> owns)
                {
                    if (t == null) return "missing";
                    var f = (UnlimitedToggleRules.Facts)facts.Invoke(null, new object[] { t });
                    f.Free = Free(t, owns);
                    return UnlimitedToggleRules.WhyNot(f);
                }
                bool Nothing(BlueprintUnitFact _) => false;
                bool Limitless(BlueprintUnitFact f) => f.name == "LimitlessRage";
                bool Unlimited(BlueprintUnitFact _) => true;
                Each("a toggle stays on after a fight when nothing is spent on it",
                    ("rage with Limitless Rage", Why(Toggle("StandartRageActivateableAbility"), Limitless) == null),
                    ("rage without it", Why(Toggle("StandartRageActivateableAbility"), Nothing) == "it is not free"),
                    ("bloodrage with Limitless Rage", Why(Toggle("BloodragerStandartRageActivateableAbility"), Limitless) == null),
                    ("Dark Rites", Why(Toggle("DarkRitesToggleAbility"), Nothing) == null),
                    ("a song that costs rounds", Why(Toggle("InspireCourageToggleAbility"), Limitless) == "it is not free"),
                    ("a final shifter aspect", Why(Toggle("ShifterAspectBearAbility"), Unlimited) == null),
                    ("an unlimited judgment", Why(Toggle("JusticeJudgmentAbility"), Unlimited) == "it belongs to a fight"),
                    ("Power Attack", Why(Toggle("PowerAttackToggleAbility"), Unlimited) != null),
                    ("Fighting Defensively", Why(Toggle("FightDefensivelyToggleAbility"), Unlimited) != null),
                    ("Combat Expertise", Why(Toggle("CombatExpertiseToggleAbility"), Unlimited) != null),
                    ("Lunge", Why(Toggle("LungeToggleAbility"), Unlimited) == "it costs its owner something while it runs"),
                    ("Mobility", Why(Toggle("MobilityUseAbility"), Unlimited) != null));
                var rage = Toggle("StandartRageActivateableAbility");
                Check(rage != null && rage.ActivateOnCombatStarts && !Toggle("InspireCourageToggleAbility").ActivateOnCombatStarts,
                    "game: a rage that is switched on starts with each fight by itself and rests in between; a song has to be started by an action");
                // A mod's unlimited performance: the game's own song with a fact that makes it free.
                var songLogic = Toggle("InspireCourageToggleAbility")?.GetComponent<ActivatableAbilityResourceLogic>();
                var freeField = typeof(ActivatableAbilityResourceLogic).GetField("m_FreeBlueprint", Hidden);
                var rageFree = Toggle("StandartRageActivateableAbility")?.GetComponent<ActivatableAbilityResourceLogic>();
                object before = songLogic == null ? null : freeField.GetValue(songLogic);
                string unlimitedSong = "missing", unlimitedDirge = "missing";
                if (songLogic != null && rageFree != null)
                {
                    freeField.SetValue(songLogic, freeField.GetValue(rageFree));
                    unlimitedSong = Why(Toggle("InspireCourageToggleAbility"), Limitless);
                    freeField.SetValue(songLogic, before);
                }
                {
                    var f = (UnlimitedToggleRules.Facts)facts.Invoke(null, new object[] { Toggle("DirgeOfDoomToggleAbility") });
                    f.Free = true;
                    unlimitedDirge = UnlimitedToggleRules.WhyNot(f);
                }
                Check(unlimitedSong == null && unlimitedDirge == "it does nothing without enemies",
                    $"a mod's unlimited Inspire Courage stays on ({unlimitedSong ?? "kept"}), its Dirge of Doom does not ({unlimitedDirge ?? "kept"})");
                var kept = toggles.Where(t => Why(t, Unlimited) == null).Select(t => t.name).OrderBy(n => n, StringComparer.Ordinal).ToList();
                Check(kept.Count > 0 && !kept.Any(n => n.Contains("Judgment")), $"with every freeing fact owned {kept.Count} of {toggles.Count} toggles would stay on: {string.Join(", ", kept)}");
                Check(typeof(ActivatableAbility).GetField("m_WasInCombat", Hidden) != null && typeof(Kingmaker.Controllers.Units.UnitActivatableAbilitiesController).GetMethod("StopOutOfCombat", Hidden) != null &&
                      Uses(typeof(UnlimitedToggleRoundPatch), "Prefix", "KeepsAfterFight") && Uses(typeof(UnlimitedToggleStopPatch), "Prefix", "KeepsAfterFight") &&
                      Uses(typeof(CombatMemory), "SwitchOffAiToggles", "KeepsAfterFight"),
                    "both ends of a toggle after a fight are asked: the mod's clean-up and the game's own round");
                Check(new ModSettings().KeepUnlimitedToggles && ModSettings.FromJson("{\"AiManagesToggles\":true}").KeepUnlimitedToggles &&
                      !ModSettings.FromJson("{\"KeepUnlimitedToggles\":false}").KeepUnlimitedToggles,
                    "the setting is on by default and in older files, and a player's \"off\" stays");
            }
            catch (Exception ex) { Check(false, ex.ToString().Replace("\n", " ")); }
            // ---- the foundational valuation brief: what an effect takes for what it gives ----
            try
            {
                var engine = typeof(TacticalEngine);
                var all = loaded.ToList();
                T Bp<T>(string name) where T : SimpleBlueprint => all.OfType<T>().FirstOrDefault(x => x.name == name);
                bool Has(BlueprintBuff buff, params BuffPartKind[] kinds)
                {
                    if (buff == null) return false;
                    var read = BuffPartsReader.Read(buff);
                    return kinds.All(k => read.Parts.Any(x => x.Kind == k));
                }
                bool OfToggle(string name, params BuffPartKind[] kinds) => Has(Bp<BlueprintActivatableAbility>(name)?.Buff, kinds);
                Each("trade-offs: what a switch takes from its bearer is read beside what it gives",
                    ("CrimsonBanner", OfToggle("CrimsonBannerToggleAbility", BuffPartKind.CritConfirm, BuffPartKind.CritConfirmArmor)),
                    ("SunsetBelt", OfToggle("KnightsEmblemSunsetBeltActivatableAbility", BuffPartKind.EnergyResist, BuffPartKind.EnergyVulnerability, BuffPartKind.SpellEnergyDamage)),
                    ("EmeraldChainmail", OfToggle("KnightsEmblemEmeraldChainmailActivatableAbility", BuffPartKind.ArmorClass, BuffPartKind.SharedParts, BuffPartKind.Retaliation)),
                    ("PreciousTreat", OfToggle("PreciousTreatToggleAbility", BuffPartKind.Attack, BuffPartKind.SharedParts)),
                    ("AnimalisticFireSelf", OfToggle("BaphometFireGloves_AnimalisticFireToggleAbilitySelf", BuffPartKind.SelfDamage, BuffPartKind.Damage)),
                    ("AnimalisticFireMount", OfToggle("BaphometFireGloves_AnimalisticFireToggleAbilityMount", BuffPartKind.SelfDamage, BuffPartKind.Damage)),
                    ("ComeAndGetMe", Has(Bp<BlueprintBuff>("ComeAndGetMeEffectBuff"), BuffPartKind.Dares, BuffPartKind.DamageTaken, BuffPartKind.ArmorClass)),
                    ("IceSubdomain", OfToggle("IceSubdomainGreaterActivatableAbility", BuffPartKind.EnergyResist, BuffPartKind.EnergyVulnerability)),
                    ("ImpromptuSneakAttack", OfToggle("ImpromptuSneakAttackToggleAbility", BuffPartKind.FlatFootsTargets)));
                var isTradeOff = engine.GetMethod("IsTradeOff", Hidden);
                var isHarmful = typeof(AbilityProfile).GetMethod("IsHarmfulBuff", Hidden, null, new[] { typeof(BlueprintBuff) }, null);
                bool TradeOff(string name) => Bp<BlueprintActivatableAbility>(name) is BlueprintActivatableAbility t && (bool)isTradeOff.Invoke(null, new object[] { t });
                Each("trade-offs: a free switch, all of it read, that costs its bearer something may be switched off again",
                    new[] { "CrimsonBannerToggleAbility", "KnightsEmblemSunsetBeltActivatableAbility", "PreciousTreatToggleAbility",
                            "BaphometFireGloves_AnimalisticFireToggleAbilitySelf" }.Select(n => (n, TradeOff(n))).ToArray());
                Each("trade-offs: a switch that only gives, runs on a resource, or is chosen with each attack is not one of them",
                    new[] { "InspireCourageToggleAbility", "PowerAttackToggleAbility", "MobilityUseAbility", "JusticeJudgmentAbility" }
                        .Select(n => (n, !TradeOff(n))).ToArray());
                Each("on an enemy: a weakness to an energy, energy defences that stop working, harder hits are penalties",
                    new[] { "ShamanHexFlameCurseBuff", "WitchHexVulnerabilityCurseBuff", "ShamanHexMetalCurseBuff", "DLC5_GazeOfSithhudBuff" }
                        .Select(n => (n, Bp<BlueprintBuff>(n) is BlueprintBuff b && (bool)isHarmful.Invoke(null, new object[] { b }))).ToArray());
                Check(Uses(engine, "DebuffShareInWithPenalties", "TakesMore", "MoreTakenShare") && Uses(engine, "MoreTakenShare", "PartyEnergyShare", "OpenedShare", "PartyHitsOn") &&
                      Uses(engine, "OpenedShare", "IsImmune", "EstimateDamage", "PartyEnergyShare"),
                    "on an enemy: those are priced by the energies and the weapons the party has, and by the defences that enemy has");
                Check(Uses(engine, "ReadBuffExtras", "ReadTradeOff") && Uses(engine, "AddTradeOffOff", "NetToggleValue", "SwitchOffWorth", "StopsNow", "LateShare") &&
                      Uses(engine, "NetToggleValue", "ToggleValue"),
                    "trade-offs: both sides are priced in one appraisal; a switch goes off by the same numbers and by when the game really stops it");

                // ---- time spells: Chronomancy (its real blueprints: --mod-content Chronomancy.dll) and the Magic Deceiver's own ----
                var borrow = new Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility { ComponentsArray = new BlueprintComponent[] { new Chronomancy.BorrowRestriction() } };
                var regress = new Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility
                    { Type = Kingmaker.UnitLogic.Abilities.Blueprints.AbilityType.Supernatural, ComponentsArray = new BlueprintComponent[] { new Chronomancy.RegressionRestriction() } };
                var anchorSpell = new Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility
                    { Type = Kingmaker.UnitLogic.Abilities.Blueprints.AbilityType.Spell, ComponentsArray = new BlueprintComponent[] { new Chronomancy.RegressionRestriction() } };
                Each("time spells: known by the mod's own components",
                    ("Borrow Swift", TimeSpells.KindOf(borrow) == TimeSpells.Kind.BorrowSwift), ("Regress", TimeSpells.KindOf(regress) == TimeSpells.Kind.Regress),
                    ("the spell that sets the anchor is not Regress", TimeSpells.KindOf(anchorSpell) == TimeSpells.Kind.None),
                    ("another ability", TimeSpells.KindOf(Bp<Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility>("Fireball")) == TimeSpells.Kind.None),
                    ("a marker alone is the player's preparation", TimeSpells.IsState(new Chronomancy.MythicChronomancyState(), out bool plain) && !plain),
                    ("a marker that heals at the end is not", TimeSpells.IsState(new Chronomancy.MythicChronomancyState { HealOnExit = true }, out bool acts) && acts));
                Check(Uses(engine, "AddAbilityCandidates", "KindOf", "get_SuspendsForGood") && Uses(engine, "AddTimeSpellCandidates", "BorrowSwiftWorth", "RegressWorth", "Affordable", "PolicyBlocks") &&
                      Uses(engine, "BorrowSwiftWorth", "EvaluateAbility", "BorrowWorth", "AbilityDamageImmune") && Uses(engine, "RegressWorth", "IsPositionDangerous", "HealGain", "RegressHeal"),
                    "time spells: a borrowed swift action is worth the best one left, a return in time a heal less its negative levels, never into a harmful area");
                var rested = Bp<Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility>("ChronomancyAbility");
                Check(rested != null && AbilityProfile.Get(rested)?.RestoresDailyUses == true && rested.GetComponent<Kingmaker.UnitLogic.Abilities.Components.CasterCheckers.AbilityCasterInCombat>()?.Not == true &&
                      Uses(typeof(RealTimeController), "IsWorthKeepingUp", "get_RestoresDailyUses"),
                    "the Magic Deceiver's Chronomancy: only outside a fight, and the upkeep never spends it as a buff");
            }
            catch (Exception ex) { Check(false, ex.ToString().Replace("\n", " ")); }
            failures = bad;
            lines.Insert(0, $"V106-REVIEW2 checks: {checks}, failures: {bad}");
            return lines;
        }
    }
}

namespace Chronomancy
{
    /// <summary>Stand-ins for the mod's own components, which the readers know by name.</summary>
    [Kingmaker.Blueprints.JsonSystem.TypeId("a0b1c2d3e4f5061728394a5b6c7d8ea1")]
    internal sealed class BorrowRestriction : Kingmaker.Blueprints.BlueprintComponent { }
    [Kingmaker.Blueprints.JsonSystem.TypeId("a0b1c2d3e4f5061728394a5b6c7d8ea2")]
    internal sealed class RegressionRestriction : Kingmaker.Blueprints.BlueprintComponent { }
    [Kingmaker.Blueprints.JsonSystem.TypeId("a0b1c2d3e4f5061728394a5b6c7d8ea3")]
    internal sealed class MythicChronomancyState : Kingmaker.UnitLogic.UnitFactComponentDelegate { public bool HealOnExit = false, SlowOnExit = false; }
}
