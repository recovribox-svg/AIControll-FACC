using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    public sealed class V0580Review3Tests
    {
        // --- TurnedAllyRules ---

        [Fact]
        public void BlockFollowUpRetarget_BlocksOnlyAiNonPlayerWhenTargetSwitchedToTurnedAlly()
        {
            Assert.True(TurnedAllyRules.BlockFollowUpRetarget(
                aiDriven: true, isPlayerCommand: false, targetChanged: true, newTargetIsTurnedAlly: true));

            Assert.False(TurnedAllyRules.BlockFollowUpRetarget(
                aiDriven: false, isPlayerCommand: false, targetChanged: true, newTargetIsTurnedAlly: true));
            Assert.False(TurnedAllyRules.BlockFollowUpRetarget(
                aiDriven: true, isPlayerCommand: true, targetChanged: true, newTargetIsTurnedAlly: true));
            Assert.False(TurnedAllyRules.BlockFollowUpRetarget(
                aiDriven: true, isPlayerCommand: false, targetChanged: false, newTargetIsTurnedAlly: true));
            Assert.False(TurnedAllyRules.BlockFollowUpRetarget(
                aiDriven: true, isPlayerCommand: false, targetChanged: true, newTargetIsTurnedAlly: false));
        }

        [Fact]
        public void SkipOpportunityAttack_SkipsWhenAiDrivenAndTargetIsDominatedAlly()
        {
            Assert.True(TurnedAllyRules.SkipOpportunityAttack(aiDriven: true, targetIsTurnedAlly: true));
            Assert.False(TurnedAllyRules.SkipOpportunityAttack(aiDriven: false, targetIsTurnedAlly: true));
            Assert.False(TurnedAllyRules.SkipOpportunityAttack(aiDriven: true, targetIsTurnedAlly: false));
            Assert.False(TurnedAllyRules.SkipOpportunityAttack(aiDriven: false, targetIsTurnedAlly: false));
        }

        [Fact]
        public void SkipEnemyBuffOnTurnedAlly_SparesOnlyMarksAndPureAcPenalties()
        {
            // Never skips real enemies.
            Assert.False(TurnedAllyRules.SkipEnemyBuffOnTurnedAlly(
                targetIsTurnedAlly: false, hasControl: false, isMark: true, readParts: false, 0f, 0f, 2f, 0f));

            // Crowd control always stays eligible so dominated allies can be stopped.
            Assert.False(TurnedAllyRules.SkipEnemyBuffOnTurnedAlly(
                targetIsTurnedAlly: true, hasControl: true, isMark: false, readParts: true, 0f, 0f, 4f, 0f));
            Assert.False(TurnedAllyRules.SkipEnemyBuffOnTurnedAlly(
                targetIsTurnedAlly: true, hasControl: true, isMark: true, readParts: false, 0f, 0f, 0f, 0f));

            // Readable debuffs: pure -AC (e.g. Evil Eye AC, Distracted Defending) is skipped; -Atk/-Dmg/-Save stays.
            Assert.True(TurnedAllyRules.SkipEnemyBuffOnTurnedAlly(
                targetIsTurnedAlly: true, hasControl: false, isMark: false, readParts: true, 0f, 0f, 2f, 0f));
            Assert.True(TurnedAllyRules.SkipEnemyBuffOnTurnedAlly(
                targetIsTurnedAlly: true, hasControl: false, isMark: true, readParts: true, 0f, 0f, 2f, 0f));
            Assert.True(TurnedAllyRules.SkipEnemyBuffOnTurnedAlly(
                targetIsTurnedAlly: true, hasControl: false, isMark: false, readParts: true, 0f, 0f, 0f, 0f));
            Assert.False(TurnedAllyRules.SkipEnemyBuffOnTurnedAlly(
                targetIsTurnedAlly: true, hasControl: false, isMark: false, readParts: true, 2f, 0f, 0f, 0f));
            Assert.False(TurnedAllyRules.SkipEnemyBuffOnTurnedAlly(
                targetIsTurnedAlly: true, hasControl: false, isMark: true, readParts: true, 0f, 2f, 0f, 0f));
            Assert.False(TurnedAllyRules.SkipEnemyBuffOnTurnedAlly(
                targetIsTurnedAlly: true, hasControl: false, isMark: false, readParts: true, 0f, 0f, 0f, 2f));

            // Unread buffs: unread marks (Distracted Attacks/Defending, AttackMark) are skipped; unread debuffs (Demoralize) stay.
            Assert.True(TurnedAllyRules.SkipEnemyBuffOnTurnedAlly(
                targetIsTurnedAlly: true, hasControl: false, isMark: true, readParts: false, 0f, 0f, 0f, 0f));
            Assert.False(TurnedAllyRules.SkipEnemyBuffOnTurnedAlly(
                targetIsTurnedAlly: true, hasControl: false, isMark: false, readParts: false, 0f, 0f, 0f, 0f));
        }

        // --- EnemyMarkRules ---

        [Fact]
        public void UnreadStandardMarkShare_CapsCostlessUnreadStandardMarksAndHalvesUnengaged()
        {
            // Aid Another (one round, the engine's 0.1 one-shot mark share): 0.06, 0.03 unengaged.
            Assert.Equal(0.06f, EnemyMarkRules.UnreadStandardMarkShare(0.1f, true, oneShot: true, otherAllyEngaging: true), 5);
            Assert.Equal(0.03f, EnemyMarkRules.UnreadStandardMarkShare(0.1f, true, oneShot: true, otherAllyEngaging: false), 5);

            // Repeated or lower shares are not inflated above their existing share.
            Assert.Equal(0.03f, EnemyMarkRules.UnreadStandardMarkShare(0.03f, true, oneShot: true, otherAllyEngaging: true), 5);
            Assert.Equal(0.015f, EnemyMarkRules.UnreadStandardMarkShare(0.03f, true, oneShot: true, otherAllyEngaging: false), 5);

            // Non-qualifying abilities (readable, slot-spent, swift/free) keep full share; NaN/<=0 return 0.
            Assert.Equal(0.15f, EnemyMarkRules.UnreadStandardMarkShare(0.15f, false, oneShot: true, otherAllyEngaging: false), 5);
            Assert.Equal(0f, EnemyMarkRules.UnreadStandardMarkShare(float.NaN, true, oneShot: true, otherAllyEngaging: true), 5);
            Assert.Equal(0f, EnemyMarkRules.UnreadStandardMarkShare(-0.1f, true, oneShot: true, otherAllyEngaging: true), 5);
        }

        [Fact]
        public void UnreadStandardMarkShare_LeavesLastingMarksAlone()
        {
            // ★ v0.5.80 review5: a lasting unread mark (a Shaman hex, the Assassin's Mark of Death) keeps its share.
            Assert.Equal(0.15f, EnemyMarkRules.UnreadStandardMarkShare(0.15f, true, oneShot: false, otherAllyEngaging: true), 5);
            Assert.Equal(0.15f, EnemyMarkRules.UnreadStandardMarkShare(0.15f, true, oneShot: false, otherAllyEngaging: false), 5);
            Assert.Equal(0.045f, EnemyMarkRules.UnreadStandardMarkShare(0.045f, true, oneShot: false, otherAllyEngaging: false), 5);
        }

        [Fact]
        public void BlockRangedMeleeMarkWalk_StopsRangedCompanionsWalkingIntoMeleeForMarksOnly()
        {
            // Archer (e.g. Aeiluvetar) trying to walk into 1.8m melee for Aid Another or 1-shot minor debuff: blocked.
            Assert.True(EnemyMarkRules.BlockRangedMeleeMarkWalk(
                usesRangedWeapon: true, targetIsEnemy: true, castRangeMeters: 1.8f,
                dealsDamage: false, hasHardOrSoftControl: false, hasManeuvers: false, dispels: false, isMarkOrMinorDebuff: true));

            // Melee unit allowed; long-range (9m) mark allowed; non-enemy ally buff allowed.
            Assert.False(EnemyMarkRules.BlockRangedMeleeMarkWalk(
                usesRangedWeapon: false, targetIsEnemy: true, castRangeMeters: 1.8f,
                dealsDamage: false, hasHardOrSoftControl: false, hasManeuvers: false, dispels: false, isMarkOrMinorDebuff: true));
            Assert.False(EnemyMarkRules.BlockRangedMeleeMarkWalk(
                usesRangedWeapon: true, targetIsEnemy: true, castRangeMeters: 9f,
                dealsDamage: false, hasHardOrSoftControl: false, hasManeuvers: false, dispels: false, isMarkOrMinorDebuff: true));
            Assert.False(EnemyMarkRules.BlockRangedMeleeMarkWalk(
                usesRangedWeapon: true, targetIsEnemy: false, castRangeMeters: 1.8f,
                dealsDamage: false, hasHardOrSoftControl: false, hasManeuvers: false, dispels: false, isMarkOrMinorDebuff: true));

            // Touch abilities with damage, hard/soft control, maneuvers, dispels, or major debuffs remain allowed.
            Assert.False(EnemyMarkRules.BlockRangedMeleeMarkWalk(
                usesRangedWeapon: true, targetIsEnemy: true, castRangeMeters: 1.8f,
                dealsDamage: true, hasHardOrSoftControl: false, hasManeuvers: false, dispels: false, isMarkOrMinorDebuff: true));
            Assert.False(EnemyMarkRules.BlockRangedMeleeMarkWalk(
                usesRangedWeapon: true, targetIsEnemy: true, castRangeMeters: 1.8f,
                dealsDamage: false, hasHardOrSoftControl: true, hasManeuvers: false, dispels: false, isMarkOrMinorDebuff: true));
            Assert.False(EnemyMarkRules.BlockRangedMeleeMarkWalk(
                usesRangedWeapon: true, targetIsEnemy: true, castRangeMeters: 1.8f,
                dealsDamage: false, hasHardOrSoftControl: false, hasManeuvers: true, dispels: false, isMarkOrMinorDebuff: true));
            Assert.False(EnemyMarkRules.BlockRangedMeleeMarkWalk(
                usesRangedWeapon: true, targetIsEnemy: true, castRangeMeters: 1.8f,
                dealsDamage: false, hasHardOrSoftControl: false, hasManeuvers: false, dispels: true, isMarkOrMinorDebuff: true));
            Assert.False(EnemyMarkRules.BlockRangedMeleeMarkWalk(
                usesRangedWeapon: true, targetIsEnemy: true, castRangeMeters: 1.8f,
                dealsDamage: false, hasHardOrSoftControl: false, hasManeuvers: false, dispels: false, isMarkOrMinorDebuff: false));
        }

        [Fact]
        public void AllowTeleportForMark_BlocksOnlyCostlessPureEnemyMarks()
        {
            Assert.False(EnemyMarkRules.AllowTeleportForMark(
                targetIsEnemy: true, isMark: true, costsNothing: true,
                dealsDamage: false, hasControl: false, hasManeuvers: false, hasAttackMark: false));

            // Resource-spending mark (e.g. Smite / Studied? if teleporting), own-attack mark, or damaging/CC/maneuver/ally ability stays allowed.
            Assert.True(EnemyMarkRules.AllowTeleportForMark(
                targetIsEnemy: true, isMark: true, costsNothing: false,
                dealsDamage: false, hasControl: false, hasManeuvers: false, hasAttackMark: false));
            Assert.True(EnemyMarkRules.AllowTeleportForMark(
                targetIsEnemy: true, isMark: true, costsNothing: true,
                dealsDamage: false, hasControl: false, hasManeuvers: false, hasAttackMark: true));
            Assert.True(EnemyMarkRules.AllowTeleportForMark(
                targetIsEnemy: true, isMark: false, costsNothing: true,
                dealsDamage: false, hasControl: false, hasManeuvers: false, hasAttackMark: false));
            Assert.True(EnemyMarkRules.AllowTeleportForMark(
                targetIsEnemy: true, isMark: true, costsNothing: true,
                dealsDamage: true, hasControl: false, hasManeuvers: false, hasAttackMark: false));
            Assert.True(EnemyMarkRules.AllowTeleportForMark(
                targetIsEnemy: false, isMark: true, costsNothing: true,
                dealsDamage: false, hasControl: false, hasManeuvers: false, hasAttackMark: false));
        }

        // --- DemoralizeRules ---

        [Fact]
        public void SkipAlreadyShaken_SkipsOnlyWhenTargetAlreadyShakenOrWorseAndNoUpgrade()
        {
            Assert.True(DemoralizeRules.SkipAlreadyShaken(targetAlreadyShakenOrWorse: true, casterHasDemoralizeUpgrade: false));
            Assert.False(DemoralizeRules.SkipAlreadyShaken(targetAlreadyShakenOrWorse: true, casterHasDemoralizeUpgrade: true));
            Assert.False(DemoralizeRules.SkipAlreadyShaken(targetAlreadyShakenOrWorse: false, casterHasDemoralizeUpgrade: false));
            Assert.False(DemoralizeRules.SkipAlreadyShaken(targetAlreadyShakenOrWorse: false, casterHasDemoralizeUpgrade: true));
        }
    }
}
