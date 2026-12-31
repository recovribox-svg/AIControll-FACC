// ★ v1.0.3 review5 (author request): every ability, item power and toggle the readers leave unread, guessed or out of the AI's hands
// must have a stated reason. The rules below match a row of this report (verdict | path | name | detail); the first that fits gives
// the reason. A row without one fails the audit, so a new unread effect cannot pass unnoticed. The same table is written as
// docs/UNREAD_ABILITIES.md (--unread-doc <file>).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ProfileAudit
{
    internal static class UnreadReasons
    {
        private sealed class Rule
        {
            public Regex Verdict, Name, Path, Detail;
            public string Reason;
        }

        private static Rule R(string reason, string name = null, string path = null, string verdict = null, string detail = null) => new Rule
        {
            Reason = reason,
            Name = name == null ? null : new Regex("^(" + name + ")$"),
            Path = path == null ? null : new Regex(path),
            Verdict = verdict == null ? null : new Regex(verdict),
            Detail = detail == null ? null : new Regex(detail)
        };

        // Order matters: the first match gives the reason.
        private static readonly Rule[] Rules =
        {
            // ---- the engine decides these elsewhere, or leaves them on purpose ----
            R("Mounting and dismounting: decided by the mount keeper and the mounting candidate (MountKeeper, TacticalEngine.Mounting)",
              "AbilityMount|AbilityDismount|MountTargetAbility|MountTargetSwitch|MountRemove|ActivatableAbilityRide|Switch_Dual_Companions_Ability"),
            R("Shadow spell: the container casts one of its variants, which are the options the AI prices", "Shades|ShadowConjuration|ShadowConjurationGreater|ShadowEvocation|ShadowEvocationGreater"),
            R("Kineticist: priced with the blast it changes (Metakinesis, gather power, blades, quiver: TacticalEngine.InstantToggles and .Kinetic)",
              "Metakinesis.*|GatherPower.*|KineticBlade.*|KineticSharpshooterCreateQuiverAbility"),
            // ★ v1.0.4 choices2: CorrosionBombArea has no valid shape in the game's data (GameInterface/AreaTickGuardPatch).
            R("Does nothing in the game: its only effect is a lasting area the game has no shape for, so nobody is ever inside it", "CorrosionBombAbility"),
            R("Magus mode: chosen with the spell and the attack it joins (TacticalEngine.Magus)", "SpellCombatAbility|SpellStrikeAbility"),
            R("Shifter's Fury: chosen by the shifter code, one weapon at a time (TacticalEngine.Shifter)", "ShifterFury.*"),
            R("Combines aspects the player has picked for the shifter: the player's choice", "ShifterChim.*Acitvatable.*"),
            R("Only the inner part of another ability, which is the one the AI prices", verdict: "^not offered"),
            R("Only the inner part of another ability, which is the one the AI prices", "CrushingBlowAbilityAttack|MasterSlayerAttackAbility|MasterSpyAttackAbility|DestructionDomainGreaterAbility.*"),
            // ★ v1.0.4 (author request): what still stays with the player, one reason each.
            R("An enhancement for rays that no item of the game gives, paid by the ray", "RayAbility"),
            R("Costs an attack every round to parry the next one: worth it only against a few strong attacks, which the AI cannot tell apart from many weak ones",
              "DuelistParry.*Ability"),
            R("Changes the bearer's own defences for the worse (armour class, a vulnerability, criticals that always confirm, damage every round): a trade the player makes",
              "KnightsEmblem(SunsetBelt|EmeraldChainmail)ActivatableAbility|CrimsonBannerToggleAbility|BaphometFireGloves.*|MagicalNullificationAbility|PreciousTreatToggleAbility"),
            R("Whether the companion takes harm meant for an ally, or whom its aura serves: the player's choice for the character, on from the start",
              "DivineGuardian(Bodyguard|InHarmsWay)Ability|MartyrMartyrsMercy.*Choice|GhostRiderGhost.*ToggleAbility"),
            R("Whether an ally accepts a rage or performance that would stop its spells: the AI declines it where it costs more (TacticalEngine.RageAcceptance)",
              "InspiredRageAllyToggleSwitch|InspireFerocityToggleAbility"),
            R("On from the start and only of use: the AI leaves it on",
              "Bloodrager(AbyssalDemonic(Aura|Bulk)|FeyQuickling)Ability|AngelWingsAbility|EnduringBladeChoice|BrazenWhipToggleAbility|FastBombsTwoHandAbility|SorcerousClawsAbility"),
            R("Gives weapon damage another element for good (holy, unholy, elemental): an answer to one kind of enemy the player knows is coming; it also changes the weapon's damage",
              "AngelSwordHolyDamageToggle|DeathOfElementsDeathOfElementsToggleAbility|DragonLevel2ImmunitiesActivatableAbility.*"),
            R("Spell slots for the day, or treatment outside a fight", "OldGrimoireToggleAbility|MasterHealingTechnique.*|HandOfMagusDanToggleAbility|RangedLegerdemainToggleAbility"),
            R("Only lets bombs or rays count as point-blank by shortening their range", "PointBlankShotAbility"),
            R("Turns a summoner's own shape into a beast's while it lasts: the form replaces its weapons and spells", "CallOfTheWildBeastToggleSwitch"),
            R("Works only with a story item's place or performance (DLC 5)", "DLC5_(DirgesingersChoirActivatableAbility|ShadowPlaneBeltLanternToggleAbility)"),
            R("A swarm mythic's own feast and form: they replace the character's whole turn", "Swarm(Feast|Form)Ability"),
            R("Armour property whose use the numbers do not contain (a maneuver defence, stealth, shots turned aside)",
              "ArcaneArmorEnchant(Balanced|Shadow|ShadowGreater)Choice|SacredShieldArmorEnchantArrowDeflectionChoice"),
            R("Metamagic rod whose metamagic changes no number in a cast's value", verdict: "^metamagic rod: not valued"),
            R("A creature's or an encounter's own version of a performance", "NPC_.*|Bandit.*|Aranka_ToggleAbility_.*|.*_Sarkorian", verdict: "a choice of its group"),
            R("A shifter's fiend aspect in its first, empty form: the real one is read", "ShifterAspectFiendFakeAbility.*"),
            R("Permanent skill choice (a mythic Skill Focus): worth nothing in a fight", "SkillFocus.*MythicAbility"),
            R("A mimic's disguise", "Mimic.*"),
            R("Lesser rod for kinetic blasts, without a cast of a spell to couple it to", "MetamagicRodLesserKineticToggleAbility"),
            R("The game hides it: the player cannot switch it either; its parent decides", verdict: "not managed: hidden"),
            R("Only a menu for its variants, without an effect of its own", verdict: "not managed: no buff"),
            R("A familiar: chosen once by the player", "(Cat|Centipede|Chicken|Dog|Duck|Hare|Jerboa|Lizard|Monkey|Rabbit|Rat|Raven|Tarantula|Viper)FamiliarAbility|FaerieDragon_.*"),
            R("A pet that follows for flavour or a passive bonus: chosen once by the player", verdict: "not managed: a familiar|toggle nothing", name: ".*Ability|BloodlineSerpentineSerpentfriendAbilily", detail: "AddFamiliar|as a mode.*AddFamiliar"),
            R("A familiar: chosen once by the player", verdict: "not managed: a familiar"),
            R("It would spend its action every round and end with the next attack or cast of that type", verdict: "spends a .* action every round"),
            R("It starts with the next attack or needs a target click: no command the AI could give for it", verdict: "started by an attack|needs a target"),
            R("It roots the character or switches other buffs off: a cost the readers cannot weigh, so it stays the player's", verdict: "holds the unit in place|suppresses other buffs"),

            // ---- not part of a companion's fights ----
            R("Crusade army ability: used in the crusade battles, which AI Control does not play",
              "EmergencySwapAbility|FWDimensionDoor"),
            R("Crusade army ability: used in the crusade battles, which AI Control does not play",
              "Army.*|Aeon5BaneOfDemonsAbility|Azata[15].*|Angel[34].*|Fighter(GoForTheThroat|PoisonousStrike\\d|Retaliation|BattleRage)Ability|Ritual.*|FWDimensionDoor|Demon2FlamesOfTheAbyssAbility|EmergencySwapAbility|Hepzamirah_ShatteringAbility",
              "BlueprintAbility/|Army|Tactical|Crusade|Kingdom"),
            R("Crusade army ability: used in the crusade battles, which AI Control does not play", detail: "TacticalCombat|ArmyChange|ArmyAlternative|ArmyFullAttack|ArmyCritical"),
            R("Cutscene, trap, test or template blueprint: no character has it",
              ".*[Cc]ut[Ss]?[Cc]ene.*|.*[Tt]est.*|DLC2_NotUse.*|DLC2_Usless.*|FlyTest|SpecialAttack|BuffDefaultSource|KillAndSpawnControllableProjectile|PuluraFall.*|TeleportCitizenAbility|DemonTeleport.*|.*TombTrap|.*Trap|5_DeathAbility.*|LostlarnKeep.*|EpicEnceneration_First|FireballQuickenOctRegQ2|FlameStrikeNoDamage|FakeIcyPrison_DLC2|AnomalyTemplate.*|BlizzardAbyss.*|Storasta_.*|SartayneVillageSummon|MaskTransfromRegularMaskAbility|Lair_.*|RuinsRaid.*|MidnightFane_.*|MageLightBackgrounds"),
            R("A monster's own power. AI Control drives a monster only when the party summons it; the SUMMON-KITS section of the audit lists those kits ability by ability",
              path: "(^|/)(Units/)?(Monsters|NPC)/"),
            R("A boss's, an encounter's or a demon form's special power, made for that one place",
              "DLC[2-6]_.*(Boss|Golemlike|Shifter|Wizard|ColdWizard|Sithhud|WillOWisp|Drahon|SwordTelegraph|KillHeal|DeadRaven).*|AlushynirraDemodand.*|Ssilameshnik.*|BabauAlarmerBark|ClayGolemHaste|GolemForcePush|MaskGolemBoss.*|MaddeningBuzzAbility|NahyndrianDarkness.*|ShadowAreelu.*|UmbralDragon.*|FollowEnemyAbility|BloodyMeatAbility|DemonicFormIBrimorak_Breath|DweomercatDweomerleap|Hokugol.*|ThunderingRageAbility|BpahometPowerfulChargePetrifiedAbility|DemonicFormIINabasu_Gaze|Ecorche.*|Eclipse.*|ProximityTrigger.*|.*ProximityTrigger.*|SilverstepFirstWorld.*"),

            // ---- outside a fight, or nothing a fight can weigh ----
            R("Helps with skills, travel or exploration only: worth nothing in a fight", verdict: "only helps outside a fight"),
            R("Skills, traps, light or looks only: worth nothing in a fight",
              "GloryDomainBaseAbility.*|FindTraps|SecretOfAccomplishment|KnowledgeBlessingMinorAbility|InspireCompetenceToggleAbility|SenseiInspireCompetenceToggleAbility|DayLight|MageLight|KitsuneMageLight|LightOfCreation|SeelahWeddingShinyRingAbility|Alarm|MhakaraccasMaleficManuscriptAbility|PotionOfHumanityAbility|DLC5_ShadowPlaneBeltLantern.*|DLC5_LiquidShadowAbility|PortalStoneSpiderRingActivatableAbility|DarkLore|DarkLoreAoe|SacredStatuetteAbiility|SongOfCourageousDefenderChoseCompanionAbility|ScrollOfDemonicIntimidationAbility"),
            R("Permanent stat books and one-time items: a choice for the player, never spent by the AI",
              "ManualOf.*|TomeOf.*|Atonement|LuckyDicesAbility|RobeOfRunesAbility|HunterRaiseCompanionAbility|SickleOfWickedRitesAbility|DLC5_SithhudShardRemovalAbility"),
            R("Restores spell slots or daily uses: worth something only for the casts after it, which the AI does not plan; the player's to use",
              "ArcanistConsumeSpells.*|DLC5_PearlOfPower.*|.*ItemBondAbility|MagusSpellRecall|EcclesitheurgeBondAbility|MagicBlessingMajorAbility|EldritchFontBottomlessWellAbility|PrismaticRingRestore1ResourceAbility|ScrollOfResourceful.*|DrunkenMasterDrinkAbility1|SecondBreath|JoyOfLife"),
            R("Picks a hex, spirit, bloodline or trick for the day: a build choice of the player's",
              ".*Wandering.*|MixedBloodlineAbility2?|UnswornShaman.*|ShamanNatureSpiritWanderingTrueAbility|DivineHuntersBlessingAbility"),
            R("Opens or changes the enchantments of a weapon or armour the player chose for that bond; the reader cannot see which",
              "(Arcane|Eldritch|Shaman|DivineHunterBond|WeaponBond|Sacred|DivineHunter).*(Switch|On).*|LivingGrimoire.*|SacredWeaponShieldOnAbility|ArtificeBlessingMinorAbility|TestEnchantWeapon"),

            // ---- its worth lies in a later action the AI cannot foresee ----
            R("Changes the caster's or an ally's next spell or attack, which the AI has not chosen yet; next-spell boosters it can couple are priced in TacticalEngine.Boosters",
              "EldritchFont.*|PowerfulChangeAbility|ShareTransmutationAbility|SunderHopeAbility|LeyLineGuardianConduitSurgeAbility|HealingBlessingMinorAbility|ShamanLifeSpiritTrueAbility|SickeningInfusionAbility|SpellblastBomb\\d|OverwhelmingSoulMentalProwessAbility|FeintAbility|RangedFeintAbility|(Eldritch)?PrescientAttackAbility|ImpromptuSneakAttackToggleAbility|SwiftBlowImprovedChargeToggleAbility|SplitTimelineAbility|ActivateMetakinesisEmpower|BloodlineElemental.*Arcana.*|DeadlyMagicToggleAbility"),
            R("A weakness only the party's later spells or attacks of one kind would use (fire, metal, cold, channelled energy, spell resistance)",
              "PeerThrough.*|WitchHexVulnerabilityCurseAbility|ShamanHex(FlameCurse|MetalCurse|BeckoningChill)Ability|UndeadSubdomainBaseAbility.*|Trickster3BlackSpotAbility|CurseOfMagicNegation|ArcaneSpiritAbility"),
            R("Marks one enemy for the owner's own class feature, sneak attack or study; counted as a small mark",
              "HuntersSurpriseAbility|ImminentAttackAbility|StudentOfWarKnow.*|FiendishQuarry.*|AssassinMarkOfDeathAbility"),
            R("Works only on an enemy already in a certain state (afraid, paralysed, dying) or when one dies near: rare enough to leave to the player",
              "MadnessBlessing.*|Repurpose|SomeonesBonesAbility|FungalInfestationAbility|EyesOfTheBodak|MantisZealotMantisSwarmAbility|GloryBlessingMajorAbility|VoicesOfHollowAbility|Banshee"),
            R("Shares damage, feats or a stance among allies by facts the AI cannot compare with their own",
              ".*Tactician.*|DivineGuardianTrothAbility|OracleRevelationLifeLinkAbility|Scapegoat.*|EqualForce|DragonPride|SarenraeLifeSource.*|CommunityBlessingMajorAbility|Azata1SongOfThePeopleAbility|MostTrustedFolloweActivatableAbility"),
            R("Hides or moves the character for something the AI does not plan (stealth, a jump over ground it cannot check)",
              ".*Camouflage.*|.*HideInPlainSight.*|RangerHarpoonAbility|OverrunAbility|TrampleAbility|EkpyrosisAbility|ShadowMonkTeleportAbility|WalkThroughSpace|NaturesExile|ProclaimerZoneOfSanctification.*|EmptyTouchAbility|DimensionalAnchor|ElusiveNature|DLC3_Nahyndri.*|DLC4_Shifter.*"),
            R("Changes the shape of its bearer in a way the form projection does not support (gear, spells or attacks change with it)",
              ".*ChangeShape.*|DedToDragonPolymorphAbility|DragonFormAbillity|TriceratopsStatuetteActivatableAbility|BlizzardServantWhirlwind.*", null),
            R("Its result is random or depends on what the player set up before: no worth can be stated",
              "PrismaticSurge.*|DLC3_ReshapeRealityAbility|ShadowConjurationDoublesMghtyAnkou|ChronoTriggerAbility|ElixirMasterpieceAbility|LocustCloneAbility|RitualCauseFearAbility"),
            R("Devil path power that hands over another mythic path's feature for ten minutes and harms its user: the AI prices the abilities it brings once they are there, not the trade",
              "HellAngelSword.*|HellsDecree.*|HellDemonicRage.*"),
            R("Devil's seal that answers damage taken later, at the cost of its user's health: not priced", "HellsSeal.*"),
            R("Kineticist's defence, kept up and raised by its own rule (TacticalEngine.RankTalents)", "EnvelopingWindsAbility|ShroudO[Ff]Water.*"),
            R("No effect of its own in the game's data (empty, or a marker other rules ask for)",
              "RousingRetortAbility|TricksterIdioticIllusion|WaveofWildMagicAbility|ElementalBastionAbility|ReposeBlessingMajorAbility|PrimaDonnaToggleAbility|DeadlyVibratoToggleAbility|DestructionDomainGreaterToggle.*"),
            R("Its effect is read, but it is aimed only at the caster's own side in the game's data, so the AI would harm allies with it",
              verdict: "on a side it is not aimed at"),
            R("Rises a fallen ally who dies again when it ends: the AI never uses it", verdict: "temporary reanimation"),
            R("Calms or revives by rules outside the AI's: stabilising happens by itself once the healers act, and full resurrections follow the combat resurrection switch",
              "Stabilize|AngelRekindle"),
            R("Rests on a weapon rider the reader does not price (a drain, a bleed, a stronger critical); the AI uses the character's other options",
              "VampiricBlade|BlindVictim|WeaponOfDeathEnchantmentAbility|AirBlessingMinorAbility|SoulOfStoneAbility|SecretOf.*"),
            R("Aeon gaze that changes attacks of opportunity, areas, concentration, maneuvers or other casters' magic: nothing the AI's numbers contain",
              "Aeon.*GazeAbility"),
            R("Performance whose effect strikes at random, grows with the crowd, needs corpses, turns enemies on whoever stands nearest or only makes them flat-footed: not priced",
              "HandlingTheCrowdAbility|StormCallToggleAbility|InciteRageEnemiesToggleAbility(Penta)?|TragedyOfFalseHopeToggleAbility|DirgeBardDanceOfTheDeadToggleAbility"),
            R("Aura that raises casters' level only: a small flat value", "DarkRitesToggleAbility"),
            R("Fighting or element style (a first strike, a feint, another element): left as the player set it",
              "HammerblowToggleAbility|LegSweepToggleAbility|TwoWeaponActivatableAbility|SnowcasterToggleAbility|DeathOfElementsConsumingElementsToggleAbility|GeomancyActivatableAbility"),
        };

        /// <summary>Why a component beside a read effect is left out: by its type.</summary>
        private static readonly (string Reason, string[] Types)[] Components =
        {
            ("bookkeeping of the game, without an effect of its own", new[] { "RecalculateOnOwnerFactUpdated", "RecalculateOnFactsChange", "RemoveBuffIfPartyNotInCombat", "SpecialAnimationState", "FactSinglify", "ApplyClassProgression",
                "BuffParticleEffectPlay", "ContextCalculateAbilityParams", "PropertyCalculatorComponent", "RemoveFeatureOnDetach", "RemoveFeatureOnApply", "CustomImmuneMessageComponent",
                "AddAbilityResources", "BindAbilitiesToClass", "AddFactIfArchetype", "PriorityTarget", "ActivatableAbilitySetSwitch", "AuraFeatureComponent", "BuffExtraEffects", "NegativeLevelComponent",
                "BuffOnEntityCreated", "AddConditionTrigger", "ActivateTrigger", "EqualForce", "AddProficiencies", "AddFeatureOnClassLevel", "Afterbuff" }),
            ("acts when a fight starts or ends, not during it", new[] { "CombatStateTrigger" }),
            ("a condition given or prevented, or a change of side: read by the control and immunity rules, not as a buff part", new[] { "AddCondition", "BuffStatusCondition", "ChangeFaction", "AddConditionImmunity", "Untargetable" }),
            ("part of a change of shape: the form projection prices the shape", new[] { "Polymorph", "PolymorphDamageTransfer" }),
            ("crusade army rule", new[] { "ArmyFullAttackEndTrigger", "ArmyChangeInitiative", "ArmyAlternativeMovement", "ArmyCriticalDamage", "ArmyDamageAfterMovementBonus", "TacticalCombatPercentDamageBonus",
                "TacticalCombatVisibleFeature", "TacticalCombatProvocation", "TacticalCombatRoundTrigger", "BuffIncomingDamageIncrease", "AddStatModifier" }),
            ("skills, movement or armour comfort: no worth in a fight's numbers", new[] { "BuffAllSkillsBonusAbilityValue", "SkillSuccessIfBonus", "TrapPerceptionBonus", "CustomKnowledgeCheck", "ArmorCheckPenaltyIncrease",
                "ArmorSpeedPenaltyRemoval", "EncumbranceSpeedPenaltyRemoval", "AddImmunityFirebrand" }),
            ("a feature switch of the game (a flag its rules ask for): the ones with a price are read by name, the rest are not priced", new[] { "AddMechanicsFeature" }),
            ("changes casts still to come (metamagic, caster level, DC, school, element, burn): priced with the cast where the AI can couple them", new[] { "AutoMetamagic", "AddAbilityUseTrigger", "AddKineticistBurnModifier",
                "IncreaseSpellDescriptorCasterLevel", "AddCasterLevelForAbility", "ReplaceAbilityDC", "ChangeSpellElementalDamage", "IncreaseSpellSchoolDamage", "IncreaseSpellHealing", "SuppressSpellSchool", "DispelCasterLevelCheckBonus",
                "ConcentrationBonus", "SpecificSpellDamageBonus", "WeaponFocus", "IgnoreSpellResistanceForSpells", "IgnoreSpellImmunity", "Counterspell", "IncreaseCastersSavingThrowTypeDC", "DraconicBloodlineArcana", "FreeActionSpell", "ModifySpell",
                "AddKineticistAcceptBurnTrigger", "AddAbilityUseTargetTrigger", "AddKineticistBlade" }),
            ("depends on who attacks, with what, or on an event nobody can foresee (a critical, a maneuver, a kill, an attack of opportunity): left out rather than guessed", new[] { "AddInitiatorAttackWithWeaponTrigger",
                "AddInitiatorAttackRollTrigger", "AddTargetAttackWithWeaponTrigger", "AddTargetAttackRollTrigger", "AddTargetSavingThrowTrigger", "AddInitiatorSavingThrowTrigger", "AddTargetBeforeAttackRollTrigger", "AddIncomingDamageTrigger", "AddOutgoingDamageTrigger",
                "AddEnergyDamageTrigger", "DeathActions", "DamageBonusAgainstFactOwner", "WeaponGroupDamageBonus", "DamageBonusConditional", "CriticalConfirmationBonus", "CriticalConfirmationACBonus", "ManeuverBonus", "ManeuverDefenceBonus", "ManeuverTrigger", "CMBBonus", "CMDBonus",
                "ACBonusAgainstWeaponType", "ACContextBonusAgainstWeaponSubcategory", "ACContextBonusAgainstFactOwner", "ACBonusAgainstSpellsWithDescriptor", "ACBonusUnlessFactMultiple", "SavingThrowBonusUnlessFactMultiple", "ACBonusAgainstBuffOwner",
                "ACBonusAgainstAttackOfOpportunity", "AttackBonusAgainstTarget", "DamageBonusAgainstTarget", "OutflankProvokeAttack", "OutflankDamageBonus", "FlankedAttackBonus", "AttackOfOpportunityDamageBonus", "AttackOfOpportunityAttackBonus",
                "BodyguardACBonus", "InHarmsWay", "UnwillingShield", "SpellResistanceAgainstAlignment", "SpellResistanceAgainstSpellDescriptor", "SpellImmunityToSpellDescriptor", "SpellTurning", "SpecificBuffImmunity", "AreaEffectImmunity", "AreaEffectEnterTrigger",
                "TargetCritAutoconfirm", "InitiatorCritAutoconfirm", "CritAutoconfirmAgainstAlignment", "WeaponTypeCriticalMultiplierIncrease", "WeaponTypeCriticalEdgeIncrease", "AttackTypeCriticalMultiplierIncrease", "ImpromptuSneakAttack", "DevilReflectAbility",
                "PointBlankMaster", "SpecialRiderBuffForHippogriffFlyingAttack" }),
            ("a rarer defence or drawback counted at its other parts' worth only", new[] { "AddDamageResistanceForce", "AddSpellResistance", "AddIncorporealDamageDivisor", "GhostCriticalAndPrecisionImmunity", "AddImmunityToAbilityScoreDamage", "AddDamageResistanceHardness", "AddEnergyVulnerability",
                "TemporaryHitPointsConstitutionBased", "AddEffectRegeneration", "SufferFromHealing", "AddSpellFailureChance", "AddAttackerSpellFailureChance", "BlinkAoEDamageResistance", "IncomingDamageAndHealingModifier", "Blindsense" }),
            ("rolls or numbers changed in a way the reader does not turn into points", new[] { "BuffAbilityRollsBonus", "ModifyD20", "SaveSuccessIfBonus", "AddStatBonusScaled", "AngelSwordAdditionalDamageAndHeal", "AdditionalDiceOnDamage", "ContextRendFeature",
                "AddAdditionalLimbIfHasFact", "AddSecondaryAttacks", "AddCalculatedWeapon", "IncreaseDiceSizeOnAttackCustomProgressions", "DoubleDamageDiceOnAttack", "ReduceAttacksCount", "ChangeIncomingDamageType", "ChangeOutgoingDamageType", "IncreaseResourceAmount" }),
            ("gives a companion, a familiar or a feat: its worth shows only once it is there", new[] { "AddPet", "AddFamiliar", "AddTemporaryFeat" }),
        };

        private static readonly Regex Unhandled = new Regex("^(GUESSED|nothing|toggle nothing|toggle not managed|toggle GUESSED|not offered|metamagic rod: not valued)");
        private static readonly Regex Partial = new Regex("^(toggle )?valued:");

        public static List<string> Run(string report, string document, out int failures)
        {
            failures = 0;
            var lines = new List<string>();
            var byReason = new Dictionary<string, List<string>>();
            var order = new List<string>();
            var missing = new List<string>();
            var componentReason = new Dictionary<string, string>();
            foreach (var (reason, types) in Components)
                foreach (var type in types)
                    if (!componentReason.ContainsKey(type)) componentReason[type] = reason;
            var unreadTypes = new SortedDictionary<string, int>(StringComparer.Ordinal);
            int unhandled = 0, partial = 0;
            foreach (var line in report.Split('\n'))
            {
                var parts = line.TrimEnd('\r').Split(new[] { " | " }, StringSplitOptions.None);
                if (parts.Length < 3 || !parts[1].EndsWith(".jbp", StringComparison.Ordinal)) continue;
                string verdict = parts[0], path = parts[1], name = parts[2].Trim(), detail = parts.Length > 3 ? string.Join(" | ", parts.Skip(3)) : "";
                var unread = Regex.Matches(detail, @"unread: ([^;|]*)").Cast<Match>().SelectMany(m => m.Groups[1].Value.Split(','))
                                  .Select(t => t.Replace("(caster's)", "").Trim()).Where(t => t.Length > 0).ToList();
                if (Unhandled.IsMatch(verdict))
                {
                    unhandled++;
                    var rule = Rules.FirstOrDefault(r => (r.Verdict == null || r.Verdict.IsMatch(verdict)) && (r.Name == null || r.Name.IsMatch(name)) &&
                                                         (r.Path == null || r.Path.IsMatch(path)) && (r.Detail == null || r.Detail.IsMatch(detail)));
                    if (rule == null) { missing.Add($"{name} ({verdict})"); continue; }
                    if (!byReason.TryGetValue(rule.Reason, out var list)) { byReason[rule.Reason] = list = new List<string>(); order.Add(rule.Reason); }
                    if (!list.Contains(name)) list.Add(name);
                }
                else if (Partial.IsMatch(verdict) && unread.Count > 0)
                {
                    partial++;
                    foreach (var type in unread)
                    {
                        unreadTypes.TryGetValue(type, out int n);
                        unreadTypes[type] = n + 1;
                    }
                }
            }
            var missingTypes = unreadTypes.Keys.Where(t => !componentReason.ContainsKey(t)).ToList();
            void Check(bool ok, string what, ref int failed)
            {
                if (!ok) failed++;
                lines.Add($"UNREAD-REASONS {(ok ? "OK" : "FAILED")}: {what}");
            }
            Check(missing.Count == 0, $"{unhandled} abilities and toggles the AI leaves unread, guessed or to the player, each with a stated reason" +
                                      (missing.Count > 0 ? $"; {missing.Count} without: {string.Join(", ", missing.Take(60))}" : $" ({byReason.Count} reasons)"), ref failures);
            Check(missingTypes.Count == 0, $"{partial} more are read with a part left out; each of the {unreadTypes.Count} component types left out has a stated reason" +
                                           (missingTypes.Count > 0 ? "; without: " + string.Join(", ", missingTypes) : ""), ref failures);
            lines.Insert(0, $"UNREAD-REASONS: 2 checks, {failures} failures");
            if (document != null)
            {
                using (var w = new StreamWriter(document, false, new System.Text.UTF8Encoding(false)))
                {
                    w.WriteLine("# Abilities AI Control does not read, and why");
                    w.WriteLine();
                    w.WriteLine("Generated by ProfileAudit (`--unread-doc`, rules in `tools/ProfileAudit/UnreadReasons.cs`) from the game's blueprints. Do not edit by hand.");
                    w.WriteLine("The audit fails when an ability or toggle is left unread, guessed or to the player without a reason here.");
                    w.WriteLine();
                    w.WriteLine($"## Left unread, guessed or to the player ({unhandled})");
                    foreach (var reason in order.OrderByDescending(r => byReason[r].Count))
                    {
                        w.WriteLine();
                        w.WriteLine($"### {reason} ({byReason[reason].Count})");
                        w.WriteLine();
                        w.WriteLine(string.Join(", ", byReason[reason].OrderBy(n => n, StringComparer.Ordinal)));
                    }
                    w.WriteLine();
                    w.WriteLine($"## Read, with a part left out ({partial})");
                    w.WriteLine();
                    w.WriteLine("The rest of each effect is priced. These parts are not:");
                    foreach (var (reason, types) in Components)
                    {
                        var used = types.Where(unreadTypes.ContainsKey).OrderBy(t => t, StringComparer.Ordinal).ToList();
                        if (used.Count == 0) continue;
                        w.WriteLine();
                        w.WriteLine($"- **{reason}:** {string.Join(", ", used.Select(t => $"`{t}` ({unreadTypes[t]})"))}");
                    }
                }
            }
            return lines;
        }
    }
}
