using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using AscendantRealms;
using Curse = AscendantRealms.DungeonTrials.Curse;

namespace AscendantRealms
{
    // Dungeon maps: a rare find on bosses and champions. A map belongs to one dungeon and opens it once, with dangers and
    // bounties of its own. There is no clock: clear the dungeon before your deaths run out. Essence draws a map's dangers and
    // bounties anew, or raises it a grade. A map is an ordinary item; everything about it is in its id:
    //   ar_dungeon_map_<scene>_<grade>_<dangers>_<curses>_<bounties>
    internal static class DungeonMaps
    {
        // Both are saved in the ids by number: only ever add to the end. The first six are the dungeon twists.
        [Flags]
        internal enum Danger
        {
            None = 0, Brutal = 1, Fortified = 2, Relentless = 4, Bloodthirsty = 8, Tyrannical = 16, Desperate = 32,
            Crowned = 64, Parched = 128, Moonless = 256, Frail = 512, Leaden = 1024, Haunted = 2048, Unforgiving = 4096
        }
        [Flags]
        internal enum Bounty { None = 0, Hoard = 1, Riches = 2, Veins = 4, Seals = 8, Favour = 16, Generous = 32, Atlas = 64, Trophies = 128 }

        internal const string Prefix = "ar_dungeon_map_";
        internal const int TwistBits = 63, Lives = 3, Grades = 3;
        internal const float CrownedChance = 3f, ParchedHealing = .6f, FrailHealth = .75f, LeadenRecharge = 1.35f, HauntEvery = 8f, RichesGold = 3f, VeinsEssence = 2.5f, SealsTimes = 2f;
        internal static readonly string[] GradeNames = { "Weathered", "Gilded", "Abyssal" };
        internal static readonly Color[] GradeColors = { new Color(.86f, .8f, .68f), new Color(1f, .8f, .35f), new Color(.8f, .5f, 1f) };
        private static readonly int[] DangerCount = { 2, 3, 5 }, BountyCount = { 1, 2, 3 }, RerollPrice = { 8, 15, 30 }, RaisePrice = { 25, 60 };

        private static readonly (Danger Danger, string Text)[] Own =
        {
            (Danger.Crowned, "Champions are three times as common."),
            (Danger.Parched, "All healing on you is 40% weaker."),
            (Danger.Moonless, "Darkness hides everything more than a few steps away."),
            (Danger.Frail, "You have 25% less health."),
            (Danger.Leaden, "Your keystones take 35% longer to recharge."),
            (Danger.Haunted, "While you fight, the ground erupts under you every 8 seconds: step out of the circle."),
            (Danger.Unforgiving, "Your first death closes the map.")
        };
        private static readonly (Bounty Bounty, string Text)[] Paid =
        {
            (Bounty.Hoard, "The map's chest holds twice as much gear."),
            (Bounty.Riches, "Enemies carry three times the gold."),
            (Bounty.Veins, "The map's chest holds two and a half times the essence."),
            (Bounty.Seals, "Clearing the map pays twice the seals."),
            (Bounty.Favour, "You choose a boon as soon as you enter."),
            (Bounty.Generous, "Each boss offers four boons, and you take two."),
            (Bounty.Atlas, "Clearing it reveals another map, one grade higher."),
            (Bounty.Trophies, "Every boss drops one more piece of this dungeon's gear.")
        };

        internal sealed class Map
        {
            internal string Scene;
            internal int Grade;
            internal Danger Dangers;
            internal Curse Curses;
            internal Bounty Bounties;
            internal string Id => FormattableString.Invariant($"{Prefix}{Scene}_{Grade}_{(int)Dangers}_{(int)Curses}_{(int)Bounties}");
            internal int Twists => (int)Dangers & TwistBits;
            internal string Name => $"{GradeNames[Grade]} Map: {TravelZones.Find(Scene)?.Name ?? Scene}";
            internal int Deaths => Has(Danger.Unforgiving) ? 1 : Lives;
            internal bool Has(Danger danger) => (Dangers & danger) != 0;
            internal bool Has(Bounty bounty) => (Bounties & bounty) != 0;
            internal int Count => DungeonRuns.Count((int)Dangers) + DungeonRuns.Count((int)Curses);
        }

