// ★ Mod compatibility: abilities whose whole effect lives in a mod's own effect component (Maiar's "spell forge").
//
// Maiar 1.6.1 gives every one of its 365 forged spells one component, ArcaneSpellEffect, that only names a definition; the
// mod's own code (SpellForge.Cast) then finds the targets, rolls the dice and applies the buffs. Nothing in the blueprint says
// what the spell does, so the engine could not value a single one of them.
//
// This reader turns a definition into a stand-in ability blueprint made of the game's own components and actions, with the
// numbers SpellForge uses. The stand-in is never registered, never cast and never shown: only the readers look at it
// (EffectOf), so every rule the engine has for native spells (saves, resistances, immunities, friendly fire, area aim, control
// rounds, permanent death) works on forged spells unchanged. The cast itself stays the mod's own ability.
//
// The mod is optional and is not referenced: its component is recognised by its type name and its definition read by
// reflection. A field that is missing or of another type leaves the spell unread, as it was. Definitions can be edited in the
// game (the mod's own window), so stand-ins are rebuilt for each fight (Forget).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.Designers.EventConditionActionSystem.Actions;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.Enums.Damage;
using Kingmaker.RuleSystem;
using Kingmaker.RuleSystem.Rules;
using Kingmaker.RuleSystem.Rules.Damage;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Conditions;
using Kingmaker.Utility;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// Dice a mod's own code counts from its caster (levels, Charisma) where the game's value types cannot say so. Read by
    /// CombatMath.EvaluateDice; Empower and Maximize do not reach them (the mod rolls its own damage bundle).
    /// </summary>
    internal sealed class ForgedDice : ContextDiceValue
    {
        /// <summary>Dice, sides and flat bonus for one caster.</summary>
        internal Func<UnitEntityData, ForgedRoll> Roll;
        /// <summary>How many times a target is expected to take it (a meteor storm's blasts, a lasting zone's rounds).</summary>
        internal float Times = 1f;

        internal ForgedDice()
        {
            DiceType = DiceType.Zero;
            DiceCountValue = 0;
            BonusValue = 0;
        }

        internal float Average(UnitEntityData caster)
        {
            if (Roll == null || caster == null) return 0f;
            return Roll(caster).Average * Times;
        }
    }

    /// <summary>SpellForge's own limits on Dominate: an enemy in combat, no companion, at most two levels above the caster.</summary>
    internal sealed class ForgedDominates : ContextCondition
    {
        protected override string GetConditionCaption() => "the forged domination can take hold";

        protected override bool CheckCondition()
        {
            var caster = Context?.MaybeCaster;
            var unit = Target?.Unit;
            if (caster == null || unit == null) return false;
            if (unit.IsPlayerFaction || !unit.IsInCombat || !caster.IsEnemy(unit) || unit.Blueprint.IsCompanion || unit.Blueprint.IsCheater) return false;
            return ForgedRules.DominationHolds(unit.Blueprint.CR, unit.Descriptor.Progression.CharacterLevel,
                                               caster.Descriptor.Progression.CharacterLevel);
        }
    }

    internal static class ForgedEffects
    {
        private const string MaiarEffect = "Maiar.ArcaneSpellEffect";
        private const string MaiarForge = "Maiar.SpellForge";
        private const string MaiarFormStrike = "Maiar.MaiarFormStrike";
        private const string MaiarDevastation = "Maiar.MaiarDevastationStrike";
        private const string SandsOfTime = "Chronomancy.SandsAction";
        /// <summary>A stock line projectile (Kinetic_AirBlastLine00): the native line query wants one, only for its flags.</summary>
        private const string LineProjectile = "03689858955c6bf409be06f35f09946a";

        /// <summary>What the readers need beside the stand-in's components.</summary>
        internal sealed class Spec
        {
            internal BlueprintAbility StandIn;
            /// <summary>A cone's own reach in meters and half angle in degrees (the native ones come from the range and 90°).</summary>
            internal float ConeReach, ConeHalfAngle;
            /// <summary>The mod checks spell resistance itself; the blueprint's flag is off.</summary>
            internal bool OwnSpellResistance;
            /// <summary>Seconds from the cast to the last effect.</summary>
            internal float LastImpact;
        }

        // Null: an ability with no forged effect (or one this reader cannot take).
        private static readonly Dictionary<BlueprintAbility, Spec> Specs = new Dictionary<BlueprintAbility, Spec>();
        private static readonly Dictionary<string, FieldInfo> Fields = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);
        private static bool s_Reported;

        /// <summary>The blueprint whose components say what <paramref name="blueprint"/> does: itself, or its stand-in.</summary>
        internal static BlueprintAbility EffectOf(BlueprintAbility blueprint) => SpecOf(blueprint)?.StandIn ?? blueprint;

        internal static Spec SpecOf(BlueprintAbility blueprint)
        {
            if (blueprint == null) return null;
            if (Specs.TryGetValue(blueprint, out var spec)) return spec;
            spec = null;
            try
            {
                var effect = Array.Find(blueprint.ComponentsArray, c => c != null && c.GetType().FullName == MaiarEffect);
                if (effect != null) spec = ReadMaiar(blueprint, effect);
            }
            catch (Exception ex)
            {
                if (!s_Reported)
                {
                    s_Reported = true;
                    Main.Log($"[Interop] forged spells are not read ({blueprint.name}: {ex.GetType().Name}: {ex.Message}); they are left unused");
                }
            }
            Specs[blueprint] = spec;
            return spec;
        }

        /// <summary>Definitions can be edited between fights: drop the stand-ins and the profiles made from them.</summary>
        internal static void Forget()
        {
            List<BlueprintAbility> forged = null;
            foreach (var pair in Specs)
                if (pair.Value != null) (forged ?? (forged = new List<BlueprintAbility>())).Add(pair.Key);
            if (forged == null) return;
            foreach (var blueprint in forged)
            {
                Specs.Remove(blueprint);
                AbilityProfile.Forget(blueprint);
                CombatMath.ForgetAbility(blueprint);
                ProjectileCone.Forget(blueprint);
                ProjectileLine.Forget(blueprint);
            }
        }

        internal static void Clear() => Specs.Clear();

        /// <summary>
        /// Maiar's incarnate-form strikes roll their dice in their own action. The same damage as the game's own action, or null.
        /// </summary>
        internal static GameAction ActionOf(GameAction action)
        {
            if (!(action is ContextAction)) return action;
            string type = action.GetType().FullName;
            if (type != MaiarFormStrike && type != MaiarDevastation && type != SandsOfTime) return action;
            if (Actions.TryGetValue(action, out var read)) return read;
            read = action;
            try
            {
                var levelClass = action.GetType().Assembly.GetType("Maiar.MaiarClass");
                if (type == SandsOfTime)
                    // Constructs and undead corrode, outsiders are spared, everybody else ages (SandsAction.RunAction). Its mythic
                    // forms stand beside the plain ones: read together they counted twice.
                    read = When(new Condition[] { OfType(Construct, true), OfType(Undead, true) },
                                new GameAction[] { When(new Condition[] { OfType(Outsider, true) }, Get<ActionList>(action, "Age").Actions, null) },
                                Get<ActionList>(action, "Corrode").Actions);
                else if (type == MaiarFormStrike)
                {
                    int dice = Get<int>(action, "BaseDice"), sides = Get<int>(action, "DieSides"), bonus = Get<int>(action, "Bonus");
                    read = EnemiesOnly(Damage(Get<DamageEnergyType>(action, "Energy"), false,
                        caster => ForgedRules.FormStrike(dice, sides, bonus, MaiarLevel(levelClass, caster, 1), Charisma(caster))));
                }
                else
                {
                    var burst = Damage(DamageEnergyType.Fire, true,
                        caster => ForgedRules.Devastation(MaiarLevel(levelClass, caster, 1), Charisma(caster)));
                    read = EnemiesOnly(burst);
                }
            }
            catch (Exception ex) { Main.Verbose($"[Interop] {type}: {ex.Message}"); }
            if (Actions.Count > 512) Actions.Clear();
            Actions[action] = read;
            return read;
        }

        private static readonly Dictionary<GameAction, GameAction> Actions = new Dictionary<GameAction, GameAction>();

        // --- Maiar's spell forge -------------------------------------------------------------------------------------------

        private static Spec ReadMaiar(BlueprintAbility blueprint, BlueprintComponent effect)
        {
            var assembly = effect.GetType().Assembly;
            var forge = assembly.GetType(MaiarForge, true);
            var find = AccessTools.Method(forge, "Find", new[] { typeof(string) }) ?? throw new MissingMethodException(MaiarForge, "Find");
            var def = find.Invoke(null, new object[] { Get<string>(effect, "SpellGuid") });
            if (def == null) return null;

            int target = Get<int>(def, "Target"), affects = Get<int>(def, "Affects");
            int range = Get<int>(def, "Range"), radius = Get<int>(def, "Radius");
            bool heal = Get<bool>(def, "Heal"), ward = Get<bool>(def, "ZoneWard"), dark = Get<bool>(def, "ZoneDarkness");
            int zoneRounds = Get<int>(def, "ZoneRounds"), effectRounds = Math.Max(1, Get<int>(def, "EffectRounds"));
            // A teleport (3) moves the caster by the mod's own code: no reader for where it would land.
            if (target < 0 || target > 8 || target == 3) return null;
            // A wall is read as a burst as wide as the wall is deep; that shape cannot answer for allies along its length.
            if (target == 7 && affects == 2) return null;
            bool zone = zoneRounds > 0 && (target == 0 || target == 1 || target == 7 || target == 8);

            float times = target == 8 ? ForgedRules.MeteorHits(Get<int>(def, "Strikes"), radius) : 1f;
            if (zone && Get<bool>(def, "ZoneRepeat"))
                times = target == 8 ? times + ForgedRules.ZoneRounds(zoneRounds) : ForgedRules.ZoneRounds(zoneRounds) + 1f;

            // --- a hit: damage (half on a passed save), the rest on a failed one ---
            var hit = new List<GameAction>();
            var levelClass = assembly.GetType("Maiar.MaiarClass");
            var roll = DiceOf(def);
            int element = Get<int>(def, "Damage");
            if (element > 0 && roll != null) hit.Add(ForgedDamage(element, roll, times, target != 4));
            var failed = new List<GameAction>();
            if (Get<bool>(def, "Dispel")) failed.Add(Dispel(Get<int>(def, "DispelCount")));
            int save = Get<int>(def, "Save");
            if (Get<bool>(def, "Kill") && save > 0) failed.Add(new ContextActionKill());
            var effects = new List<GameAction>();
            if (target != 8 || times >= 0.5f)   // a storm's blasts are not sure to find anyone
            {
                if (Get<bool>(def, "Knockdown")) effects.Add(new ContextActionKnockdownTarget());
                foreach (var pair in Conditions)
                    if (Get<bool>(def, pair.Key)) effects.Add(Apply(Buff(pair.Value), effectRounds, false));
            }
            if (Get<bool>(def, "Dominate"))
            {
                int rounds = Get<int>(def, "DominateRounds");
                var dominate = Apply(Buff("c0f4e1c24c9cd334ca988ed1bd9d201f"), Mathf.Clamp(rounds > 0 ? rounds : effectRounds + 5, 3, 30), false);
                failed.Add(When(new Condition[] { new ForgedDominates() }, new GameAction[] { dominate }, effects.ToArray()));
            }
            else failed.AddRange(effects);
            failed.RemoveAll(a => a == null);
            if (failed.Count > 0)
            {
                if (save > 0) hit.Add(new ContextActionConditionalSaved { Succeed = List(), Failed = List(failed.ToArray()) });
                else hit.AddRange(failed);
            }

            // --- who takes it ---
            var root = new List<GameAction>();
            if (hit.Count > 0)
            {
                if (affects == 0) root.Add(When(new Condition[] { new ContextConditionIsEnemy() }, hit.ToArray(), null));
                else if (affects == 1) { if (!heal) root.Add(When(new Condition[] { new ContextConditionIsEnemy { Not = true }, NotCaster() }, hit.ToArray(), null)); }
                else if (heal) root.Add(When(new Condition[] { new ContextConditionIsEnemy() }, hit.ToArray(), null));
                else root.Add(When(new Condition[] { NotCaster() }, hit.ToArray(), null));
            }
            if (heal && roll != null)
            {
                var mend = new ContextActionHealTarget { Value = new ForgedDice { Roll = roll, Times = Math.Max(1f, times) } };
                var who = new List<Condition> { new ContextConditionIsEnemy { Not = true } };
                if (affects == 0) who.Add(new ContextConditionIsCaster());        // SpellForge.HealSelf: the caster alone
                else if (target != 0 && target != 1) who.Add(NotCaster());
                if (affects != 0 || target == 0 || target == 1) root.Add(When(who.ToArray(), new GameAction[] { mend }, null));
            }
            if (zone && (ward || dark))
            {
                var mine = new List<GameAction>();
                if (ward) mine.Add(Apply(Static<BlueprintBuff>(forge, "_wardBuff"), zoneRounds, false));
                if (dark) mine.Add(Apply(Static<BlueprintBuff>(forge, "_veilBuff"), zoneRounds, false));
                mine.RemoveAll(a => a == null);
                if (mine.Count > 0) root.Add(When(new Condition[] { new ContextConditionIsEnemy { Not = true } }, mine.ToArray(), null));
                var theirs = dark ? Apply(Static<BlueprintBuff>(forge, "_darkBuff"), zoneRounds, false) : null;
                if (theirs != null) root.Add(When(new Condition[] { new ContextConditionIsEnemy() }, new GameAction[] { theirs }, null));
            }
            string self = Get<string>(def, "SelfBuff");
            if (!string.IsNullOrEmpty(self))
            {
                var shape = Apply(Buff(self), 10 * Math.Max(1, Get<int>(def, "SelfMinutes")), true);
                if (shape != null) root.Add(shape);
            }
            var summon = Summon(def);
            if (summon != null) root.Add(summon);
            if (root.Count == 0) return null;

            // --- the shape it is delivered in ---
            var components = new List<BlueprintComponent>
            {
                new AbilityEffectRunAction { SavingThrowType = (SavingThrowType)Mathf.Clamp(save, 0, 3), Actions = List(root.ToArray()) }
            };
            var spec = new Spec { OwnSpellResistance = Get<bool>(def, "SpellResist") && target != 4 };
            var reached = affects == 0 && !heal && !(zone && (ward || dark)) ? TargetType.Enemy
                        : affects == 1 && !(zone && dark) ? TargetType.Ally : TargetType.Any;
            switch (target)
            {
                case 0:
                case 1:
                case 7:
                case 8:
                {
                    var around = new AbilityTargetsAround();
                    // The wall's certain part is what stands within its depth of the aimed point.
                    Set(around, "m_Radius", (target == 7 ? 5 : Math.Max(1, radius)).Feet());
                    Set(around, "m_TargetType", reached);
                    Set(around, "m_Condition", new ConditionsChecker { Conditions = new Condition[0] });
                    components.Add(around);
                    break;
                }
                case 2:
                case 6:
                {
                    var flight = new AbilityDeliverProjectile
                    {
                        Type = target == 2 ? AbilityProjectileType.Cone : AbilityProjectileType.Line,
                    };
                    var projectile = Resolve<BlueprintProjectile>(LineProjectile);
                    Set(flight, "m_Projectiles", projectile != null
                        ? new[] { projectile.ToReference<BlueprintProjectileReference>() } : new BlueprintProjectileReference[0]);
                    Set(flight, "m_Length", (target == 2 ? radius : range).Feet());
                    Set(flight, "m_LineWidth", Math.Max(5, radius).Feet());
                    components.Add(flight);
                    if (target == 2)
                    {
                        spec.ConeReach = radius.Feet().Meters;
                        spec.ConeHalfAngle = Get<int>(def, "ConeAngle") * 0.5f;
                    }
                    break;
                }
                case 5:
                {
                    var chain = new AbilityDeliverChain
                    {
                        TargetsCount = Mathf.Clamp(Get<int>(def, "Jumps"), 0, 12) + 1,
                        Radius = Math.Max(5, radius).Feet()
                    };
                    Set(chain, "m_TargetType", reached);
                    Set(chain, "m_Condition", new ConditionsChecker { Conditions = new Condition[0] });
                    components.Add(chain);
                    break;
                }
            }
            float delay = Mathf.Max(0f, Get<float>(def, "ImpactDelay"));
            if (delay > 0f) components.Add(new AbilityDeliverDelay { DelaySeconds = delay });
            spec.LastImpact = delay + (target == 5 ? 0.2f * Mathf.Clamp(Get<int>(def, "Jumps"), 0, 12)
                                     : target == 8 ? 0.35f * (Mathf.Clamp(Get<int>(def, "Strikes"), 1, 12) - 1) : 0f);

            var stand = new BlueprintAbility
            {
                name = blueprint.name + "_read", AssetGuid = blueprint.AssetGuid,
                Type = blueprint.Type, Range = blueprint.Range, CustomRange = blueprint.CustomRange,
                CanTargetPoint = blueprint.CanTargetPoint, CanTargetEnemies = blueprint.CanTargetEnemies,
                CanTargetFriends = blueprint.CanTargetFriends, CanTargetSelf = blueprint.CanTargetSelf,
                EffectOnAlly = blueprint.EffectOnAlly, EffectOnEnemy = blueprint.EffectOnEnemy,
                SpellResistance = blueprint.SpellResistance, ActionType = blueprint.ActionType,
                ComponentsArray = components.ToArray()
            };
            foreach (var component in components) component.OwnerBlueprint = stand;
            spec.StandIn = stand;
            return spec;
        }

        /// <summary>SpellForge.Hit's conditions and the stock buffs it applies for them.</summary>
        private static readonly KeyValuePair<string, string>[] Conditions =
        {
            new KeyValuePair<string, string>("Stun", "09d39b38bb7c6014394b6daced9bacd3"),
            new KeyValuePair<string, string>("Frighten", "f08a7239aa961f34c8301518e71d4cdf"),
            new KeyValuePair<string, string>("Shaken", "25ec6cb6ab1845c48a95f9c20b034220"),
            new KeyValuePair<string, string>("Entangle", "3a6c5d8520c3b404883276590b086702"),
            new KeyValuePair<string, string>("Sicken", "4e42460798665fd4cb9173ffa7ada323"),
            new KeyValuePair<string, string>("Sleep", "5e0cd801bac0e95429bb7e4d1bc61a23"),
            new KeyValuePair<string, string>("Confuse", "886c7407dc629dc499b9f1465ff382df"),
            new KeyValuePair<string, string>("Blind", "0ec36e7596a4928489d2049e1e1c76a7"),
            new KeyValuePair<string, string>("Daze", "9934fedff1b14994ea90205d189c8759"),
            new KeyValuePair<string, string>("Nauseate", "956331dba5125ef48afe41875a00ca0e"),
            new KeyValuePair<string, string>("Paralyze", "af1e2d232ebbb334aaf25e2a46a92591"),
            new KeyValuePair<string, string>("Stagger", "df3950af5a783bd4d91ab73eb8fa0fd3"),
        };

        private static Func<UnitEntityData, ForgedRoll> DiceOf(object def)
        {
            int dice = Get<int>(def, "Dice"), perLevel = Get<int>(def, "DicePerLevel"), perMythic = Get<int>(def, "DicePerMythic");
            int sides = Get<int>(def, "DieSides"), level = Get<int>(def, "SpellLevel");
            bool cantrip = Get<bool>(def, "Cantrip");
            if (dice <= 0 && (cantrip || perLevel <= 0 && perMythic <= 0)) return null;
            return caster => ForgedRules.SpellDice(cantrip, dice, perLevel, perMythic, sides, level,
                caster.Descriptor.Progression.CharacterLevel, caster.Descriptor.Progression.MythicLevel, Charisma(caster));
        }

        private static readonly DamageEnergyType[] Elements =
        {
            DamageEnergyType.Fire, DamageEnergyType.Fire, DamageEnergyType.Cold, DamageEnergyType.Electricity, DamageEnergyType.Acid,
            DamageEnergyType.Sonic, DamageEnergyType.NegativeEnergy, DamageEnergyType.Unholy, DamageEnergyType.Holy, DamageEnergyType.Divine
        };

        private static ContextActionDealDamage ForgedDamage(int element, Func<UnitEntityData, ForgedRoll> roll, float times, bool area)
        {
            var damage = Damage(Elements[Mathf.Clamp(element, 0, Elements.Length - 1)], true, roll);
            damage.IsAoE = area;
            ((ForgedDice)damage.Value).Times = times;
            if (element == 10) damage.DamageType.Type = DamageType.Force;
            else if (element == 11) damage.DamageType.Type = DamageType.Direct;
            return damage;
        }

        private static ContextActionDealDamage Damage(DamageEnergyType energy, bool halfIfSaved, Func<UnitEntityData, ForgedRoll> roll) =>
            new ContextActionDealDamage
            {
                DamageType = new DamageTypeDescription
                {
                    Type = DamageType.Energy, Energy = energy,
                    Common = new DamageTypeDescription.CommomData(), Physical = new DamageTypeDescription.PhysicalData()
                },
                Duration = Rounds(0),
                Value = new ForgedDice { Roll = roll },
                HalfIfSaved = halfIfSaved,
                IgnoreCritical = true
            };

        private static GameAction EnemiesOnly(GameAction action) =>
            When(new Condition[] { new ContextConditionIsEnemy() }, new[] { action }, null);

        private static GameAction Dispel(int count)
        {
            var dispel = new ContextActionDispelMagic { OnSuccess = List(), OnFail = List(), ContextBonus = 0 };
            Set(dispel, "m_StopAfterCountRemoved", true);
            Set(dispel, "m_CountToRemove", (ContextValue)(count > 0 ? count : 2));
            Set(dispel, "m_MaxSpellLevel", (ContextValue)10);
            Set(dispel, "m_MaxCasterLevel", (ContextValue)0);
            Set(dispel, "m_CheckType", RuleDispelMagic.CheckType.CasterLevel);
            return dispel;
        }

        private static GameAction Summon(object def)
        {
            string id = Get<string>(def, "SummonUnit");
            var unit = string.IsNullOrEmpty(id) ? null : Resolve<BlueprintUnit>(id);
            if (unit == null) return null;
            int rounds = Get<bool>(def, "SummonUntilCombatEnds") ? 100 : Get<int>(def, "SummonRounds");
            var spawn = new ContextActionSpawnMonster
            {
                AfterSpawn = List(), DurationValue = Rounds(rounds > 0 ? rounds : 10), LevelValue = 0,
                CountValue = new ContextDiceValue { DiceType = DiceType.Zero, DiceCountValue = 0, BonusValue = Mathf.Clamp(Get<int>(def, "SummonCount"), 1, 8) }
            };
            Set(spawn, "m_Blueprint", unit.ToReference<BlueprintUnitReference>());
            return spawn;
        }

        private static GameAction Apply(BlueprintBuff buff, int rounds, bool toCaster)
        {
            if (buff == null) return null;
            var apply = new ContextActionApplyBuff { DurationValue = Rounds(rounds), ToCaster = toCaster, IsFromSpell = true };
            Set(apply, "m_Buff", buff.ToReference<BlueprintBuffReference>());
            return apply;
        }

        private static ContextDurationValue Rounds(int rounds) =>
            new ContextDurationValue { Rate = DurationRate.Rounds, DiceType = DiceType.Zero, DiceCountValue = 0, BonusValue = rounds };

        private const string Construct = "fd389783027d63343b4a5634bd81645f", Undead = "734a29b693e9ec346ba2951b27987e33",
                             Outsider = "9054d3988d491d944ac144e27b6bc318";

        private static Condition OfType(string guid, bool not)
        {
            var type = new ContextConditionHasFact { Not = not };
            Set(type, "m_Fact", Resolve<Kingmaker.Blueprints.Facts.BlueprintUnitFact>(guid)?.ToReference<BlueprintUnitFactReference>());
            return type;
        }

        private static Condition NotCaster() => new ContextConditionIsCaster { Not = true };

        private static Conditional When(Condition[] conditions, GameAction[] then, GameAction[] otherwise) => new Conditional
        {
            ConditionsChecker = new ConditionsChecker { Operation = Operation.And, Conditions = conditions },
            IfTrue = List(then.Where(a => a != null).ToArray()),
            IfFalse = List((otherwise ?? new GameAction[0]).Where(a => a != null).ToArray())
        };

        private static ActionList List(params GameAction[] actions) => new ActionList { Actions = actions };

        private static BlueprintBuff Buff(string guid) => Resolve<BlueprintBuff>(guid);

        private static T Resolve<T>(string guid) where T : SimpleBlueprint
        {
            try { return ResourcesLibrary.TryGetBlueprint(BlueprintGuid.Parse(guid)) as T; }
            catch { return null; }
        }

        private static int Charisma(UnitEntityData caster) => Math.Max(0, caster?.Stats?.Charisma?.Bonus ?? 0);

        private static int MaiarLevel(Type maiar, UnitEntityData caster, int fallback)
        {
            try
            {
                var found = maiar?.GetProperty("Class", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null, null) ??
                            maiar?.GetField("Class", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
                if (found is Kingmaker.Blueprints.Classes.BlueprintCharacterClass kind)
                {
                    int level = caster?.Descriptor?.Progression?.GetClassLevel(kind) ?? 0;
                    if (level > 0) return level;
                }
            }
            catch { }
            return fallback;
        }

        private static T Get<T>(object source, string name)
        {
            var type = source.GetType();
            string key = type.FullName + "." + name;
            if (!Fields.TryGetValue(key, out var field)) Fields[key] = field = AccessTools.Field(type, name);
            if (field == null || field.FieldType != typeof(T)) throw new MissingFieldException(type.FullName, name);
            return (T)field.GetValue(source);
        }

        private static T Static<T>(Type type, string name) where T : class => AccessTools.Field(type, name)?.GetValue(null) as T;

        private static void Set(object target, string name, object value)
        {
            string key = target.GetType().FullName + "." + name;
            if (!Fields.TryGetValue(key, out var field)) Fields[key] = field = AccessTools.Field(target.GetType(), name);
            if (field == null) throw new MissingFieldException(target.GetType().FullName, name);
            field.SetValue(target, value);
        }
    }
}
