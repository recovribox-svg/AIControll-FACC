using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Settings;
using CompanionAI_Pathfinder.Tactics;
using CompanionAI_Pathfinder.UI;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.Designers.Mechanics.Facts;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.7.0 roles: verifies compiled RoleRules routing across all 5 roles, positive-only ScaleControlNet,
    /// PrefersBackline, OpeningSummonFactor, backwards-compatible ordinals & sanitization, SuggestedSettings,
    /// SummonControl Balanced default, PreBuffAnalyzer wiring, UI DisplayRoles/colors, EN/KO parity, and 0-byte warm calls.
    /// </summary>
    internal static class V070RolesCheck
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float WarmKernelPass(int seed)
        {
            float sum = 0f;
            AIRole role = (AIRole)(seed % 5);
            RoleCategory cat = (RoleCategory)(seed % 6);
            RangePreference pref = (RangePreference)(seed % 3);
            sum += RoleRules.Weight(role, cat);
            sum += RoleRules.ScaleControlNet(20f + (seed & 7), 5f + (seed & 3), role);
            sum += RoleRules.OpeningSummonFactor(role, 1 + (seed & 3), seed & 1);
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
                var preBuff = typeof(PreBuffAnalyzer);
                var suggestedType = typeof(ModSettings).Assembly.GetType("CompanionAI_Pathfinder.Settings.SuggestedSettings");
                var mainUi = typeof(MainUI);

                bool Calls(IEnumerable<MemberInfo> members, string name) => members.Any(m => m.Name == name);
                bool DirectCalls(Type owner, string method, Type targetType, string targetMember) =>
                    owner != null && owner.GetMethods(All).Where(m => m.Name == method)
                         .SelectMany(m => SaveBoostCheck.ReferencedMembers(m))
                         .Any(r => (targetType == null || r.DeclaringType == targetType) && r.Name == targetMember);

                // 1. Typed RoleWeight, risk, caution, peel, and PrefersBackline routing in TacticalEngine
                Check(DirectCalls(engine, "RoleWeight", typeof(RoleRules), nameof(RoleRules.Weight)) &&
                      DirectCalls(engine, "RiskTolerance", typeof(RoleRules), nameof(RoleRules.RiskTolerance)) &&
                      DirectCalls(engine, "CautionBelow", typeof(RoleRules), nameof(RoleRules.CautionBelow)) &&
                      DirectCalls(engine, "AttackWeight", typeof(RoleRules), nameof(RoleRules.TankPeelMultiplier)) &&
                      DirectCalls(engine, "PrefersBackline", typeof(RoleRules), nameof(RoleRules.PrefersBackline)),
                      "TacticalEngine routes RoleWeight, RiskTolerance, CautionBelow, TankPeelMultiplier, and PrefersBackline through RoleRules");

                // 2. ScoreAbility uses ScaleControlNet, OpeningSummonFactor & RoleWeight; Buffs/Shifter/Toggles use RoleWeight
                var scoreBody = BuffSuppressCheck.BodyWithLambdas(engine, "ScoreAbility");
                var buffsBody = BuffSuppressCheck.BodyWithLambdas(engine, "AppraiseParts");
                var shifterBody = BuffSuppressCheck.BodyWithLambdas(engine, "AppraiseShifterForm");
                var togglesBody = BuffSuppressCheck.BodyWithLambdas(engine, "ToggleValue");
                Check(Calls(scoreBody, nameof(RoleRules.ScaleControlNet)) &&
                      Calls(scoreBody, nameof(RoleRules.OpeningSummonFactor)) &&
                      Calls(scoreBody, "RoleWeight") &&
                      Calls(buffsBody, "RoleWeight") &&
                      Calls(shifterBody, "RoleWeight") &&
                      Calls(togglesBody, "RoleWeight"),
                      "ScoreAbility (incl. OpeningSummonFactor & ScaleControlNet), AppraiseParts, AppraiseShifterForm, and ToggleValue route through RoleRules");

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

                // 4. Positive-only control scaling, 5-role weight matrix, OpeningSummonFactor, ordinals & SanitizeRole
                bool ordinalsOk = (int)AIRole.DPS == 0 && (int)AIRole.Tank == 1 && (int)AIRole.Support == 2 &&
                                  (int)AIRole.Balanced == 3 && (int)AIRole.Controller == 4 &&
                                  SettingsSanitizer.SanitizeRole(AIRole.Controller) == AIRole.Controller &&
                                  SettingsSanitizer.SanitizeRole((AIRole)99) == AIRole.DPS &&
                                  DirectCalls(typeof(ModSettings), nameof(ModSettings.Sanitize), typeof(SettingsSanitizer), nameof(SettingsSanitizer.SanitizeRole));
                bool mathOk = RoleRules.ScaleControlNet(10f, 25f, AIRole.Support) == -15f &&
                              RoleRules.ScaleControlNet(10f, 25f, AIRole.Controller) == -15f &&
                              RoleRules.ScaleControlNet(10f, 9.8f, AIRole.DPS) < 0f &&
                              RoleRules.Weight(AIRole.Balanced, RoleCategory.Control) == 1.0f &&
                              RoleRules.Weight(AIRole.Controller, RoleCategory.Control) == 1.30f &&
                              RoleRules.Weight(AIRole.Controller, RoleCategory.Summon) == 1.25f &&
                              RoleRules.OpeningSummonFactor(AIRole.Controller, 1, 0) > 1.0f &&
                              RoleRules.OpeningSummonFactor(AIRole.Controller, 2, 1) == 1.0f &&
                              !RoleRules.PrefersBackline(AIRole.Support, RangePreference.Mixed, false, true, false) &&
                              !RoleRules.PrefersBackline(AIRole.Support, RangePreference.Melee, false, false, false) &&
                              RoleRules.PrefersBackline(AIRole.Support, RangePreference.Mixed, false, false, false) &&
                              RoleRules.Weight(AIRole.Tank, RoleCategory.SelfBuff) > RoleRules.Weight(AIRole.Tank, RoleCategory.AllyBuff);
                Check(ordinalsOk && mathOk,
                      "5-role weights, ordinals (0..4), SanitizeRole in ModSettings.Sanitize, OpeningSummonFactor, and negative-preserved ScaleControlNet hold");

                // 5. Build suggestions (SuggestedSettings.Read native components + 5-role Suggest matrix), SummonControl Balanced & PreBuffAnalyzer
                var readMembers = suggestedType?.GetMethod("Read", All) is MethodInfo rm
                    ? SaveBoostCheck.ReferencedMembers(rm).ToList()
                    : new List<MemberInfo>();
                bool readNativeOk = readMembers.Any(m => m.DeclaringType == typeof(Kingmaker.UnitLogic.ProgressionData) || m.Name == nameof(SpellFocusParametrized) || m.Name == "GetComponent") &&
                                    readMembers.Any(m => m.Name == "get_SpellSchool" || m.DeclaringType == typeof(IncreaseSpellSchoolDC)) &&
                                    readMembers.Any(m => m.DeclaringType == typeof(SpellFocusParametrized) || m.Name == "GetComponent") &&
                                    suggestedType?.GetMethod("Read", All)?.GetMethodBody() != null;
                var readRefsNames = readMembers.Select(m => m.Name).Concat(readMembers.OfType<MethodInfo>().SelectMany(m => m.IsGenericMethod ? m.GetGenericArguments().Select(g => g.Name) : Array.Empty<string>())).ToList();
                bool focusHooksOk = readRefsNames.Contains(nameof(SpellFocusParametrized)) &&
                                    readRefsNames.Contains(nameof(IncreaseSpellSchoolDC)) &&
                                    readRefsNames.Contains(nameof(OnSpawnBuff));
                var sTank = SuggestedSettingsRules.Suggest(new SuggestedSettingsRules.BuildFacts { Shield = true });
                var sSupport = SuggestedSettingsRules.Suggest(new SuggestedSettingsRules.BuildFacts { FullCaster = true, Divine = true });
                var sController = SuggestedSettingsRules.Suggest(new SuggestedSettingsRules.BuildFacts { FullCaster = true, ControlOrSummonFocus = true });
                var sHybrid = SuggestedSettingsRules.Suggest(new SuggestedSettingsRules.BuildFacts { FullCaster = true, Divine = true, WeaponFeats = true });
                var sPart = SuggestedSettingsRules.Suggest(new SuggestedSettingsRules.BuildFacts { PartCaster = true });
                var sDps = SuggestedSettingsRules.Suggest(new SuggestedSettingsRules.BuildFacts { RangedWeapon = true });
                var roleBonusMi = preBuff.GetMethod("RoleAffinityBonus", All);
                var appendReasonsMi = preBuff.GetMethod("AppendRoleReasons", All);
                var preReasons = new List<string>();
                appendReasonsMi?.Invoke(null, new object[] { AIRole.Balanced, RangePreference.Mixed, BuffTargetAffinity.Frontline | BuffTargetAffinity.DPS | BuffTargetAffinity.Caster, preReasons });
                bool preOk = DirectCalls(preBuff, "CalculateTargetScore", preBuff, "RoleAffinityBonus") &&
                             DirectCalls(preBuff, "GetTargetScoreReason", preBuff, "AppendRoleReasons") &&
                             roleBonusMi != null &&
                             (float)roleBonusMi.Invoke(null, new object[] { AIRole.Controller, RangePreference.Ranged, BuffTargetAffinity.Caster }) == 0.4f &&
                             (float)roleBonusMi.Invoke(null, new object[] { AIRole.Balanced, RangePreference.Mixed, BuffTargetAffinity.DPS }) == 0.25f &&
                             (float)roleBonusMi.Invoke(null, new object[] { AIRole.Balanced, RangePreference.Ranged, BuffTargetAffinity.Frontline }) == 0f &&
                             (float)roleBonusMi.Invoke(null, new object[] { AIRole.Balanced, RangePreference.Ranged, BuffTargetAffinity.Caster }) == 0.3f &&
                             preReasons.Count == 3;
                var summonView = new CharacterSettings { Role = AIRole.DPS };
                SummonSettingsRule.Refresh(summonView, null);
                Check(readNativeOk && focusHooksOk &&
                      sTank.Role == AIRole.Tank && sSupport.Role == AIRole.Support &&
                      sController.Role == AIRole.Controller && sHybrid.Role == AIRole.Balanced &&
                      sPart.Role == AIRole.Balanced && sDps.Role == AIRole.DPS &&
                      summonView.Role == AIRole.Balanced && preOk,
                      "SuggestedSettings.Read binds native focus/summon facts, Suggest routes all 5 roles, driven summons default to Balanced, and PreBuffAnalyzer scores Balanced/Controller");

                // 6. MainUI DisplayRoles covers all 5 roles with distinct colors; EN/KO Role_* and RoleDesc_* complete and taunt-free
                var displayRoles = mainUi.GetField("DisplayRoles", All)?.GetValue(null) as AIRole[];
                var getRoleColor = mainUi.GetMethod("GetRoleColor", All);
                var colors = new HashSet<string>();
                if (getRoleColor != null)
                    foreach (AIRole r in (AIRole[])Enum.GetValues(typeof(AIRole)))
                        colors.Add((string)getRoleColor.Invoke(null, new object[] { r }));

                var savedLang = Localization.CurrentLanguage;
                bool enKoOk = Localization.HasAllLanguages(out string missingKey) && missingKey == null;
                try
                {
                    foreach (var lang in new[] { Language.English, Language.Korean })
                    {
                        Localization.CurrentLanguage = lang;
                        foreach (AIRole r in (AIRole[])Enum.GetValues(typeof(AIRole)))
                        {
                            string name = Localization.GetRoleName(r);
                            string desc = Localization.GetRoleDescription(r);
                            enKoOk &= !string.IsNullOrEmpty(name) && !name.StartsWith("Role_", StringComparison.Ordinal) &&
                                      !string.IsNullOrEmpty(desc) && !desc.StartsWith("RoleDesc_", StringComparison.Ordinal);
                        }
                        string tankDesc = Localization.GetRoleDescription(AIRole.Tank);
                        enKoOk &= !tankDesc.Contains("taunt", StringComparison.OrdinalIgnoreCase) &&
                                  !tankDesc.Contains("도발", StringComparison.Ordinal);
                    }
                }
                finally
                {
                    Localization.CurrentLanguage = savedLang;
                }
                Check(displayRoles != null && displayRoles.Length == 5 && displayRoles.Distinct().Count() == 5 &&
                      colors.Count == 5 && !colors.Contains("#FFFFFF") && enKoOk,
                      "MainUI DisplayRoles renders all 5 roles with distinct colors and complete EN/KO strings (taunt-free Tank description)");

                // 7. Zero-allocation warm microcheck across all 5 roles + OpeningSummonFactor
                float warmSink = 0f;
                for (int i = 0; i < 64; i++) warmSink += WarmKernelPass(i);
                long beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 10000; i++) warmSink += WarmKernelPass(i);
                long afterAlloc = GC.GetAllocatedBytesForCurrentThread();
                long allocBytes = afterAlloc - beforeAlloc;
                Check(allocBytes == 0 && warmSink > 0f,
                      $"10,000 warm 5-role RoleRules calls allocated {allocBytes} bytes");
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
