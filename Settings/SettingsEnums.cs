namespace CompanionAI_Pathfinder.Settings
{
    // ★ v0.3.70 features review: in a file of their own (moved from ModSettings.cs, unchanged) so the pure suggestion rules
    // (SuggestedSettingsRules) can be unit-tested without UnityModManager.

    public enum RangePreference
    {
        Mixed,      // 혼합 - 상황에 따라
        Melee,      // 근접 - 적에게 접근
        Ranged      // 원거리 - 거리 유지
    }

    /// <summary>
    /// AI 역할
    /// </summary>
    public enum AIRole
    {
        DPS,        // 딜러 - 공격 우선
        Tank,       // 탱커 - 전위 보호, 자기 버프 우선
        Support,    // 서포터 - 힐, 버프
        Balanced,   // 밸런스 - 중립 적응형
        Controller  // 컨트롤러 - 군중 제어, 소환 우선
    }
}
