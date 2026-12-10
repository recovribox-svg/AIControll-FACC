using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Mechanics.Conditions;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.9.0 Milestone 4, on the stock blueprints and the compiled routes.
    /// 4.3 Unholy Nimbus: the glow is cast only when every unit on the caster's side the blast could reach is certainly
    /// beyond it when it goes off; the blast is never cast on its own; a second glow is not cast while one lasts.
    /// 4.1 metamagic rods and Lingering Performance, 4.2 on-miss triggers, 4.4 team plays (save setup, ground overlap).
    /// </summary>
    internal static class V090M4Check
    {
        private const string Cast = "c5b6fdcee6ff4e843a02dabc247210ca";
        private const string Delay = "ec14c8e821c460b42bb925a2320ddf0c";
        private const string Blast = "ba3e6e4f918d15f4b8858758610e0e2e";
        private const string SubtypeDemon = "dc960a234d365cb4f905bdc5937e623a";

        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int checks = 0, failed = 0;
            void Check(bool valid, string detail)
            {
                checks++;
                if (!valid) failed++;
                lines.Add("V090-M4 " + (valid ? "passed: " : "FAILED: ") + detail);
            }
            List<MemberInfo> Body(Type type, string name) => BuffSuppressCheck.BodyWithLambdas(type, name);
            bool Calls(List<MemberInfo> body, Type type, string name) => body.Any(m => m.DeclaringType == type && m.Name == name);

            try
            {
                var list = blueprints.ToList();
                T Find<T>(string guid) where T : SimpleBlueprint => list.OfType<T>().FirstOrDefault(b => b.AssetGuid.ToString() == guid);
                var cast = Find<BlueprintAbility>(Cast);
                var delay = Find<BlueprintBuff>(Delay);
                var blast = Find<BlueprintAbility>(Blast);

                // 4.3 (1) The stock shape the engine relies on.
                var castProfile = cast != null ? AbilityProfile.Get(cast) : null;
                var blastProfile = blast != null ? AbilityProfile.Get(blast) : null;
                var around = blast?.GetComponent<AbilityTargetsAround>();
                var condition = typeof(AbilityTargetsAround).GetField("m_Condition", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.GetValue(around) as Kingmaker.ElementsSystem.ConditionsChecker;
                var notDemon = condition?.Conditions?.OfType<ContextConditionHasFact>()
                    .FirstOrDefault(c => c.Not && c.Fact?.AssetGuid.ToString() == SubtypeDemon);
                Check(castProfile != null && blastProfile != null && delay != null &&
                      SummonEffectsCheck.Property(castProfile, "DelayedControlBurst") == (object)blast &&
                      SummonEffectsCheck.Property(castProfile, "DelayedBurstCarrier") == (object)delay &&
                      Math.Abs(blastProfile.AoERadius - 18.288f) < 0.01f && blastProfile.AoETargets == TargetType.Any &&
                      blastProfile.SelectsAround && notDemon != null,
                      $"Unholy Nimbus: the glow ({cast?.name}) carries {delay?.name}, whose end casts {blast?.name}: " +
                      $"{blastProfile?.AoERadius:F3} m around the caster, targets {blastProfile?.AoETargets}, every non-demon (allies too)");

                // 4.3 (2) What the report and the summon kits show.
                var castRow = cast != null ? Audit.VerdictOf(cast) : null;
                var blastRow = blast != null ? Audit.VerdictOf(blast) : null;
                Check(castRow?.Verdict?.StartsWith("valued: delayed blast", StringComparison.Ordinal) == true &&
                      blastRow?.Verdict == "not offered: expiry payload",
                      $"the glow reads '{castRow?.Verdict}', the blast '{blastRow?.Verdict}' ({blastRow?.Detail})");

                // 4.3 (3) The safe distance: the blast, a round of walking for both, bodies and margin.
                float nalfeshnee = DelayedBurstRules.Travel(40f * 0.3048f / 3f, 1f);   // 40 ft
                float companion = DelayedBurstRules.Travel(30f * 0.3048f / 3f, 1f);    // 30 ft
                float need = DelayedBurstRules.ClearDistance(18.288f, nalfeshnee, companion, 1.5f);
                Check(Math.Abs(nalfeshnee - 24.384f) < 1e-3f && Math.Abs(companion - 18.288f) < 1e-3f &&
                      !DelayedBurstRules.IsClear(30f, need) && !DelayedBurstRules.IsClear(need, need) &&
                      DelayedBurstRules.IsClear(need + 0.5f, need) && !DelayedBurstRules.IsClear(float.NaN, need) &&
                      Math.Abs(DelayedBurstRules.Retention(2, 2) - 0.75f) < 1e-5f,
                      $"a 30 ft companion must be over {need:F1} m from a 40 ft Nalfeshnee (18.3 m blast + 24.4 + 18.3 m of walking " +
                      "+ bodies + margin); enemies that stay count in full, those that may walk out half");

                // 4.3 (4) The compiled routes.
                var engine = typeof(TacticalEngine);
                var evaluate = Body(engine, "EvaluateAbility");
                var delayed = Body(engine, "EvaluateDelayedBurst");
                var clear = Body(engine, "DelayedBurstClear");
                var rules = typeof(DelayedBurstRules);
                Check(Calls(evaluate, engine, "IsExpiryPayload") && Calls(evaluate, engine, "EvaluateDelayedBurst") &&
                      Calls(delayed, engine, "DelayedBurstClear") && Calls(delayed, engine, "CountBlastEnemies") &&
                      Calls(delayed, rules, "Retention") && delayed.Any(m => m.Name == "GetBuff") &&
                      Calls(clear, rules, "ClearDistance") && Calls(clear, rules, "IsClear") &&
                      clear.Any(m => m.Name == "AreaReaches") && clear.Any(m => m.Name == "TurnedAllies") &&
                      clear.Any(m => m.Name == "get_CurrentSpeedMps") && clear.Any(m => m.Name == "get_CombatSpeedMps"),
                      "EvaluateAbility withholds the blast as a payload and routes the glow to EvaluateDelayedBurst: not while the " +
                      "glow lasts, the clear distance for every non-enemy unit the blast's own condition reaches (turned allies too), " +
                      "then the blast's value times the enemies that stay");

                // 4.3 (5) Smite Evil: one buff from two alignment branches is one own-attack mark, a unique mark in a big fight.
                var smite = list.OfType<BlueprintAbility>().FirstOrDefault(a => a.name == "SmiteEvilAbility");
                var smiteProfile = smite != null ? AbilityProfile.Get(smite) : null;
                var smiteMark = smiteProfile != null ? SummonEffectsCheck.Property(smiteProfile, "AttackMark") : null;
                bool Field(object o, string name) => o?.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic) is FieldInfo f &&
                                                       f.GetValue(o) is bool b && b;
                object FieldValue(object o, string name) => o?.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(o);
                var smiteRow = smite != null ? Audit.VerdictOf(smite) : null;
                var worth = Body(engine, "OwnAttackMarkWorth");
                Check(smiteProfile != null && smiteProfile.TargetBuffs.Count == 2 && smiteProfile.TargetBuffs.Distinct().Count() == 1 &&
                      smiteMark != null && FieldValue(smiteMark, "Attack") != null && FieldValue(smiteMark, "Damage") != null &&
                      Field(smiteMark, "BypassesReduction") && Field(smiteMark, "Unique") &&
                      smiteRow?.Verdict == "valued: caster weapon mark" &&
                      Calls(worth, engine, "OwnMarkHolder") && Body(engine, "OwnMarkHolder").Any(m => m.Name == "OwnMarkHolders"),
                      $"Smite Evil applies {smiteProfile?.TargetBuffs.FirstOrDefault()?.name} from both alignment branches and reads as an " +
                      $"own-attack mark (attack, damage, DR bypass, unique): '{smiteRow?.Verdict}'; the unique copy's holder is found once " +
                      "per decision, so more than eight enemies no longer zero it");

                // 4.2 On-miss triggers: Destructive Shockwave read; the other stock on-miss triggers named with why not.
                var onMiss = new List<string>();
                var unsupported = new List<string>();
                Kingmaker.UnitLogic.Mechanics.Actions.ContextActionDealDamage shockDeal = null;
                foreach (var bp in list.OfType<BlueprintScriptableObject>())
                {
                    if (bp.ComponentsArray == null) continue;
                    foreach (var t in bp.ComponentsArray.OfType<Kingmaker.UnitLogic.Mechanics.Components.AddInitiatorAttackWithWeaponTrigger>())
                    {
                        if (!t.OnMiss) continue;
                        bool supported = CombatMath.SupportedMissTrigger(t);
                        var deal = supported ? CombatMath.MissDealOf(t) : null;
                        if (deal != null) { onMiss.Add(bp.name); if (bp.AssetGuid.ToString() == "263a65c1e92dd964192ba7d41a76b4e3") shockDeal = deal; }
                        else unsupported.Add(bp.name + (supported ? " (not a damage-only action)" : t.ActionsOnInitiator ? " (on the initiator)" : " (filtered)"));
                    }
                }
                lines.Add("V090-M4 note: on-miss triggers read: " + string.Join(", ", onMiss.OrderBy(n => n)) +
                          "; not read: " + string.Join(", ", unsupported.OrderBy(n => n)));
                var damageBody = Body(engine, "DamageValue");
                var threat = Body(typeof(EnemyThreat), "Assess");
                var missHp = Body(typeof(CombatMath), "OnMissHp");
                Check(shockDeal != null && shockDeal.DamageType?.Type == Kingmaker.RuleSystem.Rules.Damage.DamageType.Physical &&
                      shockDeal.Value?.BonusValue?.ValueType == Kingmaker.UnitLogic.Mechanics.ContextValueType.Shared &&
                      Calls(damageBody, typeof(CombatMath), "OnMissHp") && Calls(threat, typeof(CombatMath), "OnMissHp") &&
                      Calls(missHp, typeof(OnHitRules), "FiringMisses") &&
                      Calls(missHp, typeof(CombatMath), "AfterTargetReduction") && Calls(missHp, typeof(CombatMath), "RiderSuitsWeapon") &&
                      Body(typeof(CombatMath), "EstimateWeaponAttackCore").Any(m => m.Name == "LineMisses") &&
                      Math.Abs(OnHitRules.FiringMisses(new[] { true, true, false }, new[] { 0.3f, 0.55f, 0.8f }) - 0.85f) < 1e-4f,
                      "Destructive Shockwave: a missed melee attack deals the feat's shared Damage (Strength bonus) as physical damage " +
                      "through a one-shot buff; priced per suitable attack line's chance to be made and miss, after the target's " +
                      "reduction, in the party's weapon value and the enemies' weapon threat");

                // 4.1 Metamagic rods: every rod read by its own mechanics, switched on only for the cast it improves.
                var rods = list.OfType<Kingmaker.UnitLogic.ActivatableAbilities.BlueprintActivatableAbility>()
                               .Select(a => (toggle: a, rod: TacticalEngine.RodMechanicsOf(a))).Where(r => r.rod != null).ToList();
                var rodRows = rods.Select(r => Audit.VerdictOf(r.toggle)).ToList();
                int valuedRods = rodRows.Count(r => r?.Verdict?.StartsWith("metamagic rod: switched on", StringComparison.Ordinal) == true);
                var lesserEmpower = rods.FirstOrDefault(r => r.toggle.AssetGuid.ToString() == "ed10ddd385a528944bccbdc4254f8392");
                lines.Add("V090-M4 note: rods by metamagic: " + string.Join(", ", rods.GroupBy(r => r.rod.Metamagic.ToString())
                          .OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}")) +
                          $"; {valuedRods} valued, {rodRows.Count - valuedRods} not valued (no metamagic)");
                Check(rods.Count >= 40 && rodRows.All(r => r?.Verdict?.StartsWith("metamagic rod:", StringComparison.Ordinal) == true) &&
                      valuedRods >= 30 && lesserEmpower.rod != null &&
                      lesserEmpower.rod.Metamagic == Kingmaker.UnitLogic.Abilities.Metamagic.Empower && lesserEmpower.rod.MaxSpellLevel == 3 &&
                      lesserEmpower.toggle.IsOnByDefault && lesserEmpower.toggle.DeactivateImmediately &&
                      lesserEmpower.toggle.Group == Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbilityGroup.MetamagicRod,
                      $"{rods.Count} metamagic rods read by their MetamagicRodMechanics ({valuedRods} valued); the Lesser Empower " +
                      "rod: Empower up to level 3, on by default in the quick slot, off at once, a group of one");
                var couple = Body(engine, "CoupleMetamagicRods");
                var suits = Body(engine, "RodSuits");
                var switchable = Body(engine, "RodSwitchable");
                var fits = Body(engine, "RodFitsGroup");
                var settle = Body(engine, "SettleRods");
                var execute = Body(engine, "Execute");
                var decide = engine.GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
                                   .Where(m => m.Name == "Decide" && m.GetParameters().Length == 5)
                                   .SelectMany(m => BuffSuppressCheck.BodyWithLambdas(engine, "Decide")).ToList();
                int rodOnAt = execute.FindIndex(m => m.Name == "SwitchRodOn");
                int castAt = rodOnAt < 0 ? -1 : execute.FindIndex(rodOnAt, m => m.Name == "CreateCastCommand");
                var rodRules = typeof(MetamagicRodRules);
                Check(Calls(couple, engine, "RodSuits") && Calls(couple, engine, "MetamagicFlagsGain") &&
                      Calls(couple, engine, "IntensifiedGain") && Calls(couple, engine, "QuickenFlagGain") &&
                      Calls(couple, rodRules, "Worth") && Calls(couple, rodRules, "Pays") &&
                      suits.Any(m => m.Name == "IsSuitableAbility") && suits.Any(m => m.Name == "get_StickyTouch") &&
                      Calls(switchable, typeof(CombatMemory), "PlayerTouchedToggle") && switchable.Any(m => m.Name == "get_IsAvailable") &&
                      Calls(fits, rodRules, "FitsGroup") && fits.Any(m => m.Name == "GetGroupSize") &&
                      Calls(settle, rodRules, "SwitchOff") && Calls(settle, typeof(CombatMemory), "AiSwitchedOn") &&
                      Calls(execute, engine, "SettleRods") && rodOnAt >= 0 && castAt > rodOnAt && Calls(execute, engine, "SwitchRodOff") &&
                      Calls(decide, engine, "CoupleMetamagicRods") && Calls(decide, engine, "SettleRods") &&
                      Calls(Body(typeof(TacticalDriver), "RecordIssued"), typeof(TacticalDriver), "IssuedSlot"),
                      "a rod pairs with the spell it improves by the game's own suitability rule (never a held touch), worth a " +
                      "charge after the easy-fight restraint; only a rod off, charged, never switched by the player and with room " +
                      "in its group; it goes on before the cast command is made (quickened action type) and every rod the AI " +
                      "switched on goes off before any other action and before each decision; a quickened cast is no failed standard");

                // 4.1 Lingering Performance: the native rule (a stopped bardic performance keeps its buff two rounds, a
                // switched-off toggle stops at its next round before paying) and the engine's pulse and timed restart.
                var lingering = list.OfType<Kingmaker.Blueprints.Classes.BlueprintFeature>()
                                    .FirstOrDefault(f => f.AssetGuid.ToString() == "17239b298065efc459cffe2220ecb559");
                var mechanics = lingering?.GetComponent<Kingmaker.UnitLogic.FactLogic.AddMechanicsFeature>();
                var activatable = typeof(Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbility);
                var stop = Body(activatable, "Stop");
                var newRound = Body(activatable, "OnNewRound");
                int stopAt = newRound.FindIndex(m => m.Name == "Stop");
                int payAt = newRound.FindIndex(m => m.Name == "OnNewRound" && m.DeclaringType != activatable);
                var songs = list.OfType<Kingmaker.UnitLogic.ActivatableAbilities.BlueprintActivatableAbility>()
                                .Where(a => a.Group == Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbilityGroup.BardicPerformance &&
                                            a.GetComponent<Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbilityResourceLogic>()?.SpendType ==
                                            Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbilityResourceLogic.ResourceSpendType.NewRound)
                                .ToList();
                Check(mechanics != null && mechanics.Feature == Kingmaker.UnitLogic.FactLogic.AddMechanicsFeature.MechanicsFeatureType.LingeringPerformance &&
                      stop.Any(m => m.Name == "LingeringPerformance") && stop.Any(m => m.Name == "RemoveAfterDelay") &&
                      newRound.Any(m => m.Name == "get_IsOn") && stopAt >= 0 && (payAt < 0 || stopAt < payAt) && songs.Count >= 30,
                      $"Lingering Performance ({lingering?.name}) sets the mechanic Stop reads: a stopped bardic performance's buff stays " +
                      $"two rounds; a toggle switched off stops at its next round before any payment; {songs.Count} performances pay each round");
                var add = Body(engine, "AddToggleCandidates");
                int pulseAt = add.FindIndex(m => m.Name == "LingerPulse");
                int oncePerRoundAt = add.FindIndex(m => m.Name == "ToggleSwitchedThisRound");
                var pulse = Body(engine, "LingerPulse");
                var value = Body(engine, "ToggleValue");
                var lingerRules = typeof(LingeringPerformanceRules);
                Check(pulseAt >= 0 && oncePerRoundAt > pulseAt &&
                      Calls(pulse, lingerRules, "PulseAllowed") && Calls(pulse, typeof(CombatMemory), "PlayerOwnsToggle") &&
                      Calls(pulse, typeof(CombatMemory), "RecordToggle") && Calls(pulse, engine, "TryToggleSpendWindow") &&
                      Calls(value, engine, "LingerRestartDue") && Calls(value, engine, "GrantEndsWithLinger") &&
                      Calls(Body(engine, "LingerRestartDue"), lingerRules, "RestartDue") &&
                      !LingeringPerformanceRules.PulseAllowed(false, false, 0f, 10f) && LingeringPerformanceRules.RestartDue(1f) &&
                      !LingeringPerformanceRules.RestartDue(6f),
                      "a running song with Lingering Performance goes off as soon as it has started (before the one-switch-a-round " +
                      "rule), only when starting it again takes a free or swift action, or a move action while its rounds would not " +
                      "last the fight; it is valued again as its linger runs out, counting only allies whose copy ends with it");

                // 4.4 (1) Ground control: the stock spells the overlap rule reads, and which of them hold the same way.
                var groundOf = engine.GetMethod("IsGroundControl", BindingFlags.NonPublic | BindingFlags.Static);
                AbilityProfile Profile(string guid) { var a = Find<BlueprintAbility>(guid); return a != null ? AbilityProfile.Get(a) : null; }
                bool Ground(AbilityProfile p) => p != null && (bool)groundOf.Invoke(null, new object[] { p });
                bool Same(AbilityProfile a, AbilityProfile b) =>
                    TeamComboRules.SameHold((int)a.Control, (int)b.Control, a.Pit != null, b.Pit != null, (int)CompanionAI_Pathfinder.Analysis.CCType.AllCC);
                var entangle = Profile("0fd00984a2c0e0a429cf1a911b4ec5ca");
                var web = Profile("134cb6d492269aa4f8662700ef57449f");
                var stinking = Profile("68a9e6d7256f1354289a39003a46d826");
                var fireball = Profile("2d81362af43aeac4387a3d4fced489c3");
                var groundNames = new[] { "0fd00984a2c0e0a429cf1a911b4ec5ca", "134cb6d492269aa4f8662700ef57449f", "68a9e6d7256f1354289a39003a46d826",
                                          "95851f6e85fe87d4190675db0419d112", "29ccc62632178d344ad0be0865fd3113", "29b0f9026ad05e14789d84e867cc6dff" }
                                  .Select(Profile).Where(Ground).Select(p => p.Blueprint.name).ToList();
                var pit = Profile("29ccc62632178d344ad0be0865fd3113");
                Check(groundOf != null && Ground(entangle) && Ground(web) && Ground(stinking) && Ground(pit) && !Ground(fireball) &&
                      Same(entangle, web) && !Same(web, stinking) && Same(pit, pit),
                      $"ground control read on the stock spells ({string.Join(", ", groundNames)}; not Fireball); Entangle and Web " +
                      "hold the same way (a second one on a held enemy counts 0.4), Web and Stinking Cloud layer in full");
                var score = Body(engine, "ScoreAbility");
                var combo = typeof(TeamComboRules);
                int disabledAt = score.FindIndex(m => m.Name == "IsDisabled");
                int overlapAt = score.FindIndex(m => m.DeclaringType == combo && m.Name == "GroundOverlap");
                Check(Calls(score, engine, "IsGroundControl") && Calls(score, engine, "HeldByOtherPartyArea") && overlapAt > disabledAt &&
                      Calls(score, engine, "SaveSetupBonus") && Calls(Body(engine, "SaveSetupBonus"), combo, "SaveSetupBonus") &&
                      Calls(Body(engine, "SaveSetupBonus"), engine, "CastableSaveDcs") &&
                      Calls(Body(engine, "CastableSaveDcs"), engine, "SaveCasterOf") &&
                      Calls(Body(engine, "CastableSaveDcs"), typeof(Kingmaker.UnitLogic.Spellbook), "GetAvailableForCastSpellCount") &&
                      Calls(Body(engine, "SaveCasterOf"), typeof(Kingmaker.UnitLogic.Abilities.AbilityData), "CalculateParams") &&
                      Calls(Body(combo, "SaveSetupBonus"), typeof(ValueModel), "SaveFailChance") &&
                      Calls(Body(engine, "HeldByOtherPartyArea"), combo, "SameHold") &&
                      Math.Abs(TeamComboRules.SaveSetupBonus(0.6f, 2f, 20, 12) - 0.10f) < 1e-4f &&
                      TeamComboRules.SaveSetupBonus(0.6f, 2f, 15, 12) == 0f,
                      "a save penalty adds a partner caster's extra fail chance (per save, its best save spell by the game's DC with feats, " +
                      "read once a fight, among those it can still cast this decision; " +
                      "DC at least the save + 4; at most a quarter of the debuff); a ground-control area on an enemy another party " +
                      "area already holds the same way counts 0.4, after the disabled discount");
            }
            catch (Exception ex)
            {
                Check(false, "exception: " + ex.GetType().Name + ": " + ex.Message);
            }
            lines.Add($"V090-M4 {checks} checks, {failed} failures");
            failures = failed;
            return lines;
        }
    }
}
