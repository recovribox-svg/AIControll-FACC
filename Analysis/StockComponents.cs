// ★ v1.0.3 review6 (Tabletop Tweaks compatibility, author request): Tabletop Tweaks replaces components of the game's own
// blueprints by its own types when it fixes them (its damage reduction rework, Cleave, Allied Spellcaster, the buffs that
// suppress others, extra weapon damage dice). The readers know the game's types, so a buff, spell or feat Tabletop Tweaks
// fixed was read worse than without it: Smite Evil was guessed, Remove Fear suppressed nothing, Inspired Rage lost its
// damage reduction. One place translates: the game's component with the same settings, made once for each component of a
// blueprint and used for reading only (it belongs to no fact and never runs).
//
// Nothing depends on the mod: its types are found by name when a blueprint holds one. A setting the game's type has no field
// for, and that changes what the component does, leaves the component untranslated: it stays "unread".
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Facts;
using Kingmaker.Designers.Mechanics.Buffs;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.ElementsSystem;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Components;
using Kingmaker.UnitLogic.Mechanics.Conditions;

namespace CompanionAI_Pathfinder.Analysis
{
    public static class StockComponents
    {
        private const string TweaksAssembly = "TabletopTweaks-Core";
        private const string CodexAssembly = "CodexLib";

        private sealed class Translation
        {
            internal readonly Type Stock;
            /// <summary>Fills in what has another name; false: the component does something the game's type cannot say.</summary>
            internal readonly Func<BlueprintComponent, BlueprintComponent, bool> Finish;
            internal Translation(Type stock, Func<BlueprintComponent, BlueprintComponent, bool> finish = null) { Stock = stock; Finish = finish; }
        }

        /// <summary>By the replacement type's name. The damage reduction types keep every setting of the game's own.</summary>
        private static readonly Dictionary<string, Translation> Known = new Dictionary<string, Translation>
        {
            ["TTAddDamageResistancePhysical"] = new Translation(typeof(AddDamageResistancePhysical)),
            ["TTAddDamageResistanceEnergy"] = new Translation(typeof(AddDamageResistanceEnergy)),
            ["TTAddDamageResistanceForce"] = new Translation(typeof(AddDamageResistanceForce)),
            ["TTAddDamageResistanceHardness"] = new Translation(typeof(AddDamageResistanceHardness)),
            ["TTProtectionFromEnergy"] = new Translation(typeof(ProtectionFromEnergy)),
            ["TTResistEnergy"] = new Translation(typeof(ResistEnergy)),
            ["TTResistEnergyContext"] = new Translation(typeof(ResistEnergyContext)),
            ["TTWizardAbjurationResistance"] = new Translation(typeof(WizardAbjurationResistance)),
            ["TTWizardEnergyAbsorption"] = new Translation(typeof(WizardEnergyAbsorption)),
            ["SuppressBuffsTTT"] = new Translation(typeof(SuppressBuffs)),
            ["AbilityCustomCleaveTTT"] = new Translation(typeof(AbilityCustomCleave)),
            ["AlliedSpellcasterTTT"] = new Translation(typeof(AlliedSpellcaster)),
            ["AddStatBonusIfHasFactTTT"] = new Translation(typeof(AddStatBonusIfHasFact), (from, to) => Length(from, "m_BlockedFacts") == 0),
            ["AttackBonusAgainstTargetTTT"] = new Translation(typeof(AttackBonusAgainstTarget),
                (from, to) => ((AttackBonusAgainstTarget)to).CheckCaster || ((AttackBonusAgainstTarget)to).CheckCasterFriend),
            ["BuffExtraEffectsRequirements"] = new Translation(typeof(BuffExtraEffects), (from, to) =>
                Copy(from, "CheckedBuff", to, "m_CheckedBuff") && Copy(from, "ExtraEffectBuff", to, "m_ExtraEffectBuff")),
            // ★ v1.0.8 review2: CodexLib's d20 that is rerolled once a round for each kind of roll (Dark Codex's Fortune hexes): for some
            // rolls, which the game's component says with a chance.
            ["ModifyD20Once"] = new Translation(typeof(ModifyD20), (from, to) =>
            {
                if (Field<bool>(from, "OncePerRound")) ((ModifyD20)to).WithChance = true;
                return true;
            }),
            ["AddAdditionalWeaponDamage"] = new Translation(typeof(AdditionalDiceOnAttack), ExtraDice),
            ["AddAdditionalWeaponDamageOnHit"] = new Translation(typeof(AdditionalDiceOnAttack), ExtraDiceOnHit)
        };

