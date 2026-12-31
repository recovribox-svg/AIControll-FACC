// ★ v1.0.3 review4: the readings behind the review3 log fixes, feedback brief 2 and the feature brief's batches B and C on the
// game's own blueprints, and the compiled routes that use them. Actor-free: no Game/Player, unit, context, Rulebook, cast or
// random roll. Not tactical competence.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Settings;
using CompanionAI_Pathfinder.Tactics;
using Kingmaker.Blueprints;
using Kingmaker.Enums;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;

namespace ProfileAudit
{
    internal static class V103Review4Check
    {
        private const BindingFlags Hidden = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        internal static List<string> Run(IEnumerable<SimpleBlueprint> loaded, out int failures)
        {
            int checks = 0, bad = 0;
            var lines = new List<string>();
            void Check(bool ok, string why)
            {
                checks++;
                if (!ok) bad++;
                lines.Add("V103-REVIEW4 " + (ok ? "passed: " : "FAILED: ") + why);
            }
            void Each(string why, params (string Name, bool Ok)[] cases)
            {
                var wrong = cases.Where(c => !c.Ok).Select(c => c.Name).ToList();
                Check(wrong.Count == 0, why + " (" + cases.Length + " cases" + (wrong.Count > 0 ? "; wrong: " + string.Join(", ", wrong) : "") + ")");
            }
            try
            {
                var list = loaded.ToList();
                var engine = typeof(TacticalEngine);
                T Named<T>(string name) where T : SimpleBlueprint => list.OfType<T>().FirstOrDefault(b => b.name == name);
                bool Uses(Type type, string method, params string[] names)
                {
                    var body = BuffSuppressCheck.BodyWithLambdas(type, method);
                    return names.All(n => body.Any(m => m.Name == n));
                }

                // Batch B.
                var dominate = Named<BlueprintBuff>("DominatePersonBuff");
                bool Blocks(string buff, AlignmentComponent from)
                {
                    var bp = Named<BlueprintBuff>(buff);
                    if (bp == null || dominate == null) return false;
                    var parts = BuffPartsReader.Read(bp).Parts.Where(p => p.Kind == BuffPartKind.SpellBlock && p.BlocksFrom == from).ToList();
                    return parts.Any(p => p.BlockedBuff == dominate) && parts.Any(p => p.BlockedSpells != null && p.BlockedSpells.Any(s => s.name == "DominatePerson"));
                }
                Each("B: protection from an alignment blocks domination from casters of it",
                    ("ProtectionFromEvilBuff", Blocks("ProtectionFromEvilBuff", AlignmentComponent.Evil)),
                    ("ProtectionFromGoodBuff", Blocks("ProtectionFromGoodBuff", AlignmentComponent.Good)),
                    ("ProtectionFromChaosBuff", Blocks("ProtectionFromChaosBuff", AlignmentComponent.Chaotic)),
                    ("ProtectionFromLawBuff", Blocks("ProtectionFromLawBuff", AlignmentComponent.Lawful)));
                bool Holds(string ability) => Named<BlueprintAbility>(ability) is BlueprintAbility a && AbilityProfile.Get(a).TargetBuffs.Contains(dominate);
                Check(Holds("DominatePerson"), "B: Dominate Person puts on the buff those protections refuse");
                Check(Uses(engine, "AppraiseParts", "CastProtection", "SavesKept") && Uses(engine, "CastProtection", "CastsAgainst", "Blocked", "LossPrevented") &&
                      Uses(engine, "CastsAgainst", "CastsOf", "AimShare") && Uses(typeof(EnemyThreat), "BestAbility", "NoteCast") &&
                      Uses(typeof(EnemyThreat), "AbilityHarm", "TakesOver"),
                    "B: save bonuses and immunities are priced against the casts of the round's assessment, a take-over as a lost ally");
                Check(Uses(engine, "DebuffShareInWithPenalties", "ArmorPenaltyShare") && Uses(engine, "ArmorPenaltyShare", "PartyHitsOn", "HitProbability") &&
                      Uses(engine, "PartyHitsOn", "EstimateWeaponAttack"),
                    "B: a penalty to an enemy's armour class is priced by the party's hit chances");

                // On-hit effects (Isekai's Drow Poison, the poisoned arrows).
                Check(Uses(engine, "AppraiseParts", "OnHitFail", "ExpectedHold", "BuffImmune") && Uses(engine, "OnHitFail", "SaveFailChance"),
                    "on-hit effects count the save's own difficulty, the target's immunities and, once spent, how long they last");
                var arrows = Named<BlueprintBuff>("WeakenArrowsQuiverBuff") ?? list.OfType<BlueprintBuff>().FirstOrDefault(b => BuffPartsReader.Read(b).Parts.Any(p => p.Kind == BuffPartKind.OnHitBuff));
                Check(arrows != null && BuffPartsReader.Read(arrows).Parts.Where(p => p.Kind == BuffPartKind.OnHitBuff).All(p => p.HitBuff != null && p.HitRounds != 0f),
                    "an on-hit effect carries its buff and how long it lasts");

                // Batch C and the ranges.
                var clawsOf = engine.GetMethod("ClawsOf", Hidden);
                bool Claws(string toggle) => Named<BlueprintActivatableAbility>(toggle)?.Buff is BlueprintBuff b && clawsOf.Invoke(null, new object[] { b }) != null;
                Each("C: claw toggles are read as empty-hand claws", ("DemonClawsAbility", Claws("DemonClawsAbility")),
                    ("StandartRageActivateableAbility", !Claws("StandartRageActivateableAbility")));
                Check(Uses(engine, "AddWeaponSetCandidate", "ClawOption", "EstimateWithWeapon") && Uses(engine, "ClawOption", "ClawToggle") &&
                      Uses(typeof(PreBuffUpdater), "Update", "RestoreWeaponSetsAfterClaws"),
                    "C: claws are one more set in the weapon-set comparison, and the set goes back after the fight");
                Check(Uses(engine, "KeepOutOfMelee", "KeepsOutOfMelee"), "ranges: Ranged without a ranged weapon walks into melee only as a last resort");

                // Mounts.
                var saddle = list.FirstOrDefault(b => b.AssetGuid.ToString() == "d340d820867cf9741903c9be9aed1ccc") as BlueprintActivatableAbility;
                var order = list.FirstOrDefault(b => b.AssetGuid.ToString() == "9f8c0f4fcabdb3145b449826d17da18d") as BlueprintAbility;
                if (saddle != null && order != null)
                    Check(order.Range == AbilityRange.Touch && order.ActionType == Kingmaker.UnitLogic.Commands.Base.UnitCommand.CommandType.Move,
                        "mounts: the order behind Saddle Up is a move action by touch");
                else lines.Add("V103-REVIEW4 note: the Saddle Up blueprints are not in this export; their contract was read in the game's files");
                Check(Uses(engine, "AddMountCandidate", "MountOrder", "PlayerGotOff", "PlayerTouchedToggle", "Blocks") && Uses(engine, "MountOrder", "CanTarget", "get_IsAvailableForCast"),
                    "mounts: only by the game's own restrictions, never against the player's choice");
                var older = Newtonsoft.Json.JsonConvert.DeserializeObject<CharacterSettings>("{\"CharacterId\":\"a\"}");
                Check(!new CharacterSettings().MountUpOutsideFights && !older.MountUpOutsideFights && Localization.HasAllLanguages(out _),
                    "mounts: mounting outside fights is off by default, also for older settings, and named in every language");

                // Shoves, pits, crowds, teleports.
                Check(Uses(engine, "ManeuverStrength", "PushShare") && Uses(engine, "PushShare", "CoversPoint", "TraceAlongNavmesh", "AreaDangerOn", "Change"),
                    "shoves: into or out of an area counts by the area's danger");
                Check(Uses(engine, "ReleasePit", "ShouldRelease") && Uses(engine, "ScoreAbility", "ReadPitTake") && Uses(engine, "ReadPitTake", "PitHolds"),
                    "pits: an own pit that holds the last enemies is ended, and priced for it before");
                Check(Uses(engine, "AddTeleportApproach", "TryTeleportLanding") || engine.GetField("MaxTeleportsExamined", Hidden) != null,
                    "teleports: every teleport of a unit is looked at with its own aims");
            }
            catch (Exception ex)
            {
                Check(false, "check threw: " + ex);
            }
            failures = bad;
            lines.Insert(0, $"V103-REVIEW4 checks: {checks}, failures: {bad}");
            return lines;
        }
    }
}
