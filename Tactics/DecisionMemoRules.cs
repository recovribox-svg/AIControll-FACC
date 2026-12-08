// ★ v0.8.0 Slice 3.2: Pure, zero-allocation kernels for lossless projectile footprint memoization and summon tier pre-ranking.
using System;
using System.Runtime.InteropServices;

namespace CompanionAI_Pathfinder.Tactics
{
    public readonly struct ProjectileFootprintKey : IEquatable<ProjectileFootprintKey>
    {
        public readonly bool IsLine;
        public readonly bool SparesAllies;
        public readonly int LaunchX;
        public readonly int LaunchY;
        public readonly int LaunchZ;
        public readonly int DirX;
        public readonly int DirY;
        public readonly int RangeBits;
        public readonly int HalfWidthBits;

        public ProjectileFootprintKey(
            bool isLine,
            bool sparesAllies,
            float launchX,
            float launchY,
            float launchZ,
            float dirX,
            float dirY,
            float range,
            float halfWidth)
        {
            IsLine = isLine;
            SparesAllies = sparesAllies;
            LaunchX = DecisionMemoRules.CanonicalFloatBits(launchX);
            LaunchY = DecisionMemoRules.CanonicalFloatBits(launchY);
            LaunchZ = DecisionMemoRules.CanonicalFloatBits(launchZ);
            DirX = DecisionMemoRules.CanonicalFloatBits(dirX);
            DirY = DecisionMemoRules.CanonicalFloatBits(dirY);
            RangeBits = DecisionMemoRules.CanonicalFloatBits(range);
            HalfWidthBits = isLine ? DecisionMemoRules.CanonicalFloatBits(halfWidth) : 0;
        }

        public bool Equals(ProjectileFootprintKey other) =>
            IsLine == other.IsLine &&
            SparesAllies == other.SparesAllies &&
            LaunchX == other.LaunchX &&
            LaunchY == other.LaunchY &&
            LaunchZ == other.LaunchZ &&
            DirX == other.DirX &&
            DirY == other.DirY &&
            RangeBits == other.RangeBits &&
            HalfWidthBits == other.HalfWidthBits;

        public override bool Equals(object obj) => obj is ProjectileFootprintKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = IsLine ? 17 : 31;
                hash = hash * 397 ^ (SparesAllies ? 1 : 0);
                hash = hash * 397 ^ LaunchX;
                hash = hash * 397 ^ LaunchY;
                hash = hash * 397 ^ LaunchZ;
                hash = hash * 397 ^ DirX;
                hash = hash * 397 ^ DirY;
                hash = hash * 397 ^ RangeBits;
                hash = hash * 397 ^ HalfWidthBits;
                return hash;
            }
        }

        public static bool operator ==(ProjectileFootprintKey left, ProjectileFootprintKey right) => left.Equals(right);
        public static bool operator !=(ProjectileFootprintKey left, ProjectileFootprintKey right) => !left.Equals(right);
    }

    public readonly struct SummonTierKey : IEquatable<SummonTierKey>
    {
        public readonly int SpellbookId;
        public readonly int ResourceId;
        public readonly int EffectiveSpellLevel;
        public readonly int Concentration;
        public readonly int RangeBits;
        public readonly int MetamagicMask;
        public readonly byte AbilityType;
        public readonly byte SpellSchool;
        public readonly byte ActionSlot;
        public readonly byte Flags;

        public SummonTierKey(
            int spellbookId,
            int resourceId,
            int effectiveSpellLevel,
            int concentration,
            int rangeBits,
            int metamagicMask,
            byte abilityType,
            byte spellSchool,
            byte actionSlot,
            byte flags)
        {
            SpellbookId = spellbookId;
            ResourceId = resourceId;
            EffectiveSpellLevel = effectiveSpellLevel;
            Concentration = concentration;
            RangeBits = rangeBits;
            MetamagicMask = metamagicMask;
            AbilityType = abilityType;
            SpellSchool = spellSchool;
            ActionSlot = actionSlot;
            Flags = flags;
        }

        public bool Equals(SummonTierKey other) =>
            SpellbookId == other.SpellbookId &&
            ResourceId == other.ResourceId &&
            EffectiveSpellLevel == other.EffectiveSpellLevel &&
            Concentration == other.Concentration &&
            RangeBits == other.RangeBits &&
            MetamagicMask == other.MetamagicMask &&
            AbilityType == other.AbilityType &&
            SpellSchool == other.SpellSchool &&
            ActionSlot == other.ActionSlot &&
            Flags == other.Flags;

        public override bool Equals(object obj) => obj is SummonTierKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = SpellbookId;
                hash = hash * 397 ^ ResourceId;
                hash = hash * 397 ^ EffectiveSpellLevel;
                hash = hash * 397 ^ Concentration;
                hash = hash * 397 ^ RangeBits;
                hash = hash * 397 ^ MetamagicMask;
                int packed = (AbilityType << 24) | (SpellSchool << 16) | (ActionSlot << 8) | Flags;
                hash = hash * 397 ^ packed;
                return hash;
            }
        }

        public static bool operator ==(SummonTierKey left, SummonTierKey right) => left.Equals(right);
        public static bool operator !=(SummonTierKey left, SummonTierKey right) => !left.Equals(right);
    }

    public readonly struct SummonSiblingInput
    {
        public readonly int Index;
        public readonly float RawScore;
        public readonly bool HasLegalAim;
        public readonly bool Blocked;

        public SummonSiblingInput(int index, float rawScore, bool hasLegalAim, bool blocked)
        {
            Index = index;
            RawScore = rawScore;
            HasLegalAim = hasLegalAim;
            Blocked = blocked;
        }
    }

    public static class DecisionMemoRules
    {
        public const byte FlagPointSummon = 1 << 0;
        public const byte FlagStandardProvoke = 1 << 1;
        public const byte FlagCanBeInterrupted = 1 << 2;
        public const byte FlagCasterProvokes = 1 << 3;
        public const byte FlagArcaneFailure = 1 << 4;
        public const byte FlagDaily = 1 << 5;

        [StructLayout(LayoutKind.Explicit)]
        private struct FloatIntUnion
        {
            [FieldOffset(0)]
            public float Float;

            [FieldOffset(0)]
            public int Int;
        }

        /// <summary>Canonical 32-bit representation folding +0f/-0f to 0 and all NaNs to quiet NaN 0x7FC00000.</summary>
        public static int CanonicalFloatBits(float value)
        {
            if (float.IsNaN(value)) return 0x7FC00000;
            if (value == 0f) return 0;
            return new FloatIntUnion { Float = value }.Int;
        }

        /// <summary>Exact scalar summon score matching TacticalEngine.ScoreAbility before delivery/provoke/concentration.</summary>
        public static float SummonRawValue(
            float baseWorth,
            float shadowShare,
            bool catchesAllies,
            float crowd,
            float easy,
            float summonRole)
        {
            float value = baseWorth * shadowShare;
            if (catchesAllies) value *= 0.7f;
            if (value > 0f) value *= crowd * easy * summonRole;
            return value;
        }

        /// <summary>Exact post-ScoreAbility affine delivery, provoke, and concentration scaling for stationary non-item casts.</summary>
        public static float ApplyAffinePostScore(
            float raw,
            float deliveryChance,
            float provokeStopChance,
            float provokeCost,
            float concentrationChance)
        {
            float clampedDelivery = deliveryChance > 0f ? (deliveryChance < 1f ? deliveryChance : 1f) : 0f;
            float delivered = raw * clampedDelivery;
            float afterProvoke = delivered - (delivered * provokeStopChance + provokeCost);
            return afterProvoke * concentrationChance;
        }

        /// <summary>
        /// Zero-allocation single-pass selection of highest (primaryWinner) and second-highest (fallbackWinner)
        /// unblocked positive siblings with legal aims. Strict '&gt;' preserves earliest index on exact ties.
        /// </summary>
        public static void SelectTierWinners(
            SummonSiblingInput[] items,
            int count,
            out int primaryWinner,
            out int fallbackWinner)
        {
            primaryWinner = -1;
            fallbackWinner = -1;
            if (items == null || count <= 0) return;
            if (count > items.Length) count = items.Length;

            float bestScore = float.NegativeInfinity;
            float secondScore = float.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                var item = items[i];
                if (!item.HasLegalAim || item.Blocked || !(item.RawScore > 0f)) continue;
                float score = item.RawScore;
                if (primaryWinner < 0 || score > bestScore)
                {
                    if (primaryWinner >= 0)
                    {
                        fallbackWinner = primaryWinner;
                        secondScore = bestScore;
                    }
                    primaryWinner = item.Index;
                    bestScore = score;
                }
                else if (fallbackWinner < 0 || score > secondScore)
                {
                    fallbackWinner = item.Index;
                    secondScore = score;
                }
            }
        }
    }
}
