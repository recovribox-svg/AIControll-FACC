using CompanionAI_Pathfinder.Settings;

namespace CompanionAI_Pathfinder.Tactics
{
    public enum RoleCategory
    {
        Damage,
        SelfBuff,
        AllyBuff,
        Heal,
        Control,
        Summon
    }

    /// <summary>
    /// ★ v0.7.0 roles: pure, zero-allocation role scoring weights, positive-only control scaling,
    /// backline positioning, and frontline risk policies.
    /// </summary>
    public static class RoleRules
    {
        public static float Weight(AIRole role, RoleCategory category)
        {
            switch (role)
            {
                case AIRole.Support:
                    switch (category)
                    {
                        case RoleCategory.Damage:   return 0.85f;
                        case RoleCategory.SelfBuff: return 1.10f;
                        case RoleCategory.AllyBuff: return 1.45f;
                        case RoleCategory.Heal:     return 1.55f;
                        case RoleCategory.Control:  return 1.05f;
                        case RoleCategory.Summon:   return 1.00f;
                        default:                    return 1f;
                    }
                case AIRole.Tank:
                    switch (category)
                    {
                        case RoleCategory.Damage:   return 1.00f;
                        case RoleCategory.SelfBuff: return 1.15f;
                        case RoleCategory.AllyBuff: return 0.95f;
                        case RoleCategory.Heal:     return 1.00f;
                        case RoleCategory.Control:  return 1.05f;
                        case RoleCategory.Summon:   return 0.85f;
                        default:                    return 1f;
                    }
                case AIRole.Controller:
                    switch (category)
                    {
                        case RoleCategory.Damage:   return 0.85f;
                        case RoleCategory.SelfBuff: return 1.05f;
                        case RoleCategory.AllyBuff: return 1.05f;
                        case RoleCategory.Heal:     return 0.95f;
                        case RoleCategory.Control:  return 1.30f;
                        case RoleCategory.Summon:   return 1.25f;
                        default:                    return 1f;
                    }
                case AIRole.Balanced:
                    return 1.00f;
                default: // AIRole.DPS
                    switch (category)
                    {
                        case RoleCategory.Damage:   return 1.15f;
                        case RoleCategory.SelfBuff: return 0.85f;
                        case RoleCategory.AllyBuff: return 0.70f;
                        case RoleCategory.Heal:     return 0.85f;
                        case RoleCategory.Control:  return 0.95f;
                        case RoleCategory.Summon:   return 0.85f;
                        default:                    return 1f;
                    }
            }
        }

        public static float OpeningSummonFactor(AIRole role, int round, int livingOwnSummons) =>
            role == AIRole.Controller && round <= 2 && livingOwnSummons == 0 ? 1.12f : 1f;

        /// <summary>★ v1.0.3 review4: Ranged with a melee weapon in hand: walking into melee is its last resort.</summary>
        public static bool KeepsOutOfMelee(RangePreference rangePref, bool hasRangedWeapon) =>
            rangePref == RangePreference.Ranged && !hasRangedWeapon;

        /// <summary>What such a walk is worth: above "nothing" (0.5), below anything that helps.</summary>
        public const float LastResortValue = 0.6f;

        /// <summary>
        /// Scales only net positive control payoff; never reduces friendly-fire cost or flips a harmful cast positive.
        /// </summary>
        public static float ScaleControlNet(float enemyControl, float allyControlCost, AIRole role)
        {
            if (float.IsNaN(enemyControl) || float.IsInfinity(enemyControl)) enemyControl = 0f;
            if (float.IsNaN(allyControlCost) || float.IsInfinity(allyControlCost) || allyControlCost < 0f) allyControlCost = 0f;
            float net = enemyControl - allyControlCost;
            if (net <= 0f) return net;
            float w = Weight(role, RoleCategory.Control);
            return w >= 1f ? net * w : enemyControl * w - allyControlCost;
        }

        public static bool PrefersBackline(AIRole role, RangePreference rangePref, bool hasRangedWeapon, bool hasMeleeOrShield, bool pureMage)
        {
            if (pureMage || hasRangedWeapon || rangePref == RangePreference.Ranged) return true;
            if (rangePref == RangePreference.Melee) return false;
            // ★ v1.0.3: Mixed with nothing to fight with in melee (an empty-handed caster, a kineticist's blasts) keeps its distance
            // whatever its role; only a Support did, so a Controller or a blaster walked into melee. A tank holds the front.
            return role != AIRole.Tank && !hasMeleeOrShield;
        }

        public static float RiskTolerance(AIRole role) => role == AIRole.Tank ? 0.6f : 1f;

        public static float CautionBelow(AIRole role) => role == AIRole.Tank ? 0.35f : 0.5f;

        public static float TankPeelMultiplier(AIRole role, bool engagesOtherAlly) =>
            role == AIRole.Tank && engagesOtherAlly ? 1.25f : 1f;
    }
}
