// ★ v1.0.3 review5 (mod audit): the properties the game gives a weapon's physical damage while it is prepared
// (RulePrepareDamage): the materials, alignments and reality of the weapon's enchantments, those of the wielder's own facts
// (AddOutgoingPhysicalDamageProperty: a monk's Ki Strike, a shifter's claws, Smiting Judgment - 125 stock facts) and those a
// fact of the target adds (AddIncomingDamageWeaponProperty). A damage estimate is a fake RuleCalculateDamage, which never
// runs that rule, so a hit was read with the reduction of a plain weapon: a cold-iron or holy enchantment gave nothing
// against a demon's DR 10/cold iron or good.
//
// Only the property handlers are repeated here. The rule itself is not triggered: other handlers of it add dice that need an
// attack roll (sneak attack, once-an-attack dice).
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Items.Weapons;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Enums;
using Kingmaker.Enums.Damage;
using Kingmaker.Items;
using Kingmaker.RuleSystem;
using Kingmaker.RuleSystem.Rules;
using Kingmaker.RuleSystem.Rules.Damage;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.FactLogic;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class CombatMath
    {
        private static readonly Dictionary<UnitEntityData, KeyValuePair<int, List<BlueprintComponent>>> DamageProperties =
            new Dictionary<UnitEntityData, KeyValuePair<int, List<BlueprintComponent>>>();

        /// <summary>The unit's active damage property components (as wielder and as target), read once a frame.</summary>
        private static List<BlueprintComponent> DamagePropertiesOf(UnitEntityData unit)
        {
            int frame = Time.frameCount;
            if (DamageProperties.TryGetValue(unit, out var known) && known.Key == frame) return known.Value;
            var list = known.Value ?? new List<BlueprintComponent>();
            list.Clear();
            foreach (var fact in unit.Facts.List)
            {
                var components = fact?.Blueprint?.ComponentsArray;
                if (components == null || !fact.Active) continue;
                foreach (var c in components)
                    if (c is AddOutgoingPhysicalDamageProperty || c is AddIncomingDamageWeaponProperty) list.Add(c);
            }
            if (DamageProperties.Count > 64) DamageProperties.Clear();
            DamageProperties[unit] = new KeyValuePair<int, List<BlueprintComponent>>(frame, list);
            return list;
        }

        /// <summary>★ v1.0.4: enchantments and facts a hit is read without (what a weapon property that is on is worth).</summary>
        [ThreadStatic] private static HashSet<BlueprintScriptableObject> s_LeftOut;

        /// <summary>
        /// Gives <paramref name="damage"/> (the weapon damage of an estimate) what RulePrepareDamage would, and
        /// <paramref name="extra"/>, a property the wielder does not have yet.
        /// </summary>
        internal static void PrepareWeaponDamage(PhysicalDamage damage, UnitEntityData unit, UnitEntityData target, ItemEntityWeapon weapon,
                                                 AddOutgoingPhysicalDamageProperty extra = null)
        {
            if (damage == null || weapon == null) return;
            var enchantments = weapon.Enchantments;
            if (enchantments != null)
                foreach (var enchantment in enchantments)
                {
                    var components = enchantment?.Blueprint?.ComponentsArray;
                    if (components == null || s_LeftOut?.Contains(enchantment.Blueprint) == true) continue;
                    foreach (var c in components)
                        switch (c)
                        {
                            case WeaponMaterial material: damage.AddMaterial(material.Material); break;
                            case WeaponAlignment alignment: damage.AddAlignment(alignment.Alignment); break;
                            case WeaponReality real: damage.Reality |= real.Reality; break;
                        }
                }
            if (unit != null)
                foreach (var c in DamagePropertiesOf(unit))
                    if (c is AddOutgoingPhysicalDamageProperty own && s_LeftOut?.Contains(own.OwnerBlueprint) != true) AddProperty(damage, own, unit, target, weapon);
            if (extra != null && unit != null) AddProperty(damage, extra, unit, target, weapon);
            if (target != null)
                foreach (var c in DamagePropertiesOf(target))
                    if (c is AddIncomingDamageWeaponProperty taken) AddTaken(damage, taken, weapon);
        }

        /// <summary>AddOutgoingPhysicalDamageProperty.OnEventAboutToTrigger and ApplyProperties, for a weapon hit. ★ v1.0.3 review6: and,
        /// without a weapon, for a spell's packet (a property that affects any physical damage).</summary>
        private static void AddProperty(PhysicalDamage damage, AddOutgoingPhysicalDamageProperty p, UnitEntityData unit, UnitEntityData target, ItemEntityWeapon weapon)
        {
            var type = weapon?.Blueprint?.Type;
            if (type == null && (weapon != null || p.NaturalAttacks || p.CheckWeaponType || p.CheckRange)) return;
            if (type != null && (p.NaturalAttacks && (!type.IsNatural || p.NotUnarmed && type.IsUnarmed) ||
                p.CheckWeaponType && type != p.WeaponType || p.CheckRange && p.IsRanged != type.IsRanged) ||
                p.AgainstFactOwner && (target == null || p.UnitFact == null || !target.Descriptor.HasFact(p.UnitFact))) return;
            if (p.AddMagic && damage.Enchantment < 1)
            {
                damage.Enchantment = 1;
                damage.EnchantmentTotal++;
            }
            if (p.AddMaterial) damage.AddMaterial(p.Material);
            if (p.AddForm) damage.AddForm(p.Form);
            if (p.AddAlignment)
            {
                if (p.MyAlignment) damage.AddAlignment(OwnDamageAlignment(unit));
                else damage.AddAlignment(p.Alignment);
            }
            if (p.AddReality) damage.Reality |= p.Reality;
        }

        /// <summary>AddIncomingDamageWeaponProperty: as the game runs it, its alignment and reality only confirm what the damage
        /// has already.</summary>
        private static void AddTaken(PhysicalDamage damage, AddIncomingDamageWeaponProperty p, ItemEntityWeapon weapon)
        {
            var type = weapon.Blueprint?.Type;
            if (type == null || p.CheckWeaponType && type != p.WeaponType || p.CheckRange && p.IsRanged != type.IsRanged) return;
            if (p.AddMagic && damage.Enchantment < 1)
            {
                damage.Enchantment = 1;
                damage.EnchantmentTotal++;
            }
            if (p.AddMaterial) damage.AddMaterial(p.Material);
            if (p.AddForm) damage.AddForm(p.Form);
        }

        private static DamageAlignment OwnDamageAlignment(UnitEntityData unit)
        {
            DamageAlignment own = 0;
            var alignment = unit?.Descriptor?.Alignment;
            if (alignment == null) return own;
            var raw = alignment.ValueRaw;
            if (raw.HasComponent(AlignmentComponent.Lawful)) own |= DamageAlignment.Lawful;
            if (raw.HasComponent(AlignmentComponent.Chaotic)) own |= DamageAlignment.Chaotic;
            if (raw.HasComponent(AlignmentComponent.Good)) own |= DamageAlignment.Good;
            if (raw.HasComponent(AlignmentComponent.Evil)) own |= DamageAlignment.Evil;
            return own;
        }

        /// <summary>What each hit of <paramref name="weapon"/> gains when the wielder gets the damage property
        /// <paramref name="extra"/>: the reduction it goes through, by two readings of the game's damage rule.</summary>
        internal static float DamagePropertyGain(UnitEntityData unit, UnitEntityData target, ItemEntityWeapon weapon, AddOutgoingPhysicalDamageProperty extra)
        {
            if (unit == null || target == null || weapon == null || extra == null ||
                target.Get<Kingmaker.UnitLogic.Parts.UnitPartDamageReduction>() == null && !ModdedDamageReduction.Has(target)) return 0f;
            try
            {
                var stats = Rulebook.Trigger(new RuleCalculateWeaponStats(unit, weapon));
                var now = ReadHitOnTarget(unit, target, weapon, stats);
                var then = ReadHitOnTarget(unit, target, weapon, stats, cache: false, extra: extra);
                return now.Read && then.Read ? Math.Max(0f, then.Damage - now.Damage) : 0f;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Math] damage property {unit.CharacterName}->{target.CharacterName}: {ex.Message}");
                return 0f;
            }
        }

        private static readonly Dictionary<string, float?> s_Enhanced = new Dictionary<string, float?>();
        private static int s_EnhancedFrame = -1;

        internal static void ClearEnhancedHits()
        {
            s_Enhanced.Clear();
            s_EnhancedFrame = -1;
        }

        /// <summary>
        /// ★ v1.0.6: what each hit of <paramref name="weapon"/> deals more (or less) on <paramref name="target"/> with
        /// <paramref name="enhancement"/> more enhancement and <paramref name="magic"/> more enchantment in all, by two readings of the
        /// game's damage rule. An enhancement does more than add damage: any gets past DR/magic and halves an incorporeal creature's
        /// immunity, +3 counts as cold iron and silver, +4 as adamantine, five in all as any alignment
        /// (AddDamageResistancePhysical). Null when the target has nothing of the kind: the bonus is then only its number.
        /// </summary>
        internal static float? EnhancedHitChange(UnitEntityData unit, UnitEntityData target, ItemEntityWeapon weapon, int enhancement, int magic)
        {
            if (unit == null || target == null || weapon == null || enhancement == 0 && magic == 0) return null;
            int frame = Time.frameCount;
            if (frame != s_EnhancedFrame) { s_Enhanced.Clear(); s_EnhancedFrame = frame; }
            string key = $"{unit.UniqueId}|{target.UniqueId}|{weapon.UniqueId}|{enhancement}|{magic}";
            if (s_Enhanced.TryGetValue(key, out var known)) return known;
            float? change = null;
            try
            {
                if (target.Get<Kingmaker.UnitLogic.Parts.UnitPartDamageReduction>() != null || ModdedDamageReduction.Has(target) ||
                    HasFactComponent<AddIncorporealDamageDivisor>(target))
                {
                    var stats = Rulebook.Trigger(new RuleCalculateWeaponStats(unit, weapon));
                    var now = ReadHitOnTarget(unit, target, weapon, stats);
                    var physical = stats.DamageDescription.FirstOrDefault(d => d?.TypeDescription?.Type == DamageType.Physical);
                    if (now.Read && physical != null)
                    {
                        physical.Bonus += enhancement;
                        physical.TypeDescription.Physical.Enhancement = Math.Max(0, physical.TypeDescription.Physical.Enhancement + enhancement);
                        physical.TypeDescription.Physical.EnhancementTotal = Math.Max(0, physical.TypeDescription.Physical.EnhancementTotal + magic);
                        var then = ReadHitOnTarget(unit, target, weapon, stats, cache: false);
                        if (then.Read) change = then.Damage - now.Damage;
                    }
                }
            }
            catch (Exception ex) { Main.Verbose($"[Math] enhanced hit {unit.CharacterName}->{target.CharacterName}: {ex.Message}"); }
            if (s_Enhanced.Count > 512) s_Enhanced.Clear();
            s_Enhanced[key] = change;
            return change;
        }

        /// <summary>
        /// What another natural weapon (a bite: AddAdditionalLimb) adds to a full attack on <paramref name="target"/>: one
        /// more hit, at the game's secondary terms beside a weapon in hand. Null when it cannot be read.
        /// </summary>
        internal static float? ExtraLimbGain(UnitEntityData unit, UnitEntityData target, BlueprintItemWeapon limb, ItemEntityWeapon main)
        {
            if (unit?.View == null || target?.View == null || limb == null) return null;
            try
            {
                bool secondary = !limb.AlwaysPrimary && main != null && !main.Blueprint.IsNatural;
                return ShifterHit(unit, target, Made(limb), 0, secondary, false, NoTransfers);
            }
            catch (Exception ex) { Main.Verbose($"[Math] extra limb estimate: {ex.Message}"); return null; }
        }
    }
}
