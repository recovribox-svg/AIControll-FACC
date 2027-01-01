// ★ v1.0.4 (author request): the AI chooses what a bonded weapon carries - a paladin's Divine Weapon Bond, a magus' Arcane Pool, a
// shaman's Spirit Weapon, a warpriest's Sacred Weapon, and the armour versions.
//
//   - The game puts on every property that is switched on as the ability is cast (ContextActionWeaponEnchantPool, AddBondProperty);
//     each costs its enhancement equivalent, and what is left becomes a plain enhancement bonus, up to +5 on the item.
//   - Each property is priced on this unit's own attacks against the enemies it is likely to fight (WeaponEffect): flaming against
//     what does not resist fire, holy against evil, keen by its criticals, speed by the extra attack, brilliant energy by armour.
//     Armour properties are priced by what comes at the unit, as any protection.
//   - The best set that fits the points is switched just before the cast, and the ability is worth what that set adds over the
//     properties still on the item - nothing when that is nothing.
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Items.Ecnchantments;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Items;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Parts;
using Kingmaker.Utility;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.Settings;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>A pool of properties an ability puts on an item, as its action names it.</summary>
    internal sealed class BondPool
    {
        internal enum Place { Weapon, OffHand, ShieldWeapon, Armor, Shield }

        public EnchantPoolType Pool;
        public ActivatableAbilityGroup Group;
        public Place On;
        public ContextDurationValue Duration;
        /// <summary>+1, +2 ... for the points no property takes.</summary>
        public BlueprintItemEnchantment[] Plain;

        internal static void Add(List<BondPool> pools, GameAction action)
        {
            BondPool pool = null;
            switch (action)
            {
                case ContextActionWeaponEnchantPool w:
                    pool = new BondPool
                    {
                        Pool = w.EnchantPool, Group = w.Group, On = w.EnchantSecondaryHandInstead ? Place.OffHand : Place.Weapon,
                        Duration = w.DurationValue, Plain = w.DefaultEnchantments.ToArray()
                    };
                    break;
                case ContextActionShieldWeaponEnchantPool s:
                    pool = new BondPool { Pool = s.EnchantPool, Group = s.Group, On = Place.ShieldWeapon, Duration = s.DurationValue, Plain = s.DefaultEnchantments.ToArray() };
                    break;
                case ContextActionArmorEnchantPool a:
                    pool = new BondPool { Pool = a.EnchantPool, Group = a.Group, On = Place.Armor, Duration = a.DurationValue, Plain = a.DefaultEnchantments.ToArray() };
                    break;
                case ContextActionShieldArmorEnchantPool h:
                    pool = new BondPool { Pool = h.EnchantPool, Group = h.Group, On = Place.Shield, Duration = h.DurationValue, Plain = h.DefaultEnchantments.ToArray() };
                    break;
            }
            // The game's abilities name the same pool once per weapon kind, behind conditions.
            if (pool != null && !pools.Any(p => p.Pool == pool.Pool && p.On == pool.On)) pools.Add(pool);
        }

        public bool Protects => On == Place.Armor || On == Place.Shield;

        public ItemEntity ItemOf(UnitEntityData unit)
        {
            var body = unit?.Body;
            if (body == null) return null;
            switch (On)
            {
                case Place.Weapon: return body.PrimaryHand.HasWeapon ? body.PrimaryHand.MaybeWeapon : body.EmptyHandWeapon;
                case Place.OffHand: return body.SecondaryHand.HasWeapon ? body.SecondaryHand.MaybeWeapon : body.EmptyHandWeapon;
                case Place.ShieldWeapon: return body.SecondaryHand.MaybeShield?.WeaponComponent;
                case Place.Armor: return body.Armor.MaybeArmor;
                // ★ v1.0.6 (audit 14): the game puts nothing on a shield when no body armour is worn (ContextActionShieldArmorEnchantPool).
                default: return Kingmaker.UnitLogic.ActivatableAbilities.Restrictions.RestrictionsHelper.CheckHasArmor(unit) ? body.SecondaryHand.MaybeShield?.ArmorComponent : null;
            }
        }
    }

    public static partial class TacticalEngine
    {
        internal sealed class BondPlan
        {
            public float Value;
            public string Note;
            public List<KeyValuePair<ActivatableAbility, bool>> Modes;
        }

        private sealed class BondOption
        {
            public ActivatableAbility Toggle;
            public BlueprintItemEnchantment Enchant;
            public bool On, Forced;
            public float Gain;
        }

        /// <summary>Enemies a bond is priced against: the nearest ones, those that will last weigh more.</summary>
        private const int BondTargets = 5;

        private static readonly HarmonyLib.AccessTools.FieldRef<UnitPartEnchantPoolData, List<EnchantPoolDataDescription>> PooledEnchants =
            HarmonyLib.AccessTools.FieldRefAccess<UnitPartEnchantPoolData, List<EnchantPoolDataDescription>>("m_EnchantPoolDataDescriptions");

        /// <summary>The plan for <paramref name="ability"/>, or null when its pool is not one the AI prices (another hand's weapon).</summary>
        private static BondPlan BondPlanOf(TacticalContext ctx, AbilityData ability, AbilityProfile profile)
        {
            ctx.BondPlans = ctx.BondPlans ?? new Dictionary<Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility, BondPlan>();
            if (ctx.BondPlans.TryGetValue(ability.Blueprint, out var known)) return known;
            BondPlan plan = null;
            try
            {
                foreach (var pool in profile.BondPools)
                {
                    if (pool.On == BondPool.Place.OffHand || pool.On == BondPool.Place.ShieldWeapon) continue;
                    plan = PlanBond(ctx, ability, pool);
                    if (plan != null) break;
                }
            }
            catch (Exception ex)
            {
                AbilityDiscovery.ReportOnce($"bond|{ctx.Unit.UniqueId}|{ability.Blueprint.AssetGuid}|{ex.GetType().Name}|{CombatMemory.Fight}",
                    () => $"[Bond] {ctx.Unit.CharacterName}: {ability.Name} not planned ({ex.GetType().Name} at {CombatMath.ThrownAt(ex)})");
            }
            ctx.BondPlans[ability.Blueprint] = plan;
            return plan;
        }

        private static List<KeyValuePair<ActivatableAbility, bool>> BondModesOf(TacticalContext ctx, AbilityProfile profile, AbilityData ability) =>
            profile.BondPools.Count > 0 && ctx.BondPlans != null && ctx.BondPlans.TryGetValue(ability.Blueprint, out var plan) ? plan?.Modes : null;

        private static BondPlan PlanBond(TacticalContext ctx, AbilityData ability, BondPool pool)
        {
            var unit = ctx.Unit;
            var item = pool.ItemOf(unit);
            if (item == null) return null;
            int budget = unit.Descriptor.Get<UnitPartActivatableAbility>()?.GetGroupSize(pool.Group) ?? 1;
            var context = ability.CreateExecutionContext(unit);
            float lasts = -1f;
            try { lasts = pool.Duration.Calculate(context).Value; } catch { }
            // The action that casts it is this round's: a standard action is not an attack.
            float rounds = ValueModel.UsefulRounds(lasts, ctx.ExpectedRounds, ctx.ExpectedRounds);

            // What the pool put on the item before, and how long that still lasts.
            var held = new List<ItemEnchantment>();
            float left = PresentBond(unit, item, pool.Pool, held);
            var present = held.Select(e => e.Blueprint).ToList();
            // ★ v1.0.6 (audit 1): the item's own bonus, without what the bond itself put there: the cast takes that off first.
            int own = pool.Protects
                ? (item as ItemEntityArmor)?.Enchantments.Where(e => !held.Contains(e))
                      .SelectMany(e => e.SelectComponents<Kingmaker.Blueprints.Items.Ecnchantments.ArmorEnhancementBonus>())
                      .Sum(e => e.EnhancementValue) ?? 0
                : Kingmaker.Designers.GameHelper.GetItemEnhancementBonus((ItemEntityWeapon)item) - present.Sum(e => pool.Plain.IndexOfPlain(e) + 1);

            bool manages = ctx.Global?.AiManagesToggles ?? true;
            var options = new List<BondOption>();
            foreach (var toggle in unit.ActivatableAbilities?.Enumerable ?? Enumerable.Empty<ActivatableAbility>())
            {
                var property = toggle?.Blueprint?.Buff?.GetComponent<AddBondProperty>();
                if (property?.Enchant == null || property.EnchantPool != pool.Pool) continue;
                bool on = toggle.IsOn || toggle.IsStarted;
                bool byItself = item.HasEnchantment(property.Enchant) && !present.Contains(property.Enchant);
                var option = new BondOption { Toggle = toggle, Enchant = property.Enchant, On = on };
                option.Forced = on && (!manages || CombatMemory.PlayerOwnsToggle(unit, toggle) || CombatMemory.ToggleSwitchedThisRound(unit, toggle) ||
                                       !ToggleLockRules.CanSwitchOff(toggle.Blueprint.WeightInGroup));
                if (!on)
                {
                    var blocked = UserAbilityPolicy.SourceOf(ctx.Blocks, toggle);
                    if (blocked != BlockSource.None) UserAbilityPolicy.NoteSkipped(unit, toggle.Blueprint.AssetGuid, toggle.Name, blocked);
                    if (byItself || !manages || blocked != BlockSource.None || !toggle.IsAvailable || CombatMemory.PlayerOwnsToggle(unit, toggle) ||
                        !ToggleLockRules.CanSwitchOn(toggle.Blueprint.WeightInGroup)) continue;
                }
                options.Add(option);
            }

            var worthOf = pool.Protects ? ArmorBondWorth(ctx, ability, item, held) : WeaponBondWorth(ctx, (ItemEntityWeapon)item, pool, present, options);
            if (worthOf == null) return null;
            float bare = worthOf(new List<BlueprintItemEnchantment>());
            foreach (var o in options) o.Gain = worthOf(new List<BlueprintItemEnchantment> { o.Enchant }) - bare;
            var plain = pool.Plain.Select(e => e == null ? 0f : worthOf(new List<BlueprintItemEnchantment> { e }) - bare).ToArray();

            // At most sixteen: the ones that must stay, then the most useful.
            var considered = options.Where(o => o.Forced || o.Gain > 0f).OrderBy(o => o.Forced ? 0 : 1).ThenByDescending(o => o.Gain).Take(16).ToList();
            int forced = 0;
            for (int i = 0; i < considered.Count; i++) if (considered[i].Forced) forced |= 1 << i;
            int chosenBits = BondRules.Choose(budget, 5 - own, considered.Select(o => o.Enchant.EnchantmentCost).ToArray(), considered.Select(o => o.Gain).ToArray(),
                                              plain, considered.Count, forced, out _,
                                              considered.Select(o => o.Toggle.Blueprint.Group == pool.Group ? o.Toggle.Blueprint.WeightInGroup : 0).ToArray(), budget,
                                              BondExclusions(considered));
            var chosen = considered.Where((o, i) => (chosenBits & (1 << i)) != 0).ToList();
            var set = chosen.Where(o => !item.HasEnchantment(o.Enchant) || present.Contains(o.Enchant)).Select(o => o.Enchant).ToList();
            int spare = Math.Min(Math.Max(0, 5 - own), budget - set.Sum(e => e.EnchantmentCost));
            if (spare > 0 && pool.Plain.Length > 0 && pool.Plain[Math.Min(spare, pool.Plain.Length) - 1] is BlueprintItemEnchantment rest) set.Add(rest);

            // Over what is on the item now while that lasts, over the bare item after it.
            float with = worthOf(set), now = present.Count == 0 ? bare : worthOf(present);
            float value = BondRules.CastWorth(with, now, bare, rounds, present.Count == 0 ? 0f : left);
            if (SpendsLimitedUse(ability) && !ResourcesEndWithUnit(unit) && !BossFight(ctx)) value *= 1f - RestDiscount(ctx, ability);
            string what = string.Join(", ", chosen.Select(o => o.Toggle.Name).Concat(spare > 0 ? new[] { $"+{spare}" } : new string[0]));
            var plan = new BondPlan
            {
                Value = value > 0.05f ? value : 0f,
                Note = value > 0.05f ? $"bond: {what}, {(with - now):0.#}/rd over {rounds:0.#} rd" : $"nothing to gain ({(present.Count > 0 ? "already on" : what)})",
                Modes = options.Where(o => chosen.Contains(o) != o.On && (chosen.Contains(o) || !o.Forced)).OrderBy(o => chosen.Contains(o) ? 1 : 0)
                               .Select(o => new KeyValuePair<ActivatableAbility, bool>(o.Toggle, chosen.Contains(o))).ToList()
            };
            if (plan.Modes.Count == 0) plan.Modes = null;
            AbilityDiscovery.ReportOnce($"bond-plan|{unit.UniqueId}|{ability.Blueprint.AssetGuid}|{what}|{CombatMemory.Fight}", () =>
                $"[Bond] {unit.CharacterName}: {ability.Name} ({budget} points on {item.Name}): {what} = {plan.Value:0.#}; " +
                string.Join(", ", options.OrderByDescending(o => o.Gain).Take(8).Select(o => $"{o.Toggle.Name} {o.Gain:0.0}/rd (cost {o.Enchant.EnchantmentCost})")) +
                (plain.Length > 0 ? $", +1 {plain[0]:0.0}/rd" : ""));
            return plan;
        }

        /// <summary>
        /// ★ v1.0.7 review2 (v1.0.7 playtest): for each property, the others (bits) the game cannot keep on beside it: a toggle whose
        /// buff removes the other's as it starts (ContextActionRemoveBuff under AddFactContextActions.Activated), and ending its buff
        /// switches a toggle off. Tabletop Tweaks writes the energy properties and their burst versions so. The Drow Magus planned
        /// Shock with Shocking Burst, got one of them, and was offered the same pair again every round.
        /// </summary>
        private static int[] BondExclusions(List<BondOption> options)
        {
            int[] excludes = null;
            for (int i = 0; i < options.Count; i++)
                foreach (var removed in RemovedOnStart(options[i].Toggle.Blueprint))
                    for (int j = 0; j < options.Count; j++)
                    {
                        if (j == i || options[j].Toggle.Blueprint.Buff != removed) continue;
                        excludes = excludes ?? new int[options.Count];
                        excludes[i] |= 1 << j;
                        excludes[j] |= 1 << i;
                    }
            return excludes;
        }

        private static readonly Dictionary<BlueprintActivatableAbility, BlueprintBuff[]> s_RemovedOnStart =
            new Dictionary<BlueprintActivatableAbility, BlueprintBuff[]>();

        /// <summary>The buffs <paramref name="toggle"/>'s own buff removes as it starts. Blueprint data: read once.</summary>
        private static BlueprintBuff[] RemovedOnStart(BlueprintActivatableAbility toggle)
        {
            if (s_RemovedOnStart.TryGetValue(toggle, out var known)) return known;
            var removed = new List<BlueprintBuff>();
            foreach (var component in toggle.Buff?.ComponentsArray ?? Array.Empty<BlueprintComponent>())
                foreach (var action in (component as Kingmaker.UnitLogic.Mechanics.Components.AddFactContextActions)?.Activated?.Actions ?? Array.Empty<Kingmaker.ElementsSystem.GameAction>())
                    if (action is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionRemoveBuff remove && remove.Buff != null)
                        removed.Add(remove.Buff);
            return s_RemovedOnStart[toggle] = removed.ToArray();
        }

        private static int IndexOfPlain(this BlueprintItemEnchantment[] plain, BlueprintItemEnchantment enchant) => Array.IndexOf(plain, enchant);

        /// <summary>The pool's enchantments on <paramref name="item"/> now, and the rounds they last.</summary>
        private static float PresentBond(UnitEntityData unit, ItemEntity item, EnchantPoolType pool, List<ItemEnchantment> present)
        {
            var part = unit.Get<UnitPartEnchantPoolData>();
            var lists = part == null ? null : PooledEnchants(part);
            if (lists == null) return 0f;
            float left = float.MaxValue;
            foreach (var list in lists)
            {
                if (list == null || list.Pool != pool || !(list.ItemRef == item)) continue;
                foreach (string id in list.Enchantments)
                    if (item.Facts.FindById(id) is ItemEnchantment e && !e.IsEnded)
                    {
                        present.Add(e);
                        if (e.IsTemporary) left = Math.Min(left, (float)(e.EndTime - Kingmaker.Game.Instance.TimeController.GameTime).TotalSeconds / 6f);
                    }
            }
            return present.Count == 0 ? 0f : left;
        }

        /// <summary>
        /// The worth a round of this unit's attacks with the bonded weapon carrying a set of enchantments, over the enemies it is
        /// likely to fight. Null when its attacks are not made with that weapon.
        /// </summary>
        private static Func<List<BlueprintItemEnchantment>, float> WeaponBondWorth(TacticalContext ctx, ItemEntityWeapon weapon, BondPool pool,
                                                                                   List<BlueprintItemEnchantment> present, List<BondOption> options)
        {
            var all = options.Select(o => o.Enchant).Concat(present).Concat(pool.Plain).Where(e => e != null).Distinct()
                             .ToDictionary(e => e, e => CombatMath.WeaponEffectOf(e));
            var effects = all.Values.ToList();
            var fights = new List<(Candidate Option, WeaponAttackEstimate Est, float Weight)>();
            float role = RoleWeight(ctx, RoleCategory.Damage), control = RoleWeight(ctx, RoleCategory.Control);
            foreach (var enemy in ctx.Enemies.Where(e => !ctx.TurnedAllies.Contains(e)).OrderBy(e => HorizontalDistance(e.Position, ctx.Unit.Position)).Take(BondTargets))
            {
                var est = CombatMath.EstimateWeaponAttack(ctx.Unit, enemy, true);
                if (est?.Weapon == null || !ReferenceEquals(est.Weapon, weapon)) continue;
                float standing = Math.Max(0.5f, Math.Min(ctx.ExpectedRounds, enemy.HPLeft / Math.Max(1f, est.ExpectedDamage)));
                fights.Add((new Candidate { Kind = CandidateKind.WeaponAttack, Target = enemy, FullAttack = true, ModeFactor = role }, est, standing));
            }
            if (fights.Count == 0) return null;
            float sum = fights.Sum(f => f.Weight);
            return set =>
            {
                var on = set.Where(all.ContainsKey).Select(e => all[e]).ToList();
                float worth = 0f;
                foreach (var f in fights)
                {
                    float one = WeaponStateWorth(ctx, f.Option, f.Est, effects, on, control);
                    if (!float.IsNaN(one)) worth += one * f.Weight;
                }
                return worth / sum;
            };
        }

        /// <summary>
        /// The worth a round of a set of armour properties, as any protection of this unit. Each is measured against the armour
        /// without the bond (<paramref name="held"/> left out), as the weapon's are: what is on now would else count as nothing.
        /// </summary>
        private static Func<List<BlueprintItemEnchantment>, float> ArmorBondWorth(TacticalContext ctx, AbilityData ability, ItemEntity item,
                                                                                  List<ItemEnchantment> held)
        {
            const float window = 3f;
            var unit = ctx.Unit;
            int level = Math.Max(1, unit.Descriptor?.Progression?.CharacterLevel ?? 1);
            var context = new MechanicsContext(unit, unit.Descriptor, ability.Blueprint);
            var known = new Dictionary<BlueprintItemEnchantment, float>();
            var without = BondFacts(unit, item, held);
            float One(BlueprintItemEnchantment enchant)
            {
                if (known.TryGetValue(enchant, out float worth)) return worth;
                var read = BuffPartsReader.ReadArmorEnchantment(enchant);
                var before = s_AppraiseWithoutAll;
                s_AppraiseWithoutAll = without;
                try
                {
                    if (read.Parts.Count > 0)
                    worth = Math.Max(0f, AppraiseParts(ctx, unit, context, level, new List<BlueprintBuff>(), read.Parts, new HashSet<string>(read.UnreadFor(unit)),
                        unit, window, false, -1f, $"{unit.UniqueId}|bond:{enchant.AssetGuid}|{unit.UniqueId}", true, new BuffAppraisal()).Value / window);
                }
                finally { s_AppraiseWithoutAll = before; }
                known[enchant] = worth;
                return worth;
            }
            return set => set.Where(e => e != null).Sum(One);
        }

        /// <summary>The enchantments a bond holds on <paramref name="item"/> and the features they give its wearer (AddUnitFeatureEquipment).</summary>
        private static HashSet<Kingmaker.EntitySystem.EntityFact> BondFacts(UnitEntityData unit, ItemEntity item, List<ItemEnchantment> held)
        {
            if (held.Count == 0) return null;
            var facts = new HashSet<Kingmaker.EntitySystem.EntityFact>(held);
            foreach (var enchant in held)
                foreach (var given in enchant.Blueprint.ComponentsArray.OfType<Kingmaker.Designers.Mechanics.EquipmentEnchants.AddUnitFeatureEquipment>())
                    foreach (var fact in unit.Facts.List)
                        if (fact != null && given.Feature != null && fact.Blueprint == given.Feature && ReferenceEquals(fact.SourceItem, item)) facts.Add(fact);
            return facts;
        }

        private static List<KeyValuePair<ActivatableAbility, bool>> BondStates(Candidate c) =>
            c.Modes.Select(m => new KeyValuePair<ActivatableAbility, bool>(m.Key, m.Key.IsOn)).ToList();

        /// <summary>The cast was refused: the properties go back as they were.</summary>
        private static void RestoreBondStates(UnitEntityData unit, List<KeyValuePair<ActivatableAbility, bool>> before)
        {
            if (before == null) return;
            foreach (var state in before.OrderBy(s => s.Value ? 1 : 0))
                try
                {
                    if (state.Key.IsOn == state.Value) continue;
                    bool wasOn = state.Key.IsOn;
                    state.Key.IsOn = state.Value;
                    CombatMemory.RecordToggle(unit, state.Key, state.Value, wasOn);
                }
                catch (Exception ex) { Main.Verbose($"[Bond] {unit.CharacterName}: {state.Key.Name}: {ex.Message}"); }
        }
    }
}