        internal static Map Read(string id)
        {
            if (id == null || !id.StartsWith(Prefix, StringComparison.Ordinal)) return null;
            var parts = id.Substring(Prefix.Length).Split('_');
            var numbers = new int[4];
            if (parts.Length != 5 || TravelZones.Find(parts[0]) == null) return null;
            for (int i = 0; i < 4; i++) if (!int.TryParse(parts[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i])) return null;
            return numbers[0] >= Grades ? null : new Map { Scene = parts[0], Grade = numbers[0], Dangers = (Danger)numbers[1], Curses = (Curse)numbers[2], Bounties = (Bounty)numbers[3] };
        }

        internal static IEnumerable<string> DangerLines(Map map)
        {
            foreach (DungeonTwists.Twist twist in Enum.GetValues(typeof(DungeonTwists.Twist))) if ((map.Twists & DungeonTwists.Bit(twist)) != 0) yield return $"{twist}: {DungeonTwists.Describe(twist)}";
            foreach (var (danger, text) in Own) if (map.Has(danger)) yield return $"{danger}: {text}";
            foreach (var curse in EnemyCurses.Each(map.Curses)) yield return $"{curse}: {EnemyCurses.Describe(curse)}";
        }
        internal static IEnumerable<string> BountyLines(Map map) => Paid.Where(entry => map.Has(entry.Bounty)).Select(entry => $"{entry.Bounty}: {entry.Text}");
        internal static string DangerNames(Map map) => string.Join(", ", DangerLines(map).Select(line => line.Substring(0, line.IndexOf(':'))));

        // --- Making them ------------------------------------------------------------------------------------------------------

        // Each choice is one danger: a twist, one of the map's own, or a curse on every enemy.
        private static void Fill(Map map, int dangers, int bounties)
        {
            var twists = DungeonTwists.Choices(map.Scene).Select(twist => (Danger: (Danger)DungeonTwists.Bit(twist), Curse: Curse.None));
            var own = Own.Select(entry => (entry.Danger, Curse: Curse.None));
            // A map has no clock to show.
            var curses = EnemyCurses.ForElites.Select(curse => (Danger: Danger.None, Curse: curse)).OrderBy(_ => UnityEngine.Random.value).Take(7);
            foreach (var (danger, curse) in twists.Concat(own).Concat(curses).Where(one => (map.Dangers & one.Danger) == 0 && (map.Curses & one.Curse) == 0)
                .OrderBy(_ => UnityEngine.Random.value).Take(Math.Max(0, dangers - map.Count)).ToArray())
            {
                map.Dangers |= danger;
                map.Curses |= curse;
            }
            foreach (var (bounty, _) in Paid.Where(entry => !map.Has(entry.Bounty)).OrderBy(_ => UnityEngine.Random.value).Take(Math.Max(0, bounties - DungeonRuns.Count((int)map.Bounties))).ToArray())
                map.Bounties |= bounty;
        }

        internal static Map Make(string scene, int grade)
        {
            var map = new Map { Scene = scene, Grade = Mathf.Clamp(grade, 0, Grades - 1) };
            Fill(map, DangerCount[map.Grade], BountyCount[map.Grade]);
            return map;
        }

        internal static Map Any(Stats player, int grade)
        {
            var places = DungeonTrials.Places(Math.Max(1, player.Level));
            return Make(places[UnityEngine.Random.Range(0, places.Length)], grade);
        }

        private static int RollGrade(float roll) => roll < .08f ? 2 : roll < .35f ? 1 : 0;

        private static readonly Dictionary<string, Item> Items = new Dictionary<string, Item>(StringComparer.Ordinal);
        private static readonly Sprite[] icons = new Sprite[Grades];

        internal static bool IsMap(Item item) => item != null && item.Id != null && item.Id.StartsWith(Prefix, StringComparison.Ordinal);

