using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.Designers.EventConditionActionSystem.Actions;
using Kingmaker.ElementsSystem;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Abilities.Components.AreaEffects;
using Kingmaker.UnitLogic.Abilities.Components.Base;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Buffs.Components;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Components;
using Kingmaker.UnitLogic.Mechanics.Conditions;

namespace CompanionAI_Pathfinder.Tactics
{
    public sealed partial class AbilityProfile
    {
        internal BlueprintComponent TeleportDelivery { get; private set; }

        /// <summary>
        /// ★ v0.5.50 review (author question): the enemy-only area damage a teleport strike casts around its start and around
        /// the enemy it is aimed at (Demonic Charge: DemonChargeAoEAbility, (2 x mythic rank)d6 unholy within 10 feet, each
        /// enemy once). Null for a plain teleport.
        /// </summary>
        internal BlueprintAbility TeleportStrike { get; private set; }

        /// <summary>
        /// ★ Flash Step (author request, docs/SPELL_DANCE_FLASH_STEP_PLAN.md §3): the Stormwalker Ranger's teleport, a Dimension
        /// Door followed by one single weapon attack on the enemy nearest the landing (two with the Flash Shot fact).
        /// The delivery is <see cref="TeleportDelivery"/> too. Null for any other teleport.
        /// </summary>
        internal AbilityCustomFlashStep FlashStep { get; private set; }

        private void ReadTeleportDelivery()
        {
            // An approach option quotes transport only. Mixed payloads, custom traveller selection, and
            // roaming teleports require their own forecasts.
            // ★ Spell Dance: the dance's Door ends the dance's choices and does nothing else (AbilityProfile.Choices.cs); the
            // engine prices what it gives up (TacticalEngine.PriceChoiceSets).
            if (Fusion != null || (HasDetectableEffect || m_ActionTypes.Count != 0) && !OnlyEndsChoices && !OnlyQuietRiders() || IsCharge ||
                IsAoE || Blueprint.Range == AbilityRange.Personal ||
                Blueprint.Type == AbilityType.Physical ||
                // ★ v1.0.3 (mods): Isekai's shadow steps are Special abilities on the game's own Dimension Door delivery.
                Blueprint.Type == AbilityType.Special && (Blueprint.Range == AbilityRange.Unlimited ||   // the game's cutscene ones
                Blueprint.GetComponent<AbilityCustomDimensionDoor>()?.GetType() != typeof(AbilityCustomDimensionDoor))) return;
            // ★ v0.5.50 review: actions run on cast (AbilityExecuteActionOnCast.OnCast, before the teleport) are read when
            // they only buff the caster (Witch of the Veil's Shrouded Step: invisibility, not credited) or cast the
            // enemy-only strike of Demonic Charge. Anything else keeps the ability off the teleport route.
            BlueprintAbility strike = null;
            foreach (var onCast in Blueprint.GetComponents<AbilityExecuteActionOnCast>())
                if (onCast.GetType() != typeof(AbilityExecuteActionOnCast) || onCast.Conditions?.Conditions?.Length > 0 ||
                    !(onCast.Actions?.Actions?.Length > 0) || !TeleportRiders(onCast.Actions.Actions, ref strike, 0)) return;
            // A harmful flag matters only where the ability can reach an enemy: the Arcanist's Dimensional Slide is flagged
            // harmful to all yet aimed only at a point.
            if (Blueprint.EffectOnEnemy == AbilityEffectOnUnit.Harmful && Blueprint.CanTargetEnemies && strike == null) return;
            var door = Blueprint.GetComponent<AbilityCustomDimensionDoor>();
            if (door?.GetType() == typeof(AbilityCustomDimensionDoor))
                TeleportDelivery = door;
            // ★ Flash Step: AbilityCustomFlashStep.Deliver runs the Dimension Door delivery unchanged (its RelaxPoints, its
            // travellers by GetTargets), then the attack (TacticalEngine.FlashStep.cs). The exact type only.
            else if (door?.GetType() == typeof(AbilityCustomFlashStep))
            {
                TeleportDelivery = door;
                FlashStep = (AbilityCustomFlashStep)door;
            }
            else if (Blueprint.GetComponent<AbilityCustomTeleportation>() is AbilityCustomTeleportation solo &&
                     solo.GetType() == typeof(AbilityCustomTeleportation) && !solo.AlongPath)
                TeleportDelivery = solo;
            // A strike lands beside the enemy it is aimed at: never a point.
            if (strike != null && (Blueprint.CanTargetPoint || !Blueprint.CanTargetEnemies || FlashStep != null)) TeleportDelivery = null;
            if (TeleportDelivery != null) TeleportStrike = strike;
            else FlashStep = null;
        }

