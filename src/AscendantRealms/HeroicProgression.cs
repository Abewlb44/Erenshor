using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace AscendantRealms
{
    // Heroic Evolution owns the profile, combat scaling, unlocks, and transaction rules.
    internal sealed class HeroicProgression
    {
        private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Static | BindingFlags.Instance;
        internal const int ExperiencePerPoint = 2500;
        private readonly MonoBehaviour plugin;
        private readonly Type type;
        private readonly MethodInfo shiftDifficulty;

        private HeroicProgression(MonoBehaviour plugin)
        {
            this.plugin = plugin;
            type = plugin.GetType();
            shiftDifficulty = Find("ExecuteLiveDifficultyShift", typeof(int), typeof(bool))
                ?? Find("ExecuteLiveDifficultyShift", typeof(int));
        }

        private static List<MonoBehaviour> Providers()
        {
            var providers = new List<MonoBehaviour>();
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!assembly.GetName().Name.StartsWith("ErenshorHeroicdifficulty", StringComparison.OrdinalIgnoreCase)) continue;
                Type[] types;
                try { types = assembly.GetTypes(); }
                catch (ReflectionTypeLoadException exception) { types = exception.Types; }
                var main = types.FirstOrDefault(candidate => candidate?.Name == "MainPlugin");
                if (main?.GetProperty("Instance", Members)?.GetValue(null, null) is MonoBehaviour instance
                    && instance != null && instance.isActiveAndEnabled)
                    providers.Add(instance);
            }

            return providers;
        }

        internal static bool HasProvider() => Providers().Count > 0;

        internal static HeroicProgression Connect(out string status)
        {
            var providers = Providers();
            if (providers.Count != 1)
            {
                status = providers.Count == 0 ? HeroicEngine.Status
                    : "More than one Heroic engine is active. Restart with the standalone editions disabled.";
                return null;
            }
            var result = new HeroicProgression(providers[0]);
            if (result.shiftDifficulty == null || result.Find("get_DifficultyScale") == null
                || result.type.GetField("AATable", Members) == null
                || result.type.GetField("CachedMaxUnlockedTier", Members) == null)
            {
                status = "This Heroic Evolution version uses different progression controls.";
                return null;
            }
            status = "";
            return result;
        }

        internal bool Active => plugin != null && plugin.isActiveAndEnabled;
        internal Type Provider => type;
        internal bool Bundled => HeroicEngine.IsBundled(type);
        internal bool Slots => shiftDifficulty.GetParameters().Length == 2;
        internal int Points => Static<int>("HeroicAscensionPoints");
        internal float Experience => Static<float>("CachedCurrentHeroicXP");
        internal int UnlockedTier => Static<int>("CachedMaxUnlockedTier");
        internal int MaximumDifficulty => Slots ? 10 : 5;
        internal int Difficulty => (int)Invoke(Find("get_DifficultyScale"));
        internal bool InTrial => Invoke(Find("IsInActiveTrial")) is bool inTrial && inTrial;
        internal bool ProfileReady(Stats player) => FusionTestSession.IsActive(player)
            && string.Equals(Static<string>("CurrentCharacterName"), player.MyName, StringComparison.OrdinalIgnoreCase);

        internal bool EnsureProfile(Stats player)
        {
            if (!Active || !FusionTestSession.IsActive(player)) return false;
            if (!ProfileReady(player)) Invoke(Find("EnsureCorrectProfileLoaded"));
            return ProfileReady(player);
        }

        internal bool CanChangeTier(Stats player, int tier) => Active && ProfileReady(player)
            && !GameData.Zoning && !InTrial && tier >= 0 && tier <= MaximumDifficulty && tier != Difficulty;

        internal bool ChangeTier(Stats player, int tier)
        {
            if (!CanChangeTier(player, tier)) return false;
            var enemies = UnityEngine.Object.FindObjectsOfType<NPC>()
                .Where(npc => !npc.SimPlayer)
                .Select(npc => npc.GetComponent<Stats>())
                .Where(stats => stats != null && stats.CurrentHP > 0 && stats.CurrentMaxHP > 0)
                .Select(stats => (Stats: stats, Hp: stats.CurrentHP, MaxHp: stats.CurrentMaxHP,
                    Mana: stats.CurrentMana, MaxMana: stats.GetCurrentMaxMana())).ToArray();
            Invoke(shiftDifficulty, Slots ? new object[] { tier, false } : new object[] { tier });
            foreach (var enemy in enemies)
            {
                var stats = enemy.Stats;
                if (stats == null) continue;
                if (stats.CurrentMaxHP != enemy.MaxHp)
                    stats.CurrentHP = Mathf.Clamp((int)Math.Round((double)enemy.Hp * stats.CurrentMaxHP / enemy.MaxHp), 1, stats.CurrentMaxHP);
                int mana = stats.GetCurrentMaxMana();
                if (enemy.MaxMana > 0 && mana != enemy.MaxMana)
                    stats.CurrentMana = Mathf.Clamp((int)Math.Round((double)enemy.Mana * mana / enemy.MaxMana), 0, mana);
            }
            return Difficulty == tier;
        }

        internal IEnumerable<string> Companions()
        {
            if (Slots && Invoke(Find("GetCompanionSimNPCs")) is IDictionary companions)
                foreach (string name in companions.Keys) yield return name;
        }

        internal bool CanPrepareTrial(Stats player, out string message) => TrialAction(player, "CanAcceptTrial", out message);
        internal bool PrepareTrial(Stats player, out string message) => TrialAction(player, "TryArmNextTier", out message);

        private bool TrialAction(Stats player, string action, out string message)
        {
            message = "";
            if (!Slots || !ProfileReady(player)) return false;
            string owner = action == "CanAcceptTrial" ? "TrialSelectWindow" : "TrialGate";
            var method = type.Assembly.GetType("ErenshorHeroicdifficulty.Trials." + owner)?.GetMethod(action, Members);
            object[] arguments = { null };
            bool result = Invoke(method, arguments) is bool success && success;
            message = arguments[0] as string ?? "";
            return result;
        }

        internal IEnumerable<Ability> Abilities(Stats player, bool activated, string companion = null)
        {
            string classKey = companion != null
                ? (string)Invoke(Find("GetLoadedCompanionSimClassName", typeof(string)), companion)
                : Slots
                ? (string)Invoke(Find("GetClassKey", typeof(Class)), player.CharacterClass)
                : (string)Invoke(Find("GetLocalPlayerClassName"));
            var states = companion == null ? null : Static<object>("SimAAStates") as IDictionary;
            object state = states?[companion];
            object ranks = companion == null ? null : activated
                ? Invoke(Find("FindActivatedOwned", typeof(string)), companion)
                : state == null ? new Dictionary<string, int>() : Read<Dictionary<string, int>>(state, "PurchasedRanks");
            string kind = activated ? "ActivatedAA" : "AA";
            string eligibility = companion != null && !activated ? "IsSimClassEligibleForAA" : "IsClassEligibleFor" + kind;
            if (!(Static<object>(activated ? "ActivatedAATable" : "AATable") is IEnumerable table)) yield break;
            foreach (var entry in table)
            {
                if (entry == null) continue;
                var definition = entry.GetType();
                if (!(Invoke(Find(eligibility, definition, typeof(string)), entry, classKey) is bool eligible) || !eligible) continue;
                string rankMethod = activated ? "GetActivatedAARank" : "GetAARank";
                var getRank = Find(rankMethod, definition);
                var buy = Find(activated ? "TryPurchaseActivatedAARank" : "TryPurchaseAARank", definition);
                var prerequisite = activated
                    ? Find("ArePrerequisitesMetForActivatedAA", definition, typeof(int))
                    : Find("ArePrerequisitesMetForAA", definition);
                if (getRank == null || buy == null || prerequisite == null) continue;
                int rank = companion == null ? (int)Invoke(getRank, entry)
                    : ranks == null ? 0 : (int)(Invoke(Find(rankMethod, definition, ranks.GetType()), entry, ranks) ?? 0);
                var costs = Read<int[]>(entry, "CostPerRank");
                var tiers = Read<int[]>(entry, "TierRequiredPerRank");
                if (costs == null || tiers == null || costs.Length != tiers.Length || rank < 0 || rank > costs.Length) continue;
                bool complete = rank == costs.Length;
                bool qualified = complete || (companion == null
                    ? (bool)(activated ? Invoke(prerequisite, entry, rank) : Invoke(prerequisite, entry))
                    : !activated && Invoke(Find("ArePrerequisitesMetForSimRanks", definition, typeof(Dictionary<string, int>)),
                        entry, ranks) is bool met && met);
                int[] prerequisiteRanks = Read<int[]>(entry, "PrerequisiteRankPerRank");
                string name = Read<string>(entry, "Name");
                string description = Read<string>(entry, "Description")?.Replace("%%", "%");
                if (name == HeroicCombatCaps.Aegis && Slots)
                    description = $"Adds {HeroicCombatCaps.AegisResistancePerRank} raw points per rank to each resistance. " +
                        "AAs, gear and Atlas bonuses share the same diminishing returns starting at 50 effective resistance.";
                if (name == HeroicCombatCaps.CrystalAttunement && Slots)
                {
                    if (companion != null) continue;
                    description = $"Earn {HeroicCombatCaps.MasteryExperiencePerRank}% more spell mastery XP per rank " +
                        $"from qualifying spell uses, up to {HeroicCombatCaps.MasteryExperiencePerRank * HeroicCombatCaps.CrystalMaxRank}% at rank {HeroicCombatCaps.CrystalMaxRank}.";
                }
                if (companion == null && name == "Critical Mind") description = description?.Replace("damage spells and heals", "damage spells");
                if (companion == null && activated && name == HeroicCombatCaps.SurgeOfMana && WorldrootGameplay.IsDruid(player))
                {
                    int[] strength = Read<int[]>(entry, "BuffStrengthPerRank");
                    int previewRank = Math.Max(1, rank);
                    if (strength != null && strength.Length >= previewRank)
                    {
                        int restore = HeroicCombatCaps.DruidSurgeOfMana(player.GetCurrentMaxMana(), strength[previewRank - 1]);
                        description = $"Restores up to {restore} mana at rank {previewRank} with your current mana pool. The restore scales at reduced strength above 3,000 maximum mana.";
                    }
                }
                yield return new Ability(entry, buy, getRank, name, description,
                    activated ? "Activated" : Read<object>(entry, "Category")?.ToString() ?? "General", rank, costs.Length,
                    complete ? 0 : costs[rank], complete ? 0 : tiers[rank], qualified, Read<string>(entry, "PrerequisiteAA"),
                    !complete && prerequisiteRanks != null && rank < prerequisiteRanks.Length ? prerequisiteRanks[rank] : 0,
                    companion, state == null ? 0 : Read<int>(state, "AscensionPoints"), activated);
            }
        }

        internal bool CanBuy(Stats player, Ability ability) => Active && ability != null && ProfileReady(player)
            && !GameData.InCombat && ability.Rank < ability.MaxRank && ability.Qualified
            && (ability.Companion == null ? Points >= ability.Cost
                : !ability.Activated && ability.CompanionPoints >= ability.Cost) && UnlockedTier >= ability.Tier
            && (ability.Companion == null || Companions().Contains(ability.Companion));

        internal bool Buy(Stats player, Ability ability)
        {
            if (!CanBuy(player, ability)) return false;
            if (ability.Companion != null)
            {
                var current = Abilities(player, false, ability.Companion).FirstOrDefault(entry => ReferenceEquals(entry.Definition, ability.Definition));
                return current?.Rank == ability.Rank && CanBuy(player, current)
                    && Invoke(Find("TryPurchaseSimAARank", typeof(string), ability.Definition.GetType()),
                        ability.Companion, ability.Definition) is bool bought && bought;
            }
            if ((int)Invoke(ability.GetRank, ability.Definition) != ability.Rank) return false;
            Invoke(ability.Purchase, ability.Definition);
            return (int)Invoke(ability.GetRank, ability.Definition) == ability.Rank + 1;
        }

        internal bool Activate(Stats player, Ability ability) => ProfileReady(player) && !GameData.Zoning
            && ability != null && ability.Activated && ability.Companion == null && ability.Rank > 0
            && Invoke(Find("ActivateActivatedAA", typeof(string)), ability.Name) is bool used && used;

        internal bool TakeHotkey(Stats player, Ability ability)
        {
            if (!ProfileReady(player) || ability == null || !ability.Activated || ability.Companion != null || ability.Rank < 1)
                return false;
            var attach = Find("AttachActivatedHotkey", typeof(string));
            if (attach == null) return false;
            Invoke(attach, ability.Name);
            return true;
        }

        private MethodInfo Find(string name, params Type[] parameters) => type.GetMethod(name, Members, null, parameters, null);
        private object Invoke(MethodInfo method, params object[] arguments) =>
            method?.Invoke(method.IsStatic ? null : plugin, arguments);
        private T Static<T>(string name) => type.GetField(name, Members)?.GetValue(null) is T value ? value : default;
        private static T Read<T>(object source, string name)
        {
            var definition = source.GetType();
            return (definition.GetField(name, Members)?.GetValue(source)
                ?? definition.GetProperty(name, Members)?.GetValue(source, null)) is T value ? value : default;
        }

        internal sealed class Ability
        {
            internal readonly object Definition;
            internal readonly MethodInfo Purchase, GetRank;
            internal readonly string Name, Description, Category, Prerequisite, Companion;
            internal readonly int Rank, MaxRank, Cost, Tier, PrerequisiteRank, CompanionPoints;
            internal readonly bool Qualified, Activated;

            internal Ability(object definition, MethodInfo purchase, MethodInfo getRank, string name, string description,
                string category, int rank, int maxRank, int cost, int tier, bool qualified, string prerequisite,
                int prerequisiteRank, string companion, int companionPoints, bool activated)
            {
                Definition = definition;
                Purchase = purchase;
                GetRank = getRank;
                Name = name;
                Description = description;
                Category = category;
                Rank = rank;
                MaxRank = maxRank;
                Cost = cost;
                Tier = tier;
                Qualified = qualified;
                Prerequisite = prerequisite;
                PrerequisiteRank = prerequisiteRank;
                Companion = companion;
                CompanionPoints = companionPoints;
                Activated = activated;
            }
        }
    }
}
