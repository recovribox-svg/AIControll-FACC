// ★ v0.5.0 roadmap Batch 7B: live active-fact death-trigger reader, incremental terminal-harm valuation,
// and unavoidable-harm encounter-progress fallback (docs/DEATH_TRIGGER_SAFETY_PROPOSAL.md).
// Read-only forecasting only: never invokes DeathActions or ContextActionCastSpell, never rolls, never spends
// resources, never retains entity/context references past a decision, and adds zero movement policies.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Kingmaker;
using Kingmaker.Blueprints;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Components;
using Kingmaker.UnitLogic.Parts;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        private static readonly FieldInfo DeathTriggerField =
            AccessTools.Field(typeof(DeathActions), "m_DeathTrigger");
        private static readonly FieldInfo DeathUnconsciousField =
            AccessTools.Field(typeof(DeathActions), "m_WithUnconsciousLifeState");

        /// <summary>Cached blueprint-only metadata for one direct ContextActionCastSpell inside DeathActions.</summary>
        public sealed class DeathCastSpellMetadata
        {
            public BlueprintAbility Spell;
            public bool CastByTarget;
            public int? FixedOverrideDc;
            public int? FixedOverrideSpellLevel;
            public DeathTriggerRules.PayloadStatus StaticStatus;
            public float AoERadius;
            public DeathTriggerRules.BlastRecipientSide RecipientSide;
            public bool HasAoE;
            public bool HasDispel;
            public string UnknownReason;
        }

        /// <summary>Cached blueprint-only metadata for one DeathActions component on a fact blueprint.</summary>
        public sealed class BlueprintDeathTrigger
        {
            public DeathTriggerRules.TriggerKind Kind;
            public bool CheckResource;
            public BlueprintAbilityResource Resource;
            public bool OnlyOnParty;
            public bool OnlyNaturalDeath;
            public DeathCastSpellMetadata[] CastSpells;
            public bool HasUnknownActions;
            public string UnknownSummary;
        }

        /// <summary>Decision-local quote for one living enemy's currently active death triggers.</summary>
        internal sealed class EnemyDeathQuote
        {
            public float PartyBlastHarm;
            public float PartyDispelRisk;
            public float AlreadyCommittedKill;
            public DeathTriggerRules.PayloadStatus Status;
            public bool HasUnknownActions;
            public int ActiveTriggerCount;
            public int AffectedAllyCount;
            public string Summary;

            public float TotalPartyHarm => PartyBlastHarm + PartyDispelRisk;
        }

        private sealed class DeathTriggerDecision
        {
            internal readonly Dictionary<UnitEntityData, EnemyDeathQuote> EnemyQuotes =
                new Dictionary<UnitEntityData, EnemyDeathQuote>();
            internal int FactReads;
            internal int QuoteReuses;
        }

        private static readonly BlueprintDeathTrigger[] EmptyDeathTriggers = new BlueprintDeathTrigger[0];
        private static readonly Dictionary<BlueprintScriptableObject, BlueprintDeathTrigger[]> BlueprintDeathCache =
            new Dictionary<BlueprintScriptableObject, BlueprintDeathTrigger[]>();
        private static readonly ConditionalWeakTable<TacticalContext, DeathTriggerDecision> DeathDecisions =
            new ConditionalWeakTable<TacticalContext, DeathTriggerDecision>();

        /// <summary>Decision-local active context for DamageValue; cleared in Decide finally and ClearCombatCaches.</summary>
        private static TacticalContext s_DeathCtx;
        /// <summary>Decision-local last death-trigger penalty applied by DamageValue (consumed by weapon/ability builders).</summary>
        private static float s_LastDeathHarm;

        /// <summary>Zero-allocation stack scope binding s_DeathCtx for one Decide evaluation and restoring it on exit.</summary>
        private readonly struct DeathTriggerScope : IDisposable
        {
            private readonly TacticalContext _previous;
            public DeathTriggerScope(TacticalContext ctx)
            {
                _previous = s_DeathCtx;
                s_DeathCtx = ctx;
                s_LastDeathHarm = 0f;
            }
            public void Dispose()
            {
                s_DeathCtx = _previous;
                s_LastDeathHarm = 0f;
            }
        }

        private static DeathTriggerScope EnterDeathTriggerScope(TacticalContext ctx) => new DeathTriggerScope(ctx);

        /// <summary>
        /// Reads and caches static blueprint metadata for all <see cref="DeathActions"/> components on
        /// <paramref name="blueprint"/>. Blueprint metadata only — never assumes a unit's blueprint grants are active.
        /// </summary>
        public static BlueprintDeathTrigger[] ReadBlueprintDeathTriggers(BlueprintScriptableObject blueprint)
        {
            if (blueprint == null) return EmptyDeathTriggers;
            if (BlueprintDeathCache.TryGetValue(blueprint, out var cached)) return cached;

            BlueprintDeathTrigger[] parsed = ParseBlueprintDeathTriggers(blueprint);
            BlueprintDeathCache[blueprint] = parsed;
            return parsed;
        }

        private static BlueprintDeathTrigger[] ParseBlueprintDeathTriggers(BlueprintScriptableObject blueprint)
        {
            var components = blueprint.ComponentsArray;
            if (components == null || components.Length == 0) return EmptyDeathTriggers;

            List<BlueprintDeathTrigger> list = null;
            for (int i = 0; i < components.Length; i++)
            {
                if (!(components[i] is DeathActions da)) continue;

                var kind = ReadTriggerKind(da);
                List<DeathCastSpellMetadata> casts = null;
                List<string> unknownTypes = null;

                var actions = da.Actions?.Actions;
                if (actions != null)
                {
                    for (int j = 0; j < actions.Length; j++)
                    {
                        var act = actions[j];
                        if (act == null) continue;
                        if (act is ContextActionCastSpell cast)
                        {
                            var meta = ParseDeathCastSpell(cast);
                            (casts ?? (casts = new List<DeathCastSpellMetadata>())).Add(meta);
                            if (meta.UnknownReason != null)
                                (unknownTypes ?? (unknownTypes = new List<string>())).Add(meta.UnknownReason);
                        }
                        else if (!IsHarmlessDeathCleanupAction(act))
                        {
                            string name = act.GetType().Name;
                            if (unknownTypes == null) unknownTypes = new List<string>();
                            if (!unknownTypes.Contains(name)) unknownTypes.Add(name);
                        }
                    }
                }

                if (list == null) list = new List<BlueprintDeathTrigger>();
                list.Add(new BlueprintDeathTrigger
                {
                    Kind = kind,
                    CheckResource = da.CheckResource,
                    Resource = da.Resource,
                    OnlyOnParty = da.OnlyOnParty,
                    OnlyNaturalDeath = da.OnlyNaturalDeath,
                    CastSpells = casts != null ? casts.ToArray() : new DeathCastSpellMetadata[0],
                    HasUnknownActions = unknownTypes != null && unknownTypes.Count > 0,
                    UnknownSummary = unknownTypes != null ? string.Join(",", unknownTypes) : null
                });
            }

            return list == null ? EmptyDeathTriggers : list.ToArray();
        }

        private static DeathTriggerRules.TriggerKind ReadTriggerKind(DeathActions da)
        {
            try
            {
                if (DeathTriggerField == null) return DeathTriggerRules.TriggerKind.OnUnitDeath;
                var raw = (DeathActions.DeathTrigger)DeathTriggerField.GetValue(da);
                if (raw == DeathActions.DeathTrigger.OnUnitDeath)
                    return DeathTriggerRules.TriggerKind.OnUnitDeath;
                bool withUnconscious = DeathUnconsciousField != null &&
                                       DeathUnconsciousField.GetValue(da) is bool u && u;
                return withUnconscious
                    ? DeathTriggerRules.TriggerKind.OnUnitLifeStateWithUnconscious
                    : DeathTriggerRules.TriggerKind.OnUnitLifeStateDeathOnly;
            }
            catch
            {
                return DeathTriggerRules.TriggerKind.OnUnitDeath;
            }
        }

        private static DeathCastSpellMetadata ParseDeathCastSpell(ContextActionCastSpell cast)
        {
            var spell = cast.Spell;
            if (spell == null)
            {
                return new DeathCastSpellMetadata
                {
                    StaticStatus = DeathTriggerRules.PayloadStatus.Unknown,
                    UnknownReason = "CastSpell(null)"
                };
            }
            if (cast.OverrideSpellbook ||
                (cast.OverrideDC && (cast.DC == null || !cast.DC.IsValueSimple)) ||
                (cast.OverrideSpellLevel && (cast.SpellLevel == null || !cast.SpellLevel.IsValueSimple)))
            {
                return new DeathCastSpellMetadata
                {
                    Spell = spell,
                    CastByTarget = cast.CastByTarget,
                    StaticStatus = DeathTriggerRules.PayloadStatus.Unknown,
                    UnknownReason = $"CastSpell({spell.name}:dynamic-override)"
                };
            }

            var profile = AbilityProfile.Get(spell);
            bool hasAoE = profile != null && profile.IsAoE && profile.AoERadius > 0.01f;
            var side = MapRecipientSide(profile != null ? profile.AoETargets : TargetType.Enemy);

            bool hasDamage = profile != null && profile.Damage.Count > 0;
            bool hasDispel = profile != null && profile.Dispels;
            bool hasOtherNonDamage = profile != null &&
                (profile.TargetBuffs.Count > 0 || profile.Summons || profile.Maneuvers.Count > 0 ||
                 profile.RemovesBuffs || profile.Damage.OfType<ContextActionKill>().Any());

            DeathTriggerRules.PayloadStatus status;
            string unknownReason = null;
            if (!hasAoE)
            {
                // Self-only or non-AoE casts: do not invent a blast radius; classify non-empty payloads explicitly as Unknown.
                status = (hasDamage || hasDispel || hasOtherNonDamage)
                    ? DeathTriggerRules.PayloadStatus.Unknown
                    : DeathTriggerRules.PayloadStatus.None;
                if (status == DeathTriggerRules.PayloadStatus.Unknown)
                    unknownReason = $"CastSpell({spell.name}:non-AoE)";
            }
            else if (hasDamage && !hasDispel && !hasOtherNonDamage)
            {
                status = DeathTriggerRules.PayloadStatus.DamageOnly;
            }
            else if (hasDamage && (hasDispel || hasOtherNonDamage))
            {
                status = DeathTriggerRules.PayloadStatus.DamageAndNonDamage;
            }
            else if (hasDispel || hasOtherNonDamage)
            {
                status = DeathTriggerRules.PayloadStatus.DamageAndNonDamage;
            }
            else
            {
                status = DeathTriggerRules.PayloadStatus.None;
            }

            return new DeathCastSpellMetadata
            {
                Spell = spell,
                CastByTarget = cast.CastByTarget,
                FixedOverrideDc = cast.OverrideDC ? (int?)cast.DC.Value : null,
                FixedOverrideSpellLevel = cast.OverrideSpellLevel ? (int?)cast.SpellLevel.Value : null,
                StaticStatus = status,
                AoERadius = hasAoE ? profile.AoERadius : 0f,
                RecipientSide = side,
                HasAoE = hasAoE,
                HasDispel = hasDispel,
                UnknownReason = unknownReason
            };
        }

        private static DeathTriggerRules.BlastRecipientSide MapRecipientSide(TargetType targetType)
        {
            switch (targetType)
            {
                case TargetType.Any: return DeathTriggerRules.BlastRecipientSide.Any;
                case TargetType.Ally: return DeathTriggerRules.BlastRecipientSide.AllyOfSource;
                default: return DeathTriggerRules.BlastRecipientSide.EnemyOfSource;
            }
        }

        private static bool IsHarmlessDeathCleanupAction(GameAction action)
        {
            string name = action.GetType().Name;
            return name == "DestroyUnit" ||
                   name == "ContextActionSpawnFx" ||
                   name == "LaunchProjectileFxAction" ||
                   name == "HideWeapons" ||
                   name == "ContextActionRemoveSelf" ||
                   name == "ContextActionRemoveBuff" ||
                   name == "RemoveFact";
        }

        /// <summary>
        /// Lazily reads active death triggers on <paramref name="enemy"/> once per decision, reusing the cached
        /// quote across every weapon, spell, and AoE candidate evaluated in that decision.
        /// </summary>
        internal static EnemyDeathQuote QuoteEnemyDeathTriggers(TacticalContext ctx, UnitEntityData enemy)
        {
            if (ctx == null || enemy == null) return null;
            var decision = DeathDecisions.GetValue(ctx, _ => new DeathTriggerDecision());
            if (decision.EnemyQuotes.TryGetValue(enemy, out var cached))
            {
                decision.QuoteReuses++;
                return cached;
            }

            var quote = EvaluateEnemyDeathQuote(ctx, enemy, decision);
            decision.EnemyQuotes[enemy] = quote;
            return quote;
        }

        private static EnemyDeathQuote EvaluateEnemyDeathQuote(TacticalContext ctx, UnitEntityData enemy, DeathTriggerDecision decision)
        {
            try
            {
                var facts = enemy.Facts?.List;
                if (facts == null || facts.Count == 0) return null;

                bool isPartyOrPet = enemy.IsPlayerFaction;
                bool forceKill = enemy.Descriptor?.State?.ForceKill ?? false;
                var status = DeathTriggerRules.PayloadStatus.None;
                bool hasUnknown = false;
                int activeTriggers = 0;

                // Accumulate expected damage per ally across ALL active death triggers on this enemy so combined
                // multi-blast drop risk (e.g. Risen Follower Var3 Electro + Slashing) is priced accurately.
                Dictionary<UnitEntityData, float> allyDamage = null;
                Dictionary<UnitEntityData, float> allyDispel = null;
                List<string> labels = null;
                List<string> unknownLabels = null;
                List<UnitEntityData> recipients = null;

                for (int i = 0; i < facts.Count; i++)
                {
                    var fact = facts[i];
                    if (fact == null || !fact.Active || fact.IsDisposed || !(fact is IFactContextOwner)) continue;
                    decision.FactReads++;

                    var triggers = ReadBlueprintDeathTriggers(fact.Blueprint);
                    if (triggers.Length == 0) continue;

                    for (int t = 0; t < triggers.Length; t++)
                    {
                        var tr = triggers[t];
                        int resAmount = 0;
                        if (tr.CheckResource && tr.Resource != null)
                        {
                            try { resAmount = enemy.Resources.GetResourceAmount(tr.Resource); } catch { resAmount = 0; }
                        }

                        if (!DeathTriggerRules.ShouldTrigger(
                                tr.Kind,
                                factActive: true,
                                hasFactContextOwner: true,
                                isPartyOrPet: isPartyOrPet,
                                onlyOnParty: tr.OnlyOnParty,
                                checkResource: tr.CheckResource,
                                hasResourceBlueprint: tr.Resource != null,
                                resourceAmount: resAmount,
                                onlyNaturalDeath: tr.OnlyNaturalDeath,
                                forceKill: forceKill,
                                isLethalDeath: true,
                                isUnconsciousOnly: false))
                            continue;

                        activeTriggers++;
                        if (tr.HasUnknownActions)
                        {
                            hasUnknown = true;
                            status = DeathTriggerRules.CombineStatus(status, DeathTriggerRules.PayloadStatus.Unknown);
                            if (tr.UnknownSummary != null)
                                (unknownLabels ?? (unknownLabels = new List<string>())).Add(tr.UnknownSummary);
                        }

                        for (int c = 0; c < tr.CastSpells.Length; c++)
                        {
                            var cast = tr.CastSpells[c];
                            status = DeathTriggerRules.CombineStatus(status, cast.StaticStatus);
                            if (!cast.HasAoE || cast.Spell == null) continue;

                            var sourceCaster = cast.CastByTarget ? enemy : (fact.MaybeContext?.MaybeCaster ?? enemy);
                            if (sourceCaster?.Descriptor == null) continue;

                            var profile = AbilityProfile.Get(cast.Spell);
                            if (profile == null) continue;

                            var synthetic = new AbilityData(cast.Spell, sourceCaster.Descriptor);
                            if (cast.FixedOverrideDc.HasValue) synthetic.OverrideDC = cast.FixedOverrideDc.Value;
                            if (cast.FixedOverrideSpellLevel.HasValue) synthetic.OverrideSpellLevel = cast.FixedOverrideSpellLevel.Value;

                            if (recipients == null) recipients = GatherDeathBlastAllies(ctx);

                            bool hitAny = false;
                            for (int aIdx = 0; aIdx < recipients.Count; aIdx++)
                            {
                                var ally = recipients[aIdx];
                                if (ally == null || ally == enemy) continue;
                                float dist = Vector3.Distance(enemy.Position, ally.Position);
                                if (dist > cast.AoERadius + ally.Corpulence) continue;

                                bool sourceHostile = sourceCaster.IsEnemy(ally);
                                if (!DeathTriggerRules.AffectsPartyAlly(cast.RecipientSide, sourceHostile)) continue;
                                if (!profile.AreaReaches(synthetic, ally)) continue;

                                float rawDmg = CombatMath.EstimateAbilityDamage(synthetic, profile, ally);
                                float eff = rawDmg > 0f ? CombatMath.EffectChance(sourceCaster, ally, synthetic, profile, damage: true) : 0f;
                                float expected = rawDmg * eff;
                                if (expected > 0f)
                                {
                                    hitAny = true;
                                    if (allyDamage == null) allyDamage = new Dictionary<UnitEntityData, float>();
                                    allyDamage.TryGetValue(ally, out float prev);
                                    allyDamage[ally] = prev + expected;
                                }

                                if (cast.HasDispel && ally.HPLeft > 0 && HasDispellableBuff(ally, profile))
                                {
                                    hitAny = true;
                                    bool summon = ally.Get<UnitPartSummonedMonster>() != null;
                                    float risk = DeathTriggerRules.DispelBlastRisk(AllyWorth(ctx, ally), true, summon);
                                    if (risk > 0f)
                                    {
                                        if (allyDispel == null) allyDispel = new Dictionary<UnitEntityData, float>();
                                        allyDispel.TryGetValue(ally, out float prevD);
                                        allyDispel[ally] = prevD + risk;
                                    }
                                }
                            }

                            if (hitAny)
                            {
                                string tag = cast.Spell.name + (cast.HasDispel ? "+dispel[incomplete]" : "");
                                (labels ?? (labels = new List<string>())).Add(tag);
                            }
                        }
                    }
                }

                if (activeTriggers == 0) return null;

                float totalBlastHarm = 0f;
                int affectedCount = 0;
                HashSet<UnitEntityData> counted = null;
                if (allyDamage != null)
                {
                    counted = new HashSet<UnitEntityData>();
                    foreach (var kv in allyDamage)
                    {
                        var ally = kv.Key;
                        bool summon = ally.Get<UnitPartSummonedMonster>() != null;
                        float harm = DeathTriggerRules.AllyBlastHarm(kv.Value, ally.HPLeft, AllyWorth(ctx, ally), summon);
                        if (harm > 0f)
                        {
                            totalBlastHarm += harm;
                            counted.Add(ally);
                        }
                    }
                }

                float totalDispelRisk = 0f;
                if (allyDispel != null)
                {
                    if (counted == null) counted = new HashSet<UnitEntityData>();
                    foreach (var kv in allyDispel)
                    {
                        if (kv.Value > 0f)
                        {
                            totalDispelRisk += kv.Value;
                            counted.Add(kv.Key);
                        }
                    }
                }
                affectedCount = counted?.Count ?? 0;

                if (hasUnknown && unknownLabels != null && unknownLabels.Count > 0)
                {
                    ReportOnce($"deathtrigger-unknown|{CombatMemory.Fight}|{enemy.UniqueId}",
                        () => $"[DeathTrigger] {enemy.CharacterName}: active DeathActions contains unread actions ({string.Join(", ", unknownLabels.Distinct())}); status={status}");
                }

                if (totalBlastHarm <= 0f && totalDispelRisk <= 0f && !hasUnknown)
                    return new EnemyDeathQuote { ActiveTriggerCount = activeTriggers, Status = status };

                float pendingKill = EstimateCommittedAllyKillChance(ctx, enemy);
                string summary = labels != null && labels.Count > 0
                    ? $"{string.Join("+", labels.Distinct())} ({affectedCount} ally/allies, harm {totalBlastHarm + totalDispelRisk:F0}, status={status})"
                    : $"active DeathActions ({status})";

                return new EnemyDeathQuote
                {
                    PartyBlastHarm = totalBlastHarm,
                    PartyDispelRisk = totalDispelRisk,
                    AlreadyCommittedKill = pendingKill,
                    Status = status,
                    HasUnknownActions = hasUnknown,
                    ActiveTriggerCount = activeTriggers,
                    AffectedAllyCount = affectedCount,
                    Summary = summary
                };
            }
            catch (Exception ex)
            {
                Main.Verbose($"[DeathTrigger] quote {enemy?.CharacterName}: {ex.Message}");
                return null;
            }
        }

        private static List<UnitEntityData> GatherDeathBlastAllies(TacticalContext ctx)
        {
            var list = new List<UnitEntityData>(ctx.Allies.Count + 2);
            for (int i = 0; i < ctx.Allies.Count; i++)
            {
                var a = ctx.Allies[i];
                if (a != null && !list.Contains(a)) list.Add(a);
            }
            try
            {
                var party = Game.Instance?.Player?.PartyAndPets;
                if (party != null)
                {
                    for (int i = 0; i < party.Count; i++)
                    {
                        var a = party[i];
                        if (a != null && !a.Descriptor.State.IsDead && a.HPLeft <= 0 && !list.Contains(a))
                            list.Add(a);
                    }
                }
            }
            catch { }
            return list;
        }

        private static bool HasDispellableBuff(UnitEntityData ally, AbilityProfile profile)
        {
            try
            {
                if (profile.DispelActions.Count == 0 || ally.Buffs == null) return false;
                foreach (var buff in ally.Buffs)
                {
                    if (buff == null || !buff.Active) continue;
                    for (int i = 0; i < profile.DispelActions.Count; i++)
                        if (DispelTakes(profile.DispelActions[i], buff))
                            return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Lightweight read-only marginal attribution: estimates kill probability already in-flight from OTHER conscious
        /// allies currently running a UnitAttack targeting <paramref name="enemy"/> (zero world scan, no rolls).
        /// </summary>
        private static float EstimateCommittedAllyKillChance(TacticalContext ctx, UnitEntityData enemy)
        {
            try
            {
                float hp = Math.Max(1f, enemy.HPLeft);
                float survive = 1f;
                for (int i = 0; i < ctx.Allies.Count; i++)
                {
                    var ally = ctx.Allies[i];
                    if (ally == null || ally == ctx.Unit || !ally.Descriptor.State.IsConscious) continue;
                    var raw = ally.Commands?.Raw;
                    if (raw == null) continue;
                    foreach (var cmd in raw)
                    {
                        if (cmd == null || cmd.IsFinished) continue;
                        if (cmd is UnitAttack atk && atk.Target == enemy)
                        {
                            var est = CombatMath.EstimateWeaponAttack(ally, enemy, full: !atk.IsSingleAttack);
                            if (est != null && est.AnyHitChance > 0f && est.ExpectedDamage > 0f)
                            {
                                float k = ValueModel.KillChance(est.AnyHitChance, est.ExpectedDamage / est.AnyHitChance, hp);
                                survive *= 1f - k;
                            }
                            break;
                        }
                    }
                }
                return Mathf.Clamp01(1f - survive);
            }
            catch
            {
                return 0f;
            }
        }

        /// <summary>
        /// Returns incremental terminal-harm penalty for an action with <paramref name="killChance"/> against
        /// <paramref name="enemy"/> in the current decision context; sets <see cref="s_LastDeathHarm"/> and
        /// accumulates onto <c>s_DeathCtx.DeathTriggerHarm</c> when inside ScoreAbility.
        /// </summary>
        private static float ComputeDeathTriggerPenalty(UnitEntityData enemy, float killChance)
        {
            if (!(killChance > 0f) || s_DeathCtx == null || enemy == null) return 0f;
            var quote = QuoteEnemyDeathTriggers(s_DeathCtx, enemy);
            if (quote == null || !(quote.TotalPartyHarm > 0f)) return 0f;

            float penalty = DeathTriggerRules.TerminalHarmPenalty(killChance, quote.AlreadyCommittedKill, quote.TotalPartyHarm);
            if (penalty > 0f)
            {
                s_LastDeathHarm += penalty;
                s_DeathCtx.DeathTriggerHarm += penalty;
            }
            return penalty;
        }

        /// <summary>
        /// Encounter-progress guarantee (docs/DEATH_TRIGGER_SAFETY_PROPOSAL.md §3):
        /// Called ONLY when Decide found no useful action (chosen == null). Picks the affordable offensive candidate
        /// suppressed by death-trigger harm that carries the LOWEST terminal harm (tie-broken by highest pre-death
        /// offensive value), validates any required approach through PreflightMainCandidates, and logs once per fight.
        /// </summary>
        private static Candidate DeathTriggerProgressFallback(TacticalContext ctx, List<Candidate> candidates,
            TurnMemory memory, bool preview)
        {
            if (ctx == null || candidates == null || candidates.Count == 0) return null;

            List<DeathTriggerRules.SuppressedCandidate> suppressed = null;
            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                if (c == null || !c.Offensive || !(c.DeathHarm > 0f) || c.PreDeathValue < MinMainValue) continue;
                bool ok = PureMageAllows(ctx, c) && MagicFusionPolicy.AllowsIssue(ctx.Unit, c) && Affordable(ctx, c) &&
                          !memory.Failed.Contains(c.Key) && !SilentlyFailing(ctx, c) &&
                          !PolicyBlocks(ctx, c) && !PointlessAgainstHelpless(ctx, c, preview) &&
                          !SparesTurnedAlly(ctx, c);
                if (!ok) continue;
                (suppressed ?? (suppressed = new List<DeathTriggerRules.SuppressedCandidate>())).Add(
                    new DeathTriggerRules.SuppressedCandidate
                    {
                        Index = i,
                        PreDeathValue = c.PreDeathValue,
                        DeathHarm = c.DeathHarm,
                        Affordable = true
                    });
            }

            if (suppressed == null || suppressed.Count == 0) return null;

            while (suppressed.Count > 0)
            {
                int pick = DeathTriggerRules.SelectProgressFallback(hasSaferUsefulAction: false, suppressed, MinMainValue);
                if (pick < 0) return null;
                var candidate = candidates[pick];
                suppressed.RemoveAll(s => s.Index == pick);

                if (!preview && RequiresApproachValidation(candidate))
                {
                    var checkedList = PreflightMainCandidates(ctx, new List<Candidate> { candidate }, memory, candidates);
                    if (checkedList == null || checkedList.Count == 0) continue;
                    candidate = checkedList[0];
                }

                if (!preview)
                {
                    var quote = candidate.Target != null ? QuoteEnemyDeathTriggers(ctx, candidate.Target) : null;
                    ReportOnce($"deathtrigger-progress|{CombatMemory.Fight}|{ctx.Unit.UniqueId}|{candidate.Target?.UniqueId}",
                        () => $"[DeathTrigger] {ctx.Unit.CharacterName}: no safer action left; proceeding with least-harmful finish " +
                              $"{candidate.Label} (pre-harm {candidate.PreDeathValue:F1}, blast penalty -{candidate.DeathHarm:F0}" +
                              (quote?.Summary != null ? $"; {quote.Summary}" : "") + ")");
                }
                return candidate;
            }

            return null;
        }

        /// <summary>Bounded diagnostic when an active death trigger actually diverted the chosen action to a safer one.</summary>
        private static void NoteDeathTriggerAvoided(TacticalContext ctx, List<Candidate> candidates, Candidate chosen)
        {
            if (ctx == null || chosen == null || candidates == null) return;
            Candidate bestSuppressed = null;
            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                if (c == null || !(c.DeathHarm > 0f) || c == chosen) continue;
                if (c.PreDeathValue > chosen.Value && (bestSuppressed == null || c.PreDeathValue > bestSuppressed.PreDeathValue))
                    bestSuppressed = c;
            }
            if (bestSuppressed == null) return;
            var quote = bestSuppressed.Target != null ? QuoteEnemyDeathTriggers(ctx, bestSuppressed.Target) : null;
            ReportOnce($"deathtrigger-avoid|{CombatMemory.Fight}|{ctx.Unit.UniqueId}|{bestSuppressed.Target?.UniqueId}",
                () => $"[DeathTrigger] {ctx.Unit.CharacterName}: avoided {bestSuppressed.Label} " +
                      $"(pre-harm {bestSuppressed.PreDeathValue:F1} -> {bestSuppressed.Value:F1}, -{bestSuppressed.DeathHarm:F0}" +
                      (quote?.Summary != null ? $"; {quote.Summary}" : "") + $") in favor of {chosen.Label} ({chosen.Value:F1})");
        }
    }
}
