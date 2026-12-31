// ★ v0.3.19 (test7): marks whose effect lives on the caster's side, not in the mark - the Ring of Foe Focus ("Ring of the
// Mad Duelist" in the game; RingOfFoeFocusAbility / Buff / Feature): a free action puts RingOfFoeFocusBuff on one enemy
// (UniqueBuff: one enemy at a time, the old mark goes when a new one is placed), and the wearer's feature gives +2 AC
// against that enemy's attacks (ACBonusAgainstBuffOwner) and +2 on saves against its effects
// (SavingThrowBonusAgainstFactMultiple). The buff itself carries no effect, so the AI took it for a generic mark: Camellia
// marked a far goblin archer and a Zombie in one turn and attacked neither (0.3.19-test6 logs).
//
// Valued by what the caster's own components give against that enemy: the share of the enemy's threat that reaches the
// caster (IncomingParts, the engine's incoming-damage model) times the hits +AC turns away (5 % of the d20 per point,
// relative to an average 55 % hit chance) and the saves +X wins, for the rounds it lasts. A unique mark moved from
// another enemy loses what it gave there.
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        private static float OwnAttackMarkWorth(TacticalContext ctx, AbilityData ability, AbilityProfile.OwnAttackMark mark,
                                                 UnitEntityData target, float rounds)
        {
            if (target == null || CombatMath.IsDisabled(target)) return 0f;
            try
            {
                // A unique mark can remove another copy that still pays off, including marks placed by hand.
                // ★ v0.9.0 M4.3: the holder is found once per decision (OwnMarkHolder), so a large fight is no longer
                // outside the quote - Smite Evil was worth 0 with more than eight enemies.
                // ★ v1.0.3 (issue 2): a mark that spends something stays until its holder is out of the fight; a free one (Quarry
                // as a free action, Studied Target) may follow the caster to another enemy, clearly better and settled.
                UnitEntityData holder = null;
                if (mark.Unique)
                {
                    holder = OwnMarkHolder(ctx, mark.Buff);
                    if (holder == target) return 0f;
                    if (holder != null && !CostsNothing(ability)) return 0f;
                }

                var wrapper = new Kingmaker.Utility.TargetWrapper(target);
                var source = CombatMath.CreateContext(ability, wrapper);
                var buffContext = new Kingmaker.UnitLogic.Mechanics.MechanicsContext(ctx.Unit, target.Descriptor,
                    mark.Buff, source, wrapper);
                buffContext.RecalculateRanks();

                int Read(Kingmaker.UnitLogic.Mechanics.ContextValue value)
                {
                    if (value == null) return 0;
                    if (value.ValueType == Kingmaker.UnitLogic.Mechanics.ContextValueType.Simple ||
                        value.ValueType == Kingmaker.UnitLogic.Mechanics.ContextValueType.Rank)
                        return Math.Max(0, value.Calculate(buffContext));
                    if (value.ValueType != Kingmaker.UnitLogic.Mechanics.ContextValueType.Shared) return 0;
                    var shared = mark.SharedValues.LastOrDefault(v => v.ValueType == value.ValueShared);
                    if (shared != null)
                        return Math.Max(0, (int)(CombatMath.EvaluateDice(shared.Value, buffContext, 0) * shared.Modifier));
                    if (source == null) return 0;
                    AbilityProfile.SharedValueRange(ability, source, value.ValueShared, out int minimum, out _, out _);
                    return Math.Max(0, minimum);
                }

                int attack = Read(mark.Attack?.Value) + mark.FixedAttack, damage = Read(mark.Damage?.Value) + mark.FixedDamage;
                foreach (var more in mark.MoreAttack) attack += Read(more);
                foreach (var more in mark.MoreDamage) damage += Read(more);
                Kingmaker.Enums.WeaponRangeType? onlyRange = mark.Attack?.CheckRangeType == true
                    ? mark.Attack.RangeType : (Kingmaker.Enums.WeaponRangeType?)null;
                bool full = ctx.CanFullAttack;
                attack += CasterAttackBonusAgainst(ctx.Unit, mark.Buff);
                float GainOn(UnitEntityData enemy) => CombatMath.AttackMarkGain(ctx.Unit, enemy, full, attack, damage,
                    mark.BypassesReduction, onlyRange, mark.AutoConfirms);
                float gain = mark.ForParty ? PartyMarkGain(ctx, mark, target, attack, damage, onlyRange, Read(mark.Guard?.Value)) : GainOn(target);
                if (holder != null && mark.ForParty)
                    gain = 0f;   // one at a time: it stays until its holder is out of the fight
                else if (holder != null)
                    gain = ControlHoldRules.MarkMoveGain(true, gain, GainOn(holder), RoundsSinceMarked(ctx, ability, holder));
                // ★ v1.0.3 review5: armour class of the caster's half: more against the marked enemy, less against all others.
                if (mark.CasterGuard > 0 && holder == null) gain += GuardPerRound(ctx, target, new CasterSideMark { ArmorClass = mark.CasterGuard });
                if (mark.OpenToOthers > 0 && gain > 0f)
                {
                    var open = new CasterSideMark { ArmorClass = mark.OpenToOthers };
                    foreach (var other in ctx.Enemies)
                        if (other != null && other != target && !CombatMath.IsDisabled(other)) gain -= GuardPerRound(ctx, other, open);
                    gain = Math.Max(0f, gain);
                }
                if (mark.Reveals != null && ctx.Unit.IsEnemy(target) && AbilityProfile.Get(ability).BuffAppliesTo(mark.Reveals, ability, target) != EffectApplies.No)
                    gain += RevealCombatGain(ctx, target);
                // Standard marks spend this turn's attack. The engine still compares the remaining value with the
                // main action, and uses its existing same-target coupling for all own-attack marks.
                if (SlotOf(ability) == ActionSlot.Standard) rounds -= 1f;
                return gain * Math.Max(0f, rounds);
            }
            catch { return 0f; }
        }

        /// <summary>
        /// ★ v1.0.3 (mods): a round of a mark the party shares. An ally that attacks the marked enemy gains in full; one busy
        /// with another enemy counts a third, for the chance that it turns to this one. The guard is the enemy's weapon attacks
        /// turned away: 5 % of the d20 a point, against the share of its attacks that hit now.
        /// </summary>
        private static float PartyMarkGain(TacticalContext ctx, AbilityProfile.OwnAttackMark mark, UnitEntityData target, int attack, int damage,
                                           Kingmaker.Enums.WeaponRangeType? onlyRange, int guard)
        {
            float gain = 0f;
            if (attack > 0 || damage > 0 || mark.BypassesReduction)
                foreach (var ally in ctx.Allies)
                {
                    if (ally == null || ally.GroupId != ctx.Unit.GroupId || CombatMath.IsDisabled(ally) || ally == ctx.Unit && !mark.ForCaster) continue;
                    var off = OffenceOf(ctx, ally);
                    if (off?.Enemy == null || !(off.DamagePerRound > 0f)) continue;
                    float share = off.Enemy == target ? 1f : 0.33f;
                    if (off.Caster) share *= 0.5f;
                    // ★ v1.0.6 (audit 7): against the marked enemy, not the one the ally is busy with: its armour and its reduction count.
                    gain += share * CombatMath.AttackMarkGain(ally, target, true, attack, damage, mark.BypassesReduction, onlyRange);
                }
            if (guard > 0 && mark.Guard?.CheckCasterFriend != true)
                gain += GuardPerRound(ctx, target, new CasterSideMark { ArmorClass = guard });
            else if (guard > 0)
            {
                float threat = EnemyThreat.WeaponThreatOnParty(target, out float pass);
                if (threat > 0f && pass > 0f) gain += threat * Math.Min(1f, guard * 0.05f / Math.Max(0.05f, pass));
            }
            return gain;
        }

        /// <summary>
        /// ★ v1.0.3 (issue 2): the attack bonus the caster's own facts give it against an enemy carrying its <paramref name="mark"/>
        /// (AttackBonusConditional on ContextConditionHasBuffFromCaster: the Quarry features' +2 and more).
        /// </summary>
        private static int CasterAttackBonusAgainst(UnitEntityData caster, BlueprintBuff mark)
        {
            int best = 0;
            try
            {
                foreach (var fact in caster.Facts.List)
                {
                    if (fact?.Blueprint?.ComponentsArray == null || !fact.Active) continue;
                    foreach (var component in fact.Blueprint.ComponentsArray)
                    {
                        if (!(component is Kingmaker.Designers.Mechanics.Facts.AttackBonusConditional bonus) || bonus.Conditions?.Conditions == null ||
                            bonus.Conditions.Conditions.Length != 1 ||
                            !(bonus.Conditions.Conditions[0] is Kingmaker.UnitLogic.Mechanics.Conditions.ContextConditionHasBuffFromCaster has) ||
                            has.Not || has.Buff != mark || fact.MaybeContext == null) continue;
                        best = Math.Max(best, bonus.Bonus?.Calculate(fact.MaybeContext) ?? 0);   // one Insight bonus: the best
                    }
                }
            }
            catch { }
            return Math.Max(0, best);
        }

        /// <summary>
        /// ★ v0.9.0 M4.3: the able enemy that carries this caster's copy of a unique mark, read once per decision (null: none).
        /// </summary>
        private static UnitEntityData OwnMarkHolder(TacticalContext ctx, BlueprintBuff buff)
        {
            if (ctx.OwnMarkHolders == null) ctx.OwnMarkHolders = new Dictionary<BlueprintBuff, UnitEntityData>();
            if (ctx.OwnMarkHolders.TryGetValue(buff, out var holder)) return holder;
            holder = null;
            foreach (var enemy in ctx.Enemies)
            {
                if (enemy == null || CombatMath.IsDisabled(enemy)) continue;
                foreach (var b in enemy.Buffs.Enumerable)
                    if (b.Blueprint == buff && b.Context?.MaybeCaster == ctx.Unit) { holder = enemy; break; }
                if (holder != null) break;
            }
            ctx.OwnMarkHolders[buff] = holder;
            return holder;
        }

        /// <summary>What a mark gives its caster against the marked enemy, read from the caster's own facts.</summary>
        internal sealed class CasterSideMark
        {
            public int ArmorClass;
            public int Saves;
            public bool Unique;
            public bool Any => ArmorClass > 0 || Saves > 0;
        }

        private static readonly Dictionary<string, KeyValuePair<int, CasterSideMark>> CasterMarks =
            new Dictionary<string, KeyValuePair<int, CasterSideMark>>();

        internal static CasterSideMark CasterMarkOf(UnitEntityData caster, BlueprintBuff buff)
        {
            if (caster == null || buff == null) return new CasterSideMark();
            string key = $"{caster.UniqueId}|{buff.AssetGuid}";
            int frame = Time.frameCount;
            if (CasterMarks.TryGetValue(key, out var cached) && cached.Key == frame) return cached.Value;
            var mark = new CasterSideMark();
            try
            {
                mark.Unique = Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<Kingmaker.UnitLogic.FactLogic.UniqueBuff>(buff) != null;
                foreach (var fact in caster.Facts.List)
                {
                    if (fact?.Blueprint?.ComponentsArray == null || !fact.Active) continue;
                    foreach (var component in fact.Blueprint.ComponentsArray)
                    {
                        if (component is Kingmaker.Designers.Mechanics.Facts.ACBonusAgainstBuffOwner ac && ac.CheckedBuff == buff && ac.Bonus > 0)
                            mark.ArmorClass += ac.Bonus;
                        else if (component is Kingmaker.Designers.Mechanics.Facts.SavingThrowBonusAgainstFactMultiple saves &&
                                 saves.Value > 0 && saves.Facts.Contains(buff))
                            mark.Saves += saves.Value;
                    }
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Tactics] caster-side mark {buff.name}: {ex.Message}");
            }
            if (CasterMarks.Count > 128) CasterMarks.Clear();
            CasterMarks[key] = new KeyValuePair<int, CasterSideMark>(frame, mark);
            return mark;
        }

        /// <summary>Per round, what <paramref name="mark"/> on <paramref name="enemy"/> saves the caster.</summary>
        /// <remarks>★ v0.3.19 (test9): the enemy's share of what actually comes at the caster (IncomingDamage: the predicted
        /// threat, or what hit it these last rounds when more), not the party-wide danger scale alone. Camellia lost a fifth
        /// of her HP a round to the Cultist Champion while the fight's scale was x0.40 and the ring stayed unused.</remarks>
        private static float GuardPerRound(TacticalContext ctx, UnitEntityData enemy, CasterSideMark mark)
        {
            var parts = IncomingParts(ctx, ctx.Unit, ctx.Unit.Position);
            var part = parts.FirstOrDefault(p => p.Key == enemy);
            if (part.Key == null) return 0f;
            float raw = parts.Sum(p => p.Value);
            if (raw <= 0f) return 0f;
            float fromEnemy = IncomingEnemyDamage(ctx, ctx.Unit, ctx.Unit.Position) * part.Value / raw;
            return fromEnemy * (mark.ArmorClass * 0.05f / 0.55f + mark.Saves * 0.05f * 0.5f);
        }

        /// <summary>
        /// The value of placing a caster-side mark on <paramref name="target"/>, or -1 when <paramref name="profile"/>'s mark
        /// is not one (the generic mark rules apply then). 0 with <paramref name="why"/> when it gives nothing now.
        /// </summary>
        private static float CasterSideMarkValue(TacticalContext ctx, AbilityData ability, AbilityProfile profile, UnitEntityData target,
                                                 out string why)
        {
            why = null;
            var unit = ctx.Unit;
            BlueprintBuff buff = null;
            CasterSideMark mark = null;
            foreach (var b in profile.TargetBuffs)
            {
                var m = CasterMarkOf(unit, b);
                if (m.Any) { buff = b; mark = m; break; }
            }
            if (mark == null) return -1f;

            bool OursOn(UnitEntityData e) => e.Buffs.Enumerable.Any(x => x.Blueprint == buff && x.Context?.MaybeCaster == unit);
            if (OursOn(target)) { why = "already marked"; return 0f; }

            float rounds = ValueModel.Horizon(ctx.ExpectedRounds, 3f);
            float perRound = GuardPerRound(ctx, target, mark);
            float gain = perRound * rounds;
            // ★ v0.3.19 (test9): the guard's worth per target; ★ (release) at verbose level - the ring is chosen as it
            // should be since test10, and the candidate's value is in the decision line.
            Main.Verbose($"[Tactics] {unit.CharacterName}: {ability.Name} on {target.CharacterName} guards ~{perRound:F1} a round " +
                         $"(AC +{mark.ArmorClass}, saves +{mark.Saves}) for {rounds:F1} rounds");
            if (mark.Unique)
            {
                var current = ctx.Enemies.FirstOrDefault(e => e != target && OursOn(e));
                // ★ v0.3.19 (test9, review): with the free-action bar at 1 the mark could hop between two enemies as they
                // move (every half second in real time). Moved at most once a round, and only for a clearly better one.
                if (current != null && CombatMemory.LastCastRound(unit, ability, current) == ctx.Round)
                {
                    why = "the mark was placed this round";
                    return 0f;
                }
                if (current != null) gain -= GuardPerRound(ctx, current, mark) * rounds * 1.25f;
                if (gain <= 0f) { why = current != null ? $"{current.CharacterName} is the better mark" : "it does not threaten the caster"; return 0f; }
            }
            if (gain <= 0f) why = "it does not threaten the caster";
            return Math.Max(0f, gain);
        }
    }
}
