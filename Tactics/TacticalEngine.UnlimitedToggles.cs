using System;
using System.Linq;
using System.Runtime.CompilerServices;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Settings;
using Kingmaker;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.FactLogic;

namespace CompanionAI_Pathfinder.Tactics
{
    // ★ v1.0.6 review2 (player request): "if a character has unlimited rage/singing, it does not leave them in that state when
    // out of combat". Two things ended it: the end-of-fight clean-up here (CombatMemory.SwitchOffAiToggles) and the game
    // itself, which stops a toggle with DeactivateIfCombatEnded at its first new round out of combat (ActivatableAbility.
    // OnNewRound). With the setting on (ModSettings.KeepUnlimitedToggles) neither ends one that costs nothing, so it is
    // already running when the next fight starts and no action is spent on it.
    //   - "Costs nothing" is read from the toggle and its owner's facts (Limitless Rage, a mod's unlimited performance), never
    //     from a list of names.
    //   - A rage is different: the game starts one that is switched on by itself as a fight begins, without an action
    //     (ActivateOnCombatStarts), and rests it in between. Its switch is left on, and nothing of its cost (armour class, no
    //     spells) is carried around out of combat.
    //   - Nothing is ever started out of combat: what runs is left running. Switching it off by hand ends it as always.
    //   - The game keeps ticking it, so a capital, a rest or the setting being switched off end it at its next round.
    public static partial class TacticalEngine
    {
        private sealed class KeepVerdict { public double Until; public bool Keep; }
        private static readonly ConditionalWeakTable<ActivatableAbility, KeepVerdict> s_KeepVerdicts =
            new ConditionalWeakTable<ActivatableAbility, KeepVerdict>();
        /// <summary>The game asks for some toggles every frame; an answer holds this long (seconds).</summary>
        private const double KeepVerdictSeconds = 1.0;

        /// <summary>The running toggle stays on out of combat (the setting, who drives it, its cost and what it does).</summary>
        /// <param name="fightOver">Asked as the fight ends, when the unit may not have left combat yet: read afresh.</param>
        internal static bool KeepsAfterFight(ActivatableAbility toggle, bool fightOver = false)
        {
            var unit = toggle?.Owner?.Unit;
            if (unit == null || !toggle.IsOn) return false;
            // One the game starts with each fight keeps its switch on; between fights the game rests it.
            if (toggle.Blueprint.ActivateOnCombatStarts ? !fightOver : !toggle.IsStarted) return false;
            var settings = ModSettings.Instance;
            bool inCombat = !fightOver && unit.IsInCombat;
            if (!Main.Enabled || settings == null || !settings.KeepUnlimitedToggles || inCombat) return false;
            double now = Game.Instance?.TimeController?.RealTime.TotalSeconds ?? 0d;
            var verdict = s_KeepVerdicts.GetOrCreateValue(toggle);
            if (!fightOver && now < verdict.Until && verdict.Until - now <= KeepVerdictSeconds) return verdict.Keep;
            bool keep = false;
            try
            {
                keep = UnlimitedToggleRules.Allowed(settings.KeepUnlimitedToggles, settings.AiManagesToggles, inCombat,
                                                    Game.Instance?.Player?.CapitalPartyMode ?? false, IsPartyDriven(unit)) &&
                       KeepRefusal(unit, toggle) == null && !ModInterop.BuffItEndsAfterFight(unit, toggle);
            }
            catch (Exception ex) { Main.Verbose($"[Toggle] keep after fight {toggle.Name}: {ex.Message}"); }
            verdict.Keep = keep;
            verdict.Until = now + KeepVerdictSeconds;
            return keep;
        }

        private static bool IsPartyDriven(UnitEntityData unit) =>
            !SummonControl.IsOrdinarySummon(unit) && CustomBrainPatch.ShouldControlUnit(unit);

        /// <summary>Why this toggle does not stay on after a fight, or null when it does.</summary>
        internal static string KeepRefusal(UnitEntityData unit, ActivatableAbility toggle)
        {
            var facts = KeepFactsOf(toggle.Blueprint);
            facts.Free = IsFreeFor(toggle.Blueprint, f => unit.Descriptor.HasFact(f)) &&
                         !(toggle.SourceItem != null && toggle.SourceItem.IsSpendCharges);
            // Only what is still possible is read further.
            if (UnlimitedToggleRules.WhyNot(facts) is string why) return why;
            facts.StopsCaster = StopsACaster(unit, toggle);
            facts.Blocked = UserAbilityPolicy.Blocks(unit, toggle);
            return UnlimitedToggleRules.WhyNot(facts);
        }

