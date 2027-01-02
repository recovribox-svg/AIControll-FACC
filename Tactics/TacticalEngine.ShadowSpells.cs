using System;
using System.Collections.Generic;
using System.Linq;
using CompanionAI_Pathfinder.Analysis;
using Kingmaker.Blueprints;
using Kingmaker.RuleSystem.Rules.Damage;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Mechanics.Actions;

namespace CompanionAI_Pathfinder.Tactics
{
    // ★ v1.0.8 review2 (player report): Shadow Conjuration, Shadow Evocation, Shades and their like. The game casts them as one of the
    // spells they can copy, from the shadow spell's own slot and save DC; whoever disbelieves it takes only a part
    // (CombatMath.ShadowShare). AbilityDiscovery hands out every copy; here the ones worth pricing are picked.
    public static partial class TacticalEngine
    {
        // The weaker copies of a shadow spell, by the copies it offers: two casters, or two sources of one caster, can offer different ones
        // (★ review3: kept for one of them only, the line-up was worked out and logged again at every decision). Blueprint facts only.
        private static readonly Dictionary<(BlueprintAbility Container, int Signature), HashSet<BlueprintAbility>> ShadowLineUps =
            new Dictionary<(BlueprintAbility, int), HashSet<BlueprintAbility>>();

        /// <summary>The copies left out this decision (ShadowLineUpRules), by reference; null when there is none.</summary>
        private static HashSet<AbilityData> WeakerShadowCopies(TacticalContext ctx)
        {
            Dictionary<AbilityData, List<AbilityData>> byCast = null;
            foreach (var ability in ctx.AllowedAbilities)
            {
                if (ability?.ConvertedFrom == null || ability.ShadowSpellSettings == null) continue;
                if (byCast == null) byCast = new Dictionary<AbilityData, List<AbilityData>>(AbilityIdentity.Instance);
                if (!byCast.TryGetValue(ability.ConvertedFrom, out var copies)) byCast[ability.ConvertedFrom] = copies = new List<AbilityData>();
                copies.Add(ability);
            }
            if (byCast == null) return null;
            HashSet<AbilityData> weaker = null;
            foreach (var pair in byCast)
            {
                var container = pair.Key.Blueprint;
                int signature = pair.Value.Count;
                unchecked { foreach (var copy in pair.Value) signature = signature * 31 + copy.Blueprint.GetHashCode(); }
                if (!ShadowLineUps.TryGetValue((container, signature), out var weakerCopies))
                {
                    if (ShadowLineUps.Count >= 256) ShadowLineUps.Clear();
                    weakerCopies = WeakerCopiesOf(container, pair.Value.Select(c => c.Blueprint).Distinct().ToList());
                    ShadowLineUps[(container, signature)] = weakerCopies;
                    Main.Log($"[Shadow] {ctx.Unit.CharacterName}: {container.Name} prices {pair.Value.Count(c => !weakerCopies.Contains(c.Blueprint))} of the {pair.Value.Count} spells it can be cast as: " +
                             string.Join(", ", pair.Value.Where(c => !weakerCopies.Contains(c.Blueprint)).Select(c => c.Name)));
                }
                if (weakerCopies.Count == 0) continue;
                foreach (var copy in pair.Value)
                    if (weakerCopies.Contains(copy.Blueprint)) (weaker ??= new HashSet<AbilityData>(AbilityIdentity.Instance)).Add(copy);
            }
            return weaker;
        }

        /// <summary>The copies of <paramref name="container"/> that a stronger one of their kind stands for.</summary>
        internal static HashSet<BlueprintAbility> WeakerCopiesOf(BlueprintAbility container, IReadOnlyList<BlueprintAbility> copies)
        {
            var list = container.AbilityShadowSpell?.SpellList?.Get();
            var compared = new List<BlueprintAbility>();
            var facts = new List<ShadowCopy>();
            var weaker = new HashSet<BlueprintAbility>();
            foreach (var spell in copies)
            {
                int level = list == null ? 1 : Math.Max(list.GetLevel(spell), spell.Parent != null ? list.GetLevel(spell.Parent) : -1);
                if (level == 0) { weaker.Add(spell); continue; }   // a cantrip
                var profile = AbilityProfile.Get(spell);
                // Summons of one slot are ranked by their creatures (EvaluatePureSummonTiers), a way out by where it lands.
                if (profile == null || profile.Summons || profile.TeleportDelivery != null) continue;
                compared.Add(spell);
                facts.Add(ShadowCopyOf(spell, profile, level));
            }
            var kept = new bool[facts.Count];
            ShadowLineUpRules.Choose(facts, kept);
            for (int i = 0; i < kept.Length; i++)
                if (!kept[i]) weaker.Add(compared[i]);
            return weaker;
        }

        private static ShadowCopy ShadowCopyOf(BlueprintAbility spell, AbilityProfile profile, int level)
        {
            bool control = profile.ControlStrength != ControlStrength.None || profile.Control != CCType.None || profile.Pit != null;
            var use = profile.DealsDamage ? ShadowCopyUse.Damage
                : control || profile.HarmfulEffects ? ShadowCopyUse.Control : ShadowCopyUse.Other;
            bool area = profile.IsAoE || profile.Chain != null || profile.SpawnedAreas.Any();
            int shape = profile.IsProjectileCone ? 1 : profile.IsProjectileLine ? 2 : profile.Chain != null ? 3 : area ? 4 : 0;
            int kind;
            if (use == ShadowCopyUse.Damage)
            {
                var type = profile.Damage.OfType<ContextActionDealDamage>().FirstOrDefault(d => d.DamageType != null)?.DamageType;
                kind = type == null ? 0 : type.Type == DamageType.Energy ? 100 + (int)type.Energy : 1 + (int)type.Type;
            }
            else kind = use == ShadowCopyUse.Control ? (int)profile.Control + 1000 * (int)profile.Save : spell.GetHashCode();
            return new ShadowCopy { Level = level, Use = use, Area = area, Kind = unchecked(kind * 8 + shape) };
        }

        /// <summary>
        /// How much of a shadow spell's creatures is real here: each enemy disbelieves them by its own Will save (the game rolls it as
        /// they strike, UnitPartShadowSummon), so the average over those present. It was an even save for everybody, whatever the
        /// caster had put into its illusions.
        /// </summary>
        private static float ShadowSummonShare(TacticalContext ctx, AbilityData ability)
        {
            if (ability.ConvertedFrom == null || ability.ShadowSpellSettings == null) return 1f;
            var shares = ctx.ShadowSummonShares ?? (ctx.ShadowSummonShares = new Dictionary<AbilityData, float>(AbilityIdentity.Instance));
            if (shares.TryGetValue(ability.ConvertedFrom, out float known)) return known;
            float sum = 0f;
            int count = 0;
            foreach (var enemy in ctx.Enemies)
            {
                if (enemy == null) continue;
                sum += CombatMath.ShadowShare(ability, enemy);
                count++;
            }
            return shares[ability.ConvertedFrom] = count > 0 ? sum / count : CombatMath.ShadowShare(ability, null);
        }

        /// <summary>For the log: the shadow spell a copy is cast through.</summary>
        private static string ShadowNote(AbilityData ability) =>
            ability.ConvertedFrom != null && ability.ShadowSpellSettings != null ? $" ({ability.ConvertedFrom.Name})" : "";
    }
}