        /// <summary>★ v1.0.3 (mods): its effect on arrival is a buff on the caster that is not harmful (Isekai's Phantom Step), which
        /// the approach does not count, exactly as a buff given on the cast.</summary>
        private bool OnlyQuietRiders()
        {
            var runs = Blueprint.GetComponents<AbilityEffectRunAction>().ToArray();
            if (runs.Length != 1 || runs[0].GetType() != typeof(AbilityEffectRunAction) || !(runs[0].Actions?.Actions?.Length > 0)) return false;
            BlueprintAbility strike = null;
            return TeleportRiders(runs[0].Actions.Actions, ref strike, 0) && strike == null;
        }

        /// <summary>
        /// The on-cast actions of a teleport: buffs on the caster that are not harmful and run nothing when they start or each
        /// round (Invisibility only ends its sibling when it goes), behind conditions on the caster's own facts only; the
        /// strike's carrier buff; or a cast of the strike (directly or through a relay ability).
        /// </summary>
        private static bool TeleportRiders(GameAction[] actions, ref BlueprintAbility strike, int depth)
        {
            if (actions == null) return true;   // an empty branch
            if (depth > 2) return false;
            foreach (var action in actions)
            {
                if (action == null) continue;
                var type = action.GetType();
                if (type == typeof(Conditional))
                {
                    var conditional = (Conditional)action;
                    if (conditional.ConditionsChecker?.Conditions?.Any(c => c?.GetType() != typeof(ContextConditionCasterHasFact)) == true ||
                        !TeleportRiders(conditional.IfTrue?.Actions, ref strike, depth + 1) ||
                        !TeleportRiders(conditional.IfFalse?.Actions, ref strike, depth + 1)) return false;
                }
                else if (type == typeof(ContextActionApplyBuff))
                {
                    var apply = (ContextActionApplyBuff)action;
                    if (!apply.ToCaster || apply.Buff == null) return false;
                    var carried = StrikeCarried(apply.Buff);
                    if (carried != null) { if (!SameStrike(ref strike, carried)) return false; }
                    else if (IsHarmfulBuff(apply.Buff) || !QuietRider(apply.Buff)) return false;
                }
                else if (type == typeof(ContextActionCastSpell))
                {
                    var cast = (ContextActionCastSpell)action;
                    var spell = cast.CastByTarget ? null : StrikeRelayed(cast.Spell);
                    if (spell == null || !SameStrike(ref strike, spell)) return false;
                }
                // ★ v1.0.8 review2: Dark Codex adds "the caster also uses <ability>" to Demonic Charge; what that ability gives the
                // caster comes on top of the teleport.
                else if (type.FullName == "CodexLib.ContextActionCastSpellOnCaster") { }
                else return false;
            }
            return true;
        }

        /// <summary>
        /// A rider that only changes its bearer: no component that runs actions, spreads an area or an aura, except a
        /// callback that acts only when the buff ends (Invisibility ends its sibling buff then).
        /// </summary>
        private static bool QuietRider(BlueprintBuff buff)
        {
            foreach (var component in buff.ComponentsArray)
            {
                if (component == null) continue;
                if (component.GetType() == typeof(AddFactContextActions))
                {
                    var callback = (AddFactContextActions)component;
                    if (callback.Activated?.Actions?.Length > 0 || callback.NewRound?.Actions?.Length > 0) return false;
                    continue;
                }
                string name = component.GetType().Name;
                if (name.Contains("Action") || name.Contains("AreaEffect") || name.Contains("Aura") || name.Contains("Trigger")) return false;
            }
            return true;
        }

        private static bool SameStrike(ref BlueprintAbility strike, BlueprintAbility found)
        {
            if (strike != null && strike != found) return false;
            strike = found;
            return true;
        }

