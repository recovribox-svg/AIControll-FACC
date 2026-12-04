using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.Controllers.Combat;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.6.0 review4 (Claude, PR #136 review): per-cast caches keep same-level Magic Deceiver fusions apart
    /// (<see cref="SameCast"/>), and the faction-change engagement cleanup sets the game's own
    /// <c>PreventAttacksOfOpporunityNextFrame</c> on the unit while it disengages, restoring it after.
    /// </summary>
    internal static class V060Review4Check
    {
        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int checks = 0, failed = 0;
            void Check(bool valid, string detail)
            {
                checks++;
                if (!valid) failed++;
                lines.Add("V060-REVIEW4 " + (valid ? "passed: " : "FAILED: ") + detail);
            }

            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            bool Calls(Type owner, string method, string name) =>
                owner != null && owner.GetMethods(all).Where(m => m.Name == method)
                    .Any(m => SaveBoostCheck.ReferencedMembers(m).Any(r => r.Name == name));

            try
            {
                // --- 1. Native contracts ---
                var prevent = typeof(UnitCombatState).GetProperty("PreventAttacksOfOpporunityNextFrame");
                var isSameHack = typeof(MagicHackData).GetMethod(nameof(MagicHackData.IsSameHack), new[] { typeof(MagicHackData) });
                Check(prevent != null && prevent.GetGetMethod() != null && prevent.GetSetMethod() != null && isSameHack != null &&
                      typeof(AbilityData).GetProperty(nameof(AbilityData.MagicHackData)) != null &&
                      typeof(AbilityData).GetProperty(nameof(AbilityData.PotionForOther)) != null,
                      "native contracts: UnitCombatState.PreventAttacksOfOpporunityNextFrame {get;set;}, MagicHackData.IsSameHack, " +
                      "AbilityData.{MagicHackData,PotionForOther}");

                // --- 2. The cleanup sets the native flag and restores it ---
                var aooPatch = typeof(TurnedAllyOpportunityAttackPatch);
                Check(Calls(aooPatch, "ClearStaleNonEnemyEngagements", "set_PreventAttacksOfOpporunityNextFrame") &&
                      Calls(aooPatch, "ClearStaleNonEnemyEngagements", "get_PreventAttacksOfOpporunityNextFrame") &&
                      Calls(aooPatch, "ClearStaleNonEnemyEngagements", nameof(UnitCombatState.Disengage)),
                      "ClearStaleNonEnemyEngagements reads, sets and restores PreventAttacksOfOpporunityNextFrame around Disengage");

                // --- 3. The game's equality takes two same-level fusions for one ability; SameCast does not ---
                var spells = blueprints.OfType<BlueprintAbility>().ToList();
                BlueprintAbility Spell(string name) => spells.FirstOrDefault(a => a.name == name);
                var holder = Spell("MagicHackDefaultSlot1");
                var fire = Spell("Fireball"); var slow = Spell("Slow"); var lightning = Spell("LightningBolt");
                if (holder == null || fire == null || slow == null || lightning == null)
                {
                    Check(false, "fixtures: MagicHackDefaultSlot1, Fireball, Slow and LightningBolt present");
                }
                else
                {
                    MagicHackData Hack(BlueprintAbility a, BlueprintAbility b, SpellSchool school, SavingThrowType save) =>
                        new MagicHackData { Name = a.name + "+" + b.name, Spell1 = a, Spell2 = b, DeliverBlueprint = a,
                            SpellLevel = 3, SpellSchool = school, SavingThrowType = save };
                    AbilityData Fuse(MagicHackData hack) { var d = CasterPolicyCheck.Data(holder); d.MagicHackData = hack; return d; }

                    var fireSlow = Fuse(Hack(fire, slow, SpellSchool.Evocation, SavingThrowType.Reflex));
                    var fireLightning = Fuse(Hack(fire, lightning, SpellSchool.Transmutation, SavingThrowType.Will));
                    var fireSlowCopy = Fuse(Hack(fire, slow, SpellSchool.Evocation, SavingThrowType.Reflex));
                    Check(fireSlow.Equals((object)fireLightning) && fireSlow.GetHashCode() == fireLightning.GetHashCode() &&
                          fireSlow.SpellSchool != fireLightning.SpellSchool,
                          "native gap reproduced: two same-level fusions are equal by AbilityData.Equals/GetHashCode though their " +
                          "SpellSchool differs (" + fireSlow.SpellSchool + " / " + fireLightning.SpellSchool + ")");
                    Check(!SameCast.Instance.Equals(fireSlow, fireLightning) && SameCast.Instance.Equals(fireSlow, fireSlowCopy) &&
                          SameCast.Instance.GetHashCode(fireSlow) == SameCast.Instance.GetHashCode(fireSlowCopy),
                          "SameCast keeps different fusions apart and the same fusion (separate MagicHackData objects) together");

                    var plainA = CasterPolicyCheck.Data(fire); var plainB = CasterPolicyCheck.Data(fire);
                    var handed = CasterPolicyCheck.Data(fire); handed.PotionForOther = true;
                    Check(SameCast.Instance.Equals(plainA, plainB) && !SameCast.Instance.Equals(plainA, fireSlow) &&
                          !SameCast.Instance.Equals(plainA, handed) && !SameCast.Instance.Equals(plainA, null) &&
                          SameCast.Instance.Equals(null, null),
                          "SameCast keeps value-equal ordinary abilities together, apart from a fusion, a hand-over and null");

                    var map = new Dictionary<AbilityData, int>(SameCast.Instance) { [fireSlow] = 1, [fireLightning] = 2 };
                    Check(map.Count == 2 && map[fireSlowCopy] == 1,
                          "a SameCast dictionary holds two entries for the two fusions and finds the first by an equal copy");
                }

                // --- 4. Every per-cast cache uses SameCast ---
                object Comparer(object dictionary) => dictionary?.GetType().GetProperty("Comparer")?.GetValue(dictionary);
                object Static(Type owner, string field) => owner.GetField(field, all)?.GetValue(null);
                var keyed = new List<string>();
                foreach (var (owner, field) in new[] { (typeof(CombatMath), "ParamsCache"), (typeof(CombatMath), "DamageContexts"),
                                                       (typeof(CombatMath), "SrContexts"), (typeof(AbilityProfile), "ConditionContexts") })
                    if (Comparer(Static(owner, field)) is SameCast) keyed.Add(field);
                object lineUps = null;
                try { lineUps = typeof(TacticalContext).GetField("LineUps", all)?.GetValue(new TacticalContext()); } catch { }
                if (Comparer(lineUps) is SameCast) keyed.Add("LineUps");
                Check(keyed.Count == 5, "ParamsCache, DamageContexts, SrContexts, ConditionContexts and TacticalContext.LineUps " +
                      "are keyed by SameCast (" + string.Join(", ", keyed) + ")");
            }
            catch (Exception ex)
            {
                Check(false, "check threw " + ex.GetType().Name + ": " + ex.Message);
            }

            lines.Add($"V060-REVIEW4 {checks} checks, {failed} failures");
            failures = failed;
            return lines;
        }
    }
}
