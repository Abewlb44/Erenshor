using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Every Heroic Tier belongs to another host, in dungeons and outdoors. A host brings its own creatures, spreads the area's
    // enemies its own way (TierLayout), closes other passages of a dungeon (TierGates) and fights in squads whose members have
    // jobs (TierSquads). It also has its own light, and bosses open with other moves (TierBossMechanics.KitAt).
    // Raids and Normal stay as they are, and so does everything while playing co-op: its enemies come from the co-op mod.
    internal static class TierWorlds
    {
        // How a host spreads the enemies of an area.
        internal enum Spread { Squads, Hunt, Swarm, Pairs, Camps }

        internal sealed class World
        {
            internal string Name, Host, Ground;
            internal Color Light;
            internal Spread Spread;
            // Squad size, the share of ordinary enemies in squads, and the share of squads on the move.
            internal int Size;
            internal float Share, Moving;
            // Passages closed in a dungeon, and how many gatekeepers hold each.
            internal int Gates, Keepers = 1;
            internal TierSquads.Role[] Roles;
            // Creatures of the host: the name of the game's own prefab and its level.
            internal (string Prefab, int Level)[] Family;
        }

        private static (string, int)[] Kin(string text) => text.Split(';').Select(entry => entry.Trim().Split('=')).Select(pair => (pair[0], int.Parse(pair[1]))).ToArray();

        private static readonly World[] Worlds =
        {
            new World { Name = "The Raiders", Light = new Color(1f, .78f, .52f), Spread = Spread.Squads, Size = 3, Share = .55f, Gates = 1,
                Host = "Bandits and mercenaries have moved in.", Ground = "Enemies stand in squads of three with quiet rooms between them. Up to one passage is closed.",
                Roles = new[] { TierSquads.Role.Shieldbearer },
                Family = Kin("Priel Recruit=6;A Highwayman Raider=13;A Highwayman Marauder=15;windwashed/Priel Enforcer=17;windwashed/Priel Deceiver=17;Sivakayan Raider=26;prielplateau/Priel Swiftblade=28;prielplateau/Priel Purist=30;prielplateau/Priel Soldier2=32;braxonian/Kingsman=34;prielplateau/Priel Consort=35") },
            new World { Name = "The Wild Hunt", Light = new Color(.6f, .95f, .5f), Spread = Spread.Hunt, Size = 4, Share = .6f, Moving = .7f,
                Host = "Wolves and bears hunt here.", Ground = "Packs of four roam from room to room. Nothing is barred, but nowhere stays safe.",
                Roles = new[] { TierSquads.Role.Caller },
                Family = Kin("Brown Bear=7;Molorai Attack Hound=10;A Grizzly Bear=12;silkengrass/Kodiak=17;blooming sepulcher/Stalking Wolf=19;silkengrass/Dire Wolf=22;braxonian/Desert Jackal=22;rockshade/Stone Hound=23;blooming sepulcher/Moss Covered Wolf=27;azynthi/Wild Ancestral Dog=32;azynthi/Watchdog=33;azynthi/Ancient Canine=36;plane of fernalla/Planar Wolf=40;plane of fernalla/Planar Grizzly=40") },
            new World { Name = "The Broken Halls", Light = new Color(.72f, .8f, .95f), Spread = Spread.Squads, Size = 3, Share = .5f, Gates = 3,
                Host = "Stone and fire have come alive.", Ground = "Up to three passages have collapsed or been barred: find another way, or their gatekeepers.",
                Roles = new[] { TierSquads.Role.Marksman, TierSquads.Role.Shieldbearer },
                Family = Kin("duskenlight/Vithean Elemental=8;A Rock Minion=17;windwashed/Rock Sprite=18;windwashed/Magma Sprite=18;windwashed/Stoneman Diamondine=19;rockshade/Stoneman Magi=23;rockshade/Rock Fiend=25;soluna landing/Living Meteorite=26;rockshade/Ruby Fiend=28;rockshade/Sapphire Fiend=28;plane of brax/Elemental Construct=42") },
            new World { Name = "The Infestation", Light = new Color(.75f, .95f, .4f), Spread = Spread.Swarm, Size = 6, Share = .75f, Gates = 1,
                Host = "Spiders and beetles nest here.", Ground = "Half again as many enemies, each much weaker, in thick nests.",
                Roles = new[] { TierSquads.Role.Bomber },
                Family = Kin("Mature Grass Spider=4;rockshade/Spark Beetle=11;portalevent/Portal Crawler=13;elderstone/Fungal Crawler=17;rockshade/Spark Beetle Soldier=17;blooming sepulcher/Canopy Crawler=19;loomingwood/Loomingwidow=19;shivering step/Daggerlegs=21;shivering step/Fearantula=23;rockshade/VolcanoScarab=23;azynthi/Deadweb Spider=34;plane of fernalla/Planar Crawler=40") },
            new World { Name = "The Cult", Light = new Color(.85f, .45f, .6f), Spread = Spread.Squads, Size = 4, Share = .65f, Gates = 1, Keepers = 2,
                Host = "A cult holds its rites here.", Ground = "Squads of four. Up to one passage is closed, barred by two gatekeepers in different places.",
                Roles = new[] { TierSquads.Role.Mender, TierSquads.Role.Shieldbearer },
                Family = Kin("Neophyte Necromancer=7;blacksalt/Acolyte=16;braxonian/Braxonian Fanatic=17;braxonian/Ember Acolyte=21;Sivakayan Cleric=26;blight/Blight Priest=27;fallen braxonia/Braxonian Tempest=29;azynthi/Faceless Necromancer=35;plane of soluna/Soluna Azynthian Corruptor=42") },
            new World { Name = "The Twin Shades", Light = new Color(.6f, .55f, .9f), Spread = Spread.Pairs, Size = 2, Share = .85f, Moving = .3f, Gates = 1,
                Host = "Shades walk here two by two.", Ground = "Almost every enemy has a partner, and some pairs wander. Up to one passage is closed.",
                Roles = new[] { TierSquads.Role.Twin },
                Family = Kin("stowaway npcs/A Sorrowful Spirit=4;duskenlight/Dryad Spirit=8;port azure npcs/Lost Guard=16;silkengrass/Lesser Shadow Man=17;silkengrass/Shadow Man=19;spectres/24 - Sivakayan Spectre=24;sundrown grotto/Buccaneer Ghost 1=25;spectres/28 - Sivakayan Spectre=28;fernalla/Spectre Caster=29;fernalla/Spectre Ancient=31;spectres/32 - Sivakayan Spectre=33;spectres/36 - Sivakayan Spectre=36;spectres/39 - Sivakayan Spectre=39") },
            new World { Name = "The War Camps", Light = new Color(1f, .55f, .35f), Spread = Spread.Camps, Size = 6, Share = .85f, Gates = 1,
                Host = "Ogres and giants march to war.", Ground = "A few great camps of six, and long empty halls between them.",
                Roles = new[] { TierSquads.Role.Captain, TierSquads.Role.Mender, TierSquads.Role.Marksman },
                Family = Kin("willowwatch/Grassland Ogre Hunter 1=5;Grassland Ogre Elder=8;underspine/Grassland Ogre Sentinel=11;underspine/Grassland Ogre Bruiser=13;elderstone/A Fungal Infected Brute=19;silkengrass/Dusken Giant=22;soluna landing/Wild Ogre=24;loomingwood/Forest Minotaur Soldier=25;loomingwood/Forest Minotaur  Lego=26;fallen braxonia/Braxonian Planar Guardian=32;plane of fernalla/Planar Lord=40") },
            new World { Name = "The Dream Maze", Light = new Color(.95f, .6f, 1f), Spread = Spread.Hunt, Size = 3, Share = .6f, Moving = .4f, Gates = 4,
                Host = "Faeries and nightmares have woven a maze.", Ground = "Up to four passages are barred or gone, and patrols walk what is left.",
                Roles = new[] { TierSquads.Role.Caller, TierSquads.Role.Marksman },
                Family = Kin("Faerie Drone=8;Faerie Guard=9;portalevent/Portal Fiend=14;portalevent/Portal Spirit=15;shivering step/Boogeyman=19;shivering step/Dreambear=22;shivering step/Fright=22;shivering step/Nightmare=23;ripperkeep/Faerie Windchild=28;ripperkeep/Faerie Enchantress=28;ripperkeep/Faerie Foliagian=28;blight/Lurker=29;blooming sepulcher/Fawn of Fernalla=35") },
            new World { Name = "The Dead Legion", Light = new Color(.55f, .95f, .8f), Spread = Spread.Swarm, Size = 6, Share = .8f, Gates = 2,
                Host = "A legion of the dead has risen.", Ground = "Half again as many enemies in ranks behind their captains. Up to two passages are closed.",
                Roles = new[] { TierSquads.Role.Captain, TierSquads.Role.Bomber },
                Family = Kin("Brittle Skeelton=4;Sturdy Skeleton=6;Skeleton Soldier=8;fernalla/Aging Remains=15;braxonian/Desert Mummy=16;malaroth/Drowned Pirate=18;braxonian/Scorched Skeleton 1=18;sundrown grotto/Pirate Skeleton=23;sundrown grotto/Buccaneer Skeleton=24;silkengrass/Giant Skeleton=25;soluna landing/Ancient Guard=26;ripperportal/Shambler=29;soluna landing/Ancient Guard Captain=30;azynthi/Azynthian Ghoul=35") },
            new World { Name = "The Long Night", Light = new Color(.8f, .5f, .95f), Spread = Spread.Camps, Size = 5, Share = .75f, Moving = .25f, Gates = 3, Keepers = 2,
                Host = "Demons from beyond hold this place.", Ground = "Squads of five, some of them on the move. Up to three passages are closed, each by two gatekeepers.",
                Roles = new TierSquads.Role[0],
                Family = Kin("A Lesser Avatar of Sivakaya=8;portalevent/Portal Fiend=14;silkengrass/Lesser Shadow Man=17;blight/Shiverman=19;fernallanportal/Nightmarian Knight=21;shivering step/Phantasmal Demon=23;blight/Obsidian Horror=27;loomingwood/Aetherfiend=27;blight/Doomwalker=27;blight/Blight Demon=30;azynthi/Azynthian Firebone=34;azynthi/Azynthian Icebone=34;azynthi/Gargoth=35;plane of soluna/Shadow=40") }
        };
        internal static IEnumerable<World> All => Worlds;
        // The normal world keeps its own enemies: some of them only stand together.
        internal static readonly World Loose = new World
        {
            Name = "", Host = "", Ground = "", Light = Color.white, Spread = Spread.Squads, Size = 3, Share = .3f, Moving = .25f,
            Roles = new[] { TierSquads.Role.Mender, TierSquads.Role.Shieldbearer, TierSquads.Role.Caller }, Family = new (string, int)[0]
        };

        // Its dungeons are fought pack by pack.
        internal static readonly World Halls = new World
        {
            Name = "", Host = "", Ground = "", Light = Color.white, Spread = Spread.Squads, Size = 3, Share = .5f, Moving = .15f, Roles = Loose.Roles, Family = Loose.Family
        };

        internal const int DeedNeeded = 12;
        // The live test chooses when the hosts are here.
        internal static bool PausedForTest;

        internal static World At(int tier) => tier < 1 ? null : Worlds[Math.Min(tier, Worlds.Length) - 1];
        internal static string NameOf(int tier) => At(tier)?.Name ?? "";
        internal static string Describe(int tier) => At(tier) is World world ? world.Host + " " + world.Ground : "";

        // The last tier has other squads every day.
        internal static TierSquads.Role[] RolesOf(int tier, string zone, long day)
        {
            var world = At(tier);
            if (world == null) return new TierSquads.Role[0];
            if (world.Roles.Length > 0) return world.Roles;
            var random = new System.Random(unchecked(DungeonContracts.StableHash(zone) * 31 + (int)day));
            return TierSquads.All.Where(role => role != TierSquads.Role.Twin).OrderBy(_ => random.Next()).Take(3).ToArray();
        }

        internal static string[] Journal(int tier, string zone)
        {
            var world = At(tier);
            if (world == null) return new string[0];
            return new[] { world.Host + " " + world.Ground }
                .Concat(RolesOf(tier, zone, DungeonTwists.Today).Select(role => $"{TierSquads.Title(role)}: {TierSquads.Describe(role)}"))
                .Concat(new[] { "Places that hold little more than bosses keep their own enemies." })
                .Concat(world.Roles.Length == 0 ? new[] { "Other squads come tomorrow." } : new string[0]).ToArray();
        }

        // --- The visit --------------------------------------------------------------------------------------------------------

        private static readonly HashSet<string> paid = new HashSet<string>(StringComparer.Ordinal);
        private static string path;
        private static int scene, tier, deed;
        private static bool announced;
        private static float began;

        private static Character Me => GameData.PlayerStats != null ? GameData.PlayerStats.Myself : null;
        internal static bool Place(string zone) => DungeonClear.IsDungeon(zone) || DungeonClear.IsOutdoor(zone);
        internal static bool Here => scene != 0 && tier > 0 && TierLayout.Squads.Count > 0;
        internal static int Tier => tier;

        internal static void Tick()
        {
            var active = SceneManager.GetActiveScene();
            var player = GameData.PlayerStats;
            if (player?.Myself != null && !GameData.Zoning && !GameData.InCharSelect)
                try { TierLayout.Follow(active); }
                catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Tier layout: " + exception); }
            if (player?.Myself != null && !GameData.Zoning && !GameData.InCharSelect && TierLayout.Packs && TierLayout.In(active))
            {
                if (scene != active.handle || tier != 0) { scene = active.handle; tier = 0; TierGates.Forget(); TierSquads.Forget(); }
                try { TierSquads.Tick(player.Myself, 0); Patrols.Tick(player.Myself); }
                catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Packs: " + exception); }
                return;
            }
            if (player?.Myself == null || GameData.Zoning || GameData.InCharSelect || !Place(active.name) || TierLayout.Tier < 1 || !TierLayout.In(active))
            {
                if (scene != 0) { scene = 0; tier = 0; TierGates.Forget(); TierSquads.Forget(); }
                return;
            }
            if (scene != active.handle || tier != TierLayout.Tier)
            {
                scene = active.handle; tier = TierLayout.Tier;
                deed = 0; announced = false; began = Time.time;
                TierGates.Forget(); TierSquads.Forget();
            }
            Load(player);
            // Some places belong to their bosses alone.
            if (!Here) return;
            if (!announced && Time.time - began > 3f)
            {
                announced = true;
                TierBossMechanics.Announce(NameOf(tier), Color.Lerp(LightOf(tier), Color.white, .3f));
                UpdateSocialLog.LogAdd($"{NameOf(tier)}. {Describe(tier)}", "yellow");
            }
            try { TierGates.Tick(player.Myself, tier); TierSquads.Tick(player.Myself, tier); Patrols.Tick(player.Myself); }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Tier world: " + exception); }
        }

        internal static void Gold(int amount) { if (GameData.PlayerInv != null && amount > 0) GameData.PlayerInv.Gold += amount; }

        internal static void Install(Harmony harmony) { TierLayout.Install(harmony); TierSquads.Install(harmony); }

        // --- The deed of the visit ----------------------------------------------------------------------------------------------

        internal static int DeedDone => deed;
        // Small places ask for less.
        internal static int DeedGoal => Math.Min(DeedNeeded, Math.Max(2, TierLayout.Squads.Count * 2));
        internal static int DeedSeals(int tier) => 2 + tier / 2;
        internal static int DeedGold(int tier, int level) => Mathf.RoundToInt(30f * level * (1f + .1f * tier));
        private static string DeedKey(long day) => $"{SceneManager.GetActiveScene().name}|{tier}|{day}";
        internal static bool Paid => paid.Contains(DeedKey(DungeonTwists.Today));

        internal static void Deed(int worth)
        {
            if (tier < 1 || deed >= DeedGoal || path == null || Paid) return;
            deed = Math.Min(DeedGoal, deed + worth);
            if (deed < DeedGoal) return;
            var player = GameData.PlayerStats;
            paid.RemoveWhere(key => !key.EndsWith("|" + DungeonTwists.Today, StringComparison.Ordinal));
            paid.Add(DeedKey(DungeonTwists.Today));
            Save();
            int seals = DeedSeals(tier), gold = DeedGold(tier, player.Level);
            DungeonContracts.AddSeals(seals, tier);
            Gold(gold);
            TierBossMechanics.Announce("World deed complete", LightOf(tier));
            UpdateSocialLog.LogAdd($"You broke the hold of {NameOf(tier)} here: {DungeonContracts.SealName(seals, tier)} and {gold:N0} gold. Another area, tier or day pays again.", "yellow");
        }

        private static void Load(Stats player)
        {
            string profile = FusionTestSession.StoragePath(player), file = profile == null ? null : profile + ".tier-worlds-v1";
            if (file == path) return;
            paid.Clear();
            path = null;
            if (file == null) return;
            try
            {
                if (File.Exists(file)) foreach (string line in File.ReadAllLines(file)) if (line.Split('|').Length == 3) paid.Add(line);
                path = file;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] World deeds. " + exception); }
        }

        private static void Save()
        {
            try { SaveFile.Write(path, string.Join("\n", paid)); }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] World deeds. " + exception); }
        }

        internal static void ForgetPaidForTest() { deed = 0; paid.Clear(); if (path != null) Save(); }
        internal static void ReloadForTest() => path = null;

        // --- Light --------------------------------------------------------------------------------------------------------------

        internal static Color LightOf(int tier) => At(tier)?.Light ?? Color.white;
        private static Color ambient, ambientSet, fogged, fogSet;
        private static int shone;

        // The area keeps its own light and day, coloured by the world. Whatever the game sets anew is coloured again.
        // After the frame's updates: some areas set their light in every one of them.
        internal static void Shine()
        {
            if (scene == 0) { shone = 0; return; }
            bool on = tier > 0;
            if (!on && shone != scene) return;
            if (RenderSettings.ambientLight != ambientSet || shone != scene) ambient = RenderSettings.ambientLight;
            if (RenderSettings.fogColor != fogSet || shone != scene) fogged = RenderSettings.fogColor;
            if (!on) { RenderSettings.ambientLight = ambient; RenderSettings.fogColor = fogged; shone = 0; return; }
            shone = scene;
            var tint = LightOf(tier);
            const float strength = .45f;
            RenderSettings.ambientLight = ambientSet = Mix(ambient, tint, strength);
            RenderSettings.fogColor = fogSet = Mix(fogged, tint, strength);
            // Unity may round what it is given.
            ambientSet = RenderSettings.ambientLight; fogSet = RenderSettings.fogColor;
        }

        // As bright as before, in another colour.
        internal static Color Mix(Color own, Color tint, float strength)
        {
            float bright = Mathf.Max(.02f, own.grayscale) / Mathf.Max(.05f, tint.grayscale);
            var mixed = Color.Lerp(own, new Color(tint.r * bright, tint.g * bright, tint.b * bright), strength);
            mixed.a = own.a;
            return mixed;
        }

        // --- The panel ----------------------------------------------------------------------------------------------------------

        private static bool Visible => Here && !GameData.Zoning && !GameData.InCharSelect && GameData.PlayerStats != null;
        internal static float Bottom => Visible ? Panel.yMax : BoonPanel.Bottom;
        private static Rect Panel
        {
            get
            {
                float width = Mathf.Min(330f, Screen.width - 24f);
                return new Rect((Screen.width - width) / 2f, BoonPanel.Bottom + 6f, width, 30f + 18f * Lines().Count());
            }
        }

        internal static IEnumerable<string> Lines()
        {
            string way = TierGates.Status(), fight = TierSquads.Status();
            if (way != null) yield return way;
            if (fight != null) yield return fight;
        }

        internal static string Way(Vector3 to)
        {
            var offset = to - Me.transform.position;
            offset.y = 0f;
            var view = Camera.main != null ? Camera.main.transform.forward : Me.transform.forward;
            view.y = 0f;
            float angle = Vector3.SignedAngle(view, offset, Vector3.up);
            string side = Mathf.Abs(angle) < 35f ? "ahead" : Mathf.Abs(angle) > 145f ? "behind" : angle < 0f ? "left" : "right";
            return $"{offset.magnitude:0} m {side}";
        }

        private static GUIStyle line;
        internal static void Draw(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            if (!Visible) return;
            line ??= new GUIStyle(theme.Column) { wordWrap = false, clipping = TextClipping.Clip };
            var panel = Panel;
            skin.Panel(panel);
            var tint = GUI.contentColor;
            GUI.BeginGroup(new Rect(panel.x + 12, panel.y + 3, panel.width - 24, panel.height - 6));
            try
            {
                float width = panel.width - 24;
                GUI.contentColor = Color.Lerp(LightOf(tier), Color.white, .35f);
                GUI.Label(new Rect(0, 0, width - 92, 24), NameOf(tier), theme.RowName);
                GUI.contentColor = tint;
                GUI.Label(new Rect(width - 92, 2, 92, 20), Paid ? "Deed done" : $"Deed {deed}/{DeedGoal}", line);
                float y = 23;
                foreach (string text in Lines()) { GUI.Label(new Rect(0, y, width, 18), text, line); y += 18; }
            }
            finally { GUI.EndGroup(); GUI.contentColor = tint; }
        }
    }
}