        /// <summary>What the blueprint alone says (everything but the cost, the casters around and the lists).</summary>
        internal static UnlimitedToggleRules.Facts KeepFactsOf(BlueprintActivatableAbility bp)
        {
            var facts = new UnlimitedToggleRules.Facts();
            var buff = bp?.Buff;
            if (buff == null) return facts;
            var p = ProfileOf(bp);
            facts.Lasting = !bp.IsTargeted && !bp.HiddenInUI && !bp.ActivateOnUnitAction &&
                            (bp.ActivateWithUnitCommand ? p.Excluded == null : p.Instant == InstantKind.Effect) &&
                            ModeOf(bp).Excluded != null && MagusMechanics.Kind(bp) == MagusMechanics.Mode.None &&
                            bp.GetComponent<ActivatableAbilityVariants>() == null;
            facts.TradeOff = bp.Group != ActivatableAbilityGroup.Rage && p.Area == null &&
                             Analysis.BuffPartsReader.Read(p.SelfBuff ?? buff).Parts.Any(x => x.Fixed < 0);
            facts.FightOnly = bp.OnlyInCombat || bp.Group == ActivatableAbilityGroup.Judgment ||
                              bp.GetComponent<ActivatableAbilityUnitCommand>() != null ||
                              buff.GetComponent<Kingmaker.UnitLogic.FactLogic.RemoveBuffIfPartyNotInCombat>() != null;
            facts.Helps = p.Area != null
                ? p.AreaAllies && p.Grants.Any(g => !HarmfulGrant(g) && Analysis.BuffPartsReader.Read(g.Buff).Parts.Count > 0)
                : Analysis.BuffPartsReader.Read(p.SelfBuff ?? buff).Parts.Count > 0 || p.Grants.Any(g => !HarmfulGrant(g));
            return facts;
        }

        /// <summary>
        /// Nothing is spent by <paramref name="bp"/> for an owner with these facts: it has no cost, one that is never taken,
        /// or one a fact makes free. A cost of a kind the engine does not read is not assumed away.
        /// </summary>
        internal static bool IsFreeFor(BlueprintActivatableAbility bp, Func<Kingmaker.Blueprints.Facts.BlueprintUnitFact, bool> owns)
        {
            foreach (var spend in SpendsOf(bp))
            {
                if (!(spend is ActivatableAbilityResourceLogic logic)) return false;
                if (logic.SpendType == ActivatableAbilityResourceLogic.ResourceSpendType.None) continue;
                if (!TryToggleUnitCost(logic, owns, TttSpendRules.Value, out int cost) || cost > 0) return false;
            }
            return true;
        }

        /// <summary>Tabletop Tweaks prices toggles its own way (read once: Harmony patches do not change during play).</summary>
        private static readonly Lazy<bool> TttSpendRules = new Lazy<bool>(() =>
        {
            try { KnownToggleSpendPatches(out bool ttt); return ttt; }
            catch { return false; }
        });

        /// <summary>The toggle forbids the spells of a party member with a spellbook: its owner, or one its area reaches.</summary>
        private static bool StopsACaster(UnitEntityData owner, ActivatableAbility toggle)
        {
            var p = ProfileOf(toggle.Blueprint);
            if (p.ForbidsSpells && HasSpells(owner) && !(p.ForbidIgnore?.Feature != null && owner.Descriptor.HasFact(p.ForbidIgnore.Feature)))
                return true;
            foreach (var member in Game.Instance.Player.PartyAndPets)
            {
                if (member?.Buffs == null || !HasSpells(member)) continue;
                foreach (var buff in member.Buffs.RawFacts)
                {
                    var forbid = buff?.Blueprint == null ? null : BlueprintExtenstions.GetComponent<ForbidSpellCasting>(buff.Blueprint);
                    if (forbid == null || forbid.IgnoreFeature != null && member.Descriptor.HasFact(forbid.IgnoreFeature)) continue;
                    if (buff == toggle.AppliedBuff || buff.Context?.MaybeCaster == owner &&
                        (buff.Context.Root?.AssociatedBlueprint == toggle.Blueprint || buff.Context.Root == toggle.AppliedBuff?.Context?.Root))
                        return true;
                }
            }
            return false;
        }

        private static bool HasSpells(UnitEntityData unit)
        {
            foreach (var book in unit.Descriptor.Spellbooks)
                if (book != null && book.MaxSpellLevel > 0) return true;
            return false;
        }
    }
}
