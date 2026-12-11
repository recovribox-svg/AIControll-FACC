using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Core.TurnBased;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Buffs;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Class.Kineticist;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Parts;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.9.0 m4b playtest review and its limits (m4c), on the stock blueprints and the compiled routes:
    /// - turn-based, a decision waits while the unit's own projectile, chain or delayed cast is still landing;
    /// - a quickened cast's follow-up may be an item or a kinetic blast (their charge and burn are quoted);
    /// - Enslave Soul: a bond another caster holds is kept by the game, binding another enemy costs the current bond, the
    ///   release cleanse is read, and the guard counts every creature with the caster's fact by the drop model;
    /// - Bolstered splash by the game's projectile key, rod options that walk first, a Reach cast's approach on the probe;
    /// - the partner caster's metamagic copies, a Persistent copy by two saves.
    /// </summary>
    internal static class V090M4cCheck
    {
        private const string EnslaveSoul = "bebd0ad20ed6fbf4d808070c9a52dfb1";
        private static readonly string[] ReleaseRemoves =
        {
            "9934fedff1b14994ea90205d189c8759", "09d39b38bb7c6014394b6daced9bacd3", "187f88d96a0ef464280706b63635f2af",
            "52e4be2ba79c8c94d907bdbaf23ec15f", "df6d1025da07524429afbae248845ecc", "53808be3c2becd24dbe572f77a7f44f8",
            "8b3b4c225fe0fb046bfa8881c3ddad0d",
        };

        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
                                            BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        /// <summary>An iterator's body: the MoveNext of its compiled state machine (a nested type named after it).</summary>
        private static List<MemberInfo> IteratorBody(Type type, string name)
        {
            var members = new List<MemberInfo>();
            string prefix = "<" + name + ">d__";
            foreach (var holder in type.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public)
                                       .Where(t => t.Name.StartsWith(prefix, StringComparison.Ordinal)))
                foreach (var move in holder.GetMethods(Hidden).Where(m => m.Name == "MoveNext"))
                    members.AddRange(SaveBoostCheck.ReferencedMembers(move));
            return members;
        }

        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int checks = 0, failed = 0;
            void Check(bool valid, string detail)
            {
                checks++;
                if (!valid) failed++;
                lines.Add("V090-M4C " + (valid ? "passed: " : "FAILED: ") + detail);
            }
            // On a failure the detail names which of its conditions held (T) and which did not (F).
            void CheckAll(string detail, params bool[] parts) =>
                Check(parts.All(p => p), parts.All(p => p) ? detail : detail + " [" + string.Concat(parts.Select(p => p ? "T" : "F")) + "]");
            List<MemberInfo> Body(Type type, string name) => BuffSuppressCheck.BodyWithLambdas(type, name);
            bool Calls(List<MemberInfo> body, Type type, string name) => body.Any(m => m.DeclaringType == type && m.Name == name);
            int At(List<MemberInfo> body, Type type, string name) => body.FindIndex(m => m.DeclaringType == type && m.Name == name);

            try
            {
                var list = blueprints.ToList();
                T Find<T>(string guid) where T : SimpleBlueprint => list.OfType<T>().FirstOrDefault(b => b.AssetGuid.ToString() == guid);
                var engine = typeof(TacticalEngine);

                // (1) P1: the game raises a cast's end only when its routine is over - a chain's later jumps fly from the
                // creatures already struck, after the command that started them may have ended.
                var routine = Body(typeof(Kingmaker.Controllers.AbilityExecutionProcess), "ProcessRoutine")
                    .Concat(IteratorBody(typeof(Kingmaker.Controllers.AbilityExecutionProcess), "ProcessRoutine")).ToList();
                var chainJump = IteratorBody(typeof(AbilityDeliverChain), "DeliverInternal");
                var outcome = typeof(CastOutcome);
                var start = Body(outcome, "HandleExecutionProcessStart");
                var end = Body(outcome, "HandleExecutionProcessEnd");
                var inFlight = Body(outcome, "InFlight");
                var process = Body(typeof(TurnBasedController), "ProcessTurn");
                int waitAt = At(process, outcome, "DeliveryRunning");
                int learnAt = process.FindIndex(m => m.Name == "LearnFromLastCommand");
                CheckAll("turn-based, a decision waits while the unit's own cast is still landing (its execution started and has not " +
                      "ended, a projectile, chain or delayed delivery, at most 3 s) - the end is raised after the routine " +
                      "(AbilityExecutionProcess), a chain's later jumps launch from each struck target; in m4b the next decision " +
                      "aimed at enemies the chain was killing and its casts were interrupted",
                         routine.Any(m => m.Name == "HandleExecutionProcessEnd"),
                         chainJump.Any(m => m.Name == "Launch"),
                         Calls(start, outcome, "NoteDeliveryStart"),
                         Calls(end, outcome, "NoteDeliveryEnd"),
                         inFlight.Any(m => m is MethodInfo mi && mi.IsGenericMethod && mi.Name == "GetComponent"),
                         waitAt >= 0,
                         learnAt > waitAt);

                // (2) P3: a quickened cast's follow-up may be an item or a kinetic blast, quoted by what they spend.
                var reader = engine.GetNestedType("SpellCostReader", BindingFlags.NonPublic);
                var read = reader == null ? new List<MemberInfo>() : Body(reader, "Read");
                var resource = reader == null ? new List<MemberInfo>() : Body(reader, "ReadResource");
                var restriction = Body(typeof(AbilityKineticist), "IsAbilityRestrictionPassed");
                CheckAll("the joint cost quote reads an item's charge (its own pool) and a kinetic blast's burn against this round's " +
                      "limits, as the game's AbilityKineticist restriction does; Orvath's quickened follow-up had been Dimension Door " +
                      "because Eruption and the Dragon's Breath items were 'unknown'",
                         reader != null,
                         read.Any(m => m.Name == "get_SourceItem"),
                         read.Any(m => m.Name == "FromPool"),
                         resource.Any(m => m.Name == "CalculateCost"),   // the override is called through its base declaration
                         Calls(resource, typeof(UnitPartKineticist), "get_MaxBurnPerRound"),
                         Calls(resource, typeof(UnitPartKineticist), "get_LeftBurnThisRound"),
                         Calls(restriction, typeof(UnitPartKineticist), "get_MaxBurnPerRound"),
                         Calls(restriction, typeof(UnitPartKineticist), "get_LeftBurnThisRound"));

                // (3) P2: Enslave Soul's bond on an enemy another caster already holds.
                var enslave = Find<BlueprintAbility>(EnslaveSoul);
                var bond = enslave != null ? Audit.SoulBondOf(enslave) : null;
                object F(string name) => bond != null ? Audit.BondField(bond, name) : null;
                var bondBuff = F("Bond") as BlueprintBuff;
                var attach = Body(typeof(BuffCollection), "PrepareFactForAttach");
                var unique = Body(typeof(Kingmaker.UnitLogic.FactLogic.UniqueBuff), "OnActivate");
                var score = Body(engine, "ScoreSoulBond");
                var current = Body(engine, "CurrentBondTarget");
                var rules = typeof(SoulBondRules);
                CheckAll($"{bondBuff?.name}: Stacking {bondBuff?.Stacking}, UniqueBuff - a second caster's bond leaves the first in place " +
                      "(BuffCollection.PrepareFactForAttach) and is worth nothing; binding another enemy ends the caster's current " +
                      "bond (UnitPartUniqueBuffs.NewBuff), so its guard and save setup are a cost (m4b: the second Kalavakus re-bound a " +
                      "Babau the first one held)",
                         bondBuff != null,
                         bondBuff?.Stacking == StackingType.Ignore,
                         bondBuff?.GetComponent<Kingmaker.UnitLogic.FactLogic.UniqueBuff>() != null,
                         attach.Any(m => m.Name == "Stacking"),   // a public field
                         Calls(unique, typeof(UnitPartUniqueBuffs), "NewBuff"),
                         Calls(score, rules, "AlreadyBound"),
                         score.Any(m => m.Name == "Stacking"),
                         Calls(score, engine, "CurrentBondTarget"),
                         Calls(score, rules, "HoldWorth"),
                         current.Any(m => m.DeclaringType == typeof(UnitPartUniqueBuffs) && m.Name == "Buffs"),
                         SoulBondRules.AlreadyBound(false, true, false),
                         !SoulBondRules.AlreadyBound(false, true, true));

                // (4) The release cleanse, read from the release buff's end.
                var cleanseBuffs = (F("CleanseBuffs") as System.Collections.IEnumerable)?.Cast<BlueprintBuff>().Select(b => b?.AssetGuid.ToString()).ToList();
                var descriptors = F("CleanseDescriptors") is SpellDescriptor d ? d : SpellDescriptor.None;
                var stats = (F("CleanseStats") as System.Collections.IEnumerable)?.Cast<ContextActionHealStatDamage>().ToList();
                var cleanse = Body(engine, "ReleaseCleanseWorth");
                var readBond = Body(engine, "ReadSoulBond");
                var byDescriptor = Body(typeof(ContextActionRemoveBuffsByDescriptor), "RunAction");
                Check(cleanseBuffs != null && cleanseBuffs.Count == ReleaseRemoves.Length && ReleaseRemoves.All(cleanseBuffs.Contains) &&
                      descriptors != SpellDescriptor.None && stats != null && stats.Count == 1 &&
                      Calls(readBond, engine, "ReadReleaseCleanse") && Calls(score, engine, "ReleaseCleanseWorth") &&
                      Calls(cleanse, engine, "HarmWorth") && Calls(cleanse, engine, "ScoreStatDamageHeal") &&
                      Calls(cleanse, engine, "AllyPerRound") && byDescriptor.Any(m => m.Name == "get_SpellDescriptor"),
                      $"the release cleanses {cleanseBuffs?.Count} named effects, every effect of descriptor {(long)descriptors} and the " +
                      $"stat damage ({stats?.Count} action); each harmful one on the caster is priced as a cleanse (its harm over the " +
                      "horizon, at most the caster's output) with the release heal: now when it ends the caster's current bond, half later");

                // (5) The guard: every creature with the caster's fact, by the share of the bound enemy's attacks it draws.
                var guard = Body(engine, "BondGuard");
                Check(Calls(score, engine, "BondGuard") && Calls(guard, engine, "DropTableOf") && Calls(guard, typeof(ValueModel), "TargetChance") &&
                      Calls(guard, typeof(CombatMath), "EstimateWeaponAttack") && Calls(guard, rules, "GuardPerRound") &&
                      guard.Any(m => m.Name == "HasFact") && Calls(Body(engine, "BondSaveSetup"), typeof(ValueModel), "SaveFailChance"),
                      "the bond's -6 is against every creature with the caster's fact (both Kalavakus summons): each counts for the share " +
                      "of the bound enemy's attacks the drop model gives it (its reach first, else its zone), the caster's own share as " +
                      "before when the enemy has no one in reach or zone");

                // (6) Bolstered splash by the game's projectile key.
                var addDamage = Body(typeof(UnitPartBolsteredAoE), "AddDamage");
                var chainDeliver = IteratorBody(typeof(AbilityDeliverChain), "Deliver");
                var simpleDeliver = IteratorBody(typeof(AbilityDeliverProjectile), "Deliver");
                var splash = Body(engine, "BolsteredSplashValue");
                var acc = typeof(MetamagicRodRules.BolsteredSplash);
                var rays = new MetamagicRodRules.BolsteredSplash();
                rays.Add(4f, 0.5f, 3);
                var burst = new MetamagicRodRules.BolsteredSplash();
                burst.Add(4f, 0.5f, 1);
                burst.Add(4f, 0.5f, 1);
                Check(addDamage.Any(m => m.DeclaringType == typeof(Kingmaker.UnitLogic.Mechanics.ContextData.ContextAttackData) && m.Name == "get_Projectile") &&
                      chainDeliver.Count > 0 && !chainDeliver.Any(m => m.Name == "set_Projectile") &&
                      simpleDeliver.Any(m => m.Name == "set_Projectile") &&
                      Calls(splash, typeof(CombatMath), "ProjectileDeliveriesOn") && Calls(splash, acc, "Add") && Calls(splash, acc, "Expected") &&
                      Math.Abs(rays.Expected(true) - 6f) < 1e-4f && Math.Abs(burst.Expected(false) - 3f) < 1e-4f,
                      "a neighbour's Bolstered splash keeps the first damage per projectile key (UnitPartBolsteredAoE.AddDamage): rays " +
                      "and missiles each carry one and add up (3 rays at 50 %: 6 of 4-point bonuses), a burst, cone, line or chain's " +
                      "hits share one (AbilityDeliverChain yields its jumps without one) and count once when any lands (two at 50 %: 3)");

                // (7) Rod options that walk first; a Reach cast approaches as the game makes it with the rod on.
                var probes = Body(engine, "AddRodProbes");
                var touchFirst = Body(engine, "TouchApproachFirst");
                var approach = Body(engine, "ApproachCommand");
                var approachDistance = Body(typeof(AbilityData), "GetApproachDistance");
                var hasMeta = Body(typeof(AbilityData), "HasMetamagic");
                var physical = Body(typeof(SpellDelivery), "IsPhysicalTouch");
                var isRay = Body(typeof(AbilityData), "get_IsRay");
                Check(!probes.Any(m => m.Name == "TouchApproachFirst") && probes.Any(m => m.Name == "RodMetamagic") &&
                      probes.Any(m => m.Name == "RodProbe") && Calls(touchFirst, engine, "ReachRodCast") &&
                      approach.Any(m => m.Name == "RodProbe") && approachDistance.Any(m => m.Name == "HasMetamagic") &&
                      hasMeta.Any(m => m.Name == "get_CasterUnitPartSpecialMetamagic") && physical.Any(m => m.Name == "HasMetamagic") &&
                      isRay.Any(m => m.Name == "HasMetamagic"),
                      "a rod option that walks first is kept: a walk to a spot or into touch range is made without the rod and the next " +
                      "decision pairs it again; a Reach cast walks and casts in one command with the rod on (the game's approach and " +
                      "touch-to-ray rule read a rod that is on: AbilityData.HasMetamagic, IsRay), its approach checked on the probe beforehand");

                // (8) The partner caster's metamagic copies.
                var saveCaster = Body(engine, "SaveCasterOf");
                var copies = IteratorBody(engine, "SpellsAndCopies");
                var setup = Body(engine, "SaveSetupBonus");
                var available = Body(typeof(Spellbook), "GetAvailableForCastSpellCount");
                int setupCalls = setup.Count(m => m.DeclaringType == typeof(TeamComboRules) && m.Name == "SaveSetupBonus");
                float plain = TeamComboRules.SaveSetupBonus(1f, 2f, 24, 19), twice = TeamComboRules.SaveSetupBonus(1f, 2f, 24, 19, true);
                Check(Calls(saveCaster, engine, "SpellsAndCopies") && Calls(copies, typeof(Spellbook), "GetAllCustomSpells") &&
                      Calls(copies, typeof(Spellbook), "GetAllKnownSpells") && saveCaster.Any(m => m.Name == "Has") &&
                      Calls(available, typeof(Spellbook), "GetSpellLevel") && setupCalls >= 2 &&
                      Math.Abs(plain - 0.10f) < 1e-4f && Math.Abs(twice - 0.15f) < 1e-4f,
                      "the partner's save spells include its metamagic copies (Spellbook.GetAllCustomSpells), each at its raised level " +
                      "and DC and castable by its own slots (GetAvailableForCastSpellCount reads the copy's level); a Persistent copy " +
                      $"counts the enemy's two saves (DC 24 against +19, -2: plain +{plain:P0}, Persistent +{twice:P0})");
            }
            catch (Exception ex)
            {
                Check(false, "exception: " + ex.GetType().Name + ": " + ex.Message);
            }
            lines.Add($"V090-M4C {checks} checks, {failed} failures");
            failures = failed;
            return lines;
        }
    }
}
