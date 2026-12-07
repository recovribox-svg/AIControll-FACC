using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using CompanionAI_Pathfinder.Settings;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.7.0 roles slice 1: verifies compiled RoleRules routing, positive-only ScaleControlNet,
    /// PrefersBackline positioning, Tank description EN/KO parity, and zero-allocation warm calls.
    /// </summary>
    internal static class V070RolesCheck
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float WarmKernelPass(int seed)
        {
            float sum = 0f;
            AIRole role = (AIRole)(seed % 3);
            RoleCategory cat = (RoleCategory)(seed % 6);
            RangePreference pref = (RangePreference)(seed % 3);
            sum += RoleRules.Weight(role, cat);
            sum += RoleRules.ScaleControlNet(20f + (seed & 7), 5f + (seed & 3), role);
            sum += RoleRules.RiskTolerance(role);
            sum += RoleRules.CautionBelow(role);
            sum += RoleRules.TankPeelMultiplier(role, (seed & 1) == 0);
            if (RoleRules.PrefersBackline(role, pref, (seed & 2) != 0, (seed & 4) != 0, (seed & 8) != 0))
                sum += 1f;
            return sum;
        }

        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int checks = 0, failed = 0;
            void Check(bool valid, string detail)
            {
                checks++;
                if (!valid) failed++;
                lines.Add("V070-ROLES " + (valid ? "passed: " : "FAILED: ") + detail);
            }

            try
            {
                var engine = typeof(TacticalEngine);
                bool Calls(IEnumerable<MemberInfo> members, string name) => members.Any(m => m.Name == name);
                bool DirectCalls(Type owner, string method, Type targetType, string targetMember) =>
                    owner.GetMethods(All).Where(m => m.Name == method)
                         .SelectMany(m => SaveBoostCheck.ReferencedMembers(m))
                         .Any(r => (targetType == null || r.DeclaringType == targetType) && r.Name == targetMember);

                // 1. Typed RoleWeight, risk, caution, peel, and PrefersBackline routing in TacticalEngine
                Check(DirectCalls(engine, "RoleWeight", typeof(RoleRules), nameof(RoleRules.Weight)) &&
                      DirectCalls(engine, "RiskTolerance", typeof(RoleRules), nameof(RoleRules.RiskTolerance)) &&
                      DirectCalls(engine, "CautionBelow", typeof(RoleRules), nameof(RoleRules.CautionBelow)) &&
                      DirectCalls(engine, "AttackWeight", typeof(RoleRules), nameof(RoleRules.TankPeelMultiplier)) &&
                      DirectCalls(engine, "PrefersBackline", typeof(RoleRules), nameof(RoleRules.PrefersBackline)),
                      "TacticalEngine routes RoleWeight, RiskTolerance, CautionBelow, TankPeelMultiplier, and PrefersBackline through RoleRules");

                // 2. ScoreAbility uses RoleRules.ScaleControlNet & RoleWeight; Buffs/Shifter/Toggles use RoleWeight
                var scoreBody = BuffSuppressCheck.BodyWithLambdas(engine, "ScoreAbility");
                var buffsBody = BuffSuppressCheck.BodyWithLambdas(engine, "AppraiseParts");
                var shifterBody = BuffSuppressCheck.BodyWithLambdas(engine, "AppraiseShifterForm");
                var togglesBody = BuffSuppressCheck.BodyWithLambdas(engine, "ToggleValue");
                Check(Calls(scoreBody, nameof(RoleRules.ScaleControlNet)) &&
                      Calls(scoreBody, "RoleWeight") &&
                      Calls(buffsBody, "RoleWeight") &&
                      Calls(shifterBody, "RoleWeight") &&
                      Calls(togglesBody, "RoleWeight"),
                      "ScoreAbility, AppraiseParts, AppraiseShifterForm, and ToggleValue route through typed RoleWeight / ScaleControlNet");

                // 3. Support no longer forces backline unconditionally; all three positioning checks call PrefersBackline
                var addMoveBody = BuffSuppressCheck.BodyWithLambdas(engine, "AddMovementCandidates");
                var idleBody = BuffSuppressCheck.BodyWithLambdas(engine, "IdleAdvanceCandidates");
                var handoffBody = BuffSuppressCheck.BodyWithLambdas(engine, "IsBacklineOrSquishyForHandoff");
                Check(Calls(addMoveBody, "PrefersBackline") &&
                      Calls(idleBody, "PrefersBackline") &&
                      Calls(handoffBody, "PrefersBackline") &&
                      !DirectCalls(engine, "AddMovementCandidates", typeof(CharacterSettings), "get_Role") &&
                      !DirectCalls(engine, "IdleAdvanceCandidates", typeof(CharacterSettings), "get_Role") &&
                      !DirectCalls(engine, "IsBacklineOrSquishyForHandoff", typeof(CharacterSettings), "get_Role"),
                      "AddMovementCandidates, IdleAdvanceCandidates, and IsBacklineOrSquishyForHandoff delegate positioning to PrefersBackline");

                // 4. Positive-only control scaling and melee-hybrid backline invariants
                bool mathOk = RoleRules.ScaleControlNet(10f, 25f, AIRole.Support) == -15f &&
                              RoleRules.ScaleControlNet(10f, 9.8f, AIRole.DPS) < 0f &&
                              !RoleRules.PrefersBackline(AIRole.Support, RangePreference.Mixed, false, true, false) &&
                              !RoleRules.PrefersBackline(AIRole.Support, RangePreference.Melee, false, false, false) &&
                              RoleRules.PrefersBackline(AIRole.Support, RangePreference.Mixed, false, false, false) &&
                              RoleRules.Weight(AIRole.Tank, RoleCategory.SelfBuff) > RoleRules.Weight(AIRole.Tank, RoleCategory.AllyBuff);
                Check(mathOk, "RoleRules preserves negative friendly-fire control cost, SelfBuff > AllyBuff on Tank, and melee hybrid positioning");

                // 5. RoleDesc_Tank EN+KO accuracy & completeness (no fake taunt wording)
                var savedLang = Localization.CurrentLanguage;
                string enDesc, koDesc;
                bool allLangs = Localization.HasAllLanguages(out string missingKey);
                try
                {
                    Localization.CurrentLanguage = Language.English;
                    enDesc = Localization.Get("RoleDesc_Tank");
                    Localization.CurrentLanguage = Language.Korean;
                    koDesc = Localization.Get("RoleDesc_Tank");
                }
                finally
                {
                    Localization.CurrentLanguage = savedLang;
                }
                Check(allLangs && missingKey == null &&
                      !string.IsNullOrEmpty(enDesc) && !enDesc.Contains("taunt", StringComparison.OrdinalIgnoreCase) &&
                      !string.IsNullOrEmpty(koDesc) && !koDesc.Contains("도발", StringComparison.Ordinal),
                      "RoleDesc_Tank (EN + KO) accurately describes self-buffs/peel without taunt claim and keeps EN/KO parity");

                // 6. Zero-allocation warm microcheck
                float warmSink = 0f;
                for (int i = 0; i < 64; i++) warmSink += WarmKernelPass(i);
                long beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 10000; i++) warmSink += WarmKernelPass(i);
                long afterAlloc = GC.GetAllocatedBytesForCurrentThread();
                long allocBytes = afterAlloc - beforeAlloc;
                Check(allocBytes == 0 && warmSink > 0f,
                      $"10,000 warm RoleRules calls allocated {allocBytes} bytes");
            }
            catch (Exception ex)
            {
                Check(false, "check threw " + ex.GetType().Name + ": " + ex.Message);
            }

            lines.Add($"V070-ROLES {checks} checks, {failed} failures");
            failures = failed;
            return lines;
        }
    }
}
