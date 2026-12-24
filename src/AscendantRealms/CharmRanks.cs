using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace AscendantRealms
{
    // Charms have no ordinary stats: they raise how much a character gains from each attribute, which Erenshor reads without
    // looking at the charm's rank. While the game adds up the worn charm, or shows any charm, its values are those of its rank.
    // A class of its own, because Harmony keeps one saved state for all patches of a class on the same method.
    internal static class CharmRanks
    {
        private static readonly string[] CharmAttributes = { "Str", "End", "Dex", "Agi", "Int", "Wis", "Cha" };
        private static readonly FieldInfo[] CharmScaling = CharmAttributes.Select(name => AccessTools.Field(typeof(Item), name + "Scaling"))
            .Concat(new[] { AccessTools.Field(typeof(Item), "MitigationScaling"), AccessTools.Field(typeof(Item), "ResistScaling") }).ToArray();
        private static readonly FieldInfo[] ClassScaling = CharmAttributes.Select(name => AccessTools.Field(typeof(Class), name + "Benefit")).ToArray();
        private static readonly FieldInfo[] SpentScaling = CharmAttributes.Select(name => AccessTools.Field(typeof(Stats), name + "ScaleSpent")).ToArray();
        // Erenshor's own limit for class, charm and spent points together.
        internal const int ScalingLimit = 40;

        private static HarmonyMethod PatchMethod(string name) => new HarmonyMethod(AccessTools.DeclaredMethod(typeof(CharmRanks), name));

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Inventory), "UpdateInvStats"),
                prefix: PatchMethod(nameof(WearCharmRank)), finalizer: PatchMethod(nameof(RestoreCharm)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "DisplayItem"),
                prefix: PatchMethod(nameof(ShowCharmRank)), finalizer: PatchMethod(nameof(RestoreCharm)));
        }

        internal static bool IsCharm(Item item) => item != null && item.RequiredSlot == Item.SlotType.Charm;
        internal static bool HasScaling(Item item) => CharmScaling.Any(field => (float)field.GetValue(item) > 0f);

        // Every rank adds 1 to each stat the charm has. A share of values this small would leave most ranks without any gain.
        internal static float CharmValue(float value, int rank) => value <= 0f || rank <= 0 ? value : value + rank;

        private static void WearCharmRank(Inventory __instance, out (Item Item, float[] Values) __state)
        {
            __state = default;
            if (__instance != GameData.PlayerInv || __instance.CharmSlot == null) return;
            __state = GrowCharm(__instance.CharmSlot.MyItem, __instance.CharmSlot.Quantity, GameData.PlayerStats);
        }

        private static void ShowCharmRank(Item __0, int __2, out (Item Item, float[] Values) __state) => __state = GrowCharm(__0, __2, null);

        private static (Item, float[]) GrowCharm(Item charm, int quality, Stats wearer)
        {
            int rank = EquipmentFusion.RankOf(quality);
            if (!IsCharm(charm) || rank <= 0) return default;
            var values = CharmScaling.Select(field => (float)field.GetValue(charm)).ToArray();
            for (int i = 0; i < values.Length; i++)
            {
                float grown = CharmValue(values[i], rank);
                // A rank never takes the wearer over the game's limit.
                if (wearer?.CharacterClass != null && i < CharmAttributes.Length)
                    grown = Math.Max(values[i], Math.Min(grown, ScalingLimit - Convert.ToInt32(ClassScaling[i].GetValue(wearer.CharacterClass)) - Convert.ToInt32(SpentScaling[i].GetValue(wearer))));
                CharmScaling[i].SetValue(charm, grown);
            }
            return (charm, values);
        }

        private static void RestoreCharm((Item Item, float[] Values) __state)
        {
            if (__state.Item == null || __state.Values == null) return;
            for (int i = 0; i < CharmScaling.Length; i++) CharmScaling[i].SetValue(__state.Item, __state.Values[i]);
        }
    }
}
