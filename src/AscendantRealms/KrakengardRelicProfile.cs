using System;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal readonly struct KrakengardRelicProfile
    {
        private enum Role { Boarding, Guard, Tidecraft, Hex, Scout, Channel }
        private static readonly Role[] Roles =
        {
            Role.Boarding, Role.Guard, Role.Tidecraft, Role.Hex, Role.Scout, Role.Guard, Role.Channel, Role.Hex,
            Role.Scout, Role.Guard, Role.Hex, Role.Tidecraft, Role.Boarding, Role.Scout, Role.Channel
        };
        private static readonly Color32[] Enamel =
        {
            new Color32(33, 155, 159, 255), new Color32(118, 167, 224, 255), new Color32(110, 178, 98, 255),
            new Color32(167, 108, 206, 255), new Color32(219, 118, 68, 255), new Color32(227, 181, 81, 255),
            new Color32(106, 222, 172, 255), new Color32(102, 122, 224, 255), new Color32(191, 157, 97, 255),
            new Color32(177, 201, 164, 255), new Color32(179, 110, 180, 255), new Color32(92, 161, 133, 255),
            new Color32(219, 105, 94, 255), new Color32(238, 203, 140, 255), new Color32(91, 188, 227, 255)
        };
        private static readonly string[] Titles = { "Boarding", "Bulwark", "Tidecraft", "Hexguard", "Skirmish", "Channeling" };
        private static readonly string[] Makers =
        {
            "Keelbreaker", "Breakwater", "Reefglass", "Archive Seal", "Galley Hook", "Lockwarden", "Spirit Lantern",
            "Storm Script", "Salt Fang", "Banner Guard", "Tide Rune", "Kelp Thread", "Iron Watch", "Deadeye", "Sea Spark"
        };
        private static readonly Role[] TombRoles =
        {
            Role.Hex, Role.Channel, Role.Guard, Role.Channel, Role.Boarding,
            Role.Scout, Role.Tidecraft, Role.Hex, Role.Guard, Role.Scout
        };
        private static readonly string[] TombMakers =
        {
            "Woe's Seal", "Ashwick", "Cinderbone", "Wyland's Lantern", "Barrowguard",
            "Moonlit Trail", "Quiet Vigil", "Furyglass", "Linen Ward", "Silkward"
        };
        private static readonly Role[] BonepitsRoles =
        {
            Role.Hex, Role.Guard, Role.Boarding, Role.Guard,
            Role.Scout, Role.Channel, Role.Tidecraft, Role.Hex
        };
        private static readonly string[] BonepitsMakers =
        {
            "Bloodbane Brand", "Ossuary Seal", "Dustcut", "Ironrib Plate",
            "Rotwood Fletching", "Gravewatch Cadence", "Marrow Conduit", "Ashen Sigil"
        };
        private static readonly int[] TierMaterials = { 0, 0, 1, 1, 1, 2, 2, 2, 3, 3 };
        private static readonly int[] AlternateMaterials = { 0, 1, 0, 2, 2, 1, 3, 3, 2, 3 };

        internal readonly int Family, Tier, Entry, Basis;
        internal readonly bool Boss, IslandTomb, Bonepits;
        internal KrakengardRelicProfile(int family, int tier, int entry, int basis, bool boss,
            bool islandTomb = false, bool bonepits = false)
        {
            Family = family;
            Tier = tier;
            Entry = entry;
            Basis = basis;
            Boss = boss;
            IslandTomb = islandTomb;
            Bonepits = bonepits;
        }

        private Role Specialty => (Bonepits ? BonepitsRoles : IslandTomb ? TombRoles : Roles)[Family];
        private string Maker => (Bonepits ? BonepitsMakers : IslandTomb ? TombMakers : Makers)[Family];
        internal Color Accent => Color.Lerp(Bonepits ? Color.Lerp(Enamel[Family], new Color(.84f, .43f, .15f), .6f)
            : IslandTomb ? Color.Lerp(Enamel[Family], new Color(.52f, .29f, .78f), .55f)
            : Enamel[Family], RareLootBeam.ColorFor(Tier),
            .10f + .07f * ((Entry + Tier) % 4));
        internal int ArtStyle => Bonepits ? (Tier + (Boss ? 1 : 0) >= 7 ? 7 : 6)
            : IslandTomb ? (Tier + (Family + Entry) % 3 >= 7 ? 5 : 4)
            : (Family + Entry + Tier) % 3 == 0 ? AlternateMaterials[Tier - 1] : TierMaterials[Tier - 1];
        internal int Mark => 1 + Family + 15 * Entry;
        internal bool Reverse => (Family + Tier + Entry) % 4 == 2;
        internal string Notes => $"{Maker} · {Titles[(int)Specialty]}";

        internal void Apply(Item item)
        {
            // Trade small amounts of the existing budget between native stats. The tier's standard AC/HP ramp stays dominant.
            int training = 1 + (Tier - 1) / 3 + (Boss ? 1 : 0);
            int signature = 1 + (Family + Tier + Entry * 2) % 4;
            int vitality = 2 * training + signature;
            int power = item.WeaponDmg > 0 ? Math.Max(1, (item.WeaponDmg + 9) / 20) : 0;
            switch (Specialty)
            {
                case Role.Boarding:
                    item.WeaponDmg += power;
                    item.Str += training;
                    item.Dex += signature;
                    item.Mana = Math.Max(0, item.Mana - vitality);
                    break;
                case Role.Guard:
                    item.AC += training;
                    item.HP += vitality;
                    item.End += signature;
                    item.WeaponDmg = Math.Max(item.WeaponDmg > 0 ? 1 : 0, item.WeaponDmg - power);
                    break;
                case Role.Tidecraft:
                    item.Wis += training;
                    item.Mana += vitality;
                    item.PR += signature;
                    item.HP = Math.Max(1, item.HP - vitality / 2);
                    break;
                case Role.Hex:
                    item.Int += training;
                    item.VR += training + signature;
                    item.MR += training;
                    item.HP = Math.Max(1, item.HP - vitality / 2);
                    break;
                case Role.Scout:
                    item.Agi += training;
                    item.Dex += signature;
                    item.ER += training;
                    if (item.IsBow && item.BowRange > 0) item.BowRange += Tier >= 7 ? 2 : 1;
                    else if (item.WeaponDly > 0f && power > 0) item.WeaponDly *= .97f;
                    break;
                case Role.Channel:
                    item.Cha += signature;
                    item.Wis += training;
                    item.Mana += vitality;
                    if (item.IsWand && item.WandRange > 0) item.WandRange += 1;
                    else if (item.Instrument) item.HarmonyMod += .002f * training;
                    break;
            }
            // The maker's secondary specialization also separates drops within the same slot and broad role.
            item.MR += (Family + Entry) % 3;
            item.ER += (Family / 3 + Entry) % 3;
            item.PR += (Family / 9 + Entry * 2) % 3;
            item.VR += Entry % 4;
        }

        internal void ApplyProc(Item item)
        {
            bool bracer = item.RequiredSlot == Item.SlotType.Bracer;
            if ((IslandTomb || Bonepits) && item.IsWand) { item.WandEffect = null; item.WandProcChance = 0; }
            if ((IslandTomb || Bonepits) && item.IsBow) { item.BowEffect = null; item.BowProcChance = 0; }
            if (!Boss || (item.WeaponDmg <= 0 && !bracer) || item.Instrument) return;
            float chance = 3 + Tier / 3 + (Entry % 3 == 2 ? 1 : 0);
            if (item.IsWand && item.WandEffect != null)
            {
                item.WandProcChance = Mathf.Min(100f, item.WandProcChance + 1 + Tier / 5);
                return;
            }
            if (item.IsBow && item.BowEffect != null)
            {
                item.BowProcChance = Mathf.Min(100f, item.BowProcChance + 1 + Tier / 5);
                return;
            }
            var spells = GameData.SpellDatabase?.SpellDatabase;
            if (spells == null) return;
            var damageType = Specialty == Role.Hex || Specialty == Role.Channel ? GameData.DamageType.Void
                : Specialty == Role.Tidecraft ? GameData.DamageType.Poison
                : Specialty == Role.Guard || Specialty == Role.Scout ? GameData.DamageType.Elemental : GameData.DamageType.Magic;
            bool heal = bracer && (Specialty == Role.Guard || Specialty == Role.Tidecraft || Specialty == Role.Channel);
            bool SimpleEffect(Spell spell) => spell != null
                && (heal ? spell.Type == Spell.SpellType.Heal && spell.HP > 0 && spell.Mana == 0
                    && spell.PercentManaRestoration == 0 && spell.LevelScaledManaRestoration == 0f
                    : spell.Type == Spell.SpellType.Damage && spell.TargetDamage > 0)
                && spell.StatusEffectToApply == null && !spell.Lifetap && !spell.RootTarget && !spell.StunTarget
                && !spell.FearTarget && !spell.CharmTarget && !spell.GroupEffect && !spell.InflictOnSelf
                && !spell.SelfOnly && !spell.HardcodedUseCase && !spell.WornEffect;
            var source = spells.Where(SimpleEffect).OrderBy(spell => heal ? spell.SpellName != "Minor Healing" : spell.MyDamageType != damageType)
                .ThenBy(spell => spell.RequiredLevel).FirstOrDefault();
            if (source == null) return;
            var proc = UnityEngine.Object.Instantiate(source);
            proc.hideFlags = HideFlags.HideAndDontSave;
            proc.Id = item.Id + "_proc";
            int amount = bracer ? 4 + 2 * Tier : Math.Max(2, Mathf.RoundToInt(item.WeaponDmg * (.38f + .023f * Tier)));
            proc.SpellName = Maker + (heal ? " Mending" : " Strike");
            if (!heal) proc.MyDamageType = damageType;
            proc.TargetDamage = heal ? 0 : amount;
            proc.TargetHealing = heal ? amount : 0;
            proc.HP = heal ? amount : 0;
            proc.CasterHealing = 0;
            proc.NoResonate = true;
            proc.SpellDesc = heal ? $"Restores {amount} health." : $"Deals {amount} {damageType.ToString().ToLowerInvariant()} damage.";
            if (item.IsWand) { item.WandEffect = proc; item.WandProcChance = chance; }
            else if (item.IsBow) { item.BowEffect = proc; item.BowProcChance = chance; }
            else { item.WeaponProcOnHit = proc; item.WeaponProcChance = bracer ? chance - 1 : chance; }
        }
    }
}
