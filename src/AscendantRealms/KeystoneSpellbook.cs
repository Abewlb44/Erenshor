using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private const string KeystonePrefix = "ar_keystone_";
        private const string ScrollPrefix = "ar_scroll_";
        private readonly Spell[,] keystoneSpells = new Spell[GrandAtlas.Specs.Length, 2];
        private readonly Item[,] keystoneScrolls = new Item[GrandAtlas.Specs.Length, 2];
        private Texture2D keystoneIcons;
        private Sprite nativeScrollIcon;
        private Action<SpellBook, int> updateSpellBook;
        private bool reportedLootFailure;

        private void InstallKeystoneHooks()
        {
            var book = AccessTools.DeclaredMethod(typeof(SpellBook), "UpdateSpellList", new[] { typeof(int) });
            if (book == null) throw new MissingMethodException("UpdateSpellList");
            updateSpellBook = (Action<SpellBook, int>)Delegate.CreateDelegate(typeof(Action<SpellBook, int>), book);
            harmony.Patch(book, prefix: PatchMethod(nameof(ShowKeystonesInBook)));
            foreach (string method in new[] { "ShowSpellList", "SetHotkeyToSpell" })
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Hotkeys), method, Type.EmptyTypes),
                    transpiler: PatchMethod(nameof(IncludeKeystonesInHotkeyList)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Hotkeys), "DoHotkeyTask", Type.EmptyTypes),
                prefix: PatchMethod(nameof(BeforeKeystoneHotkey)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Hotkeys), "Update", Type.EmptyTypes),
                prefix: PatchMethod(nameof(ShowKeystoneCooldown)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(SpellbookSlot), "OnPointerEnter"),
                prefix: PatchMethod(nameof(RefreshKeystoneTooltip)), postfix: PatchMethod(nameof(FitKeystoneSpellbookHover)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(SpellbookSlot), "ToggleSelect", new[] { typeof(bool) }),
                postfix: PatchMethod(nameof(ShowSpellbookDetails)));
            InstallSpellbookMasteryHooks();
            InstallStatScrollHooks();
            harmony.Patch(AccessTools.DeclaredMethod(typeof(SpellDB), "GetSpellByID", new[] { typeof(string) }),
                prefix: PatchMethod(nameof(ResolveKeystoneSpell)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemDatabase), "GetItemByID", new[] { typeof(string) }),
                prefix: PatchMethod(nameof(ResolveKeystoneScroll)), postfix: PatchMethod(nameof(EnableTeachingScrollStack)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), "DoDeath", Type.EmptyTypes),
                prefix: PatchMethod(nameof(SpreadAfflictionOnDeath)),
                postfix: PatchMethod(nameof(QueueBlightDeathBurst)),
                transpiler: PatchMethod(nameof(AddKeystoneLootBeforeCorpse)));
        }

        internal static void EnableTeachingScrollStack(Item __result)
        {
            if (IsNativeSpellScroll(__result) && __result.RequiredSlot == Item.SlotType.General
                && !__result.TeachSpell.WornEffect)
                __result.Stackable = true;
        }

        internal static string KeystoneSpellId(int branch, int node) => MakeId(KeystonePrefix, branch, node);

        internal static bool IsKeystoneSpell(Spell spell) => Decode(spell.Id, KeystonePrefix, out _, out _);
        internal static string KeystoneScrollId(int branch, int node) => MakeId(ScrollPrefix, branch, node);
        private static string MakeId(string prefix, int branch, int node) =>
            prefix + branch.ToString("D2", CultureInfo.InvariantCulture) + "_" + (node - 18).ToString(CultureInfo.InvariantCulture);

        private static bool Decode(string id, string prefix, out int branch, out int node)
        {
            branch = -1;
            node = -1;
            if (id == null || id.Length != prefix.Length + 4 || !id.StartsWith(prefix, StringComparison.Ordinal)
                || id[prefix.Length + 2] != '_' || (id[id.Length - 1] != '0' && id[id.Length - 1] != '1')
                || !int.TryParse(id.Substring(prefix.Length, 2), NumberStyles.None, CultureInfo.InvariantCulture, out branch)
                || branch < 0 || branch >= GrandAtlas.Specs.Length) return false;
            node = 18 + id[id.Length - 1] - '0';
            return true;
        }

        private static bool ResolveKeystoneSpell(string __0, ref Spell __result)
        {
            if (active == null) return true;
            if (__0 == MinorRegenerationSpellId)
            {
                __result = RestoredMinorRegeneration();
                return false;
            }
            if (DecodePaladin(__0, PaladinSpellPrefix, out var art))
            {
                __result = active.PaladinSpell(art);
                return false;
            }
            if (DecodeReaver(__0, out var reaverArt))
            {
                __result = active.ReaverSpell(reaverArt);
                return false;
            }
            if (!Decode(__0, KeystonePrefix, out int branch, out int node)) return true;
            __result = active.KeystoneSpell(branch, node);
            return false;
        }

        private static bool ResolveKeystoneScroll(ItemDatabase __instance, string __0, ref Item __result)
        {
            if (active == null) return true;
            if (__0 == MinorRegenerationScrollId)
            {
                __result = active.MinorRegenerationScroll();
                return false;
            }
            if (__0?.StartsWith(NativeFusionScrollPrefix, StringComparison.Ordinal) == true)
            {
                var spell = GameData.SpellDatabase?.GetSpellByID(__0.Substring(NativeFusionScrollPrefix.Length));
                __result = active.NativeFusionScroll(spell);
                return false;
            }
            if (TryStatScroll(__0, out int statIndex, out int statTier))
            {
                __result = active.StatScroll(statIndex, statTier);
                return false;
            }
            if (__0 == RebirthScrollId)
            {
                __result = active.SkillRebirthScroll();
                return false;
            }
            if (TrySpellExperienceScroll(__0, out int xpIndex))
            {
                __result = active.SpellExperienceScroll(xpIndex);
                return false;
            }
            if (EquipmentEnchantments.IsMaterial(__0))
            {
                __result = EquipmentEnchantments.Material(__0);
                return false;
            }
            if (EquipmentEnchantments.TryResolve(__instance, __0, out var enchanted))
            {
                __result = enchanted;
                return false;
            }
            if (DecodeReaverId(__0, ReaverScrollPrefix, out var reaverArt))
            {
                __result = active.ReaverScroll(reaverArt);
                return false;
            }
            if (DecodePaladin(__0, PaladinScrollPrefix, out var art))
            {
                __result = active.PaladinScroll(art);
                return false;
            }
            if (Decode(__0, ScrollPrefix, out int branch, out int node))
            {
                __result = active.KeystoneScroll(branch, node);
                return false;
            }
            return true;
        }

        internal Sprite KeystoneIcon(int branch, int node, bool scroll = false) => scroll
            ? KeystoneScroll(branch, node).ItemIcon : KeystoneSpell(branch, node).SpellIcon;

        internal Spell KeystoneSpell(int branch, int node)
        {
            var spell = keystoneSpells[branch, node - 18];
            if (spell != null) return spell;
            spell = ScriptableObject.CreateInstance<Spell>();
            spell.hideFlags = HideFlags.HideAndDontSave;
            spell.Id = KeystoneSpellId(branch, node);
            spell.name = spell.SpellName = GrandAtlas.Name(branch, node);
            spell.SpellDesc = "Grand Atlas keystone.";
            spell.SpellIcon = MakeKeystoneIcon(branch, node);
            spell.MyDamageType = KeystoneElement(branch, node);
            spell.Cooldown = AbilityRecharge(branch, node);
            keystoneSpells[branch, node - 18] = spell;
            return spell;
        }

        private Item KeystoneScroll(int branch, int node)
        {
            var scroll = keystoneScrolls[branch, node - 18];
            if (scroll != null)
            {
                if (scroll.ItemIcon == null) scroll.ItemIcon = NativeScrollIcon();
                return scroll;
            }
            scroll = ScriptableObject.CreateInstance<Item>();
            scroll.hideFlags = HideFlags.HideAndDontSave;
            scroll.Id = KeystoneScrollId(branch, node);
            scroll.name = scroll.ItemName = "Keystone Scroll: " + GrandAtlas.Name(branch, node);
            scroll.Lore = $"Merge matching scrolls in the Grand Atlas to upgrade {GrandAtlas.Name(branch, node)}.";
            scroll.ItemIcon = NativeScrollIcon();
            // Backpack drops pass through the native class eligibility check.
            scroll.Classes = new List<Class>();
            scroll.RequiredSlot = Item.SlotType.General;
            scroll.Stackable = true;
            scroll.PlayerCannotSell = true;
            keystoneScrolls[branch, node - 18] = scroll;
            return scroll;
        }

        private Sprite NativeScrollIcon()
        {
            if (nativeScrollIcon != null) return nativeScrollIcon;
            if (GameData.ItemDB == null) return null;
            var scrolls = UnityEngine.Resources.FindObjectsOfTypeAll<Item>()
                .Where(item => IsNativeSpellScroll(item) && item.ItemIcon != null).ToArray();
            nativeScrollIcon = (scrolls.FirstOrDefault(item =>
                item.ItemName?.StartsWith("Spell Scroll:", StringComparison.OrdinalIgnoreCase) == true)
                ?? scrolls.FirstOrDefault())?.ItemIcon;
            return nativeScrollIcon;
        }

        private Sprite MakeKeystoneIcon(int branch, int node)
        {
            const int size = 64;
            if (keystoneIcons == null)
            {
                using (var stream = typeof(FusionGameplay).Assembly.GetManifestResourceStream("AscendantRealms.KeystoneIcons.png"))
                using (var data = new System.IO.MemoryStream())
                {
                    if (stream == null) throw new InvalidOperationException("The illustrated keystone icon sheet is missing.");
                    stream.CopyTo(data);
                    keystoneIcons = new Texture2D(2, 2, TextureFormat.RGBA32, false)
                    {
                        name = "AscendantRealms illustrated spell icons", hideFlags = HideFlags.HideAndDontSave,
                        wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
                    };
                    if (!ImageConversion.LoadImage(keystoneIcons, data.ToArray(), true)
                        || keystoneIcons.width != 640 || keystoneIcons.height != 256)
                        throw new InvalidOperationException("The illustrated keystone icon sheet has unexpected dimensions.");
                }
            }
            int index = branch * 2 + node - 18;
            var cell = new Rect(index % 10 * size, (3 - index / 10) * size, size, size);
            var sprite = Sprite.Create(keystoneIcons, cell,
                new Vector2(.5f, .5f), 64f, 0, SpriteMeshType.FullRect);
            sprite.name = GrandAtlas.Name(branch, node);
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }

        private static void ShowKeystonesInBook(ref List<Spell> ___DisplaySpells)
        {
            if (FusionTestSession.IsActive(GameData.PlayerStats))
                ___DisplaySpells = WithKeystones(GameData.PlayerStats.Myself.MySpells);
        }

        private static IEnumerable<CodeInstruction> IncludeKeystonesInHotkeyList(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var known = AccessTools.Field(typeof(CastSpell), nameof(CastSpell.KnownSpells));
            int index = code.FindIndex(ins => ins.LoadsField(known));
            if (index < 0) throw new InvalidOperationException("Could not locate the native hotkey spell list.");
            code[index].opcode = OpCodes.Call;
            code[index].operand = AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(WithCastableKeystones));
            return code;
        }

        private static List<Spell> WithCastableKeystones(CastSpell caster) =>
            WithKeystones(caster).Where(spell => spell == null || spell.Id != KeystoneSpellId(RebirthBranch, RebirthNode)).ToList();

        private static List<Spell> WithKeystones(CastSpell caster)
        {
            var native = caster?.KnownSpells;
            var game = active;
            var player = GameData.PlayerStats;
            if (game == null || !FusionTestSession.IsActive(player) || caster != player.Myself.MySpells)
                return native ?? new List<Spell>();
            var known = native == null ? new List<Spell>() : new List<Spell>(native);
            if (PaladinPrototypeActive)
            {
                foreach (var art in PaladinAvailableArts.Where(game.OwnPaladinArt))
                {
                    var paladinSpell = game.PaladinSpell(art);
                    game.UpdatePaladinCard(paladinSpell, art, player);
                    known.Add(paladinSpell);
                }
                return known;
            }
            if (ReaverActive)
            {
                foreach (var art in ReaverAvailableArts.Where(game.OwnReaverArt))
                {
                    var reaverSpell = game.ReaverSpell(art);
                    game.UpdateReaverCard(reaverSpell, art, player);
                    known.Add(reaverSpell);
                }
                return known;
            }
            foreach (var item in game.worldroot.CurrentAtlas.Allocations.Where(item => GrandAtlas.IsKeystone(item.Node)))
            {
                var spell = game.KeystoneSpell(item.Branch, item.Node);
                game.UpdateKeystoneCard(spell, item.Branch, item.Node, player.Level);
                known.Add(spell);
            }
            return known;
        }

        internal static IEnumerable<Spell> EnchantableSpells()
        {
            var game = active;
            var player = GameData.PlayerStats;
            if (game == null || !FusionTestSession.IsActive(player)) yield break;
            foreach (var spell in SpellConstellations.CatalogForClass(player.CharacterClass).Where(IsDamageSpell))
                yield return spell;
            if (PaladinPrototypeActive)
            {
                foreach (var art in PaladinAvailableArts.Where(IsPaladinAttack)) yield return game.PaladinSpell(art);
                yield break;
            }
            if (ReaverActive)
            {
                foreach (var art in ReaverAvailableArts.Where(art => ReaverArts[(int)art].Power > 0)) yield return game.ReaverSpell(art);
                yield break;
            }
            foreach (var (branch, node) in AllKeystones())
            {
                if (OffensiveTier(KeystoneTierStyle(branch, node)) || EndStars[branch, node - 18] == Ability.Summon)
                    yield return game.KeystoneSpell(branch, node);
            }
        }

        // The name behind a saved spell id. An id itself is never shown.
        internal static string SpellNameFromId(string id)
        {
            if (DecodeReaver(id, out var reaver)) return ReaverArtName(reaver);
            if (DecodePaladin(id, PaladinSpellPrefix, out var paladin)) return PaladinArtName(paladin);
            if (Decode(id, KeystonePrefix, out int branch, out int node)) return GrandAtlas.Name(branch, node);
            var spell = GameData.SpellDatabase?.GetSpellByID(id);
            return spell != null && spell.Id == id && !string.IsNullOrEmpty(spell.SpellName) ? spell.SpellName : "Forgotten spell";
        }

        // Resolves a saved hotbar spell id, including this mod's keystone spells, which the vanilla spell database lacks.
        internal static Spell SavedHotbarSpell(string id)
        {
            var game = active;
            if (game != null && !string.IsNullOrEmpty(id))
            {
                if (DecodeReaver(id, out var reaverArt)) return game.ReaverSpell(reaverArt);
                if (DecodePaladin(id, PaladinSpellPrefix, out var paladinArt)) return game.PaladinSpell(paladinArt);
                if (Decode(id, KeystonePrefix, out int branch, out int node)) return game.KeystoneSpell(branch, node);
            }
            return string.IsNullOrEmpty(id) ? null : GameData.SpellDatabase?.GetSpellByID(id);
        }

        internal static void RefreshKeystoneBook()
        {
            var book = GameData.PlayerSpellBook;
            if (active != null && book != null && book.Spellbook != null && book.Spellbook.activeSelf)
                active.updateSpellBook(book, book.GetPage());
        }

        private void UpdateKeystoneCard(Spell spell, int branch, int node, int level, bool againstTarget = false)
        {
            int rank = AbilityRank(branch, node);
            string locked = OwnAbility(branch, node) ? "" : " · Atlas node locked";
            float recharge = EffectiveKeystoneRecharge(branch, node, rank);
            spell.ManaCost = EffectiveKeystoneMana(branch, node, rank, level, GameData.PlayerStats);
            float seconds = EffectiveKeystoneCastTime(branch, node, rank, GameData.PlayerStats);
            spell.SpellChargeTime = seconds * 60f;
            spell.Cooldown = recharge;
            spell.SpellRange = KeystoneTargetRange(branch, node, GameData.PlayerStats);
            string castTime = seconds <= 0f ? "Instant" : $"{seconds:0.##}s cast";
            string range = spell.SpellRange > 0f ? $" · {spell.SpellRange:0.#}m" : "";
            var player = GameData.PlayerStats;
            string headline = player == null ? KeystoneHeadline(branch, node, rank, level)
                : CurrentKeystoneHeadline(branch, node, rank, player, againstTarget);
            var role = EndStars[branch, node - 18];
            var companion = KeystoneCompanionStyle(branch, node);
            bool offensive = role == Ability.Summon || RequiresEnemy(role)
                && KeystoneWoundStyle(branch, node) != WoundStyle.Pact;
            string element = companion == CompanionStyle.Alpha ? " · Companion attack type"
                : offensive ? $" · {AtlasSpellSchools.KeystoneDamageLabel(branch, node, spell.MyDamageType)}" : "";
            if (player != null && KeystoneWoundStyle(branch, node) == WoundStyle.Blight)
            {
                var (opening, first, second, third, rupture) = BlightDamage(rank, player, againstTarget);
                headline = $"Opening {opening} · Ticks {first}/{second}/{third} · Rupture {rupture}";
                element = "";
                shownDamage.Clear();
                shownDamage.AddRange(new[] { (opening, false), (rupture, false), (first, true), (second, true), (third, true) });
            }
            if (againstTarget && offensive && role != Ability.Summon && companion != CompanionStyle.Alpha
                && spell.MyDamageType == GameData.DamageType.Physical)
                element += " · before armor rolls";
            if (player != null && shownDamage.Count > 0)
                element += "\n" + (IsStonebreak(branch, node) ? "Its impact cannot strike critically" : CritLine(player, shownDamage));
            else if (player != null && companion is CompanionStyle.Avatar or CompanionStyle.Sovereign || role == Ability.Summon) element += "\nPet hits cannot crit";
            else if (player != null && IsTotalEclipse(branch, node)) element += "\nThe counter cannot crit";
            spell.SpellDesc = KeystoneHoverText(spell, player, headline + element,
                IsRebirthRescue(branch, node) ? $"Automatic · {recharge:0}s recharge" + locked
                    : $"{spell.ManaCost} mana · {castTime} · {recharge:0}s recharge" + range + locked, againstTarget);
        }

        private string KeystoneHoverText(Spell spell, Stats player, string headline, string timing, bool showLastResult) =>
            string.Join("\n", new[] { headline, timing }.Concat(MasteryHoverLines(spell, player))
                .Concat(showLastResult ? new[] { LastSpellResult(spell) } : Array.Empty<string>())
                .Where(line => !string.IsNullOrEmpty(line)));

        private static void RefreshKeystoneTooltip(Spell ___AssignedSpell)
        {
            ResetSpellHover();
            if (active != null && ___AssignedSpell != null && PaladinPrototypeActive
                && DecodePaladin(___AssignedSpell.Id, PaladinSpellPrefix, out var art))
                active.UpdatePaladinCard(___AssignedSpell, art, GameData.PlayerStats, showLastResult: true);
            if (active != null && ___AssignedSpell != null && DecodeReaver(___AssignedSpell.Id, out var reaverArt))
                active.UpdateReaverCard(___AssignedSpell, reaverArt, GameData.PlayerStats);
            if (active != null && ___AssignedSpell != null && Decode(___AssignedSpell.Id, KeystonePrefix, out int branch, out int node))
                active.UpdateKeystoneCard(___AssignedSpell, branch, node, GameData.PlayerStats?.Level ?? GrandAtlas.MaxEarnedLevel);
        }

        private static void FitKeystoneSpellbookHover(Spell ___AssignedSpell)
        {
            if (___AssignedSpell != null && (Decode(___AssignedSpell.Id, KeystonePrefix, out _, out _)
                || DecodePaladin(___AssignedSpell.Id, PaladinSpellPrefix, out _) || DecodeReaver(___AssignedSpell.Id, out _)))
                FitSpellHover();
        }

        private static void ShowSpellbookDetails(bool __0, bool ___HKOnly, Spell ___AssignedSpell,
            TMP_Text ___Name, TMP_Text ___Desc)
        {
            var game = active;
            var player = GameData.PlayerStats;
            if (!__0 || ___HKOnly || game == null || player == null || ___AssignedSpell == null
                || ___Name == null || ___Desc == null) return;
            var spell = ___AssignedSpell;
            if (PaladinPrototypeActive && DecodePaladin(spell.Id, PaladinSpellPrefix, out var art))
            {
                game.UpdatePaladinCard(spell, art, player);
                int artRank = game.PaladinRank(art);
                ___Name.text = PaladinArtName(art) + (artRank == 0 ? "" : $" +{artRank}");
                ___Desc.text = spell.SpellDesc;
                return;
            }
            if (DecodeReaver(spell.Id, out var reaverArt))
            {
                game.UpdateReaverCard(spell, reaverArt, player);
                ___Name.text = ReaverArtName(reaverArt);
                ___Desc.text = spell.SpellDesc;
                return;
            }
            if (Decode(spell.Id, KeystonePrefix, out int branch, out int node))
            {
                game.UpdateKeystoneCard(spell, branch, node, player.Level);
                int rank = game.AbilityRank(branch, node);
                var role = EndStars[branch, node - 18];
                var technique = KeystoneTechniques[branch, node - 18];
                string cast = spell.SpellChargeTime > 0f ? $"{spell.SpellChargeTime / 60f:0.##} sec" : "Instant";
                var impact = KeystoneImpactStyle(branch, node);
                var storm = KeystoneStormStyle(branch, node);
                var healing = KeystoneHealingStyle(branch, node);
                var wound = KeystoneWoundStyle(branch, node);
                var control = KeystoneControlStyle(branch, node);
                var fire = KeystoneFireStyle(branch, node);
                string type = healing != HealingStyle.None ? HealingHeadline(healing)
                    : fire == FireStyle.Solar ? "Ember field"
                    : fire == FireStyle.Crown ? "Fire combo"
                    : control != ControlStyle.None ? ControlTitle(control)
                    : wound != WoundStyle.None ? WoundTitle(wound)
                    : impact != ImpactStyle.None ? ImpactTitle(impact)
                    : storm != StormStyle.None ? StormTitle(storm)
                    : technique == Technique.Geyser ? GeyserTitle(branch) : KeystoneBookType(role, technique);
                var companion = KeystoneCompanionStyle(branch, node);
                bool damaging = companion != CompanionStyle.Bond && healing == HealingStyle.None
                    && wound != WoundStyle.Pact && type != "Support" && type != "Recovery";
                string element = companion == CompanionStyle.Alpha ? "Companion attack type"
                    : AtlasSpellSchools.KeystoneDamageLabel(branch, node, spell.MyDamageType);
                var sections = game.CurrentKeystoneSections(branch, node, rank, player);
                if (wound != WoundStyle.Blight)
                    sections = new[] { new AtlasTextSection("Current spell values", game.CurrentKeystoneHeadline(branch, node, rank, player)) }
                        .Concat(sections).ToArray();
                ___Name.text = spell.SpellName + (rank > 0 ? $" +{rank}" : "");
                ___Desc.text = $"<color=yellow>{type}{(damaging ? $" · {element}" : "")}</color>\n"
                    + $"Mana Cost: {spell.ManaCost}\nCast Time: {cast}\nCooldown: {spell.Cooldown:0.#} sec\n"
                    + (spell.SpellRange > 0f ? $"Range: {spell.SpellRange:0.#}m\n\n" : "\n")
                    + AtlasTextSection.Rich(WithMastery(sections, spell, player));
                return;
            }

            int fusionRank = game.SpellRank(spell);
            var mastery = MasterySection(spell, player);
            if (fusionRank <= 0 && mastery == null) return;
            var fusionSections = new List<AtlasTextSection>();
            if (mastery != null) fusionSections.Add(mastery);
            string[] values = NativeSpellValues(spell, fusionRank, player).ToArray();
            string[] lines = (___Desc.text ?? "").TrimEnd().Split('\n');
            var nativeDescription = lines.Where(line => !line.StartsWith("Mana Cost: ", StringComparison.Ordinal)
                && (!IsDamageSpell(spell) || !line.StartsWith("Damage: ", StringComparison.Ordinal)));
            fusionSections.Insert(0, new AtlasTextSection("Current spell values",
                new[] { $"Mana cost {WorldrootGameplay.EffectiveCastingMana(spell, player)}" }.Concat(values).ToArray()));
            if (fusionRank > 0) ___Name.text = $"{spell.SpellName} +{fusionRank}";
            if (fusionRank > 0 || !spell.WornEffect && SpellConstellations.IsForClass(spell, player.CharacterClass))
                fusionSections.AddRange(SpellTierSections(spell, fusionRank));
            ___Desc.text = AtlasTextSection.Rich(fusionSections) + "\n\n" + string.Join("\n", nativeDescription);
        }

        private static string KeystoneBookType(Ability role, Technique technique)
        {
            if (role == Ability.Summon) return "Summon";
            switch (technique)
            {
                case Technique.Arc:
                case Technique.Arrow: return "Chaining attack";
                case Technique.Ash:
                case Technique.Bramble:
                case Technique.Cloud:
                case Technique.Comet:
                case Technique.Geyser:
                case Technique.Hail:
                case Technique.Quake:
                case Technique.Spores:
                case Technique.Sunburst:
                case Technique.Volley: return "Area effect";
                case Technique.Briars: return "Damage over time";
                case Technique.Grove:
                case Technique.Moonwell:
                case Technique.Cosmic:
                case Technique.Wisps: return "Recovery";
                default: return RequiresEnemy(role) || role == Ability.Companion ? "Targeted effect" : "Support";
            }
        }

        private static bool BeforeKeystoneHotkey(Spell ___AssignedSpell, Hotkeys.HKType ___thisHK, int ___FunctionKey)
        {
            var game = active;
            if (game == null || ___thisHK != Hotkeys.HKType.Spell || ___FunctionKey != -1 || ___AssignedSpell == null
                ) return true;
            if (DecodePaladin(___AssignedSpell.Id, PaladinSpellPrefix, out var art))
            {
                if (!game.CastPaladinArt(art)) game.ShowCastFailure(game.Status ?? "This Paladin keystone is unavailable.");
                return false;
            }
            if (DecodeReaver(___AssignedSpell.Id, out var reaverArt))
            {
                if (!game.CastReaverArt(reaverArt)) game.ShowCastFailure(game.Status ?? "This Reaver keystone is unavailable.");
                return false;
            }
            if (!Decode(___AssignedSpell.Id, KeystonePrefix, out int branch, out int node)) return true;
            game.Status = null;
            if (!game.CastAbility(branch, node))
                UpdateSocialLog.LogAdd(new ChatLogLine(game.Status ?? "Allocate this keystone in the Grand Atlas to cast it.",
                    ChatLogLine.LogType.SystemMessages, "lightblue"));
            return false;
        }

        private static void ShowKeystoneCooldown(Spell ___AssignedSpell, Hotkeys.HKType ___thisHK, ref float ___Cooldown)
        {
            var game = active;
            if (game == null || ___thisHK != Hotkeys.HKType.Spell || ___AssignedSpell == null
                ) return;
            if (DecodePaladin(___AssignedSpell.Id, PaladinSpellPrefix, out var art))
            {
                ___Cooldown = game.PaladinCooldownRemaining(art) * 60f;
                return;
            }
            if (DecodeReaver(___AssignedSpell.Id, out var reaverArt))
            {
                ___Cooldown = game.ReaverCooldownRemaining(reaverArt) * 60f;
                return;
            }
            if (!Decode(___AssignedSpell.Id, KeystonePrefix, out int branch, out int node)) return;
            game.abilityCooldown.TryGetValue(AbilityKey(branch, node), out float deadline);
            ___Cooldown = Math.Max(0f, Math.Max(deadline, game.nextAbility) - Time.time) * 60f;
        }

        private static IEnumerable<CodeInstruction> AddKeystoneLootBeforeCorpse(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var drops = AccessTools.Field(typeof(LootTable), nameof(LootTable.ActualDrops));
            int first = code.FindIndex(ins => ins.LoadsField(drops));
            if (first < 1 || code.Count(ins => ins.LoadsField(drops)) != 2)
                throw new InvalidOperationException("Could not locate the native corpse loot read.");
            var begin = new CodeInstruction(OpCodes.Ldarg_0);
            begin.labels.AddRange(code[first].labels);
            code[first].labels.Clear();
            code.Insert(first, begin);
            code.Insert(first + 1, new CodeInstruction(OpCodes.Call,
                AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(PrepareKeystoneDrop))));
            return code;
        }

        private static LootTable PrepareKeystoneDrop(LootTable loot, Character defeated)
        {
            var game = active;
            if (game == null || loot == null || defeated == null) return loot;
            try
            {
                if (Champions.EmptySplit(loot, defeated)) return loot;
                DungeonLoot.ReplaceRolledGear(loot, HeroicRewards.ActiveTier);
                Champions.AddReward(loot, defeated);
                RaidVows.AddReward(loot, defeated);
                RaidVault.AddReward(loot, defeated);
                BossTrophies.AddReward(loot, defeated);
                DungeonMaps.AddReward(loot, defeated);
                if (Champions.IsChampion(defeated)) HeroicRewards.FuseEliteDrops(loot, (Champions.TraitsOf(defeated) & (Champions.Trait.Warlord | Champions.Trait.Secret | Champions.Trait.World | Champions.Trait.Captain | Champions.Trait.Nemesis)) != 0,
                    HeroicRewards.ActiveTier, () => UnityEngine.Random.value);
                game.TryDropKeystoneScroll(loot, defeated, defeated.LastHitBy);
                ShowRareLootBeam(loot, defeated);
            }
            catch (Exception exception)
            {
                if (!game.reportedLootFailure)
                {
                    game.reportedLootFailure = true;
                    Debug.LogError("[AscendantRealms] Could not add keystone loot. " + exception);
                }
            }
            try { DungeonClear.ObserveKill(loot, defeated); }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Dungeon clear reward: " + exception); }
            try { ZoneEvents.ObserveKill(defeated); }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Zone event progress: " + exception); }
            ClassCombos.ObserveKill(defeated);
            try { Bestiary.ObserveKill(defeated, loot); }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Bestiary: " + exception); }
            try { Nemesis.ObserveKill(defeated); }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Nemesis: " + exception); }
            try { RaidVows.ObserveKill(defeated); }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Raid vow progress: " + exception); }
            try { BossBoons.ObserveKill(defeated); }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Boss boon: " + exception); }
            try { SecretBosses.ObserveKill(defeated); }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Secret boss progress: " + exception); }
            try { DungeonContracts.ObserveKill(defeated); }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Contract progress: " + exception); }
            return loot;
        }

        private void DisposeKeystoneAssets()
        {
            foreach (var spell in keystoneSpells)
            {
                if (spell == null) continue;
                if (spell.SpellIcon != null) UnityEngine.Object.Destroy(spell.SpellIcon);
                UnityEngine.Object.Destroy(spell);
            }
            for (int i = 0; i < reaverSpells.Length; i++)
            {
                if (reaverSpells[i] != null) UnityEngine.Object.Destroy(reaverSpells[i]);
                reaverSpells[i] = null;
            }
            foreach (var scroll in keystoneScrolls)
            {
                if (scroll == null) continue;
                UnityEngine.Object.Destroy(scroll);
            }
            if (keystoneIcons != null) UnityEngine.Object.Destroy(keystoneIcons);
        }
    }
}
