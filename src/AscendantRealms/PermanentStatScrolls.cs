using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private const string StatScrollPrefix = "ar_stat_scroll_";
        internal const float StatScrollBaseChance = .0224f;
        private const int CoreStatCount = (int)AtlasStat.Charisma - (int)AtlasStat.Strength + 1;
        private const int MaxStatScrollTier = 10;
        private static readonly int[] StatScrollAwards = { 1, 2, 3, 4, 5, 6, 8, 10, 12, 15, 20 };
        // For a short while scrolls gave 8 to 18. One being read while the game closed was written down with what it gave then.
        private static int EarlierScrollAward(int tier) => 8 + 2 * (tier / 2);
        // Strength, Endurance, Dexterity, Agility, Intelligence, Wisdom, Charisma.
        private static readonly float[] StatScrollHues = { .015f, .115f, .34f, .49f, .61f, .77f, .91f };
        private readonly Item[] statScrolls = new Item[CoreStatCount * (MaxStatScrollTier + 1)];
        private Color32[] statScrollArt;
        private string statScrollProfile;
        private int[] statScrollTotals;
        private float nextStatScrollRecovery;
        private bool savingStatScroll, statScrollSaved;

        internal static bool TryStatScroll(string id, out int index)
        {
            return TryStatScroll(id, out index, out _);
        }

        internal static bool TryStatScroll(string id, out int index, out int tier)
        {
            index = tier = -1;
            if (id == null || !id.StartsWith(StatScrollPrefix, StringComparison.Ordinal)) return false;
            string key = id.Substring(StatScrollPrefix.Length);
            int tierSeparator = key.IndexOf("_t", StringComparison.Ordinal);
            string statText = tierSeparator < 0 ? key : key.Substring(0, tierSeparator);
            if (!int.TryParse(statText, NumberStyles.None, CultureInfo.InvariantCulture, out index)
                || index < 0 || index >= CoreStatCount) return false;
            if (tierSeparator < 0) { tier = 0; return true; } // Existing scroll IDs remain Tier 0.
            string tierText = key.Substring(tierSeparator + 2);
            if (!int.TryParse(tierText, NumberStyles.None, CultureInfo.InvariantCulture, out tier)
                || tier < 1 || tier > MaxStatScrollTier) { index = tier = -1; return false; }
            return true;
        }

        internal static int StatScrollAward(int tier) => StatScrollAwards[Mathf.Clamp(tier, 0, MaxStatScrollTier)];

        private static AtlasStat ScrollStat(int index) => AtlasStat.Strength + index;

        // For contract rewards and the seal shop.
        internal const int StatScrollStats = CoreStatCount;
        internal static string StatScrollStatName(int index) => ScrollStat(index).ToString();
        internal static Item ContractStatScroll(int index, int tier) => active?.StatScroll(index, tier);

        private Item StatScroll(int index, int tier = 0)
        {
            tier = Mathf.Clamp(tier, 0, MaxStatScrollTier);
            int cacheIndex = tier * CoreStatCount + index;
            if (statScrolls[cacheIndex] != null)
            {
                if (statScrolls[cacheIndex].ItemIcon == null)
                    statScrolls[cacheIndex].ItemIcon = MakeStatScrollIcon(index, statScrolls[cacheIndex].ItemName);
                return statScrolls[cacheIndex];
            }
            var item = ScriptableObject.CreateInstance<Item>();
            item.hideFlags = HideFlags.HideAndDontSave;
            int award = StatScrollAward(tier);
            string tierLabel = tier == 0 ? "" : $" (T{tier})";
            item.name = item.ItemName = $"Stat Scroll: {ScrollStat(index)} +{award}{tierLabel}";
            item.Id = StatScrollPrefix + index.ToString(CultureInfo.InvariantCulture)
                + (tier == 0 ? "" : "_t" + tier.ToString(CultureInfo.InvariantCulture));
            item.ItemIcon = MakeStatScrollIcon(index, item.ItemName);
            item.Classes = new List<Class>();
            item.Stackable = true;
            item.PlayerCannotSell = true;
            item.Lore = $"Right-click in your inventory to permanently gain +{award} {ScrollStat(index)}."
                + (tier == 0 ? " Normal mode scroll." : $" Dropped at Heroic Tier {tier}.");
            return statScrolls[cacheIndex] = item;
        }

        private const int StatScrollIconSize = 64;

        private Sprite MakeStatScrollIcon(int index, string name)
        {
            var native = NativeScrollIcon();
            if (native == null) return null;
            statScrollArt ??= ReadStatScrollArt(native);
            var pixels = new Color32[statScrollArt.Length];
            for (int i = 0; i < pixels.Length; i++)
            {
                var original = statScrollArt[i];
                if (original.a == 0) continue;
                Color.RGBToHSV(original, out _, out _, out float value);
                Color tint = Color.HSVToRGB(StatScrollHues[index], Mathf.Lerp(.76f, .27f, value * value), value);
                tint.a = original.a / 255f;
                pixels[i] = tint;
            }
            var texture = new Texture2D(StatScrollIconSize, StatScrollIconSize, TextureFormat.RGBA32, false)
            {
                name = name, hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            var icon = Sprite.Create(texture, new Rect(0, 0, StatScrollIconSize, StatScrollIconSize), new Vector2(.5f, .5f),
                64f, 0, SpriteMeshType.FullRect);
            icon.name = name;
            icon.hideFlags = HideFlags.HideAndDontSave;
            return icon;
        }

        private static Color32[] ReadStatScrollArt(Sprite source)
        {
            var uv = source.uv;
            var low = new Vector2(uv.Min(point => point.x), uv.Min(point => point.y));
            var high = new Vector2(uv.Max(point => point.x), uv.Max(point => point.y));
            var previous = RenderTexture.active;
            var target = RenderTexture.GetTemporary(StatScrollIconSize, StatScrollIconSize, 0, RenderTextureFormat.ARGB32);
            var readable = new Texture2D(StatScrollIconSize, StatScrollIconSize, TextureFormat.RGBA32, false);
            try
            {
                // Native sprite atlases can be GPU-only and contain other icons outside these UVs.
                Graphics.Blit(source.texture, target, high - low, low);
                RenderTexture.active = target;
                readable.ReadPixels(new Rect(0, 0, StatScrollIconSize, StatScrollIconSize), 0, 0, false);
                return readable.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.Destroy(readable);
            }
        }

        private void InstallStatScrollHooks()
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemIcon), nameof(ItemIcon.OnPointerUp)),
                prefix: PatchMethod(nameof(FindStatScrollClick)), postfix: PatchMethod(nameof(ReadStatScrollClick)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(GameData), nameof(GameData.SaveData)),
                postfix: PatchMethod(nameof(ObserveStatScrollSave)));
        }

        private static void FindStatScrollClick(ItemIcon __instance, PointerEventData __0,
            bool ___rButton, float ___rightClickDownTime, out Item __state)
        {
            __state = null;
            if (active == null || __0.button != PointerEventData.InputButton.Right || !___rButton
                || ___rightClickDownTime >= 20f || __instance.DisplayOnly || __instance.dragging
                || GameData.HighlightedItem != __instance || !TryStatScroll(__instance.MyItem?.Id, out _)
                || GameData.PlayerInv?.StoredSlots.Contains(__instance) != true) return;
            __state = __instance.MyItem;
        }

        private static void ReadStatScrollClick(ItemIcon __instance, Item __state)
        {
            if (__state != null && __instance.MyItem == __state
                && TryStatScroll(__state.Id, out int index, out int tier))
                active?.ReadStatScroll(GameData.PlayerStats, __instance, index, tier);
        }

        private static void ObserveStatScrollSave(bool __result)
        {
            if (active?.savingStatScroll == true) active.statScrollSaved |= __result;
        }

        internal static bool StatScrollDrops(int tier, float roll) =>
            roll < HeroicRewards.BoostDropChance(StatScrollBaseChance, tier);

        private void DropBonusScrolls(LootTable loot, Inventory inventory, int slots, int mobLevel)
        {
            int tier = HeroicRewards.ActiveTier;
            TryDropUniversalSpellScroll(loot, inventory, slots, mobLevel, tier, UnityEngine.Random.value);
            TryDropStatScroll(loot, inventory, slots, tier, UnityEngine.Random.value);
            DropSpellExperienceScroll(loot, inventory, slots, tier, UnityEngine.Random.value);
        }

        internal bool TryDropStatScroll(LootTable loot, Inventory inventory, int slots, int tier, float roll)
        {
            if (!StatScrollDrops(tier, roll) || loot.ActualDrops.Count != loot.ActualDropsQual.Count) return false;
            int stat = UnityEngine.Random.Range(0, CoreStatCount);
            var item = StatScroll(stat, tier);
            if (loot.ActualDrops.Count < slots)
            {
                AddLoot(loot, item);
                return true;
            }
            if (inventory?.AddItemToInv(item, 1) != true) return false;
            LogSpellProgress($"{item.ItemName} was added to your Spells bag.");
            return true;
        }

        private static string StatScrollPath(Stats player)
        {
            string path = FusionTestSession.StoragePath(player);
            return path == null ? null : path + ".stat-scrolls";
        }

        internal static int PermanentScrollAttribute(Stats player, AtlasStat stat)
        {
            int index = stat - AtlasStat.Strength;
            var game = active;
            if (game == null || index < 0 || index >= CoreStatCount || !FusionTestSession.IsActive(player)) return 0;
            string path = StatScrollPath(player);
            if (path == null) return 0;
            if (game.statScrollProfile != path)
            {
                game.statScrollProfile = path;
                game.statScrollTotals = null;
                try { game.statScrollTotals = LoadStatScrollTotals(path); }
                catch (Exception exception) when (IsStatScrollStorageError(exception))
                {
                    Debug.LogError("[AscendantRealms] Could not load permanent stat scrolls. " + exception);
                }
            }
            return game.statScrollTotals?[index] ?? 0;
        }

        private static int[] LoadStatScrollTotals(string path) =>
            File.Exists(path) ? ReadStatScrollFields(path, CoreStatCount) : new int[CoreStatCount];

        private static int[] ReadStatScrollFields(string path, int count)
        {
            var fields = File.ReadAllText(path).TrimEnd('\r', '\n').Split('\t');
            var values = new int[count];
            if (fields.Length != count) throw new InvalidDataException("Unexpected stat scroll record length.");
            for (int i = 0; i < fields.Length; i++)
                if (!int.TryParse(fields[i], NumberStyles.None, CultureInfo.InvariantCulture, out values[i]))
                    throw new InvalidDataException("Invalid stat scroll record.");
            return values;
        }

        private static void WriteStatScrollFields(string path, params int[] values)
        {
            string temporary = path + ".pending";
            try
            {
                using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(file))
                {
                    writer.WriteLine(string.Join("\t", values.Select(value => value.ToString(CultureInfo.InvariantCulture))));
                    writer.Flush();
                    file.Flush(true);
                }
                AtomicSidecar.Replace(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        private static bool IsStatScrollStorageError(Exception exception) => exception is IOException
            || exception is InvalidDataException || exception is UnauthorizedAccessException || exception is OverflowException;

        private static bool ReadyForStatScroll(Stats player) =>
            ReadyForSkillRebirth(player) && player.Myself.MySpells?.isCasting() != true;

        private void ReadStatScroll(Stats player, ItemIcon slot, int index, int tier)
        {
            if (!ReadyForStatScroll(player))
            {
                LogSpellProgress("Read stat scrolls out of combat with an empty cursor.");
                return;
            }
            string path = StatScrollPath(player);
            if (path == null) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                {
                    string receipt = path + ".receipt";
                    if (File.Exists(receipt))
                    {
                        CompleteStatScroll(player, path, receipt);
                        return;
                    }
                    int prior = LoadStatScrollTotals(path)[index];
                    int award = StatScrollAward(tier);
                    if (prior > int.MaxValue - award) throw new OverflowException("Stat scroll total overflow.");
                    int count = StatScrollStacks(GameData.PlayerInv, index, tier).Sum(stack => stack.Quantity);
                    if (count < 1 || slot.Quantity < 1) return;
                    WriteStatScrollFields(receipt, index, tier, award, prior, count);
                    CompleteStatScroll(player, path, receipt, slot);
                }
            }
            catch (Exception exception) when (IsStatScrollStorageError(exception))
            {
                Debug.LogError("[AscendantRealms] Could not complete a stat scroll. " + exception);
                LogSpellProgress("The stat scroll could not finish. Check the game log.");
            }
        }

        private static IEnumerable<ItemIcon> StatScrollStacks(Inventory inventory, int index, int tier) =>
            inventory.StoredSlots.Where(slot => slot != null && slot.Quantity > 0
                && TryStatScroll(slot.MyItem?.Id, out int found, out int foundTier)
                && found == index && foundTier == tier);

        private void CompleteStatScroll(Stats player, string path, string receipt, ItemIcon chosen = null)
        {
            string[] fields = File.ReadAllText(receipt).TrimEnd('\r', '\n').Split('\t');
            int index, tier, award, prior, originalCount;
            if (fields.Length == 3) // Recover receipts written by earlier builds.
            {
                int[] legacy = ReadStatScrollFields(receipt, 3);
                index = legacy[0]; tier = 0; award = 1; prior = legacy[1]; originalCount = legacy[2];
            }
            else if (fields.Length == 5)
            {
                int[] record = ReadStatScrollFields(receipt, 5);
                index = record[0]; tier = record[1]; award = record[2]; prior = record[3]; originalCount = record[4];
            }
            else throw new InvalidDataException("Invalid stat scroll receipt.");
            if (index < 0 || index >= CoreStatCount || tier < 0 || tier > MaxStatScrollTier
                || award != StatScrollAward(tier) && award != EarlierScrollAward(tier) || prior < 0 || originalCount < 1)
                throw new InvalidDataException("Invalid stat scroll receipt.");
            int next = checked(prior + award);
            int[] totals = LoadStatScrollTotals(path);
            if (totals[index] != next)
            {
                if (totals[index] != prior) throw new InvalidDataException("Saved stats do not match the stat scroll receipt.");
                var inventory = GameData.PlayerInv;
                var stacks = StatScrollStacks(inventory, index, tier).ToArray();
                int count = stacks.Sum(stack => stack.Quantity);
                if (count == originalCount) SaveStatScrollDebit(inventory, chosen ?? stacks[0]);
                else if (count != originalCount - 1) throw new InvalidDataException("Saved scrolls do not match the stat scroll receipt.");
                totals[index] = next;
                WriteStatScrollFields(path, totals);
            }
            statScrollProfile = path;
            statScrollTotals = totals;
            File.Delete(receipt);
            if (GameData.PlayerStatDisp != null) GameData.PlayerStatDisp.UpdateDisplayStats();
            else player.CalcStats();
            LogSpellProgress($"{ScrollStat(index)} permanently increased by {award}. Total from stat scrolls: +{next}.");
        }

        private void SaveStatScrollDebit(Inventory inventory, ItemIcon slot)
        {
            var item = slot.MyItem;
            int quantity = slot.Quantity;
            try
            {
                if (quantity == 1) slot.MyItem = inventory.Empty;
                slot.Quantity = Math.Max(1, quantity - 1);
                slot.UpdateSlotImage();
                statScrollSaved = false;
                savingStatScroll = true;
                try { GameData.GM.SaveGameData(false); }
                finally { savingStatScroll = false; }
                if (!statScrollSaved) throw new IOException("The game did not confirm the stat scroll save.");
            }
            catch
            {
                if (!statScrollSaved)
                {
                    slot.MyItem = item;
                    slot.Quantity = quantity;
                    slot.UpdateSlotImage();
                }
                throw;
            }
        }

        private void ResumePendingStatScroll(Stats player)
        {
            if (Time.unscaledTime < nextStatScrollRecovery) return;
            nextStatScrollRecovery = Time.unscaledTime + 2f;
            if (!ReadyForStatScroll(player)) return;
            string path = StatScrollPath(player);
            if (path == null) return;
            string receipt = path + ".receipt";
            if (!File.Exists(receipt)) return;
            try
            {
                using (var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                    if (File.Exists(receipt)) CompleteStatScroll(player, path, receipt);
            }
            catch (Exception exception) when (IsStatScrollStorageError(exception))
            {
                nextStatScrollRecovery = Time.unscaledTime + 30f;
                Debug.LogError("[AscendantRealms] Could not recover the stat scroll. " + exception);
            }
        }
    }
}
