using System;
using System.Collections.Generic;
using System.Linq;
using CompanionAI_Pathfinder.Settings;
using Kingmaker;
using Kingmaker.Blueprints;
using Kingmaker.Designers.Mechanics.Buffs;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.Items;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Parts;
using Kingmaker.Utility;

namespace CompanionAI_Pathfinder.Tactics
{
    // ★ v1.0.3 review4 (batch C, author-approved): claws as one more weapon set. The game gives claws, spikes, slams and
    // nails as the empty-hand weapon (EmptyHandWeaponOverride): they strike only with nothing in the hands. The empty set is
    // compared with the set in hand by the game's attack rules on the actual target (AddWeaponSetCandidate): "Melee" and
    // "Mixed" only, only with claws that are on or that a quick toggle can switch on this turn, never for bare fists. A
    // switch costs its move action; a shield put away costs what it keeps off now. When the claws end the unit goes back to
    // the set it left without waiting out the two-round hold, and after the fight it is put back as the action bar does it.
    public static partial class TacticalEngine
    {
        private struct ClawSwitch
        {
            public int Claws, Left;
        }

        /// <summary>The set a unit left for its claws, until it is back in it (kept past the fight's end).</summary>
        private static readonly Dictionary<string, ClawSwitch> s_ClawSwitches = new Dictionary<string, ClawSwitch>(StringComparer.Ordinal);

        /// <summary>Real claws in empty hands: a natural weapon, not an unarmed strike.</summary>
        private static bool IsClaw(Kingmaker.Blueprints.Items.Weapons.BlueprintItemWeapon weapon) =>
            weapon != null && WeaponSetRules.IsClaw(weapon.IsNatural, weapon.IsUnarmed);

        private static bool ClawOption(TacticalContext ctx, int current, out SetOption option)
        {
            option = default;
            if (ctx.Settings.RangePreference == RangePreference.Ranged) return false;
            var unit = ctx.Unit;
            var body = unit.Body;
            var sets = body.HandsEquipmentSets;
            if (!body.HandsAreEnabled || sets[current].IsEmpty()) return false;
            if (unit.Get<UnitPartMagus>()?.SpellCombat.Active ?? false) return false;
            int empty = -1;
            for (int i = 0; i < sets.Count && empty < 0; i++)
                if (i != current && sets[i] != null && sets[i].IsEmpty()) empty = i;
            if (empty < 0) return false;
            var worn = body.EmptyHandWeapon;
            if (IsClaw(worn?.Blueprint))
            {
                option = new SetOption { Index = empty, Weapon = worn, Claws = true };
                return true;
            }
            var toggle = ClawToggle(ctx, out var claws);
            if (toggle == null) return false;
            option = new SetOption { Index = empty, Weapon = CombatMath.Made(claws), Claws = true, Toggle = toggle.Name };
            return true;
        }

        /// <summary>★ v1.0.3 review5: "Mixed" with empty hands and claws a quick toggle can switch on this turn: something to fight with in
        /// melee. Until they were on, the unit counted as unarmed, kept its distance and so never switched them on.</summary>
        private static bool ClawsAtHand(TacticalContext ctx)
        {
            if (ctx.Settings == null || ctx.Settings.RangePreference != RangePreference.Mixed || ctx.HasRangedWeapon) return false;
            var body = ctx.Unit.Body;
            if (body == null || !body.HandsAreEnabled || body.PrimaryHand?.HasItem == true || body.SecondaryHand?.HasItem == true) return false;
            return ClawToggle(ctx, out _) != null;
        }

        /// <summary>A toggle that would give claws this turn at no main action: free, or swift with the swift action left.</summary>
        private static ActivatableAbility ClawToggle(TacticalContext ctx, out Kingmaker.Blueprints.Items.Weapons.BlueprintItemWeapon claws)
        {
            claws = null;
            var unit = ctx.Unit;
            foreach (var toggle in unit.ActivatableAbilities.Enumerable)
            {
                var weapon = ClawsOf(toggle?.Blueprint?.Buff);
                if (weapon == null || toggle.IsOn || toggle.IsStarted || !toggle.IsAvailable || ToggleExclusion(unit, toggle) != null ||
                    CombatMemory.PlayerOwnsToggle(unit, toggle) || CombatMemory.ToggleSwitchedThisRound(unit, toggle) ||
                    UserAbilityPolicy.SourceOf(ctx.Blocks, toggle) != BlockSource.None) continue;
                var slot = ToggleSlot(toggle);
                if (slot != ActionSlot.Free && !(slot == ActionSlot.Swift && ctx.HasSwift)) continue;
                claws = weapon;
                return toggle;
            }
            return null;
        }

        private static readonly Dictionary<BlueprintBuff, Kingmaker.Blueprints.Items.Weapons.BlueprintItemWeapon> s_BuffClaws =
            new Dictionary<BlueprintBuff, Kingmaker.Blueprints.Items.Weapons.BlueprintItemWeapon>();

