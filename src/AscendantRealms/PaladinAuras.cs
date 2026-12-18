using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // Three group-buff keystones (Guardians) that replace weaker utility keystones in the same Atlas slots:
    //   Sun Herald · Solar Reserve        -> Aura of Dawn: you and your group deal bonus Holy damage on every hit,
    //                                         doubled against stunned, Sundered or Sunlit enemies.
    //   Sanctuary · Grace Under Pressure  -> Silver Vigil: group armor, resists and regeneration, with an emergency ward.
    //   Vanguard · March of the Resolute  -> Banner of Conviction: your group's hits build your Sun and Moon orbs and
    //                                         heal them; at the top tier your Finisher combos count one orb higher.
    // Their Sun/Moon combo effects reach every group member in range.
    internal sealed partial class FusionGameplay
    {
        private const PaladinArt DawnAuraArt = PaladinArt.SolarReserve;
        private const PaladinArt VigilAuraArt = PaladinArt.GraceUnderPressure;
        private const PaladinArt BannerArt = PaladinArt.MarchOfTheResolute;
        // Aura of Dawn and Silver Vigil move with you; Banner of Conviction is planted where you cast it.
        private const float AuraRange = 15f, BannerRadius = 12f;

        private readonly Dictionary<PaladinArt, (float Until, int Rank, GameObject Visual, GameObject Field, Vector3 Center)> paladinAuras =
            new Dictionary<PaladinArt, (float, int, GameObject, GameObject, Vector3)>();
        private readonly Dictionary<Character, float> auraHitReady = new Dictionary<Character, float>();
        private readonly Dictionary<Character, float> dawnMarkReady = new Dictionary<Character, float>();
        private float nextVigilPulse, nextVigilWard, nextBannerOrb, auraCombatUntil;
        private bool bannerMoonNext;

        internal static bool IsAuraArt(PaladinArt art) => art is DawnAuraArt or VigilAuraArt or BannerArt;

        private static float AuraDuration(PaladinArt art, int tier) =>
            ExtendBuff(20f + 2f * tier + (art == VigilAuraArt && tier >= 4 ? 4f : 0f));

        private static int DawnHolyShare(int tier) => 8 + 2 * tier;
        private static int VigilArmor(int tier) => 16 + 4 * tier;
        private static int VigilResist(int tier) => 10 + 2 * tier;
        private static float VigilRegen(int tier) => 2f + .4f * tier;
        private static int BannerLifesteal(int tier) => 4 + 2 * tier;
        private static float BannerOrbInterval(int tier) => tier >= 4 ? 1.2f : 2f;
        private const int DawnElementalResist = 12, BannerArmor = 10;
        private static int VigilWardPercent(int tier) => tier >= 5 ? 15 : 10;

        // Aura mastery: effects grow 0.5% per point of mastery power (current level plus the permanent rebirth bank).
        // Auras earn mastery while they work: empowered hits, lifesteal and Vigil pulses, at most once every 3s each.
        private readonly Dictionary<PaladinArt, float> auraTrainingReady = new Dictionary<PaladinArt, float>();

        private const float AuraPercentPerPoint = .5f;
        private float AuraMasteryPower(PaladinArt art) => (currentMastery?.EquipmentEffectPower(PaladinKey(art)) ?? 0f) * AuraPercentPerPoint;
        private float AuraScale(PaladinArt art) => 1f + AuraMasteryPower(art) / 100f;
        private int AuraScaled(PaladinArt art, float amount) => Mathf.Max(1, Mathf.RoundToInt(amount * AuraScale(art)));

        private void TrainAura(PaladinArt art)
        {
            if (auraTrainingReady.TryGetValue(art, out float ready) && ready > Time.time) return;
            auraTrainingReady[art] = Time.time + 3f;
            AddMasteryExperience(GameData.PlayerStats?.Myself, PaladinKey(art));
        }

        private string AuraMasteryText(PaladinArt art)
        {
            float power = AuraMasteryPower(art);
            float level = (currentMastery?.Progress(PaladinKey(art)).Level ?? 0) * AuraPercentPerPoint;
            return $"\nMastery: +{power:0.#}% aura strength (current +{Mathf.Min(power, level):0.#}%, permanent +{Mathf.Max(0f, power - level):0.#}%). Trains in combat while the aura is working.";
        }

        private bool AuraActive(PaladinArt art, out int tier)
        {
            tier = 0;
            if (!paladinAuras.TryGetValue(art, out var aura) || aura.Until <= Time.time || !OwnPaladinArt(art)) return false;
            tier = PaladinTier(aura.Rank);
            return true;
        }

        internal static float AuraRadius(PaladinArt art) => art == BannerArt ? BannerRadius : AuraRange;

        private Vector3 AuraCenter(PaladinArt art, Character caster) =>
            art == BannerArt && paladinAuras.TryGetValue(art, out var aura) ? aura.Center : caster.transform.position;

        private bool InAura(PaladinArt art, Character caster, Character ally)
        {
            if (ally == null || caster == null) return false;
            float radius = AuraRadius(art);
            return (ally.transform.position - AuraCenter(art, caster)).sqrMagnitude <= radius * radius;
        }

        private IEnumerable<Character> AuraGroup(Character caster, PaladinArt art) => Allies(caster).Distinct()
            .Where(ally => ally != null && ally.Alive && ally.MyStats != null && InAura(art, caster, ally));

        private static void DestroyAuraVisuals((float Until, int Rank, GameObject Visual, GameObject Field, Vector3 Center) aura)
        {
            if (aura.Visual) Object.Destroy(aura.Visual);
            if (aura.Field) Object.Destroy(aura.Field);
        }

        private void ReleaseAura(Stats player, PaladinArt art, int rank)
        {
            var caster = player.Myself;
            int tier = PaladinTier(rank);
            float duration = AuraDuration(art, tier);
            // Only one Paladin aura at a time: raising one lowers any other.
            foreach (var old in paladinAuras.Values) DestroyAuraVisuals(old);
            paladinAuras.Clear();
            var center = caster.transform.position;
            GameObject visual, field = null;
            if (art == BannerArt)
                visual = KeystoneVisuals.ConvictionBanner(center + caster.transform.forward * .9f, caster.transform.forward, BannerRadius, duration);
            else
            {
                visual = KeystoneVisuals.PaladinAuraRing(art, caster.transform, duration);
                field = KeystoneVisuals.AuraRadiusField(KeystoneVisuals.AuraFieldTint(art), AuraRange, duration, caster.transform, center);
            }
            if (art == BannerArt) center += caster.transform.forward * .9f;
            paladinAuras[art] = (Time.time + duration, rank, visual, field, center);
            auraStatsDirty = true;
            string name = PaladinArtName(art);
            int members = 0;
            foreach (var ally in AuraGroup(caster, art))
            {
                members++;
                KeystoneVisuals.AuraTouch(art, ally.transform);
            }
            if (art == VigilAuraArt) { nextVigilPulse = 0f; PulseVigil(player, tier); }
            nextAuraDefense = 0f;
            RefreshAuraDefense(caster);
            AddMasteryExperience(caster, PaladinKey(art));
            ReportSpellResult(name, $"empowers {members} {(members == 1 ? "ally" : "allies")} for {duration:0}s.");
        }

        // Runs every frame from UpdatePaladinCast.
        private void UpdatePaladinAuras(Stats player)
        {
            TrimAuraDefense();
            if (paladinAuras.Count == 0)
            {
                if (auraStatsDirty) RefreshAuraStats(player.Myself);
                return;
            }
            foreach (var art in paladinAuras.Keys.ToArray())
            {
                var aura = paladinAuras[art];
                if (aura.Until > Time.time && player.Myself.Alive && OwnPaladinArt(art)) continue;
                DestroyAuraVisuals(aura);
                paladinAuras.Remove(art);
                auraStatsDirty = true;
            }
            if (auraStatsDirty || Time.time >= nextAuraStatRefresh) RefreshAuraStats(player.Myself);
            if (AuraActive(VigilAuraArt, out int tier) && Time.time >= nextVigilPulse) PulseVigil(player, tier);
            if (Time.time >= nextAuraDefense) RefreshAuraDefense(player.Myself);
        }

        // Aura of Dawn's Elemental resistance and Banner's armor (tier 3) last only while the ally stands inside.
        private float nextAuraDefense;
        private void RefreshAuraDefense(Character caster)
        {
            nextAuraDefense = Time.time + 1f;
            if (caster == null || !caster.Alive) return;
            if (AuraActive(DawnAuraArt, out int dawn) && dawn >= 3)
                foreach (var ally in AuraGroup(caster, DawnAuraArt)) GrantAuraDefense(ally, DawnAuraArt, 0, 0, DawnElementalResist, 0, 1.6f);
            if (AuraActive(BannerArt, out int banner) && banner >= 3)
                foreach (var ally in AuraGroup(caster, BannerArt)) GrantAuraDefense(ally, BannerArt, BannerArmor, 0, 0, 0, 1.6f);
        }

        private void PulseVigil(Stats player, int tier)
        {
            nextVigilPulse = Time.time + 2f;
            var caster = player.Myself;
            string name = PaladinArtName(VigilAuraArt);
            foreach (var ally in AuraGroup(caster, VigilAuraArt))
            {
                var stats = ally.MyStats;
                int resist = AuraScaled(VigilAuraArt, VigilResist(tier));
                GrantAuraDefense(ally, VigilAuraArt, VigilArmor(tier), resist, resist, resist, 2.6f);
                if (stats.CurrentHP < stats.CurrentMaxHP)
                {
                    Heal(ally, AuraScaled(VigilAuraArt, stats.CurrentMaxHP * VigilRegen(tier) / 100f), periodic: true);
                    if (Time.time < auraCombatUntil) TrainAura(VigilAuraArt);
                }
                if (tier >= 2) RestoreMana(stats, Mathf.Max(1, Pct(stats.GetCurrentMaxMana(), 1) / 2), name);
            }
            if (tier < 3 || Time.time < nextVigilWard) return;
            int threshold = tier >= 5 ? 50 : 40;
            var endangered = AuraGroup(caster, VigilAuraArt).Where(ally => ally.MyStats.CurrentHP * 100L < (long)ally.MyStats.CurrentMaxHP * threshold)
                .OrderBy(ally => ally.MyStats.CurrentHP / (float)Mathf.Max(1, ally.MyStats.CurrentMaxHP)).FirstOrDefault();
            if (endangered == null) return;
            nextVigilWard = Time.time + 8f;
            Ward(endangered, StrengthenBuff(Pct(endangered.MyStats.CurrentMaxHP, VigilWardPercent(tier))), ExtendBuff(6f), scaleBuff: false, defenseKey: PaladinKey(VigilAuraArt), spellName: name);
            KeystoneVisuals.AuraTouch(VigilAuraArt, endangered.transform);
        }

        // Any landed direct hit by you or a group member on an enemy.
        private void ObserveAuraHit(Character attacker, Character enemy, int damage)
        {
            if (damage <= 0 || attacker == null || enemy == null || !enemy.Alive) return;
            if (paladinAuras.Count == 0)
            {
                ObserveLinkedAuraHit(attacker, enemy, damage);
                return;
            }
            // A co-op friend's Holy share and lifesteal are applied on their own game from the aura marker; doing them here
            // too would double them. Their hits still build your Banner orbs.
            bool remote = CoopRoster.IsRemote(attacker);
            var player = GameData.PlayerStats;
            var caster = player?.Myself;
            if (caster == null || !caster.Alive || !Friendly(attacker, caster) || Friendly(enemy, caster)) return;
            auraCombatUntil = Time.time + 6f;
            if (auraHitReady.TryGetValue(attacker, out float ready) && ready > Time.time) return;
            auraHitReady[attacker] = Time.time + .5f;

            if (!remote && AuraActive(DawnAuraArt, out int dawnTier) && InAura(DawnAuraArt, caster, attacker))
            {
                bool opened = IsStunned(enemy) || HasSunder(enemy)
                    || paladinMarks.TryGetValue(enemy, out var mark) && mark.Until > Time.time && !mark.Lunar
                    || dawnTier >= 4 && InConsecration(enemy);
                int share = DawnHolyShare(dawnTier) * (opened ? 2 : 1);
                TrainAura(DawnAuraArt);
                int shareHit;
                dawnShareHit = true;
                try
                {
                    shareHit = Hit(caster, enemy, AuraScaled(DawnAuraArt, damage * share / 100f), type: GameData.DamageType.Magic,
                        spellName: PaladinArtName(DawnAuraArt), masteryScaled: false, damageLabelOverride: "Holy");
                }
                finally { dawnShareHit = false; }
                if (shareHit > 0) KeystoneVisuals.ComboSpark(enemy.transform, lunar: false);
                if (dawnTier >= 2 && attacker == caster && PaladinTargetSurvives(enemy)
                    && (!dawnMarkReady.TryGetValue(enemy, out float markReady) || markReady <= Time.time))
                {
                    dawnMarkReady[enemy] = Time.time + 6f;
                    ApplyPaladinMark(enemy, lunar: false, 8f, PaladinArtName(DawnAuraArt));
                }
                if (dawnTier >= 5) RestoreMana(attacker.MyStats, Mathf.Max(1, Pct(attacker.MyStats.GetCurrentMaxMana(), 1) / 2));
            }

            if (AuraActive(BannerArt, out int bannerTier) && InAura(BannerArt, caster, attacker))
            {
                TrainAura(BannerArt);
                if (!remote)
                    Heal(attacker, AuraScaled(BannerArt, damage * BannerLifesteal(bannerTier) / 100f), fromDamage: true, damageHealLabel: PaladinArtName(BannerArt));
                if (Time.time >= nextBannerOrb)
                {
                    nextBannerOrb = Time.time + BannerOrbInterval(bannerTier);
                    int orbs = bannerTier >= 2 && IsStunned(enemy) ? 2 : 1;
                    GainConviction(caster, inCombat: true, bannerMoonNext ? CelestialMark.Moon : CelestialMark.Sun, orbs);
                    bannerMoonNext = !bannerMoonNext;
                }
            }
        }

        // You are a co-op friend standing in another player's aura: their Dawn's Holy share and Banner's lifesteal
        // apply to your own hits here, on your game (the Paladin's game never sees them as group hits).
        private void ObserveLinkedAuraHit(Character attacker, Character enemy, int damage)
        {
            var me = GameData.PlayerStats?.Myself;
            if (me == null || attacker != me || !me.Alive || Friendly(enemy, me) || !CoopRoster.Running) return;
            if (auraHitReady.TryGetValue(attacker, out float ready) && ready > Time.time) return;
            var stats = me.MyStats;
            bool dawn = LinkedAuraTier(stats, DawnAuraArt, out int dawnTier, out float dawnScale);
            bool banner = LinkedAuraTier(stats, BannerArt, out int bannerTier, out float bannerScale);
            if (!dawn && !banner) return;
            auraHitReady[attacker] = Time.time + .5f;
            if (dawn)
            {
                bool opened = IsStunned(enemy) || HasSunder(enemy)
                    || paladinMarks.TryGetValue(enemy, out var mark) && mark.Until > Time.time && !mark.Lunar;
                int share = DawnHolyShare(dawnTier) * (opened ? 2 : 1);
                dawnShareHit = true;
                try
                {
                    Hit(me, enemy, Mathf.Max(1, Mathf.RoundToInt(damage * share / 100f * dawnScale)), type: GameData.DamageType.Magic,
                        spellName: PaladinArtName(DawnAuraArt), masteryScaled: false, damageLabelOverride: "Holy");
                }
                finally { dawnShareHit = false; }
            }
            if (banner)
                Heal(me, Mathf.Max(1, Mathf.RoundToInt(damage * BannerLifesteal(bannerTier) / 100f * bannerScale)),
                    fromDamage: true, damageHealLabel: PaladinArtName(BannerArt));
        }

        // ---- aura armor and resistances ---------------------------------------------------------------------------
        // Auras keep their own armor/resist slot, added on top of every other buff. (The shared "rank" armor and resist
        // slot keeps only the strongest single grant, so Silver Vigil used to push out Last Rampart, Eclipse Parry and the
        // like, or be pushed out by them.) Only one aura runs at a time, so this slot never needs to merge auras.
        private readonly Dictionary<Stats, (float End, int Armor, int Magic, int Elemental, int Poison)> auraDefense =
            new Dictionary<Stats, (float, int, int, int, int)>();

        private void GrantAuraDefense(Character ally, PaladinArt art, int armor, int magic, int elemental, int poison, float duration)
        {
            var stats = ally?.MyStats;
            if (stats == null || !ally.Alive) return;
            // Armor uses the standard flat AC mastery of armor effects, not the aura percentage too.
            if (armor > 0) armor = StrengthenBuff(FlatArmorWithMastery(armor, PaladinKey(art)));
            magic = StrengthenBuff(magic);
            elemental = StrengthenBuff(elemental);
            poison = StrengthenBuff(poison);
            bool resistsChanged = !auraDefense.TryGetValue(stats, out var old) || old.End <= Time.time
                || old.Magic != magic || old.Elemental != elemental || old.Poison != poison;
            auraDefense[stats] = (Time.time + duration, armor, magic, elemental, poison);
            if (resistsChanged) stats.CalcStats();
        }

        // What this character gets: your own aura's slot, or the one a co-op Paladin's aura marker grants on this game.
        private (int Armor, int Magic, int Elemental, int Poison) AuraDefense(Stats stats)
        {
            if (stats == null) return default;
            if (auraDefense.TryGetValue(stats, out var own) && own.End > Time.time)
                return (own.Armor, own.Magic, own.Elemental, own.Poison);
            if (stats.Myself != GameData.PlayerStats?.Myself) return default;
            (int, int, int, int) linked = default;
            if (LinkedAuraTier(stats, VigilAuraArt, out int tier, out float scale))
            {
                int resist = Mathf.Max(1, Mathf.RoundToInt(VigilResist(tier) * scale));
                linked = (VigilArmor(tier), resist, resist, resist);
            }
            else if (LinkedAuraTier(stats, BannerArt, out tier, out _) && tier >= 3) linked = (BannerArmor, 0, 0, 0);
            else if (LinkedAuraTier(stats, DawnAuraArt, out tier, out _) && tier >= 3) linked = (0, 0, DawnElementalResist, 0);
            return linked;
        }

        internal static int AuraArmor(Stats stats) => active?.AuraDefense(stats).Armor ?? 0;

        internal static void ApplyAuraResists(Stats stats, ref int magic, ref int elemental, ref int poison)
        {
            var game = active;
            if (game == null) return;
            var defense = game.AuraDefense(stats);
            magic += defense.Magic;
            elemental += defense.Elemental;
            poison += defense.Poison;
        }

        private void TrimAuraDefense()
        {
            if (auraDefense.Count == 0) return;
            foreach (var stats in auraDefense.Where(entry => entry.Key == null || entry.Value.End <= Time.time).Select(entry => entry.Key).ToArray())
            {
                auraDefense.Remove(stats);
                if (stats != null) stats.CalcStats();
            }
        }

        // Banner of Conviction at its top tier: Finisher combos count one orb higher.
        private bool BannerEmpowersFinishers => AuraActive(BannerArt, out int tier) && tier >= 5;

        private void ResetPaladinAuras()
        {
            foreach (var aura in paladinAuras.Values) DestroyAuraVisuals(aura);
            paladinAuras.Clear();
            auraStatsDirty = true;
            auraHitReady.Clear();
            dawnMarkReady.Clear();
            auraDefense.Clear();
            auraTrainingReady.Clear();
        }

        private string AuraDescription(PaladinArt art, int rank)
        {
            int t = PaladinTier(rank);
            string range = art == BannerArt ? $"you and group members within {BannerRadius:0}m of the planted banner"
                : $"you and group members within {AuraRange:0}m of you";
            return AuraDescriptionCore(art, t, range) + AuraStatText(art, t) + "\nOnly one Paladin aura can be active; raising another replaces it." + AuraMasteryText(art);
        }

        private string AuraDescriptionCore(PaladinArt art, int t, string range)
        {
            return art switch
            {
                DawnAuraArt => $"Raise an Aura of Dawn for {AuraDuration(art, t):0}s. Every direct hit by {range} adds {DawnHolyShare(t)}% of its damage as Holy damage, "
                    + "doubled against stunned, Sundered or Sunlit enemies (once per 0.5s per attacker)."
                    + (t >= 2 ? "\nYour hits mark enemies Sunlit, once per enemy every 6s." : "")
                    + (t >= 3 ? $"\nThe group gains +{DawnElementalResist} Elemental resistance while it lasts." : "")
                    + (t >= 4 ? "\nThe doubled bonus also applies on hallowed ground." : "")
                    + (t >= 5 ? "\nEach empowered hit restores 0.5% of the attacker's maximum mana." : ""),
                VigilAuraArt => $"Raise a Silver Vigil for {AuraDuration(art, t):0}s. Every 2s, {range} gain +{VigilArmor(t)} armor and +{VigilResist(t)} Magic, Elemental and Poison resistance, "
                    + $"and injured members regenerate {VigilRegen(t):0.#}% of their maximum HP."
                    + (t >= 2 ? "\nEach pulse also restores 0.5% maximum mana." : "")
                    + (t >= 3 ? $"\nThe most endangered member below {(t >= 5 ? 50 : 40)}% HP gets a {VigilWardPercent(t)}% maximum-HP ward, once every 8s." : "")
                    + (t >= 4 ? "\nLasts 4s longer." : ""),
                _ => $"Plant a Banner of Conviction at your feet for {AuraDuration(art, t):0}s. Direct hits by {range} heal the attacker for {BannerLifesteal(t)}% of the damage "
                    + $"and build your orbs, alternating Sun and Moon, once every {BannerOrbInterval(t):0.#}s."
                    + (t >= 2 ? "\nA hit on a stunned enemy builds two orbs." : "")
                    + (t >= 3 ? $"\nThe group gains +{BannerArmor} armor while it stands." : "")
                    + (t >= 5 ? "\nWhile it stands, your Finisher combos count one orb higher." : "")
            };
        }

        private static string[] AuraMilestones(PaladinArt art) => art switch
        {
            DawnAuraArt => new[] { "Lasts longer; the Holy share and damage bonus rise per tier.", "Your hits mark enemies Sunlit, once per enemy every 6s.", "The group gains +12 Elemental resistance.", "The doubled bonus also applies on hallowed ground.", "Empowered hits restore 0.5% maximum mana." },
            VigilAuraArt => new[] { "More armor, resistance, regeneration, healing, haste and attack per tier.", "Each pulse restores 0.5% maximum mana.", "A 10% ward catches the most endangered member below 40% HP.", "Lasts 4s longer.", "The ward rises to 15% and triggers below 50% HP." },
            _ => new[] { "More lifesteal, critical chance, critical damage and Resonance per tier.", "Hits on stunned enemies build two orbs.", "The group gains +10 armor.", "Orbs build every 1.2s.", "Your Finisher combos count one orb higher." }
        };
    }

    internal static partial class KeystoneVisuals
    {
        private static Color AuraTint(FusionGameplay.PaladinArt art) => art switch
        {
            FusionGameplay.PaladinArt.SolarReserve => new Color(1f, .78f, .35f),
            FusionGameplay.PaladinArt.GraceUnderPressure => new Color(.66f, .8f, 1f),
            _ => new Color(.95f, .9f, .75f)
        };

        internal static GameObject PaladinAuraRing(FusionGameplay.PaladinArt art, Transform caster, float duration)
        {
            string layer = art switch
            {
                FusionGameplay.PaladinArt.SolarReserve => "Magic circle Fire",
                FusionGameplay.PaladinArt.GraceUnderPressure => "Magic circle Blue",
                _ => "Magic circle Runes"
            };
            PaladinImpact(art, caster.position, 1f);
            KeystoneParticles.Emit(caster.position + Vector3.up * .3f, AuraTint(art), KeystoneParticles.Motion.Stars, 24, 2.2f, .9f, caster);
            return DrawPaladinEffect(PaladinNativePrefab(layer), caster.position + Vector3.up * .05f, Quaternion.identity, 1.3f, duration, caster);
        }

        internal static void AuraTouch(FusionGameplay.PaladinArt art, Transform ally) =>
            KeystoneParticles.Emit(ally.position + Vector3.up * 1.05f, AuraTint(art), KeystoneParticles.Motion.Wisps, 10, .6f, .6f, ally);
    }
}
