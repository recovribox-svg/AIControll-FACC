using System;
using System.Collections.Generic;
using System.Text;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>
    /// ★ v1.0.0 RC (Milestone 5.1, release gate): the pure rules a decision calls per candidate, per target or per frame
    /// allocate nothing once warm. Rules with their own allocation check elsewhere (ItemReadingRules, MagicFusionRules,
    /// DecisionMemoRules, RoleRules, ClearSightStepRules, ApproachPruningRules, AreaDismissRules and the others listed in
    /// docs/TACTICAL_AI.md §275) are not repeated here; this covers the 35 that had none.
    /// </summary>
    public class HotRuleAllocationTests
    {
        private static float s_Float;
        private static int s_Int;
        private static bool s_Bool;
        private static object s_Object;

        private const int Calls = 10000;

        private static long Allocated(Action call)
        {
            call();   // warm: JIT and static constructors
            call();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < Calls; i++) call();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        [Fact]
        public void HotRules_AllocateNothingOnceWarm()
        {
            var suits = new[] { true, false, true };
            var hits = new[] { 0.6f, 0.4f, 0.5f };
            var misses = new[] { 0.3f, 0.5f, 0.4f };
            var heal = new[] { 0f, 12f, 30f, 25f, 5f };
            var distances = new[] { 4f, 2.5f, 9f };
            var permissions = new ActionPermissions { MovementOnly = true };
            const string refusal = UserAbilityRules.RefusalPrefix + " (shared)";

            var rules = new List<(string Name, Action Call)>
            {
                ("ActionRules", () => s_Object = ActionRules.Refusal(permissions, false, true, true)),
                ("AreaDeliveryRules", () => s_Int = (int)AreaDeliveryRules.Judge(true, false, 1.2, 0.6, 2)),
                ("AreaDeliveryRules.NeverHandled", () => s_Bool = AreaDeliveryRules.NeverHandled(-10, 60, 1.5)),
                ("AreaQuoteRules", () => s_Bool = AreaQuoteRules.PathWithinBudget(12, 9f, 6f) &&
                                                  AreaQuoteRules.CoversActualRisk(2f, 0.2f, 1.5f, 0.1f)),
                ("CoupDeGraceRules", () => { s_Bool = CoupDeGraceRules.TryRadius(1.5f, 2.1f, out float r); s_Float = r; }),
                ("DebuffCarrierRules", () => s_Float = DebuffCarrierRules.ActivatedRepeatControlRounds(0.55f, 0.45f, 3f, 4f, true) +
                                                      DebuffCarrierRules.HalfOnSaveMultiplier(0.6f)),
                ("DemoralizeRules", () => s_Bool = DemoralizeRules.SkipAlreadyShaken(true, false)),
                ("DisruptRules", () => s_Float = DisruptRules.FailChance(4, 18f, 12) + DisruptRules.SwingSpacing(3, false) +
                                                DisruptRules.StillCasting(0.8f, 0.6f, 0.4f)),
                ("DrawbackItemRules", () => s_Float = DrawbackItemRules.SelfDamageCost(0.3f, 40f, 10f, 90f, 5f, 60f)),
                ("FirearmRules", () => s_Float = FirearmRules.HitChance(0.9f, 2) + FirearmRules.ShotRisk(3, true, 4, 12f, true, 30f, 3f) +
                                               FirearmRules.RepairWorth(30f, 20f, 4f) + FirearmRules.DeadShotDamage(0.9f, 2.4f, 12f, 6.5f)),
                ("TimeSpellRules", () => s_Float = TimeSpellRules.BorrowWorth(12f, 6f, 80f, 40f) + TimeSpellRules.RegressLevels(40d, false) +
                                                 TimeSpellRules.RegressHeal(90f, 20f, 100f, 2, 12, 15f) + TimeSpellRules.ConstitutionPointHp(12)),
                ("TradeOffRules", () => s_Float = TradeOffRules.ConfirmShare(0.6f, 0.1f, 2f, TradeOffRules.Certain) + TradeOffRules.VulnerabilityPerRound(20f, 0.3f) +
                                                TradeOffRules.MoreTakenPerRound(20f, 8f, 4f) + TradeOffRules.DaredAttacks(20f, 8f, 0.5f, 3) +
                                                TradeOffRules.IncorporealPerRound(20f, false) + TradeOffRules.SwitchOffWorth(-4f, 0.8f)),
                ("EnemyMarkRules", () => s_Float = EnemyMarkRules.UnreadStandardMarkShare(0.12f, true, true, false)),
                ("FlashStepRules", () => s_Int = FlashStepRules.NearestIndex(distances) + FlashStepRules.Attacks(true)),
                ("GriffonAttackRules", () => s_Bool = GriffonAttackRules.FullAttack(true, true, false, false, false, false)),
                ("HealOrderRules", () => s_Int = HealOrderRules.ChosenSource(heal)),
                ("HiddenRules", () => s_Float = HiddenRules.SourceCost(false, false, false, 3)),
                ("LingeringPerformanceRules", () => s_Float = LingeringPerformanceRules.RoundsCovered(12, 1, true) +
                                                             (LingeringPerformanceRules.PulseAllowed(true, false, 2f, 4f) ? 1f : 0f)),
                ("MagusToggleRules", () => s_Bool = MagusToggleRules.CanChangeNow(true, true, true, true, false)),
                ("MetamagicRodRules", () =>
                {
                    float worth = MetamagicRodRules.Worth(60f, MetamagicRodRules.ChargeKeep(0.7f, false, 2, 3, 4, 6));
                    var splash = new MetamagicRodRules.BolsteredSplash();
                    splash.Add(6f, 0.5f, 2);
                    s_Bool = MetamagicRodRules.Pays(worth, 80f) && MetamagicRodRules.QuickenedTurnWins(2403.9f, 235.9f, 1315f);
                    s_Float = splash.Expected(true) + splash.Chance;
                }),
                ("MovingAreaRules", () => s_Float = MovingAreaRules.StayRounds(0f, 0f, 3f, 4f, 9f, 5f, 6f) +
                                                   MovingAreaRules.AreaBuffMobileStay(3f, false, false)),
                ("ObserverRules", () => s_Bool = ObserverRules.AwaitDelivery(true, false, true, false, 1.0, 3.0)),
                ("OnHitRules", () => s_Float = OnHitRules.FiringHits(suits, hits, false, true, 0.9f) + OnHitRules.FiringMisses(suits, misses)),
                ("PermanentAfflictionRules", () => s_Bool = PermanentAfflictionRules.IsPermanentNow(
                    PermanentAfflictionRules.Classify(true, false, false, true), false)),
                ("PotionHandoffRules", () => s_Bool = PotionHandoffRules.CanOffer(true, true, false) &&
                                                     !PotionHandoffRules.RecipientDrinksOwn(true, false)),
                ("RealTimeReplanRules", () => s_Bool = RealTimeReplanRules.DropsAfterDamage(60, 30, 100)),
                ("RemovalRules", () => s_Float = RemovalRules.HelpfulLoss(0.3f, 10f, 3f, 1f, 4f)),
                ("ShifterRules", () => s_Int = ShifterRules.Iteratives(11, true) + ShifterRules.AttributeDamage(4, 1.5f)),
                ("SneakRules", () => s_Float = SneakRules.LineDamage(0.6f, 12f, 7f, 3f, SneakRules.FortificationKeep(25))),
                ("SoulBondRules", () => s_Float = SoulBondRules.Value(0.45f, 0.55f, SoulBondRules.GuardPerRound(20f, 0.6f, 6, 0.5f),
                                                                     3f, 17.9f, 0f, 2f, 23.8f, 1f)),
                ("SpellDanceRules", () => s_Float = SpellDanceRules.LaterShare(3f)),
                ("SpellBonusRules", () => s_Float = SpellBonusRules.Apply(17.5f, 0f, 4, 5, 5, true, SpellBonusRules.Percent(25, 0.2f))),
                ("SpotRules", () => s_Bool = SpotRules.Applies(1.5f, false)),
                ("SummonCapRules", () => s_Int = SummonCapRules.CountToDismiss(3, 2, true) + SummonCapRules.ResolveCap(2, 12)),
                ("SummonRules", () => { s_Int = (int)SummonRules.OnBrainTick(true, true, false, true, false, false);
                                        s_Object = SummonRules.AbilityRefusal(false, true, false); }),
                ("SuppressionRules", () => s_Float = SuppressionRules.ActiveShare(true, 4f, 2f, 5f)),
                ("TeamComboRules", () => s_Float = TeamComboRules.SaveSetupBonus(0.3f, 2f, 24, 19, true) +
                                                  TeamComboRules.GroundOverlap(true)),
                ("TurnedAllyRules", () => s_Bool = TurnedAllyRules.SkipOpportunityAttack(true, true)),
                ("UserAbilityRules", () => s_Bool = UserAbilityRules.IsPolicyRefusal(refusal) && !UserAbilityRules.CountsAsFailure(refusal)),
                ("WeaponSetRules", () => s_Bool = WeaponSetRules.Fresh(3, 3, false)),
            };

            Assert.Equal(40, rules.Count);
            var failures = new StringBuilder();
            foreach (var (name, call) in rules)
            {
                long bytes = Allocated(call);
                if (bytes != 0) failures.Append(name).Append(' ').Append(bytes).Append(" bytes; ");
            }
            Assert.True(failures.Length == 0, "allocating rules over " + Calls + " warm calls: " + failures);
        }
    }
}
