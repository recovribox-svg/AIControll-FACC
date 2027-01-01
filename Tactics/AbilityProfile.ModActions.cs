// ★ v1.0.6 review3 (Kitchen Sink, Microscopic Content Expansion): abilities whose whole effect is a mod's own component or
// action, known by its full type name. Without the mod nothing matches; TacticalEngine.ModActions.cs values them.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Kingmaker.Blueprints;
using Kingmaker.ElementsSystem;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Mechanics.Actions;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>What a mod's own component or action does.</summary>
    public enum ModUse
    {
        None,
        /// <summary>Kitchen Sink: one attack at the full bonus on every enemy in reach.</summary>
        Whirlwind,
        /// <summary>Kitchen Sink: every attack of a full attack on the target.</summary>
        FullAttack,
        /// <summary>Microscopic: a leap to the target, one attack and the rest of the flurry.</summary>
        FlyingKick,
        /// <summary>Microscopic: a teleport beside the target and a charge's attack.</summary>
        DimensionalAssault,
        /// <summary>Microscopic: a teleport beside the target and a full attack, stepping on to other enemies.</summary>
        DimensionalDervish,
        /// <summary>Microscopic: one thrown attack that goes on to enemies near the one hit.</summary>
        StartossComet,
        /// <summary>Kitchen Sink: fear on every enemy within some feet of the gunslinger.</summary>
        MenacingShot,
        /// <summary>Kitchen Sink: the broken gun in hand works again.</summary>
        QuickClear,
        /// <summary>Kitchen Sink: the next melee attack carries the channelled energy, if it hits.</summary>
        ChannelSmite,
        /// <summary>Kitchen Sink: the channel's dice are shared out over this round's melee hits.</summary>
        ChannelSmitePool,
        /// <summary>Dark Codex: a teleport past the target and one attack on it (Bladed Dash), or on every enemy on the way.</summary>
        BladedDash
    }

    /// <summary>How a gunslinger deed fires (Kitchen Sink: ContextActionGunShot.Kind), or ★ v1.0.8 review2 a deed's one attack with the
    /// weapon in hand (Dark Codex: ContextActionAttack, Targeted Strike).</summary>
    public enum GunShotKind { None, Shot, Miss, Air, DeadShot, Whip, NoDamage, Weapon }

    public sealed partial class AbilityProfile
    {
        private static readonly Dictionary<string, ModUse> ModUses = new Dictionary<string, ModUse>
        {
            ["KitchenSink.WhirlwindAttackAction"] = ModUse.Whirlwind,
            ["KitchenSink.BlitzFullAttackAction"] = ModUse.FullAttack,
            ["KitchenSink.Gunslinger.ContextActionMenacingShot"] = ModUse.MenacingShot,
            ["KitchenSink.Gunslinger.ContextActionQuickClear"] = ModUse.QuickClear,
            ["MicroscopicContentExpansion.NewComponents.AbilityCustomFlyingKick"] = ModUse.FlyingKick,
            ["MicroscopicContentExpansion.NewComponents.AbilityCustomDimensionalAssault"] = ModUse.DimensionalAssault,
            ["MicroscopicContentExpansion.NewComponents.AbilityCustomDimensionalDervish"] = ModUse.DimensionalDervish,
            ["MicroscopicContentExpansion.NewComponents.AbilityCustomStartossComet"] = ModUse.StartossComet,
            ["CodexLib.AbilityDeliverTeleportTrample"] = ModUse.BladedDash
        };

        public ModUse ModUse { get; private set; }
        /// <summary>The component or action behind <see cref="ModUse"/>.</summary>
        internal object ModSource { get; private set; }

        /// <summary>A mod's ability that is a weapon attack.</summary>
        public bool IsModAttack => ModUse == ModUse.Whirlwind || ModUse == ModUse.FullAttack || ModUse == ModUse.FlyingKick ||
                                     ModUse == ModUse.DimensionalAssault || ModUse == ModUse.DimensionalDervish || ModUse == ModUse.StartossComet ||
                                     ModUse == ModUse.BladedDash;

        /// <summary>Used on the caster itself, whatever it does to the enemies around.</summary>
        public bool ModActsFromCaster => ModUse == ModUse.Whirlwind || ModUse == ModUse.MenacingShot || ModUse == ModUse.QuickClear || IsChannelSmite;

        internal bool IsChannelSmite => ModUse == ModUse.ChannelSmite || ModUse == ModUse.ChannelSmitePool;
        /// <summary>The buff that holds the channelled energy until it is spent, and (greater) the switch that puts all of it on one hit.</summary>
        internal BlueprintBuff SmiteBuff { get; private set; }

        /// <summary>The deed's own shot; its effects on a hit are the ability's ordinary effects (its action list is read with the others).</summary>
        public GunShotKind GunShot { get; private set; }
        /// <summary>The effects on a hit do not work on a target immune to sneak attacks.</summary>
        internal bool GunShotNeedsSneak { get; private set; }
        /// <summary>Targeting: the weapon arm (disarmed for a round) or the wings (a flying target falls).</summary>
        internal bool GunShotDisarms { get; private set; }
        internal bool GunShotGrounds { get; private set; }

        /// <summary>★ v1.0.8 review2: the buff puts a weapon of its own in the bearer's main hand (CodexLib.AddTemporaryWeapon).</summary>
        internal static bool MakesWeapon(BlueprintBuff buff) =>
            buff?.ComponentsArray.Any(c => c?.GetType().FullName == "CodexLib.AddTemporaryWeapon") == true;

        private void ReadModActions(BlueprintAbility blueprint)
        {
            foreach (var component in blueprint?.ComponentsArray ?? new BlueprintComponent[0])
                if (component != null && ModUses.TryGetValue(component.GetType().FullName ?? "", out var use)) { ModUse = use; ModSource = component; return; }
            var actions = blueprint?.GetComponent<AbilityEffectRunAction>()?.Actions?.Actions;
            if (actions == null) return;
            if (ReadChannelSmite(blueprint, actions)) return;
            RollCondition = FindRollCondition(actions);
            if (actions.Length == 1 && actions[0]?.GetType().FullName == "CodexLib.ContextActionAttack")
            {
                GunShot = GunShotKind.Weapon;
                ModSource = actions[0];
                return;
            }
            foreach (var action in actions)
            {
                string name = action?.GetType().FullName;
                if (name == null) continue;
                if (ModUses.TryGetValue(name, out var use)) { ModUse = use; ModSource = action; return; }
                if (name != "KitchenSink.Gunslinger.ContextActionGunShot") continue;
                if (!Enum.TryParse(ModField(action, "Mode")?.ToString(), out GunShotKind kind)) continue;
                GunShot = kind;
                ModSource = action;
                GunShotNeedsSneak = ModField(action, "RespectSneakImmunity") is bool sneak && sneak;
                foreach (var hit in (ModField(action, "OnHit") as ActionList)?.Actions ?? new GameAction[0])
                    if (hit?.GetType().FullName == "KitchenSink.Gunslinger.ContextActionTargetingEffect")
                    {
                        string effect = ModField(hit, "Effect")?.ToString();
                        GunShotDisarms |= effect == "Arms";
                        GunShotGrounds |= effect == "Wings";
                    }
                return;
            }
        }

        /// <summary>The channel source alone names no use (Channeled Revival carries it too): the buff it gives does.</summary>
        private bool ReadChannelSmite(BlueprintAbility blueprint, GameAction[] actions)
        {
            var source = blueprint.ComponentsArray.FirstOrDefault(c => c?.GetType().FullName == "KitchenSink.ChannelSmiteSource");
            if (source == null) return false;
            foreach (var apply in actions.OfType<ContextActionApplyBuff>())
                foreach (var component in apply.Buff?.ComponentsArray ?? new BlueprintComponent[0])
                {
                    string name = component?.GetType().FullName;
                    if (name != "KitchenSink.ChannelSmiteCharge" && name != "KitchenSink.GreaterChannelSmitePool") continue;
                    ModUse = name.EndsWith("Pool") ? ModUse.ChannelSmitePool : ModUse.ChannelSmite;
                    ModSource = source;
                    SmiteBuff = apply.Buff;
                    return true;
                }
            return false;
        }

        /// <summary>A public field of a mod's object by name, null when it has none.</summary>
        internal static object ModField(object source, string name) =>
            source?.GetType().GetField(name, BindingFlags.Public | BindingFlags.Instance)?.GetValue(source);
    }
}
