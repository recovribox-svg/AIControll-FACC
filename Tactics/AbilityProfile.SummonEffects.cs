using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.Designers.Mechanics.Buffs;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.ElementsSystem;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Buffs.Components;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Components;

namespace CompanionAI_Pathfinder.Tactics
{
    public sealed partial class AbilityProfile
    {
        internal BlueprintBuff WorstOfTwoAttacks { get; private set; }
        internal BlueprintBuff RedirectCarrier { get; private set; }
        internal BlueprintBuff RedirectControl { get; private set; }
        internal float RedirectChance { get; private set; }

        internal BlueprintAbility DelayedControlBurst { get; private set; }
        /// <summary>★ v0.9.0 M4.3: the buff on the caster whose end casts <see cref="DelayedControlBurst"/> (Unholy Nimbus's
        /// glow); a second cast while it lasts does nothing (its stacking is Ignore).</summary>
        internal BlueprintBuff DelayedBurstCarrier { get; private set; }
        internal OwnAttackMark AttackMark { get; private set; }
        internal bool StatDamageCarrier { get; private set; }

        internal sealed class OwnAttackMark
        {
            internal BlueprintBuff Buff;
            internal AttackBonusAgainstTarget Attack;
            internal DamageBonusAgainstTarget Damage;
            internal bool BypassesReduction;
            /// <summary>★ v1.0.3 (issue 2): its caster's critical threats on the marked enemy confirm by themselves
            /// (TargetCritAutoconfirmFromCaster: the Slayer's and Ranger's Quarry).</summary>
            internal bool AutoConfirms;
            internal bool Unique;
            /// <summary>★ v1.0.3 (mods): it works for the caster's party (CheckCasterFriend; the caster only when the component
            /// says so too), and what it adds to the party's armour class against the marked enemy (ACBonusAgainstTarget).</summary>
            internal bool ForParty, ForCaster = true;
            internal ACBonusAgainstTarget Guard;
            internal ContextCalculateSharedValue[] SharedValues;
            /// <summary>★ v1.0.3 review5 (audit): bonuses a buff on the caster gives against the marked enemy only (Cavalier's
            /// Challenge, the Knowledge blessing: Attack/Damage/ACBonusAgainstFactOwner naming the mark).</summary>
            internal readonly List<ContextValue> MoreAttack = new List<ContextValue>(), MoreDamage = new List<ContextValue>();
            internal int FixedAttack, FixedDamage;
            /// <summary>Its armour class against the marked enemy, and what it loses against all others (Challenge: 2).</summary>
            internal int CasterGuard, OpenToOthers;
            /// <summary>The mark also takes the enemy's concealment away (Judge's Greater Sentence).</summary>
            internal BlueprintBuff Reveals;
        }

        private static readonly FieldInfo RandomBranches = HarmonyLib.AccessTools.Field(typeof(ContextActionRandomize), "m_Actions");
        private static readonly FieldInfo BranchAction = HarmonyLib.AccessTools.Field(RandomBranches?.FieldType.GetElementType(), "Action");
        private static readonly FieldInfo BranchWeight = HarmonyLib.AccessTools.Field(RandomBranches?.FieldType.GetElementType(), "Weight");

        /// <summary>★ v1.0.4: the branches of a random choice, each with its share.</summary>
        internal static List<KeyValuePair<ActionList, float>> RandomBranchesOf(ContextActionRandomize random)
        {
            var read = new List<KeyValuePair<ActionList, float>>();
            if (!(RandomBranches?.GetValue(random) is Array branches) || BranchAction == null || BranchWeight == null) return read;
            float total = 0f;
            foreach (var branch in branches)
                if (branch != null && BranchWeight.GetValue(branch) is int weight && weight > 0)
                {
                    read.Add(new KeyValuePair<ActionList, float>(BranchAction.GetValue(branch) as ActionList, weight));
                    total += weight;
                }
            // ★ v1.0.6: no branch has a weight: the game picks one of them evenly (ContextActionRandomize.RunAction).
            if (read.Count == 0)
                foreach (var branch in branches)
                    if (branch != null)
                    {
                        read.Add(new KeyValuePair<ActionList, float>(BranchAction.GetValue(branch) as ActionList, 1f));
                        total += 1f;
                    }
            for (int i = 0; i < read.Count; i++) read[i] = new KeyValuePair<ActionList, float>(read[i].Key, read[i].Value / total);
            return read;
        }

