// ★ v1.0.3 (user feedback, issue 1; v1.0.2 playtest log): how long a control on an enemy is expected to hold, and what a control that
// takes an enemy over to the caster's side is worth near the end of a fight. Pure rules, unit-tested.
// Evidence: Command Undead (Will save each round, a pass ends it: CommandUndeadIntelligentBuff, NewRound) was priced as three
// certain rounds of hard control, and cast on the last enemy standing, where it only delays the end of the fight.
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class ControlHoldRules
    {
        /// <summary>
        /// The rounds a control is expected to hold of the <paramref name="rounds"/> it could: with a re-save each round that ends
        /// it, round k counts while every save before it failed (ValueModel.HeldRounds). An unread chance (NaN) keeps the rounds.
        /// </summary>
        public static float Held(float rounds, float passChance)
        {
            if (!(rounds > 0f)) return 0f;
            return float.IsNaN(passChance) ? rounds : ValueModel.HeldRounds(rounds, passChance);
        }

        /// <summary>
        /// The rounds a taken-over enemy (ChangeFaction) helps: while the party still fights the others. Afterwards it is all that
        /// is left, and holding it only delays the end of the fight. The fight's expected rounds, by the others' share of the
        /// enemies' hit points: none when it is the last one.
        /// </summary>
        public static float TurnedRounds(float rounds, float expectedRounds, float ownHp, float allHp)
        {
            if (!(rounds > 0f) || !(expectedRounds > 0f) || !(allHp > 0f)) return 0f;
            float others = Math.Max(0f, allHp - Math.Max(0f, ownHp)) / allHp;
            return Math.Min(rounds, expectedRounds * others);
        }

        /// <summary>
        /// A unique mark (the game keeps one copy a caster) may go to another enemy while its holder can still fight. A mark that
        /// spends something never leaves its holder; a free one only for a clearly better enemy and once it has settled, as a
        /// unique buff moves between allies (ValueModel.BuffSwitchGain / UniqueMoveAllowed; without the override: an enemy is not
        /// about to lose the mark's worth, it is attacked). Returns what the move gains, 0 to stay.
        /// </summary>
        public static float MarkMoveGain(bool costsNothing, float newWorth, float heldWorth, int? roundsSincePlaced)
        {
            if (!costsNothing) return 0f;
            if (roundsSincePlaced.HasValue && roundsSincePlaced.Value < ValueModel.UniqueSettleRounds) return 0f;
            return ValueModel.BuffSwitchGain(newWorth, heldWorth);
        }
    }
}