        /// <summary>The claws a buff gives empty hands, or null (blueprints only, read once).</summary>
        internal static Kingmaker.Blueprints.Items.Weapons.BlueprintItemWeapon ClawsOf(BlueprintBuff buff)
        {
            if (buff == null) return null;
            if (s_BuffClaws.TryGetValue(buff, out var known)) return known;
            var claws = buff.GetComponent<EmptyHandWeaponOverride>()?.Weapon;
            return s_BuffClaws[buff] = IsClaw(claws) ? claws : null;
        }

        /// <summary>The unit stands in the empty set it switched to for claws, and they are gone. <paramref name="left"/>: the
        /// set it left (-1 when it is not in such a set), offered back while the claws are still there too.</summary>
        private static bool ClawsEnded(UnitEntityData unit, int current, out int left)
        {
            left = -1;
            if (!s_ClawSwitches.TryGetValue(unit.UniqueId, out var s)) return false;
            if (s.Claws != current)
            {
                // It is in another set again: a pending switch reads its own set until it has run, so only an old note goes.
                if (s.Left != current) s_ClawSwitches.Remove(unit.UniqueId);
                return false;
            }
            left = s.Left;
            return !IsClaw(unit.Body.EmptyHandWeapon?.Blueprint);
        }

        private static void NoteClawSwitch(UnitEntityData unit, int from, Candidate c)
        {
            if (c.ClawSet && s_ClawSwitches.Count < 64)
                s_ClawSwitches[unit.UniqueId] = new ClawSwitch { Claws = c.WeaponSetIndex, Left = from };
        }

        /// <summary>The damage a round the shield in hand keeps off the unit by its armour class.</summary>
        private static float ShieldWorth(TacticalContext ctx)
        {
            var armor = ctx.Unit.Body?.SecondaryHand?.MaybeShield?.ArmorComponent;
            if (armor == null) return 0f;
            int ac = 0;
            foreach (var m in ctx.Unit.Stats.AC.Modifiers)
                if (m?.ItemSource == armor || m?.ModDescriptor == Kingmaker.Enums.ModifierDescriptor.ShieldFocus) ac += Math.Max(0, m.ModValue);
            if (ac <= 0) return 0f;
            var def = DefenceOf(ctx, ctx.Unit);
            if (TryArmorProtectionFromQuote(def, ac, held: true, out float kept)) return Math.Max(0f, kept);
            return Math.Max(0f, ValueModel.ArmorGain(def.AttackIncoming, def.AttackHitChance, ac));
        }

        /// <summary>After the fight: a unit still in the empty set it took for its claws goes back to the set it left, as the
        /// action bar sets it. Nothing for a set the player chose since.</summary>
        internal static void RestoreWeaponSetsAfterClaws()
        {
            if (s_ClawSwitches.Count == 0) return;
            var party = Game.Instance?.Player?.PartyAndPets;
            if (party == null) return;
            foreach (var unit in party)
            {
                if (unit == null || !s_ClawSwitches.TryGetValue(unit.UniqueId, out var s)) continue;
                if (unit.IsInCombat || !unit.Commands.Empty || (unit.Body?.IsEquipmentSetChangeForbidden ?? true)) continue;
                s_ClawSwitches.Remove(unit.UniqueId);
                var body = unit.Body;
                if (body.CurrentHandEquipmentSetIndex != s.Claws || s.Left < 0 || s.Left >= body.HandsEquipmentSets.Count ||
                    body.HandsEquipmentSets[s.Left].IsEmpty()) continue;
                body.CurrentHandEquipmentSetIndex = s.Left;
                Main.Log($"[WeaponSet] {unit.CharacterName}: back to weapon set {s.Left + 1} after fighting with claws");
            }
        }

        /// <summary>
        /// ★ v1.0.3 review4 (user report): a character set to Ranged with only a melee weapon in hand fights with its spells and
        /// abilities from a distance. An attack that walks into melee is its last resort: taken only when nothing else is
        /// worth doing (it never stands idle), and never ahead of a spell. An enemy already in its reach it still strikes.
        /// </summary>
        private static void KeepOutOfMelee(TacticalContext ctx, List<Candidate> list)
        {
            if (!RoleRules.KeepsOutOfMelee(ctx.Settings.RangePreference, ctx.HasRangedWeapon)) return;
            foreach (var c in list)
            {
                if (c.Value <= RoleRules.LastResortValue || !c.Offensive || !(c.NeedsMove || c.MoveFirst || c.FullAttackApproach)) continue;
                bool melee = c.Kind == CandidateKind.WeaponAttack ||
                             c.Kind == CandidateKind.Ability && c.Ability != null && AbilityProfile.Get(c.Ability) is AbilityProfile p &&
                             (p.IsCharge || p.IsWeaponAttack && p.RangedShot == null && !p.RangedVolley);
                if (!melee) continue;
                c.Value = RoleRules.LastResortValue;
                if (c.Label != null && !c.Label.EndsWith(LastResortTag, StringComparison.Ordinal)) c.Label += LastResortTag;
            }
        }

        private const string LastResortTag = " [last resort: keeps its distance]";
    }
}
