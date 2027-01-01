// ★ v1.0.8 review2: branch conditions of other mods that the readers cannot run but whose answer is known.
//  - Mythic Spells (ContextConditionMythicCast): "this cast was made mythic". The mythic form is a variant cast of its own, so an
//    ordinary cast answers no. Unread, both branches were counted and an ordinary spell got the mythic numbers on top: a
//    Disintegrate estimated at 202-209 did 119.
//  - Dark Codex (ContextConditionAttackRoll): an attack roll made by the condition. Its branch is the one of a hit; how likely the
//    hit is, CombatMath.DeliveryChance counts.
// The other conditions of the same test are still evaluated by the game.
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Kingmaker.ElementsSystem;
using Kingmaker.UnitLogic.Abilities;

namespace CompanionAI_Pathfinder.Tactics
{
    public sealed partial class AbilityProfile
    {
        internal const string MythicCastCondition = "MythicSpells.Components.ContextConditionMythicCast";
        internal const string AttackRollCondition = "CodexLib.ContextConditionAttackRoll";

        private sealed class AssumedChecker
        {
            internal bool NeedsOrdinaryCast;
            internal bool? Answer;
            internal ConditionsChecker Rest;
        }

        private static readonly ConditionalWeakTable<ConditionsChecker, AssumedChecker> AssumedCheckers = new ConditionalWeakTable<ConditionsChecker, AssumedChecker>();
        private static readonly ConditionalWeakTable<ConditionsChecker, AssumedChecker>.CreateValueCallback ReadAssumed = checker =>
        {
            var read = new AssumedChecker();
            var known = new List<bool>();
            var rest = new List<Condition>();
            foreach (var condition in checker.Conditions ?? new Condition[0])
            {
                string name = condition?.GetType().FullName;
                if (name == MythicCastCondition) { read.NeedsOrdinaryCast = true; known.Add(condition.Not); }
                else if (name == AttackRollCondition) known.Add(!condition.Not);
                else rest.Add(condition);
            }
            if (known.Count == 0) return read;
            read.Answer = AssumedConditionRules.Decide(checker.Operation == Operation.Or, known, rest.Count);
            if (read.Answer == null) read.Rest = new ConditionsChecker { Operation = checker.Operation, Conditions = rest.ToArray() };
            return read;
        };

        /// <summary>True when the test holds a condition whose answer is known for this cast: the answer, or the conditions left.</summary>
        private static bool TryAssume(ConditionsChecker checker, AbilityData ability, out bool? answer, out ConditionsChecker rest)
        {
            answer = null;
            rest = null;
            if (checker == null) return false;
            var read = AssumedCheckers.GetValue(checker, ReadAssumed);
            if (read.Answer == null && read.Rest == null || read.NeedsOrdinaryCast && ability?.ConvertedFrom != null) return false;
            answer = read.Answer;
            rest = read.Rest;
            return true;
        }

        /// <summary>The attack roll an ability makes as a condition of its effects (Dark Codex: the Impale infusion), or null.</summary>
        internal Condition RollCondition { get; private set; }

        private static Condition FindRollCondition(IEnumerable<GameAction> actions)
        {
            foreach (var action in actions ?? Enumerable.Empty<GameAction>())
            {
                if (!(action is Kingmaker.Designers.EventConditionActionSystem.Actions.Conditional conditional)) continue;
                var found = conditional.ConditionsChecker?.Conditions?.FirstOrDefault(c => c?.GetType().FullName == AttackRollCondition) ??
                            FindRollCondition(conditional.IfTrue?.Actions) ?? FindRollCondition(conditional.IfFalse?.Actions);
                if (found != null) return found;
            }
            return null;
        }
    }
}
