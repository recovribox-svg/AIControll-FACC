namespace CompanionAI_Pathfinder.Core
{
    /// <summary>
    /// ★ v0.5.0 audit (LEG-01 Stage 3): turn-step outcome returned by TurnBasedController and SummonTurnBridge.
    /// Unused legacy factories (CastAbility, CastAbilityMultiTarget, BasicAttack, MoveTo, Continue) removed.
    /// </summary>
    public class ExecutionResult
    {
        public ResultType Type { get; private set; }
        public string Reason { get; private set; }

        private ExecutionResult() { }

        public static ExecutionResult EndTurn(string reason = "No more actions") =>
            new ExecutionResult { Type = ResultType.EndTurn, Reason = reason };

        public static ExecutionResult Failure(string reason) =>
            new ExecutionResult { Type = ResultType.Failure, Reason = reason };

        public static ExecutionResult Waiting(string reason = "Waiting for command completion") =>
            new ExecutionResult { Type = ResultType.Waiting, Reason = reason };

        public override string ToString() => $"[{Type}] {Reason}";
    }

    public enum ResultType
    {
        EndTurn,
        Failure,
        Waiting
    }
}
