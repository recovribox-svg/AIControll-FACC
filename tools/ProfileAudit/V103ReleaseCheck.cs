// ★ v1.0.3 release (review6 playtest): lasting areas the game never handles, and what a caster adds to a spell's damage rolls:
// on the game's blueprints and the compiled routes (and on IsekaiMod.dll when given). Actor-free: no Game/Player, unit,
// context, Rulebook, cast or random roll. Not tactical competence.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Facts;
using Kingmaker.Controllers;
using Kingmaker.Designers.Mechanics.Buffs;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.PubSubSystem;
using Kingmaker.RuleSystem.Rules.Damage;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics.Components;

namespace ProfileAudit
{
    internal static class V103ReleaseCheck
    {
        /// <summary>★ v1.0.6 (audit T1): the types a partial game folder can load; the check itself fails when one it needs is missing.</summary>
        internal static IEnumerable<Type> TypesOf(System.Reflection.Assembly assembly)
        {
            try { return assembly.GetTypes(); }
            catch (System.Reflection.ReflectionTypeLoadException ex) { return ex.Types.Where(t => t != null); }
        }

        internal static List<string> Run(IEnumerable<SimpleBlueprint> loaded, out int failures)
        {
            int checks = 0, bad = 0;
            var lines = new List<string>();
            void Check(bool ok, string why)
            {
                checks++;
                if (!ok) bad++;
                lines.Add("V103-RELEASE " + (ok ? "passed: " : "FAILED: ") + why);
            }
            void Each(string why, IEnumerable<(string Name, bool Ok)> cases)
            {
                var all = cases.ToList();
                var wrong = all.Where(c => !c.Ok).Select(c => c.Name).ToList();
                Check(all.Count > 0 && wrong.Count == 0, why + " (" + all.Count + " cases" + (wrong.Count > 0 ? "; wrong: " + string.Join(", ", wrong) : "") + ")");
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
                var outcome = typeof(CastOutcome);

                // Lasting areas the game never handles.
                Check(Uses(typeof(AreaEffectsController), "EffectTick", "Tick", "set_LastTickFrame") && Uses(typeof(AreaEffectsController), "EffectTick", "get_LastTickFrame"),
                    "game: an area's first tick sets the frame it was last handled in");
                Check(AreaDeliveryRules.NeverHandled(-10, 60, 1.5) && !AreaDeliveryRules.NeverHandled(500, 60, 1.5) && !AreaDeliveryRules.NeverHandled(-10, 5, 6) &&
                      !AreaDeliveryRules.NeverHandled(-10, 400, 0),
                    "an area is given up on only after a second and thirty frames without a first tick (not by a pause or a jump of the clock)");
                Check(Uses(outcome, "HandleAreaEffectSpawned", "Add") && Uses(outcome, "SettleAreas", "CheckUnhandled") && Uses(outcome, "CheckUnhandled", "NeverHandled", "get_LastTickFrame") &&
                      Uses(engine, "SilentlyFailing", "get_AreasStalled", "get_OnlyThroughArea"),
                    "every new area is followed to its first tick; while the game handles none, spells that work only through one wait");
                var abilities = list.OfType<BlueprintAbility>().GroupBy(a => a.name).ToDictionary(g => g.Key, g => g.First());
                bool? Only(string name) => abilities.TryGetValue(name, out var a) ? AbilityProfile.Get(a)?.OnlyThroughArea : (bool?)null;
                Each("held back: all of it is in the area", new[] { "Entangle", "Grease", "Web", "Cloudkill", "StinkingCloud" }.Select(n => (n, Only(n) == true)));
                Each("not held back: it also works at once", new[] { "IceStorm", "FlameStrike", "Fireball" }.Select(n => (n, Only(n) == false)));

                // What a caster adds to a spell's damage.
                Check(Uses(math, "EstimateAbilityDamageRaw", "WithSpellBonuses") && Uses(math, "WithSpellBonuses", "AnswersSpellDamage", "Calculate", "Apply", "get_IsShadow") &&
                      Uses(typeof(DamagePreview), "Calculate", "set_Reason", "Begin"),
                    "a spell's damage estimate asks the game's damage rule, as a preview of that cast, for the caster's own bonuses");
                var handlers = TypesOf(typeof(RuleCalculateDamage).Assembly).Where(t => !t.IsAbstract && typeof(BlueprintComponent).IsAssignableFrom(t) &&
                    typeof(IInitiatorRulebookHandler<RuleCalculateDamage>).IsAssignableFrom(t)).ToList();
                BlueprintComponent Make(Type t) => (BlueprintComponent)Activator.CreateInstance(t);
                var asked = handlers.Where(t => CombatMath.AddsToSpellDamage(Make(t))).Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
                Each("the game's spell damage bonuses are asked for", new[] { typeof(DraconicBloodlineArcana), typeof(IntenseSpells), typeof(IncreaseSpellDamageByClassLevel),
                    typeof(IncreaseSpellSchoolDamage), typeof(DiceDamageBonusOnSpell), typeof(SpecificSpellDamageBonus), typeof(PromoteSpellDices), typeof(AddSpellDiceBonusTrigger),
                    typeof(OutcomingDamageAndHealingModifier) }.Select(t => (t.Name, asked.Contains(t.Name)))
                    .Append((nameof(EnergyDamageBonus), CombatMath.AddsToSpellDamage(new EnergyDamageBonus { WeaponDamageOnly = false }))));
                Check(!CombatMath.AddsToSpellDamage(new DamageBonusConditional { OnlyWeaponDamage = true }) && !CombatMath.AddsToSpellDamage(new EnergyDamageBonus { WeaponDamageOnly = true }) &&
                      !asked.Contains(nameof(PenetratingStrike)) && !asked.Contains(nameof(PartialDRIgnore)),
                    "bonuses of weapon damage only, and those that pass damage reduction, are not");
                lines.Add("V103-RELEASE note: asked of the game's " + handlers.Count() + " handlers: " + string.Join(", ", asked));
                var carriers = list.OfType<BlueprintFact>().Where(b => b.ComponentsArray != null && b.ComponentsArray.Any(CombatMath.AddsToSpellDamage)).ToList();
                Check(carriers.Any(b => b.name == "SpecializationSchoolEvocation") && carriers.Any(b => b.name == "BloodlineDraconicRedArcana"),
                    "the evoker's Intense Spells and the draconic bloodline carry one (" + carriers.Count + " facts and enchantments do)");
                Check(Math.Abs(SpellBonusRules.Apply(17.5f, 0f, 4, 0, 1, false, 1f) - 21.5f) < 1e-3f && Math.Abs(SpellBonusRules.Apply(21f, 0f, 4, 0, 1, true, 1f) - 27f) < 1e-3f &&
                      Math.Abs(SpellBonusRules.Apply(3.5f, 0f, 0, 5, 5, false, 1f) - 4.5f) < 1e-3f && Math.Abs(SpellBonusRules.Apply(10f, 0f, 0, 0, 1, false, SpellBonusRules.Percent(25, 0.2f)) - 15f) < 1e-3f,
                    "a flat bonus once per roll, half again with Empower; a first-projectile bonus once per cast; percentages last");
                long before = GC.GetAllocatedBytesForCurrentThread();
                var sample = list.OfType<BlueprintFact>().Where(b => b.ComponentsArray != null).SelectMany(b => b.ComponentsArray).Where(c => c != null).Take(5000).ToList();
                foreach (var c in sample) CombatMath.AddsToSpellDamage(c);
                before = GC.GetAllocatedBytesForCurrentThread();
                foreach (var c in sample) CombatMath.AddsToSpellDamage(c);
                long spent = GC.GetAllocatedBytesForCurrentThread() - before;
                Check(spent < 512, "asking a component costs no memory (" + spent + " bytes for " + sample.Count + ")");

                var isekai = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "IsekaiMod");
                if (isekai == null) lines.Add("V103-RELEASE note: no IsekaiMod.dll supplied; its spell damage bonuses are not checked");
                else
                    Each("IsekaiMod's spell damage bonuses (Signature Ability) are asked for",
                        new[] { "IncreaseSpellDamage", "IncreaseSpellDamagePerDie", "IsekaiDescriptorSpellDamageBonus" }.Select(n =>
                        {
                            var type = isekai.GetType("IsekaiMod.Components." + n);
                            return (n, type != null && CombatMath.AddsToSpellDamage(Make(type)));
                        }));
            }
            catch (Exception ex)
            {
                Check(false, "the section ran: " + ex);
            }
            failures = bad;
            lines.Insert(0, $"V103-RELEASE checks: {checks}, failures: {bad}");
            return lines;
        }
    }
}
