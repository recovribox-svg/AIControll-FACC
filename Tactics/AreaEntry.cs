// ★ v1.0.3 review5 (author's brief on pits): who a lasting area lets in, by the game's own entry rules
// (AreaEffectEntityData.ShouldUnitBeInside, UpdateUnit, TryOvercomeSpellResistance). They are not the spell's own resistance rules:
//  - a flying creature is never inside an area with the Ground descriptor (every pit, Grease, Web, Entangle...). The Airborne
//    feature gives flight, and Incorporeal gives Airborne: shadows, ghosts, spectres, the Fallen;
//  - an area without spell resistance asks the descriptor immunities directly. A caster whose spells ignore resistance and
//    immunity (IgnoreSpellResistanceForSpells, Primal Magic Essence) passes the spell's check, never this one.
// Orvath's spells ignore resistance (Isekai), so his pits read as reaching a Corpulent Spectre and the Fallen: 14 pits were cast
// at them in the review4 log and none rolled a save.
using System;
using System.Collections.Generic;
using HarmonyLib;
using Kingmaker;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Abilities.Components.AreaEffects;
using Kingmaker.UnitLogic.Parts;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class AreaEntry
    {
        /// <summary>
        /// ★ v1.0.4 choices2: the game builds a shape for the area outside the crusade battles (AreaEffectView.InitShape). Without one
        /// it never holds anybody: CorrosionBombArea, the crusade rangers' traps, a few auras.
        /// </summary>
        public static bool CanHoldUnits(BlueprintAbilityAreaEffect area) =>
            area != null && (area.Shape == AreaEffectShape.Cylinder || area.Shape == AreaEffectShape.Wall || area.Shape == AreaEffectShape.AllArea);

        /// <summary>The game keeps a flying creature out of a ground area.</summary>
        internal static bool FliesOver(UnitEntityData unit, SpellDescriptor descriptor) =>
            (descriptor & SpellDescriptor.Ground) != 0 && (unit?.Descriptor?.State?.Features.Flying ?? false);

        /// <summary>The area <paramref name="ability"/> would leave behind takes <paramref name="unit"/> in.</summary>
        internal static bool Admits(UnitEntityData unit, AbilityData ability, BlueprintAbilityAreaEffect area)
        {
            if (unit == null || ability == null || area == null) return true;
            try
            {
                var context = CombatMath.SrContext(ability);
                var descriptor = (context?.SpellDescriptor ?? SpellDescriptor.None) | DescriptorOf(area);
                if (FliesOver(unit, descriptor)) return false;
                if (area.IgnoreSleepingUnits && unit.IsSleeping) return false;
                if (IgnoresBlueprint(unit, ability.Caster?.Unit, area)) return false;
                // ★ v1.0.6 (audit 14): a creature too large for the pit, or with wings, walks past one being cast as past one there.
                var pit = PitOf(area);
                if (pit != null && !PitTakes(pit, unit)) return false;
                if (area.SpellResistance || descriptor == SpellDescriptor.None || context == null) return true;
                var resistance = unit.Get<UnitPartSpellResistance>();
                return resistance == null || resistance.Immunities.Count == 0 || !resistance.IsImmune(context, spellDescriptorOnly: true);
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Area] {area.name}: entry of {unit.CharacterName} not read - {ex.Message}");
                return true;
            }
        }

        /// <summary>A live area can take <paramref name="unit"/> in (its side apart: the caller's question).</summary>
        internal static bool Admits(UnitEntityData unit, AreaEffectEntityData area)
        {
            var context = area?.Context;
            if (unit == null || context == null || area.Blueprint == null) return true;
            if (FliesOver(unit, context.SpellDescriptor)) return false;
            if (unit.Get<UnitPartAreaEffectIgnorance>()?.ShouldIgnoreAreaEffect(area) ?? false) return false;
            var pit = PitOf(area.Blueprint);
            if (pit != null && !PitTakes(pit, unit)) return false;
            if (area.Blueprint.SpellResistance || context.SpellDescriptor == SpellDescriptor.None) return true;
            var resistance = unit.Get<UnitPartSpellResistance>();
            return resistance == null || resistance.Immunities.Count == 0 || !resistance.IsImmune(context, spellDescriptorOnly: true);
        }

        /// <summary>
        /// The pit can hold the creature: not larger than it takes, and with none of the facts that let a creature step over it
        /// (UnitInPitController.HandleEvade: the wings; the Black Hole's and Pit of Despair's own marks).
        /// </summary>
        internal static bool PitTakes(AreaEffectPit pit, UnitEntityData unit)
        {
            if (unit.Descriptor.State.Size > pit.MaxUnitSize) return false;
            foreach (var fact in pit.EvadingImmunityFacts) if (Has(unit, fact)) return false;
            foreach (var fact in pit.EffectsImmunityFacts) if (Has(unit, fact)) return false;
            return true;
        }

        private static bool Has(UnitEntityData unit, BlueprintUnitFactReference reference)
        {
            var fact = reference?.Get();
            return fact != null && unit.Descriptor.HasFact(fact);
        }

        private static int s_PitFrame = -1;
        private static readonly List<AreaEffectEntityData> LivePits = new List<AreaEffectEntityData>();

        /// <summary>
        /// The creature stands where a pit already is. In it or on its edge (a new Reflex save every round,
        /// UnitInPitController), and a creature is in one pit at a time: a second one there adds nothing.
        /// </summary>
        internal static bool AtLivePit(UnitEntityData unit)
        {
            if (unit == null) return false;
            if (unit.Get<UnitPartInPit>() != null) return true;
            int frame = Time.frameCount;
            if (frame != s_PitFrame)
            {
                s_PitFrame = frame;
                LivePits.Clear();
                var areas = Game.Instance?.State?.AreaEffects;
                if (areas != null)
                    foreach (var area in areas)
                        if (area?.Blueprint != null && PitOf(area.Blueprint) != null) LivePits.Add(area);
            }
            for (int i = 0; i < LivePits.Count; i++)
                if (Analysis.AoeDangerAnalyzer.CoversPoint(LivePits[i], unit.Position, unit.Corpulence)) return true;
            return false;
        }

        internal static void ClearFrame() { s_PitFrame = -1; LivePits.Clear(); }

        private static readonly Dictionary<BlueprintAbilityAreaEffect, AreaEffectPit> Pits =
            new Dictionary<BlueprintAbilityAreaEffect, AreaEffectPit>();

        internal static AreaEffectPit PitOf(BlueprintAbilityAreaEffect area)
        {
            if (Pits.TryGetValue(area, out var pit)) return pit;
            return Pits[area] = area.GetComponent<AreaEffectPit>();
        }

        private static SpellDescriptor DescriptorOf(BlueprintAbilityAreaEffect area)
        {
            var component = area.GetComponent<SpellDescriptorComponent>();
            return component != null ? component.Descriptor.Value : SpellDescriptor.None;
        }

        private static readonly AccessTools.FieldRef<UnitPartAreaEffectIgnorance, List<UnitPartAreaEffectIgnorance.IgnoranceEntry>> Entries =
            IgnoranceEntries();

        private static AccessTools.FieldRef<UnitPartAreaEffectIgnorance, List<UnitPartAreaEffectIgnorance.IgnoranceEntry>> IgnoranceEntries()
        {
            try { return AccessTools.FieldRefAccess<UnitPartAreaEffectIgnorance, List<UnitPartAreaEffectIgnorance.IgnoranceEntry>>("m_Entries"); }
            catch { return null; }
        }

        /// <summary>UnitPartAreaEffectIgnorance.IgnoranceEntry.ShouldIgnore, for an area that is not there yet.</summary>
        private static bool IgnoresBlueprint(UnitEntityData unit, UnitEntityData caster, BlueprintAbilityAreaEffect area)
        {
            var part = unit.Get<UnitPartAreaEffectIgnorance>();
            var entries = part == null || Entries == null ? null : Entries(part);
            if (entries == null) return false;
            foreach (var entry in entries)
            {
                if (entry.Blueprints != null)
                {
                    bool listed = false;
                    foreach (var reference in entry.Blueprints) if (reference?.Get() == area) { listed = true; break; }
                    if (!listed) continue;
                }
                if (entry.CasterType == TargetType.Any) return true;
                if (caster != null && caster.IsEnemy(unit) == (entry.CasterType == TargetType.Enemy)) return true;
            }
            return false;
        }
    }
}
