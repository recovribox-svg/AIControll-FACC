using System;
using System.Text;
using CompanionAI_Pathfinder.GameInterface;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>Bounded fight evidence. Stores identities and numbers, with no live rules or queries at report time.</summary>
    internal static class UnusedWitness
    {
        // ★ consumables review: quick-slot items have their own room. Big kits (Orvath 108, a Knight Commander 92 abilities
        // in coverage7) filled the 32 ability entries before any item was seen, so the items track had no evidence for them.
        // ★ v0.5.50 review: 128 ability entries. Orvath's 67-ability bar hit the 32 cap in all 26 of his reports, and the
        // abilities read after the first 32 (Create High Tier Undead: Death Knight, Dimension Door) never had a verdict.
        // The groups are reused across fights (16 x 144 entries); the report repeats only changed verdicts.
        internal const int MaxGroups = 16, MaxEntries = 128, MaxItemEntries = 16;
        private static readonly Group[] Groups = new Group[MaxGroups];
        private static int count;

        internal sealed class Group
        {
            internal object Key;
            internal UnitEntityData Unit;
            private readonly Entry[] entries = new Entry[MaxEntries + MaxItemEntries];
            private int used, abilities, items, decision;
            private bool full, itemsFull;

            private struct Entry
            {
                public BlueprintAbility Ability;
                public BlueprintItemIdentity Identity;
                public UnusedState State;
            }

            /// <summary>One decision of this unit (or summon kind) starts: its scored options are judged afresh.</summary>
            internal void BeginDecision() => decision++;

            private readonly struct BlueprintItemIdentity
            {
                public readonly SimpleBlueprint Item, Book;
                public readonly bool ForOther;

                public BlueprintItemIdentity(AbilityData ability)
                {
                    Item = ability.SourceItem?.Blueprint;
                    Book = ability.Spellbook?.Blueprint;
                    ForOther = ability.PotionForOther;
                }

                public bool Matches(BlueprintItemIdentity other) =>
                    ReferenceEquals(Item, other.Item) && ReferenceEquals(Book, other.Book) && ForOther == other.ForOther;
            }

            internal int Observe(AbilityData ability, bool add = true)
            {
                if (ability?.Blueprint == null) return -1;
                var identity = new BlueprintItemIdentity(ability);
                for (int i = 0; i < used; i++)
                    if (ReferenceEquals(entries[i].Ability, ability.Blueprint) && entries[i].Identity.Matches(identity))
                        return i;
                if (!add) return -1;
                bool item = identity.Item != null;
                if (item ? items == MaxItemEntries : abilities == MaxEntries)
                {
                    if (item) itemsFull = true; else full = true;
                    return -1;
                }
                if (item) items++; else abilities++;
                entries[used].Ability = ability.Blueprint;
                entries[used].Identity = identity;
                return used++;
            }

            internal void Record(int index, UnusedReason reason, float value = 0f)
            {
                if (index >= 0) entries[index].State.Record(reason, value, decision);
            }

            internal void Score(int index, float value)
            {
                if (index >= 0) entries[index].State.Score(value, decision);
            }

            internal void NoteIssued(int index)
            {
                if (index >= 0) entries[index].State.NoteIssued();
            }

            internal void Report()
            {
                var line = new StringBuilder();
                int unchanged = 0;
                string group = Key is UnitEntityData u ? u.UniqueId : (Key as SimpleBlueprint)?.AssetGuid.ToString();
                for (int i = 0; i < used; i++)
                {
                    ref var entry = ref entries[i];
                    if (entry.State.Issued != 0) continue;
                    // ★ v0.3.70 features review (log size): an option whose verdict is the one last reported for this unit or
                    // summon kind is counted, not repeated ("Treat Affliction best 0 (summon policy)" every fight, 90 KB of
                    // a 1.1 MB log). Options that competed and lost ("scored, not chosen") are always listed.
                    // ★ v0.5.0 audit (DIAG-01): options that scored earlier in the fight (EverScored) are also listed so a
                    // later exclusion does not hide the earlier score or mislabel it as the reason the score was rejected.
                    var reason = entry.State.Reason;
                    bool scoredEarlier = entry.State.EverScored && reason != UnusedReason.Scored;
                    if (group != null && reason != UnusedReason.Scored && !scoredEarlier)
                    {
                        string key = group + "|" + entry.Ability.AssetGuid + "|" + (entry.Identity.Item?.AssetGuid.ToString() ?? "") +
                                     "|" + (entry.Identity.Book?.AssetGuid.ToString() ?? "") + (entry.Identity.ForOther ? "|other" : "");
                        if (LastReported.TryGetValue(key, out var last) && last == reason) { unchanged++; continue; }
                        if (LastReported.Count >= MaxLastReported) LastReported.Clear();
                        LastReported[key] = reason;
                    }
                    if (line.Length > 0) line.Append("; ");
                    if (entry.Identity.Item != null) line.Append("Item:").Append(entry.Identity.Item.name).Append('/');
                    line.Append(AbilityDiscovery.LogName(entry.Ability));
                    if (entry.Identity.ForOther) line.Append(" to an ally");
                    line.Append(" best ").Append(entry.State.Best.ToString("0.#"))
                        .Append(" (");
                    if (scoredEarlier)
                        line.Append("scored earlier, not chosen; last: ");
                    line.Append(Describe(entry.State.Reason, entry.State.Best)).Append(')');
                }
                if (line.Length > 0 || full || itemsFull)
                    Main.Log($"[Unused] {Unit.CharacterName}: {line}{(full ? $" [{MaxEntries}-ability cap]" : "")}" +
                             (itemsFull ? $" [{MaxItemEntries}-item cap]" : "") +
                             (unchanged > 0 ? $" (+{unchanged} as last reported)" : ""));
            }

            internal void Clear()
            {
                Array.Clear(entries, 0, used);
                used = abilities = items = decision = 0;
                full = itemsFull = false;
                Key = null;
                Unit = null;
            }
        }

        /// <summary>★ v0.3.70 features review: the verdict last reported per unit or summon kind and option, this session.</summary>
        private static readonly System.Collections.Generic.Dictionary<string, UnusedReason> LastReported =
            new System.Collections.Generic.Dictionary<string, UnusedReason>(StringComparer.Ordinal);
        private const int MaxLastReported = 4096;

        private static object KeyFor(UnitEntityData unit) =>
            SummonControl.IsOrdinarySummon(unit) && unit.Blueprint != null ? (object)unit.Blueprint : unit;

        internal static Group For(UnitEntityData unit, bool add = true)
        {
            if (unit == null) return null;
            object key = KeyFor(unit);
            for (int i = 0; i < count; i++)
                if (ReferenceEquals(Groups[i].Key, key)) return Groups[i];
            if (!add || count == MaxGroups) return null;
            var group = Groups[count] ?? (Groups[count] = new Group());
            count++;
            group.Key = key;
            group.Unit = unit;
            return group;
        }

        internal static void Issued(UnitEntityData unit, AbilityData ability)
        {
            var group = For(unit, add: false);
            if (group != null) group.NoteIssued(group.Observe(ability, add: false));
        }

        internal static void Report()
        {
            try
            {
                for (int i = 0; i < count; i++)
                {
                    try { Groups[i].Report(); }
                    catch (Exception ex) { Main.Verbose($"[Unused] report unavailable: {ex.GetType().Name}"); }
                }
            }
            finally { Reset(); }
        }

        internal static void Reset()
        {
            for (int i = 0; i < count; i++) Groups[i].Clear();
            count = 0;
        }

        private static string Describe(UnusedReason reason, float best)
        {
            switch (reason)
            {
                case UnusedReason.Unavailable: return "unavailable";
                case UnusedReason.CombatPolicy: return "combat policy";
                case UnusedReason.ActionUnavailable: return "action unavailable";
                case UnusedReason.ScoreNotNeeded: return "no score needed";
                case UnusedReason.Blocklist: return "user blocklist";
                case UnusedReason.SummonPolicy: return "summon policy";
                case UnusedReason.Unread: return "effect unread";
                case UnusedReason.CoupDelivery: return "no native Coup de Grace delivery";
                case UnusedReason.FusionWithheld: return "fusion withheld";
                case UnusedReason.PureMage: return "Pure Mage";
                case UnusedReason.ConsumablePolicy: return "consumable setting or delivery chance";
                case UnusedReason.NoTarget: return "no legal aim";
                case UnusedReason.NoApproach: return "out of range without an affordable approach";
                case UnusedReason.ItemOnSummon: return "item on a summon";
                case UnusedReason.FriendlyFire: return "friendly fire";
                case UnusedReason.NoGain: return "no positive effect";
                case UnusedReason.ItemBar: return "below item bar";
                case UnusedReason.SlotCopy: return "slot copy available";
                case UnusedReason.DelayedDelivery: return "delayed burst: its blast gains nothing now";
                case UnusedReason.ExpiryPayload: return "the game casts it when another ability's glow ends";
                case UnusedReason.DelayedBurstUnsafe: return "an ally could be inside the delayed blast";
                case UnusedReason.DelayedBurstPending: return "its delayed blast is already pending";
                case UnusedReason.TeleportLanding: return "no verified safe teleport landing";
                case UnusedReason.TeleportWithheld: return "teleport route withheld (cost, mount, held charge or crowd)";
                case UnusedReason.RecipientHoldsOwn: return "the ally holds a matching or healing potion and can drink it";
                case UnusedReason.LastHealPotionReserved: return "kept last healing potion for self-emergency";
                case UnusedReason.HandoffTooRisky: return "walking to heal an ally with a potion, scroll or wand is too risky";
                case UnusedReason.MagicFusionOnly: return "Magic Fusion only";
                case UnusedReason.InCombatDismissOff: return "in-combat dismissal switched off";
                case UnusedReason.NoAllyHealing: return "does not heal allies (character setting)";
                case UnusedReason.NoAllyBuffing: return "does not buff allies (character setting)";
                case UnusedReason.PlayersChoice: return "it leaves a creature nobody can hurt: the player's to cast";
                case UnusedReason.StrongerShadowCopy: return "the same shadow spell offers a stronger copy of this kind";
                case UnusedReason.Scored: return "scored, not chosen";
                default: return best > 0f ? "scored but never issued" : "no score recorded";
            }
        }
    }
}