        /// <summary>The translation for a type (null: read as it is). Types come from loaded blueprints: a few hundred.</summary>
        private static readonly Dictionary<Type, Translation> ByType = new Dictionary<Type, Translation>();
        private static readonly ConditionalWeakTable<BlueprintComponent, BlueprintComponent> Translated =
            new ConditionalWeakTable<BlueprintComponent, BlueprintComponent>();
        private static readonly ConditionalWeakTable<BlueprintComponent, BlueprintComponent>.CreateValueCallback Make = Create;

        private const BindingFlags Own = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        /// <summary><paramref name="component"/> as the readers know it: itself, or the game's component it stands for.</summary>
        public static BlueprintComponent Of(BlueprintComponent component)
        {
            if (component == null) return null;
            var type = component.GetType();
            if (!ByType.TryGetValue(type, out var translation))
            {
                if (type.Assembly != typeof(BlueprintComponent).Assembly && 
                    type.Assembly.GetName().Name == (type.Name == "ModifyD20Once" ? CodexAssembly : TweaksAssembly))
                    Known.TryGetValue(type.Name, out translation);
                ByType[type] = translation;
            }
            return translation == null ? component : Translated.GetValue(component, Make);
        }

        /// <summary>The first component of a blueprint read as <typeparamref name="T"/>, a translated one included.</summary>
        internal static T Get<T>(BlueprintScriptableObject blueprint) where T : BlueprintComponent
        {
            var components = blueprint?.ComponentsArray;
            if (components == null) return null;
            foreach (var component in components)
                if (Of(component) is T found) return found;
            return null;
        }

        private static readonly BlueprintComponent[] None = new BlueprintComponent[0];

        /// <summary>Every component of a blueprint read as <typeparamref name="T"/>, translated ones included.</summary>
        internal static IEnumerable<T> All<T>(BlueprintScriptableObject blueprint) where T : BlueprintComponent
        {
            foreach (var component in blueprint?.ComponentsArray ?? None)
                if (Of(component) is T found) yield return found;
        }

        /// <summary>A field of a mod's component by name; the default when it has none of that name and type.</summary>
        internal static T Field<T>(BlueprintComponent component, string name)
        {
            var field = component == null ? null : FindField(component.GetType(), name);
            return field != null && field.GetValue(component) is T value ? value : default;
        }

        private static readonly ConditionalWeakTable<GameAction, GameAction> TranslatedActions = new ConditionalWeakTable<GameAction, GameAction>();
        private static readonly ConditionalWeakTable<GameAction, GameAction>.CreateValueCallback MakeAction = CreateAction;

        /// <summary>An action of an effect: Tabletop Tweaks' buff of several ranks (Stunning Barrier, Greater) is the game's
        /// "apply buff" with a rank on top. ★ v1.0.6 review3: Microscopic Content Expansion's armour bond (Iron Tyrant) is the game's
        /// own armour enchantment pool under another name.</summary>
        public static GameAction ActionOf(GameAction action)
        {
            if (action == null || action.GetType().Assembly == typeof(GameAction).Assembly) return action;
            string name = action.GetType().Name;
            return name == "ContextActionApplyBuffRanks" || name == ArmorPool ? TranslatedActions.GetValue(action, MakeAction) : action;
        }

        private const string ArmorPool = "ContextActionArmorEnchantPoolMCE";

