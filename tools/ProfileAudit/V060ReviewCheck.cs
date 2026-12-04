using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.UnitLogic.FactLogic;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.6.0 review1 (v0.5.80 review5 playtest diagnosis &amp; remaining dominated/friendly ally guards):
    /// verifies native <see cref="ShifterGrabInitiatorBuff"/> round maintenance, pure
    /// <see cref="TurnedAllyRules.NonEnemyGrappleReleaseValue"/> / <see cref="TurnedAllyRules.TurnedAllyDamageCost"/>,
    /// release classification, and the compiled tactical routes across grapple release, martial AoE/cleave,
    /// Griffon leap, and ranged 5-foot step-out.
    /// </summary>
    internal static class V060ReviewCheck
    {
        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int checks = 0, failed = 0;
            void Check(bool valid, string detail)
            {
                checks++;
                if (!valid) failed++;
                lines.Add("V060-REVIEW " + (valid ? "passed: " : "FAILED: ") + detail);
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
            var math = typeof(CombatMath);

            // --- 1. Native evidence ---
            var grabMembers = Members(typeof(ShifterGrabInitiatorBuff), "HandleNewRound").ToList();
            Check(grabMembers.Any(m => m.DeclaringType == typeof(UnitGrappleInitiatorAttack) && m.Name == ".ctor") &&
                  grabMembers.Any(m => m.Name == "AddToQueue") &&
                  !grabMembers.Any(m => m.Name == "IsEnemy"),
                  "native ShifterGrabInitiatorBuff.HandleNewRound queues UnitGrappleInitiatorAttack every round without checking IsEnemy");

            // --- 2. Pure rules & reason classification ---
            float fOffer = TurnedAllyRules.NonEnemyGrappleReleaseValue(false, false, true, 28f, 18f, 14.3f, out string fReason);
            float tDmgOffer = TurnedAllyRules.TurnedAllyDamageCost(10f, 40f, 60f);
            float tKillOffer = TurnedAllyRules.TurnedAllyDamageCost(45f, 40f, 60f);
            float tTurnedOffer = TurnedAllyRules.NonEnemyGrappleReleaseValue(true, true, true, 28f, 18f, 14.3f, out string tReason);
            float tSafeOffer = TurnedAllyRules.NonEnemyGrappleReleaseValue(true, true, false, 28f, 18f, 0f, out string tSafeReason);
            float eOffer = TurnedAllyRules.NonEnemyGrappleReleaseValue(true, false, true, 28f, 25f, 14.3f, out string eReason);
            var offensive = engine.GetMethod("IsOffensive", all);
            var pureBuff = engine.GetMethod("IsPureBuff", all);
            bool ClassifiedSafe(string why) =>
                !string.IsNullOrEmpty(why) &&
                !(bool)pureBuff.Invoke(null, new object[] { why }) &&
                !(bool)offensive.Invoke(null, new object[] { why });

            Check(fOffer >= 74.5f && fReason == "release friendly ally" &&
                  tTurnedOffer >= 56.5f && tReason == "release damaging hold on turned ally" &&
                  tSafeOffer == 0f && tSafeReason == null &&
                  eOffer == 0f && eReason == null &&
                  ClassifiedSafe(fReason) && ClassifiedSafe(tReason),
                  "TurnedAllyRules.NonEnemyGrappleReleaseValue releases friendly holds and damaging turned-ally holds with safe neutral reasons, leaving non-damaging/enemy holds alone");

            Check(Math.Abs(tDmgOffer - 20f) < 1e-4f &&
                  Math.Abs(tKillOffer - 140f) < 1e-4f &&
                  Math.Abs(TurnedAllyRules.TurnedAllyDamageCost(5f, 0f, 60f) - 60f) < 1e-4f &&
                  TurnedAllyRules.TurnedAllyDamageCost(0f, 40f, 60f) == 0f &&
                  TurnedAllyRules.TurnedAllyDamageCost(float.NaN, 40f, 60f) == 0f,
                  "TurnedAllyRules.TurnedAllyDamageCost prices sub-lethal (2x), lethal (2xHP + AllyWorth), and downed (AllyWorth) spill while guarding <=0/NaN");

            // --- 3. Compiled grapple release route ---
            Check(Calls(math, "GrappleVictim", "Get") && Calls(math, "GrappleVictim", "get_Target") &&
                  Calls(math, "GrappleVictim", "get_Initiator") &&
                  Calls(math, "HasDamagingGrappleHold", "GetComponent") &&
                  Calls(engine, "GrappleReleaseValue", "ReadHold") &&
                  Calls(engine, "GrappleReleaseValue", "GrappleVictim") &&
                  Calls(engine, "GrappleReleaseValue", "IsEnemy") &&
                  Calls(engine, "GrappleReleaseValue", "IsTurnedAlly") &&
                  Calls(engine, "GrappleReleaseValue", "HasDamagingGrappleHold") &&
                  Calls(engine, "GrappleReleaseValue", "NonEnemyGrappleReleaseValue") &&
                  Calls(engine, "GrappleReleaseValue", "GrappleKeepValue") &&
                  Calls(engine, "GrappleReleaseValue", "GrappleReleaseValue"),
                  "GrappleReleaseValue checks friendly/turned-ally grapple holds via GrappleVictim/HasDamagingGrappleHold/NonEnemyGrappleReleaseValue while preserving existing hold scoring");

            // --- 4. Compiled martial AoE, SelectNewTarget, and Cleave routes ---
            Check(Calls(engine, "WeaponAbilityValue", "TurnedAllies") &&
                  Calls(engine, "WeaponAbilityValue", "MeleeExpectedDamage") &&
                  Calls(engine, "WeaponAbilityValue", "TurnedAllyDamageCost") &&
                  Calls(engine, "MeleeAttackValue", "TurnedAllies") &&
                  Calls(engine, "CleaveValue", "TurnedAllies") &&
                  Calls(engine, "CleaveValue", "TurnedAllyDamageCost"),
                  "martial weapon abilities (Blade Whirlwind, SelectNewTarget, Cleave/Great Cleave) guard and charge TurnedAllyDamageCost against dominated allies");

            // --- 5. Compiled Griffon leap route ---
            var griffonRefs = SaveBoostCheck.ReferencedMembers(engine.GetMethod("EvaluateGriffonAttack", all)).ToArray();
            int turnedIdx = Array.FindIndex(griffonRefs, m => m.Name == "TurnedAllies");
            int landingIdx = Array.FindIndex(griffonRefs, m => m.Name == "TryLanding");
            Check(turnedIdx >= 0 && landingIdx >= 0 && turnedIdx < landingIdx,
                  "EvaluateGriffonAttack skips ctx.TurnedAllies before consuming landing or weapon-quote budget");

            // --- 6. Compiled ranged 5-foot step-out route ---
            Check(Calls(engine, "AddMovementCandidates", "TurnedAllies"),
                  "AddMovementCandidates excludes ctx.TurnedAllies when checking ranged 5-foot step-out reach and follow-up shots");

            lines.Add($"V060-REVIEW {checks} checks, {failed} failures");
            failures = failed;
            return lines;
        }
    }
}
