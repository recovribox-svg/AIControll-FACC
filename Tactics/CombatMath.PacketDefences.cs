// ★ v1.0.3 review6 (review5 playtest, author report: Rigor Mortis on undead): what the target keeps of one packet of spell
// damage before its resistances. The game's damage rule lets the target's facts take a share of every packet: an incorporeal
// creature takes nothing from physical damage that is not magical and half of most other damage (AddIncorporealDamageDivisor), a
// vulnerable one half again. Weapon hits were read by that rule (ReadHitOnTarget); spells were not, so Rigor Mortis (plain
// physical damage) was priced at 41 on a Corpulent Spectre that takes nothing from it.
using System;
using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Enums.Damage;
using Kingmaker.Items;
using Kingmaker.RuleSystem;
using Kingmaker.RuleSystem.Rules.Damage;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics.Actions;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class CombatMath
    {
        /// <summary>Everything a target's facts read of a packet, and who sends it.</summary>
        private readonly struct PacketKey : IEquatable<PacketKey>
        {
            private readonly UnitEntityData m_Caster, m_Target;
            private readonly ItemEntityWeapon m_Weapon;
            private readonly int m_Kind, m_Common, m_Physical;

            internal PacketKey(UnitEntityData caster, UnitEntityData target, ItemEntityWeapon weapon, DamageTypeDescription type)
            {
                m_Caster = caster;
                m_Target = target;
                m_Weapon = weapon;
                m_Kind = (int)type.Type * 397 ^ (type.Type == DamageType.Energy ? (int)type.Energy : 0);
                m_Common = type.Common == null ? 0 : ((int)type.Common.Reality * 397 ^ (int)type.Common.Alignment) * 2 + (type.Common.Precision ? 1 : 0);
                m_Physical = type.Type != DamageType.Physical || type.Physical == null ? 0
                    : ((int)type.Physical.Form * 397 ^ (int)type.Physical.Material) * 397 ^ type.Physical.EnhancementTotal * 31 ^ type.Physical.Enhancement;
            }

            public bool Equals(PacketKey o) => ReferenceEquals(m_Target, o.m_Target) && ReferenceEquals(m_Caster, o.m_Caster) &&
                ReferenceEquals(m_Weapon, o.m_Weapon) && m_Kind == o.m_Kind && m_Common == o.m_Common && m_Physical == o.m_Physical;
            public override bool Equals(object o) => o is PacketKey k && Equals(k);
            public override int GetHashCode()
            {
                int h = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(m_Target);
                h = h * 397 ^ System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(m_Caster);
                return ((h * 397 ^ m_Kind) * 397 ^ m_Common) * 397 ^ m_Physical;
            }
        }

        private static readonly Dictionary<PacketKey, float> PacketFactors = new Dictionary<PacketKey, float>();
        private static int s_PacketFrame = -1;

        private static void ClearPacketReads() => PacketFactors.Clear();

        /// <summary>
        /// The share of one damage packet of <paramref name="ability"/> that <paramref name="target"/>'s facts let through, by the
        /// game's damage rule: 0 (it takes nothing from it), a half, 1, or more when it is vulnerable. Its resistances and damage
        /// reduction are not in it, nor a swarm's half again from areas (SwarmAreaFactor). A kinetic archer's physical blast is shot
        /// through the bow, which is then the damage's weapon: a swarm declines it as weapon damage (SwarmDamageResistance). Read once
        /// a frame; 1 when nobody is known to deal it.
        /// </summary>
        internal static float PacketFactor(AbilityData ability, ContextActionDealDamage dmg, UnitEntityData target)
        {
            var caster = ability?.Caster?.Unit;
            var type = AsDealt(ability, dmg)?.DamageType;   // ★ v1.0.6 (audit 12): the element it arrives with
            if (caster == null || target == null || type == null || type.Type == DamageType.Direct) return 1f;
            try
            {
                var bow = type.Type == DamageType.Physical && Kingmaker.UnitLogic.Class.Kineticist.AbilityKineticist.IsArcherBlast(ability)
                    ? caster.Body?.PrimaryHand?.MaybeWeapon : null;
                int frame = Time.frameCount;
                if (frame != s_PacketFrame)
                {
                    s_PacketFrame = frame;
                    PacketFactors.Clear();
                }
                var key = new PacketKey(caster, target, bow, type);
                if (PacketFactors.TryGetValue(key, out float known)) return known;
                var damage = PreparedPacket(caster, target, bow, type, new DiceFormula(1, DiceType.D6));
                // ★ v1.0.6 (audit 12): no roll for a question: the rule would take one from the game's own random numbers.
                damage.CalculationType.Set(DamageCalculationType.Maximized, null);
                var bundle = bow != null ? new DamageBundle(bow, damage) : new DamageBundle(damage);
                var rule = DamagePreview.Calculate(caster, target, bundle);
                float factor = 1f;
                foreach (var part in rule.CalculatedDamage)
                    if (ReferenceEquals(part.Source, damage))
                        factor = damage.Immune ? 0f : DeclineFactor(damage.Decline.Value) * damage.Vulnerability;
                PacketFactors[key] = factor;
                return factor;
            }
            catch (Exception ex)
            {
                AbilityDiscovery.ReportOnce($"packet|{ability.Blueprint?.AssetGuid}|{ex.GetType().Name}|{CombatMemory.Fight}",
                    () => $"[Math] what {target.CharacterName} keeps of {ability.Name}'s damage could not be read: {ex.GetType().Name} at {ThrownAt(ex)}");
                return 1f;
            }
        }

        /// <summary>The packet as the game deals it: with the properties the caster's facts give it (RulePrepareDamage) - a kineticist's
        /// blasts count as magic.</summary>
        private static BaseDamage PreparedPacket(UnitEntityData caster, UnitEntityData target, ItemEntityWeapon weapon,
                                                 DamageTypeDescription type, DiceFormula dice)
        {
            var damage = type.CreateDamage(dice, 0);
            if (!(damage is PhysicalDamage physical) || caster == null) return damage;
            if (weapon != null) PrepareWeaponDamage(physical, caster, target, weapon);
            else
                foreach (var c in DamagePropertiesOf(caster))
                    if (c is AddOutgoingPhysicalDamageProperty own && own.AffectAnyPhysicalDamage) AddProperty(physical, own, caster, target, null);
            return damage;
        }
    }
}
