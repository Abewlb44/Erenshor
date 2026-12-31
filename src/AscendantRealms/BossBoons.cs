using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Not offered any more: they made characters too strong. The raid sets still hear of hits, heals and kills from here, and
    // the raid vault of fallen bosses.
    // Boss boons: the first time each boss of a dungeon or raid falls, the player chooses one of three powers. They last until
    // the area is left or reset. Some are for everyone, some for a class or for one of the character's own keystones, some
    // are pacts with a price, and a few only show up once two others are held.
    // Every player in a co-op group chooses their own. The strikes that boons add never set off other boons, but what they
    // kill counts.
    internal static class BossBoons
    {
        internal enum Boon
        {
            ForkedLightning, GraveHarvest, EchoingBlow, CorpseBloom, Hourglass, WildDice, BorrowedTime, KillingSpree, StandingStone, RollingThunder, GrudgeLedger, TimeThief,
            MirrorSkin, RestlessWisps, LinkedFates, LongGrudge, OverflowingCup, BloodPrice, GreedyBargain, FallingSky, Undertaker,
            Twin, Hungry,
            CrownOfSouls, Contagion, SoulTax, BlackEcho,
            MorningStar, LingeringEclipse, Martyr, ShatteredFaith,
            TurningSeasons, PackHunt, CreepingBloom, GatheringStorm,
            Thunderhead, PlagueOfFlowers, EternalHourglass, DeathlessFeast
        }
        internal enum Sort { Blessing, Pact, Reaver, Paladin, Druid, Keystone, Duo }

        internal sealed class Entry
        {
            internal Boon Boon;
            internal Sort Sort;
            internal string Name, Text;
            // Both must be held first.
            internal Boon[] Needs;
        }

        // One the player holds or is offered. The keystone is set for those that change one keystone.
        internal sealed class Held
        {
            internal Entry Entry;
            internal string Key, Keystone;
            internal Boon Boon => Entry.Boon;
            internal string Name => Key == null ? Entry.Name : $"{Entry.Name} {Keystone}";
            internal string Text => Key == null ? Entry.Text : Entry.Text.Replace("{0}", Keystone);
            internal bool Same(Held other) => other != null && other.Boon == Boon && other.Key == Key;
        }

        internal const int Leaps = 3, EchoEvery = 5, SpreeMost = 10, WispsMost = 5, LedgerTimes = 3, MirrorTimes = 6, ReapSouls = 5, TicksToBloom = 4, StormHits = 3, PackHits = 4;
        internal const float LeapReach = 12f, LeapShare = .4f, FeastHeal = .15f, FeastHealth = .8f, EchoShare = .7f, BloomShare = .2f, BloomReach = 7f, HourSeconds = 6f, HourShare = .35f,
            HourRest = 8f, SpreeStep = .06f, SpreeSeconds = 10f, StoneAfter = 1.5f, StoneDamage = 1.15f, StoneGuard = .75f, ThunderSteps = 30f, ThunderShare = 1.5f, LedgerEvery = 8f,
            ThiefSeconds = .5f, ThiefSlow = 1.3f, ThiefLasts = 4f, MirrorEvery = 8f, MirrorLets = .1f, WispShare = .08f, LinkShare = .25f, LinkReach = 10f, GrudgeStep = .02f, GrudgeMost = .4f,
            CupShare = .2f, PriceHealth = .05f, PriceDamage = 1.25f, PriceSeconds = 3f, BargainDamage = 1.2f, SkyEvery = 10f, SkyShare = .6f, SkyReach = 6f, ReapBelow = .15f, ReapElite = .08f,
            ReapBoss = .3f, ReapBossDamage = 1.15f, TwinRecharge = .5f, SoulDamage = .03f, SoulCost = .03f, EchoChance = .3f, SunShare = .4f, MoonHeal = .02f, MartyrHurt = 1.15f, MartyrEvery = 1.5f,
            FaithStep = .02f, FaithShare = .15f, FaithHeal = .05f, SpringHeal = .1f, SummerShare = 1.2f, AutumnDamage = 1.4f, AutumnSeconds = 4f, WinterWard = .12f, WinterSlow = 1.4f,
            PackShare = 3f, BloomTicks = 2f, StormShare = 1.2f;

        private static string P(float share) => $"{Mathf.RoundToInt(share * 100f)}%";

        internal static readonly Entry[] All =
        {
            One(Boon.ForkedLightning, Sort.Blessing, "Forked Lightning", $"Your critical hits leap to {Leaps} other enemies in the fight for {P(LeapShare)} of the damage. With nobody else near, the bolt comes back at half strength."),
            One(Boon.GraveHarvest, Sort.Pact, "Grave Harvest", $"Every kill heals you for {P(FeastHeal)} of your health. You have {P(1f - FeastHealth)} less health."),
            One(Boon.EchoingBlow, Sort.Blessing, "Echoing Blow", $"Every fifth hit you land strikes again a moment later for {P(EchoShare)} of its damage."),
            One(Boon.CorpseBloom, Sort.Blessing, "Corpse Bloom", $"Enemies you kill burst for {P(BloomShare)} of their own health, hurting the enemies around them. Those can burst in turn."),
            One(Boon.Hourglass, Sort.Blessing, "Hourglass of Ruin", $"Your first hit turns an hourglass over an enemy. After {HourSeconds:0} seconds it suffers {P(HourShare)} of all you dealt to it in that time once more."),
            One(Boon.WildDice, Sort.Pact, "Wild Dice", "Every hit you land deals anything from half to double damage. Every hit you take rolls from 60% to 150%."),
            One(Boon.BorrowedTime, Sort.Blessing, "Borrowed Time", "The blow that would kill you leaves you at a third of your health instead, and nothing hurts you for 3 seconds. Each boss you defeat winds it up again."),
            One(Boon.KillingSpree, Sort.Blessing, "Killing Spree", $"Each kill adds {P(SpreeStep)} damage, up to {P(SpreeStep * SpreeMost)}. {SpreeSeconds:0} seconds without a kill and it is all gone."),
            One(Boon.StandingStone, Sort.Blessing, "Standing Stone", $"While you stand still you take {P(1f - StoneGuard)} less damage and deal {P(StoneDamage - 1f)} more. One step breaks it."),
            One(Boon.RollingThunder, Sort.Blessing, "Rolling Thunder", $"Moving gathers a charge. Once you have covered {ThunderSteps:0} metres, your next hit calls lightning on your target and {Leaps} more for {P(ThunderShare)} of the hit."),
            One(Boon.GrudgeLedger, Sort.Blessing, "Grudge Ledger", $"All damage you take is written down. Every {LedgerEvery:0} seconds your next hit pays it back {LedgerTimes} times over."),
            One(Boon.TimeThief, Sort.Blessing, "Time Thief", $"Critical hits steal time: your keystones recharge half a second sooner and the enemy attacks {P(1f - 1f / ThiefSlow)} slower for {ThiefLasts:0} seconds."),
            One(Boon.MirrorSkin, Sort.Blessing, "Mirror Skin", $"Every {MirrorEvery:0} seconds, one hit on you loses {P(1f - MirrorLets)} of its force and is thrown back {MirrorTimes} times as hard at everyone attacking you."),
            One(Boon.RestlessWisps, Sort.Blessing, "Restless Wisps", $"Each kill frees a wisp, up to {WispsMost}. Your next hit sends them all at its target, each for {P(WispShare)} of the health of the enemy it came from."),
            One(Boon.LinkedFates, Sort.Blessing, "Linked Fates", $"Up to {Leaps} enemies near your target share its pain: they take {P(LinkShare)} of every direct hit you land on it."),
            One(Boon.LongGrudge, Sort.Blessing, "Long Grudge", $"Each hit on the same enemy makes the next {P(GrudgeStep)} stronger, up to {P(GrudgeMost)}. Hitting someone else starts it over."),
            One(Boon.OverflowingCup, Sort.Blessing, "Overflowing Cup", $"Healing you do not need becomes a ward, up to {P(CupShare)} of your health."),
            One(Boon.BloodPrice, Sort.Pact, "Blood Price", $"Your keystones cost no mana. Each takes {P(PriceHealth)} of your current health instead, and you deal {P(PriceDamage - 1f)} more damage for {PriceSeconds:0} seconds."),
            One(Boon.GreedyBargain, Sort.Pact, "Greedy Bargain", $"From now on each boss offers four boons and you take two. Bosses hit {P(BargainDamage - 1f)} harder."),
            One(Boon.FallingSky, Sort.Blessing, "Falling Sky", $"Every {SkyEvery:0} seconds of battle a star falls on your target for {P(SkyShare)} of your hardest recent hit, on it and all around it."),
            One(Boon.Undertaker, Sort.Blessing, "The Undertaker", $"Your hits finish enemies below {P(ReapBelow)} health, and champions below {P(ReapElite)}. Bosses below {P(ReapBoss)} take {P(ReapBossDamage - 1f)} more damage."),
            One(Boon.Twin, Sort.Keystone, "Twin", $"Whenever you use {{0}}, a shadow of you uses it again for free. Its recharge is {P(TwinRecharge)} longer."),
            One(Boon.Hungry, Sort.Keystone, "Hungry", "Every kill makes {0} ready again at once."),
            One(Boon.CrownOfSouls, Sort.Reaver, "Crown of Souls", $"Each Soul you hold adds {P(SoulDamage)} damage. At ten Souls your next hit reaps everyone around you for its full damage and spends {ReapSouls}."),
            One(Boon.Contagion, Sort.Reaver, "Contagion", "When a corrupted enemy dies, its Corruption jumps to every enemy near it."),
            One(Boon.SoulTax, Sort.Reaver, "Soul Tax", $"Every keystone you use gives you a Soul, and costs you {P(SoulCost)} of your health."),
            One(Boon.BlackEcho, Sort.Reaver, "Black Echo", $"Your Detonators and Reapers have a {P(EchoChance)} chance to be ready again at once."),
            One(Boon.MorningStar, Sort.Paladin, "Morning Star", $"Orbs act as you gain them: a Sun orb burns your target for {P(SunShare)} of your hardest recent hit, a Moon orb heals you for {P(MoonHeal)}."),
            One(Boon.LingeringEclipse, Sort.Paladin, "Lingering Eclipse", "After an Eclipse, two Sun and two Moon orbs come back to you."),
            One(Boon.Martyr, Sort.Paladin, "Oath of the Martyr", $"Being hit gives you an orb, at most one every {MartyrEvery.ToString("0.#", CultureInfo.InvariantCulture)} seconds. You take {P(MartyrHurt - 1f)} more damage."),
            One(Boon.ShatteredFaith, Sort.Paladin, "Shattered Faith", $"Each stack of Sunder adds another {P(FaithStep)} damage. A Sundered enemy shatters when it dies: {P(FaithShare)} of its health strikes those around it and you heal {P(FaithHeal)}."),
            One(Boon.TurningSeasons, Sort.Druid, "Turning Seasons", $"Each keystone turns the year. Spring heals you {P(SpringHeal)}, Summer burns your target and its neighbours, Autumn adds {P(AutumnDamage - 1f)} damage for {AutumnSeconds:0} seconds, Winter wards you and slows all near you."),
            One(Boon.PackHunt, Sort.Druid, "The Pack Hunts", $"Every fourth hit of your companions calls the pack: spirit wolves strike the same enemy for {P(PackShare)} of the hit."),
            One(Boon.CreepingBloom, Sort.Druid, "Creeping Bloom", $"Every fourth tick of your damage over time flowers, striking everyone around that enemy for {P(BloomTicks)} of the tick."),
            One(Boon.GatheringStorm, Sort.Druid, "Gathering Storm", $"Every third Elemental hit you land brings down lightning for {P(StormShare)} of it, on the target and those close to it."),
            One(Boon.Thunderhead, Sort.Duo, "Thunderhead", $"Forked Lightning and Rolling Thunder reach {Leaps} more enemies, and the thunder gathers in half the distance.", Boon.ForkedLightning, Boon.RollingThunder),
            One(Boon.PlagueOfFlowers, Sort.Duo, "Plague of Flowers", "Linked Fates binds every enemy near your target, and Corpse Bloom hits twice as hard and reaches twice as far.", Boon.CorpseBloom, Boon.LinkedFates),
            One(Boon.EternalHourglass, Sort.Duo, "Eternal Hourglass", "The Hourglass of Ruin turns over again at once each time it runs out, and echoes run its sand twice.", Boon.Hourglass, Boon.EchoingBlow),
            One(Boon.DeathlessFeast, Sort.Duo, "Deathless Feast", "Grave Harvest heals twice as much, and your Overflowing Cup holds twice as much.", Boon.GraveHarvest, Boon.OverflowingCup)
        };

        private static Entry One(Boon boon, Sort sort, string name, string text, params Boon[] needs) => new Entry { Boon = boon, Sort = sort, Name = name, Text = text, Needs = needs };
        internal static Entry Of(Boon boon) => All.First(entry => entry.Boon == boon);

        internal static readonly Color Lightning = new Color(.62f, .72f, 1f), Blood = new Color(1f, .3f, .28f), Petal = new Color(.65f, 1f, .45f), Sand = new Color(1f, .8f, .4f), Ghost = new Color(.6f, 1f, .92f),
            Soul = new Color(.72f, .45f, 1f), Sun = new Color(1f, .78f, .3f), Frost = new Color(.55f, .85f, 1f);

        // --- What is held and offered ----------------------------------------------------------------------------------------

        private static readonly List<Held> held = new List<Held>();
        private static readonly HashSet<Boon> has = new HashSet<Boon>();
        private static readonly HashSet<string> paid = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Choices still to make, and the one on the table.
        private static int waiting, picks, rerolls;
        private static List<Held> offer;
        private static int scene;
        private static float scanAt;
        // For the live test.
        internal static bool Paused;

        internal static IReadOnlyList<Held> Mine => held;
        internal static IReadOnlyList<Held> Offer => offer;
        internal static bool Here => scene != 0 && scene == SceneManager.GetActiveScene().handle;
        internal static int Waiting => waiting + (offer == null ? 0 : 1);
        internal static int Picks => picks;
        internal static bool Has(Boon boon) => has.Contains(boon);
        internal static int RerollCost => 5 << Math.Min(rerolls, 4);
        private static bool Place(string zone) => DungeonClear.IsDungeon(zone) || DungeonClear.IsRaid(zone);

        // The area was left or reset.
        internal static void NewVisit()
        {
            bool weaker = HealthFactor < 1f;
            held.Clear(); has.Clear(); paid.Clear();
            waiting = picks = rerolls = 0;
            offer = null;
            Forget();
            if (weaker) GameData.PlayerStats?.CalcStats();
        }

        // Only the live test turns them on.
        internal static bool Offers;
        internal static void Grant(string why)
        {
            if (!Offers) return;
            waiting++;
            if (offer == null) Deal();
            if (offer != null && why != null) UpdateSocialLog.LogAdd($"{why} Choose a boon: it lasts until you leave.", "yellow");
        }

        private static bool Offered(Entry entry, Stats player)
        {
            if (entry.Boon != Boon.Twin && entry.Boon != Boon.Hungry && Has(entry.Boon) || entry.Needs.Any(need => !Has(need))) return false;
            switch (entry.Sort)
            {
                case Sort.Reaver: return FusionGameplay.IsReaver(player);
                case Sort.Paladin: return FusionGameplay.IsPaladin(player);
                case Sort.Druid: return WorldrootGameplay.IsDruid(player) && (entry.Boon != Boon.PackHunt || FusionGameplay.ActiveCompanions(player.Myself).Any());
                default: return true;
            }
        }

        // Everything this character could be offered now.
        internal static List<Held> Pool(Stats player)
        {
            var pool = new List<Held>();
            var keystones = FusionGameplay.BoonKeystones();
            foreach (var entry in All)
            {
                if (!Offered(entry, player)) continue;
                if (entry.Sort != Sort.Keystone) pool.Add(new Held { Entry = entry });
                else pool.AddRange(keystones.Select(one => new Held { Entry = entry, Key = one.Key, Keystone = one.Name }).Where(one => !held.Any(one.Same)));
            }
            // These act on keystones.
            if (keystones.Count == 0) pool.RemoveAll(one => one.Boon == Boon.SoulTax || one.Boon == Boon.BlackEcho || one.Boon == Boon.TurningSeasons || one.Boon == Boon.BloodPrice);
            return pool;
        }

        internal static List<Held> Draw(Stats player, int count, IEnumerable<Held> without = null)
        {
            var pool = Pool(player).OrderBy(_ => UnityEngine.Random.value).ToList();
            if (without != null && pool.Count >= count * 2) pool.RemoveAll(one => without.Any(one.Same));
            var made = new List<Held>();
            void Take(Func<Held, bool> fits)
            {
                // One boon for each keystone at a time, and no more than one pact.
                var one = pool.FirstOrDefault(choice => fits(choice) && !made.Any(other => other.Boon == choice.Boon || choice.Key != null && other.Key == choice.Key)
                    && (choice.Entry.Sort != Sort.Pact || made.All(other => other.Entry.Sort != Sort.Pact)));
                if (one == null || made.Count >= count) return;
                pool.Remove(one);
                made.Add(one);
            }
            bool ownClass(Held one) => one.Entry.Sort == Sort.Reaver || one.Entry.Sort == Sort.Paladin || one.Entry.Sort == Sort.Druid;
            if (UnityEngine.Random.value < .6f) Take(one => one.Entry.Sort == Sort.Duo);
            // Always one that belongs to this character.
            bool keystone = UnityEngine.Random.value < .5f;
            int before = made.Count;
            Take(one => keystone ? one.Entry.Sort == Sort.Keystone : ownClass(one));
            if (made.Count == before) Take(one => one.Entry.Sort == Sort.Keystone || ownClass(one));
            // The many keystones do not crowd out the rest.
            while (made.Count < count)
            {
                before = made.Count;
                Take(one => one.Entry.Sort != Sort.Keystone && one.Entry.Sort != Sort.Duo);
                if (made.Count == before) Take(_ => true);
                if (made.Count == before) break;
            }
            return made.OrderBy(_ => UnityEngine.Random.value).ToList();
        }

        private static int Size => Has(Boon.GreedyBargain) ? 4 : 3;

        private static void Deal()
        {
            var player = GameData.PlayerStats;
            if (waiting <= 0 || player == null) return;
            waiting--;
            offer = Draw(player, Size);
            picks = Size > 3 ? 2 : 1;
            if (offer.Count == 0) offer = null;
            BoonPanel.Open();
        }

        internal static bool Choose(Held one)
        {
            if (offer == null || !offer.Contains(one)) return false;
            offer.Remove(one);
            Take(one);
            if (--picks <= 0 || offer.Count == 0) offer = null;
            if (offer == null && waiting > 0) Deal();
            return true;
        }

        internal static void Take(Held one)
        {
            held.Add(one);
            has.Add(one.Boon);
            var player = GameData.PlayerStats;
            if (one.Boon == Boon.BorrowedTime) borrowed = true;
            if (one.Boon == Boon.GraveHarvest) player.CalcStats();
            UpdateSocialLog.LogAdd($"Boon: {one.Name}. {one.Text}", "yellow");
            if (player?.Myself != null) KeystoneVisuals.GroundPulse(player.Myself.transform.position, BoonPanel.ColorOf(one.Entry.Sort), 3f, KeystoneParticles.Motion.Stars);
        }

        // Three others, for essence. It gets dearer each time in the same visit.
        internal static bool Reroll(out string message)
        {
            message = null;
            if (offer == null) return false;
            if (!EquipmentEnchantments.SpendEssence(GameData.PlayerInv, RerollCost)) { message = $"New choices cost {RerollCost} essence."; return false; }
            rerolls++;
            offer = Draw(GameData.PlayerStats, Math.Max(offer.Count, 1), offer);
            return true;
        }

        // --- Every frame -------------------------------------------------------------------------------------------------------

        private sealed class Foe
        {
            internal bool Boss;
            internal int Corruption;
            internal float CorruptedAt = -99f, SlowUntil, Slow, HourAt, HourFrom = -99f;
            internal double Sand;
        }

        private static readonly Dictionary<Character, Foe> Foes = new Dictionary<Character, Foe>();
        private static readonly HashSet<Character> Dead = new HashSet<Character>();
        private static readonly List<(float At, Action Do)> Later = new List<(float, Action)>();
        private static readonly Queue<(int Damage, Vector3 From)> wisps = new Queue<(int, Vector3)>();
        // The strikes boons add must not set off more of them.
        private static bool working, repeating;
        private static bool borrowed;
        private static float safeUntil, spreeUntil, stillSince, thiefAt, ledgerAt, mirrorAt, skyAt, martyrAt, autumnUntil, pricedUntil;
        private static int hits, spree, ticks, stormHits, packHits, season, grudges, best;
        private static float bestAt, walked;
        private static double ledger;
        private static Character grudge;
        private static Vector3 stood;
        // Set around a hit that is known to be critical.
        internal static bool Critical;
        private static int criticalFrame = -1;
        internal static void NativeCritical() => criticalFrame = Time.frameCount;

        internal static int Spree => Time.time < spreeUntil ? spree : 0;
        internal static int Wisps => wisps.Count;
        internal static int Season => season;
        internal static float Charge => Mathf.Clamp01(walked / ThunderNeeds);
        internal static bool Wound => borrowed;
        internal static double Ledger => ledger;
        internal static bool Still => Has(Boon.StandingStone) && Time.time - stillSince >= StoneAfter;
        private static float ThunderNeeds => Has(Boon.Thunderhead) ? ThunderSteps / 2f : ThunderSteps;
        private static int LeapCount => Has(Boon.Thunderhead) ? Leaps * 2 : Leaps;

        private static void Forget()
        {
            Foes.Clear(); Dead.Clear(); Later.Clear(); wisps.Clear();
            borrowed = working = repeating = Critical = false;
            safeUntil = spreeUntil = thiefAt = ledgerAt = mirrorAt = skyAt = martyrAt = autumnUntil = pricedUntil = bestAt = walked = 0f;
            hits = spree = ticks = stormHits = packHits = season = grudges = best = 0;
            ledger = 0;
            grudge = null;
            stillSince = Time.time;
        }

        internal static void Tick()
        {
            var active = SceneManager.GetActiveScene();
            var player = GameData.PlayerStats;
            if (player?.Myself == null || GameData.Zoning || GameData.InCharSelect || !Place(active.name))
            {
                if (scene != 0) { scene = 0; NewVisit(); }
                return;
            }
            if (scene != active.handle) { NewVisit(); scene = active.handle; }
            if (waiting > 0 && offer == null) Deal();
            if (held.Count == 0) return;
            var me = player.Myself;
            float moved = Flat(me.transform.position - stood);
            stood = me.transform.position;
            if (moved > .02f) stillSince = Time.time;
            // Teleports are no steps.
            if (Has(Boon.RollingThunder) && moved < 3f && walked < ThunderNeeds && (walked += moved) >= ThunderNeeds) KeystoneVisuals.Ring(me.transform.position + Vector3.up * .1f, 1.6f, Lightning);
            if (Time.unscaledTime >= scanAt) { scanAt = Time.unscaledTime + .5f; Scan(active); }
            working = true;
            try
            {
                for (int i = 0; i < Later.Count; i++)
                {
                    if (Later[i].At > Time.time) continue;
                    var job = Later[i];
                    Later.RemoveAt(i--);
                    try { job.Do(); } catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Boon: " + exception); }
                }
                foreach (var pair in Foes.Where(pair => pair.Value.HourAt > 0f && Time.time >= pair.Value.HourAt).ToArray()) RunOut(pair.Key, pair.Value);
                if (Has(Boon.FallingSky) && GameData.InCombat && Time.time >= skyAt && Target() is Character under) Sky(under);
            }
            finally { working = false; }
        }

        private static void Scan(Scene active)
        {
            foreach (var gone in Foes.Keys.Where(foe => foe == null).ToArray()) Foes.Remove(gone);
            foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>())
            {
                if (npc.gameObject.scene != active || !(npc.GetComponent<Character>() is Character foe) || !foe.Alive || foe.MyStats == null || !DungeonClear.Combatant(npc)) continue;
                // A corpse that got up again.
                Dead.Remove(foe);
                Know(foe);
            }
        }

        private static Foe Know(Character foe)
        {
            if (!Foes.TryGetValue(foe, out var state)) Foes[foe] = state = new Foe { Boss = Bossy(foe) };
            int stacks = Has(Boon.Contagion) ? FusionGameplay.BoonCorruption(foe) : 0;
            if (stacks > 0) { state.Corruption = stacks; state.CorruptedAt = Time.time; }
            return state;
        }

        private static bool Bossy(Character foe) => DungeonClear.Boss(foe.MyNPC, foe.gameObject.scene.name) || Champions.IsSecret(foe);
        private static float Flat(Vector3 offset) { offset.y = 0f; return offset.magnitude; }
        private static bool Fights(Character foe) => foe != null && foe.Alive && !foe.Invulnerable && foe.MyStats != null && foe.MyStats.CurrentHP > 0 && foe.MyNPC != null && foe.MyNPC.CurrentAggroTarget != null;
        // Only enemies that already fight: a boon never wakes others.
        private static IEnumerable<Character> Around(Vector3 at, float reach, Character except = null) => Foes.Keys.Where(foe => foe != except && Fights(foe) && Vector3.Distance(foe.transform.position, at) <= reach)
            .OrderBy(foe => (foe.transform.position - at).sqrMagnitude);
        private static Character Target()
        {
            var target = GameData.PlayerControl?.CurrentTarget;
            return target != null && Foes.ContainsKey(target) && Fights(target) ? target : null;
        }
        private static Vector3 Chest(Character one) => one.transform.position + Vector3.up * 1.2f;

        private static void After(float seconds, Action job) => Later.Add((Time.time + seconds, job));
        private static int Part(double amount, float share) => (int)Math.Min(1000000000d, Math.Max(1d, Math.Round(amount * share)));

        private static void Strike(Character foe, int amount, GameData.DamageType type, string name)
        {
            if (foe != null && foe.Alive && !foe.Invulnerable && foe.MyStats != null && foe.MyStats.CurrentHP > 0)
            {
                int before = foe.MyStats.CurrentHP;
                FusionGameplay.BoonHit(foe, amount, type, name);
                Struck?.Invoke(name, foe, before - Math.Max(0, foe.MyStats.CurrentHP));
            }
        }
        // For the live test.
        internal static Action<string, Character, int> Struck;

        // --- Hits --------------------------------------------------------------------------------------------------------------

        internal static void Install(Harmony harmony)
        {
            HarmonyMethod Hook(string name, int priority = Priority.Normal) => new HarmonyMethod(typeof(BossBoons), name) { priority = priority };
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.DamageMe)), prefix: Hook(nameof(BeforePhysical), Priority.First), postfix: Hook(nameof(AfterPhysical), Priority.Last));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.MagicDamageMe)), prefix: Hook(nameof(BeforeMagic), Priority.First), postfix: Hook(nameof(AfterMagic), Priority.Last));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), "CheckResistAmount"), postfix: Hook(nameof(Unresisted), Priority.Last));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "CalcStats"), postfix: Hook(nameof(LowerHealth), Priority.Last));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "ResetMHAtkDelay", new[] { typeof(bool), typeof(float) }), postfix: Hook(nameof(SlowMain)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "ResetOHAtkDelay", new[] { typeof(bool), typeof(float) }), postfix: Hook(nameof(SlowOff)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.HealMe), new[] { typeof(int) }), prefix: Hook(nameof(BeforeHeal)), postfix: Hook(nameof(AfterHeal)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.HealMe), new[] { typeof(Spell), typeof(int), typeof(bool), typeof(bool), typeof(Character) }),
                prefix: Hook(nameof(BeforeSpellHeal)), postfix: Hook(nameof(AfterSpellHeal)));
        }

        // What a raid set deals sets off no boons and is not raised by them.
        internal static void Quietly(Action job) { bool was = working; working = true; try { job(); } finally { working = was; } }
        // Uses a keystone again, for the moon set.
        internal static void Again(string key) { bool was = repeating; repeating = true; try { FusionGameplay.BoonRepeat(key); } finally { repeating = was; } }

        internal static bool Exact, ExactForTest;
        private static void Unresisted(Character __instance, float __0, ref float __result) { RaidSets.Weakest(__instance, __0, ref __result); if (__result > 0f && (Exact || ExactForTest) && __instance != Me) __result = 0f; }

        private static Character Me => GameData.PlayerStats != null ? GameData.PlayerStats.Myself : null;

        private static void BeforePhysical(Character __instance, ref int __0, Character __3, ref int __6, out int __state) { RaidSets.Before(__instance, __3, false, working, ref __0, ref __6); TierSquads.Before(__instance, __3, working, ref __0, ref __6); WindUps.Before(__instance, __3, working, ref __0, ref __6); DangerSpells.Before(__instance, __3, working, ref __0, ref __6); Before(__instance, __3, ref __0, ref __6, out __state); }
        private static void BeforeMagic(Character __instance, ref int __0, Character __3, ref int __5, out int __state) { RaidSets.Before(__instance, __3, true, working, ref __0, ref __5); TierSquads.Before(__instance, __3, working, ref __0, ref __5); WindUps.Before(__instance, __3, working, ref __0, ref __5); DangerSpells.Before(__instance, __3, working, ref __0, ref __5); Before(__instance, __3, ref __0, ref __5, out __state); }

        private static void Before(Character target, Character attacker, ref int damage, ref int baseDamage, out int health)
        {
            health = target != null && target.MyStats != null ? target.MyStats.CurrentHP : 0;
            if (scene == 0 || held.Count == 0 || damage <= 0 || target == null || target == attacker) return;
            var me = Me;
            float factor = 1f;
            if (target == me)
            {
                if (Time.time < safeUntil) factor = 0f;
                else if (!(attacker is null) && Foes.TryGetValue(attacker, out var foe))
                {
                    if (Still) factor *= StoneGuard;
                    if (Has(Boon.WildDice)) factor *= UnityEngine.Random.Range(.6f, 1.5f);
                    if (Has(Boon.Martyr)) factor *= MartyrHurt;
                    if (Has(Boon.GreedyBargain) && foe.Boss) factor *= BargainDamage;
                    if (Has(Boon.MirrorSkin) && Time.time >= mirrorAt && !TierBossMechanics.Resolving)
                    {
                        mirrorAt = Time.time + MirrorEvery;
                        int back = Part(damage, MirrorTimes);
                        factor *= MirrorLets;
                        KeystoneVisuals.Ring(me.transform.position + Vector3.up * .8f, 1.4f, Frost);
                        foreach (var one in Foes.Keys.Where(one => Fights(one) && one.MyNPC.CurrentAggroTarget == me && Vector3.Distance(one.transform.position, me.transform.position) <= 20f).ToArray())
                            After(.1f, () => { KeystoneVisuals.Bolt(Chest(me), Chest(one), Frost, .1f); Strike(one, back, GameData.DamageType.Magic, "Mirror Skin"); });
                    }
                }
            }
            // What boons add is already the share it should be.
            else if (!working && attacker != null && (attacker == me || attacker.Master == me) && Foes.TryGetValue(target, out var state)) factor = Dealt(target, state, attacker == me);
            if (factor == 1f) return;
            damage = factor <= 0f ? 0 : (int)Math.Min(2000000000d, Math.Max(1d, Math.Round(damage * (double)factor)));
            baseDamage = (int)Math.Min(2000000000d, Math.Round(baseDamage * (double)factor));
        }

        private static float Dealt(Character foe, Foe state, bool mine)
        {
            float factor = 1f + SpreeStep * Spree;
            if (Still) factor *= StoneDamage;
            if (Time.time < autumnUntil) factor *= AutumnDamage;
            if (Time.time < pricedUntil) factor *= PriceDamage;
            if (Has(Boon.CrownOfSouls)) factor *= 1f + SoulDamage * FusionGameplay.BoonSouls;
            if (Has(Boon.ShatteredFaith)) factor *= 1f + FaithStep * FusionGameplay.BoonSunder(foe);
            if (Has(Boon.Undertaker) && state.Boss && foe.MyStats.CurrentHP < foe.MyStats.CurrentMaxHP * ReapBoss) factor *= ReapBossDamage;
            if (!mine) return factor;
            if (Has(Boon.LongGrudge) && grudge == foe) factor *= 1f + Mathf.Min(GrudgeMost, GrudgeStep * grudges);
            if (Has(Boon.WildDice)) factor *= UnityEngine.Random.Range(.5f, 2f);
            return factor;
        }

        private static void AfterPhysical(Character __instance, GameData.DamageType __2, Character __3, bool __5, int __state) => AfterHit(__instance, __3, GameData.DamageType.Physical, __5 || Critical, __state);
        private static void AfterMagic(Character __instance, GameData.DamageType __2, Character __3, int __state)
        {
            bool critical = Critical || criticalFrame == Time.frameCount;
            if (__3 != null && __3 == Me) criticalFrame = -1;
            AfterHit(__instance, __3, __2, critical, __state);
        }

        private static void AfterHit(Character target, Character attacker, GameData.DamageType type, bool critical, int health)
        {
            BoonsAfterHit(target, attacker, type, critical, health);
            ClassCombos.AfterHit(target, attacker, health, working);
            Nemesis.AfterHit(target, attacker, health);
            try { RaidSets.AfterHit(target, attacker, type, critical, health, working); }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Raid set: " + exception); }
        }

        private static void BoonsAfterHit(Character target, Character attacker, GameData.DamageType type, bool critical, int health)
        {
            if (scene == 0 || held.Count == 0 || target == null || target.MyStats == null) return;
            var me = Me;
            int lost = health - Math.Max(0, target.MyStats.CurrentHP);
            if (target == me) { if (lost > 0) Hurt(me, attacker, lost); return; }
            if (lost <= 0 || !Foes.TryGetValue(target, out var state) || attacker == null) return;
            bool mine = attacker == me, companion = attacker.Master == me;
            if (!mine && !companion) return;
            if (!working && !TierBossMechanics.Resolving) try { if (mine) Landed(me, target, state, type, critical, lost); else Bitten(target, lost); }
                catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Boon: " + exception); }
            if (target.MyStats.CurrentHP <= 0) Killed(target);
        }

        private static void Hurt(Character me, Character attacker, int lost)
        {
            var stats = me.MyStats;
            if (Has(Boon.GrudgeLedger)) ledger += lost;
            if (stats.CurrentHP <= 0 && borrowed)
            {
                borrowed = false;
                stats.CurrentHP = Math.Max(1, stats.CurrentMaxHP / 3);
                safeUntil = Time.time + 3f;
                TierBossMechanics.Announce("Borrowed Time", Sand);
                UpdateSocialLog.LogAdd("Borrowed Time: that blow did not kill you. Defeat a boss to wind it up again.", "yellow");
                KeystoneVisuals.GroundPulse(me.transform.position, Sand, 5f, KeystoneParticles.Motion.Impact);
                return;
            }
            if (Has(Boon.Martyr) && Time.time >= martyrAt && attacker != null && Foes.ContainsKey(attacker)) { martyrAt = Time.time + MartyrEvery; After(0f, () => FusionGameplay.BoonOrbs(1, 0, any: true)); }
        }

        // A hit of the player's own, not one that a boon made.
        private static void Landed(Character me, Character foe, Foe state, GameData.DamageType type, bool critical, int dealt)
        {
            Know(foe);
            if (state.HourAt > 0f) state.Sand += dealt;
            if (FusionGameplay.BoonPeriodic)
            {
                if (Has(Boon.CreepingBloom) && ++ticks % TicksToBloom == 0)
                {
                    var at = foe.transform.position;
                    After(.1f, () =>
                    {
                        KeystoneVisuals.GroundPulse(at, Petal, 6f, KeystoneParticles.Motion.Spores);
                        foreach (var one in Around(at, 6f).ToArray()) Strike(one, Part(dealt, BloomTicks), GameData.DamageType.Poison, "Creeping Bloom");
                    });
                }
                return;
            }
            if (dealt > best || Time.time > bestAt + SkyEvery) { best = dealt; bestAt = Time.time; }
            hits++;
            var spot = foe.transform.position;
            if (Has(Boon.LongGrudge)) { grudges = grudge == foe ? grudges + 1 : 1; grudge = foe; }
            if (Has(Boon.Hourglass) && state.HourAt <= 0f && Time.time >= state.HourFrom) { state.HourAt = Time.time + HourSeconds; state.Sand = dealt; KeystoneVisuals.Ring(Chest(foe) + Vector3.up, .7f, Sand); }
            if (Has(Boon.EchoingBlow) && hits % EchoEvery == 0) After(.35f, () =>
            {
                if (foe != null) KeystoneVisuals.Ring(Chest(foe), 1f, Ghost);
                Strike(foe, Part(dealt, EchoShare), type, "Echoing Blow");
                if (Has(Boon.EternalHourglass) && state.HourAt > 0f) state.Sand += Part(dealt, EchoShare) * 2d;
            });
            if (Has(Boon.ForkedLightning) && critical) Fork(foe, dealt);
            if (Has(Boon.TimeThief) && critical && Time.time >= thiefAt)
            {
                thiefAt = Time.time + ThiefSeconds;
                FusionGameplay.BoonShiftAll(-ThiefSeconds);
                Slow(state, ThiefSlow, ThiefLasts);
            }
            if (Has(Boon.RollingThunder) && walked >= ThunderNeeds)
            {
                walked = 0f;
                After(.12f, () => { foreach (var one in new[] { foe }.Concat(Around(spot, LeapReach, foe).Take(LeapCount)).ToArray()) Bolt(one, Part(dealt, ThunderShare), "Rolling Thunder"); });
            }
            if (Has(Boon.GrudgeLedger) && ledger > 0 && Time.time >= ledgerAt)
            {
                ledgerAt = Time.time + LedgerEvery;
                int owed = Part(ledger, LedgerTimes);
                ledger = 0;
                After(.15f, () => { if (foe != null) KeystoneVisuals.GroundPulse(foe.transform.position, Blood, 2f, KeystoneParticles.Motion.Impact); Strike(foe, owed, GameData.DamageType.Physical, "Grudge Ledger"); });
            }
            if (wisps.Count > 0)
                for (float delay = .1f; wisps.Count > 0; delay += .14f)
                {
                    var (damage, from) = wisps.Dequeue();
                    After(delay, () => { if (foe == null) return; KeystoneVisuals.StarlightTrail(me.transform.position + Vector3.up * 2.2f, Chest(foe), Ghost); Strike(foe, damage, GameData.DamageType.Magic, "Restless Wisps"); });
                }
            if (Has(Boon.LinkedFates) && foe != null)
                After(.05f, () => { foreach (var one in Around(spot, LinkReach, foe).Take(Has(Boon.PlagueOfFlowers) ? 40 : Leaps).ToArray()) { KeystoneVisuals.Bolt(spot + Vector3.up * 1.2f, Chest(one), Blood, .05f); Strike(one, Part(dealt, LinkShare), type, "Linked Fates"); } });
            if (Has(Boon.CrownOfSouls) && FusionGameplay.BoonSouls >= FusionGameplay.MaxSouls)
            {
                FusionGameplay.BoonSpendSouls(ReapSouls);
                var at = me.transform.position;
                After(.1f, () =>
                {
                    KeystoneVisuals.Wave(at + Vector3.up * .6f, 8f, Soul, .35f, .5f);
                    foreach (var one in Around(at, 8f).ToArray()) Strike(one, dealt, GameData.DamageType.Void, "Crown of Souls");
                });
            }
            if (Has(Boon.GatheringStorm) && type == GameData.DamageType.Elemental && ++stormHits % StormHits == 0)
                After(.15f, () => { foreach (var one in new[] { foe }.Concat(Around(spot, 5f, foe)).ToArray()) Bolt(one, Part(dealt, StormShare), "Gathering Storm"); });
            if (Has(Boon.Undertaker) && !state.Boss && foe.Alive && foe.MyStats.CurrentHP > 0 && foe.MyStats.CurrentHP < foe.MyStats.CurrentMaxHP * (Champions.IsChampion(foe) ? ReapElite : ReapBelow))
                After(.05f, () =>
                {
                    if (!Fights(foe)) return;
                    KeystoneVisuals.Spear(foe.transform.position, Soul);
                    Strike(foe, Part(foe.MyStats.CurrentHP, 8f), GameData.DamageType.Physical, "The Undertaker");
                });
        }

        private static void Fork(Character foe, int dealt)
        {
            var from = Chest(foe);
            After(.08f, () =>
            {
                var next = Around(from, LeapReach, foe).Take(LeapCount).ToArray();
                if (next.Length == 0) { if (foe != null) Bolt(foe, Part(dealt, LeapShare / 2f), "Forked Lightning"); return; }
                var last = from;
                foreach (var one in next) { KeystoneVisuals.Bolt(last, Chest(one), Lightning, .12f); last = Chest(one); Strike(one, Part(dealt, LeapShare), GameData.DamageType.Elemental, "Forked Lightning"); }
            });
        }

        private static void Bolt(Character foe, int damage, string name)
        {
            if (foe == null) return;
            KeystoneVisuals.StormStrike(foe.transform.position, Lightning, 1.6f);
            Strike(foe, damage, GameData.DamageType.Elemental, name);
        }

        private static void Sky(Character foe)
        {
            skyAt = Time.time + SkyEvery;
            if (best <= 0 || Time.time > bestAt + SkyEvery * 1.5f) return;
            int damage = Part(best, SkyShare);
            KeystoneVisuals.FallingStar(foe.transform.position, Sun, .8f);
            After(.8f, () =>
            {
                if (foe == null) return;
                KeystoneVisuals.StarImpact(foe.transform.position, Sun, SkyReach);
                foreach (var one in Around(foe.transform.position, SkyReach).ToArray()) Strike(one, damage, GameData.DamageType.Magic, "Falling Sky");
            });
        }

        private static void RunOut(Character foe, Foe state)
        {
            double sand = state.Sand;
            state.HourAt = 0f;
            state.Sand = 0;
            state.HourFrom = Time.time + HourRest;
            if (foe == null || !foe.Alive) return;
            KeystoneVisuals.GroundPulse(foe.transform.position, Sand, 2.5f, KeystoneParticles.Motion.Impact);
            Strike(foe, Part(sand, HourShare), GameData.DamageType.Void, "Hourglass of Ruin");
            if (Has(Boon.EternalHourglass) && sand > 0) state.HourAt = Time.time + HourSeconds;
        }

        // A companion's hit.
        private static void Bitten(Character foe, int dealt)
        {
            if (!Has(Boon.PackHunt) || ++packHits % PackHits != 0) return;
            for (int i = 0; i < 3; i++)
            {
                float turn = i * 120f;
                After(.15f + .12f * i, () =>
                {
                    if (foe == null) return;
                    KeystoneVisuals.StarlightTrail(foe.transform.position + Quaternion.Euler(0f, turn, 0f) * Vector3.forward * 4f + Vector3.up * .6f, Chest(foe), Ghost);
                    Strike(foe, Part(dealt, PackShare / 3f), GameData.DamageType.Physical, "The Pack Hunts");
                });
            }
        }

        private static void Slow(Foe state, float factor, float seconds)
        {
            if (Time.time >= state.SlowUntil || factor > state.Slow) state.Slow = factor;
            state.SlowUntil = Mathf.Max(state.SlowUntil, Time.time + seconds);
        }

        private static readonly AccessTools.FieldRef<Stats, float> MainDelay = AccessTools.FieldRefAccess<Stats, float>("ActualMHAtkDelay"), OffDelay = AccessTools.FieldRefAccess<Stats, float>("ActualOHAtkDelay");
        private static float SlowOf(Stats stats) => scene != 0 && held.Count > 0 && !(stats.Myself is null) && Foes.TryGetValue(stats.Myself, out var state) && Time.time < state.SlowUntil ? state.Slow : 1f;
        private static void SlowMain(Stats __instance) { float slow = Mathf.Max(SlowOf(__instance), RaidSets.SlowOf(__instance)); if (slow != 1f) MainDelay(__instance) *= slow; }
        private static void SlowOff(Stats __instance) { float slow = Mathf.Max(SlowOf(__instance), RaidSets.SlowOf(__instance)); if (slow != 1f) OffDelay(__instance) *= slow; }

        // --- Kills -------------------------------------------------------------------------------------------------------------

        private static void Killed(Character foe)
        {
            if (held.Count == 0 || foe == null || foe.MyStats == null || !Dead.Add(foe)) return;
            var me = Me;
            var at = foe.transform.position;
            int size = foe.MyStats.CurrentMaxHP;
            Foes.TryGetValue(foe, out var state);
            if (Has(Boon.KillingSpree)) { spree = Math.Min(SpreeMost, Spree + 1); spreeUntil = Time.time + SpreeSeconds; }
            if (Has(Boon.GraveHarvest) && me.Alive)
            {
                KeystoneVisuals.HealingWisp(at + Vector3.up, me.transform, Blood, .6f);
                Heal(FeastHeal * (Has(Boon.DeathlessFeast) ? 2f : 1f));
            }
            if (Has(Boon.CorpseBloom))
            {
                bool plague = Has(Boon.PlagueOfFlowers);
                After(.35f, () =>
                {
                    KeystoneVisuals.GroundPulse(at, Petal, BloomReach * (plague ? 2f : 1f), KeystoneParticles.Motion.Spores);
                    foreach (var one in Around(at, BloomReach * (plague ? 2f : 1f), foe).ToArray()) Strike(one, Part(size, BloomShare * (plague ? 2f : 1f)), GameData.DamageType.Poison, "Corpse Bloom");
                });
            }
            if (Has(Boon.RestlessWisps) && wisps.Count < WispsMost) wisps.Enqueue((Part(size, WispShare), at));
            foreach (var one in held) if (one.Boon == Boon.Hungry) FusionGameplay.BoonShift(one.Key, -9999f);
            if (Has(Boon.Contagion) && state != null && state.Corruption > 0 && Time.time - state.CorruptedAt < 5f)
                foreach (var one in Around(at, LinkReach, foe).ToArray()) { KeystoneVisuals.Bolt(at + Vector3.up, Chest(one), Soul, .08f); FusionGameplay.BoonCorrupt(one, state.Corruption); }
            if (Has(Boon.ShatteredFaith) && FusionGameplay.BoonSunder(foe) > 0)
            {
                Heal(FaithHeal);
                After(.2f, () => { KeystoneVisuals.GroundPulse(at, Sun, 8f, KeystoneParticles.Motion.Impact); foreach (var one in Around(at, 8f, foe).ToArray()) Strike(one, Part(size, FaithShare), GameData.DamageType.Magic, "Shattered Faith"); });
            }
        }

        private static void Heal(float share) { var stats = GameData.PlayerStats; if (stats.Myself.Alive && stats.CurrentHP > 0) stats.HealMe(Math.Max(1, Mathf.RoundToInt(stats.CurrentMaxHP * share))); }

        // Called for every enemy killed, in the game that made its corpse. In co-op that game tells the others about bosses.
        internal static void ObserveKill(Character foe)
        {
            if (scene == 0 || Paused || foe == null || foe.gameObject.scene.handle != scene || !DungeonClear.Combatant(foe.MyNPC)) return;
            var me = Me;
            if (me != null && (FusionGameplay.Friendly(foe.LastHitBy, me) || Vector3.Distance(foe.transform.position, me.transform.position) < 40f)) Killed(foe);
            if (!Bossy(foe) || DungeonClear.IsRaid(foe.gameObject.scene.name) && !RaidVows.Fights(foe)) return;
            string name = DungeonClear.BossName(foe.MyNPC);
            BossFell(name);
            if (CoopInvites.Running) foreach (string friend in DungeonClear.PlayersHere(foe.gameObject.scene.name)) CoopTrade.SendZone(friend, "BOON", foe.gameObject.scene.name, name);
        }

        internal static void BossFell(string name)
        {
            if (scene == 0 || string.IsNullOrEmpty(name)) return;
            if (Has(Boon.BorrowedTime)) borrowed = true;
            if (!paid.Add(name)) return;
            RaidVault.BossFell(SceneManager.GetActiveScene().name, name, HeroicRewards.ActiveTier);
            Grant($"{name} has fallen.");
        }

        // BOON|scene|boss
        internal static void Receive(string[] parts) { if (parts.Length >= 3 && scene != 0 && parts[1] == SceneManager.GetActiveScene().name && !CoopDifficulty.CheckZoneOwner()) BossFell(parts[2]); }

        // --- Health and healing ------------------------------------------------------------------------------------------------

        internal static float HealthFactor => (Has(Boon.GraveHarvest) ? FeastHealth : 1f) * DungeonMaps.HealthFactor;

        private static void LowerHealth(Stats __instance)
        {
            if (__instance != GameData.PlayerStats || scene == 0) return;
            float factor = HealthFactor;
            if (factor >= 1f) return;
            __instance.CurrentMaxHP = Math.Max(1, Mathf.RoundToInt(__instance.CurrentMaxHP * factor));
            if (__instance.CurrentHP > __instance.CurrentMaxHP) __instance.CurrentHP = __instance.CurrentMaxHP;
        }

        private static void BeforeHeal(Stats __instance, ref int __0, out int __state) => Lessen(__instance, ref __0, out __state);
        private static void BeforeSpellHeal(Stats __instance, ref int __1, out int __state) => Lessen(__instance, ref __1, out __state);
        private static void Lessen(Stats stats, ref int amount, out int before)
        {
            before = stats.CurrentHP;
            if (stats == GameData.PlayerStats && amount > 1 && DungeonMaps.Healing != 1f) amount = Math.Max(1, Mathf.RoundToInt(amount * DungeonMaps.Healing));
        }
        private static void AfterHeal(Stats __instance, int __0, int __state) => Spill(__instance, __0, __state);
        private static void AfterSpellHeal(Stats __instance, int __1, int __state) => Spill(__instance, __1, __state);
        private static void Spill(Stats stats, int amount, int before)
        {
            if (stats != GameData.PlayerStats || !stats.Myself.Alive) return;
            // Only what found no room.
            int wasted = stats.CurrentHP < stats.CurrentMaxHP ? 0 : amount - (stats.CurrentHP - before);
            RaidSets.Overheal(wasted);
            RaidSets.Healed(stats, amount);
            if (!Has(Boon.OverflowingCup)) return;
            if (wasted > 0) FusionGameplay.BoonWard(wasted, Mathf.RoundToInt(stats.CurrentMaxHP * CupShare * (Has(Boon.DeathlessFeast) ? 2f : 1f)), "Overflowing Cup");
        }

        // --- Keystones ---------------------------------------------------------------------------------------------------------

        // A keystone of the player's was just used. Payoffs are a Reaver's Detonators and Reapers.
        internal static void KeystoneUsed(string key, int mana, bool payoff = false)
        {
            var player = GameData.PlayerStats;
            if (!repeating) { RaidSets.KeystoneUsed(key); ClassCombos.KeystoneUsed(key, mana); }
            if (scene == 0 || repeating || player == null) return;
            if (DungeonMaps.Recharge != 1f) FusionGameplay.BoonShift(key, FusionGameplay.BoonRecharge(key) * (DungeonMaps.Recharge - 1f));
            if (held.Count == 0) return;
            var me = player.Myself;
            if (Has(Boon.BloodPrice))
            {
                player.CurrentMana = Math.Min(player.GetCurrentMaxMana(), player.CurrentMana + mana);
                player.CurrentHP = Math.Max(1, player.CurrentHP - Mathf.RoundToInt(player.CurrentHP * PriceHealth));
                pricedUntil = Time.time + PriceSeconds;
            }
            if (Has(Boon.SoulTax))
            {
                player.CurrentHP = Math.Max(1, player.CurrentHP - Mathf.RoundToInt(player.CurrentMaxHP * SoulCost));
                FusionGameplay.BoonSouls++;
            }
            if (held.Any(one => one.Boon == Boon.Twin && one.Key == key))
            {
                FusionGameplay.BoonShift(key, FusionGameplay.BoonRecharge(key) * TwinRecharge);
                After(.7f, () =>
                {
                    // Its hits are the player's own: they do set off boons.
                    working = false;
                    repeating = true;
                    try { FusionGameplay.BoonRepeat(key); }
                    finally { working = true; repeating = false; }
                });
            }
            if (Has(Boon.BlackEcho) && payoff && UnityEngine.Random.value < EchoChance) After(.05f, () => { FusionGameplay.BoonShift(key, -9999f); TierBossMechanics.Announce("Black Echo", Soul); });
            if (Has(Boon.TurningSeasons)) Turn(me, player);
        }

        private static void Turn(Character me, Stats player)
        {
            season = season % 4 + 1;
            switch (season)
            {
                case 1:
                    KeystoneVisuals.GroundPulse(me.transform.position, Petal, 3f, KeystoneParticles.Motion.Leaves);
                    Heal(SpringHeal);
                    break;
                case 2:
                    var foe = Target() ?? Around(me.transform.position, 25f).FirstOrDefault();
                    if (foe == null || best <= 0) break;
                    int burn = Part(best, SummerShare);
                    After(.4f, () =>
                    {
                        if (foe == null) return;
                        KeystoneVisuals.GroundPulse(foe.transform.position, Sun, 5f, KeystoneParticles.Motion.Embers);
                        foreach (var one in Around(foe.transform.position, 5f).ToArray()) Strike(one, burn, GameData.DamageType.Elemental, "Summer");
                    });
                    break;
                case 3:
                    KeystoneVisuals.GroundPulse(me.transform.position, new Color(1f, .55f, .25f), 3f, KeystoneParticles.Motion.Leaves);
                    autumnUntil = Time.time + AutumnSeconds;
                    break;
                default:
                    KeystoneVisuals.GroundPulse(me.transform.position, Frost, 10f, KeystoneParticles.Motion.Ice);
                    int ward = Mathf.RoundToInt(player.CurrentMaxHP * WinterWard);
                    FusionGameplay.BoonWard(ward, ward, "Winter");
                    foreach (var one in Around(me.transform.position, 10f)) Slow(Foes[one], WinterSlow, 5f);
                    break;
            }
        }

        // Orbs gained by a Paladin.
        internal static void OrbsGained(int sun, int moon)
        {
            if (scene == 0 || !Has(Boon.MorningStar) || Me == null) return;
            if (moon > 0) After(0f, () => Heal(MoonHeal * moon));
            if (sun > 0 && best > 0 && Target() is Character foe)
                After(.2f, () => { if (foe == null) return; KeystoneVisuals.StarlightTrail(Chest(Me) + Vector3.up, Chest(foe), Sun); Strike(foe, Part(best, SunShare * sun), GameData.DamageType.Magic, "Morning Star"); });
        }

        internal static void EclipseSpent() { if (scene != 0 && Has(Boon.LingeringEclipse)) After(.6f, () => FusionGameplay.BoonOrbs(2, 2)); }

        // --- For the live test ---------------------------------------------------------------------------------------------------

        internal static void HoldForTest(params Boon[] boons)
        {
            NewVisit();
            foreach (var boon in boons) { held.Add(new Held { Entry = Of(boon) }); has.Add(boon); }
            if (Has(Boon.BorrowedTime)) borrowed = true;
            GameData.PlayerStats.CalcStats();
            Scan(SceneManager.GetActiveScene());
        }
        internal static void WalkForTest() => walked = 999f;
        internal static int BestForTest { get => best; set { best = value; bestAt = Time.time; } }
    }
}
