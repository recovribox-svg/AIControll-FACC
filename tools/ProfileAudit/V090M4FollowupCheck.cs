using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.RuleSystem.Rules.Abilities;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.9.0 Milestone 4 follow-up (author request), on the stock blueprints and the compiled routes:
    /// Selective, Reach and Bolstered rods (a probe copy of the spell scored as the game casts it with the rod on, and the
    /// Bolstered bonus and 5-foot splash read natively), and Kalavakus' Enslave Soul read as a soul bond.
    /// The partner caster's DC with feats and its slot check are in V090-M4 (4.4).
    /// </summary>
    internal static class V090M4FollowupCheck
    {
        private const string EnslaveSoul = "bebd0ad20ed6fbf4d808070c9a52dfb1";
        private const string Bond = "dfb8a15571626064198f255dbf4ae408";
        private const string Release = "940c67bf79a4b184ebcedd3eb9999119";
        private const string Immunity = "1abf890c924aeb84aadc44b7d543ca65";
        private const string Horns = "aac35093358703149a77e1cf54f10d03";
        private const string Staggered = "df3950af5a783bd4d91ab73eb8fa0fd3";

        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int checks = 0, failed = 0;
            void Check(bool valid, string detail)
            {
                checks++;
                if (!valid) failed++;
                lines.Add("V090-M4B " + (valid ? "passed: " : "FAILED: ") + detail);
            }
            List<MemberInfo> Body(Type type, string name) => BuffSuppressCheck.BodyWithLambdas(type, name);
            bool Calls(List<MemberInfo> body, Type type, string name) => body.Any(m => m.DeclaringType == type && m.Name == name);
            bool Reads(List<MemberInfo> body, Type type, string name) => body.Any(m => m.DeclaringType == type && m.Name == name);

            try
            {
                var list = blueprints.ToList();
                T Find<T>(string guid) where T : SimpleBlueprint => list.OfType<T>().FirstOrDefault(b => b.AssetGuid.ToString() == guid);
                var engine = typeof(TacticalEngine);
                var rodRules = typeof(MetamagicRodRules);

                // (1) The native rules the rods rest on.
                float Feet(BlueprintAbility a, bool reach) => a.GetRange(reach, null).Meters;
                BlueprintAbility Spell(string guid, AbilityRange range)
                {
                    var a = Find<BlueprintAbility>(guid);
                    return a != null && a.Type == AbilityType.Spell && a.Range == range ? a : null;
                }
                var touch = Spell("ab395d2335d3f384e99dddee8562978f", AbilityRange.Touch);    // Shocking Grasp
                var close = Spell("95851f6e85fe87d4190675db0419d112", AbilityRange.Close);    // Grease
                var medium = Spell("4ac47ddb9fa1eaf43a1b6809980cfbd2", AbilityRange.Medium);  // Magic Missile
                var longer = Spell("2d81362af43aeac4387a3d4fced489c3", AbilityRange.Long);    // Fireball
                Check(touch != null && close != null && medium != null && longer != null &&
                      Math.Abs(Feet(touch, true) - Feet(close, false)) < 1e-3f && Math.Abs(Feet(close, true) - Feet(medium, false)) < 1e-3f &&
                      Math.Abs(Feet(medium, true) - Feet(longer, false)) < 1e-3f && Math.Abs(Feet(longer, true) - Feet(longer, false)) < 1e-3f &&
                      MetamagicRodRules.ReachExtends((int)AbilityRange.Touch) && MetamagicRodRules.ReachExtends((int)AbilityRange.Close) &&
                      MetamagicRodRules.ReachExtends((int)AbilityRange.Medium) && !MetamagicRodRules.ReachExtends((int)AbilityRange.Long) &&
                      !MetamagicRodRules.ReachExtends((int)AbilityRange.Personal),
                      $"Reach by BlueprintAbility.GetRange: touch {touch?.name} -> {Feet(touch, true):F2} m (close), close {close?.name} -> " +
                      $"{Feet(close, true):F2} m (medium), medium {medium?.name} -> {Feet(medium, true):F2} m (long), long {longer?.name} stays; " +
                      "the rule names the same three");
                var bolsterNative = Body(typeof(MetamagicHelper), "GetBolsteredDamageBonus");
                var hasHelper = typeof(MetamagicHelper).GetMethods(BindingFlags.Public | BindingFlags.Static)
                                    .Any(m => m.Name == "GetBolsteredAreaEffectUnits");
                Check(bolsterNative.Any(m => m.Name == "get_Rolls") && bolsterNative.Any(m => m.Name == "HasMetamagic") && hasHelper &&
                      MetamagicRodRules.BolsteredBonus(5) == 10 && MetamagicRodRules.BolsteredBonus(0) == 0 &&
                      MetamagicRodRules.WithinBolsteredSplash(1.0f, 0.5f) && !MetamagicRodRules.WithinBolsteredSplash(3.0f, 0.5f) &&
                      !MetamagicRodRules.WithinBolsteredSplash(float.NaN, 0.5f),
                      "Bolstered: 2 per damage die when the cast has the metamagic (GetBolsteredDamageBonus); other enemies within " +
                      "5 feet of a damaged creature by their bounds take it too (GetBolsteredAreaEffectUnits); the rule matches");
                var equals = engine.Assembly == null ? null : typeof(AbilityData).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                    .Where(m => m.Name == "Equals" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(AbilityData))
                    .SelectMany(m => SaveBoostCheck.ReferencedMembers(m)).ToList();
                var hash = SaveBoostCheck.ReferencedMembers(typeof(AbilityData).GetMethod("GetHashCode")).ToList();
                var paramsCtor = typeof(RuleCalculateAbilityParams).GetConstructors(BindingFlags.Instance | BindingFlags.Public)
                    .Where(c => c.GetParameters().Length == 2 && c.GetParameters()[1].ParameterType == typeof(AbilityData))
                    .SelectMany(c => SaveBoostCheck.ReferencedMembers(c)).ToList();
                var hasMeta = SaveBoostCheck.ReferencedMembers(typeof(AbilityData).GetMethod("HasMetamagic")).ToList();
                Check(equals != null && Reads(equals, typeof(AbilityData), "get_MetamagicData") && Reads(hash, typeof(AbilityData), "get_MetamagicData") &&
                      Reads(paramsCtor, typeof(AbilityData), "get_MetamagicData") && Reads(hasMeta, typeof(AbilityData), "get_MetamagicData") &&
                      typeof(AbilityData).GetProperty("MetamagicData")?.GetSetMethod() != null,
                      "the game reads a cast's metamagic from its MetamagicData (HasMetamagic, the ability parameters) and keeps two " +
                      "casts with different metamagic apart (AbilityData.Equals and GetHashCode): a probe copy is its own cast in every cache");

                // (2) The probe copy itself, made the engine's way on an uninitialised AbilityData of a stock spell.
                var make = engine.GetMethod("MetamagicProbe", BindingFlags.NonPublic | BindingFlags.Static);
                var original = (AbilityData)FormatterServices.GetUninitializedObject(typeof(AbilityData));
                typeof(AbilityData).GetField("Blueprint", BindingFlags.Instance | BindingFlags.Public)?.SetValue(original, touch);
                var probe = make?.Invoke(null, new object[] { original, Metamagic.Reach | Metamagic.Bolstered }) as AbilityData;
                Check(probe != null && !ReferenceEquals(probe, original) && probe.Blueprint == touch && original.MetamagicData == null &&
                      probe.MetamagicData != null && probe.MetamagicData.Has(Metamagic.Reach) && probe.MetamagicData.Has(Metamagic.Bolstered) &&
                      !probe.MetamagicData.Has(Metamagic.Selective) && probe.MetamagicData.SpellLevelCost == 0,
                      $"a probe of {touch?.name} carries Reach and Bolstered at no level cost; the spell itself is left as it was");

                // (3) The compiled routes: probes scored as casts, kept only as the real spell with its rod, the rod must go on.
                var add = Body(engine, "AddAbilityCandidates");
                var probes = Body(engine, "AddRodProbes");
                var matter = Body(engine, "ProbeCanMatter");
                var execute = Body(engine, "Execute");
                int rodOnAt = execute.FindIndex(m => m.Name == "SwitchRodOn");
                int requiredAt = rodOnAt < 0 ? -1 : execute.FindIndex(rodOnAt, m => m.Name == "RodRequired");
                int castAt = rodOnAt < 0 ? -1 : execute.FindIndex(rodOnAt, m => m.Name == "CreateCastCommand");
                Check(Calls(add, engine, "RodProbeCarrier") && Calls(add, engine, "AddRodProbes") &&
                      Calls(probes, engine, "ProbeRods") && Calls(probes, engine, "RodSuits") && Calls(probes, engine, "ProbeCanMatter") &&
                      Calls(probes, engine, "MetamagicProbe") && Calls(probes, engine, "EvaluateAbility") &&
                      Calls(probes, rodRules, "WithRodValue") && probes.Any(m => m.Name == "CopyAs") &&
                      probes.Any(m => m.Name == "RodRequired") &&
                      Calls(matter, rodRules, "ReachExtends") && matter.Any(m => m.Name == "HasMetamagic") &&
                      Calls(Body(engine, "ProbeRods"), engine, "SwitchableRods") &&
                      rodOnAt >= 0 && requiredAt > rodOnAt && castAt > requiredAt,
                      "a spell a Selective, Reach or Bolstered rod suits (by the game's rule) and could improve is scored again as a " +
                      "copy carrying the rod's metamagic (at most four spells a decision); what beats the plain cast after the charge's " +
                      "restraint joins the options as the real spell with the rod (options that walk first: V090-M4C); a cast that " +
                      "needs its rod is not made when the rod does not go on");
                var raw = Body(typeof(CombatMath), "EstimateAbilityDamageRaw");
                var bonus = Body(typeof(CombatMath), "BolsteredDamageBonus");
                var score = Body(engine, "ScoreAbility");
                var splash = Body(engine, "BolsteredSplashValue");
                Check(Calls(raw, typeof(CombatMath), "HasBolstered") && Calls(raw, typeof(CombatMath), "BolsteredDamageBonus") &&
                      Calls(bonus, rodRules, "BolsteredBonus") && Calls(bonus, typeof(CombatMath), "FusedDiceCount") &&
                      Calls(score, typeof(CombatMath), "HasBolstered") && Calls(score, engine, "BolsteredSplashValue") &&
                      Calls(splash, rodRules, "WithinBolsteredSplash") && Calls(splash, typeof(CombatMath), "BolsteredSplashDamage") &&
                      Calls(splash, engine, "DamageValue") && splash.Any(m => m.Name == "TurnedAllies") &&
                      Calls(Body(typeof(CombatMath), "BolsteredSplashDamage"), typeof(CombatMath), "AfterTargetReduction"),
                      "a Bolstered cast (a rod, or the spellbook's) adds 2 per die to each damage roll in the estimate, and its splash " +
                      "on the other enemies within 5 feet of one it damages, after their reduction; a turned ally in the splash is a cost");

                // (4) The stock rods: every rod with metamagic is now valued, the three probe kinds by their cast.
                var rods = list.OfType<BlueprintActivatableAbility>()
                               .Select(a => (toggle: a, rod: TacticalEngine.RodMechanicsOf(a))).Where(r => r.rod != null).ToList();
                var probeRods = rods.Where(r => (r.rod.Metamagic & TacticalEngine.ProbeMetamagic) != 0 &&
                                                (r.rod.Metamagic & ~TacticalEngine.ProbeMetamagic) == 0).ToList();
                var probeRows = probeRods.Select(r => Audit.VerdictOf(r.toggle)).ToList();
                var plainRows = rods.Where(r => r.rod.Metamagic == 0).Select(r => Audit.VerdictOf(r.toggle)).ToList();
                Check(probeRods.Count >= 10 &&
                      probeRows.All(r => r?.Verdict?.StartsWith("metamagic rod: switched on for the cast it improves (scored as cast with",
                                                                StringComparison.Ordinal) == true) &&
                      rods.Where(r => r.rod.Metamagic != 0).All(r => Audit.VerdictOf(r.toggle)?.Verdict?.StartsWith("metamagic rod: switched on",
                                                                StringComparison.Ordinal) == true) &&
                      plainRows.All(r => r?.Verdict?.StartsWith("metamagic rod: not valued", StringComparison.Ordinal) == true),
                      $"{probeRods.Count} Selective, Reach and Bolstered rods are switched on for the cast they improve; every rod with " +
                      $"metamagic is valued, {plainRows.Count} with none are not");

                // (5) Kalavakus' Enslave Soul, read as a soul bond on the stock blueprint.
                var enslave = Find<BlueprintAbility>(EnslaveSoul);
                var bond = enslave != null ? Audit.SoulBondOf(enslave) : null;
                object F(string name) => bond != null ? Audit.BondField(bond, name) : null;
                string Guid(object o) => (o as SimpleBlueprint)?.AssetGuid.ToString();
                var passBuffs = F("PassBuffs") as System.Collections.IEnumerable;
                var pass = passBuffs?.Cast<object>().Select(p => (KeyValuePair<BlueprintBuff, float>)p).ToList();
                Check(bond != null && (SavingThrowType)F("Save") == SavingThrowType.Will && Guid(F("Bond")) == Bond &&
                      Guid(F("AgainstFact")) == Horns && (int)F("AttackPenalty") == -6 && (int)F("SavePenalty") == -6 &&
                      Guid(F("Release")) == Release && Math.Abs((float)F("ReleaseHeal") - 120f) < 1e-3f && Guid(F("Immunity")) == Immunity &&
                      pass != null && pass.Count == 1 && pass[0].Key.AssetGuid.ToString() == Staggered && Math.Abs(pass[0].Value - 1f) < 1e-3f,
                      $"{enslave?.name}: Will save; failed - {(F("Bond") as SimpleBlueprint)?.name} (attack {F("AttackPenalty")}, saves " +
                      $"{F("SavePenalty")} against {(F("AgainstFact") as SimpleBlueprint)?.name}) and {(F("Release") as SimpleBlueprint)?.name} " +
                      $"(heals {F("ReleaseHeal")} when the bond ends); passed - {pass?.FirstOrDefault().Key?.name} for " +
                      $"{pass?.FirstOrDefault().Value} round and the day's immunity");
                var row = enslave != null ? Audit.VerdictOf(enslave) : null;
                int bonds = list.OfType<BlueprintAbility>().Count(a => Audit.SoulBondOf(a) != null);
                Check(row?.Verdict?.StartsWith("valued: soul bond", StringComparison.Ordinal) == true && bonds >= 1 && bonds <= 2,
                      $"Enslave Soul reads '{row?.Verdict}' (was soft control on the wrong branch plus a guessed buff); {bonds} stock " +
                      "ability reads as a soul bond");
                // ★ m4c: the guard is in BondGuard (V090-M4C).
                var scoreBond = Body(engine, "ScoreSoulBond").Concat(Body(engine, "BondGuard")).ToList();
                var read = Body(engine, "ReadSoulBond");
                var bondRules = typeof(SoulBondRules);
                int bondAt = score.FindIndex(m => m.Name == "SoulBondOf");
                Check(bondAt >= 0 && Calls(score, engine, "ScoreSoulBond") &&
                      Calls(scoreBond, bondRules, "Value") && Calls(scoreBond, bondRules, "GuardPerRound") &&
                      Calls(scoreBond, typeof(CombatMath), "EstimateWeaponAttack") && Calls(scoreBond, engine, "HealGain") &&
                      Calls(scoreBond, typeof(CombatMath), "SaveFailChance") && Calls(scoreBond, engine, "HasBuffFrom") &&
                      read.Any(m => m.Name == "AttackBonus") && read.Any(m => m.Name == "get_CheckedFact") && read.Any(m => m.Name == "Bonus") &&
                      read.Any(m => m.DeclaringType == typeof(Kingmaker.Designers.Mechanics.Facts.SavingThrowBonusAgainstFact) && m.Name == "Alignment") &&
                      Calls(read, engine, "BondEndRemoves") && Calls(read, engine, "ReleaseHealOf"),
                      "the bond is scored by its mechanism: on a failed save the bound enemy's attacks on the caster it prevents (its " +
                      "own full attack, the -6), the save penalty for the caster's own save abilities and the release heal; on a passed " +
                      "save the stagger; nothing for an enemy already bound or immune to this caster's bond");
                float share = SoulBondRules.PreventedShare(0.5f, -6);
                Check(Math.Abs(share - 0.6f) < 1e-4f && SoulBondRules.PreventedShare(0.2f, -6) > 0.74f &&
                      SoulBondRules.Value(0f, 1f, 10f, 3f, 5f, 50f, 50f, 4f) == 4f &&
                      Math.Abs(SoulBondRules.Value(1f, 0f, 2f, 3f, 1f, 0f, 10f, 0f) - 12f) < 1e-4f &&
                      SoulBondRules.Value(float.NaN, 1f, 1f, 1f, 1f, 1f, 1f, 1f) >= 0f,
                      $"a -6 on an attack hitting half the time prevents {share:P0} of its hits; a passed save is worth the stagger alone; " +
                      "a later release heal counts half");
            }
            catch (Exception ex)
            {
                Check(false, "exception: " + ex.GetType().Name + ": " + ex.Message);
            }
            lines.Add($"V090-M4B {checks} checks, {failed} failures");
            failures = failed;
            return lines;
        }
    }
}
