using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Facts;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Buffs.Blueprints;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.5.80 (author request, docs/SPELL_DANCE_FLASH_STEP_PLAN.md): the Stormwalker's Flash Step and the Spell Dancer's
    /// Spell Dance - the readings on the game data, the native rules the engine relies on (a change in a game update fails
    /// here), the compiled routes and the pure values.
    /// </summary>
    internal static class DanceFlashCheck
    {
        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int failed = 0;
            void Check(bool valid, string detail)
            {
                if (!valid) failed++;
                lines.Add("DANCE-FLASH " + (valid ? "passed: " : "FAILED: ") + detail);
            }

            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            IEnumerable<MemberInfo> Members(Type owner, string method)
            {
                if (owner == null) yield break;
                string tag = "<" + method + ">";
                foreach (var m in owner.GetMethods(all).Where(m => m.Name == method || m.Name.Contains(tag)))
                    foreach (var r in SaveBoostCheck.ReferencedMembers(m)) yield return r;
                foreach (var nested in owner.GetNestedTypes(all))
                {
                    if (nested.Name.StartsWith(tag, StringComparison.Ordinal))
                    {
                        foreach (var m in nested.GetMethods(all))
                            foreach (var r in SaveBoostCheck.ReferencedMembers(m)) yield return r;
                    }
                    else if (nested.Name.StartsWith("<>c", StringComparison.Ordinal))
                    {
                        foreach (var m in nested.GetMethods(all).Where(m => m.Name.Contains(tag)))
                            foreach (var r in SaveBoostCheck.ReferencedMembers(m)) yield return r;
                    }
                }
            }
            bool Calls(Type owner, string method, string name) => Members(owner, method).Any(member => member.Name == name);
            bool CallsType(Type owner, string method, Type type) => Members(owner, method).Any(member => member.DeclaringType == type);
            var engine = typeof(TacticalEngine);
            var math = typeof(CombatMath);
            object Prop(AbilityProfile profile, string name) => SummonEffectsCheck.Property(profile, name);

            var abilities = blueprints.OfType<BlueprintAbility>().ToLookup(a => a.name, StringComparer.Ordinal);
            BlueprintAbility Blueprint(string name) => abilities[name].FirstOrDefault();

            // --- Flash Step: native rules ---
            var flashType = typeof(AbilityCustomFlashStep);
            Check(flashType.BaseType == typeof(AbilityCustomDimensionDoor),
                  "native AbilityCustomFlashStep is a Dimension Door delivery (its landing and travellers are the door's)");
            Check(Calls(flashType, "SelectTarget", "get_Memory") && Calls(flashType, "SelectTarget", "get_Enemies") &&
                  Calls(flashType, "SelectTarget", "DistanceTo") && !Calls(flashType, "SelectTarget", "get_IsDead"),
                  "native SelectTarget: the nearest of the caster's remembered enemies, with no death check");
            Check(CallsType(flashType, "Deliver", typeof(AbilityDeliverAttackWithWeapon)) && Calls(flashType, "Deliver", "HasFact") &&
                  Calls(flashType, "Deliver", "get_IsDead"),
                  "native Flash Step delivery: a weapon attack after the teleport, a second with Flash Shot, re-picked after a kill");
            Check(Calls(typeof(AbilityDeliverAttackWithWeapon), "Deliver", "set_IsSingleAttack") &&
                  Calls(typeof(AbilityDeliverAttackWithWeapon), "Deliver", "Start"),
                  "native AbilityDeliverAttackWithWeapon: one single attack, started in place");
            Check(Calls(typeof(Kingmaker.UnitLogic.Commands.Base.UnitCommand), "Start", "IsUnitCloseEnough") &&
                  Calls(typeof(Kingmaker.UnitLogic.Commands.Base.UnitCommand), "Start", "Interrupt"),
                  "native UnitCommand.Start interrupts a command whose target is not already in reach and sight");
            var memory = typeof(Kingmaker.UnitLogic.UnitGroupMemory);
            Check(Calls(memory, "get_Enemies", "get_IsInGame") && Calls(memory, "get_Enemies", "IsEnemy") &&
                  !Calls(memory, "get_Enemies", "get_IsDead"),
                  "native UnitGroupMemory.Enemies keeps every enemy unit still in the game, corpses included");

            // --- Flash Step: readings ---
            var flash = Blueprint("StormwalkerFlashStepAbility");
            var flashProfile = flash == null ? null : AbilityProfile.Get(flash);
            var flashStep = Prop(flashProfile, "FlashStep") as AbilityCustomFlashStep;
            Check(flashStep != null && ReferenceEquals(Prop(flashProfile, "TeleportDelivery"), flashStep) &&
                  Prop(flashProfile, "TeleportStrike") == null && flash.CanTargetPoint,
                  "StormwalkerFlashStepAbility reads as a point teleport with its Flash Step attack");
            Check(flashStep?.FlashShot?.name == "StormwalkerFlashShotFeature",
                  "its second attack needs StormwalkerFlashShotFeature (m_FlashShot)");
            var flashUsers = blueprints.OfType<BlueprintAbility>()
                .Where(a => a.ComponentsArray.Any(c => c?.GetType() == flashType)).Select(a => a.name).OrderBy(n => n, StringComparer.Ordinal).ToList();
            lines.Add("DANCE-FLASH info: abilities with AbilityCustomFlashStep " + flashUsers.Count + ": " + string.Join(", ", flashUsers));

            // --- Flash Step: compiled routes ---
            Check(Calls(engine, "AddTeleportApproach", "FlashStepPart") && Calls(engine, "AddTeleportEscape", "FlashStepPart"),
                  "Flash Step's attack is priced in teleport approaches and escapes, at the walk's spot and again at the landing");
            Check(Calls(engine, "FlashStepAttackValue", "FlashStepTarget") && Calls(engine, "FlashStepTarget", "get_Enemies") &&
                  Calls(engine, "FlashStepAttackValue", "IsUnitCloseEnough") && Calls(engine, "FlashStepAttackValue", "GetApproachRadius") &&
                  Calls(engine, "FlashStepAttackValue", "EstimateWeaponAttack") && Calls(engine, "FlashStepAttackValue", "IsTurnedAlly"),
                  "the attack goes to the enemy the game picks, only in reach and sight, never at a dominated ally");
            Check(Calls(engine, "TeleportGate", "IsActive"), "a Pure Mage never Flash Steps (its attack is a weapon attack)");

            // --- Spell Dance: readings ---
            string[] choiceNames = { "SpellDanceBlur", "SpellDanceHaste", "SpellDanceDimensionDoorCasterOnly", "SpellDanceFreedomOfMovement" };
            List<string> SetOf(BlueprintAbility a) =>
                ((Prop(a == null ? null : AbilityProfile.Get(a), "ConsumesChoices") as IEnumerable<BlueprintBuff>) ?? Enumerable.Empty<BlueprintBuff>())
                .Select(b => b.name).OrderBy(n => n, StringComparer.Ordinal).ToList();
            var expected = new[] { "SpellDanceAbilityBlurBuff", "SpellDanceAbilityDoorBuff", "SpellDanceAbilityFreedomBuff", "SpellDanceAbilityHasteBuff" };
            foreach (var name in choiceNames)
                Check(SetOf(Blueprint(name)).SequenceEqual(expected), name + " ends the dance's four choices (ConsumesChoices)");
            var door = Blueprint("SpellDanceDimensionDoorCasterOnly");
            var doorProfile = door == null ? null : AbilityProfile.Get(door);
            Check(Prop(doorProfile, "TeleportDelivery") is AbilityCustomDimensionDoor && (bool?)Prop(doorProfile, "OnlyEndsChoices") == true,
                  "the dance's Door reads as a teleport that only ends the choices");
            Check((bool?)Prop(AbilityProfile.Get(Blueprint("SpellDanceHaste")), "OnlyEndsChoices") == false &&
                  Prop(AbilityProfile.Get(Blueprint("SpellDanceHaste")), "TeleportDelivery") == null,
                  "Haste keeps its own buff and is no teleport");
            var dance = Blueprint("SpellDanceAbility");
            var danceProfile = dance == null ? null : AbilityProfile.Get(dance);
            var grants = (Prop(danceProfile, "GrantsChoices") as IEnumerable<KeyValuePair<BlueprintUnitFact, BlueprintBuff>>)?.ToList();
            Check(grants != null && grants.Count == 4 && grants.Select(g => g.Value.name).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(expected) &&
                  (Prop(danceProfile, "ChoiceCarrier") as BlueprintBuff)?.name == "SpellDanceMainBuff",
                  "SpellDanceAbility hands out the four choices behind their talents (the main buff's fifth branch names no buff in the data)");
            var users = blueprints.OfType<BlueprintAbility>()
                .Select(a => (name: a.name, profile: AbilityProfile.Get(a)))
                .Where(e => (Prop(e.profile, "ConsumesChoices") as System.Collections.ICollection)?.Count > 0 ||
                            (Prop(e.profile, "GrantsChoices") as System.Collections.ICollection)?.Count > 0)
                .Select(e => e.name).OrderBy(n => n, StringComparer.Ordinal).ToList();
            Check(users.All(n => n.StartsWith("SpellDance", StringComparison.Ordinal)),
                  "only the Spell Dance abilities read as a choice set: " + users.Count + " (" + string.Join(", ", users) + ")");

            // --- Spell Dance: armour against attacks of opportunity ---
            var aooType = typeof(Kingmaker.Designers.Mechanics.Facts.ACBonusAgainstAttackOfOpportunity);
            Check(Members(aooType, "OnEventAboutToTrigger").Any(m => m.Name == "get_IsAttackOfOpportunity"),
                  "native ACBonusAgainstAttackOfOpportunity adds its AC only to an attack of opportunity with a weapon");
            var mainBuff = blueprints.OfType<BlueprintBuff>().FirstOrDefault(b => b.name == "SpellDanceMainBuff");
            Check(mainBuff?.GetComponents<Kingmaker.Designers.Mechanics.Facts.ACBonusAgainstAttackOfOpportunity>().Any(c => !c.NotAttackOfOpportunity) == true,
                  "SpellDanceMainBuff carries AC against attacks of opportunity");
            var carriers = blueprints.OfType<BlueprintScriptableObject>()
                .Count(b => b.ComponentsArray.Any(c => c?.GetType() == aooType));
            lines.Add("DANCE-FLASH info: facts with ACBonusAgainstAttackOfOpportunity (now in the attack-of-opportunity price): " + carriers);
            var endsOnFirst = math.GetMethod("EndsOnFirstOpportunity", all);
            bool EndsFirst(string name)
            {
                var fact = blueprints.OfType<BlueprintScriptableObject>().FirstOrDefault(b => b.name == name);
                return fact != null && endsOnFirst != null && (bool)endsOnFirst.Invoke(null, new object[] { fact });
            }
            Check(EndsFirst("HermitRevelationReclusesStride5Buff") && !EndsFirst("SpellDanceMainBuff") && !EndsFirst("ShifterWoodlandGraceFeature"),
                  "Recluse's Stride's +20 lasts one attack of opportunity (it removes itself); the dance's and Woodland Grace's last");

            // --- Spell Dance: compiled routes ---
            Check(Calls(engine, "Decide", "AddSpellDanceCandidates") && Calls(engine, "Decide", "PriceChoiceSets"),
                  "the decision offers a dance and charges each choice what it gives up of the others");
            Check(Calls(engine, "PriceChoiceSets", "Charge") && Calls(engine, "AddSpellDanceCandidates", "OptionValue") &&
                  Calls(engine, "ChoiceWorthAsGranted", "AppraiseBuff"),
                  "the charge and the dance's worth use SpellDanceRules and the shared buff appraisal");
            Check(Calls(engine, "AddAbilityCandidates", "get_GrantsChoices"), "a dance leaves the guessed buff route");
            Check(Calls(engine, "PriceAttacks", "AttackOfOpportunityArmorBonus") && Calls(engine, "PriceAttacks", "HitAfterArmorBonus") &&
                  Calls(math, "AttackOfOpportunityArmorBonus", "NotAttackOfOpportunity") &&
                  Calls(math, "AttackOfOpportunityArmorBonus", "EndsOnFirstOpportunity"),
                  "attacks of opportunity are priced with the unit's AC against them");

            // --- Pure values ---
            Check(Math.Abs(SpellDanceRules.Charge(new[] { 40f, 30f }, 0, 10f) - 27f) < 1e-3f &&
                  Math.Abs(SpellDanceRules.Charge(new[] { 40f, 30f }, 1, 10f) - 36f) < 1e-3f &&
                  SpellDanceRules.Charge(new[] { 30f }, 0, 10f) == 0f,
                  "Door 40 and Haste 30: the Door pays 27 and wins; a lone choice pays nothing");
            Check(Math.Abs(ValueModel.HitAfterArmorBonus(0.6f, 4) - 0.4f) < 1e-4f && Math.Abs(ValueModel.HitAfterArmorBonus(0.2f, 8) - 0.05f) < 1e-4f,
                  "AC against attacks of opportunity shifts the d20, a natural 20 still hits");
            Check(FlashStepRules.NearestIndex(new[] { 3f, 3f, 1f }) == 2 && FlashStepRules.NearestIndex(new[] { 3f, 3f }) == 0,
                  "Flash Step's pick keeps the native order on a tie");

            failures = failed;
            return lines;
        }
    }
}
