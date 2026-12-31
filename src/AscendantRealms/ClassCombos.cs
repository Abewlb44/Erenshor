using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Three combos for each class: three kinds of ability in the right order set off a finisher. Every build has abilities of
    // each kind, the class's own spells and skills count as well as keystones.
    internal static class ClassCombos
    {
        internal enum Kind { Open, Build, Finish, Guard }
        internal enum Folk { None, Paladin, Druid, Reaver }

        internal sealed class Combo
        {
            internal string Name, Does;
            internal Kind[] Steps;
            // An attack repeats a share of what you dealt; the others mend you.
            internal bool Attack;
            // Or the next attack is free: a Finisher keeps the orbs, a Reaper the Souls, and a Druid's ability gives its mana back.
            internal bool Free;
        }

        internal const float Between = 8f, Rest = 12f, Share = .2f, Reach = 5f, LandsAfter = .8f, Mend = .08f, Rider = .03f, FreeRest = 25f, FreeFor = 15f;
        private static readonly Combo[] Paladin =
        {
            new Combo { Name = "Burst of Light", Attack = true, Steps = new[] { Kind.Open, Kind.Build, Kind.Finish }, Does = "Light bursts from the enemy and restores 3% of your health." },
            new Combo { Name = "Oath of Dawn", Steps = new[] { Kind.Guard, Kind.Open, Kind.Build }, Does = "Restores 8% of your health and shields you for as much." },
            new Combo { Name = "Unspent Light", Free = true, Steps = new[] { Kind.Build, Kind.Guard, Kind.Open }, Does = "Your next Judgement within 15 seconds gets the full bonus of your Sun and Moon orbs and keeps them." }
        };
        private static readonly Combo[] Druid =
        {
            new Combo { Name = "Wrath of the Grove", Attack = true, Steps = new[] { Kind.Open, Kind.Guard, Kind.Finish }, Does = "A storm breaks over the enemy and restores 3% of your mana." },
            new Combo { Name = "Second Spring", Steps = new[] { Kind.Finish, Kind.Open, Kind.Guard }, Does = "Restores 8% of your health and shields you for as much." },
            new Combo { Name = "Quiet Roots", Free = true, Steps = new[] { Kind.Guard, Kind.Open, Kind.Finish }, Does = "Your next ability within 15 seconds gives back all of its mana." }
        };
        private static readonly Combo[] Reaver =
        {
            new Combo { Name = "Soul Harvest", Attack = true, Steps = new[] { Kind.Open, Kind.Build, Kind.Finish }, Does = "The souls you tore loose explode, and you feed on 3% of your health." },
            new Combo { Name = "Blood Oath", Steps = new[] { Kind.Open, Kind.Guard, Kind.Build }, Does = "Restores 8% of your health and shields you for as much." },
            new Combo { Name = "Patient Hunger", Free = true, Steps = new[] { Kind.Build, Kind.Guard, Kind.Open }, Does = "Your next Reap within 15 seconds gets the full bonus of your Souls and keeps them." }
        };

        internal static Combo[] Of(Folk folk) => folk == Folk.Paladin ? Paladin : folk == Folk.Druid ? Druid : folk == Folk.Reaver ? Reaver : Array.Empty<Combo>();
        internal static Folk Mine
        {
            get
            {
                var player = GameData.PlayerStats;
                if (player == null || GameData.InCharSelect || !FusionTestSession.IsActive(player)) return Folk.None;
                return FusionGameplay.IsPaladin(player) ? Folk.Paladin : FusionGameplay.IsReaver(player) ? Folk.Reaver : WorldrootGameplay.IsDruid(player) ? Folk.Druid : Folk.None;
            }
        }

        internal static string Word(Folk folk, Kind kind) => folk switch
        {
            Folk.Paladin => kind switch { Kind.Open => "Bash", Kind.Build => "Strike", Kind.Finish => "Judgement", _ => "Guard" },
            Folk.Druid => kind switch { Kind.Open => "Seed", Kind.Guard => "Bloom", _ => "Storm" },
            _ => kind switch { Kind.Open => "Corrupt", Kind.Build => "Tear", Kind.Finish => "Reap", _ => "Ward" }
        };
        internal static Kind[] Kinds(Folk folk) => folk == Folk.Druid ? new[] { Kind.Open, Kind.Guard, Kind.Finish } : new[] { Kind.Open, Kind.Build, Kind.Finish, Kind.Guard };
        internal static string Which(Folk folk, Kind kind) => folk switch
        {
            Folk.Paladin => kind switch { Kind.Open => "Openers and stuns", Kind.Build => "Builders and damage spells", Kind.Finish => "Finishers: they spend orbs", _ => "Heals, wards and auras" },
            Folk.Druid => kind switch { Kind.Open => "Damage over time, roots, slows and ground effects", Kind.Guard => "Heals, shields and pets", _ => "Direct damage" },
            _ => kind switch { Kind.Open => "Builders and damage over time", Kind.Build => "Detonators and direct damage spells", Kind.Finish => "Reapers and weapon skills", _ => "Wards, taunts and heals" }
        };
        internal static string Effect(Combo combo) => combo.Does + (combo.Attack ? " Deals 20% of the damage you dealt during the combo to every enemy within 5 yards." : "");
        private static string Path(Folk folk, Combo combo) => string.Join(" > ", combo.Steps.Select(step => Word(folk, step)));

        internal static string[] Guide(string name)
        {
            var folk = (Folk)Enum.Parse(typeof(Folk), name);
            string kinds = folk switch
            {
                Folk.Paladin => "Bash: openers, such as Shield Bash, Stunning Strike and Judgment of the Bulwark. Strike: builders, such as Slash and Bash and your damage spells. Judgement: finishers, such as Judgment of Reckoning and Celestial Smite. Guard: heals, wards and auras.",
                Folk.Druid => "Seed: damage over time, roots, slows and ground effects. Bloom: heals, shields and pets. Storm: direct damage.",
                _ => "Corrupt: builders and damage over time. Tear: detonators and direct damage spells. Reap: reapers and weapon skills. Ward: wards, taunts and heals."
            };
            return new[] { "Use three kinds of ability in the right order, each within 8 seconds of the last and nothing of another kind between them. A combo needs 12 seconds before it works again, one that makes an attack free 25 seconds. \"Combos\" above lists your abilities of each kind.", kinds }
                .Concat(Of(folk).Select(combo => $"{combo.Name}: {Path(folk, combo)}. {Effect(combo)}")).ToArray();
        }

        internal static void Install(Harmony harmony) => harmony.Patch(AccessTools.DeclaredMethod(typeof(UseSkill), nameof(UseSkill.DoSkill), new[] { typeof(Skill), typeof(Character) }),
            postfix: new HarmonyMethod(typeof(ClassCombos), nameof(AfterSkill)));

        private static readonly List<Kind> used = new List<Kind>();
        private static readonly float[] ready = new float[3];
        private static readonly Dictionary<Character, int> dealt = new Dictionary<Character, int>();
        private static float lastAt = -99f, landsAt;
        private static Combo landing, shown;
        private static Character target;
        private static float shownUntil;
        // Until when the next attack is free, and from when: not the very ability that ended the combo.
        private static float freeUntil, freeFrom;
        private static bool Free => Time.time >= freeFrom && Time.time < freeUntil;
        internal static int UsesForTest;
        // A Finisher is about to take the orbs.
        internal static bool KeepOrbs()
        {
            if (!Free || Mine != Folk.Paladin) return false;
            freeUntil = 0f;
            return true;
        }
        private static void Refund(int mana)
        {
            var player = GameData.PlayerStats;
            if (mana <= 0 || !Free || player == null) return;
            freeUntil = 0f;
            player.CurrentMana = Math.Min(player.GetCurrentMaxMana(), player.CurrentMana + mana);
        }
        internal static string Landed { get; private set; }
        internal static int LastDamage { get; private set; }

        private static void AfterSkill(UseSkill __instance, bool __result, Skill __0, Character __1)
        {
            if (!__result || __0 == null || GameData.PlayerControl == null || __instance.gameObject != GameData.PlayerControl.gameObject) return;
            WindUps.SkillUsed(__0, __1);
            DangerSpells.SkillUsed(__0, __1);
            if (Mine != Folk.None) Use(FusionGameplay.ComboKind(__0, Mine), __1);
        }

        internal static void KeystoneUsed(string key, int mana) { var folk = Mine; if (folk == Folk.Druid) Refund(mana); if (folk != Folk.None) Use(FusionGameplay.ComboKind(key, folk), GameData.PlayerControl?.CurrentTarget); }
        internal static void SpellUsed(Spell spell, Character on)
        {
            var folk = Mine;
            if (folk == Folk.None || spell == null || spell.WornEffect) return;
            if (folk == Folk.Druid) Refund(spell.ManaCost);
            Use(FusionGameplay.ComboKind(spell, folk), on);
        }

        internal static void Use(Kind? kind, Character on)
        {
            var player = GameData.PlayerStats;
            // One keystone may be both: it is reported when it is used and again when its spell resolves.
            if (kind == null || player?.Myself == null || Time.time - lastAt < .35f) return;
            if (!GameData.InCombat && !(on != null && on.MyNPC != null && on.MyNPC.CurrentAggroTarget != null)) return;
            var folk = Mine;
            if (Time.time - lastAt > Span) used.Clear();
            if (used.Count == 0 && landing == null) dealt.Clear();
            lastAt = Time.time;
            UsesForTest++;
            used.Add(kind.Value);
            var combos = Of(folk);
            for (int i = 0; i < combos.Length; i++)
            {
                int steps = combos[i].Steps.Length;
                if (Time.time < ready[i] || landing != null || used.Count < steps || !used.Skip(used.Count - steps).SequenceEqual(combos[i].Steps)) continue;
                ready[i] = Time.time + (combos[i].Free ? FreeRest : Rest) * (BossTrophies.Has(BossTrophies.Power.QuickReturn) ? BossTrophies.ReturnRest : 1f)
                    + (combos[i].Attack && BossTrophies.Has(BossTrophies.Power.SecondEcho) ? BossTrophies.EchoRest : 0f);
                landing = combos[i]; landsAt = Time.time + (landing.Attack ? LandsAfter : .1f);
                target = on != null && on != player.Myself && on.MyNPC != null && !FusionGameplay.Friendly(on, player.Myself) ? on : null;
                used.Clear();
                if (BossTrophies.Has(BossTrophies.Power.RollingThunder))
                {
                    used.Add(kind.Value);
                    if (Best(folk) == null) used.Clear();
                }
                return;
            }
            // Only what may still become a combo is remembered, and only what was dealt meanwhile counts.
            while (used.Count > 0 && Best(folk) == null) used.RemoveAt(0);
        }

        // The combo that what was used so far begins, and how far it has come.
        private static (Combo Combo, int Done)? Best(Folk folk)
        {
            var combos = Of(folk);
            for (int i = 0; i < combos.Length; i++)
                if (Time.time >= ready[i] && used.Count > 0 && used.Count < combos[i].Steps.Length && combos[i].Steps.Take(used.Count).SequenceEqual(used)) return (combos[i], used.Count);
            return null;
        }

        // Every kind of ability that continues a combo from here.
        internal static HashSet<Kind> Next(Folk folk)
        {
            var next = new HashSet<Kind>();
            if (used.Count == 0 || landing != null || Time.time - lastAt > Span) return next;
            var combos = Of(folk);
            for (int i = 0; i < combos.Length; i++)
                if (Time.time >= ready[i] && used.Count < combos[i].Steps.Length && combos[i].Steps.Take(used.Count).SequenceEqual(used)) next.Add(combos[i].Steps[used.Count]);
            return next;
        }

        internal static void AfterHit(Character hit, Character attacker, int health, bool added)
        {
            if (added || used.Count == 0 && landing == null || hit == null || hit.MyStats == null || attacker == null || attacker != GameData.PlayerStats?.Myself || hit == attacker) return;
            int lost = health - Math.Max(0, hit.MyStats.CurrentHP);
            if (lost <= 0) return;
            dealt.TryGetValue(hit, out int sum);
            dealt[hit] = (int)Math.Min(2000000000L, (long)sum + lost);
        }

        // A kill of the player's, for the trophy that hastens combos.
        internal static void ObserveKill(Character defeated)
        {
            var me = GameData.PlayerStats?.Myself;
            if (defeated == null || me == null || defeated.LastHitBy != me || !BossTrophies.Has(BossTrophies.Power.HarvestMoon)) return;
            for (int i = 0; i < ready.Length; i++) ready[i] -= BossTrophies.MoonSooner;
        }

        private static float Span => BossTrophies.Has(BossTrophies.Power.LongMemory) ? BossTrophies.MemoryBetween : Between;
        internal static float ReadyInForTest(int combo) => ready[combo] - Time.time;
        private static float breathAt;
        private static (Character Target, int Damage, float At)? echo;

        internal static void Tick()
        {
            if (echo is (Character again, int half, float when) && Time.time >= when)
            {
                echo = null;
                if (again != null && GameData.PlayerStats?.Myself != null && GameData.PlayerStats.Myself.Alive && !GameData.Zoning) Strike(again, half, "Second Echo", BossTrophies.Has(BossTrophies.Power.BreakingWave) ? BossTrophies.WaveReach : Reach, false);
            }
            if (Time.time >= breathAt && GameData.PlayerStats is Stats low && low.Myself != null && low.Myself.Alive && low.CurrentHP < low.CurrentMaxHP * BossTrophies.BreathBelow && BossTrophies.Has(BossTrophies.Power.LastBreath))
            {
                breathAt = Time.time + BossTrophies.BreathEvery;
                Array.Clear(ready, 0, ready.Length);
            }
            if (used.Count > 0 && Time.time - lastAt > Span) used.Clear();
            if (landing == null || Time.time < landsAt) return;
            var combo = landing;
            landing = null;
            var player = GameData.PlayerStats;
            var me = player?.Myself;
            if (me == null || !me.Alive || GameData.Zoning) { dealt.Clear(); return; }
            var folk = Mine;
            Landed = combo.Name; LastDamage = 0;
            shown = combo; shownUntil = Time.time + 2f;
            var color = folk == Folk.Paladin ? new Color(1f, .88f, .5f) : folk == Folk.Druid ? new Color(.5f, .9f, .6f) : new Color(.75f, .35f, .9f);
            if (combo.Free)
            {
                float waits = BossTrophies.Has(BossTrophies.Power.LingeringGift) ? BossTrophies.GiftFor : FreeFor;
                freeFrom = Time.time + .6f; freeUntil = Time.time + waits;
                if (folk == Folk.Reaver) FusionGameplay.ComboFreeReap(waits);
                KeystoneVisuals.GroundPulse(me.transform.position, color, 3f, KeystoneParticles.Motion.Stars);
                dealt.Clear();
                return;
            }
            if (!combo.Attack)
            {
                int amount = Mathf.Max(1, Mathf.RoundToInt(player.CurrentMaxHP * Mend));
                if (BossTrophies.Has(BossTrophies.Power.UnbrokenVow)) amount = Mathf.RoundToInt(amount * BossTrophies.VowWard);
                else Heal(player, amount);
                FusionGameplay.BoonWard(amount, amount, combo.Name);
                KeystoneVisuals.GroundPulse(me.transform.position, color, 3f, KeystoneParticles.Motion.Stars);
                dealt.Clear();
                return;
            }
            // The one who took the most, when the last of them has fallen or none was chosen.
            if (target == null || !dealt.ContainsKey(target)) target = dealt.Where(pair => pair.Key != null).OrderByDescending(pair => pair.Value).Select(pair => pair.Key).FirstOrDefault();
            int total = target != null && dealt.TryGetValue(target, out int sum) ? sum : 0;
            dealt.Clear();
            if (total <= 0) return;
            bool wave = BossTrophies.Has(BossTrophies.Power.BreakingWave), point = BossTrophies.Has(BossTrophies.Power.SinglePoint), feast = BossTrophies.Has(BossTrophies.Power.RedFeast);
            LastDamage = Mathf.Max(1, Mathf.RoundToInt(total * (wave ? BossTrophies.WaveShare : point ? BossTrophies.PointShare : feast ? BossTrophies.FeastShare : Share)));
            Strike(target, LastDamage, combo.Name, wave ? BossTrophies.WaveReach : Reach, point);
            if (BossTrophies.Has(BossTrophies.Power.SecondEcho)) echo = (target, Mathf.Max(1, Mathf.RoundToInt(LastDamage * BossTrophies.EchoShare)), Time.time + BossTrophies.EchoAfter);
            float rider = feast ? BossTrophies.FeastHeal : Rider;
            if (folk == Folk.Druid) player.CurrentMana = Math.Min(player.GetCurrentMaxMana(), player.CurrentMana + Mathf.RoundToInt(player.GetCurrentMaxMana() * rider));
            else Heal(player, Mathf.RoundToInt(player.CurrentMaxHP * rider));
        }

        internal static int StruckForTest;
        private static void Strike(Character target, int damage, string name, float reach, bool alone)
        {
            var folk = Mine;
            var at = target.transform.position;
            var color = folk == Folk.Paladin ? new Color(1f, .88f, .5f) : folk == Folk.Druid ? new Color(.5f, .9f, .6f) : new Color(.75f, .35f, .9f);
            KeystoneVisuals.Wave(at + Vector3.up * .4f, alone ? 1.5f : reach, color, .35f, .6f);
            KeystoneVisuals.GroundPulse(at, color, (alone ? 1.5f : reach) * .7f, folk == Folk.Paladin ? KeystoneParticles.Motion.Stars : folk == Folk.Druid ? KeystoneParticles.Motion.Spores : KeystoneParticles.Motion.Embers);
            var type = folk == Folk.Druid ? GameData.DamageType.Elemental : folk == Folk.Reaver ? GameData.DamageType.Void : GameData.DamageType.Magic;
            var near = alone ? new[] { target } : UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => DungeonClear.Combatant(npc) || npc.GetComponent<Character>() == target).Select(npc => npc.GetComponent<Character>())
                .Where(one => one != null && one.Alive && one.MyStats != null && Vector3.Distance(one.transform.position, at) <= reach && (one == target || one.MyNPC?.CurrentAggroTarget != null)).ToArray();
            StruckForTest = near.Length;
            if (BossTrophies.Has(BossTrophies.Power.SuddenSilence)) foreach (var one in near) { DangerSpells.Interrupt(one); WindUps.Interrupt(one); }
            BossBoons.Quietly(() => { foreach (var one in near) if (one != null && one.Alive) FusionGameplay.BoonHit(one, damage, type, name); });
        }

        private static void Heal(Stats player, int amount) => player.CurrentHP = Math.Min(player.CurrentMaxHP, player.CurrentHP + amount);

        internal static string Status()
        {
            if (shown != null && Time.time < shownUntil) return shown.Name + "!";
            var folk = Mine;
            if (folk == Folk.None) return "";
            // A Reaver's status already shows its free Reap.
            if (!(Best(folk) is (Combo combo, int done))) return Time.time < freeUntil && folk != Folk.Reaver ? folk == Folk.Paladin ? "Your next Judgement keeps your orbs" : "Your next ability costs no mana" : "";
            return $"{combo.Name}: " + string.Join("  >  ", combo.Steps.Select((step, i) => i < done ? $"<color=#8CD98C>{Word(folk, step)}</color>" : i == done ? $"<b>{Word(folk, step)}</b>" : $"<color=#A0A0A0>{Word(folk, step)}</color>"));
        }

        private static GUIStyle style;
        internal static void Draw(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            if (GameData.Zoning || GameData.InCharSelect || GameData.PlayerStats == null) return;
            string text = Status();
            if (text.Length == 0) return;
            style ??= new GUIStyle(theme.Status) { richText = true, alignment = TextAnchor.MiddleCenter, wordWrap = false };
            var content = new GUIContent(text);
            float width = Mathf.Min(Screen.width - 24f, style.CalcSize(content).x + 28f);
            var panel = new Rect((Screen.width - width) / 2f, Screen.height * .68f, width, 28f);
            skin.Panel(panel);
            GUI.Label(new Rect(panel.x + 6f, panel.y, width - 12f, 28f), content, style);
        }

        internal static void ForgetForTest() { used.Clear(); dealt.Clear(); landing = null; echo = null; breathAt = 0f; lastAt = -99f; Array.Clear(ready, 0, ready.Length); Landed = null; freeUntil = 0f; }
    }

    internal sealed partial class FusionGameplay
    {
        internal static ClassCombos.Kind? ComboKind(string key, ClassCombos.Folk folk)
        {
            if (key == null) return null;
            if (folk == ClassCombos.Folk.Paladin) return DecodePaladin(key, "paladin_", out var paladin) && (int)paladin < KeystoneJobs.Length ? Of(KeystoneJobs[(int)paladin].Role) : (ClassCombos.Kind?)null;
            if (folk == ClassCombos.Folk.Reaver) return TryReaverMasteryKey(key, out var reaver) ? ReaverRoleOf(reaver) switch
            {
                ReaverRole.Builder => ClassCombos.Kind.Open, ReaverRole.Detonator => ClassCombos.Kind.Build, ReaverRole.Reaper => ClassCombos.Kind.Finish, _ => ClassCombos.Kind.Guard
            } : (ClassCombos.Kind?)null;
            if (!BoonAbility(key, out int branch, out int node) || node < 18 || node > 19 || branch < 0 || branch >= EndStars.GetLength(0)) return null;
            return EndStars[branch, node - 18] switch
            {
                Ability.Field or Ability.Control => ClassCombos.Kind.Open, Ability.Strike or Ability.Siphon => ClassCombos.Kind.Finish, _ => ClassCombos.Kind.Guard
            };
        }

        internal static void ComboFreeReap(float seconds) { if (active != null) active.freeSoulSpendUntil = Mathf.Max(active.freeSoulSpendUntil, Time.time + seconds); }

        // What a class can use for its combos. Of the character's own class also the spells and skills it has learned.
        internal static List<(string Name, ClassCombos.Kind Kind, bool Mine)> ComboAbilities(ClassCombos.Folk folk)
        {
            var found = new List<(string Name, ClassCombos.Kind Kind, bool Mine)>();
            bool mine = folk == ClassCombos.Mine;
            void Add(string name, ClassCombos.Kind? kind, bool own)
            {
                if (kind != null && !string.IsNullOrEmpty(name) && !found.Any(one => one.Name == name)) found.Add((name, kind.Value, own));
            }
            if (folk == ClassCombos.Folk.Paladin)
                foreach (PaladinArt art in PaladinAvailableArts) Add(PaladinArtName(art), ComboKind(PaladinKey(art), folk), mine && active?.OwnPaladinArt(art) == true);
            else if (folk == ClassCombos.Folk.Reaver)
                foreach (ReaverArt art in Enum.GetValues(typeof(ReaverArt))) Add(ReaverArtName(art), ComboKind(ReaverMasteryKey(art), folk), mine && active?.OwnReaverArt(art) == true);
            else if (folk == ClassCombos.Folk.Druid)
                for (int branch = 0; branch < EndStars.GetLength(0); branch++)
                    for (int node = 18; node <= 19; node++)
                        if (!IsRebirthRescue(branch, node)) Add(GrandAtlas.Name(branch, node), ComboKind(AbilityKey(branch, node), folk), mine && active?.OwnAbility(branch, node) == true);
            var me = GameData.PlayerStats?.Myself;
            if (!mine || me == null) return found;
            if (me.MySpells?.KnownSpells != null) foreach (var spell in me.MySpells.KnownSpells) if (spell != null) Add(spell.SpellName, ComboKind(spell, folk), true);
            if (me.MySkills?.KnownSkills != null) foreach (var skill in me.MySkills.KnownSkills) if (skill != null && skill.TypeOfSkill != Skill.SkillType.Innate) Add(skill.SkillName, ComboKind(skill, folk), true);
            return found;
        }

        // The free attack of the third combo, twice: what is left of five orbs, eight Souls or some mana after each.
        internal static (int First, int Second) ComboFreeForTest()
        {
            var game = active;
            var player = GameData.PlayerStats;
            if (IsPaladin(player))
            {
                game.conviction = (player.Myself, SceneManager.GetActiveScene().handle, 3, 2, Time.time + 30f);
                game.SpendOrbs(player, new RoleCast(), "Test"); int first = game.ConvictionStacks;
                game.SpendOrbs(player, new RoleCast(), "Test"); return (first, game.ConvictionStacks);
            }
            if (IsReaver(player))
            {
                game.reaverSouls = 8;
                game.SpendReaperSouls(5); int first = game.reaverSouls;
                game.SpendReaperSouls(5); return (first, game.reaverSouls);
            }
            player.CurrentMana = 10;
            ClassCombos.KeystoneUsed(null, 30); int one = player.CurrentMana;
            ClassCombos.KeystoneUsed(null, 30); return (one, player.CurrentMana);
        }

        internal static string[] ComboKeysForTest(ClassCombos.Folk folk) => folk == ClassCombos.Folk.Paladin ? Enumerable.Range(0, KeystoneJobs.Length).Select(i => "paladin_" + i).ToArray()
            : folk == ClassCombos.Folk.Reaver ? Enumerable.Range(0, ReaverArts.Length).Select(i => ReaverMasteryKey((ReaverArt)i)).ToArray()
            : Enumerable.Range(0, EndStars.GetLength(0)).SelectMany(branch => new[] { AbilityKey(branch, 18), AbilityKey(branch, 19) }).ToArray();

        internal static ClassCombos.Kind? ComboKind(Spell spell, ClassCombos.Folk folk)
        {
            if (folk == ClassCombos.Folk.Paladin && IsNativePaladinSpell(spell)) return Of(NativeSpellJob(spell).Role);
            if (IsTravelSpell(spell)) return null;
            if (spell.Type is Spell.SpellType.Heal or Spell.SpellType.Beneficial or Spell.SpellType.Misc or Spell.SpellType.Pet) return ClassCombos.Kind.Guard;
            bool lasting = spell.SpellDurationInTicks > 0;
            if (folk == ClassCombos.Folk.Reaver) return lasting ? ClassCombos.Kind.Open : ClassCombos.Kind.Build;
            if (folk == ClassCombos.Folk.Druid) return lasting ? ClassCombos.Kind.Open : ClassCombos.Kind.Finish;
            return ClassCombos.Kind.Build;
        }

        internal static ClassCombos.Kind? ComboKind(Skill skill, ClassCombos.Folk folk)
        {
            if (folk == ClassCombos.Folk.Paladin) return Of(NativeSkillJob(skill).Role);
            if (folk != ClassCombos.Folk.Reaver) return null;
            return skill.TypeOfSkill == Skill.SkillType.Attack ? ClassCombos.Kind.Finish : (ClassCombos.Kind?)null;
        }

        private static ClassCombos.Kind Of(PaladinRole role) => role == Opener ? ClassCombos.Kind.Open : role == Builder ? ClassCombos.Kind.Build : role == Finisher ? ClassCombos.Kind.Finish : ClassCombos.Kind.Guard;
    }
}