        private static bool NoActions(ActionList list) => list?.Actions == null || list.Actions.All(a => a == null);

        private void ReadSummonDebuffs()
        {
            if (Fusion != null) return;
            StatDamageCarrier = TargetBuffs.Count > 0 && TargetBuffs.Any(CombatMath.HasPoisonStatDamage);
            if (TargetBuffs.Count == 0 || RemovesAnything && !RemovesOnlyOwnMarks() || Summons || Enchants || !CasterBuffs.All(IsBareMarker) || DealsDamage || Heals.Count != 0 ||
                Maneuvers.Count != 0) return;
            var buff = TargetBuffs[0];
            // ★ v0.9.0 M4.3: one buff, possibly from several branches - Smite Evil applies SmiteEvilBuff from its Holy
            // Devotee's Wrath branch (not Good) and its ordinary one (Evil, not an ally); each target's branch is still read
            // by BuffAppliesTo. Two different buffs are not one mark.
            // ★ v1.0.3 review5: apart from the mark's other half: the same bonuses for the caster's friends (Freebooter's Bane)
            // or the loss of concealment (Judge's Greater Sentence).
            BlueprintBuff friends = null, reveals = null;
            for (int i = 1; i < TargetBuffs.Count; i++)
            {
                var other = TargetBuffs[i];
                if (other == buff || other == friends || other == reveals || IsBareMarker(other)) continue;   // Dragon Smite's glow
                if (reveals == null && OnlyTakesConcealment(other)) reveals = other;
                else if (friends == null && SameMarkForFriends(buff, other)) friends = other;
                else return;
            }
            if (MarksForOwnAttacks)
            {
                if (TryReadOwnAttackMark(buff, out var mark))
                {
                    mark.ForParty = friends != null;
                    mark.Reveals = reveals;
                    AttackMark = mark;
                }
                return;
            }
            if (friends != null) return;
            if (TryReadPartyMark(buff, out var shared)) { shared.Reveals = reveals; AttackMark = shared; return; }
            if (reveals != null) return;
            if (ReadDelayedBurst(buff)) return;
            BlueprintComponent payload = null;
            foreach (var component in buff.ComponentsArray)
            {
                if (component == null || component is SpellDescriptorComponent || component is RemoveWhenCombatEnded) continue;
                if (payload != null) return;
                payload = component;
            }

            if (payload is ModifyD20 roll && (roll.Rule & RuleType.AttackRoll) != 0 &&
                !roll.TakeBest && !roll.Replace && roll.RollsAmount == 1 && !roll.WithChance &&
                !roll.RerollOnlyIfFailed && !roll.RerollOnlyIfSuccess && (int)roll.RollCondition == 0 &&
                !roll.DispellOnRerollFinished && !roll.DispellOn20 && !roll.AgainstAlignment && !roll.AddBonus &&
                !roll.AddSavingThrowBonus && NoActions(roll.ActionsToTriggerBeforeRoll) && NoActions(roll.ActionsToTrigger))
            {
                WorstOfTwoAttacks = buff;
                return;
            }

            if (!(payload is AddFactContextActions cycle) || buff.Frequency != DurationRate.Rounds ||
                buff.TickEachSecond || !NoActions(cycle.Activated) || !NoActions(cycle.Deactivated) || !NoActions(cycle.Dispose) ||
                cycle.NewRound?.Actions?.Length != 1 || !(cycle.NewRound.Actions[0] is ContextActionRandomize random) ||
                random.CalculateSeed || !(RandomBranches?.GetValue(random) is Array branches) || branches.Length != 2 ||
                BranchAction == null || BranchWeight == null) return;

            ContextActionApplyBuff redirect = null;
            int total = 0, hit = 0;
            foreach (var branch in branches)
            {
                if (branch == null || !(BranchWeight.GetValue(branch) is int weight) || weight < 0 || weight > 10000) return;
                total += weight;
                var actions = BranchAction.GetValue(branch) as ActionList;
                if (NoActions(actions)) continue;
                if (redirect != null || actions.Actions.Length != 1 || !(actions.Actions[0] is ContextActionApplyBuff apply) ||
                    apply.ToCaster || apply.Permanent || !apply.AsChild || apply.UseDurationSeconds || apply.SameDuration ||
                    apply.DurationValue?.Rate != DurationRate.Rounds || apply.DurationValue.DiceType != Kingmaker.RuleSystem.DiceType.Zero ||
                    apply.DurationValue.BonusValue?.ValueType != ContextValueType.Simple || apply.DurationValue.BonusValue.Value != 1 ||
                    apply.Buff == null) return;
                var effect = apply.Buff.GetComponent<BuffStatusCondition>();
                if (effect?.Condition != UnitCondition.AttackNearest || effect.SaveEachRound ||
                    apply.Buff.ComponentsArray.Any(c => c != null && c != effect && !(c is RemoveWhenCombatEnded))) return;
                redirect = apply;
                hit = weight;
            }
            if (redirect == null || total > 0 && hit == 0) return;
            RedirectCarrier = buff;
            RedirectControl = redirect.Buff;
            RedirectChance = total == 0 ? 0.5f : (float)hit / total;
        }