        internal static Item ItemOf(Map map)
        {
            string id = map.Id;
            if (Items.TryGetValue(id, out var known) && known != null) return known;
            var item = ScriptableObject.CreateInstance<Item>();
            item.hideFlags = HideFlags.HideAndDontSave;
            item.name = item.ItemName = map.Name;
            item.Id = id;
            item.ItemIcon = icons[map.Grade] != null ? icons[map.Grade] : icons[map.Grade] = Icon(GradeColors[map.Grade]);
            item.Classes = new List<Class>();
            item.PlayerCannotSell = true;
            item.Lore = "Opens the dungeon once. Use it on the Maps page of the Dungeon Finder.\n\nDangers\n" + string.Join("\n", DangerLines(map)) + "\n\nBounties\n" + string.Join("\n", BountyLines(map));
            return Items[id] = item;
        }

        internal static bool TryItem(string id, out Item item)
        {
            var map = Read(id);
            item = map == null ? null : ItemOf(map);
            return item != null;
        }

        // A parchment with a trail to a cross, sealed in the colour of its grade.
        private static Sprite Icon(Color seal)
        {
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            Color paper = new Color(.87f, .76f, .55f), edge = new Color(.5f, .37f, .2f), ink = new Color(.42f, .2f, .13f);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    // Torn sides and three folds.
                    float wave = 1.6f * Mathf.Sin(y * .55f) + Mathf.Sin(y * 1.7f), sway = 1.4f * Mathf.Sin(x * .5f) + Mathf.Sin(x * 1.9f);
                    float side = Mathf.Min(x - 6f - wave, size - 7f - x + wave), end = Mathf.Min(y - 7f - sway, size - 8f - y + sway), rim = Mathf.Min(side, end);
                    var color = rim < 0f ? Color.clear : Color.Lerp(edge, paper, Mathf.Clamp01(rim / 5f));
                    if (rim >= 0f)
                    {
                        color *= 1f - .1f * Mathf.Clamp01(1f - Mathf.Abs(x % 17 - 8f) / 1.5f);
                        float path = 20f + 9f * Mathf.Sin((x - 12f) * .16f);
                        if (x > 13 && x < 42 && Mathf.Abs(y - path) < 1.6f && x % 7 < 4) color = ink;
                        float across = Mathf.Abs(x - 45f), up = Mathf.Abs(y - 34f);
                        if (across < 6f && up < 6f && Mathf.Abs(across - up) < 1.8f) color = new Color(.75f, .12f, .1f);
                        float far = Vector2.Distance(new Vector2(x, y), new Vector2(18f, 46f));
                        if (far < 8f) color = Color.Lerp(seal, Color.black, far > 6f ? .45f : far < 3.5f ? .18f : 0f);
                        color.a = 1f;
                    }
                    texture.SetPixel(x, y, color);
                }
            texture.Apply(false, true);
            var sprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(.5f, .5f), 64f, 0, SpriteMeshType.FullRect);
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }

        // --- Finding them -------------------------------------------------------------------------------------------------------

        internal static float Chance(bool boss, bool secret, bool champion) => secret ? .35f : boss ? .1f : champion ? .04f : 0f;

        // As an enemy's corpse is made.
        internal static void AddReward(LootTable loot, Character defeated)
        {
            string zone = defeated.gameObject.scene.name;
            var player = GameData.PlayerStats;
            if (player == null || !DungeonClear.IsDungeon(zone) && !DungeonClear.IsRaid(zone) || !DungeonClear.Combatant(defeated.MyNPC) || Champions.IsSplit(defeated.MyNPC)
                || loot.ActualDrops == null || loot.ActualDropsQual == null || loot.ActualDrops.Count != loot.ActualDropsQual.Count) return;
            bool boss = DungeonClear.Boss(defeated.MyNPC, zone) && (!DungeonClear.IsRaid(zone) || RaidVows.Fights(defeated));
            if (UnityEngine.Random.value < Chance(boss, Champions.IsSecret(defeated), Champions.IsChampion(defeated))) Drop(loot, ItemOf(Any(player, RollGrade(UnityEngine.Random.value))), 1);
            int pieces = (boss && Active?.Has(Bounty.Trophies) == true ? 1 : 0) + (BossLinks.Pays(defeated) ? 1 : 0);
            if (pieces > 0)
            {
                int tier = HeroicRewards.ActiveTier;
                string source = tier >= 1 && DungeonLoot.HasTable(zone) ? LevelSync.GearScene(zone) : zone;
                foreach (var item in AreaLoot.Pieces(source, pieces, tier, player, Math.Max(1, player.Level), DungeonContracts.Grade.Veteran, () => UnityEngine.Random.Range(1, 100000)))
                    Drop(loot, item, DungeonContracts.QualityFor(item, DungeonContracts.Grade.Veteran));
            }
        }

        private static void Drop(LootTable loot, Item item, int quality)
        {
            if (loot.ActualDrops.Count < (GameData.LootWindow?.LootSlots?.Count ?? 8)) { loot.ActualDrops.Add(item); loot.ActualDropsQual.Add(quality); return; }
            Hand(item, quality);
        }

        // To the bags, or into the rewards that wait at the top of the screen.
        private static void Hand(Item item, int quality)
        {
            if (GameData.PlayerInv != null && DungeonContracts.Give(GameData.PlayerInv, new List<(Item, int)> { (item, quality) }, out _)) GameData.PlayerInv.UpdatePlayerInventory();
            else DungeonRuns.Hold(new[] { (item, quality) });
            UpdateSocialLog.LogAdd($"You receive {item.ItemName}.", "yellow");
        }

        // --- Rerolling and raising ----------------------------------------------------------------------------------------------

        internal static ItemIcon[] Held(Inventory inventory) => inventory == null ? new ItemIcon[0]
            : inventory.StoredSlots.Where(slot => slot != null && slot != GameData.ItemOnCursor && IsMap(slot.MyItem) && Read(slot.MyItem.Id) != null).Distinct().ToArray();
        internal static int RerollCost(Map map) => RerollPrice[map.Grade];
        internal static int RaiseCost(Map map) => map.Grade < RaisePrice.Length ? RaisePrice[map.Grade] : 0;

        internal static bool Reroll(ItemIcon slot, out string message)
        {
            var map = Read(slot?.MyItem?.Id);
            message = "Choose a map.";
            if (map == null) return false;
            Map fresh;
            do fresh = Make(map.Scene, map.Grade); while (fresh.Id == map.Id);
            return Change(slot, fresh, RerollCost(map), out message);
        }

        // It keeps what it has, and gains both dangers and bounties.
        internal static bool Raise(ItemIcon slot, out string message)
        {
            var map = Read(slot?.MyItem?.Id);
            message = "Choose a map.";
            if (map == null) return false;
            if (map.Grade >= Grades - 1) { message = "This map has the highest grade."; return false; }
            int cost = RaiseCost(map);
            map.Grade++;
            Fill(map, DangerCount[map.Grade], BountyCount[map.Grade]);
            return Change(slot, map, cost, out message);
        }

        private static bool Change(ItemIcon slot, Map map, int cost, out string message)
        {
            if (!EquipmentEnchantments.SpendEssence(GameData.PlayerInv, cost)) { message = $"That costs {cost} essence."; return false; }
            slot.MyItem = ItemOf(map);
            GameData.PlayerInv.UpdatePlayerInventory();
            message = $"{map.Name}: drawn anew.";
            return true;
        }

        internal static void Spend(ItemIcon slot)
        {
            slot.MyItem = GameData.PlayerInv.Empty;
            slot.Quantity = 1;
            GameData.PlayerInv.UpdatePlayerInventory();
        }

        // The dungeon could not be opened after all.
        internal static void Refund(Map map) { if (map != null) Hand(ItemOf(map), 1); }

        // --- While one is open ----------------------------------------------------------------------------------------------------

        // The map of the dungeon the player is in, from arriving until it is cleared or closed.
        internal static Map Active => DungeonRuns.MapHere(SceneManager.GetActiveScene());
        internal static float Healing => Active?.Has(Danger.Parched) == true ? ParchedHealing : 1f;
        internal static float HealthFactor => Active?.Has(Danger.Frail) == true ? FrailHealth : 1f;
        internal static float Recharge => Active?.Has(Danger.Leaden) == true ? LeadenRecharge : 1f;
        internal static bool Generous => Active?.Has(Bounty.Generous) == true;
        internal static float ChampionFactor => Active?.Has(Danger.Crowned) == true ? CrownedChance : 1f;
        internal static float GoldFactor => Active?.Has(Bounty.Riches) == true ? RichesGold : 1f;

        private static float health = 1f, hauntAt;
        private static Map favoured;
        private static (bool On, FogMode Mode, float Density, float Start, float End, Color Color, int Scene)? fog;

        internal static void Tick()
        {
            var player = GameData.PlayerStats;
            if (player?.Myself == null || GameData.Zoning || GameData.InCharSelect) return;
            var map = Active;
            if (HealthFactor != health) { health = HealthFactor; player.CalcStats(); }
            Darken(map?.Has(Danger.Moonless) == true);
            if (map == null) { favoured = null; return; }
            if (map.Has(Bounty.Favour) && !ReferenceEquals(favoured, map) && DungeonRuns.Going && BossBoons.Here)
            {
                favoured = map;
                BossBoons.Grant("The map favours you.");
            }
            if (!map.Has(Danger.Haunted) || DungeonRuns.Stage != DungeonRuns.Phase.Running) return;
            if (!GameData.InCombat) { hauntAt = Mathf.Max(hauntAt, Time.time + 3f); return; }
            if (Time.time < hauntAt || !player.Myself.Alive) return;
            hauntAt = Time.time + HauntEvery;
            EnemyCurses.Erupt(player.transform.position);
        }

        // The area's own fog comes back when the map is over. Another area sets its own.
        private static void Darken(bool dark)
        {
            int scene = SceneManager.GetActiveScene().handle;
            if (!dark)
            {
                if (fog is { } was && was.Scene == scene)
                    (RenderSettings.fog, RenderSettings.fogMode, RenderSettings.fogDensity, RenderSettings.fogStartDistance, RenderSettings.fogEndDistance, RenderSettings.fogColor) = (was.On, was.Mode, was.Density, was.Start, was.End, was.Color);
                fog = null;
                return;
            }
            if (fog == null || fog.Value.Scene != scene)
                fog = (RenderSettings.fog, RenderSettings.fogMode, RenderSettings.fogDensity, RenderSettings.fogStartDistance, RenderSettings.fogEndDistance, RenderSettings.fogColor, scene);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = 5f;
            RenderSettings.fogEndDistance = 22f;
            RenderSettings.fogColor = new Color(.012f, .012f, .025f);
        }

        // --- What clearing one pays -----------------------------------------------------------------------------------------------

        internal static (int Seals, int Essence, int Pieces, DungeonContracts.Grade Grade, int Chest, int Gold) Pay(Map map, int tier, int level)
        {
            float scale = 1f + .25f * tier;
            int seals = Mathf.RoundToInt(new[] { 6f, 11f, 18f }[map.Grade] * (1f + tier / 6f) * (map.Has(Bounty.Seals) ? SealsTimes : 1f));
            int essence = Mathf.RoundToInt(new[] { 8f, 14f, 24f }[map.Grade] * scale * (map.Has(Bounty.Veins) ? VeinsEssence : 1f));
            int pieces = new[] { 2, 3, 4 }[map.Grade] * (map.Has(Bounty.Hoard) ? 2 : 1);
            var grade = new[] { DungeonContracts.Grade.Veteran, DungeonContracts.Grade.Elite, DungeonContracts.Grade.Impossible }[map.Grade];
            int chest = Math.Min(ClearanceCoffer.Best, map.Grade + 2);
            return (seals, essence, pieces, grade, chest, Mathf.RoundToInt((60f + 14f * Math.Max(1, level)) * (1f + .35f * tier) * new[] { 3f, 5f, 8f }[map.Grade]));
        }

        // On top of that every chest holds stat scrolls and one piece better than its others.
        internal static int Scrolls(Map map) => map.Grade + 1;
        internal static (DungeonContracts.Grade Grade, int Rank) Prize(Map map) => map.Grade switch
        {
            0 => (DungeonContracts.Grade.Elite, 4),
            1 => (DungeonContracts.Grade.Impossible, 6),
            _ => (DungeonContracts.Grade.Impossible, 8)
        };

        internal static List<(Item Item, int Quality)> Chest(Map map, string source, int tier, Stats player, int level)
        {
            Func<long> seed = () => UnityEngine.Random.Range(1, 100000);
            var pay = Pay(map, tier, level);
            var prize = Prize(map);
            var best = AreaLoot.Pieces(source, 1, tier, player, level, prize.Grade, seed).FirstOrDefault();
            var items = new List<(Item, int)>();
            if (best != null) items.Add((best, EquipmentFusion.CanFuse(best) && best.RequiredSlot != Item.SlotType.Aura ? EquipmentFusion.StandardQuality(prize.Rank) : 1));
            items.AddRange(AreaLoot.Pieces(source, pay.Pieces + 1, tier, player, level, pay.Grade, seed)
                .Where(item => item.Id != best?.Id).Take(pay.Pieces).Select(item => (item, DungeonContracts.QualityFor(item, pay.Grade))));
            items.AddRange(Enumerable.Range(0, FusionGameplay.StatScrollStats).OrderBy(_ => UnityEngine.Random.value).Take(Scrolls(map))
                .Select(stat => (FusionGameplay.ContractStatScroll(stat, tier), 1)).Where(entry => entry.Item1 != null));
            return items;
        }

        private static string ScrollText(Map map) => Scrolls(map) == 1 ? "a stat scroll" : $"{Scrolls(map)} stat scrolls";

        internal static string Describe(Map map, int tier, int level)
        {
            var pay = Pay(map, tier, level);
            var prize = Prize(map);
            return $"{ClearanceCoffer.Names[pay.Chest]}: an {DungeonContracts.GradeName(prize.Grade)} piece +{prize.Rank}, {pay.Pieces} {DungeonContracts.GradeName(pay.Grade)} pieces, {DungeonContracts.SealName(pay.Seals, tier)}, {ScrollText(map)}, {pay.Essence} essence and {pay.Gold:N0} gold.";
        }

        internal static string Contents(Map map, int tier, int level, int pieces)
        {
            var pay = Pay(map, tier, level);
            return $"{ClearanceCoffer.Names[pay.Chest]}: {DungeonContracts.SealName(pay.Seals, tier)}, {pay.Gold:N0} gold, {pay.Essence} essence, {ScrollText(map)} and {pieces} pieces of gear, one of them +{Prize(map).Rank}.";
        }

        internal static void Cleared(Map map)
        {
            if (map.Has(Bounty.Atlas)) Hand(ItemOf(Any(GameData.PlayerStats, map.Grade + 1)), 1);
        }
    }
}

