using System;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ v1.0.4: what a weapon property, a quiver or an attack feat changes in one attack of a routine. Additions and removals
    /// are signed, so a set of changes is the sum of its parts. No game types, no allocation.
    /// </summary>
    public struct WeaponChange
    {
        /// <summary>Attack roll, and armour class the target loses against this attack.</summary>
        public float Attack, ArmorDrop;
        /// <summary>Weapon damage before the target's damage reduction, multiplied by a critical (an enhancement bonus).</summary>
        public float Flat;
        /// <summary>Damage of a hit after the target's defences, multiplied by a critical (what the present estimate holds of a
        /// packet that is on, or what a material gives back of the damage reduction).</summary>
        public float PerHit;
        /// <summary>★ v1.0.6: the part of a hit a material, an alignment, ghost touch or the enhancement gets past the target's
        /// defences, multiplied by a critical. The enhancement's part comes in by <see cref="Joined"/>: what one of them already
        /// gets through, the other does not get through again.</summary>
        public float Through;
        /// <summary>★ v1.0.6: enhancement bonus, and enchantment in all, more or fewer on the weapon.</summary>
        public int Enhancement, Magic;
        /// <summary>Damage of a hit after the target's defences that a critical does not multiply (energy, bane, alignment
        /// dice: the game multiplies a weapon's first packet only).</summary>
        public float Extra;
        /// <summary>Further physical damage before damage reduction that a critical does not multiply.</summary>
        public float ExtraPhysical;
        /// <summary>Damage added on a confirmed critical, for each step of the multiplier above one.</summary>
        public float Burst;
        /// <summary>+1: the critical range doubles; -1: it goes back.</summary>
        public int Keen;
        public int CritMultiplier;
        /// <summary>Attacks more (or fewer) at the first attack's bonus.</summary>
        public float Attacks;
        /// <summary>More than 0: the attack always misses this target.</summary>
        public int Misses;
        /// <summary>More than 0: concealment does not matter to the attack.</summary>
        public int IgnoresConcealment;

        public void Add(in WeaponChange o, float sign = 1f)
        {
            int s = sign < 0f ? -1 : 1;
            Attack += sign * o.Attack; ArmorDrop += sign * o.ArmorDrop; Flat += sign * o.Flat; PerHit += sign * o.PerHit;
            Through += sign * o.Through; Enhancement += s * o.Enhancement; Magic += s * o.Magic;
            Extra += sign * o.Extra; ExtraPhysical += sign * o.ExtraPhysical; Burst += sign * o.Burst; Attacks += sign * o.Attacks;
            Keen += s * o.Keen; CritMultiplier += s * o.CritMultiplier; Misses += s * o.Misses;
            IgnoresConcealment += s * o.IgnoresConcealment;
        }

        public bool IsNothing => Attack == 0f && ArmorDrop == 0f && Flat == 0f && PerHit == 0f && Through == 0f && Magic == 0 && Extra == 0f && ExtraPhysical == 0f &&
                                 Burst == 0f && Attacks == 0f && Keen == 0 && CritMultiplier == 0 && Misses == 0 && IgnoresConcealment == 0;
    }

    /// <summary>One attack as the routine already read it.</summary>
    public struct WeaponLine
    {
        public float AttackBonus, ArmorClass, Raw, GameHit, Reduction, PhysicalFactor, BladeBlast, Sneak, Threat, Keep;
        public int CritMultiplier;
        /// <summary>The critical range is doubled already (it never doubles twice).</summary>
        public bool Doubled;
    }

    public static class WeaponEffectRules
    {
        /// <summary>
        /// One attack with <paramref name="change"/> applied: its hit chance, the damage it is expected to deal and the chance of
        /// a confirmed critical. With no change this is the engine's own line (CombatMath.ExpectedWeaponLine).
        /// </summary>
        public static float Line(in WeaponLine line, in WeaponChange change, float attackChange, float damageChange, float lands,
                                 float landsUnconcealed, out float hit, out float perHit, out float critical)
        {
            float reaches = change.IgnoresConcealment > 0 ? landsUnconcealed : lands;
            hit = change.Misses > 0 ? 0f
                : Clamp((21f + line.AttackBonus + attackChange + change.Attack - (line.ArmorClass - change.ArmorDrop)) / 20f, 0.05f, 0.95f) * reaches;
            float before = Math.Max(0f, line.Raw - line.Reduction);
            float physical = line.Raw + damageChange + change.Flat;
            float after = Math.Max(0f, physical - line.Reduction);
            perHit = Math.Max(0f, line.GameHit + (after - before) * line.PhysicalFactor + change.PerHit + change.Through) + line.BladeBlast;
            float threat = Threat(line.Threat, line.Doubled, change.Keen);
            int multiplier = Math.Max(1, line.CritMultiplier + change.CritMultiplier);
            float critExtra = hit * perHit * (ValueModel.CritFactor(threat, hit, multiplier) - 1f);
            critical = Math.Min(threat, hit) * hit * line.Keep;
            float unmultiplied = Math.Max(0f, change.Extra + Physical(physical, change.ExtraPhysical, line.Reduction) * line.PhysicalFactor);
            return SneakRules.LineDamage(hit, perHit, line.Sneak, critExtra, line.Keep) + hit * unmultiplied +
                   critical * Math.Max(0, multiplier - 1) * Math.Max(0f, change.Burst);
        }

        /// <summary>★ v1.0.6: what an enhancement changes of a hit beyond its plain damage bonus, which <see cref="Line"/> counts:
        /// <paramref name="change"/> is the whole change by the game's damage rule.</summary>
        public static float EnhancementThrough(in WeaponLine line, int enhancement, float change) =>
            change - (Math.Max(0f, line.Raw + enhancement - line.Reduction) - Math.Max(0f, line.Raw - line.Reduction)) * line.PhysicalFactor;

        /// <summary>★ v1.0.6: two ways past the same reduction count once; anything lost is lost in full.</summary>
        public static float Joined(float property, float enhancement) =>
            property > 0f && enhancement > 0f ? Math.Max(property, enhancement) : property + enhancement;

        /// <summary>What <paramref name="more"/> physical damage adds past the damage reduction the first damage already met.</summary>
        public static float Physical(float raw, float more, float reduction) =>
            more == 0f ? 0f : Math.Max(0f, raw + more - reduction) - Math.Max(0f, raw - reduction);

        /// <summary>The critical range with keen added or taken away. A range doubled by another source stays as it is.</summary>
        public static float Threat(float threat, bool doubled, int keen)
        {
            if (keen > 0 && !doubled) return Math.Min(1f, threat * 2f);
            return keen < 0 && doubled ? threat / 2f : threat;
        }

        /// <summary>An effect that counts once (a hold, a curse): its chance over <paramref name="hits"/> expected hits.</summary>
        public static float Once(float chance, float hits)
        {
            if (!(chance > 0f) || !(hits > 0f)) return 0f;
            return 1f - (float)Math.Pow(1f - Math.Min(1f, chance), hits);
        }

        /// <summary>The enhancement bonus a property adds to a weapon: one that stacks in full, any other only above what is there.</summary>
        public static int Enhancement(int bonus, bool stacks, int present) => stacks ? bonus : Math.Max(0, bonus - Math.Max(0, present));

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
    }

    /// <summary>
    /// ★ v1.0.4 (author request): when special arrows are worth shooting. A quiver spends a charge on every shot, hit or miss.
    /// </summary>
    public static class ArrowRules
    {
        /// <summary>The least share of an arrow's gain that is still worth a charge.</summary>
        public const float LeastShare = 0.4f;

        /// <summary>
        /// The share of the gain that counts, 0 to keep the arrows for later. Free arrows count in full. Arrows that come back on
        /// rest are held back in easy fights, less while the quiver is full. Bought arrows that never come back are kept for
        /// hard fights. A boss gets everything there is.
        /// </summary>
        /// <param name="left">charges left</param><param name="full">charges of a full quiver</param>
        /// <param name="needed">charges this attack spends</param><param name="difficulty">the fight's difficulty, 1 = even</param>
        public static float Share(bool free, bool restores, int left, int full, float needed, float difficulty, bool boss)
        {
            if (free) return 1f;
            if (left <= 0) return 0f;
            float stock = Math.Min(1f, left / Math.Max(1f, needed));
            if (boss) return stock;
            float d = float.IsNaN(difficulty) ? 0f : Math.Max(0f, Math.Min(1f, difficulty));
            float filled = Math.Min(1f, left / (float)Math.Max(1, full));
            float reserve;
            if (restores) reserve = (1f - d) * (1f - 0.6f * filled);
            else
            {
                if (d < 0.5f) return 0f;
                reserve = 1.2f * (1f - d) + 0.2f * (1f - filled);
            }
            float share = Math.Max(0f, 1f - reserve);
            return share < LeastShare ? 0f : share * stock;
        }

        /// <summary>Charges a routine spends, at least one: every attack, or only those that hit or hit critically.</summary>
        public static float Charges(int attacks, float hits, float criticals, bool perHit, bool perCritical) =>
            Math.Max(1f, perCritical ? criticals : perHit ? hits : attacks);

        /// <summary>
        /// Whether the change is made: a clear gain (5 % of the attack's worth, at least half a point), or a paid option that is
        /// on where none is wanted.
        /// </summary>
        public static bool WorthChanging(float gain, float attackWorth, bool savesCharges) =>
            savesCharges ? gain > -0.01f : gain > Math.Max(0.5f, 0.05f * Math.Abs(attackWorth));
    }

    /// <summary>★ v1.0.4 (author request): which properties go on a bonded weapon.</summary>
    public static class BondRules
    {
        /// <summary>Rounds left on a bond at which the same bond is worth casting again.</summary>
        public const float RenewLeft = 1f;

        /// <summary>A bond that is on is replaced by one worth this many times as much (as a unique buff's move, ValueModel.BuffSwitchGain).</summary>
        public const float ClearGain = 1.25f;

        /// <summary>
        /// ★ v1.0.6: what casting the bond is worth over the fight's <paramref name="rounds"/>, all values a round: over what is on
        /// the item now while that lasts (<paramref name="left"/> rounds, 0 for nothing), over the bare item after it. A bond no
        /// better than the one that is on waits until that is about to end: a cast now throws its last rounds away.
        /// </summary>
        public static float CastWorth(float with, float now, float bare, float rounds, float left)
        {
            float covered = Math.Max(0f, Math.Min(rounds, left));
            // ★ v1.0.7 review2 (v1.0.7 playtest): a change by clearly more than what the bond gives now. The Drow Magus spent a
            // swift action and an arcane pool point on 3.6 a round for the last 2.6 rounds of a fight.
            bool same = with <= now * 1.1f + 0.5f || with - bare <= (now - bare) * ClearGain + 0.5f;
            if (covered > 0f && same && (left > RenewLeft || covered >= rounds)) return 0f;
            return (with - now) * covered + (with - bare) * (rounds - covered);
        }

        /// <summary>
        /// The best set of properties for <paramref name="budget"/> points: each property costs its enhancement equivalent, and
        /// what is left becomes a plain enhancement bonus, up to <paramref name="enhancementRoom"/> (the game's order in
        /// ContextActionWeaponEnchantPool). Returns the set as bits and its worth. At most 16 properties.
        /// </summary>
        /// <param name="enhancementGain">the worth of +1, +2 ... (index 0 is +1)</param>
        /// <param name="weights">what each property takes of the toggles' group, when that is not its cost</param>
        /// <param name="excludes">★ v1.0.7 review2: for each property, the ones (bits) that cannot be on beside it</param>
        public static int Choose(int budget, int enhancementRoom, int[] costs, float[] gains, float[] enhancementGain, int count,
                                 int forced, out float worth, int[] weights = null, int groupSize = int.MaxValue, int[] excludes = null)
        {
            worth = float.MinValue;
            int best = forced, sets = 1 << Math.Min(16, count);
            for (int set = 0; set < sets; set++)
            {
                if ((set & forced) != forced) continue;
                int cost = 0, weight = 0;
                float value = 0f;
                bool apart = false;
                for (int i = 0; i < count && i < 16; i++)
                    if ((set & (1 << i)) != 0)
                    {
                        if (excludes != null && (excludes[i] & set) != 0) apart = true;
                        cost += costs[i];
                        value += gains[i];
                        if (weights != null) weight += weights[i];
                    }
                if (apart && set != forced || cost > budget && set != forced || weight > groupSize && set != forced) continue;
                int plain = Math.Min(Math.Max(0, enhancementRoom), budget - cost);
                if (plain > 0 && enhancementGain != null && enhancementGain.Length > 0)
                    value += enhancementGain[Math.Min(plain, enhancementGain.Length) - 1];
                // A tie keeps the first (fewer properties): nothing is switched for no gain.
                if (value <= worth + 1e-4f) continue;
                worth = value;
                best = set;
            }
            if (worth == float.MinValue) worth = 0f;
            return best;
        }
    }
}