        private bool ReadDelayedBurst(BlueprintBuff buff)
        {
            if (Blueprint.Range != AbilityRange.Personal || IsAoE || BuffApplications.Count != 1 || !BuffsLastOneRound ||
                BuffApplications[0].Action.DurationValue?.Rate != DurationRate.Rounds) return false;
            AddFactContextActions callback = null;
            foreach (var component in buff.ComponentsArray)
            {
                if (component == null || component is ContextCalculateAbilityParams) continue;
                if (callback != null || !(component is AddFactContextActions action)) return false;
                callback = action;
            }
            if (callback == null || !NoActions(callback.Activated) || !NoActions(callback.NewRound) || !NoActions(callback.Dispose) ||
                callback.Deactivated?.Actions?.Length != 1 || !(callback.Deactivated.Actions[0] is ContextActionCastSpell cast) ||
                cast.CastByTarget || cast.OverrideDC || cast.OverrideSpellLevel || cast.OverrideSpellbook ||
                cast.Spell == null || cast.Spell == Blueprint || cast.Spell.Range != AbilityRange.Personal ||
                cast.Spell.GetComponent<Kingmaker.UnitLogic.Abilities.Components.AbilityTargetsAround>() == null) return false;

            var payload = Get(cast.Spell);
            if (payload?.HarmfulEffects != true || payload.ControlStrength == ControlStrength.None ||
                payload.HelpfulToAllies || payload.DealsDamage || payload.Heals.Count != 0) return false;
            DelayedControlBurst = cast.Spell;
            DelayedBurstCarrier = buff;
            return true;
        }

        /// <summary>A buff without an effect of its own, that only marks its bearer for something else (Quarry's note that the
        /// quarry is an evil outsider).</summary>
        private static bool IsBareMarker(BlueprintBuff buff)
        {
            if (buff?.ComponentsArray == null) return true;
            foreach (var component in buff.ComponentsArray)
                if (component != null && !(component is RemoveWhenCombatEnded) && !(component is UniqueBuff)) return false;
            return true;
        }

