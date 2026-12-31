// ★ v1.0.4 (author request): the AI chooses what a weapon attack is made with - which special arrows, which critical feat, a style
// strike, a perfect strike, Rapid Shot - against the enemy it attacks, and switches it as the attack goes out.
//
//   - Each toggle's buff is read as a weapon effect (CombatMath.WeaponEffects.cs); one that is not read completely stays as it is.
//   - Each attack is priced with none and with each choice of a group on; what a hit carries (a stun, a curse) is read by
//     TacticalEngine.WeaponRiders.cs. A choice changes for a clear gain only.
//   - Arrows spend a charge on every shot. Free ones always count; those that come back on rest are held back in easy fights;
//     bought ones that never come back are kept for hard fights and bosses (ArrowRules).
//   - What the player switched during the fight stays, and so does what is on a list (UserAbilityPolicy).
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Facts;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Items;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Parts;
using CompanionAI_Pathfinder.Settings;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>A toggle that changes the unit's weapon attacks, as this decision sees it.</summary>
        internal sealed class WeaponOption
        {
            public ActivatableAbility Toggle;
            public WeaponEffect Effect;
            public object Group;
            public int Weight;
            public bool On, Fixed, Available, Arrows;
            /// <summary>Spent on attacks (or hits); 0: free.</summary>
            public int Cost;
            public ActivatableAbilityResourceLogic.ResourceSpendType Spend;
            public int Left, Full;
            public bool Restores;
        }

        /// <summary>Attacks whose weapon choices are priced in one decision: the best ones, each a dozen quotes.</summary>
        private const int WeaponChoiceBudget = 6;

        /// <summary>Spent by the attack itself: the resource is paid as it is used, so the choice is made for each attack.</summary>
        private static bool PaidByAttacks(ActivatableAbilityResourceLogic.ResourceSpendType spend) =>
            spend == ActivatableAbilityResourceLogic.ResourceSpendType.Attack || spend == ActivatableAbilityResourceLogic.ResourceSpendType.AttackHit ||
            spend == ActivatableAbilityResourceLogic.ResourceSpendType.AttackCrit ||
            spend == ActivatableAbilityResourceLogic.ResourceSpendType.AttackSpecificWeapon;

        /// <summary>
        /// The toggle is a choice of how a weapon attack is made: it starts by itself or with the attack, costs nothing or is paid by
        /// attacks, and everything its buff does was read.
        /// </summary>
        internal static bool IsWeaponToggle(BlueprintActivatableAbility bp)
        {
            var buff = bp?.Buff;
            if (buff == null || bp.ActivateWithUnitCommand || bp.IsTargeted || ModifierGroups.Contains(bp.Group) ||
                bp.Group == ActivatableAbilityGroup.DebilitatingStrike || bp.Group == ActivatableAbilityGroup.MetamagicRod) return false;
            if (ModeOf(bp).Excluded == null || MagusMechanics.Kind(bp) != MagusMechanics.Mode.None || buff.GetComponent<AddBondProperty>() != null) return false;
            var spends = bp.ComponentsArray.OfType<IActivatableAbilitySpendResourceLogic>().ToArray();
            if (spends.Length > 1 || spends.Length == 1 && !(spends[0] is ActivatableAbilityResourceLogic logic && PaidByAttacks(logic.SpendType))) return false;
            var effect = CombatMath.WeaponEffectOf(buff);
            return effect != null && (effect.Read || effect.OnlyFor != null);
        }

        /// <summary>The unit's weapon toggles, read once a decision.</summary>
        private static List<WeaponOption> WeaponOptionsOf(TacticalContext ctx)
        {
            if (ctx.WeaponOptions != null) return ctx.WeaponOptions;
            var list = ctx.WeaponOptions = new List<WeaponOption>();
            if (!(ctx.Global?.AiManagesToggles ?? true) || ctx.Unit.ActivatableAbilities == null) return list;
            foreach (var toggle in ctx.Unit.ActivatableAbilities.Enumerable)
            {
                if (toggle?.Blueprint == null || toggle.Blueprint.HiddenInUI && !IsShownChoice(ctx.Unit, toggle)) continue;
                if (ProfileOf(toggle.Blueprint).Instant != InstantKind.Weapon) continue;
                bool on = toggle.IsOn || toggle.IsStarted;
                var option = new WeaponOption
                {
                    Toggle = toggle, Effect = CombatMath.WeaponEffectOf(toggle.Blueprint.Buff), On = on, Weight = toggle.Blueprint.WeightInGroup,
                    Group = toggle.Blueprint.Group == ActivatableAbilityGroup.None ? (object)toggle : toggle.Blueprint.Group,
                    Arrows = toggle.Blueprint.Group == ActivatableAbilityGroup.MagicArrows,
                    Available = on || toggle.IsAvailable && ToggleLockRules.CanSwitchOn(toggle.Blueprint.WeightInGroup) && ToggleItemAllowed(toggle)
                };
                // The game spends arrows and pool points as it goes: swapping quivers between two attacks of a round costs nothing.
                option.Fixed = CombatMemory.PlayerOwnsToggle(ctx.Unit, toggle) || !ToggleLockRules.CanSwitchOff(toggle.Blueprint.WeightInGroup) ||
                               !option.Arrows && CombatMemory.ToggleSwitchedThisRound(ctx.Unit, toggle);
                var blocked = UserAbilityPolicy.SourceOf(ctx.Blocks, toggle);
                if (blocked != BlockSource.None)
                {
                    if (!on) { UserAbilityPolicy.NoteSkipped(ctx.Unit, toggle.Blueprint.AssetGuid, toggle.Name, blocked); continue; }
                    option.Fixed = true;
                }
                if (toggle.Blueprint.GetComponent<ActivatableAbilityResourceLogic>() is ActivatableAbilityResourceLogic logic && !FreeNow(logic, toggle))
                {
                    RodCharges(ctx.Unit, toggle, out option.Left, out option.Full, out option.Restores);
                    if (option.Full > 0) option.Cost = 1;
                    option.Spend = logic.SpendType;
                }
                if (option.Available || on) list.Add(option);
            }
            // A group with a choice that must stay is left alone while that choice is on.
            foreach (var group in list.Where(o => o.Fixed && o.On).Select(o => o.Group).ToList())
                foreach (var o in list)
                    if (Equals(o.Group, group)) o.Fixed = true;
            return list;
        }

        private static bool FreeNow(ActivatableAbilityResourceLogic logic, ActivatableAbility toggle)
        {
            try { return logic.RequiredResource != null && !toggle.ResourceCount.HasValue; }
            catch { return false; }
        }

        /// <summary>
        /// The attack with the best of its weapon choices, switched as it goes out. Its value is brought to the choices as they
        /// stand first: the rules' own quote leaves bane, burst and on-hit parts of an active one out.
        /// </summary>
        private static void ChooseWeaponToggles(TacticalContext ctx, List<Candidate> candidates)
        {
            var options = WeaponOptionsOf(ctx);
            if (options.Count == 0) return;
            foreach (var c in candidates.Where(c => c.Kind == CandidateKind.WeaponAttack && c.Target != null && c.ModeFactor > 0f)
                                        .OrderByDescending(c => c.Value).Take(WeaponChoiceBudget).ToList())
                try { ChooseWeaponTogglesFor(ctx, c, options); }
                catch (Exception ex)
                {
                    string label = c.Label;
                    AbilityDiscovery.ReportOnce($"weapon-toggles|{ctx.Unit.UniqueId}|{ex.GetType().Name}|{CombatMemory.Fight}",
                        () => $"[Weapon] {ctx.Unit.CharacterName}: choices for '{label}' not priced ({ex.GetType().Name} at {CombatMath.ThrownAt(ex)})");
                }
        }

        private static void ChooseWeaponTogglesFor(TacticalContext ctx, Candidate c, List<WeaponOption> options)
        {
            var est = CombatMath.EstimateWeaponAttack(ctx.Unit, c.Target, c.FullAttack, c.ModeDelta);
            if (est?.Weapon == null) return;
            var usable = options.Where(o => !o.Arrows || est.IsRanged).ToList();
            if (usable.Count == 0) return;
            var effects = usable.Select(o => o.Effect).ToList();
            float control = RoleWeight(ctx, RoleCategory.Control);
            float Worth(IEnumerable<WeaponOption> on) => WeaponStateWorth(ctx, c, est, effects, on.Select(o => o.Effect).ToList(), control);
            var state = usable.Where(o => o.On).ToList();
            float now = Worth(state);
            if (float.IsNaN(now)) return;
            c.Value += now - DamageValue(c.Target, est) * c.ModeFactor;
            var chosen = new HashSet<WeaponOption>(state);
            float worth = now, gained = 0f;
            foreach (var group in usable.Where(o => !o.Fixed).GroupBy(o => o.Group).ToList())
            {
                var members = group.ToList();
                var present = members.Where(o => o.On).ToList();
                var rest = chosen.Where(o => !members.Contains(o)).ToList();
                int size = members[0].Group is ActivatableAbilityGroup named
                    ? ctx.Unit.Descriptor.Get<UnitPartActivatableAbility>()?.GetGroupSize(named) ?? 1 : 1;
                float without = Worth(rest);
                // The present choice, with what its charges are worth keeping taken off.
                float held = PaidWorth(ctx, c.Target, est, present, worth, without, out bool spendsForNothing);
                List<WeaponOption> best = null;
                float bestWorth = held;
                foreach (var set in WeaponSets(members, size))
                {
                    if (set.Count == present.Count && set.All(present.Contains) || set.Any(o => !o.On && !o.Available)) continue;
                    float full = set.Count == 0 ? without : Worth(rest.Concat(set));
                    float value = PaidWorth(ctx, c.Target, est, set, full, without, out bool wasted);
                    if (wasted || best != null && value <= bestWorth + 1e-3f || best == null && value <= bestWorth - (spendsForNothing ? 0.01f : 0f)) continue;
                    best = set;
                    bestWorth = value;
                }
                if (best == null || !ArrowRules.WorthChanging(bestWorth - held, c.Value, spendsForNothing && best.All(o => o.Cost == 0 || !present.Contains(o)))) continue;
                chosen.ExceptWith(members);
                chosen.UnionWith(best);
                worth = Worth(chosen);
                gained += bestWorth - held;
            }
            var changes = usable.Where(o => chosen.Contains(o) != o.On).OrderBy(o => chosen.Contains(o) ? 1 : 0)
                                .Select(o => new KeyValuePair<ActivatableAbility, bool>(o.Toggle, chosen.Contains(o))).ToList();
            if (changes.Count == 0) return;
            c.Modes = c.Modes == null ? changes : c.Modes.Concat(changes).ToList();
            c.Value += gained;
            c.Label += " {" + string.Join(", ", changes.Select(m => $"{m.Key.Name} {(m.Value ? "on" : "off")}")) + $" {gained:+0.0;-0.0}" + "}";
        }

        /// <summary>None, each one alone, and pairs where the group holds two (a monk's style strikes at higher levels).</summary>
        private static IEnumerable<List<WeaponOption>> WeaponSets(List<WeaponOption> members, int size)
        {
            yield return new List<WeaponOption>();
            foreach (var one in members)
                if (one.Weight <= Math.Max(size, 1)) yield return new List<WeaponOption> { one };
            if (size < 2 || members.Count > 10) yield break;
            for (int i = 0; i < members.Count; i++)
                for (int k = i + 1; k < members.Count; k++)
                    if (members[i].Weight + members[k].Weight <= size) yield return new List<WeaponOption> { members[i], members[k] };
        }

        /// <summary>The worth of an attack with <paramref name="on"/>, less what its charges should be kept for.</summary>
        private static float PaidWorth(TacticalContext ctx, UnitEntityData target, WeaponAttackEstimate est, List<WeaponOption> on, float worth, float without,
                                       out bool wasted)
        {
            wasted = false;
            float share = 1f;
            foreach (var o in on)
            {
                if (o.Effect.OnlyFor != null)
                {
                    // A story item: for the creature it was made for, whatever its price.
                    if (!o.Effect.OnlyFor.Any(f => f != null && target.Descriptor.HasFact(f))) { wasted = true; return without; }
                    continue;
                }
                if (o.Cost <= 0 || ResourcesEndWithUnit(ctx.Unit)) continue;
                share = Math.Min(share, ArrowRules.Share(false, o.Restores, o.Left, o.Full, o.Cost * ChargesSpent(o.Spend, est), ctx.Difficulty, BossFight(ctx)));
            }
            if (share <= 0f) { wasted = true; return without; }
            return without + (worth - without) * share;
        }

        /// <summary>★ v1.0.6 (audit 13): a perfect strike is paid by the hit, its second form by the critical hit; an arrow by the shot.</summary>
        private static float ChargesSpent(ActivatableAbilityResourceLogic.ResourceSpendType spend, WeaponAttackEstimate est) =>
            ArrowRules.Charges(est.Attacks, CombatMath.LandedPerRound(est, false), CombatMath.LandedPerRound(est, true),
                spend == ActivatableAbilityResourceLogic.ResourceSpendType.AttackHit, spend == ActivatableAbilityResourceLogic.ResourceSpendType.AttackCrit);

        private static float WeaponStateWorth(TacticalContext ctx, Candidate c, WeaponAttackEstimate est, List<WeaponEffect> all, List<WeaponEffect> on, float control)
        {
            var quote = CombatMath.RepriceWeaponEffects(est, c.Target, c.FullAttack, all, on, c.ModeDelta);
            if (quote == null) return float.NaN;
            float later = CombatMath.OnMissHp(quote, c.Target), held = 0f;
            foreach (var e in all)
            {
                // The routine was read with the dice as they are now.
                if (e.SneakDice == 0) continue;
                bool gives = on.Contains(e), given = e.Source is Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff buff && ctx.Unit.Buffs.HasFact(buff);
                if (gives != given) later += (gives ? 1 : -1) * e.SneakDice * 3.5f * CombatMath.SneakHits(quote);
            }
            foreach (var e in on)
            {
                if (e.Triggers.Count > 0)
                {
                    var rider = WeaponRiderWorth(ctx, e, c.Target, quote, c.FullAttack);
                    later += rider.Damage;
                    held += rider.Control;
                }
                if (e.GuardedArmor > 0 && ctx.Unit.CombatState?.EngagedBy != null && ctx.Unit.CombatState.EngagedBy.Contains(c.Target))
                    held += DefenseValue(ctx, c.ModeAt ?? ctx.Unit.Position, e.GuardedArmor) / Math.Max(1, ctx.Unit.CombatState.EngagedBy.Count) * quote.FirstHitChance;
            }
            return (DamageValue(c.Target, quote.ExpectedDamage, quote.AnyHitChance, quote.EndsRegeneration, later, CombatMath.OnHitHp(quote, c.Target)) +
                    GrappleHold(c.Target, quote)) * c.ModeFactor + held * control;
        }

        /// <summary>A toggle hidden from the bar because a visible one opens it (ActivatableAbilityVariants: animal focus, charge
        /// choices): the player reaches it through that one.</summary>
        internal static bool IsShownChoice(UnitEntityData unit, ActivatableAbility toggle)
        {
            foreach (var t in unit.ActivatableAbilities.Enumerable)
            {
                if (t?.Blueprint == null || t.Blueprint.HiddenInUI) continue;
                var variants = t.Blueprint.GetComponent<Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbilityVariants>();
                if (variants != null && variants.GetConversions(unit.Descriptor).Contains(toggle)) return true;
            }
            return false;
        }
    }
}
