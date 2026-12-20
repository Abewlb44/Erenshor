using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    // Reaver class tree, phase 1: Souls (player resource), Corruption (enemy stacks) and the
    // two keystone spells of the first constellation in each Reaver family.
    internal sealed partial class FusionGameplay
    {
        internal enum ReaverArt { VoidEdge, RiftCleave, Veilstep, SeveringAmbush, Gorge, CrimsonTide, CallOfSuffering, SharedDoom }
        internal enum ReaverRole { Builder, Detonator, Reaper, Warden }

        private sealed class ReaverArtInfo
        {
            internal readonly string Source;           // vanilla Reaver spell whose effect, sound and icon are reused
            internal readonly int Branch, Node, Mana, Power, PerStack;
            internal readonly float Recharge, Range, WeaponShare;
            internal readonly ReaverRole Role;
            internal readonly GameData.DamageType School;
            internal ReaverArtInfo(int branch, int node, ReaverRole role, string source, int mana, float recharge, float range,
                int power, int perStack, GameData.DamageType school, float weaponShare)
            {
                (Branch, Node, Role, Source, Mana, Recharge, Range) = (branch, node, role, source, mana, recharge, range);
                (Power, PerStack, School, WeaponShare) = (power, perStack, school, weaponShare);
            }
        }

        private static readonly ReaverArtInfo[] ReaverArts =
        {
            new ReaverArtInfo(0, 18, ReaverRole.Builder,   "1992694",  30, 4f,  5f,  1700, 0,   GameData.DamageType.Void, .5f),     // Void Edge · Void Bolt
            new ReaverArtInfo(0, 19, ReaverRole.Detonator, "12886874", 45, 10f, 6f,  1100, 500, GameData.DamageType.Void, 0f),      // Rift Cleave · Corrupting Void
            new ReaverArtInfo(1, 18, ReaverRole.Builder,   "38406752", 35, 12f, 20f, 1500, 0,   GameData.DamageType.Physical, 1f),  // Veilstep · Instill Horror
            new ReaverArtInfo(1, 19, ReaverRole.Reaper,    "13424805", 50, 14f, 5f,  3000, 0,   GameData.DamageType.Physical, 1f),  // Severing Ambush · Sever
            new ReaverArtInfo(7, 18, ReaverRole.Builder,   "11292930", 35, 6f,  5f,  2300, 0,   GameData.DamageType.Physical, 1f),  // Gorge · Quest for Suffering
            new ReaverArtInfo(7, 19, ReaverRole.Detonator, "38953983", 55, 16f, 0f,  1200, 260, GameData.DamageType.Void, 0f),      // Crimson Tide · Emit Vitae
            new ReaverArtInfo(19, 18, ReaverRole.Warden,   "46767586", 40, 20f, 0f,  600,  0,   GameData.DamageType.Void, 0f),      // Call of Suffering · Affinity for Suffering
            new ReaverArtInfo(19, 19, ReaverRole.Detonator, "6048821", 45, 14f, 18f, 1500, 450, GameData.DamageType.Void, 0f)       // Shared Doom · Mutual Doom
        };

        internal const int MaxSouls = 10;
        internal const int MaxCorruption = 5;
        private const float CorruptionDuration = 15f;
        private const float ReaverGlobalCooldown = 1.1f;
        private const float SoulFadeDelay = 20f;
        private const float CrimsonTideRadius = 6f;
        private const float CallOfSufferingRadius = 8f;
        private const float RiftCleaveRadius = 5f;
        private const float VeilstepWindow = 5f;
        private const string ReaverSpellPrefix = "ar_reaver_";
        private static readonly Color VoidViolet = new Color(.62f, .32f, 1f);
        private static readonly Color Crimson = new Color(.86f, .12f, .24f);

        private int reaverSouls;
        private float lastSoulGain, nextSoulFade, reaverGlobalUntil;
        private readonly float[] reaverCooldowns = new float[8];
        private readonly Spell[] reaverSpells = new Spell[8];
        private readonly Dictionary<Character, (int Stacks, float Until)> corruption = new Dictionary<Character, (int Stacks, float Until)>();
        private (Character Target, float Until) veilstep;

        internal static bool IsReaver(Stats stats) => stats != null && GameData.ClassDB?.Reaver != null
            && stats.CharacterClass == GameData.ClassDB.Reaver;
        internal static bool ReaverActive => IsReaver(GameData.PlayerStats) && FusionTestSession.IsActive(GameData.PlayerStats);
        internal static IReadOnlyList<ReaverArt> ReaverAvailableArts { get; } = Enum.GetValues(typeof(ReaverArt)).Cast<ReaverArt>().ToArray();

        internal int ReaverSouls => reaverSouls;
        internal static string ReaverArtName(ReaverArt art) => ReaverConstellations.KeystoneName(ReaverArts[(int)art].Branch, ReaverArts[(int)art].Node);
        internal static ReaverRole ReaverRoleOf(ReaverArt art) => ReaverArts[(int)art].Role;

        internal static bool TryReaverArt(int branch, int node, out ReaverArt art)
        {
            for (int i = 0; i < ReaverArts.Length; i++)
                if (ReaverArts[i].Branch == branch && ReaverArts[i].Node == node) { art = (ReaverArt)i; return true; }
            art = default;
            return false;
        }

        internal bool OwnReaverArt(ReaverArt art) => ReaverActive
            && worldroot.CurrentAtlas.IsReaver && worldroot.CurrentAtlas.Owned[ReaverArts[(int)art].Branch, ReaverArts[(int)art].Node];

        private static bool DecodeReaver(string id, out ReaverArt art)
        {
            art = default;
            if (id == null || !id.StartsWith(ReaverSpellPrefix, StringComparison.Ordinal)
                || !int.TryParse(id.Substring(ReaverSpellPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int index)
                || index < 0 || index >= ReaverArts.Length || id.Length != ReaverSpellPrefix.Length + (index < 10 ? 1 : 2)) return false;
            art = (ReaverArt)index;
            return true;
        }

        internal static bool IsReaverKeystoneSpell(Spell spell) => DecodeReaver(spell?.Id, out _);

        private static Spell ReaverSource(ReaverArt art)
        {
            string id = ReaverArts[(int)art].Source;
            return GameData.SpellDatabase?.SpellDatabase?.FirstOrDefault(spell => spell && spell.Id == id);
        }

        internal Spell ReaverSpell(ReaverArt art)
        {
            int index = (int)art;
            if (reaverSpells[index] != null) return reaverSpells[index];
            var info = ReaverArts[index];
            var spell = ScriptableObject.CreateInstance<Spell>();
            spell.hideFlags = HideFlags.HideAndDontSave;
            spell.Id = ReaverSpellPrefix + index;
            spell.name = spell.SpellName = ReaverArtName(art);
            spell.Type = Spell.SpellType.Damage;
            spell.MyDamageType = info.School;
            spell.SpellIcon = ReaverSource(art)?.SpellIcon;
            reaverSpells[index] = spell;
            return spell;
        }

        internal void UpdateReaverCard(Spell spell, ReaverArt art, Stats player)
        {
            if (spell == null || player == null) return;
            var info = ReaverArts[(int)art];
            spell.ManaCost = ReaverMana(art, player);
            spell.Cooldown = info.Recharge;
            spell.SpellChargeTime = 0f;
            spell.SpellRange = info.Range > 0f ? info.Range : art == ReaverArt.CrimsonTide ? CrimsonTideRadius : CallOfSufferingRadius;
            string range = info.Range > 0f ? $" · {info.Range:0}m" : $" · {spell.SpellRange:0}m around you";
            spell.SpellDesc = ReaverDescription(art, player)
                + $"\n{spell.ManaCost} mana · Instant · {info.Recharge:0}s recharge{range}";
        }

        internal float ReaverCooldownRemaining(ReaverArt art) =>
            Math.Max(0f, Math.Max(reaverCooldowns[(int)art], reaverGlobalUntil) - Time.time);

        private static int ReaverMana(ReaverArt art, Stats player) =>
            Mathf.Max(1, Mathf.RoundToInt(ReaverArts[(int)art].Mana * PaladinManaLevelShare(player?.Level ?? 1)));

        private static bool HasReaverTwoHander
        {
            get
            {
                var weapon = HeroicSlots.EffectiveItem(GameData.PlayerInv?.EquipmentSlots?.FirstOrDefault(slot =>
                    slot != null && EquipmentSlotType(slot) == Item.SlotType.Primary));
                return weapon != null && weapon.ThisWeaponType == Item.WeaponType.TwoHandMelee && weapon.WeaponDmg > 0;
            }
        }

        // Base power is the level-35 figure, scaled linearly down to level 1, like the Paladin keystones.
        private int ReaverDamage(Stats player, ReaverArt art, float power)
        {
            var info = ReaverArts[(int)art];
            var (general, specific) = WorldrootGameplay.SpellDamageModifiers(player, ReaverSpell(art), false);
            float flat = info.WeaponShare > 0f ? PhysicalSpellFlat(player, false) * info.WeaponShare : 0f;
            float school = info.School == GameData.DamageType.Physical ? WorldrootGameplay.PhysicalDamagePercent(player) : 0f;
            float amount = power * Mathf.Clamp(player.Level, 1, 35) / 35f + flat;
            return Mathf.Max(1, Mathf.RoundToInt(amount * (1f + general / 100f) * (1f + specific / 100f)
                * (1f + school / 100f) * (1f + RebirthBonuses.DamagePercent(player) / 100f)));
        }

        internal int CorruptionOn(Character target) =>
            target != null && corruption.TryGetValue(target, out var entry) && entry.Until > Time.time ? entry.Stacks : 0;

        private void Corrupt(Character target, int stacks = 1)
        {
            if (target == null || !target.Alive || stacks <= 0) return;
            int now = Math.Min(MaxCorruption, CorruptionOn(target) + stacks);
            corruption[target] = (now, Time.time + CorruptionDuration);
        }

        private int ConsumeCorruption(Character target)
        {
            int stacks = CorruptionOn(target);
            if (target != null) corruption.Remove(target);
            return stacks;
        }

        private void GainSouls(int amount)
        {
            if (amount <= 0) return;
            reaverSouls = Math.Min(MaxSouls, reaverSouls + amount);
            lastSoulGain = Time.time;
            nextSoulFade = Time.time + SoulFadeDelay;
        }

        private int SpendSouls(int most)
        {
            int spent = Math.Min(most, reaverSouls);
            reaverSouls -= spent;
            return spent;
        }

        private void UpdateReaver(Stats player)
        {
            if (corruption.Count > 0)
            {
                foreach (var entry in corruption.ToArray())
                {
                    var foe = entry.Key;
                    if (foe == null) { corruption.Remove(foe); continue; }
                    if (!foe.Alive)
                    {
                        // A corrupted enemy's death feeds the Reaver a Soul.
                        if (entry.Value.Until > Time.time && ReaverActive) GainSouls(1);
                        corruption.Remove(foe);
                    }
                    else if (entry.Value.Until <= Time.time) corruption.Remove(foe);
                }
            }
            if (reaverSouls > 0 && Time.time >= nextSoulFade)
            {
                reaverSouls--;
                nextSoulFade = Time.time + 2f;
            }
        }

        private void ResetReaverRuntime()
        {
            corruption.Clear();
            reaverSouls = 0;
            veilstep = default;
            Array.Clear(reaverCooldowns, 0, reaverCooldowns.Length);
            reaverGlobalUntil = 0f;
        }

        internal bool CastReaverArt(ReaverArt art)
        {
            Status = null;
            var player = GameData.PlayerStats;
            if (!OwnReaverArt(art)) { Status = "Allocate this keystone in the Reaver Grand Atlas."; return false; }
            if (!CanCastKeystone(player) || pendingKeystoneCast.HasValue) { Status = "Wait until you can cast again."; return false; }
            if (ReaverCooldownRemaining(art) > 0f) { Status = "Ability is cooling down."; return false; }
            var info = ReaverArts[(int)art];
            var caster = player.Myself;
            var choice = AsCharacter(GameData.PlayerControl?.CurrentTarget);
            Character target = null;
            if (info.Range > 0f)
            {
                target = choice;
                if (!CanOpenAgainst(target, caster) || !Near(caster, target, info.Range) || !Visible(target))
                { Status = "Select an eligible target in range and line of sight."; return false; }
                if (art == ReaverArt.Veilstep && !TryVeilstepLanding(caster, target, out _))
                { Status = "No room to step behind that target."; return false; }
            }
            else
            {
                float radius = art == ReaverArt.CrimsonTide ? CrimsonTideRadius : CallOfSufferingRadius;
                if (!EnemiesNear(caster, caster.transform.position, radius).Any(Visible))
                { Status = "No enemies close enough."; return false; }
            }
            int mana = ReaverMana(art, player);
            if (player.CurrentMana < mana) { Status = $"Requires {mana} mana."; return false; }
            player.CurrentMana -= mana;
            reaverCooldowns[(int)art] = Time.time + info.Recharge;
            reaverGlobalUntil = Time.time + ReaverGlobalCooldown;
            var animator = caster.GetMyAnim();
            animator?.ResetTrigger("CastAtkEnd");
            animator?.SetTrigger("CastAtk");
            Schedule(player, .35f, () => { if (caster) caster.GetMyAnim()?.SetTrigger("CastAtkEnd"); });
            ReleaseReaverArt(player, art, target);
            return true;
        }

        private int ReaverStrike(Stats player, ReaverArt art, Character foe, float power)
        {
            if (foe == null || !foe.Alive) return 0;
            var spell = ReaverSpell(art);
            return Hit(player.Myself, foe, ReaverDamage(player, art, power), canOpen: true, type: ReaverArts[(int)art].School,
                spellName: spell.SpellName, spellSource: spell);
        }

        private void ReleaseReaverArt(Stats player, ReaverArt art, Character target)
        {
            var caster = player.Myself;
            var info = ReaverArts[(int)art];
            string name = ReaverArtName(art);
            switch (art)
            {
                case ReaverArt.VoidEdge:
                {
                    ReaverEffect(art, target.transform.position, 1f, VoidViolet);
                    if (ReaverStrike(player, art, target, info.Power) > 0) { Corrupt(target); GainSouls(1); }
                    break;
                }
                case ReaverArt.RiftCleave:
                {
                    var center = target.transform.position;
                    ReaverEffect(art, center, 1.25f, VoidViolet);
                    KeystoneVisuals.Wave(center, RiftCleaveRadius, VoidViolet, .22f, .55f);
                    var foes = new[] { target }.Concat(EnemiesNear(caster, center, RiftCleaveRadius).Where(foe => foe != target && Visible(foe))
                        .OrderBy(foe => (foe.transform.position - center).sqrMagnitude).Take(4)).ToArray();
                    int consumed = 0;
                    foreach (var foe in foes)
                    {
                        int stacks = ConsumeCorruption(foe);
                        consumed += stacks;
                        ReaverStrike(player, art, foe, info.Power + info.PerStack * stacks);
                    }
                    GainSouls(Math.Min(3, consumed / 2));
                    if (consumed > 0) ReportSpellResult(name, $"detonates {consumed} Corruption.");
                    break;
                }
                case ReaverArt.Veilstep:
                {
                    var from = caster.transform.position;
                    if (TryVeilstepLanding(caster, target, out var landing)) Blink(caster, landing, target);
                    KeystoneVisuals.Bolt(from + Vector3.up, caster.transform.position + Vector3.up, VoidViolet, .12f);
                    ReaverEffect(art, from, .8f, VoidViolet);
                    ReaverEffect(art, target.transform.position, .8f, VoidViolet);
                    if (ReaverStrike(player, art, target, info.Power) > 0) { Corrupt(target); GainSouls(1); }
                    veilstep = (target, Time.time + VeilstepWindow);
                    break;
                }
                case ReaverArt.SeveringAmbush:
                {
                    int souls = SpendSouls(5);
                    bool ambush = veilstep.Target == target && veilstep.Until > Time.time;
                    float bonus = 1f + .12f * souls + .08f * CorruptionOn(target) + (ambush ? .40f : 0f);
                    ReaverEffect(art, target.transform.position, 1.15f, Crimson);
                    ReaverStrike(player, art, target, info.Power * bonus);
                    if (ambush) veilstep = default;
                    if (souls > 0 || ambush)
                        ReportSpellResult(name, (souls > 0 ? $"spends {souls} Souls" : "strikes") + (ambush ? " from the shadows." : "."));
                    break;
                }
                case ReaverArt.Gorge:
                {
                    bool twoHanded = HasReaverTwoHander;
                    ReaverEffect(art, target.transform.position, 1.1f, Crimson);
                    int dealt = ReaverStrike(player, art, target, info.Power * (twoHanded ? 1.25f : 1f));
                    if (dealt > 0)
                    {
                        Corrupt(target);
                        GainSouls(twoHanded ? 2 : 1);
                        int healed = Math.Min(Mathf.Max(1, Pct(dealt, 20)), Math.Max(0, player.CurrentMaxHP - player.CurrentHP));
                        player.HealMe(Mathf.Max(1, Pct(dealt, 20)));
                        if (healed > 0) ReportSpellResult(name, $"restores {healed} health.");
                    }
                    break;
                }
                case ReaverArt.CrimsonTide:
                {
                    int souls = SpendSouls(MaxSouls);
                    var center = caster.transform.position;
                    ReaverEffect(art, center, 1.4f, Crimson);
                    KeystoneVisuals.Wave(center, CrimsonTideRadius, Crimson, .28f, .7f);
                    var foes = EnemiesNear(caster, center, CrimsonTideRadius).Where(Visible).Take(8).ToArray();
                    foreach (var foe in foes) ReaverStrike(player, art, foe, info.Power + info.PerStack * souls);
                    int heal = Pct(player.CurrentMaxHP, 3 * souls + 2 * foes.Length);
                    int healed = Math.Min(heal, Math.Max(0, player.CurrentMaxHP - player.CurrentHP));
                    if (heal > 0) player.HealMe(heal);
                    ReportSpellResult(name, $"spends {souls} Souls" + (healed > 0 ? $" and restores {healed} health." : "."));
                    break;
                }
                case ReaverArt.CallOfSuffering:
                {
                    var center = caster.transform.position;
                    ReaverEffect(art, center, 1.3f, VoidViolet);
                    KeystoneVisuals.Wave(center, CallOfSufferingRadius, VoidViolet, .25f, .8f);
                    var foes = EnemiesNear(caster, center, CallOfSufferingRadius).Where(Visible).Take(10).ToArray();
                    foreach (var foe in foes)
                    {
                        ReaverStrike(player, art, foe, info.Power);
                        if (!foe.Alive || foe.MyNPC == null) continue;
                        foe.MyNPC.AggroOn(caster);
                        var threat = foe.MyNPC.GetAggroSlot(caster);
                        if (threat != null) threat.Hate += Mathf.Max(400, ReaverDamage(player, art, info.Power) * 4);
                        Corrupt(foe);
                    }
                    GainSouls(Math.Min(3, foes.Length));
                    FortifyRank(caster, 25, 10f, defenseKey: "reaver_call_of_suffering");
                    ReportSpellResult(name, $"draws {foes.Length} {(foes.Length == 1 ? "enemy" : "enemies")} to you.");
                    break;
                }
                case ReaverArt.SharedDoom:
                {
                    int stacks = ConsumeCorruption(target);
                    ReaverEffect(art, target.transform.position, 1.15f, VoidViolet);
                    KeystoneVisuals.Bolt(caster.transform.position + Vector3.up, target.transform.position + Vector3.up, VoidViolet, .1f);
                    int dealt = ReaverStrike(player, art, target, info.Power + info.PerStack * stacks);
                    if (dealt > 0)
                    {
                        GainSouls(1);
                        Ward(caster, Mathf.Max(1, Pct(dealt, 60)), 10f, spellName: name);
                    }
                    break;
                }
            }
        }

        private static bool TryVeilstepLanding(Character caster, Character target, out Vector3 landing)
        {
            var origin = caster.transform.position;
            landing = origin;
            var behind = target.transform.position - target.transform.forward * 1.6f;
            if (!caster.GetComponent<CharacterController>()
                || !NavMesh.SamplePosition(behind, out var to, 1.2f, NavMesh.AllAreas)) return false;
            if (NavMesh.SamplePosition(origin, out var from, 1.1f, NavMesh.AllAreas)) landing = to.position + Vector3.up * (origin.y - from.position.y);
            else landing = to.position;
            return true;
        }

        private static void Blink(Character caster, Vector3 landing, Character target)
        {
            var controller = caster.GetComponent<CharacterController>();
            if (!controller) return;
            bool enabled = controller.enabled;
            controller.enabled = false;
            caster.transform.position = landing;
            var facing = Vector3.ProjectOnPlane(target.transform.position - landing, Vector3.up);
            if (facing.sqrMagnitude > .01f) caster.transform.rotation = Quaternion.LookRotation(facing);
            Physics.SyncTransforms();
            controller.enabled = enabled;
        }

        // Vanilla Reaver spell effect, recoloured toward violet or crimson.
        private static void ReaverEffect(ReaverArt art, Vector3 position, float scale, Color tint)
        {
            try
            {
                var source = ReaverSource(art);
                var effects = GameData.EffectDB?.SpellEffects;
                if (source != null && effects != null)
                {
                    int index = source.SpellResolveFXIndex;
                    if (index >= 0 && index < effects.Count && effects[index])
                    {
                        var layer = KeystoneSpellEffects.NativeLayer(effects[index], position, Quaternion.identity, scale, 2.5f,
                            name: "Reaver " + art + " FX");
                        if (layer != null)
                            foreach (var system in layer.GetComponentsInChildren<ParticleSystem>(true))
                            {
                                var main = system.main;
                                main.startColor = new ParticleSystem.MinMaxGradient(Color.Lerp(main.startColor.color, tint, .55f));
                            }
                    }
                    KeystoneSpellEffects.PlayNativeSound(source.CompleteSound, position, .7f);
                }
                KeystoneVisuals.Ring(position, .9f * scale, tint);
            }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Reaver effect: " + exception.Message); }
        }

        internal string ReaverDescription(ReaverArt art, Stats player)
        {
            var info = ReaverArts[(int)art];
            int damage = player == null ? info.Power : ReaverDamage(player, art, info.Power);
            int perStack = player == null ? info.PerStack : info.PerStack == 0 ? 0 : ReaverDamage(player, art, info.Power + info.PerStack) - damage;
            string role = info.Role.ToString();
            string school = info.School == GameData.DamageType.Physical ? "physical" : "void";
            string text = art switch
            {
                ReaverArt.VoidEdge => $"Cut the target with a void-charged blade for {damage} {school} damage.\nApplies 1 Corruption and grants 1 Soul.",
                ReaverArt.RiftCleave => $"Tear open a rift on the target. It and up to 4 enemies within {RiftCleaveRadius:0}m take {damage} {school} damage, plus {perStack} per Corruption stack, which it consumes.\nGrants 1 Soul for every 2 Corruption consumed (up to 3).",
                ReaverArt.Veilstep => $"Step through the shadows behind the target and strike for {damage} {school} damage.\nApplies 1 Corruption and grants 1 Soul. For {VeilstepWindow:0}s, Severing Ambush on that target deals 40% more.",
                ReaverArt.SeveringAmbush => $"A killing cut for {damage} {school} damage.\nSpends up to 5 Souls: +12% damage each. +8% per Corruption on the target. +40% right after Veilstep.",
                ReaverArt.Gorge => $"A heavy reaving blow for {damage} {school} damage that heals you for 20% of the damage dealt.\nApplies 1 Corruption and grants 1 Soul. With a two-handed weapon: +25% damage and 2 Souls.",
                ReaverArt.CrimsonTide => $"Spend every Soul in a crimson wave: up to 8 enemies within {CrimsonTideRadius:0}m take {damage} {school} damage, plus {perStack} per Soul spent.\nHeals 3% of your max health per Soul, plus 2% per enemy hit.",
                ReaverArt.CallOfSuffering => $"Call every enemy within {CallOfSufferingRadius:0}m to you: each takes {damage} {school} damage, attacks you and gains 1 Corruption.\nYou gain +25% armor for 10s and 1 Soul per enemy (up to 3).",
                ReaverArt.SharedDoom => $"Bind your doom to the target's: {damage} {school} damage, plus {perStack} per Corruption stack, which it consumes.\nWards you for 60% of the damage dealt for 10s and grants 1 Soul.",
                _ => ""
            };
            return $"{role} · {ReaverConstellations.FamilyName(info.Branch)}\n{text}";
        }

        // Status HUD: Souls and the current target's Corruption.
        private static Texture2D reaverPip;
        private static GUIStyle reaverLabel;

        private string DrawReaverResources(float x, float y, float scale, Vector2 mouse)
        {
            if (!reaverPip)
            {
                reaverPip = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                reaverPip.SetPixel(0, 0, Color.white);
                reaverPip.Apply();
            }
            reaverLabel ??= new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            reaverLabel.fontSize = Mathf.Max(8, Mathf.RoundToInt(11f * scale));
            string tooltip = null;
            var target = AsCharacter(GameData.PlayerControl?.CurrentTarget);
            int stacks = CorruptionOn(target);
            var souls = DrawReaverRow(x, y, scale, "Souls", reaverSouls, MaxSouls, new Color(.74f, .52f, 1f));
            if (souls.Contains(mouse))
                tooltip = $"Souls {reaverSouls}/{MaxSouls}\nBuilders and Wardens gather Souls; a corrupted enemy's death grants one. Severing Ambush and Crimson Tide spend them. Souls fade after {SoulFadeDelay:0}s without gaining one.";
            if (target != null && !Friendly(target, GameData.PlayerStats?.Myself))
            {
                var row = DrawReaverRow(x, y + 20f * scale, scale, "Corrupt", stacks, MaxCorruption, new Color(.93f, .25f, .38f));
                if (row.Contains(mouse))
                    tooltip = $"Corruption {stacks}/{MaxCorruption} on {target.MyStats?.MyName}\nReaver builders apply Corruption ({CorruptionDuration:0}s). Rift Cleave and Shared Doom consume it for extra damage.";
            }
            return tooltip;
        }

        private static Rect DrawReaverRow(float x, float y, float scale, string label, int value, int max, Color color)
        {
            float labelWidth = 52f * scale, pip = 12f * scale, step = 15f * scale, height = 18f * scale;
            var bounds = new Rect(x, y, labelWidth + step * max + 6f * scale, height);
            var old = GUI.color;
            AtlasBoardSkin.Fill(bounds, new Color(.055f, .045f, .085f, .90f));
            reaverLabel.normal.textColor = color;
            GUI.color = Color.white;
            GUI.Label(new Rect(x + 4f * scale, y, labelWidth, height), label, reaverLabel);
            for (int i = 0; i < max; i++)
            {
                GUI.color = i < value ? color : new Color(.45f, .42f, .52f, .45f);
                GUI.DrawTexture(new Rect(x + labelWidth + i * step, y + (height - pip) / 2f, pip, pip), reaverPip);
            }
            GUI.color = old;
            return bounds;
        }
    }
}