        /// <summary>
        /// The strike itself: a personal ability whose only effect is damage (and its own once-per-enemy marker) on the
        /// enemies around its target (AbilityTargetsAround, targets Enemy).
        /// </summary>
        private static BlueprintAbility StrikeOf(BlueprintAbility spell)
        {
            if (spell == null || spell.Range != AbilityRange.Personal) return null;
            var around = spell.GetComponent<AbilityTargetsAround>();
            var run = spell.GetComponent<AbilityEffectRunAction>();
            if (around?.GetType() != typeof(AbilityTargetsAround) || around.Targets != TargetType.Enemy ||
                run?.GetType() != typeof(AbilityEffectRunAction) || run.Actions?.Actions == null) return null;
            bool damage = false;
            foreach (var action in run.Actions.Actions)
            {
                if (action is ContextActionDealDamage deal && deal.GetType() == typeof(ContextActionDealDamage) &&
                    CombatMath.KindOf(deal) == CombatMath.DealKind.HitPoints) damage = true;
                else if (!(action is ContextActionApplyBuff marker && marker.GetType() == typeof(ContextActionApplyBuff) &&
                           marker.Buff != null && marker.Buff.ComponentsArray.Length == 0)) return null;
            }
            return damage ? spell : null;
        }

        /// <summary>The strike, cast directly or through a relay ability whose one action casts it.</summary>
        private static BlueprintAbility StrikeRelayed(BlueprintAbility spell)
        {
            var strike = StrikeOf(spell);
            if (strike != null || spell == null) return strike;
            var run = spell.GetComponent<AbilityEffectRunAction>();
            if (run?.GetType() != typeof(AbilityEffectRunAction) || run.Actions?.Actions?.Length != 1 ||
                spell.GetComponents<BlueprintComponent>().Any(c => !(c is AbilityEffectRunAction) && !(c is AbilitySpawnFx)) ||
                !(run.Actions.Actions[0] is ContextActionCastSpell inner) || inner.GetType() != typeof(ContextActionCastSpell) ||
                inner.CastByTarget) return null;
            return StrikeOf(inner.Spell);
        }

        /// <summary>
        /// The strike's carrier: a buff on the caster that casts the strike when it starts (AddFactContextActions.Activated)
        /// and may carry an area that damages only enemies entering it (Conditional on ContextConditionIsEnemy).
        /// </summary>
        private static BlueprintAbility StrikeCarried(BlueprintBuff buff)
        {
            BlueprintAbility strike = null;
            bool started = false;
            foreach (var component in buff.ComponentsArray)
            {
                if (component is AddFactContextActions callback && callback.GetType() == typeof(AddFactContextActions))
                {
                    if (started || callback.Deactivated?.Actions?.Length > 0 || callback.NewRound?.Actions?.Length > 0 ||
                        callback.Activated?.Actions?.Length != 1 || !(callback.Activated.Actions[0] is ContextActionCastSpell cast) ||
                        cast.GetType() != typeof(ContextActionCastSpell) || cast.CastByTarget) return null;
                    strike = StrikeOf(cast.Spell);
                    if (strike == null) return null;
                    started = true;
                }
                else if (component is AddAreaEffect carried && carried.GetType() == typeof(AddAreaEffect))
                {
                    if (!EnemyOnlyArea(carried.AreaEffect)) return null;
                }
                else return null;
            }
            return strike;
        }

        private static bool EnemyOnlyArea(BlueprintAbilityAreaEffect area)
        {
            if (area == null) return false;
            foreach (var component in area.ComponentsArray)
            {
                if (component is ContextRankConfig) continue;
                if (!(component is AbilityAreaEffectRunAction run) || run.GetType() != typeof(AbilityAreaEffectRunAction) ||
                    run.UnitExit?.Actions?.Length > 0 || run.UnitMove?.Actions?.Length > 0 || run.Round?.Actions?.Length > 0)
                    return false;
                foreach (var action in run.UnitEnter?.Actions ?? new GameAction[0])
                    if (!(action is Conditional enemy) || enemy.GetType() != typeof(Conditional) || enemy.IfFalse?.Actions?.Length > 0 ||
                        enemy.ConditionsChecker?.Operation != Operation.And ||
                        enemy.ConditionsChecker.Conditions?.Any(c => c is ContextConditionIsEnemy isEnemy && !isEnemy.Not) != true)
                        return false;
            }
            return true;
        }
    }
}
