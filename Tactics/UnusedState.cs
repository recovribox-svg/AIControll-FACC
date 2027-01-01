namespace CompanionAI_Pathfinder.Tactics
{
    internal enum UnusedReason : byte
    {
        NotScored, Unavailable, CombatPolicy, ActionUnavailable, ScoreNotNeeded, Blocklist,
        SummonPolicy, Unread, CoupDelivery, FusionWithheld, PureMage, ConsumablePolicy, NoTarget,
        NoApproach, ItemOnSummon, FriendlyFire, NoGain, ItemBar, SlotCopy, DelayedDelivery, TeleportLanding, TeleportWithheld,
        /// <summary>★ v0.5.50 review: a potion hand-over to an ally that holds the same potion and can drink it itself.</summary>
        RecipientHoldsOwn,
        /// <summary>★ v0.5.80 review: last quick-slot healing potion kept for self-emergency.</summary>
        LastHealPotionReserved,
        /// <summary>★ v0.5.80 review: walking to hand over a healing potion is too risky (★ review2: or to heal an ally with a
        /// scroll or wand).</summary>
        HandoffTooRisky,
        /// <summary>★ v0.7.0: unfused offensive spellbook spell withheld when Magic Fusion only is enabled.</summary>
        MagicFusionOnly,
        /// <summary>★ v0.8.0 review2: Dismiss Area Effect in combat while its setting is off.</summary>
        InCombatDismissOff,
        /// <summary>★ v0.9.0 M4.3: the blast a delayed burst casts when its buff ends (Unholy Nimbus): only the game casts it.</summary>
        ExpiryPayload,
        /// <summary>★ v0.9.0 M4.3: a delayed burst whose blast an ally could be inside when it goes off.</summary>
        DelayedBurstUnsafe,
        /// <summary>★ v0.9.0 M4.3: a delayed burst already glowing on the caster (a second cast does nothing).</summary>
        DelayedBurstPending,
        /// <summary>★ v1.0.3 review2: a heal of an ally while the character's "Do not heal allies" is on.</summary>
        NoAllyHealing,
        /// <summary>★ v1.0.6 review2: a buff on an ally while the character's "Do not buff allies" is on.</summary>
        NoAllyBuffing,
        /// <summary>★ v1.0.6 review2: an effect with a consequence only the player can want (Temporal Stasis: a creature nobody can hurt
        /// any more keeps the fight going).</summary>
        PlayersChoice,
        /// <summary>★ v1.0.8 review2: a shadow spell's copy that a stronger one of the same kind, from the same slot, stands for.</summary>
        StrongerShadowCopy,
        /// <summary>A candidate was formed in this decision and lost to another option, or to a later selection bar.</summary>
        Scored
    }

    /// <summary>
    /// ★ consumables review: what the [Unused] witness keeps for one option (pure, unit-tested). The last decision's verdict
    /// wins, but within one decision an option that formed a candidate on some target keeps "scored": the exclusions of
    /// its other targets (one out of range, another a summon) do not explain why it was not chosen.
    /// ★ v0.5.0 audit (DIAG-01): within an un-scored decision, a per-target ItemOnSummon skip must not overwrite a
    /// substantive non-summon target reason (NoGain, ItemBar, FriendlyFire, NoApproach) recorded earlier in the same
    /// decision, and EverScored remembers whether Best came from an earlier scored decision.
    /// </summary>
    internal struct UnusedState
    {
        public float Best;
        public int Issued;
        public UnusedReason Reason;
        public bool EverScored;
        private int scoredIn;
        private int recordedIn;

        public void NoteIssued() => Issued++;

        public void Record(UnusedReason reason, float value, int decision)
        {
            if (value > Best) Best = value;
            if (Reason == UnusedReason.Scored && scoredIn == decision) return;
            if (recordedIn == decision && reason == UnusedReason.ItemOnSummon && IsSubstantiveTargetReason(Reason))
                return;
            Reason = reason;
            recordedIn = decision;
        }

        public void Score(float value, int decision)
        {
            if (value > Best) Best = value;
            if (!(value > 0f)) return;
            Reason = UnusedReason.Scored;
            EverScored = true;
            scoredIn = decision;
            recordedIn = decision;
        }

        private static bool IsSubstantiveTargetReason(UnusedReason reason) =>
            reason == UnusedReason.NoGain || reason == UnusedReason.ItemBar ||
            reason == UnusedReason.FriendlyFire || reason == UnusedReason.NoApproach ||
            reason == UnusedReason.RecipientHoldsOwn || reason == UnusedReason.LastHealPotionReserved ||
            reason == UnusedReason.HandoffTooRisky || reason == UnusedReason.NoAllyHealing ||
            reason == UnusedReason.NoAllyBuffing;
    }
}
