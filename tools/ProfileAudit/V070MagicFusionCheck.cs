using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Settings;
using CompanionAI_Pathfinder.Tactics;
using CompanionAI_Pathfinder.UI;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Newtonsoft.Json;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.7.0: verifies compiled MagicFusionOnly routes, settings round-trip &amp; summon isolation, EN/KO strings,
    /// stock Magic Deceiver blueprint graph &amp; AbilityProfile verdicts, and 0-byte warm rule execution.
    /// </summary>
    internal static class V070MagicFusionCheck
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        private static readonly FieldInfo CachedSpellbookField = typeof(AbilityData).GetField("m_CachedSpellbook", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo FactField = typeof(AbilityData).GetField("m_Fact", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly Type UnusedWitnessType = typeof(MagicFusionPolicy).Assembly.GetType("CompanionAI_Pathfinder.Tactics.UnusedWitness", true);
        private static readonly Type UnusedReasonType = typeof(MagicFusionPolicy).Assembly.GetType("CompanionAI_Pathfinder.Tactics.UnusedReason", true);
        private static readonly MethodInfo DescribeUnused = UnusedWitnessType.GetMethod("Describe", BindingFlags.NonPublic | BindingFlags.Static);

        private static AbilityData SpellbookCast(BlueprintAbility bp, Spellbook book)
        {
            var data = CasterPolicyCheck.Data(bp);
            CachedSpellbookField?.SetValue(data, book);
            return data;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float WarmRulesPass(int seed)
        {
            float sum = 0f;
            bool restrict = (seed & 1) == 0;
            bool fusion = (seed & 2) == 0;
            bool item = (seed & 4) == 0;
            bool held = (seed & 8) == 0;
            if (MagicFusionRules.WithholdBeforeEvaluation(restrict, true, item, fusion, held, true, (seed & 16) == 0))
                sum += 1f;
            if (MagicFusionRules.HasOffensiveReason((seed & 1) == 0 ? "dmg:cdg+cc" : "buff"))
                sum += 1f;
            if (MagicFusionRules.HasSupportiveReason((seed & 1) == 0 ? "heal+buff" : "dmg"))
                sum += 1f;
            if (MagicFusionRules.HasFreeingReason((seed & 1) == 0 ? "frees Seelah 85% from an enemy's control" : "dispel +12 (1)"))
                sum += 1f;
            if (MagicFusionRules.WithholdCandidate(restrict, true, item, fusion, held, (seed & 2) == 0, (seed & 4) == 0, (seed & 8) == 0, false, false))
                sum += 1f;
            return sum;
        }

        internal static List<string> Run(IEnumerable<SimpleBlueprint> loaded, out int failures)
        {
            var lines = new List<string>();
            int checks = 0, failed = 0;
            void Check(bool valid, string detail)
            {
                checks++;
                if (!valid) failed++;
                lines.Add("V070-MAGIC-FUSION " + (valid ? "passed: " : "FAILED: ") + detail);
            }

            try
            {
                var engine = typeof(TacticalEngine);
                var policy = typeof(MagicFusionPolicy);
                var deathType = engine;
                var mainUi = typeof(MainUI);
                var summonRule = typeof(SummonSettingsRule);
                var withBefore = policy.GetMethod("WithholdBeforeEvaluation", All);
                var withTarget = policy.GetMethod("WithholdScoredTarget", All);
                var allowsCopy = policy.GetMethod("AllowsBookCopy", All);
                var allowsIssue = policy.GetMethod("AllowsIssue", All);

                bool Calls(IEnumerable<MemberInfo> members, string name) => members.Any(m => m.Name == name);

                // 1. Compiled routes in TacticalEngine, DeathTriggers, MainUI, MagicFusionPolicy, SummonSettingsRule, and UnusedWitness
                var addAbilityBody = BuffSuppressCheck.BodyWithLambdas(engine, "AddAbilityCandidates");
                var evalBody = BuffSuppressCheck.BodyWithLambdas(engine, "EvaluateAbility");
                var copyBody = BuffSuppressCheck.BodyWithLambdas(engine, "HasAvailableBookCopy");
                var execBody = BuffSuppressCheck.BodyWithLambdas(engine, "Execute");
                var deathBody = BuffSuppressCheck.BodyWithLambdas(deathType, "DeathTriggerProgressFallback");
                var uiBody = BuffSuppressCheck.BodyWithLambdas(mainUi, "DrawSpellPolicySelection");
                var capBody = BuffSuppressCheck.BodyWithLambdas(policy, "HasMagicFusionCapability");
                var sumBody = BuffSuppressCheck.BodyWithLambdas(summonRule, "Refresh");

                bool routesOk = withBefore != null && withTarget != null && allowsCopy != null && allowsIssue != null &&
                                Calls(addAbilityBody, "WithholdBeforeEvaluation") &&
                                Calls(evalBody, "WithholdBeforeEvaluation") &&
                                Calls(evalBody, "WithholdScoredTarget") &&
                                Calls(copyBody, "AllowsBookCopy") &&
                                Calls(execBody, "AllowsIssue") &&
                                Calls(deathBody, "AllowsIssue") &&
                                Calls(uiBody, nameof(MagicFusionPolicy.HasMagicFusionCapability)) &&
                                uiBody.Any(m => m.Name == "get_MagicFusionOnly" || m.Name == "set_MagicFusionOnly") &&
                                capBody.Any(m => m.DeclaringType == typeof(MagicHackSpellbookComponent) || m.Name == "GetAllCustomSpells" ||
                                                 (m is MethodInfo mi && mi.IsGenericMethod && mi.GetGenericArguments().Any(g => g == typeof(MagicHackSpellbookComponent)))) &&
                                Calls(sumBody, "set_MagicFusionOnly") &&
                                (DescribeUnused?.Invoke(null, new object[] { Enum.Parse(UnusedReasonType, "MagicFusionOnly"), 0f }) as string) == "Magic Fusion only";
                Check(routesOk,
                    "TacticalEngine, DeathTriggers, MainUI, SummonSettingsRule, and UnusedWitness wire MagicFusionPolicy and MagicHack capability detection");

                // 2. Settings default/round-trip, summon isolation, and EN/KO localization parity
                var fresh = new CharacterSettings();
                var legacy = JsonConvert.DeserializeObject<CharacterSettings>("{\"CharacterId\":\"nenio\",\"Role\":4}");
                var roundTrip = JsonConvert.DeserializeObject<CharacterSettings>(
                    JsonConvert.SerializeObject(new CharacterSettings { MagicFusionOnly = true }));
                var summonView = new CharacterSettings { MagicFusionOnly = true };
                SummonSettingsRule.Refresh(summonView, new CharacterSettings { MagicFusionOnly = true });

                bool stringsOk = Localization.HasAllLanguages(out _);
                var savedLang = Localization.CurrentLanguage;
                try
                {
                    foreach (var lang in new[] { Language.English, Language.Korean })
                    {
                        Localization.CurrentLanguage = lang;
                        string label = Localization.Get("MagicFusionOnly");
                        string desc = Localization.Get("MagicFusionOnlyDesc");
                        stringsOk &= !string.IsNullOrEmpty(label) && label != "MagicFusionOnly" &&
                                     !string.IsNullOrEmpty(desc) && desc != "MagicFusionOnlyDesc";
                    }
                }
                finally
                {
                    Localization.CurrentLanguage = savedLang;
                }

                Check(!fresh.MagicFusionOnly && legacy != null && !legacy.MagicFusionOnly &&
                      roundTrip != null && roundTrip.MagicFusionOnly && !summonView.MagicFusionOnly && stringsOk,
                    "MagicFusionOnly defaults to false, round-trips cleanly, stays off on driven summons, and has complete EN/KO strings");

                // 3. Stock Magic Deceiver blueprint graph & AbilityProfile Stage-1 / Stage-2 verdicts
                var all = loaded.ToList();
                var mdBook = all.OfType<BlueprintSpellbook>().SingleOrDefault(b => b.AssetGuid.ToString() == "587066af76a74f47a904bb017697ba08");
                var abilities = all.OfType<BlueprintAbility>().ToList();
                BlueprintAbility Abl(string name) => abilities.FirstOrDefault(a => a.name == name);

                var slot1 = abilities.FirstOrDefault(a => a.AssetGuid.ToString() == "4fcc9f0db7f6495497e5163b71aa7bcc"); // MagicHackDefaultSlot1
                var fireball = Abl("Fireball");
                var snowball = Abl("Snowball");
                var colorSpray = Abl("ColorSpray");
                var peer = Abl("PeerThroughResistance");
                var acidSplash = Abl("AcidSplash");
                var laughter = Abl("HideousLaughter");
                var mageArmor = Abl("MageArmor");
                var haste = Abl("Haste");
                var summon1 = Abl("SummonMonsterISingle");
                var cureLight = Abl("CureLightWounds");
                var dispelTarget = Abl("DispelMagicTarget");
                var arcanaTheft = Abl("ArcanaTheft");
                var vampTouch = Abl("VampiricTouchCast");
                var dismissArea = Abl("DismissAreaEffect");

                if (mdBook?.GetComponent<MagicHackSpellbookComponent>() == null || slot1 == null || fireball == null ||
                    snowball == null || colorSpray == null || peer == null || acidSplash == null || laughter == null ||
                    mageArmor == null || haste == null || summon1 == null || cureLight == null || dispelTarget == null ||
                    arcanaTheft == null || vampTouch == null || dismissArea == null)
                {
                    Check(false, "required stock Magic Deceiver or spell fixtures missing from loaded blueprints");
                }
                else
                {
                    var fusionOn = new CharacterSettings { MagicFusionOnly = true };
                    var fakeBook = (Spellbook)RuntimeHelpers.GetUninitializedObject(typeof(Spellbook));
                    var withBeforeFn = (Func<CharacterSettings, AbilityData, AbilityProfile, bool>)
                        Delegate.CreateDelegate(typeof(Func<CharacterSettings, AbilityData, AbilityProfile, bool>), withBefore);
                    var withTargetFn = (Func<CharacterSettings, Kingmaker.EntitySystem.Entities.UnitEntityData, AbilityData, AbilityProfile, Kingmaker.EntitySystem.Entities.UnitEntityData, bool, string, bool>)
                        Delegate.CreateDelegate(typeof(Func<CharacterSettings, Kingmaker.EntitySystem.Entities.UnitEntityData, AbilityData, AbilityProfile, Kingmaker.EntitySystem.Entities.UnitEntityData, bool, string, bool>), withTarget);

                    var fusedAbility = SpellbookCast(slot1, fakeBook);
                    fusedAbility.MagicHackData = new MagicHackData
                    {
                        Spell1 = fireball,
                        Spell2 = laughter,
                        DeliverBlueprint = fireball,
                        SpellLevel = 3,
                        SpellSchool = SpellSchool.Evocation,
                        SavingThrowType = SavingThrowType.Reflex,
                        SpellTargetType = SpellTargetType.Burst
                    };
                    var fusedProfile = AbilityProfile.Get(fusedAbility);
                    bool fusionAllowed = !withBeforeFn(fusionOn, fusedAbility, fusedProfile) &&
                                         !withTargetFn(fusionOn, null, fusedAbility, fusedProfile, null, false, "dmg+cc");

                    var fireballItem = CasterPolicyCheck.Data(fireball); // Spellbook == null (item/class non-book path)
                    var heldFact = (Ability)RuntimeHelpers.GetUninitializedObject(typeof(Ability));
                    heldFact.StickyTouch = fusedAbility;
                    var heldTouchData = SpellbookCast(fireball, fakeBook);
                    FactField?.SetValue(heldTouchData, heldFact);

                    bool unfusedOffenseWithheld =
                        withBeforeFn(fusionOn, SpellbookCast(fireball, fakeBook), AbilityProfile.Get(fireball)) &&
                        withBeforeFn(fusionOn, SpellbookCast(snowball, fakeBook), AbilityProfile.Get(snowball)) &&
                        withBeforeFn(fusionOn, SpellbookCast(colorSpray, fakeBook), AbilityProfile.Get(colorSpray)) &&
                        withBeforeFn(fusionOn, SpellbookCast(peer, fakeBook), AbilityProfile.Get(peer)) &&
                        withBeforeFn(fusionOn, SpellbookCast(acidSplash, fakeBook), AbilityProfile.Get(acidSplash)) &&
                        !withBeforeFn(fusionOn, fireballItem, AbilityProfile.Get(fireball)) &&
                        !withBeforeFn(fusionOn, heldTouchData, AbilityProfile.Get(fireball)) &&
                        heldTouchData.StickyTouch == fusedAbility;

                    var cureData = SpellbookCast(cureLight, fakeBook);
                    var cureProfile = AbilityProfile.Get(cureLight);
                    var vampData = SpellbookCast(vampTouch, fakeBook);
                    var vampProfile = AbilityProfile.Get(vampTouch);
                    var dispelData = SpellbookCast(dispelTarget, fakeBook);
                    var dispelProfile = AbilityProfile.Get(dispelTarget);
                    var arcanaData = SpellbookCast(arcanaTheft, fakeBook);
                    var arcanaProfile = AbilityProfile.Get(arcanaTheft);
                    var dismissData = SpellbookCast(dismissArea, fakeBook);
                    var dismissProfile = AbilityProfile.Get(dismissArea);

                    bool stage1SparesHelpfulAndDual =
                        !withBeforeFn(fusionOn, SpellbookCast(mageArmor, fakeBook), AbilityProfile.Get(mageArmor)) &&
                        !withBeforeFn(fusionOn, SpellbookCast(haste, fakeBook), AbilityProfile.Get(haste)) &&
                        !withBeforeFn(fusionOn, SpellbookCast(summon1, fakeBook), AbilityProfile.Get(summon1)) &&
                        !withBeforeFn(fusionOn, cureData, cureProfile) &&
                        !withBeforeFn(fusionOn, dispelData, dispelProfile) &&
                        !withBeforeFn(fusionOn, arcanaData, arcanaProfile) &&
                        !withBeforeFn(fusionOn, vampData, vampProfile) &&
                        !withBeforeFn(fusionOn, dismissData, dismissProfile);

                    bool stage2DualVerdictsOk =
                        !withTargetFn(fusionOn, null, cureData, cureProfile, null, false, "heal") &&
                        withTargetFn(fusionOn, null, cureData, cureProfile, null, false, "dmg") &&
                        withTargetFn(fusionOn, null, vampData, vampProfile, null, false, "dmg+buff") &&
                        !withTargetFn(fusionOn, null, dispelData, dispelProfile, null, false, "dispel +12 (1)") &&
                        !withTargetFn(fusionOn, null, dispelData, dispelProfile, null, true, "frees Seelah 85% from an enemy's control") &&
                        MagicFusionRules.WithholdCandidate(true, true, false, false, false, false, true, dispelProfile.Dispels || dispelProfile.RemovesBuffs, false, false) &&
                        MagicFusionRules.WithholdCandidate(true, true, false, false, false, false, true, arcanaProfile.Dispels || arcanaProfile.RemovesBuffs, false, false) &&
                        !withTargetFn(fusionOn, null, dismissData, dismissProfile, null, false, "ends areas +10 (1 there)");

                    Check(fusionAllowed,
                        "Stock blueprints: Magic Fusion cast (Fireball + HideousLaughter) admitted in Stage 1 and Stage 2");
                    Check(unfusedOffenseWithheld,
                        "Stock blueprints: unfused offensive spells & cantrips (Fireball, Snowball, ColorSpray, PeerThroughResistance, AcidSplash) withheld in Stage 1 while item/held-touch casts remain admitted");
                    Check(stage1SparesHelpfulAndDual,
                        "Stock blueprints: non-offensive buffs/summons/area-dismiss and dual-purpose spells (Cure, Dispel, ArcanaTheft, VampiricTouch) pass Stage 1");
                    Check(stage2DualVerdictsOk,
                        "Stock blueprints: Stage 2 spares ally Cure/Dispel/dominated-ally rescue/area dismiss while withholding undead Cure, VampiricTouch, and enemy dispels");
                }

                // 4. Zero-allocation warm microcheck across MagicFusionRules
                float warmSink = 0f;
                for (int i = 0; i < 64; i++) warmSink += WarmRulesPass(i);
                long beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 10000; i++) warmSink += WarmRulesPass(i);
                long allocBytes = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
                Check(allocBytes == 0 && warmSink > 0f,
                    $"10,000 warm MagicFusionRules calls allocated {allocBytes} bytes");
            }
            catch (Exception ex)
            {
                Check(false, "check threw " + ex.GetType().Name + ": " + ex.Message);
            }

            lines.Add($"V070-MAGIC-FUSION {checks} checks, {failed} failures");
            failures = failed;
            return lines;
        }
    }
}