        /// <summary>
        /// ★ v1.0.3 (mods): a mark whose bonuses go to the caster's friends (Aura of Justice, Expanded Content's Aura of
        /// Absolution). All its bonuses must agree on whether the caster has them too.
        /// </summary>
        private bool TryReadPartyMark(BlueprintBuff buff, out OwnAttackMark mark)
        {
            mark = null;
            // ★ v1.0.3 review5: also on every enemy around the caster (Dragon Smite); each marked enemy is priced for itself.
            if (IsAoE ? !OnlyAroundEnemies : !Blueprint.CanTargetEnemies) return false;
            var read = new OwnAttackMark { Buff = buff, ForParty = true, ForCaster = false };
            bool any = false, first = true;
            foreach (var component in buff.ComponentsArray)
            {
                bool caster;
                switch (Analysis.StockComponents.Of(component))
                {
                    case AttackBonusAgainstTarget a when a.CheckCasterFriend && read.Attack == null: read.Attack = a; caster = a.CheckCaster; break;
                    case DamageBonusAgainstTarget d when d.CheckCasterFriend && read.Damage == null: read.Damage = d; caster = d.CheckCaster; break;
                    case ACBonusAgainstTarget g when g.CheckCasterFriend && read.Guard == null: read.Guard = g; caster = g.CheckCaster; break;
                    // Armour class for the caster alone (Expanded Content's Duels domain).
                    case ACBonusAgainstTarget own when own.CheckCaster && read.Guard == null: read.Guard = own; caster = true; break;
                    case IgnoreTargetDR r when r.CheckCasterFriend: read.BypassesReduction = true; caster = r.CheckCaster; break;
                    case AttackBonusAgainstTarget _:
                    case DamageBonusAgainstTarget _:
                    case ACBonusAgainstTarget _:
                    case IgnoreTargetDR _:
                        return false;
                    default:
                        continue;
                }
                if (!first && caster != read.ForCaster) return false;
                read.ForCaster = caster;
                first = false;
                any = true;
            }
            if (!any) return false;
            read.Unique = buff.GetComponent<UniqueBuff>() != null;
            read.SharedValues = buff.GetComponents<ContextCalculateSharedValue>().ToArray();
            mark = read;
            return true;
        }

        /// <summary>The bonus adds to any other. ★ v1.0.3 review6: also with a descriptor the game does not know: Tabletop Tweaks
        /// names an untyped bonus after what gives it (3126: from Charisma, on every smite), so only one copy of it counts.</summary>
        private static bool IsUntyped(Kingmaker.Enums.ModifierDescriptor descriptor) =>
            descriptor == Kingmaker.Enums.ModifierDescriptor.UntypedStackable ||
            !Enum.IsDefined(typeof(Kingmaker.Enums.ModifierDescriptor), descriptor);

        private bool TryReadOwnAttackMark(BlueprintBuff buff, out OwnAttackMark mark)
        {
            mark = null;
            if (IsAoE || !Blueprint.CanTargetEnemies) return false;
            AttackBonusAgainstTarget attack = null;
            DamageBonusAgainstTarget damage = null;
            bool bypass = false, confirms = false;
            foreach (var own in buff.ComponentsArray)
            {
                var component = Analysis.StockComponents.Of(own);
                if (component is AttackBonusAgainstTarget a)
                {
                    if (attack != null || !a.CheckCaster || a.CheckCasterFriend || !IsUntyped(a.Descriptor)) return false;
                    attack = a;
                }
                else if (component is DamageBonusAgainstTarget d)
                {
                    if (damage != null || !d.CheckCaster || d.CheckCasterFriend) return false;
                    damage = d;
                }
                else if (component is IgnoreTargetDR dr)
                {
                    if (!dr.CheckCaster || dr.CheckCasterFriend) return false;
                    bypass = true;
                }
                else if (component is TargetCritAutoconfirmFromCaster) confirms = true;
            }
            var self = CasterHalfOf(buff);
            if (attack == null && damage == null && !confirms && self == null) return false;
            mark = new OwnAttackMark
            {
                Buff = buff, Attack = attack, Damage = damage, BypassesReduction = bypass, AutoConfirms = confirms,
                Unique = buff.GetComponent<UniqueBuff>() != null,
                SharedValues = buff.GetComponents<ContextCalculateSharedValue>().ToArray()
            };
            if (self != null) ReadCasterHalf(mark, self);
            return true;
        }

