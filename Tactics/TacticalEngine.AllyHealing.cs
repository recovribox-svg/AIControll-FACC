using CompanionAI_Pathfinder.Settings;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;

namespace CompanionAI_Pathfinder.Tactics
{
    // ★ v1.0.3 review2 (author request): the per-character switch "Do not heal allies" (CharacterSettings.NoAllyHealing).
    // Hit points this character would give another unit are worth nothing to it, whatever gives them: spells, scrolls, wands,
    // class abilities, a potion handed over, bringing up a downed ally, Breath of Life. Its own healing and the harm a heal does
    // to undead enemies keep their worth, so an area heal is used when those alone pay for it. Removing conditions, restoring
    // drained stats and buffs are not hit points; raising the dead has its own switch.
    public static partial class TacticalEngine
    {
        /// <summary>Hit points this unit would restore to <paramref name="recipient"/> count.</summary>
        internal static bool MayHeal(CharacterSettings settings, UnitEntityData healer, UnitEntityData recipient) =>
            settings == null || !settings.NoAllyHealing || ReferenceEquals(recipient, healer);

        /// <summary>The unit heals others at all (its own row; a summon's follows its summoner).</summary>
        internal static bool HealsOthers(UnitEntityData unit) => !(PureMagePolicy.SettingsFor(unit)?.NoAllyHealing ?? false);

        /// <summary>
        /// Nothing but a heal the switch rules out: skipped before any approach is planned. An ability that also removes a
        /// condition, restores stats or gives a buff is still scored for that.
        /// </summary>
        private static bool OnlyWithheldHeal(TacticalContext ctx, AbilityData ability, AbilityProfile profile, UnitEntityData target) =>
            !MayHeal(ctx.Settings, ctx.Unit, target) && !profile.IsAoE && profile.Chain == null && !ctx.Unit.IsEnemy(target) &&
            profile.TargetBuffs.Count == 0 && !profile.RemovesAnything && !profile.RestoresStatsOrLevels && !profile.Dispels &&
            HealsRecipient(ability, profile, target);
    }
}
