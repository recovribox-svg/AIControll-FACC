// ★ v1.0.6 review1: the v1.0.5 playtest log and the audit of v1.0.0 to v1.0.5 (docs/AUDIT_V104.md on its branch) - the rules and the
// readers on the game's own blueprints and hand-made components, the routes on the compiled mod. No Game/Player, unit, context,
// Rulebook, cast or random roll. Not tactical competence.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.Blueprints.Items.Ecnchantments;
using Kingmaker.Designers.Mechanics.EquipmentEnchants;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.RuleSystem;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.Items;

namespace ProfileAudit
{
    internal static class V106ReviewCheck
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        internal static List<string> Run(IEnumerable<SimpleBlueprint> loaded, out int failures)
        {
            int checks = 0, bad = 0;
            var lines = new List<string>();
            void Check(bool ok, string why)
            {
                checks++;
                if (!ok) bad++;
                lines.Add("V106-REVIEW " + (ok ? "passed: " : "FAILED: ") + why);
            }
            void Each(string why, IEnumerable<(string Name, bool Ok)> cases)
            {
                var all = cases.ToList();
                var wrong = all.Where(c => !c.Ok).Select(c => c.Name).ToList();
                Check(all.Count > 0 && wrong.Count == 0, why + " (" + all.Count + " cases" + (wrong.Count > 0 ? "; wrong: " + string.Join(", ", wrong) : "") + ")");
            }
            bool Uses(Type type, string method, params string[] names)
            {
                var body = BuffSuppressCheck.BodyWithLambdas(type, method);
                return names.All(n => body.Any(m => m.Name == n));
            }
            try
            {
                var list = loaded.ToList();
                var engine = typeof(TacticalEngine);
                var math = typeof(CombatMath);
                var toggles = list.OfType<BlueprintActivatableAbility>().Where(t => t.Buff != null).ToList();
                BlueprintActivatableAbility Toggle(string name) => toggles.FirstOrDefault(t => t.name == name);

                // ---- the log ----
                var immunity = list.OfType<BlueprintScriptableObject>().FirstOrDefault(b => b.name == "ImmunityToPoison")?.GetComponent<BuffDescriptorImmunity>();
                var poisons = list.OfType<BlueprintBuff>().Where(b => b.ComponentsArray.OfType<Kingmaker.Designers.Mechanics.Buffs.BuffPoisonStatDamage>().Any()).ToList();
                bool Refused(BlueprintBuff b) => b != null && immunity != null && (immunity.Descriptor.Value & (b.GetComponent<SpellDescriptorComponent>()?.Descriptor.Value ?? SpellDescriptor.None)) != 0;
                Check(Refused(poisons.FirstOrDefault(b => b.name == "DerakniPoisonBuff")) && Refused(poisons.FirstOrDefault(b => b.name == "GiantSpiderPoisonBuff")) &&
                      poisons.Any(b => b.name == "DiseaseShakesBuff" && !Refused(b)) && Uses(math, "BuffBlockedFor", "BuffImmune"),
                    $"game: the immunity to poison refuses {poisons.Count(Refused)} of {poisons.Count} buffs that drain a score each round, by their own descriptor (not the diseases); on-hit poisons are asked the same way");
                Check(Uses(engine, "PlanBond", "CastWorth"), "a bond that is on is renewed or changed only for what a new cast gains");

                // ---- 1, 4: armour bonds ----
                var held = list.OfType<BlueprintArmorEnchantment>().Where(e => e.GetComponent<AddUnitFeatureEquipment>() != null || e.GetComponent<AddStatBonusEquipment>() != null).ToList();
                Check(held.Count > 0 && Uses(engine, "ArmorBondWorth", "BondFacts", "AppraiseParts") && Uses(engine, "Increment", "AppraisedAsAbsent") && Uses(engine, "FortificationNow", "AppraisedAsAbsent"),
                    $"game: {held.Count} armour enchantments put their armour class or a feature on the wearer; a bond's own are left out as it is priced again");
                Check(Uses(math.Assembly.GetType("CompanionAI_Pathfinder.Tactics.BondPool"), "ItemOf", "CheckHasArmor"), "game: a shield's bond needs body armour worn (AbilityCasterHasShield asks for both)");

                // ---- 2: Dimension Door ----
                var delivery = (MemberInfo)typeof(AbilityProfile).GetField("TeleportDelivery", Hidden) ?? typeof(AbilityProfile).GetProperty("TeleportDelivery", Hidden);
                float Radius(string name)
                {
                    var profile = list.OfType<BlueprintAbility>().FirstOrDefault(a => a.name == name) is BlueprintAbility a ? AbilityProfile.Get(a) : null;
                    var door = profile == null ? null : (delivery is FieldInfo f ? f.GetValue(profile) : ((PropertyInfo)delivery).GetValue(profile)) as AbilityCustomDimensionDoor;
                    return door != null ? door.Radius.Meters : float.NaN;
                }
                Check(Radius("DimensionDoor") > 2f && Radius("DimensionDoorCasterOnly") == 0f && Uses(engine, "AddTeleportApproach", "TeleportRadius", "PassengerCost") &&
                      Uses(engine, "AddTeleportEscape", "TeleportRadius", "PassengerCost"),
                    $"Dimension Door for one (radius {Radius("DimensionDoorCasterOnly"):0.#}) is asked before the one that takes everybody within {Radius("DimensionDoor"):0.#} m, and passengers cost what they leave");

                // ---- 3, 8, 12: a spell's element ----
                var elementOf = math.GetMethod("ElementOf", Hidden);
                var elements = toggles.Where(t => elementOf.Invoke(null, new object[] { t.Buff }) != null).ToList();
                var late = elements.Where(t => !t.DeactivateImmediately).Select(t => t.name).ToList();
                Check(elements.Count > 0 && Uses(engine, "ElementValue", "LateShare", "StopsNow", "WithElement") && Uses(engine, "AddElementOff", "ElementValue"),
                    $"{elements.Count} switches change a spell's element, {late.Count} end a round after they are switched off ({string.Join(", ", late)}): both can be switched off, the late ones for less");
                Check(Uses(math, "WithSpellBonuses", "AsDealt", "Set") && Uses(math, "PacketFactor", "AsDealt", "Set"),
                    "a spell's bonuses and what the target's defences leave of it are asked with that element, and without a roll of the game's own dice");

                // ---- 5, 9: switches the game ends later ----
                var mayStop = engine.GetMethod("MayStop", Hidden);
                var kinds = engine.GetNestedType("InstantKind", Hidden);
                bool Stops(string kind, string name) => Toggle(name) is BlueprintActivatableAbility t && (bool)mayStop.Invoke(null, new[] { Enum.Parse(kinds, kind), t });
                var bash = Toggle("ShieldBashAbility");
                Check(bash != null && !bash.DeactivateImmediately && Stops("ShieldBash", "ShieldBashAbility") && Stops("Bombs", "FastBombsAbility") &&
                      Uses(engine, "OwnToggle", "MayStop", "MayStart") && Uses(engine, "AddShieldBashChoice", "LateShare"),
                    "game: the shield's attack stays on until the next round; it may be switched off all the same, and Fast Bombs, which ends at once, with its throw");
                var styles = toggles.Where(t => t.Group == ActivatableAbilityGroup.CombatStyle).ToList();
                Check(styles.Count > 0 && Uses(engine, "InstantValue", "LateShare", "StopsNow") && Uses(engine, "StopsNow", "WillDeactivate"),
                    $"{styles.Count(t => !t.DeactivateImmediately)} of {styles.Count} fighting styles end with the round: another one is worth what is left of the fight after it");

                // ---- 7, 11, 13: weapon numbers ----
                Check(Uses(engine, "AddSacredWeaponOff", "SacredWeaponGain", "SwitchCandidate") && Uses(engine, "AddToggleCandidates", "AddSacredWeaponOff") && Uses(engine, "SacredWeaponGain", "IsSacredTo"),
                    "a warpriest's sacred dice go off again with a weapon that does more by itself, and count on sacred weapons only");
                var quoteOf = typeof(V105ReviewCheck).GetMethod("Quote", Hidden);
                var quote = quoteOf.Invoke(null, new object[] { math, new[] { (10f, 10f, 0), (10f, 10f, 0), (10f, 10f, 0) } });
                var gain = math.GetMethods(Hidden).First(m => m.Name == "PhysicalDamageGain" && m.GetParameters().Length == 2);
                float Gain(Func<int, float> damage) { int i = 0; return (float)gain.Invoke(null, new object[] { quote, (Func<ItemEntityWeapon, float>)(_ => damage(i++)) }); }
                float all = Gain(_ => 2f), one = Gain(i => i == 1 ? 2f : 0f);
                Check(one > 0f && Math.Abs(all - 3f * one) < 0.01f, $"+2 damage on three attacks adds {all:0.##}, on the one with the right weapon {one:0.##}");
                float landed = (float)math.GetMethod("LandedPerRound", Hidden).Invoke(null, new object[] { quote, false });
                float critical = (float)math.GetMethod("LandedPerRound", Hidden).Invoke(null, new object[] { quote, true });
                var perHit = toggles.Where(t => t.ComponentsArray.OfType<ActivatableAbilityResourceLogic>().Any(r => r.SpendType == ActivatableAbilityResourceLogic.ResourceSpendType.AttackHit ||
                                                                                                                     r.SpendType == ActivatableAbilityResourceLogic.ResourceSpendType.AttackCrit)).ToList();
                Check(Math.Abs(landed - 1.5f) < 0.01f && critical > 0f && critical < landed && Uses(engine, "PaidWorth", "ChargesSpent"),
                    $"{perHit.Count} switches are paid by the hit or the critical: {landed:0.#} and {critical:0.##} of three attacks at half chance, not three");
                Check(Uses(math, "ExtraAttacksOf", "HastedBesides"), "haste from a second source keeps its attack when the first goes off");

                // ---- 6, 17b: readers ----
                BuffPartList Read(params BlueprintComponent[] components)
                {
                    var buff = new BlueprintBuff { name = "V106", AssetGuid = new BlueprintGuid(Guid.NewGuid()) };
                    buff.ComponentsArray = components;
                    return BuffPartsReader.Read(buff);
                }
                var fixedRoll = Read(new ModifyD20 { Replace = true, RollsAmount = 1, TakeBest = true, Rule = RuleType.AttackRoll | RuleType.DispelMagic, RollResult = new ContextValue { ValueType = ContextValueType.Simple, Value = 20 } });
                Check(fixedRoll.Parts.Any(p => p.Kind == BuffPartKind.Attack && p.Fixed == 10) && fixedRoll.Parts.Any(p => p.Kind == BuffPartKind.GuaranteedDispel) && fixedRoll.Unread.Count == 0,
                    "a roll fixed at 20 is ten points on attacks too, not on dispels alone");
                var cmb = Read(new AddContextStatBonus { Stat = StatType.AdditionalCMB, Value = new ContextValue { ValueType = ContextValueType.Simple, Value = 2 }, Multiplier = 1 });
                Check(cmb.Parts.Count == 1 && cmb.Parts[0].Kind == BuffPartKind.Maneuvers && cmb.Unread.Count == 0, "a bonus on combat maneuvers is read as one");
                bool Pending(Type type) => (bool)typeof(ModInterop).GetMethod("IsPendingContingency", Hidden).Invoke(null, new object[] { type });
                var waits = Read(new Chronomancy.PendingContingency());
                Check(waits.Parts.Count == 1 && waits.Parts[0].Kind == BuffPartKind.NoCombatValue && Pending(typeof(Chronomancy.PendingContingency)) &&
                      !Pending(typeof(ModifyD20)) && Uses(engine, "EvaluateAbility", "ContingencyWouldTake") && Uses(engine, "Execute", "ContingencyWouldTake"),
                    "Chronomancy's Contingency is worth nothing to a fight, and no spell on the caster is cast into one that waits");

                // ---- 10, 14, 15, 16, 17a: state ----
                var unit = (UnitEntityData)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(UnitEntityData));
                var ai = typeof(AiButtonClickPatch).Assembly.GetType("CompanionAI_Pathfinder.GameInterface.AiButton");
                bool Switched(string name, string field)
                {
                    var reference = (HarmonyLib.AccessTools.FieldRef<UnitEntityData, bool>)ai.GetField(name, Hidden).GetValue(null);
                    if (reference == null) return false;
                    reference(unit) = true;
                    return (bool)typeof(UnitEntityData).GetField(field, Hidden).GetValue(unit);
                }
                Check(Switched("RealTimeAi", "m_AiEnabled") && Switched("TurnBasedAi", "m_AiEnabledInTurnBased") && Uses(ai, "Set", "SetGameAi"),
                    "game: its own AI switch is kept once for each combat mode; AI Control's button sets both");
                Check(Uses(typeof(AreaEntry), "Admits", "PitTakes"), "a creature too large for a pit is not counted in one being cast");
                Check(math.GetField("Blindsights", Hidden).GetValue(null) != null && Uses(engine, "ThreatReach", "SensesWithin", "get_AttackRange"),
                    "game: blindsight is a list of ranges; an enemy that has one threatens an unseen unit within its reach");
                Check(Uses(engine, "GatherSpots", "get_Corpulence", "EnteringDanger"), "a rider's quiet spot is one its mount fits in");
                Check(Uses(math, "ClearAttackCache", "ClearPacketReads", "ClearSpellDamageReads", "Clear"), "the reads of units' states are forgotten with a new decision and with the fight");
            }
            catch (Exception ex) { Check(false, ex.ToString().Replace("\n", " ")); }
            failures = bad;
            lines.Insert(0, $"V106-REVIEW checks: {checks}, failures: {bad}");
            return lines;
        }
    }
}

namespace Chronomancy
{
    /// <summary>Stands for the mod's own component, which the readers know by its name (its real one: --mod-content Chronomancy.dll).</summary>
    [Kingmaker.Blueprints.JsonSystem.TypeId("a0b1c2d3e4f5061728394a5b6c7d8e9f")]
    internal sealed class PendingContingency : Kingmaker.UnitLogic.UnitFactComponentDelegate { }
}