        /// <summary>
        /// ★ v1.0.3 review5 (audit): the buff a mark puts on its caster when it starts, whose attack or damage bonus names the mark
        /// (Cavalier's Challenge and Knight's Challenge, the Knowledge blessing). Null for any other buff.
        /// </summary>
        internal static BlueprintBuff CasterHalfOf(BlueprintBuff mark)
        {
            var starts = mark?.GetComponent<AddFactContextActions>()?.Activated?.Actions;
            if (starts == null) return null;
            foreach (var action in starts)
                if (action is ContextActionApplyBuff apply && apply.ToCaster && apply.Buff?.ComponentsArray != null &&
                    apply.Buff.ComponentsArray.Any(c => c is DamageBonusAgainstFactOwner d && d.CheckedFact == mark ||
                                                        c is AttackBonusAgainstFactOwner a && !a.Not && a.CheckedFact == mark))
                    return apply.Buff;
            return null;
        }

        private static void ReadCasterHalf(OwnAttackMark mark, BlueprintBuff self)
        {
            foreach (var component in self.ComponentsArray)
                switch (component)
                {
                    case DamageBonusAgainstFactOwner d when d.CheckedFact == mark.Buff:
                        mark.FixedDamage += d.DamageBonus;
                        if (d.Bonus != null) mark.MoreDamage.Add(d.Bonus);
                        break;
                    case AttackBonusAgainstFactOwner a when !a.Not && a.CheckedFact == mark.Buff:
                        mark.FixedAttack += a.AttackBonus;
                        if (a.Bonus != null) mark.MoreAttack.Add(a.Bonus);
                        break;
                    case ACBonusAgainstFactOwner g when g.CheckedFact == mark.Buff:
                        if (g.NoFact) mark.OpenToOthers += Math.Max(0, -g.Bonus);
                        else mark.CasterGuard += Math.Max(0, g.Bonus);
                        break;
                }
        }

        private static bool OnlyTakesConcealment(BlueprintBuff buff) =>
            buff?.ComponentsArray != null && buff.GetComponent<DoNotBenefitFromConcealment>() != null &&
            buff.ComponentsArray.All(c => c == null || c is DoNotBenefitFromConcealment || c is RemoveWhenCombatEnded);

        /// <summary>The second buff gives the caster's friends the attack and damage bonuses the first gives the caster.</summary>
        private static bool SameMarkForFriends(BlueprintBuff own, BlueprintBuff friends)
        {
            var a = Analysis.StockComponents.Get<AttackBonusAgainstTarget>(own);
            var b = Analysis.StockComponents.Get<AttackBonusAgainstTarget>(friends);
            var c = own.GetComponent<DamageBonusAgainstTarget>();
            var d = friends?.GetComponent<DamageBonusAgainstTarget>();
            return (a == null) == (b == null) && (c == null) == (d == null) && (a != null || c != null) &&
                   (a == null || a.CheckCaster && b.CheckCasterFriend && !b.CheckCaster && SameValue(a.Value, b.Value)) &&
                   (c == null || c.CheckCaster && d.CheckCasterFriend && !d.CheckCaster && SameValue(c.Value, d.Value));
        }

        private static bool SameValue(ContextValue a, ContextValue b) =>
            a != null && b != null && a.ValueType == b.ValueType && a.Value == b.Value && a.ValueRank == b.ValueRank && a.ValueShared == b.ValueShared;

        /// <summary>Knight's Challenge takes the caster's own ordinary Challenge off first: replacing a mark, not a cleanse.</summary>
        private bool RemovesOnlyOwnMarks() =>
            m_Removals.Count > 0 && m_Removals.All(r => r is ContextActionRemoveBuff gone && gone.OnlyFromCaster && CasterHalfOf(gone.Buff) != null);
    }
}
