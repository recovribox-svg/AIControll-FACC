// ★ v1.0.3 (player reports 1-14): the readings behind the fixes on the game's own blueprints - re-saves of controls, quarry
// marks, Bane, toggles the game starts without a command, claws, size changes that end a ride - and the compiled routes that
// use them. Actor-free: no Game/Player, unit, context, Rulebook, cast or random roll. Not tactical competence.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionAI_Pathfinder.Analysis;
using CompanionAI_Pathfinder.GameInterface;
using CompanionAI_Pathfinder.Tactics;
using CompanionAI_Pathfinder.Settings;
using HarmonyLib;
using Kingmaker.Blueprints;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;

namespace ProfileAudit
{
    internal static class V103FeedbackCheck
    {
        private const BindingFlags Hidden = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static List<MemberInfo> Body(Type type, string name) => BuffSuppressCheck.BodyWithLambdas(type, name);

        internal static List<string> Run(IEnumerable<SimpleBlueprint> loaded, out int failures)
        {
            int checks = 0, bad = 0;
            var lines = new List<string>();
            void Check(bool ok, string why)
            {
                checks++;
                if (!ok) bad++;
                lines.Add("V103-FEEDBACK " + (ok ? "passed: " : "FAILED: ") + why);
            }
            // Every named case, with the ones that fail listed.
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
                object Hid(string method, params object[] args) => engine.GetMethod(method, Hidden).Invoke(null, args);
                bool Uses(Type type, string method, params string[] names)
                {
                    var body = Body(type, method);
                    return names.All(n => body.Any(m => m.Name == n));
                }

                // 1: controls that re-save.
                bool ReSaves(string buff) => Named<BlueprintBuff>(buff) is BlueprintBuff b && Hid("RoundSaveOf", b) != null;
                bool Takes(string buff) => Named<BlueprintBuff>(buff) is BlueprintBuff b && (bool)Hid("TakesOver", b);
                Each("1: a control's re-save each round is read, and a take-over",
                    ("CommandUndeadIntelligentBuff", ReSaves("CommandUndeadIntelligentBuff") && Takes("CommandUndeadIntelligentBuff")),
                    ("CommandUndeadBuff", !ReSaves("CommandUndeadBuff") && Takes("CommandUndeadBuff")),
                    ("DominatePersonBuff", ReSaves("DominatePersonBuff") && Takes("DominatePersonBuff")),
                    ("HoldPersonBuff", ReSaves("HoldPersonBuff") && !Takes("HoldPersonBuff")),
                    ("HideousLaughterBuff", ReSaves("HideousLaughterBuff")),
                    ("HasteBuff", Named<BlueprintBuff>("HasteBuff") != null && !ReSaves("HasteBuff")));

                // 2: quarry is an own-attack mark.
                bool Mark(string ability) => Named<BlueprintAbility>(ability) is BlueprintAbility a &&
                                             SummonEffectsCheck.Property(AbilityProfile.Get(a), "AttackMark") != null;
                Each("2: the ranger's quarries read as marks for the caster's own attacks", ("QuarryAbility", Mark("QuarryAbility")),
                    ("ImprovedQuarryAbility", Named<BlueprintAbility>("ImprovedQuarryAbility") == null || Mark("ImprovedQuarryAbility")),
                    ("FiendishQuarryAbility", Mark("FiendishQuarryAbility")), ("ImprovedFiendishQuarryAbility", Mark("ImprovedFiendishQuarryAbility")));
                Check(Uses(engine, "OwnAttackMarkWorth", "MarkMoveGain") || Uses(engine, "UnreadMarkMayMove", "MarkMoveGain"),
                    "1/2: moving a mark that is already placed is priced against what it leaves (ControlHoldRules.MarkMoveGain)");

                // 4: Bane's bonus damage.
                bool Damage(string buff) => Named<BlueprintBuff>(buff) is BlueprintBuff b && BuffPartsReader.Read(b).Parts.Any(p => p.Kind == BuffPartKind.Damage);
                var bane = Named<BlueprintActivatableAbility>("InquisitorBaneAbility");
                Check(bane?.Buff != null && Damage(bane.Buff.name), "4: the inquisitor's Bane reads its extra dice as well as the enhancement");

                // 5, 6, 9: toggles the game starts at once.
                string Kind(string toggle, out string why)
                {
                    why = "missing";
                    var bp = Named<BlueprintActivatableAbility>(toggle);
                    if (bp == null) return "missing";
                    var args = new object[] { bp, null };
                    string kind = engine.GetMethod("InstantKindOf", Hidden).Invoke(null, args).ToString();
                    why = args[1] as string;
                    return kind;
                }
                (string, bool) Is(string toggle, string kind) { string got = Kind(toggle, out _); return (toggle + "=" + got, got == kind); }
                Each("5/6/9: toggles started without a command are read by what they are",
                    Is("BloodragerStandartRageActivateableAbility", "Effect"), Is("StandartRageActivateableAbility", "Effect"),
                    Is("DemonRageAbility", "Effect"), Is("DemonClawsAbility", "Effect"), Is("WitchHexNailsAbility", "Effect"),
                    Is("FlamingArrowsQuiverAbility", "Weapon"), Is("DebilitatingInjuryDisorientedAbility", "Injury"),
                    Is("MetakinesisEmpowerAbility", "Metakinesis"));
                Each("6: choices that are the player's stay so", Is("PointBlankShotAbility", "None"), Is("InspiredRageAllyToggleSwitch", "None"));

                // 9: Shifter claws.
                var claws = list.OfType<BlueprintActivatableAbility>().Where(a => a.name.StartsWith("ShifterClawAbility", StringComparison.Ordinal) && a.Buff != null).ToList();
                Check(claws.Count > 0 && claws.All(c => BuffPartsReader.Read(c.Buff).Parts.Any(p => p.Kind == BuffPartKind.NaturalWeapon) || !c.ActivateImmediately),
                    $"9: every Shifter Claws toggle ({claws.Count}) reads as a natural weapon");

                // 10: size.
                var change = typeof(TacticalEngine).Assembly.GetType("CompanionAI_Pathfinder.Tactics.RideSafety").GetMethod("ChangeOf", Hidden);
                bool Resizes(string buff) => Named<BlueprintBuff>(buff) is BlueprintBuff b && change.Invoke(null, new object[] { b }) is object c &&
                    (c.GetType().GetField("Fixed", Hidden).GetValue(c) != null || c.GetType().GetField("Shift", Hidden).GetValue(c) != null ||
                     (bool)c.GetType().GetField("Polymorph", Hidden).GetValue(c));
                Each("10: buffs that change the bearer's size or shape are read (they can throw a rider)",
                    ("EnlargePersonBuff", Resizes("EnlargePersonBuff")), ("ReducePersonBuff", Resizes("ReducePersonBuff")),
                    ("BearsEnduranceBuff", Named<BlueprintBuff>("BearsEnduranceBuff") != null && !Resizes("BearsEnduranceBuff")));

                // 12: teamwork feats on a flank.
                var math = typeof(CombatMath);
                bool Has<T>(string feature) => list.OfType<BlueprintScriptableObject>().Any(f => f.name == feature && f.ComponentsArray.Any(c => c is T));
                Each("12: teamwork feats that act on a flanked target",
                    ("Outflank", Has<OutflankAttackBonus>("Outflank")), ("PreciseStrike", Has<PreciseStrike>("PreciseStrike")),
                    ("MadDogPackTacticsMaster", Has<MadDogPackTactics>("MadDogPackTacticsMaster")),
                    ("ChainmailOfComraderyFeature", Has<OutflankDamageBonus>("ChainmailOfComraderyFeature")));
                Check(Uses(math, "ReadRoutineCore", "TeamFlankOf") && Uses(math, "FlankPartnerGain", "TeamFlankOf") &&
                      Uses(math, "TeamFlankOf", "TeamFactsOf", "get_EngagedBy") && Uses(typeof(TacticalEngine), "FlankPartnerBonus", "FlankPartnerGain"),
                    "12: the attack that makes a flank counts its own and its partner's teamwork bonuses");
                Check(Uses(typeof(CommandDispatcher), "RunMountWalk", "Run") && Uses(typeof(CommandDispatcher), "MountCanAttack", "get_CanAct"),
                    "12: a rider's attack walks the mount (CommandDispatcher.MountedWalks)");

                // Alignment and descriptor bonuses against what the recipient has.
                bool Typed(string buff, BuffPartKind kind, Kingmaker.Enums.ModifierDescriptor descriptor) => Named<BlueprintBuff>(buff) is BlueprintBuff b &&
                    BuffPartsReader.Read(b).Parts.Any(p => p.Kind == kind && p.Descriptor == descriptor);
                Each("the descriptors that decide what a protection adds are read",
                    ("ProtectionFromEvilBuff armour", Typed("ProtectionFromEvilBuff", BuffPartKind.ConditionalAC, Kingmaker.Enums.ModifierDescriptor.Deflection)),
                    ("ProtectionFromEvilBuff saves", Typed("ProtectionFromEvilBuff", BuffPartKind.ConditionalSaves, Kingmaker.Enums.ModifierDescriptor.Resistance)),
                    ("ProtectionFromChaosBuff armour", Typed("ProtectionFromChaosBuff", BuffPartKind.ConditionalAC, Kingmaker.Enums.ModifierDescriptor.Deflection)),
                    ("MindBlankBuff saves", Typed("MindBlankBuff", BuffPartKind.ConditionalSaves, Kingmaker.Enums.ModifierDescriptor.Resistance)),
                    ("UnbreakableHeartBuff saves", Typed("UnbreakableHeartBuff", BuffPartKind.ConditionalSaves, Kingmaker.Enums.ModifierDescriptor.Morale)));
                Check(Uses(engine, "AppraiseParts", "ConditionalGain") && Uses(engine, "ConditionalGain", "Increment", "CoverAgainst") &&
                      Uses(engine, "CoverAgainst", "AlignmentCoversOf") && Uses(engine, "AppraisalFrame", "s_AlignmentCover"),
                    "a bonus against one alignment or effect counts only what it adds to the recipient's own of that descriptor");

                // Review2 (feature brief 1): "Do not heal allies".
                var older = Newtonsoft.Json.JsonConvert.DeserializeObject<CharacterSettings>("{\"CharacterId\":\"a\",\"HealAtHPPercent\":40}");
                Check(!new CharacterSettings().NoAllyHealing && !older.NoAllyHealing && older.HealAtHPPercent == 40 &&
                      Newtonsoft.Json.JsonConvert.DeserializeObject<CharacterSettings>(Newtonsoft.Json.JsonConvert.SerializeObject(new CharacterSettings { NoAllyHealing = true })).NoAllyHealing,
                    "ally healing: the switch is off by default and in older files, and is saved");
                Each("ally healing: every route that heals somebody else asks the switch",
                    ("spells, abilities, items, areas and downed allies", Uses(engine, "ScoreAbility", "MayHeal")),
                    ("targets offered, hand-overs", Uses(engine, "EvaluateAbility", "OnlyWithheldHeal", "get_NoAllyHealing")),
                    ("Breath of Life", Uses(engine, "ScoreLastBreath", "MayHeal") && Uses(engine, "LastBreathReserve", "get_NoAllyHealing")),
                    ("heal order", Uses(engine, "IsPartyHeal", "MayHeal")),
                    ("Pure Mage's urgent touch heal", Uses(engine, "CriticalTouchHeal", "MayHeal")),
                    ("another unit counted as the rescuer", Uses(engine, "PartyCanRevive", "HealsOthers") && Uses(engine, "PartyHasFollowUpHeal", "HealsOthers")));
                var one = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Kingmaker.EntitySystem.Entities.UnitEntityData));
                bool Heals(CharacterSettings row, object recipient) => (bool)Hid("MayHeal", row, one, recipient);
                var withheld = new CharacterSettings { NoAllyHealing = true };
                Check(Heals(withheld, one) && !Heals(withheld, null) && Heals(new CharacterSettings(), null) && Heals(null, null),
                    "ally healing: with the switch on a unit's own healing counts and nobody else's does");