        private static GameAction CreateAction(GameAction from)
        {
            try
            {
                GameAction to = from.GetType().Name == ArmorPool ? new ContextActionArmorEnchantPool() : (GameAction)new ContextActionApplyBuff();
                CopyFields(from, to);
                return to;
            }
            catch { return from; }
        }

        private static void CopyFields(object from, object to)
        {
            for (var type = to.GetType(); type != null && type != typeof(object); type = type.BaseType)
                foreach (var field in type.GetFields(Own))
                {
                    if (field.IsInitOnly) continue;
                    var source = FindField(from.GetType(), field.Name);
                    if (source != null && field.FieldType.IsAssignableFrom(source.FieldType)) field.SetValue(to, source.GetValue(from));
                }
        }

        private static BlueprintComponent Create(BlueprintComponent from)
        {
            try
            {
                var translation = ByType[from.GetType()];
                var to = (BlueprintComponent)Activator.CreateInstance(translation.Stock);
                CopyFields(from, to);
                if (translation.Finish == null || translation.Finish(from, to)) return to;
            }
            catch (Exception ex)
            {
                Main.Log($"[Interop] {from.GetType().Name} could not be read as the game's component it replaces: {ex.Message}");
            }
            return from;
        }

        private static FieldInfo FindField(Type type, string name)
        {
            for (; type != null && type != typeof(object); type = type.BaseType)
            {
                var field = type.GetField(name, Own);
                if (field != null) return field;
            }
            return null;
        }

        private static int Length(BlueprintComponent component, string name) => Field<Array>(component, name)?.Length ?? 0;

        private static bool Copy(BlueprintComponent from, string name, BlueprintComponent to, string target)
        {
            var source = FindField(from.GetType(), name);
            var into = FindField(to.GetType(), target);
            if (source == null || into == null || !into.FieldType.IsAssignableFrom(source.FieldType)) return false;
            into.SetValue(to, source.GetValue(from));
            return true;
        }

        private static readonly FieldInfo CasterFact = typeof(ContextConditionCasterHasFact).GetField("m_Fact", Own);
        private static ConditionsChecker NoConditions() => new ConditionsChecker { Conditions = new Condition[0] };

        /// <summary>AddAdditionalWeaponDamage: dice on every hit, for a wielder with all of some facts.</summary>
        private static bool ExtraDice(BlueprintComponent from, BlueprintComponent to)
        {
            var dice = (AdditionalDiceOnAttack)to;
            dice.OnHit = true;
            dice.CheckWeaponCategory = Field<bool>(from, "CheckWeaponCatergoy");   // the mod's own spelling
            dice.InitiatorConditions = NoConditions();
            dice.TargetConditions = NoConditions();
            var facts = Field<BlueprintUnitFactReference[]>(from, "m_Facts");
            if (!Field<bool>(from, "CheckFacts") || facts == null || facts.Length == 0) return true;
            var conditions = new Condition[facts.Length];
            for (int i = 0; i < facts.Length; i++) 
            {
                var has = new ContextConditionCasterHasFact();
                if (CasterFact == null) return false;
                CasterFact.SetValue(has, facts[i]);
                conditions[i] = has;
            }
            dice.InitiatorConditions = new ConditionsChecker { Operation = Operation.And, Conditions = conditions };
            return true;
        }

        /// <summary>AddAdditionalWeaponDamageOnHit: the game's component with one checker, asked for the target.</summary>
        private static bool ExtraDiceOnHit(BlueprintComponent from, BlueprintComponent to)
        {
            if (Field<bool>(from, "OnMiss") || Field<bool>(from, "OnlyNatural20")) return false;
            var dice = (AdditionalDiceOnAttack)to;
            dice.OnHit = true;
            dice.CriticalHit = Field<bool>(from, "OnlyCriticalHit");
            dice.TargetConditions = Field<ConditionsChecker>(from, "Conditions") ?? NoConditions();
            dice.InitiatorConditions = NoConditions();
            return true;
        }
    }
}
