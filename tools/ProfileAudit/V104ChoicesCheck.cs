// ★ v1.0.4 (author request): the choices the AI now makes itself - special arrows, bonded weapons and armour, a rogue's injuries and
// the free switches that were left to the player - on the game's blueprints and the compiled routes. Actor-free: no Game/Player,
// unit, context, Rulebook, cast or random roll. Not tactical competence.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Items.Ecnchantments;
using Kingmaker.ElementsSystem;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Components;
using Kingmaker.UnitLogic.Parts;

namespace ProfileAudit
{
    internal static class V104ChoicesCheck
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        internal static List<string> Run(IEnumerable<SimpleBlueprint> loaded, out int failures)
        {
            int checks = 0, bad = 0;
            var lines = new List<string>();
            void Check(bool ok, string why)
            {
                checks++;
                if (!ok) bad++;
                lines.Add("V104-CHOICES " + (ok ? "passed: " : "FAILED: ") + why);
            }
            void Each(string why, IEnumerable<(string Name, bool Ok)> cases)
            {
                var all = cases.ToList();
                var wrong = all.Where(c => !c.Ok).Select(c => c.Name).ToList();
                Check(all.Count > 0 && wrong.Count == 0, why + " (" + all.Count + " cases" + (wrong.Count > 0 ? "; wrong: " + string.Join(", ", wrong) : "") + ")");
            }
            bool Uses(Type type, string method, params string[] names)
            {
                var body = BuffSuppressCheck.BodyWithLambdas(type, method);
                return names.All(n => body.Any(m => m.Name == n));
            }
            try
            {
                var list = loaded.ToList();
                var engine = typeof(TacticalEngine);
                var math = typeof(CombatMath);
                var toggles = list.OfType<BlueprintActivatableAbility>().Where(t => t.Buff != null).ToList();
                var kindOf = engine.GetMethod("InstantKindOf", Hidden);
                string Kind(BlueprintActivatableAbility bp) => kindOf.Invoke(null, new object[] { bp, null }).ToString();
                BlueprintActivatableAbility Toggle(string name) => toggles.FirstOrDefault(t => t.name == name);
                (string, bool) Is(string name, string kind) => (name, Toggle(name) is BlueprintActivatableAbility t && Kind(t) == kind);

                // Arrows.
                var arrows = toggles.Where(t => t.Group == ActivatableAbilityGroup.MagicArrows && t.name != "RayAbility").ToList();
                Each("every quiver is read completely: what its arrows add is priced on the attack that shoots them", arrows.Select(t =>
                    (t.name, Kind(t) == "Weapon" && CombatMath.DescribeWeaponEffect(t.Buff, out var unread) != null && unread.Count == 0)));
                var perShot = arrows.SelectMany(t => t.ComponentsArray.OfType<ActivatableAbilityResourceLogic>()).ToList();
                Check(perShot.Count > 0 && Uses(engine, "WeaponOptionsOf", "RodCharges", "PlayerOwnsToggle", "SourceOf") &&
                      Uses(engine, "PaidWorth", "Share", "BossFight", "ResourcesEndWithUnit") && Uses(engine, "ChooseWeaponToggles", "ChooseWeaponTogglesFor") &&
                      Uses(engine, "Decide", "ChooseWeaponToggles"),
                    $"the arrows are chosen for each attack and target, {perShot.Count} quivers spend a charge a shot, kept by the charges left, the rest and the fight");

                // Bonds.
                var properties = toggles.Select(t => t.Buff.GetComponent<AddBondProperty>()?.Enchant).Where(e => e != null).Distinct().ToList();
                Each("every property a bonded weapon can take is read", properties.OfType<BlueprintWeaponEnchantment>().Select(e =>
                    (e.name, CombatMath.DescribeWeaponEffect(e, out var unread) != null && unread.Count == 0)));
                var unpriced = new[] { "Balanced", "Shadow", "ArrowDeflection" };
                Each("every property a bonded armour or shield can take is read (three kinds have no worth in a fight's numbers)",
                    properties.OfType<BlueprintArmorEnchantment>().Select(e =>
                        (e.name, BuffPartsReader.ReadArmorEnchantment(e).Parts.Count > 0 || unpriced.Any(u => e.name.IndexOf(u, StringComparison.Ordinal) >= 0))));
                var pools = typeof(AbilityProfile).GetField("BondPools", Hidden) as MemberInfo ?? typeof(AbilityProfile).GetProperty("BondPools", Hidden);
                int Pools(BlueprintAbility a) => AbilityProfile.Get(a) is AbilityProfile p &&
                    ((pools as FieldInfo)?.GetValue(p) ?? (pools as PropertyInfo)?.GetValue(p)) is System.Collections.ICollection c ? c.Count : 0;
                bool Pooled(GameAction x) => x is ContextActionWeaponEnchantPool || x is ContextActionArmorEnchantPool || x is ContextActionShieldArmorEnchantPool ||
                                             x is ContextActionShieldWeaponEnchantPool;
                Each("every ability that puts bond properties on an item has its pool read", list.OfType<BlueprintAbility>()
                    .Where(a => a.GetComponent<AbilityEffectRunAction>() is AbilityEffectRunAction run && Walk(run.Actions, 0).Any(Pooled)).Select(a => (a.name, Pools(a) > 0)));
                Check(Uses(engine, "PlanBond", "GetGroupSize", "Choose", "PresentBond") &&
                      Uses(engine, "WeaponBondWorth", "WeaponStateWorth") && Uses(engine, "ArmorBondWorth", "AppraiseParts") &&
                      Uses(engine, "Execute", "BondStates", "RestoreBondStates", "ApplyModes"),
                    "the best set for the points is switched before the cast and put back if the cast is refused");

                // Injuries.
                Each("a rogue's injuries are chosen with the sneak attack that carries them, Hampered among them",
                    toggles.Where(t => t.Group == ActivatableAbilityGroup.DebilitatingStrike).Select(t => (t.name, Kind(t) == "Injury")));
                Check(Uses(engine, "SlowShare", "SlowedTurnShare"),
                    "Hampered is worth the part of its turn an enemy loses at half speed");
                Each("a thug's brutal beating is weighed against the sneak die it costs", new[] { Is("ThugBrutalBeatingAbility", "Weapon") });

                // The rest of what was left to the player.
                var standing = new[] { ActivatableAbilityGroup.DemonMajorAspect, ActivatableAbilityGroup.DemonMinorAspect, ActivatableAbilityGroup.CombatStyle,
                                       ActivatableAbilityGroup.RagingTactician, ActivatableAbilityGroup.FeralTransformation, ActivatableAbilityGroup.WitheringLife };
                Each("aspects, fighting styles, teamwork stances and transformations that cost nothing fill an empty place", toggles
                    .Where(t => standing.Contains(t.Group) && t.ActivateImmediately && !t.HiddenInUI && !t.IsTargeted && !t.ComponentsArray.OfType<ActivatableAbilityResourceLogic>().Any())
                    .Select(t => (t.name, Kind(t) == "Standing" || Kind(t) == "Choice")));
                Each("switches read by what they do", new[] { Is("AngelSwordToggleAbility", "Standing"), Is("WarpriestSacredWeaponSwitch", "Standing"),
                    Is("DemonFirstAscensionAbility", "Standing"), Is("FastBombsAbility", "Bombs"), Is("ShieldBashAbility", "ShieldBash"),
                    Is("ElementalistFireAbility", "Element"), Is("ElementalistColdAbility", "Element"), Is("AbilityWingsAngel", "Choice"),
                    Is("RingOfCircumstancesSavesAbility", "Choice"), Is("TransmutationPhysicalEnhancementToggleStrength", "Choice"),
                    Is("HelmetFullplateDwarvenAbility", "Weapon") });
                Check(Uses(math, "AfterTargetReduction", "AsDealt") && Uses(math, "AsDealt", "SpellElementOf", "get_IsSpell"),
                    "a spell's damage is asked of the target with the element its caster gives it");
                Check(Uses(typeof(FastBombs), "HandleUnitCommandDidAct", "AddToQueueFirst") && Uses(engine, "ChooseFastBombs", "BombsToThrow", "FurtherThrows", "BossFight") &&
                      Uses(engine, "Decide", "ChooseFastBombs", "AddShieldBashChoice"),
                    "game: Fast Bombs queues the further throws as the first acts; the AI turns it on or off with the bomb");
                // ★ v1.0.6 (audit T4): on the game's switch itself: the calls were there, and it was never reached to switch it off.
                var bash = Toggle("ShieldBashAbility");
                Check(bash != null && (bool)engine.GetMethod("MayStop", Hidden).Invoke(null, new[] { Enum.Parse(engine.GetNestedType("InstantKind", Hidden), "ShieldBash"), bash }) &&
                      ToggleLockRules.CanSwitchOn(bash.WeightInGroup) &&
                      Uses(engine, "AddShieldBashChoice", "EstimateWeaponAttack", "Retain", "Release", "ClearAttackCache"),
                    "a shield's attack is read from the game's own routine with and without it, and the feature put back");
            }
            catch (Exception ex)
            {
                Check(false, "threw " + ex.GetType().Name + ": " + ex.Message + " " + ex.StackTrace?.Split('\n').FirstOrDefault());
            }
            lines.Insert(0, $"V104-CHOICES checks: {checks}, failures: {bad}");
            failures = bad;
            return lines;
        }

        private static IEnumerable<GameAction> Walk(ActionList actions, int depth)
        {
            if (actions?.Actions == null || depth > 8) yield break;
            foreach (var a in actions.Actions)
            {
                if (a == null) continue;
                yield return a;
                if (a is Kingmaker.Designers.EventConditionActionSystem.Actions.Conditional c)
                    foreach (var inner in Walk(c.IfTrue, depth + 1).Concat(Walk(c.IfFalse, depth + 1))) yield return inner;
            }
        }
    }
}
