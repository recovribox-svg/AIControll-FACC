using System;
using System.Collections.Generic;
using System.Linq;
using CompanionAI_Pathfinder.Settings;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Items;
using Kingmaker.Items.Slots;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Commands.Base;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    // ★ v0.3.70 F2 (author request): a character set to "Mixed" range switches between its melee and its ranged weapon set
    // when the other one is clearly better here: the bow when nothing is in reach and walking in costs, the blade when an
    // enemy stands next to it and a shot would provoke. The game's own mob AI does it with BlueprintAiSwitchWeapon (the
    // Cambion's brain: "switch to melee when threatened", nothing back) and the move-action command UnitSwitchHandEquipmentSet;
    // here the engine prices both sets with the game's attack rules (CombatMath.EstimateWithWeapon for the inactive one) and
    // the switch competes with every other option. Both combat modes. ★ v1.0.3: a Melee or Ranged
    // preference switches only to the weapon it asks for. Not for Pure Mages, riders,
    // polymorphed units, or within a round of the last switch.
    public static partial class TacticalEngine
    {
        private const int MaxSwitchTargets = 6;
        private static readonly Dictionary<string, int> s_LastSetSwitch = new Dictionary<string, int>(StringComparer.Ordinal);
        private static int s_SetSwitchFight = -1;

        /// <summary>A set to compare with the one in hand. Claws: the empty set, fought with natural weapons.</summary>
        private struct SetOption
        {
            public int Index;
            public ItemEntityWeapon Weapon;
            public bool Claws;
            public string Toggle;   // the claw toggle that has to go on first
        }

        private static readonly List<SetOption> s_SetOptions = new List<SetOption>(3);

        private static void AddWeaponSetCandidate(TacticalContext ctx, List<Candidate> list)
        {
            var unit = ctx.Unit;
            if (PureMagePolicy.IsActive(ctx.Settings) || !ctx.HasMove ||
                ctx.Permissions.MovementOnly || unit.RiderPart != null || ctx.Enemies.Count == 0) return;
            var body = unit.Body;
            if (body == null || body.IsPolymorphed || body.IsEquipmentSetChangeForbidden || !unit.CanChangeWeaponSet()) return;
            if (s_SetSwitchFight != CombatMemory.Fight) { s_SetSwitchFight = CombatMemory.Fight; s_LastSetSwitch.Clear(); s_CurrentPrice.Clear(); }
            int current = body.CurrentHandEquipmentSetIndex;
            // ★ v1.0.3 review4: claws the engine switched to have ended - back to the weapon without waiting out the hold.
            bool clawsEnded = ClawsEnded(unit, current, out int returnTo);
            if (!clawsEnded && s_LastSetSwitch.TryGetValue(unit.UniqueId, out int last) && ctx.Round - last < 2) return;

            bool currentRanged = body.PrimaryHand?.MaybeWeapon?.Blueprint?.IsRanged ?? false;
            var sets = body.HandsEquipmentSets;
            var options = s_SetOptions;
            options.Clear();
            bool offersOther = WeaponSetRules.Offered(ctx.Settings.RangePreference, currentRanged);
            for (int i = 0; offersOther && i < sets.Count; i++)
            {
                if (i == current || sets[i] == null || sets[i].IsEmpty()) continue;
                // ★ features3 review (author report): the item in the slot, not WeaponSlot.MaybeWeapon - that getter gives the
                // empty-hand weapon (unarmed, natural) for every slot that is not active, and an inactive set's slots never are.
                // Every other set read as natural weapons only, so no switch was ever offered, whatever its weapon (darts,
                // javelins, crossbows, throwing axes, bows, sling staves: all of the game's Ranged attack type).
                var w = InactiveSetWeapon(sets[i]);
                if (w?.Blueprint == null || w.Blueprint.IsRanged == currentRanged || w.Blueprint.IsNatural) continue;
                options.Add(new SetOption { Index = i, Weapon = w });
                break;
            }
            if (returnTo >= 0 && returnTo < sets.Count && options.All(o => o.Index != returnTo) &&
                InactiveSetWeapon(sets[returnTo]) is ItemEntityWeapon held)
                options.Add(new SetOption { Index = returnTo, Weapon = held });
            if (ClawOption(ctx, current, out var clawOption)) options.Add(clawOption);
            if (options.Count == 0)
            {
                // ★ v0.3.70 features review: neither playtest offered a switch; say once a session why it cannot apply.
                // ★ features3 review: not for a creature fighting with natural weapons (it has no weapon sets to speak of),
                // and once per summon kind (each Summoned Dog and Cambion printed its own line).
                if (ctx.Settings.RangePreference != RangePreference.Mixed || (body.PrimaryHand?.MaybeWeapon?.Blueprint?.IsNatural ?? true)) return;
                string who = GameInterface.SummonControl.IsOrdinarySummon(unit) ? unit.Blueprint.AssetGuid.ToString() : unit.UniqueId;
                ReportOnce($"weaponset-none|{who}", () =>
                    $"[WeaponSet] {unit.CharacterName}: Mixed range, but no other weapon set holds a " +
                    $"{(currentRanged ? "melee" : "ranged")} weapon ({sets.Count} set(s), current {current + 1}: " +
                    $"{body.PrimaryHand?.MaybeWeapon?.Name ?? "empty"}) - no switch to offer");
                return;
            }

            bool realTime = CombatMemory.IsRealTime;
            // What the current weapon can do: from here, and at best (a walk to the enemy included).
            // ★ features6 review: whether or not this moment's actions allow it. Camellia switched sets seven times in the
            // features6 log, each time with her standard action spent (after Grease, Inspired Rage) and each time "against 0":
            // real time lists the current weapon's options during the cooldown but they were skipped as unaffordable, and
            // turn-based builds none once the standard action is spent. Her greataxe's Move+Attack was 10.8 a moment earlier
            // against the crossbow's 3.4. In-place attacks the switch must beat now stay those it could make now.
            float currentBest = 0f, currentHere = 0f;
            bool priced = false;
            foreach (var c in list)
            {
                if (c.Kind != CandidateKind.WeaponAttack) continue;
                priced = true;
                currentBest = Math.Max(currentBest, c.Value);
                if (!c.NeedsMove && !c.MoveFirst && Affordable(ctx, c)) currentHere = Math.Max(currentHere, c.Value);
            }
            // Turn-based, once the standard action is spent this turn's earlier price stands; with none, no fair comparison.
            if (!WeaponSetRules.CurrentPrice(priced, currentBest, PricedThisRound(unit, current, ctx.Round), out currentBest)) return;
            if (priced) NoteCurrentPrice(unit, current, ctx.Round, currentBest);

            Vector3 eye = unit.EyePosition - unit.Position;
            // ★ v1.0.3 review4: a shield put away for claws is charged at what its armour class keeps off the unit now.
            float shield = options.Any(o => o.Claws) ? ShieldWorth(ctx) : 0f;
            // ★ v0.5.0 audit (LOGIC-02): dominated allies are spared from weapon attacks, so never spend a move action
            // switching weapon sets for a turned ally (CandidateKind.WeaponSet has Target == null and bypassed SparesTurnedAlly).
            var enemies = ctx.Enemies.Where(e => !CombatMath.IsDisabled(e) && !ctx.TurnedAllies.Contains(e))
                                     .OrderBy(e => HorizontalDistance(unit.Position, e.Position)).Take(MaxSwitchTargets).ToList();
            foreach (var option in options)
            {
            var weapon = option.Weapon;
            int index = option.Index;
            float altFull = 0f, altNow = 0f;
            UnitEntityData best = null;
            foreach (var enemy in enemies)
            {
                var full = CombatMath.EstimateWithWeapon(unit, enemy, weapon, full: true, bothHands: option.Claws);
                if (full == null) continue;
                bool inReach = weapon.Blueprint.IsRanged
                    ? UnitCommand.IsUnitCloseEnough(enemy.Position, unit.Position, unit.Position + eye, full.Reach, true, 0f)
                    : InRangeNow(unit, enemy.Position, full.Reach, true);
                if (!inReach) continue;
                float roleWeight = RoleWeight(ctx, RoleCategory.Damage) * PreferenceWeight(ctx, weapon.Blueprint.IsRanged);
                float wake = WakeFactor(enemy, full.ExpectedDamage);
                float fullValue = DamageValue(enemy, full.ExpectedDamage, full.AnyHitChance) * roleWeight * wake;
                float nowValue = 0f;
                // ★ features6 review: an attack after the switch this turn needs the standard action (Camellia switched after
                // Inspired Rage and was credited a shot she could not take).
                if (!realTime && ctx.HasStandard)
                {
                    var single = CombatMath.EstimateWithWeapon(unit, enemy, weapon, full: false);
                    if (single != null) nowValue = DamageValue(enemy, single.ExpectedDamage, single.AnyHitChance) * roleWeight * wake;
                }
                // A shot from melee provokes (ranged attack rolls), the switch included: priced as for the bow already in hand.
                if (weapon.Blueprint.IsRanged)
                {
                    var provoke = AttackRollProvokeRisk(ctx, unit.Position, full.Attacks);
                    if (provoke != null)
                    {
                        fullValue = fullValue * (1f - provoke.StopChance) - provoke.Cost;
                        var once = AttackRollProvokeRisk(ctx, unit.Position, 1);
                        if (once != null) nowValue = nowValue * (1f - once.StopChance) - once.Cost;
                    }
                }
                if (fullValue > altFull) { altFull = fullValue; best = enemy; }
                altNow = Math.Max(altNow, nowValue);
            }
            if (best == null) continue;
            if (option.Claws) altFull = Math.Max(0f, altFull - shield);
            float rounds = ValueModel.Horizon(ctx.ExpectedRounds - 1f, 2f);
            float value = ValueModel.WeaponSetSwitchWorth(altNow, altFull, currentBest, rounds);
            if (value < MinQuickValue || value <= currentHere) continue;
            list.Add(new Candidate
            {
                // No target and not offensive: the switch itself touches nobody (no cast watch, no "attacks from here").
                Kind = CandidateKind.WeaponSet, Slot = ActionSlot.Move, WeaponSetIndex = index, Value = value, ClawSet = option.Claws,
                Label = $"Switch to {(option.Claws ? "claws, empty" : weapon.Blueprint.IsRanged ? "ranged" : "melee")} weapon set {index + 1} " +
                        $"({weapon.Name}{(option.Toggle == null ? "" : ", with " + option.Toggle)}{(shield > 0f && option.Claws ? $", shield lost -{shield:0.#}/rd" : "")}) for " +
                        $"{best.CharacterName} ({altFull:0.#}/rd against {currentBest:0.#} with {body.PrimaryHand?.MaybeWeapon?.Name ?? "the current set"})",
                Key = $"weaponset:{index}"
            });
            }
        }

        private struct CurrentWeaponPrice
        {
            public int Set, Round;
            public float Value;
        }

        /// <summary>★ features6 review: the current weapon's best option the last time it was priced, per unit (this fight).</summary>
        private static readonly Dictionary<string, CurrentWeaponPrice> s_CurrentPrice = new Dictionary<string, CurrentWeaponPrice>(StringComparer.Ordinal);

        private static float? PricedThisRound(UnitEntityData unit, int set, int round)
        {
            if (s_SetSwitchFight != CombatMemory.Fight) return null;   // cleared with the switch rounds
            return s_CurrentPrice.TryGetValue(unit.UniqueId, out var p) && p.Set == set &&
                   WeaponSetRules.Fresh(p.Round, round, CombatMemory.IsRealTime) ? p.Value : (float?)null;
        }

        private static void NoteCurrentPrice(UnitEntityData unit, int set, int round, float value)
        {
            if (s_CurrentPrice.Count >= 256 && !s_CurrentPrice.ContainsKey(unit.UniqueId)) return;
            s_CurrentPrice[unit.UniqueId] = new CurrentWeaponPrice { Set = set, Round = round, Value = value };
        }

        /// <summary>
        /// ★ features3 review: the weapon an inactive weapon set holds - its main hand's, else its off hand's - read from the
        /// slots' items (a shield is not a weapon). Null when it holds no weapon.
        /// </summary>
        internal static ItemEntityWeapon InactiveSetWeapon(Kingmaker.Items.HandsEquipmentSet set)
        {
            if (set == null) return null;
            return set.PrimaryHand?.MaybeItem as ItemEntityWeapon ?? set.SecondaryHand?.MaybeItem as ItemEntityWeapon;
        }

        /// <summary>The switch still applies: the same set to switch to, not empty, and the game allows a change now.</summary>
        private static bool ValidateWeaponSetIssue(UnitEntityData unit, Candidate c, out string failure)
        {
            failure = null;
            try
            {
                var body = unit.Body;
                if (c.WeaponSetIndex < 0 || c.WeaponSetIndex >= body.HandsEquipmentSets.Count || c.WeaponSetIndex == body.CurrentHandEquipmentSetIndex ||
                    body.HandsEquipmentSets[c.WeaponSetIndex].IsEmpty() != c.ClawSet || body.IsPolymorphed || body.IsEquipmentSetChangeForbidden ||
                    !unit.CanChangeWeaponSet())
                {
                    failure = "weapon set no longer available to switch to";
                    return false;
                }
                if (s_SetSwitchFight != CombatMemory.Fight) { s_SetSwitchFight = CombatMemory.Fight; s_LastSetSwitch.Clear(); s_CurrentPrice.Clear(); }
                if (s_LastSetSwitch.Count < 256) s_LastSetSwitch[unit.UniqueId] = CombatMemory.Round;
                NoteClawSwitch(unit, body.CurrentHandEquipmentSetIndex, c);
                return true;
            }
            catch (Exception ex)
            {
                failure = "weapon set unreadable: " + ex.Message;
                return false;
            }
        }
    }
}