                // Review2 (feature brief 2): the game's AI button.
                var others = new[] { new KeyValuePair<string, string>("lann", "Lann"), new KeyValuePair<string, string>("ember", "Ember") };
                var ai = new ModSettings();
                Check(!AiSwitch.IsOn(ai, "kc", true) && AiSwitch.IsOn(ai, "lann", false) && ai.CharacterSettings.Count == 0,
                    "AI button: it shows the character's setting and creates no row to do so (main character off, companions on by default)");
                AiSwitch.Set(ai, "lann", "Lann", false, false, null, "kc");
                Check(!AiSwitch.IsOn(ai, "lann", false) && AiSwitch.IsOn(ai, "ember", false) && ai.ControlCompanions, "AI button: off is off for that character only");
                AiSwitch.Set(ai, "lann", "Lann", false, true, null, "kc");
                AiSwitch.Set(ai, "kc", "Commander", true, true, null, "kc");
                Check(AiSwitch.IsOn(ai, "lann", false) && AiSwitch.IsOn(ai, "kc", true) && ai.ControlMainCharacter, "AI button: on for the main character switches its control on");
                AiSwitch.Set(ai, "kc", "Commander", true, false, null, "kc");
                Check(!AiSwitch.IsOn(ai, "kc", true) && AiSwitch.IsOn(ai, "ember", false), "AI button: the main character off leaves the companions alone");
                var none = new ModSettings { ControlCompanions = false };
                none.GetOrCreateSettings("kc", "Commander"); none.GetOrCreateSettings("bench", "Wenduag");
                AiSwitch.Set(none, "lann", "Lann", false, true, others, "kc");
                Check(AiSwitch.IsOn(none, "lann", false) && !AiSwitch.IsOn(none, "ember", false) && !AiSwitch.IsOn(none, "bench", false) &&
                      none.PeekSettings("kc").EnableCustomAI && !none.ControlMainCharacter,
                    "AI button: with companion control off, switching one companion on does not hand over the others");
                Check(AiSwitch.Lit(true, false, true) && AiSwitch.Lit(true, false, false) && AiSwitch.Lit(false, true, false) &&
                      !AiSwitch.Lit(false, true, true) && !AiSwitch.Lit(false, false, false),
                    "AI button: lit for AI Control, or in real time for the game's own AI");
                Each("AI button: the game methods it stands on are there",
                    typeof(AiButtonClickPatch).Assembly.GetTypes().Where(t => t.Name.StartsWith("AiButton", StringComparison.Ordinal) && t.IsPublic)
                        .Select(t => (t.Name, t.GetCustomAttributes(typeof(HarmonyPatch), false).Cast<HarmonyPatch>().Single().info is HarmonyMethod target &&
                                              target.declaringType.GetMethod(target.methodName, Hidden, null, Type.EmptyTypes, null) != null)).ToArray());

                // Idle advances.
                Check(Uses(engine, "IdleAdvanceCandidates", "IdleSummonRelief") &&
                      Body(engine, "PreflightMainCandidates").Any(m => m.Name == "PlainMoveRecoveryKey") &&
                      Body(engine, "PreflightMainCandidates").Any(m => m.Name == "get_SeenPathAttackers" || m.Name == "SeenPathAttackers"),
                    "turn-based: an advance refused only for the attacks its walk provokes stays on offer once they are priced");
            }
            catch (Exception ex)
            {
                Check(false, "check threw " + ex);
            }
            lines.Insert(0, $"V103-FEEDBACK: {checks} checks, {bad} failures");
            failures = bad;
            return lines;
        }
    }
}
