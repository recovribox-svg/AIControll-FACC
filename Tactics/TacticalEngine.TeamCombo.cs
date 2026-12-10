// ★ v0.9.0 M4.4: team plays (rules in TeamComboRules).
//
// Save setup: a save penalty is worth what it adds to a partner caster's save spells against the enemy. Each party
// member's best save-spell DC per save is read once per fight from its spellbooks (10 + the spell's level in the book +
// the casting stat's bonus; feats that raise a DC are left out, so it errs low); the decision then only compares numbers.
// Ground control overlap: the party's live control areas are listed once per decision, and only when a ground-control
// spell is scored.
using System;
using System.Collections.Generic;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using UnityEngine;
using CompanionAI_Pathfinder.Analysis;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>A party caster's best save-spell DC for Fortitude, Reflex and Will (0: none).</summary>
        private sealed class SaveCaster
        {
            internal readonly int[] Dc = new int[4];
        }

        private static readonly Dictionary<string, SaveCaster> s_SaveCasters = new Dictionary<string, SaveCaster>();
        private static int s_SaveCastersFight = -1;

        private static SaveCaster SaveCasterOf(UnitEntityData ally)
        {
            if (s_SaveCastersFight != CombatMemory.Fight)
            {
                s_SaveCasters.Clear();
                s_SaveCastersFight = CombatMemory.Fight;
            }
            if (s_SaveCasters.TryGetValue(ally.UniqueId, out var known)) return known;
            var caster = new SaveCaster();
            try
            {
                foreach (var book in ally.Descriptor.Spellbooks)
                {
                    if (book?.Blueprint == null || book.CasterLevel <= 0) continue;
                    int max = book.MaxSpellLevel;
                    if (max < 1) continue;
                    int stat = 0;
                    var value = ally.Stats.GetStat(book.Blueprint.CastingAttribute);
                    if (value != null) stat = (value.ModifiedValue - 10) / 2;
                    foreach (var spell in book.GetAllKnownSpells())
                    {
                        if (spell?.Blueprint == null) continue;
                        int level = book.GetSpellLevel(spell);
                        if (level < 1 || level > max) continue;
                        var profile = AbilityProfile.Get(spell);
                        if (profile == null || profile.Save == SavingThrowType.Unknown || !(profile.HarmfulEffects || profile.DealsDamage)) continue;
                        int slot = (int)profile.Save;
                        if (slot < 0 || slot >= caster.Dc.Length) continue;
                        caster.Dc[slot] = Math.Max(caster.Dc[slot], 10 + level + stat);
                    }
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Combo] {ally.CharacterName}: spellbook read failed: {ex.Message}");
            }
            s_SaveCasters[ally.UniqueId] = caster;
            return caster;
        }

        private static int SaveOf(UnitEntityData enemy, SavingThrowType save)
        {
            try
            {
                switch (save)
                {
                    case SavingThrowType.Fortitude: return enemy.Stats.SaveFortitude.ModifiedValue;
                    case SavingThrowType.Reflex: return enemy.Stats.SaveReflex.ModifiedValue;
                    case SavingThrowType.Will: return enemy.Stats.SaveWill.ModifiedValue;
                }
            }
            catch { }
            return int.MaxValue;
        }

        /// <summary>
        /// What a save penalty of <paramref name="savePenalty"/> on <paramref name="enemy"/> adds to the debuff's share for
        /// the best partner: another party member able to act, not turned, whose save spells land more often with it.
        /// </summary>
        private static float SaveSetupBonus(TacticalContext ctx, UnitEntityData enemy, float debuffShare, float savePenalty,
                                            out UnitEntityData partner)
        {
            partner = null;
            if (!(debuffShare > 0f) || !(savePenalty >= 1f)) return 0f;
            float best = 0f;
            foreach (var ally in ctx.Allies)
            {
                if (ally == ctx.Unit || ally == null || CombatMath.IsDisabled(ally) || ctx.TurnedAllies.Contains(ally)) continue;
                var caster = SaveCasterOf(ally);
                for (int s = 1; s < caster.Dc.Length; s++)
                {
                    if (caster.Dc[s] <= 0) continue;
                    int save = SaveOf(enemy, (SavingThrowType)s);
                    if (save == int.MaxValue) continue;
                    float bonus = TeamComboRules.SaveSetupBonus(debuffShare, savePenalty, caster.Dc[s], save);
                    if (bonus > best) { best = bonus; partner = ally; }
                }
            }
            return best;
        }

        /// <summary>A live control area of the party's, by the ability that put it down.</summary>
        internal readonly struct PartyControlArea
        {
            internal readonly Kingmaker.EntitySystem.Entities.AreaEffectEntityData Area;
            internal readonly AbilityProfile Source;
            internal PartyControlArea(Kingmaker.EntitySystem.Entities.AreaEffectEntityData area, AbilityProfile source) { Area = area; Source = source; }
        }

        /// <summary>
        /// A ground-control spell: it puts down an area that holds enemies (a control or a pit). Its damage, if any (a pit's
        /// fall, Spike Growth), is scored apart: the overlap factor touches only the control share.
        /// </summary>
        private static bool IsGroundControl(AbilityProfile profile) =>
            profile != null && profile.IsAoE && (profile.ControlStrength != ControlStrength.None || profile.Pit != null) &&
            System.Linq.Enumerable.Any(profile.SpawnedAreas);

        private static List<PartyControlArea> PartyControlAreas(TacticalContext ctx)
        {
            if (ctx.PartyControlAreas != null) return ctx.PartyControlAreas;
            var list = new List<PartyControlArea>();
            try
            {
                var areas = Game.Instance?.State?.AreaEffects;
                if (areas != null)
                    foreach (var area in areas)
                    {
                        if (area == null || area.IsEnded) continue;
                        var owner = area.Context?.MaybeCaster;
                        if (owner == null || owner.IsEnemy(ctx.Unit)) continue;
                        var source = area.Context?.SourceAbility;
                        var profile = source == null ? null : AbilityProfile.Get(source);
                        if (!IsGroundControl(profile)) continue;
                        list.Add(new PartyControlArea(area, profile));
                    }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Combo] control areas: {ex.Message}");
            }
            ctx.PartyControlAreas = list;
            return list;
        }

        /// <summary>
        /// <paramref name="enemy"/> stands in another of the party's live control areas that holds it the same way as
        /// <paramref name="profile"/> would (its own copies are handled by AbilityProfile.InOwnSideArea).
        /// </summary>
        private static bool HeldByOtherPartyArea(TacticalContext ctx, AbilityProfile profile, UnitEntityData enemy)
        {
            foreach (var held in PartyControlAreas(ctx))
            {
                var other = held.Source;
                if (other == profile || other.Blueprint == profile.Blueprint) continue;
                if (!TeamComboRules.SameHold((int)profile.Control, (int)other.Control, profile.Pit != null, other.Pit != null,
                                             (int)CCType.AllCC))
                    continue;
                try
                {
                    foreach (var inside in held.Area.InGameUnitsInside)
                        if (inside == enemy) return true;
                    // A fresh area may not have registered the units inside it yet: also by distance.
                    if (other.AoERadius > 0f && Vector3.Distance(held.Area.Position, enemy.Position) <= other.AoERadius + enemy.Corpulence)
                        return true;
                }
                catch { }
            }
            return false;
        }
    }
}
