// ★ v1.0.7 (v1.0.6 playtest): how long a cast really takes to go off in real time. UnitUseAbility.m_CastTime (2 s, 6 s for a
// full-round spell) is the time the whole animation is stretched to, not the time of the cast itself: the act event lies inside
// the cast clip, which starts m_CastTime less its length after the cast does, and UnitAnimationActionCastSpell.OnStart skips the
// wind-up altogether when the creature has none or too little time for one. A Brimorak's Fireball went off 1.2 s before its
// forecast in every fight, so its aim point, its re-checks and the time left to break it were all wrong.
// The clips are not readable before the cast, so the time is measured: from the command's start to its act, per animation set,
// cast style and native cast time. Until a cast of a kind has been seen the native time stands.
using System;
using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.UnitLogic.Commands.Base;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>The measured cast times of the session (game side; the arithmetic is <see cref="CastClockRules"/>).</summary>
    internal static class CastClock
    {
        private const int MaxKinds = 256;
        private static readonly Dictionary<(int Set, int Style, int Native), float> Measured =
            new Dictionary<(int, int, int), float>();

        /// <summary>The seconds from the start of <paramref name="caster"/>'s cast of <paramref name="ability"/> to it going off.</summary>
        internal static float Seconds(UnitEntityData caster, AbilityData ability, float native)
        {
            if (Measured.Count == 0 || !KeyOf(caster, ability, native, out var key)) return native;
            return Measured.TryGetValue(key, out float seconds) ? seconds : native;
        }

        /// <summary>A cast has gone off (IUnitCommandActHandler): real time only, where nothing caps or speeds it up.</summary>
        internal static void Note(UnitCommand command)
        {
            try
            {
                if (!(command is UnitUseAbility use) || use.Cutscene || use.Result == UnitCommand.ResultType.Fail) return;
                if (!CombatMemory.IsRealTime || !(use.Executor?.IsInCombat ?? false)) return;
                float native = BurstWatch.NativeCastTime(use, -1f);
                float seconds = use.TimeSinceStart;
                if (!CastClockRules.Plausible(seconds, native) || !KeyOf(use.Executor, use.Ability, native, out var key)) return;
                if (Measured.TryGetValue(key, out float before))
                {
                    Measured[key] = CastClockRules.Blend(before, seconds);
                    return;
                }
                if (Measured.Count >= MaxKinds) return;
                Measured[key] = seconds;
                Main.Verbose($"[Burst] {use.Executor.CharacterName}: {use.Ability?.Name} went off {seconds:0.00} s after it started " +
                             $"(the game's cast time {native:0.0} s); casts of this kind are timed by it from now on");
            }
            catch (Exception ex) { Main.Verbose($"[Burst] cast time: {ex.Message}"); }
        }

        private static bool KeyOf(UnitEntityData caster, AbilityData ability, float native, out (int, int, int) key)
        {
            key = default;
            try
            {
                var view = caster?.View;
                if (view == null || ability?.Blueprint == null) return false;
                var manager = view.AnimationManager;
                if (manager == null || manager.AnimationSet == null) return false;
                key = (manager.AnimationSet.GetInstanceID(), (int)ability.Blueprint.Animation, CastClockRules.NativeKey(native));
                return true;
            }
            catch { return false; }
        }
    }
}
