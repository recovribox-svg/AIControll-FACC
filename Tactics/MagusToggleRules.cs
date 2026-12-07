// ★ v0.6.70 review1: pure guard for Magus Spell Combat / Spellstrike activatable toggles.
// Native contract (supplied assembly): AddMagusMechanicPart.OnActivate unlocks UnitPartMagus.Feature and sets
// m_Active = true immediately, even before its ActivatableAbility starts or applies its carrier buff.
// ActivatableAbility.OnDidTurnOff returns immediately when !IsStarted, and SetMagusFeatureActive.OnTurnOff fires
// only when Stop() removes AppliedBuff (with DeactivateImmediately); flipping IsOn = false otherwise leaves Feature.Active true.
// Pure rules, linked into CompanionAI.Tests.
namespace CompanionAI_Pathfinder.Tactics
{
    public static class MagusToggleRules
    {
        public static bool CanChangeNow(bool featureActive, bool isOn, bool isStarted, bool hasAppliedBuff, bool deactivateImmediately) =>
            featureActive
                ? isOn && isStarted && hasAppliedBuff && deactivateImmediately
                : !isOn;
    }
}