public sealed partial class AscendantRealmsPlugin
{
    private AscendantRealms.DungeonMaps.Map pickedMap;
    private bool finderMaps;
    private Vector2 mapScroll, mapText;
    private string mapMessage;

    internal void ShowMapsForTest(bool show)
    {
        ShowFinderForTest(show ? AscendantRealms.TravelZones.Find("Krakengard") : null);
        finderMaps = show;
    }

    private void DrawDungeonMaps(Stats player)
    {
        journalText ??= new GUIStyle(detail) { wordWrap = true, alignment = TextAnchor.UpperLeft };
        var slots = AscendantRealms.DungeonMaps.Held(GameData.PlayerInv);
        int tier = AscendantRealms.DungeonContracts.ContractTier;
        Text(new Rect(40, 170, 660, 44), "Maps are a rare find on dungeon bosses, champions and secret bosses. Each opens one dungeon once, with dangers and bounties of its own.", journalText, AtlasBoardSkin.Muted);
        if (slots.Length == 0)
        {
            Text(new Rect(40, 230, 660, 30), "You carry no maps yet.", heading, AtlasBoardSkin.Light);
            return;
        }
        var picked = slots.FirstOrDefault(slot => slot.MyItem.Id == pickedMap?.Id) ?? slots[0];
        pickedMap = AscendantRealms.DungeonMaps.Read(picked.MyItem.Id);
        const float row = 46f;
        mapScroll = GUI.BeginScrollView(new Rect(40, 218, 480, 468), mapScroll, new Rect(0, 0, 460, slots.Length * row));
        try
        {
            for (int i = 0; i < slots.Length; i++)
            {
                var one = AscendantRealms.DungeonMaps.Read(slots[i].MyItem.Id);
                bool on = slots[i] == picked;
                if (GUI.Button(new Rect(0, i * row, 457, 41), GUIContent.none, on ? theme.Action : theme.Tab)) { pickedMap = one; mapMessage = null; mapText = Vector2.zero; }
                Text(new Rect(12, i * row, 300, 41), one.Name, finderRowLabel, on ? AtlasBoardSkin.Ink : AscendantRealms.DungeonMaps.GradeColors[one.Grade]);
                Text(new Rect(318, i * row, 134, 41), AscendantRealms.TravelZones.Find(one.Scene)?.Levels ?? "", finderRowLabel, on ? AtlasBoardSkin.Ink : AtlasBoardSkin.Muted);
            }
        }
        finally { GUI.EndScrollView(); }

        var map = pickedMap;
        const float x = 545, width = 610;
        Text(new Rect(x, 214, width, 32), map.Name, heading, AscendantRealms.DungeonMaps.GradeColors[map.Grade]);
        Text(new Rect(x, 246, width, 24), $"{AscendantRealms.TierLadder.TierName(tier)} · no clock · {(map.Deaths == 1 ? "one death closes it" : $"{map.Deaths} deaths close it")}", detail, AtlasBoardSkin.Light);
        var dangers = AscendantRealms.DungeonMaps.DangerLines(map).ToArray();
        var bounties = AscendantRealms.DungeonMaps.BountyLines(map).ToArray();
        float Height(string text) => journalText.CalcHeight(new GUIContent(text), width - 34);
        float total = 60 + dangers.Concat(bounties).Sum(line => Height(line) + 5);
        mapText = GUI.BeginScrollView(new Rect(x, 276, width, 268), mapText, new Rect(0, 0, width - 20, total));
        try
        {
            float y = 0;
            void Lines(string title, Color color, string[] lines)
            {
                Text(new Rect(0, y, width - 20, 24), title, detail, color);
                y += 24;
                foreach (string line in lines)
                {
                    float high = Height(line);
                    Text(new Rect(10, y, width - 34, high), line, journalText, AtlasBoardSkin.Light);
                    y += high + 5;
                }
                y += 6;
            }
            Lines("Dangers", new Color(1f, .5f, .42f), dangers);
            Lines("Bounties", new Color(.6f, .92f, .5f), bounties);
        }
        finally { GUI.EndScrollView(); }
        Text(new Rect(x, 550, width, 42), AscendantRealms.DungeonMaps.Describe(map, tier, player.Level), journalText, AtlasBoardSkin.Gold);
        var area = AscendantRealms.TravelZones.Find(map.Scene);
        string blocked = AscendantRealms.DungeonRuns.Block(area, AscendantRealms.DungeonRuns.Kind.Timed);
        if (blocked == null && !AscendantRealms.TierLadder.NearLevel(map.Scene, player) && !AscendantRealms.LevelSync.Active) blocked = "This dungeon is far below your level. Turn on Level sync under Heroic to open the map.";
        bool gui = GUI.enabled;
        GUI.enabled = gui && blocked == null;
        if (GUI.Button(new Rect(x, 600, 180, 36), "Open the map", theme.Action) && dungeonFinder.TryRun(player, area, AscendantRealms.DungeonRuns.Kind.Timed, map.Twists, out mapMessage, null, map))
        {
            AscendantRealms.DungeonMaps.Spend(picked);
            pickedMap = null;
            open = false;
        }
        GUI.enabled = gui;
        int essence = AscendantRealms.EquipmentEnchantments.CountEssence(GameData.PlayerInv), reroll = AscendantRealms.DungeonMaps.RerollCost(map), raise = AscendantRealms.DungeonMaps.RaiseCost(map);
        if (GUI.Button(new Rect(x + 190, 600, 200, 36), $"Reroll · {reroll} essence", theme.Tab) && AscendantRealms.DungeonMaps.Reroll(picked, out mapMessage)) pickedMap = AscendantRealms.DungeonMaps.Read(picked.MyItem.Id);
        if (raise > 0 && GUI.Button(new Rect(x + 400, 600, 210, 36), $"Raise grade · {raise} essence", theme.Tab) && AscendantRealms.DungeonMaps.Raise(picked, out mapMessage)) pickedMap = AscendantRealms.DungeonMaps.Read(picked.MyItem.Id);
        Text(new Rect(x, 644, width, 42), mapMessage ?? blocked ?? $"You carry {essence} essence. Opening takes you to the entrance and uses up the map.", journalText, AtlasBoardSkin.Muted);
    }
}
