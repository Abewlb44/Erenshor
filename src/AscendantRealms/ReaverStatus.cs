using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // Every lasting Reaver effect shows where vanilla shows effects: marks, Corruption and torments in the target's
    // debuff row, and the Reaver's own windows and wards on the buff bar of whoever has them. The icons are read from
    // the Reaver's live state each frame, so they appear, count down and clear exactly with the effect itself.
    internal sealed partial class FusionGameplay
    {
        private const string ReaverStatusPrefix = "ar_reaver_status_";
        private const float VanillaTickSeconds = 3f;

        // Damage over time and torments by art, which otherwise leave no state behind on the enemy.
        private readonly Dictionary<(Character Target, ReaverArt Art), float> reaverAfflictions =
            new Dictionary<(Character, ReaverArt), float>();
        private static readonly Dictionary<string, (Spell Spell, StatusEffect Marker)> reaverStatusSpells =
            new Dictionary<string, (Spell, StatusEffect)>(StringComparer.Ordinal);
        private readonly Dictionary<(Character Target, string Key), Spell> reaverBuffsShown =
            new Dictionary<(Character, string), Spell>();
        private Character reaverStatusTarget;
        private string reaverStatusSignature = "";

        private void InstallReaverStatus()
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(SpellDB), "GetSpellByID", new[] { typeof(string) }),
                prefix: PatchMethod(nameof(ResolveReaverStatus)));
        }

        // A saved game may hold a Reaver buff icon; it loads as a blank marker that the next refresh removes.
        private static bool ResolveReaverStatus(string __0, ref Spell __result)
        {
            if (__0 == null || !__0.StartsWith(ReaverStatusPrefix, StringComparison.Ordinal)) return true;
            __result = ReaverStatusSpell(__0.Substring(ReaverStatusPrefix.Length), null, "", "").Spell;
            return false;
        }

        private void Afflict(Character target, ReaverArt art, float seconds)
        {
            if (target == null || !target.Alive || seconds <= 0f) return;
            var key = (target, art);
            float until = Time.time + seconds;
            if (!reaverAfflictions.TryGetValue(key, out float current) || current < until) reaverAfflictions[key] = until;
        }

        private static (Spell Spell, StatusEffect Marker) ReaverStatusSpell(string key, Sprite icon, string title, string description,
            bool beneficial = false)
        {
            if (!reaverStatusSpells.TryGetValue(key, out var entry) || entry.Spell == null)
            {
                var spell = ScriptableObject.CreateInstance<Spell>();
                spell.hideFlags = HideFlags.HideAndDontSave;
                spell.Id = ReaverStatusPrefix + key;
                spell.Type = beneficial ? Spell.SpellType.Beneficial : Spell.SpellType.StatusEffect;
                spell.MyDamageType = GameData.DamageType.Void;
                spell.SpellDurationInTicks = 1;
                spell.StatusEffectMessageOnPlayer = spell.StatusEffectMessageOnNPC = "";
                entry = (spell, new StatusEffect(spell, true, true, GameData.PlayerStats?.Myself));
                reaverStatusSpells[key] = entry;
            }
            if (!string.IsNullOrEmpty(title)) entry.Spell.name = entry.Spell.SpellName = title;
            if (!string.IsNullOrEmpty(description)) entry.Spell.SpellDesc = description;
            if (icon != null) entry.Spell.SpellIcon = icon;
            return entry;
        }

        private Sprite ReaverIcon(ReaverArt art) => ReaverSpell(art)?.SpellIcon;

        private static string AfflictionText(ReaverArt art) => art switch
        {
            ReaverArt.MutualTorment => "Bound in torment: takes Void damage every 2s, part of which heals the Reaver, and is drawn to attack them.",
            ReaverArt.WeaveOfRuin => "Unravelling: takes Void damage every 2s and gains Corruption as the weave completes.",
            ReaverArt.HexingStrike => "Hexed: takes Void damage every 2s, more for each Corruption stack.",
            ReaverArt.AtrophyBlade => "Atrophying: takes Poison damage every 2s.",
            ReaverArt.Wither => "Withering: takes Poison damage every 2s.",
            ReaverArt.TwinFangs => "Bleeding from Twin Fangs: takes damage every 2s.",
            ReaverArt.Devour => "Being devoured: takes Void damage every 2s.",
            ReaverArt.ShadowEcho => "Haunted by shadow echoes that strike again each second.",
            ReaverArt.EventHorizon => "Caught in the Event Horizon: struck again with each pulse.",
            _ => "Takes Reaver damage over time."
        };

        private static string AfflictionTitle(ReaverArt art) => art switch
        {
            ReaverArt.MutualTorment => "Mutual Torment",
            ReaverArt.WeaveOfRuin => "Weave of Ruin",
            ReaverArt.HexingStrike => "Hex",
            ReaverArt.AtrophyBlade => "Atrophy Poison",
            ReaverArt.Wither => "Withering",
            ReaverArt.TwinFangs => "Twin Fangs · Bleeding",
            ReaverArt.Devour => "Devoured",
            ReaverArt.ShadowEcho => "Shadow Echo",
            ReaverArt.EventHorizon => "Event Horizon",
            _ => ReaverArtName(art)
        };

        // The Reaver's marks on one enemy, as (marker, end time) pairs for the target window.
        private IEnumerable<(StatusEffect Effect, float Ends, string Key)> ReaverTargetMarkers(Character target)
        {
            if (target == null || !target.Alive) yield break;
            float now = Time.time;
            if (corruption.TryGetValue(target, out var corrupt) && corrupt.Until > now && corrupt.Stacks > 0)
                yield return (ReaverStatusSpell("corruption", ReaverIcon(ReaverArt.VoidEdge), $"Corruption ×{corrupt.Stacks}",
                    $"{corrupt.Stacks} of {MaxCorruption} Corruption. Detonators and Reapers consume it for more damage; "
                    + "if this enemy dies while corrupted, the Reaver gains a Soul.").Marker, corrupt.Until, "corruption" + corrupt.Stacks);
            if (reaperMarks.TryGetValue(target, out float mark) && mark > now)
                yield return (ReaverStatusSpell("reapers_mark", ReaverIcon(ReaverArt.ReapersMark), "Reaper's Mark",
                    $"Marked for the reaping: takes {(T(ReaverArt.ReapersMark, 4) ? 18 : 12)}% more damage from Reaver spells. "
                    + "Final Cut consumes the mark.").Marker, mark, "mark");
            if (soulBrands.TryGetValue(target, out float brand) && brand > now)
                yield return (ReaverStatusSpell("soul_brand", ReaverIcon(ReaverArt.SoulBrand), "Soul Brand",
                    $"Branded: if this enemy dies before the brand fades, the Reaver claims {(T(ReaverArt.SoulBrand, 4) ? 4 : 3)} Souls.").Marker,
                    brand, "brand");
            if (atrophied.TryGetValue(target, out float atrophy) && atrophy > now)
                yield return (ReaverStatusSpell("atrophy", ReaverIcon(ReaverArt.AtrophyBlade), "Atrophied",
                    "Wasting away: takes Poison damage every 2s, and Wither's poison is doubled" + (T(ReaverArt.AtrophyBlade, 10) ? " and Reaper arts deal 10% more." : ".")).Marker,
                    atrophy, "atrophy");
            if (reaverBlighted.TryGetValue(target, out var blight) && blight.Until > now)
                yield return (ReaverStatusSpell("blight", blight.Spell ? blight.Spell.SpellIcon : ReaverIcon(ReaverArt.Wither), "Blighted",
                    $"Blighted by {(blight.Spell ? blight.Spell.SpellName : "the Reaver")}: the blight spreads to a nearby enemy if this one dies.").Marker,
                    blight.Until, "blight");
            if (veilstep.Target == target && veilstep.Until > now)
                yield return (ReaverStatusSpell("veilstep_target", ReaverIcon(ReaverArt.Veilstep), "Veilstep · Exposed",
                    "The Reaver stands in this enemy's shadow: Severing Ambush against it is an ambush.").Marker, veilstep.Until, "veil");
            foreach (var entry in reaverAfflictions)
                if (entry.Key.Target == target && entry.Value > now)
                {
                    string key = "afflict_" + (int)entry.Key.Art;
                    yield return (ReaverStatusSpell(key, ReaverIcon(entry.Key.Art), AfflictionTitle(entry.Key.Art),
                        AfflictionText(entry.Key.Art)).Marker, entry.Value, key);
                }
        }

        private static void ShowReaverTargetMarkers(List<TargetStatusIcon> icons, Character target)
        {
            if (active == null) return;
            foreach (var marker in active.ReaverTargetMarkers(target).ToArray())
                ShowEnemyDebuffIcon(icons, (marker.Effect, marker.Ends));
        }

        // The Reaver's windows and wards, on whoever holds them.
        private IEnumerable<(Character Target, string Key, Sprite Icon, string Title, string Description, float Until)> ReaverBuffStates(Stats player)
        {
            var me = player?.Myself;
            if (me == null || !me.Alive) yield break;
            float now = Time.time;
            if (shroudUntil > now)
                yield return (me, "shroud", ReaverIcon(ReaverArt.Shroud), "Shroud",
                    $"Veiled: your next Reaper strike deals {(T(ReaverArt.Shroud, 2) ? 40 : 25)}% more.", shroudUntil);
            if (nullMantleUntil > now)
                yield return (me, "null_mantle", ReaverIcon(ReaverArt.NullMantle), "Null Mantle", "Wrapped in void: warded and armored.", nullMantleUntil);
            if (ascensionUntil > now)
                yield return (me, "ascension", ReaverIcon(ReaverArt.ReapersAscension), "Reaper's Ascension",
                    $"+{(T(ReaverArt.ReapersAscension, 8) ? 40 : 30)}% Reaver damage and {(T(ReaverArt.ReapersAscension, 4) ? 15 : 10)}% lifesteal. "
                    + "Souls do not fade.", ascensionUntil);
            if (bloodPactUntil > now)
                yield return (me, "blood_pact", ReaverIcon(ReaverArt.BloodPact), "Blood Pact",
                    $"+{(T(ReaverArt.BloodPact, 4) ? 25 : 20)}% Reaver damage.", bloodPactUntil);
            if (undyingUntil > now)
                yield return (me, "undying", ReaverIcon(ReaverArt.Undying), "Undying", "Falling to low health restores you once.", undyingUntil);
            if (soulHoldUntil > now)
                yield return (me, "soul_hold", ReaverIcon(ReaverArt.Shroud), "Soul Hold", "Your Souls do not fade.", soulHoldUntil);
            if (freeSoulSpendUntil > now)
                yield return (me, "free_souls", ReaverIcon(ReaverArt.Veilstep), "Unspent Reaping",
                    "Your next Reaper art spends Souls without losing them.", freeSoulSpendUntil);
            if (veilstep.Target != null && veilstep.Target.Alive && veilstep.Until > now)
                yield return (me, "veilstep", ReaverIcon(ReaverArt.Veilstep), "Veilstep",
                    $"In {veilstep.Target.MyStats?.MyName ?? "the enemy"}'s shadow: Severing Ambush against it is an ambush.", veilstep.Until);
            if (reaverCombo.Until > now)
                yield return (me, "combo", ReaverIcon(reaverCombo.Art), "Reaver Momentum",
                    $"{ReaverArtName(reaverCombo.Art)} primed your next Detonator or Reaper art: +15% damage, "
                    + "and a Soul if it is from another family.", reaverCombo.Until);
            foreach (var entry in barriers)
            {
                var holder = entry.Key;
                if (holder == null || !holder.Alive || entry.Value.Amount <= 0 || entry.Value.Expires <= now
                    || !TryReaverArtByName(entry.Value.SpellName, out var art)) continue;
                yield return (holder, "ward_" + (int)art, ReaverIcon(art), $"{ReaverArtName(art)} · Ward",
                    $"Absorbs the next {entry.Value.Amount} damage.", entry.Value.Expires);
            }
            foreach (var entry in rankArmor)
            {
                var holder = entry.Key?.Myself;
                if (holder == null || !holder.Alive || entry.Value.End <= now || !TryReaverArtByKey(entry.Value.DefenseKey, out var art)) continue;
                string armor = entry.Value.Percent == 0 ? $"+{entry.Value.Flat} AC" : $"+{entry.Value.Percent}% AC";
                yield return (holder, "fortify_" + (int)art, ReaverIcon(art), $"{ReaverArtName(art)} · Fortified", $"{armor}.", entry.Value.End);
            }
        }

        private static bool TryReaverArtByName(string name, out ReaverArt art)
        {
            art = default;
            if (string.IsNullOrEmpty(name)) return false;
            foreach (ReaverArt candidate in Enum.GetValues(typeof(ReaverArt)))
                if (ReaverArtName(candidate) == name) { art = candidate; return true; }
            return false;
        }

        private static bool TryReaverArtByKey(string key, out ReaverArt art)
        {
            art = default;
            if (key == null || !key.StartsWith("reaver_", StringComparison.Ordinal)
                || !int.TryParse(key.Substring("reaver_".Length), out int index) || index < 0 || index >= ReaverArts.Length) return false;
            art = (ReaverArt)index;
            return true;
        }

        private void UpdateReaverStatus(Stats player)
        {
            float now = Time.time;
            if (reaverAfflictions.Count > 0)
                foreach (var key in reaverAfflictions.Where(entry => entry.Key.Target == null || !entry.Key.Target.Alive || entry.Value <= now)
                    .Select(entry => entry.Key).ToArray()) reaverAfflictions.Remove(key);

            // Enemy marks: refresh the target window whenever the set of marks on the current target changes.
            var target = AsCharacter(GameData.PlayerControl?.CurrentTarget);
            string signature = target == null ? "" : string.Join(",", ReaverTargetMarkers(target).Select(marker => marker.Key));
            if (target != reaverStatusTarget || signature != reaverStatusSignature)
            {
                reaverStatusTarget = target;
                reaverStatusSignature = signature;
                if (target != null) RefreshBlightDebuff(target);
            }

            // Buffs: keep a vanilla status on each holder in step with the Reaver effect behind it.
            var wanted = new Dictionary<(Character, string), (Spell Spell, float Until)>();
            foreach (var state in ReaverBuffStates(player))
            {
                var spell = ReaverStatusSpell(state.Key, state.Icon, state.Title, state.Description, beneficial: true).Spell;
                wanted[(state.Target, state.Key)] = (spell, state.Until);
            }
            foreach (var shown in reaverBuffsShown.ToArray())
                if (!wanted.ContainsKey(shown.Key))
                {
                    RemoveReaverStatus(shown.Key.Target, shown.Value);
                    reaverBuffsShown.Remove(shown.Key);
                }
            foreach (var entry in wanted)
            {
                var holder = entry.Key.Item1;
                var stats = holder.MyStats;
                if (stats?.StatusEffects == null) continue;
                float ticks = Mathf.Max(1f, Mathf.Ceil((entry.Value.Until - now) / VanillaTickSeconds));
                var status = stats.StatusEffects.FirstOrDefault(effect => effect != null && effect.Effect == entry.Value.Spell);
                if (status == null)
                {
                    stats.AddStatusEffectNoChecks(entry.Value.Spell, true, 0, player.Myself);
                    status = stats.StatusEffects.FirstOrDefault(effect => effect != null && effect.Effect == entry.Value.Spell);
                }
                if (status != null) status.Duration = ticks;
                reaverBuffsShown[entry.Key] = entry.Value.Spell;
            }
            // A marker this session did not place (from a saved game) is cleared.
            ClearStrayReaverStatus(player, wanted);
        }

        private static void RemoveReaverStatus(Character holder, Spell spell)
        {
            var effects = holder != null ? holder.MyStats?.StatusEffects : null;
            if (effects == null) return;
            for (int i = effects.Length - 1; i >= 0; i--)
                if (effects[i] != null && effects[i].Effect == spell) holder.MyStats.RemoveStatusEffect(i);
        }

        private static void ClearStrayReaverStatus(Stats player, Dictionary<(Character, string), (Spell Spell, float Until)> wanted)
        {
            var effects = player?.StatusEffects;
            if (effects == null) return;
            for (int i = effects.Length - 1; i >= 0; i--)
            {
                var spell = effects[i]?.Effect;
                if (spell == null || spell.Id == null || !spell.Id.StartsWith(ReaverStatusPrefix, StringComparison.Ordinal)) continue;
                if (!wanted.Any(entry => entry.Key.Item1 == player.Myself && entry.Value.Spell == spell)) player.RemoveStatusEffect(i);
            }
        }

        private void ClearReaverStatus()
        {
            foreach (var shown in reaverBuffsShown) RemoveReaverStatus(shown.Key.Target, shown.Value);
            reaverBuffsShown.Clear();
            reaverAfflictions.Clear();
            reaverStatusTarget = null;
            reaverStatusSignature = "";
        }
    }
}
