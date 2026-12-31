using System;
using Kingmaker.Items;

namespace CompanionAI_Pathfinder.Tactics
{
    // ★ v1.0.5 (choices2 playtest log): a buff's damage bonus was counted on "expected damage / one hit of the first weapon" hits.
    // Against damage reduction the first weapon's hit can be nearly nothing while the other limbs do the work: a Coloxus was
    // read as landing 38 and 68 hits a round, Bull's Strength on it was worth 36.6 and 89.9 (more than any attack), and Lann
    // walked after it three times to cast it. Hits and what extra physical damage adds are now read from the routine's own
    // attack lines, already in this frame's quote: no rule, routine or actor is read again.
    public static partial class CombatMath
    {
        /// <summary>
        /// The hits a round behind <paramref name="quote"/>, each counted with its critical extra: per attack line, its chance to be
        /// made and to hit. The attacks times the first one's hit chance when the quote has no lines of its own.
        /// </summary>
        internal static float HitsPerRound(WeaponAttackEstimate quote)
        {
            if (quote == null) return 0f;
            var lines = (quote.RoutineIdentity as AttackRoutine)?.Lines;
            if (lines == null || quote.LineHits == null || quote.LineHits.Length != lines.Count)
                return Math.Max(0, quote.Attacks) * Math.Max(0f, quote.FirstHitChance);
            float hits = 0f;
            for (int i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                float made = LineMade(quote, i);
                if (!(made > 0f)) continue;
                hits += ValueModel.LineHits(quote.LineHits[i] / made, made, line.ThreatChance, line.CritMultiplier, line.Keep);
            }
            return hits;
        }

        /// <summary>★ v1.0.6 (audit 13): the attacks of the routine that hit, or that hit critically: what a strike paid by the hit costs.</summary>
        internal static float LandedPerRound(WeaponAttackEstimate quote, bool critical)
        {
            if (quote == null) return 0f;
            var lines = (quote.RoutineIdentity as AttackRoutine)?.Lines;
            if (lines == null || quote.LineHits == null || quote.LineHits.Length != lines.Count)
                return quote.Attacks * quote.FirstHitChance * (critical ? 0.1f : 1f);
            float landed = 0f;
            for (int i = 0; i < lines.Count; i++) landed += quote.LineHits[i] * (critical ? lines[i].ThreatChance : 1f);
            return landed;
        }

        /// <summary>
        /// What <paramref name="damage"/> more (or less) physical damage on every hit is worth a round against the quote's target:
        /// each line repriced through its own damage reduction, physical share, hit chance and critical range.
        /// <paramref name="firstOnly"/>: the first attack alone.
        /// </summary>
        internal static float PhysicalDamageGain(WeaponAttackEstimate quote, float damage, bool firstOnly)
        {
            if (quote == null || damage == 0f || float.IsNaN(damage)) return 0f;
            var lines = (quote.RoutineIdentity as AttackRoutine)?.Lines;
            if (lines == null || quote.LineHits == null || quote.LineHits.Length != lines.Count)
                return (firstOnly ? quote.FirstHitChance : HitsPerRound(quote)) * damage * quote.FirstPhysicalFactor;
            float gain = 0f;
            for (int i = 0; i < lines.Count; i++)
            {
                if (firstOnly && lines[i].Index != 0) continue;
                float made = LineMade(quote, i);
                if (!(made > 0f)) continue;
                gain += made * (ExpectedWeaponLine(lines[i], 0, damage, quote.RoutineLands, out _, out _) -
                                ExpectedWeaponLine(lines[i], 0, 0f, quote.RoutineLands, out _, out _));
            }
            return gain;
        }

        /// <summary>★ v1.0.6 (audit 11): the same for a change that depends on the attack's weapon.</summary>
        internal static float PhysicalDamageGain(WeaponAttackEstimate quote, Func<ItemEntityWeapon, float> damage)
        {
            if (quote == null) return 0f;
            var lines = (quote.RoutineIdentity as AttackRoutine)?.Lines;
            if (lines == null || quote.LineHits == null || quote.LineHits.Length != lines.Count) return PhysicalDamageGain(quote, damage(quote.Weapon), false);
            float gain = 0f;
            for (int i = 0; i < lines.Count; i++)
            {
                float made = LineMade(quote, i), more = made > 0f ? damage(lines[i].Weapon) : 0f;
                if (more == 0f || float.IsNaN(more)) continue;
                gain += made * (ExpectedWeaponLine(lines[i], 0, more, quote.RoutineLands, out _, out _) -
                                ExpectedWeaponLine(lines[i], 0, 0f, quote.RoutineLands, out _, out _));
            }
            return gain;
        }

        /// <summary>The chance the routine is still running when the line's attack comes (a grapple ends it).</summary>
        private static float LineMade(WeaponAttackEstimate quote, int line) =>
            quote.LineHits[line] + (quote.LineMisses != null && line < quote.LineMisses.Length ? quote.LineMisses[line] : 0f);
    }
}
