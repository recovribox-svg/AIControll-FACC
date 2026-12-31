using CompanionAI_Pathfinder.Settings;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;

namespace CompanionAI_Pathfinder.Tactics
{
    // ★ v1.0.6 review2 (player request): the per-character switch "Do not buff allies" (CharacterSettings.NoAllyBuffing), the
    // counterpart of "Do not heal allies". What a buff would give another unit is worth nothing to this character, whatever
    // gives it: spells, hexes and other class abilities, scrolls, wands, a potion handed over, songs and auras. What it takes
    // from another unit (a rage that stops an ally's spells) still counts, and so does everything the buff does for itself: an
    // area buff is used when its own share alone pays for the cast.
    // Not buffs: hit points, removing a condition, restoring drained stats, ending a hold on an ally (Remove Fear on a
    // frightened one, Unbreakable Heart on a dominated one) and what weakens an enemy. Protection given in advance is a buff,
    // also when it answers an enemy's own spells (Protection from Evil, Freedom of Movement: TacticalEngine.CounterBuffs.cs).
    public static partial class TacticalEngine
    {
        /// <summary>What a buff gives <paramref name="recipient"/> counts for this unit.</summary>
        internal static bool MayBuff(CharacterSettings settings, UnitEntityData giver, UnitEntityData recipient) =>
            settings == null || !settings.NoAllyBuffing || ReferenceEquals(recipient, giver);

        /// <summary>
        /// Nothing but a buff the switch rules out: skipped before any approach is planned. Anything else the ability does
        /// (healing, a cleanse, a freed ally, damage, an aura around the bearer) is still scored.
        /// </summary>
        private static bool OnlyWithheldBuff(TacticalContext ctx, AbilityProfile profile, UnitEntityData target) =>
            !MayBuff(ctx.Settings, ctx.Unit, target) && !profile.IsAoE && profile.Chain == null && !ctx.Unit.IsEnemy(target) &&
            (profile.TargetBuffs.Count > 0 || profile.Enchants) && !profile.HarmfulEffects && !profile.DealsDamage &&
            profile.CasterBuffs.Count == 0 && profile.Heals.Count == 0 && profile.Auras.Count == 0 && profile.Extensions.Count == 0 &&
            profile.LastBreath == null && !profile.IsResurrection && !profile.Summons && !profile.RemovesAnything &&
            !profile.RestoresStatsOrLevels && !profile.Dispels && !profile.HealsBurn && !SuppressesOnRecipient(profile);

        /// <summary>The buff stops its bearer's spells: its price is asked of every ally it reaches, whoever may be buffed.</summary>
        private static bool StopsSpells(Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff buff) =>
            buff != null && BlueprintExtenstions.GetComponent<Kingmaker.UnitLogic.FactLogic.ForbidSpellCasting>(buff) != null;
    }
}
