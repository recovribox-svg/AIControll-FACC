// ★ v1.0.3 review5: the readings behind the pit brief, the Death from Above brief, the review4 log fixes and the mod audit on the
// game's own blueprints, and the compiled routes (the mod's and the game's) that carry them. Actor-free: no Game/Player, unit,
// context, Rulebook, cast or random roll. Not tactical competence.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components.AreaEffects;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;

namespace ProfileAudit
{
    internal static class V103Review5Check
    {
        private const BindingFlags Hidden = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        internal static List<string> Run(IEnumerable<SimpleBlueprint> loaded, out int failures)
        {
            int checks = 0, bad = 0;
            var lines = new List<string>();
            void Check(bool ok, string why)
            {
                checks++;
                if (!ok) bad++;
                lines.Add("V103-REVIEW5 " + (ok ? "passed: " : "FAILED: ") + why);
            }
            void Each(string why, IEnumerable<(string Name, bool Ok)> cases)
            {
                var all = cases.ToList();
                var wrong = all.Where(c => !c.Ok).Select(c => c.Name).ToList();
                Check(all.Count > 0 && wrong.Count == 0, why + " (" + all.Count + " cases" + (wrong.Count > 0 ? "; wrong: " + string.Join(", ", wrong) : "") + ")");
            }
            try
            {
                var list = loaded.ToList();
                var engine = typeof(TacticalEngine);
                T Named<T>(string name) where T : SimpleBlueprint => list.OfType<T>().FirstOrDefault(b => b.name == name);
                bool Uses(Type type, string method, params string[] names)
                {
                    var body = BuffSuppressCheck.BodyWithLambdas(type, method);
                    return names.All(n => body.Any(m => m.Name == n));
                }
                // The game's area context carries the spell's descriptor too: Grease and Spiked Pit have it there only.
                bool Marked(BlueprintScriptableObject b) =>
                    b?.GetComponent<SpellDescriptorComponent>() is SpellDescriptorComponent d && d.Descriptor.HasAnyFlag(SpellDescriptor.Ground);
                bool GroundArea(string spell, string area, bool pits) =>
                    Named<BlueprintAbilityAreaEffect>(area) is BlueprintAbilityAreaEffect a && (Marked(a) || Marked(Named<BlueprintAbility>(spell))) &&
                    (a.GetComponent<AreaEffectPit>() != null) == pits;

                // Pits: who falls in.
                Check(Uses(typeof(AreaEffectEntityData), "ShouldUnitBeInside", "Flying"),
                    "game: a lasting area asks whether the creature flies before it takes it in");
                Each("the spell's pits are ground areas, so a flying or incorporeal creature is never in them",
                    new[] { "CreatePit", "SpikedPit", "AcidPit", "HungryPit" }.Select(n => (n, GroundArea(n, n + "Area", true))));
                Each("so are Grease, Web and Entangle", new[] { "Grease", "Web", "Entangle" }.Select(n => (n, GroundArea(n, n + "Area", false))));
                Check(Uses(typeof(AreaEntry), "Admits", "FliesOver", "get_SpellDescriptor", "DescriptorOf"), "the entry rule reads the spell's descriptor and the area's own");
                Each("a pit reaches a creature only through its area; a burst does not", new[]
                {
                    ("CreatePit", Named<BlueprintAbility>("CreatePit") is BlueprintAbility pit && AbilityProfile.Get(pit).OnlyThroughArea && AbilityProfile.Get(pit).Pit != null),
                    ("SpikedPit", Named<BlueprintAbility>("SpikedPit") is BlueprintAbility spiked && AbilityProfile.Get(spiked).OnlyThroughArea && AbilityProfile.Get(spiked).Pit != null),
                    ("Fireball", Named<BlueprintAbility>("Fireball") is BlueprintAbility ball && !AbilityProfile.Get(ball).OnlyThroughArea)
                });
                Check(Uses(typeof(AbilityProfile), "AreaReaches", "AreaTakesIn") && Uses(typeof(AbilityProfile), "PitHolds", "PitTakes") &&
                      Uses(typeof(AoeDangerAnalyzer), "IsEffectHarmfulToUnit", "Admits"),
                    "one entry rule for casting an area, holding in a pit and the danger of standing in one");
                Check(Uses(engine, "ScoreAbility", "ReadPitTake") && Uses(typeof(AbilityProfile), "PitHolds", "AtLivePit"), "a pit's damage and hold count by what it leaves to fight, and nothing on a creature at another pit");
                Check(Uses(engine, "ReleasePit", "DismissPointFor", "ShouldRelease") && Uses(engine, "DismissPointFor", "DismissProbe", "TryResolveDismissedAreas") &&
                      Uses(engine, "Decide", "ReleasePit", "HealDuringPause"),
                    "a pit under an older area of its caster is reached by ending that area first, and a pause goes to healing");

                // Death from Above.
                var danger = typeof(AoeDangerAnalyzer);
                Check(Uses(engine, "GriffonLandingClear", "EnteringDanger", "PitOf") && Uses(danger, "EnteringDangerCore", "EvaluateEffectDanger", "PendingOnWay") && Uses(danger, "PendingOnWay", "PendingSpares") &&
                      Uses(danger, "EvaluateEffectDangerCore", "IsEffectHarmfulToUnit") && Uses(danger, "IsEffectHarmfulToUnit", "Admits", "LiveAreaAffectsAllies", "ImmuneToAreaEffects"),
                    "leap: a landing is judged by what the area does to the leaper; one it is immune to, or that spares it (Selective), is free");
                Check(Uses(danger, "PendingSpares", "Admits", "ImmuneToEffects"),
                    "leap: an area still being cast spares a unit by the same questions");
                Check(Uses(engine, "Decide", "PreferLeapToCharge") && Uses(engine, "PreferLeapToCharge", "OverCharge") &&
                      Uses(engine, "AddClosingCandidates", "WaitsForLeap") && Uses(engine, "AddTooFarAdvances", "WaitsForLeap"),
                    "leap: it stands in for a charge on the same enemy, and no walk up spoils its least range");

                // Readers.
                var profileOf = engine.GetMethod("ProfileOf", Hidden);
                object Toggle(string name) => Named<BlueprintActivatableAbility>(name) is BlueprintActivatableAbility t ? profileOf.Invoke(null, new object[] { t }) : null;
                object Field(object p, string name) => p?.GetType().GetField(name, Hidden)?.GetValue(p);
                Each("a toggle whose area harms enemies by a save or by damage is read", new[] { "DeepestFearToggleAbility", "Ecorche_ToggleAbility_FrightfulPresence", "Sevalros_ColdAuraAbility" }
                        .Select(n => (n, Toggle(n) is object p && Field(p, "Excluded") == null && Field(p, "Area") != null &&
                                         (((System.Collections.ICollection)Field(p, "Grants")).Count > 0 || ((System.Collections.ICollection)Field(p, "Hits")).Count > 0))));
                Each("a rage stance counts for the buff it gives while its bearer rages", new[] { "GuardedStanceToggleAbility", "LethalStanceToggleAbility" }
                        .Select(n => (n, Field(Toggle(n), "Grants") is System.Collections.IEnumerable grants && grants.Cast<object>().Any(g => Field(g, "Buff") is BlueprintBuff b && BuffPartsReader.Read(b).Parts.Count > 0))));
                Check(Uses(engine, "SharedAverage", "ChangeShared"), "a stance's shared value counts the change its own buff makes to it");
                var arrows = list.OfType<BlueprintAbility>().FirstOrDefault(a => a.name.StartsWith("RainbowArrows", StringComparison.Ordinal));
                if (arrows != null)
                {
                    var profile = AbilityProfile.Get(arrows);
                    var shares = (typeof(AbilityProfile).GetField("m_RandomShares", Hidden)?.GetValue(profile) as System.Collections.IDictionary)?.Values.Cast<float>().ToList();
                    Check(shares != null && shares.Count > 1 && Math.Abs(shares.Sum() - 1f) < 0.01f,
                        "Rainbow Arrows: one of " + (shares?.Count ?? 0) + " damage types, each by its chance");
                }
                Check(typeof(ValueModel).GetMethods(Hidden).Where(m => m.Name == "CoupDeGraceEstimate").All(m => m.GetParameters().All(p => p.Name.IndexOf("Immune", StringComparison.OrdinalIgnoreCase) < 0 || p.Name.IndexOf("fort", StringComparison.OrdinalIgnoreCase) < 0)) &&
                      typeof(AbilityClassifier).GetMethod("IsUndeadOrConstruct", Hidden) == null && Uses(engine, "HealsRecipient", "get_IsUndead"),
                    "undead are told by the game's own flag, and a Coup de Grace kills them on a failed save as the game does");
                Check(Uses(typeof(AbilityProfile), "CheckFor", "IsReadableFor") || Uses(typeof(AbilityProfile), "IsReadableFor", "SharedValue"),
                    "a condition on a value the ability works out itself is read (Lay on Hands, the healing hexes)");
                Check(Uses(typeof(CombatMath), "PrepareWeaponDamage", "AddMaterial", "AddAlignment"),
                    "weapon materials and alignments, the wielder's and the target's, count against damage reduction");
                Check(Uses(engine, "AddTooFarSpotAdvance", "TooFarSpots"), "an archer or caster with nothing in reach walks to where its best refused action starts");
            }
            catch (Exception ex)
            {
                Check(false, "check threw: " + ex);
            }
            failures = bad;
            lines.Insert(0, $"V103-REVIEW5 checks: {checks}, failures: {bad}");
            return lines;
        }
    }
}
