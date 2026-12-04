using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Items.Equipment;
using Kingmaker.UnitLogic.Abilities;

namespace ProfileAudit
{
    /// <summary>
    /// ★ v0.5.80 review2 (Claude's review of PR #134 and the author's decisions, docs/V0580_PLAYTEST_REVIEW.md): the heal
    /// order (spells, abilities, potions, scrolls, wands), the hand-over rules for a downed ally, the walking rules shared by
    /// healing potions, scrolls and wands used on an ally, and evidence that no non-healing potion, scroll or wand takes any
    /// of these rules: every gate reads TacticalEngine.HealsRecipient, which is false for an ability with no heal.
    /// </summary>
    internal static class V0580Review2Check
    {
        internal static List<string> Run(IEnumerable<SimpleBlueprint> blueprints, out int failures)
        {
            var lines = new List<string>();
            int checks = 0, failed = 0;
            void Check(bool valid, string detail)
            {
                checks++;
                if (!valid) failed++;
                lines.Add("V0580-REVIEW2 " + (valid ? "passed: " : "FAILED: ") + detail);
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
            var engine = typeof(TacticalEngine);

            // --- 1. Pure rules ---
            Check(HealSource.Spell < HealSource.Ability && HealSource.Ability < HealSource.Potion &&
                  HealSource.Potion < HealSource.Scroll && HealSource.Scroll < HealSource.Wand &&
                  HealOrderRules.SourceCount == 5 &&
                  HealOrderRules.ChosenSource(new[] { 25f, 0f, 40f, 0f, 0f }) == 0 &&
                  HealOrderRules.ChosenSource(new[] { 10f, 0f, 40f, 0f, 0f }) == 2 &&
                  HealOrderRules.ChosenSource(new[] { 0f, 30f, 40f, 50f, 50f }) == 1 &&
                  HealOrderRules.ChosenSource(new[] { 0f, 0f, 0f, 30f, 40f }) == 3 &&
                  HealOrderRules.ChosenSource(new[] { 0f, 0f, 0f, 0f, 40f }) == 4 &&
                  HealOrderRules.ChosenSource(new[] { 0f, 0f, 0f, 0f, 0f }) == -1,
                  "HealOrderRules: spells, abilities, potions, scrolls, wands; an earlier source at half the best heal or more goes first");

            Check(PotionHandoffRules.KeepLastHealPotionForSelf(1) && !PotionHandoffRules.KeepLastHealPotionForSelf(2) &&
                  !PotionHandoffRules.KeepLastHealPotionForSelf(1, recipientDowned: true),
                  "KeepLastHealPotionForSelf: the last healing potion is kept, except for a downed ally who cannot drink its own");

            float tolerance = 0.8f, share = PotionHandoffRules.BacklineReviveDropShare;
            Check(share > 0f && share < 0.5f &&
                  PotionHandoffRules.AllowApproach(true, true, false, 0, false, false, 0.1f, tolerance) &&
                  !PotionHandoffRules.AllowApproach(true, true, false, 0, true, false, 0.05f, tolerance) &&
                  PotionHandoffRules.AllowApproach(true, true, true, 0, true, false, tolerance * share, tolerance) &&
                  !PotionHandoffRules.AllowApproach(true, true, true, 0, true, false, tolerance * share + 0.01f, tolerance) &&
                  !PotionHandoffRules.AllowApproach(true, true, true, 1, false, false, 0.05f, tolerance) &&
                  !PotionHandoffRules.AllowApproach(true, true, true, 0, false, true, 0.0f, tolerance),
                  "AllowApproach (back line): an exposed revive of a downed ally only at a low drop chance and no attack of opportunity; " +
                  "never an exposed walk to a standing ally, an attack of opportunity or an area");

            // --- 2. Compiled routes ---
            Check(Calls(engine, "Decide", "ApplyHealOrder") &&
                  Calls(engine, "ApplyHealOrder", "ChosenSource") && Calls(engine, "ApplyHealOrder", "HealSourceOf") &&
                  Calls(engine, "ApplyHealOrder", "IsPartyHeal") && Calls(engine, "IsPartyHeal", "HealsRecipient") &&
                  Calls(engine, "HealSourceOf", "ItemRecharges") && Calls(engine, "ItemRecharges", "get_IsSpendCharges") &&
                  Members(engine, "ItemRecharges").Any(m => m.Name == "RestoreChargesOnRest"),
                  "heal order route: Decide orders each recipient's heals by source; used-up items read by the game's charge rules");

            Check(Calls(engine, "IsGuardedHealItemUse", "HealsRecipient") &&
                  Calls(engine, "EvaluateAbility", "IsGuardedHealItemUse") && Calls(engine, "EvaluateAbility", "AllowHealItemApproach") &&
                  Calls(engine, "RepriceRealPaths", "IsGuardedHealItemUse") && Calls(engine, "RepriceRealPaths", "AllowHealItemApproach") &&
                  Calls(engine, "AddMobilityCandidate", "IsGuardedHealItemUse") &&
                  Calls(engine, "AllowHealItemApproach", "AllowApproach"),
                  "heal item walk route: healing potions handed over, healing scrolls and healing wands used on an ally share the hand-over walking rules");

            Check(Calls(engine, "EvaluateAbility", "IsHealingPotionHandoff") && Calls(engine, "IsHealingPotionHandoff", "HealsRecipient") &&
                  Calls(engine, "CountQuickSlotHealingPotions", "IsHealingPotion") && Calls(engine, "IsHealingPotion", "HealsRecipient") &&
                  Calls(engine, "RecipientDrinksOwn", "HealsRecipient") &&
                  Calls(engine, "HealsRecipient", "AppliesTo") && Calls(engine, "HealsRecipient", "IsUndeadOrConstruct"),
                  "healing is read per recipient as the heal value reads it: a Cure potion heals a living companion, an Inflict potion an " +
                  "undead one (AbilityProfile.AppliesTo; an undead recipient needs a branch that says it heals)");

            Check(Calls(engine, "AddWeaponCandidates", "HoldsQuickTeleport") && Calls(engine, "AddAdvanceCandidate", "HoldsQuickTeleport"),
                  "full-attack teleport payoff is read only when the unit holds a swift or free teleport");

            // Author request (4 December 2026): area heals are noted as on their way; Mobility only for a walk that fits.
            Check(Calls(engine, "NotePendingHeal", "AreaHealRecipients") && Calls(engine, "NotePendingHeal", "NotePendingHeals") &&
                  Calls(engine, "AreaHealRecipients", "AreaReaches") && Calls(engine, "AreaHealRecipients", "HealsRecipient") &&
                  Calls(engine, "AreaHealRecipients", "EstimateAbilityHeal") &&
                  Calls(typeof(CombatMemory), "NotePendingHeal", "NotePendingHeals"),
                  "area heals (Channel Positive Energy, Mass Cure) note their expected heal on each hurt ally they reach, as single heals do");
            Check(!ToggleLockRules.MobilityWalkFits(10.9f, 13.5f, 0.5f) && ToggleLockRules.MobilityWalkFits(6.5f, 13.5f, 0.5f) &&
                  ToggleLockRules.MobilityWalkFits(10.9f, 13.5f, 1.5f) && !ToggleLockRules.MobilityWalkFits(float.NaN, 13.5f, 0.5f),
                  "MobilityWalkFits: the real path against the move at Mobility's speed (the Cambion Bard's 10.9 m walk does not fit)");
            Check(Calls(engine, "AddMobilityCandidate", "MobilityWalkFits") && Calls(engine, "MobilityWalkFits", "CanPrepareMeasured") &&
                  Calls(engine, "MobilityWalkFits", "ApproachCommand") &&
                  Members(engine, "MobilityWalkFits").Any(m => m.Name == "MobilityWalkFits" && m.DeclaringType == typeof(ToggleLockRules)),
                  "Mobility route: switched on only when the native path of the walk it protects fits at Mobility's speed");

            // --- 3. Items: healing against non-healing ---
            var healsRecipient = engine.GetMethod("HealsRecipient", all);
            Check(healsRecipient != null, "TacticalEngine.HealsRecipient exists");
            bool Heals(AbilityProfile profile) =>
                healsRecipient != null && (bool)healsRecipient.Invoke(null, new object[] { null, profile, null });
            // Offline there is no unit: a heal behind a condition reads Unknown, an unconditional one Unconditional.
            bool PerRecipient(AbilityProfile profile) =>
                profile.Heals.Count > 0 && profile.Heals.All(h => profile.AppliesTo(h, null, null) == EffectApplies.Unknown);

            var items = blueprints.OfType<BlueprintItemEquipmentUsable>().Where(i => i.Ability != null).ToList();
            var byName = items.ToLookup(i => i.name, StringComparer.Ordinal);
            int readErrors = 0;
            var tally = new SortedDictionary<string, int[]>(StringComparer.Ordinal);   // heal, heal per recipient, no heal
            var profiles = new Dictionary<BlueprintItemEquipmentUsable, AbilityProfile>();
            var unconditional = new SortedSet<string>(StringComparer.Ordinal);   // a heal with no branch: never an undead's heal
            foreach (var item in items)
            {
                AbilityProfile profile;
                try { profile = AbilityProfile.Get(item.Ability); }
                catch { readErrors++; continue; }
                if (profile == null) { readErrors++; continue; }
                profiles[item] = profile;
                string key = item.Type.ToString();
                if (!tally.TryGetValue(key, out var row)) tally[key] = row = new int[3];
                bool heal = Heals(profile);
                if (!heal) row[2]++;
                else
                {
                    row[0]++;
                    if (PerRecipient(profile)) row[1]++;
                    else unconditional.Add(item.name);
                }
                // The gate is the heal list: an item counts as healing exactly when its ability reads a heal.
                if (heal != (profile.Heals.Count > 0)) readErrors++;
            }
            foreach (var pair in tally)
                lines.Add($"V0580-REVIEW2 items {pair.Key}: {pair.Value[0]} heal ({pair.Value[1]} only on a branch the recipient decides), " +
                          $"{pair.Value[2]} do not heal");
            lines.Add("V0580-REVIEW2 items whose heal has no branch (counted as healing the living only, as the heal value reads it): " +
                      (unconditional.Count == 0 ? "none" : string.Join(", ", unconditional)));
            Check(items.Count > 0 && readErrors == 0,
                  $"usable items: {items.Count} read, healing exactly when the ability reads a heal ({readErrors} errors)");

            bool Is(string name, Func<AbilityProfile, bool> test)
            {
                var item = byName[name].FirstOrDefault();
                return item != null && profiles.TryGetValue(item, out var profile) && test(profile);
            }
            string[] cures = { "PotionOfCureLightWounds", "PotionOfCureCriticalWounds", "ScrollOfCureLightWounds", "ScrollOfCureCriticalWounds",
                               "WandOfCureLightWounds", "ScrollOfCureLightWoundsMass" };
            string[] inflicts = { "PotionOfInflictLightWounds", "PotionOfInflictCriticalWounds", "ScrollOfInflictLightWounds", "WandOfInflictLightWounds" };
            foreach (var name in cures)
                Check(Is(name, p => Heals(p) && PerRecipient(p)), name + ": heals, on the living branch the recipient decides (an undead is hurt)");
            foreach (var name in inflicts)
                Check(Is(name, p => Heals(p) && PerRecipient(p)), name + ": its heal is only on the undead branch: no heal of a living recipient");
            Check(Is("PotionOfHeal", Heals) && Is("ScrollOfHeal", Heals) && Is("WandOfHeal3ChargesCL11", Heals),
                  "Heal potion, scroll and wand read as heals");

            string[] notHealing = { "PotionOfBullsStrength", "PotionOfHaste", "PotionOfBarkskin", "PotionOfShieldOfFaith", "PotionOfNeutralizePoison",
                                    "PotionOfDispelMagic", "PotionOfRestorationLesser", "PotionOfRestoration", "PotionOfMagicalVestmentShield",
                                    "ScrollOfFireball", "ScrollOfHaste", "ScrollOfDispelMagic", "ScrollOfDispelMagicGreaterArea", "ScrollOfNeutralizePoison",
                                    "ScrollOfRestoration", "ScrollOfMageShield", "ScrollOfShieldOfFaith",
                                    "WandOfFireball6", "WandOfHaste", "WandOfInvisibility", "WandOfDispelMagic", "WandOfRestorationLesser" };
            var missing = notHealing.Where(n => !byName[n].Any()).ToList();
            var healing = notHealing.Where(n => byName[n].Any() && !Is(n, p => !Heals(p))).ToList();
            Check(missing.Count == 0 && healing.Count == 0,
                  $"{notHealing.Length} named non-healing potions, scrolls and wands take none of the heal rules " +
                  $"(missing: {(missing.Count == 0 ? "none" : string.Join(", ", missing))}; read as healing: {(healing.Count == 0 ? "none" : string.Join(", ", healing))})");

            lines.Add($"V0580-REVIEW2 {checks} checks, {failed} failures");
            failures = failed;
            return lines;
        }
    }
}
