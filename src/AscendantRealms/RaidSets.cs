using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Raid sets and raid relics. Any tiered armor piece of a raid belongs to that raid's set; two, four and six of them give more
    // and more. Besides those, one raid relic can be worn, and it does one thing of its own. BossBoons passes on the hits, heals
    // and keystones it already watches. What a set or relic deals is a share of a finished hit: it sets off nothing further.
    internal static partial class RaidSets
    {
        internal enum Set { Forest, Moon, Winds, Legion }

        internal sealed class Info
        {
            internal Set Set;
            internal string Scene, Name, Relic, RelicSource;
            internal int RelicGear;
            internal Color Dark, Light;
        }

        internal static readonly Info[] All =
        {
            new Info { Set = Set.Forest, Scene = "PlaneOfFernalla", Name = "First Forest", Relic = "Heart of the First Tree", RelicSource = "Heart of Eldoth Molorai", RelicGear = 13, Dark = Shade(0x3F8A3C), Light = Shade(0xE8F2A0) },
            new Info { Set = Set.Moon, Scene = "PlaneOfSoluna", Name = "Turning Moon", Relic = "Tidebound Hourglass", RelicSource = "Time Stone", RelicGear = 12, Dark = Shade(0x4A5AB8), Light = Shade(0xF0F6FF) },
            new Info { Set = Set.Winds, Scene = "PlaneOfBrax", Name = "Four Winds", Relic = "Prism of Four Winds", RelicSource = "Resonating Crystal", RelicGear = 12, Dark = Shade(0xB83A1E), Light = Shade(0xFFD88A) },
            new Info { Set = Set.Legion, Scene = "PlaneOfVitheo", Name = "Endless Legion", Relic = "Banner of the Last Stand", RelicSource = "Azure Loyalty Medal ", RelicGear = 13, Dark = Shade(0xA8323A), Light = Shade(0xFFE08A) }
        };
        private static Color Shade(int hex) => new Color((hex >> 16 & 255) / 255f, (hex >> 8 & 255) / 255f, (hex & 255) / 255f);
        internal static Info Of(string scene) => Array.Find(All, one => one.Scene == scene);
        internal static Info Of(Set set) => All[(int)set];

        // Shares at Tier 10. A lower tier gives less, down to 55% at Tier 1.
        internal const float ForestTwo = 12f, MoonTwo = 10f, WindsTwo = 6f, LegionTwo = 10f;
        internal const int SeedsToBloom = 5;
        internal const float BloomShare = .18f, BloomShareSix = .25f, BloomHeal = .02f, BloomReach = 7f, BloomHealEvery = 3f;
        internal const int FullMoonLasts = 2;
        internal const float BurnShare = .4f, ChainShare = .3f, ChainReach = 10f, CycleSlow = 1.25f, CycleWard = .05f, CycleWardMost = .25f, CataclysmShare = .7f, CataclysmReach = 8f, CycleEvery = .4f, CalmFor = 3f;
        internal const int ValorNeeded = 10, SoldiersMost = 3;
        internal const float SoldierShare = .35f, SoldierEvery = 1.5f, SoldierStays = 20f, SoldierStaysSix = 30f, LineEvery = 180f;
        internal static float Strength(int tier) => tier <= 0 ? 0f : .5f + .05f * Mathf.Min(10, tier);
        internal static int MoonNeeds(int tier) => tier >= 8 ? 4 : tier >= 4 ? 5 : 6;

        // Relics, by how far they have awakened.
        internal const int Stages = 5;
        internal const float HeartPower = .8f, HeartEvery = 10f, BannerFloor = .3f;
        internal static float HeartHolds(int stage) => .15f + .05f * stage;
        internal static float GlassEvery(int stage) => 165f - 15f * stage;
        internal static float PrismDamage(int stage) => .02f * stage;
        internal static float BannerDamage(int stage) => .05f + .05f * stage;

        // --- What is worn --------------------------------------------------------------------------------------------------------

        private static int wornFrame = -1;
        private static Item[] wornItems = Array.Empty<Item>();
        private static int relicTier;
        private static readonly int[][] tiers = { new int[0], new int[0], new int[0], new int[0] };
        private static Info relic;
        private static int relicStage;
        // For the live test: pieces of each set as if worn, and a relic at a stage.
        internal static int[][] PiecesForTest;
        internal static (Set Set, int Stage)? RelicForTest;

        private static void Refresh()
        {
            if (wornFrame == Time.frameCount) return;
            wornFrame = Time.frameCount;
            var slots = GameData.PlayerStats?.MyInv?.EquipmentSlots;
            // Read again only when something was put on or taken off.
            int count = slots?.Count ?? 0;
            bool same = wornItems.Length == count;
            if (!same) wornItems = new Item[count];
            for (int i = 0; i < count; i++)
            {
                var item = slots[i] == null || slots[i].CosmeticOnly ? null : slots[i].MyItem;
                if (ReferenceEquals(wornItems[i], item)) continue;
                wornItems[i] = item;
                same = false;
            }
            if (!same || dirty) Read();
            dirty = false;
            relicStage = RelicForTest?.Stage ?? (relic == null ? 0 : RaidVault.StageOf(relic.Scene, relicTier));
        }
        private static bool dirty = true;
        private static BossTrophies.Power? trophy;
        internal static BossTrophies.Power? Trophy { get { Refresh(); return trophy; } }

        private static void Read()
        {
            var found = new[] { new List<int>(), new List<int>(), new List<int>(), new List<int>() };
            relic = null;
            trophy = null;
            foreach (var item in wornItems)
            {
                if (item == null) continue;
                if (trophy == null && DungeonLoot.IsTrophy(item, out string scene, out string boss, out _)) { trophy = BossTrophies.PowerOf(scene, boss); continue; }
                if (DungeonLoot.SetPiece(item, out var info, out int tier)) found[(int)info.Set].Add(tier);
                else if (relic == null && DungeonLoot.IsRaidRelic(item, out info, out tier)) { relic = info; relicTier = tier; }
            }
            for (int i = 0; i < tiers.Length; i++) tiers[i] = PiecesForTest != null ? PiecesForTest[i] : found[i].OrderByDescending(tier => tier).ToArray();
            ReadMarks();
            if (RelicForTest.HasValue) relic = Of(RelicForTest.Value.Set);
        }

        internal static int Pieces(Set set) { Refresh(); return tiers[(int)set].Length; }
        // The tier a bonus works at: the weakest of the pieces it needs. 0 without enough of them.
        internal static int TierOf(Set set, int need) { Refresh(); var worn = tiers[(int)set]; return worn.Length < need ? 0 : worn[need - 1]; }
        private static float Power(Set set, int need) => Strength(TierOf(set, need));
        private static bool Wearing(Set set, out int stage) { Refresh(); stage = relicStage; return relic != null && relic.Set == set; }
        private static bool Watching { get { Refresh(); return relic != null || anyMark || tiers[0].Length > 3 || tiers[1].Length > 3 || tiers[2].Length > 3 || tiers[3].Length > 3; } }

        internal static void AddTotals(float[] atlas, float[] enchant)
        {
            // The totals are asked for right after a change of equipment, perhaps in the same frame.
            wornFrame = -1;
            void Atlas(AtlasStat stat, float amount) => atlas[(int)stat] += amount;
            float forest = ForestTwo * Power(Set.Forest, 2), moon = MoonTwo * Power(Set.Moon, 2), winds = WindsTwo * Power(Set.Winds, 2), legion = LegionTwo * Power(Set.Legion, 2);
            if (forest > 0f) { Atlas(AtlasStat.Healing, forest); Atlas(AtlasStat.CompanionDamage, forest); Atlas(AtlasStat.PeriodicDamage, forest); }
            if (moon > 0f) { Atlas(AtlasStat.SpellDamage, moon); Atlas(AtlasStat.ManaRegeneration, moon); }
            if (winds > 0f) { enchant[(int)EquipmentEnchantments.Kind.Precise] += winds; enchant[(int)EquipmentEnchantments.Kind.SpellPrecision] += winds; }
            if (legion > 0f) { Atlas(AtlasStat.MeleeDamage, legion); Atlas(AtlasStat.Armor, legion); }
            AddMarkTotals(atlas, enchant);
        }

        // --- Words ---------------------------------------------------------------------------------------------------------------

        private static string N(float number) => number.ToString("0.#", CultureInfo.InvariantCulture);
        private static string P(float share) => N(share * 100f) + "%";

        internal static string BonusText(Set set, int need, int tier)
        {
            float power = Strength(Math.Max(1, tier));
            switch (set)
            {
                case Set.Forest:
                    return need == 2 ? $"+{N(ForestTwo * power)}% healing, pet damage and damage over time"
                        : need == 4 ? $"Damage over time and pet hits plant a seed on their target. The fifth blooms: {P(BloomShare * power)} of what planted them strikes every enemy near it, and you heal {P(BloomHeal * power)}."
                        : $"Blooms strike for {P(BloomShareSix * power)} and plant a seed on everyone they hit.";
                case Set.Moon:
                    return need == 2 ? $"+{N(MoonTwo * power)}% spell damage and mana regeneration"
                        : need == 4 ? $"Each keystone turns the moon. After {MoonNeeds(tier)} it is full, and your next attacking keystone strikes twice. Without keystones, your spells turn it."
                        : "The full moon stays for two keystones.";
                case Set.Winds:
                    return need == 2 ? $"+{N(WindsTwo * power)}% critical chance"
                        : need == 4 ? $"Critical hits, and your first hit after {N(CalmFor)} seconds without one, take turns: burn for {P(BurnShare * power)} of the hit, slow by {P(CycleSlow - 1f)}, lightning at up to three others for {P(ChainShare * power)}, and a ward of {P(CycleWard * power)} of your health."
                        : $"The fourth of them also sets off a cataclysm: {P(CataclysmShare * power)} of the hit on every enemy near the target.";
                default:
                    return need == 2 ? $"+{N(LegionTwo * power)}% melee damage and armor"
                        : need == 4 ? $"Every hit you take builds Valor. At {ValorNeeded}, a spectral soldier fights beside you for {N(SoldierStays)} seconds, striking for {P(SoldierShare * power)} of your usual hit."
                        : $"Up to {SoldiersMost} soldiers, for {N(SoldierStaysSix)} seconds. Once every {N(LineEvery / 60f)} minutes, they fall in your place when a blow would kill you.";
            }
        }

        // The last bonus also gives each of these classes something of its own, when a bloom, moon, cataclysm or soldier comes.
        internal static string TwistText(Stats player) => FusionGameplay.IsPaladin(player) ? "gives you an orb" : FusionGameplay.IsReaver(player) ? "gives you a Soul"
            : WorldrootGameplay.IsDruid(player) ? "heals and quickens your companions" : null;
        private static string Event(Set set) => set switch { Set.Forest => "a bloom", Set.Moon => "a full moon", Set.Winds => "a cataclysm", _ => "a new soldier" };

        internal static string RelicText(Set set, int stage)
        {
            stage = Mathf.Clamp(stage, 1, Stages);
            return set switch
            {
                Set.Forest => $"Healing you do not need is kept in the Heart, up to {P(HeartHolds(stage))} of your health. After a keystone, your next hit deals {P(HeartPower)} of it as damage. Once every {N(HeartEvery)} seconds.",
                Set.Moon => $"Every {N(GlassEvery(stage))} seconds, the next keystone you use makes all your others ready again. Without keystones, a spell restores 30% of your mana instead.",
                Set.Winds => $"Your spells strike whichever resistance of an enemy is weakest, and you deal {P(PrismDamage(stage))} more damage.",
                _ => $"The lower your health, the harder you hit: up to {P(BannerDamage(stage))} more, at {P(BannerFloor)} health."
            };
        }

        // Added to the description of a set piece or relic, with what is worn now.
        internal static string Describe(Item item)
        {
            if (item == null) return "";
            if (DungeonLoot.IsRaidRelic(item, out var info, out int tier))
            {
                int awake = RaidVault.Awakened(info.Scene), cap = RaidVault.StageCap(tier), stage = Math.Min(awake, cap);
                string next = awake >= Stages && cap >= Stages ? "Fully awakened."
                    : awake > cap ? $"This Tier {tier} relic wakes no further. One of Tier {RaidVault.TierFor(stage + 1)} would."
                    : $"{RaidVault.VowsLeft(info.Scene)} more vows kept against {RaidVows.LastBoss(info.Scene)} awaken it further" + (awake >= cap ? $", on a relic of Tier {RaidVault.TierFor(stage + 1)}." : ".");
                return $"\n{Tag("Awakened " + stage + " of " + Stages, info)}\n{RelicText(info.Set, stage)}\n{TooltipColors.Tag(next + " Only one raid relic can be worn.", TooltipColors.Muted)}";
            }
            if (DungeonLoot.IsTrophy(item, out _, out _, out _)) return DungeonLoot.DescribeTrophy(item);
            if (!DungeonLoot.SetPiece(item, out info, out tier)) return "";
            int worn = Pieces(info.Set);
            var lines = new List<string> { Tag($"{info.Name} · {worn} of 6 worn", info) };
            foreach (int need in new[] { 2, 4, 6 })
            {
                int at = TierOf(info.Set, need);
                string text = $"{need} pieces: {BonusText(info.Set, need, at > 0 ? at : tier)}";
                if (need == 6 && TwistText(GameData.PlayerStats) is string twist) text += $" For your class, {Event(info.Set)} also {twist}.";
                lines.Add(TooltipColors.Tag(text, at > 0 ? TooltipColors.Plain : "7C8092"));
                if (need != 4) continue;
                int now = WholeTier(info.Set);
                lines.Add(TooltipColors.Tag($"5 of {VersionName(info.Set, tier)} (Tier {tier}): {VersionText(info.Set, tier)}", now == tier ? TooltipColors.Plain : "7C8092"));
            }
            lines.AddRange(DescribeMark(item, tier));
            return "\n" + string.Join("\n", lines);
        }
        private static string Tag(string text, Info info) => $"<b>{TooltipColors.Tag(text, ColorUtility.ToHtmlStringRGB(Color.Lerp(info.Dark, info.Light, .6f)))}</b>";

        // --- State ---------------------------------------------------------------------------------------------------------------

        private sealed class Seeds { internal int Count; internal double Damage; }
        private sealed class Soldier { internal GameObject Body; internal float Until, StrikeAt, Turn; internal Vector3 At; }
        private static readonly Dictionary<Character, Seeds> seeded = new Dictionary<Character, Seeds>();
        private static readonly Dictionary<Character, float> slowed = new Dictionary<Character, float>();
        private static readonly HashSet<Character> foes = new HashSet<Character>();
        private static readonly List<(float At, Action Do)> later = new List<(float, Action)>();
        private static readonly List<Soldier> soldiers = new List<Soldier>();
        private static int phase, step, valor, scene;
        private static int fullLeft;
        private static float scanAt, calmAt, turnedAt, bloomHealAt, cycleAt, valorAt, twistAt, lineAt, safeUntil, heartAt, glassAt, usual, usualAt, strong;
        internal static bool NoCalmForTest;
        private static double heart;
        private static bool heartOpen, spell;

        internal static int Phase => phase;
        internal static int Valor => valor;
        internal static int Soldiers => soldiers.Count;
        internal static GameObject SoldierForTest => soldiers.Count > 0 ? soldiers[0].Body : null;
        internal static double Heart => heart;
        internal static void ResetForTest()
        {
            Clear();
            lineAt = heartAt = glassAt = twistAt = 0f;
            ClearMarks(true);
            Riders = 0;
            wornFrame = -1;
            dirty = true;
        }

        private static void Clear()
        {
            seeded.Clear(); slowed.Clear(); foes.Clear(); later.Clear();
            foreach (var one in soldiers) Dismiss(one);
            soldiers.Clear();
            phase = step = valor = 0;
            fullLeft = 0;
            calmAt = turnedAt = bloomHealAt = cycleAt = valorAt = safeUntil = usual = strong = 0f;
            heart = 0;
            heartOpen = false;
            ClearMarks(false);
        }

        private static Character Me => GameData.PlayerStats != null ? GameData.PlayerStats.Myself : null;
        private static void After(float seconds, Action job) => later.Add((Time.time + seconds, job));
        private static int Part(double amount, float share) => (int)Math.Min(1000000000d, Math.Max(1d, Math.Round(amount * share)));
        private static Vector3 Chest(Character one) => one.transform.position + Vector3.up * 1.2f;
        private static bool Fights(Character foe) => foe != null && foe.Alive && !foe.Invulnerable && foe.MyStats != null && foe.MyStats.CurrentHP > 0 && foe.MyNPC != null && foe.MyNPC.CurrentAggroTarget != null;
        // Only enemies that already fight: nothing here wakes others.
        private static Character[] Around(Vector3 at, float reach, Character except = null) => foes.Where(foe => foe != except && Fights(foe) && Vector3.Distance(foe.transform.position, at) <= reach)
            .OrderBy(foe => (foe.transform.position - at).sqrMagnitude).ToArray();

        private static void Strike(Character foe, int amount, GameData.DamageType type, string name)
        {
            if (foe == null || !foe.Alive || foe.Invulnerable || foe.MyStats == null || foe.MyStats.CurrentHP <= 0) return;
            int before = foe.MyStats.CurrentHP;
            BossBoons.Quietly(() => FusionGameplay.BoonHit(foe, amount, type, name));
            Struck?.Invoke(name, foe, before - Math.Max(0, foe.MyStats.CurrentHP));
        }
        // For the live test.
        internal static Action<string, Character, int> Struck;

        private static void Heal(float share)
        {
            var stats = GameData.PlayerStats;
            if (stats.Myself.Alive && stats.CurrentHP > 0) stats.HealMe(Math.Max(1, Mathf.RoundToInt(stats.CurrentMaxHP * share)));
        }

        internal static void Tick()
        {
            var active = SceneManager.GetActiveScene();
            var player = GameData.PlayerStats;
            if (player?.Myself == null || GameData.Zoning || GameData.InCharSelect || !Watching)
            {
                if (scene != 0) { scene = 0; Clear(); }
                return;
            }
            if (scene != active.handle) { Clear(); scene = active.handle; }
            if (!player.Myself.Alive && soldiers.Count > 0) { foreach (var one in soldiers) Dismiss(one); soldiers.Clear(); valor = 0; }
            if (Time.unscaledTime >= scanAt)
            {
                scanAt = Time.unscaledTime + .5f;
                foes.Clear();
                if (GameData.InCombat)
                    foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>())
                        if (npc.CurrentAggroTarget != null && npc.gameObject.scene == active && DungeonClear.Combatant(npc)) foes.Add(npc.GetComponent<Character>());
                ForgetFoes();
                foreach (var gone in seeded.Keys.Where(foe => foe == null || !foe.Alive).ToArray()) seeded.Remove(gone);
                foreach (var gone in slowed.Where(pair => pair.Key == null || pair.Value < Time.time).Select(pair => pair.Key).ToArray()) slowed.Remove(gone);
            }
            for (int i = 0; i < later.Count; i++)
            {
                if (later[i].At > Time.time) continue;
                var job = later[i];
                later.RemoveAt(i--);
                try { job.Do(); } catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Raid set: " + exception); }
            }
            March(player.Myself);
            TickMarks(player.Myself);
        }

        // --- Hits ----------------------------------------------------------------------------------------------------------------

        // Before a hit lands. "quiet" is one made by a boon or a set.
        internal static void Before(Character target, Character attacker, bool magic, bool quiet, ref int damage, ref int baseDamage)
        {
            spell = false;
            var me = Me;
            if (me == null || damage <= 0 || target == null || target == attacker) return;
            if (scene == 0) return;
            float factor = 1f;
            if (target == me)
            {
                if (Time.time < safeUntil) { damage = baseDamage = 0; return; }
                factor = Softened(damage);
                if (factor < 1f) { damage = Math.Max(1, (int)(damage * (double)factor)); baseDamage = Math.Max(1, (int)(baseDamage * (double)factor)); }
                return;
            }
            if (quiet || attacker == null) return;
            if (attacker != me && attacker.Master != me)
            {
                if (!Singing(attacker)) return;
                factor = 1f + SongMore * Boss(Mark.Song);
                damage = (int)Math.Min(2000000000d, Math.Round(damage * (double)factor));
                baseDamage = (int)Math.Min(2000000000d, Math.Round(baseDamage * (double)factor));
                return;
            }
            factor += MarkFactor(target, attacker, attacker == me);
            if (Wearing(Set.Winds, out int stage)) { factor += PrismDamage(stage); spell = magic && attacker == me; }
            else if (attacker == me && Wearing(Set.Legion, out stage)) factor += BannerDamage(stage) * Desperation;
            RawForTest += damage; MoreForTest += damage * (factor - 1d);
            if (factor == 1f) return;
            damage = (int)Math.Min(2000000000d, Math.Round(damage * (double)factor));
            baseDamage = (int)Math.Min(2000000000d, Math.Round(baseDamage * (double)factor));
        }
        internal static float Desperation => GameData.PlayerStats == null || GameData.PlayerStats.CurrentMaxHP <= 0 ? 0f
            : Mathf.Clamp01((1f - (float)GameData.PlayerStats.CurrentHP / GameData.PlayerStats.CurrentMaxHP) / (1f - BannerFloor));

        // The Prism: a spell meets the weakest resistance its target has.
        internal static void Weakest(Character target, float pierce, ref float resisted)
        {
            if (!spell || target == null || target == Me || target.MyStats == null) return;
            var stats = target.MyStats;
            float least = Mathf.Min(Mathf.Min(stats.GetCurrentMR(), stats.GetCurrentER()), Mathf.Min(stats.GetCurrentPR(), stats.GetCurrentVR()));
            resisted = Mathf.Min(resisted, (least - pierce) * .01f);
        }

        internal static void AfterHit(Character target, Character attacker, GameData.DamageType type, bool critical, int health, bool quiet)
        {
            spell = false;
            if (scene == 0 || target == null || target.MyStats == null || attacker == null || attacker == target || !Watching) return;
            var me = Me;
            int lost = health - Math.Max(0, target.MyStats.CurrentHP);
            if (target == me) { Hurt(me, attacker, lost); return; }
            bool mine = attacker == me;
            if (quiet || lost <= 0 || !mine && attacker.Master != me || TierBossMechanics.Resolving) return;
            if (target.MyNPC != null && DungeonClear.Combatant(target.MyNPC)) foes.Add(target);
            bool periodic = mine && FusionGameplay.BoonPeriodic;
            if ((periodic || !mine) && Power(Set.Forest, 4) > 0f) Plant(target, lost);
            if (!mine || periodic) { MarkHit(me, target, type, lost, mine, periodic); return; }
            // The strongest hit of late, fading. Thorns and small extra strikes do not count as a usual hit.
            strong = Mathf.Max(lost, strong * Mathf.Exp((usualAt - Time.time) / 10f));
            if (lost >= strong * .1f) usual = usual <= 0f || Time.time > usualAt + 15f ? lost : Mathf.Lerp(usual, lost, .2f);
            usualAt = Time.time;
            MarkHit(me, target, type, lost, true, false);
            // The free turn is not spent on some small extra strike.
            if ((critical || Time.time >= calmAt && lost >= strong * .4f && !NoCalmForTest) && Power(Set.Winds, 4) > 0f && Time.time >= cycleAt) Turn(me, target, lost);
            bool keystones = HasKeystones;
            if (Wearing(Set.Forest, out _) && (heartOpen || !keystones) && heart >= 1d && Time.time >= heartAt)
            {
                int burst = Part(heart, HeartPower);
                heart = 0; heartOpen = false; heartAt = Time.time + HeartEvery;
                After(.1f, () => { if (target == null) return; KeystoneVisuals.StarlightTrail(Chest(me), Chest(target), Of(Set.Forest).Light); KeystoneVisuals.GroundPulse(target.transform.position, Of(Set.Forest).Dark, 2.5f, KeystoneParticles.Motion.Leaves); Strike(target, burst, GameData.DamageType.Magic, "Heart of the First Tree"); });
            }
            if (keystones || type == GameData.DamageType.Physical) return;
            // Classes without keystones: their spells turn the moon and the hourglass.
            if (Wearing(Set.Moon, out int stage) && Time.time >= glassAt && GameData.PlayerStats.CurrentMana < GameData.PlayerStats.GetCurrentMaxMana() * .6f)
            {
                glassAt = Time.time + GlassEvery(stage);
                var stats = GameData.PlayerStats;
                stats.CurrentMana = Math.Min(stats.GetCurrentMaxMana(), stats.CurrentMana + Mathf.RoundToInt(stats.GetCurrentMaxMana() * .3f));
                TierBossMechanics.Announce("Tidebound Hourglass", Of(Set.Moon).Light);
            }
            if (Power(Set.Moon, 4) > 0f && Time.time >= turnedAt)
            {
                turnedAt = Time.time + 1f;
                if (MoonStrikes()) After(.4f, () => { if (target == null) return; KeystoneVisuals.FallingStar(target.transform.position, Of(Set.Moon).Light, .3f); Strike(target, lost, type, "Turning Moon"); });
            }
        }

        // What the player and companions dealt, and what the sets made it more by.
        internal static double RawForTest, MoreForTest;
        internal static bool BareForTest;
        private static float keystonesAt = -99f;
        private static bool keystonesKnown;
        private static bool HasKeystones
        {
            get
            {
                if (BareForTest) return false;
                if (Time.unscaledTime > keystonesAt + 5f || Time.unscaledTime < keystonesAt) { keystonesAt = Time.unscaledTime; keystonesKnown = FusionGameplay.BoonKeystones().Count > 0; }
                return keystonesKnown;
            }
        }

        // First Forest.
        private static void Plant(Character foe, int dealt)
        {
            if (!seeded.TryGetValue(foe, out var seeds)) seeded[foe] = seeds = new Seeds();
            seeds.Count++;
            seeds.Damage += dealt;
            if (seeds.Count < SeedsToBloom) return;
            bool six = Power(Set.Forest, 6) > 0f;
            int damage = Part(seeds.Damage, six ? BloomShareSix * Power(Set.Forest, 6) : BloomShare * Power(Set.Forest, 4));
            seeds.Count = StartOf(Set.Forest); seeds.Damage = 0;
            var at = foe.transform.position;
            After(.1f, () =>
            {
                float reach = BloomReach * (Riding(Set.Forest, Rider.Wider, out float wider) ? wider : 1f);
                KeystoneVisuals.GroundPulse(at, Of(Set.Forest).Dark, reach * .7f, KeystoneParticles.Motion.Spores);
                foreach (var one in Around(at, reach))
                {
                    Strike(one, damage, GameData.DamageType.Poison, "Bloom");
                    if (!six || one == null || !one.Alive) continue;
                    if (!seeded.TryGetValue(one, out var more)) seeded[one] = more = new Seeds();
                    if (more.Count < SeedsToBloom - 1) more.Count++;
                }
                if (Time.time >= bloomHealAt) { bloomHealAt = Time.time + BloomHealEvery; Heal(BloomHeal * Power(Set.Forest, 4)); }
                Twist(Set.Forest);
                Ride(Set.Forest, at, reach, damage, () => { KeystoneVisuals.GroundPulse(at, Of(Set.Forest).Dark, reach * .7f, KeystoneParticles.Motion.Spores); Burst(at, reach, Part(damage, .5f), GameData.DamageType.Poison, "Bloom"); });
            });
        }

        // Four Winds.
        private static void Turn(Character me, Character foe, int dealt)
        {
            cycleAt = Time.time + CycleEvery;
            calmAt = Time.time + CalmFor;
            float power = Power(Set.Winds, 4), last = Power(Set.Winds, 6);
            var at = foe.transform.position;
            int now = step;
            step = now == 3 ? StartOf(Set.Winds) : now + 1;
            switch (now)
            {
                case 0:
                    KeystoneVisuals.GroundPulse(at, new Color(1f, .5f, .2f), 1.6f, KeystoneParticles.Motion.Embers);
                    for (int i = 1; i <= 3; i++) After(i, () => Strike(foe, Part(dealt, BurnShare * power / 3f), GameData.DamageType.Elemental, "Burning Wind"));
                    break;
                case 1:
                    KeystoneVisuals.GroundPulse(at, new Color(.55f, .85f, 1f), 1.8f, KeystoneParticles.Motion.Ice);
                    slowed[foe] = Time.time + 5f;
                    break;
                case 2:
                    After(.08f, () =>
                    {
                        var from = at + Vector3.up * 1.2f;
                        foreach (var one in Around(at, ChainReach, foe).Take(3))
                        { KeystoneVisuals.Bolt(from, Chest(one), new Color(.62f, .72f, 1f), .1f); Strike(one, Part(dealt, ChainShare * power), GameData.DamageType.Elemental, "Storm Wind"); }
                    });
                    break;
                default:
                    int most = Mathf.RoundToInt(GameData.PlayerStats.CurrentMaxHP * CycleWardMost);
                    After(0f, () => FusionGameplay.BoonWard(Mathf.RoundToInt(GameData.PlayerStats.CurrentMaxHP * CycleWard * power), most, "Still Wind"));
                    After(.2f, () => Ride(Set.Winds, at, CataclysmReach, (int)usual));
                    if (last <= 0f) break;
                    After(.15f, () =>
                    {
                        KeystoneVisuals.StarImpact(at, Of(Set.Winds).Light, CataclysmReach * .8f);
                        foreach (var one in Around(at, CataclysmReach)) Strike(one, Part(dealt, CataclysmShare * last), GameData.DamageType.Elemental, "Cataclysm");
                        Twist(Set.Winds);
                    });
                    break;
            }
        }
        internal static float SlowOf(Stats stats) => Mathf.Max(Chilled(stats), SetSlow(stats));
        private static float SetSlow(Stats stats) => slowed.Count > 0 && !(stats.Myself is null) && slowed.TryGetValue(stats.Myself, out float until) && Time.time < until ? CycleSlow : 1f;
        private static float Chilled(Stats stats) => frozen.Count > 0 && !(stats.Myself is null) && frozen.TryGetValue(stats.Myself, out float until) && Time.time < until ? FrostSlow : 1f;

        // --- Turning Moon --------------------------------------------------------------------------------------------------------

        // One turn. True if what was just used strikes twice.
        private static bool MoonStrikes()
        {
            int needs = MoonNeeds(TierOf(Set.Moon, 4));
            if (phase >= needs)
            {
                if (--fullLeft <= 0) phase = StartOf(Set.Moon);
                return true;
            }
            if (++phase < needs) return false;
            fullLeft = TierOf(Set.Moon, 6) > 0 ? FullMoonLasts : 1;
            TierBossMechanics.Announce("Full moon", Of(Set.Moon).Light);
            KeystoneVisuals.Ring(Me.transform.position + Vector3.up * 2.4f, .9f, Of(Set.Moon).Light);
            Twist(Set.Moon);
            Ride(Set.Moon, (GameData.PlayerControl?.CurrentTarget is Character near && Fights(near) ? near : Me).transform.position, 7f, (int)usual);
            return false;
        }

        // A keystone of the player's own, not one repeated by a boon or by the moon.
        internal static void KeystoneUsed(string key)
        {
            if (scene == 0 || !Watching || Me == null) return;
            Verse(key);
            if (Wearing(Set.Forest, out int stage) && heart >= 1d) heartOpen = true;
            if (Wearing(Set.Moon, out stage) && Time.time >= glassAt && FusionGameplay.BoonWaiting(key) >= 15f)
            {
                glassAt = Time.time + GlassEvery(stage);
                After(.05f, () => { FusionGameplay.BoonShiftAll(-9999f, key); TierBossMechanics.Announce("Tidebound Hourglass", Of(Set.Moon).Light); KeystoneVisuals.Wave(Me.transform.position + Vector3.up * .5f, 3f, Of(Set.Moon).Light, .2f, .6f); });
            }
            if (Power(Set.Moon, 4) <= 0f) return;
            bool strikes = FusionGameplay.BoonKeystones().Any(one => one.Key == key);
            // A full moon waits for a keystone that attacks.
            if (phase >= MoonNeeds(TierOf(Set.Moon, 4)) && !strikes) return;
            if (MoonStrikes()) After(.7f, () => { BossBoons.Again(key); if (Me != null) KeystoneVisuals.Ring(Chest(Me), 1.2f, Of(Set.Moon).Light); });
        }

        internal static void Overheal(int wasted)
        {
            if (wasted <= 0 || !Wearing(Set.Forest, out int stage)) return;
            heart = Math.Min(GameData.PlayerStats.CurrentMaxHP * (double)HeartHolds(stage), heart + wasted);
        }

        // --- Endless Legion --------------------------------------------------------------------------------------------------------

        private static void Hurt(Character me, Character attacker, int lost)
        {
            if (attacker.MyNPC == null || attacker.MyNPC.SimPlayer || attacker.Master == me) return;
            MarkHurt(me, lost);
            if (Power(Set.Legion, 4) <= 0f) return;
            bool six = TierOf(Set.Legion, 6) > 0;
            if (me.MyStats.CurrentHP <= 0)
            {
                if (!six || soldiers.Count == 0 || Time.time < lineAt) return;
                lineAt = Time.time + LineEvery;
                me.MyStats.CurrentHP = Math.Max(1, me.MyStats.CurrentMaxHP / 4);
                safeUntil = Time.time + 1.5f;
                foreach (var one in soldiers) { KeystoneVisuals.GroundPulse(one.At, Of(Set.Legion).Light, 2f, KeystoneParticles.Motion.Impact); Dismiss(one); }
                soldiers.Clear();
                TierBossMechanics.Announce("The line holds", Of(Set.Legion).Light);
                UpdateSocialLog.LogAdd("The Endless Legion falls in your place: that blow did not kill you.", "yellow");
                return;
            }
            // Many small hits at once count as one.
            if (lost <= 0 || Time.time < valorAt) return;
            valorAt = Time.time + .25f;
            int most = (six ? SoldiersMost : 1) + (Riding(Set.Legion, Rider.More, out float extra) ? (int)extra : 0);
            if (valor < ValorNeeded) valor++;
            if (valor < ValorNeeded || soldiers.Count >= most) return;
            valor = StartOf(Set.Legion);
            soldiers.Add(new Soldier { Until = Time.time + (six ? SoldierStaysSix : SoldierStays), StrikeAt = Time.time + .8f, Turn = 60f + 120f * soldiers.Count, At = me.transform.position });
            After(0f, () => { KeystoneVisuals.Spear(me.transform.position + me.transform.right, Of(Set.Legion).Light); Twist(Set.Legion); Ride(Set.Legion, me.transform.position, 8f, (int)usual); });
        }

        private static void March(Character me)
        {
            if (soldiers.Count == 0) return;
            var target = GameData.PlayerControl?.CurrentTarget;
            Character foe = target != null && foes.Contains(target) && Fights(target) ? target : Around(me.transform.position, 12f).FirstOrDefault();
            float power = Power(Set.Legion, 4);
            for (int i = soldiers.Count - 1; i >= 0; i--)
            {
                var one = soldiers[i];
                if (Time.time >= one.Until || power <= 0f) { Dismiss(one); soldiers.RemoveAt(i); continue; }
                var centre = foe != null ? foe.transform : me.transform;
                var spot = centre.position + Quaternion.Euler(0f, one.Turn, 0f) * (foe != null ? foe.transform.position - me.transform.position is var way && way.sqrMagnitude > .1f ? new Vector3(way.x, 0f, way.z).normalized : Vector3.forward : me.transform.forward) * 1.9f;
                one.At = Vector3.Distance(one.At, spot) > 25f ? spot : Vector3.MoveTowards(one.At, spot, 9f * Time.deltaTime);
                Pose(one, me, foe != null ? foe.transform.position - one.At : me.transform.forward);
                if (foe == null || Time.time < one.StrikeAt || usual <= 0f || Vector3.Distance(one.At, foe.transform.position) > 5f) continue;
                one.StrikeAt = Time.time + SoldierEvery;
                KeystoneVisuals.Bolt(one.At + Vector3.up * 1.3f, Chest(foe), Of(Set.Legion).Light, .06f);
                Strike(foe, Part(usual, SoldierShare * power), GameData.DamageType.Physical, "Spectral Soldier");
            }
        }

        // A soldier is the player's own figure in pale gold, moving as the player moves.
        private static Material ghost;
        private sealed class Limb { internal SkinnedMeshRenderer From; internal Mesh Shape; }
        private static readonly List<Limb> limbs = new List<Limb>();
        private static float posedAt;

        private static void Pose(Soldier one, Character me, Vector3 facing)
        {
            if (ghost == null)
            {
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) return;
                ghost = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, renderQueue = 3001, color = new Color(1f, .82f, .42f, .11f) };
            }
            if (one.Body == null)
            {
                limbs.RemoveAll(limb => { if (limb.From != null && limb.From.enabled && limb.From.gameObject.activeInHierarchy) return false; UnityEngine.Object.Destroy(limb.Shape); return true; });
                foreach (var part in me.GetComponentsInChildren<SkinnedMeshRenderer>())
                    if (part.enabled && part.sharedMesh != null && part.sharedMaterial != null && part.sharedMaterial.renderQueue < 2900 && limbs.All(limb => limb.From != part))
                        limbs.Add(new Limb { From = part, Shape = new Mesh { hideFlags = HideFlags.HideAndDontSave } });
                one.Body = new GameObject("Spectral soldier") { hideFlags = HideFlags.DontSave };
                foreach (var limb in limbs)
                {
                    var part = new GameObject("part") { hideFlags = HideFlags.DontSave };
                    part.transform.SetParent(one.Body.transform, false);
                    part.AddComponent<MeshFilter>().sharedMesh = limb.Shape;
                    var look = part.AddComponent<MeshRenderer>();
                    look.sharedMaterials = Enumerable.Repeat(ghost, Math.Max(1, limb.From.sharedMesh.subMeshCount)).ToArray();
                    look.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    look.receiveShadows = false;
                }
                posedAt = 0f;
            }
            facing.y = 0f;
            one.Body.transform.SetPositionAndRotation(one.At, facing.sqrMagnitude > .01f ? Quaternion.LookRotation(facing) : me.transform.rotation);
            // All soldiers share the same shapes: they are made anew fifteen times a second at most.
            if (Time.time >= posedAt)
            {
                posedAt = Time.time + .066f;
                foreach (var limb in limbs) if (limb.From != null) { limb.From.BakeMesh(limb.Shape); limb.Shape.RecalculateBounds(); }
            }
            var back = Quaternion.Inverse(me.transform.rotation);
            for (int i = 0; i < one.Body.transform.childCount && i < limbs.Count; i++)
            {
                var from = limbs[i].From;
                if (from == null) continue;
                var part = one.Body.transform.GetChild(i);
                part.localPosition = back * (from.transform.position - me.transform.position);
                part.localRotation = back * from.transform.rotation;
            }
        }
        private static void Dismiss(Soldier one) { if (one.Body != null) UnityEngine.Object.Destroy(one.Body); }

        // --- The class's own part of the last bonus ----------------------------------------------------------------------------------

        private static void Twist(Set set)
        {
            var player = GameData.PlayerStats;
            if (TierOf(set, 6) == 0 || Time.time < twistAt || player == null) return;
            twistAt = Time.time + 5f;
            Twists++;
            if (FusionGameplay.IsPaladin(player)) FusionGameplay.BoonOrbs(1, 0, any: true);
            else if (FusionGameplay.IsReaver(player)) FusionGameplay.BoonSouls++;
            else if (WorldrootGameplay.IsDruid(player)) FusionGameplay.BoonRallyPets(.1f, 6f);
        }
        internal static int Twists;

        // --- On screen -------------------------------------------------------------------------------------------------------------

        // What is building up, while there is a fight.
        internal static string Status()
        {
            if (scene == 0 || !Watching) return "";
            var parts = new List<string>();
            if (Power(Set.Moon, 4) > 0f) { int needs = MoonNeeds(TierOf(Set.Moon, 4)); parts.Add(phase >= needs ? "Full moon" : $"Moon {phase}/{needs}"); }
            if (Power(Set.Winds, 4) > 0f) parts.Add("Next wind: " + new[] { "burn", "slow", "lightning", "ward" }[step]);
            if (Power(Set.Legion, 4) > 0f) parts.Add($"Valor {valor}/{ValorNeeded}" + (soldiers.Count > 0 ? $", {soldiers.Count} soldier{(soldiers.Count == 1 ? "" : "s")}" : ""));
            if (Power(Set.Forest, 4) > 0f && GameData.PlayerControl?.CurrentTarget is Character target && target != null && seeded.TryGetValue(target, out var seeds)) parts.Add($"Seeds {seeds.Count}/{SeedsToBloom}");
            if (Wearing(Set.Forest, out _)) parts.Add($"Heart {heart:N0}");
            if (Wearing(Set.Moon, out _)) parts.Add(Time.time >= glassAt ? "Hourglass ready" : $"Hourglass {Mathf.CeilToInt(glassAt - Time.time)}s");
            if (Wearing(Set.Legion, out int stage)) parts.Add($"Banner +{N(BannerDamage(stage) * Desperation * 100f)}%");
            parts.AddRange(MarkStatus());
            return string.Join(" · ", parts);
        }
        // For the live test.
        internal static float HitFactorForTest(Character target) => 1f + MarkFactor(target, Me, true);
        internal static bool SurgingForTest => Time.time < surgeUntil;
        internal static bool ShieldedForTest => Time.time < shieldUntil;

        internal static void Draw(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            if (!GameData.InCombat || GameData.Zoning || GameData.InCharSelect) return;
            string text = Status();
            if (text.Length == 0) return;
            var content = new GUIContent(text);
            float width = Mathf.Min(Screen.width - 24f, theme.Status.CalcSize(content).x + 28f);
            var panel = new Rect((Screen.width - width) / 2f, EnemyCamps.Bottom + 4f, width, 28f);
            if (HoverText.Over(panel)) return;
            skin.Panel(panel);
            GUI.Label(new Rect(panel.x + 14f, panel.y + 4f, width - 20f, 20f), content, theme.Status);
        }
    }
}
