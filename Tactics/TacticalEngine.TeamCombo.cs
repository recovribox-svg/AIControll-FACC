// ★ v0.9.0 M4.4: team plays (rules in TeamComboRules).
//
// Save setup: a save penalty is worth what it adds to a partner caster's save spells against the enemy. Each party
// member's save spells are read once per fight from its spellbooks, each with the game's own DC (AbilityData.
// CalculateParams: RuleCalculateAbilityParams with Spell Focus and every other DC feat or bonus), sorted highest first
// per save. ★ M4 follow-up: each decision then takes, per save, the best of them the partner can still cast
// (Spellbook.GetAvailableForCastSpellCount: a prepared copy left, or a spontaneous slot of its level) while it may cast
// at all; a partner with no castable save spell left adds nothing.
// ★ m4b review (limit): metamagic copies (Spellbook.GetAllCustomSpells) are read too, each at its raised level and DC - a
// prepared caster's copies sit in higher slots, so their plain spell's count missed them - and a Persistent copy is priced
// with the enemy's two saves.
// Ground control overlap: the party's live control areas are listed once per decision, and only when a ground-control
// spell is scored.
using System;
using System.Collections.Generic;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using UnityEngine;
using CompanionAI_Pathfinder.Analysis;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>A party caster's save spells for Fortitude, Reflex and Will, each list by native DC, highest first.</summary>
        private sealed class SaveCaster
        {
            internal readonly List<SaveSpell>[] Spells = new List<SaveSpell>[4];
        }

        private readonly struct SaveSpell
        {
            internal readonly Spellbook Book;
            internal readonly AbilityData Spell;
            internal readonly int Dc;
            internal readonly bool Persistent;
            internal SaveSpell(Spellbook book, AbilityData spell, int dc, bool persistent)
            { Book = book; Spell = spell; Dc = dc; Persistent = persistent; }
        }

        /// <summary>A partner's castable save DCs this decision, by save: the best, and the best of its Persistent copies.</summary>
        internal sealed class PartnerDcs
        {
            internal readonly int[] Best = new int[4], Persistent = new int[4];
        }

        /// <summary>A spellbook's known spells and its metamagic copies.</summary>
        private static IEnumerable<AbilityData> SpellsAndCopies(Spellbook book)
        {
            foreach (var spell in book.GetAllKnownSpells()) yield return spell;
            foreach (var spell in book.GetAllCustomSpells()) yield return spell;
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
                    foreach (var spell in SpellsAndCopies(book))
                    {
                        if (spell?.Blueprint == null) continue;
                        int level = book.GetSpellLevel(spell);
                        if (level < 1 || level > max) continue;
                        var profile = AbilityProfile.Get(spell);
                        if (profile == null || profile.Save == SavingThrowType.Unknown || !(profile.HarmfulEffects || profile.DealsDamage)) continue;
                        int slot = (int)profile.Save;
                        if (slot < 1 || slot >= caster.Spells.Length) continue;
                        int dc;
                        try { dc = spell.CalculateParams()?.DC ?? 0; }
                        catch { dc = 0; }
                        if (dc <= 0) continue;
                        bool persistent = spell.MetamagicData?.Has(Metamagic.Persistent) == true;
                        (caster.Spells[slot] ??= new List<SaveSpell>()).Add(new SaveSpell(book, spell, dc, persistent));
                    }
                }
                foreach (var list in caster.Spells)
                    list?.Sort((a, b) => b.Dc.CompareTo(a.Dc));
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Combo] {ally.CharacterName}: spellbook read failed: {ex.Message}");
            }
            s_SaveCasters[ally.UniqueId] = caster;
            return caster;
        }

        /// <summary>
        /// ★ M4 follow-up: the partner's best save-spell DC per save it can cast now (0: none), read once per decision. A
        /// partner that may not cast (UnitState.CanCast, SpellcastingForbidden) has none.
        /// </summary>
        private static PartnerDcs CastableSaveDcs(TacticalContext ctx, UnitEntityData ally)
        {
            ctx.PartnerSaveDcs ??= new Dictionary<UnitEntityData, PartnerDcs>();
            if (ctx.PartnerSaveDcs.TryGetValue(ally, out var dcs)) return dcs;
            dcs = new PartnerDcs();
            try
            {
                var state = ally.Descriptor.State;
                if (state.CanCast && !state.HasCondition(UnitCondition.SpellcastingForbidden))
                {
                    var caster = SaveCasterOf(ally);
                    for (int s = 1; s < caster.Spells.Length; s++)
                    {
                        var list = caster.Spells[s];
                        if (list == null) continue;
                        foreach (var spell in list)
                        {
                            if (dcs.Best[s] > 0 && (dcs.Persistent[s] > 0 || !spell.Persistent)) continue;
                            if (spell.Book.GetAvailableForCastSpellCount(spell.Spell) == 0) continue;
                            if (dcs.Best[s] == 0) dcs.Best[s] = spell.Dc;
                            if (spell.Persistent && dcs.Persistent[s] == 0) dcs.Persistent[s] = spell.Dc;
                            if (dcs.Persistent[s] > 0) break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Combo] {ally.CharacterName}: castable save spells: {ex.Message}");
            }
            ctx.PartnerSaveDcs[ally] = dcs;
            return dcs;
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
                var dcs = CastableSaveDcs(ctx, ally);
                for (int s = 1; s < dcs.Best.Length; s++)
                {
                    if (dcs.Best[s] <= 0) continue;
                    int save = SaveOf(enemy, (SavingThrowType)s);
                    if (save == int.MaxValue) continue;
                    float bonus = Math.Max(TeamComboRules.SaveSetupBonus(debuffShare, savePenalty, dcs.Best[s], save),
                                           TeamComboRules.SaveSetupBonus(debuffShare, savePenalty, dcs.Persistent[s], save, persistent: true));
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
