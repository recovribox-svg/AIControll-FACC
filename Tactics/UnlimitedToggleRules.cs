namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ v1.0.6 review2 (player request): when a toggle that costs nothing is left running after the fight. Pure; the game
    /// side is TacticalEngine.UnlimitedToggles.cs.
    /// </summary>
    public static class UnlimitedToggleRules
    {
        /// <summary>What the rule needs to know about a running toggle.</summary>
        public struct Facts
        {
            /// <summary>Nothing it spends is left: no cost at all, or a fact of its owner makes it free.</summary>
            public bool Free;
            /// <summary>A song, a rage, an aura or an effect the engine reads; not a trade-off, a choice or a modifier.</summary>
            public bool Lasting;
            /// <summary>It takes something from its owner for what it gives (Lunge); a rage is asked by its spells only.</summary>
            public bool TradeOff;
            /// <summary>It gives its owner or its allies something (an area for enemies only is pointless without them).</summary>
            public bool Helps;
            /// <summary>The game ties it to a fight (a judgment, "only in combat", an effect that ends itself).</summary>
            public bool FightOnly;
            /// <summary>It stops the spells of its owner, or of an ally it reaches, who has a spellbook.</summary>
            public bool StopsCaster;
            /// <summary>On the list of abilities the AI must not use.</summary>
            public bool Blocked;
        }

        /// <summary>Null when it is left running, else why not.</summary>
        public static string WhyNot(in Facts f)
        {
            if (!f.Free) return "it is not free";
            if (f.FightOnly) return "it belongs to a fight";
            if (!f.Lasting) return "it is a choice for a fight, not a lasting effect";
            if (f.TradeOff) return "it costs its owner something while it runs";
            if (!f.Helps) return "it does nothing without enemies";
            if (f.StopsCaster) return "it stops a party member's spells";
            if (f.Blocked) return "on a list of abilities the AI must not use";
            return null;
        }

        /// <summary>Where it may run: not in a capital, where the party is a guest, nor for a unit that is still fighting.</summary>
        public static bool Allowed(bool setting, bool aiManagesToggles, bool inCombat, bool capital, bool driven) =>
            setting && aiManagesToggles && !inCombat && !capital && driven;
    }
}
