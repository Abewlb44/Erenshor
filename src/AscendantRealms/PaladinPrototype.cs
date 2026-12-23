using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        internal enum PaladinArt
        {
            Rampart, Verdict, Syzygy, Dawnseal, IronVigil, SlashAndBash, MoonlitReach, Judgment,
            FaithAegis, EclipseFocus, MeasuredMercy, Consecration, EnduringWard, UnyieldingSentence,
            DawnsBlessing, GraceUnderPressure, AstralOrder, Daybreak, SealOfDawn, HallowedChalice,
            CrescentRiposte, MoonfallCleave, GuardiansResolve, MarchOfTheResolute, PatientOrbit,
            VowOfSteel, ShelterOfSoluna, KeepTheCandle, SilverSanctuary, RestoringVow, SolarReserve,
            CircleOfStone, PiercingLight, LightForTheWounded, SharedSanctuary, MindOfTheFirmament,
            RadiantArsenal, SealOfTheWellspring, EverlastingLight, BalancedOrbit
        }

        private sealed class PaladinArtInfo
        {
            internal readonly string Name, Branch, Icon;
            internal readonly int Mana;
            internal readonly float Recharge, Cast, Range;
            internal PaladinArtInfo(string name, string branch, string icon, int mana, float recharge, float cast, float range)
            {
                Name = name; Branch = branch; Icon = icon; Mana = mana;
                Recharge = recharge; Cast = cast; Range = range;
            }
        }

        private static readonly PaladinArtInfo[] PaladinArts =
        {
            new PaladinArtInfo("Last Rampart", "Bastion of Soluna", "Shield Bash", 58, 45, 0, 0),
            new PaladinArtInfo("Judgment of Reckoning", "Oathblade", "Celestial Smite", 60, 38, 0, 4),
            new PaladinArtInfo("Solstice Whirl", "Twin Lights", "Moon Bolt", 45, 18, 0f, 5),
            new PaladinArtInfo("Dawnseal", "Faithguard", "Minor Healing", 70, 50, .45f, 60),
            new PaladinArtInfo("Judgment of the Bulwark", "Shieldbearer", "Shield Bash", 58, 36, .25f, 24),
            new PaladinArtInfo("Slash and Bash", "Vanguard", "Shield Bash", 54, 35, .22f, 4.5f),
            new PaladinArtInfo("Threefold Dawnblade", "Moon Sentinel", "Sever", 34, 14, 0, 4.5f),
            new PaladinArtInfo("Weight of Judgment", "Templar", "Celestial Smite", 63, 43, .30f, 6),
            new PaladinArtInfo("Judgment of the Twin Lights", "Solunarian Covenant", "Moon Bolt", 66, 38, .55f, 30),
            new PaladinArtInfo("Hallowed Edge", "Eclipse Watch", "Smite", 36, 30, 0, 0),
            new PaladinArtInfo("Judgment of Mercy", "Merciful Hand", "Major Healing", 58, 32, .35f, 30),
            new PaladinArtInfo("Consecration", "Sun Herald", "Sunburst", 65, 45, .65f, 22),
            new PaladinArtInfo("Enduring Ward", "Wardkeeper", "Minor Healing", 67, 48, .55f, 27),
            new PaladinArtInfo("Sundering Tide", "Inquisitor", "Stunning Strike", 40, 20, 0, 8),
            new PaladinArtInfo("Dawn’s Blessing", "Dawnkeeper", "Healing", 63, 45, .55f, 22),
            new PaladinArtInfo("Silver Vigil", "Sanctuary", "Protection", 38, 45, .3f, 0),
            new PaladinArtInfo("Bulwark Quake", "Astral Litany", "Shield Bash", 42, 24, 0, 0),
            new PaladinArtInfo("Hammer of Daybreak", "Sunforged", "Sunburst", 65, 45, .55f, 6),
            new PaladinArtInfo("Seal of the Dawn", "Oathsworn", "Celestial Smite", 30, 8, 0, 0),
            new PaladinArtInfo("Hallowed Chalice", "Chalice Keeper", "Minor Healing", 32, 8, 0, 0),
            new PaladinArtInfo("Crescent Riposte", "Bastion of Soluna", "Shield Bash", 57, 38, .25f, 4.5f),
            new PaladinArtInfo("Moonfall Cleave", "Templar", "Celestial Smite", 66, 42, .30f, 5),
            new PaladinArtInfo("Intercession", "Shieldbearer", "Shield Bash", 48, 34, .25f, 14),
            new PaladinArtInfo("Banner of Conviction", "Vanguard", "Minor Protection", 36, 45, .3f, 0),
            new PaladinArtInfo("Patient Orbit", "Moon Sentinel", "Moonburst", 59, 39, .60f, 29),
            new PaladinArtInfo("Vow of Steel", "Oathblade", "Stunning Strike", 47, 32, .15f, 0),
            new PaladinArtInfo("Aegis Breaker", "Faithguard", "Shield Bash", 60, 24, 0f, 4.5f),
            new PaladinArtInfo("Sunspire", "Solunarian Covenant", "Sunburst", 68, 45, .65f, 28),
            new PaladinArtInfo("Silver Sanctuary", "Eclipse Watch", "Minor Protection", 65, 45, .35f, 22),
            new PaladinArtInfo("Absolution", "Merciful Hand", "Major Healing", 57, 34, .45f, 30),
            new PaladinArtInfo("Aura of Dawn", "Sun Herald", "Sunburst", 38, 45, .3f, 0),
            new PaladinArtInfo("Circle of Stone", "Wardkeeper", "Minor Protection", 69, 48, .55f, 25),
            new PaladinArtInfo("Piercing Light", "Inquisitor", "Moon Bolt II", 61, 42, .45f, 25),
            new PaladinArtInfo("Light for the Wounded", "Dawnkeeper", "Healing", 68, 43, .45f, 28),
            new PaladinArtInfo("Shared Sanctuary", "Sanctuary", "Minor Protection", 66, 47, .45f, 30),
            new PaladinArtInfo("Mind of the Firmament", "Astral Litany", "Moon Bolt", 60, 42, .55f, 28),
            new PaladinArtInfo("Radiant Arsenal", "Sunforged", "Sunburst", 64, 44, .25f, 0),
            new PaladinArtInfo("Seal of the Wellspring", "Oathsworn", "Minor Healing", 32, 8, 0, 0),
            new PaladinArtInfo("Everlasting Light", "Chalice Keeper", "Minor Healing", 67, 45, .45f, 27),
            new PaladinArtInfo("Eclipse Parry", "Twin Lights", "Moon Bolt", 40, 24, 0f, 0)
        };
        private const string PaladinSpellPrefix = "ar_paladin_";
        private const string PaladinScrollPrefix = "ar_paladin_scroll_";
        private static readonly Color PaladinGold = new Color(1f, .78f, .33f);
        private readonly Spell[] paladinSpells = new Spell[PaladinArts.Length];
        private readonly Item[] paladinScrolls = new Item[PaladinArts.Length];
        private readonly Dictionary<Character, (float Until, bool Lunar)> paladinMarks =
            new Dictionary<Character, (float, bool)>();
        private readonly Dictionary<Character, float> paladinSunders = new Dictionary<Character, float>();
        private readonly Dictionary<Character, int> paladinSunderStacks = new Dictionary<Character, int>();
        private (Stats Player, Character Target, PaladinArt Art, int Rank, float Start, float End, Vector3 Position, int Scene, Vector3? Ground)? paladinCast;
        private GameObject paladinChargeVisual;
        private int paladinAnimationSequence;
        private (Character Owner, float End, int Charges, int Remaining, int Rank, bool Flank) rampart;
        private (Character Owner, float End) rampartRiposte;
        private (Character Ally, int Rank, bool ResistsGranted, bool ConvictionGranted) dawnseal;

        internal static bool IsPaladin(Stats stats) => stats != null && GameData.ClassDB?.Paladin != null
            && stats.CharacterClass == GameData.ClassDB.Paladin;

        internal static bool PaladinPrototypeActive => IsPaladin(GameData.PlayerStats)
            && FusionTestSession.IsActive(GameData.PlayerStats);

        internal static IReadOnlyList<PaladinArt> PaladinPrototypeArts { get; } =
            new[] { PaladinArt.Rampart, PaladinArt.Verdict, PaladinArt.Syzygy, PaladinArt.Dawnseal };

        internal static IReadOnlyList<PaladinArt> PaladinAvailableArts { get; } =
            Enum.GetValues(typeof(PaladinArt)).Cast<PaladinArt>().ToArray();
        internal static bool IsPaladinCapstone(PaladinArt art) => art >= PaladinArt.CrescentRiposte;

        internal static string PaladinArtName(PaladinArt art) => PaladinArts[(int)art].Name;
        internal static string PaladinBranchName(PaladinArt art) => PaladinArts[(int)art].Branch;
        private static string PaladinKey(PaladinArt art) => "paladin_" + (int)art;
        private static string PaladinUnlockKey(PaladinArt art) => "paladin_unlock_" + (int)art;
        internal int PaladinRank(PaladinArt art) => Rank(PaladinKey(art));

        private static bool DecodePaladin(string id, string prefix, out PaladinArt art)
        {
            art = default;
            if (id == null || !id.StartsWith(prefix, StringComparison.Ordinal)
                || !int.TryParse(id.Substring(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int index)
                || index < 0 || index >= PaladinArts.Length
                || id.Length != prefix.Length + (index < 10 ? 1 : 2)) return false;
            art = (PaladinArt)index;
            return true;
        }

        private static string PaladinMasteryName(string key) =>
            DecodePaladin(key, "paladin_", out var art) ? PaladinArtName(art) : null;

        internal static bool IsPaladinMasteryKey(string key) => DecodePaladin(key, "paladin_", out _);
        internal static bool IsPaladinKeystoneSpell(Spell spell) => DecodePaladin(spell?.Id, PaladinSpellPrefix, out _);

        internal bool OwnPaladinArt(PaladinArt art) => PaladinPrototypeActive
            && worldroot.CurrentAtlas.Owned[PaladinConstellations.ArtBranch(art), PaladinConstellations.ArtNodeOf(art)];

        internal int PaladinPointsAvailable()
        {
            var atlas = worldroot.CurrentAtlas;
            return atlas.Earned - atlas.Spent;
        }

        internal bool UnlockPaladinArt(PaladinArt art) =>
            ChangePaladinAtlas(atlas => atlas.BuyPath(PaladinConstellations.ArtBranch(art), PaladinConstellations.ArtNodeOf(art)));

        internal bool ChangePaladinAtlas(Func<GrandAtlas, bool> change)
        {
            if (!PaladinPrototypeActive) return false;
            bool changed = worldroot.ChangeAtlas(atlas => atlas.IsPaladin && change(atlas));
            if (changed)
            {
                worldroot.Refresh();
                RefreshKeystoneBook();
            }
            return changed;
        }

        internal static GrandAtlas MigratePaladinAtlas(FusionLedger legacy)
        {
            var atlas = new GrandAtlas(paladin: true);
            atlas.SetBudget(GrandAtlas.Cap);
            foreach (var art in PaladinPrototypeArts)
            {
                int branch = PaladinConstellations.ArtBranch(art);
                if (legacy.Copies(PaladinUnlockKey(art)) > 0)
                    atlas.BuyPath(branch, PaladinConstellations.ArtNode);
                else if (legacy.Copies(PaladinStarKey(art)) > 0)
                    atlas.Buy(branch, PaladinConstellations.StarterNode);
            }
            return atlas;
        }

        internal int PaladinScrollCount(PaladinArt art) => PaladinStacks(art).Sum(ScrollQuantity);
        internal Sprite PaladinScrollIcon(PaladinArt art) => PaladinScroll(art).ItemIcon;
        private IEnumerable<ItemIcon> PaladinStacks(PaladinArt art) =>
            BackpackStacks(GameData.PlayerInv).Where(slot => slot.MyItem.Id == PaladinScrollPrefix + (int)art);

        internal bool FusePaladinArt(PaladinArt art, bool all)
        {
            if (!PaladinPrototypeActive) return false;
            bool upgraded = MergePhysicalScrolls(PaladinKey(art), GameData.PlayerInv, PaladinStacks(art), learned: true, all: all);
            if (upgraded)
            {
                LogSpellProgress($"{PaladinArtName(art)} reached fusion rank +{PaladinRank(art)}.");
                RefreshKeystoneBook();
            }
            return upgraded;
        }

        internal Spell PaladinSpell(PaladinArt art)
        {
            int index = (int)art;
            if (paladinSpells[index] != null) return paladinSpells[index];
            var info = PaladinArts[index];
            var spell = ScriptableObject.CreateInstance<Spell>();
            spell.hideFlags = HideFlags.HideAndDontSave;
            spell.Id = PaladinSpellPrefix + index;
            spell.name = spell.SpellName = info.Name;
            spell.Type = IsPaladinAttack(art) ? Spell.SpellType.Damage : Spell.SpellType.Beneficial;
            spell.MyDamageType = PaladinElement(art);
            spell.SpellIcon = VanillaPaladinIcon(art) ?? (IsBladeArt(art) ? BladeArtIcon(art) : null) ?? PaladinKeystoneIcon(art);
            spell.SpellIcon = spell.SpellIcon
                ?? Resources.FindObjectsOfTypeAll<Spell>().FirstOrDefault(candidate => candidate.SpellName == info.Icon)?.SpellIcon
                ?? KeystoneIcon(art == PaladinArt.Syzygy ? 8 : art == PaladinArt.Verdict ? 14 : 6, art == PaladinArt.Dawnseal ? 19 : 18);
            paladinSpells[index] = spell;
            return spell;
        }

        private Item PaladinScroll(PaladinArt art)
        {
            int index = (int)art;
            if (paladinScrolls[index] != null) return paladinScrolls[index];
            var item = ScriptableObject.CreateInstance<Item>();
            item.hideFlags = HideFlags.HideAndDontSave;
            item.Id = PaladinScrollPrefix + index;
            item.name = item.ItemName = "Keystone Scroll: " + PaladinArtName(art);
            item.Lore = "Fuse matching scrolls in the Paladin Grand Atlas.";
            item.ItemIcon = NativeScrollIcon() ?? PaladinSpell(art).SpellIcon;
            item.Classes = new List<Class>();
            if (GameData.ClassDB?.Paladin != null) item.Classes.Add(GameData.ClassDB.Paladin);
            item.RequiredSlot = Item.SlotType.General;
            item.Stackable = true;
            item.PlayerCannotSell = true;
            paladinScrolls[index] = item;
            return item;
        }

        private void DropPaladinScroll(LootTable loot, FusionLedger save)
        {
            var candidates = PaladinAvailableArts.Where(art => EligibleCopy(save, PaladinKey(art))).ToArray();
            if (candidates.Length > 0) AddLoot(loot, PaladinScroll(candidates[UnityEngine.Random.Range(0, candidates.Length)]));
        }

        private static bool IsPaladinAttack(PaladinArt art) =>
            IsBladeArt(art) ? IsBladeAttack(art) : art == PaladinArt.SealOfDawn || IsCelestialWeaponArt(art) || (!IsPaladinSeal(art) && (IsHolyRework(art) ? IsHolyJudgment(art) || art == PaladinArt.KeepTheCandle
                : art is PaladinArt.Verdict or PaladinArt.IronVigil or PaladinArt.MoonlitReach
                or PaladinArt.Judgment or PaladinArt.EclipseFocus or PaladinArt.Consecration or PaladinArt.UnyieldingSentence
                || HasPaladinRole(art) || IsPaladinCapstone(art) && CapstoneAttack(art)));

        private static bool IsPaladinWard(Spell spell) =>
            DecodePaladin(spell?.Id, PaladinSpellPrefix, out var art)
            && !IsHolyRework(art) && (art is PaladinArt.Dawnseal or PaladinArt.EnduringWard
                || !HasPaladinRole(art) && IsPaladinCapstone(art) && CapstoneWard(art));

        private static bool HasPaladinFlatArmor(Spell spell) =>
            DecodePaladin(spell?.Id, PaladinSpellPrefix, out var art)
            && !IsHolyRework(art) && (art == PaladinArt.Rampart
                || PaladinCapstones.ContainsKey(art) && CapstoneBonus(art, active?.PaladinRank(art) ?? 0, CapstonePerk.Armor) > 0
                || art == PaladinArt.Dawnseal && (active?.PaladinRank(art) ?? 0) >= 10);
        private static Item PaladinPrimary => HeroicSlots.EffectiveItem(GameData.PlayerInv?.EquipmentSlots?.FirstOrDefault(slot =>
            slot != null && EquipmentSlotType(slot) == Item.SlotType.Primary));
        private static bool HasPaladinShield => GameData.PlayerInv?.EquipmentSlots?.Any(slot => slot != null
            && EquipmentSlotType(slot) == Item.SlotType.Secondary && slot.MyItem != null && slot.MyItem.Shield) == true;
        private static bool HasPaladinTwoHander => PaladinPrimary is Item weapon
            && weapon.ThisWeaponType == Item.WeaponType.TwoHandMelee && weapon.WeaponDmg > 0;

        // Keystone damage scales with character level, so the base cost does too:
        // 35% at level 1 rising linearly to the full cost at level 35.
        private const float PaladinLevelOneManaShare = .35f;

        internal static float PaladinManaLevelShare(int level) =>
            Mathf.Lerp(PaladinLevelOneManaShare, 1f, Mathf.InverseLerp(1f, 35f, level));

        private static int PaladinLevelMana(int cost, int level) =>
            Mathf.Max(1, Mathf.RoundToInt(cost * PaladinManaLevelShare(level)));

        private static int PaladinMana(PaladinArt art, int rank, Stats player)
        {
            int level = player?.Level ?? 35;
            if (IsPaladinSeal(art))
                return WorldrootGameplay.KeystoneMana(PaladinLevelMana(PaladinArts[(int)art].Mana, level), rank, 95, level, player);
            bool attack = IsPaladinAttack(art);
            int rankTenMana = art switch
            {
                PaladinArt.Verdict => 2200,
                PaladinArt.Syzygy => 2050,
                AegisBreakerArt => 2100,
                PaladinArt.Rampart => 1700,
                PaladinArt.Dawnseal => 1850,
                _ when IsBladeArt(art) => BladeArtRankTenMana(art),
                _ => attack ? 1900 : 1550
            };
            return WorldrootGameplay.KeystoneMana(PaladinLevelMana(Scale(PaladinArts[(int)art].Mana, attack ? 236 : 124), level),
                rank, rankTenMana, level, player);
        }

        private static float PaladinCastTime(PaladinArt art, Stats player)
        {
            float time = PaladinArts[(int)art].Cast;
            return time <= 0f ? 0f : WorldrootGameplay.ApplyTimingCurve(time,
                time * (1f - WorldrootGameplay.CastSpeedReduction(player) / 100f), AtlasStat.CastSpeed, player);
        }

        private static float PaladinRecharge(PaladinArt art, Stats player)
        {
            float recharge = PaladinPacedRecharge(art);
            return WorldrootGameplay.ApplyTimingCurve(recharge, recharge, AtlasStat.Recovery, player);
        }

        private static float PaladinRange(PaladinArt art, Stats player) => art == PaladinArt.Verdict ? 4f
            : EnchantRange(PaladinArts[(int)art].Range, player);

        private float PaladinCooldownRemaining(PaladinArt art) =>
            Math.Max(0, Math.Max(nextAbility, abilityCooldown.TryGetValue(PaladinKey(art), out float deadline) ? deadline : 0) - Time.time);

        private bool PaladinTarget(Stats player, PaladinArt art, Character choice, out Character target)
        {
            target = player.Myself;
            if (!HasPaladinWeaponFor(art)) return false;
            if (IsPaladinSeal(art)) return true;
            if (IsBladeArt(art)) return active?.BladeArtTarget(player, art, choice, out target) == true;
            if (IsCelestialWeaponArt(art))
            {
                target = choice;
                return CanOpenAgainst(target, player.Myself) && Near(player.Myself, target, PaladinRange(art, player)) && Visible(target);
            }
            if (IsHolyRework(art)) return HolyArtTarget(player, art, choice, out target);
            if (IsTwinLightsArt(art)) return TwinLightsTarget(player, art, out target);
            if (IsAegisBreakerArt(art)) return AegisBreakerTarget(player, choice, out target);
            if (HasPaladinRole(art)) return PaladinRoleTarget(player, art, choice, out target);
            if (IsPaladinCapstone(art)) return CapstoneTarget(player, art, choice, out target);
            if (ExtendedPaladinArt(art)) return ExpansionTarget(player, art, choice, out target);
            if (art == PaladinArt.Rampart) return HasPaladinShield;
            if (art == PaladinArt.Verdict && !HasPaladinTwoHander) return false;
            if (art == PaladinArt.Dawnseal)
            {
                if (choice == player.Myself || !Friendly(choice, player.Myself)) return true;
                target = choice;
                return choice.Alive && Near(player.Myself, choice, PaladinRange(art, player)) && Visible(choice);
            }
            target = choice;
            return CanOpenAgainst(choice, player.Myself) && Near(player.Myself, choice, PaladinRange(art, player)) && Visible(choice);
        }

        internal bool CastPaladinArt(PaladinArt art)
        {
            Status = null;
            var player = GameData.PlayerStats;
            if (!OwnPaladinArt(art)) { Status = "Unlock this Paladin keystone in the Grand Atlas."; return false; }
            if (!CanCastKeystone(player) || paladinCast.HasValue || pendingKeystoneCast.HasValue || paladinMarch)
            { Status = "Wait until you can cast again."; return false; }
            if (PaladinCooldownRemaining(art) > 0) { Status = "Ability is cooling down."; return false; }
            if (!HasPaladinWeaponFor(art)) { Status = $"{PaladinArtName(art)} requires {PaladinWeaponRequirement(art)}."; return false; }
            var choice = AsCharacter(GameData.PlayerControl?.CurrentTarget);
            if (!PaladinTarget(player, art, choice, out var target))
            { Status = "Select an eligible target in range and line of sight."; return false; }
            int rank = PaladinRank(art);
            int mana = KeystoneManaNow(art, rank, player);
            if (player.CurrentMana < mana) { Status = $"Requires {mana} mana."; return false; }
            Vector3? ground = art == PaladinArt.Consecration ? ConsecrationPoint(player, choice) : null;
            float seconds = PaladinCastTime(art, player);
            if (seconds > 0f)
            {
                paladinAnimationSequence++;
                paladinCast = (player, target, art, rank, Time.time, Time.time + seconds, player.transform.position,
                    player.gameObject.scene.handle, ground);
                var animator = player.Myself.GetMyAnim();
                animator?.ResetTrigger("CastAtkEnd");
                animator?.SetTrigger("CastAtk");
                paladinChargeVisual = new GameObject("Paladin keystone charge") { hideFlags = HideFlags.DontSave };
                paladinChargeVisual.transform.SetParent(player.Myself.transform, false);
                KeystoneVisuals.PaladinBuildup(art, player.Myself.transform, seconds, paladinChargeVisual.transform);
            }
            else ReleasePaladinArt(player, target, art, rank, mana, ground);
            return true;
        }

        private static bool CastMoved(Stats player, Vector3 start)
        {
#if PALADIN_FIXTURE
            if (PaladinFixtureAnchor) return false;
#endif
            return (player.transform.position - start).sqrMagnitude > .45f * .45f;
        }

        private void UpdatePaladinCast(Stats player)
        {
            UpdatePaladinAuras(player);
            if (paladinMarks.Count > 0)
                foreach (var expired in paladinMarks.Where(entry => entry.Key == null || !entry.Key.Alive || entry.Value.Until <= Time.time)
                    .Select(entry => entry.Key).ToArray()) paladinMarks.Remove(expired);
            if (paladinSunders.Count > 0)
                foreach (var expired in paladinSunders.Where(entry => entry.Key == null || !entry.Key.Alive || entry.Value <= Time.time)
                    .Select(entry => entry.Key).ToArray()) { paladinSunders.Remove(expired); paladinSunderStacks.Remove(expired); }
            if (!paladinCast.HasValue) return;
            var cast = paladinCast.Value;
            if (player != cast.Player || !CanCastKeystone(player) || player.gameObject.scene.handle != cast.Scene
                || CastMoved(player, cast.Position) || !OwnPaladinArt(cast.Art))
            {
                ClearPaladinCast();
                if (player == cast.Player) ShowCastFailure(PaladinArtName(cast.Art) + " was interrupted.");
                return;
            }
            if (Time.time < cast.End) return;
            ClearPaladinCast();
            int mana = KeystoneManaNow(cast.Art, cast.Rank, player);
            if (!PaladinTarget(player, cast.Art, cast.Target, out var target) || player.CurrentMana < mana)
            { ShowCastFailure("The target or casting cost is no longer valid."); return; }
            ReleasePaladinArt(player, target, cast.Art, cast.Rank, mana, cast.Ground);
        }

        private void ClearPaladinCast()
        {
            if (paladinCast is { } cast && cast.Player && cast.Player.Myself)
                cast.Player.Myself.GetMyAnim()?.SetTrigger("CastAtkEnd");
            if (paladinChargeVisual) UnityEngine.Object.Destroy(paladinChargeVisual);
            paladinChargeVisual = null;
            paladinCast = null;
        }

        // Use the Intelligence portion of the native direct and periodic spell formulas.
        private static float PaladinIntelligenceDamage(Stats player, GameData.DamageType school, bool periodic = false)
        {
            if (!IsPaladin(player) || school == GameData.DamageType.Physical) return 0f;
            float coefficient = periodic ? player.Level / 4 : 3f * player.Level / 8f;
            return coefficient * (player.IntScaleMod / 100f) * player.GetCurrentInt();
        }

        private int PaladinDamage(Stats player, PaladinArt art, int rank, bool marked)
        {
            string key = PaladinKey(art);
            float level = Mathf.Clamp(player.Level, 1, 35) / 35f;
            float amount = art == PaladinArt.Verdict ? 6000 * level + PhysicalSpellFlat(player, false)
                : 3200 * level;
            amount += MasteryBonus(MasteryPower(key), healing: false, periodic: false);
            amount += PaladinIntelligenceDamage(player, art == PaladinArt.Verdict ? GameData.DamageType.Physical : PaladinElement(art));
            float school = art == PaladinArt.Verdict ? WorldrootGameplay.PhysicalDamagePercent(player) : 0f;
            var (spellBonus, specific) = WorldrootGameplay.SpellDamageModifiers(player, PaladinSpell(art), periodic: false);
            float payoff = !marked ? 1f : rank >= 10 ? 1.12f : 1.06f;
            return Mathf.Max(1, Mathf.RoundToInt(RankedDamage(amount * (1f + school / 100f)
                * (1f + spellBonus / 100f) * (1f + specific / 100f), rank)
                * payoff * PaladinPace(art) * (1f + RebirthBonuses.DamagePercent(player) / 100f)));
        }

        private bool HasPaladinMark(Character target) => target != null && paladinMarks.TryGetValue(target, out var mark) && mark.Until > Time.time;
        private bool HasSunder(Character target) => target != null && paladinSunders.TryGetValue(target, out float expiry) && expiry > Time.time;
        private static bool PaladinTargetSurvives(Character target) => target != null && target.Alive
            && target.MyStats != null && target.MyStats.CurrentHP > 0;

        private static int BracePercent(int rank) =>
            25 + 4 * Mathf.Clamp(HeroicRewards.ActiveTier, 0, 10) + (rank >= 4 ? 5 : 0);

        private static int RampartBudget(int maxHealth, int rank) =>
            Pct(maxHealth, (rank >= 10 ? 24 : 18) + 14 * Mathf.Clamp(HeroicRewards.ActiveTier, 0, 10));

        private void ReleasePaladinArt(Stats player, Character target, PaladinArt art, int rank, int mana, Vector3? ground = null)
        {
            // Heals look for the cast's Resonance here; hits find the same one.
            var previousResonance = resonanceCast;
            resonanceCast = BeginKeystoneResonance(player, PaladinKey(art), PaladinArtName(art));
            try { ReleasePaladinArtCore(player, target, art, rank, mana, ground); }
            finally { resonanceCast = previousResonance; }
        }

        private void ReleasePaladinArtCore(Stats player, Character target, PaladinArt art, int rank, int mana, Vector3? ground)
        {
            var caster = player.Myself;
            int animation = ++paladinAnimationSequence;
            if (!KeystoneVisuals.PlayPaladinWeaponAnimation(art, caster) && PaladinCastTime(art, player) <= 0f)
            {
                var animator = caster.GetMyAnim();
                animator?.ResetTrigger("CastAtkEnd");
                animator?.SetTrigger("CastAtk");
                Schedule(player, .28f, () =>
                {
                    if (animation == paladinAnimationSequence && animator) animator.SetTrigger("CastAtkEnd");
                });
            }
            var info = PaladinArts[(int)art];
            player.CurrentMana -= mana;
#if PALADIN_FIXTURE
            observePaladinMana?.Invoke(player, PaladinKey(art), mana);
#endif
            nextAbility = Time.time + WorldrootGameplay.KeystoneSharedRecovery(player, 0);
            abilityCooldown[PaladinKey(art)] = Time.time + PaladinRecharge(art, player);
            ReportSpellCast(info.Name);
            bool eclipse = ConsumeEclipse();
            // The combo spends the orbs you held first; a Guardian's own orb then lands for your next keystone.
            BeginCelestialCombo(player, target, art, eclipse);
            BeginRotationCast(player, art, rank);
            RegisterAspect(KeystoneJobs[(int)art].Aspect, info.Name);
            KeystoneVisuals.PaladinRelease(art, caster.transform, (target ?? caster).transform, ground);
            if (IsPaladinSeal(art))
            {
                ApplyPaladinSeal(caster, art, rank);
                return;
            }
            if (IsBladeArt(art))
            {
                ReleaseBladeArt(player, target, art, rank, mana);
                return;
            }
            if (IsCelestialWeaponArt(art))
            {
                ReleaseCelestialWeaponArt(player, target, art, rank);
                return;
            }
            if (IsHolyRework(art))
            {
                ReleaseHolyArt(player, target, art, rank);
                return;
            }
            if (IsTwinLightsArt(art))
            {
                ReleaseTwinLights(player, art, rank);
                return;
            }
            if (IsAegisBreakerArt(art))
            {
                ReleaseAegisBreaker(player, target, rank);
                return;
            }
            if (HasPaladinRole(art))
            {
                ReleasePaladinRole(player, target, art, rank, mana);
                return;
            }
            if (IsPaladinCapstone(art))
            {
                ReleasePaladinCapstone(player, target, art, rank, mana, SpendConviction(caster, art));
                return;
            }
            if (ExtendedPaladinArt(art))
            {
                ReleasePaladinExpansion(player, target, art, rank, mana, ground);
                return;
            }
            if (art == PaladinArt.Rampart)
            {
                float duration = rank >= 2 ? 6f : 5f;
                rampart = (caster, Time.time + ExtendBuff(duration), 2, RampartBudget(player.CurrentMaxHP, rank), rank, false);
                FortifyRank(caster, 0, duration, 16, armorMasteryKey: PaladinKey(art));
                return;
            }
            if (art == PaladinArt.Dawnseal)
            {
                if (Ward(target, DawnsealShield(target), ExtendBuff(rank >= 2 ? 9f : 8f),
                    scaleBuff: false, defenseKey: PaladinKey(art), spellName: info.Name))
                {
                    dawnseal = (target, rank, false, false);
                }
                return;
            }

            bool marked = rank >= 4 && HasSunder(target);
            int spent = SpendConviction(caster, art);
            string key = PaladinKey(art);
            var resonance = BeginKeystoneResonance(player, key, info.Name);
            int amount = Scale(PaladinDamage(player, art, rank, marked), ConvictionDamagePercent(art, spent));
            if (art == PaladinArt.Verdict && rank >= 4
                && target.MyStats.CurrentHP * 100L <= target.MyStats.CurrentMaxHP * 35L)
                amount = Mathf.RoundToInt(amount * 1.12f);
            var element = PaladinSpell(art).MyDamageType;
            float critical = RollKeystoneDamageCritical(caster, periodic: false);
            if (critical > 1f && art == PaladinArt.Verdict && rank >= 8) critical += .15f + .05f * spent;
            if (critical > 1f) amount = Mathf.RoundToInt(amount * critical);
            if (art == PaladinArt.Verdict) player.ResetMHAtkDelay(false, 0f);
            int dealt = Hit(caster, target, amount, canOpen: true, type: element, spellName: info.Name, masteryScaled: false);
            ConsiderKeystoneResonance(resonance, caster, target, dealt, element);
            bool survived = PaladinTargetSurvives(target);
            if (dealt > 0)
            {
                RecordSpellDamage(PaladinKey(art), target, dealt, false);
                AddMasteryExperience(caster, PaladinKey(art));
                KeystoneVisuals.PaladinLanded(art, caster.transform, target.transform, periodic: false, critical: critical > 1f);
                if (art == PaladinArt.Verdict && rank >= 2 && survived) ArmorCrack(target, 5, 6f);
            }
            if (art == PaladinArt.Verdict && rank >= 10 && dealt > 0 && (!survived || marked && spent >= 3))
                CapstoneSplash(player, target, art, Pct(dealt, 25), 2, GameData.DamageType.Magic);
            if (!marked) return;
            if (dealt > 0)
            {
                ConsumePaladinSunder(target);
                if (rank >= 6 && (!survived || rank >= 8 && target.MyStats.Level >= player.Level + 2))
                    RestoreMana(player, Mathf.Max(1, Pct(mana, 12)), info.Name);
            }
        }

        private void ObservePaladinNativeHit(ResolveFrame frame, Character target, int damage)
        {
            if (frame == null || frame.Caster != GameData.PlayerStats?.Myself || frame.Spell.WornEffect
                || !frame.SolunasTouchPassive && (!frame.UsesMana || frame.ItemProc || frame.EquipmentSource.HasValue)
                || (frame.Target.Myself != target && !IsNativeAreaDamage(frame.Spell)) || periodicHitDepth != 0 || addedDamage) return;
            string name = frame.Spell.SpellName;
            if (damage <= 0 || !IsCombatNpc(target)) return;
            ObserveNativeRotationHit(frame, target, damage);
            bool moonBolt = name == "Moon Bolt" || name == "Moon Bolt II";
            if (moonBolt && PaladinStarReady(PaladinArt.Syzygy))
            {
                var player = frame.Caster.MyStats;
                abilityCooldown[PaladinStarKey(PaladinArt.Syzygy)] = Time.time + 8f;
                RestoreMana(player, Math.Min(Pct(player.GetCurrentMaxMana(), 1), Pct(damage, 4)), PaladinStarName(PaladinArt.Syzygy));
            }
            CreditNativePaladinAspect(frame, target, NativePaladinAspect(name));
        }

        private bool CanApplyNativePaladinMark() => OwnPaladinArt(PaladinArt.Syzygy)
            || OwnPaladinArt(PaladinArt.EclipseFocus) || OwnPaladinArt(PaladinArt.FaithAegis);

        private void CreditNativePaladinAspect(ResolveFrame frame, Character target, CelestialMark aspect)
        {
            if (aspect == CelestialMark.None) return;
            if (!frame.PaladinOrbCredited)
            {
                GainConviction(frame.Caster, inCombat: true, aspect);
                frame.PaladinOrbCredited = true;
            }
            if (!PaladinTargetSurvives(target) || !CanApplyNativePaladinMark()) return;
            string name = frame.Spell.SpellName;
            int rank = PaladinRank(PaladinArt.Syzygy);
            float duration = rank >= 6 ? 10f : rank >= 2 ? 9f : 8f;
            if ((name == "Moon Bolt" || name == "Moon Bolt II") && OwnPaladinStar(PaladinArt.Syzygy)) duration += 3f;
            ApplyPaladinMark(target, aspect == CelestialMark.Moon, duration, name);
        }

        // Sunder stacks up to MaxSunderStacks. Each application adds stacks and refreshes the duration to the longer one;
        // finishers such as Judgment of Reckoning and Aegis Breaker spend every stack for extra damage.
        internal const int MaxSunderStacks = 5;

        private void ApplyPaladinSunder(Character target, float duration, string source, int stacks = 1)
        {
            if (target == null || !target.Alive) return;
            float until = Time.time + duration;
            int current = SunderStacks(target);
            if (paladinSunders.TryGetValue(target, out float expiry) && expiry > until) until = expiry;
            int next = Mathf.Min(MaxSunderStacks, current + Mathf.Max(1, stacks));
            paladinSunders[target] = until;
            paladinSunderStacks[target] = next;
            MarkEnemyDebuff(target, EnemyDebuff.PaladinSunder, until - Time.time, source, announce: false);
            if (next != current) ReportSpellResult(source, $"sunders {target.MyStats.MyName} ({next}/{MaxSunderStacks}).");
        }

        private int SunderStacks(Character target) =>
            HasSunder(target) && paladinSunderStacks.TryGetValue(target, out int stacks) ? Mathf.Max(1, stacks) : HasSunder(target) ? 1 : 0;

        // Removes all stacks and returns how many there were.
        private int ConsumePaladinSunder(Character target)
        {
            int stacks = SunderStacks(target);
            paladinSunders.Remove(target);
            paladinSunderStacks.Remove(target);
            ClearEnemyDebuff(target, EnemyDebuff.PaladinSunder);
            return stacks;
        }

        // Melee auto-attacks by a Paladin who owns a Sunder finisher keep building stacks on an already Sundered enemy.
        private float nextWeaponSunder;
        private void BuildSunderFromWeapon(Character caster, Character target)
        {
            if (caster != GameData.PlayerStats?.Myself || target == null || !target.Alive || !HasSunder(target) || Time.time < nextWeaponSunder) return;
            bool verdict = OwnPaladinArt(PaladinArt.Verdict) && HasPaladinTwoHander;
            bool aegis = OwnPaladinArt(AegisBreakerArt) && HasPaladinWeaponFor(AegisBreakerArt);
            if (!verdict && !aegis) return;
            nextWeaponSunder = Time.time + 2.5f;
            ApplyPaladinSunder(target, 8f, "Sunder");
        }

        private void ApplyPaladinMark(Character target, bool lunar, float duration, string name)
        {
            if (paladinMarks.TryGetValue(target, out var current) && current.Lunar == lunar && current.Until > Time.time + duration) return;
            paladinMarks[target] = (Time.time + duration, lunar);
            ClearEnemyDebuff(target, lunar ? EnemyDebuff.PaladinSunlit : EnemyDebuff.PaladinMoonlit);
            MarkEnemyDebuff(target, lunar ? EnemyDebuff.PaladinMoonlit : EnemyDebuff.PaladinSunlit, duration, name, announce: false);
            ReportSpellResult(name, $"marks {target.MyStats.MyName} for judgment ({duration:0}s).");
        }

        private static void BeforePaladinSkill(UseSkill __instance, Skill __0, Character __1, out PaladinSkillState __state)
        {
            int beforeHealth = PaladinPrototypeActive && __instance == GameData.PlayerStats.Myself.MySkills && __1 != null && __0 != null
                ? __1.MyStats?.CurrentHP ?? 0 : 0;
            __state = BeginPaladinNativeSkill(__instance, __0, beforeHealth);
        }

        private static void AfterPaladinSkill(Skill __0, Character __1, bool __result, PaladinSkillState __state)
        {
            var game = active;
            int beforeHealth = __state.BeforeHealth;
            if (!__result || beforeHealth <= 0 || game == null || __1 == null || __1.MyStats.CurrentHP >= beforeHealth) return;
            game.ObservePaladinStarterSkill(__0, __1, beforeHealth - Math.Max(0, __1.MyStats.CurrentHP));
            game.ObserveNativeSkillRotation(__0, __1, beforeHealth - Math.Max(0, __1.MyStats.CurrentHP));
            game.TriggerPaladinSeal(GameData.PlayerStats.Myself, __1, beforeHealth - Math.Max(0, __1.MyStats.CurrentHP));
            if (!__1.Alive) return;
            if (__0.SkillName == "Stunning Strike" && game.OwnPaladinArt(PaladinArt.Verdict))
            {
                int duration = game.PaladinRank(PaladinArt.Verdict) >= 2 ? 10 : 8;
                game.ApplyPaladinSunder(__1, duration, __0.SkillName);
            }
            if (__0.SkillName == "Shield Bash" && game.OwnPaladinArt(AegisBreakerArt) && HasPaladinWeaponFor(AegisBreakerArt))
                game.ApplyPaladinSunder(__1, 9f, __0.SkillName, stacks: 2);
            if (__0.SkillName == "Shield Bash" && game.rampartRiposte.Owner == GameData.PlayerStats.Myself
                && game.rampartRiposte.End > Time.time && HasPaladinShield)
            {
                game.rampartRiposte = default;
                game.Hit(GameData.PlayerStats.Myself, __1, Mathf.Max(1, Mathf.RoundToInt(
                    (45 + PhysicalSpellFlat(GameData.PlayerStats, false)) * .45f)), type: GameData.DamageType.Physical,
                    spellName: "Last Rampart riposte", masteryScaled: false);
            }
        }

        private void InstallPaladinHooks()
        {
            foreach (string method in new[] { nameof(Character.DamageMe), nameof(Character.MagicDamageMe) })
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), method),
                    prefix: PatchMethod(nameof(ScalePaladinNativeSkillDamage)), transpiler: PatchMethod(nameof(RoutePaladinDamage)));
            foreach (string method in new[] { nameof(Character.DamageMe), nameof(Character.MagicDamageMe) })
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), method), prefix: PatchMethod(nameof(BoostAuraDamage)));
            var skill = AccessTools.DeclaredMethod(typeof(UseSkill), nameof(UseSkill.DoSkill), new[] { typeof(Skill), typeof(Character) });
            harmony.Patch(skill, prefix: PatchMethod(nameof(BeforePaladinSkill)), postfix: PatchMethod(nameof(AfterPaladinSkill)),
                finalizer: PatchMethod(nameof(FinishPaladinNativeSkill)));
        }

        private static IEnumerable<CodeInstruction> RoutePaladinDamage(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var code = instructions.ToList();
            if (original.Name == nameof(Character.DamageMe))
            {
                var mitigate = AccessTools.DeclaredMethod(typeof(Stats), "MitigatePhysical", new[] { typeof(int), typeof(float), typeof(Stats) });
                var physical = code.FirstOrDefault(instruction => instruction.Calls(mitigate));
                if (physical != null)
                {
                    physical.opcode = OpCodes.Call;
                    physical.operand = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(MitigatePaladinPhysicalHit));
                }
            }
            var reduce = AccessTools.DeclaredMethod(typeof(Stats), "ReduceHP", new[] { typeof(int), typeof(GameData.DamageType), typeof(bool), typeof(bool) });
            int index = code.FindIndex(instruction => instruction.Calls(reduce));
            if (index < 0 || code.Count(instruction => instruction.Calls(reduce)) != 1)
                throw new InvalidOperationException("The final Paladin damage hook could not find a unique HP reduction.");
            var load = new CodeInstruction(OpCodes.Ldarg_S, (byte)4);
            load.labels.AddRange(code[index].labels);
            code[index].labels.Clear();
            code[index].opcode = OpCodes.Call;
            code[index].operand = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(ApplyPaladinFinalDamage));
            code.Insert(index, new CodeInstruction(original.Name == nameof(Character.DamageMe) ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0));
            code.Insert(index, load);
            return code;
        }

        private static int MitigatePaladinPhysicalHit(Stats defender, int damage, float accuracy, Stats attacker)
        {
            // Intercession redirects part of the ally's already-mitigated hit.
            if (active?.redirectingIntercession == true && defender == GameData.PlayerStats) return damage;
            return defender.MitigatePhysical(damage, accuracy, attacker);
        }

        private static bool ApplyPaladinFinalDamage(Stats defender, int damage, GameData.DamageType type, bool flag1, bool flag2,
            Character attacker, bool physical)
        {
            if (active != null && PaladinPrototypeActive && attacker != null && defender?.Myself != null && damage > 0)
                damage = active.InterceptPaladinDamage(defender.Myself, attacker, damage, physical && type == GameData.DamageType.Physical);
            return defender.ReduceHP(damage, type, flag1, flag2);
        }

        private int InterceptPaladinDamage(Character defender, Character attacker, int damage, bool physical)
        {
            var player = GameData.PlayerStats;
            if (defender == attacker || Friendly(attacker, player.Myself)) return damage;
            damage = ResolveHolyGuard(defender, attacker, damage, physical);
            damage = ResolveEclipseParry(defender, attacker, damage, physical);
            if (physical && periodicHitDepth == 0 && !periodicKeystoneHit
                && rampart.Owner == defender && rampart.End > Time.time && rampart.Charges > 0 && HasPaladinShield)
            {
                Vector3 direction = Vector3.ProjectOnPlane(attacker.transform.position - defender.transform.position, Vector3.up).normalized;
                float alignment = Vector3.Dot(Vector3.ProjectOnPlane(defender.transform.forward, Vector3.up).normalized, direction);
                bool flank = alignment < .5f && alignment >= -.2f && rampart.Rank >= 8 && !rampart.Flank;
                if (alignment >= .5f || flank)
                {
                    int prevented = Math.Min(rampart.Remaining, Pct(damage, BracePercent(rampart.Rank)));
                    if (prevented > 0)
                    {
                        rampart.Remaining -= prevented;
                        rampart.Charges--;
                        rampart.Flank |= flank;
                        damage -= prevented;
                        string key = PaladinKey(PaladinArt.Rampart);
                        ReportSpellResult("Last Rampart", $"braces {prevented} damage ({rampart.Charges} hits left).");
                        KeystoneVisuals.PaladinImpact(PaladinArt.Rampart, defender.transform.position, .78f, secondary: false);
                        AddMasteryExperience(player.Myself, key);
                        if (IsCombatNpc(attacker)) GainConviction(player.Myself, inCombat: true);
                        if (rampart.Rank >= 6 && (rampart.Charges == 0 || rampart.Remaining == 0))
                            rampartRiposte = (defender, Time.time + 6f);
                        if (rampart.Rank >= 10 && (rampart.Charges == 0 || rampart.Remaining == 0))
                        {
                            var ally = LowestInjuredAlly(player.Myself, 12f, defender);
                            if (ally != null) FortifyRank(ally, 0, 6f, 10, armorMasteryKey: key);
                        }
                    }
                }
            }
            if (dawnseal.Ally == defender && barriers.TryGetValue(defender, out var ward) && ward.DefenseKey == PaladinKey(PaladinArt.Dawnseal))
            {
                if (ward.Expires <= Time.time) ExpireWard(defender);
                else
                {
                    int rank = dawnseal.Rank;
                    int remaining = UseBarrier(player, defender, damage);
                    if (damage > remaining)
                    {
                        string key = PaladinKey(PaladinArt.Dawnseal);
                        AddMasteryExperience(player.Myself, key);
                        if (!dawnseal.ConvictionGranted && IsCombatNpc(attacker))
                        {
                            dawnseal.ConvictionGranted = true;
                            GainConviction(player.Myself, inCombat: true);
                        }
                        if (rank >= 4 && !dawnseal.ResistsGranted)
                        {
                            dawnseal.ResistsGranted = true;
                            GrantRankResists(defender, 8, 0, 0, 5f);
                        }
                        if (!barriers.ContainsKey(defender))
                        {
                            dawnseal = default;
                            if (rank >= 6)
                            {
                                Schedule(player, 0f, () => HealDawnseal(player, defender, rank));
                            }
                        }
                    }
                    damage = remaining;
                }
            }
            return damage;
        }

        private void HealDawnseal(Stats player, Character recipient, int rank)
        {
            if (recipient == null || !recipient.Alive) return;
            string key = PaladinKey(PaladinArt.Dawnseal);
            int amount = DawnsealHealing(player, recipient, rank);
            var second = rank >= 8 ? LowestInjuredAlly(player.Myself, 12f, recipient) : null;
            int secondShare = second != null ? Pct(amount, 30) : 0;
            HealDawnsealShare(player, recipient, amount - secondShare, key);
            if (second != null && secondShare > 0) HealDawnsealShare(player, second, secondShare, key);
            if (rank >= 10) FortifyRank(recipient, 0, 8f, 12, armorMasteryKey: key);
            KeystoneVisuals.PaladinImpact(PaladinArt.Dawnseal, recipient.transform.position, .74f, secondary: false);
        }

        private int DawnsealHealing(Stats player, Character recipient, int rank) =>
            SpellHealingValue(Pct(recipient.MyStats.CurrentMaxHP, 4), MasteryPower(PaladinKey(PaladinArt.Dawnseal)), rank, player, false);

        private int DawnsealShield(Character recipient) =>
            Pct(recipient.MyStats.CurrentMaxHP, 20) + DefensiveMasteryShield(PaladinKey(PaladinArt.Dawnseal));

        private void HealDawnsealShare(Stats player, Character recipient, int amount, string key)
        {
            if (amount <= 0 || !recipient.Alive) return;
            var stats = recipient.MyStats;
            int before = stats.CurrentHP;
            if (before >= stats.CurrentMaxHP) return;
            float critical = HealingCriticals.Roll(player.Myself, nativeHealingAscension: true);
            stats.HealMe(Mathf.RoundToInt(amount * critical));
            int healed = Math.Max(0, stats.CurrentHP - before);
            if (healed <= 0) return;
            RecordSpellHealing(key, healed, false);
            RecordMeter(key, "Dawnseal", healed, true);
            ReportSpellResult("Dawnseal", $"heals {stats.MyName} for {healed} HP." + (critical > 1f ? " [Critical Heal]" : ""));
        }

        private Character LowestInjuredAlly(Character caster, float range, Character except) =>
            Allies(caster).Where(ally => ally != null && ally.Alive && ally.MyStats != null && ally != except && ally.MyStats.CurrentHP < ally.MyStats.CurrentMaxHP
                && Near(caster, ally, range))
                .OrderBy(ally => (float)ally.MyStats.CurrentHP / ally.MyStats.CurrentMaxHP).FirstOrDefault();

        private void ResetPaladinRuntime()
        {
            ResetPaladinSeals();
            ResetBladeArts();
            ResetCelestialCombos();
            ResetPaladinRotation();
            ResetReaverRuntime();
            ResetPaladinAuras();
            eclipseParry = default;
            ClearPaladinJudgment();
            ClearHolyMercy();
            holyGuard = default;
            if (paladinMarch) UnityEngine.Object.Destroy(paladinMarch);
            paladinMarch = null;
            absolutionGrace = default;
            capstoneStance = default;
            conviction = default;
            candleConvictionSpent = 0;
            paladinMarks.Clear();
            paladinSunders.Clear();
            paladinSunderStacks.Clear();
            paladinGraceReady.Clear();
            ClearPaladinCast();
            paladinAnimationSequence++;
            rampart = default;
            rampartRiposte = default;
            dawnseal = default;
        }

        internal string PaladinDescription(PaladinArt art, int rank, Stats player, Character target = null) =>
            PaladinDescriptionCore(art, rank, player, target) + CelestialComboDescription(art) + PaladinRotationDescription(art, rank);

        private string PaladinDescriptionCore(PaladinArt art, int rank, Stats player, Character target = null)
        {
            if (IsBladeArt(art))
                return BladeArtDescription(art, rank, player)
                    + $"\n\n{PaladinMana(art, rank, player)} mana · {PaladinCastTime(art, player):0.##}s cast · {PaladinRecharge(art, player):0.#}s recharge";
            if (IsCelestialWeaponArt(art) || art == PaladinArt.SealOfTheWellspring)
                return (IsCelestialWeaponArt(art) ? CelestialWeaponDescription(art, rank, player) : WellspringDescription(rank, player))
                    + $"\n\n{PaladinMana(art, rank, player)} mana · {PaladinCastTime(art, player):0.##}s cast · {PaladinRecharge(art, player):0.#}s recharge";
            if (IsHolyRework(art))
                return HolyArtDescription(art, rank, player)
                    + $"\n\n{PaladinMana(art, rank, player)} mana · {PaladinCastTime(art, player):0.##}s cast · {PaladinRecharge(art, player):0.##}s recharge";
            if (IsTwinLightsArt(art))
                return TwinLightsDescription(art, rank, player)
                    + $"\n\n{PaladinMana(art, rank, player)} mana · {PaladinCastTime(art, player):0.##}s cast · {PaladinRecharge(art, player):0.##}s recharge";
            if (IsAegisBreakerArt(art))
                return AegisBreakerDescription(rank, player)
                    + $"\n\n{PaladinMana(art, rank, player)} mana · {PaladinCastTime(art, player):0.##}s cast · {PaladinRecharge(art, player):0.##}s recharge";
            if (HasPaladinRole(art))
                return PaladinRoleDescription(art, rank, player)
                    + $"\n\n{PaladinMana(art, rank, player)} mana · {PaladinCastTime(art, player):0.##}s cast · {PaladinRecharge(art, player):0.##}s recharge";
            if (IsPaladinCapstone(art))
                return CapstoneDescription(art, rank, player)
                    + ConvictionDescription(art, rank)
                    + $"\n\n{PaladinMana(art, rank, player)} mana · {PaladinCastTime(art, player):0.##}s cast · {PaladinRecharge(art, player):0.##}s recharge";
            if (ExtendedPaladinArt(art))
                return PaladinExpansionDescription(art, rank, player)
                    + ConvictionDescription(art, rank)
                    + $"\n\n{PaladinMana(art, rank, player)} mana · {PaladinCastTime(art, player):0.##}s cast · {PaladinRecharge(art, player):0.##}s recharge";
            string effect;
            switch (art)
            {
                case PaladinArt.Rampart:
                    effect = $"Shield required. Brace {BracePercent(rank)}% of up to two frontal physical hits over {ExtendBuff(rank >= 2 ? 6f : 5f):0.#}s, up to {RampartBudget(player.CurrentMaxHP, rank)} damage total. Grants +{ArmorBuffPreview(16, PaladinKey(art))} AC."
                        + "\nHigher Heroic tiers increase the braced share and total absorption."
                        + (rank >= 6 ? "\nSpending the brace opens one Shield Bash riposte." : "")
                        + (rank >= 8 ? "\nOne eligible hit may come from the flank." : "")
                        + (rank >= 10 ? $"\nA spent brace can give one injured nearby ally +{ArmorBuffPreview(10, PaladinKey(art))} AC." : "");
                    break;
                case PaladinArt.Verdict:
                    effect = $"Two-handed melee weapon required. Deals {PaladinDamage(player, art, rank, false)} physical damage before armor."
                        + (rank >= 2 ? "\nReduces armor by 5% for 6s. Stunning Strike’s Sunder lasts 10s." : "")
                        + (rank >= 4 ? $"\nSpends your Sunder for {PaladinDamage(player, art, rank, true)} damage before armor. Deals 12% more damage to enemies at or below 35% health." : "")
                        + (rank >= 6 ? "\nA sundered kill returns some mana." : "")
                        + (rank >= 8 ? "\nCritical damage rises by 15 percentage points. A hit against a sundered higher-level enemy can return mana without a kill." : "")
                        + (rank >= 10 ? "\nA finishing blow sends 25% of its landed damage as Magic damage to up to two nearby engaged enemies." : "");
                    break;
                default:
                    var ally = target != null && Friendly(target, player.Myself) ? target : player.Myself;
                    effect = $"Ward one ally for {DawnsealShield(ally)} HP for {ExtendBuff(rank >= 2 ? 9f : 8f):0.#}s."
                        + (rank >= 4 ? "\nThe first absorption grants brief Magic resistance." : "")
                        + (rank >= 6 ? $"\nBreaking the ward releases a {DawnsealHealing(player, ally, rank)} HP direct heal before criticals." : "")
                        + (rank >= 8 ? "\nOne injured nearby ally can receive 30% of that same heal pool." : "")
                        + (rank >= 10 ? $"\nA broken ward grants +{ArmorBuffPreview(12, PaladinKey(art))} AC." : "");
                    break;
            }
            return effect + ConvictionDescription(art, rank)
                + $"\n\n{PaladinMana(art, rank, player)} mana · {PaladinCastTime(art, player):0.##}s cast · {PaladinRecharge(art, player):0.##}s recharge";
        }

        private void UpdatePaladinCard(Spell spell, PaladinArt art, Stats player, bool showLastResult = false)
        {
            int rank = PaladinRank(art);
            spell.ManaCost = KeystoneManaNow(art, rank, player);
            float seconds = PaladinCastTime(art, player);
            spell.SpellChargeTime = 60f * seconds;
            spell.SpellRange = PaladinRange(art, player);
            spell.Cooldown = PaladinRecharge(art, player);
            string description = PaladinDescription(art, rank, player, AsCharacter(GameData.PlayerControl?.CurrentTarget));
            string headline = AtlasTextSection.LinesOf(description).FirstOrDefault() ?? PaladinArtName(art);
            var (damageLine, critical) = PaladinCritLine(art, description, player);
            if (critical.Length > 0) headline += (headline.Contains(damageLine) ? "" : "\n" + damageLine) + "\n" + critical;
            string castTime = seconds <= 0f ? "Instant" : $"{seconds:0.##}s cast";
            string range = spell.SpellRange > 0f ? $" · {spell.SpellRange:0.#}m" : "";
            string locked = OwnPaladinArt(art) ? "" : " · Atlas node locked";
            spell.SpellDesc = KeystoneHoverText(spell, player, headline,
                $"{spell.ManaCost} mana · {castTime} · {spell.Cooldown:0}s recharge" + range + locked, showLastResult);
        }
    }
}
