// ★ v0.3.0: Turn-based tactical engine - decides ONE action at a time from the unit's current action economy.
//
// Why step-wise instead of the old whole-turn TurnPlan: the old planner invalidated its own plan whenever the unit
// moved ("Position changed by 5.1m" → replan → "Retreat - no targets"), and it never considered plain weapon attacks,
// so archers (Lann) and animal companions (Albedo) had no attack options at all. Here every decision is re-derived from
// game state after the previous command finished, and every option is valued in the same unit (expected damage /
// damage-equivalent points) so weapons, spells, consumables, buffs, heals and movement compete fairly.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Kingmaker;
using Kingmaker.Blueprints;
using Kingmaker.Controllers.Combat;
using Kingmaker.Controllers.Units;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Items;
using Kingmaker.Blueprints.Items.Equipment;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.UnitLogic.Commands.Base;
using Kingmaker.Utility;
using TurnBased.Controllers;
using UnityEngine;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Settings;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <remarks>★ v0.3.18 (AA-2): Toggle - switch on an activatable ability whose activation is a game command
    /// (bardic performances, Rage family, shaman spirits): TacticalEngine.Toggles.cs.</remarks>
    public enum CandidateKind { WeaponAttack, Ability, Move, Toggle, WeaponSet }
    public enum ActionSlot { Free, Swift, Move, Standard, FullRound }

    public sealed class Candidate
    {
        public CandidateKind Kind;
        internal bool ShifterFury;
        internal TacticalEngine.GriffonPlan Griffon;
        internal TacticalEngine.TeleportPlan Teleport;
        /// <summary>★ v1.0.8: a teleport away from a lethal burst still coming, and the chance the burst lands before the main action.</summary>
        internal bool ForeseenEscape;
        internal float DownMeanwhile;
        internal float TeleportReach, TeleportPayoff, TeleportFullPayoff;
        /// <summary>★ v0.3.70 P1: what a teleport's landing must keep for this option (a cone's or a line's recipients).</summary>
        internal Func<Vector3, bool> TeleportKeeps;
        /// <summary>★ v0.3.70 F2: the weapon set a <see cref="CandidateKind.WeaponSet"/> option switches to.</summary>
        internal int WeaponSetIndex = -1;
        /// <summary>★ v1.0.3 review4: that set is the empty one, for claws (TacticalEngine.Claws.cs).</summary>
        internal bool ClawSet;
        /// <summary>★ v1.0.3 review4: the mount to get on (TacticalEngine.Mounting.cs); the option switches no weapon set.</summary>
        internal UnitEntityData MountUp;
        public ActionSlot Slot;
        public float Value;
        public UnitEntityData Target;
        public Vector3? Point;
        public AbilityData Ability;
        /// <summary>★ v0.3.30 competence3: a revealing area aimed where these hidden enemies vanished (HiddenEnemies.NoteTried).</summary>
        internal List<UnitEntityData> Reveals;
        public bool FullAttack;
        // A full routine can approach by a native five-foot step without spending a normal Move action.
        // Keep this separate from NeedsMove, which changes affordability and movement/ability handling.
        internal bool FullAttackApproach;
        public bool NeedsMove;
        /// <summary>★ v0.3.19 (test5): times the game gathers power before this blast (CombatMath.GatherPowerCount).</summary>
        public int GatherPower;
        public float ApproachRadius;
        public bool NeedLoS;
        // Decision-local constraint for the native path of an area escape; never retained by a game command.
        internal Func<IList<Vector3>, string> PathConstraint;
        internal TacticalEngine.MagusPayload MagusCharge;
        /// <summary>★ burst aim: a burst aimed at the ground where its anchor will be when it lands (TacticalEngine.Burst.cs).</summary>
        internal TacticalEngine.BurstPlan Burst;
        /// <summary>★ v1.0.8 release: what the re-check of a cone or line being cast weighs by (SweepWatch).</summary>
        internal float FightRounds;
        internal bool AvoidFriendlyFire = true;
        /// <summary>★ burst aim: the unit the option is aimed at - its target, or a ground-aimed burst's anchor enemy.</summary>
        internal UnitEntityData Aimed => Target ?? Burst?.Anchor;
        internal TacticalEngine.MagusPayload MagusRangedCharge;
        internal bool MagusFollowCombat, MagusFollowStrike, MagusPairedCast, MagusSourceStrike, MagusNeedsStrikeOff;
        internal float MagusCompletionFactor;
        /// <summary>Damages or disables an enemy (as opposed to buffs, heals, utility).</summary>
        public bool Offensive;
        /// <summary>★ v0.3.19 (test11): an ability whose only value here is a helpful buff (the restraint rule in Decide).</summary>
        public bool PureBuff;
        public string Label;
        /// <summary>★ kinetic-infusion-value: raw supported control contribution; diagnostic only, never a cached rule/context.</summary>
        public string InfusionNote;
        /// <summary>Native cone/shared-budget recipients for this aim; plain actor references, never a retained context.</summary>
        internal IReadOnlyCollection<UnitEntityData> GeometryRecipients;
        internal TacticalEngine.InfusionAim InfusionAim;
        internal TacticalEngine.InfusionSwitch InfusionSwitch;
        // Test[5]: bounded read-only evidence from this ordinary ability appraisal, never a counterfactual cache.
        internal TacticalEngine.ControlAimDiagnostics ControlAims;
        internal float BurnPrice;
        internal int NativeBurn;
        /// <summary>★ v0.5.0 audit (LOGIC-03): consumable shadowed by a Progressive-scoped spellbook copy; dropped after ApplyProgressive if that slot copy survives.</summary>
        internal bool DeferredBookCopy;
        internal int Witness = -1;
        public string Key;
        /// <summary>★ v0.3.7: chance the effect lands on its main target (1 for non-hostile options).</summary>
        public float SuccessChance = 1f;
        /// <summary>
        /// ★ v0.3.16: what casting this where the unit stands risks (attacks of opportunity), already in Value.
        /// ★ v0.3.17: all of it - the cost and the share lost to the chance the spell is spoilt.
        /// </summary>
        public float CastRiskCost;
        /// <summary>★ v0.3.17: the aimed enemy itself is affected (false: an area centred on it for the enemies around it).</summary>
        public bool AimAffected = true;
        /// <summary>
        /// ★ v0.3.17: walk to <see cref="MovePoint"/> first (a spot around a harmful area, the one the value was priced
        /// for), and act from there on the next decision.
        /// </summary>
        public bool MoveFirst;
        /// <summary>★ v1.0.3 review4: that walk leads to a spot with sight of its target (FindSightSpot, FindFarSightSpot).</summary>
        internal bool SightWalk;
        /// <summary>★ Fusion coverage C4: the walk lines enemies up for a line cast (one such walk a round).</summary>
        public bool LineUpWalk;
        /// <summary>★ v0.3.29 test 4: a weapon attack's walk to a free side of its target, ended once the target is in reach.</summary>
        public bool WalkEndsInReach;
        /// <summary>★ S2: the walk goes to a free side of a crowded target first (Approach.Beside); the action follows on the next
        /// decision. Turn-based that walk must fit one move action, or the action it was priced for is spent on walking.</summary>
        public bool FreeSideWalk;
        public Vector3? MovePoint;
        /// <summary>★ v0.3.17: the move was priced as entering no harmful area: refuse a game path that walks into one.</summary>
        public bool CheckPath;

        /// <summary>★ v0.3.18 (AA-2): the activatable ability a Toggle candidate switches on.</summary>
        public Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbility Toggle;
        /// <summary>★ v0.3.19 (test6): the Toggle candidate switches it off (an infusion whose burn blocks every blast).</summary>
        public bool ToggleOff;
        /// <summary>★ v0.9.0 M4.1: the metamagic rod switched on just before this cast (and off again before anything else).</summary>
        public Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbility Rod;
        /// <summary>★ v0.9.0 M4.1: what the rod adds, in the candidate's value.</summary>
        public float RodGain;
        /// <summary>★ M4 follow-up: priced on the cast as the rod makes it (Selective, Reach, Bolstered): not cast without it.</summary>
        public bool RodRequired;
        /// <summary>
        /// ★ m4b review (limit): the rod's metamagic and the probe the option was priced on (the spell carrying it) - the
        /// approach of a Reach cast is checked on the probe, as the game makes it with the rod on (AbilityData.HasMetamagic
        /// reads the rod: GetApproachDistance).
        /// </summary>
        public Metamagic RodMetamagic;
        public AbilityData RodProbe;
        /// <summary>★ m4c playtest: the rod is a Quicken rod - the cast takes the swift action, not the standard one.</summary>
        public bool RodQuickens;
        /// <summary>★ v0.3.18 (AA-3): attack modes to switch (on / off) just before this weapon attack.</summary>
        public List<KeyValuePair<Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbility, bool>> Modes;
        /// <summary>★ v0.3.18 (AA-3): how much of a change in the attack's damage value reaches this option's value (its
        /// weights and risks); 0 for options that are not weapon attacks.</summary>
        public float ModeFactor;
        /// <summary>★ v1.0.4: what the attack modes in the state this option will be made in change on each attack
        /// (ChooseAttackModes), for the weapon choices priced after them.</summary>
        internal Func<Kingmaker.Items.ItemEntityWeapon, int, KeyValuePair<int, float>> ModeDelta;
        /// <summary>★ v1.0.4: the choice this toggle takes the place of; it goes off first.</summary>
        internal Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbility Replaces;
        /// <summary>Cast-disruption timing and survival weight used by this weapon option, also for its mode alternatives.</summary>
        internal float DisruptWalkSeconds, DisruptFactor;
        /// <summary>★ v0.3.18 (AA-3): where the attack is made from (a move's end), for the AC a mode adds there.</summary>
        public Vector3? ModeAt;
        /// <summary>★ v0.3.18 (AA-3): the move's risk, where it ends, and the option's value before it (Mobility).</summary>
        internal TacticalEngine.Disengage Risk;
        public Vector3? RiskAt;
        public float PreRiskValue;
        /// <summary>★ v0.3.20 (test8): counts the attacks of opportunity along the walk the game will really take
        /// (CommandDispatcher, chosen option only); the result is kept in <see cref="SeenPathAttackers"/>.</summary>
        internal Func<IList<Vector3>, List<UnitEntityData>> CountPathAttackers;
        internal List<UnitEntityData> SeenPathAttackers;
        internal Vector3 SeenPathFrom;
        /// <summary>★ v0.3.20 (test8): the attacks of opportunity of the real walk this option was re-priced with.</summary>
        internal List<UnitEntityData> PathAttackers;
        // Present only for a Pure Mage's exceptional critical touch-heal walk.
        internal List<UnitEntityData> TouchSafetyEnemies;
        internal Vector3? TouchTargetAt;
        /// <summary>★ v0.5.0 roadmap (Batch 7B): incremental death-trigger blast penalty applied to this candidate and its pre-harm value.</summary>
        internal float DeathHarm;
        internal float PreDeathValue;

        public override string ToString() => $"{Label}={Value:F1}";

        /// <summary>★ v0.9.0 M4.3: this option issued as another ability on the same aim (a delayed burst's cast priced by its
        /// payload).</summary>
        internal Candidate CopyAs(AbilityData ability) { var copy = (Candidate)MemberwiseClone(); copy.Ability = ability; return copy; }
    }

    /// <summary>Per-decision snapshot of the battlefield as seen by one unit.</summary>
    public sealed class TacticalContext
    {
        public UnitEntityData Unit;
        public TurnController Turn;
        public CharacterSettings Settings;
        internal bool PureMageWeapon = true;
        /// <summary>★ v1.0.8 release: the enemy of its best weapon option (TacticalEngine.NoteWeaponTarget).</summary>
        internal UnitEntityData WeaponTarget;
        /// <summary>★ v1.0.4: the unit's choices of how a weapon attack is made, read once a decision.</summary>
        internal List<TacticalEngine.WeaponOption> WeaponOptions;
        /// <summary>★ v1.0.4: the best properties for each ability that enchants a weapon or armour, planned once a decision.</summary>
        internal Dictionary<Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility, TacticalEngine.BondPlan> BondPlans;
        public ModSettings Global;
        internal List<TacticalEngine.InfusionHit> ScoredInfusionHits;
        internal readonly List<Candidate> InfusionProspects = new List<Candidate>();
        internal List<AbilityData> DiscoveredAbilities;
        /// <summary>★ v0.9.0 M4.3: a delayed burst is pricing its payload (the payload is otherwise never offered).</summary>
        internal bool ScoringExpiryPayload;
        /// <summary>★ v0.9.0 M4.3: the enemy carrying this unit's copy of each unique own-attack mark (TacticalEngine.OwnMarkHolder).</summary>
        internal Dictionary<Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff, UnitEntityData> OwnMarkHolders;
        /// <summary>★ v0.9.0 M4.4: the party's live ground-control areas, listed once per decision when first needed.</summary>
        internal List<TacticalEngine.PartyControlArea> PartyControlAreas;
        /// <summary>★ v0.9.0 M4 follow-up: each partner's best castable save-spell DC per save, read once per decision.</summary>
        internal Dictionary<UnitEntityData, TacticalEngine.PartnerDcs> PartnerSaveDcs;
        /// <summary>★ M4 follow-up: the rods a probe prices (Selective, Reach, Bolstered) that may go on now, read once.</summary>
        internal List<KeyValuePair<Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbility, Kingmaker.Designers.Mechanics.Facts.MetamagicRodMechanics>> ProbeRods;
        internal bool ProbeRodsRead;
        internal Dictionary<Kingmaker.Designers.Mechanics.Facts.MetamagicRodMechanics, int[]> RodCastLevels; // ★ v1.0.2
        /// <summary>★ v1.0.4 choices2: how hard the fight is for what comes back only with a rest (ValueModel.RestraintDifficulty;
        /// at least an even fight against a boss the game marks).</summary>
        internal float SlotDifficulty = 1f;
        /// <summary>★ user-ability-blacklist: the "Abilities AI must not use" lists for this unit (taken once per decision),
        /// and <see cref="DiscoveredAbilities"/> without what they block (the same list when nothing is blocked).
        /// Discovery itself stays unfiltered; every choice and prediction of the unit's own actions reads this view.</summary>
        internal BlockScope<Kingmaker.Blueprints.BlueprintGuid> Blocks;
        internal List<AbilityData> AllowedAbilities;
        internal List<AbilityData> TeleportAbilities;
        /// <summary>★ Spell Dance (SD3): the dances the unit can start this decision (AbilityProfile.GrantsChoices).</summary>
        internal List<AbilityData> DanceAbilities;
        /// <summary>★ v1.0.6 review2: Chronomancy's Borrow Swift and Regress (TacticalEngine.TimeSpells.cs).</summary>
        internal List<AbilityData> TimeAbilities;
        /// <summary>★ v0.3.70 P1: the escape walks priced this decision (AddTeleportEscape replaces their walk).</summary>
        internal List<TacticalEngine.EscapeQuote> EscapeQuotes;
        /// <summary>★ v0.5.50 review: a teleport strike's damage value on each enemy, once per ability and decision.</summary>
        internal Dictionary<AbilityData, Dictionary<UnitEntityData, float>> StrikeValues;
        /// <summary>★ v0.3.70 features review (log size): this decision's enemies with no free side (key, short note).</summary>
        internal List<KeyValuePair<string, string>> NoFreeSideNotes;
        internal Dictionary<(UnitEntityData, bool, bool), TacticalEngine.MagusPayload> MagusPayloads;
        internal AbilityData MagusPayloadSource;
        internal bool MagusPayloadIsRanged;
        /// <summary>★ user-ability-blacklist: what a held touch charge the lists block would be worth delivered: it is kept for
        /// the player, and casting another spell over it (which drops it) still pays for it (PriceHeldCharge).</summary>
        internal float ReservedChargeValue;
        internal DecisionTimings Timings;
        internal UnusedWitness.Group Unused;
        internal Dictionary<BlueprintAbility, List<AbilityData>> BookCopies;
        /// <summary>★ v1.0.8 review2: how much of a shadow spell's creatures the enemies believe, by the spell cast.</summary>
        internal Dictionary<AbilityData, float> ShadowSummonShares;
        // Point-dispel area worth is recipient-independent and lives only for this decision. NaN means unread.
        internal Dictionary<AreaEffectEntityData, float> AreaRemovalValues;
        internal int AreaRemovalVersion;
        // Native caster-only armor result, lazily read for an affected ability. Never retained across decisions.
        internal float? ArcaneCastingChance;
        public int Round;

        public bool HasStandard, HasMove, HasSwift, HasFullRound, CanFullAttack, CanFiveFoot;
        public float MoveRange;
        /// <summary>★ v1.0.3: the creature the unit rides (null on foot). Every walk is the mount's, on the mount's movement.</summary>
        public UnitEntityData Mount;
        /// <summary>★ v1.0.3: turn-based, metres the mount can still walk this turn with both of its moves; the rider's own
        /// actions, its full attack among them, are not spent by it. 0 on foot and in real time (TacticalEngine.Mounted.cs).</summary>
        public float RideRange;
        /// <summary>★ v0.3.8: the game allows no more movement this turn (e.g. after a 5-foot step).</summary>
        public bool NoMovementLeft;
        /// <summary>★ v0.3.8: acting in a surprise round: one move OR one standard action, never both.</summary>
        public bool SurpriseRound;
        /// <summary>★ v0.3.10: a 5-foot step was taken this turn: only its remainder may still be walked.</summary>
        public bool StepTaken;
        /// <summary>★ v0.3.10: what is left of the 5-foot step (meters).</summary>
        public float FiveFootRange;
        /// <summary>★ v0.3.16: why no "Leave area" option was offered while the unit stands in a harmful area (diagnostics).</summary>
        public string LeaveNote;
        public float HpPct;
        /// <summary>
        /// ★ v0.3.70 features6 review (author-approved): negative levels the unit carries, and its character level. The game kills
        /// a unit once they reach its level (UnitLifeController), a second life bar beside its HP (<see cref="TacticalEngine.BadlyHurt"/>).
        /// </summary>
        public int Drained, Level;
        /// <summary>★ v0.5.0 roadmap (Batch 7D): an enabled attribute score is at or near instant-death drain cliff (&lt;= 4 or half+ lost).</summary>
        public bool CriticallyStatDrained;
        public List<UnitEntityData> Engagers = new List<UnitEntityData>();

        public List<UnitEntityData> Enemies = new List<UnitEntityData>();
        /// <summary>★ v0.3.30 competence3: enemies in the fight the party cannot see because invisibility hides them
        /// (in stealth for the party, Invisible condition) - only a revealing area can bring them back (TacticalEngine.Hidden.cs).</summary>
        public List<UnitEntityData> HiddenEnemies = new List<UnitEntityData>();
        /// <summary>★ v0.3.28: each ally's chance to go down with the unit where it stands (PartyShift), once per decision.</summary>
        public Dictionary<UnitEntityData, float> PartyDropHere = new Dictionary<UnitEntityData, float>();
        /// <summary>★ v0.3.28 test 2: the unit's own chance to go down where it stands (NaN until worked out).</summary>
        public float OwnDropHere = float.NaN;
        /// <summary>★ v0.3.30 competence3: what the drop model reads that no position changes, once per decision.</summary>
        internal TacticalEngine.DropTable DropTable;
        /// <summary>★ v0.3.28: the best enemy the unit can attack next turn from where it stands, for advances (AdvanceWorth).</summary>
        public UnitEntityData StayEnemy;
        public float StayValue, StayReach;
        public bool StayNeedsLos;
        /// <summary>★ v1.0.3 review5: the unit's own native leap (Death from Above), and whether it keeps its place for it.</summary>
        internal AbilityData LeapAbility;
        internal bool? LeapHeld;
        public List<UnitEntityData> Allies = new List<UnitEntityData>();   // includes Unit
        /// <summary>★ v0.3.11: enemies no path could reach this turn (TurnMemory.Unreachable).</summary>
        public HashSet<string> Unreachable = new HashSet<string>();
        /// <summary>★ v0.3.20 (test3): enemies a walk-then-act could not reach in one move this turn (TurnMemory.TooFar).</summary>
        public Dictionary<string, float> TooFar = new Dictionary<string, float>();
        /// <summary>★ v1.0.3 review5: and where they could have acted from (TurnMemory.TooFarSpots).</summary>
        public Dictionary<string, (float Value, Vector3 Point)> TooFarSpots = new Dictionary<string, (float, Vector3)>();
        /// <summary>★ v0.3.9: party members down (unconscious, not dead): only heals are aimed at them.</summary>
        public List<UnitEntityData> DownedAllies = new List<UnitEntityData>();
        /// <summary>Dead companions/pets within combat resurrection item range.</summary>
        public List<UnitEntityData> DeadAllies = new List<UnitEntityData>();
        /// <summary>★ coverage3 review: enemies now, allies by their own side (Dominate): stopped, not killed (TurnedAllies.cs).</summary>
        public HashSet<UnitEntityData> TurnedAllies = new HashSet<UnitEntityData>();
        internal List<UnitEntityData> SwarmRecipients;
        internal Dictionary<UnitEntityData, float> RevealCombatGains;
        internal Dictionary<UnitEntityData, CombatMath.AttachedSnapshot> AttachedDamage;
        public float ExpectedRounds;
        /// <summary>★ v0.3.18: the party's damage per round behind <see cref="ExpectedRounds"/> (ValueModel, prior blended with this fight).</summary>
        public float PartyDamagePerRound;
        /// <summary>
        /// ★ v0.3.18: share of the predicted enemy damage the enemies really dealt in this fight (ValueModel.DangerScale);
        /// scales the drop-chance model (IncomingDamage).
        /// </summary>
        public float DangerScale = 1f;
        public float Difficulty;
        public bool HasRangedWeapon;
        public bool HasMeleeOrShield;
        /// <summary>★ v0.3.14: what the unit's statuses let the game start (Nauseated, Staggered, CantMove).</summary>
        public ActionPermissions Permissions = ActionPermissions.None;
        /// <summary>★ v0.3.14: the unit's notable conditions, for the decision log (UnitStatus.Describe).</summary>
        public string Status = "";
        /// <summary>★ v0.3.14 (test5): enemies the game lists no weapon attack against (diagnostics).</summary>
        public int NoAttackAgainst;

        public float Distance(UnitEntityData other) => Vector3.Distance(Unit.Position, other.Position);
        /// <summary>★ v0.3.17: set by ScoreAbility - the aimed enemy itself got some of the value (not only others in the area).</summary>
        public bool AimCounted;
        /// <summary>
        /// ★ v0.3.28 test 12: the allies the last scored area or cone would catch and what that costs ("catches Seelah -52"),
        /// shown on the option's decision label; null when it catches none.
        /// </summary>
        public string FriendlyFireNote;
        // F1: a hard veto must still allow the existing bounded cone re-aim, without formatting a penalty note.
        public bool FriendlyFireVeto;
        /// <summary>★ v0.5.0 roadmap (Batch 7B): incremental death-trigger blast harm subtracted during the last ScoreAbility call.</summary>
        internal float DeathTriggerHarm;
        internal CombatMath.FusionDamageRead FusionDamageScratch;
        internal CombatMath.FusionDamageRead FusionPoolReadScratch, FusionPoolMissScratch; // ★ Fusion coverage C8: a pool's two outcomes
        internal ValueModel.ControlEnvelope FusionControlScratch;
        internal ValueModel.ControlEnvelope FusionControlPassScratch; // ★ Fusion F4: the passed-save outcome
        internal SharedHdControl.Forecast FusionSharedHd; // ★ Fusion F7: this aim's pool forecast, for one ScoreAbility call
        internal List<Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff> FusionBuffScratch;
        /// <summary>
        /// ★ v0.3.28 test 11: the revive reading of the heal valued last for (ability, ally) this decision, printed with the
        /// revive's value line (one line instead of two each round; test 10: 172 revive lines while Seelah was down).
        /// </summary>
        public readonly Dictionary<string, string> ReviveNotes = new Dictionary<string, string>();
        /// <summary>★ v0.3.17: approaches planned in this decision (TacticalEngine.PlanApproach), by target and range.</summary>
        internal readonly Dictionary<string, TacticalEngine.Approach> Approaches = new Dictionary<string, TacticalEngine.Approach>();
        /// <summary>★ v0.7.0 playtest review: clear-sight spots searched in this decision (TacticalEngine.CachedSightSpot), by target and range.</summary>
        internal readonly Dictionary<string, Vector3?> SightSpots = new Dictionary<string, Vector3?>();
        /// <summary>★ v1.0.3 review4: far sight searches made in this decision (TacticalEngine.FindFarSightSpot).</summary>
        internal int FarSightSearches;
        /// <summary>★ Fusion coverage C4: lined-up spots per line ability, once per decision (TacticalEngine.LineAim.cs).</summary>
        /// <summary>★ v1.0.3: spots that take more allies into a self-centred party area, per radius (TacticalEngine.GatherCast.cs).</summary>
        internal readonly Dictionary<int, List<TacticalEngine.GatherSpot>> GatherSpots = new Dictionary<int, List<TacticalEngine.GatherSpot>>();
        /// <summary>★ v1.0.3: a self-aimed party area is being scored as if its caster stood here.</summary>
        internal Vector3? CastCentre;
        internal readonly Dictionary<AbilityData, List<TacticalEngine.LineUp>> LineUps =
            new Dictionary<AbilityData, List<TacticalEngine.LineUp>>(SameCast.Instance);   // ★ v0.6.0 review4: fusions apart
        /// <summary>★ v0.3.29 test 4: the other units' bodies - or, walking, where their walks end - read once (TacticalEngine.Spots.cs).</summary>
        internal List<TacticalEngine.Body> Bodies;
        /// <summary>★ burst aim: the ground-aimed burst being scored (TacticalEngine.Burst.cs), set around one ScoreAbility call.</summary>
        internal TacticalEngine.BurstPlan Burst;
        /// <summary>★ burst aim: each unit's own walk, read once per decision (TacticalEngine.RouteOf; null: not walking).</summary>
        internal Dictionary<UnitEntityData, WalkRoute> BurstRoutes;
        /// <summary>★ cast disruption: the enemies casting a spell that damage can break, read once per decision (real time).</summary>
        internal Dictionary<UnitEntityData, TacticalEngine.CastInfo> Casting;
        /// <summary>★ v0.3.18: provoked attacks priced in this decision (TacticalEngine.ProvokeRisk), by place and chance.</summary>
        internal readonly Dictionary<string, TacticalEngine.Disengage> Provoked = new Dictionary<string, TacticalEngine.Disengage>();
        /// <summary>★ v0.3.18 (AA-3): the unit's attack modes, read once per decision (TacticalEngine.Modes.cs).</summary>
        internal List<TacticalEngine.UnitMode> AttackModes;
        /// <summary>★ v0.3.28 test 6: this decision's burn and arrow prices (TacticalEngine.PriceBurn).</summary>
        internal TacticalEngine.KineticPriceBook KineticPrices;
        /// <summary>★ v0.3.30 competence: active burn consequence graph, read once for this decision only.</summary>
        internal TacticalEngine.BurnConsequenceModel BurnConsequences;
        /// <summary>★ v0.3.18 (review): what the turn holds from here - the best quick option worth taking plus the best
        /// main one (ShouldStandUp compares lying down with that, not only with the option chosen first).</summary>
        public float TurnValue;

        /// <summary>★ v0.8.0 Slice 3.2: lazy decision-local footprint/summon memos cleared in Decide's finally block.</summary>
        internal Dictionary<ProjectileFootprintKey, TacticalEngine.ProjectileFootprintEntry> ProjectileFootprints;
        internal List<UnitEntityData> ProjectilePool;
        internal Dictionary<int, Vector3?> SummonPoints;
        internal Dictionary<int, TacticalEngine.SummonRangeProbe> SummonRangeProbes;
        internal bool SummonStatsCached;
        internal int AwakeEnemyCount;
        internal float AwakeEnemyAvgLevel;
        internal int FightingPartySummons;
        internal int OwnLivingSummons;
        internal bool OwnHasLivingSummon;
        internal UnitEntityData NearestEnemy;

        internal void ClearDecisionMemos()
        {
            ProjectileFootprints?.Clear();
            ProjectileFootprints = null;
            ProjectilePool?.Clear();
            ProjectilePool = null;
            SummonPoints?.Clear();
            SummonPoints = null;
            SummonRangeProbes?.Clear();
            SummonRangeProbes = null;
            SummonStatsCached = false;
            AwakeEnemyCount = 0;
            AwakeEnemyAvgLevel = 0f;
            FightingPartySummons = 0;
            OwnLivingSummons = 0;
            OwnHasLivingSummon = false;
            NearestEnemy = null;
        }
    }

    public static partial class TacticalEngine
    {
        private const float MinMainValue = 0.5f;
        private const float MinQuickValue = 2f;
        /// <summary>
        /// ★ v0.3.19 (test9): the least a free action that spends nothing (no spell slot, use, charge or burn) must be
        /// worth: it costs no other action either. Camellia's Ring of the Mad Duelist (+2 AC against one enemy) stayed
        /// under the quick bar of 2 while that enemy took a fifth of her HP a round.
        /// </summary>
        private const float MinCostlessFreeValue = 1f;

        /// <summary>★ v0.3.19 (test9): the bar a quick (free or swift) action must clear.</summary>
        private static float QuickBar(ActionSlot slot, AbilityData ability) =>
            slot == ActionSlot.Free && CostsNothing(ability) ? MinCostlessFreeValue : MinQuickValue;

        private static float QuickBar(Candidate c) => c.Slot == ActionSlot.Free && c.InfusionSwitch != null
            ? MinCostlessFreeValue // Validated resource-free switch; prospective blast burn is already in its net gain.
            : QuickBar(c.Slot, c.Kind == CandidateKind.Ability ? c.Ability : null);

        /// <summary>★ v0.3.19 (test9): an ability whose use spends nothing: no spell slot, item charge or use, no burn.</summary>
        /// <remarks>★ v0.3.23 (bombs task): nor an item the game takes as its material component (Grenadier Alchemical
        /// Weapon's flask: AbilityData.RequireMaterialComponent).</remarks>
        internal static bool CostsNothing(AbilityData ability) =>
            ability != null && ability.Spellbook == null && !(ability.SourceItem is ItemEntityUsable) && !SpendsLimitedUse(ability) &&
            !SpendsMaterial(ability) && !SpendsItemCharge(ability);

        /// <summary>
        /// ★ v0.3.70 P3: an equipped item's ability that spends one of its charges (ItemEntity.IsSpendCharges, the game's rule
        /// in SpendCharges): Evading Steps' one Dimension Door, Mass a day was read as free.
        /// </summary>
        private static bool SpendsItemCharge(AbilityData ability)
        {
            try { return ability?.SourceItem != null && ability.SourceItem.IsSpendCharges; }
            catch { return false; }
        }

        private static bool SpendsMaterial(AbilityData ability)
        {
            try { return ability.RequireMaterialComponent; }
            catch { return false; }
        }
        /// <summary>★ v0.3.25: an item used up by this use (potion, scroll, wand charge).</summary>
        private static bool IsSpentItem(AbilityData ability) =>
            ability?.SourceItem is ItemEntityUsable spent && spent.Blueprint.SpendCharges;

        /// <summary>★ v0.3.19 (test7): the least an item that is used up (potion, scroll, wand charge) must be worth.</summary>
        private const float MinSpentItemValue = 5f;
        /// <summary>~25 ft: inside Close range for low-level casters, outside most melee reach.</summary>
        private const float CasterApproachRadius = 8f;

        #region Decide

        public static Candidate Decide(UnitEntityData unit, TurnMemory memory)
        {
            // ★ coverage7 follow-ups: the deciding unit's own faction state, for the domination timeline (ObserveFaction).
            ObserveFaction(unit, IsTurnedAlly(unit), unit);
            // ★ v0.3.17: how long a decision takes ([Perf] at the end of the fight) - nothing was measured before.
            AbilityProfile.TakeBuiltCount();
            CombatMath.ClearAttackCache();   // ★ v0.3.18: attack routines are read fresh for each decision
            int collections = GC.CollectionCount(0), assessments = EnemyThreat.Assessments;
            long heapBefore = GC.GetTotalMemory(false);   // ★ v0.3.25 (audit A5): what a decision allocates, roughly
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var timings = new DecisionTimings();
            s_StrikeReads = 0;
            s_StrikeReadTicks = 0;
            s_FreeSideSearches = s_NoFreeSide = 0;
            s_ApproachHits = s_ApproachMisses = s_SpotSearches = 0;
            s_ApproachTicks = s_SpotSearchTicks = 0;
            s_DropReads = s_PartyReads = s_PartySkips = 0;
            s_DropTicks = 0;
            var chosen = Decide(unit, memory, preview: false, out _, timings);
            timings.Mark(DecisionStage.Finish);
            double ms = watch.Elapsed.TotalMilliseconds;
            FightStats.RecordDecision(unit, ms, chosen?.Label);
            // ★ v0.3.17: two decisions of the 0.3.17-test2 log took 0.8-0.9 s (median 3 ms); say which, when it happens.
            // ★ v0.3.20 (test5): and whether the game's memory clean-up (garbage collection) ran meanwhile or the enemies
            // were assessed: four 1 s decisions of the 0.3.20-test4 logs had little to weigh and built nothing new.
            if (ms > 250d)
                Main.Log($"[Perf] slow decision: {ms:F0} ms - {unit.CharacterName} R{CombatMemory.Round}: {chosen?.Label ?? "nothing"} " +
                         $"(new ability profiles built this decision: {AbilityProfile.TakeBuiltCount()}" +
                         $"{(GC.CollectionCount(0) != collections ? "; memory clean-up ran" : "")}" +
                         $"{(EnemyThreat.Assessments != assessments ? "; enemies assessed" : "")}" +
                         $"{(s_StrikeReads > 0 ? $"; enemy attacks read for the drop chance {s_StrikeReads} ({s_StrikeReadTicks * 1000d / System.Diagnostics.Stopwatch.Frequency:F1} ms)" : "")}" +
                         FreeSideNote() + ApproachNote() + DropNote() +
                         $"{(GC.CollectionCount(0) == collections ? $"; heap +{(GC.GetTotalMemory(false) - heapBefore) / 1024} KB" : "")}); {timings.Describe()}");
            return chosen;
        }

        /// <summary>
        /// <paramref name="preview"/>: what the unit would do, without logging the decision (TacticalEngine.ShouldStandUp
        /// asks it as if the unit had just stood up, which spends its move action).
        /// </summary>
        private static Candidate Decide(UnitEntityData unit, TurnMemory memory, bool preview, out TacticalContext built,
            DecisionTimings timings = null)
        {
            // ★ v0.3.18 (AA-3): Mobility the AI switched on goes off once no enemy threatens the unit (full speed again),
            // before the context reads the unit's movement.
            if (!preview)
            {
                try { MobilityHousekeeping(unit); } catch (Exception ex) { Main.Verbose($"[Modes] {unit.CharacterName}: {ex.Message}"); }
                // ★ v0.9.0 M4.1: a metamagic rod the AI switched on for its last cast goes off before anything else is chosen
                // (a cast still under way keeps it until it is done).
                if (!GameInterface.GameAPI.HasPendingCommands(unit))
                {
                    try { SettleRods(unit, null); } catch (Exception ex) { Main.Verbose($"[Rod] {unit.CharacterName}: {ex.Message}"); }
                }
            }
            var ctx = BuildContext(unit);
            if (ctx != null) ctx.Timings = timings;
            built = ctx;
            try
            {
            if (ctx != null && preview)
            {
                ctx.HasMove = false;
                ctx.HasFullRound = ctx.CanFullAttack = ctx.CanFiveFoot = false;
                ctx.MoveRange = 0f;
            }
            // ★ v0.3.19 (review): real time - a target the unit got stuck on (no sight, keeps moving) stays out of reach
            // while the unit stands where it got stuck; the round's own list starts afresh every 6 s.
            if (CombatMemory.IsRealTime)
                foreach (var e in ctx?.Enemies ?? Enumerable.Empty<UnitEntityData>())
                    // ★ v1.0.3 review4: a unit that shoots or casts still asks for a spot with sight of it (AddAdvanceCandidate).
                    if (CombatMemory.WalkRefused(unit, StuckTargetKey(e)) ||
                        CombatMemory.StillNoSight(unit, e) && !(ctx.HasRangedWeapon || PrefersBackline(ctx))) memory.Unreachable.Add(e.UniqueId);
            if (ctx != null)
            {
                ctx.Unreachable = memory.Unreachable;
                ctx.TooFar = memory.TooFar;
                ctx.TooFarSpots = memory.TooFarSpots;
            }
            if (ctx != null && !preview)
            {
                ctx.Unused = UnusedWitness.For(unit);
                ctx.Unused?.BeginDecision();
                FightStats.NoteContext(ctx);
                // ★ v0.3.70 F3: the rounds the party's summons stood in the fight (their kind's damage per round).
                try { NoteSummonRounds(ctx); } catch (Exception ex) { Main.Verbose($"[Summon] rounds: {ex.Message}"); }
                CoverageReport.ReportIfChanged(unit);   // ★ v0.3.17: diagnostics, once per fight at most
                // ★ v0.3.18: what the enemies can deal to the party this round, as predicted (uncalibrated), once per round:
                // the next rounds compare it with what they really dealt (ValueModel.DangerScale).
                if (ctx.Enemies.Count > 0 && FightStats.NeedsPrediction(ctx.Round))
                {
                    try { FightStats.NotePrediction(ctx.Round, ctx.Allies.Sum(a => IncomingDamageRaw(ctx, a, a.Position))); }
                    catch (Exception ex) { Main.Verbose($"[Calib] prediction: {ex.Message}"); }
                }
            }
            if (ctx == null || ctx.Enemies.Count == 0)
            {
                timings?.Mark(DecisionStage.Context);
                if (preview) return null;
                // ★ v0.3.30 competence3: the only enemies left are hidden by invisibility - reveal them where they vanished.
                if (ctx != null && ctx.HiddenEnemies.Count > 0)
                {
                    Candidate reveal = null;
                    try { reveal = RevealHidden(ctx); }
                    catch (Exception ex) { Main.Verbose($"[Hidden] {unit.CharacterName}: {ex.Message}"); }
                    if (reveal != null)
                    {
                        LogDecision(ctx, new List<Candidate> { reveal }, reveal);
                        return reveal;
                    }
                }
                // ★ v1.0.3 review4: the last enemies are held in this unit's own pit - end it (TacticalEngine.Pits.cs).
                if (ctx != null)
                {
                    Candidate release = null;
                    try { release = ReleasePit(ctx, memory) ?? HealDuringPause(ctx, memory); }
                    catch (Exception ex) { Main.Verbose($"[Pit] {unit.CharacterName}: {ex.Message}"); }
                    if (release != null && !memory.Failed.Contains(release.Key))
                    {
                        LogDecision(ctx, new List<Candidate> { release }, release);
                        return release;
                    }
                }
                if (CombatMemory.IsRealTime) NoteEnemyAvailability(unit, false);
                else Main.Log($"[Tactics] {unit.CharacterName}: no reachable enemies - end turn");
                return null;
            }
            if (!preview && CombatMemory.IsRealTime) NoteEnemyAvailability(unit, true);

            // ★ v0.3.15: judge the last ability this unit used before choosing again (did the game do anything with it?).
            // ★ v0.3.20 (audit LIF-001): and count it as cast only if its command acted.
            if (!preview)
            {
                CastOutcome.Settle(unit);
                CombatMemory.SettleCast(unit);
                // ★ v0.3.70 P2 (author-approved): a summon declines an ally's area effect that forbids spells worth more to it
                // than the effect. When that gives its spells back now, the decision reads the unit afresh.
                bool spellsBack = false;
                try { spellsBack = SwitchCostlyAccept(ctx); }
                catch (Exception ex) { Main.Verbose($"[Toggle] {unit.CharacterName}: {ex.Message}"); }
                if (spellsBack)
                {
                    var fresh = BuildContext(unit);
                    if (fresh != null && fresh.Enemies.Count > 0)
                    {
                        fresh.Timings = timings;
                        fresh.Unreachable = memory.Unreachable;
                        fresh.TooFar = memory.TooFar;
                        fresh.TooFarSpots = memory.TooFarSpots;
                        fresh.Unused = ctx.Unused;
                        ctx.ClearDecisionMemos();
                        ctx = fresh;
                        built = ctx;
                    }
                }
            }
            timings?.Mark(DecisionStage.Context);

            // ★ v0.5.0 roadmap (Batch 7B): decision-local lazy death-trigger quotes (released on exit).
            using var deathTriggerScope = EnterDeathTriggerScope(ctx);

            var candidates = new List<Candidate>();
            try { AddWeaponCandidates(ctx, candidates); } catch (Exception ex) { Main.Error($"[Tactics] weapon candidates: {ex}"); }
            try { AddMagusWeaponCandidates(ctx, candidates); } catch (Exception ex) { Main.Error($"[Magus] weapon candidates: {ex}"); }
            // ★ v0.3.18 (AA-3): each weapon option with its best attack modes.
            try { foreach (var c in candidates.Where(c => c.Kind == CandidateKind.WeaponAttack).ToList()) ChooseAttackModes(ctx, c); }
            catch (Exception ex) { Main.Error($"[Tactics] attack modes: {ex}"); }
            // ★ v1.0.4 (author request): then with the best arrows, critical feat and other weapon choices for its target.
            try { ChooseWeaponToggles(ctx, candidates); }
            catch (Exception ex) { Main.Error($"[Tactics] weapon choices: {ex}"); }
            KeepOutOfMelee(ctx, candidates);
            NoteWeaponTarget(ctx, candidates);   // ★ v1.0.8 release: the enemy its own buffs are weighed against
            // ★ v0.3.70 F2 (author request): a mixed-range unit's other weapon set (bow or blade), against the weapon options above.
            if (!preview)
            {
                try { AddWeaponSetCandidate(ctx, candidates); }
                catch (Exception ex) { Main.Verbose($"[Tactics] {unit.CharacterName}: weapon set: {ex.Message}"); }
                try { AddMountCandidate(ctx, candidates); }
                catch (Exception ex) { Main.Verbose($"[Mounted] {unit.CharacterName}: mounting not priced: {ex.Message}"); }
            }
            timings?.Mark(DecisionStage.Weapons);
            try { AddAbilityCandidates(ctx, candidates, captureControlAims: !preview, memory: memory); } catch (Exception ex) { Main.Error($"[Tactics] ability candidates: {ex}"); }
            PreferLeapToCharge(candidates);
            try { AddMagusCastPlans(ctx, candidates, preview); } catch (Exception ex) { Main.Error($"[Magus] cast plans: {ex}"); }
            // ★ v0.3.28 test 6: Deadly Aim and other attack modes on a kinetic archer's blasts (one bow attack each).
            try { ChooseBlastAttackModes(ctx, candidates); } catch (Exception ex) { Main.Error($"[Tactics] blast attack modes: {ex.Message}"); }
            timings?.Mark(DecisionStage.Abilities);
            // ★ v0.3.19 (test6): kineticists - burn priced, and what to do when burn blocks every blast.
            try { PriceBurn(ctx, candidates); AddKineticCandidates(ctx, candidates, preview); }
            catch (Exception ex) { Main.Error($"[Tactics] kineticist candidates: {ex}"); }
            timings?.Mark(DecisionStage.Kinetic);
            if (PureMagePolicy.IsActive(ctx.Settings)) candidates.RemoveAll(c => !PureMageAllows(ctx, c));
            KeepOutOfMelee(ctx, candidates);
            try { AddMovementCandidates(ctx, candidates); } catch (Exception ex) { Main.Error($"[Tactics] movement candidates: {ex}"); }
            // ★ v0.3.20 (test8): an option whose real walk provoked more than its straight line, at the real walk's price.
            try { RepriceRealPaths(ctx, candidates, memory); } catch (Exception ex) { Main.Error($"[Tactics] real path prices: {ex}"); }
            KeepOutOfMelee(ctx, candidates);
            // ★ summons review (S2): a native teleport is offered against the weapon approaches and advances priced above
            // (their final values and destinations). Not in a preview, which plans no move (and so no approach).
            if (!preview)
            {
                try { AddTeleportApproach(ctx, candidates, memory); }
                catch (Exception ex) { Main.Error($"[Teleport] {unit.CharacterName}: approach unavailable: {ex.Message}"); }
                // ★ v0.5.50 review: and a teleport strike (Demonic Charge) for its own damage, with no attack to follow.
                try { AddTeleportStrike(ctx, candidates, memory); }
                catch (Exception ex) { Main.Error($"[Teleport] {unit.CharacterName}: strike unavailable: {ex.Message}"); }
                // ★ v0.3.70 P1 (author-approved movement): and against the escape walks (withdraw, area exit, reach, swarm).
                try { AddTeleportEscape(ctx, candidates, memory); }
                catch (Exception ex) { Main.Error($"[Teleport] {unit.CharacterName}: escape unavailable: {ex.Message}"); }
            }
            // ★ v0.3.18 (AA-2): after the others, so a toggle that forbids spells is priced against the best spell.
            try { AddToggleCandidates(ctx, candidates, preview); } catch (Exception ex) { Main.Error($"[Tactics] toggle candidates: {ex}"); }
            // ★ v1.0.4 (author request): a shield's attack, and bombs thrown as a full attack.
            if (!preview)
            {
                try { AddShieldBashChoice(ctx, candidates); } catch (Exception ex) { Main.Error($"[Tactics] shield bash: {ex.Message}"); }
                try { ChooseFastBombs(ctx, candidates); } catch (Exception ex) { Main.Error($"[Bombs] {unit.CharacterName}: {ex.Message}"); }
            }
            try { AddShifterFuryCandidates(ctx, candidates); } catch (Exception ex) { Main.Error($"[Tactics] Shifter Fury candidates: {ex}"); }
            // ★ v0.3.18 (AA-3): Mobility before a move that would provoke.
            try { AddMobilityCandidate(ctx, candidates, memory, preview); } catch (Exception ex) { Main.Error($"[Tactics] mobility: {ex}"); }
            try { PriceHeldCharge(ctx, candidates); } catch (Exception ex) { Main.Error($"[Tactics] held charge: {ex.Message}"); }
            // ★ Spell Dance: starting a dance, then what each choice gives up of the others (after every candidate exists).
            try { AddSpellDanceCandidates(ctx, candidates, memory); } catch (Exception ex) { Main.Error($"[Dance] {unit.CharacterName}: {ex.Message}"); }
            try { AddTimeSpellCandidates(ctx, candidates, memory); } catch (Exception ex) { Main.Error($"[Time] {unit.CharacterName}: {ex.Message}"); }
            try { PriceChoiceSets(ctx, candidates); } catch (Exception ex) { Main.Error($"[Dance] {unit.CharacterName}: choices: {ex.Message}"); }
            timings?.Mark(DecisionStage.Movement);

            var usable = candidates
                .Where(c => PureMageAllows(ctx, c) && c.Value > 0f && Affordable(ctx, c) && !memory.Failed.Contains(c.Key) && !SilentlyFailing(ctx, c) &&
                            !PolicyBlocks(ctx, c) && !PointlessAgainstHelpless(ctx, c, preview) && !SparesTurnedAlly(ctx, c))
                .OrderByDescending(c => c.Value)
                .ToList();

            // Validate only selected walks before a quick mark or boost can spend resources on the follow-up.
            // Preview remains a scoring read; actual issue revalidates through CommandDispatcher.Run.
            if (!preview)
            {
                try { usable = PreflightMainCandidates(ctx, usable, memory, candidates); }
                catch (Exception ex)
                {
                    Main.Error($"[Approach] {unit.CharacterName}: preparation failed: {ex.Message}");
                    usable = usable.Where(c => QuickAction(c) || !RequiresApproachValidation(c)).ToList();
                }
            }
            // Run the final policy on feasible plans. Preparation uses silent policy views of the complete list,
            // so a rejected low tier can expose an already-scored higher tier without another full Decide pass.
            if (ctx.Settings.SpellPolicy == SpellResourcePolicy.Progressive)
            {
                try { usable = ApplyProgressive(ctx, usable); }
                catch (Exception ex) { Main.Error($"[Progressive] {unit.CharacterName}: {ex.Message} - policy skipped"); }
                // ★ v0.5.0 audit (LOGIC-03): now that Conservative (Progressive) has kept or withheld spellbook copies,
                // suppress shadowed consumables only when a dominating spellbook copy actually survived.
                usable = FilterDeferredBookCopyItems(ctx, usable);
            }
            // ★ v0.5.80 review2 (author request): healing a party member, spells first, abilities second, potions third,
            // scrolls fourth, wands last (HealOrderRules), among the heals that survived every policy above.
            try { usable = ApplyHealOrder(ctx, usable, preview); }
            catch (Exception ex) { Main.Error($"[Heal] {unit.CharacterName}: heal order skipped: {ex.Message}"); }
            var beforeMarks = usable;
            timings?.Mark(DecisionStage.Preparation);
            try { usable = CoupleOwnAttackMarks(ctx, usable, memory); }
            catch (Exception ex) { Main.Error($"[Tactics] {unit.CharacterName} marks: {ex.Message}"); }
            // ★ v0.3.23 (bombs task): a weapon-hit rider (Alchemical Weapon's flask) only before a weapon attack this turn.
            try { usable = CoupleWeaponRiders(ctx, usable, explain: !preview); }
            catch (Exception ex) { Main.Error($"[Tactics] {unit.CharacterName} weapon riders: {ex.Message}"); }
            // ★ v0.3.19 (test9): next-spell boosts (Arcane Reservoir) are worth what they add to the spell cast next.
            try { usable = CoupleSpellBoosts(ctx, usable); }
            catch (Exception ex) { Main.Error($"[Tactics] {unit.CharacterName} spell boosts: {ex.Message}"); }
            // ★ v0.9.0 M4.1: a metamagic rod that is off goes with the spell it improves enough to spend a charge on.
            try { usable = CoupleMetamagicRods(ctx, usable, explain: !preview); }
            catch (Exception ex) { Main.Error($"[Rod] {unit.CharacterName}: rods skipped: {ex.Message}"); }
            timings?.Mark(DecisionStage.Boosts);
            // ★ v0.3.70 playtest: what this unit's spells are worth over its other main actions, for a prohibition's price.
            if (!preview)
            {
                try { NoteSpellEdge(ctx, usable); } catch (Exception ex) { Main.Verbose($"[Tactics] spell edge: {ex.Message}"); }
            }
            try { AddInfusionChoice(ctx, usable, preview); }
            catch (Exception ex) { ReportOnce($"infusion-search-error|{unit.UniqueId}|{ex.GetType().Name}",
                $"[Kinetic] {unit.CharacterName}: substance search unavailable ({ex.GetType().Name}); retaining ordinary actions"); }
            try { AddMetakinesisChoice(ctx, usable, preview); }
            catch (Exception ex) { ReportOnce($"metakinesis-error|{unit.UniqueId}|{ex.GetType().Name}",
                $"[Kinetic] {unit.CharacterName}: metakinesis comparison unavailable ({ex.GetType().Name})"); }
            timings?.Mark(DecisionStage.Infusions);

            // ★ v0.3.19 (test9): the best quick action that clears its own bar (a free action that spends nothing has a
            // lower one, QuickBar).
            var quick = usable.FirstOrDefault(c => (c.Slot == ActionSlot.Free || c.Slot == ActionSlot.Swift) && c.Value >= QuickBar(c));
            var main = usable.FirstOrDefault(c => c.Slot != ActionSlot.Free && c.Slot != ActionSlot.Swift);
            // ★ v0.3.22 (fixes2 review, author-approved): an action the unit can do from where it stands wins a tie (within
            // 1 %, a difference the estimates cannot resolve) against one that walks there first. Orvath's Color Spray
            // "into Entangle" and his Sleep from where he stood were both 61.6; he walked into his own Entangle, was
            // entangled and spent his next action leaving it (real-time fight 5). A move that is itself the point
            // (withdraw, leave an area, step out of melee) is not an action that walks first.
            if (main != null && main.Kind != CandidateKind.Move && WalksBeforeActing(main))
            {
                var inPlace = usable.FirstOrDefault(c => c.Slot != ActionSlot.Free && c.Slot != ActionSlot.Swift && !WalksBeforeActing(c));
                if (inPlace != null && inPlace.Value >= main.Value * 0.99f) main = inPlace;
            }

            // ★ v0.3.25 (Psionics): a move-action ability (Gain Psionic Focus with Psionic Meditation, a performance started as
            // a move action) and the turn's standard action after it can beat a full round that takes both: the pair is
            // compared, not the move action alone - the full attack won whenever it beat the move action by itself, so the
            // focus was never regained while a full attack was possible. Neither may walk, nor the standard gather power
            // (that takes the move action too).
            if (main != null && main.Slot == ActionSlot.FullRound && ctx.HasMove && ctx.HasStandard)
            {
                var moveAbility = usable.FirstOrDefault(c => c.Slot == ActionSlot.Move && !c.NeedsMove && !c.MoveFirst &&
                                                             (c.Kind == CandidateKind.Ability || c.Kind == CandidateKind.Toggle) &&
                                                             c.Value >= MinMainValue && !WalksBeforeActing(c));
                var standard = moveAbility == null ? null
                    : usable.FirstOrDefault(c => c.Slot == ActionSlot.Standard && !c.NeedsMove && !c.MoveFirst && c.GatherPower == 0 &&
                                                 c.Value >= MinMainValue && !WalksBeforeActing(c));
                if (standard != null && moveAbility.Value + standard.Value > main.Value)
                {
                    if (!preview)
                        ReportOnce($"movepair|{unit.UniqueId}|{CombatMemory.Round}|{moveAbility.Key}",
                                   $"[Tactics] {unit.CharacterName}: {moveAbility.Label} ({moveAbility.Value:0.#}, move) then {standard.Label} " +
                                   $"({standard.Value:0.#}) over {main.Label} ({main.Value:0.#}, full round)");
                    main = moveAbility;
                }
            }

            // ★ shifter-forms (§174): Shifter's Fury in a human body waits only while a new major form is this turn's main
            // action; otherwise it is taken now (a positive form that loses to the main action no longer keeps it off).
            if (quick != null && quick.ShifterFury) quick = HoldFuryForForm(ctx, usable, quick, main, preview);

            // ★ m4c playtest: a spell a Quicken rod makes swift needs the swift action a quick action would take first.
            if (quick != null && quick.Slot == ActionSlot.Swift)
            {
                var quickened = QuickenedOverSwift(ctx, usable, quick, preview);
                if (quickened != null)
                {
                    quick = null;
                    main = quickened;
                }
            }

            // ★ v1.0.8: real time, a teleport away from a lethal burst comes before what the burst would interrupt.
            OrderForeseenEscape(ctx, usable, ref quick, ref main);
            // ★ v1.0.8 release: and a heal for an ally in danger of going down comes before a free or swift action (real time).
            if (quick != null && UrgentHealFirst(ctx, quick, main)) quick = null;

            Candidate chosen = null;
            if (quick != null) chosen = quick;
            else if (main != null && main.Value >= MinMainValue) chosen = main;
            // ★ v0.3.21: nothing clears the bar, but a weapon attack from where the unit stands still does some good to an
            // enemy that is up - better than the action unused. Aeiluvetar ended round 7 with every action left beside
            // the last enemy, a Skeletal Champion Archer her arrows hardly hurt (0.49; 0.3.20 turn-based log, fight 3).
            // Not on a disabled enemy: there the bar keeps a sleeping or held enemy from being woken for a sliver.
            else chosen = usable.FirstOrDefault(WeakWeaponFallback);
            if (chosen == null && PureMagePolicy.IsActive(ctx.Settings))
                chosen = usable.FirstOrDefault(PureMageCantripFallback);
            // ★ v0.5.0 roadmap (Batch 7B): encounter-progress guarantee — when every remaining attack was suppressed by
            // an enemy's death-trigger blast and no safer useful action exists, pick the least-harmful affordable attack.
            if (chosen == null)
                chosen = DeathTriggerProgressFallback(ctx, candidates, memory, preview);
            // ★ v0.3.19 (test11): restraint with buffs that take the turn's Standard or full-round action - the player's
            // wish: such a buff is cast over the best immediate main action only when clearly better
            // (ValueModel.BuffBeatsImmediate, 15 %); a near tie or a weaker case goes to the immediate action.
            if (chosen != null && chosen == main && main.PureBuff && (main.Slot == ActionSlot.Standard || main.Slot == ActionSlot.FullRound))
            {
                var immediate = usable.FirstOrDefault(c => c != main && !c.PureBuff && c.Slot != ActionSlot.Free && c.Slot != ActionSlot.Swift &&
                                                           c.Value >= MinMainValue);
                if (immediate != null && !ValueModel.BuffBeatsImmediate(main.Value, immediate.Value))
                {
                    if (!preview)
                        ReportOnce(Core.DiagnosticLogPolicy.RoundNoteKey("restraint", CombatMemory.Fight, unit.UniqueId, ctx.Round, main.Key),
                                   () => $"[Buff] {unit.CharacterName}: {main.Label} ({main.Value:0.#}) not cast - {immediate.Label} " +
                                   $"({immediate.Value:0.#}) is within {ValueModel.BuffMargin:P0}; {BuffNote(unit, main)}");
                    chosen = immediate;
                    main = immediate;
                }
            }
            // ★ gaps2: once per fight/round, cast and recipient. Format the appraisal only when that key is new.
            if (!preview && chosen != null &&
                (chosen.Kind == CandidateKind.Ability && (chosen.PureBuff || chosen.Label.Contains("(buff") || chosen.Label.Contains("+buff")) ||
                 chosen.Kind == CandidateKind.Toggle && chosen.PureBuff))
            {
                var other = usable.FirstOrDefault(c => c != chosen && !c.PureBuff && (c.Slot == ActionSlot.Free || c.Slot == ActionSlot.Swift) ==
                                                                     (chosen.Slot == ActionSlot.Free || chosen.Slot == ActionSlot.Swift));
                ReportOnce(Core.DiagnosticLogPolicy.RoundNoteKey("buffwhy", CombatMemory.Fight, unit.UniqueId, ctx.Round, chosen.Key),
                           () => $"[Buff] {unit.CharacterName}: {chosen.Label} = {chosen.Value:0.#} ({chosen.Slot}) - {BuffNote(unit, chosen)}" +
                           (other != null ? $"; best other: {other.Label} = {other.Value:0.#}" : ""));
            }

            ctx.TurnValue = (quick != null ? quick.Value : 0f) +
                            (main != null && main.Value >= MinMainValue ? main.Value : 0f);
            if (preview) return chosen;
            LogControlAimDiagnostics(ctx, chosen);
            LogReachStandoffDiagnostics(ctx, candidates, chosen, memory);
            // ★ v0.3.20 (test8): a move priced on the straight line has the game's real walk counted before it is made.
            if (chosen?.RiskAt != null) chosen.CountPathAttackers = RealPathCounter(ctx, chosen);
            FlushNoFreeSide(ctx);   // ★ v0.3.70 features review: one row for the decision's crowded enemies
            LogDecision(ctx, usable, chosen);
            NoteConfirmedLaneBlocks(ctx, candidates, chosen);   // ★ v0.8.0 review2
            NoteDeathTriggerAvoided(ctx, candidates, chosen);   // ★ v0.5.0 roadmap (Batch 7B)
            NoteFastBombs(unit, chosen);   // ★ v0.3.23 (bombs task)
            NoteArcherChoice(ctx, usable, chosen);   // ★ v0.3.23 (quiver task)
            // ★ kinetic-infusion-value: only the chosen plan is logged, after its existing native burn pricing.
            if (chosen?.InfusionNote != null)
                Main.Log($"[Kinetic] {unit.CharacterName}: {chosen.InfusionNote}; chosen {chosen.Label} = {chosen.Value:F1} " +
                         "(infusion contribution before delivery-risk discounts; burn penalty is the existing [burn] label, absent at zero burn)");
            // ★ v0.3.16 (test2): options exist but none is worth anything or affordable - name the best of them. Seelah
            // ended round 1 with all her actions and 4 enemies, and the log could not say why.
            // ★ v0.3.16: also on movement-only turns (nauseated), with why "Leave area" was not offered: Seelah stayed
            // nauseated next to the Corrupted Mongrels for three turns and the log could not say why.
            // ★ v0.3.19 (release): not once the main action is spent (only "not affordable" options are left then).
            if (chosen == null && usable.Count == 0 && (candidates.Count > 0 || ctx.LeaveNote != null) &&
                (ctx.HasStandard || ctx.LeaveNote != null) && !CombatMemory.IsRealTime)
                Main.Log($"[Tactics] {unit.CharacterName}: nothing worth doing" +
                         (candidates.Count > 0
                             ? $" - best of {candidates.Count} options: " +
                               string.Join(" | ", candidates.OrderByDescending(c => c.Value).Take(4).Select(c =>
                                   $"{c.Label}={c.Value:F1}" + (!Affordable(ctx, c) ? " (not affordable)" :
                                                               memory.Failed.Contains(c.Key) ? " (failed this turn)" :
                                                               SilentlyFailing(ctx, c) ? " (did nothing before)" :
                                                               // ★ v0.3.17: Smite Evil listed as the best option of
                                                               // eleven idle turns - kept only with an attack after it.
                                                               beforeMarks.Contains(c) ? " (helps own attacks only: no attack this turn)" : "")))
                             : "") +
                         (ctx.LeaveNote != null ? $"; {ctx.LeaveNote}" : ""));
            // ★ v0.3.14 (test5): a turn-based unit with its actions unused and not a single option: say why.
            if (candidates.Count == 0 && ctx.HasStandard && !CombatMemory.IsRealTime)
                Main.Log(PureMagePolicy.IsActive(ctx.Settings)
                    ? $"[Tactics] {unit.CharacterName}: Pure Mage - no useful permitted cast or support action; physical fallback withheld"
                    : $"[Tactics] {unit.CharacterName}: no option at all - the game lists no weapon attack against " +
                         $"{ctx.NoAttackAgainst} of {ctx.Enemies.Count} enemies, no ability or move was usable" +
                         (ctx.Permissions.Notes.Length > 0 ? $" ({ctx.Permissions.Notes})" : ""));
            return chosen;
            }
            finally
            {
                ctx?.ClearDecisionMemos();
            }
        }

        /// <summary>
        /// ★ v0.3.19 (class audit B2): what lengthening the caster's own active buffs is worth (Cackle: +1 round of each
        /// hex on everyone within 30 feet). A hex on an enemy: one more round of its share of that enemy's worth
        /// (ValueModel's control scale, AbilityProfile.ControlShareOf), only for the part of the extra time the fight
        /// still lasts - a hex with more rounds left than the fight gains nothing. On an ally, a quarter of a round of
        /// its worth per round. No save: the game only adds time (ContextActionReduceBuffDuration, Increase).
        /// </summary>
        private static float ExtensionValue(TacticalContext ctx, AbilityData ability, AbilityProfile profile,
                                            List<UnitEntityData> enemies, List<UnitEntityData> allies, out int lengthened)
        {
            lengthened = 0;
            var unit = ctx.Unit;
            var context = CombatMath.CreateContext(ability, new Kingmaker.Utility.TargetWrapper(unit));
            float total = 0f;
            foreach (var target in enemies.Concat(allies))
            {
                foreach (var extension in profile.Extensions)
                {
                    var buff = target.Buffs.Enumerable.FirstOrDefault(b => b.Blueprint == extension.Key && b.Context?.MaybeCaster == unit);
                    if (buff == null) continue;
                    float added = 1f;
                    try { if (context != null) added = Math.Max(0.5f, (float)extension.Value.Calculate(context).Seconds.TotalSeconds / 6f); } catch { }
                    float left = buff.IsPermanent ? 100f : (float)buff.TimeLeft.TotalSeconds / 6f;
                    float useful = Mathf.Clamp(ctx.ExpectedRounds - left, 0f, added);
                    if (useful <= 0f) continue;
                    // The side decides, not the buff's Harmful flag (hexes are not all flagged): only the caster's own copy
                    // counts (the game's Conditional is HasBuffFromCaster). A sleeping enemy kept asleep is the point of
                    // lengthening Slumber: no discount for being disabled.
                    if (!unit.IsEnemy(target) && !MayBuff(ctx.Settings, unit, target)) continue;   // ★ v1.0.6 review2
                    float share = AbilityProfile.ControlShareOf(extension.Key);
                    float threat = CombatMath.ControlWorth(target);
                    // Threat is a quarter for a disabled enemy; when this hex is what disables it, keeping it is full worth.
                    if (share >= 1f && CombatMath.IsDisabled(target)) threat *= 4f;
                    float worth = unit.IsEnemy(target) ? threat * share : 0.25f * ValueModel.PerRound(Level(target));
                    total += worth * useful;
                    lengthened++;
                }
            }
            return total;
        }

        /// <summary>★ v0.3.19 (test11): the appraisal behind a buff candidate, for the log.</summary>
        private static string BuffNote(UnitEntityData unit, Candidate c) =>
            c.Kind == CandidateKind.Toggle ? LastToggleAppraisal(unit, c.Key) ?? "no appraisal" :
            c.Ability == null ? "" : $"{LastAppraisal(unit, c.Ability, c.Target ?? unit) ?? "no appraisal"}; ability={CombatMemory.AbilityKey(c.Ability)}";

        /// <summary>
        /// ★ v0.3.15: casting another spell drops a held touch charge (TouchSpellsController: any spell or spell-like
        /// ability not from an item removes it). Those options pay for the charge they throw away: the best value the
        /// charge has now. Camellia held an Inflict Light Wounds charge and cast Divine Zap over it.
        /// </summary>
        private static void PriceHeldCharge(TacticalContext ctx, List<Candidate> candidates)
        {
            PriceEldritchReservation(ctx, candidates);
            if (CastOutcome.HeldChargeOf(ctx.Unit) == null) return;
            var charges = candidates.Where(c => c.Kind == CandidateKind.Ability && c.Ability?.StickyTouch != null).ToList();
            float magusHeld = MagusChargeReservation(ctx, candidates);
            // ★ user-ability-blacklist: a blocked charge is kept for the player and priced the same way.
            if (charges.Count == 0 && ctx.ReservedChargeValue <= 0f && magusHeld <= 0f) return;
            float held = Math.Max(Math.Max(charges.Count > 0 ? charges.Max(c => c.Value) : 0f, ctx.ReservedChargeValue), magusHeld);
            if (held <= 0f) return;
            foreach (var c in candidates)
            {
                if (c.Kind != CandidateKind.Ability || c.Ability == null || c.Ability.StickyTouch != null || c.Ability.SourceItem != null) continue;
                var type = c.Ability.Blueprint.Type;
                if (type != AbilityType.Spell && type != AbilityType.SpellLike) continue;
                c.Value -= held;
                c.Label += " [drops held touch]";
            }
        }

        /// <summary>
        /// ★ v0.3.27 (0.3.26 log): every enemy left is helpless (asleep, held...) and is being finished: a summon or a pure
        /// buff (performance, self buff) does nothing more. With a sleeping Cambion Fighter left for Seelah's Coup de Grace,
        /// Orvath spent a daily Demonic Art summon and Camellia started Inspired Rage for that new demon alone.
        /// </summary>
        private static bool PointlessAgainstHelpless(TacticalContext ctx, Candidate c, bool preview)
        {
            if (!CombatMath.OnlyDisabledEnemiesLeft) return false;
            bool pointless = c.PureBuff ||
                             c.Kind == CandidateKind.Ability && c.Ability != null && (AbilityProfile.Get(c.Ability)?.Summons ?? false);
            if (pointless && !preview)
                ReportOnce($"helpless-only|{ctx.Unit.UniqueId}|{CombatMemory.Round}",
                           $"[Tactics] {ctx.Unit.CharacterName}: only helpless enemies left - no summons or pure buffs (e.g. {c.Label})");
            return pointless;
        }

        /// <summary>
        /// ★ user-ability-blacklist: the option would start something the lists block - an attack mode it switches on, a
        /// toggle, a Gather Power before its blast (abilities themselves never become options). Execute checks again.
        /// </summary>
        private static bool PolicyBlocks(TacticalContext ctx, Candidate c) =>
            !ctx.Blocks.IsEmpty && UserAbilityPolicy.Blocks(ctx.Blocks, ctx.Unit, c, out _);

        /// <summary>
        /// ★ v0.3.15: an ability the game silently did nothing with twice on that target this fight (CastOutcome), or a
        /// new cast of the touch spell whose charge the unit already holds: that cast would replace the charge and spend
        /// another slot, scroll or potion, while delivering the held one is free. Camellia drank a second Cure Moderate
        /// Wounds potion while still holding the first one's charge.
        /// </summary>
        private static bool SilentlyFailing(TacticalContext ctx, Candidate c)
        {
            // ★ v0.3.18 (test11): a walk the real-time path check refused from where the unit still stands.
            if (CombatMemory.WalkRefused(ctx.Unit, c.Key)) return true;
            // ★ v0.3.29 test 6 (author-approved): boxed in where it stands - no walk for a round (TacticalEngine.Spots.cs).
            if (BoxedInWalk(ctx, c)) return true;
            // ★ v0.3.19 (test9): real time - an enemy the unit could not get sight of from here (any option on it walks the
            // same way), while neither has moved.
            // ★ burst aim: a ground-aimed burst answers for its anchor enemy (Candidate.Aimed), as a unit aim did.
            var aimed = c.Aimed;
            // ★ v1.0.3 review4: not an option that walks to a spot with sight of it first.
            if (aimed != null && aimed != ctx.Unit && !c.SightWalk && ctx.Unit.IsEnemy(aimed) && CombatMemory.StillNoSight(ctx.Unit, aimed)) return true;
            // ★ v1.0.3 review4 (review3 real-time log): the crowd round it kept this unit out twice or more.
            if (CrowdedOut(ctx, c)) return true;
            // ★ v0.3.24 (build1 logs, author-approved): a target the game's path does not lead to, found by any party member.
            if (c.Target != null && ctx.Unit.IsEnemy(c.Target) && CombatMemory.OutOfWalkingReach(c.Target) && WalksIntoMelee(ctx, c)) return true;
            if (c.Kind != CandidateKind.Ability || c.Ability == null) return false;
            return CastOutcome.IsBlocked(ctx.Unit, c.Ability, aimed) || CastOutcome.WouldReplaceHeldCharge(ctx.Unit, c.Ability, c.Target) ||
                   CastOutcome.AreaBlocked(ctx.Unit, c.Ability) ||   // ★ v0.8.0 review2
                   // ★ v1.0.3 (review6 playtest): the game takes nobody into lasting areas at the moment (CastOutcome.Areas.cs).
                   CastOutcome.AreasStalled && (AbilityProfile.Get(c.Ability)?.OnlyThroughArea ?? false);
        }

        /// <summary>★ v0.3.24: the option has to walk into melee or touch reach of its target: a weapon attack of a unit
        /// without a ranged weapon from more than 3 m, Charge, a touch ability that walks first, an advance to within 3 m.</summary>
        private static bool WalksIntoMelee(TacticalContext ctx, Candidate c)
        {
            try
            {
                float gap = Vector3.Distance(ctx.Unit.Position, c.Target.Position) - ctx.Unit.Corpulence - c.Target.Corpulence;
                switch (c.Kind)
                {
                    case CandidateKind.WeaponAttack:
                        return !ctx.HasRangedWeapon && gap > 3f;
                    case CandidateKind.Move:
                        return c.ApproachRadius > 0f && c.ApproachRadius <= 3f && gap > 3f;
                    case CandidateKind.Ability:
                        if (c.Ability == null) return false;
                        if (AbilityProfile.Get(c.Ability)?.IsCharge ?? false) return true;
                        return (c.NeedsMove || c.MoveFirst) && c.Ability.Range == Kingmaker.UnitLogic.Abilities.Blueprints.AbilityRange.Touch;
                    default:
                        return false;
                }
            }
            catch { return false; }
        }

        /// <summary>
        /// ★ v0.6.0 review6: the aim for a cast whose spawned area drifts (AbilityProfile.AreaMetersPerRound): the same spot,
        /// as a point with the orientation from the caster to it, so the area moves away from the caster. Any other cast, or
        /// one that cannot target a point, keeps <paramref name="wrapper"/>.
        /// </summary>
        private static TargetWrapper MovingAreaAim(UnitEntityData unit, Candidate c, TargetWrapper wrapper)
        {
            try
            {
                var profile = AbilityProfile.Get(c.Ability);
                if (profile == null || !(profile.AreaMetersPerRound > 0f) || !c.Ability.Blueprint.CanTargetPoint) return wrapper;
                Vector3 point = wrapper.Point;
                float yaw = MovingAreaRules.YawTowards(unit.Position.x, unit.Position.z, point.x, point.z);
                return new TargetWrapper(point, yaw);
            }
            catch
            {
                return wrapper;
            }
        }

        /// <summary>
        /// ★ v0.3.8: a mark that only helps the caster's own attacks (Smite Evil) is worth something this turn only on the
        /// enemy the caster is about to attack. The swift mark is decided before the attack, so it used to go to the most
        /// threatening evil enemy while the attack went elsewhere: Seelah smote one enemy and attacked another in four of
        /// six fights. Marks are kept only on the best main action's enemy (re-aimed there when possible) and dropped
        /// when the best main action attacks no one.
        /// </summary>
        private static List<Candidate> CoupleOwnAttackMarks(TacticalContext ctx, List<Candidate> usable, TurnMemory memory)
        {
            bool IsMark(Candidate c) => c.Kind == CandidateKind.Ability && c.Target != null && ctx.Unit.IsEnemy(c.Target) &&
                                        (AbilityProfile.Get(c.Ability)?.MarksForOwnAttacks ?? false);
            if (!usable.Any(IsMark)) return usable;

            var main = usable.FirstOrDefault(c => c.Slot != ActionSlot.Free && c.Slot != ActionSlot.Swift && !IsMark(c));
            // ★ v0.3.19 (test2): weapon attacks made through an ability count too - Vital Strike, Cleave (IsWeaponAttack)
            // and Coup de Grace (Smite's damage raises its kill DC). Seelah used Vital Strike seven times in two fights and
            // never smote with it: the mark was dropped as "no attack this turn".
            Func<Candidate, bool> abilityAttack = m =>
            {
                var mp = AbilityProfile.Get(m.Ability);
                return mp != null && (mp.IsCharge || mp.IsWeaponAttack || IsCoupDeGrace(m.Ability));
            };
            bool attacks = main != null && main.Target != null && ctx.Unit.IsEnemy(main.Target) &&
                           (main.Kind == CandidateKind.WeaponAttack || main.Kind == CandidateKind.Move ||
                            (main.Kind == CandidateKind.Ability && abilityAttack(main)));
            var focus = attacks ? main.Aimed : null;   // ★ burst aim: a ground-aimed burst's anchor

            var result = new List<Candidate>(usable.Count);
            var reaimed = new HashSet<string>();
            foreach (var c in usable)
            {
                if (!IsMark(c)) { result.Add(c); continue; }
                if (focus == null) continue;
                // ★ v0.3.18 (review): an advance attacks no one this turn - a one-round / next-attack mark would be spent
                // for nothing; a lasting one (Smite Evil) still pays off next turn.
                if (main.Kind == CandidateKind.Move && (AbilityProfile.Get(c.Ability)?.IsOneShot ?? false)) continue;
                if (c.Target == focus) { if (reaimed.Add(CombatMemory.AbilityKey(c.Ability))) result.Add(c); continue; }
                if (!reaimed.Add(CombatMemory.AbilityKey(c.Ability))) continue;
                var alt = EvaluateAbility(ctx, c.Ability, focus).FirstOrDefault();
                if (alt != null && alt.Value > 0f && Affordable(ctx, alt) && !memory.Failed.Contains(alt.Key))
                    result.Add(alt);
            }
            return result.Distinct().OrderByDescending(c => c.Value).ToList();
        }

        /// <summary>
        /// ★ v1.0.4 choices2 (author request): the share of its worth an ability that spends a slot or a daily use gives up in an easy
        /// fight - damage, control, summons, teleports. A book spell by the slot's level in its book and the caster's spell use
        /// (ValueModel.SpellSlotDiscount), anything else as before. Aggressive saves no slot: it still held its summons and
        /// teleports back.
        /// </summary>
        private static float RestDiscount(TacticalContext ctx, AbilityData ability)
        {
            var book = ability.SourceItem == null ? ability.Spellbook : null;
            if (book == null) return ValueModel.LimitedUseDiscount(ctx.SlotDifficulty);
            var policy = ctx.Settings?.SpellPolicy ?? SpellResourcePolicy.Standard;
            if (policy == SpellResourcePolicy.Aggressive) return 0f;
            // ★ v1.0.8 review2: a spell cast at will spends nothing (Dark Codex's Demon Lord teleport; the game says so with -1).
            if (book.GetAvailableForCastSpellCount(ability) < 0) return 0f;
            return ValueModel.SpellSlotDiscount(ctx.SlotDifficulty, policy == SpellResourcePolicy.Progressive ? ValueModel.ConservativeRestraint : 1f,
                                                ProgressiveGate.EffectiveSlotLevel(ability), book.MaxSpellLevel);
        }

        /// <summary>
        /// ★ v0.3.7: Progressive spell-resource policy (docs/PROGRESSIVE_SPELLS.md), applied to the already-eligible
        /// options: legality, targeting, immunity, action economy and repeat prevention have all run.
        /// </summary>
        private static List<Candidate> ApplyProgressive(TacticalContext ctx, List<Candidate> usable, bool diagnostics = true)
        {
            if (diagnostics) ProgressiveGate.LogShadowSignals(ctx);
            var items = usable.Select(c => new GateItem
            {
                Source = c,
                Label = c.Label,
                Ability = c.Kind == CandidateKind.Ability ? c.Ability : null,
                Offensive = c.Offensive,
                Value = c.Value,
                Threshold = c.Slot == ActionSlot.Free || c.Slot == ActionSlot.Swift ? QuickBar(c) : MinMainValue,
                SuccessChance = c.SuccessChance,
                Target = c.Target,
                Point = c.Point,
                Recipients = c.GeometryRecipients
            }).ToList();
            // ★ infusion-test1 review: shared engine logs must use the actual mode. RT enemy lists are filtered;
            // only the complete TB list can describe boss-presence transitions. Neither flag changes spell scores.
            bool realTime = CombatMemory.IsRealTime;
            var held = ProgressiveGate.HeldBack(ctx.Unit, ctx.Enemies, items, realTime ? "RT" : "TB",
                enemiesComplete: !realTime, diagnostics: diagnostics,
                neededShare: SpellTierPolicy.NeededShare(ctx.SlotDifficulty));
            return held.Count == 0 ? usable : usable.Where(c => !held.Contains(c)).ToList();
        }

        /// <summary>
        /// ★ v1.0.8 review3 (review2 log, turn-based fight 20): the option walks or teleports towards an enemy. Only asked for a frightened
        /// unit out of sight of them all: none of 20 such walks led to an action. The game interrupted 16 as an enemy came into sight, and the
        /// other four ended with the standard action gone.
        /// </summary>
        private static bool NearsEnemy(TacticalContext ctx, Candidate c) =>
            ctx.Permissions.PanicsAtSight &&
            (c.Teleport?.AnchorEnemy == true || (WalksBeforeActing(c) && c.Target != null && ctx.Unit.IsEnemy(c.Target)));

        private static bool Affordable(TacticalContext ctx, Candidate c)
        {
            if (c.MagusNeedsStrikeOff && ctx.Unit.Get<Kingmaker.UnitLogic.Parts.UnitPartMagus>()?.Spellstrike.Active == true) return false;
            // ★ v0.3.14: options the unit's statuses keep the game from starting (ActionRules): while nauseated only
            // plain movement starts, a staggered unit cannot walk and act, a webbed or held one cannot walk at all.
            // Orvath queued Gather Power while nauseated and stood 26 s in the Stinking Cloud waiting for it to start.
            if (ActionRules.Refusal(ctx.Permissions, plainMove: c.Kind == CandidateKind.Move,
                                    walks: c.Kind == CandidateKind.Move || c.NeedsMove,
                                    mainAction: c.Slot == ActionSlot.Standard || c.Slot == ActionSlot.FullRound,
                                    nearsEnemy: NearsEnemy(ctx, c)) != null)
                return false;
            // ★ v0.3.19 (test5): the game gathers power before an infused blast when the gather mode is set, and in
            // turn-based combat that takes the Move action (TurnController.CalculateKineticistPrediction; a second
            // gather the Standard too). A blast after a walk, or one that walks, would have no action left to gather
            // with; two gathers leave none for the blast.
            if (c.GatherPower > 0 && !CombatMemory.IsRealTime &&
                (c.GatherPower > 1 || c.NeedsMove || c.MoveFirst || c.Slot != ActionSlot.Standard || !ctx.HasMove))
                return false;
            switch (c.Slot)
            {
                case ActionSlot.Free: return true;
                case ActionSlot.Swift: return ctx.HasSwift;
                case ActionSlot.Move: return ctx.HasMove || ctx.HasStandard; // a standard action can be spent as a move
                // ★ v0.3.15 (test3): after a 5-foot step the game allows no other movement (the dispatcher refuses it):
                // Orvath stepped out of melee and then had Move+Attack and Fire Blast (needing 1.5 m) refused.
                case ActionSlot.Standard: return ctx.HasStandard && (!c.NeedsMove || (ctx.HasMove && !ctx.SurpriseRound && !ctx.NoMovementLeft && !ctx.StepTaken));
                case ActionSlot.FullRound: return c.Kind == CandidateKind.WeaponAttack ? ctx.CanFullAttack : ctx.HasFullRound;
                default: return false;
            }
        }

        private static void LogDecision(TacticalContext ctx, List<Candidate> usable, Candidate chosen)
        {
            // ★ v0.3.14: real-time decisions carry "RT" (rounds are six-second spans there).
            bool realTime = CombatMemory.IsRealTime;
            // ★ v0.3.52: avoid formatting the summaries the existing quiet-wait policy discards.
            if (!Core.DiagnosticLogPolicy.WriteDecision(realTime, chosen != null, usable.Count > 0, Main.VerboseOn)) return;
            var sb = new StringBuilder();
            sb.Append($"[Tactics] {ctx.Unit.CharacterName} {(realTime ? "RT" : "R")}{ctx.Round} HP{ctx.HpPct * 100:F0}% ");
            if (ctx.Drained > 0) sb.Append($"drained {ctx.Drained}/{ctx.Level} ");   // ★ features6 review
            if (ctx.CriticallyStatDrained) sb.Append("stat-drained ");   // ★ v0.5.0 roadmap (Batch 7D)
            // ★ v0.3.14: the unit's statuses and what they forbid ("{nauseated | nauseated: move only}").
            if (ctx.Status.Length > 0 || ctx.Permissions.Notes.Length > 0)
                sb.Append($"{{{ctx.Status}{(ctx.Permissions.Notes.Length > 0 ? " | " + ctx.Permissions.Notes : "")}}} ");
            sb.Append($"[{(ctx.HasStandard ? "S" : "-")}{(ctx.HasMove ? "M" : "-")}{(ctx.HasSwift ? "W" : "-")}{(ctx.CanFullAttack ? "F" : "-")}{(ctx.CanFiveFoot ? "5" : "-")}]{(ctx.SurpriseRound ? " surprise" : "")}{(ctx.NoMovementLeft ? " no-move" : ctx.StepTaken ? " stepped" : "")} ");
            sb.Append($"enemies={ctx.Enemies.Count} rounds~{ctx.ExpectedRounds:F1} diff={ctx.Difficulty:F2} :: ");
            sb.Append(string.Join(" | ", usable.Take(5).Select(c => c.ToString())));
            // ★ v0.3.17: the chosen option's value, and its rank when it is not among the five listed (a quick action
            // ranked lower is taken first: 218 such choices looked like unlisted ones in the audit).
            int rank = chosen != null ? usable.IndexOf(chosen) + 1 : 0;
            sb.Append(chosen != null
                ? $" => {chosen.Label} ={chosen.Value:F1}{(rank > 5 ? $" (#{rank})" : "")}"
                : realTime ? " => wait" : " => END TURN");
            // Real time decides again every half second while waiting for a cooldown: those waits only in verbose logs.
            // ★ v0.3.20 (0.3.19 release logs): and not at all when nothing was even possible (no action left, nothing
            // listed): 615 such lines in one real-time log said only "=> wait".
            if (realTime && chosen == null)
            {
                if (usable.Count > 0) Main.Verbose(sb.ToString());
            }
            else Main.Log(sb.ToString());
            // Author-approved diagnostics only: no extra path/rule queries, score changes or commitment policy.
            if (realTime && chosen != null && WalksBeforeActing(chosen))
            {
                try
                {
                    var alternative = usable.FirstOrDefault(c => c != chosen && !QuickAction(c) && !WalksBeforeActing(c));
                    var risk = chosen.Risk;
                    Main.Log($"[Walk] {ctx.Unit.CharacterName}: selected {chosen.Label}={chosen.Value:F1}; " +
                        $"best in-reach main={(alternative == null ? "none" : alternative.Label + "=" + alternative.Value.ToString("F1"))}; " +
                        $"priced movement cost={risk?.Cost ?? 0f:F1}, stop={risk?.StopChance ?? 0f:P0}, " +
                        $"drop={risk?.DropChance ?? 0f:P0}, AoOs={risk?.Attacks ?? 0}, area={risk?.Area ?? "none"}, " +
                        $"exposed={risk?.Exposed ?? false}" +
                        ((risk?.Shielding ?? 0f) > 0f ? $", shields allies {risk.Shielding:F1}" : ""));
                }
                catch { } // Diagnostic failure must not change the chosen action.
            }
        }

        #endregion

        #region Context

        private static TacticalContext BuildContext(UnitEntityData unit)
        {
            var ctx = new TacticalContext
            {
                Unit = unit,
                Turn = Game.Instance?.TurnBasedCombatController?.CurrentTurn,
                Global = ModSettings.Instance,
                // ★ summon control: one read path; a summon gets a temporary view, never a stored row.
                Settings = GameInterface.SummonControl.SettingsFor(unit),
                Round = CombatMemory.Round,
                HpPct = CombatMath.HpPercent(unit),
                Blocks = UserAbilityPolicy.ScopeFor(unit)   // ★ user-ability-blacklist
            };
            CombatMath.ReadDrain(unit, out ctx.Drained, out ctx.Level);
            // ★ v0.5.0 roadmap (Batch 7D): ability-score lethality cliff (UnitState.MarkedForDeath at score <= 0).
            ctx.CriticallyStatDrained = CombatMath.IsCriticallyStatDrained(unit, out _, out _, out _);

            ctx.HasStandard = unit.HasStandardAction();
            ctx.HasMove = unit.HasMoveAction();
            ctx.HasSwift = unit.HasSwiftAction();
            ctx.HasFullRound = unit.HasFullRoundAction();
            ctx.CanFullAttack = ctx.HasFullRound && !unit.UsedOneMoveAction() && !unit.IsMoveActionRestricted() &&
                                !unit.Descriptor.State.HasCondition(UnitCondition.Staggered);
            ctx.Permissions = UnitStatus.Permissions(unit, turnBased: !CombatMemory.IsRealTime);
            ctx.Status = UnitStatus.Describe(unit);

            ctx.Mount = MountOf(unit);
            // ★ v1.0.3: whose movement a walk spends (TurnController keeps the mount's apart from its rider's).
            var walker = ctx.Mount ?? unit;
            if (ctx.Mount != null) ctx.Permissions = MountedPermissions(ctx.Permissions, ctx.Mount);
            if (ctx.Turn != null && ctx.Turn.Rider == unit)
            {
                ctx.CanFiveFoot = ctx.Turn.HasFiveFootStep(walker);
                ctx.FiveFootRange = ctx.CanFiveFoot ? Math.Max(0f, ctx.Turn.GetRemainingFiveFootStepRange(walker)) : 0f;
                ctx.MoveRange = ApplyPendingMobilityMoveRange(unit,
                    ctx.HasMove ? ctx.Turn.GetRemainingMovementTime(walker, false, true) * walker.CurrentSpeedMps : 0f);
                if (ctx.Mount != null && ctx.Turn.HasNormalMovement(walker))
                    ctx.RideRange = ctx.Turn.GetRemainingTime(walker) * walker.CurrentSpeedMps;
                // ★ v0.3.8: the same test the dispatcher (and native AiAction.ScorePath) applies. A 5-foot step forbids
                // any other movement this turn, yet "Advance" was still offered and then rejected (Seelah, twice).
                ctx.NoMovementLeft = ctx.Turn.GetRemainingMovementRange(walker, true, false) <= 0f;
                // ★ v0.3.8: in a surprise round a move uses the standard action's budget (ActionsState.UpdateMoveDistance),
                // so "move + attack" cannot happen: Albedo walked 8 m in round 0 and could not attack.
                try { ctx.SurpriseRound = unit.IsSurprising(); } catch { }
                // ★ v0.3.10: after a 5-foot step the game forbids any other movement this turn
                // (TurnController.ShouldRestrictNormalMovement); GetRemainingMovementRange only says so outside
                // five-foot-step mode. Lann stepped out of melee and lost the rest of his turn to moves the game refused.
                if (ctx.Turn.GetMetersMovedByFiveFootStep(walker) > 0f)
                {
                    ctx.StepTaken = true;
                    ctx.MoveRange = Math.Min(ctx.MoveRange, ctx.FiveFootRange);
                    if (ctx.FiveFootRange < 0.1f) ctx.NoMovementLeft = true;
                }
            }
            else if (CombatMemory.IsRealTime)
            {
                // ★ v0.3.14: real time. Walking is free there (UnitMoveTo ignores cooldowns; an attack or spell walks to its
                // target by itself), so moving is limited only by being able to move; the horizon is one round of it.
                // The game's move cooldown after a standard action would otherwise forbid Move+Attack for 3 seconds.
                ctx.HasMove = walker.Descriptor.State.CanMove;
                ctx.MoveRange = ApplyPendingMobilityMoveRange(unit, ctx.HasMove ? unit.CurrentSpeedMps * 6f : 0f);
            }
            else
            {
                ctx.MoveRange = ApplyPendingMobilityMoveRange(unit, ctx.HasMove ? unit.CurrentSpeedMps * 3f : 0f);
            }

            try { ctx.Engagers.AddRange(unit.CombatState.EngagedBy.Where(e => e != null && e.Descriptor.State.IsConscious)); } catch { }

            foreach (var other in Game.Instance.State.Units)
            {
                if (other == null || other.Descriptor?.State == null) continue;
                if (other.Descriptor.State.IsDead)
                {
                    if (other != unit && !unit.IsEnemy(other) && IsRevivable(other) &&
                        !other.Descriptor.State.HasCondition(UnitCondition.Petrified) &&
                        Vector3.Distance(unit.Position, other.Position) < 30f)
                    {
                        ctx.DeadAllies.Add(other);
                    }
                    continue;
                }
                // ★ v0.3.14: by life state: a unit that stays conscious at 0 HP or less (Diehard, ferocity) still fights
                // and is still a target; it was dropped from every list, the acting unit included.
                if (!other.Descriptor.State.IsConscious)
                {
                    // ★ v0.3.9: Lann and Camellia went down in the Large Water Elemental fight; nobody could aim a heal at
                    // them because downed allies were not in any list.
                    // ★ v0.3.11: only companions and pets go unconscious; a summon at 0 HP is gone (Camellia healed a
                    // dropped Dretch at 37 % HP instead of herself, then went down).
                    bool turned = other != unit && IsTurnedAlly(other);
                    if (other != unit && (!unit.IsEnemy(other) || turned) && IsRevivable(other) &&
                        Vector3.Distance(unit.Position, other.Position) < 30f)
                    {
                        if (turned) { ctx.TurnedAllies.Add(other); NoteTurnedAlly(other); ObserveFaction(other, true, ctx.Unit); }
                        else { ctx.DownedAllies.Add(other); ObserveFaction(other, false, ctx.Unit); }
                    }
                    // ★ v0.3.21 (gaps): a regenerating enemy at 0 HP is only down - it heals and stands up again - until damage
                    // that stops its regeneration (a troll: fire or acid) finishes it (UnitLifeController). It stays a target;
                    // its kill is a knock-down for other damage (ValueModel.RegeneratingKill).
                    else if (unit.IsEnemy(other) && other.Descriptor.State.IsUnconscious && CombatMath.Regenerates(other) &&
                             (other.CombatState?.IsInCombat ?? false) && !UnitCommand.CommandTargetUntargetable(unit, other))
                        ctx.Enemies.Add(other);
                    continue;
                }
                if (!(other.CombatState?.IsInCombat ?? false)) continue;

                if (unit.IsEnemy(other))
                {
                    if (other.Descriptor.State.IsUnconscious) continue;
                    if (UnitCommand.CommandTargetUntargetable(unit, other)) continue;
                    if (other.InStealthFor(unit.Group))
                    {
                        if (other.Descriptor.State.HasCondition(UnitCondition.Invisible)) ctx.HiddenEnemies.Add(other);
                        continue;
                    }
                    ctx.Enemies.Add(other);
                    // ★ coverage3 review: an ally under an enemy's control (Dominate) is stopped, not killed.
                    if (IsTurnedAlly(other)) { ctx.TurnedAllies.Add(other); NoteTurnedAlly(other); ObserveFaction(other, true, ctx.Unit); }
                }
                else if (other.IsPlayerFaction || other == unit)
                {
                    ctx.Allies.Add(other);
                    // ★ v0.5.0 audit (DIAG-01): report "[Faction] <unit> back" when a previously turned ally returns
                    // (ObserveFaction returns immediately with zero allocation for allies never observed as turned).
                    ObserveFaction(other, false, ctx.Unit);
                }
            }
            if (!ctx.Allies.Contains(unit)) ctx.Allies.Add(unit);
            // ★ v0.3.20 (test4): each enemy's share of the fight by what it can do (once a round; Threat reads it).
            EnemyThreat.Refresh(ctx.Round);
            // ★ v0.3.18 (test10): the enemies still acting, for the cost of waking a sleeping one (WakeFactor).
            s_ActiveEnemies = ctx.Enemies.Where(e => !CombatMath.IsDisabled(e)).ToList();
            CombatMath.OnlyDisabledEnemiesLeft = ctx.Enemies.Count > 0 && s_ActiveEnemies.Count == 0;
            s_CoupDeGraceAllies = CombatMath.OnlyDisabledEnemiesLeft ? CoupDeGraceAllies(ctx) : null;

            // ★ v0.3.21 (review): a downed regenerating enemy is below 0 HP; it must not shorten the fight.
            float enemyHp = ctx.Enemies.Sum(e => (float)Math.Max(0, e.HPLeft));
            float enemyThreat = ctx.Enemies.Sum(CombatMath.Threat);
            float partyPower = ctx.Allies.Sum(a => ValueModel.PerRound(Math.Max(1, a.Descriptor?.Progression?.CharacterLevel ?? 1)));
            float partyLevels = ctx.Allies.Sum(a => (float)Math.Max(1, a.Descriptor?.Progression?.CharacterLevel ?? 1));
            // ★ v0.3.18 (B2): the party's damage per round from its levels (1.5 per level, measured in the 0.3.17 test logs;
            // it was 4, and fights lasted about twice the expected rounds), moving towards what it really dealt in the
            // completed rounds of this fight. Enemies that join mid-fight add their HP here as they appear.
            // ★ v1.0.4 choices2: the later rounds weigh more, and damage to a last enemy that lasts counts the rounds it spares.
            FightStats.PartyObserved(ctx.Round, out float partyDealt, out float roundsSeen, out float priorShare);
            ctx.PartyDamagePerRound = ValueModel.PartyDamagePerRound(partyLevels, partyDealt, roundsSeen, priorShare);
            ctx.ExpectedRounds = ValueModel.ExpectedRounds(enemyHp, ctx.PartyDamagePerRound);
            s_ProgressShare = ValueModel.ProgressShare(s_ActiveEnemies.Count, ctx.ExpectedRounds);
            s_GrappleHorizon = Math.Min(ctx.ExpectedRounds, 3f);   // ★ G1: as the control horizon (effectRounds)
            ctx.Difficulty = Mathf.Clamp(enemyThreat / Math.Max(1f, partyPower), 0.1f, 2f);
            ctx.SlotDifficulty = ValueModel.RestraintDifficulty(BossFight(ctx) ? Math.Max(1f, ctx.Difficulty) : ctx.Difficulty, ctx.ExpectedRounds);
            // ★ v0.3.18 (N5): the enemies' real damage to the party against the engine's prediction for the same rounds.
            FightStats.DangerObserved(ctx.Round, out float enemyDealt, out float predicted, out int roundsPredicted);
            ctx.DangerScale = ValueModel.DangerScale(enemyDealt, predicted, roundsPredicted);
            FightStats.NoteCalibration(ctx.PartyDamagePerRound, ctx.DangerScale);

            var weapon = unit.Body?.PrimaryHand?.MaybeWeapon;
            ctx.HasRangedWeapon = weapon?.Blueprint?.IsRanged ?? false;
            ctx.HasMeleeOrShield = (unit.Body?.SecondaryHand?.MaybeShield != null) ||
                                   (weapon?.Blueprint != null && !weapon.Blueprint.IsRanged &&
                                    (!weapon.Blueprint.IsUnarmed || weapon.IsMonkUnarmedStrike || (bool)unit.Descriptor.State.Features.ImprovedUnarmedStrike)) ||
                                   (unit.Body?.AdditionalLimbs?.Any(l => l?.MaybeWeapon != null) ?? false) ||   // ★ v1.0.3: monks, claws and bites
                                   ClawsAtHand(ctx);
            ctx.PureMageWeapon = PureMagePolicy.AllowsWeapon(unit, ctx.Settings);
            return ctx;
        }

        #endregion

        #region Shared value helpers

        /// <summary>
        /// ★ v0.3.9: damage that does not kill a sleeping enemy wakes it (the Sleep buff ends on damage) and throws away
        /// the control already paid for: worth half. Seelah and Camellia hit sleeping enemies instead of awake ones.
        /// </summary>
        /// <remarks>★ v0.3.18 (test10): a tenth while another enemy is still acting - the hit frees an enemy for nothing
        /// the party needed. At half, Camellia's Divine Zap (0.9) woke the sleeping Evoker every round from R6 to R11 and
        /// Orvath put it back to sleep each time (0.3.18-test9 turn-based log); in real time the archers woke the Spawn of
        /// the Hungry Moon after each of five Sleeps. Half when every enemy is down: then it has to be fought.</remarks>
        /// <remarks>★ v0.3.22 (fixes2 logs): nothing while another enemy is still acting. A tenth stayed a positive "last
        /// resort", so an archer with no other target still took the shot: Lann shot the sleeping Cultist Archer awake
        /// after four of Orvath's five Sleeps on it (0.5 against Sleep's 45-50, turn-based fight 9), and in real time his
        /// 0.6 shot woke the Neophyte Fighter Seelah was about to Coup de Grace (13.9). At 0 the shot is not useful now
        /// (MinMainValue): the sleeper stays out of the fight, or helpless for a coup de grace.</remarks>
        private static float WakeFactor(UnitEntityData enemy, float expectedDamage)
        {
            bool asleep;
            try { asleep = enemy.Descriptor.State.HasCondition(UnitCondition.Sleeping); } catch { asleep = false; }
            if (!asleep || expectedDamage >= enemy.HPLeft) return 1f;
            if (s_ActiveEnemies != null && s_ActiveEnemies.Any(e => e != enemy)) return 0f;
            // ★ v0.3.23 (build2 logs): every enemy is down, but a party member can finish this one with a Coup de Grace: then
            // it does not have to be fought awake. Lann shot the last sleeping Corrupted Mongrel Guard awake (turn-based
            // fight 11) and the archers and a Divine Zap woke the last Neophyte Fighter (real-time fight 7), each beside a
            // melee ally whose Coup de Grace was worth more than all of their hits together.
            // ★ v0.3.23 (build5 review): one that can get there - within one move turn-based (it walks, then delivers the
            // full-round Coup de Grace next turn), within a round's walk in real time. Any such ally counted, wherever it
            // stood: with Seelah and Camellia down, Lann and Aeiluvetar held their arrows for six rounds (turn-based fight 6,
            // R6-R11) at two sleeping Dretches more than 10 m from the only "Coup de Grace ally", Orvath (unarmed, at half
            // speed), who never came; the Dretches woke when the Sleep ran out.
            return s_CoupDeGraceAllies != null && s_CoupDeGraceAllies.Any(a => a.Reaches(enemy)) ? 0f : 0.5f;
        }

        /// <summary>
        /// ★ v1.0.7 review2 (v1.0.7 playtest): the chance a sleep on <paramref name="enemy"/> outlasts the attacks party members have
        /// already begun on it: a running full attack goes on, and its first hit wakes the sleeper. Real time: Orvath put the Nabasu
        /// Aeiluvetar was shooting to sleep (valued up to 216.9), the running attack woke it, and he cast again: six casts in one
        /// fight. Turn-based, no other unit's attack is running.
        /// </summary>
        private static float SleepKept(TacticalContext ctx, UnitEntityData enemy)
        {
            float kept = 1f;
            foreach (var ally in ctx.Allies)
            {
                if (ally == null || ally == ctx.Unit) continue;
                if (!(ally.Commands?.Standard is UnitAttack attack) || attack.IsFinished || attack.TargetUnit != enemy) continue;
                var est = CombatMath.EstimateWeaponAttack(ally, enemy, attack.IsAttackFull);
                if (est != null && est.ExpectedDamage > 0f) kept *= 1f - Mathf.Clamp01(est.AnyHitChance);
            }
            return kept;
        }

        /// <summary>A party member who can deliver a Coup de Grace, and how far it can come for one.</summary>
        private sealed class CoupDeGraceAlly
        {
            public UnitEntityData Unit;
            public Vector3 Position;
            public float Reach;
            public AbilityData Ability;
            public ItemEntityWeapon Weapon;
            private readonly Dictionary<UnitEntityData, bool> m_Reaches = new Dictionary<UnitEntityData, bool>();

            /// <summary>
            /// ★ v0.3.24 (v0.3.23 logs): within its walk and without walking into a harmful area to the sleeper. Seelah and
            /// Camellia stood within a move of a sleeping Deskari Cultist lying in Grease: each walk in ended prone and
            /// interrupted, the archers held their arrows four rounds (turn-based fight 6, R7-R10), and the same
            /// happened at a sleeping Neophyte Fighter in Orvath's Entangle (fight 3, R8-R9). An own area made Selective
            /// is no obstacle: EnteringDanger reads the game's record of whether the live area affects allies
            /// (SelectiveRule.LiveAreaAffectsAllies), so a Selective Grease or Entangle costs the ally nothing.
            /// </summary>
            public bool Reaches(UnitEntityData enemy)
            {
                if (m_Reaches.TryGetValue(enemy, out bool known)) return known;
                bool reaches = CoupDeGraceDelivery.TryRadius(Unit, Ability, enemy, Weapon, out float radius) &&
                    Vector3.Distance(Position, enemy.Position) <= Reach + radius;
                if (reaches)
                {
                    try { reaches = AoeDangerAnalyzer.EnteringDanger(Unit, Position, enemy.Position, out _) <= 0f; }
                    catch { }
                }
                m_Reaches[enemy] = reaches;
                return reaches;
            }
        }

        /// <summary>Conscious party members able to act and move, with an unblocked Coup whose actual delivery
        /// selects a melee weapon. Native threat-hand rules include natural/unarmed eligibility.</summary>
        private static List<CoupDeGraceAlly> s_CoupDeGraceAllies;

        private static List<CoupDeGraceAlly> CoupDeGraceAllies(TacticalContext ctx)
        {
            var result = new List<CoupDeGraceAlly>();
            float walkSeconds = CombatMemory.IsRealTime ? 6f : 3f;   // a round of walking; turn-based one move action
            foreach (var ally in ctx.Allies)
            {
                try
                {
                    var state = ally.Descriptor.State;
                    if (!state.IsConscious || !state.CanAct || !state.CanMove) continue;
                    // ★ user-ability-blacklist: an ally AI Control drives with Coup de Grace blocked will not do it.
                    var ability = ally.Abilities.Enumerable.Select(a => a.Data).FirstOrDefault(a =>
                        IsCoupDeGrace(a) && !UserAbilityPolicy.BlocksAiUse(ally, a));
                    if (ability == null || !CoupDeGraceDelivery.TryWeapon(ally, ability, out var weapon, out _)) continue;
                    result.Add(new CoupDeGraceAlly
                    {
                        Unit = ally, Position = ally.Position,
                        Reach = ally.CurrentSpeedMps * walkSeconds, Ability = ability, Weapon = weapon
                    });
                }
                catch { }
            }
            return result;
        }

        /// <summary>★ v0.3.18 (test10): the enemies not disabled in the decision being made (BuildContext).</summary>
        private static List<UnitEntityData> s_ActiveEnemies;

        /// <summary>★ v1.0.4 choices2: what damage short of a kill is worth in this decision (ValueModel.ProgressShare).</summary>
        private static float s_ProgressShare = ValueModel.MinProgressShare;

        /// <summary>Vanilla Coup de Grace (Tabletop Tweaks keeps the blueprint and replaces its effect component).</summary>
        private static readonly BlueprintGuid CoupDeGraceGuid = BlueprintGuid.Parse("32280b137ca642c45be17e2d92898758");

        /// <summary>★ v0.3.19 (review): the per-target key a stuck real-time walk is remembered under.</summary>
        internal static string StuckTargetKey(UnitEntityData target) => "target:" + target.UniqueId;

        internal static bool IsCoupDeGrace(AbilityData ability) =>
            ability?.Blueprint != null && ability.Blueprint.AssetGuid == CoupDeGraceGuid;

        /// <summary>
        /// ★ v0.3.9: Coup de Grace was "utility 1.0" (its effect is a custom component); Seelah hit a sleeping wizard for
        /// 9.6 instead. Valued by the rules (CombatMath.EstimateCoupDeGrace): the kill chance takes the whole enemy out,
        /// otherwise the critical damage counts. The game's own target check already requires a helpless target. It is
        /// a full-round action that provokes: other enemies threatening the caster cost their attacks of opportunity.
        /// </summary>
        private static float CoupDeGraceValue(TacticalContext ctx, AbilityData ability, UnitEntityData target, out string why)
        {
            why = "dmg:cdg";   // "dmg" marks it offensive, like other damaging options
            if (!ctx.Unit.IsEnemy(target)) return 0f;
            if (!CoupDeGraceDelivery.TryWeapon(ctx.Unit, ability, out var weapon, out _) ||
                !CombatMath.EstimateCoupDeGrace(ctx.Unit, target, weapon, out float damage, out float kill)) return 0f;
            float raw = kill * (Math.Max(1, target.HPLeft) + CombatMath.TargetWorth(target)) + (1f - kill) * DamageValue(target, damage, 0f);
            float value = raw * RoleWeight(ctx, RoleCategory.Damage);
            // ★ v0.5.0 roadmap (Batch 7B): Coup de Grace kills trigger DeathActions on the dying enemy.
            float deathPenalty = ComputeDeathTriggerPenalty(target, kill);
            if (deathPenalty > 0f) return DeathTriggerRules.ApplyTerminalHarm(value, deathPenalty);
            // ★ v0.3.18: when it provokes (Tabletop Tweaks' version makes the caster provoke: AbilityProfile.CasterProvokes)
            // it is priced in EvaluateAbility (ProvokeLoss), like every other provoking ability. It was also subtracted
            // here, so a provoking Coup de Grace paid its attacks of opportunity twice.
            return Math.Max(0f, value);
        }

        /// <summary>
        /// ★ v0.3.9: damage an ally can expect before its next turn: each enemy that can reach it (a move and an attack,
        /// or any distance for ranged weapons and casters) adds its threat, shared among the party members it could
        /// equally reach. The chance of dropping is then modelled as exp(-HP / danger).
        /// </summary>
        private static float IncomingDamage(TacticalContext ctx, UnitEntityData ally) => IncomingDamage(ctx, ally, ally.Position);

        /// <summary>
        /// ★ v0.3.10: the same, with the ally standing at <paramref name="at"/> (a withdraw destination).
        /// ★ v0.3.18 (N5): scaled by what the enemies really dealt in this fight against this prediction
        /// (<see cref="TacticalContext.DangerScale"/>): in the 0.3.17 test logs the enemies' Threat was 16-82 per round
        /// and they dealt 0-13.
        /// </summary>
        /// <remarks>★ v0.3.19 (test8): where the unit stands, at least what it really took in its worst recent round
        /// (FightStats.RecentWorstAttackTaken) - the party-wide calibration (DangerScale) must not shrink the danger of the one
        /// the enemies are hitting. Capped by the uncalibrated prediction there, so a hit from an enemy now dead or gone
        /// does not count.</remarks>
        private static float IncomingDamage(TacticalContext ctx, UnitEntityData ally, Vector3 at)
            => IncomingEnemyDamage(ctx, ally, at) + CombatMath.AttachedDamageOf(ctx, ally).NextRisk;

        private static float IncomingEnemyDamage(TacticalContext ctx, UnitEntityData ally, Vector3 at)
        {
            float raw = IncomingDamageRaw(ctx, ally, at);
            var attached = CombatMath.AttachedDamageOf(ctx, ally);
            return ValueModel.IncomingWithAttached(raw, ctx.DangerScale, attached.RecentEnemy,
                HorizontalDistance(at, ally.Position) <= 2f, 0f);
        }

        /// <summary>★ v0.3.18: the prediction itself, from the enemies' Threat (what FightStats compares with the damage dealt).</summary>
        private static float IncomingDamageRaw(TacticalContext ctx, UnitEntityData ally, Vector3 at) =>
            IncomingParts(ctx, ally, at).Sum(p => p.Value);

        /// <summary>★ v0.3.18 (review): each enemy's part of <see cref="IncomingDamageRaw"/> (what AC changes is per enemy).</summary>
        private static List<KeyValuePair<UnitEntityData, float>> IncomingParts(TacticalContext ctx, UnitEntityData ally, Vector3 at)
        {
            var parts = new List<KeyValuePair<UnitEntityData, float>>();
            foreach (var enemy in ctx.Enemies)
            {
                float zone;
                bool ranged = false;
                try
                {
                    ranged = (enemy.Body?.PrimaryHand?.MaybeWeapon?.Blueprint?.IsRanged ?? false) ||
                             (enemy.Descriptor?.Spellbooks?.Any() ?? false);
                    zone = ranged ? 20f : enemy.CurrentSpeedMps * 3f + 2f + enemy.Corpulence;
                }
                catch
                {
                    zone = 11f;
                }
                // ★ v0.3.28 test 15 (author-approved): a swarm's round where it strikes - everyone in its space in full, else
                // half of it within its walk, shared (TacticalEngine.Swarms.cs).
                var swarmArea = CombatMath.SwarmSpaceOf(enemy);
                if (swarmArea != null)
                {
                    float part = SwarmPart(ctx, enemy, swarmArea, ally, at, zone);
                    if (part > 0f) parts.Add(new KeyValuePair<UnitEntityData, float>(enemy, part));
                    continue;
                }
                if (Vector3.Distance(enemy.Position, at) > zone + ally.Corpulence) continue;
                // ★ v0.3.28 test 7 (author-approved): a melee enemy's full attack only where it strikes from where it
                // stands (or a 5-foot step); a walk first is one attack, and only if the area it stands in lets it go
                // (StrikeShareAt). The Schir in Camellia's Grease counted in full at every spot it could walk to.
                float share = ranged ? 1f : StrikeShareAt(enemy, ally, at);
                if (!(share > 0f)) continue;
                int sharedBy = Math.Max(1, ctx.Allies.Count(a => Vector3.Distance(enemy.Position, a == ally ? at : a.Position) <= zone + a.Corpulence));
                parts.Add(new KeyValuePair<UnitEntityData, float>(enemy, CombatMath.Threat(enemy) * share / sharedBy));
            }
            return parts;
        }

        /// <summary>★ v0.3.13: what leaving melee to reach <c>destination</c> would cost (see <see cref="DisengageRisk"/>).
        /// ★ v0.3.14: plus walking into a harmful area (see <see cref="MoveRisk"/>).</summary>
        internal sealed class Disengage
        {
            public int Attacks;
            /// <summary>Chance the move and its action are lost: the attacks drop the unit or knock it down (a trip on a hit).
            /// ★ v0.3.20 (test5): a hit alone does not stop a walk - the game lets the unit walk on (0.3.13-0.3.20-test4
            /// counted every hit as a lost action, so leaving an enemy that hits half the time halved a move's worth).
            /// For a cast or an attack it is the chance the action is spoiled (see ProvokeRisk).</summary>
            public float StopChance;
            /// <summary>★ v0.3.14 (test5): chance the attacks drop the unit on the way.</summary>
            public float DropChance;
            /// <summary>Damage-equivalent cost of the expected damage (higher chance to drop, HP to heal later).</summary>
            public float Cost;
            /// <summary>★ v0.3.14: the harmful area the move enters, if any.</summary>
            public string Area;
            /// <summary>★ v0.8.0: the entered harmful area entity itself, for mid-combat blocked-lane tracking.</summary>
            public Kingmaker.EntitySystem.Entities.AreaEffectEntityData AreaEffect;
            /// <summary>★ test5: the destination is more dangerous for a badly hurt unit.</summary>
            public bool Exposed;
            /// <summary>★ v0.3.23: of <see cref="Attacks"/>, the real-time enemies expected to step into the walk.</summary>
            public int Intercepted;
            /// <summary>★ v0.3.27: a healthy walk's exposure taken off by the allies it shields there (diagnostics).</summary>
            public float Shielding;
            /// <summary>★ v0.3.28: of <see cref="Cost"/>, the rise in the rest of the party's danger (ValueModel.LeavesAlliesCost).</summary>
            public float LeavesAllies;
            /// <summary>★ v0.3.28 test 15: the swarm whose round strikes the unit where the walk ends, when it does not strike
            /// it where it stands (the price is in the exposure: the danger there; this is for the decision log).</summary>
            public string Swarm;
            public Disengage Copy() => (Disengage)MemberwiseClone();
            public string Tag => (Attacks > Intercepted ? $" [AoO {Attacks - Intercepted}{(DropChance >= 0.1f ? $", {DropChance:P0} down" : "")}]" : "") +
                                 (Intercepted > 0 ? $" [intercepted {Intercepted}]" : "") +
                                 (Area != null ? $"{IntoTag}{Area}]" : "") + (Exposed ? " [exposed]" : "") +
                                 (LeavesAllies > 0f ? $" [leaves allies -{LeavesAllies:0.0}]" : "") +
                                 (Swarm != null ? $" [in {Swarm}'s swarm]" : "");
            /// <summary>★ v0.3.18 (test11): marks an option whose walk was priced as entering a harmful area.</summary>
            internal const string IntoTag = " [into ";
        }

        /// <summary>
        /// ★ v0.3.14: everything a move to <paramref name="destination"/> risks: attacks of opportunity
        /// (<see cref="DisengageRisk"/>) and entering a harmful area on the way or at the end (Entangle, Grease, a fire
        /// cloud; the party's own ones too when they can affect allies, see SelectiveRule). Seelah walked into Orvath's
        /// Entangle to attack an enemy inside and was entangled. Priced like a share of the unit's worth for the next
        /// rounds: the area's danger level (0.4 movement-impairing, 0.6 damaging, more for death or paralysis effects)
        /// times half of it. Null when the move risks nothing.
        /// </summary>
        /// <param name="ownSafetyCounted">★ v0.3.28 test 2: the option's value already counts the unit's own lower danger
        /// there (a withdrawal; a melee unit's back-off), so it does not offset what the move costs the others.</param>
        private static Disengage MoveRisk(TacticalContext ctx, Vector3 destination, bool alwaysExposure = false,
                                          bool ownSafetyCounted = false)
        {
            var risk = DisengageRisk(ctx, destination);
            var unit = ctx.Unit;
            float danger = AoeDangerAnalyzer.EnteringDanger(unit, unit.Position, destination, out string area,
                                                            out float roundsLeft, out bool endsInside, out float areaStop,
                                                            out bool movementOnly, out float affect, out float linger,
                                                            out Kingmaker.EntitySystem.Entities.AreaEffectEntityData worstArea);
            if (danger > 0f)
            {
                // ★ v0.3.17: an area that impedes movement can stop the walk on the way in (a failed save: fallen or
                // held), like an attack of opportunity that hits - whatever the move was for does not happen.
                if (areaStop > 0f)
                {
                    risk = risk ?? new Disengage();
                    risk.StopChance = 1f - (1f - risk.StopChance) * (1f - areaStop);
                }
                // ★ v0.3.15: the danger level is the share of a round the area takes from the unit each round it is
                // affected (0.4 for Grease's fall, more for nausea or damage), times the chance it fails the save that
                // round. Passing through risks one round; stopping inside to fight risks every round it stays, until the
                // fight or the area ends. Melee fighters charged into Grease to reach enemies lying in it and fell in
                // too (34 moves "into Grease" in one log): the cost was half a fight's worth × one round's chance.
                risk = risk ?? new Disengage();
                risk.Area = area ?? "area";
                risk.AreaEffect = worstArea;
                risk.Cost += AreaStayCost(ctx, unit, danger, roundsLeft, endsInside, movementOnly, affect, linger,
                                          () => ProvokeRisk(ctx, destination, 1f, spoiledByHit: 0f)?.Cost ?? 0f);
                // ★ v1.0.7 review3: and an aura that confuses it may set it on its own side: the Vrock struck Camellia twice.
                float turned = AoeDangerAnalyzer.EntryTurnChance(unit, worstArea);
                if (turned > 0f)
                    risk.Cost += AuraRules.OwnSideHarm(turned, OffenceOf(ctx, unit).DamagePerRound,
                                                       OwnSideNearest(ctx, unit.Position), OwnSideNearest(ctx, destination));
            }

            // ★ v0.3.14 (test5): badly hurt, walking to where more enemies can hit it before its next turn: the higher chance
            // to drop there (the withdraw model in reverse). Aeiluvetar at 20 % HP took "Move+Attack" (15.2) into the
            // middle of the fight. Only below half HP, as for withdrawing: a healthy fighter's place is in melee.
            // ★ v0.3.16: a caster walking up to touch an enemy pays it at any HP - it stands among them afterwards (the
            // weapon fighter's place is in melee, so its moves keep the half-HP rule).
            // ★ v0.3.20 (test8): and at any HP for a move that provokes. Leaving an enemy (or walking past one) is a choice
            // of where to stand, and its price is the attacks on the way plus the danger there against here: Camellia, at
            // full HP beside a Skeletal Champion, walked off to a Zombie (a 9-a-round hitter) for one attack of
            // opportunity priced 0.8, and was down before her next turn (0.3.20-test7 turn-based log, R2). A healthy
            // fighter walking up to an enemy without provoking keeps the old rule (its place is in melee).
            if (alwaysExposure || BadlyHurt(ctx) || (risk != null && risk.Attacks > 0))
            {
                float exposure = ExposureCost(ctx, destination);
                // ★ v0.3.28 (v0.3.27 turn-based log, fight 3): and what leaving costs the rest of the party. Seelah walked
                // away from the Cultist Champion she was holding (one attack of opportunity, priced), and it swung at
                // Camellia next.
                float leaves = ValueModel.LeavesAlliesCost(PartyShift(ctx, destination),
                                                           ownSafetyCounted ? 0f : OwnFall(ctx, destination));
                if (exposure > 0f || leaves > 0f)
                {
                    risk = risk ?? new Disengage();
                    if (exposure > 0f) risk.Exposed = true;
                    risk.LeavesAllies = leaves;
                    risk.Cost += exposure + leaves;
                }
            }
            else
            {
                // ★ v0.3.27 (author-approved, test 3 log): a healthy unit's walk pays for where it ends too - less what the
                // allies it takes enemies off gain (HealthyExposure). Camellia (Skald 2, full HP) walked up to a Large Water
                // Elemental (25 a slam) for a Move+Attack worth 5.8 and went down to it and a Plagued Wolf.
                float exposure = HealthyExposure(ctx, destination, ownSafetyCounted, out float shielding, out float leaves);
                // A walk priced at nothing gets no risk of its own (callers read a risk as something to pay); the shielding
                // note rides on one that exists.
                if (exposure > 0f || leaves > 0f)
                {
                    risk = risk ?? new Disengage();
                    if (exposure > 0f) risk.Exposed = true;
                    risk.LeavesAllies = leaves;
                    risk.Cost += exposure + leaves;
                }
                if (risk != null) risk.Shielding = shielding;
            }
            // ★ v0.3.28 test 15: name a swarm the walk ends in (its danger is priced in the exposure above).
            if (risk != null)
            {
                string swarm = StruckBySwarm(ctx, destination);
                if (swarm != null && StruckBySwarm(ctx, unit.Position) != swarm) risk.Swarm = swarm;
            }
            return risk;
        }

        /// <summary>
        /// ★ v0.3.27: the chance <paramref name="who"/>, standing at <paramref name="at"/>, goes down before its next turn
        /// while <paramref name="mover"/> stands at <paramref name="moverAt"/>. Each enemy goes for one party member
        /// (ValueModel.TargetChance): a melee enemy one already in its reach, else - and a ranged enemy or caster - one it
        /// can reach this round (the zones of <see cref="IncomingParts"/>), each picked by how easily it is hit
        /// (ValueModel.HitWeight: its base attack and best of Strength and Dexterity against Armor Class). Its threat on the
        /// one it picks is its Threat scaled by that hit weight against the party's mean and by the fight's calibration
        /// (DangerScale); the chances combine (ValueModel.CombinedDrop).
        /// </summary>
        private static float StandingDropChance(TacticalContext ctx, UnitEntityData who, Vector3 at, UnitEntityData mover, Vector3 moverAt)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            // ★ v0.3.30 competence3: what does not depend on where anyone stands is read once per decision
            // (TacticalEngine.DropModel.cs); only the unit asked about and the walker are put where they would stand.
            var table = DropTableOf(ctx);
            // ★ features5 review (performance): the lists are the table's own (StandingDropChance does not call itself; a
            // nested call gets its own), and each enemy's melee strike data is read once (RowStrikeShare).
            bool own = table.Depth++ == 0;
            var threats = own ? table.Threats : new List<(float chance, float drop)>();
            var heavy = own ? table.Heavy : new List<(UnitEntityData, float)>();   // ★ v0.3.29 test 2 (R3): melee full attacks that land there
            var heavyAt = own ? table.HeavyAt : new List<int>();
            threats.Clear();
            heavy.Clear();
            heavyAt.Clear();
            try
            {
                float hp = Math.Max(1f, CombatMath.HpBeforeDown(who));
                int whoIndex = table.IndexOf(who);
                int moverIndex = mover == who ? -1 : table.IndexOf(mover);
                // The unit's own spot: its strike shares there are read once per decision (OwnStrikeShare).
                bool atOwn = whoIndex >= 0 && at.x == who.Position.x && at.y == who.Position.y && at.z == who.Position.z;
                float whoBody = 0f;
                bool rows = true;
                try { whoBody = who.Corpulence; } catch { rows = false; }   // the rules' own reads, which fail the same way
                foreach (var row in table.Rows)
                {
                    if (row.Skip) continue;
                    var enemy = row.Enemy;
                    if (row.Swarm != null)
                    {
                        var swarm = SwarmDropAt(ctx, enemy, row.Swarm, who, at, mover, moverAt, hp);
                        if (swarm.chance > 0f) threats.Add(swarm);
                        continue;
                    }
                    float reachSum = row.ReachSum, zoneSum = row.ZoneSum;
                    Replace(table, row, moverIndex, moverAt, ref reachSum, ref zoneSum, out _, out _);
                    Replace(table, row, whoIndex, at, ref reachSum, ref zoneSum, out bool whoInReach, out bool whoInZone);
                    float whoWeight = whoIndex >= 0 ? row.Weight[whoIndex] : 0f;
                    bool ranged = row.Ranged;
                    float reach = row.Reach;
                    float chance = ValueModel.TargetChance(whoInReach, reach > 0f ? Settled(reachSum) : 0f, whoInZone, Settled(zoneSum), whoWeight);
                    if (chance <= 0f) continue;
                    float mean = row.WeightSum / Math.Max(1, ctx.Allies.Count);
                    // ★ v0.3.28 test 7: as much of its round as reaches the spot (StrikeShareAt).
                    float share = ranged ? 1f
                                : !rows ? StrikeShareAt(enemy, who, at)
                                : atOwn ? OwnStrikeShare(table, row, whoIndex, who, at, whoBody)
                                : RowStrikeShare(row, who, at, whoBody);
                    float threat = row.Threat * (mean > 0f ? whoWeight / mean : 1f) * share;
                    if (!ranged && (rows ? row.FullOk && share >= 0.999f : FullStrikeLands(enemy, who, at)))
                    {
                        heavy.Add((enemy, chance));
                        heavyAt.Add(threats.Count);
                    }
                    threats.Add((chance, RiskMath.RoundDropChance(hp, threat)));
                }
                // ★ v0.3.29 test 2 (author-approved, R3): a heavy hitter's real hits, where they drop it more often than the mean says.
                if (heavy.Count > 0)
                {
                    var drops = HeavyHitDrops(heavy, who, hp);
                    for (int i = 0; i < drops.Length; i++)
                    {
                        var t = threats[heavyAt[i]];
                        if (drops[i] > t.drop) threats[heavyAt[i]] = (t.chance, drops[i]);
                    }
                }
                return ValueModel.WithBackgroundDrop(ValueModel.CombinedDrop(threats),
                    RiskMath.RoundDropChance(hp, CombatMath.AttachedDamageOf(ctx, who).NextRisk));
            }
            finally
            {
                table.Depth--;
                s_DropReads++;
                s_DropTicks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
            }
        }

        /// <summary>★ features5 review: SwarmDrop with the two units moved - the delegate only where a swarm needs it.</summary>
        private static (float chance, float drop) SwarmDropAt(TacticalContext ctx, UnitEntityData swarm, CombatMath.SwarmSpace area,
                                                              UnitEntityData who, Vector3 at, UnitEntityData mover, Vector3 moverAt, float hp) =>
            SwarmDrop(ctx, swarm, area, who, at, a => a == who ? at : a == mover ? moverAt : a.Position, hp);

        /// <summary>
        /// ★ v0.3.27 (author-approved): the price of a healthy unit's walk to <paramref name="destination"/> for where it
        /// ends (ValueModel.HealthyWalkExposure): its own higher chance to drop there (<see cref="StandingDropChance"/>),
        /// less <paramref name="shielding"/> - how much less likely the rest of the party is to go down with it there
        /// (net: an ally it draws danger towards counts against it). Front-liners stepping in front of a heavy
        /// hitter that is on a squishier ally keep doing it; a frail unit walking up to one alone pays for it.
        /// </summary>
        private static float HealthyExposure(TacticalContext ctx, Vector3 destination, bool ownSafetyCounted,
                                             out float shielding, out float leaves)
        {
            shielding = 0f;
            leaves = 0f;
            var unit = ctx.Unit;
            try
            {
                if (HorizontalDistance(unit.Position, destination) < 0.5f) return 0f;
                float here = OwnDropHere(ctx);
                float there = StandingDropChance(ctx, unit, destination, unit, destination);
                // ★ v0.3.28: the party's side first - a walk that leaves allies more exposed pays for it even when its own
                // danger does not rise (walking away from the enemy it was holding); ★ test 2: less its own relief there.
                float shift = PartyShift(ctx, destination);
                shielding = Math.Max(0f, shift);
                float ownFall = ownSafetyCounted ? 0f : Math.Max(0f, here - there) * AllyWorth(ctx, unit);
                leaves = ValueModel.LeavesAlliesCost(shift, ownFall);
                if (!(there - here > 0.02f)) return 0f;
                return ValueModel.HealthyWalkExposure(here, there, AllyWorth(ctx, unit), RiskTolerance(ctx), shielding);
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Tactics] walk exposure {unit.CharacterName}: {ex.Message}");
                shielding = leaves = 0f;
                return 0f;
            }
        }

        /// <summary>★ v0.3.28 test 2: the unit's own chance to go down where it stands (StandingDropChance), once per decision.</summary>
        private static float OwnDropHere(TacticalContext ctx)
        {
            if (float.IsNaN(ctx.OwnDropHere))
                ctx.OwnDropHere = StandingDropChance(ctx, ctx.Unit, ctx.Unit.Position, ctx.Unit, ctx.Unit.Position);
            return ctx.OwnDropHere;
        }

        /// <summary>
        /// ★ v0.3.28 test 2: how much less likely the unit itself is to go down at <paramref name="destination"/> than where
        /// it stands, times its worth (0 when it is no safer there) - its side of the party's change (LeavesAlliesCost).
        /// </summary>
        private static float OwnFall(TacticalContext ctx, Vector3 destination)
        {
            var unit = ctx.Unit;
            if (HorizontalDistance(unit.Position, destination) < 0.5f) return 0f;
            try
            {
                float fall = OwnDropHere(ctx) - StandingDropChance(ctx, unit, destination, unit, destination);
                return fall > 0f ? fall * AllyWorth(ctx, unit) : 0f;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Tactics] own fall {unit.CharacterName}: {ex.Message}");
                return 0f;
            }
        }

        /// <summary>
        /// ★ v0.3.27 / v0.3.28: how much less likely the rest of the party is to go down with the unit at
        /// <paramref name="destination"/> than where it stands (<see cref="StandingDropChance"/>), times each ally's worth:
        /// positive when it shields them there, negative when it leaves them more exposed. Where it stands now is worked out
        /// once per decision (<see cref="TacticalContext.PartyDropHere"/>).
        /// </summary>
        private static float PartyShift(TacticalContext ctx, Vector3 destination)
        {
            var unit = ctx.Unit;
            if (HorizontalDistance(unit.Position, destination) < 0.5f) return 0f;
            float shift = 0f;
            try
            {
                // ★ features5 review (performance): with 42-47 enemies, walks priced at ~240 spots a decision and an ally's
                // drop chance read at each (allies × enemies a spot), one decision took 1-2 s. An ally that none of the enemies
                // whose choice the walk changes can pick (MoverChangedRows) keeps its chance exactly: it is not read again.
                var table = DropTableOf(ctx);
                var changed = MoverChangedRows(table, unit, destination);
                foreach (var ally in ctx.Allies)
                {
                    if (ally == unit || ally?.Descriptor?.State?.IsConscious != true) continue;
                    if (changed != null && !ChangeTouches(table, changed, table.IndexOf(ally))) { s_PartySkips++; continue; }
                    s_PartyReads++;
                    if (!ctx.PartyDropHere.TryGetValue(ally, out float before))
                        ctx.PartyDropHere[ally] = before = StandingDropChance(ctx, ally, ally.Position, unit, unit.Position);
                    float after = StandingDropChance(ctx, ally, ally.Position, unit, destination);
                    shift += (before - after) * AllyWorth(ctx, ally);
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Tactics] party shift {unit.CharacterName}: {ex.Message}");
                return 0f;
            }
            return shift;
        }

        /// <summary>
        /// ★ v0.3.14 (test5): what standing at <paramref name="destination"/> instead of here costs: the higher chance to drop
        /// before the next turn there (the withdraw model in reverse), times the unit's worth and its role's tolerance. 0
        /// when it is no more dangerous (or only negligibly: 2 %).
        /// </summary>
        private static float ExposureCost(TacticalContext ctx, Vector3 destination)
        {
            var unit = ctx.Unit;
            // ★ v0.3.29 test 2 (R3): with the real hits of the melee enemies whose full attack lands there (SpotDrop).
            float exposure = SpotDrop(ctx, unit, destination) - SpotDrop(ctx, unit, unit.Position);
            return exposure > 0.02f ? exposure * AllyWorth(ctx, unit) * RiskTolerance(ctx) : 0f;
        }

        /// <summary>★ v1.0.7 review3: the unit nearest to <paramref name="spot"/> is one of its own side.</summary>
        private static bool OwnSideNearest(TacticalContext ctx, Vector3 spot)
        {
            float own = float.MaxValue, other = float.MaxValue;
            foreach (var ally in ctx.Allies) if (ally != ctx.Unit) own = Math.Min(own, HorizontalDistance(ally.Position, spot));
            foreach (var enemy in ctx.Enemies) other = Math.Min(other, HorizontalDistance(enemy.Position, spot));
            return own < other;
        }

        /// <summary>
        /// ★ v0.3.19 (test9): what being caught by a harmful area costs <paramref name="who"/> (out of <see cref="MoveRisk"/>,
        /// shared with buffs that grow a body into one, <see cref="GrowthIntoAreaCost"/>). <paramref name="standUpProvoke"/>:
        /// the attacks of opportunity standing up would provoke where it lies (only asked when needed).
        /// </summary>
        private static float AreaStayCost(TacticalContext ctx, UnitEntityData who, float danger, float roundsLeft, bool endsInside,
                                          bool movementOnly, float affect, float linger, Func<float> standUpProvoke)
        {
            float perRound = AllyWorth(ctx, who) / ValueModel.Horizon(ctx.ExpectedRounds, 3f);
            float rounds = endsInside ? Mathf.Clamp(Math.Min(roundsLeft, ctx.ExpectedRounds), 1f, 3f) : 1f;
            // ★ v0.3.18 (test11): an effect that outlasts the area (Stinking Cloud's nausea) is lost for its own
            // duration, not only the rounds spent inside.
            if (linger > 0f) rounds = Math.Max(rounds, Mathf.Clamp(Math.Min(linger, ctx.ExpectedRounds), 1f, 3f));
            // Inside, a fall is worse than its share of a round: standing up provokes from every enemy next to the
            // unit, and they hit it at +4 while it lies there.
            // ★ v0.3.19 (test7): no enemy can act (asleep, held, helpless): a fall there costs only the attack it
            // stops (the stop chance), nothing attacks the unit while it lies there. Priced as before, Seelah
            // stood beside Orvath's Grease from R4 to R8 while the sleeping goblin inside was shot at for a value of 1
            // (0.3.19-test6 turn-based log, fight 1); stepping in, she gets the Coup de Grace next turn.
            if (movementOnly && CombatMath.OnlyDisabledEnemiesLeft) return 0f;
            // ★ v0.3.18 (test10): turn-based, an area that only knocks down (Grease) was priced as the move action spent
            // standing up (a quarter of a round): priced as a share of the area's whole duration, Seelah would not step into
            // Orvath's Grease for 37 turns and stood idle beside it (0.3.18-test9 log).
            // ★ v0.3.19 (test9): but a unit the area knocks down at the start of its own turn loses that whole turn - the
            // game ends it at once (TurnController.ContinueActing: not able to act, and UnitCanGetUpOnCommand is taken
            // while the fall is still being applied). Seelah, put into Orvath's Grease, lost rounds 2 and 3 that way and was
            // beaten unconscious; 14 earlier logs show the same skipped turns (mostly Seelah's, poor Reflex). Standing
            // inside, the next turn is lost at the chance the area affects the unit; passing through, only if it falls on
            // the way (and so lies inside) and then again. A fall whose next turn is not lost still costs standing up.
            if (movementOnly && !CombatMemory.IsRealTime)
                return ValueModel.KnockdownAreaCost(perRound, affect, endsInside, affect > 0f ? standUpProvoke() : 0f);
            // Real time: the game keeps a unit down while the area knocks it down again (UnitProneController: it stands
            // only after 3 s without a fall), so a unit that walks in lies there.
            return danger * perRound * rounds * (endsInside ? 2f : 1f);
        }

        /// <summary>
        /// ★ v0.3.19 (test9): what a buff that makes <paramref name="ally"/> bigger costs where it stands: the harmful area
        /// its bigger body would overlap (<see cref="AoeDangerAnalyzer.GrowingDanger"/>), priced as staying inside one.
        /// 0 for a buff that does not grow it or a spot near no area.
        /// </summary>
        private static float GrowthIntoAreaCost(TacticalContext ctx, UnitEntityData ally, IEnumerable<Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff> buffs,
                                                out string area)
        {
            area = null;
            float grown = CombatMath.GrownCorpulence(ally, buffs);
            if (grown <= 0f) return 0f;
            float danger = AoeDangerAnalyzer.GrowingDanger(ally, grown, out area, out float roundsLeft, out bool movementOnly,
                                                           out float affect, out float linger);
            if (danger <= 0f) return 0f;
            // Standing up provokes from the enemies next to it (a share of their threat, as for any ally).
            return AreaStayCost(ctx, ally, danger, roundsLeft, endsInside: true, movementOnly, affect, linger,
                                () => IncomingParts(ctx, ally, ally.Position).Where(p => Vector3.Distance(p.Key.Position, ally.Position) <=
                                                                                    3f + p.Key.Corpulence + ally.Corpulence)
                                                                          .Sum(p => p.Value) * 0.5f);
        }

        /// <summary>
        /// ★ v0.3.13: the attacks of opportunity a move to <paramref name="destination"/> provokes, asked from the game the
        /// way its own path preview does (EngagementSimulator): each enemy engaging the unit whose reach the destination
        /// leaves (<c>IsReach</c>), that would attack on disengage and can make an attack of opportunity now (both with
        /// <c>simulate: true</c>, which has no side effects; a 5-foot step makes the game answer no). Seelah left the
        /// Monitor Lizard (23 % HP) and the Small Earth Elemental for another enemy: both moves were stopped without an
        /// attack and the turn was lost - Move+Attack and Charge did not count attacks of opportunity at all.
        /// Null when nothing would attack.
        /// </summary>
        /// <remarks>★ v0.3.18 (AA-3): with Mobility (<paramref name="mobility"/>; null: whether the unit has it on now) each
        /// attack happens only when the unit fails its Mobility check against that enemy's CMD.</remarks>
        /// <remarks>★ v0.3.20 (test8): <paramref name="attackers"/> - the attacks of opportunity of the real walk, when known
        /// (CommandDispatcher counted them on the game's path); otherwise the straight line to the destination.</remarks>
        private static Disengage DisengageRisk(TacticalContext ctx, Vector3 destination, bool? mobility = null,
                                               List<UnitEntityData> attackers = null)
        {
            var unit = ctx.Unit;
            if (attackers == null)
            {
                // A move that fits in the 5-foot step is made as one (CommandDispatcher.ApplyTurnBasedMovementLimit).
                if (ctx.CanFiveFoot && Vector3.Distance(unit.Position, destination) <= ctx.FiveFootRange * 0.9f) return null;
                attackers = PathAttackers(ctx, unit.Position, destination);
            }
            if (attackers.Count == 0) return null;

            float hp = Math.Max(1f, CombatMath.HpBeforeDown(unit));
            bool mobile = mobility ?? UsesMobility(unit);
            PriceAttacks(unit, attackers, hp, out float damage, out _, out float dropNow, out float knocked, out float abilityShare,
                         mobile ? (Func<UnitEntityData, float>)(e => 1f - MobilityAvoids(unit, e)) : null);

            // Dropped now: the unit is out for the rest of the fight. Otherwise the same model as healing and withdraw,
            // the chance to drop before the next turn, P = exp(-HP / danger), with the attacks' damage taken first; plus
            // the HP itself (someone has to heal it).
            float worth = AllyWorth(ctx, unit);
            float danger = Math.Max(1f, IncomingDamage(ctx, unit, destination));
            float before = RiskMath.RoundDropChance(hp, danger);
            float after = RiskMath.RoundDropChance(Math.Max(1f, hp - damage), danger);
            return new Disengage
            {
                Attacks = attackers.Count,
                StopChance = dropNow + (1f - dropNow) * knocked,
                DropChance = dropNow,
                Cost = dropNow * worth + ((1f - dropNow) * (Math.Max(0f, after - before) + abilityShare) * worth + damage * 0.3f) *
                       RiskTolerance(ctx)
            };
        }

        /// <summary>
        /// ★ v0.3.23 (build3 logs, the author's note: front-liners walking past the enemy front line to reach its archers and
        /// casters): real time, what walking to <paramref name="point"/> costs beyond the attacks of opportunity priced on
        /// the path. The action comes later by the walk beyond its own cooldown (<see cref="ValueModel.RealTimeWalkFactor"/>,
        /// returned), and enemies move while the unit walks: a melee enemy that can reach the way before the unit has passed
        /// gets its attack in (<paramref name="intercept"/>, priced like an attack of opportunity on the walk). Not counted:
        /// the target, enemies engaging the unit now (their attacks are the path's) and those at the destination (the fight
        /// there). Seelah walked 13.6 m to a Cultist Archer (8.3) over an Earth Mephit and an Abrikandilu next to her (5.5,
        /// 5.2), was shot by both archers on the way and clawed by the Abrikandilu - 33 of her 17+ HP (real-time fight 5).
        /// Turn-based is unchanged: there enemies do not move during the unit's turn, and the path check is exact.
        /// </summary>
        private static float RealTimeWalk(TacticalContext ctx, UnitEntityData target, Vector3 point, out Disengage intercept)
        {
            intercept = null;
            if (!CombatMemory.IsRealTime) return 1f;
            var unit = ctx.Unit;
            var start = unit.Position;
            float walkSeconds = HorizontalDistance(start, point) / Math.Max(0.5f, unit.CurrentSpeedMps);
            float cooldown = 0f;
            try { cooldown = unit.CombatState?.Cooldown?.StandardAction ?? 0f; } catch { }
            var interceptors = new List<UnitEntityData>();
            if (walkSeconds > 0.5f)
            {
                foreach (var enemy in ctx.Enemies)
                {
                    if (enemy == target || ctx.Engagers.Contains(enemy)) continue;
                    try
                    {
                        if (CanInterceptWalk(enemy, unit, start, point, walkSeconds)) interceptors.Add(enemy);
                    }
                    catch (Exception ex)
                    {
                        Main.Verbose($"[Tactics] interception {enemy?.CharacterName} -> {unit.CharacterName}: {ex.Message}");
                    }
                }
            }
            if (interceptors.Count > 0)
            {
                intercept = DisengageRisk(ctx, point, attackers: interceptors);
                if (intercept != null) intercept.Intercepted = interceptors.Count;
            }
            return ValueModel.RealTimeWalkFactor(walkSeconds, cooldown);
        }

        /// <summary>
        /// ★ v0.3.27: the reach of <paramref name="enemy"/>'s melee weapon on <paramref name="unit"/> (bodies included), or
        /// -1 when it has none or cannot act or move (it intercepts nobody).
        /// </summary>
        /// <summary>★ v0.3.29 test 2 (R1): <paramref name="unit"/>'s weapon reaches <paramref name="enemy"/> from where it stands
        /// (the game's reach test on its threatening hand: a melee weapon).</summary>
        internal static bool CanHitBack(UnitEntityData unit, UnitEntityData enemy)
        {
            try { return unit != null && enemy != null && Threatens(unit, enemy, enemy.Position); }
            catch { return false; }
        }

        internal static float InterceptReach(UnitEntityData enemy, UnitEntityData unit)
        {
            var state = enemy.Descriptor.State;
            if (CombatMath.IsDisabled(enemy) || !state.CanAct || !state.CanMove) return -1f;
            var weapon = enemy.GetThreatHandMelee()?.Weapon;
            if (weapon == null) return -1f;
            return Math.Max(1f, weapon.AttackRange.Meters) + enemy.Corpulence + unit.Corpulence;
        }

        /// <summary>
        /// ★ v0.3.23 (build3 logs), shared since v0.3.27 (RealTimeTactics.ShouldReplanOnNewThreat): a melee enemy steps into
        /// the walk from <paramref name="from"/> to <paramref name="to"/> before the unit has passed. Not the one standing at
        /// the destination: that is the fight there.
        /// </summary>
        internal static bool CanInterceptWalk(UnitEntityData enemy, UnitEntityData unit, Vector3 from, Vector3 to, float walkSeconds)
        {
            float reach = InterceptReach(enemy, unit);
            if (reach < 0f || HorizontalDistance(enemy.Position, to) <= reach) return false;
            return ValueModel.CanIntercept(DistanceToSegment(enemy.Position, from, to), reach, enemy.CurrentSpeedMps, walkSeconds);
        }

        /// <summary>Horizontal distance from <paramref name="p"/> to the segment <paramref name="a"/>-<paramref name="b"/>.</summary>
        private static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            p.y = a.y = b.y = 0f;
            var ab = b - a;
            float lengthSq = ab.sqrMagnitude;
            float t = lengthSq < 1e-4f ? 0f : Mathf.Clamp01(Vector3.Dot(p - a, ab) / lengthSq);
            return Vector3.Distance(p, a + ab * t);
        }

        /// <summary>Both risks of one walk together (the stop chances compound, the costs add).</summary>
        private static Disengage MergeRisk(Disengage risk, Disengage more)
        {
            if (more == null) return risk;
            if (risk == null) return more;
            risk.Attacks += more.Attacks;
            risk.Intercepted += more.Intercepted;
            risk.LeavesAllies += more.LeavesAllies;   // ★ v0.3.28: shown in the tag
            risk.StopChance = 1f - (1f - risk.StopChance) * (1f - more.StopChance);
            risk.DropChance = 1f - (1f - risk.DropChance) * (1f - more.DropChance);
            risk.Cost += more.Cost;
            return risk;
        }

        /// <summary>
        /// ★ v0.3.15: share of a move's risk the unit's role pays. A tank's job is to stand in front and take the hits:
        /// it pays 60 % of the damage and exposure it walks into. Being dropped outright is priced in full for every
        /// role - a tank that goes down protects no one.
        /// </summary>
        private static float RiskTolerance(TacticalContext ctx) => RoleRules.RiskTolerance(ctx.Settings.Role);

        /// <summary>
        /// ★ v0.3.15: HP share below which the unit turns careful (prices exposure when moving, considers withdrawing):
        /// half its HP, a third for a tank, which holds the line longer.
        /// </summary>
        private static float CautionBelow(TacticalContext ctx) => RoleRules.CautionBelow(ctx.Settings.Role);

        /// <summary>
        /// ★ v0.3.70 features6 review (author-approved): below the caution share of its HP, or with half its levels or more
        /// drained (ValueModel.HalfDrained): the game kills a unit whose negative levels reach its character level. In
        /// real-time fight 9 a Corpulent Spectre and a Cairn Wight Rogue drained arcan (Arcanist 4) to death at 98 % HP
        /// and Aeiluvetar (Guardian 5); a withdrawal was only offered by HP, so arcan was never offered one.
        /// </summary>
        private static bool BadlyHurt(TacticalContext ctx) =>
            ctx.HpPct < CautionBelow(ctx) || ValueModel.HalfDrained(ctx.Level, ctx.Drained) || ctx.CriticallyStatDrained;

        /// <summary>
        /// ★ v0.3.14 (test5): one attack of opportunity from each of <paramref name="attackers"/> on a unit with
        /// <paramref name="hp"/> HP: their expected damage, the chance at least one hits and the chance they drop it
        /// (RiskMath: the chance one blow takes the unit out, not only its average).
        /// </summary>
        /// <remarks>★ v0.3.20 (test5): <paramref name="knockChance"/> - the chance one that hits also knocks the unit down
        /// (<see cref="CombatMath.TripOnHitChance"/>), the only hit that stops a walk.</remarks>
        /// <remarks>★ v0.3.18: <paramref name="happens"/> - the chance each attack is made at all (Mobility); null: always.</remarks>
        private static void PriceAttacks(UnitEntityData unit, List<UnitEntityData> attackers, float hp,
                                         out float damage, out float hitChance, out float dropChance, out float knockChance,
                                         Func<UnitEntityData, float> happens = null) =>
            PriceAttacks(unit, attackers, hp, out damage, out hitChance, out dropChance, out knockChance, out _, happens);

        /// <remarks>★ v0.3.28 (v0.3.27 turn-based log, fight 4): <paramref name="abilityShare"/> - the expected share of the
        /// unit the attacks' ability damage takes (a Shadow's Strength touch: CombatMath.OnHitAbilityDamage,
        /// ValueModel.AbilityDamageShare); callers price it as that share of the unit's worth.</remarks>
        private static void PriceAttacks(UnitEntityData unit, List<UnitEntityData> attackers, float hp,
                                         out float damage, out float hitChance, out float dropChance, out float knockChance,
                                         out float abilityShare, Func<UnitEntityData, float> happens = null)
        {
            damage = 0f;
            abilityShare = 0f;
            float noHit = 1f, noDrop = 1f, noKnock = 1f;
            // ★ Spell Dance (SD3): AC against attacks of opportunity only (the dance's +2 to +8), which the attack estimate
            // leaves out; every caller prices attacks of opportunity.
            // A bonus that ends with the first attack of opportunity (the Hermit's Recluse's Stride) counts for one attacker.
            int opportunityArmor = CombatMath.AttackOfOpportunityArmorBonus(unit, out int firstOnly);
            foreach (var enemy in attackers)
            {
                int armor = opportunityArmor + firstOnly;
                firstOnly = 0;
                var est = CombatMath.EstimateWeaponAttack(enemy, unit, full: false);
                float made = happens == null ? 1f : Mathf.Clamp01(happens(enemy));
                float hitIfMade = est?.FirstHitChance ?? 0.5f;
                float expectedIfMade = est?.ExpectedDamage ?? CombatMath.Threat(enemy) * 0.35f;
                float perHit = est != null && est.FirstPerHit > 0f ? est.FirstPerHit : expectedIfMade / Math.Max(0.05f, hitIfMade);
                float critIfMade = est?.FirstCritChance ?? 0.05f * hitIfMade;
                if (armor != 0 && hitIfMade > 0f)
                {
                    float shifted = ValueModel.HitAfterArmorBonus(hitIfMade, armor);
                    float scale = shifted / hitIfMade;
                    expectedIfMade *= scale;
                    critIfMade *= scale;
                    hitIfMade = shifted;
                }
                float hit = hitIfMade * made;
                float expected = expectedIfMade * made;
                noDrop *= 1f - RiskMath.AttackDropChance(hit, critIfMade * made, perHit,
                                                         est?.CritMultiplier ?? 2f, Math.Max(1f, hp - damage));
                damage += expected;
                // ★ v0.3.28 test 14: everything its hits carry - ability damage, a poison's doses, negative levels, control -
                // as the share of the unit it takes (CombatMath.Afflictions.cs; immunities read).
                float share = CombatMath.OnHitShare(enemy, unit);
                if (share > 0f) abilityShare += hit * share;
                noHit *= 1f - hit;
                noKnock *= 1f - hit * CombatMath.TripOnHitChance(enemy, unit);
            }
            hitChance = 1f - noHit;
            dropChance = 1f - noDrop;
            knockChance = 1f - noKnock;
        }

        /// <summary>
        /// ★ v0.3.14 (test5): a downed ally brought back to <paramref name="hpAfter"/> HP lies there until its turn (enemies
        /// get +4 to hit it in melee), then standing up provokes every enemy that threatens it (unless it has a feat
        /// against that). The chance it is still up when it can act. Seelah was healed to 4-6 HP three times next to an
        /// enemy and dropped again by the attack of opportunity as she stood up. Healed with more, or once the enemy is
        /// dealt with, she stays up.
        /// </summary>
        /// <remarks>★ v0.3.23 (build3 logs, the author's "healed, then struck down again" note): the attack of opportunity for
        /// standing up and the round of attacks come one after the other, so the later one meets the HP the earlier one
        /// left. Both were judged at the full HP after the heal: Orvath brought Seelah back four times beside the Cultist
        /// Champion at "stays up 80-93 %"; each time the stand-up attack hit (6, 8, 8, 14) and the next blow dropped her
        /// (real-time fight 3). Real time: she stands at once, then the round follows. Turn-based: she lies there through
        /// the enemies' turns, then stands on her own.</remarks>
        private static float ReviveStaysUp(TacticalContext ctx, UnitEntityData ally, float hpAfter)
        {
            try
            {
                float danger = IncomingDamage(ctx, ally, ally.Position) * 1.25f;
                var threats = ally.Descriptor.State.Features.GetUpWithoutAttackOfOpportunity
                    ? new List<UnitEntityData>()
                    : ctx.Enemies.Where(e => Threatens(e, ally, ally.Position)).ToList();
                float standDrop = 0f, roundDrop;
                if (CombatMemory.IsRealTime)
                {
                    float standDamage = 0f;
                    if (threats.Count > 0) PriceAttacks(ally, threats, hpAfter, out standDamage, out _, out standDrop, out _);
                    roundDrop = RiskMath.RoundDropChance(Math.Max(1f, hpAfter - standDamage), danger);
                }
                else
                {
                    roundDrop = RiskMath.RoundDropChance(hpAfter, danger);
                    float left = Math.Max(1f, hpAfter - RiskMath.ExpectedTakenIfStillUp(hpAfter, danger));
                    if (threats.Count > 0) PriceAttacks(ally, threats, left, out _, out _, out standDrop, out _);
                }
                return (1f - roundDrop) * (1f - standDrop);
            }
            catch
            {
                return 1f;
            }
        }

        /// <summary>
        /// ★ v0.3.14 (test5): turn-based, lying down: stand up now, or stay down this turn? Standing provokes every enemy
        /// that threatens the unit; lying down loses the turn and gives enemies +4 to hit it in melee. Compared on the
        /// engine's scale: the chance to be dropped (the unit's worth) and, if it stands and survives, the best thing it
        /// can do then (asked of the engine as if standing - the same toggle UnitEntityData.IsAbleToAct uses - with the
        /// move action spent on standing). True when standing is at least as good; <paramref name="why"/> says why not.
        /// </summary>
        public static bool ShouldStandUp(UnitEntityData unit, TurnMemory memory, out string why)
        {
            why = null;
            List<UnitEntityData> attackers;
            var state = unit.Descriptor.State;
            try
            {
                if (state.Features.GetUpWithoutAttackOfOpportunity) return true;
                attackers = unit.CombatState.EngagedBy
                    .Where(e => e != null && e.Descriptor.State.IsConscious &&
                                e.CombatState.AttackOfOpportunity(unit, tricksterAttack: false, simulate: true))
                    .ToList();
            }
            catch
            {
                return true;
            }
            if (attackers.Count == 0) return true;

            Candidate best;
            TacticalContext ctx;
            bool wasProne = state.Prone.Active;
            var previewTimings = new DecisionTimings();
            state.Prone.Active = false;
            try
            {
                best = Decide(unit, memory, preview: true, out ctx, previewTimings);
            }
            catch
            {
                return true;
            }
            finally
            {
                state.Prone.Active = wasProne;
                CombatMath.ClearAttackCache();   // ★ v0.3.18: estimates made while "standing" must not be reused
                previewTimings.Mark(DecisionStage.Finish);
                if (previewTimings.ElapsedMilliseconds > 250d)
                {
                    try { Main.Log($"[Perf] slow stand-up preview: {previewTimings.ElapsedMilliseconds:F0} ms - {unit.CharacterName}; " +
                        previewTimings.Describe() + "; separate from normal decision summaries"); }
                    catch { } // Diagnostics must not change the stand-up decision.
                }
            }
            if (ctx == null) return true;

            float hp = Math.Max(1f, CombatMath.HpBeforeDown(unit));
            PriceAttacks(unit, attackers, hp, out float damage, out _, out float dropNow, out _, out float abilityShare);
            float worth = AllyWorth(ctx, unit);
            float danger = IncomingDamage(ctx, unit, unit.Position);
            float stayDrop = RiskMath.RoundDropChance(hp, danger * 1.25f);
            float afterDrop = RiskMath.RoundDropChance(Math.Max(1f, hp - damage), danger);
            // ★ v0.3.18 (review): the whole turn after standing (a quick option and the main one), not just the option
            // chosen first: a swift buff worth 2.5 stood in for a standard attack worth 15.
            float act = Math.Max(best?.Value ?? 0f, ctx.TurnValue);
            float stand = -dropNow * worth + (1f - dropNow) * (act - (afterDrop + abilityShare) * worth);
            float stay = -stayDrop * worth;
            if (stand >= stay) return true;
            // ★ v0.3.18 (test10): one turn at most.
            if (!CombatMemory.MayStayProne(unit)) return true;
            why = $"standing up provokes {attackers.Count} ({dropNow:P0} to be dropped), the best action after standing is " +
                  $"worth {act:F1} ({best?.Label ?? "nothing"}); lying down: {stayDrop:P0} to be dropped before the next turn";
            return false;
        }

        /// <summary>
        /// ★ v0.3.14 (test5): the enemies that get an attack of opportunity on a walk from <paramref name="from"/> to
        /// <paramref name="to"/>, by the game's rule for movement (Kingmaker.Controllers.Combat.EngagementSimulator, which
        /// drives its own path preview and native AI): stepping along the path, every enemy whose reach the unit enters is
        /// engaged, and each engaged enemy whose reach it then leaves attacks once. Only enemies already engaging the unit
        /// were checked before, and only at the destination: Camellia charged past the Large Water Elemental, priced as
        /// safe, and its one slam dropped her. The walk is taken as a straight line (charges are; other paths may bend).
        /// </summary>
        private static List<UnitEntityData> PathAttackers(TacticalContext ctx, Vector3 from, Vector3 to) =>
            PathAttackers(ctx, new[] { from, to });

        /// <summary>
        /// The enemies whose reach a walk along <paramref name="path"/> leaves (sampled every 0.75 m): those engaging the
        /// unit now and those it passes, the game's own engagement rule (UnitCombatEngagementController: an enemy engages a
        /// unit in its reach and attacks when the unit leaves it). ★ v0.3.20 (test8): any walk, not only a straight line -
        /// the game's real path, counted for the option chosen (CommandDispatcher).
        /// </summary>
        internal static List<UnitEntityData> PathAttackers(TacticalContext ctx, IList<Vector3> path)
        {
            var unit = ctx.Unit;
            var attackers = new List<UnitEntityData>();
            if (path == null || path.Count < 2) return attackers;
            var engaged = new HashSet<UnitEntityData>(ctx.Engagers);
            for (int s = 1; s < path.Count; s++)
            {
                Vector3 from = path[s - 1], to = path[s];
                int steps = Math.Max(1, Mathf.CeilToInt(Vector3.Distance(from, to) / 0.75f));
                for (int i = 1; i <= steps; i++)
                {
                    var point = Vector3.Lerp(from, to, i / (float)steps);
                    foreach (var enemy in ctx.Enemies)
                    {
                        if (attackers.Contains(enemy)) continue;
                        try
                        {
                            if (Threatens(enemy, unit, point)) { engaged.Add(enemy); continue; }
                            if (!engaged.Remove(enemy)) continue;
                            if (AttacksOnLeaving(enemy, unit)) attackers.Add(enemy);
                        }
                        catch (Exception ex)
                        {
                            Main.Verbose($"[Tactics] attack of opportunity check {enemy?.CharacterName} -> {unit.CharacterName}: {ex.Message}");
                        }
                    }
                }
            }
            return attackers;
        }

        /// <summary>
        /// ★ v0.3.20 (test8): the walk the game will really take for the chosen option, counted for attacks of opportunity
        /// (the option was priced on the straight line). The dispatcher calls it with that walk (not for a 5-foot step,
        /// which provokes nothing); what it found, and from where, is kept on the option for TacticalDriver.RecordRejected.
        /// </summary>
        private static Func<IList<Vector3>, List<UnitEntityData>> RealPathCounter(TacticalContext ctx, Candidate c) => path =>
        {
            var found = PathAttackers(ctx, path);
            c.SeenPathAttackers = found;
            c.SeenPathFrom = ctx.Unit.Position;
            return found;
        };

        /// <summary>
        /// ★ v0.3.20 (test8): an option whose real walk the dispatcher found more provoking than its straight line is priced
        /// again with that walk's attackers (the difference in what they cost), so it competes at its true price instead of
        /// being dropped or taken at the wrong one.
        /// </summary>
        private static void RepriceRealPaths(TacticalContext ctx, List<Candidate> candidates, TurnMemory memory)
        {
            if (memory.PathAttackers.Count == 0) return;
            foreach (var c in candidates)
            {
                if (!c.RiskAt.HasValue || !memory.PathAttackers.TryGetValue(c.Key, out var seen)) continue;
                // Counted from where the unit stood then: after a step or another walk it is another path.
                if (Vector3.Distance(seen.From, ctx.Unit.Position) > 0.5f) continue;
                var real = seen.Attackers.Where(e => e != null && ctx.Enemies.Contains(e)).ToList();
                try
                {
                    var straight = DisengageRisk(ctx, c.RiskAt.Value);
                    var actual = DisengageRisk(ctx, c.RiskAt.Value, attackers: real);
                    float stop = (actual?.StopChance ?? 0f) - (straight?.StopChance ?? 0f);
                    float cost = (actual?.Cost ?? 0f) - (straight?.Cost ?? 0f);
                    // A move that provokes pays where it ends against here (MoveRisk); one priced as provoking nothing
                    // did not.
                    bool exposed = c.Risk?.Exposed ?? false;
                    float exposure = !exposed && real.Count > 0 ? ExposureCost(ctx, c.RiskAt.Value) : 0f;
                    cost += exposure;
                    c.Value -= c.PreRiskValue * stop + cost;
                    c.PathAttackers = real;
                    var risk = c.Risk?.Copy() ?? new Disengage();
                    if (exposure > 0f) risk.Exposed = true;
                    risk.Attacks = real.Count + risk.Intercepted;   // ★ v0.3.23: the real-time interceptors stay counted
                    risk.StopChance = Mathf.Clamp01(risk.StopChance + stop);
                    risk.DropChance = Mathf.Clamp01(risk.DropChance + (actual?.DropChance ?? 0f) - (straight?.DropChance ?? 0f));
                    risk.Cost += cost;
                    c.Risk = risk;
                    c.Label += $" [its path: AoO {real.Count}]";
                    // ★ v0.5.80 review: if the real path introduces AoOs/exposure, drop the healing potion handoff.
                    // ★ v0.5.80 review2: and a healing scroll or wand used on an ally (IsGuardedHealItemUse).
                    if (c.Kind == CandidateKind.Ability && c.NeedsMove && c.Target != null &&
                        IsGuardedHealItemUse(ctx, c.Ability, AbilityProfile.Get(c.Ability), c.Target) &&
                        !AllowHealItemApproach(ctx, c.Target, c.Risk, c.RiskAt.Value))
                    {
                        c.Value = 0f;
                        c.Label += " [heal walk too risky]";
                    }
                }
                catch (Exception ex)
                {
                    Main.Verbose($"[Tactics] real path price {c.Label}: {ex.Message}");
                }
            }
        }

        /// <summary>EngagementSimulator.EngagedBy: the enemy can act, has a threatening weapon reaching <paramref name="at"/>,
        /// and sees the unit.</summary>
        /// <summary>
        /// ★ v0.3.16: the attacks a provoking cast at <paramref name="castAt"/> risks: the chance the defensive-casting
        /// check fails (the game's rule) times the attacks of every enemy that would engage the caster there, priced like
        /// any attack of opportunity (chance to be dropped, damage). StopChance: the spell is lost (the caster drops, or
        /// a hit spoils it: the concentration check for damage). Null when nothing would attack.
        /// </summary>
        private static Disengage CastProvokeRisk(TacticalContext ctx, AbilityData ability, Vector3 castAt)
        {
            float fail;
            int? gap = null;
            try
            {
                var p = CombatMath.ParamsOf(ability);
                int dc = 15 + 2 * Math.Max(0, p.SpellLevel);
                fail = Mathf.Clamp01((dc - p.Concentration - 1) / 20f);
                // ★ v0.3.20 (test5): a hit while the spell is being cast calls for a concentration check against
                // 10 + spell level + half the damage (UnitConcentrationController, RuleCheckConcentration) - unless the
                // game says damage cannot interrupt it (wands, held touch charges). Was a flat half.
                if (ability.CanBeInterruptedWithDamage) gap = 10 + Math.Max(0, p.SpellLevel) - p.Concentration;
            }
            catch
            {
                fail = 0.5f;
                gap = 0;
            }
            return ProvokeRisk(ctx, castAt, fail, spoiledByHit: 0f, concentrationGap: gap);
        }

        /// <summary>
        /// ★ v0.3.18 (B10): the attacks of opportunity an action at <paramref name="at"/> provokes with
        /// <paramref name="chance"/> (a failed defensive-casting check; 1 for a ranged attack roll): every enemy that
        /// would engage the unit there and can make one, priced like any attack of opportunity (chance to be dropped,
        /// damage). StopChance: the action is lost - the unit drops, or a hit spoils it (<paramref name="spoiledByHit"/>
        /// of the time). The cost is the one DisengageRisk uses for leaving melee: dropped now, or more likely to drop
        /// before its next turn with the damage taken, plus the HP to heal (0.3.16-0.3.17 casting left out the second part).
        /// Null when nothing would attack.
        /// </summary>
        /// <remarks>★ v0.3.20 (test5): <paramref name="concentrationGap"/> (10 + spell level - concentration): a hit spoils the
        /// action when the concentration check against 10 + spell level + half the hit's damage fails; it replaces
        /// <paramref name="spoiledByHit"/>.</remarks>
        private static Disengage ProvokeRisk(TacticalContext ctx, Vector3 at, float chance, float spoiledByHit, int? concentrationGap = null)
        {
            if (chance <= 0f) return null;
            // Asked for every target of every ability and weapon from the same spot: priced once per decision.
            string key = $"{at.x:F1}|{at.z:F1}|{chance:F3}|{spoiledByHit:F2}|{concentrationGap}";
            if (ctx.Provoked.TryGetValue(key, out var known)) return known?.Copy();
            var risk = PriceProvoked(ctx, at, chance, spoiledByHit, concentrationGap);
            ctx.Provoked[key] = risk;
            return risk?.Copy();
        }

        private static Disengage PriceProvoked(TacticalContext ctx, Vector3 at, float chance, float spoiledByHit, int? concentrationGap)
        {
            var unit = ctx.Unit;
            var attackers = ctx.Enemies.Where(e =>
            {
                try { return Threatens(e, unit, at) && e.CombatState.AttackOfOpportunity(unit, tricksterAttack: false, simulate: true); }
                catch { return false; }
            }).ToList();
            if (attackers.Count == 0) return null;
            float hp = Math.Max(1f, CombatMath.HpBeforeDown(unit));
            PriceAttacks(unit, attackers, hp, out float damage, out float hitChance, out float dropNow, out _, out float abilityShare);
            if (concentrationGap.HasValue)
            {
                float perHit = hitChance > 0.01f ? damage / hitChance : 0f;
                spoiledByHit = Mathf.Clamp01((concentrationGap.Value + (int)(perHit / 2f) - 1) / 20f);
            }
            float worth = AllyWorth(ctx, unit);
            float danger = Math.Max(1f, IncomingDamage(ctx, unit, at));
            float dropLater = Math.Max(0f, RiskMath.RoundDropChance(Math.Max(1f, hp - damage), danger) - RiskMath.RoundDropChance(hp, danger));
            return new Disengage
            {
                Attacks = attackers.Count,
                DropChance = chance * dropNow,
                StopChance = chance * (dropNow + (hitChance - dropNow) * spoiledByHit),
                Cost = chance * (dropNow * worth + ((1f - dropNow) * (dropLater + abilityShare) * worth + damage * 0.3f) * RiskTolerance(ctx))
            };
        }

        /// <summary>
        /// ★ v0.3.18 (B10): a ranged attack roll at <paramref name="at"/> provokes from every enemy engaging the unit
        /// there (UnitCombatEngagementController, for each ranged and ranged-touch roll), unless the game's rule says it
        /// does not (Point Blank Master, spell lists that ignore attacks of opportunity, mods: ProvokeObserver). The
        /// attack itself is made first: only the attacks still to come are lost when the unit drops
        /// (<paramref name="attacks"/> rolls in all). 0.3.17 priced shooting in melee as 35 % of the engagers' Threat and
        /// rays not at all (defensive casting removes the casting check, not the roll's).
        /// </summary>
        private static Disengage AttackRollProvokeRisk(TacticalContext ctx, Vector3 at, int attacks)
        {
            var risk = ProvokeRisk(ctx, at, 1f, spoiledByHit: 0f);
            if (risk != null) risk.StopChance = risk.DropChance * Math.Max(0, attacks - 1) / Math.Max(1, attacks);
            return risk;
        }

        private static bool Threatens(UnitEntityData enemy, UnitEntityData unit, Vector3 at)
        {
            // ★ v1.0.5 (performance): what does not depend on the spot is read once (TacticalEngine.ThreatReads.cs).
            float reach = ThreatReach(enemy, unit);
            return reach > 0f && Owlcat.Runtime.Core.Utils.GeometryUtils.MechanicsDistance(enemy.Position, at) < reach && enemy.HasLOS(enemy.Position, at);
        }

        /// <summary>
        /// The engaged enemy attacks when the unit leaves its reach. ★ v0.3.14 (test5): in real time the game's preview
        /// (ShouldAttackOnDisengage with simulate) skips two rules its real check applies: an enemy engaging only this
        /// unit, or whose last target it is, always attacks. Lann and Aeiluvetar backed off "safely" from a lone enemy
        /// and were dropped by its attack. Turn-based is unchanged: there the preview already answers yes.
        /// </summary>
        /// <remarks>
        /// ★ v0.3.18: in real time the game's check looks up when the enemy engaged the unit, and throws for a reach the
        /// move only walks into on the way (KeyNotFoundException, 500-700 times per real-time log): such attacks of
        /// opportunity were never priced. For an engagement that has just begun the game's rule is "attacks unless it is
        /// moving itself" (UnitCombatState.ShouldAttackOnDisengage: engaged less than 6 s, and not moved since). And the
        /// check now says it is a disengage, so features that let a unit leave without provoking count
        /// (DisengageWithoutAttackOfOpportunity).
        /// </remarks>
        private static bool AttacksOnLeaving(UnitEntityData enemy, UnitEntityData unit)
        {
            var combat = enemy.CombatState;
            bool attacks;
            if (CombatMemory.IsRealTime && !combat.EngagedUnits.Contains(unit))
            {
                bool moving = (Game.Instance.TimeController.GameTime - enemy.LastMoveTime).TotalSeconds < 0.5;
                attacks = (bool)enemy.Descriptor.State.Features.DuelistNoRetreat ||
                          (!moving && Kingmaker.UnitLogic.Parts.UnitPartConcealment.Calculate(enemy, unit) != Kingmaker.Enums.Concealment.Total);
            }
            else
            {
                attacks = combat.ShouldAttackOnDisengage(unit, simulate: true);
                if (!attacks && CombatMemory.IsRealTime)
                    attacks = combat.EngagedUnits.Count() <= 1 || combat.LastTarget == unit;
            }
            return attacks && combat.AttackOfOpportunity(unit, tricksterAttack: false, simulate: true, disengaging: true);
        }

        /// <summary>★ v0.3.13: where a move to act on <paramref name="target"/> from <paramref name="range"/> ends.</summary>
        private static Vector3 ApproachPoint(UnitEntityData unit, UnitEntityData target, float range)
        {
            Vector3 away = unit.Position - target.Position;
            away.y = 0f;
            if (away.sqrMagnitude < 0.0001f) return unit.Position;
            return target.Position + away.normalized * Math.Max(0.1f, Math.Min(away.magnitude, range * 0.9f));
        }

        /// <summary>★ v0.3.17: where a move to act on a target ends, what it risks, and whether it goes around an area.</summary>
        internal sealed class Approach
        {
            public Vector3 Point;
            public Disengage Risk;
            /// <summary>The straight approach entered a harmful area; <see cref="Point"/> is a spot outside it instead.</summary>
            public string Around;
            /// <summary>★ v0.3.28 test 15: the straight approach ends where this swarm's round strikes the unit;
            /// <see cref="Point"/> is a spot in reach of the target that it does not.</summary>
            public string AroundSwarm;
            /// <summary>How close to <see cref="Point"/> the walk must end for the target to stay within reach.</summary>
            public float Arrival = 0.3f;
            /// <summary>★ v0.3.18: the straight approach enters an area and no spot around it was found: why (decision log).</summary>
            public string NoSpot;
            /// <summary>★ v0.3.20 (test8): the straight approach provoked this many attacks of opportunity and <see cref="Point"/>
            /// is a spot that costs less (fewer, weaker, or none: still beside the enemy it would have left).</summary>
            public int AttacksBefore;
            /// <summary>★ v0.3.29 test 4 (real time): another body takes the straight approach's spot (who, and how);
            /// <see cref="Point"/> is a free side of the target (TacticalEngine.Spots.cs).</summary>
            public string Beside;
            /// <summary>★ v0.3.29 test 4: the straight spot is taken and no side of the target is free: why (log).</summary>
            public string NoFreeSide;
            /// <summary>★ S2 (turn-based): the straight spot is taken and no free cell in reach of the target was found: why (log).
            /// The straight approach stays offered - the game's own path search may still end on a free cell in reach.</summary>
            public string Crowded;
            /// <summary>★ v0.5.80 review: the straight approach ended in enemy threat/exposure; <see cref="Point"/> is an unexposed side.</summary>
            public bool ExposureDetour;
            /// <summary>★ v0.7.0 playtest review: already within cast range horizontally; <see cref="Point"/> clears line of sight.</summary>
            public bool SightDetour;
            /// <summary>★ v1.0.6 review2 (real time): the target is not in sight from <see cref="Point"/> and no spot with sight was
            /// found: the game walks on towards the target until it sees it, so the walk is priced all the way there.</summary>
            public bool Blind;
            /// <summary>The unit walks to <see cref="Point"/> first and acts from there (a spot around an area or fewer attacks).</summary>
            public bool Detours => Around != null || AroundSwarm != null || AttacksBefore > 0 || Beside != null || ExposureDetour || SightDetour;
            /// <summary>For the decision log.</summary>
            public string Detour => Around != null ? $"around {Around}" :
                                    AroundSwarm != null ? $"clear of {AroundSwarm}'s swarm" :
                                    AttacksBefore > 0 ? $"from a spot that provokes {Risk?.Attacks ?? 0}, not {AttacksBefore}" :
                                    Beside != null ? $"to a free side: {Beside}" :
                                    ExposureDetour ? "to a safer side" :
                                    SightDetour ? "for a clear line of sight" : null;
        }

        /// <summary>★ v0.3.20 (test8): what the straight approach's attacks of opportunity must cost before other spots are
        /// looked at (a sure miss on a tank is not worth a search).</summary>
        private const float AttackDetourCost = 0.5f;

        /// <summary>
        /// ★ v0.3.17: the approach to act on <paramref name="target"/> from <paramref name="range"/>. The straight line
        /// first; when it walks into a harmful area, the cheapest spot within reach of the target that does not (two rings
        /// around the target, 16 directions each), on walkable ground the unit can get to, not on another unit. Seelah stood
        /// idle for eleven turns while her enemies lay in Orvath's Grease: every approach was the one straight line into
        /// it (log 06aebf2d). When no such spot exists the straight approach keeps its honest price.
        /// <paramref name="orNearby"/> (advancing, no action follows): failing that, a spot by the area's edge just out of
        /// reach, where the enemy walks into the unit's reach as it comes out.
        /// </summary>
        private static Approach PlanApproach(TacticalContext ctx, UnitEntityData target, float range, bool alwaysExposure = false,
                                             bool orNearby = false, bool avoidExposure = false)
        {
            var unit = ctx.Unit;
            // Asked per ability and target: the same approach is computed once per decision.
            string key = $"{target.UniqueId}|{range:F1}|{alwaysExposure}|{orNearby}|{avoidExposure}";
            if (ctx.Approaches.TryGetValue(key, out var cached)) { s_ApproachHits++; return cached; }
            // ★ coverage7 follow-ups (Codex's performance proposal, step 1): time the misses and their spot search, for the
            // slow-decision row (ApproachNote). Measurement only.
            long missStart = System.Diagnostics.Stopwatch.GetTimestamp();
            try { return PlanApproachMiss(ctx, unit, target, range, alwaysExposure, orNearby, avoidExposure, key); }
            finally
            {
                s_ApproachMisses++;
                s_ApproachTicks += System.Diagnostics.Stopwatch.GetTimestamp() - missStart;
            }
        }

        private static Approach PlanApproachMiss(TacticalContext ctx, UnitEntityData unit, UnitEntityData target, float range,
                                                 bool alwaysExposure, bool orNearby, bool avoidExposure, string key)
        {
            var direct = ApproachPoint(unit, target, range);
            var plan = new Approach { Point = direct, Risk = MoveRisk(ctx, direct, alwaysExposure) };
            ctx.Approaches[key] = plan;
            // ★ v0.3.20 (test8): also when the straight approach provokes attacks of opportunity that cost something - a
            // spot on another side of the target may provoke fewer, or none (still beside the enemy the unit would leave,
            // or clear of one it would pass). Only spots around areas were searched; the attacks were priced but never
            // avoided (concern from the 0.3.20-test7 play test).
            bool provokes = plan.Risk != null && plan.Risk.Attacks > 0 && plan.Risk.Cost >= AttackDetourCost;
            // ★ v0.3.28 test 15 (author-approved): and when it ends where a swarm's round strikes the unit - a spot on another
            // side of the target may be clear of the swarm's space (the target is then still in reach).
            string directSwarm = ctx.NoMovementLeft ? null : StruckBySwarm(ctx, direct);
            // ★ v0.5.80 review: healing-potion handoffs search for an unexposed side when the straight approach is threatened.
            bool exposedDirect = avoidExposure && ((plan.Risk?.Exposed ?? false) || ctx.Enemies.Any(e => Threatens(e, unit, direct)));
            // ★ v0.3.29 test 4 (author-approved, body blocking): real time, and when another body takes the spot the straight
            // approach ends on - a companion standing there, one walking there, an enemy beside the target - a free side of
            // the target instead. The game's real-time walk would push against that body (TacticalEngine.Spots.cs).
            // ★ S2 (docs/TACTICAL_AI.md §163): turn-based too. The game's turn-based path search ends on the free cell nearest
            // the target; with the near side crowded that cell is out of reach and no other side is tried, so the approach
            // was refused before issue ("path ends out of reach (0.5m short)") and the turn was lost. A free cell in reach
            // on another side is walked to first, as in real time. Turn-based a spot is also taken when an ally holds its
            // cell (the game's own rule: a walk cannot end there).
            bool realTime = CombatMemory.IsRealTime;
            bool claims = SpotRules.Applies(range, ctx.NoMovementLeft);
            var takenBy = claims ? TakenAt(ctx, direct, target) : null;
            string takenNote = takenBy.HasValue ? TakerNote(takenBy.Value)
                             : claims && !realTime && !CellFreeAt(direct) ? "an ally holds the cell it would stand on" : null;
            if ((plan.Risk?.Area == null && !provokes && directSwarm == null && takenNote == null && !exposedDirect) || ctx.NoMovementLeft)
                return plan;
            string directArea = plan.Risk?.Area;
            int directAttacks = plan.Risk?.Attacks ?? 0;
            // Only the spot is in question: the nearest free sides are priced, a few at most (SpotRules.PricedSpots).
            bool onlyTaken = takenNote != null && directArea == null && directSwarm == null && !provokes && !exposedDirect;
            // ★ v0.5.80 review2: searched only for an unexposed side. A spot still exposed is not a detour (the walk goes
            // straight to the ally, Detours false), so only an unexposed spot may replace the straight one - otherwise the
            // hand-over would be priced and judged at a spot it never walks to.
            bool exposureOnly = exposedDirect && directArea == null && directSwarm == null && !provokes && takenNote == null;
            // Real time reads other bodies' claims on every spot; turn-based only while it looks for a free side.
            bool spotClaims = realTime ? claims : takenNote != null;
            if (takenNote != null) s_FreeSideSearches++;
            long searchStart = System.Diagnostics.Stopwatch.GetTimestamp();
            s_SpotSearches++;
            try
            {
                // ★ v0.3.18 (review): a spot around the area must be cheaper than walking straight through it (a mild
                // area against several attacks of opportunity on the way around).
                // ★ v0.3.28 test 15: against a spot clear of a swarm, the straight approach also costs what being struck there
                // costs - its walk price counts only a rise over where the unit stands, nothing when it is struck there too.
                float best = Math.Max(plan.Risk?.Cost ?? 0f, directSwarm != null ? SwarmStayPrice(ctx, direct) : 0f) +
                             0.05f * Vector3.Distance(unit.Position, direct);
                // ★ v0.3.29 test 4: a taken spot cannot be stood on: any free side beats it, at its own price.
                if (takenNote != null) best = float.MaxValue;
                bool bestUnexposed = !exposedDirect;
                int priced = 0;
                float body = unit.Corpulence;
                int far = 0, taken = 0, inArea = 0, inSwarm = 0, unwalkable = 0, noCloser = 0, dearer = 0, noCell = 0;
                Vector3 eye = unit.EyePosition - unit.Position;
                var others = spotClaims ? null : ctx.Allies.Concat(ctx.Enemies).Where(u => u != unit && u != target).ToList();
                // Attacks only: one ring of spots in reach of the target (16) - efficient, and the spots that matter.
                var rings = new List<float> { Math.Max(0.6f, range * 0.85f) };
                if (directArea != null || directSwarm != null) rings.Add(Math.Max(0.6f, range * 0.6f));
                if (orNearby && directArea != null) rings.AddRange(new[] { range + 1.5f, range + 3f });
                float distanceNow = Vector3.Distance(unit.Position, target.Position);
                foreach (float ring in rings)
                {
                    // ★ v0.3.18 (test2): a spot out of reach is only worth walking to if it is nearer the enemy than the unit
                    // already is. Seelah, a full turn left, stepped 1 m to another spot by the Grease each turn, no
                    // nearer than before (0.3.18-test2 turn-based log, R4-R5), and the turn ended there.
                    if (ring > range && distanceNow <= ring + 0.75f) { noCloser++; continue; }
                    var spots = RingSpots(target.Position, ring, unit.Position, nearestFirst: onlyTaken);
                    // ★ S2: turn-based, a free side in reach is a grid cell: its centre, free by the game's rule, with the
                    // target in reach and in sight from there by the game's test.
                    bool cellSpots = !realTime && takenNote != null && ring <= range;
                    foreach (var ringPoint in spots)
                    {
                        var point = ringPoint;
                        if (cellSpots && !CellSpot(target, range, eye, ref point)) { noCell++; continue; }
                        float walk = Vector3.Distance(unit.Position, point);
                        // ★ v0.3.18: an advance (no action follows) may aim beyond this turn's movement: the unit walks
                        // towards the spot, on a path checked to stay out of the area, and goes on next turn.
                        if (walk > ctx.MoveRange * 0.95f && !(orNearby && ctx.HasMove)) { far++; continue; }
                        // ★ v0.3.29 test 4: in real time a walking companion takes the spot its walk ends on, not the one it
                        // is passing (TakenAt); turn-based, everyone else stands still.
                        if (spotClaims ? TakenAt(ctx, point, target) != null
                                       : others.Any(u => Vector3.Distance(u.Position, point) < (u.Corpulence + body) * 0.9f)) { taken++; continue; }
                        if (onlyTaken && priced >= SpotRules.PricedSpots) { dearer++; continue; }
                        if (AoeDangerAnalyzer.EnteringDanger(unit, unit.Position, point, out _) > 0f) { inArea++; continue; }
                        bool grazedArea = directArea != null &&
                            AoeDangerAnalyzer.EnteringDanger(unit, unit.Position, point, SpotRules.DetourAreaMargin, out _) > 0f;
                        if (!AoeDangerAnalyzer.IsPositionValid(unit.Position, point)) { unwalkable++; continue; }
                        priced++;
                        var risk = MoveRisk(ctx, point, alwaysExposure);
                        if (risk?.Area != null) { inArea++; continue; }
                        if (directSwarm != null && StruckBySwarm(ctx, point) != null) { inSwarm++; continue; }
                        bool spotExposed = avoidExposure && ((risk?.Exposed ?? false) || ctx.Enemies.Any(e => Threatens(e, unit, point)));
                        if (avoidExposure && (bestUnexposed || exposureOnly) && spotExposed) { dearer++; continue; }
                        // Cheapest by risk; a shorter walk breaks ties, and detours keeping clear lateral margin beat area-grazing spots.
                        float cost = SpotRules.DetourCost(risk?.Cost ?? 0f, walk, grazedArea);
                        if (!(avoidExposure && !bestUnexposed && !spotExposed) && cost >= best) { dearer++; continue; }
                        best = cost;
                        if (avoidExposure && !spotExposed) bestUnexposed = true;
                        plan = new Approach
                        {
                            Point = point, Risk = risk, Around = directArea, AroundSwarm = directSwarm,
                            // ★ v0.3.29 test 4: the attacks it saves only when they were why the search ran (they were then).
                            AttacksBefore = directArea == null && directSwarm == null && provokes ? directAttacks : 0,
                            Beside = takenNote,
                            ExposureDetour = exposureOnly,
                            Arrival = cellSpots ? SpotRules.CellArrival : ring < range ? Mathf.Clamp(range - ring, 0.1f, 0.3f) : 0.3f
                        };
                    }
                    if (plan.Detours) break;
                }
                // ★ v0.3.29 test 4: the straight spot is taken and no side of the target is free.
                if (takenNote != null && plan.Beside == null)
                {
                    s_NoFreeSide++;
                    string why = $"{takenNote}; {taken} of the other spots taken, {far} beyond this move, " +
                                 $"{inArea} in areas, {unwalkable} not walkable" + (dearer > 0 ? $", {dearer} not priced" : "");
                    // ★ S2: turn-based keeps the straight approach on offer (the game's path search may still end on a free
                    // cell in reach that the ring did not sample); real time has no such search and drops the walk.
                    if (realTime) plan.NoFreeSide = why;
                    else plan.Crowded = why + $", {noCell} with no free cell in reach and sight";
                }
                if (plan.Around == null && plan.AroundSwarm == null && (directArea != null || directSwarm != null))
                    plan.NoSpot = $"{inArea} in or through an area, " + (directSwarm != null ? $"{inSwarm} in {directSwarm}'s swarm, " : "") +
                                  $"{far} beyond this turn's move, {taken} taken, {unwalkable} not walkable" +
                                  (dearer > 0 ? $", {dearer} dearer than through it" : "") +
                                  (noCloser > 0 ? $", {noCloser} ring(s) no nearer than now" : "");
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Tactics] approach around an area for {unit.CharacterName}: {ex.Message}");
            }
            s_SpotSearchTicks += System.Diagnostics.Stopwatch.GetTimestamp() - searchStart;
            ctx.Approaches[key] = plan;
            // ★ v0.8.0 review2: no lane block is noted here. Every approach planned, also one never chosen or one a detour
            // got round, noted its area: in the review1 log each in-combat dismissal read 5-8 "blocked" allies and scored
            // the capped bonus. Blocks are now noted when the decision was defeated by the area (NoteConfirmedLaneBlocks).
            return plan;
        }

        // ★ coverage7 follow-ups: approach-planning counters for the slow-decision row (reset per decision).
        private static int s_ApproachHits, s_ApproachMisses, s_SpotSearches;
        private static long s_ApproachTicks, s_SpotSearchTicks;

        private static string ApproachNote()
        {
            if (s_ApproachMisses == 0) return "";
            double f = 1000d / System.Diagnostics.Stopwatch.Frequency;
            return $"; approaches planned {s_ApproachMisses} ({s_ApproachTicks * f:F1} ms, {s_ApproachHits} reused), " +
                   $"spot searches {s_SpotSearches} ({s_SpotSearchTicks * f:F1} ms)";
        }

        /// <summary>★ v0.3.9: what keeping an ally in the fight is worth: its damage-equivalent output for up to 3 rounds.</summary>
        /// <remarks>★ v0.3.11: a summon is temporary and replaceable: half (the summoned Cambion's heal outscored Camellia's own).
        /// ★ v0.3.18: the formula is ValueModel.AllyWorth.</remarks>
        private static float AllyWorth(TacticalContext ctx, UnitEntityData ally) =>
            ValueModel.AllyWorth(Level(ally), RoundsInFight(ctx.ExpectedRounds, ally), IsSummon(ally));

        /// <summary>★ v1.0.3 review6: what an area's <paramref name="damage"/> to a standing ally costs (BurstRules.AllyCost).</summary>
        internal static float AllyFireCost(UnitEntityData ally, float damage, float expectedRounds) =>
            BurstRules.AllyCost(damage, ally.HPLeft, ValueModel.AllyWorth(Level(ally), RoundsInFight(expectedRounds, ally), IsSummon(ally)),
                                CombatMath.HpBeforeDown(ally));

        /// <summary>
        /// ★ v0.3.27 (0.3.26 log): the rounds of this fight the ally can still fight - a summon only until it vanishes (the
        /// game's SummonedUnitBuff, added by RuleSummonUnit with the summon's duration). Camellia spent Cure Light Wounds on
        /// Orvath's summoned demon twice, valued for the whole fight.
        /// </summary>
        private static float RoundsInFight(TacticalContext ctx, UnitEntityData ally) => RoundsInFight(ctx.ExpectedRounds, ally);

        private static float RoundsInFight(float expectedRounds, UnitEntityData ally)
        {
            if (!IsSummon(ally)) return expectedRounds;
            try
            {
                var buff = ally.Buffs.GetBuff(Game.Instance.BlueprintRoot.SystemMechanics.SummonedUnitBuff);
                if (buff == null || buff.IsPermanent) return expectedRounds;
                return Math.Min(expectedRounds, (float)buff.TimeLeft.TotalSeconds / 6f);
            }
            catch { return expectedRounds; }
        }

        private static int Level(UnitEntityData unit) => Math.Max(1, unit.Descriptor?.Progression?.CharacterLevel ?? 1);

        private static bool UsesRangedWeapon(UnitEntityData unit)
        {
            try { return unit.Body?.PrimaryHand?.MaybeWeapon?.Blueprint?.IsRanged ?? false; } catch { return false; }
        }

        /// <summary>★ v0.3.18 (review): a creature <paramref name="summoner"/> summoned is still in the fight.</summary>
        private static bool HasLivingSummon(TacticalContext ctx, UnitEntityData summoner)
        {
            if (ctx != null && ReferenceEquals(summoner, ctx.Unit))
            {
                EnsureSummonStats(ctx);
                return ctx.OwnHasLivingSummon;
            }
            try
            {
                return ctx.Allies.Any(a => a != summoner &&
                                           a.Get<Kingmaker.UnitLogic.Parts.UnitPartSummonedMonster>()?.Summoner == summoner);
            }
            catch { return true; }
        }

        /// <summary>★ v0.3.23 (build5 review): the creatures <paramref name="summoner"/> summoned that still fight.</summary>
        private static int LivingSummons(TacticalContext ctx, UnitEntityData summoner)
        {
            if (ctx != null && ReferenceEquals(summoner, ctx.Unit))
            {
                EnsureSummonStats(ctx);
                return ctx.OwnLivingSummons;
            }
            try
            {
                return ctx.Allies.Count(a => a != summoner && !a.Descriptor.State.IsDead &&
                                             a.Get<Kingmaker.UnitLogic.Parts.UnitPartSummonedMonster>()?.Summoner == summoner);
            }
            catch { return 0; }
        }

        private static bool IsSummon(UnitEntityData unit)
        {
            try { return unit.Get<Kingmaker.UnitLogic.Parts.UnitPartSummonedMonster>() != null; } catch { return false; }
        }

        /// <summary>
        /// ★ v0.5.50 review: the unit's own spell slots and uses per day end with it - a summoned creature, dismissed when its
        /// time runs out and never resting. The easy-fight restraint on limited uses (ValueModel.LimitedUseDiscount) keeps
        /// them for later fights; a summon has none.
        /// </summary>
        internal static bool ResourcesEndWithUnit(UnitEntityData unit) => unit != null && IsSummon(unit);

        /// <summary>★ v0.3.11: goes unconscious at 0 HP instead of dying: a party member or pet, not a summon.</summary>
        private static bool IsRevivable(UnitEntityData unit)
        {
            try
            {
                return !IsSummon(unit) && (Game.Instance?.Player?.PartyAndPets?.Contains(unit) ?? false);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Damage dealt to an enemy, capped at its HP, plus the value of removing it from the fight.
        /// ★ v0.3.18 (B5): the removal by the chance to kill (ValueModel.DamageValue), from <paramref name="landChance"/>,
        /// the chance the damage lands at all (an attack hits, the target fails its save; 0: no kill counted); the
        /// expected damage over it is the damage when it lands.
        /// </summary>
        /// ★ v0.3.21 (gaps): against a regenerating enemy whose regeneration runs, a kill is only a knock-down unless
        /// <paramref name="endsRegeneration"/> (ValueModel.RegeneratingKill).
        private static float DamageValue(UnitEntityData enemy, float expectedDamage, float landChance, bool endsRegeneration = false,
                                         float laterDamage = 0f, float onHitUtility = 0f)
        {
            // ★ damage over time (docs/PERIODIC_DAMAGE.md): later ticks count for HP and progress, capped at the HP left; the
            // chance to kill now stays with the immediate damage. Without them the value is unchanged.
            if (expectedDamage <= 0f && !(laterDamage > 0f) && !(onHitUtility > 0f)) return 0f;
            float hp = Math.Max(1, enemy.HPLeft);
            float kill = landChance > 0f && expectedDamage > 0f ? ValueModel.KillChance(landChance, expectedDamage / landChance, hp) : 0f;
            kill = ValueModel.RegeneratingKill(kill, RegenerationRuns(enemy), endsRegeneration);
            float raw = ValueModel.DamageWithConsequences(expectedDamage + Math.Max(0f, laterDamage), hp,
                CombatMath.TargetWorth(enemy), kill, onHitUtility, s_ProgressShare);
            // ★ v0.5.0 roadmap (Batch 7B): incremental terminal-harm valuation for enemies carrying active DeathActions
            // (docs/DEATH_TRIGGER_SAFETY_PROPOSAL.md). Nonlethal chip (kill == 0) incurs zero blast penalty.
            float deathPenalty = ComputeDeathTriggerPenalty(enemy, kill);
            return DeathTriggerRules.ApplyTerminalHarm(raw, deathPenalty);
        }

        /// <summary>★ v0.3.21 (gaps): its regeneration keeps it alive now (not stopped this round by fire, acid...).</summary>
        private static bool RegenerationRuns(UnitEntityData enemy)
        {
            try { return enemy.Descriptor.State.IsRegenerating && CombatMath.Regenerates(enemy); }
            catch { return false; }
        }

        /// <summary>★ v0.3.18: a weapon attack estimate's damage value (<paramref name="factor"/>: a bonus on the damage, Charge).</summary>
        /// <remarks>★ v0.3.28 test 14: and what its hits carry beyond their damage (a poisoned or draining weapon:
        /// CombatMath.OnHitHp), for the hits it is expected to land.</remarks>
        /// <remarks>★ G1: and the grapple a hit of it may start (Grabber and its kin, <see cref="GrappleHold"/>): the attacks
        /// after it are already cut from the estimate, its hold is valued here.</remarks>
        /// <remarks>★ v0.9.0 M4.2: and what its misses deal (Destructive Shockwave: CombatMath.OnMissHp), as damage that
        /// lands later in the routine - it counts for hit points and progress, not for the kill chance of the hits.</remarks>
        private static float DamageValue(UnitEntityData enemy, WeaponAttackEstimate est, float factor = 1f) =>
            est == null ? 0f : DamageValue(enemy, est.ExpectedDamage * factor,
                                           est.AnyHitChance, est.EndsRegeneration, laterDamage: CombatMath.OnMissHp(est, enemy),
                                           onHitUtility: CombatMath.OnHitHp(est, enemy)) +
                               GrappleHold(enemy, est) + GunExtras(enemy, est, factor);

        /// <summary>★ G1: the control horizon of this decision (min(expected rounds, 3), as for control effects).</summary>
        private static float s_GrappleHorizon = 3f;

        /// <summary>
        /// ★ G1 (docs/TACTICAL_AI.md §170): what the grapple a hit of <paramref name="est"/> may start is worth: its chance
        /// times the hold's value (ValueModel.GrappleHoldValue). The victim's side is its control worth, held then pinned
        /// at the shared soft and hard control shares (x0.4 when it is already disabled, as for control); the holder's side
        /// is its worth per round at the hard share, as an ally caught by our own control is priced, less the free natural
        /// attack each maintained round. Negative when the hold costs the holder more than the victim loses.
        /// </summary>
        private static float GrappleHold(UnitEntityData enemy, WeaponAttackEstimate est)
        {
            if (est == null || est.GrappleChance <= 0f || est.Grapple == null || est.Attacker == null) return 0f;
            float persist = ValueModel.GrapplePersists(est.Grapple.Maintain, est.Grapple.BreakFree);
            float victim = CombatMath.ControlWorth(enemy) * (CombatMath.IsDisabled(enemy) ? 0.4f : 1f);
            float holder = ValueModel.PerRound(Level(est.Attacker));
            // ★ G2: a holder that can let go keeps the hold only while it pays (GrappleReleaseValue lets go by the same test).
            bool release = CanReleaseGrapple(est.Attacker);
            float hold = ValueModel.GrappleHoldValue(persist, s_GrappleHorizon, victim, holder, est.GrappleFreeDamage,
                ControlShare(ControlStrength.Soft, false, false), ControlShare(ControlStrength.Hard, false, false), release);
            float value = est.GrappleChance * hold;
            AbilityDiscovery.ReportOnce($"grapple|{CombatMemory.Fight}|{est.Attacker.UniqueId}|{enemy.UniqueId}|{est.Attacks}",
                () => $"[Grapple] {est.Attacker.CharacterName} -> {enemy.CharacterName}: a hit grapples {est.GrappleChance:P0} " +
                      $"({est.Attacks} attack(s), {est.ExpectedAttacks:F1} expected before the grapple stops the routine); hold " +
                      $"{hold:+0.0;-0.0} if it starts = {value:+0.0;-0.0} (lasts {persist:P0}/round: maintain {est.Grapple.Maintain:P0}, " +
                      $"escape {est.Grapple.BreakFree:P0}; victim {victim:F1}, holder {holder:F1} per round, free natural hit " +
                      $"{est.GrappleFreeDamage:F1}, {ValueModel.GrappleHeldRounds(persist, s_GrappleHorizon):F2} pinned rounds in " +
                      $"{s_GrappleHorizon:F1}{(release ? "; lets go when a round stops paying" : "")}); first per fight and pair");
            return value;
        }

        private static readonly Dictionary<UnitEntityData, KeyValuePair<int, AbilityData>> ReleaseAbilities =
            new Dictionary<UnitEntityData, KeyValuePair<int, AbilityData>>();

        /// <summary>★ G2: the unit's own Release Grapple (AbilityProfile.ReleasesGrapple), unless a list blocks it; once a frame.</summary>
        private static AbilityData ReleaseAbility(UnitEntityData unit)
        {
            if (unit == null) return null;
            int frame = Time.frameCount;
            if (ReleaseAbilities.TryGetValue(unit, out var known) && known.Key == frame) return known.Value;
            AbilityData found = null;
            try
            {
                foreach (var fact in unit.Abilities.Enumerable)
                {
                    var data = fact?.Data;
                    if (data?.Blueprint == null || !(AbilityProfile.Get(data.Blueprint)?.ReleasesGrapple ?? false)) continue;
                    if (UserAbilityPolicy.Blocks(unit, data)) continue;
                    found = data;
                    break;
                }
            }
            catch (Exception ex) { Main.Verbose($"[Grapple] {unit.CharacterName}: release ability unreadable: {ex.Message}"); }
            if (ReleaseAbilities.Count > 64) ReleaseAbilities.Clear();
            ReleaseAbilities[unit] = new KeyValuePair<int, AbilityData>(frame, found);
            return found;
        }

        internal static bool CanReleaseGrapple(UnitEntityData unit) => ReleaseAbility(unit) != null;

        /// <summary>
        /// ★ G2: Release Grapple's worth now: the hold it ends, priced as the grab was (GrappleHold), from the hold as the
        /// game keeps it (CombatMath.ReadHold). Keeping is worth the victim's next turn held or pinned plus each later round
        /// while it pays, less the holder's own turn (ValueModel.GrappleKeepValue); letting go is worth that loss when it
        /// is clearly negative. Zero otherwise ("not useful now", no fallback): a hold that pays stays.
        /// </summary>
        private static float GrappleReleaseValue(TacticalContext ctx, out string why)
        {
            var unit = ctx.Unit;
            var held = CombatMath.ReadHold(unit);
            var rawVictim = CombatMath.GrappleVictim(unit);
            if (rawVictim != null)
            {
                bool victimIsEnemy = unit.IsEnemy(rawVictim);
                bool victimIsTurned = victimIsEnemy && IsTurnedAlly(rawVictim);
                if (!victimIsEnemy || victimIsTurned)
                {
                    float holderWorth = ValueModel.PerRound(Level(unit));
                    float victimWorth = ValueModel.PerRound(Level(rawVictim));
                    float freeDmg = held?.FreeDamage ?? 0f;
                    bool damaging = freeDmg > 0f || CombatMath.HasDamagingGrappleHold(unit);
                    float forced = TurnedAllyRules.NonEnemyGrappleReleaseValue(
                        victimIsEnemy, victimIsTurned, damaging, holderWorth, victimWorth, freeDmg, out string forcedWhy);
                    if (forced > 0f)
                    {
                        why = forcedWhy;
                        AbilityDiscovery.ReportOnce(
                            $"grapplekeep|{CombatMemory.Fight}|{unit.UniqueId}|{rawVictim.UniqueId}|2",
                            () => $"[Grapple] {unit.CharacterName}: release offer {forced:F1}: {forcedWhy} ({rawVictim.CharacterName})");
                        return forced;
                    }
                }
            }
            if (held == null) { why = "holds nothing it reads"; return 0f; }
            var victim = held.Victim;
            float persist = ValueModel.GrapplePersists(held.Maintain, held.BreakFree);
            float worth = CombatMath.ControlWorth(victim) * (CombatMath.IsDisabled(victim) && !held.Pinned ? 0.4f : 1f);
            float holder = ValueModel.PerRound(Level(unit));
            float pinnedShare = ControlShare(ControlStrength.Hard, false, false);
            float nowShare = held.Pinned ? pinnedShare : ControlShare(ControlStrength.Soft, false, false);
            // ★ v0.3.70 release review: letting go gives the holder its turn back only if it has one to use: the standard or
            // move action the grab's attack spent (the game's own HasStandardAction / HasMoveAction, which read what is used,
            // not the grapple's restriction). Until then the hold costs it nothing and the victim's held turn still comes.
            bool turnNow = ctx.HasStandard || ctx.HasMove;
            float keep = ValueModel.GrappleKeepValue(persist, s_GrappleHorizon, worth, holder, held.FreeDamage, nowShare, pinnedShare, turnNow);
            // ★ v0.3.70 release review (author request, the known G1 limit): a hold keeps its holder where it stands - it
            // cannot move while it holds. Badly hurt, with a move to make, letting go lets it withdraw: keeping costs that
            // withdrawal's worth, priced as the withdraw option is (WithdrawWorth). Wenduag kept Rustclaw at "keep +28.5"
            // while it clawed her down. A healthy holder, or one with nowhere safer to go, is priced as before.
            // Turn-based it needs its move action; in real time walking is free once the hold's CantMove is gone (the
            // context reads CanMove there, false while it holds, so the withdrawal's walk is the usual round of it).
            float stuck = 0f;
            bool realTime = CombatMemory.IsRealTime;
            if ((realTime || ctx.HasMove) && BadlyHurt(ctx) && CombatMath.WalksOnRelease(unit))
                stuck = Math.Max(0f, WithdrawWorth(ctx, out _, out _, out _, realTime ? unit.CurrentSpeedMps * 6f : ctx.MoveRange));
            keep = ValueModel.GrappleKeepWhileStuck(keep, stuck);
            float net = ValueModel.GrappleRoundNet(worth, holder, held.FreeDamage, pinnedShare);
            string detail = $"{victim.CharacterName} {(held.Pinned ? "pinned" : "held")}, keep {keep:+0.0;-0.0} (victim {worth:F1}, holder " +
                            $"{holder:F1} per round{(turnNow ? "" : ", no action to regain this round")}" +
                            $"{(stuck > 0f ? $", held where a withdrawal is worth {stuck:F1}" : "")}, free natural hit {held.FreeDamage:F1}, " +
                            $"a later round {net:+0.0;-0.0}, lasts {persist:P0}/round)";
            float release = ValueModel.GrappleReleaseValue(keep, out why);
            AbilityDiscovery.ReportOnce($"grapplekeep|{CombatMemory.Fight}|{unit.UniqueId}|{victim.UniqueId}|{(keep < -0.5f ? 1 : 0)}",
                () => $"[Grapple] {unit.CharacterName}: {(release > 0f ? $"release offer {release:F1}:" : "keeping the hold is preferred:")} {detail}");
            if (release == 0f) why += ": " + detail;
            return release;
        }

        private static float RoleWeight(TacticalContext ctx, RoleCategory category) =>
            RoleRules.Weight(ctx.Settings.Role, category);

        private static bool PrefersBackline(TacticalContext ctx) =>
            RoleRules.PrefersBackline(ctx.Settings.Role, ctx.Settings.RangePreference,
                ctx.HasRangedWeapon, ctx.HasMeleeOrShield, PureMagePolicy.IsActive(ctx.Settings));

        internal static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            a.y = 0f;
            b.y = 0f;
            return Vector3.Distance(a, b);
        }

        internal static bool InRangeNow(UnitEntityData unit, Vector3 point, float radius, bool needLos)
        {
            return UnitCommand.IsUnitCloseEnough(point, unit.Position, unit.EyePosition, radius, needLos, 0f);
        }

        /// <summary>
        /// ★ v0.3.20: the nearest spot within this move's reach from which <paramref name="enemy"/> is within
        /// <paramref name="reach"/> and in sight (UnitCommand.IsUnitCloseEnough, the game's test), free, walkable and outside
        /// harmful areas; null when there is none.
        /// </summary>
        private static Vector3? FindSightSpot(TacticalContext ctx, UnitEntityData enemy, float reach)
        {
            var unit = ctx.Unit;
            try
            {
                Vector3 eye = unit.EyePosition - unit.Position;
                float body = unit.Corpulence;
                var others = ctx.Allies.Concat(ctx.Enemies).Where(u => u != unit).ToList();
                float maxWalk = Math.Max(1.5f, ctx.MoveRange);
                foreach (float ring in new[] { 1.5f, 3f, 4.5f, 6f, 9f })
                {
                    if (ring > maxWalk) break;
                    Vector3? best = null;
                    float bestDistance = float.MaxValue;
                    for (int i = 0; i < 16; i++)
                    {
                        float angle = i * 22.5f * Mathf.Deg2Rad;
                        var point = unit.Position + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * ring;
                        if (!UnitCommand.IsUnitCloseEnough(enemy.Position, point, point + eye, reach, true, 0f)) continue;
                        if (others.Any(u => Vector3.Distance(u.Position, point) < (u.Corpulence + body) * 0.9f)) continue;
                        if (AoeDangerAnalyzer.EnteringDanger(unit, unit.Position, point, out _) > 0f) continue;
                        if (!AoeDangerAnalyzer.IsPositionValid(unit.Position, point)) continue;
                        // Of one ring, the spot nearest the enemy: the line of sight is likelier to hold as both move.
                        float distance = Vector3.Distance(point, enemy.Position);
                        if (distance < bestDistance)
                        {
                            bestDistance = distance;
                            best = point;
                        }
                    }
                    if (best.HasValue) return best;
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Tactics] sight spot {unit.CharacterName}->{enemy.CharacterName}: {ex.Message}");
            }
            return null;
        }

        private static Vector3? CachedSightSpot(TacticalContext ctx, UnitEntityData target, float range)
        {
            string key = $"{target.UniqueId}|{range:F1}";
            if (ctx.SightSpots.TryGetValue(key, out var cached)) return cached;
            var spot = FindSightSpot(ctx, target, range) ?? FindFarSightSpot(ctx, target, range);
            ctx.SightSpots[key] = spot;
            return spot;
        }

        /// <summary>
        /// ★ v0.7.0 playtest review: plans an approach for an ability that failed native InRangeNow/NeedLoS.
        /// When the unit is already within horizontal cast range, needs LoS, and the straight approach ends within
        /// MoveFirst arrival tolerance of the caster's feet, substitutes a cached clear-sight spot from FindSightSpot
        /// (or returns null when none exists) instead of emitting a 0.0 m walk.
        /// </summary>
        private static Approach ResolveAbilityApproach(TacticalContext ctx, UnitEntityData target, Vector3 aimAt,
                                                       float castRange, bool needLos, Approach approach)
        {
            if (approach == null) return null;
            float moveDist = HorizontalDistance(ctx.Unit.Position, approach.Point);
            float horizDist = HorizontalDistance(ctx.Unit.Position, aimAt);
            if (!ClearSightStepRules.NeedsAbilitySightSpot(false, needLos, horizDist, castRange, moveDist, approach.Arrival))
                return needLos ? WithSight(ctx, target, aimAt, castRange, approach) : approach;

            if (ctx.NoMovementLeft) return null;
            var spot = CachedSightSpot(ctx, target, castRange);
            if (!spot.HasValue) return null;
            float spotDist = HorizontalDistance(ctx.Unit.Position, spot.Value);
            if (!ClearSightStepRules.IsEffectiveMoveFirst(spotDist, ClearSightStepRules.TightMoveFirstArrival))
                return null;
            if ((aimAt - target.Position).sqrMagnitude > 1e-4f)
            {
                Vector3 eye = ctx.Unit.EyePosition - ctx.Unit.Position;
                if (!UnitCommand.IsUnitCloseEnough(aimAt, spot.Value, spot.Value + eye, castRange, true, 0f))
                    return null;
            }
            return new Approach
            {
                Point = spot.Value,
                Risk = MoveRisk(ctx, spot.Value, alwaysExposure: true),
                SightDetour = true,
                Arrival = ClearSightStepRules.TightMoveFirstArrival
            };
        }

        /// <summary>
        /// ★ v1.0.6 review2 (review1 log, real-time fight 6): real time, a straight approach that ends without sight of the
        /// target. The game keeps walking until the target is seen, however long that takes, while the walk was priced to the
        /// range's edge: Orvath's Spiked Pit on a Vermlek 15.8 m away (range 16.2 m) counted no walk at all, beat a Boneshatter
        /// he could cast at once, and he walked 14.7 m in 13 s until the fight was over. A spot with sight within this move is
        /// walked to first and priced as such; without one the approach stays, priced as a walk to the target.
        /// Turn-based is unchanged: the dispatcher refuses a path that ends without sight.
        /// </summary>
        private static Approach WithSight(TacticalContext ctx, UnitEntityData target, Vector3 aimAt, float range, Approach approach)
        {
            if (!CombatMemory.IsRealTime || approach == null || approach.Detours || ctx.NoMovementLeft) return approach;
            Vector3 eye = ctx.Unit.EyePosition - ctx.Unit.Position;
            if (UnitCommand.IsUnitCloseEnough(aimAt, approach.Point, approach.Point + eye, range, true, 0f)) return approach;
            // Out of reach there for another reason than sight (a ledge): the game's own walk decides, as before.
            if (!UnitCommand.IsUnitCloseEnough(aimAt, approach.Point, approach.Point + eye, range, false, 0f)) return approach;
            var spot = (aimAt - target.Position).sqrMagnitude > 1e-4f ? null : CachedSightSpot(ctx, target, range);
            if (spot.HasValue && ClearSightStepRules.IsEffectiveMoveFirst(
                    HorizontalDistance(ctx.Unit.Position, spot.Value), ClearSightStepRules.TightMoveFirstArrival))
                return new Approach
                {
                    Point = spot.Value, Risk = MoveRisk(ctx, spot.Value, alwaysExposure: true),
                    SightDetour = true, Arrival = ClearSightStepRules.TightMoveFirstArrival
                };
            // Its own copy: the straight approach is shared by every ability of this range (ctx.Approaches).
            return new Approach { Point = approach.Point, Risk = approach.Risk, Arrival = approach.Arrival, NoSpot = approach.NoSpot,
                                  NoFreeSide = approach.NoFreeSide, Crowded = approach.Crowded, Blind = true };
        }

        /// <summary>★ v1.0.6 review2: where the walk to act on <paramref name="target"/> is priced to (<see cref="Approach.Blind"/>).</summary>
        private static Vector3 WalkEndFor(Approach approach, UnitEntityData target) => approach.Blind ? target.Position : approach.Point;

        /// <summary>
        /// ★ v0.3.19 (test7): a point on the way towards <paramref name="enemy"/>, at most <paramref name="maxStep"/> away,
        /// from which it is within <paramref name="reach"/> and in sight (UnitCommand.IsUnitCloseEnough, the game's test).
        /// </summary>
        private static bool StepGivesReach(UnitEntityData unit, UnitEntityData enemy, float reach, float maxStep)
        {
            try
            {
                Vector3 dir = enemy.Position - unit.Position;
                dir.y = 0f;
                if (dir.sqrMagnitude < 1e-4f) return true;
                dir.Normalize();
                Vector3 eye = unit.EyePosition - unit.Position;
                foreach (float d in new[] { maxStep * 0.4f, maxStep * 0.7f, maxStep })
                {
                    var at = unit.Position + dir * d;
                    if (UnitCommand.IsUnitCloseEnough(enemy.Position, at, at + eye, reach, true, 0f)) return true;
                }
                return false;
            }
            catch
            {
                return true;   // the dispatcher still refuses a longer path
            }
        }

        /// <summary>
        /// ★ v0.5.0 roadmap (Batch 7C): bounded (&lt;= 7 lateral angles, 8 total spots including StepGivesReach) local
        /// clear-sight sidestep when the unit is already within weapon reach of <paramref name="enemy"/> yet blocked
        /// by cover (!inReach). Uses native IsUnitCloseEnough(needLos: true), body clearance, TB cell occupancy,
        /// navmesh walkability, and harmful-area avoidance.
        /// </summary>
        private static Vector3? FindLocalSightStep(TacticalContext ctx, UnitEntityData enemy, float reach, float stepRadius)
        {
            var unit = ctx.Unit;
            try
            {
                Vector3 dir = enemy.Position - unit.Position;
                dir.y = 0f;
                if (dir.sqrMagnitude < 1e-4f) return null;
                dir.Normalize();

                Vector3 eye = unit.EyePosition - unit.Position;
                float body = unit.Corpulence;
                bool realTime = CombatMemory.IsRealTime;
                Vector3? best = null;
                float bestCost = float.MaxValue;
                float bestDist = float.MaxValue;

                var angles = ClearSightStepRules.LateralAnglesDeg;
                for (int i = 0; i < angles.Length; i++)
                {
                    ClearSightStepRules.ComputeStepOffset(dir.x, dir.z, angles[i], stepRadius, out float dx, out float dz);
                    var spot = new Vector3(unit.Position.x + dx, unit.Position.y, unit.Position.z + dz);
                    if (!UnitCommand.IsUnitCloseEnough(enemy.Position, spot, spot + eye, reach, true, 0f)) continue;
                    if (!realTime && !CellFreeAt(spot)) continue;
                    if (BodyBlocksSpot(ctx, unit, body, spot)) continue;
                    if (AoeDangerAnalyzer.EnteringDanger(unit, unit.Position, spot, out _) > 0f) continue;
                    if (!AoeDangerAnalyzer.IsPositionValid(unit.Position, spot)) continue;

                    float riskCost = realTime ? (MoveRisk(ctx, spot)?.Cost ?? 0f) : 0f;
                    float enemyDist = Vector3.Distance(spot, enemy.Position);
                    if (riskCost < bestCost - 0.1f || (Math.Abs(riskCost - bestCost) <= 0.1f && enemyDist < bestDist))
                    {
                        bestCost = riskCost;
                        bestDist = enemyDist;
                        best = spot;
                    }
                }
                return best;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Tactics] local sight step {unit.CharacterName}->{enemy.CharacterName}: {ex.Message}");
                return null;
            }
        }

        private static bool BodyBlocksSpot(TacticalContext ctx, UnitEntityData self, float bodyRadius, Vector3 spot)
        {
            for (int i = 0; i < ctx.Allies.Count; i++)
            {
                var u = ctx.Allies[i];
                if (u == null || u == self) continue;
                if (Math.Abs(u.Position.y - spot.y) > SpotRules.SameFloor) continue;
                if (SpotRules.Takes(u.Position.x, u.Position.z, u.Corpulence, spot.x, spot.z, bodyRadius)) return true;
            }
            for (int i = 0; i < ctx.Enemies.Count; i++)
            {
                var u = ctx.Enemies[i];
                if (u == null || u == self) continue;
                if (Math.Abs(u.Position.y - spot.y) > SpotRules.SameFloor) continue;
                if (SpotRules.Takes(u.Position.x, u.Position.z, u.Corpulence, spot.x, spot.z, bodyRadius)) return true;
            }
            return false;
        }

        /// <summary>
        /// ★ v0.3.19 (test8): someone conscious in the party has a heal it can use now on an ally - a spell, class ability or
        /// belt item (scroll, wand). ★ v0.3.19 (test9): one that heals one of <paramref name="downed"/> (per target: Inflict
        /// Light Wounds heals only undead, AbilityProfile.AppliesTo), aimed at an ally or a burst that reaches allies
        /// (Channel Positive Energy is centred on the caster). Frame-cached: asked for every area candidate.
        /// </summary>
        private static bool PartyCanRevive(TacticalContext ctx, List<UnitEntityData> downed)
        {
            if (downed == null || downed.Count == 0) return false;
            string key = string.Join(",", downed.Select(d => d.UniqueId));
            int frame = Time.frameCount;
            int revision = UserAbilityPolicy.Revision;   // ★ user-ability-blacklist: a list edit changes the answer
            if (s_ReviveFrame == frame && s_ReviveRevision == revision && s_ReviveAnswers.TryGetValue(key, out bool known)) return known;
            if (s_ReviveFrame != frame || s_ReviveRevision != revision)
            {
                s_ReviveFrame = frame;
                s_ReviveRevision = revision;
                s_ReviveAnswers.Clear();
            }
            bool can = false;
            try
            {
                foreach (var ally in ctx.Allies)
                {
                    if (can) break;
                    if (ally == null || ally.HPLeft <= 0 || !ally.Descriptor.State.IsConscious) continue;
                    if (!HealsOthers(ally)) continue;   // ★ v1.0.3 review2: "Do not heal allies"
                    foreach (var ability in AbilityDiscovery.Gather(ally))
                    {
                        if (!ability.IsAvailable) continue;
                        // ★ user-ability-blacklist: a heal AI Control may not use for that ally rescues nobody.
                        if (UserAbilityPolicy.BlocksAiUse(ally, ability)) continue;
                        var p = AbilityProfile.Get(ability);
                        if (p == null || p.Heals.Count == 0) continue;
                        bool reachesAllies = ability.Blueprint.CanTargetFriends ||
                                             (p.IsAoE && p.AoETargets != Kingmaker.UnitLogic.Abilities.Components.TargetType.Enemy);
                        if (!reachesAllies) continue;
                        if (downed.Any(d => p.Heals.Any(h => p.AppliesTo(h, ability, d) != EffectApplies.No))) { can = true; break; }
                    }
                }
            }
            catch { can = true; }
            s_ReviveAnswers[key] = can;
            return can;
        }

        private static int s_ReviveFrame = -1;
        private static int s_ReviveRevision = -1;
        private static readonly Dictionary<string, bool> s_ReviveAnswers = new Dictionary<string, bool>();

        private static List<UnitEntityData> UnitsAround(List<UnitEntityData> units, Vector3 center, float radius)
        {
            return units.Where(u => Vector3.Distance(u.Position, center) <= radius + u.Corpulence).ToList();
        }

        /// <summary>★ v1.0.6: whom a burst or area centred there reaches: in the radius and in a clear line (BurstSight).</summary>
        private static List<UnitEntityData> UnitsReached(List<UnitEntityData> units, Vector3 center, float radius)
        {
            return units.Where(u => Vector3.Distance(u.Position, center) <= radius + u.Corpulence && BurstSight.Reaches(center, u)).ToList();
        }

        #endregion

        #region Weapon attacks

        /// <summary>The role and preference weight of a weapon attack on <paramref name="enemy"/> (a tank protecting an ally: x1.25).</summary>
        private static float AttackWeight(TacticalContext ctx, UnitEntityData enemy, bool ranged)
        {
            float weight = RoleWeight(ctx, RoleCategory.Damage) * PreferenceWeight(ctx, ranged);
            bool engagesAlly = ctx.Settings.Role == AIRole.Tank &&
                               enemy.CombatState.EngagedUnits.Any(u => u != ctx.Unit && !ctx.Unit.IsEnemy(u));
            return weight * RoleRules.TankPeelMultiplier(ctx.Settings.Role, engagesAlly);
        }

        private static void AddWeaponCandidates(TacticalContext ctx, List<Candidate> list)
        {
            if (!ctx.PureMageWeapon) return;
            var unit = ctx.Unit;
            // ★ v0.3.14: real time lists them during the action cooldown too (not affordable, so never chosen then): the
            // movement step needs to know an attack is possible from here once the cooldown ends.
            if (!ctx.HasStandard && !ctx.CanFullAttack && !CombatMemory.IsRealTime) return;

            ItemEntityWeapon provokeWeapon = null;   // the weapon weaponProvokes was asked for (the same for most enemies)
            bool weaponProvokes = true;
            // ★ v0.3.23 (Carnage task): the free Dazzling Display a kill fires (Dreadful Carnage), or null.
            var killDisplay = KillDisplayFor(ctx);
            foreach (var enemy in ctx.Enemies)
            {
                // ★ v0.5.0 audit (LOGIC-02): dominated allies are never struck with weapons (SparesTurnedAlly), so skip
                // them before pricing attacks, approaches, and attack modes.
                if (ctx.TurnedAllies.Contains(enemy)) continue;
                var single = CombatMath.EstimateWeaponAttack(unit, enemy, full: false);
                // ★ v0.3.14 (test5): no attack against this enemy (the game lists none). It used to end the whole loop as
                // "cannot attack at all": Seelah ended two full turns with no option at all against two enemies.
                if (single == null) { ctx.NoAttackAgainst++; continue; }
                if (PureMagePolicy.IsActive(ctx.Settings) &&
                    (!single.IsRanged || single.Weapon != unit.Body?.PrimaryHand?.MaybeWeapon)) continue;

                float reach = single.Reach;
                bool inReach = InRangeNow(unit, enemy.Position, reach, needLos: true);
                float dist = ctx.Distance(enemy);
                // ★ v0.3.9: ranged weapons too - Lann made single "Move+Attack" shots after moving 0.1-0.7 m (out of range
                // or line of sight by a step) and lost his second attack five times. The dispatcher refuses a full
                // attack whose path is longer than the 5-foot step, and the next best option is then tried.
                // ★ v0.3.19 (test7): and a step towards the target must give the reach and line of sight - the game walks
                // the attack's approach towards it. Lann's target was in range but out of sight: the game's path was 3.7 m
                // and the dispatcher refused four "+5ft" full attacks in two rounds (0.3.19-test6 turn-based log).
                bool straightStep = !inReach && ctx.CanFiveFoot &&
                                    dist <= reach + ctx.FiveFootRange * 0.85f &&
                                    StepGivesReach(unit, enemy, reach, ctx.FiveFootRange * 0.85f);
                // ★ v0.5.0 roadmap (Batch 7C): when the target is already in weapon reach but blocked by cover (!inReach)
                // and a straight step failed, probe at most 7 lateral 5-ft spots (<= 8 total) to clear line of sight.
                float sightStepRadius = ClearSightStepRules.EffectiveStepRadius(
                    CombatMemory.IsRealTime, ctx.CanFiveFoot, ctx.FiveFootRange, ctx.HasMove, ctx.MoveRange, ctx.NoMovementLeft);
                Vector3? lateralSightStep = ClearSightStepRules.ShouldSearchLateralStep(inReach, straightStep, dist, reach, sightStepRadius)
                    ? FindLocalSightStep(ctx, enemy, reach, sightStepRadius) : null;
                bool fiveFootReach = straightStep || lateralSightStep.HasValue;

                float weight = AttackWeight(ctx, enemy, single.IsRanged);

                // ★ v0.3.18 (B10): a ranged attack roll provokes by the game's rule (AttackRollProvokeRisk).
                if (single.IsRanged && single.Weapon != provokeWeapon)
                {
                    provokeWeapon = single.Weapon;
                    weaponProvokes = ProvokeObserver.WeaponProvokes(unit, single.Weapon);
                }
                bool shotProvokes = single.IsRanged && weaponProvokes;

                if (ctx.CanFullAttack && !PureMagePolicy.IsActive(ctx.Settings) && (inReach || fiveFootReach))
                {
                    var full = CombatMath.EstimateWeaponAttack(unit, enemy, full: true);
                    if (full != null && full.Attacks > 1)
                    {
                        float fullCarnage = KillDisplayCredit(killDisplay, enemy, full, unit.Position, out string fullCarnageTag);
                        s_LastDeathHarm = 0f;
                        float fullDmg = DamageValue(enemy, full);
                        float fullDeathHarm = s_LastDeathHarm;
                        float fullValue = (fullDmg + fullCarnage) * weight * (fiveFootReach ? 0.95f : 1f) * WakeFactor(enemy, full.ExpectedDamage);
                        // ★ cast disruption (real time): its first attacks may break the enemy's cast (TacticalEngine.Disrupt.cs).
                        float fullStepDist = lateralSightStep.HasValue ? Vector3.Distance(unit.Position, lateralSightStep.Value) : Math.Max(0f, dist - reach);
                        float fullWalkSec = fiveFootReach ? (lateralSightStep.HasValue
                            ? BurstRules.WalkSeconds(fullStepDist, 0f, unit.CurrentSpeedMps)
                            : BurstRules.WalkSeconds(dist, reach, unit.CurrentSpeedMps)) : 0f;
                        fullValue += WeaponDisruptBonus(ctx, enemy, full, true, fullWalkSec, out string fullDisruptTag);
                        // ★ sneak attack (slice D2): as the target's second engager it is flanked for the other one too.
                        fullValue += FlankPartnerBonus(enemy, full, out string fullFlankTag) * weight;
                        fullValue += MountAttackWorth(ctx, enemy, full.IsRanged, fiveFootReach ? fullStepDist : 0f, out string fullMountTag);   // ★ v1.0.3
                        // After a 5-foot step the unit shoots from about 1.5 m nearer its target; priced where it stands (or at sight step).
                        Vector3 fullOrigin = lateralSightStep ?? unit.Position;
                        var provoke = shotProvokes ? AttackRollProvokeRisk(ctx, fullOrigin, full.Attacks) : null;
                        if (provoke != null) fullValue = fullValue * (1f - provoke.StopChance) - provoke.Cost;
                        // ★ v0.3.18 (review): the 5-foot step is a move like any other - into Grease or Entangle it costs
                        // what MoveRisk says (no attacks of opportunity: the step provokes none).
                        Vector3 stepTarget = lateralSightStep ?? ApproachPoint(unit, enemy, reach);
                        var stepRisk = fiveFootReach ? MoveRisk(ctx, stepTarget) : null;
                        if (stepRisk != null) fullValue = fullValue * (1f - stepRisk.StopChance) - stepRisk.Cost;
                        float fullModeFactor = weight * (fiveFootReach ? 0.95f : 1f) * WakeFactor(enemy, full.ExpectedDamage) *
                                               (1f - (provoke?.StopChance ?? 0f)) * (1f - (stepRisk?.StopChance ?? 0f));
                        float fullDeathScaled = fullDeathHarm * fullModeFactor;
                        list.Add(new Candidate
                        {
                            Kind = CandidateKind.WeaponAttack,
                            Offensive = true,
                            Slot = ActionSlot.FullRound,
                            Target = enemy,
                            FullAttack = true,
                            FullAttackApproach = fiveFootReach,
                            MoveFirst = lateralSightStep.HasValue,
                            MovePoint = lateralSightStep,
                            ApproachRadius = lateralSightStep.HasValue ? ClearSightStepRules.SightStepArrivalRadius : 0f,
                            Value = fullValue,
                            DeathHarm = fullDeathScaled,
                            PreDeathValue = fullDeathScaled > 0f ? fullValue + fullDeathScaled : 0f,
                            ModeFactor = fullModeFactor,
                            DisruptWalkSeconds = fullWalkSec,
                            DisruptFactor = (1f - (provoke?.StopChance ?? 0f)) * (1f - (stepRisk?.StopChance ?? 0f)),
                            Label = $"FullAttack({full.Attacks})->{enemy.CharacterName}{(lateralSightStep.HasValue ? "+5ft(sight)" : fiveFootReach ? "+5ft" : "")}{ProvokeTag(provoke)}{stepRisk?.Tag}{fullCarnageTag}{fullDisruptTag}{fullFlankTag}{fullMountTag}",
                            Key = $"full:{enemy.UniqueId}",
                            CheckPath = fiveFootReach && stepRisk?.Area == null
                        });
                    }
                }

                if (!ctx.HasStandard) continue;

                if (inReach)
                {
                    var provoke = shotProvokes ? AttackRollProvokeRisk(ctx, unit.Position, 1) : null;
                    float singleCarnage = KillDisplayCredit(killDisplay, enemy, single, unit.Position, out string singleCarnageTag);
                    s_LastDeathHarm = 0f;
                    float singleDmg = DamageValue(enemy, single);
                    float singleDeathHarm = s_LastDeathHarm;
                    float singleValue = (singleDmg + singleCarnage) * weight * WakeFactor(enemy, single.ExpectedDamage);
                    singleValue += WeaponDisruptBonus(ctx, enemy, single, false, 0f, out string singleDisruptTag);   // ★ cast disruption
                    singleValue += FlankPartnerBonus(enemy, single, out string singleFlankTag) * weight;               // ★ slice D2
                    singleValue += MountAttackWorth(ctx, enemy, single.IsRanged, 0f, out string singleMountTag);        // ★ v1.0.3
                    if (provoke != null) singleValue = singleValue * (1f - provoke.StopChance) - provoke.Cost;
                    float singleModeFactor = weight * WakeFactor(enemy, single.ExpectedDamage) * (1f - (provoke?.StopChance ?? 0f));
                    float singleDeathScaled = singleDeathHarm * singleModeFactor;
                    list.Add(new Candidate
                    {
                        Kind = CandidateKind.WeaponAttack,
                        Offensive = true,
                        Slot = ActionSlot.Standard,
                        Target = enemy,
                        Value = singleValue,
                        DeathHarm = singleDeathScaled,
                        PreDeathValue = singleDeathScaled > 0f ? singleValue + singleDeathScaled : 0f,
                        ModeFactor = singleModeFactor,
                        DisruptFactor = 1f - (provoke?.StopChance ?? 0f),
                        Label = $"Attack->{enemy.CharacterName}{ProvokeTag(provoke)}{singleCarnageTag}{singleDisruptTag}{singleFlankTag}{singleMountTag}",
                        Key = $"atk:{enemy.UniqueId}"
                    });
                }
                else if (ctx.HasMove && dist - reach <= ctx.MoveRange * 0.95f ||
                         ctx.RideRange > 0f && !ctx.SurpriseRound && dist - reach <= ctx.RideRange * 0.95f)
                {
                    // ★ v1.0.3: the mount's walk leaves its rider the full attack (TacticalEngine.Mounted.cs).
                    var ridden = ctx.RideRange > 0f && ctx.CanFullAttack && !PureMagePolicy.IsActive(ctx.Settings)
                        ? CombatMath.EstimateWeaponAttack(unit, enemy, full: true) : null;
                    bool rideFull = ridden != null && ridden.Attacks > 1;
                    var strike = rideFull ? ridden : single;
                    // ★ v0.5.80 review: estimate full-attack payoff for Swift/Free teleports before single attack resets s_LastDeathHarm.
                    // ★ v0.5.80 review2: only for a unit holding such a teleport (the full routine is read per enemy).
                    float fullPayoff = 0f;
                    if (ctx.CanFullAttack && HoldsQuickTeleport(ctx) && !PureMagePolicy.IsActive(ctx.Settings))
                    {
                        var moveFull = CombatMath.EstimateWeaponAttack(unit, enemy, full: true);
                        if (moveFull != null && moveFull.Attacks > 1)
                            fullPayoff = DamageValue(enemy, moveFull) * weight * WakeFactor(enemy, moveFull.ExpectedDamage);
                    }
                    s_LastDeathHarm = 0f;
                    float attackWorth = DamageValue(enemy, strike) * weight;
                    float moveDeathHarm = s_LastDeathHarm;
                    float wake = WakeFactor(enemy, strike.ExpectedDamage);
                    float value = attackWorth * 0.9f * wake;
                    value += MountAttackWorth(ctx, enemy, strike.IsRanged, Math.Max(0.1f, dist - reach), out string moveMountTag) * 0.9f;   // ★ v1.0.3
                    // ★ cast disruption (real time): a walk and one attack can still break a long cast.
                    value += WeaponDisruptBonus(ctx, enemy, strike, rideFull, BurstRules.WalkSeconds(dist, reach, unit.CurrentSpeedMps),
                                                out string moveDisruptTag);
                    value += FlankPartnerBonus(enemy, strike, out string moveFlankTag) * weight * 0.9f;   // ★ slice D2
                    float preRisk = value;
                    string label = $"{(rideFull ? $"Ride+FullAttack({strike.Attacks})" : "Move+Attack")}->{enemy.CharacterName}{moveDisruptTag}{moveFlankTag}{moveMountTag}";
                    // ★ v0.3.13: walking out of an enemy's reach provokes (melee and ranged alike).
                    // ★ v0.3.17: around a harmful area when the straight approach walks into it (PlanApproach).
                    // ★ v0.5.0 roadmap (Batch 7C): when already in range yet blocked by cover, step to lateralSightStep
                    // instead of letting ApproachPoint clamp to unit.Position (0 m walk into cover).
                    var approach = lateralSightStep.HasValue
                        ? new Approach
                        {
                            Point = lateralSightStep.Value,
                            Risk = MoveRisk(ctx, lateralSightStep.Value),
                            Around = "to clear sight",
                            Arrival = ClearSightStepRules.SightStepArrivalRadius
                        }
                        : PlanApproach(ctx, enemy, reach);
                    // ★ v1.0.6 review2: a shot from a spot that does not see the target is a longer walk (WithSight).
                    if (single.IsRanged) approach = WithSight(ctx, enemy, enemy.Position, reach, approach);
                    // ★ v0.3.29 test 4 (author-approved): real time, no free side of it to stand on - another enemy or action.
                    if (SkipNoFreeSide(ctx, enemy, approach)) continue;
                    // ★ v0.3.23 (Carnage task): a kill there fires the Display around the spot the attack is made from.
                    float moveCarnage = KillDisplayCredit(killDisplay, enemy, strike, approach.Point, out string moveCarnageTag);
                    if (moveCarnage > 0f)
                    {
                        float add = moveCarnage * weight * 0.9f * WakeFactor(enemy, strike.ExpectedDamage);
                        value += add;
                        preRisk += add;
                        label += moveCarnageTag;
                    }
                    // ★ v0.3.23 (build3 logs): real time, the walk's time and the enemies who step into it (RealTimeWalk).
                    float walkFactor = RealTimeWalk(ctx, enemy, WalkEndFor(approach, enemy), out var intercept);
                    value *= walkFactor;
                    var risk = MergeRisk(approach.Risk?.Copy(), intercept);
                    if (risk != null)
                    {
                        value = value * (1f - risk.StopChance) - risk.Cost;
                        label += risk.Tag;
                    }
                    // ★ v0.3.18 (B10): shooting from where the move ends, next to an enemy, provokes.
                    var provoke = shotProvokes ? AttackRollProvokeRisk(ctx, approach.Point, strike.Attacks) : null;
                    if (provoke != null)
                    {
                        value = value * (1f - provoke.StopChance) - provoke.Cost;
                        label += ProvokeTag(provoke);
                    }
                    if (approach.Detours) label += $" ({approach.Detour})";
                    else if (approach.Crowded != null) label += " (crowded, no free side found)";
                    float moveModeFactor = weight * 0.9f * walkFactor * WakeFactor(enemy, strike.ExpectedDamage) *
                                           (1f - (risk?.StopChance ?? 0f)) * (1f - (provoke?.StopChance ?? 0f));
                    float moveDeathScaled = moveDeathHarm * moveModeFactor;
                    list.Add(new Candidate
                    {
                        Kind = CandidateKind.WeaponAttack,
                        Offensive = true,
                        Slot = rideFull ? ActionSlot.FullRound : ActionSlot.Standard,
                        FullAttack = rideFull,
                        NeedsMove = true,
                        FreeSideWalk = approach.Beside != null,
                        Target = enemy,
                        Value = value,
                        DeathHarm = moveDeathScaled,
                        PreDeathValue = moveDeathScaled > 0f ? value + moveDeathScaled : 0f,
                        ModeFactor = moveModeFactor,
                        DisruptWalkSeconds = BurstRules.WalkSeconds(dist, reach, unit.CurrentSpeedMps),
                        DisruptFactor = walkFactor * (1f - (risk?.StopChance ?? 0f)) * (1f - (provoke?.StopChance ?? 0f)),
                        ModeAt = approach.Point,
                        Risk = risk,
                        RiskAt = approach.Point,
                        PreRiskValue = preRisk,
                        TeleportReach = reach,
                        TeleportPayoff = attackWorth * wake,
                        TeleportFullPayoff = fullPayoff,
                        Label = label,
                        Key = $"matk:{enemy.UniqueId}",
                        MoveFirst = approach.Detours,
                        MovePoint = approach.Detours ? approach.Point : (Vector3?)null,
                        ApproachRadius = approach.Arrival,
                        CheckPath = risk?.Area == null,
                        // ★ v0.3.29 test 4: the walk to a free side ends once the enemy is in reach (RealTimeTactics).
                        WalkEndsInReach = approach.Beside != null
                    });
                }
            }
        }

        /// <summary>★ v0.3.18: the decision-log tag of a provoking ranged attack roll.</summary>
        private static string ProvokeTag(Disengage provoke) =>
            provoke == null ? "" : $" [shot provokes {provoke.Attacks}{(provoke.DropChance >= 0.1f ? $", {provoke.DropChance:P0} down" : "")}]";

        private static float PreferenceWeight(TacticalContext ctx, bool rangedAttack) =>
            PreferenceWeight(ctx?.Settings, rangedAttack);

        private static float PreferenceWeight(CharacterSettings settings, bool rangedAttack)
        {
            switch (settings?.RangePreference ?? RangePreference.Mixed)
            {
                case RangePreference.Ranged: return rangedAttack ? 1.1f : 0.7f;
                case RangePreference.Melee: return rangedAttack ? 0.8f : 1.1f;
                default: return 1f;
            }
        }

        #endregion

        #region Abilities, spells and items

        /// <summary>An offensive option worth taking from where the unit stands (AddMovementCandidates' anyAttackNow).</summary>
        private static bool AttacksFromHere(Candidate c) =>
            c.Offensive && !c.NeedsMove && c.Value >= MinMainValue && c.Slot != ActionSlot.Free && c.Slot != ActionSlot.Swift;

        /// <summary>★ v1.0.3: such an option that does damage or takes the enemy out (a weapon attack, a blast, a hard control),
        /// not one that only weakens it.</summary>
        private static bool HurtsFromHere(Candidate c)
        {
            if (c.Kind != CandidateKind.Ability || c.Ability == null) return true;
            var profile = AbilityProfile.Get(c.Ability);
            return profile == null || profile.DealsDamage || profile.Maneuvers.Count > 0 || profile.ControlStrength == ControlStrength.Hard ||
                   profile.Pit != null || profile.IsWeaponAttack;
        }

        /// <summary>
        /// ★ v0.3.25: <see cref="AttacksFromHere"/> settled before the kineticist's burn pricing (PriceBurn, which runs
        /// later and can lower a blast or a blade attack) - only options that pricing does not touch.
        /// </summary>
        private static bool ResolvesAttackFromHere(TacticalContext ctx, Candidate c)
        {
            if (!AttacksFromHere(c)) return false;
            if (ctx.Unit.Get<Kingmaker.UnitLogic.Class.Kineticist.UnitPartKineticist>() == null) return true;
            return c.Kind == CandidateKind.Ability && c.Ability != null && BurnOf(c.Ability) == 0;
        }

        private static void AddAbilityCandidates(TacticalContext ctx, List<Candidate> list, bool captureControlAims = false, TurnMemory memory = null)
        {
            bool futureSpellsNeeded = (ctx.Global?.AiManagesToggles ?? true) &&
                (ctx.Unit.ActivatableAbilities?.Enumerable?.Any(t =>
                    t?.Blueprint?.Buff?.GetComponent<Kingmaker.UnitLogic.FactLogic.ForbidSpellCasting>() != null) ?? false);
            long discoveryStarted = ctx.Timings != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            try
            {
                ctx.DiscoveredAbilities = AbilityDiscovery.Gather(ctx.Unit, includePotionHandoffs: !GameInterface.SummonControl.IsOrdinarySummon(ctx.Unit));
                // ★ user-ability-blacklist: what the lists block is never appraised or offered (the same list when nothing is).
                ctx.AllowedAbilities = UserAbilityPolicy.Allowed(ctx.Blocks, ctx.Unit, ctx.DiscoveredAbilities, ctx.Unused);
            }
            finally { ctx.Timings?.NoteDiscovery(discoveryStarted, ctx.DiscoveredAbilities?.Count ?? 0, ctx.AllowedAbilities?.Count ?? 0); }
            if (!ReferenceEquals(ctx.AllowedAbilities, ctx.DiscoveredAbilities)) ReserveBlockedCharge(ctx);
            if (MagicFusionPolicy.IsActive(ctx.Settings) && !ctx.AllowedAbilities.Any(a => a?.MagicHackData != null))
                ReportOnce($"magic-fusion-none|{ctx.Unit.UniqueId}",
                    () => $"[MagicFusion] {ctx.Unit.CharacterName}: Magic Fusion only is enabled, but this character has no fused spells in its spellbook");
            // ★ v0.3.25 (test1 logs, performance): an offence the unit cannot afford now is read by one consumer only - real
            // time's "can it hurt someone from here once the cooldown ends?" (AddMovementCandidates). Turn-based every reader
            // checks Affordable, so such an ability is not scored; real time scores them only until that question is
            // answered. Orvath spent 250-800 ms a decision scoring every spell while his standard action was on cooldown, then
            // waited (v0.3.25-test1 real-time log). Held charges and spell-forbidding toggles still score theirs.
            bool attackFromHere = list.Any(c => ResolvesAttackFromHere(ctx, c));
            List<PureSummonEntry> pureSummons = null;
            List<RodProbeEntry> rodProbes = null;
            var weakerCopies = WeakerShadowCopies(ctx);   // ★ v1.0.8 review2 (TacticalEngine.ShadowSpells.cs)
            foreach (var ability in ctx.AllowedAbilities)   // ★ v0.3.14: shared with real time
            {
                int witness = ctx.Unused?.Observe(ability) ?? -1;
                if (weakerCopies != null && ability.ConvertedFrom != null && weakerCopies.Contains(ability))
                { ctx.Unused?.Record(witness, UnusedReason.StrongerShadowCopy); continue; }
                long checksStarted = ctx.Timings != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                try
                {
                    bool isAvailable;
                    long availabilityStarted = ctx.Timings != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                    try { isAvailable = ability.IsAvailable; }
                    finally { ctx.Timings?.NoteAvailability(availabilityStarted); }
                    if (!isAvailable) { ctx.Unused?.Record(witness, UnusedReason.Unavailable); continue; }
                    if (AbilityClassifier.IsBlacklistedForCombat(ability, valuedByEffect: true))
                    { ctx.Unused?.Record(witness, UnusedReason.CombatPolicy); continue; }
                    var slot = SlotOf(ability);
                    bool available = slot == ActionSlot.Free || slot == ActionSlot.Swift && ctx.HasSwift ||
                        slot == ActionSlot.Move && (ctx.HasMove || ctx.HasStandard) ||
                        slot == ActionSlot.Standard && ctx.HasStandard || slot == ActionSlot.FullRound && ctx.HasFullRound;
                    AbilityProfile profile;
                    long profileStarted = ctx.Timings != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                    try { profile = AbilityProfile.Get(ability); }
                    finally { ctx.Timings?.NoteProfileRead(profileStarted); }
                    if (MagicFusionPolicy.WithholdBeforeEvaluation(ctx.Settings, ability, profile))
                    {
                        ctx.Unused?.Record(witness, UnusedReason.MagicFusionOnly);
                        continue;
                    }
                    if (profile?.GriffonAttack != null && ability.SourceItem == null) ctx.LeapAbility = ability;
                    if (profile?.TeleportDelivery != null)
                    {
                        available = available && TeleportSlotAvailable(ctx.Unit, slot);
                        var gate = available ? TeleportGate(ctx, ability) : UnusedReason.ActionUnavailable;
                        if (gate == null)
                        {
                            var teleports = ctx.TeleportAbilities ?? (ctx.TeleportAbilities = new List<AbilityData>(MaxTeleportsExamined));
                            if (teleports.Count < MaxTeleportsExamined) teleports.Add(ability);
                        }
                        else ctx.Unused?.Record(witness, gate.Value);
                        continue;
                    }
                    // ★ Spell Dance (SD3): a dance is valued by the choices it hands out (TacticalEngine.SpellDance.cs), not by
                    // the guessed quality of its buff.
                    if (profile != null && profile.GrantsChoices.Count > 0)
                    {
                        if (available) (ctx.DanceAbilities ?? (ctx.DanceAbilities = new List<AbilityData>(1))).Add(ability);
                        else ctx.Unused?.Record(witness, UnusedReason.ActionUnavailable);
                        continue;
                    }
                    if (TimeSpells.KindOf(ability.Blueprint) != TimeSpells.Kind.None)
                    {
                        if (available) (ctx.TimeAbilities ?? (ctx.TimeAbilities = new List<AbilityData>(2))).Add(ability);
                        else ctx.Unused?.Record(witness, UnusedReason.ActionUnavailable);
                        continue;
                    }
                    if (profile != null && profile.SuspendsForGood)
                    { ctx.Unused?.Record(witness, UnusedReason.PlayersChoice); continue; }
                    bool futureOffence = profile != null && (profile.DealsDamage || profile.HarmfulEffects ||
                        profile.ControlStrength != ControlStrength.None || profile.Maneuvers.Count > 0 || profile.IsWeaponAttack);
                    bool spellOpportunity = futureSpellsNeeded && (ability.Blueprint.IsSpell || ability.SourceItem != null);
                    if (!AbilityScoringPolicy.NeedsScore(available, futureOffence, ability.StickyTouch != null, spellOpportunity))
                    { ctx.Unused?.Record(witness, UnusedReason.ActionUnavailable); continue; }
                    if (AbilityScoringPolicy.SkipUnaffordableOffence(available, ability.StickyTouch != null, spellOpportunity,
                                                                    CombatMemory.IsRealTime, attackFromHere))
                    {
                        ctx.Timings?.NoteSkippedAbility();
                        ctx.Unused?.Record(witness, UnusedReason.ScoreNotNeeded);
                        continue;
                    }

                    if (IsPureSummonForTiering(ctx, ability, profile, out bool isPointSummon))
                    {
                        (pureSummons ?? (pureSummons = new List<PureSummonEntry>())).Add(
                            new PureSummonEntry(ability, profile, slot, witness, isPointSummon));
                        continue;
                    }

                    if (checksStarted != 0) { ctx.Timings.NotePreScoreChecks(checksStarted); checksStarted = 0; }
                    long started = System.Diagnostics.Stopwatch.GetTimestamp();
                    long heap = ctx.Timings != null ? GC.GetTotalMemory(false) : 0;
                    int before = list.Count;
                    int contexts = CombatMath.ContextsMade, estimates = CombatMath.DamageEstimates;
                    long estimateBytes = CombatMath.EstimateBytes, chanceBytes = CombatMath.ChanceBytes;
                    CombatMath.MeasureHeap = ctx.Timings != null;
                    try { list.AddRange(EvaluateAbility(ctx, ability, captureControlAims: captureControlAims, witness: witness)); }
                    finally { CombatMath.MeasureHeap = false; }
                    // ★ M4 follow-up: a Selective, Reach or Bolstered rod is priced on the cast as it makes it (AddRodProbes).
                    if (available && RodProbeCarrier(ctx, ability, profile))
                        (rodProbes ??= new List<RodProbeEntry>()).Add(new RodProbeEntry(ability, profile, before, list.Count));
                    if (ctx.Timings != null)
                    {
                        long grown = GC.GetTotalMemory(false) - heap;   // negative when a collection ran meanwhile
                        ctx.Timings.NoteAbility(ability.Name, started, list.Count - before, grown >= 0 ? grown : -1,
                                                CombatMath.ContextsMade - contexts, CombatMath.DamageEstimates - estimates,
                                                CombatMath.EstimateBytes - estimateBytes, CombatMath.ChanceBytes - chanceBytes);
                    }
                    if (!attackFromHere)
                        for (int i = before; i < list.Count && !attackFromHere; i++) attackFromHere = ResolvesAttackFromHere(ctx, list[i]);
                }
                catch (Exception ex)
                {
                    // ★ v0.3.12: an ability that throws drops out of the decision; say so once without debug mode.
                    // ★ v0.5.50 review: the message names where it threw (the v0.5.50 log's Dispel Magic (Point) report did
                    // not), built only the first time.
                    ReportOnce($"eval|{ability?.Blueprint?.AssetGuid}", () => $"[Tactics] {ctx.Unit.CharacterName}: {ability?.Name}" +
                               $"{(ability?.PotionForOther == true ? " (potion for an ally)" : ability?.SourceItem != null ? " (item)" : "")} ({ability?.Blueprint?.AssetGuid}): " +
                               $"not evaluated - {ex.GetType().Name}: {ex.Message}{ThrownAt(ex)}");
                }
                finally { if (checksStarted != 0) ctx.Timings.NotePreScoreChecks(checksStarted); }
            }
            if (pureSummons != null)
                EvaluatePureSummonTiers(ctx, list, pureSummons, captureControlAims, memory, ref attackFromHere);
            if (rodProbes != null)
            {
                try { AddRodProbes(ctx, list, rodProbes); }
                catch (Exception ex) { Main.Error($"[Rod] {ctx.Unit.CharacterName}: rod probes skipped: {ex.Message}"); }
            }
        }

        private sealed class ReferenceIdentityComparer : IEqualityComparer<object>
        {
            public static readonly ReferenceIdentityComparer Instance = new ReferenceIdentityComparer();
            bool IEqualityComparer<object>.Equals(object x, object y) => ReferenceEquals(x, y);
            int IEqualityComparer<object>.GetHashCode(object obj) => obj == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
        }

        private readonly struct PureSummonEntry
        {
            public readonly AbilityData Ability;
            public readonly AbilityProfile Profile;
            public readonly ActionSlot Slot;
            public readonly int Witness;
            public readonly bool IsPointSummon;

            public PureSummonEntry(AbilityData ability, AbilityProfile profile, ActionSlot slot, int witness, bool isPointSummon)
            {
                Ability = ability;
                Profile = profile;
                Slot = slot;
                Witness = witness;
                IsPointSummon = isPointSummon;
            }
        }

        private static int GetRefId(ref Dictionary<object, int> map, object key)
        {
            if (key == null) return 0;
            if (map == null) map = new Dictionary<object, int>(8, ReferenceIdentityComparer.Instance);
            if (!map.TryGetValue(key, out int id))
            {
                id = map.Count + 1;
                map[key] = id;
            }
            return id;
        }

        private static bool IsPureSummonForTiering(TacticalContext ctx, AbilityData ability, AbilityProfile profile, out bool isPointSummon)
        {
            isPointSummon = false;
            if (ctx?.Unit == null || ability?.Blueprint == null || profile == null) return false;
            if (!profile.Summons || profile.SpawnActions.Count == 0) return false;
            if (ability.SourceItem != null || ConsumablePolicy.SpentMaterial(ability) != null || ability.StickyTouch != null) return false;
            if (profile.Fusion != null || profile.SelectedBuffFloors.Count > 0 || profile.DelayedControlBurst != null || profile.HasTargetRestrictions) return false;
            if (profile.IsCharge || profile.GriffonAttack != null || profile.TeleportDelivery != null || profile.IsAreaDismiss || IsCoupDeGrace(ability)) return false;
            if (profile.DealsDamage || profile.HarmfulEffects || profile.HelpfulToAllies || profile.Dispels || profile.RemovesBuffs ||
                profile.RemovesAnything || profile.RestoresStatsOrLevels || profile.Enchants || profile.HealsBurn ||
                profile.ReleasesGrapple || profile.IsWeaponAttack || profile.IsAoE || profile.IsProjectileArea ||
                profile.Chain != null || profile.Pit != null || profile.Intimidation != null || profile.ControlStrength != ControlStrength.None ||
                profile.Maneuvers.Count > 0 || profile.Heals.Count > 0 || profile.CasterHeals.Count > 0 ||
                profile.TargetBuffs.Count > 0 || profile.CasterBuffs.Count > 0 || profile.RemovedBuffs.Count > 0 ||
                profile.CasterRemovedBuffs.Count > 0 || profile.Extensions.Count > 0 || profile.Auras.Count > 0 ||
                profile.SpawnedAreas.Any() || profile.ConsumesChoices.Count > 0 || profile.HasPermanentAfflictions)
                return false;
            if (CombatMath.CanKillPermanently(ability) || !PureMagePolicy.AllowsAbility(ctx.Settings, ability, profile)) return false;
            if (CombatMath.GatherPowerCount(ctx.Unit, ability) != 0) return false;
            var kineticPart = ctx.Unit.Get<Kingmaker.UnitLogic.Class.Kineticist.UnitPartKineticist>();
            if (kineticPart != null && ability.Blueprint.GetComponent<Kingmaker.UnitLogic.Class.Kineticist.AbilityKineticist>() != null) return false;
            bool mountDelegated;
            try { mountDelegated = ctx.Unit.GetSaddledUnit() != null && ability.ShouldDelegateToMount; }
            catch { mountDelegated = true; }
            if (mountDelegated) return false;

            int spendingResources = 0;
            foreach (var logic in ability.Blueprint.GetComponents<Kingmaker.UnitLogic.Abilities.Components.AbilityResourceLogic>())
            {
                if (logic != null && (logic.CostIsCustom || logic.IsSpendResource && logic.RequiredResource != null))
                {
                    if (logic.CostIsCustom || ++spendingResources > 1) return false;
                }
            }

            var targetingBlueprint = ability.GetDeliverBlueprint() ?? ability.Blueprint;
            if (targetingBlueprint.CanTargetEnemies || targetingBlueprint.CanTargetFriends) return false;
            bool selfOnly = ability.TargetAnchor == Kingmaker.UnitLogic.Abilities.Blueprints.AbilityTargetAnchor.Owner ||
                            ability.Range == AbilityRange.Personal;
            if (selfOnly || targetingBlueprint.CanTargetSelf)
            {
                isPointSummon = false;
                return true;
            }
            if (ability.CanTargetPoint)
            {
                isPointSummon = true;
                return true;
            }
            return false;
        }

        private static void EvaluatePureSummonTiers(
            TacticalContext ctx,
            List<Candidate> list,
            List<PureSummonEntry> pureSummons,
            bool captureControlAims,
            TurnMemory memory,
            ref bool attackFromHere)
        {
            void EvaluateSingle(PureSummonEntry entry, ref bool foundAttack)
            {
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                long heap = ctx.Timings != null ? GC.GetTotalMemory(false) : 0;
                int before = list.Count;
                int contexts = CombatMath.ContextsMade, estimates = CombatMath.DamageEstimates;
                long estimateBytes = CombatMath.EstimateBytes, chanceBytes = CombatMath.ChanceBytes;
                CombatMath.MeasureHeap = ctx.Timings != null;
                try { list.AddRange(EvaluateAbility(ctx, entry.Ability, captureControlAims: captureControlAims, witness: entry.Witness)); }
                catch (Exception ex)
                {
                    ReportOnce($"eval|{entry.Ability?.Blueprint?.AssetGuid}", () => $"[Tactics] {entry.Ability?.Name} ({entry.Ability?.Blueprint?.AssetGuid}): " +
                               $"not evaluated - {ex.GetType().Name}: {ex.Message}{ThrownAt(ex)}");
                }
                finally { CombatMath.MeasureHeap = false; }
                if (ctx.Timings != null)
                {
                    long grown = GC.GetTotalMemory(false) - heap;
                    ctx.Timings.NoteAbility(entry.Ability.Name, started, list.Count - before, grown >= 0 ? grown : -1,
                                            CombatMath.ContextsMade - contexts, CombatMath.DamageEstimates - estimates,
                                            CombatMath.EstimateBytes - estimateBytes, CombatMath.ChanceBytes - chanceBytes);
                }
                if (!foundAttack)
                    for (int idx = before; idx < list.Count && !foundAttack; idx++) foundAttack = ResolvesAttackFromHere(ctx, list[idx]);
            }

            if (pureSummons.Count == 1)
            {
                EvaluateSingle(pureSummons[0], ref attackFromHere);
                return;
            }

            Dictionary<object, int> refIds = null;
            var tiers = new List<List<PureSummonEntry>>(4);
            var tierMap = new Dictionary<SummonTierKey, int>(4);
            bool unitResourcesEnd = ResourcesEndWithUnit(ctx.Unit);

            for (int i = 0; i < pureSummons.Count; i++)
            {
                var entry = pureSummons[i];
                var a = entry.Ability;
                var p = entry.Profile;
                try
                {
                    int sbId = GetRefId(ref refIds, a.Spellbook);
                    BlueprintScriptableObject res = a.OverrideRequiredResource;
                    if (res == null)
                    {
                        foreach (var logic in a.Blueprint.GetComponents<Kingmaker.UnitLogic.Abilities.Components.AbilityResourceLogic>())
                        {
                            if (logic != null && logic.IsSpendResource && logic.RequiredResource != null)
                            {
                                res = logic.RequiredResource;
                                break;
                            }
                        }
                    }
                    int resId = GetRefId(ref refIds, res);
                    var ap = CombatMath.ParamsOf(a);
                    int effLevel = ap?.SpellLevel ?? a.SpellLevel;
                    int conc = ap?.Concentration ?? 0;
                    int rangeBits = entry.IsPointSummon ? DecisionMemoRules.CanonicalFloatBits(a.GetApproachDistance()) : 0;
                    int metamagicMask = (int)(a.MetamagicData?.MetamagicMask ?? 0);
                    bool stdProvoke = a.RuntimeActionType == UnitCommand.CommandType.Standard &&
                                      a.ProvokeAttackOfOpportunity &&
                                      a.SourceItemUsableBlueprint?.Type != UsableItemType.Potion;
                    int rawSpellLevel = Math.Max(0, a.SpellLevel);
                    bool daily = (rawSpellLevel > 0 && a.Spellbook != null || p.SpendsDailyResource) && !unitResourcesEnd;
                    byte flags = 0;
                    if (entry.IsPointSummon) flags |= DecisionMemoRules.FlagPointSummon;
                    if (stdProvoke) flags |= DecisionMemoRules.FlagStandardProvoke;
                    if (a.CanBeInterruptedWithDamage) flags |= DecisionMemoRules.FlagCanBeInterrupted;
                    if (p.CasterProvokes) flags |= DecisionMemoRules.FlagCasterProvokes;
                    if (a.IsAffectedByArcaneSpellFailure) flags |= DecisionMemoRules.FlagArcaneFailure;
                    if (daily) flags |= DecisionMemoRules.FlagDaily;

                    var tierKey = new SummonTierKey(
                        sbId, resId, effLevel, conc, rangeBits, metamagicMask,
                        (byte)a.Blueprint.Type, (byte)a.SpellSchool, (byte)entry.Slot, flags);
                    if (!tierMap.TryGetValue(tierKey, out int tierIndex))
                    {
                        tierIndex = tiers.Count;
                        tierMap[tierKey] = tierIndex;
                        tiers.Add(new List<PureSummonEntry>());
                    }
                    tiers[tierIndex].Add(entry);
                }
                catch
                {
                    EvaluateSingle(entry, ref attackFromHere);
                }
            }

            if (tiers.Count == 0) return;
            EnsureSummonStats(ctx);
            int ownSummons = ctx.OwnLivingSummons;
            float crowd = ValueModel.SummonCrowdShare(ownSummons);
            float summonRole = RoleWeight(ctx, RoleCategory.Summon) *
                               RoleRules.OpeningSummonFactor(ctx.Settings.Role, ctx.Round, ownSummons);
            float fallbackHorizon = Math.Min(ctx.ExpectedRounds, 4f);
            float fallbackEnemyFactor = ctx.Enemies.Count >= 2 ? 1f : 0.6f;

            for (int t = 0; t < tiers.Count; t++)
            {
                var tier = tiers[t];
                if (tier.Count == 1)
                {
                    EvaluateSingle(tier[0], ref attackFromHere);
                    continue;
                }

                var first = tier[0];
                bool dailyTier = (Math.Max(0, first.Ability.SpellLevel) > 0 && first.Ability.Spellbook != null ||
                                  first.Profile.SpendsDailyResource) && !unitResourcesEnd;
                float easy = dailyTier ? 1f - RestDiscount(ctx, first.Ability) : 1f;

                TargetWrapper tierUnitAim = null;
                bool tierHasAim;
                if (first.IsPointSummon)
                {
                    tierHasAim = SummonPoint(ctx, first.Ability, first.Profile).HasValue;
                }
                else
                {
                    tierUnitAim = AbilityProfile.TargetOn(first.Ability, ctx.Unit);
                    tierHasAim = tierUnitAim != null;
                }
                var aimedUnit = first.IsPointSummon ? null : tierUnitAim?.Unit;

                var inputs = new SummonSiblingInput[tier.Count];
                for (int k = 0; k < tier.Count; k++)
                {
                    var entry = tier[k];
                    if (!tierHasAim)
                    {
                        inputs[k] = new SummonSiblingInput(k, 0f, hasLegalAim: false, blocked: true);
                        continue;
                    }
                    bool alreadyUsedAndAlive = CombatMemory.TimesUsed(ctx.Unit, entry.Ability) > 0 && ctx.OwnHasLivingSummon;
                    float raw = 0f;
                    if (!alreadyUsedAndAlive)
                    {
                        float? creatures = null;
                        try { creatures = SummonWorth(ctx, entry.Ability, entry.Profile, out _); }
                        catch (Exception ex) { Main.Verbose($"[Summon] {entry.Ability.Name}: {ex.Message}"); }
                        int lvl = Math.Max(0, entry.Ability.SpellLevel);
                        float baseWorth = creatures ?? (3f + 3f * lvl) * fallbackHorizon * 0.5f * fallbackEnemyFactor;
                        raw = DecisionMemoRules.SummonRawValue(baseWorth, ShadowSummonShare(ctx, entry.Ability),
                            entry.Profile.SummonCatchesAllies, crowd, easy, summonRole);
                    }
                    string candidateKey = $"abl:{CombatMemory.AbilityKey(entry.Ability)}{MetamagicTag(entry.Ability)}:{ctx.Unit.UniqueId}";
                    bool blocked = (memory != null && memory.Failed.Contains(candidateKey)) ||
                                   CombatMemory.WalkRefused(ctx.Unit, candidateKey) ||
                                   CastOutcome.IsBlocked(ctx.Unit, entry.Ability, aimedUnit) ||
                                   CastOutcome.WouldReplaceHeldCharge(ctx.Unit, entry.Ability, aimedUnit);
                    inputs[k] = new SummonSiblingInput(k, raw, hasLegalAim: true, blocked: blocked);
                }

                DecisionMemoRules.SelectTierWinners(inputs, tier.Count, out int primary, out int fallback);
                if (primary >= 0) EvaluateSingle(tier[primary], ref attackFromHere);
                if (fallback >= 0) EvaluateSingle(tier[fallback], ref attackFromHere);

                bool hasPostConstants = false;
                float deliveryChance = 1f, provStop = 0f, provCost = 0f, concChance = 1f;
                for (int k = 0; k < tier.Count; k++)
                {
                    if (k == primary || k == fallback) continue;
                    var entry = tier[k];
                    if (!inputs[k].HasLegalAim)
                    {
                        ctx.Unused?.Record(entry.Witness, UnusedReason.NoTarget);
                    }
                    else if (!(inputs[k].RawScore > 0f))
                    {
                        ctx.Unused?.Record(entry.Witness, UnusedReason.NoGain, inputs[k].RawScore);
                    }
                    else
                    {
                        if (!hasPostConstants)
                        {
                            deliveryChance = ArcaneDeliveryChance(ctx, first.Ability, false);
                            bool stdProvoke = first.Ability.RuntimeActionType == UnitCommand.CommandType.Standard &&
                                              first.Ability.ProvokeAttackOfOpportunity &&
                                              first.Ability.SourceItemUsableBlueprint?.Type != UsableItemType.Potion;
                            ProvokeLoss(ctx, first.Ability, first.Profile, first.Slot, aimedUnit, ctx.Unit.Position, 1f, out var prov, out _);
                            provStop = stdProvoke && prov != null ? prov.StopChance : 0f;
                            provCost = prov != null ? prov.Cost : 0f;
                            concChance = CombatMath.CastingConcentrationChance(ctx.Unit, first.Ability);
                            hasPostConstants = true;
                        }
                        float exactFinal = DecisionMemoRules.ApplyAffinePostScore(
                            inputs[k].RawScore, deliveryChance, provStop, provCost, concChance);
                        ctx.Unused?.Score(entry.Witness, exactFinal);
                    }
                }
            }
        }

        /// <summary>
        /// ★ user-ability-blacklist: a held touch charge whose spell the lists block is not delivered by the AI, but it is kept
        /// for the player: another spell cast over it drops it (the game's rule), so such a cast still pays what the charge
        /// would be worth (PriceHeldCharge), as before. The charge is appraised for that price only, never offered.
        /// </summary>
        private static void ReserveBlockedCharge(TacticalContext ctx)
        {
            ctx.ReservedChargeValue = 0f;
            if (CastOutcome.HeldChargeOf(ctx.Unit) == null) return;
            foreach (var ability in ctx.DiscoveredAbilities)
            {
                if (ability?.StickyTouch == null || !ability.IsAvailable) continue;
                if (UserAbilityPolicy.SourceOf(ctx.Blocks, ability) == BlockSource.None) continue;
                try
                {
                    foreach (var c in EvaluateAbility(ctx, ability, ignorePolicy: true))
                        ctx.ReservedChargeValue = Math.Max(ctx.ReservedChargeValue, c.Value);
                }
                catch (Exception ex) { Main.Verbose($"[Blocklist] {ctx.Unit.CharacterName} held charge {ability.Name}: {ex.Message}"); }
            }
        }

        /// <summary>The share of an enemy's worth per round that control of this strength takes away (a hard control all of
        /// it, soft 0.4, minor 0.15); a mark 0.15 (one round or attack 0.1), any other debuff 0.25. ★ v0.3.23: one place,
        /// shared by an ability's own control and the Dazzling Display a kill fires (TacticalEngine.Carnage.cs).</summary>
        private static float ControlShare(ControlStrength strength, bool isMark, bool oneShotMark) =>
            strength == ControlStrength.Hard ? 1f :
            strength == ControlStrength.Soft ? 0.4f :
            strength == ControlStrength.Minor ? 0.15f :
            isMark ? (oneShotMark ? 0.1f : 0.15f) : 0.25f;

        private static string ReviveNoteKey(AbilityData ability, UnitEntityData ally) =>
            $"{ability?.Blueprint?.AssetGuid}|{ability?.SourceItem?.UniqueId}|{ally?.UniqueId}";

        private static void ReportOnce(string key, string message) => AbilityDiscovery.ReportOnce(key, message);

        /// <summary>A cast the engine did not order is on its way (CommandTrace).</summary>
        internal static void NoteOrderedCast(UnitEntityData caster, AbilityData ability, UnitEntityData target, UnitCommand command)
        {
            if (CombatMemory.IsRealTime) CombatMemory.NotePendingCast(caster, ability, target, command, PendingRadius(ability));
        }

        /// <summary>The radius a pending cast covers around its target (0 for one that takes only its target).</summary>
        private static float PendingRadius(AbilityData ability)
        {
            var profile = ability == null ? null : AbilityProfile.Get(ability);
            return profile != null && profile.IsAoE ? profile.AoERadius : 0f;
        }

        /// <summary>★ v0.5.50 review: " at Type.Method" for the innermost frame of this mod's code in the exception's stack.</summary>
        internal static string ThrownAt(Exception ex)
        {
            try
            {
                var frames = new System.Diagnostics.StackTrace(ex, false).GetFrames();
                if (frames == null) return "";
                string game = null;
                foreach (var frame in frames)
                {
                    var method = frame?.GetMethod();
                    var type = method?.DeclaringType;
                    // ★ v1.0.3: a method another mod patches runs as a generated one without a type: its name says which.
                    if (type == null) { if (method != null && game == null) game = method.Name; continue; }
                    if (type.Namespace != null && type.Namespace.StartsWith("CompanionAI_Pathfinder", StringComparison.Ordinal))
                        return $" at {type.Name}.{method.Name} IL_{frame.GetILOffset():X4}" + (game != null ? $" (in {game})" : "");
                    if (game == null) game = $"{type.Name}.{method.Name}";
                }
                return game != null ? $" at {game}" : "";
            }
            catch { return ""; }
        }
        private static void ReportOnce(string key, Func<string> message) => AbilityDiscovery.ReportOnce(key, message);

        /// <summary>
        /// ★ v0.3.14: the turn-based buff value (damage-equivalent points) of casting <paramref name="ability"/> on
        /// <paramref name="recipient"/>: what the buff does there (BuffQuality, stacking-aware) × the per-round worth of
        /// its spell level × the rounds it lasts, less for someone not fighting. Real time's buff scoring had no such
        /// scale: Guidance, Virtue and Resistance on Aeiluvetar outscored every attack Orvath had (GM 0.80 vs 0.65).
        /// </summary>
        public static float BuffWorth(AbilityData ability, UnitEntityData caster, UnitEntityData recipient, float expectedRounds = 3f)
        {
            try
            {
                var profile = AbilityProfile.Get(ability);
                if (profile == null || recipient == null || (profile.HarmfulEffects && !profile.HelpfulToAllies)) return 0f;
                var all = profile.TargetBuffs.Count > 0 ? profile.TargetBuffs : profile.CasterBuffs;
                var buffs = all.Where(b => profile.BuffAppliesTo(b, ability, recipient) != EffectApplies.No && !recipient.Buffs.HasFact(b)).ToList();
                if (buffs.Count == 0) return 0f;
                float quality = BuffQuality(ability, profile, buffs, recipient);
                if (quality <= 0f) return 0f;
                float perRound = 1f + Math.Max(0, ability.SpellLevel) * 1.5f;
                float rounds = BuffRounds(profile, expectedRounds);
                bool fighting = (recipient.CombatState?.IsEngaged ?? false) || recipient == caster;
                return perRound * rounds * quality * (fighting ? 1f : 0.6f);
            }
            catch
            {
                return 0f;
            }
        }

        /// <summary>
        /// The rounds a buff's worth is counted for. One-round buffs last one round. Buffs spent by the next attack count
        /// ~2 rounds: that keeps a swift use before attacking (Perfect Strike before a full attack) above the quick-action
        /// threshold. ★ v0.3.19 (test9): a buff gone after its owner's next roll of any kind (Guidance: +1 on one attack,
        /// save or check) is one use - one round.
        /// </summary>
        /// <summary>
        /// ★ v0.3.30 test 1: what the buffs <paramref name="replaced"/> on <paramref name="ally"/> (the ones the cast removes) do for
        /// it now, each appraised without its own bonus. False when any of them cannot be read.
        /// </summary>
        private static bool ReplacedWorth(TacticalContext ctx, AbilityData ability, AbilityProfile profile,
                                          List<Kingmaker.UnitLogic.Buffs.Buff> replaced, UnitEntityData ally, out float worth)
        {
            worth = 0f;
            foreach (var r in replaced)
            {
                if (r?.Blueprint == null) return false;
                var lost = AppraiseHeldBuff(ctx, ability, profile, new List<Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff> { r.Blueprint }, ally, r);
                if (lost == null || !lost.Modelled) return false;
                worth += Math.Max(0f, lost.Value);
            }
            return true;
        }

        /// <summary>★ v0.3.30 test 1: once a fight per caster and ability, why a unique buff stays where it is.</summary>
        private static void UniqueKeptNote(UnitEntityData caster, AbilityData ability, UnitEntityData holder, string why) =>
            ReportOnce($"unique-kept|{CombatMemory.Fight}|{caster.UniqueId}|{CombatMemory.AbilityKey(ability)}",
                () => $"[Buff] {caster.CharacterName}: {ability.Name} [{CombatMemory.AbilityKey(ability)}] stays on {holder.CharacterName} (unique buff: {why})");

        private static float BuffRounds(AbilityProfile profile, float expectedRounds) =>
            profile.BuffsLastOneRound || profile.BuffsSpentByRoll ? 1f
            : profile.BuffsSpentByAttack ? Math.Min(expectedRounds, 2f)
            : profile.HasLongBuff ? expectedRounds : Math.Min(expectedRounds, 3f);

        /// <summary>
        /// ★ v0.3.2: 0..1 combat worth of the best of <paramref name="buffs"/> on <paramref name="recipient"/>, from the
        /// buff's components (BuffEffectAnalyzer, shared with real-time) and stacking with what the recipient already has
        /// (BuffStackingAnalyzer: e.g. Mage Armor under real armor). Effects the analyzer does not recognise count 0.5 for
        /// renewable abilities and 0 for consumables (an item is gone once used), and items need a clear combat effect.
        /// </summary>
        private static float BuffQuality(AbilityData ability, AbilityProfile profile,
                                         List<Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff> buffs, UnitEntityData recipient,
                                         bool held = false)
        {
            bool item = ability.SourceItem != null;
            float best = 0f;
            foreach (var buff in buffs)
            {
                // Descriptor-based stacking only (BuffStackingAnalyzer.WouldBeEffective also matches names: "shield").
                // ★ v0.3.30 test 1: not for a recipient holding the buff already (what it would lose: the buff is its own bonus).
                if (!held && !BuffStackingAnalyzer.Analyze(buff, recipient).IsEffective) continue;
                var analysis = BuffEffectAnalyzer.Analyze(buff);
                // ★ v0.3.3: a day-long buff with no recognisable combat effect is a "used today" marker (Treat Affliction:
                // "you can treat each character only once per day"), not a buff.
                if (!analysis.Recognized && profile.IsDayLong(buff)) continue;
                // ★ v0.3.4: an enchanting ability's buff is often an empty carrier while the enchantment itself is applied
                // by the ability's actions (Spirit Weapon Enchantment: "Components=[NoComponents]", valued 0.1 in 0.3.3).
                // ★ v0.3.28 (codex review): share the existing fallback with ProfileAudit. Keep resource queries lazy:
                // recognized effects/enchant carriers do not need one, nor an unread component on an item.
                bool harmfulFactActions = !analysis.Recognized && !profile.Enchants &&
                                          AbilityProfile.HasHarmfulFactActions(buff);
                bool limited = !analysis.Recognized && !profile.Enchants && !harmfulFactActions &&
                               !(analysis.OnlyUnrecognized && item) && SpendsLimitedUse(ability);
                float q = ValueModel.BuffFallbackQuality(analysis.Recognized, analysis.CombatValue, profile.Enchants,
                                                         analysis.OnlyUnrecognized, limited, item, harmfulFactActions);
                // ★ v0.3.18 (test10): Strength helps weapon attacks in melee and carrying; little for an archer or caster
                // whose weapon does not add it (a composite bow does: the game's weapon rule decides).
                // ★ v0.3.18 (test11): and for an archer whose bow does add it, when the buff also costs Dexterity: Enlarge
                // Person's +1 damage against -1 to hit from Dexterity and -1 from size. It went to Aeiluvetar over a heal.
                // ★ v0.3.19 (test8): caster level and DC boosts help only a recipient that casts spells.
                if (analysis.SpellcastingOnly && !(recipient.Descriptor?.Spellbooks?.Any() ?? false)) q = 0f;
                if (analysis.StrengthOnly && (!CombatMath.StrengthAddsWeaponDamage(recipient) ||
                                              (analysis.DexterityPenalty && UsesRangedWeapon(recipient)))) q *= 0.2f;
                best = Math.Max(best, q);
            }
            return best;
        }

        /// <summary>★ v0.5.0 audit (HYG-01): drop retained entity/context caches at combat boundaries.</summary>
        internal static void ClearCombatCaches()
        {
            ForgetPartyHits();
            ReleaseAbilities.Clear();
            s_PartyEnergy.Clear();
            s_Strikes.Clear();
            ClearAnticipation();   // ★ v1.0.8
            s_ChainDamage.Clear();
            s_ChainDamageFrame = -1;
            s_ActiveEnemies = null;
            s_CoupDeGraceAllies = null;
            s_DeathCtx = null;
            s_LastDeathHarm = 0f;
        }

        /// <summary>★ v0.3.18 (test10): the caster's accepted burn and the dead units within the ability's area.</summary>
        private static void BurnSnapshot(UnitEntityData unit, AbilityProfile profile, out int burn, out int deadAround)
        {
            burn = 0;
            deadAround = 0;
            try { burn = unit.Get<Kingmaker.UnitLogic.Class.Kineticist.UnitPartKineticist>()?.AcceptedBurn ?? 0; } catch { }
            if (!profile.IsAoE) return;
            try
            {
                // ★ v0.5.0 audit (LOGIC-01): match ReadSoulHarvest's native EyePosition + LoS + targetability check.
                foreach (var other in Kingmaker.Designers.GameHelper.GetTargetsAround(unit.EyePosition, profile.AoERadius, checkLOS: true, includeDead: true))
                    if (other != null && other != unit && (other.Descriptor?.State?.IsDead ?? false))
                        deadAround++;
            }
            catch { }
        }

        /// <summary>
        /// What <paramref name="heal"/> HP restored to <paramref name="ally"/> (conscious, below full) is worth: the restoring
        /// part on the heal curve, and how much less likely it is to drop before its next turn. -1 when the ally is at or above
        /// its heal threshold (no restoring worth). Shared by heal spells and the heal a removed caster buff gives
        /// (coverage7 follow-ups: Abandon Flesh).
        /// </summary>
        private static float HealGain(TacticalContext ctx, AbilityData ability, UnitEntityData ally, float heal, out float restores,
                                      float pending = 0f)
        {
            restores = 0f;
            // ★ v0.5.50 review: HP another unit's heal is already bringing counts as there (real time).
            float hp = pending > 0f ? Mathf.Clamp01((CombatMath.RealHpBeforeDown(ally) + pending) / Math.Max(1, ally.MaxHP))
                                    : CombatMath.HpPercent(ally);
            float threshold = CombatMath.HealThreshold(ability, ctx.Settings);
            if (hp >= threshold) return -1f;

            // ★ v0.3.18 (B4b): restoring HP is worth more the further below the threshold the ally is, on one
            // continuous curve that reaches 0 at the threshold (ValueModel.HealPerHp). The danger of dropping is
            // the drop-chance term below, and only there: 0.3.17 also counted it here (x1.25 when engaged, x1 / x2
            // / x3 by HP band), and a heal was the best-valued option of the logs (median 18-21, weapons 7-8).
            // ★ v0.3.17: a summon is worth half (AllyWorth) in this part too: at full HP Camellia walked into
            // Grease to heal a summoned Dretch, the restoring part valued like a companion's (log 06aebf2d).
            restores = heal * ValueModel.HealPerHp(hp, threshold) * (IsSummon(ally) ? ValueModel.SummonFactor : 1f);
            // ★ v0.3.27 (0.3.26 log): a summon about to vanish gets nothing from HP it will not live to use.
            if (IsSummon(ally)) restores *= Math.Min(1f, RoundsInFight(ctx, ally) / Math.Max(1f, ctx.ExpectedRounds));
            float gain = restores;

            // ★ v0.3.9: how much less likely the ally is to drop before its next turn. Lann at 25 % HP valued his
            // potion at 5.9 against a 7.6 full attack, shot, and went down; the heal ignored who could hit him.
            float danger = IncomingDamage(ctx, ally);
            if (danger > 0f)
            {
                float standing = Math.Max(1f, CombatMath.HpBeforeDown(ally) + pending);
                float before = Mathf.Exp(-standing / danger);
                float after = Mathf.Exp(-(standing + heal) / danger);
                gain += (before - after) * AllyWorth(ctx, ally);
            }
            return gain;
        }

        /// <summary>
        /// ★ v0.3.4: the "dispel" fallback needs a target: an enemy with a spell buff to strip (Dispel Magic), or an ally with
        /// a harmful effect. Treat Affliction kept a 2.0 "dispel" option on Orvath with nothing to treat in 0.3.3.
        /// </summary>
        private static bool HasSomethingToDispel(UnitEntityData caster, UnitEntityData target, AbilityProfile profile, float horizon)
        {
            if (target?.Buffs == null || !DispelTargetsUnits(profile)) return false;
            try
            {
                bool enemy = caster.IsEnemy(target);
                foreach (var buff in target.Buffs.Enumerable)
                {
                    // ★ suppressed buffs (slice C2, follow-up F3): what is suppressed for the rest of the horizon does nothing.
                    if (!(BuffSuppression.ActiveShare(buff, horizon) > 0f)) continue;
                    bool harmful = buff.Blueprint.Harmful ||
                                   (buff.MaybeContext?.MaybeCaster != null && buff.MaybeContext.MaybeCaster.IsEnemy(target));
                    if (harmful && !enemy && AbilityProfile.ActsOnlyBetweenFights(buff.Blueprint)) continue;   // ★ v1.0.3: cured after the fight
                    // ★ v0.3.24 (v0.3.23 logs): only what this ability can take off. Any harmful buff counted, so Treat
                    // Affliction (a dispel limited to afflictions) was valued 2.0 on everyone entangled or slowed, and
                    // Aeiluvetar spent a turn on it on Orvath (turn-based fight 13, R4).
                    if (!enemy && harmful && CanRemove(profile, buff, caster == target)) return true;
                    if (enemy && profile.Dispels && !harmful && buff.Blueprint.IsFromSpell && CanRemove(profile, buff, caster == target)) return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// ★ v0.3.24: whether the ability's dispel or removal actions can take <paramref name="buff"/> off: the game's own
        /// ContextActionDispelMagic.TryDispelBuff filters (not dispellable, hidden, from spells or not, schools and
        /// descriptor; the dispel check itself is left to chance), or a named buff or descriptor removal. An ability
        /// with neither kind of action read is not filtered (as before).
        /// </summary>
        private static bool CanRemove(AbilityProfile profile, Kingmaker.UnitLogic.Buffs.Buff buff, bool targetIsCaster)
        {
            try
            {
                if (!DispelTargetsUnits(profile)) return false;
                // Caster-only removals are a known filter. Their named buff counts only on the caster, never
                // on an unrelated scoring recipient. Helpful removals are charged separately as a loss.
                bool namedCasterRemoval = targetIsCaster && buff != null && profile.CasterRemovedBuffs.Contains(buff.Blueprint);
                if (profile.DispelActions.Count == 0 && !profile.RemovesAnything)
                    return profile.CasterRemovedBuffs.Count == 0 || namedCasterRemoval;
                if (namedCasterRemoval || profile.DispelActions.Any(d => DispelCanTake(d, buff))) return true;
                if (profile.RemovedBuffs.Contains(buff.Blueprint)) return true;
                var descriptor = buff.MaybeContext?.SpellDescriptor ?? Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.None;
                return profile.RemovedDescriptors != Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.None &&
                       (profile.RemovedDescriptors & descriptor) != Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.None;
            }
            catch { return true; }
        }

        private static readonly System.Reflection.FieldInfo DispelBuffTypeField =
            HarmonyLib.AccessTools.Field(typeof(Kingmaker.UnitLogic.Mechanics.Actions.ContextActionDispelMagic), "m_BuffType");

        private static bool DispelCanTake(Kingmaker.UnitLogic.Mechanics.Actions.ContextActionDispelMagic dispel, Kingmaker.UnitLogic.Buffs.Buff buff)
        {
            if (buff.IsNotDispelable || buff.HiddenInInspector) return false;
            int buffType = 0;   // All, FromSpells, NotFromSpells
            try { if (DispelBuffTypeField != null) buffType = Convert.ToInt32(DispelBuffTypeField.GetValue(dispel)); } catch { }
            if (buffType == 1 && !buff.IsFromSpell || buffType == 2 && buff.IsFromSpell) return false;
            var context = buff.MaybeContext;
            if (context == null) return dispel.Schools.Length == 0 && dispel.Descriptor.Value == Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.None;
            bool school = dispel.Schools.Length == 0 || dispel.Schools.Contains(context.SpellSchool);
            bool descriptor = dispel.Descriptor.Value == Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.None ||
                              (dispel.Descriptor.Value & context.SpellDescriptor) != Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.None;
            return dispel.CheckSchoolOrDescriptor ? school || descriptor : school && descriptor;
        }

        private static bool CanReceivePotion(UnitEntityData unit, UnitEntityData target) =>
            target != null && PotionHandoffRules.CanReceive(target == unit, unit.IsEnemy(target), IsSummon(target));

        private static ActionSlot SlotOf(AbilityData ability)
        {
            if (ability.RequireFullRoundAction) return ActionSlot.FullRound;
            // UnitUseAbility uses RuntimeActionType (metamagic such as Quicken changes it), so must we.
            switch (ability.RuntimeActionType)
            {
                case UnitCommand.CommandType.Free: return ActionSlot.Free;
                case UnitCommand.CommandType.Swift: return ActionSlot.Swift;
                case UnitCommand.CommandType.Move: return ActionSlot.Move;
                default: return ActionSlot.Standard;
            }
        }

        /// <summary>Only the direct activation is subject to the item's native UMD check.</summary>
        private static float ConsumableDeliveryChance(TacticalContext ctx, AbilityData ability) =>
            ability.SourceItem is ItemEntityUsable ? CombatMath.UseMagicDeviceChance(ability, ctx.Unit) : 1f;

        private static int SlotCostRank(ActionSlot slot)
        {
            switch (slot)
            {
                case ActionSlot.Free: return BookCopyRules.SlotFree;
                case ActionSlot.Swift: return BookCopyRules.SlotSwift;
                case ActionSlot.Move: return BookCopyRules.SlotMove;
                case ActionSlot.FullRound: return BookCopyRules.SlotFullRound;
                default: return BookCopyRules.SlotStandard;
            }
        }

        private static bool SlotAffordableNow(TacticalContext ctx, ActionSlot slot)
        {
            switch (slot)
            {
                case ActionSlot.Free: return true;
                case ActionSlot.Swift: return ctx.HasSwift;
                case ActionSlot.Move: return ctx.HasMove || ctx.HasStandard;
                case ActionSlot.Standard: return ctx.HasStandard;
                case ActionSlot.FullRound: return ctx.HasFullRound;
                default: return true;
            }
        }

        /// <summary>Decision-local index of spellbook copies. Native availability is read only for a matching item.</summary>
        private static bool HasAvailableBookCopy(TacticalContext ctx, AbilityData item) =>
            HasAvailableBookCopy(ctx, item, AbilityProfile.Get(item), out _);

        /// <summary>
        /// ★ v0.5.0 audit (LOGIC-03): preserves the author's "slots before items" policy while letting an item through
        /// when it is strictly better: faster action slot or slot unaffordable right now, strictly higher CL or DC,
        /// or when the spellbook copy is subject to Conservative (Progressive) withholding this fight (deferred until
        /// after ApplyProgressive in Decide).
        /// </summary>
        private static bool HasAvailableBookCopy(TacticalContext ctx, AbilityData item, AbilityProfile profile, out bool deferUntilProgressive)
        {
            deferUntilProgressive = false;
            if (!(item.SourceItem is ItemEntityUsable source) || ctx.AllowedAbilities == null) return false;
            switch (source.Blueprint.Type)
            {
                case UsableItemType.Potion:
                case UsableItemType.Scroll:
                case UsableItemType.Wand: break;
                default: return false;
            }

            if (ctx.BookCopies == null)
            {
                ctx.BookCopies = new Dictionary<BlueprintAbility, List<AbilityData>>();
                foreach (var book in ctx.AllowedAbilities)
                {
                    // ★ v1.0.8 review2: a shadow copy is not the spell a scroll holds: half of it may be disbelieved.
                    if (book.Spellbook == null || book.SourceItem != null || book.StickyTouch != null || book.ShadowSpellSettings != null) continue;
                    if (!ctx.BookCopies.TryGetValue(book.Blueprint, out var copies))
                        ctx.BookCopies.Add(book.Blueprint, copies = new List<AbilityData>());
                    copies.Add(book);
                }
            }
            if (!ctx.BookCopies.TryGetValue(item.Blueprint, out var matching)) return false;

            int itemSlotRank = SlotCostRank(SlotOf(item));
            var itemParams = CombatMath.ParamsOf(item);
            int itemCl = itemParams?.CasterLevel ?? 0;
            int itemDc = itemParams?.DC ?? 0;
            bool progressiveOffensive = ctx.Settings?.SpellPolicy == SpellResourcePolicy.Progressive && profile != null &&
                                        (profile.DealsDamage || profile.Control != CCType.None || profile.ControlStrength != ControlStrength.None ||
                                         profile.TargetBuffs.Any(b => b != null && b.Harmful));

            foreach (var copy in matching)
            {
                var copyProfile = AbilityProfile.Get(copy);
                bool copyAllowed = !AbilityClassifier.IsBlacklistedForCombat(copy, valuedByEffect: true) &&
                                   PureMagePolicy.AllowsAbility(ctx.Settings, copy, copyProfile) &&
                                   MagicFusionPolicy.AllowsBookCopy(ctx.Settings, copy, copyProfile);
                var copySlot = SlotOf(copy);
                bool copyAffordable = SlotAffordableNow(ctx, copySlot);
                var copyParams = copy.IsAvailable && copyAllowed ? CombatMath.ParamsOf(copy) : null;
                int copyCl = copyParams?.CasterLevel ?? 0;
                int copyDc = copyParams?.DC ?? 0;
                bool mayBeWithheld = progressiveOffensive && ProgressiveGate.EffectiveSlotLevel(copy) > 0;
                if (BookCopyRules.SlotCopyDominatesItem(copy.IsAvailable, copyAllowed, copyAffordable,
                        SlotCostRank(copySlot), itemSlotRank, copyCl, itemCl, copyDc, itemDc, mayBeWithheld, out bool defer))
                    return true;
                if (defer) deferUntilProgressive = true;
            }
            return false;
        }

        private static List<Candidate> FilterDeferredBookCopyItems(TacticalContext ctx, List<Candidate> usable)
        {
            if (usable == null || usable.Count == 0 || !usable.Any(c => c.DeferredBookCopy)) return usable;
            var filtered = new List<Candidate>(usable.Count);
            foreach (var c in usable)
            {
                if (!c.DeferredBookCopy || c.Ability == null) { filtered.Add(c); continue; }
                int itemSlotRank = SlotCostRank(c.Slot);
                var itemParams = CombatMath.ParamsOf(c.Ability);
                int itemCl = itemParams?.CasterLevel ?? 0;
                int itemDc = itemParams?.DC ?? 0;
                bool dominated = false;
                foreach (var b in usable)
                {
                    if (b.Kind != CandidateKind.Ability || b.Ability == null || b.Ability.SourceItem != null ||
                        b.Ability.Spellbook == null || b.Ability.Blueprint != c.Ability.Blueprint) continue;
                    var bp = CombatMath.ParamsOf(b.Ability);
                    if (BookCopyRules.SlotCopyDominatesItem(true, true, true,
                            SlotCostRank(b.Slot), itemSlotRank, bp?.CasterLevel ?? 0, itemCl, bp?.DC ?? 0, itemDc,
                            copyMayBeWithheldByPolicy: false, out _))
                    {
                        dominated = true;
                        break;
                    }
                }
                if (dominated)
                {
                    if (c.Witness >= 0) ctx.Unused?.Record(c.Witness, UnusedReason.SlotCopy);
                    continue;
                }
                filtered.Add(c);
            }
            return filtered;
        }

        private static float ArcaneDeliveryChance(TacticalContext ctx, AbilityData ability, bool explain)
        {
            try
            {
                // Runtime source/spellbook and held-touch exceptions are the game's decision, not a spell-name table.
                if (ctx?.Unit == null || ability == null || !ability.IsAffectedByArcaneSpellFailure) return 1f;
                if (!ctx.ArcaneCastingChance.HasValue)
                    ctx.ArcaneCastingChance = CombatMath.ArcaneCastingChance(ctx.Unit);
                float chance = ctx.ArcaneCastingChance.Value;
                if (explain && chance < 1f) ExplainArcaneChance(ctx, ability, chance);
                return chance;
            }
            catch (Exception ex)
            {
                try
                {
                    ReportOnce("arcane-eligibility|" + ex.GetType().Name,
                        $"[CastChance] native arcane applicability unavailable ({ex.GetType().Name}); retaining existing valuation");
                }
                catch { }
                return 1f;
            }
        }

        // Keep the diagnostic closure out of unaffected-ability/preview appraisal; format only the bounded actual note.
        private static void ExplainArcaneChance(TacticalContext ctx, AbilityData ability, float chance)
        {
            try
            {
                ReportOnce($"arcane-chance|{ctx.Unit.UniqueId}|{ability.Blueprint.AssetGuid}|{ctx.Round}", () =>
                    $"[CastChance] {ctx.Unit.CharacterName}: {ability.Name} appraisal uses native arcane spell failure {1f - chance:P0}; " +
                    $"expected spell benefit x{chance:F2}; movement and provoking costs retained");
            }
            catch { } // Diagnostic availability must not change the calculated chance.
        }

        private struct DeferredWalk
        {
            public UnitEntityData Target;
            public TargetWrapper Wrapper;
            public Vector3 AimAt;
            public float CastRange;
            public bool NeedLoS;
            public bool GuardedTouch;
            public float PreScore, WalkUpperBound;
            public string Why, InfusionNote, FriendlyFireNote;
            public bool FriendlyFireVeto, AimCounted;
            public float DeathTriggerHarm;
            public IReadOnlyCollection<UnitEntityData> GeometryRecipients;
            public float? GeometryChance;
            public List<InfusionHit> ScoredInfusionHits;
            public bool AimAffected, IsOffensive, HitsBoss;
            public int Order;
        }

        private static int CompareDeferredWalks(DeferredWalk a, DeferredWalk b)
        {
            int byBound = b.WalkUpperBound.CompareTo(a.WalkUpperBound);
            return byBound != 0 ? byBound : a.Order.CompareTo(b.Order);
        }

        /// <summary>
        /// The best target for this ability. ★ v0.3.7: with the Progressive policy also the best target the spell has a
        /// fair chance against and the best one that hits a boss, since the tier gate judges those (a spell whose
        /// highest-value target saves easily can still be the right tier against another enemy).
        /// </summary>
        private static IEnumerable<Candidate> EvaluateAbility(TacticalContext ctx, AbilityData ability,
                                                              UnitEntityData onlyTarget = null, bool valueActiveInfusions = true,
                                                              bool captureControlAims = false, bool ignorePolicy = false, int witness = -1)
        {
            var unused = witness >= 0 ? ctx.Unused : null;
            using var resistanceReads = CombatMath.MemoizeResistance();
            var none = Enumerable.Empty<Candidate>();
            // ★ user-ability-blacklist: every caller (focus re-aims, kinetic recovery) gets nothing for a blocked ability;
            // ignorePolicy only for the price of a held charge kept for the player (ReserveBlockedCharge).
            if (!ignorePolicy && UserAbilityPolicy.SourceOf(ctx.Blocks, ability) != BlockSource.None)
            { unused?.Record(witness, UnusedReason.Blocklist); return none; }
            var nativeMagus = ctx.Unit.Get<Kingmaker.UnitLogic.Parts.UnitPartMagus>();
            bool nativeWeaponCharge = !ignorePolicy && nativeMagus?.Spellstrike.Active == true && !nativeMagus.EldritchArcher &&
                ReferenceEquals(MagusMechanics.Held(ctx.Unit), ability) && MagusSpell(nativeMagus, ability);
            var profile = AbilityProfile.Get(ability);
            if (profile == null) { unused?.Record(witness, UnusedReason.Unread); return none; }
            // ★ v0.9.0 M4.3: the blast a delayed burst casts when its buff ends (Unholy Nimbus) is the game's to cast, not
            // an action of its own (TacticalEngine.DelayedBurst.cs).
            if (!ctx.ScoringExpiryPayload && IsExpiryPayload(ctx, ability, profile))
            { unused?.Record(witness, UnusedReason.ExpiryPayload); return none; }
            bool coup = IsCoupDeGrace(ability);
            ItemEntityWeapon coupWeapon = null;
            if (coup && !CoupDeGraceDelivery.TryWeapon(ctx.Unit, ability, out coupWeapon, out var coupFailure))
            {
                AbilityDiscovery.ReportOnce("coup-delivery|" + AbilityDiscovery.Key(ability),
                    () => $"[CoupReach] {ability.Name}: {coupFailure}; AI cast withheld");
                unused?.Record(witness, UnusedReason.CoupDelivery);
                return none;
            }
            // ★ Fusion F4: one admission rule (FusionWithheld), also read by the coverage audit.
            string fusionWithheld = FusionWithheld(ability, profile);
            if (fusionWithheld != null)
            {
                AbilityDiscovery.ReportOnce("fusion-unsupported|" + AbilityDiscovery.Key(ability),
                    () => profile.FusionUnsupported != null
                        ? $"[Fusion] {ability.Name}: {profile.FusionUnsupported}; unsupported forecast, cast withheld"
                        : $"[Fusion] {ability.Name}: {fusionWithheld} ({FusionWithheldDetail(ability, profile) ?? "unknown"}); cast withheld");
                unused?.Record(witness, UnusedReason.FusionWithheld);
                return none;
            }
            if (profile.Fusion != null)
                AbilityDiscovery.ReportOnce("fusion-model|" + AbilityDiscovery.Key(ability),
                    () => $"[Fusion] {ability.Name}: {profile.Fusion.Spell1.name} + {profile.Fusion.Spell2.name}; " +
                          $"delivery {profile.Blueprint.name}, shared save {profile.Save}, native level {profile.Fusion.SpellLevel}, " +
                          $"school {profile.Fusion.SpellSchool}, shape {profile.Fusion.SpellTargetType}");
            if (profile.SelectedBuffFloors.Count > 0)
                AbilityDiscovery.ReportOnce("value-selection|" + AbilityDiscovery.Key(ability),
                    () => $"[ValueSelection] {ability.Name}: common buff/fixed minimum duration only; longer selected outcome unpriced; " +
                          "ally checks retain the longer duration and possible refresh (first per configuration)");
            if (!PureMagePolicy.AllowsAbility(ctx.Settings, ability, profile))
            { unused?.Record(witness, UnusedReason.PureMage); return none; }
            if (!ignorePolicy && MagicFusionPolicy.WithholdBeforeEvaluation(ctx.Settings, ability, profile))
            { unused?.Record(witness, UnusedReason.MagicFusionOnly); return none; }
            // ★ v0.9.0 M4.3 (author request): Unholy Nimbus only when no ally it can affect can be in its blast.
            if (profile.DelayedControlBurst != null)
                return EvaluateDelayedBurst(ctx, ability, profile, onlyTarget, unused, witness);
            var targetingBlueprint = ability.GetDeliverBlueprint() ?? ability.Blueprint;

            var sourceItem = ability.SourceItem as ItemEntityUsable;
            var material = ability.SourceItem == null ? ConsumablePolicy.SpentMaterial(ability) : null;
            var pricedItem = sourceItem?.Blueprint ?? material;
            if (pricedItem != null && !ConsumablePolicy.IsAllowed(ability))
            { unused?.Record(witness, UnusedReason.ConsumablePolicy); return none; }
            bool deferBookCopy = false;
            if (!ignorePolicy && HasAvailableBookCopy(ctx, ability, profile, out deferBookCopy))
            { unused?.Record(witness, UnusedReason.SlotCopy); return none; }
            float itemDelivery = ConsumableDeliveryChance(ctx, ability);
            if (!(itemDelivery > 0f)) { unused?.Record(witness, UnusedReason.ConsumablePolicy); return none; }
            // A class ability may consume a usable item without activating it.
            bool spentMaterial = material != null;

            var slot = SlotOf(ability);
            var targets = new List<UnitEntityData>();
            bool handoff = ability.PotionForOther;
            // ★ v0.5.80 review: keep at least one quick-slot healing potion for the companion's own self-emergency.
            // ★ v0.5.80 review2 (author decision): except for a downed ally, who cannot drink its own (per target below).
            bool keepLastHealPotion = IsHealingPotionHandoff(ability, profile, ctx.Unit) &&
                PotionHandoffRules.KeepLastHealPotionForSelf(CountQuickSlotHealingPotions(ctx.Unit));
            if (keepLastHealPotion && ctx.DownedAllies.Count == 0)
            {
                unused?.Record(witness, UnusedReason.LastHealPotionReserved);
                return none;
            }
            bool selfOnly = ability.TargetAnchor == Kingmaker.UnitLogic.Abilities.Blueprints.AbilityTargetAnchor.Owner ||
                            ability.Range == AbilityRange.Personal;

            if (profile.IsCharge)
            {
                var charge = EvaluateCharge(ctx, ability);
                if (charge != null) unused?.Score(witness, charge.Value);
                else unused?.Record(witness, UnusedReason.NoApproach);
                return charge != null ? new[] { charge } : none;
            }
            if (profile.GriffonAttack != null) return EvaluateGriffonAttack(ctx, ability, profile, onlyTarget);
            if (profile.TeleportDelivery != null) return none;
            if (profile.IsResurrection)
            {
                if (profile.ResurrectionKillsAfter || !(ctx.Global?.UseResurrectionItems ?? false) || ctx.DeadAllies.Count == 0)
                {
                    unused?.Record(witness, profile.ResurrectionKillsAfter ? UnusedReason.NoGain : UnusedReason.ConsumablePolicy);
                    return none;
                }
                targets.AddRange(ctx.DeadAllies);
            }
            if (profile.IsAreaDismiss)
            {
                // ★ v0.8.0 review2 (author request): in-combat dismissal has its own setting, off by default.
                if (!(ctx.Global?.DismissPartyHazardsInCombat ?? false))
                {
                    unused?.Record(witness, UnusedReason.InCombatDismissOff);
                    return none;
                }
                return onlyTarget != null ? none : EvaluateAreaDismiss(ctx, ability, profile, slot, witness, unused, ignorePolicy);
            }

            bool progressive = ctx.Settings.SpellPolicy == SpellResourcePolicy.Progressive && ability.Spellbook != null &&
                               ability.SourceItem == null;
            var bosses = progressive && (ctx.Global?.ProgressiveBossBypass ?? true)
                ? ctx.Enemies.Where(ThreatAssessment.IsBoss).ToList() : new List<UnitEntityData>();
            string metamagic = MetamagicTag(ability);

            // Intent decides which side an ability may be aimed at: never a harmful spell on a friend just because the
            // blueprint allows targeting friends, never a purely helpful one on an enemy.
            // ★ v0.3.12: "harmful" includes what it applies (Entangle's Entangled buff), not only the blueprint's flag.
            // ★ v0.5.80 review: dispels flagged EffectOnAlly=Helpful (Dispel Magic, Greater (Area), Divine Dismissal) can
            // still strip enemy buffs when they allow enemy/point targeting.
            bool helpfulOnly = profile.HelpfulToAllies && !profile.HarmfulEffects && !profile.DealsDamage && !profile.Dispels;
            bool harmfulOnly = (profile.HarmfulEffects || profile.DealsDamage || profile.IsWeaponAttack || profile.Maneuvers.Count > 0) && !profile.HelpfulToAllies && profile.Heals.Count == 0;

            if (!profile.IsResurrection)
            {
                if (selfOnly)
                {
                    if (!harmfulOnly || profile.IsAoE || profile.ModActsFromCaster) targets.Add(ctx.Unit);
                }
                else
                {
                    // ★ v0.3.21 (verification audit): an area dispel aimed at the ground (Dispel Magic's area version) is aimed
                    // where an enemy stands, as harmful areas are; it was never offered.
                    if (!helpfulOnly && (targetingBlueprint.CanTargetEnemies ||
                                         (ability.CanTargetPoint && (profile.HarmfulEffects || profile.DealsDamage || profile.Dispels))))
                        targets.AddRange(ctx.Enemies);
                    // ★ coverage7 follow-ups: a point-only dispel ends area effects at its point (PointDispelValue): also aimed
                    // where an ally stands inside an area (AbilityProfile.TargetOn falls back to that point).
                    if (profile.Dispels && ability.CanTargetPoint && !DispelTargetsUnits(profile))
                        targets.AddRange(ctx.Allies.Where(AoeDangerAnalyzer.InAnyLiveArea));
                    // ★ coverage5: a helpful spell that may be aimed at another side and suppresses what holds an ally there
                    // (Unbreakable Heart: Compulsion) can free an ally under an enemy's control.
                    if (helpfulOnly && targetingBlueprint.CanTargetEnemies && ctx.TurnedAllies.Count > 0 && SuppressesOnRecipient(profile))
                        targets.AddRange(ctx.TurnedAllies);
                    if (!harmfulOnly && (targetingBlueprint.CanTargetFriends || targetingBlueprint.CanTargetSelf))
                        targets.AddRange(ctx.Allies.Where(a => a == ctx.Unit ? targetingBlueprint.CanTargetSelf : targetingBlueprint.CanTargetFriends));
                    // ★ v0.3.21 (verification audit): a helpful area that can only be aimed at the ground (Rainbow Dome, Circle of
                    // Clarity) is aimed where an ally stands (AbilityProfile.TargetOn falls back to that point); it had no side
                    // to be aimed at and was never offered.
                    else if (!harmfulOnly && ability.CanTargetPoint && !targetingBlueprint.CanTargetEnemies && profile.IsAoE &&
                             (profile.TargetBuffs.Count > 0 || profile.Heals.Count > 0 || profile.RemovesAnything || profile.RestoresStatsOrLevels))
                        targets.AddRange(ctx.Allies);
                    if (profile.Heals.Count > 0 && targetingBlueprint.CanTargetFriends && !ctx.Settings.NoAllyHealing)
                        targets.AddRange(ctx.DownedAllies);
                    // ★ v1.0.3 (user report 14): Breath of Life on a companion that died this round or the last.
                    if (profile.LastBreath != null && !ctx.Settings.NoAllyHealing)
                        foreach (var dead in ctx.DeadAllies)
                            if (CanTakeLastBreath(ability, ctx.Unit, dead)) targets.Add(dead);
                    // ★ v0.3.21 (verification audit): a harmful area that can only be centred on the caster without being
                    // "personal" (Rolling Thunder, Explosive Fervor, Crushing Presence, Rousing Retort): aimed at the caster like
                    // a personal area; it reaches the enemies around. It was never offered.
                    if (harmfulOnly && profile.IsAoE && targetingBlueprint.CanTargetSelf && !targetingBlueprint.CanTargetEnemies && !ability.CanTargetPoint)
                        targets.Add(ctx.Unit);
                }
            }

            // ★ v0.3.18 (AA-1): a summon that can only be aimed at a point (Summon Monster, Summon Nature's Ally) had no
            // target side at all and was never offered. It is aimed at a spot near the fight (SummonPoint) and scored as
            // the caster's own action.
            Vector3? summonPoint = null;
            if (!selfOnly && targets.Count == 0 && profile.Summons && ability.CanTargetPoint)
            {
                summonPoint = SummonPoint(ctx, ability, profile);
                if (summonPoint.HasValue) targets.Add(ctx.Unit);
            }

            if (targets.Count == 0) unused?.Record(witness, UnusedReason.NoTarget);
            var controlAims = StartControlAimDiagnostics(profile, captureControlAims);
            bool? abilityNeedsLos = null;
            Candidate best = null, bestViable = null, bestBoss = null;
            float? arcaneChance = null;
            // ★ v0.5.0 audit (PERF-01): hoist per-ability invariants above the target loop so pre-approach pruning can
            // reject sub-threshold items and zero-gain abilities before PlanApproach / 16-ring SpotSearch.
            float itemBar = ability.SourceItem == null && !spentMaterial ? 0f
                : spentMaterial || IsSpentItem(ability) ? MinSpentItemValue : QuickBar(slot, ability);
            bool hasCasterAura = profile.Auras.Count > 0;
            bool hasFearsomeness = profile.Intimidation != null && (ctx.Unit.Descriptor?.State?.Features?.HellknightFearsomeness ?? false);
            float minWalkBar = ignorePolicy ? itemBar : Math.Max(itemBar, MinMainValue);
            var distinctTargets = targets.Distinct().ToList();
            IProjectileArea sameOriginArea = null;
            List<DeferredWalk> deferredWalks = null;
            int targetOrder = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                if (pass == 1)
                {
                    if (deferredWalks == null || deferredWalks.Count == 0) break;
                    if (deferredWalks.Count > 1) deferredWalks.Sort(CompareDeferredWalks);
                }
                int passCount = pass == 0 ? distinctTargets.Count : deferredWalks.Count;
                for (int ti = 0; ti < passCount; ti++)
            {
                UnitEntityData target;
                TargetWrapper wrapper;
                BurstPlan burst = null;
                bool guardedTouch = false;
                bool needsMove = false;
                Disengage risk = null;
                Approach approach = null;
                float walkFactor = 1f;
                float castRange = 0f;   // ★ v0.3.70 P1: a teleport to the casting spot must end within it
                bool preScored = false;
                float value = 0f;
                string why = null;
                string infusionNote = null;
                IReadOnlyCollection<UnitEntityData> geometryRecipients = null;
                float? geometryChance = null;

                if (pass == 0)
                {
                    target = distinctTargets[ti];
                    if (onlyTarget != null && target != onlyTarget) continue;
                    if (handoff && !CanReceivePotion(ctx.Unit, target))
                    {
                        unused?.Record(witness, IsSummon(target) ? UnusedReason.ItemOnSummon : UnusedReason.NoTarget);
                        continue;
                    }
                    if (keepLastHealPotion &&
                        PotionHandoffRules.KeepLastHealPotionForSelf(1, recipientDowned: ctx.DownedAllies.Contains(target)))
                    {
                        unused?.Record(witness, UnusedReason.LastHealPotionReserved);
                        continue;
                    }
                    // ★ v1.0.3 review2 (author request): "Do not heal allies" is on and this would only do that.
                    if (OnlyWithheldHeal(ctx, ability, profile, target))
                    {
                        unused?.Record(witness, UnusedReason.NoAllyHealing);
                        continue;
                    }
                    // ★ v1.0.6 review2: "Do not buff allies" is on and this would only do that.
                    if (OnlyWithheldBuff(ctx, profile, target))
                    {
                        unused?.Record(witness, UnusedReason.NoAllyBuffing);
                        continue;
                    }
                    // ★ v0.5.50 review (author request): not to an ally that holds the same potion and can drink it.
                    if (handoff && RecipientDrinksOwn(target, ability))
                    {
                        unused?.Record(witness, UnusedReason.RecipientHoldsOwn);
                        continue;
                    }
                    // ★ v0.3.18 (test10) + v0.5.0 audit (PERF-01): no consumables on a summon - checked before PlanBurst
                    // and PlanApproach so wasted 16-ring SpotSearch never runs for a rejected summon target.
                    if (ability.SourceItem != null && target != ctx.Unit && !ctx.Unit.IsEnemy(target) && IsSummon(target))
                    { unused?.Record(witness, UnusedReason.ItemOnSummon); continue; }
                    // ★ v1.0.3 review4 (review3 log): an ally the game lets no command aim at (UnitCommand.CommandTargetUntargetable:
                    // a creature still appearing, one held in a pit). Haste, Profane Invocation and Bull's Strength on a Vrock just
                    // summoned were each cancelled by the game at once. It stays an ally for areas and numbers.
                    if (target != ctx.Unit && !ctx.Unit.IsEnemy(target) && UnitCommand.CommandTargetUntargetable(ctx.Unit, target))
                    { unused?.Record(witness, UnusedReason.NoTarget); continue; }
                    // Native factory uses a weapon only for an enemy. Helpful held touches retain normal ally delivery.
                    if (nativeWeaponCharge && ctx.Unit.IsEnemy(target)) continue;
                    guardedTouch = PureMagePolicy.IsActive(ctx.Settings) && SpellDelivery.IsPhysicalTouch(ability);
                    if (guardedTouch && ctx.Unit.IsEnemy(target))
                    { unused?.Record(witness, UnusedReason.PureMage); continue; }
                    wrapper = summonPoint.HasValue ? new TargetWrapper(summonPoint.Value) : AbilityProfile.TargetOn(ability, target);
                    if (wrapper == null || handoff && wrapper.Unit != target)
                    {
                        unused?.Record(witness, UnusedReason.NoTarget);
                        controlAims?.Record(target, null, "no native target wrapper");
                        continue;
                    }
                    // ★ burst aim (A1-A2): a burst that can hurt allies and lands after the cast goes off is aimed at the ground
                    // where this enemy will be when it lands (TacticalEngine.Burst.cs). The native point check decides.
                    if (!summonPoint.HasValue && wrapper.Unit != null && target != ctx.Unit && ctx.Unit.IsEnemy(target) &&
                        GroundAimBurst(ability, profile))
                    {
                        bool burstLos = abilityNeedsLos ?? (abilityNeedsLos = new UnitUseAbility(ability, wrapper).NeedLoS).Value;
                        burst = PlanBurst(ctx, ability, profile, target, burstLos);
                        var ground = new TargetWrapper(burst.Point);
                        if (ability.CanTarget(ground)) wrapper = ground;
                        else burst = null;
                        if (burst != null && BurstWatch.Refused(ctx.Unit, ability, burst.Point))
                        {
                            controlAims?.Record(target, null, "burst cancelled at this spot moments ago");
                            continue;
                        }
                    }

                    if (target != ctx.Unit && !summonPoint.HasValue)
                    {
                        float range;
                        if (coup)
                        {
                            if (!CoupDeGraceDelivery.TryRadius(ctx.Unit, ability, wrapper.Unit, coupWeapon, out range)) continue;
                        }
                        else if (!TryApproachRange(ctx.Unit, ability, wrapper.Unit, out range))
                        {
                            unused?.Record(witness, UnusedReason.NoApproach);
                            continue;
                        }
                        castRange = range;
                        // ★ v0.3.25 (test2 logs): the command's own rule (UnitUseAbility: no ILineOfSightIgnore component), read
                        // once per ability - a command was built for every target only to read it.
                        bool needLos = abilityNeedsLos ?? (abilityNeedsLos = new UnitUseAbility(ability, wrapper).NeedLoS).Value;
                        // ★ burst aim: a led ground point is where the cast is aimed; every other aim is at the target's spot.
                        Vector3 aimAt = burst != null ? burst.Point : target.Position;
                        if (!InRangeNow(ctx.Unit, aimAt, range, needLos) && !TouchFromHere(ctx, ability, target, range, needLos))
                        {
                            if (guardedTouch && !CriticalTouchHeal(ctx, ability, profile, target))
                            { unused?.Record(witness, UnusedReason.PureMage); continue; }
                            // ★ v0.3.16 (test3): the game measures range flat unless the height difference is over 1.5 m, then
                            // by the larger of the flat distance and half the height (GeometryUtils.MechanicsDistance). Within
                            // reach on the ground but not by that rule, the target is over twice the reach above or below (a
                            // ledge): a touch cannot reach it from this level. Camellia stepped 0.5 m towards such a Corrupted
                            // Mongrel and was still out of reach; in 0.3.15 a 0.0 m approach repeated until her turn ended.
                            if (ability.Blueprint.StickyTouch != null && HorizontalDistance(ctx.Unit.Position, target.Position) <= range * 0.9f)
                            {
                                controlAims?.Record(target, null, "touch height/reach restriction");
                                continue;
                            }
                            // ★ v0.3.23 (build2 logs): in real time walking is free (the game walks the unit to its target before
                            // a full-round action too): Seelah and Camellia stood beside a sleeping Neophyte Fighter for a minute
                            // with nothing better than 0.3 to do, their Coup de Grace never offered because it needed a walk.
                            bool walkable = slot == ActionSlot.Standard || CombatMemory.IsRealTime && slot == ActionSlot.FullRound;
                            if (!walkable || !ctx.HasMove || ctx.Distance(target) - range > ctx.MoveRange * 0.95f)
                            {
                                unused?.Record(witness, UnusedReason.NoApproach);
                                controlAims?.Record(target, null, "outside native range/LoS; no affordable approach");
                                continue;
                            }
                            if (EnemyMarkRules.BlockRangedMeleeMarkWalk(
                                    usesRangedWeapon: UsesRangedWeapon(ctx.Unit),
                                    targetIsEnemy: ctx.Unit.IsEnemy(target),
                                    castRangeMeters: range,
                                    dealsDamage: profile.DealsDamage,
                                    hasHardOrSoftControl: profile.ControlStrength >= ControlStrength.Soft || profile.Pit != null,
                                    hasManeuvers: profile.Maneuvers.Count > 0,
                                    dispels: profile.Dispels,
                                    isMarkOrMinorDebuff: profile.TargetBuffs.Count > 0 && profile.ControlStrength <= ControlStrength.Minor &&
                                        (!profile.HarmfulEffects || profile.IsOneShot)))
                            {
                                unused?.Record(witness, UnusedReason.NoApproach);
                                controlAims?.Record(target, null, "ranged unit will not walk into melee for a mark or minor debuff");
                                continue;
                            }
                            // ★ v0.5.0 audit (PERF-01): when ScoreAbility is provably invariant to castOrigin and walk time,
                            // score once before PlanApproach / 16-ring SpotSearch. Zero-gain, immune, friendly-fire-vetoed, and
                            // sub-itemBar targets (e.g. Demoralize on shaken/immune targets, Aid Another) skip approach search
                            // completely; positive targets reuse this exact score below with no second ScoreAbility call.
                            bool rtDisruptPossible = CombatMemory.IsRealTime && profile.DealsDamage &&
                                (profile.IsAoE || profile.Chain != null || CastingFor(ctx, target) != null);
                            if (ApproachPruningRules.CanScoreBeforeApproach(
                                    profile.IsProjectileArea, burst != null, profile.IsWeaponAttack,
                                    profile.HealsBurn, hasCasterAura, hasFearsomeness, rtDisruptPossible))
                            {
                                ctx.ScoredInfusionHits = IsOwnBlast(ctx.Unit.Get<Kingmaker.UnitLogic.Class.Kineticist.UnitPartKineticist>(), ability)
                                    ? new List<InfusionHit>() : null;
                                ctx.Burst = null;
                                IProjectileArea unusedArea = null;
                                using (AbilityProfile.AimedAt(wrapper))
                                    value = ScoreAbility(ctx, ability, profile, slot, target, wrapper, ctx.Unit.Position,
                                        out why, out infusionNote, out geometryRecipients, out geometryChance, valueActiveInfusions, pricedItem != null, ref unusedArea);
                                if (GameInterface.ModInterop.ContingencyWouldTake(ctx.Unit, ability, target)) continue;
                                if (!ignorePolicy && MagicFusionPolicy.WithholdScoredTarget(ctx.Settings, ctx.Unit, ability, profile, target, ctx.TurnedAllies.Contains(target), why))
                                {
                                    unused?.Record(witness, UnusedReason.MagicFusionOnly);
                                    continue;
                                }
                                bool deathPreSuppressed = ctx.DeathTriggerHarm > 0f && value <= 0f &&
                                    value + ctx.DeathTriggerHarm >= MinMainValue;
                                if (!deathPreSuppressed && ApproachPruningRules.ShouldSkipApproach(value, itemDelivery, itemBar))
                                {
                                    if (value <= 0f)
                                    {
                                        unused?.Record(witness, ctx.FriendlyFireVeto || ctx.FriendlyFireNote != null ? UnusedReason.FriendlyFire :
                                            !profile.HasDetectableEffect ? UnusedReason.Unread : UnusedReason.NoGain, value);
                                        controlAims?.Record(target, value, why, geometryRecipients, true);
                                    }
                                    else
                                    {
                                        unused?.Record(witness, UnusedReason.ItemBar, value * itemDelivery);
                                        controlAims?.Record(target, value * itemDelivery, "below item threshold before risks", geometryRecipients, true);
                                    }
                                    continue;
                                }
                                if (!(ctx.DeathTriggerHarm > 0f))
                                {
                                    if (!arcaneChance.HasValue) arcaneChance = ArcaneDeliveryChance(ctx, ability, captureControlAims);
                                    bool archerTouchPre = ctx.HasRangedWeapon && SpellDelivery.IsPhysicalTouch(ability) && ctx.Unit.IsEnemy(target);
                                    float walkUpper = ApproachPruningRules.WalkUpperBound(value, itemDelivery, arcaneChance.Value, archerTouchPre);
                                    if (ApproachPruningRules.ShouldSkipWalkBelowBar(walkUpper, minWalkBar))
                                    {
                                        if (itemBar > 0f && walkUpper < itemBar)
                                        {
                                            unused?.Record(witness, UnusedReason.ItemBar, walkUpper);
                                            controlAims?.Record(target, walkUpper, "below item threshold before risks", geometryRecipients, true);
                                        }
                                        else
                                        {
                                            unused?.Score(witness, walkUpper);
                                            controlAims?.Record(target, walkUpper, "below main threshold after walk discount", geometryRecipients, true);
                                        }
                                        continue;
                                    }
                                    bool preAimAffected = !(profile.IsAoE && target != ctx.Unit && ctx.Unit.IsEnemy(target)) || ctx.AimCounted;
                                    bool preOffensive = IsOffensive(why);
                                    bool preHitsBoss = progressive && bosses.Count > 0 && preOffensive &&
                                        ThreatAssessment.HitsBoss(wrapper.Unit, wrapper.Unit == null ? wrapper.Point : (Vector3?)null,
                                            profile, bosses, geometryRecipients);
                                    if (controlAims == null && !ApproachPruningRules.CanImproveWalkTargets(
                                            walkUpper, preAimAffected,
                                            best != null, best?.Value ?? 0f, best?.AimAffected ?? true,
                                            progressive, preOffensive,
                                            bestViable != null, bestViable?.Value ?? 0f, bestViable?.AimAffected ?? true,
                                            MinMainValue,
                                            preHitsBoss, bestBoss != null, bestBoss?.Value ?? 0f, bestBoss?.AimAffected ?? true))
                                        continue;
                                    (deferredWalks ?? (deferredWalks = new List<DeferredWalk>())).Add(new DeferredWalk
                                    {
                                        Target = target,
                                        Wrapper = wrapper,
                                        AimAt = aimAt,
                                        CastRange = range,
                                        NeedLoS = needLos,
                                        GuardedTouch = guardedTouch,
                                        PreScore = value,
                                        WalkUpperBound = walkUpper,
                                        Why = why,
                                        InfusionNote = infusionNote,
                                        FriendlyFireNote = ctx.FriendlyFireNote,
                                        FriendlyFireVeto = ctx.FriendlyFireVeto,
                                        AimCounted = ctx.AimCounted,
                                        DeathTriggerHarm = ctx.DeathTriggerHarm,
                                        GeometryRecipients = geometryRecipients,
                                        GeometryChance = geometryChance,
                                        ScoredInfusionHits = ctx.ScoredInfusionHits,
                                        AimAffected = preAimAffected,
                                        IsOffensive = preOffensive,
                                        HitsBoss = preHitsBoss,
                                        Order = targetOrder++
                                    });
                                    continue;
                                }
                                preScored = true;
                            }
                            needsMove = true;
                            // ★ v0.5.80 review2 (author request): healing scrolls and wands used on an ally walk as hand-overs do.
                            bool healHandoff = IsGuardedHealItemUse(ctx, ability, profile, target);
                            // ★ v0.3.13: walking up to cast can provoke too.
                            // ★ v0.3.17: around a harmful area when the straight approach walks into it (PlanApproach).
                            // ★ v0.5.80 review: healing-potion handoffs search for an unexposed side and are refused when unsafe.
                            approach = ResolveAbilityApproach(ctx, target, aimAt, range, needLos,
                                PlanApproach(ctx, target, range, alwaysExposure: true, avoidExposure: healHandoff));
                            if (approach == null)
                            {
                                unused?.Record(witness, UnusedReason.NoApproach);
                                controlAims?.Record(target, null, "line of sight blocked; no clear casting spot", geometryRecipients, true);
                                continue;
                            }
                            // ★ v0.3.23 (build3 logs): real time, the walk's time and the enemies who step into it (RealTimeWalk).
                            walkFactor = RealTimeWalk(ctx, target, WalkEndFor(approach, target), out var intercept);
                            risk = MergeRisk(approach.Risk?.Copy(), intercept);
                            if (healHandoff && !AllowHealItemApproach(ctx, target, risk, approach.Point))
                            {
                                unused?.Record(witness, UnusedReason.HandoffTooRisky);
                                controlAims?.Record(target, 0f, "healing item approach too risky", geometryRecipients, true);
                                continue;
                            }
                            if (guardedTouch && !SafeTouchApproach(ctx, approach, risk)) continue;
                        }
                    }
                }
                else
                {
                    var dw = deferredWalks[ti];
                    if (controlAims == null && !ApproachPruningRules.CanImproveWalkTargets(
                            dw.WalkUpperBound, dw.AimAffected,
                            best != null, best?.Value ?? 0f, best?.AimAffected ?? true,
                            progressive, dw.IsOffensive,
                            bestViable != null, bestViable?.Value ?? 0f, bestViable?.AimAffected ?? true,
                            MinMainValue,
                            dw.HitsBoss, bestBoss != null, bestBoss?.Value ?? 0f, bestBoss?.AimAffected ?? true))
                    {
                        if (!progressive && best != null && best.AimAffected) break;
                        continue;
                    }
                    target = dw.Target;
                    wrapper = dw.Wrapper;
                    castRange = dw.CastRange;
                    guardedTouch = dw.GuardedTouch;
                    preScored = true;
                    value = dw.PreScore;
                    why = dw.Why;
                    infusionNote = dw.InfusionNote;
                    geometryRecipients = dw.GeometryRecipients;
                    geometryChance = dw.GeometryChance;
                    ctx.FriendlyFireNote = dw.FriendlyFireNote;
                    ctx.FriendlyFireVeto = dw.FriendlyFireVeto;
                    ctx.AimCounted = dw.AimCounted;
                    ctx.DeathTriggerHarm = dw.DeathTriggerHarm;
                    ctx.ScoredInfusionHits = dw.ScoredInfusionHits;
                    needsMove = true;
                    bool healHandoff = IsGuardedHealItemUse(ctx, ability, profile, target);
                    approach = ResolveAbilityApproach(ctx, target, dw.AimAt, castRange, dw.NeedLoS,
                        PlanApproach(ctx, target, castRange, alwaysExposure: true, avoidExposure: healHandoff));
                    if (approach == null)
                    {
                        unused?.Record(witness, UnusedReason.NoApproach);
                        controlAims?.Record(target, null, "line of sight blocked; no clear casting spot", geometryRecipients, true);
                        continue;
                    }
                    walkFactor = RealTimeWalk(ctx, target, WalkEndFor(approach, target), out var intercept);
                    risk = MergeRisk(approach.Risk?.Copy(), intercept);
                    if (healHandoff && !AllowHealItemApproach(ctx, target, risk, approach.Point))
                    {
                        unused?.Record(witness, UnusedReason.HandoffTooRisky);
                        controlAims?.Record(target, 0f, "healing item approach too risky", geometryRecipients, true);
                        continue;
                    }
                    if (guardedTouch && !SafeTouchApproach(ctx, approach, risk)) continue;
                }

                // ★ burst aim: a cast that walks first lands that much later (real time; turn-based counts no walk time).
                if (burst != null && needsMove && burst.RealTime)
                    burst.Walk = BurstRules.WalkSeconds(ctx.Distance(target), burst.Range, ctx.Unit.CurrentSpeedMps);

                if (!preScored)
                {
                    ctx.ScoredInfusionHits = IsOwnBlast(ctx.Unit.Get<Kingmaker.UnitLogic.Class.Kineticist.UnitPartKineticist>(), ability)
                        ? new List<InfusionHit>() : null;
                    ctx.Burst = burst;   // ★ burst aim: the forecast reads it (BurstFor); one ScoreAbility call only
                    try
                    {
                        IProjectileArea walkArea = null;
                        using (AbilityProfile.AimedAt(wrapper))   // ★ v0.3.18 (test10): conditions see the real main target
                            value = needsMove
                                ? ScoreAbility(ctx, ability, profile, slot, target, wrapper, approach?.Point ?? ctx.Unit.Position,
                                    out why, out infusionNote, out geometryRecipients, out geometryChance, valueActiveInfusions, pricedItem != null, ref walkArea)
                                : ScoreAbility(ctx, ability, profile, slot, target, wrapper, ctx.Unit.Position,
                                    out why, out infusionNote, out geometryRecipients, out geometryChance, valueActiveInfusions, pricedItem != null, ref sameOriginArea);
                    }
                    finally { ctx.Burst = null; }
                }
                if (GameInterface.ModInterop.ContingencyWouldTake(ctx.Unit, ability, target)) continue;
                if (!ignorePolicy && MagicFusionPolicy.WithholdScoredTarget(ctx.Settings, ctx.Unit, ability, profile, target, ctx.TurnedAllies.Contains(target), why))
                {
                    unused?.Record(witness, UnusedReason.MagicFusionOnly);
                    continue;
                }
                string friendlyFire = ctx.FriendlyFireNote;
                string turnedNote = null;
                // ★ v0.3.28 test 12: a cone that catches allies, cast from where the caster stands, is also tried turned past
                // them (aimed at a point, TacticalEngine.ConeAim.cs); the better of the two aims is offered.
                // ★ Fusion coverage C4: a line, cast from where the caster stands, is also tried turned past the allies it
                // catches or along other enemies (TacticalEngine.LineAim.cs), the same way.
                TargetWrapper turned = null;
                if ((friendlyFire != null || ctx.FriendlyFireVeto) && !needsMove && profile.IsProjectileCone)
                    turned = ConeAimPastAllies(ctx, ability, profile, target, geometryRecipients, out turnedNote, sameOriginArea as ProjectileCone.Query);
                else if (!needsMove && profile.IsProjectileLine)
                    turned = LineAimAlong(ctx, ability, profile, target, geometryRecipients, out turnedNote, sameOriginArea as ProjectileLine.Query);
                if (turned != null)
                {
                    var straightHits = ctx.ScoredInfusionHits;
                    bool straightCounted = ctx.AimCounted, straightVeto = ctx.FriendlyFireVeto;
                    float straightHarm = ctx.DeathTriggerHarm;
                    ctx.ScoredInfusionHits = straightHits == null ? null : new List<InfusionHit>();
                    float turnedValue;
                    string turnedWhy, turnedInfusion;
                    IReadOnlyCollection<UnitEntityData> turnedRecipients;
                    float? turnedChance;
                    using (AbilityProfile.AimedAt(turned))
                        turnedValue = ScoreAbility(ctx, ability, profile, slot, target, turned, ctx.Unit.Position,
                            out turnedWhy, out turnedInfusion, out turnedRecipients, out turnedChance, valueActiveInfusions, pricedItem != null, ref sameOriginArea);
                    if (turnedValue > value)
                    {
                        wrapper = turned;
                        value = turnedValue;
                        why = turnedWhy;
                        infusionNote = turnedInfusion;
                        geometryRecipients = turnedRecipients;
                        geometryChance = turnedChance;
                        friendlyFire = ctx.FriendlyFireNote;
                    }
                    else
                    {
                        ctx.ScoredInfusionHits = straightHits;
                        ctx.AimCounted = straightCounted;
                        // ★ v1.0.7: the kept aim's own death harm and veto too; the refused aim's stood in the candidate.
                        ctx.FriendlyFireVeto = straightVeto;
                        ctx.FriendlyFireNote = friendlyFire;
                        ctx.DeathTriggerHarm = straightHarm;
                        turnedNote = null;
                    }
                }
                // ★ Fusion coverage C4 (author-approved movement): a line that would catch more enemies from a spot within this
                // move walks there first (TacticalEngine.LineAim.cs) when that beats casting from here, walk paid for.
                string lineUpNote = null;
                bool lineUpWalk = false;
                if (profile.IsProjectileLine && !summonPoint.HasValue && value > 0f && target != ctx.Unit && ctx.Unit.IsEnemy(target) &&
                    (slot == ActionSlot.Standard || CombatMemory.IsRealTime && slot == ActionSlot.FullRound))
                {
                    bool lineLos = abilityNeedsLos ?? (abilityNeedsLos = new UnitUseAbility(ability, wrapper).NeedLoS).Value;
                    var lineUp = LineUpFor(ctx, ability, profile, target, ability.GetApproachDistance(target), lineLos);
                    var upAim = lineUp != null ? AbilityProfile.TargetOn(ability, target) : null;
                    if (upAim != null)
                    {
                        float upWalk = RealTimeWalk(ctx, target, lineUp.Spot, out var upIntercept);
                        var upRisk = MergeRisk(lineUp.Risk?.Copy(), upIntercept);
                        var hereHits = ctx.ScoredInfusionHits;
                        bool hereCounted = ctx.AimCounted;
                        string hereFriendly = ctx.FriendlyFireNote;
                        bool hereVeto = ctx.FriendlyFireVeto;
                        float hereHarm = ctx.DeathTriggerHarm;
                        ctx.ScoredInfusionHits = hereHits == null ? null : new List<InfusionHit>();
                        float upValue;
                        string upWhy, upInfusion;
                        IReadOnlyCollection<UnitEntityData> upRecipients;
                        float? upChance;
                        IProjectileArea lineUpArea = null;
                        using (AbilityProfile.AimedAt(upAim))
                            upValue = ScoreAbility(ctx, ability, profile, slot, target, upAim, lineUp.Spot,
                                out upWhy, out upInfusion, out upRecipients, out upChance, valueActiveInfusions, pricedItem != null, ref lineUpArea);
                        float hereNet = ValueModel.WalkedNet(value, needsMove, walkFactor, risk?.StopChance ?? 0f, risk?.Cost ?? 0f);
                        float upNet = ValueModel.WalkedNet(upValue, true, upWalk, upRisk?.StopChance ?? 0f, upRisk?.Cost ?? 0f);
                        if (ValueModel.LineUpWorthIt(hereNet, upNet))
                        {
                            needsMove = true;
                            approach = new Approach { Point = lineUp.Spot, Risk = lineUp.Risk };
                            risk = upRisk;
                            walkFactor = upWalk;
                            wrapper = upAim;
                            value = upValue;
                            why = upWhy;
                            infusionNote = upInfusion;
                            geometryRecipients = upRecipients;
                            geometryChance = upChance;
                            friendlyFire = ctx.FriendlyFireNote;
                            turnedNote = null;
                            lineUpWalk = true;
                            lineUpNote = $"lines up {lineUp.Near.CharacterName} and {target.CharacterName}: {lineUp.Enemies} enemies " +
                                         $"from {HorizontalDistance(ctx.Unit.Position, lineUp.Spot):F1} m away ({upNet:F1} vs {hereNet:F1} here)";
                        }
                        else
                        {
                            ctx.ScoredInfusionHits = hereHits;
                            ctx.AimCounted = hereCounted;
                            ctx.FriendlyFireNote = hereFriendly;
                            ctx.FriendlyFireVeto = hereVeto;
                            ctx.DeathTriggerHarm = hereHarm;
                        }
                    }
                }
                // ★ v1.0.3 (user report 11): a party area walks to where it reaches more allies first (TacticalEngine.GatherCast.cs).
                if (!needsMove && value > 0f && !summonPoint.HasValue && burst == null && GathersParty(ctx, profile, slot, target))
                {
                    var gatherAt = GatherFor(ctx, ability, profile, slot, value, valueActiveInfusions, pricedItem != null,
                        out float gatherValue, out float gatherWalk, out var gatherRisk, out string gatherWhy);
                    if (gatherAt != null)
                    {
                        needsMove = true;
                        approach = new Approach { Point = gatherAt.Spot, Risk = gatherAt.Risk };
                        risk = gatherRisk;
                        walkFactor = gatherWalk;
                        lineUpNote = $"reaches {gatherAt.Allies} allies instead of {gatherAt.AlliesHere}, " +
                                     $"{HorizontalDistance(ctx.Unit.Position, gatherAt.Spot):F1} m away";
                        value = gatherValue;
                        why = gatherWhy;
                        lineUpWalk = true;
                    }
                }
                if ((turned != null || lineUpWalk) && !ignorePolicy &&
                    MagicFusionPolicy.WithholdScoredTarget(ctx.Settings, ctx.Unit, ability, profile, target, ctx.TurnedAllies.Contains(target), why))
                {
                    unused?.Record(witness, UnusedReason.MagicFusionOnly);
                    continue;
                }
                // ★ v0.3.28 test 12: a cone that needs a walk first walks to the spot it was priced from and is aimed on the
                // next decision. Issued as one command, the game stopped as soon as the target was in range - up to 1.6 m
                // short of that spot - and the cone left from further back: allies fighting in front of the caster were
                // behind its tip in the appraisal and inside it for real (test 11: Seelah and Camellia).
                bool coneWalk = needsMove && approach != null && profile.IsProjectileArea;   // ★ C4: and a line
                float approachArrival = approach?.Arrival ?? 0f;
                bool moveFirst = approach?.Detours == true || coneWalk || lineUpWalk;
                if (moveFirst && approach != null)
                {
                    float moveDist = HorizontalDistance(ctx.Unit.Position, approach.Point);
                    if (!ClearSightStepRules.IsEffectiveMoveFirst(moveDist, approachArrival))
                    {
                        if (moveDist > ClearSightStepRules.TightMoveFirstArrival + ClearSightStepRules.MoveFirstEffectiveMargin)
                            approachArrival = ClearSightStepRules.TightMoveFirstArrival;
                        else if (coneWalk || approach.Around != null || approach.SightDetour)
                        {
                            unused?.Record(witness, UnusedReason.NoApproach);
                            controlAims?.Record(target, null, "casting spot within arrival tolerance but target out of range/LoS");
                            continue;
                        }
                        else
                            moveFirst = false;
                    }
                }
                float abilityDeathHarm = ctx.DeathTriggerHarm;
                bool deathSuppressed = value <= 0f && abilityDeathHarm > 0f && value + abilityDeathHarm >= MinMainValue;
                bool infusionProspect = value <= 0f && ctx.ScoredInfusionHits?.Count > 0 && !needsMove &&
                    (ctx.Global?.AiManagesToggles ?? true) && ctx.InfusionProspects.Count < InfusionSearchBudget.MaxAims;
                if (value <= 0f && !infusionProspect && !deathSuppressed)
                {
                    unused?.Record(witness, ctx.FriendlyFireVeto || friendlyFire != null ? UnusedReason.FriendlyFire :
                        !profile.HasDetectableEffect ? UnusedReason.Unread : UnusedReason.NoGain, value);
                    controlAims?.Record(target, value, why, geometryRecipients, needsMove);
                    continue;
                }
                float scored = value;
                // ★ v0.3.18: an area that can only be aimed at a creature (not at the ground) is applied to that creature
                // first; its spell resistance or immunity stops the whole area (AbilityProfile.TargetOn).
                if (profile.IsAoE && !profile.SelectsTargets && wrapper.Unit != null && wrapper.Unit != ctx.Unit)
                {
                    float aimPass = CombatMath.SpellResistancePass(ctx.Unit, wrapper.Unit, ability);
                    if (aimPass <= 0f)
                    {
                        controlAims?.Record(target, 0f, "main recipient blocks area by SR/immunity", geometryRecipients, needsMove);
                        continue;
                    }
                    value *= aimPass;
                }
                // ★ v0.3.17 (test3): does the aimed enemy itself get any of the value, or only the others in the area?
                bool aimAffected = !(profile.IsAoE && target != ctx.Unit && ctx.Unit.IsEnemy(target)) || ctx.AimCounted;
                value *= itemDelivery;
                // ★ v0.3.18 (test10): an item is spent for good - not for a sliver of value (healing potions were drunk for
                // 0.8-1.4, Lann drank five Cure Light Wounds in one fight). The bar of a quick action, whatever its slot.
                // ★ v0.3.19 (test7): one that is used up (potion, scroll, wand charge) needs more: Seelah drank a Cure
                // Moderate Wounds potion at 64 % HP for 3.7 (0.3.19-test6 real-time log, fight 1).
                // ★ v0.3.19 (test8): not for a heal - the player's potion threshold says when, the drop chance whether
                // now (the bar would block a potion just under the threshold for a front-liner about to be dropped).
                // ★ v0.3.19 (test9): an item that is not spent (a ring's free action) has a free action's bar.
                // ★ v0.3.20 (audit VAL-001): applied to what is left after the walk, the attacks of opportunity and the
                // concentration check (below) - it was checked before them, so an item could clear the bar and be used for
                // what remained once its risks were paid.
                // ★ v0.3.23 (bombs task): and one spent as the material component (spentMaterial, above).
                // ★ v0.3.25 (test1 logs): heals too - a front-liner about to drop clears it by the drop-chance part of its heal,
                // which is not discounted (above); a top-up in an easy fight does not.
                if (value < itemBar)
                {
                    unused?.Record(witness, UnusedReason.ItemBar, value);
                    controlAims?.Record(target, value, "below item threshold before risks", geometryRecipients, needsMove);
                    continue;
                }
                // Failure loses the spell's expected benefit, not the independent cost of walking/provoking.
                // Each ability checks its native source once; affected spells share only this decision's caster result.
                // Recommendation A: the walk and delivery discounts in one tested place (ValueModel.Delivery.cs).
                if (!arcaneChance.HasValue) arcaneChance = ArcaneDeliveryChance(ctx, ability, captureControlAims);
                float deliveryChance = arcaneChance.Value;
                value = ValueModel.DeliveredBenefit(value, needsMove, deliveryChance) * walkFactor;
                // ★ v0.3.6: a standard-action spell cast in melee needs a defensive-casting check; failing it provokes an
                // attack of opportunity and can lose the spell (UnitUseAbility.OnTick). Camellia's Cure Light Wounds ended
                // "Fail" that way. Potions and wands do not provoke (AbilityData.ProvokeAttackOfOpportunity).
                // ★ v0.3.16: priced by the game's rule instead of a flat 15 %: a check of d20 + concentration against
                // 15 + 2 x spell level (RuleCheckCastingDefensively), and on a failure every enemy engaging the caster
                // where it casts attacks (CombatEngagementController.ProvokeAttackOfOpportunityAfterDefensivelyFail).
                // Camellia walked 3.4 m in among three Corrupted Mongrels to read an Inflict Moderate Wounds scroll, all
                // three struck and she went down before the spell went off.
                // ★ v0.3.18 (B10): and a ray's ranged attack roll provokes too, cast defensively or not (ProvokeLoss).
                var castAt = needsMove && approach != null ? approach.Point : ctx.Unit.Position;
                float provokeLoss = ProvokeLoss(ctx, ability, profile, slot, wrapper.Unit, castAt, value, out var provoke, out var rollProvoke);
                value -= provokeLoss;
                // ★ v0.3.14: entangled (or "casting is difficult"): a concentration check before the spell even starts.
                float concentrationChance = CombatMath.CastingConcentrationChance(ctx.Unit, ability);
                value *= concentrationChance;
                // ★ v0.3.1: an archer walking up to an enemy to touch it gives up its ranged attacks and invites
                // attacks of opportunity (Lann walked 9 m for Aid Another).
                bool archerTouch = needsMove && ctx.HasRangedWeapon && SpellDelivery.IsPhysicalTouch(ability) && ctx.Unit.IsEnemy(target);
                if (archerTouch) value *= ValueModel.ArcherTouchFactor;
                float preRisk = value;
                if (risk != null) value = value * (1f - risk.StopChance) - risk.Cost;
                if (itemBar > 0f && value < itemBar)
                {
                    unused?.Record(witness, UnusedReason.ItemBar, value);
                    controlAims?.Record(target, value, "below item threshold after risks", geometryRecipients, needsMove);
                    continue;
                }
                // ★ v0.3.18 (test10): what is left of a revive, and what took it (a downed Camellia was never revived in a
                // real-time fight though the heal would have kept her up; the log could not say why).
                if (ctx.DownedAllies.Contains(target))
                    ReportOnce($"revive-value|{ctx.Unit.UniqueId}|{target.UniqueId}|{CombatMemory.Round}",
                               $"[Tactics] {ctx.Unit.CharacterName}: revive {target.CharacterName} with {ability.Name} = {value:F1} " +
                               (ctx.ReviveNotes.TryGetValue(ReviveNoteKey(ability, target), out var reviveNote) ? $"[{reviveNote}] " : "") +
                               $"(scored {scored:F1}{(needsMove ? ", walk x0.9" : "")}" +
                               (provokeLoss > 0f ? $", provoking -{provokeLoss:F1}" : "") +
                               (risk != null ? $", the walk x{1f - risk.StopChance:F2} -{risk.Cost:F1}{risk.Tag}" : "") + ")");

                int gather = CombatMath.GatherPowerCount(ctx.Unit, ability);
                bool strikeNeedsOff = false;
                if (NativeRangedStrike(ctx.Unit, ability))
                    strikeNeedsOff = !SafeRangedSource(ctx.Unit, ability, target, profile);
                if (nativeMagus?.Spellstrike.Active == true && !nativeMagus.EldritchArcher && ctx.Unit.IsEnemy(target) &&
                    ability.Blueprint.StickyTouch != null && MagusSpell(nativeMagus, ability))
                {
                    var weapon = CombatMath.EstimateWeaponAttack(ctx.Unit, target, false);
                    // Reach plus Spellstrike adds a second native delivery roll. A bow/empty hand cannot deliver a
                    // normal melee charge. Keep those casts available only after the separately priced native off.
                    strikeNeedsOff = SpellDelivery.IsReachTouch(ability) || weapon?.IsRanged != false ||
                        weapon.Weapon == ctx.Unit.Body.EmptyHandWeapon ||
                        !needsMove && !InRangeNow(ctx.Unit, target.Position, weapon.Reach, true);
                }
                float abilityPreDeath = abilityDeathHarm > 0f
                    ? (scored + abilityDeathHarm) * itemDelivery * (needsMove ? 0.9f : 1f) * walkFactor * deliveryChance *
                      concentrationChance * (1f - (provoke?.StopChance ?? 0f)) * (1f - (risk?.StopChance ?? 0f)) -
                      provokeLoss - (risk?.Cost ?? 0f)
                    : 0f;
                var candidate = new Candidate
                {
                    Kind = CandidateKind.Ability,
                    Slot = slot,
                    Ability = ability,
                    Target = wrapper.Unit,
                    Point = wrapper.Unit == null ? wrapper.Point : (Vector3?)null,
                    NeedsMove = needsMove,
                    // ★ caster1 review: retain the native command's sight rule for the final Pure Mage touch check.
                    NeedLoS = abilityNeedsLos ?? false,
                    MagusCompletionFactor = deliveryChance * concentrationChance * (1f - (provoke?.StopChance ?? 0f)),
                    MagusNeedsStrikeOff = strikeNeedsOff,
                    GatherPower = gather,
                    Value = value,
                    DeathHarm = abilityDeathHarm,
                    PreDeathValue = abilityPreDeath,
                    InfusionNote = infusionNote,
                    InfusionAim = ctx.ScoredInfusionHits == null ? null : new InfusionAim
                    {
                        Hits = ctx.ScoredInfusionHits,
                        DeliveryFactor = ValueModel.InfusionDeliveryFactor(itemDelivery, needsMove, deliveryChance,
                            provoke?.StopChance ?? 0f, concentrationChance, archerTouch, risk?.StopChance ?? 0f)
                    },
                    GeometryRecipients = geometryRecipients,
                    ControlAims = controlAims,
                    DeferredBookCopy = deferBookCopy,
                    Witness = witness,
                    Modes = BondModesOf(ctx, profile, ability),   // ★ v1.0.4: the properties to switch before it
                    Offensive = IsOffensive(why),
                    // ★ v0.3.25: getting a held state back (psionic focus) is a buff for the restraint rule too.
                    PureBuff = IsPureBuff(why),
                    Label = $"{(ability.SourceItem != null ? "Item:" : "")}{ability.Name}{ShadowNote(ability)}{metamagic}->{(summonPoint.HasValue ? "a spot near the fight" : target.CharacterName)}({why}){risk?.Tag}" +
                            (approach?.Detours == true ? $" ({approach.Detour})" : "") +
                            (provoke != null ? $" [casting provokes {provoke.Attacks}{(provoke.DropChance >= 0.1f ? $", {provoke.DropChance:P0} down" : "")}]" : "") +
                            (rollProvoke != null ? $" [ray provokes {rollProvoke.Attacks}{(rollProvoke.DropChance >= 0.1f ? $", {rollProvoke.DropChance:P0} down" : "")}]" : "") +
                            (gather > 0 ? $" [gathers power {gather}]" : "") +
                            (infusionNote != null ? $" [infusion {infusionNote}]" : "") +
                            (turnedNote != null ? $" [{turnedNote}]" : "") +
                            (friendlyFire != null ? $" [{friendlyFire}]" : "") +
                            (lineUpNote != null ? $" [walks first: {lineUpNote}]" :
                             coneWalk && moveFirst && approach.Detours != true ? " [walks to its casting spot first]" : "") +
                            (burst != null ? $" [ground{(burst.Lead >= BurstRules.MinLeadMeters ? $" +{burst.Lead:F1} m" : "")}, lands in {burst.Landing:F1} s]" : ""),
                    Burst = burst,
                    FightRounds = ctx.ExpectedRounds,
                    AvoidFriendlyFire = ctx.Settings?.AvoidFriendlyFire ?? true,
                    CastRiskCost = provokeLoss,
                    AimAffected = aimAffected,
                    MoveFirst = moveFirst, SightWalk = moveFirst && approach?.SightDetour == true,
                    LineUpWalk = lineUpWalk,
                    FreeSideWalk = approach?.Beside != null,
                    MovePoint = moveFirst ? approach.Point : (Vector3?)null,
                    ApproachRadius = approachArrival,
                    CheckPath = needsMove && risk?.Area == null,
                    Risk = needsMove ? risk : null,
                    RiskAt = needsMove ? approach?.Point : null,
                    TouchSafetyEnemies = guardedTouch && needsMove ? ctx.Enemies : null,
                    TouchTargetAt = guardedTouch && needsMove ? target.Position : (Vector3?)null,
                    PreRiskValue = preRisk,
                    Key = $"abl:{CombatMemory.AbilityKey(ability)}{metamagic}:{target.UniqueId}"
                };
                // ★ v0.3.70 P1 (author-approved movement): a cast that walks to its casting spot first can be reached by a
                // teleport instead (AddTeleportApproach): its value before the walk's risk, the range it needs from its
                // recipient, and for a cone or a line the recipients it was valued on. Not a burst (its landing time is the
                // walk's), nor a cast aimed at a point.
                if (needsMove && approach != null && burst == null && wrapper.Unit != null && target != ctx.Unit &&
                    castRange > 0f && (!coneWalk || geometryRecipients != null) &&
                    EnemyMarkRules.AllowTeleportForMark(
                        targetIsEnemy: ctx.Unit.IsEnemy(target),
                        isMark: !profile.HarmfulEffects && profile.ControlStrength == ControlStrength.None,
                        costsNothing: CostsNothing(ability),
                        dealsDamage: profile.DealsDamage,
                        hasControl: profile.ControlStrength != ControlStrength.None,
                        hasManeuvers: profile.Maneuvers.Count > 0,
                        hasAttackMark: profile.AttackMark != null))
                {
                    candidate.TeleportReach = castRange;
                    candidate.TeleportPayoff = preRisk;
                    if (coneWalk)
                    {
                        var counted = geometryRecipients.ToList();
                        var coneAim = wrapper;
                        var castAbility = ability;
                        candidate.TeleportKeeps = p => ProjectileKeepsRecipients(ctx, castAbility, coneAim, p, counted);
                    }
                }
                if (burst != null) burst.Value = candidate.Value;   // ★ burst aim: what a re-check weighs new allies against
                controlAims?.Record(target, value, why, geometryRecipients, needsMove, provokeLoss,
                    concentrationChance, risk?.StopChance ?? 0f, risk?.Cost ?? 0f);
                unused?.Score(witness, value);
                if (Better(candidate, best)) best = candidate;
                if (infusionProspect) ctx.InfusionProspects.Add(candidate);
                if (!progressive || !candidate.Offensive) continue;

                candidate.SuccessChance = ValueModel.DeliveredSuccessChance(
                    geometryChance ?? ProgressiveGate.SuccessChance(ctx.Unit, ctx.Enemies, ability, profile, candidate.Target, candidate.Point),
                    deliveryChance);
                float threshold = slot == ActionSlot.Free || slot == ActionSlot.Swift ? QuickBar(slot, ability) : MinMainValue;
                if (candidate.SuccessChance >= SpellTierPolicy.MinSuccessChance && value >= threshold &&
                    Better(candidate, bestViable))
                    bestViable = candidate;
                if (bosses.Count > 0 && ThreatAssessment.HitsBoss(candidate.Target, candidate.Point, profile, bosses, candidate.GeometryRecipients) &&
                    Better(candidate, bestBoss))
                    bestBoss = candidate;
            }
            }
            return new[] { best, bestViable, bestBoss }.Where(c => c != null).Distinct();
        }

        internal sealed class ProjectileFootprintEntry
        {
            public HashSet<UnitEntityData> Recipients;
            public List<UnitEntityData> BaseAllies;
            public List<UnitEntityData> WalkingIn;
            public bool HasWalkingIn;
        }

        private static bool TryGetProjectileFootprint(TacticalContext ctx, IProjectileArea area, bool needWalkingIn, out ProjectileFootprintEntry entry)
        {
            entry = null;
            if (ctx == null || area == null || !area.IsValid) return false;
            var pool = ctx.ProjectilePool;
            if (pool == null)
            {
                int est = ctx.Enemies.Count + ctx.Allies.Count + ctx.DownedAllies.Count + ctx.TurnedAllies.Count;
                pool = new List<UnitEntityData>(est);
                var unique = new HashSet<UnitEntityData>();
                for (int i = 0; i < ctx.Enemies.Count; i++) { var u = ctx.Enemies[i]; if (u != null && unique.Add(u)) pool.Add(u); }
                for (int i = 0; i < ctx.Allies.Count; i++) { var u = ctx.Allies[i]; if (u != null && unique.Add(u)) pool.Add(u); }
                for (int i = 0; i < ctx.DownedAllies.Count; i++) { var u = ctx.DownedAllies[i]; if (u != null && unique.Add(u)) pool.Add(u); }
                foreach (var u in ctx.TurnedAllies) { if (u != null && unique.Add(u)) pool.Add(u); }
                ctx.ProjectilePool = pool;
            }
            var cache = ctx.ProjectileFootprints ?? (ctx.ProjectileFootprints = new Dictionary<ProjectileFootprintKey, ProjectileFootprintEntry>(8));
            var key = area.FootprintKey;
            if (!cache.TryGetValue(key, out entry))
            {
                if (!area.TryRecipients(pool, out var recipients)) return false;
                var set = new HashSet<UnitEntityData>(recipients);
                var baseAllies = new List<UnitEntityData>();
                var seenAllies = new HashSet<UnitEntityData>();
                for (int i = 0; i < ctx.Allies.Count; i++)
                {
                    var u = ctx.Allies[i];
                    if (set.Contains(u) && seenAllies.Add(u)) baseAllies.Add(u);
                }
                for (int i = 0; i < ctx.DownedAllies.Count; i++)
                {
                    var u = ctx.DownedAllies[i];
                    if (set.Contains(u) && seenAllies.Add(u)) baseAllies.Add(u);
                }
                entry = new ProjectileFootprintEntry { Recipients = set, BaseAllies = baseAllies };
                cache[key] = entry;
            }
            if (needWalkingIn && !entry.HasWalkingIn)
            {
                entry.WalkingIn = AlliesWalkingInto(ctx, entry.BaseAllies, (ally, at) => area.ReachesAt(ally, at));
                entry.HasWalkingIn = true;
            }
            return true;
        }

        internal sealed class SummonRangeProbe
        {
            public readonly Vector3[] Points = new Vector3[5];
            public readonly sbyte[] GeomState = new sbyte[5];
        }

        /// <summary>
        /// ★ v0.3.18 (AA-1): where a summon aimed at a point goes: towards the nearest enemy, a few metres short of it so
        /// the creature arrives beside the fight rather than on it, within the ability's range and the caster's line of
        /// sight, on walkable ground outside harmful areas. Null when no such spot exists (then it is not offered).
        /// </summary>
        private static Vector3? SummonPoint(TacticalContext ctx, AbilityData ability, AbilityProfile profile = null)
        {
            var unit = ctx.Unit;
            EnsureSummonStats(ctx);
            var enemy = ctx.NearestEnemy;
            if (enemy == null) return null;
            try
            {
                float range = ability.GetApproachDistance();
                Vector3 dir = enemy.Position - unit.Position;
                dir.y = 0f;
                float dist = dir.magnitude;
                if (dist < 0.5f) return null;
                int rangeBits = DecisionMemoRules.CanonicalFloatBits(range);
                bool hasRestrictions = profile != null ? profile.HasTargetRestrictions : ((ability.Blueprint?.TargetRestrictions?.Length ?? 0) > 0);
                bool mountDelegated = unit.GetSaddledUnit() != null && ability.ShouldDelegateToMount;
                bool unrestricted = ability.TargetAnchor == Kingmaker.UnitLogic.Abilities.Blueprints.AbilityTargetAnchor.Point &&
                                    !hasRestrictions && !mountDelegated;
                if (unrestricted && ctx.SummonPoints != null && ctx.SummonPoints.TryGetValue(rangeBits, out var cachedPoint))
                    return cachedPoint;

                var probes = ctx.SummonRangeProbes ?? (ctx.SummonRangeProbes = new Dictionary<int, SummonRangeProbe>(4));
                if (!probes.TryGetValue(rangeBits, out var probe))
                {
                    dir /= dist;
                    float maxAlong = Math.Min(range * 0.9f, dist - 1f);
                    probe = new SummonRangeProbe();
                    for (int k = 0; k < 5; k++)
                    {
                        float wanted = k == 0 ? dist - 2.5f : k == 1 ? dist - 4f : k == 2 ? range * 0.9f : k == 3 ? range * 0.5f : 2f;
                        probe.Points[k] = unit.Position + dir * Mathf.Clamp(wanted, 1.5f, maxAlong);
                    }
                    probes[rangeBits] = probe;
                }

                for (int k = 0; k < 5; k++)
                {
                    if (probe.GeomState[k] < 0) continue;
                    var point = probe.Points[k];
                    if (!ability.CanTarget(new TargetWrapper(point))) continue;
                    if (probe.GeomState[k] == 0)
                    {
                        bool geomOk = InRangeNow(unit, point, range, needLos: true) &&
                                      AoeDangerAnalyzer.IsPositionValid(unit.Position, point) &&
                                      !(AoeDangerAnalyzer.EnteringDanger(unit, point, point, out _) > 0f);
                        probe.GeomState[k] = geomOk ? (sbyte)1 : (sbyte)-1;
                    }
                    if (probe.GeomState[k] > 0)
                    {
                        if (unrestricted)
                            (ctx.SummonPoints ?? (ctx.SummonPoints = new Dictionary<int, Vector3?>(4)))[rangeBits] = point;
                        return point;
                    }
                }
                if (unrestricted)
                    (ctx.SummonPoints ?? (ctx.SummonPoints = new Dictionary<int, Vector3?>(4)))[rangeBits] = null;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Tactics] summon point for {ability.Name}: {ex.Message}");
            }
            return null;
        }

        /// <summary>
        /// ★ v0.3.16: a standard-action spell cast in melee needs a defensive-casting check (CastProvokeRisk).
        /// ★ v0.3.18 (B10): a ray (an ability with a ranged attack roll) aimed at an enemy provokes by its roll as well,
        /// whatever the casting check did. An enemy makes one attack of opportunity a round (more with Combat Reflexes),
        /// so the two share it: the roll always provokes, its cost replaces the casting one, and the spell is still lost
        /// when the casting check fails and a hit spoils it. What the action loses by provoking, from <paramref name="value"/>.
        /// </summary>
        private static float ProvokeLoss(TacticalContext ctx, AbilityData ability, AbilityProfile profile, ActionSlot slot,
                                         UnitEntityData target, Vector3 at, float value, out Disengage cast, out Disengage roll)
        {
            cast = roll = null;
            float loss = 0f;
            // UnitUseAbility.OnTick skips its defensive casting check for every potion, including PotionForOther.
            // ★ v0.3.18 (review): the check is made for a standard-action command (UnitUseAbility.OnTick), and a
            // full-round cast is one too (AbilityData.RequireFullRoundAction needs RuntimeActionType Standard: a
            // spontaneous caster's metamagic, Summon Monster): only standard-slot casts were priced.
            if (ability.RuntimeActionType == UnitCommand.CommandType.Standard && ability.ProvokeAttackOfOpportunity &&
                ability.SourceItemUsableBlueprint?.Type != UsableItemType.Potion)
            {
                cast = CastProvokeRisk(ctx, ability, at);
                if (cast != null) loss = value * cast.StopChance + cast.Cost;
            }
            // ★ v0.3.18 (AA-1): an ability whose own actions make the caster provoke (AbilityProfile.CasterProvokes).
            if (cast == null && profile != null && profile.CasterProvokes)
            {
                cast = ProvokeRisk(ctx, at, 1f, spoiledByHit: 0f);
                if (cast != null) loss = cast.Cost;
            }
            if (SpellDelivery.HasRangedAttackRoll(ability, profile) && target != null && ctx.Unit.IsEnemy(target) &&
                ProvokeObserver.AbilityProvokes(ctx.Unit, ability))
            {
                roll = AttackRollProvokeRisk(ctx, at, 1);
                if (roll != null) loss += Math.Max(0f, roll.Cost - (cast?.Cost ?? 0f));
            }
            return loss;
        }

        /// <summary>
        /// ★ v0.3.70 features3 review (author-approved): the option provokes attacks of opportunity from an enemy that
        /// threatens the unit when it is carried out, by the conditions <see cref="ProvokeLoss"/> and the weapon attacks price:
        /// a standard-action cast with a defensive-casting check (not a potion), an ability whose own actions make the caster
        /// provoke, a ranged attack roll at an enemy (a ray, a thrown bomb), and a ranged weapon's shot. Point Blank Master and
        /// spell lists that ignore attacks of opportunity are read as there (ProvokeObserver).
        /// </summary>
        internal static bool ProvokesWhenThreatened(UnitEntityData unit, Candidate c)
        {
            if (unit == null || c == null) return false;
            try
            {
                if (c.Kind == CandidateKind.WeaponAttack)
                {
                    var weapon = unit.GetFirstWeapon();
                    return weapon?.Blueprint != null && weapon.Blueprint.IsRanged && ProvokeObserver.WeaponProvokes(unit, weapon);
                }
                var ability = c.Ability;
                if (c.Kind != CandidateKind.Ability || ability == null) return false;
                var profile = AbilityProfile.Get(ability);
                bool cast = ability.RuntimeActionType == UnitCommand.CommandType.Standard && ability.ProvokeAttackOfOpportunity &&
                            ability.SourceItemUsableBlueprint?.Type != UsableItemType.Potion;
                bool caster = profile != null && profile.CasterProvokes;
                bool roll = SpellDelivery.HasRangedAttackRoll(ability, profile) && c.Target != null && unit.IsEnemy(c.Target) &&
                            ProvokeObserver.AbilityProvokes(unit, ability);
                return RealTimeReplanRules.Provokes(cast, caster, roll);
            }
            catch { return false; }
        }

        /// <summary>
        /// ★ v0.3.12: the option damages, controls or debuffs an enemy: one of ScoreAbility's own reason tokens ("dmg",
        /// "dmg:cdg", "cc", "debuff"), matched exactly instead of by substring. Progressive's scope depends on it.
        /// </summary>
        private static bool IsOffensive(string why)
        {
            if (string.IsNullOrEmpty(why)) return false;
            foreach (var part in why.Split('+'))
            {
                int colon = part.IndexOf(':');
                string token = colon >= 0 ? part.Substring(0, colon) : part;
                if (token == "dmg" || token == "cc" || token == "debuff" || token == "maneuver") return true;
            }
            return false;
        }

        /// <summary>A missing reason is not a pure buff (as with IsOffensive), and must not discard a valued ability.</summary>
        private static bool IsPureBuff(string why) => !string.IsNullOrEmpty(why) &&
            why.Split('+').All(r => r == "buff" || r.StartsWith("grows into") || r.StartsWith("regains ")) &&
            (why.Contains("buff") || why.StartsWith("regains ") || why.Contains("+regains "));

        private static string MetamagicTag(AbilityData ability) => AbilityDiscovery.MetamagicTag(ability);

        /// <summary>
        /// ★ v0.3.17 (test4): the better aim of the same ability. More value always wins: an area centred on an immune
        /// enemy that catches more of the others is the better cast. Only on equal value (the same enemies covered) does
        /// a centre on an enemy the ability affects win - "Sleep->Giant Spider" (immune) was cast for the wolves beside it.
        /// </summary>
        private static bool Better(Candidate candidate, Candidate than)
        {
            if (than == null) return true;
            float tolerance = 1e-3f * Math.Max(1f, Math.Abs(than.Value));
            if (candidate.Value > than.Value + tolerance) return true;
            if (candidate.Value < than.Value - tolerance) return false;
            return candidate.AimAffected && !than.AimAffected;
        }

        /// <summary>A charge's +2 to hit, as a share of the attack's worth (EvaluateCharge, the griffon's leap).</summary>
        private const float ChargeCredit = 1.1f;

        private static Candidate EvaluateCharge(TacticalContext ctx, AbilityData charge)
        {
            if (!ctx.CanFullAttack) return null;
            bool pounce;
            try
            {
                pounce = ctx.Unit.Descriptor.State.Features.Pounce &&
                         !ctx.Unit.Descriptor.State.HasCondition(UnitCondition.Staggered);
            }
            catch { pounce = false; }
            Candidate best = null;
            foreach (var enemy in ctx.Enemies)
            {
                if (ctx.TurnedAllies.Contains(enemy)) continue;
                if (!charge.CanTarget(new TargetWrapper(enemy))) continue;
                var single = CombatMath.EstimateWeaponAttack(ctx.Unit, enemy, full: false);
                if (single == null || InRangeNow(ctx.Unit, enemy.Position, single.Reach, true)) continue;
                // Only worth it when a normal move cannot get us there this turn - unless the charge is a full attack
                // (Pounce): then it beats Move+Attack at any range the charge allows (charge.CanTarget checks that).
                if (!pounce && ctx.Distance(enemy) - single.Reach <= ctx.MoveRange * 0.95f) continue;

                // ★ v0.3.18 (AA-4): with Pounce the charge ends in a full attack (UnitAttack: a charge is a full attack
                // when the unit has Pounce and is not staggered).
                var hit = pounce ? CombatMath.EstimateWeaponAttack(ctx.Unit, enemy, full: true) ?? single : single;
                // ★ v0.3.22 (fixes2 review, author-approved): a charge into a sleeping enemy wakes it like any hit.
                float value = DamageValue(enemy, hit, ChargeCredit) * AttackWeight(ctx, enemy, false) * 0.95f * WakeFactor(enemy, hit.ExpectedDamage * ChargeCredit);
                string label = $"Charge->{enemy.CharacterName}{(pounce && hit.Attacks > 1 ? $" (pounce, {hit.Attacks} attacks)" : "")}";
                // ★ v0.3.13: a charge out of melee provokes like any other move.
                var chargePoint = ApproachPoint(ctx.Unit, enemy, single.Reach);
                // ★ v0.3.23 (build3 logs): real time, the run's time and the enemies who step into it (RealTimeWalk).
                value *= RealTimeWalk(ctx, enemy, chargePoint, out var intercept);
                var risk = MergeRisk(MoveRisk(ctx, chargePoint), intercept);
                if (risk != null)
                {
                    value = value * (1f - risk.StopChance) - risk.Cost;
                    label += risk.Tag;
                }
                if (best == null || value > best.Value)
                    best = new Candidate
                    {
                        Kind = CandidateKind.Ability, Offensive = true, Slot = ActionSlot.FullRound, Ability = charge, Target = enemy,
                        Value = value, Label = label, Key = $"charge:{enemy.UniqueId}"
                    };
            }
            return best;
        }

        /// <summary>★ v1.0.6 review3: a gunslinger deed's effects are being scored; its own shot is added after them.</summary>
        [ThreadStatic] private static bool s_ScoringGunShot;

        private static float ScoreAbility(TacticalContext ctx, AbilityData ability, AbilityProfile profile, ActionSlot slot,
                                          UnitEntityData target, TargetWrapper actualAim, Vector3 castOrigin,
                                          out string why, out string infusionNote,
                                          out IReadOnlyCollection<UnitEntityData> geometryRecipients, out float? geometryChance,
                                          bool valueActiveInfusions, bool consumable, ref IProjectileArea reusableArea)
        {
            infusionNote = null;
            geometryRecipients = null;
            geometryChance = profile.Fusion != null ? 0f : (float?)null;
            var unit = ctx.Unit;
            bool targetIsEnemy = unit.IsEnemy(target);
            int level = Math.Max(0, ability.SpellLevel);
            float value = 0f;
            float slotSensitive = 0f;   // ★ v0.3.17: the damage and control parts (spell-slot discount)
            float outsideItemRestraint = 0f;
            ctx.AimCounted = false;
            ctx.FriendlyFireNote = null;
            ctx.FriendlyFireVeto = false;
            ctx.DeathTriggerHarm = 0f;
            var reasons = new List<string>();
            bool fusionOutcomes = FusionOutcomeModel(ability, profile);
            if (profile.Fusion != null && !fusionOutcomes) FusionValueFallback(ability, profile);
            Dictionary<UnitEntityData, float> fusionControl = null;

            // ★ v0.3.18 (test10): real time - an ally is casting this very ability on this enemy right now.
            // Only outcomes that do not add up (a debuff, control, a mark, Coup de Grace): two allies' damage on one enemy is
            // focus fire. (review)
            if (targetIsEnemy && (IsCoupDeGrace(ability) || (!profile.DealsDamage && !profile.IsWeaponAttack)) &&
                CombatMemory.CastPendingByOther(unit, ability, target))
            {
                why = "an ally is already casting it on this target";
                return 0f;
            }
            // ★ M4 follow-up: a soul bond (Enslave Soul) is valued by what its bond does (TacticalEngine.SoulBond.cs).
            var soulBond = SoulBondOf(ability.Blueprint);
            if (soulBond != null)
            {
                float bondValue = ScoreSoulBond(ctx, ability, profile, soulBond, target, out why);
                ctx.AimCounted = bondValue > 0f;
                return bondValue;
            }
            // ★ v1.0.4 (author request): an ability that puts chosen properties on a weapon or armour (TacticalEngine.WeaponBond.cs).
            if (profile.BondPools.Count > 0 && target == unit && BondPlanOf(ctx, ability, profile) is BondPlan bondPlan)
            {
                why = bondPlan.Note;
                return bondPlan.Value;
            }
            // ★ coverage3 review: a Coup de Grace kills; an ally under an enemy's control is stopped, not killed.
            if (IsCoupDeGrace(ability) && ctx.TurnedAllies.Contains(target))
            {
                why = "an ally under an enemy's control";
                return 0f;
            }
            if (IsCoupDeGrace(ability))
                return CoupDeGraceValue(ctx, ability, target, out why);
            // ★ G2: letting go of a grapple is worth the hold it ends, when that hold no longer pays.
            if (profile.ReleasesGrapple)
                return GrappleReleaseValue(ctx, out why);
            // ★ v0.3.18 (AA-4): Vital Strike and Cleave are weapon attacks (TacticalEngine.Martial.cs).
            if (profile.IsWeaponAttack)
            {
                float weaponValue = WeaponAbilityValue(ctx, ability, profile, target, out why);
                return consumable ? ValueModel.ConsumableWorth(weaponValue, 0f, ctx.Difficulty) : weaponValue;
            }
            // ★ v1.0.6 review3: other mods' own actions (TacticalEngine.ModActions.cs).
            if (profile.ModUse == ModUse.MenacingShot || profile.ModUse == ModUse.QuickClear || profile.IsChannelSmite)
            {
                float modValue = profile.ModUse == ModUse.MenacingShot ? MenacingShotValue(ctx, ability, profile, out why)
                               : profile.ModUse == ModUse.QuickClear ? QuickClearValue(ctx, out why)
                               : ChannelSmiteValue(ctx, ability, profile, out why);
                if (modValue > 0f) ctx.AimCounted = true;
                return Math.Max(0f, modValue);
            }
            if (profile.GunShot != GunShotKind.None && !s_ScoringGunShot)
            {
                float riders;
                string riderWhy;
                s_ScoringGunShot = true;
                try
                {
                    riders = ScoreAbility(ctx, ability, profile, slot, target, actualAim, castOrigin, out riderWhy, out infusionNote,
                                          out geometryRecipients, out geometryChance, valueActiveInfusions, consumable, ref reusableArea);
                }
                finally { s_ScoringGunShot = false; }
                float shot = GunShotValue(ctx, profile, target, out why);
                if (Math.Abs(shot) > 0.01f) ctx.AimCounted = true;
                if (!(riders > 0f)) return Math.Max(0f, shot);
                why = string.IsNullOrEmpty(why) ? riderWhy : why + "+" + riderWhy;
                return Math.Max(0f, riders + shot);
            }
            if (profile.LastBreath != null && ctx.DeadAllies.Contains(target)) return ScoreLastBreath(ctx, ability, profile, target, out why);
            if (profile.IsResurrection)
                return ScoreResurrectionAbility(ctx, ability, profile, target, out why);

            List<UnitEntityData> affectedEnemies = targetIsEnemy ? new List<UnitEntityData> { target } : new List<UnitEntityData>();
            List<UnitEntityData> affectedAllies = targetIsEnemy ? new List<UnitEntityData>() : new List<UnitEntityData> { target };
            // ★ v0.3.29 test 5: allies counted because their walk takes them into the area while it is cast (AlliesWalkingInto).
            List<UnitEntityData> walkingIn = null;
            var burst = BurstFor(ctx, ability);    // ★ burst aim: a ground-aimed burst's plan, or null
            Vector3 areaCenter = target == ctx.Unit && ctx.CastCentre.HasValue ? ctx.CastCentre.Value : target.Position;
            SharedHdControl.TryForAim(ability, profile, actualAim, out var sharedHd);
            ctx.FusionSharedHd = profile.Fusion != null ? sharedHd : null; // ★ Fusion F7: read by TryFusionControlRounds
            bool poolDamage = sharedHd?.PoolsDamage == true;   // ★ Fusion coverage C8: the pool spends on a kill or damage
            EffectApplies? ForecastApplies(Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff buff, UnitEntityData recipient,
                                          bool friendly = false)
            {
                if (sharedHd == null || !sharedHd.Controls(buff)) return null;
                // An unsupported forecast withholds benefit, but cannot establish friendly-fire safety.
                if (!sharedHd.Supported) return friendly ? EffectApplies.Unknown : EffectApplies.No;
                return sharedHd.Eligibility(recipient, buff) > 0f ? EffectApplies.Yes : EffectApplies.No;
            }
            if (profile.IsProjectileArea)
            {
                // Query all relevant enemies and allies together. A failed ally query invalidates the whole aim,
                // rather than silently making a harmful cone look safe. No actor is moved to preview the origin.
                // ★ Fusion coverage C4: a line the same way, by the native line query (ProjectileLine).
                IProjectileArea cone;
                if (reusableArea != null && reusableArea.IsValid && reusableArea.Origin == castOrigin)
                {
                    if (!reusableArea.WithAim(actualAim.Point, out cone))
                    {
                        why = profile.IsProjectileLine ? "native line geometry unavailable" : "native cone geometry unavailable";
                        return 0f;
                    }
                }
                else
                {
                    if (!ProjectileArea.TryCreate(profile, ability, actualAim, castOrigin, out cone))
                    {
                        why = profile.IsProjectileLine ? "native line geometry unavailable" : "native cone geometry unavailable";
                        return 0f;
                    }
                    if (reusableArea == null) reusableArea = cone;
                }
                if (!TryGetProjectileFootprint(ctx, cone, needWalkingIn: true, out var footprint))
                {
                    why = profile.IsProjectileLine ? "native line geometry unavailable" : "native cone geometry unavailable";
                    return 0f;
                }
                var set = footprint.Recipients;
                geometryRecipients = set;
                geometryChance = 0f;
                affectedEnemies = new List<UnitEntityData>();
                for (int i = 0; i < ctx.Enemies.Count; i++)
                {
                    var u = ctx.Enemies[i];
                    if (set.Contains(u) && !CastOutcome.AreaSkips(unit, ability, u)) affectedEnemies.Add(u);
                }
                affectedAllies = new List<UnitEntityData>(footprint.BaseAllies.Count + (footprint.WalkingIn?.Count ?? 0));
                affectedAllies.AddRange(footprint.BaseAllies);
                // ★ v0.3.29 test 5: real time, and the allies walking into the cone by the time it lands (the game's own
                // target rule and point test at the points of their walk).
                walkingIn = footprint.WalkingIn;
                if (walkingIn != null) affectedAllies.AddRange(walkingIn);
            }
            else if (profile.IsAoE)
            {
                var targetsType = profile.AoETargets;
                // ★ burst aim (A2): a ground-aimed burst lands at its point; the enemies counted are those surely inside
                // when it lands, the allies those standing inside or whose walk may take them there (TacticalEngine.Burst.cs).
                if (burst != null) areaCenter = burst.Point;
                var burstInside = burst != null ? BurstEnemiesInside(ctx, burst) : null;
                affectedEnemies = targetsType == Kingmaker.UnitLogic.Abilities.Components.TargetType.Ally
                    ? new List<UnitEntityData>() : burstInside ?? UnitsReached(ctx.Enemies, areaCenter, profile.AoERadius);
                affectedAllies = targetsType == Kingmaker.UnitLogic.Abilities.Components.TargetType.Enemy
                    ? new List<UnitEntityData>()
                    : UnitsReached(burst != null ? ctx.Allies.Where(a => a != unit).ToList() : ctx.Allies, areaCenter, profile.AoERadius);
                // ★ v1.0.3: scored from another spot, the caster is still in the middle of its own area.
                if (ctx.CastCentre.HasValue && target == unit && !affectedAllies.Contains(unit)) affectedAllies.Insert(0, unit);
                // ★ v0.3.8: who the area can affect at all (Sleep: creatures with few hit dice).
                affectedEnemies = UseCurrentPoolRecipients(profile, sharedHd?.Supported == true, burst != null)
                    ? ctx.Enemies.Where(u => sharedHd.Selects(u) && (burstInside == null || burstInside.Contains(u)) &&
                                             BurstSight.Reaches(areaCenter, u) && !CastOutcome.AreaSkips(unit, ability, u)).ToList()
                    : affectedEnemies.Where(u => profile.AreaReaches(ability, u) && !CastOutcome.AreaSkips(unit, ability, u)).ToList();
                affectedAllies = sharedHd?.Supported == true
                    ? ctx.Allies.Where(u => sharedHd.Selects(u) && (burst == null || u != unit) && BurstSight.Reaches(areaCenter, u)).ToList()
                    : affectedAllies.Where(u => profile.AreaReaches(ability, u)).ToList();
                if (burst != null)
                {
                    walkingIn = BurstWalkingAllies(ctx, burst, affectedAllies, castOrigin, ally => profile.AreaReaches(ability, ally));
                    if (walkingIn != null) affectedAllies.AddRange(walkingIn);
                }
                // ★ outcome2: a pool's selection is current-position only, but a fusion's other payload still
                // reaches walking allies. Keep the existing area safety without predicting future pool consumption.
                // ★ Fusion coverage C8: a pool that deals damage counts allies walking in too, as covered (AllyReach).
                else if (ForecastWalkingAreaAllies(profile, sharedHd?.Supported == true && !poolDamage))
                {
                    Vector3 center = target.Position;
                    float radius = profile.AoERadius;
                    walkingIn = AlliesWalkingInto(ctx, affectedAllies, (ally, at) =>
                        Vector3.Distance(at, center) <= radius + ally.Corpulence && profile.AreaReaches(ability, ally));
                    if (walkingIn != null) affectedAllies.AddRange(walkingIn);
                }
            }
            IncludeDownedTurnedRecipients(ctx, ability, profile, areaCenter, geometryRecipients, affectedEnemies);
            var pitTake = ReadPitTake(ctx, ability, profile, affectedEnemies);   // ★ v1.0.3 review5: a pit that takes the last enemies
            List<UnitEntityData> DownedRecipients() => profile.IsProjectileArea
                ? affectedAllies.Where(ctx.DownedAllies.Contains).ToList()
                : UnitsReached(ctx.DownedAllies, areaCenter, profile.AoERadius)
                    .Where(u => profile.AreaReaches(ability, u)).ToList();
            if (burst != null)
            {
                // ★ burst aim: what the decision counted, for the re-check before the cast goes off (BurstWatch).
                burst.Allies.Clear();
                burst.AllyControl = null;   // filled by the control part below, for this scoring only
                foreach (var a in affectedAllies) burst.Allies.Add(a);
                foreach (var a in DownedRecipients()) burst.Allies.Add(a);
                foreach (var a in affectedEnemies) if (ctx.TurnedAllies.Contains(a)) burst.Allies.Add(a);
                burst.Enemies = affectedEnemies.Count;
            }
            // ★ Fusion F7: not for a fused pool - its other payload reaches every recipient, covered or not.
            if (sharedHd?.Supported == true && !profile.IsProjectileArea && profile.Fusion == null)
            {
                // Progressive viability and boss bypass use the same reachable-control recipients as valuation.
                geometryChance = 0f;
                geometryRecipients = new HashSet<UnitEntityData>(affectedEnemies.Where(u =>
                    profile.SharedHdBuffs.Any(b => sharedHd.Eligibility(u, b) > 0f) || poolDamage && sharedHd.Reaches(u)));
            }
            // ★ v0.3.18 (AA-4): a chain goes on to the units nearest its first target within its radius, in the game's
            // order (AbilityDeliverChain): enemies, allies or both by its target type (Selective spares allies).
            bool chainCatchesAllies = false;
            if (profile.Chain != null && !profile.IsAoE && target != unit)
            {
                int more = CombatMath.ChainCount(ability, profile, target) - 1;
                float radius = profile.Chain.Radius.Meters;
                var chainType = profile.ChainTargets;
                bool selective = false;
                try { selective = ability.HasMetamagic(Metamagic.Selective); } catch { }
                // ★ v0.3.18 (review): from every unit the game would consider (AbilityDeliverChain.CheckTarget: any unit
                // not dead, of the chain's side) - unconscious enemies and downed party members take jumps too, and the
                // caster under "Any". An unconscious enemy's jump is worth nothing; a downed ally's is friendly fire.
                bool Side(UnitEntityData u)
                {
                    bool enemy = unit.IsEnemy(u);
                    if (chainType == Kingmaker.UnitLogic.Abilities.Components.TargetType.Enemy) return enemy;
                    if (chainType == Kingmaker.UnitLogic.Abilities.Components.TargetType.Ally) return !enemy;
                    return enemy || !selective;
                }
                var pool = new List<UnitEntityData>();
                try
                {
                    foreach (var u in Game.Instance.State.Units)
                        if (u != null && u != target && u.IsInGame && !u.Descriptor.State.IsDead && Side(u) &&
                            Vector3.Distance(u.Position, target.Position) <= radius)
                            pool.Add(u);
                }
                catch (Exception ex) { Main.Verbose($"[Tactics] chain targets: {ex.Message}"); }
                foreach (var next in pool.OrderBy(u => Vector3.Distance(u.Position, target.Position)).Take(Math.Max(0, more)))
                {
                    if (unit.IsEnemy(next)) { if (ctx.Enemies.Contains(next) && !affectedEnemies.Contains(next)) affectedEnemies.Add(next); }
                    else if ((ctx.Allies.Contains(next) || ctx.DownedAllies.Contains(next)) && !affectedAllies.Contains(next))
                    {
                        affectedAllies.Add(next);
                        chainCatchesAllies = true;
                    }
                }
            }

            // ★ v0.3.1: never aim a heal at an enemy. With per-target branches, Cure on an undead enemy (damage branch)
            // and Lay On Hands on undead stay valid, but Lay On Hands / Cure on a living enemy and Inflict on an undead
            // one are refused. A heal whose branch cannot be evaluated counts as reaching the enemy.
            if (targetIsEnemy && !profile.IsAoE &&
                profile.Heals.Any(h => profile.AppliesTo(h, ability, target) != EffectApplies.No))
            {
                why = "heals enemy";
                return 0f;
            }

            // ★ v0.3.2: none of its effects on the target applies to this target (Lay On Hands - Others on a living
            // enemy kept only the paladin's own side buff, valued up to 8.8).
            if (!profile.IsAoE && target != unit && profile.HasTargetEffects && !profile.AnyTargetEffectApplies(ability, target))
            {
                why = "no effect on target";
                return 0f;
            }

            // ★ Fusion coverage C3 (author's policy): a cast that may kill an ally for good - Disintegrate's dust, a kill, a
            // buff that kills on activation - is not used at the veto risk, whatever the settings; below it, it costs.
            float permanentDeathCost = 0f;
            if (CombatMath.CanKillPermanently(ability))
            {
                bool reachesAllies = (profile.IsAoE || chainCatchesAllies && affectedAllies.Count > 0) && !profile.SelectiveSparesAllies(ability);
                IEnumerable<UnitEntityData> atRisk = ctx.TurnedAllies.Count > 0 ? affectedEnemies.Where(ctx.TurnedAllies.Contains) : Enumerable.Empty<UnitEntityData>();
                if (reachesAllies) atRisk = atRisk.Concat(affectedAllies).Concat(DownedRecipients());
                foreach (var ally in atRisk.Distinct())
                {
                    if (ally == unit && burst == null && !profile.IsAoE) continue;
                    if (PermanentDeathVetoes(ctx, ability, profile, ally, out float deathCost, out string deathWhy, poolDamage ? sharedHd : null))
                    {
                        ctx.FriendlyFireVeto = true;
                        why = deathWhy;
                        return 0f;
                    }
                    permanentDeathCost += deathCost;
                }
            }

            // ★ v0.6.0 review5: never cast permanent debilitating afflictions (e.g. Petrification, Baleful
            // Polymorph, Insanity, Blindness) onto a non-summon companion, whether dominated or caught in AoE.
            if (profile.HasPermanentAfflictions)
            {
                bool reachesAllies = (profile.IsAoE || chainCatchesAllies && affectedAllies.Count > 0) && !profile.SelectiveSparesAllies(ability);
                IEnumerable<UnitEntityData> atRisk = ctx.TurnedAllies.Count > 0 ? affectedEnemies.Where(ctx.TurnedAllies.Contains) : Enumerable.Empty<UnitEntityData>();
                if (reachesAllies) atRisk = atRisk.Concat(affectedAllies).Concat(DownedRecipients());
                foreach (var ally in atRisk.Distinct())
                {
                    if (ally == null || IsSummon(ally) || (ally == unit && burst == null && !profile.IsAoE)) continue;
                    if (TurnedAllyRules.VetoPermanentAfflictionOnCompanion(true, profile.AppliesPermanentAffliction(ability, ally)))
                    {
                        ctx.FriendlyFireVeto = true;
                        why = $"could permanently afflict {ally.CharacterName}";
                        ReportOnce($"permafflict|{CombatMemory.Fight}|{ability.Blueprint.AssetGuid}|{ally.UniqueId}",
                            () => $"[Tactics] {ctx.Unit.CharacterName}: {ability.Name} not used - could permanently afflict {ally.CharacterName} " +
                                  "(first per fight, ability and ally)");
                        return 0f;
                    }
                }
            }

            // ★ Fusion coverage C10: a fused cast's lingering area (Obsidian Flow, Haunting Mists) is left at its main target and
            // works on anyone in it; an ally it would cover, or a melee ally at its edge, refuses the cast (TacticalEngine.FusionLingering.cs).
            if (LingeringAreaCatches(ctx, profile, actualAim?.Point ?? target.Position, out string lingeringWhy) is UnitEntityData lingeringAlly)
            {
                ctx.FriendlyFireVeto = true;
                why = $"lingering area on {lingeringAlly.CharacterName} ({lingeringWhy})";
                return 0f;
            }

            // --- ★ v1.0.3 (mods): a new turn's actions (Isekai's Chrono Surge): only once this turn's are spent ---
            if (profile.RefundsActions)
            {
                if (target != unit || ctx.HasStandard || ctx.HasMove) { why = "this turn's actions are not spent yet"; return 0f; }
                value += AllyPerRound(unit);
                slotSensitive += AllyPerRound(unit);
                reasons.Add("a new turn");
            }

            // --- kineticist burn relief (Dark Elementalist Soul Power) ---
            if (profile.HealsBurn)
            {
                float burnValue = BurnReliefValue(ctx, ability, profile, out string reliefWhy);
                if (burnValue <= 0f)
                {
                    why = reliefWhy ?? "nothing to gain";
                    return 0f;
                }
                value += burnValue;
                reasons.Add("burn");
            }

            // --- damage ---
            // ★ damage over time (docs/PERIODIC_DAMAGE.md): a spell whose only payload is a burning or acid buff is damage too.
            bool periodic = HasPeriodicCarrier(profile);
            bool hasDrainDamage = profile.Damage.Any(a => a is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionDealDamage d && !CombatMath.IsHitPointDamage(d));
            if ((profile.DealsDamage || periodic) && affectedEnemies.Count > 0)
            {
                float dmgValue = 0f;
                float disrupt = 0f;   // ★ cast disruption: kept apart from the damage the friendly-fire rule weighs
                float friendlyDamageCost = 0f;
                float turnedCost = 0f;   // ★ coverage3 review: damage to allies under an enemy's control
                List<string> turnedHurt = null;
                bool bolsteredCast = CombatMath.HasBolstered(ability);
                List<KeyValuePair<UnitEntityData, float>> bolsteredHits = null;
                // ★ v0.3.18 (C2): one resistance path - spell resistance (with penetration) and spell immunity in the
                // effect chance, energy immunity and resistance in the damage estimate. A second analyser filtered here
                // first, with its own rules (no penetration, immunity only for spells that allow spell resistance).
                foreach (var enemy in affectedEnemies)
                {
                    // ★ Fusion coverage C8 (docs/FUSION_COVERAGE_C6_C8.md): a Hit Dice pool that kills or deals damage (Circle of
                    // Death). An ordinary cast's whole payload is the pool's: it is read as covered and weighed by the forecast's
                    // chance. A fused cast's other spell lands either way: it is read without the pool here, and its joint value
                    // mixes both outcomes (TryPooledFusionValues).
                    float poolReach = poolDamage ? sharedHd.DamageEligibility(enemy) : 1f;
                    if (poolDamage && profile.Fusion == null && poolReach <= 0f) continue;
                    using var poolOutcome = poolDamage ? AbilityProfile.PoolOutcome(ability, profile.Fusion == null) : default;
                    var fusionRead = fusionOutcomes ? ctx.FusionDamageScratch ??
                        (ctx.FusionDamageScratch = new CombatMath.FusionDamageRead()) : null;
                    float dmg = fusionRead != null ? CombatMath.EstimateFusionDamage(ability, profile, enemy, fusionRead)
                                                  : CombatMath.EstimateAbilityDamage(ability, profile, enemy);
                    // ★ Fusion coverage C6: an ordinary spell's temporary hit points on this target (Enervation on an undead)
                    // absorb its damage; a fused cast's are taken in its joint value (TryFusionValues).
                    if (fusionRead == null && profile.Fusion == null) dmg = Math.Max(0f, dmg - CarrierBenefitExpected(ability, profile, enemy));
                    if (burst != null && dmg > burst.Damage) burst.Damage = dmg;   // ★ burst aim: the re-check's fallback
                    float p = CombatMath.SplashGatedEffectChance(unit, target, enemy, ability, profile, damage: true);
                    float immediateHp = fusionRead != null && fusionRead.Known
                        ? fusionRead.FailChance * fusionRead.FailedHitPoints + (1f - fusionRead.FailChance) * fusionRead.PassedHitPoints
                        : hasDrainDamage ? 0f : dmg;
                    // ★ coverage3 review: an ally under an enemy's control - its damage is friendly fire, never a gain; a
                    // likely knock-out costs its worth (TacticalEngine.TurnedAllies.cs).
                    if (ctx.TurnedAllies.Count > 0 && ctx.TurnedAllies.Contains(enemy))
                    {
                        float later = periodic ? PeriodicExpected(ability, profile, enemy, PeriodicHorizon(ctx), true) : 0f;
                        float expected = (dmg + later) * p;
                        // ★ Fusion coverage C8: a pool's payload lands when the pool still covers this unit; a fused cast's other
                        // spell either way.
                        if (poolDamage)
                        {
                            float covered;
                            using (AbilityProfile.PoolOutcome(ability, true))
                                covered = CombatMath.KillApplies(ability, profile, enemy) ? Math.Max(1, enemy.HPLeft)
                                    : profile.Fusion == null ? dmg : CombatMath.EstimateAbilityDamage(ability, profile, enemy);
                            expected = p * (poolReach * covered + (1f - poolReach) * (profile.Fusion == null ? 0f : dmg) + later);
                        }
                        if (expected > 0f)
                        {
                            turnedCost += Math.Min(expected, Math.Max(0f, enemy.HPLeft)) * 2f +
                                          ((immediateHp + later) * p >= enemy.HPLeft ? AllyWorth(ctx, enemy) : 0f);
                            (turnedHurt ?? (turnedHurt = new List<string>())).Add(enemy.CharacterName);
                        }
                        continue;
                    }
                    float part;
                    if (fusionRead != null && TryFusionValues(ctx, ability, profile, enemy, fusionRead, p, out float jointDamage,
                                                              out float jointControl, out float jointShare))
                    {
                        part = jointDamage * WakeFactor(enemy, dmg * p);
                        if (profile.TargetBuffs.Count > 0)
                            (fusionControl ?? (fusionControl = new Dictionary<UnitEntityData, float>()))[enemy] = jointControl;
                        if (geometryChance.HasValue && jointControl > 0f)
                            geometryChance = Math.Max(geometryChance.Value, p * jointShare);
                    }
                    else
                    {
                        // ★ damage over time: the ticks it leaves, when it lands - HP and progress, not a kill now.
                        // ★ Fusion coverage C6: and the carriers behind a branch of its root save, by that branch's chance.
                        float later = periodic ? OrdinaryPeriodicLater(unit, ability, profile, enemy, PeriodicHorizon(ctx), p) : 0f;
                        part = DamageValue(enemy, dmg * p, p, CombatMath.AbilityEndsRegeneration(profile, enemy), later) * WakeFactor(enemy, dmg * p);
                        if (profile.Fusion != null) FusionValueFallback(ability, profile);
                    }
                    float beneficialChance = part > 0f ? p * CombatMath.FusionDamageChance(ability, enemy, profile) : 0f;
                    // ★ v0.3.18 (AA-1): a kill action (Isekai's Instakill, Power Word Kill) removes the enemy when it lands:
                    // on a failed save and through spell resistance. It subsumes the damage, so the better of the two.
                    // ★ Fusion coverage C8: a fused pool's kill is in its joint value already.
                    if (!(poolDamage && profile.Fusion != null) && CombatMath.KillApplies(ability, profile, enemy))
                    {
                        // ★ Fusion coverage C9: and its nested save failed too, when the kill is behind one (Phantasmal Killer).
                        float pk = CombatMath.EffectChance(unit, enemy, ability, profile, damage: false) *
                                   CombatMath.KillNestedFactor(ability, profile, enemy);
                        float hp = Math.Max(1, enemy.HPLeft);
                        float killValue = ValueModel.DamageValue(hp * pk, hp, CombatMath.TargetWorth(enemy) * Math.Max(1f, s_ProgressShare), pk);
                        // ★ v0.5.0 roadmap (Batch 7B): instant-kill actions trigger DeathActions on the killed enemy.
                        float killDeathPenalty = ComputeDeathTriggerPenalty(enemy, pk);
                        killValue = DeathTriggerRules.ApplyTerminalHarm(killValue, killDeathPenalty);
                        part = Math.Max(part, killValue);
                        if (killValue > 0f) beneficialChance = Math.Max(beneficialChance, pk);
                    }
                    // ★ Fusion coverage C8: an ordinary pool's payload lands only when the pool still covers this enemy.
                    if (poolDamage && profile.Fusion == null)
                    {
                        part *= poolReach;
                        beneficialChance *= poolReach;
                        p *= poolReach;
                    }
                    if (geometryChance.HasValue) geometryChance = Math.Max(geometryChance.Value, beneficialChance);
                    if (pitTake != null) part *= pitTake.Share(enemy);
                    dmgValue += part;
                    // ★ M4 follow-up: a Bolstered cast's damage on this enemy also reaches the enemies within 5 feet of it.
                    if (bolsteredCast && p > 0f && dmg > 0f) (bolsteredHits ??= new List<KeyValuePair<UnitEntityData, float>>())
                        .Add(new KeyValuePair<UnitEntityData, float>(enemy, p));
                    // ★ cast disruption (real time): this enemy's cast may break under the damage (TacticalEngine.Disrupt.cs).
                    // Only lethal HP packets trigger damage concentration checks; DrainEquivalent and future ticks do not.
                    if (CombatMemory.IsRealTime) disrupt += AbilityDisruptBonus(ctx, ability, profile, enemy, castOrigin, p, immediateHp);
                    // Reuse this recipient's delivery estimate. Infusion effects join the shared scale before target
                    // choice and casting/walking risk; the native cost is charged later by PriceBurn.
                    if (valueActiveInfusions)
                    {
                        try
                        {
                            long infusionStarted = ctx.Timings == null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
                            float infusion;
                            string note;
                            try { infusion = ActiveInfusionValue(ctx, ability, profile, enemy, p, dmg, out note); }
                            finally { ctx.Timings?.NoteActiveInfusion(infusionStarted); }
                            if (infusion > 0f)
                            {
                                value += infusion;
                                slotSensitive += infusion;
                                reasons.Add("active-infusion");
                                infusionNote = note;
                                if (enemy == target) ctx.AimCounted = true;
                            }
                        }
                        catch (Exception ex)
                        {
                            ReportOnce($"infusion-value-error|{ability.Blueprint.AssetGuid}",
                                $"[Kinetic] {ability.Name}: active infusion estimate unavailable ({ex.GetType().Name}); retaining ordinary blast value");
                        }
                    }
                    if (enemy == target && part > 0f) ctx.AimCounted = true;
                }

                if (bolsteredHits != null)
                {
                    float splash = BolsteredSplashValue(ctx, ability, profile, affectedEnemies, bolsteredHits, ref turnedCost, ref turnedHurt);
                    if (splash > 0f)
                    {
                        dmgValue += splash;
                        reasons.Add("bolstered splash");
                    }
                }

                // Friendly fire: hurting an ally costs twice what the same damage on an enemy is worth.
                // ★ v0.3.7: Selective metamagic spares allies. ★ v0.3.14: only where the game's rule says so (not in
                // lasting areas with Tabletop Tweaks): AbilityProfile.SelectiveSparesAllies.
                if ((profile.IsAoE || (chainCatchesAllies && affectedAllies.Count > 0)) && !profile.SelectiveSparesAllies(ability))
                {
                    // ★ v0.3.18 (review): each ally's own damage (its branch, energy immunity and resistance), not the
                    // first ally's for all: a fire-immune first ally let a Fireball through the friendly-fire veto.
                    // ★ v0.3.18 (review): a downed ally the damage reaches can be killed - its whole worth; the area's
                    // downed allies count too (they were not in the list of allies around the target).
                    var hurt = profile.IsAoE && profile.AoETargets != Kingmaker.UnitLogic.Abilities.Components.TargetType.Enemy
                        ? affectedAllies.Concat(DownedRecipients()).Distinct().ToList()
                        : affectedAllies;
                    float allyCost = 0f;
                    List<string> caughtNames = null;
                    foreach (var a in hurt)
                    {
                        float dmg = poolDamage ? PooledAllyDamage(ability, profile, sharedHd, a) : CombatMath.EstimateAbilityDamage(ability, profile, a);
                        // ★ Fusion coverage C1: and the damage over time the cast leaves on it (burning, acid).
                        dmg += PeriodicAllyDamage(ability, profile, a, PeriodicHorizon(ctx));
                        if (dmg <= 0f) continue;
                        allyCost += a.HPLeft <= 0 ? AllyWorth(ctx, a) : AllyFireCost(a, dmg, ctx.ExpectedRounds);
                        (caughtNames ?? (caughtNames = new List<string>())).Add(a.CharacterName + WalkingInTag(walkingIn, a));
                    }
                    if (ctx.Settings.AvoidFriendlyFire && allyCost > 0f)
                    { ctx.FriendlyFireVeto = true; why = "friendly fire"; return 0f; }
                    if (allyCost > 0f) ctx.FriendlyFireNote = $"catches {string.Join(", ", caughtNames)} -{allyCost:F0}";
                    dmgValue -= allyCost;
                    friendlyDamageCost = allyCost;
                }

                // ★ coverage3 review: allies under an enemy's control the cast hurts. Not under Avoid Friendly Fire's veto - they
                // are fighting the party - but never a gain (killing damage costs their worth above; the dust is vetoed).
                if (turnedHurt != null)
                {
                    dmgValue -= turnedCost;
                    string turnedNote = $"hurts {string.Join(", ", turnedHurt)} (under an enemy's control) -{turnedCost:F0}";
                    ctx.FriendlyFireNote = ctx.FriendlyFireNote == null ? turnedNote : ctx.FriendlyFireNote + "; " + turnedNote;
                }
                if (dmgValue > 0f)
                {
                    float damageRole = RoleWeight(ctx, RoleCategory.Damage);
                    value += dmgValue * damageRole;
                    slotSensitive += dmgValue * damageRole;
                    if (ctx.DeathTriggerHarm > 0f) ctx.DeathTriggerHarm *= damageRole;
                    if (consumable) outsideItemRestraint -= (friendlyDamageCost + turnedCost) * damageRole;
                    reasons.Add("dmg");
                }
                // ★ v0.3.28 test 12: when the allies it catches cost more than the enemies are worth, the difference counts
                // against the option. It was cut off at nothing, so the area's other parts (a debuff, an infusion's
                // effect) still made it worth casting into the party.
                // ★ v0.5.0 roadmap (Batch 7B): same for death-trigger blast suppression; mark dmg:death-risk offensive
                // so the last-enemy progress fallback can recover it if no safer action exists.
                else if (dmgValue <= 0f && (ctx.FriendlyFireNote != null || ctx.DeathTriggerHarm > 0f))
                {
                    value += dmgValue;
                    if (consumable) outsideItemRestraint -= friendlyDamageCost + turnedCost;
                    if (ctx.DeathTriggerHarm > 0f) reasons.Add("dmg:death-risk");
                    else if (dmgValue < 0f) reasons.Add("friendly fire");
                }
                if (disrupt > 0f)
                {
                    value += disrupt;
                    reasons.Add("disrupt");
                }
            }

            // ★ Fusion coverage C3: a chance below the veto of killing an ally for good still costs a hundred times its worth.
            if (permanentDeathCost > 0f)
            {
                value -= permanentDeathCost;
                if (consumable) outsideItemRestraint -= permanentDeathCost;
                reasons.Add("permanent-death risk");
            }

            // ★ v0.3.21: a melee attack the ability makes besides its other effects (Death Attack, Blade from Shadows,
            // Disarming Strike): one more part (TacticalEngine.Martial.cs).
            if (profile.MeleeAttack != null && !profile.OnlyMeleeAttack && targetIsEnemy)
            {
                float attack = MeleeAttackValue(ctx, ability, profile, target, out _);
                if (attack > 0f)
                {
                    value += attack;
                    slotSensitive += attack;
                    reasons.Add("attack");
                    ctx.AimCounted = true;
                }
            }

            // --- healing (undead only when the ability's own branch heals them: positive energy harms them) ---
            // ★ v0.3.9: a heal's area also reaches downed allies inside it.
            var healTargets = profile.IsAoE && profile.AoETargets != Kingmaker.UnitLogic.Abilities.Components.TargetType.Enemy
                ? affectedAllies.Concat(DownedRecipients()).Distinct().ToList()
                : affectedAllies;
            if (profile.Heals.Count > 0 && healTargets.Count > 0)
            {
                float healValue = 0f;
                float restoring = 0f;   // ★ v0.3.25: the HP-restoring part alone (no revive, no drop-chance term)
                string reviveNote = null;
                UnitEntityData reviveTarget = null;
                foreach (var ally in healTargets)
                {
                    if (!MayHeal(ctx.Settings, unit, ally)) continue;   // ★ v1.0.3 review2: "Do not heal allies"
                    // ★ v1.0.3 review5: the one rule for whom a heal restores (undead: only a branch that can be read).
                    if (!HealsRecipient(ability, profile, ally)) continue;
                    // ★ v0.5.50 review (real time): HP another unit's heal order is already bringing (CombatMemory.HealPendingByOthers).
                    float pending = CombatMemory.HealPendingByOthers(ctx.Unit, ally);
                    float missing = ally.MaxHP - ally.HPLeft - pending;
                    float heal = Math.Min(CombatMath.EstimateAbilityHeal(ability, profile, ally), missing);
                    if (heal <= 0f) continue;

                    // ★ v0.3.9: a downed ally gets back up once its HP is above 0: worth what it does for the rest of the
                    // fight. A heal too small to bring it up counts only a little (the next one will).
                    // ★ v0.3.14: a heal that covers part of what is needed is that share of the way there (x0.6: the
                    // ally is still down until the next heal lands). 0.3.9 valued it at 0.3 x the share: Camellia's
                    // Cure Light Wounds took Seelah part of the way, then nobody healed her again and she stayed down
                    // for the rest of the fight (the game wakes a unit only once its HP is above 0, and revives
                    // everyone after combat, which is when she got up).
                    if (ally.HPLeft <= 0 || !ally.Descriptor.State.IsConscious)
                    {
                        float stillNeeded = 1f - ally.HPLeft + ally.DamageNonLethal - pending;
                        if (stillNeeded <= 0f) continue;   // another unit's heal brings it up; a top-up is judged once it stands
                        float needed = Math.Max(1f, stillNeeded);
                        float share = Math.Min(1f, heal / needed);
                        float upChance = share >= 1f ? 1f : 0.6f * share;
                        reviveNote = $"needs {needed:F0} HP, heals ~{heal:F0}";
                        reviveTarget = ally;
                        // ★ v0.3.14 (test5): worth only as much as the chance it stays up (ReviveStaysUp).
                        // ★ v0.3.20 (0.3.19 release logs): a heal that only takes the ally part of the way faces the same
                        // danger once the next heal brings it up (assumed of this size). Without it, a part-way heal on
                        // Camellia (15-17) beat bringing her up (1-3: dropped again at once) round after round, in a
                        // fight where she went down again as soon as she stood.
                        float staysUp = ReviveStaysUp(ctx, ally, Math.Max(1f, (share >= 1f ? heal : 2f * heal) - needed + 1f));
                        // ★ v0.5.50 review (author request): an item used up on a downed ally (a potion handed over, a scroll,
                        // a wand charge) is wasted if the ally drops again at once: nothing below an even chance it stays up,
                        // and above that its chance counts twice (ValueModel.SpentReviveChance).
                        float upFactor = IsSpentItem(ability) ? ValueModel.SpentReviveChance(staysUp) : staysUp;
                        upChance *= upFactor;
                        reviveNote += upFactor < staysUp ? $", stays up ~{staysUp:P0} (item x{upFactor / Math.Max(0.01f, staysUp):0.##})"
                                                         : $", stays up ~{staysUp:P0}";
                        // ★ v0.3.19 (test7): for the rest of the fight (ValueModel.ReviveWorth).
                        healValue += upChance * ValueModel.ReviveWorth(Level(ally), RoundsInFight(ctx, ally), IsSummon(ally));
                        continue;
                    }

                    float gain = HealGain(ctx, ability, ally, heal, out float restores, pending);
                    if (gain < 0f) continue;   // at or above its heal threshold
                    float reserve = LastBreathReserve(ctx, ability, profile);
                    gain *= reserve; restores *= reserve;
                    healValue += gain;
                    restoring += restores;
                }
                // ★ v0.3.25 (test1 logs): a used-up healing item (potion, scroll, wand charge) only tops HP up in an easy fight
                // - the restoring part gets the easy-fight restraint spell slots and bombs have (ValueModel.SpentHealValue);
                // the chance it keeps the ally from dropping, and a revive, keep their full worth. Seelah drank Cure Light
                // Wounds at 53 % with one enemy left (difficulty 0.10) and at 65 % in easy fights (v0.3.25-test1 log).
                if (restoring > 0f && IsSpentItem(ability))
                    healValue = ValueModel.SpentHealValue(restoring, healValue - restoring, ctx.Difficulty);
                if (healValue > 0f)
                {
                    float healWorth = healValue * RoleWeight(ctx, RoleCategory.Heal);
                    value += healWorth;
                    if (consumable) outsideItemRestraint += healWorth;
                    reasons.Add("heal");
                    if (reviveNote != null) ctx.ReviveNotes[ReviveNoteKey(ability, reviveTarget)] = reviveNote;
                }
            }

            // --- control / debuffs / marks on enemies ---
            // Harmful buffs are debuffs or crowd control; a non-harmful buff placed on an enemy is a "mark" that helps
            // us against it (Smite Evil, judgements, studied target...) and is worth less than a real debuff.
            // ★ damage over time: a cast whose every target buff is a priced damage carrier has no control to value here.
            if ((profile.TargetBuffs.Count > 0 || profile.Pit != null || profile.RandomizedOutcomes.Count > 0) &&
                affectedEnemies.Count > 0 && !CarriersOnly(profile))
            {
                float controlValue = 0f;
                // ★ v0.3.21 (audit review): what it applies counts too (HarmfulEffects): Crushing Despair, Prayer's enemy half,
                // Mind Fog and the symbols carry no harmful flag, only penalties - they are debuffs, not 0.15 marks.
                bool isMark = !profile.HarmfulEffects && profile.ControlStrength == ControlStrength.None;
                // ★ v0.3.2: a mark is aimed at one enemy. A helpful area buff centred on the caster (Soul Power, Light
                // of the Angels) counted the enemies standing in its radius as "marks" and scored 26-38 every round.
                if (isMark && profile.IsAoE) affectedEnemies = new List<UnitEntityData>();
                // ★ v0.3.19 (test7): a mark whose effect is on the caster's side (Ring of Foe Focus: +2 AC and saves
                // against the marked enemy) - valued by what it guards against that enemy (TacticalEngine.Marks.cs).
                if (isMark && !profile.IsAoE && affectedEnemies.Count > 0 && target != null)
                {
                    float guard = CasterSideMarkValue(ctx, ability, profile, target, out string guardWhy);
                    if (guard >= 0f)
                    {
                        if (guard <= 0f && !profile.DealsDamage && profile.Heals.Count == 0 && profile.Maneuvers.Count == 0)
                        {
                            why = guardWhy ?? "nothing to guard against";
                            return 0f;
                        }
                        if (guard > 0f)
                        {
                            value += guard * RoleWeight(ctx, RoleCategory.SelfBuff);
                            reasons.Add("guard");
                        }
                        affectedEnemies = new List<UnitEntityData>();   // not also a generic mark
                    }
                }
                // ★ v1.0.3 (issue 2): a unique mark this caster still has on another able enemy stays there.
                if (isMark && !profile.IsAoE && affectedEnemies.Count > 0 && target != null && profile.AttackMark == null &&
                    !UnreadMarkMayMove(ctx, ability, profile, target, out string stays))
                {
                    if (!profile.DealsDamage && profile.Heals.Count == 0 && profile.Maneuvers.Count == 0)
                    {
                        why = stays;
                        return 0f;
                    }
                    affectedEnemies = new List<UnitEntityData>();   // the rest of what it does still counts
                }
                // ★ v0.3.19 (test2): one mark at a time from one caster and ability, while it lasts. Camellia's Ring of the
                // Mad Duelist (a free action) marked a new enemy at every decision - two or three a round, the same
                // Neophyte Fighter twice in one turn: its buff carries no component the AI can read, so "already marked"
                // was never seen on the enemy. The casts themselves are remembered: no second mark while the last one
                // still runs on a living enemy that can still fight (the same one or another).
                // ★ v0.3.19 (review): only for a mark the AI cannot see on the enemy (its buff has no component of its own:
                // the effect lives in a feature of the caster or of the item). A mark it can see is already checked on the
                // enemy below; blocking it by memory kept Smite off a second enemy for the whole fight, and off every enemy
                // after a Smite whose command failed.
                if (isMark && !profile.IsAoE && affectedEnemies.Count > 0 &&
                    profile.TargetBuffs.All(bf => (bf.ComponentsArray?.Count(x => x != null) ?? 0) == 0))
                {
                    // What there is to read, once, as evidence for valuing such a mark.
                    ReportOnce($"emptymark|{ability.Blueprint.AssetGuid}", () =>
                                   $"[Profile] {ability.Name}: its mark ({string.Join(", ", profile.TargetBuffs.Select(bf => bf.name))}) has no component; " +
                                   $"the ability has [{string.Join(",", ability.Blueprint.ComponentsArray?.Where(x => x != null).Select(x => x.GetType().Name) ?? Enumerable.Empty<string>())}]" +
                                   (Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<Kingmaker.UnitLogic.Abilities.Components.AbilityEffectRunAction>(ability.Blueprint) is var run && run?.Actions?.Actions != null
                                       ? $", runs {DescribeActions(run.Actions.Actions)}" : "") +
                                   (ability.SourceItem != null ? $"; item {ability.SourceItem.Blueprint?.name}" : ""));
                    float lasts = profile.IsOneShot ? 1f : Math.Min(ctx.ExpectedRounds, 3f);
                    float own = profile.EffectRoundsOn(ability, target);
                    if (own > 0f) lasts = Math.Max(1f, own);
                    foreach (var cast in CombatMemory.CastTargets(unit, ability))
                    {
                        if (CombatMemory.Round - cast.Value >= Math.Max(1, Mathf.CeilToInt(lasts))) continue;
                        var marked = ctx.Enemies.FirstOrDefault(e => e.UniqueId == cast.Key);
                        if (marked == null || CombatMath.IsDisabled(marked)) continue;   // dead, gone or out of the fight
                        string markNote = marked == target ? "already marked" : $"{marked.CharacterName} is still marked";
                        if (!profile.DealsDamage && profile.Heals.Count == 0 && profile.Maneuvers.Count == 0)
                        {
                            why = markNote;
                            return 0f;
                        }
                        affectedEnemies = new List<UnitEntityData>();   // the rest of what it does still counts
                        break;
                    }
                }
                // ★ v0.3.1: a one-round / one-attack mark (Aid Another: +2 for one ally, one round) is worth 0.1 × threat
                // for one round; it out-valued Lann's full attack and walked him 9 m into melee. Lasting marks (Smite
                // Evil, judgements, studied target) keep 0.15 × threat × rounds.
                bool oneShotMark = isMark && profile.IsOneShot;
                float strength = ControlShare(profile.ControlStrength, isMark, oneShotMark);
                // Non-control debuffs/marks repeated on new targets every turn are the "spam" pattern: diminish them.
                // ★ v0.3.18 (test10): penalties too (Demoralize, Flare).
                float repeat = profile.ControlStrength <= ControlStrength.Minor && CombatMemory.TimesUsed(unit, ability) >= 2 ? 0.3f : 1f;
                strength *= repeat;
                // A one-round / next-attack effect lasts one round, not the rest of the fight.
                float effectRounds = profile.IsOneShot ? 1f : Math.Min(ctx.ExpectedRounds, 3f);

                // ★ v0.3.7: control or debuff areas that also catch allies (Grease, Web, Stinking Cloud now that areas
                // are analysed). Same rule as damage: dropped with "Avoid friendly fire", otherwise each caught ally
                // costs as much as an enemy of the same strength would gain. Only allies the effect would actually
                // reach count: the per-target conditions (a caster-centred aura that spares the caster, "is enemy"
                // checks), immunity and an already-present copy; Selective metamagic spares allies where the game's
                // rule says so (★ v0.3.14: AbilityProfile.SelectiveSparesAllies).
                float allyControlCost = 0f;
                float controlHorizon = Math.Min(ctx.ExpectedRounds, 3f);
                bool harmfulArea = profile.IsAoE && profile.AoETargets != Kingmaker.UnitLogic.Abilities.Components.TargetType.Enemy &&
                                   (profile.HarmfulEffects || profile.ControlStrength != ControlStrength.None || profile.RandomizedOutcomes.Count > 0) &&
                                   !profile.SelectiveSparesAllies(ability);
                float AllyControlCostFor(UnitEntityData a)
                {
                    if (profile.RandomizedOutcomes.Count > 0)
                        return RandomizedAllyCost(ctx, ability, profile, a, effectRounds, controlHorizon);
                    float rawRounds = Math.Max(effectRounds, SelectedBuffAllyRounds(ctx, ability, profile, a));
                    if (!fusionOutcomes && profile.TargetBuffs.Count == 1 &&
                        TickControl(ability, profile.TargetBuffs[0], a, rawRounds, controlHorizon, out float tShare, out float tRounds))
                        return tShare > 0f && tRounds > 0f ? ValueModel.PerRound(Level(a)) * tShare * tRounds : 0f;
                    return ValueModel.PerRound(Level(a)) * strength * rawRounds;
                }
                // ★ v0.3.21: an ally that would fall into the pit is caught too.
                Func<UnitEntityData, bool> wouldBeCaught = a =>
                {
                    if (fusionOutcomes) return FusionControlCatches(ctx, ability, profile, a);
                    if (profile.RandomizedOutcomes.Count > 0)
                        return RandomizedAllyCost(ctx, ability, profile, a, effectRounds, controlHorizon) > 0f;
                    if (!fusionOutcomes && profile.TargetBuffs.Count == 1 &&
                        (ForecastApplies(profile.TargetBuffs[0], a, friendly: true) ?? profile.BuffAppliesTo(profile.TargetBuffs[0], ability, a)) != EffectApplies.No &&
                        !a.Buffs.HasFact(profile.TargetBuffs[0]) && !CombatMath.BuffImmune(a, profile.TargetBuffs[0], ability) &&
                        TickControl(ability, profile.TargetBuffs[0], a, effectRounds, controlHorizon, out float tShare, out float tRounds))
                        return tShare > 0f && tRounds > 0f;
                    return SelectedBuffAllyRounds(ctx, ability, profile, a) > 0f ||
                           profile.PitHolds(a) ||
                           profile.TargetBuffs.Any(b => (ForecastApplies(b, a, friendly: true) ?? profile.BuffAppliesTo(b, ability, a)) != EffectApplies.No && !a.Buffs.HasFact(b) &&
                                                        !CombatMath.BuffImmune(a, b, ability)) &&
                           !(profile.Control != CCType.None && AbilityClassifier.HasCCImmunity(a, profile.Control));
                };
                var caughtAllies = !harmfulArea ? new List<UnitEntityData>() : affectedAllies.Where(wouldBeCaught).ToList();
                if (caughtAllies.Count > 0)
                {
                    if (ctx.Settings.AvoidFriendlyFire)
                    { ctx.FriendlyFireVeto = true; why = "friendly fire"; return 0f; }
                    for (int i = 0; i < caughtAllies.Count; i++)
                        allyControlCost += AllyControlCostFor(caughtAllies[i]);
                    // ★ v0.3.28 test 12: shown on the decision label, and a cone that catches them is tried turned past them.
                    string controlNote = $"{(profile.ControlStrength == ControlStrength.Hard ? "controls" : "debuffs")} " +
                                         $"{string.Join(", ", caughtAllies.Select(a => a.CharacterName + WalkingInTag(walkingIn, a)))} -{allyControlCost:F0}";
                    ctx.FriendlyFireNote = ctx.FriendlyFireNote == null ? controlNote : ctx.FriendlyFireNote + "; " + controlNote;
                }
                // ★ review follow-up A3 (author-approved): a ground-aimed burst is re-checked before its cast goes off
                // (BurstWatch). An ally that walks in after this decision is priced by the same rule and price as one caught
                // now: the recipient, guard, immunity and pool rules of wouldBeCaught. One test per ally not counted, real time.
                if (burst != null && burst.RealTime && harmfulArea)
                {
                    foreach (var a in ctx.Allies)
                    {
                        if (a == null || affectedAllies.Contains(a) || !wouldBeCaught(a)) continue;
                        float cost = AllyControlCostFor(a);
                        if (cost > 0f) (burst.AllyControl ?? (burst.AllyControl = new Dictionary<UnitEntityData, float>()))[a] = cost;
                    }
                }
                // Test[4], author-approved: protect an already accepted attack approach from a new lasting circle.
                // This reads the current command/range only; uncertain shapes keep the existing appraisal below.
                var committedAlly = CommittedApproachCaught(ctx, ability, profile, target.Position, harmfulArea,
                    wouldBeCaught, out string committedWhy);
                if (committedAlly != null)
                {
                    why = "friendly fire on committed approach";
                    ReportOnce($"committed-area|{unit.UniqueId}|{ability.Blueprint.AssetGuid}|{committedAlly.UniqueId}|{CombatMemory.Round}",
                        $"[Walk] {unit.CharacterName}: withhold {ability.Name}: {committedWhy}");
                    return 0f;
                }
                // ★ v0.3.14: a lasting area also costs the melee allies fighting at its edge: they walk in (a save, then
                // entangled) or give up the enemies inside. Seelah was next to the Baphomet Cultist when Orvath's
                // Entangle went down on it and walked in next turn. Half the cost of an ally caught inside.
                // Also melee allies further away whose nearest enemy stands inside: they will walk in to fight it
                // (Seelah charged into Orvath's round-1 Entangle twice in the 0.3.14 test).
                if (harmfulArea && profile.SpawnedAreas.Any())
                {
                    Func<UnitEntityData, bool> headsInto = a =>
                    {
                        var nearest = ctx.Enemies.OrderBy(e => Vector3.Distance(a.Position, e.Position)).FirstOrDefault();
                        return nearest != null && Vector3.Distance(nearest.Position, target.Position) <= profile.AoERadius;
                    };
                    allyControlCost += ctx.Allies
                        .Where(a => a != unit && !affectedAllies.Contains(a) && !UsesRangedWeapon(a) &&
                                    (Vector3.Distance(a.Position, target.Position) <= profile.AoERadius + 2.5f + a.Corpulence || headsInto(a)) &&
                                    wouldBeCaught(a))
                        .Sum(a => 0.5f * ValueModel.PerRound(Level(a)) * strength *
                            Math.Max(effectRounds, SelectedBuffAllyRounds(ctx, ability, profile, a)));
                    // ★ v0.3.19 (test7): a downed ally lying where the area lands - whoever brings it back has to walk
                    // in (a save, then a fall or worse), and in real time a fall keeps the walker down while it stands
                    // there. Half of what reviving it is worth. Orvath's Grease went down on the unconscious Camellia
                    // (0.3.19-test6 real-time log, fight 3) and every revive after it was priced as walking into Grease:
                    // she and Seelah stayed down for 17 rounds.
                    var downedInside = DownedRecipients();
                    // ★ v0.3.19 (test8): only when someone in the party can bring it back - with no healer, covering it
                    // costs nothing.
                    if (downedInside.Count > 0 && PartyCanRevive(ctx, downedInside))
                        allyControlCost += downedInside.Sum(a => 0.5f * ValueModel.ReviveWorth(Level(a), ctx.ExpectedRounds, IsSummon(a)));
                }
                bool groundControl = IsGroundControl(profile);
                foreach (var enemy in affectedEnemies)
                {
                    if (fusionControl != null && fusionControl.TryGetValue(enemy, out float jointControl))
                    {
                        controlValue += jointControl;
                        if (enemy == target && jointControl > 0f) ctx.AimCounted = true;
                        continue;
                    }
                    if (fusionOutcomes && !profile.DealsDamage &&
                        TryFusionControlRounds(ctx, ability, profile, enemy, false, out float ownControlRounds, out float ownPassRounds))
                    {
                        float ownChance = CombatMath.EffectChance(unit, enemy, ability, profile, damage: false);
                        float ownControl = ownChance *
                                           CombatMath.ControlWorth(enemy) * ownControlRounds;
                        // ★ Fusion F4: control the cast leaves on a passed root save. For a fusion the damage-side
                        // chance is the delivery alone (EffectChanceCore), the save is weighted here.
                        if (ownPassRounds > 0f && profile.Save != Kingmaker.EntitySystem.Stats.SavingThrowType.Unknown)
                        {
                            float delivered = CombatMath.EffectChance(unit, enemy, ability, profile, damage: true);
                            float passChance = 1f - CombatMath.SaveFailChance(ability, profile.Save, enemy);
                            ownControl += delivered * passChance * CombatMath.ControlWorth(enemy) * ownPassRounds;
                            ownChance = ownControlRounds > 0f ? delivered : delivered * passChance;
                        }
                        if (ownControl > 0f && profile.IsAoE && profile.InOwnSideArea(unit, enemy)) ownControl = 0f;
                        controlValue += ownControl;
                        if (enemy == target && ownControl > 0f) ctx.AimCounted = true;
                        if (geometryChance.HasValue && ownControl > 0f)
                            geometryChance = Math.Max(geometryChance.Value, ownChance);
                        continue;
                    }
                    // ★ v0.3.18 (C2): the game's buff immunities (descriptor, specific buff) too.
                    if (fusionOutcomes && !profile.DealsDamage) FusionValueFallback(ability, profile);
                    // ★ Fusion F4: the forecast below weights every buff by the fail chance. A fusion with an effect on a
                    // passed save or on both outcomes gets no control credit for a recipient the joint value cannot price.
                    // ★ Fusion F7: nor for a pooled fusion - the forecast below would credit a sleep that the cast's own later
                    // damage wakes.
                    if (profile.FusionOutcomeEffectLocation != null || profile.FusionSharedHd) continue;
                    // ★ Fusion coverage C6: temporary hit points the target gains are no debuff (CarrierBenefit prices them).
                    var buffs = profile.TargetBuffs.Where(b => (ForecastApplies(b, enemy) ?? profile.BuffAppliesTo(b, ability, enemy)) != EffectApplies.No &&
                                                               !CombatMath.BuffImmune(enemy, b, ability) &&
                                                               CombatMath.CarrierPlanOf(b).Kind != CombatMath.CarrierKind.Benefit).ToList();
                    // ★ v0.3.21: a pit holds by itself, with or without a buff.
                    if (buffs.Count == 0 && !profile.PitHolds(enemy) && profile.RandomizedOutcomes.Count == 0) continue;
                    if (profile.Pit != null && !profile.PitHolds(enemy)) continue;
                    if (buffs.Count > 0 && profile.RandomizedOutcomes.Count == 0 && buffs.Any(b => enemy.Buffs.HasFact(b))) continue;
                    // ★ v0.3.13: already inside an active copy of this area from our side.
                    if (profile.IsAoE && profile.InOwnSideArea(unit, enemy)) continue;
                    // ★ v1.0.3 review5: real time - an ally's cast of the same area on its way takes this enemy already.
                    if (profile.IsAoE && CombatMemory.EffectPendingByOther(unit, ability, enemy)) continue;
                    if (profile.Control != CCType.None && AbilityClassifier.HasCCImmunity(enemy, profile.Control)) continue;
                    // ★ v0.5.80 review5: the upgrade (buff and immunity reads) only for an enemy already Shaken or worse.
                    if (profile.Intimidation != null && buffs.Count == 1 && buffs[0] == profile.Intimidation.Buff &&
                        AlreadyShakenOrWorse(enemy) &&
                        DemoralizeRules.SkipAlreadyShaken(true, HasDemoralizeUpgrade(ctx, ability, profile.Intimidation, enemy, castOrigin)))
                        continue;
                    // Spell resistance and spell immunity: in the effect chance below (0 when immune).
                    float p = CombatMath.SplashGatedEffectChance(unit, target, enemy, ability, profile, damage: false);
                    // ★ Fusion coverage C9: a buff behind a nested save lands only when that save fails too (Banshee Blast).
                    p *= CombatMath.NestedBuffFactor(ability, profile, buffs, enemy);
                    // Forecast eligibility excludes this recipient's own SR/save, already priced in EffectChance.
                    // A recognized graph has exactly one dependent buff; unrelated effects retain ordinary credit.
                    if (sharedHd != null && buffs.Count > 0 && buffs.All(sharedHd.Controls))
                        p *= buffs.Max(b => sharedHd.Eligibility(enemy, b));
                    // ★ v0.3.18 (review): Demoralize's buff needs its Intimidate check (only that buff: was applied to every
                    // effect of the ability through the effect chance).
                    if (profile.Intimidation != null && buffs.Contains(profile.Intimidation.Buff))
                    {
                        CombatMath.IntimidateOdds(unit, enemy, profile.Intimidation, out float intimidated, out _);
                        p *= intimidated;
                    }
                    // ★ v0.3.15: the duration of the branch that applies to this enemy, when the profile can tell.
                    float rounds = effectRounds;
                    float own = profile.EffectRoundsOn(ability, enemy, b => ForecastApplies(b, enemy));
                    if (own > 0f) rounds = Math.Min(rounds, Math.Max(1f, own));
                    // ★ v0.3.19 (test7): sleep ends at the first hit, and on the last enemy still acting every ally's
                    // attack goes to it: one round at most. Orvath put the last goblin back to sleep (9.7) while the
                    // archers shot it awake again (0.3.19-test6 turn-based log, fight 1).
                    if ((profile.Control & CCType.Sleep) != 0 && s_ActiveEnemies != null && s_ActiveEnemies.All(e => e == enemy) &&
                        ctx.Allies.Any(a => a != unit))
                        rounds = Math.Min(rounds, 1f);
                    // ★ v0.3.21 (verification audit): a plain debuff whose penalties can be read is worth what it takes away
                    // (ValueModel.DebuffShare); the flat share stays for one whose penalties cannot be read, and is the floor
                    // for one that also does something the reader cannot value (★ audit review: Symbol of Vulnerability's
                    // -4 saves come with a lower spell resistance and damage reduction).
                    float share = strength;
                    // ★ Fusion coverage C6: a round-tick control (Phantasmal Putrefaction) is on for the rounds its saves leave it.
                    bool ticked = false;
                    if (buffs.Count == 1 && TickControl(ability, buffs[0], enemy, own > 0f ? own : effectRounds,
                                                        controlHorizon, out float tickShare, out float tickRounds))
                    {
                        if (profile.RandomizedOutcomes.Count == 0 && !(tickShare > 0f && tickRounds > 0f)) continue;
                        share = tickShare * repeat;
                        rounds = tickRounds;
                        ticked = true;
                    }
                    // ★ v1.0.3 (issue 1): a control its bearer re-saves against each round holds for the rounds it fails (Hold Person,
                    // Command Undead), and an enemy taken over helps only while there are others to fight.
                    if (!ticked && buffs.Count > 0 && profile.Pit == null && profile.RandomizedOutcomes.Count == 0)
                    {
                        rounds = ExpectedHold(ctx, ability, buffs, enemy, rounds);
                        if ((profile.Control & CCType.Sleep) != 0) rounds *= SleepKept(ctx, enemy);
                        if (!(rounds > 0f)) continue;
                    }
                    bool revealOnly = buffs.Count > 0 && buffs.All(OnlyRevealUtility);
                    bool antiHealOnly = !ticked && !revealOnly && buffs.Count > 0 &&
                                        buffs.All(b => CombatMath.CarrierPlanOf(b).Kind == CombatMath.CarrierKind.AntiHeal);
                    float favoredValue = 0f;
                    bool favoredHandled = !ticked && !revealOnly && !antiHealOnly &&
                                          TryFavoredEnemyMarkWorth(ctx, ability, buffs, enemy, rounds, out favoredValue);
                    bool attackNearestOnly = !ticked && !revealOnly && !antiHealOnly && !favoredHandled &&
                                             buffs.Count > 0 && buffs.All(AbilityProfile.BuffHasAttackNearestOnly);
                    float atkPen = 0f, dmgPen = 0f, acPen = 0f, savePen = 0f;
                    float byParts = -1f;
                    if (!ticked && !revealOnly && !antiHealOnly && !favoredHandled && !attackNearestOnly &&
                        (buffs.Count > 0 || profile.Pit != null) && profile.AttackMark == null &&
                        profile.WorstOfTwoAttacks == null && profile.RedirectCarrier == null &&
                        profile.ControlStrength == ControlStrength.None)
                    {
                        byParts = DebuffShareOfWithPenalties(ctx, ability, enemy, buffs, out bool partial,
                            out atkPen, out dmgPen, out acPen, out savePen);
                        if (byParts >= 0f) share = partial ? Math.Max(byParts * repeat, strength) : byParts * repeat;
                        // ★ v0.9.0 M4.4: a save penalty sets up a partner caster's save spells (TeamComboRules).
                        if (byParts >= 0f && savePen >= 1f && !ctx.TurnedAllies.Contains(enemy))
                        {
                            float setup = SaveSetupBonus(ctx, enemy, share, savePen, out var partner);
                            if (setup > 0f)
                            {
                                share += setup;
                                if (!reasons.Contains("save setup")) reasons.Add("save setup");
                                if (Main.VerboseOn && partner != null &&
                                    CombatMemory.FirstThisFight($"setup|{unit.UniqueId}|{ability.Blueprint.AssetGuid}|{partner.UniqueId}"))
                                    Main.Verbose($"[Combo] {unit.CharacterName}: {ability.Name} on {enemy.CharacterName} -{savePen:0.#} saves " +
                                                 $"for {partner.CharacterName}'s save spells (+{setup:P0} of its worth)");
                            }
                        }
                    }
                    bool turnedEnemy = ctx.TurnedAllies.Contains(enemy);
                    float poisonHp = buffs.Sum(b => CombatMath.PoisonHpLoss(ability, b, enemy, ctx.ExpectedRounds));
                    if (turnedEnemy && poisonHp > 0f)
                        allyControlCost += TurnedAllyRules.TurnedAllyStatDamageCost(p * poisonHp, enemy.HPLeft, AllyWorth(ctx, enemy));
                    if (turnedEnemy &&
                        TurnedAllyRules.SkipEnemyBuffOnTurnedAlly(
                            targetIsTurnedAlly: true,
                            hasControl: profile.ControlStrength >= ControlStrength.Soft || profile.Pit != null,
                            isMark: isMark || profile.AttackMark != null,
                            readParts: byParts >= 0f,
                            attackPenalty: atkPen,
                            damagePenalty: dmgPen,
                            armorPenalty: acPen,
                            savesPenalty: savePen))
                        continue;
                    // ★ v0.5.80 review5: only a one-round mark reads the engagement (the cap below and the unengaged halving
                    // both need oneShotMark), so the other debuffs and controls skip the scan.
                    bool otherAllyEngaging = oneShotMark && (enemy.CombatState?.EngagedUnits?.Any(u => u != unit && !unit.IsEnemy(u)) ?? false);
                    // ★ v0.5.80 review5: the cap is for one-round marks (Aid Another); a lasting unread mark keeps its value.
                    bool costlessUnreadMark = oneShotMark && !ticked && !revealOnly && !antiHealOnly && !favoredHandled && !attackNearestOnly &&
                        byParts < 0f && profile.AttackMark == null && profile.WorstOfTwoAttacks == null &&
                        profile.RedirectCarrier == null && CostsNothing(ability) &&
                        (slot == ActionSlot.Standard || slot == ActionSlot.FullRound);
                    if (costlessUnreadMark)
                        share = EnemyMarkRules.UnreadStandardMarkShare(share, true, oneShotMark, otherAllyEngaging);
                    float enemyValue = revealOnly ? p * RevealCombatGain(ctx, enemy) * rounds * repeat
                                     : antiHealOnly ? p * AntiHealValue(ctx, ability, buffs[0], enemy, rounds) * repeat
                                     : favoredHandled ? p * favoredValue
                                     : attackNearestOnly ? (enemy.Buffs.HasFact(buffs[0]) || enemy.Descriptor?.State?.HasConditionImmunity(UnitCondition.AttackNearest) == true ? 0f : p * ValueModel.RedirectedAttackWorth(1f, EnemyThreat.WeaponThreatOnParty(enemy, out _), CanRedirectToEnemy(ctx.Unit, enemy)))
                                     : (buffs.Count == 0 && profile.RandomizedOutcomes.Count > 0) ? 0f
                                     : p * CombatMath.ControlWorth(enemy) * share * rounds;
                    if (profile.RandomizedOutcomes.Count > 0)
                    {
                        float delivered = CombatMath.DeliveryChance(unit, enemy, ability, profile) * CombatMath.ShadowShare(ability, enemy);
                        float randVal = RandomizedEnemyValue(ctx, ability, profile, enemy, rounds, controlHorizon, p, delivered);
                        enemyValue = Math.Max(enemyValue, randVal);
                    }
                    if (profile.WorstOfTwoAttacks != null || profile.RedirectCarrier != null)
                        enemyValue = p * SummonDebuffWorth(ctx, ability, profile, enemy, rounds) * repeat;
                    if (profile.AttackMark != null)
                        enemyValue = p * OwnAttackMarkWorth(ctx, ability, profile.AttackMark, enemy, rounds);
                    if (profile.StatDamageCarrier && profile.ControlStrength == ControlStrength.None &&
                        buffs.All(CombatMath.HasPoisonStatDamage)) enemyValue = 0f;
                    // Stat damage contributes damage-equivalent utility, never a hit-point kill quote.
                    if (poisonHp > 0f && !turnedEnemy)
                    {
                        float poisonValue = DamageValue(enemy, 0f, 0f, onHitUtility: p * poisonHp);
                        enemyValue = profile.ControlStrength == ControlStrength.None ? poisonValue : enemyValue + poisonValue;
                    }
                    // ★ v0.3.18 (test10): what Demoralize adds or replaces for this caster (Frightening Thug, Hellknight,
                    // Shatter Confidence, Trickster) on a successful check (p already holds the check's chance).
                    if (profile.Intimidation != null && buffs.Contains(profile.Intimidation.Buff))
                        enemyValue += p * CombatMath.ControlWorth(enemy) * repeat *
                                      DemoralizeUpgrades(ctx, ability, profile.Intimidation, enemy, castOrigin, strength / repeat, rounds);
                    // ★ v0.3.9: an enemy that already cannot act (asleep, paralysed, stunned) gains little from more
                    // control: Orvath stunned (Grasp Heart) the Mite Scout he had just put to sleep.
                    // ★ v0.3.18 (review): x0.4 on top of Threat's own x0.25 for a disabled enemy - 0.1 of its worth, as
                    // meant; the two discounts together had made it 0.025.
                    if (CombatMath.IsDisabled(enemy)) enemyValue *= 0.4f;
                    // ★ v1.0.3 review4: a pit that takes the last enemies leaves the party nobody to fight.
                    if (enemyValue > 0f && pitTake != null) enemyValue *= pitTake.Share(enemy);
                    // ★ v0.9.0 M4.4: a ground-control area adds little on an enemy another of the party's areas holds the same way.
                    if (enemyValue > 0f && groundControl && HeldByOtherPartyArea(ctx, profile, enemy))
                        enemyValue *= TeamComboRules.GroundOverlap(true);
                    // A one-round mark only pays off when someone else in the party is fighting that enemy now.
                    if (oneShotMark && !costlessUnreadMark && !otherAllyEngaging)
                        enemyValue *= 0.5f;
                    if (geometryChance.HasValue && enemyValue > 0f) geometryChance = Math.Max(geometryChance.Value, p);
                    controlValue += enemyValue;
                    if (enemy == target && enemyValue > 0f) ctx.AimCounted = true;
                }
                controlValue = RoleRules.ScaleControlNet(controlValue, allyControlCost, ctx.Settings.Role);
                if (consumable) outsideItemRestraint -= allyControlCost;
                if (controlValue > 0f)
                {
                    value += controlValue;
                    slotSensitive += controlValue;
                    reasons.Add(profile.ControlStrength == ControlStrength.Hard || profile.RandomizedOutcomes.Count > 0 ? "cc" : isMark ? "mark" : "debuff");
                }
                // ★ v0.3.28 test 12: allies it catches cost more than the enemies it holds: that counts against the option
                // (it was cut off at nothing, as for damage).
                else if (controlValue < 0f && allyControlCost > 0f)
                {
                    value += controlValue;
                    if (!reasons.Contains("friendly fire")) reasons.Add("friendly fire");
                }
            }

            // --- combat maneuvers (★ v0.3.18, AA-4) ---
            if (profile.Maneuvers.Count > 0 && affectedEnemies.Count > 0)
            {
                float maneuverValue = 0f;
                foreach (var enemy in affectedEnemies)
                {
                    foreach (var maneuver in profile.Maneuvers)
                    {
                        if (profile.AppliesTo(maneuver.Action, ability, enemy) == EffectApplies.No) continue;
                        float strength = ManeuverStrength(unit, enemy, ability, maneuver.Type, out bool lasting);
                        if (strength <= 0f) continue;
                        float chance, rounds;
                        if (maneuver.Knockdown)
                        {
                            // ★ v0.3.23 (bombs task): a knockdown has no maneuver roll - it lands with the effect: spell
                            // resistance, the attack roll and, for an ability with a save, a failed save (Force Bomb's
                            // Reflex). Nothing more on a target already down or getting up.
                            if (enemy.Descriptor.State.Prone.Active || (enemy.View?.IsGetUp ?? false)) continue;
                            chance = CombatMath.EffectChance(unit, enemy, ability, profile, damage: false);
                            rounds = 1f;
                        }
                        else
                        {
                            CombatMath.ManeuverOdds(unit, enemy, ability, maneuver, out chance, out rounds);
                            // ★ v0.3.18 (review): the maneuver comes after the spell's resistance check and its attack roll
                            // (Hydraulic Push; an infusion's blast must hit first).
                            chance *= CombatMath.SpellResistancePass(unit, enemy, ability);
                            if (profile.NeedsAttackRoll) chance *= CombatMath.SpellAttackHitChance(unit, enemy, ability);
                        }
                        float part = chance * CombatMath.ControlWorth(enemy) * strength *
                                     (lasting ? Math.Min(Math.Max(1f, rounds), Math.Min(ctx.ExpectedRounds, 3f)) : 1f);
                        if (CombatMath.IsDisabled(enemy)) part *= 0.4f;   // with Threat's x0.25: 0.1, as for control
                        maneuverValue += part;
                        if (enemy == target && part > 0f) ctx.AimCounted = true;
                    }
                }
                if (maneuverValue > 0f)
                {
                    maneuverValue *= RoleWeight(ctx, RoleCategory.Control);
                    value += maneuverValue;
                    slotSensitive += maneuverValue;
                    reasons.Add("maneuver");
                }
            }

            // --- buffs on allies / self ---
            bool appliesHelpfulBuff = !profile.HarmfulEffects || profile.HelpfulToAllies
                ? (!targetIsEnemy && profile.TargetBuffs.Count > 0) || profile.CasterBuffs.Count > 0
                : profile.CasterBuffs.Count > 0;
            // ★ v0.3.1: buffs that come with a heal for that recipient (Lay On Hands mercies, hidden trackers) are part of
            // the heal, not a reason to cast it at full HP; a cleanse's buffs are judged by what it removes (below); a
            // one-round self-buff (Perfect Strike) is useless when no attack is left after paying for it.
            bool attackAfter = slot == ActionSlot.Free || slot == ActionSlot.Swift ? ctx.HasStandard || ctx.CanFullAttack
                             : slot == ActionSlot.Move ? ctx.HasStandard
                             : false;
            bool casterBuffsAppraised = false;
            if (appliesHelpfulBuff && !profile.DealsDamage && !profile.IsCleanse && !profile.HealsBurn)
            {
                float buffValue = 0f;
                float buffScale = (ctx.Round <= 2 ? 1f : 0.6f) * Math.Min(1.2f, 0.4f + ctx.Difficulty);
                var recipients = profile.TargetBuffs.Count > 0 && !targetIsEnemy ? affectedAllies : new List<UnitEntityData> { unit };
                var allBuffs = profile.TargetBuffs.Count > 0 && !targetIsEnemy ? profile.TargetBuffs : profile.CasterBuffs;
                // ★ v1.0.3: five recipients are valued; a buff that stops spells is asked of everyone it reaches.
                // ★ v1.0.6 review2: "Do not buff allies": the others' gains count nothing, so everyone reached is looked at (its
                // own share may stand last in the list) - most of them for a moment only.
                bool selfOnlyBuffs = ctx.Settings?.NoAllyBuffing == true;
                bool stopsSpells = (recipients.Count > 5 || selfOnlyBuffs) && allBuffs.Any(StopsSpells);
                // ★ v1.0.7: five recipients it is new to; who already has it no longer takes one of the five places.
                int placesLeft = stopsSpells || selfOnlyBuffs ? int.MaxValue : 5;
                foreach (var ally in recipients)
                {
                    if (placesLeft <= 0) break;
                    bool withheld = !MayBuff(ctx.Settings, unit, ally);
                    // ★ v0.3.21 (gaps): a buff that only carries a read aura is valued by the aura (below), not on its bearer.
                    var buffs = allBuffs.Where(b => profile.BuffAppliesTo(b, ability, ally) != EffectApplies.No &&
                                                    !AuraOnlyCarrier(profile, b)).ToList();
                    // ★ v0.3.25 (Psionics): a held state the caster gets back is worth what depends on it (RegainValue, below).
                    if (ally == unit && ability.SourceItem == null && AppliesMarkerState(profile, buffs)) buffs = buffs.Where(b => !RegainsHeldState(unit, profile, b)).ToList();
                    if (buffs.Count == 0) continue;
                    // ★ v1.0.3 (issue 10): a size or form that would throw a rider off its mount (Enlarge Person on mounted Seelah).
                    // An area that reaches the pair as well costs what the ride is worth.
                    var throws = RideSafety.EndingRide(buffs, ally);
                    if (throws != null)
                    {
                        ReportOnce($"ride|{CombatMemory.Fight}|{ability.Blueprint.AssetGuid}|{ally.UniqueId}",
                            () => $"[Mounted] {unit.CharacterName}: {ability.Name} on {ally.CharacterName} withheld: {throws.name} would end the ride");
                        if (ally != target && !ally.Buffs.HasFact(throws)) buffValue -= AllyWorth(ctx, ally) * RideSafetyRules.RideShare;
                        continue;
                    }
                    if (withheld && !stopsSpells) continue;
                    // ★ suppressed buffs (slice C1): a buff the recipient's form or another effect suppresses the moment it
                    // arrives does nothing (Buff.OnAttach asks UnitPartBuffSuppress): Enlarge Person or Haste on a wild-shaped
                    // or Shifter-formed ally, Mirror Image under Elemental Body.
                    buffs = BuffSuppression.FilterOnArrival(ability, buffs, ally, out var suppressed);
                    if (buffs.Count == 0)
                    {
                        ReportOnce($"suppressed|{CombatMemory.Fight}|{ability.Blueprint.AssetGuid}|{ally.UniqueId}",
                            () => $"[Buff] {unit.CharacterName}: {ability.Name} on {ally.CharacterName} withheld: {suppressed.name} " +
                                  $"would be suppressed by {BuffSuppression.SuppressorName(ability, suppressed, ally)}");
                        continue;
                    }
                    if (buffs.Any(b => ally.Buffs.HasFact(b))) continue;                    // already active
                    placesLeft--;
                    // ★ v0.3.8: an enchanting ability whose enchantment is still on the weapon.
                    if (profile.Enchants && profile.EnchantmentsPresent(unit, ally) == true) continue;
                    if (profile.Heals.Any(h => profile.AppliesTo(h, ability, ally) != EffectApplies.No)) continue;
                    if (profile.BuffsLastOneRound && ally == unit && !attackAfter) continue;
                    if (CombatMemory.LastCastRound(unit, ability, ally) == ctx.Round) continue; // cast this round already

                    float shadowBuff = CombatMath.ShadowShare(ability, ally);
                    if (!(shadowBuff > 0f)) continue;

                    // A mode switch (Shift Form: Overlord ↔ Mortal Guise) removes a good buff: only worth it if better.
                    var replaced = profile.BeneficialBuffsRemoved(ability, ally);
                    // ★ v0.3.24 (Psionics): a held state the ability spends (psionic focus) is no mode switch: the buff is
                    // appraised as usual and the state's cost is charged at the end (SpentStateCost).
                    if (ally == unit && replaced.Count > 0)
                        replaced = replaced.Where(b => !IsHeldState(ctx, ability, profile, b)).ToList();
                    // ★ v0.3.19 (test11): what the buff does for this recipient, part by part, in damage-equivalent points
                    // (TacticalEngine.Buffs.cs); a mode switch keeps the comparison of qualities below.
                    var appraisal = replaced.Count == 0 ? AppraiseBuff(ctx, ability, profile, buffs, ally) : null;
                    float worth = 0f;
                    bool switchJudged = false;
                    // ★ v0.3.30 test 1 (bug report, Profane Ascension): a switch between buffs that can both be read for this
                    // recipient is judged by what each does for it, with the margin of a unique move. The quality labels
                    // (0.8 for any physical stat, 0.7 for any mental one) put Strength in place of a mental-stat
                    // invocation on Orvath, the Dark Elementalist whose blasts use Intelligence, as a gain of 1.3.
                    if (replaced.Count > 0)
                    {
                        var incoming = AppraiseBuff(ctx, ability, profile, buffs, ally);
                        if (incoming != null && incoming.Modelled && ReplacedWorth(ctx, ability, profile, replaced, ally, out float lostWorth))
                        {
                            float gain = ValueModel.BuffSwitchGain(incoming.Value * shadowBuff, lostWorth);
                            if (gain <= 0f) continue;
                            reasons.Add($"replaces {string.Join(", ", replaced.Select(r => r.Blueprint.name))} -{lostWorth:0.#}");
                            worth = gain;
                            switchJudged = true;
                        }
                    }
                    if (switchJudged)
                    {
                        if (withheld) continue;
                        if (ReferenceEquals(allBuffs, profile.CasterBuffs) && ally == unit) casterBuffsAppraised = true;
                    }
                    else if (appraisal != null && appraisal.Modelled)
                    {
                        if (ReferenceEquals(allBuffs, profile.CasterBuffs) && ally == unit) casterBuffsAppraised = true;
                        float modelledWorth = appraisal.Value * shadowBuff;
                        if (modelledWorth <= 0f)
                        {
                            // ★ v1.0.3 (user report 13): an area buff that harms this ally costs what it takes. The Rage spell
                            // reaches every ally within 30 feet and has no acceptance switch (only a skald's Inspired Rage and
                            // Incite Rage have): Ember's lost spells counted 0 beside the fighters' gain.
                            if (modelledWorth < 0f)
                            {
                                buffValue += modelledWorth;
                                reasons.Add($"{ally.CharacterName} loses {-modelledWorth:0.#}");
                            }
                            continue;
                        }
                        if (withheld) continue;   // only what the buff takes from it counts
                        worth = modelledWorth;
                        if (shadowBuff < 0.999f)
                            s_LastAppraisal[AppraisalKey(unit, ability, ally)] = $"{worth:0.#}: shadow {shadowBuff:P0}, {appraisal.Detail}";
                    }
                    else
                    {
                        // ★ v0.3.2: what the buff actually does, for this recipient. Treat Affliction, Feather Step and Mage
                        // Armor on a paladin in plate were valued like Enlarge Person in v0.3.1.
                        if (withheld) continue;
                        float quality = BuffQuality(ability, profile, buffs, ally);
                        if (quality <= 0f) continue;
                        if (replaced.Count > 0)
                        {
                            float lost = replaced.Max(b => BuffEffectAnalyzer.GetCombatValue(b.Blueprint));
                            if (quality <= lost + 0.05f) continue;
                            quality -= lost;
                        }
                        bool fighting = (ally.CombatState?.IsEngaged ?? false) || ally == unit;
                        float perRound = ValueModel.BuffPerRound(level);
                        float rounds = BuffRounds(profile, ctx.ExpectedRounds);
                        worth = perRound * rounds * quality * (fighting ? 1f : 0.6f) * buffScale *
                                RoleWeight(ctx, ally == unit ? RoleCategory.SelfBuff : RoleCategory.AllyBuff) * shadowBuff;
                        // ★ v0.3.19 (test11): an effect none of whose parts can be read is not understood: on a main
                        // action (the turn's Standard, Move or full round) it counts at 60 % - the player's preference for
                        // restraint when the case for a buff is weak. Free and swift ones keep their value.
                        bool mainSlot = slot != ActionSlot.Free && slot != ActionSlot.Swift;
                        if (mainSlot) worth *= 0.6f;
                        s_LastAppraisal[AppraisalKey(unit, ability, ally)] =
                            $"{worth:0.#}: effect not read (quality {quality:0.##} x level{(mainSlot ? ", 60 % on a main action" : "")}{(shadowBuff < 0.999f ? $", shadow {shadowBuff:P0}" : "")})";
                    }
                    // ★ v0.3.30 test 1 (bug report, reproduced by the author: Lann cast Profane Invocation 25 times in one fight, a free
                    // action each). A unique buff (UniqueBuff) its caster keeps on another ally leaves that ally when it is put
                    // on this one (UnitPartUniqueBuffs.NewBuff): Dexterity went Aeiluvetar 6.2 -> Seelah 7.5 -> Aeiluvetar 6.6,
                    // and so on, each counted as a pure gain. Now the holder's loss counts, the move needs a clearly better
                    // recipient (ValueModel.BuffSwitchGain), and it moves at most once a round, as unique marks do.
                    var held = UniqueBuffHeldElsewhere(ctx, unit, buffs, ally, out var holder);
                    if (held != null)
                    {
                        int? placed = UniqueBuffPlacedRound(unit, held, holder);
                        if (placed == ctx.Round)
                        {
                            UniqueKeptNote(unit, ability, holder, $"put on {holder.CharacterName} this round");
                            continue;
                        }
                        var heldAppraisal = AppraiseHeldBuff(ctx, ability, profile, buffs, holder, held);
                        float kept;
                        if (heldAppraisal != null && heldAppraisal.Modelled) kept = Math.Max(0f, heldAppraisal.Value);
                        else
                        {
                            float heldQuality = BuffQuality(ability, profile, buffs, holder, held: true);
                            bool holderFighting = (holder.CombatState?.IsEngaged ?? false) || holder == unit;
                            kept = ValueModel.BuffPerRound(level) * BuffRounds(profile, ctx.ExpectedRounds) * heldQuality *
                                   (holderFighting ? 1f : 0.6f) * buffScale *
                                   RoleWeight(ctx, holder == unit ? RoleCategory.SelfBuff : RoleCategory.AllyBuff) *
                                   (slot != ActionSlot.Free && slot != ActionSlot.Swift ? 0.6f : 1f);
                        }
                        float gain = ValueModel.BuffSwitchGain(worth, kept);
                        if (gain <= 0f)
                        {
                            UniqueKeptNote(unit, ability, holder, $"{ally.CharacterName} {worth:0.#} is not clearly better than {kept:0.#} there");
                            continue;
                        }
                        // ★ v0.3.30 competence3: and it settles where it was put for a few rounds (ValueModel.UniqueMoveAllowed).
                        int? since = placed.HasValue ? ctx.Round - placed.Value : (int?)null;
                        if (!ValueModel.UniqueMoveAllowed(since, gain))
                        {
                            UniqueKeptNote(unit, ability, holder, $"put there {since} round(s) ago; moving to {ally.CharacterName} gains only {gain:0.#}");
                            continue;
                        }
                        reasons.Add($"from {holder.CharacterName} -{kept:0.#}");
                        worth = gain;
                    }
                    // ★ v0.3.50 review1: another stat variant can remove a freshly placed unique sibling on this
                    // recipient without moving that same buff elsewhere. Settle the actual removed buff too, using
                    // its own source cast and the net gain after both losses. Unrelated tiers remain independent.
                    int? replacedAge = NewestUniqueReplacementAge(unit, replaced, ally, ctx.Round);
                    if (!ValueModel.UniqueReplacementAllowed(replacedAge, worth))
                    {
                        UniqueKeptNote(unit, ability, ally, $"its current buff was put there {replacedAge} round(s) ago; replacing it gains only {worth:0.#}");
                        continue;
                    }
                    // ★ v0.3.19 (test9): a buff that makes the ally bigger can put it into a harmful area it stands beside
                    // (Enlarge Person put Seelah into Orvath's Grease). The cost is the ally's, in full.
                    float grows = GrowthIntoAreaCost(ctx, ally, buffs, out string grownInto) * shadowBuff;
                    if (grows > 0f)
                    {
                        reasons.Add($"grows into {grownInto} -{grows:F1}");
                        if (worth <= grows) continue;
                        worth -= grows;
                    }
                    if (shadowBuff < 0.999f) reasons.Add($"shadow {shadowBuff:P0}");
                    buffValue += worth;
                }
                if (buffValue > 0f)
                {
                    value += buffValue;
                    reasons.Add("buff");
                }
            }

            // --- a held state the caster has lost and this ability puts back (★ v0.3.25: psionic focus) ---
            float regained = RegainValue(ctx, ability, profile, target, slot, out string regainNote);
            if (regained > 0f)
            {
                value += regained;
                reasons.Add(regainNote);
            }

            // --- auras a buff carries around its bearer (★ v0.3.21 gaps: TacticalEngine.Auras.cs) ---
            if (profile.Auras.Count > 0)
            {
                float auraValue = AuraValue(ctx, ability, profile, target, out string auraNote);
                if (auraValue > 0f)
                {
                    value += auraValue;
                    reasons.Add(auraNote ?? "aura");
                }
            }

            // --- cleanses (Remove Fear, Treat Affliction, Lay On Hands mercies...): only when the target has something to remove ---
            if (profile.RemovesAnything && affectedAllies.Count > 0)
            {
                float cleanseValue = 0f;
                float horizon = Math.Min(ctx.ExpectedRounds, 3f);
                float partial = 1f;   // the smallest share below 1, for the label
                foreach (var ally in affectedAllies)
                {
                    // ★ review follow-up F3 (C-R1): a suppressed debuff counts for the rounds it acts within the horizon
                    // after its suppressor ends, not the whole horizon (the dispel worth's rule, DispelValue).
                    float share = profile.RemovedActiveShare(ability, ally, horizon);
                    if (!(share > 0f)) continue;
                    if (share < partial) partial = share;
                    bool fighting = (ally.CombatState?.IsEngaged ?? false) || ally == unit;
                    float ordinary = (2f + 2f * level) * horizon * (fighting ? 1f : 0.6f) * share;
                    // ★ coverage5: or what the removed effects cost the ally (confusion, fear, a hold), when that is more.
                    cleanseValue += Math.Max(Math.Max(ordinary, RemovalRelief(ctx, ability, profile, ally, horizon)),
                                             AttachedCleanseWorth(ctx, ability, profile, ally));
                }
                if (cleanseValue > 0f)
                {
                    float cleanseWorth = cleanseValue * RoleWeight(ctx, RoleCategory.Heal);
                    value += cleanseWorth;
                    if (consumable) outsideItemRestraint += cleanseWorth;
                    reasons.Add(partial < 1f ? $"cleanse ({partial:P0} after suppression)" : "cleanse");
                }
            }

            // --- ★ v0.5.0 roadmap (Batch 7D): stat-damage/drain and negative-level restoration (Lesser/Greater Restoration) ---
            if (profile.RestoresStatsOrLevels && affectedAllies.Count > 0)
            {
                float restoration = RestorationRelief(ctx, ability, profile, affectedAllies);
                if (restoration > 0f)
                {
                    float restorationWorth = restoration * RoleWeight(ctx, RoleCategory.Heal);
                    value += restorationWorth;
                    if (consumable) outsideItemRestraint += restorationWorth;
                    reasons.Add("restore");
                }
            }

            // --- ★ coverage4 (author request): freeing an ally under an enemy's control (a dispel, a removal of the hold) ---
            if (ctx.TurnedAllies.Count > 0 && (profile.DispelActions.Count > 0 || profile.RemovesAnything || SuppressesOnRecipient(profile)))
            {
                float freedValue = FreeingValue(ctx, ability, profile, target, affectedEnemies, out string freedNote);
                if (freedValue != 0f)
                {
                    value += freedValue;
                    if (consumable) outsideItemRestraint += freedValue;
                    reasons.Add(freedNote);
                }
            }

            // --- ★ coverage5 (author request, 0.3.52 user report): dispels priced by what they take off - an enemy's buffs, an
            // ally's harmful effects, and the party's own buffs a dispel would take first (TacticalEngine.Relief.cs) ---
            bool dispelPriced = false;
            if (profile.DispelActions.Count > 0 &&
                TryDispelValue(ctx, ability, profile, actualAim, affectedEnemies, affectedAllies, out float dispelWorth, out string dispelNote, out float dispelOutsideRestraint))
            {
                dispelPriced = true;
                if (consumable) outsideItemRestraint += dispelOutsideRestraint;
                if (dispelWorth != 0f)
                {
                    value += dispelWorth;
                    reasons.Add(dispelNote);
                }
            }
            if (profile.IsAreaDismiss && actualAim != null)
            {
                dispelPriced = true;
                float dismissWorth = AreaDismissValue(ctx, actualAim, out string dismissNote);
                if (dismissWorth > 0f)
                {
                    value += dismissWorth;
                    reasons.Add(dismissNote);
                }
            }

            // --- ★ coverage5: a buff that switches off what hinders an ally (Remove Fear, Unbreakable Heart: SuppressBuffs) ---
            if (!targetIsEnemy && affectedAllies.Count > 0 && SuppressesOnRecipient(profile))
            {
                float reliefHorizon = ReliefHorizon(ctx), relief = 0f;
                foreach (var ally in affectedAllies) relief += SuppressionRelief(ctx, ability, profile, ally, reliefHorizon, out _);
                if (relief > 0f)
                {
                    float reliefWorth = relief * RoleWeight(ctx, RoleCategory.Heal);
                    value += reliefWorth;
                    if (consumable) outsideItemRestraint += reliefWorth;
                    reasons.Add("suppresses what hinders");
                }
            }

            // --- lengthening the caster's active effects (★ v0.3.19 class audit B2: Witch Cackle / Chant) ---
            if (profile.Extensions.Count > 0)
            {
                float extendValue = ExtensionValue(ctx, ability, profile, affectedEnemies, affectedAllies, out int lengthened);
                if (extendValue > 0f)
                {
                    value += extendValue;
                    reasons.Add($"extends {lengthened}");
                }
                else if (!profile.HarmfulEffects && profile.TargetBuffs.Count == 0 && value <= 0f)
                {
                    why = "nothing of its to lengthen";
                    return 0f;
                }
            }

            // --- effects the detector cannot verify: allow once per combat per target/caster ---
            // ★ v0.3.1: not for abilities whose effect IS verifiable (damage, heal, cleanse): a zero value there means
            // "not useful now" - a healing potion at full HP fell through to the "dispel" fallback (2.0) in v0.3.0.
            // Items never use the dispel/utility fallback: a consumable is gone once used.
            bool verifiable = profile.DealsDamage || profile.Heals.Count > 0 || (profile.RemovesFromTarget && !targetIsEnemy) ||
                              (profile.RestoresStatsOrLevels && !targetIsEnemy) || dispelPriced;
            if (value <= 0f && !verifiable &&
                (profile.Enchants || profile.Summons || profile.Dispels || profile.RemovesBuffs || !profile.HasDetectableEffect))
            {
                // ★ v0.3.18: a summon is once per fight whatever it was aimed at (a point summon has no target unit) -
                // ★ (review) while a creature the caster summoned is still fighting; once they are all gone it may summon
                // again.
                bool usedOnTarget = profile.Summons
                    ? CombatMemory.TimesUsed(unit, ability) > 0 && HasLivingSummon(ctx, unit)
                    : CombatMemory.LastCastRound(unit, ability, target).HasValue;
                if (!usedOnTarget)
                {
                    // ★ v0.3.18 (AA-1): the order is summon, then consumables (never a fallback), then dispel and removal
                    // before enchant (a dispel that also names an enchantment was valued as an enchant), and no "utility"
                    // value any more for an ability with no recognised effect at all: it was never chosen in seven logs,
                    // and it offered abilities such as Isekai's Planar Coliseum Return or Cosmic Store in combat. The
                    // coverage report lists those abilities ("effect not understood").
                    if (profile.Summons)
                    {
                        // ★ v0.3.70 F3 (author request): what the creatures it brings are worth in this fight
                        // (TacticalEngine.SummonChoice.cs); the spell-level formula only when no spawn action can be read.
                        float? creatures = null;
                        string creatureNote = null;
                        try { creatures = SummonWorth(ctx, ability, profile, out creatureNote); }
                        catch (Exception ex) { Main.Verbose($"[Summon] {ability.Name}: {ex.Message}"); }
                        float baseWorth = creatures ?? (3f + 3f * level) * Math.Min(ctx.ExpectedRounds, 4f) * 0.5f * (ctx.Enemies.Count >= 2 ? 1f : 0.6f);
                        if (creatureNote != null) reasons.Add(creatureNote);
                        // ★ v0.3.18 (test11): a creature that brings an area the game's AI will also drop on our melee
                        // fighters (a Dretch's Stinking Cloud) is worth less than one that does not, while the party has
                        // any: Orvath opened every fight with Summon Dretch, at the same value as Cambion and Quasit.
                        // ★ v0.3.19 (test2): whoever is left - the caster and the archers too: with both melee fighters down
                        // the Dretch was summoned at full value and its cloud caught Orvath, Lann and Aeiluvetar.
                        // ★ v0.3.23 (build5 review): what one more creature adds while the caster's earlier summons still
                        // fight (ValueModel.SummonCrowdShare), and the easy-fight restraint the day's spell slots and bombs
                        // already have (LimitedUseDiscount) for a summon that spends a slot or a daily resource. Each
                        // Demonic Art II summon is its own ability, so the once-per-fight rule above never applied across
                        // them: with two sleeping Dretches left (difficulty 0.10-0.14) Orvath summoned a different demon
                        // every round for six rounds (turn-based fight 6, R6-R11), all at full value.
                        int ownSummons = LivingSummons(ctx, unit);
                        float crowd = ValueModel.SummonCrowdShare(ownSummons);
                        bool daily = ability.SourceItem == null && (level > 0 && ability.Spellbook != null || profile.SpendsDailyResource) &&
                                     !ResourcesEndWithUnit(unit);
                        float easy = daily ? 1f - RestDiscount(ctx, ability) : 1f;
                        float summonRole = RoleWeight(ctx, RoleCategory.Summon) *
                                           RoleRules.OpeningSummonFactor(ctx.Settings.Role, ctx.Round, ownSummons);
                        value += DecisionMemoRules.SummonRawValue(baseWorth, ShadowSummonShare(ctx, ability),
                            profile.SummonCatchesAllies, crowd, easy, summonRole);
                        reasons.Add("summon" + (ownSummons > 0 ? $" ({ownSummons} of its own fighting: x{crowd:0.##})" : "") +
                                    (easy < 0.995f ? $" (easy fight x{easy:0.##})" : ""));
                    }
                    else if (ability.SourceItem != null)
                    {
                        // consumables: nothing verifiable to gain
                    }
                    else if (profile.Dispels || profile.RemovesBuffs)
                    {
                        // ★ v0.3.5: nothing to remove = nothing to gain; do not fall through to "utility" (Treat Affliction
                        // was offered as utility=1.0 on everyone in 0.3.4).
                        // Shared RT: another ally's identical treatment can still be in flight before its native
                        // exclusion marker arrives. Only withhold this unmodelled removal fallback; healing and
                        // independently valued effects retain their normal appraisal. Re-evaluate when it finishes.
                        if (HasSomethingToDispel(unit, target, profile, Math.Min(ctx.ExpectedRounds, 3f)) &&
                            (targetIsEnemy || !CombatMemory.CastPendingByOther(unit, ability, target)))
                        {
                            value += 2f;
                            reasons.Add("dispel");
                        }
                    }
                    else if (profile.Enchants)
                    {
                        // ★ v0.3.8: the fallback is for effects we cannot see. An enchantment that is still in place
                        // (its item enchantment, or the buff that carries it) is visible: nothing to gain. Camellia
                        // recast Spirit Weapon Enchantment at the start of four fights while it was active.
                        if (profile.EnchantmentActive(unit, target)) { why = "already active"; return 0f; }
                        // ★ v0.3.21: a weapon enchantment the AI can read is valued by what it adds to that weapon (keen on
                        // a weapon that is keen already, +1 on a +2 weapon: nothing), not by the spell level.
                        var recipient = targetIsEnemy ? unit : target;
                        if (!MayBuff(ctx.Settings, unit, recipient)) { why = "does not buff allies"; return 0f; }
                        var enchant = profile.WeaponEnchants.Count > 0 && !targetIsEnemy
                            ? AppraiseBuff(ctx, ability, profile, new List<Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff>(), recipient) : null;
                        if (enchant != null && enchant.Modelled)
                        {
                            if (enchant.Value <= 0f) { why = $"nothing to gain ({enchant.Detail})"; return 0f; }
                            value += enchant.Value;
                        }
                        else if (!consumable)
                            value += ValueModel.BuffPerRound(level) * ctx.ExpectedRounds * 0.5f *
                                     RoleWeight(ctx, recipient == unit ? RoleCategory.SelfBuff : RoleCategory.AllyBuff);
                        reasons.Add("enchant");
                    }
                    else if (!profile.HasDetectableEffect)
                    {
                        profile.DescribeStructureOnce();
                    }
                }
            }

            // Spell slots are a resource: in easy fights prefer weapons/cantrips over levelled spells.
            // ★ v0.3.17: only the damage and control parts, as the Spell Use setting says ("damage and control spells";
            // "buffs, heals and items are unaffected"). It discounted levelled heals and buffs too.
            // ★ v0.3.23 (bombs task): an Alchemist's daily bombs are such a resource too (AbilityProfile.ThrowsDailyBomb), with
            // the same easy-fight restraint (ValueModel.LimitedUseDiscount): a bomb a little better than the crossbow in a
            // fight the party is winning easily stays in the bag; in a hard fight nothing is taken off.
            // ★ v0.5.50 review: so are the uses per day of any other ability resource (SpendsDailyResource). Orvath's Grasp Heart
            // (Isekai, 3 + Charisma a day) was the first choice in all 17 of its decisions, 7 of them at difficulty 0.10-0.26
            // with one to three enemies left, over book spells that carried this restraint (Boneshaker, Blindness, Sleep).
            // ★ v0.5.50 review (author question on summons): not for a summoned creature. Its slots and uses per day go with it
            // when it is dismissed and never come back with a rest: there is no later fight to keep them for.
            bool dailyUse = ability.Spellbook == null && (profile.ThrowsDailyBomb || profile.SpendsDailyResource);
            if (!consumable && ability.SourceItem == null && ability.StickyTouch == null && slotSensitive > 0f &&
                (level > 0 && ability.Spellbook != null || dailyUse) && !ResourcesEndWithUnit(ctx.Unit))
            {
                float kept = slotSensitive * RestDiscount(ctx, ability);
                value -= kept;
                if (dailyUse && kept >= 0.05f) reasons.Add(profile.ThrowsDailyBomb ? $"daily bomb -{kept:0.#}" : $"daily use -{kept:0.#}");
            }

            // Removing a helpful caster buff is a loss even when it is not a restorable held state (Abandon Flesh).
            float removedCasterCost = CasterRemovalCost(ctx, ability, profile, target);
            if (removedCasterCost > 0f)
            {
                value -= removedCasterCost;
                if (consumable) outsideItemRestraint -= removedCasterCost;
                reasons.Add($"loses caster buff -{removedCasterCost:0.#}");
            }
            // ★ coverage7 follow-ups: and the heal that buff's removal gives (its Deactivated actions: Abandon Flesh's 2d6+3),
            // as worth as any heal of the caster - nothing at full HP, as the game's own AI keeps it for serious injury.
            float removalHeal = CasterRemovalHeal(ctx, ability, profile, target, out float removalHp);
            if (removalHeal > 0f)
            {
                value += removalHeal;
                if (consumable) outsideItemRestraint += removalHeal;
                reasons.Add($"its removal heals ~{removalHp:0} +{removalHeal:0.#}");
            }

            // ★ Item reading Slice 1 (1e): self-damage and Fatigue drawbacks on the caster (e.g. Scroll of Instant Recovery).
            float casterDrawback = CasterDrawbackCost(ctx, ability, profile, out string drawbackNote, skipDeactivated: casterBuffsAppraised);
            if (casterDrawback > 0f)
            {
                value -= casterDrawback;
                if (consumable) outsideItemRestraint -= casterDrawback;
                reasons.Add(drawbackNote);
            }

            // ★ v0.3.24 (Psionics): what spending a held state of the caster costs (TacticalEngine.HeldStates.cs).
            float spent = SpentStateCost(ctx, ability, profile, target, out string spentNote);
            if (spent > 0f)
            {
                value -= spent;
                if (consumable) outsideItemRestraint -= spent;
                reasons.Add(spentNote);
            }

            why = reasons.Count > 0 ? string.Join("+", reasons) : "none";
            return consumable ? ValueModel.ConsumableWorth(value, outsideItemRestraint, ctx.Difficulty) : value;
        }

        #endregion

        #region Movement

        private static void AddMovementCandidates(TacticalContext ctx, List<Candidate> list)
        {
            var unit = ctx.Unit;
            if (!ctx.HasMove && !ctx.HasStandard) return;
            if (!ctx.Permissions.CanWalk) return;
            if (ctx.NoMovementLeft || ctx.StepTaken) return;

            AddLeaveAreaCandidate(ctx, list);

            // "Can I already hurt someone from here with what I have left this turn?"
            // ★ v0.3.14: in real time "from here" counts while the action cooldown runs: a melee character next to an
            // enemy waits for its next swing instead of walking to another enemy (and provoking) every half second.
            bool anyAttackNow = list.Any(c => AttacksFromHere(c) && (CombatMemory.IsRealTime || Affordable(ctx, c)));
            bool rangedStyle = PrefersBackline(ctx);

            // ★ v0.3.6: anyone whose best main action is a spell that provokes in melee steps out first too (Camellia's
            // Cure Light Wounds failed while she was engaged) - unless that spell is aimed at an enemy next to her.
            // ★ v0.3.19 (test5): not a blast the game gathers power for in turn-based combat - after the walk the Move
            // action it gathers with is gone.
            // ★ v0.3.23 (build5 review): only options the Progressive policy will leave. It runs on the decision's list after
            // the candidates are built, so a step was made for a spell it then held back: Orvath stepped out of melee for
            // Command Undead, Boneshaker or Blindness ("held back" in the same decision) in nine turn-based turns and then
            // cast something he could have cast where he stood - twice giving up the walk to revive a downed Seelah.
            var policyHolds = StepPolicyHeldBack(ctx, list);
            Func<Candidate, bool> kept = c => policyHolds == null || !policyHolds.Contains(c);
            var bestMain = list.Where(c => c.Slot != ActionSlot.Free && c.Slot != ActionSlot.Swift && !c.NeedsMove && Affordable(ctx, c) &&
                                           (c.GatherPower == 0 || CombatMemory.IsRealTime) && kept(c))
                               .OrderByDescending(c => c.Value).FirstOrDefault();
            // ★ v0.3.23 (build5 review): turn-based, a 5-foot step forbids any other movement this turn (Affordable), so a
            // step for a cast also gives up the best option that walks first. Orvath stepped (3.1) away from a revive of
            // Seelah worth 44.0 that needed a short walk; the step's value had been measured against the best option in place.
            var bestAny = CombatMemory.IsRealTime ? bestMain
                : list.Where(c => c.Slot != ActionSlot.Free && c.Slot != ActionSlot.Swift && Affordable(ctx, c) &&
                                  (c.GatherPower == 0 || CombatMemory.IsRealTime) && kept(c))
                      .OrderByDescending(c => c.Value).FirstOrDefault();
            // ★ v0.3.18: or a ray, whose attack roll provokes (CastRiskCost holds what provoking costs it).
            // ★ v0.3.22 (fixes2 review, author-approved): the cast a step makes safe need not be the best action now. At
            // 11 % HP next to the Cultist Champion Camellia's own Cure Light Wounds was priced out by the attack of
            // opportunity it provokes, Demoralize (1.1) became the best action, and no step was offered because it only
            // followed that. The step now follows the provoking cast worth most without its risk, when that beats the
            // best action now; it is worth what the best action gains by the step (for the best action itself, the risk
            // the step removes, as before).
            Func<Candidate, bool> provokingCast = c => c != null && c.Kind == CandidateKind.Ability &&
                                c.Ability.RuntimeActionType == UnitCommand.CommandType.Standard &&
                                (c.Ability.ProvokeAttackOfOpportunity || c.CastRiskCost > 0f) &&
                                !(c.Aimed != null && ctx.Engagers.Contains(c.Aimed));
            var stepCast = list.Where(c => c.Slot != ActionSlot.Free && c.Slot != ActionSlot.Swift && !c.NeedsMove && Affordable(ctx, c) &&
                                           (c.GatherPower == 0 || CombatMemory.IsRealTime) && provokingCast(c) && kept(c))
                               .OrderByDescending(c => c.Value + c.CastRiskCost).FirstOrDefault();
            if (stepCast != null && bestAny != null && stepCast != bestAny && stepCast.Value + stepCast.CastRiskCost <= bestAny.Value)
                stepCast = null;
            bool castsInMelee = stepCast != null;

            // 1) Step out of melee before shooting/casting (5-foot step: no attack of opportunity, keeps full attack).
            // ★ v0.3.14: real time has no 5-foot step; there a ranged character backs off a few metres instead, paying
            // for the attacks of opportunity that provokes (MoveRisk), while its action cooldown runs or right before acting.
            bool realTime = CombatMemory.IsRealTime;
            if ((rangedStyle || castsInMelee) && ctx.Engagers.Count > 0 && (ctx.CanFiveFoot || (realTime && ctx.HasMove)) &&
                (ctx.HasStandard || ctx.CanFullAttack || realTime))
            {
                // ★ v0.3.10: an archer steps to a spot from which it can still shoot someone (Lann stepped out of melee
                // and then had nothing in range or sight without more movement, which the step forbids).
                Func<Vector3, bool> keepsTarget = null;
                // ★ v0.3.17: a caster's step must keep the spell's target in its range (only archers were checked; a
                // short-range spell could be left out of reach, and after a 5-foot step no other movement is allowed).
                // A cast on the caster itself goes wherever it steps (its own position must not hold the step back).
                if (castsInMelee && stepCast.Target != null && stepCast.Target != unit)
                {
                    float spellRange = stepCast.Ability.GetApproachDistance(stepCast.Target) * 0.95f;
                    var spellTarget = stepCast.Target;
                    Vector3 eye = unit.EyePosition - unit.Position;
                    keepsTarget = p => UnitCommand.IsUnitCloseEnough(spellTarget.Position, p, p + eye, spellRange, true, 0f);
                    // ★ v0.3.23 (build5 review): a cone leaves from the caster, so the step moves it. Orvath stepped for a
                    // Color Spray worth 130.5 there (turn-based fight 3, R3); from the new spot it caught fewer enemies (68.9)
                    // and he cast Grease instead. The step must keep every enemy the cone was valued on and add no ally.
                    // ★ Fusion coverage C4: a line leaves from the caster as well.
                    if (AbilityProfile.Get(stepCast.Ability)?.IsProjectileArea == true && stepCast.GeometryRecipients != null)
                    {
                        var castAbility = stepCast.Ability;
                        var aim = new TargetWrapper(spellTarget);
                        var counted = stepCast.GeometryRecipients.ToList();
                        var range = keepsTarget;
                        keepsTarget = p => range(p) && ProjectileKeepsRecipients(ctx, castAbility, aim, p, counted);
                    }
                }
                if (ctx.HasRangedWeapon && ctx.PureMageWeapon && !castsInMelee)
                {
                    float shotRange = ctx.Enemies.Where(e => !ctx.TurnedAllies.Contains(e))
                                                 .Select(e => CombatMath.EstimateWeaponAttack(unit, e, false))
                                                 .FirstOrDefault(x => x != null && x.IsRanged)?.Reach ?? 0f;
                    Vector3 eyeOffset = unit.EyePosition - unit.Position;
                    if (shotRange > 0f)
                        keepsTarget = p => ctx.Enemies.Any(e => !ctx.TurnedAllies.Contains(e) &&
                            UnitCommand.IsUnitCloseEnough(e.Position, p, p + eyeOffset, shotRange * 0.95f, true, 0f));
                }
                // ★ v0.3.14: the step is worth no more than what it makes possible. Aeiluvetar stepped out of melee
                // (valued 7.7, from the engagers' threat) and then had nothing better than a 0.5 shot: turn wasted.
                float followUp;
                int shots = 1;
                ItemEntityWeapon shotWeapon = null;
                if (castsInMelee)
                    followUp = stepCast.Value + stepCast.CastRiskCost;    // the spell without the risk of casting in melee
                else if (ctx.HasRangedWeapon && ctx.PureMageWeapon)
                {
                    followUp = 0f;
                    foreach (var e in ctx.Enemies)
                    {
                        if (ctx.TurnedAllies.Contains(e)) continue;
                        var est = CombatMath.EstimateWeaponAttack(unit, e, full: ctx.CanFullAttack && !PureMagePolicy.IsActive(ctx.Settings));
                        if (est == null || !est.IsRanged) continue;
                        // ★ v0.3.22 (fixes2 review, author-approved): a shot that would only wake a sleeper is no reason to step.
                        float shot = DamageValue(e, est) * AttackWeight(ctx, e, true) * WakeFactor(e, est.ExpectedDamage);
                        if (shot <= followUp) continue;
                        followUp = shot;
                        shots = est.Attacks;
                        shotWeapon = est.Weapon;
                    }
                }
                else
                    followUp = bestMain?.Value ?? 0f;
                float stepDistance = realTime ? 4f : ctx.FiveFootRange * 0.9f;
                // ★ v0.3.18 (test11): turn-based, a step spot whose real path was refused as longer than a step (a unit or
                // a corner in the way: "path 2.5m") is not offered again this turn; the other directions are, up to three
                // refusals. The engine offered the same spot again and Aeiluvetar shot from melee, provoking.
                var refusedSteps = realTime ? null : CombatMemory.ForTurn(unit).RefusedSteps;
                Func<Vector3, bool> stepAccept = keepsTarget;
                if (refusedSteps != null && refusedSteps.Count > 0)
                    stepAccept = p => (keepsTarget == null || keepsTarget(p)) && refusedSteps.All(q => Vector3.Distance(p, q) > 0.5f);
                var point = followUp >= MinQuickValue && (refusedSteps == null || refusedSteps.Count < 3)
                    ? FindRetreatPoint(ctx, stepDistance, stepAccept) : null;
                if (point.HasValue)
                {
                    // ★ v0.3.17: a caster's step is worth what casting here would lose (the risk priced into the spell);
                    // with a good Concentration that is little, and it casts defensively where it stands.
                    float value;
                    if (castsInMelee)
                    {
                        // What the cast still risks from the new spot (a step may leave it next to someone).
                        float lossThere = ProvokeLoss(ctx, stepCast.Ability, AbilityProfile.Get(stepCast.Ability), stepCast.Slot,
                                                      stepCast.Target, point.Value, followUp, out _, out _);
                        value = Math.Min(followUp, Math.Max(0f, followUp - lossThere - bestAny.Value));
                    }
                    else if (ctx.HasRangedWeapon)
                    {
                        // ★ v0.3.18 (B10): an archer's step is worth what shooting here would lose by provoking, less
                        // what it still risks from the new spot: nothing with Point Blank Master. It was 40 % of the
                        // engagers' Threat, whatever the shot risked.
                        Func<Vector3, float> loss = at =>
                        {
                            var r = AttackRollProvokeRisk(ctx, at, shots);
                            return r == null ? 0f : followUp * r.StopChance + r.Cost;
                        };
                        value = !ProvokeObserver.WeaponProvokes(unit, shotWeapon) ? 0f
                              : Math.Min(followUp, Math.Max(0f, loss(unit.Position) - loss(point.Value)));
                    }
                    else
                    {
                        // ★ v0.3.24 (build1 logs): less what the step gives up - a melee attack (out of reach after it)
                        // and, turn-based, every option that walks first (no movement after a 5-foot step). Orvath stepped
                        // for 3.1 away from a Color Spray needing a short walk (75.7, then 48.9: turn-based fight 4, R3-R4)
                        // and for 6.2 away from his full attack (28.3) to cast Grease (12.3, fight 12, R6).
                        float keeps = list.Where(c => c.Slot != ActionSlot.Free && c.Slot != ActionSlot.Swift && Affordable(ctx, c) &&
                                                      kept(c) && c.Kind != CandidateKind.WeaponAttack &&
                                                      (realTime || !c.NeedsMove && !c.MoveFirst))
                                          .Select(c => c.Value).DefaultIfEmpty(0f).Max();
                        float givenUp = Math.Max(0f, (bestAny?.Value ?? 0f) - keeps);
                        value = Math.Min(ctx.Engagers.Sum(CombatMath.Threat) * 0.4f, followUp) - givenUp;
                    }
                    string label = realTime ? "Back off out of melee" : "5ft step out of melee";
                    Disengage backOffRisk = null;
                    float preRisk = value;
                    if (realTime)
                    {
                        // ★ v0.3.28 test 2: a caster's or archer's back-off is worth the provoke it avoids, not its own
                        // safety - that offsets what leaving costs the others; a melee unit's is worth its engagers' Threat.
                        backOffRisk = MoveRisk(ctx, point.Value, ownSafetyCounted: !castsInMelee && !ctx.HasRangedWeapon);
                        // ★ v0.3.28 test 8 (test-7 real-time log): what the back-off makes possible happens only if the walk
                        // is not stopped (the withdraw's and every approach's rule). Camellia, entangled at 6 HP, chose a
                        // back-off worth 21.9 past two attacks of opportunity that dropped her 97 % of the time.
                        if (backOffRisk != null)
                        {
                            value = value * (1f - backOffRisk.StopChance) - backOffRisk.Cost;
                            label += backOffRisk.Tag;
                        }
                    }
                    list.Add(new Candidate
                    {
                        Kind = CandidateKind.Move, Slot = realTime ? ActionSlot.Move : ActionSlot.Free, Point = point, ApproachRadius = 0.3f,
                        Value = value, Risk = backOffRisk, RiskAt = backOffRisk != null ? point : null, PreRiskValue = preRisk,
                        Label = label, Key = FiveFootStepKey + (refusedSteps != null && refusedSteps.Count > 0 ? $"#{refusedSteps.Count}" : "")
                    });
                }
            }

            // 2) Badly hurt and within reach of enemies: withdraw towards the party.
            // ★ v0.3.10: valued like a heal - by how much less likely the unit is to drop before its next turn at the new
            // spot, including the attacks of opportunity for leaving melee. 0.3.9 offered it only when engaged and at
            // a fixed value: Lann (20 %, in the Large Water Elemental's reach) shot instead and went down.
            // ★ v0.3.70 features6 review (author-approved): or half drained (BadlyHurt).
            if (BadlyHurt(ctx))
            {
                float value = WithdrawWorth(ctx, out var point, out var risk, out float preRisk);
                if (point.HasValue)
                {
                    NoteEscape(ctx, "move:withdraw", "Withdraw (low HP)", point.Value, preRisk, 0f, null);
                    if (value >= MinMainValue)
                    {
                        list.Add(new Candidate
                        {
                            Kind = CandidateKind.Move, Slot = ActionSlot.Move, Point = point, ApproachRadius = 0.3f,
                            Value = value,
                            Label = "Withdraw (low HP)" + (risk?.Tag ?? ""), Key = "move:withdraw",
                            Risk = risk, RiskAt = point, PreRiskValue = preRisk
                        });
                    }
                }
            }

            // 2b) ★ v0.3.28 test 7 (author-approved): at any HP, out of the reach of enemies it cannot hit back from here.
            AddOutOfReachCandidate(ctx, list, kept);
            // 2c) ★ v0.3.28 test 15 (author-approved): at any HP, out of the space of a swarm whose round strikes it.
            AddOutOfSwarmCandidate(ctx, list, kept);
            // 2d) ★ v0.3.70 F1 (author request): turn-based, a ranged unit's leftover move action takes a safer spot it can still
            // attack from.
            try { AddRepositionCandidate(ctx, list, rangedStyle); }
            catch (Exception ex) { Main.Verbose($"[Tactics] {unit.CharacterName}: reposition: {ex.Message}"); }

            // 3) Nothing to do from here: close the distance for this or the next turn.
            // ★ v0.3.14 (test5): not while only movement is possible (nauseated): arriving, the unit could not attack and
            // would only stand there being hit (Camellia walked up to a Dretch and a Cambion, nauseated, in real time).
            var advanced = new HashSet<string>();
            // ★ v1.0.3 (issue 3): a melee fighter whose only options in place are debuffs (Demoralize, Aid Another) closes too: both
            // compete by value, and what is left of the turn or of the cooldown is then spent walking. Until now one such option
            // kept every advance off the list - Seelah spent whole rounds demoralizing enemies she could have walked up to.
            bool onlyDebuffsHere = anyAttackNow && !rangedStyle && !list.Any(c => AttacksFromHere(c) && HurtsFromHere(c) &&
                                                                                 (CombatMemory.IsRealTime || Affordable(ctx, c)));
            if ((!anyAttackNow || onlyDebuffsHere) && !ctx.Permissions.MovementOnly && ctx.PureMageWeapon)
            {
                if (AddClosingCandidates(ctx, list, rangedStyle, advanced)) return;
            }

            // ★ v0.3.20 (test3): an enemy this turn's walk-then-act could not reach in one move action (the path refused by
            // CommandDispatcher) gets an advance next to whatever can be done from here, at its own value - a share of
            // what attacking that enemy next turn is worth. Without it, once the walk-then-act was refused, a unit with
            // any option in place (a weak cantrip, Demoralize) no longer considered closing on a more important enemy
            // farther than a move; with it, the walk competes on the same scale (0.3.19 turn-based log, fight 3: the
            // refused walks were 13-16 m, and their double moves had put the units in reach for the next round).
            AddTooFarAdvances(ctx, list, rangedStyle, advanced);
        }

        /// <summary>
        /// ★ v0.3.20 (test3): an advance on each enemy a walk-then-act could not reach in one move this turn, worth a share of
        /// the refused option (TurnMemory.TooFar). ★ v0.5.50 review: shared with the idle-advance recovery, which runs in the
        /// same decision as the preflight refusal that notes the target; a turn-based turn ended there before.
        /// </summary>
        private static void AddTooFarAdvances(TacticalContext ctx, List<Candidate> list, bool rangedStyle, HashSet<string> skip)
        {
            if (ctx.TooFar.Count == 0 || ctx.Permissions.MovementOnly || WaitsForLeap(ctx)) return;
            foreach (var enemy in ctx.Enemies)
            {
                if (ctx.TurnedAllies.Contains(enemy)) continue;
                AddTooFarSpotAdvance(ctx, list, enemy);
                if (!ctx.PureMageWeapon) continue;   // no weapon walk for a Pure Mage; its spell's own walk above
                if (!ctx.TooFar.TryGetValue(enemy.UniqueId, out float refused) || ctx.Unreachable.Contains(enemy.UniqueId) ||
                    (skip != null && skip.Contains(enemy.UniqueId))) continue;
                var est = CombatMath.EstimateWeaponAttack(ctx.Unit, enemy, false);
                if (est != null) AddAdvanceCandidate(ctx, list, enemy, est, rangedStyle, refused);
            }
        }

        /// <summary>
        /// ★ v1.0.3 review5 (review4 logs): the refused option's own path ends where it could have acted: walk on there, for a share of
        /// that option, and act next turn. The weapon advance above does not cover two cases, and both ended whole turns idle:
        /// an archer in range without sight and with no spot to see from within this move (Aeiluvetar, 19 m around a pit, three
        /// turns), and a caster that walks for spells only (arcan, five spells from 29 to 56 whose walk was 0.4 m too long).
        /// </summary>
        private static void AddTooFarSpotAdvance(TacticalContext ctx, List<Candidate> list, UnitEntityData enemy)
        {
            if (!ctx.TooFarSpots.TryGetValue(enemy.UniqueId, out var spot)) return;
            string key = $"move:adv:{enemy.UniqueId}";
            if (Vector3.Distance(ctx.Unit.Position, spot.Point) < 1f) return;
            var risk = MoveRisk(ctx, spot.Point);
            float value = spot.Value * AdvanceShare - (risk?.Cost ?? 0f);
            int known = list.FindIndex(c => c.Key == key);
            if (known >= 0)
            {
                if (list[known].Value >= value) return;
                list.RemoveAt(known);
            }
            list.Add(new Candidate
            {
                Kind = CandidateKind.Move, Slot = ActionSlot.Move, Target = enemy, Point = spot.Point, ApproachRadius = 0.3f,
                Value = value, Label = $"Advance->{enemy.CharacterName} (to act from there next turn){risk?.Tag}", Key = key,
                CheckPath = risk?.Area == null, Risk = risk, RiskAt = spot.Point, SightWalk = true
            });
        }

        /// <summary>The existing three-target advance policy, also available lazily after selected-path refusal.</summary>
        private static bool AddClosingCandidates(TacticalContext ctx, List<Candidate> list, bool rangedStyle,
                                                 HashSet<string> advanced = null)
        {
            if (WaitsForLeap(ctx)) return false;
            // Native attack routines are decision-cached. Only the three best closing options get geometry work.
            // ★ v0.3.18: the three best enemies to close on, each with its own approach. Only the best one was tried:
            // Seelah ended nine turns idle (0.3.18 log 611fe6bf, R9-R17) because the approach to that enemy, lying
            // in Grease, walked into it, while other enemies stood clear of it.
            var unit = ctx.Unit;
            var estimated = ctx.Enemies
                .Where(e => !ctx.Unreachable.Contains(e.UniqueId) && !ctx.TurnedAllies.Contains(e))
                .Select(e => new { Enemy = e, Est = CombatMath.EstimateWeaponAttack(unit, e, false) })
                .Where(x => x.Est != null).ToList();
            var ranked = estimated
                .OrderByDescending(x => DamageValue(x.Enemy, x.Est) / Math.Max(3f, ctx.Distance(x.Enemy)))
                .Take(3).ToList();
            // ★ v0.3.28 (v0.3.27 turn-based log, fight 3): the attack the unit can make next turn from where it stands -
            // an advance that walks out of that enemy's reach gives it up (ValueModel.AdvanceWorth).
            var stay = estimated
                .Where(x => InRangeNow(unit, x.Enemy.Position, x.Est.Reach, x.Est.IsRanged))
                .OrderByDescending(x => DamageValue(x.Enemy, x.Est)).FirstOrDefault();
            ctx.StayEnemy = stay?.Enemy;
            ctx.StayValue = stay != null ? DamageValue(stay.Enemy, stay.Est) : 0f;
            ctx.StayReach = stay?.Est.Reach ?? 0f;
            ctx.StayNeedsLos = stay?.Est.IsRanged ?? false;
            for (int i = 0; i < ranked.Count; i++)
            {
                // Within reach of the best one: no advance at all.
                if (AddAdvanceCandidate(ctx, list, ranked[i].Enemy, ranked[i].Est, rangedStyle) && i == 0) return true;
                advanced?.Add(ranked[i].Enemy.UniqueId);
            }
            return false;
        }

        /// <summary>Share of an attack an advance towards its target is worth (the attack comes next turn, if at all).</summary>
        private const float AdvanceShare = 0.35f;

        /// <summary>
        /// One "Advance" towards <paramref name="enemy"/>: worth a share of attacking it (it attacks next, or from closer),
        /// less what the walk costs; around a harmful area the enemy stands in when there is a spot. Returns true when the
        /// unit is already within reach of it (nothing added). <paramref name="refusedValue"/> (above 0): offered because a
        /// walk-then-act on it worth that much was longer than one move action - the advance is then worth the same share
        /// of that option as of the weapon attack, whichever is more (a caster closing to cast its Grease is worth what
        /// the Grease is, not what its dagger is), and is labelled so.
        /// </summary>
        private static bool AddAdvanceCandidate(TacticalContext ctx, List<Candidate> list, UnitEntityData enemy, WeaponAttackEstimate est,
                                                bool rangedStyle, float refusedValue = 0f)
        {
            bool beyondOneMove = refusedValue > 0f;
            var unit = ctx.Unit;
            float radius = est.IsRanged ? est.Reach * 0.85f : est.Reach;
            bool needLos = est.IsRanged;
            // Casters without a ranged weapon close to spell range, not into melee.
            if (!est.IsRanged && rangedStyle && ctx.Settings.RangePreference != RangePreference.Melee)
            {
                radius = Math.Max(radius, CasterApproachRadius);
                needLos = true;
            }
            // Already there: a zero-length move would just loop.
            // ★ v0.3.27 (author-approved, build5 review): a ranged weapon in its full range is there - it walked on to 85 %
            // of it after shooting (Lann). 85 % stays the goal when it has to walk (the enemy may step back).
            float inRange = est.IsRanged ? Math.Max(radius, est.Reach) : radius;
            if (InRangeNow(unit, enemy.Position, inRange, needLos)) return true;

            // Test[2]: the old 0.6 floor repeatedly pulled low-HP Lann back after withdrawing for an attack worth 0.5.
            // An advance must clear the ordinary action bar on its actual future payoff, like every other move.
            float weaponWorth = DamageValue(enemy, est);
            // ★ v0.5.80 review: expose Full Attack payoff so Swift/Free teleports (Liquid Leap, Shrouded Step) credit full attacks.
            float fullWeaponWorth = 0f;
            if (ctx.CanFullAttack && HoldsQuickTeleport(ctx) && !est.IsRanged && !PureMagePolicy.IsActive(ctx.Settings))
            {
                var fullEst = CombatMath.EstimateWeaponAttack(unit, enemy, true);
                if (fullEst != null && fullEst.Attacks > 1)
                    fullWeaponWorth = DamageValue(enemy, fullEst);
            }
            float targetValue = Math.Max(weaponWorth, refusedValue);
            float value = targetValue * AdvanceShare;
            string label = $"Advance->{enemy.CharacterName}" + (beyondOneMove ? " (beyond one move)" : "");
            // ★ v0.3.28 (v0.3.27 turn-based log, fight 3): what the advance gives up - the attack the unit could make next
            // turn from where it stands, when it walks out of that enemy's reach. Seelah, beside a Cultist Champion she
            // could hit, advanced on a Cultist Archer for the whole of an attack's worth and was hit leaving.
            var stayEnemy = ctx.StayEnemy;
            Vector3 eyeOffset = unit.EyePosition - unit.Position;
            float WorthFrom(Vector3 at, ref string tag)
            {
                if (stayEnemy == null || stayEnemy == enemy || ctx.StayValue <= 0f) return value;
                bool keeps = UnitCommand.IsUnitCloseEnough(stayEnemy.Position, at, at + eyeOffset, ctx.StayReach, ctx.StayNeedsLos, 0f);
                if (keeps) return value;
                tag += $" [leaves {stayEnemy.CharacterName}]";
                return ValueModel.AdvanceWorth(targetValue, ctx.StayValue, AdvanceShare);
            }
            // ★ v0.3.20 (0.3.19 real-time log): in range but out of sight. The walk towards the enemy with the weapon's
            // range as its radius had already arrived, so the game did not move the unit: Lann stood 12.2 m from a Dretch
            // (range 13.8 m) for 4 s, then walked 11 s at a Neophyte Fighter "-9.1 m to go". Real time walks to a spot
            // within this move it can see the enemy from (turn-based finds one with its own path search,
            // CommandDispatcher); with none, there is nothing to advance to.
            // ★ v0.3.27 (author-approved, v0.3.25 test3 log): turn-based too - its path search did not look for sight, and
            // Aeiluvetar and Lann "advanced" 0.0 m on a Neophyte Wizard in range behind cover five times.
            if (needLos && InRangeNow(unit, enemy.Position, inRange, false))
            {
                var sight = CachedSightSpot(ctx, enemy, radius) ?? (inRange > radius ? CachedSightSpot(ctx, enemy, inRange) : null);
                if (!sight.HasValue) return false;
                var sightRisk = MoveRisk(ctx, sight.Value);
                string sightTag = "";
                float sightValue = WorthFrom(sight.Value, ref sightTag);
                list.Add(new Candidate
                {
                    Kind = CandidateKind.Move, Slot = ActionSlot.Move, Target = enemy,
                    Point = sight.Value, ApproachRadius = 0.3f,
                    Value = sightValue - (sightRisk?.Cost ?? 0f),
                    Label = label + " (to see it)" + sightTag + (sightRisk?.Tag ?? ""), Key = $"move:adv:{enemy.UniqueId}",
                    CheckPath = sightRisk?.Area == null, SightWalk = true
                });
                return false;
            }
            // ★ v0.3.13: an advance that leaves an enemy's reach provokes (no attack follows, so only the cost).
            // ★ v0.3.17: to a spot outside a harmful area the enemy stands in, when there is one within reach of it
            // (PlanApproach): from there the unit attacks next, or catches the enemy as it comes out.
            var approach = PlanApproach(ctx, enemy, radius, orNearby: true);
            // ★ v0.3.29 test 4 (author-approved): real time, no free side of it to stand on.
            if (SkipNoFreeSide(ctx, enemy, approach)) return false;
            var risk = approach.Risk;
            string leaveTag = "";
            value = WorthFrom(approach.Point, ref leaveTag);
            label += leaveTag;
            if (risk != null)
            {
                value -= risk.Cost;
                label += risk.Tag;
            }
            bool around = approach.Detours;
            // ★ v0.3.17 (test3): waiting at the area's edge where the unit already stands is no move. Seelah
            // "advanced" 0.0 m around Grease twice in a row (log 9a7bb1f9).
            if (around && Vector3.Distance(unit.Position, approach.Point) < 0.5f) return false;
            if (around) label += $" ({approach.Detour})";
            else if (approach.NoSpot != null) label += $" (no spot around: {approach.NoSpot})";
            else if (approach.Crowded != null) label += " (crowded, no free side found)";
            list.Add(new Candidate
            {
                Kind = CandidateKind.Move, Slot = ActionSlot.Move, Target = enemy,
                Point = around ? approach.Point : enemy.Position,
                ApproachRadius = around ? approach.Arrival : radius, NeedLoS = !around && needLos,
                Value = value,
                Label = label, Key = $"move:adv:{enemy.UniqueId}",
                CheckPath = risk?.Area == null,
                Risk = risk, RiskAt = approach.Point,  // its real walk is counted too
                TeleportReach = est.Reach, TeleportPayoff = weaponWorth, TeleportFullPayoff = fullWeaponWorth
            });
            AddThroughAreaAdvance(ctx, list, enemy, approach, around, radius, needLos, value, label, risk);
            return false;
        }

        /// <summary>
        /// ★ coverage7 follow-ups (author-approved movement; Codex's coverage7 review, fight 7): real time, an advance whose
        /// end lies clear of a harmful area while the game's own path to it enters one is refused at issue
        /// (CommandDispatcher: "the path walks into ..."). Rebuilt each decision, Babau's and Schir's advances past the
        /// party's Corrosive Bomb were refused 13 times and they stood idle, while walks to attack through it were priced
        /// and issued. Once refused, the advance on that target is also offered priced as passing through the area where
        /// that path enters it (AreaStayCost, as MoveRisk prices an attack walk into one; an area that can stop the walk
        /// takes its share of the advance) and issued without the area check; it is chosen only if it still pays. Bounded:
        /// one recorded crossing per unit and target (CombatMemory.AreaCrossing, 12 s while the unit stays within 1 m), no
        /// extra path query.
        /// </summary>
        private static void AddThroughAreaAdvance(TacticalContext ctx, List<Candidate> list, UnitEntityData enemy, Approach approach, bool around,
                                                  float radius, bool needLos, float value, string label, Disengage risk)
        {
            var unit = ctx.Unit;
            // The dispatcher does not inspect a rider's route; this exceptional permission needs that inspection.
            if (unit.RiderPart != null) return;
            if (!CombatMemory.AreaCrossing(unit, enemy, out var crossing)) return;
            float danger = AoeDangerAnalyzer.EnteringDanger(unit, crossing.From, crossing.To, out string through, out float roundsLeft,
                                                            out _, out float stop, out bool movementOnly, out float affect, out float linger);
            if (!(danger > 0f)) return;
            float cost = AreaStayCost(ctx, unit, danger, roundsLeft, endsInside: false, movementOnly, affect, linger,
                                      () => ProvokeRisk(ctx, crossing.To, 1f, spoiledByHit: 0f)?.Cost ?? 0f);
            Vector3 crossingGoal = around ? approach.Point : enemy.Position;
            float crossingRadius = around ? approach.Arrival : radius;
            list.Add(new Candidate
            {
                Kind = CandidateKind.Move, Slot = ActionSlot.Move, Target = enemy,
                Point = crossingGoal,
                ApproachRadius = crossingRadius, NeedLoS = !around && needLos,
                Value = value * (1f - Mathf.Clamp01(stop)) - cost,
                Label = label + $" [through {through ?? "area"}]", Key = $"move:adv:{enemy.UniqueId}:through",
                CheckPath = false,
                PathConstraint = path => ThroughAreaPathFailure(ctx, path, crossingGoal, crossingRadius, cost, Mathf.Clamp01(stop)),
                Risk = risk, RiskAt = approach.Point
            });
        }

        private static string ThroughAreaPathFailure(TacticalContext ctx, IList<Vector3> path, Vector3 goal, float radius,
                                                     float quotedCost, float quotedStop)
        {
            if (!CombatMemory.IsRealTime || path == null || path.Count == 0 || path.Count > AreaQuoteRules.MaxPathPoints)
                return "area crossing: native route unavailable or over budget";
            float length = 0f;
            for (int i = 1; i < path.Count; i++) length += Vector3.Distance(path[i - 1], path[i]);
            if (!AreaQuoteRules.PathWithinBudget(path.Count, length, ctx.Unit.CurrentSpeedMps))
                return "area crossing: native route exceeds the quote horizon";
            var walk = CommandDispatcher.WalkToArrival(ctx.Unit, path as List<Vector3> ?? path.ToList(), new UnitMoveTo(goal, radius));
            if (!AoeDangerAnalyzer.TryQuotePathAreas(ctx.Unit, walk, out var areas))
                return "area crossing: actual area risk unread";
            float actualCost = 0f, actualStop = 0f;
            foreach (var area in areas)
            {
                var effect = area.Effect;
                actualCost += AreaStayCost(ctx, ctx.Unit, effect.EntryDanger, area.Rounds, area.EndsInside,
                    area.MovementOnly, effect.AffectChance, effect.LingerRounds, () => 0f);
                if (area.Stops) actualStop = Mathf.Clamp01(actualStop + effect.AffectChance);
            }
            return AreaQuoteRules.CoversActualRisk(quotedCost, quotedStop, actualCost, actualStop)
                ? null : "area crossing: actual route exceeds its priced risk";
        }

        /// <summary>
        /// ★ v0.3.14: walk out of the harmful area the unit stands in (docs/STATUS_AWARE_PLAN.md, F3). Moves only priced
        /// walking *into* an area (MoveRisk); staying in one was free, so in turn-based combat nobody ever left a Stinking
        /// Cloud, and a nauseated unit (movement only) ended its turn inside. Valued like entering it - the area's danger
        /// level times half the unit's worth for the next rounds - less the attacks of opportunity of the move, so leaving
        /// competes with acting on the same scale. A melee character that has an enemy in reach steps out where it keeps
        /// one in reach if it can, so it can still attack after leaving.
        /// </summary>
        private static void AddLeaveAreaCandidate(TacticalContext ctx, List<Candidate> list)
        {
            var unit = ctx.Unit;
            var inside = AoeDangerAnalyzer.InsideDanger(unit);
            if (inside.Areas.Count == 0 || inside.Danger <= 0f)
            {
                // A condition can outlast its area (Stinking Cloud's nausea lasts 1d4 rounds after leaving it).
                if (ctx.Permissions.MovementOnly) ctx.LeaveNote = "not inside a harmful area (its effect outlasts it)";
                return;
            }
            float moveBudget = ctx.HasMove ? ctx.MoveRange : unit.CurrentSpeedMps * 3f;
            float maxDistance = Math.Min(9f, moveBudget);
            if (maxDistance < 1f)
            {
                ctx.LeaveNote = $"in {inside.Name ?? "a harmful area"}, no movement left to leave it";
                return;
            }

            Func<Vector3, bool> keepsTarget = null;
            if (!UsesRangedWeapon(unit))
            {
                var inReach = ctx.Enemies
                    .Select(e => new { Enemy = e, Est = CombatMath.EstimateWeaponAttack(unit, e, false) })
                    .Where(x => x.Est != null && !x.Est.IsRanged && InRangeNow(unit, x.Enemy.Position, x.Est.Reach, true))
                    .ToList();
                Vector3 eyeOffset = unit.EyePosition - unit.Position;
                if (inReach.Count > 0)
                    keepsTarget = p => inReach.Any(x => UnitCommand.IsUnitCloseEnough(x.Enemy.Position, p, p + eyeOffset, x.Est.Reach * 0.95f, true, 0f));
            }

            var best = AoeDangerAnalyzer.FindExit(unit, inside, maxDistance, keepsTarget, out _);
            if (!best.HasValue)
            {
                ctx.LeaveNote = inside.ExitCurrentClear
                    ? $"registered in {inside.Name ?? "a harmful area"}, native exit geometry is already clear; no leave credit"
                    : $"in {inside.Name ?? "a harmful area"}, no way out within {maxDistance:F1} m";
                return;
            }
            // ★ v0.3.19 (test7): an exit where the unit already stands is no walk: the game made a 0.0 m path of it and
            // Seelah's "Leave Grease" waited 4 s without progress until her turn was ended (0.3.19-test6 turn-based log).
            if (HorizontalDistance(unit.Position, best.Value) < 0.5f)
            {
                ctx.LeaveNote = $"in {inside.Name ?? "a harmful area"}, the way out found is where it stands";
                return;
            }

            // inside.Danger already counts the chance the area affects this unit (its save, immunities, time left).
            // ★ v0.3.18 (review): on the scale MoveRisk charges for ending a move inside the same area - its danger per
            // round, doubled for lying or held there among enemies - for the one round until this choice comes back.
            // It was danger x half the unit's worth for up to three rounds (a fight's worth, not a round's), off the
            // scale entering uses.
            float perRound = AllyWorth(ctx, unit) / ValueModel.Horizon(ctx.ExpectedRounds, 3f);
            float value;
            // ★ v0.3.18 (test10): the same prices as entering (MoveRisk). Turn-based, an area that only hinders movement
            // costs a round's fall (standing up and the attacks it provokes where the unit is) times the chance to fall.
            // Real time, staying means lying there while it knocks the unit down again - its rounds left, up to 3 (Seelah
            // chose Move+Attack inside Grease over leaving it, 11.9 to 8.0, and lay prone for 42 checks).
            // ★ v0.3.19 (test9): the next turn is lost when the area knocks the unit down at its start (AreaStayCost).
            if (inside.MovementOnly && !CombatMemory.IsRealTime)
                value = AreaStayCost(ctx, unit, inside.Danger, inside.RoundsLeft, endsInside: true, movementOnly: true,
                                     inside.AffectChance, 0f, () => ProvokeRisk(ctx, unit.Position, 1f, spoiledByHit: 0f)?.Cost ?? 0f);
            else if (CombatMemory.IsRealTime)
                value = inside.Danger * perRound * Mathf.Clamp(Math.Min(inside.RoundsLeft, ctx.ExpectedRounds), 1f, 3f) * 2f;
            else
                value = inside.Danger * perRound * (inside.RoundsLeft >= 1f ? 2f : 1f);
            string label = $"Leave {inside.Name ?? "area"}";
            // ★ v1.0.6 (review3 playtest): an aura comes after the unit with its bearer: only what the bearer cannot bring back with
            // its next move counts. Units stepped 1.5 m out of a Bodak's gaze 64 times while it walked after them.
            value *= inside.AvoidedAt(best.Value, unit);
            float preRisk = value;
            // ★ v0.3.70 P1: TeleportLandingSafe keeps a landing out of every harmful area; the melee unit's target is kept too.
            NoteEscape(ctx, "move:leave-area", label, best.Value, preRisk, 0f, keepsTarget);
            var risk = MoveRisk(ctx, best.Value);
            if (risk != null)
            {
                // ★ v0.3.14 (test5): a walk that is stopped leaves the unit inside having taken the attacks (Camellia, 2
                // attacks). ★ v0.3.20 (test5): stopped means dropped or knocked down, not any hit (Disengage.StopChance).
                value = value * (1f - risk.StopChance) - risk.Cost;
                label += risk.Tag;
            }
            if (value < MinMainValue)
            {
                ctx.LeaveNote = $"in {inside.Name ?? "a harmful area"}: {label}={value:F1}" +
                                (risk != null ? $" (the walk costs {risk.Cost:F1}, stopped {risk.StopChance:P0})" : "") + " - not worth it";
                return;
            }
            list.Add(new Candidate
            {
                // Close to the spot: it was chosen with the unit's body just outside the area.
                Kind = CandidateKind.Move, Slot = ActionSlot.Move, Point = best, ApproachRadius = AoeDangerAnalyzer.ExitArrivalRadius,
                PathConstraint = unit.RiderPart == null ? AoeDangerAnalyzer.ExitPathCheck(unit, inside, moveBudget) : null,
                Value = value,
                Label = label, Key = "move:leave-area",
                Risk = risk, RiskAt = best, PreRiskValue = preRisk   // ★ v0.3.20 (test8): its real walk is counted too
            });
        }

        /// <summary>Point within <paramref name="distance"/> that maximises distance from enemies, biased towards allies.</summary>
        internal const string FiveFootStepKey = "move:5ft";

        internal static bool IsFiveFootStepKey(string key) => key != null && key.StartsWith(FiveFootStepKey);

        /// <summary>
        /// ★ v0.3.20 (test8): the straight step from the unit to <paramref name="spot"/> is free: no other body at the spot or
        /// across the line (the game's path walks around a unit), and the navmesh does not stop the line short of it.
        /// </summary>
        private static bool StepIsClear(UnitEntityData unit, Vector3 spot, List<UnitEntityData> others)
        {
            try
            {
                Vector3 from = unit.Position;
                foreach (var u in others)
                {
                    float room = (u.Corpulence + unit.Corpulence) * 0.9f;
                    if (HorizontalDistance(u.Position, spot) < room) return false;
                    // Closest point of the step's line to the other unit (flat).
                    Vector3 line = spot - from;
                    line.y = 0f;
                    Vector3 toUnit = u.Position - from;
                    toUnit.y = 0f;
                    float t = line.sqrMagnitude > 0.0001f ? Mathf.Clamp01(Vector3.Dot(toUnit, line) / line.sqrMagnitude) : 0f;
                    if (t > 0f && (toUnit - line * t).magnitude < room * 0.85f) return false;
                }
                return Vector3.Distance(Kingmaker.View.ObstacleAnalyzer.TraceAlongNavmesh(from, spot), spot) <= 0.3f;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Tactics] step check {unit.CharacterName}: {ex.Message}");
                return true;   // no answer: the dispatcher's path check still refuses a step that is not one
            }
        }

        /// <summary>
        /// ★ v0.3.23 (build5 review): the options of <paramref name="list"/> the Progressive policy holds back, for the
        /// 5-foot step (the decision's own policy pass runs later, on the same options: worth something and affordable);
        /// null when the policy is off, no step is possible, or the silent pass fails (then nothing is held, as before).
        /// </summary>
        private static HashSet<Candidate> StepPolicyHeldBack(TacticalContext ctx, List<Candidate> list)
        {
            if (ctx.Settings.SpellPolicy != SpellResourcePolicy.Progressive || ctx.Engagers.Count == 0 ||
                !(ctx.CanFiveFoot || (CombatMemory.IsRealTime && ctx.HasMove)))
                return null;
            try
            {
                var eligible = list.Where(c => c.Value > 0f && Affordable(ctx, c)).ToList();
                var keeps = new HashSet<Candidate>(ApplyProgressive(ctx, eligible, diagnostics: false));
                return new HashSet<Candidate>(eligible.Where(c => !keeps.Contains(c)));
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Progressive] {ctx.Unit.CharacterName}: step policy view: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// ★ v0.3.23 (build5 review): a cone cast from <paramref name="origin"/> still reaches every enemy of
        /// <paramref name="counted"/> (the recipients it was valued on) and no ally that was not among them. Any failed
        /// native query refuses the spot.
        /// </summary>
        private static bool ProjectileKeepsRecipients(TacticalContext ctx, AbilityData ability, TargetWrapper aim, Vector3 origin,
                                                      List<UnitEntityData> counted)
        {
            // ★ Fusion coverage C4: a line the same way (ProjectileArea).
            if (!ProjectileArea.TryCreate(AbilityProfile.Get(ability), ability, aim, origin, out var cone)) return false;
            var allies = ctx.Allies.Concat(ctx.DownedAllies).Distinct().ToList();
            if (!cone.TryRecipients(ctx.Enemies.Concat(allies), out var reached)) return false;
            var there = new HashSet<UnitEntityData>(reached);
            return counted.Where(u => ctx.Enemies.Contains(u)).All(there.Contains) &&
                   allies.Where(there.Contains).All(counted.Contains);
        }

        /// <summary>
        /// The withdrawal a badly hurt unit could make: how much less likely it is to drop before its next turn at the
        /// retreat spot than here (SpotDrop), times its worth, past the walk's own risk (MoveRisk). Zero and no spot when
        /// no enemy threatens it here or no retreat spot is found. <paramref name="preRisk"/> is the gain before the walk's
        /// risk; <paramref name="distance"/> the walk's length when not the move this decision has. Shared by the withdraw
        /// option and Release Grapple (★ v0.3.70 release review: a hold keeps its holder there).
        /// </summary>
        private static float WithdrawWorth(TacticalContext ctx, out Vector3? point, out Disengage risk, out float preRisk,
                                           float? distance = null)
        {
            var unit = ctx.Unit;
            point = null;
            risk = null;
            preRisk = 0f;
            float dangerHere = IncomingDamage(ctx, unit, unit.Position);
            if (!(dangerHere > 0f)) return 0f;
            // ★ v1.0.7 (v1.0.6 playtest): shorter walks too. Only the full move was tried: where every spot at that distance was
            // behind a wall, in an area or no farther from the enemies, a badly hurt unit had no way out at all.
            float full = distance ?? (ctx.HasMove ? ctx.MoveRange : unit.CurrentSpeedMps * 3f);
            float best = 0f;
            foreach (float share in RetreatShares)
            {
                var spot = FindRetreatPoint(ctx, full * share);
                if (!spot.HasValue) continue;
                float worth = RetreatSpotWorth(ctx, spot.Value, out var walk, out float gain);
                if (point.HasValue && worth <= best) continue;
                best = worth;
                point = spot;
                risk = walk;
                preRisk = gain;
            }
            return best;
        }

        /// <summary>The shares of a full walk a badly hurt unit's withdrawal tries.</summary>
        private static readonly float[] RetreatShares = { 1f, 0.6f, 0.35f };

        private static float RetreatSpotWorth(TacticalContext ctx, Vector3 spot, out Disengage risk, out float preRisk)
        {
            var unit = ctx.Unit;
            // ★ v0.3.18 (review): the walk is priced like every other move (MoveRisk: the game's own
            // disengage checks, Mobility, the attacks' drop chance, areas on the way). A flat half of the
            // engagers' Threat was added to the danger there, outside the danger scale: once the fight's
            // calibration lowered the scale, withdrawing from a single enemy was never worth it.
            risk = MoveRisk(ctx, spot, ownSafetyCounted: true);   // ★ v0.3.28 test 2: pHere - pThere below
            float pHere = SpotDrop(ctx, unit, unit.Position);   // ★ v0.3.29 test 2 (R3)
            float pThere = SpotDrop(ctx, unit, spot);
            preRisk = (pHere - pThere) * AllyWorth(ctx, unit);
            return preRisk * (1f - (risk?.StopChance ?? 0f)) - (risk?.Cost ?? 0f);
        }

        /// <param name="teleports">★ v1.0.8 (v1.0.7 log, fight 18): the unit arrives there without walking: nothing on the way counts, neither
        /// an area it would cross nor a wall. Orvath, seven enemies and nineteen area spots around him, was offered no spot at all.</param>
        private static Vector3? FindRetreatPoint(TacticalContext ctx, float distance, Func<Vector3, bool> accept = null, bool teleports = false)
        {
            var unit = ctx.Unit;
            var allies = ctx.Allies.Where(a => a != unit).ToList();
            Vector3 allyCenter = allies.Count > 0
                ? allies.Aggregate(Vector3.zero, (s, a) => s + a.Position) / allies.Count
                : unit.Position;

            // ★ v0.3.20 (test8): a turn-based 5-foot step must be one on the game's path: no unit on the spot or across the
            // way, no wall in between. Lann's "5ft step out of melee" was refused three times in each of two turns (paths of
            // 2.5 m and 4.1 m around the units beside him) before he shot from melee, provoking (0.3.20-test8 log, R6-R7).
            bool step = !CombatMemory.IsRealTime && distance <= ctx.FiveFootRange + 0.05f;
            var others = step ? ctx.Allies.Concat(ctx.Enemies).Where(u => u != unit).ToList() : null;
            Vector3? best = null;
            float bestScore = float.MinValue;
            for (int i = 0; i < 12; i++)
            {
                float angle = i * 30f * Mathf.Deg2Rad;
                var candidate = unit.Position + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * distance;
                if (teleports)
                {
                    if (!LandingSpot(ref candidate) || accept != null && !accept(candidate) ||
                        AoeDangerAnalyzer.IsPositionDangerous(unit, candidate)) continue;
                    float clear = ctx.Enemies.Min(e => Vector3.Distance(candidate, e.Position) - e.Corpulence) -
                                  0.15f * Vector3.Distance(candidate, allyCenter);
                    if (clear > bestScore) { bestScore = clear; best = candidate; }
                    continue;
                }
                if (accept != null && !accept(candidate)) continue;
                // ★ v0.3.14: never step back into a harmful area.
                if (AoeDangerAnalyzer.EnteringDanger(unit, unit.Position, candidate, out _) > 0f) continue;
                // ★ v0.3.14: real time has no path check before the move (the turn-based dispatcher computes one): a spot
                // off the navmesh or behind a wall left Orvath standing still for 3 s, 19 times in one session.
                if (CombatMemory.IsRealTime && !AoeDangerAnalyzer.IsPositionValid(unit.Position, candidate)) continue;
                if (step && !StepIsClear(unit, candidate, others)) continue;
                float nearestEnemy = ctx.Enemies.Min(e => Vector3.Distance(candidate, e.Position) - e.Corpulence);
                float score = nearestEnemy - 0.15f * Vector3.Distance(candidate, allyCenter);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = candidate;
                }
            }

            float current = ctx.Enemies.Min(e => Vector3.Distance(unit.Position, e.Position) - e.Corpulence);
            return best.HasValue && bestScore > current - 0.15f * Vector3.Distance(unit.Position, allyCenter) + 0.5f ? best : null;
        }

        #endregion

        #region Execute

        /// <summary>
        /// ★ v0.3.14: the order that makes the game stand a lying unit up in turn-based combat (TurnBasedController.StandUp):
        /// a short walk, as a player's click on the ground; the game cancels it as the unit gets up. A spot that is safe to
        /// walk to in case it is carried out after all. <paramref name="cost"/> says what standing up costs, for the log.
        /// </summary>
        public static bool IssueStandUp(UnitEntityData unit, out UnitCommand command, out string cost, out string failure)
        {
            command = null;
            failure = "no spot to walk to";
            int provokes = 0;
            try
            {
                if (!unit.Descriptor.State.Features.GetUpWithoutAttackOfOpportunity)
                    provokes = unit.CombatState.EngagedBy.Count(e => e != null && e.Descriptor.State.IsConscious);
            }
            catch { }
            cost = (unit.HasMoveAction() ? "move action" : "standard action") + (provokes > 0 ? $", provokes up to {provokes}" : "");

            var enemies = new List<UnitEntityData>();
            try { enemies.AddRange(unit.CombatState.EngagedBy.Where(e => e != null)); } catch { }
            // ★ v0.3.18 (test11): a second pass when no safe spot is found. The walk is only the trigger - the game cancels
            // it as the unit gets up ("Stand up ... moved=0.0m") - so a spot inside or across an area, or one the straight
            // navmesh test rejects, still stands the unit up; the dispatcher's own path search decides whether the order
            // can be given at all. Revived Aeiluvetar lay prone two turns until the fight ended, "no spot to walk to",
            // every one of the 24 safe-spot candidates filtered out before an order was even tried.
            int attempts = 0, inArea = 0, invalid = 0;
            foreach (bool strict in new[] { true, false })
            {
                foreach (float ring in strict ? new[] { 1.5f, 2.5f } : new[] { 0.6f, 1.0f })
                {
                    var points = new List<Vector3>();
                    for (int i = 0; i < 12; i++)
                    {
                        var p = unit.Position + new Vector3(Mathf.Cos(i * 30f * Mathf.Deg2Rad), 0f, Mathf.Sin(i * 30f * Mathf.Deg2Rad)) * ring;
                        if (strict)
                        {
                            if (AoeDangerAnalyzer.EnteringDanger(unit, unit.Position, p, out _) > 0f) { inArea++; continue; }
                            if (!AoeDangerAnalyzer.IsPositionValid(unit.Position, p)) { invalid++; continue; }
                        }
                        points.Add(p);
                    }
                    // Staying next to whoever engages the unit: if the walk is carried out after all, it provokes nothing.
                    foreach (var point in points.OrderBy(p => enemies.Count == 0 ? 0f : enemies.Max(e => Vector3.Distance(p, e.Position))))
                    {
                        if (attempts++ >= (strict ? 4 : 8)) break;
                        var move = new UnitMoveTo(point, 0.3f);
                        if (CommandDispatcher.Run(unit, move, "Stand up", out failure))
                        {
                            command = move;
                            return true;
                        }
                    }
                    if (attempts >= (strict ? 4 : 8)) break;
                }
                if (strict && attempts == 0)
                    Main.Log($"[Tactics] {unit.CharacterName}: no safe spot to stand up towards ({inArea} in or across a harmful area, " +
                             $"{invalid} not walkable) - trying spots right beside it");
            }
            if (attempts == 0) failure = $"no spot to walk to ({inArea} in or across an area, {invalid} not walkable)";
            return false;
        }

        /// <summary>
        /// ★ v0.3.15: the ability's effect is one the game always reports when it happens (damage, a heal, a debuff or
        /// control: an attack roll, a save or the buff on the enemy), so "nothing reported" means it did nothing.
        /// Helpful buffs are not judged (re-applying one the unit has raises no event), nor summons, areas,
        /// enchantments, toggles and utility.
        /// </summary>
        private static bool IsVerifiable(AbilityProfile profile)
        {
            if (profile == null || profile.Summons || profile.Enchants || profile.IsToggle || profile.GriffonAttack != null || profile.SpawnedAreas.Any()) return false;
            if (profile.Maneuvers.Count > 0 || profile.IsWeaponAttack) return true;   // ★ v0.3.18 (AA-4): its roll is reported (CastOutcome)
            return profile.DealsDamage || profile.Heals.Count > 0 || (profile.TargetBuffs.Count > 0 && profile.HarmfulEffects);
        }

        /// <summary>Builds the game command for a candidate and issues it through CommandDispatcher.</summary>
        /// <summary>★ v0.3.20 (test8): the attacks of opportunity the option's walk was priced for (its real walk's, once
        /// priced again with it).</summary>
        private static int PricedAttacks(Candidate c) => c.PathAttackers?.Count ?? c.Risk?.Attacks ?? 0;

        /// <summary>
        /// ★ features5 review (real time): an ability that walks to its target first counts as being cast on it while the walk
        /// runs (CombatMemory.CastPendingByOther), as its cast will once it is issued. In fight 9 the Vrock, a Shadow Demon
        /// and Seelah each walked to the same helpless Nabasu to deliver a Coup de Grace, one after the other: the walks were
        /// not cast commands, so none of the others saw it coming. The walk's end clears it (the cast is noted again).
        /// </summary>
        private static void NotePendingWalk(UnitEntityData unit, Candidate c, UnitCommand walk)
        {
            if (c.Kind != CandidateKind.Ability || c.Ability == null) return;
            CombatMemory.NotePendingCast(unit, c.Ability, c.Target ?? c.Burst?.Anchor, walk, PendingRadius(c.Ability));
            NotePendingHeal(unit, c, walk);   // ★ v0.5.50 review
        }

        public static bool Execute(UnitEntityData unit, Candidate c, out UnitCommand command, out string failure)
        {
            command = null;
            failure = null;
            if (!ValidateShifterIssue(unit, c, out failure)) return false;
            if (!ValidateMagusIssue(unit, c, out failure)) return false;
            if (!ValidateGriffonIssue(unit, c, out failure)) return false;
            if (!ValidateTeleportIssue(unit, c, out failure)) return false;
            if (!PureMageAllowsIssue(unit, c))
            {
                failure = "Pure Mage: physical action withheld";
                return false;
            }
            if (!MagicFusionPolicy.AllowsIssue(unit, c))
            {
                failure = "Magic Fusion only: non-fusion offensive spell withheld";
                return false;
            }
            if (c.Kind == CandidateKind.Ability && GameInterface.ModInterop.ContingencyWouldTake(unit, c.Ability, c.Target))
            {
                failure = "a Contingency waits for the spell it is to hold";
                return false;
            }
            // ★ user-ability-blacklist: checked again right before acting, before an infusion switch, an approach walk, a
            // touch approach, an attack's mode switches or a Gather Power is spent. Not a failed option (TacticalDriver).
            if (UserAbilityPolicy.Blocks(unit, c, out string blocked))
            {
                failure = UserAbilityPolicy.Refusal(blocked);
                return false;
            }
            // ★ summon control: a stale option of a summoned creature (a summoning spell, an item, a material component)
            // is refused before a walk or a boost is spent for it. A failed option: not offered again this turn.
            if (c.Ability != null && (failure = GameInterface.SummonControl.AbilityRefusal(unit, c.Ability)) != null) return false;
            if (c.Ability?.PotionForOther == true && !CanReceivePotion(unit, c.Target))
            {
                failure = "potion handoff requires another non-summoned ally";
                return false;
            }
            // ★ v0.9.0 M4.1: only the rod this cast was priced with may be on when anything is issued.
            bool castsNow = c.Kind == CandidateKind.Ability && c.Rod != null && c.InfusionSwitch == null && !c.MoveFirst &&
                            !TouchApproachFirst(c);
            try { SettleRods(unit, castsNow ? c.Rod : null); } catch (Exception ex) { Main.Verbose($"[Rod] {unit.CharacterName}: {ex.Message}"); }
            if (c.InfusionSwitch != null) return ExecuteInfusionSwitch(unit, c, out command, out failure);
            // ★ v0.3.17: an approach around a harmful area walks to the spot it was priced for, then acts on the next
            // decision (as touch spells do in turn-based). The plain path the game would pick to the target goes through
            // the area.
            if (c.MoveFirst && c.MovePoint.HasValue)
            {
                var walk = new UnitMoveTo(c.MovePoint.Value, c.ApproachRadius > 0f ? c.ApproachRadius : 0.3f);
                bool fiveFootOnly = ClearSightStepRules.RequiresFiveFootOnlyGuard(
                    false, c.MoveFirst, c.FullAttack, c.FullAttackApproach, CombatMemory.IsRealTime);
                if (CommandDispatcher.Run(unit, walk, $"Approach: {c.Label}", out failure, avoidAreas: true,
                                          fiveFootOnly: fiveFootOnly,
                                          pathAttackers: c.CountPathAttackers, pricedAttacks: PricedAttacks(c),
                                          oneMoveWalk: OneMoveWalk(c)))
                {
                    command = walk;
                    if (c.LineUpWalk) NoteLineUpWalk(unit);
                    NotePendingWalk(unit, c, walk);
                    c.Kind = CandidateKind.Move;
                    c.Slot = ActionSlot.Move;
                    CastOutcome.Forget(unit);
                    return true;
                }
                return false;
            }
            bool rodOn = false;
            switch (c.Kind)
            {
                case CandidateKind.Toggle:
                    if (c.ShifterFury) return ExecuteShifterFury(unit, c, out command, out failure);
                    return ExecuteToggle(unit, c, out command, out failure);
                case CandidateKind.WeaponAttack:
                {
                    var attack = new UnitAttack(c.Target);
                    // The game would otherwise take full/single from the UI smart-cursor mode (TurnController.GetEnabledFullAttack).
                    // ★ v0.3.14: turn-based only. In real time the game makes a full attack whenever movement allows
                    // (UnitAttack.IsAttackFull); forcing a single attack there would throw away iterative attacks.
                    SetAttackFlags(attack, c.FullAttack, CombatMemory.IsRealTime, PureMagePolicy.IsActive(unit));
                    if (c.MagusFollowCombat || c.MagusFollowStrike)
                    {
                        var part = unit.Get<Kingmaker.UnitLogic.Parts.UnitPartMagus>();
                        ConfigureMagusFollowup(attack, c.MagusFollowCombat, part.AttackIgnoringCooldownBeforeTime);
                    }
                    command = attack;
                    break;
                }
                case CandidateKind.Ability:
                {
                    var wrapper = c.Target != null ? new TargetWrapper(c.Target) : new TargetWrapper(c.Point ?? unit.Position);
                    // ★ v0.6.0 review6 (items2 playtest): a drifting area (Cloudkill) moves along its main target's orientation
                    // (AbilityAreaEffectMovement). Aimed at an enemy it took that enemy's facing - towards the party - and rolled
                    // off the enemies onto the party's summons. Aimed at the same spot facing away from the caster it drifts
                    // through the enemies beyond, as its valuation assumes (MovingAreaStay).
                    wrapper = MovingAreaAim(unit, c, wrapper);
                    // ★ v0.3.15: turn-based, a touch spell (Cure/Inflict Wounds, from a scroll or a slot) is cast where the
                    // caster stands and the game then queues the touch itself as a walk with no path - which turn-based
                    // movement cancels (TickApproaching needs a ForcedPath). Camellia's Inflict Light Wounds scroll on an
                    // enemy 5.6 m away: cast, never touched, and the charge was thrown away by her next spell. Walk
                    // first (with our path), cast from touch range on the next decision.
                    // ★ v0.3.16: the walk counts as a move (so a walk that went nowhere is not retried, and one that
                    // arrived does not mark the spell as failed for leaving its standard action unused). A target out of
                    // touch reach by height alone is not offered at all (EvaluateAbility).
                    // The walk goes to the target itself, stopping within reach by the game's own arrival test, so the
                    // dispatcher's path (stairs, around obstacles) ends where the touch can be made.
                    // ★ v0.3.18 (test10): real time too. Cast from afar, the game queues its own touch delivery and chases
                    // the target with the held charge: Orvath followed his moving Dretch that way for about 75 s.
                    if (TouchApproachFirst(c))
                    {
                        var approach = new UnitMoveTo(c.Target.Position, c.Ability.GetApproachDistance(c.Target) * 0.8f);
                        if (CommandDispatcher.Run(unit, approach, $"Approach to touch: {c.Label}", out failure, avoidAreas: c.CheckPath,
                                                  pathAttackers: c.CountPathAttackers, pricedAttacks: PricedAttacks(c)))
                        {
                            command = approach;
                            NotePendingWalk(unit, c, approach);
                            c.Kind = CandidateKind.Move;
                            c.Slot = ActionSlot.Move;
                            return true;
                        }
                        return false;
                    }
                    // ★ v0.9.0 M4.1: the rod goes on before the command is made - a quickened cast's action type is read then
                    // (AbilityData.RuntimeActionType).
                    rodOn = castsNow && SwitchRodOn(unit, c);
                    // ★ M4 follow-up: a cast priced with its rod's metamagic (Selective, Reach, Bolstered) is not made without it.
                    if (c.RodRequired && !rodOn)
                    {
                        failure = "its metamagic rod could not go on";
                        return false;
                    }
                    command = UnitUseAbility.CreateCastCommand(c.Ability, wrapper);
                    if (command is UnitAttack)
                    {
                        failure = "native held touch requires a priced weapon-delivery candidate";
                        command = null;
                        if (rodOn) SwitchRodOff(unit, c.Rod, "cast not issued");
                        return false;
                    }
                    break;
                }
                case CandidateKind.Move:
                {
                    var move = new UnitMoveTo(c.Point ?? unit.Position, c.ApproachRadius) { NeedLoS = c.NeedLoS };
                    command = move;
                    break;
                }
                case CandidateKind.WeaponSet:
                {
                    if (c.MountUp != null)
                    {
                        if ((command = MountCommand(unit, c, out failure)) == null) return false;
                        break;
                    }
                    // ★ v0.3.70 F2: the game's own switch (a move action), as its mob AI issues it (BlueprintAiSwitchWeapon).
                    if (!ValidateWeaponSetIssue(unit, c, out failure)) return false;
                    command = new UnitSwitchHandEquipmentSet(c.WeaponSetIndex);
                    break;
                }
            }

            if (command == null)
            {
                failure = "no command";
                return false;
            }
            if (c.Griffon != null || c.Teleport != null)
            {
                // A custom leap or teleport must start here. The dispatcher retains its normal safety and acceptance rules;
                // this guard prevents a stale leap from turning into an ordinary, unpriced approach/path.
                command.Init(unit);
                if (command.ShouldUnitApproach)
                {
                    failure = c.Teleport != null ? "native teleport would require an unpriced walking approach"
                        : "native leap would require an unpriced walking approach";
                    if (rodOn) SwitchRodOff(unit, c.Rod, "cast not issued");
                    return false;
                }
            }

            // ★ v0.3.18 (test10): a 5-foot step must be one (CommandDispatcher refuses a longer path).
            // ★ v1.0.4: a bond puts on the properties that are on as it is cast (ContextActionWeaponEnchantPool): switched first.
            bool bond = c.Kind == CandidateKind.Ability && c.Modes != null && AbilityProfile.Get(c.Ability)?.BondPools.Count > 0;
            var before = bond ? BondStates(c) : null;
            if (bond) ApplyModes(unit, c);
            bool issued = CommandDispatcher.Run(unit, command, c.Label, out failure, avoidAreas: c.CheckPath,
                                                fiveFootOnly: IsFiveFootStepKey(c.Key) && !CombatMemory.IsRealTime,
                                                pathAttackers: c.CountPathAttackers, pricedAttacks: PricedAttacks(c),
                                                pathConstraint: c.PathConstraint);
            if (rodOn && !issued) SwitchRodOff(unit, c.Rod, "cast not issued");
            // ★ v0.3.18 (AA-3, review): the attack's modes once the dispatcher has taken the attack - before, a refused
            // attack left them switched (and locked for the round) for whatever option came next. The attack rolls on
            // later ticks; Fighting Defensively starts on the attack itself (RuleAttackWithWeapon).
            if (issued && c.Kind == CandidateKind.WeaponAttack) ApplyModes(unit, c);
            // ★ v0.3.28 test 6: a kinetic archer's blast with its attack modes (ChooseBlastAttackModes); the bow attack rolls
            // when the projectile leaves, after the cast.
            if (issued && c.Kind == CandidateKind.Ability && c.Modes != null && !bond) ApplyModes(unit, c);
            if (bond && !issued) RestoreBondStates(unit, before);
            if (issued && c.Reveals != null) HiddenEnemies.NoteTried(c.Reveals);   // ★ v0.3.30 competence3: once per vanishing
            if (issued && c.Kind == CandidateKind.Ability)
            {
                // ★ burst aim: a ground-aimed burst keeps its anchor enemy in the cast bookkeeping, as a unit aim did.
                var aimed = c.Target ?? c.Burst?.Anchor;
                UnusedWitness.Issued(unit, c.Ability);
                CombatMemory.RecordCast(unit, c.Ability, aimed, command);
                CombatMemory.NotePendingCast(unit, c.Ability, aimed, command, PendingRadius(c.Ability));   // ★ v0.3.18 (test10): real time
                NotePendingHeal(unit, c, command);   // ★ v0.5.50 review: real time, HP on its way to an ally
                if (c.Burst != null) BurstWatch.Track(unit, command, c.Burst);   // ★ burst aim (A3-A5)
                var profile = AbilityProfile.Get(c.Ability);
                NoteEndedByAi(unit, c.Ability, profile, c.Target ?? unit);   // ★ v0.3.25: a trance ended with the focus
                if (profile != null && profile.HealsBurn)
                {
                    BurnSnapshot(unit, profile, out int burnNow, out int deadNow);
                    CombatMemory.NoteBurnRelief(unit, profile.Blueprint, burnNow, deadNow);
                }
                // ★ v0.3.18 (test10): real time - a lasting area that can catch allies counts as there while it is cast.
                try
                {
                    if (CombatMemory.IsRealTime && profile != null && profile.SpawnedAreas.Any() && profile.IsAoE &&
                        profile.AoETargets != Kingmaker.UnitLogic.Abilities.Components.TargetType.Enemy &&
                        !profile.SelectiveSparesAllies(c.Ability))
                        AoeDangerAnalyzer.RegisterPending(c.Point ?? c.Target?.Position ?? unit.Position, profile.AoERadius, c.Ability.Name,
                                                          profile.DealsDamage, profile.ControlStrength != ControlStrength.None,
                                                          profile.ControlStrength != ControlStrength.Hard && profile.OnlyKnocksDown, command);
                }
                catch (Exception ex) { Main.Verbose($"[Tactics] pending area: {ex.Message}"); }
                // ★ v0.6.0 review6 (items2 playtest): real time - a cone or line that can catch allies counts as there while
                // it is cast, by the native recipient test of the aim it was issued with (AoeDangerAnalyzer.RegisterPendingProjectile).
                try
                {
                    if (CombatMemory.IsRealTime && profile != null && profile.IsProjectileArea && command is UnitUseAbility use &&
                        (profile.DealsDamage || profile.ControlStrength != ControlStrength.None) &&
                        profile.AoETargets != Kingmaker.UnitLogic.Abilities.Components.TargetType.Enemy &&
                        ProjectileArea.TryCreate(profile, c.Ability, use.Target, unit.Position, out var shape))
                    {
                        AoeDangerAnalyzer.RegisterPendingProjectile(shape, unit.Position, c.Ability.Name, profile.DealsDamage,
                                                                    profile.ControlStrength != ControlStrength.None, command);
                        // ★ v1.0.8 release: and read again until the cast goes off (SweepWatch.cs).
                        SweepWatch.Track(unit, use, profile, shape, c.Value, c.FightRounds, c.AvoidFriendlyFire);
                    }
                }
                catch (Exception ex) { Main.Verbose($"[Tactics] pending cone: {ex.Message}"); }
                profile?.DescribeOnce();
                // ★ v0.3.17: also watched: did it do anything to the enemy it was aimed at? Not for lasting areas, whose
                // saves come later, summons, or Charge, whose attack the game makes after the ability ends. Twice nothing
                // on that enemy, it is not aimed there again this fight - unless the ability runs its own logic, whose
                // effect may come later too (logged only).
                // ★ summons review (S2): nor a teleport, which does nothing to the enemy it lands beside.
                bool watch = profile != null && !profile.SpawnedAreas.Any() && !profile.Summons && !profile.IsCharge && profile.GriffonAttack == null &&
                             profile.TeleportDelivery == null;
                bool ownLogic = Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<Kingmaker.UnitLogic.Abilities.Components.Base.AbilityCustomLogic>(c.Ability.Blueprint) != null;
                // Blocking also needs effects on the target itself: an ability aimed at an enemy may only buff its caster.
                bool rangedArm = NativeRangedStrike(unit, c.Ability);
                CastOutcome.Begin(unit, c.Ability, aimed, command, !rangedArm && IsVerifiable(profile), watchTarget: watch && !rangedArm,
                                  blockOnNoReach: !rangedArm && !ownLogic && profile != null && profile.HasTargetEffects,
                                  area: profile != null && profile.IsAoE, intendedBuffs: profile?.TargetBuffs);
                // ★ v0.8.0 review2: a lingering area valued for the buff it puts on enemies is followed until it does
                // (CastOutcome.Areas.cs). Seelah's nine Cloudkill scrolls in the review1 playtest reached no one.
                if (profile != null && profile.AreaBuffs.Count > 0 && command is UnitUseAbility areaUse)
                {
                    Vector3 aimPoint = c.Point ?? (c.Target != null ? c.Target.Position : unit.Position);
                    try { aimPoint = areaUse.Target?.Point ?? aimPoint; } catch { }
                    CastOutcome.BeginArea(unit, c.Ability, profile, aimPoint);
                }
            }
            else if (issued)
            {
                if (c.MagusRangedCharge != null)
                    CastOutcome.Begin(unit, c.MagusRangedCharge.Ability, c.Target, command, verifiable: false,
                        watchTarget: true, blockOnNoReach: false);
                else if (c.MagusCharge != null)
                {
                    // Observe a weapon attempt separately from casting the source again. A missed weapon keeps its
                    // native charge and must not blacklist the touch spell as a silent/target-specific failure.
                    CastOutcome.Begin(unit, c.MagusCharge.Ability, c.Target, command, verifiable: false,
                        watchTarget: true, blockOnNoReach: false);
                    Main.Verbose($"[Magus] {unit.CharacterName}: native weapon delivery attempts held {c.MagusCharge.Ability.Name}");
                }
                else CastOutcome.Forget(unit);   // its attacks must not count as the last ability's effect
            }
            if (issued) TimelineObserver.NoteIssued(unit, c, command);   // ★ evidence (docs/R_ITEMS_PLAN.md): read only
            return issued;
        }

        private static float ScoreResurrectionAbility(TacticalContext ctx, AbilityData ability, AbilityProfile profile,
                                                    UnitEntityData target, out string why)
        {
            why = null;
            if (ctx == null || ability == null || profile == null || target == null ||
                !ctx.DeadAllies.Contains(target) ||
                profile.ResurrectAction == null ||
                profile.AppliesTo(profile.ResurrectAction, ability, target) == EffectApplies.No)
            {
                why = "ineligible resurrection target";
                return 0f;
            }

            float deadAllyWorth = AllyWorth(ctx, target);
            float avgAllyWorth = deadAllyWorth;
            if (ctx.Allies.Count > 0)
            {
                float sumWorth = 0f;
                int count = 0;
                for (int i = 0; i < ctx.Allies.Count; i++)
                {
                    var a = ctx.Allies[i];
                    if (a == null || IsSummon(a)) continue;
                    sumWorth += AllyWorth(ctx, a);
                    count++;
                }
                if (count > 0) avgAllyWorth = sumWorth / count;
            }
            float keyThreshold = avgAllyWorth * 0.85f;
            AIRole targetRole = AIRole.Balanced;
            if (!string.IsNullOrEmpty(target.UniqueId) &&
                ModSettings.Instance?.CharacterSettings?.TryGetValue(target.UniqueId, out var charCfg) == true &&
                charCfg != null)
                targetRole = charCfg.Role;
            bool isTankOrHealer = targetRole == AIRole.Tank || targetRole == AIRole.Support;

            float casterDropRisk = !float.IsNaN(ctx.OwnDropHere)
                ? ctx.OwnDropHere
                : RiskMath.RoundDropChance(Math.Max(1f, ctx.Unit.HPLeft), IncomingDamage(ctx, ctx.Unit));
            if (ctx.Engagers.Count > 0 && ability.ProvokeAttackOfOpportunity)
                casterDropRisk += 0.15f;

            bool urgentLivingAllyNeed = ctx.DownedAllies.Count > 0 ||
                ctx.Allies.Any(a => a != null && !IsSummon(a) && CombatMath.HpPercent(a) < 0.30f);

            bool fullRestore = profile.ResurrectionFullRestore;
            float postHpRatio = fullRestore ? 1f
                : profile.ResurrectionResultHealth > 0f ? Mathf.Clamp01(profile.ResurrectionResultHealth)
                : Mathf.Clamp01((float)Math.Max(1, target.Descriptor?.Progression?.CharacterLevel ?? 1) / Math.Max(1, target.MaxHP));

            bool isTrivial = ctx.Difficulty < 0.45f || ctx.Enemies.All(CombatMath.IsDisabled);
            bool followUpHealAvailable = PartyHasFollowUpHeal(ctx, ctx.Unit, target);

            float score = ResurrectionRules.ScoreResurrection(
                useResurrectionItems: ctx.Global?.UseResurrectionItems ?? false,
                killsAfter: profile.ResurrectionKillsAfter,
                expectedRounds: ctx.ExpectedRounds,
                remainingThreatRatio: ctx.Difficulty,
                isTrivial: isTrivial,
                deadAllyWorth: deadAllyWorth,
                keyThreshold: keyThreshold,
                isTankOrHealer: isTankOrHealer,
                casterDropRisk: casterDropRisk,
                urgentLivingAllyNeed: urgentLivingAllyNeed,
                fullRestore: fullRestore,
                postHpRatio: postHpRatio,
                followUpHealAvailable: followUpHealAvailable,
                petOnly: profile.ResurrectionPetOnly,
                targetIsPet: target.IsPet);

            why = score > 0f ? "resurrect" : "resurrection gate withheld";
            return score;
        }

        private static bool PartyHasFollowUpHeal(TacticalContext ctx, UnitEntityData caster, UnitEntityData raisedAlly)
        {
            if (ctx?.Allies == null || raisedAlly == null) return false;
            try
            {
                for (int i = 0; i < ctx.Allies.Count; i++)
                {
                    var ally = ctx.Allies[i];
                    if (ally == null || ally == caster || IsSummon(ally) || CombatMath.IsDisabled(ally)) continue;
                    if (!HealsOthers(ally)) continue;   // ★ v1.0.3 review2: "Do not heal allies"
                    if (ally.Abilities?.Enumerable != null)
                    {
                        foreach (var ab in ally.Abilities.Enumerable)
                        {
                            var data = ab?.Data;
                            if (data?.Blueprint == null || !data.IsAvailable) continue;
                            var p = AbilityProfile.Get(data);
                            if (p != null && p.Heals.Count > 0 && HealsRecipient(data, p, raisedAlly))
                                return true;
                        }
                    }
                    var slots = ally.Body?.QuickSlots;
                    if (slots != null)
                    {
                        foreach (var slot in slots)
                        {
                            if (!(slot?.MaybeItem is ItemEntityUsable item) || item.Count <= 0) continue;
                            var data = item.Ability?.Data;
                            if (data == null || !ConsumablePolicy.IsAllowed(data)) continue;
                            var p = AbilityProfile.Get(data);
                            if (p != null && p.Heals.Count > 0 && HealsRecipient(data, p, raisedAlly))
                                return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        #endregion
    }
}
