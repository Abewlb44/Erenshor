using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    // levelling=1 in the live test: every levelling piece of every dungeon, each champion trait on real enemies, the normal
    // mode drops, champions appearing by themselves, and a real boss using its moves at the tested tier.
    internal static class LevellingTest
    {
        private static readonly List<int> Awards = new List<int>();
        private static void RecordExperience(int __0) => Awards.Add(__0);

        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, string home, Harmony harmony, Action<string> log, Action<bool, string> Check)
        {
            var caster = player.Myself;
            Champions.Paused = true;
            harmony.Patch(AccessTools.GetDeclaredMethods(typeof(GameData)).First(method => method.Name == "AddExperience"),
                prefix: new HarmonyMethod(typeof(LevellingTest), nameof(RecordExperience)));

            // --- Levelling gear ---
            int built = 0, missing = 0, numbered = 0, repeated = 0, weaker = 0, unsaved = 0, plain = 0, farLevel = 0, alike = 0, tooHigh = 0;
            foreach (string dungeon in DungeonLoot.LootScenes)
            {
                var pieces = DungeonLoot.AllLevelPieces(dungeon).ToArray();
                missing += pieces.Count(piece => piece == null);
                pieces = pieces.Where(piece => piece != null).ToArray();
                built += pieces.Length;
                numbered += pieces.Count(piece => piece.ItemName.Any(char.IsDigit));
                repeated += pieces.Length - pieces.Select(piece => piece.ItemName).Distinct().Count();
                alike += pieces.Length - pieces.Select(piece => piece.ItemIcon).Distinct().Count();
                int level = DungeonLoot.LevelOf(dungeon);
                foreach (var piece in pieces)
                {
                    var from = DungeonLoot.LevelTemplateOf(piece);
                    if (from == null) { weaker++; continue; }
                    if (piece.HP <= from.HP || piece.AC < from.AC || piece.WeaponDmg < from.WeaponDmg || from.WeaponDmg > 0 && piece.WeaponDmg <= from.WeaponDmg) weaker++;
                    if (GameData.ItemDB.GetItemByID(piece.Id) != piece || !DungeonLoot.IsDungeonGear(piece) || DungeonLoot.ItemTier(piece) != 0) unsaved++;
                    if (DungeonLoot.ItemAffixes(piece).Count == 0 || !piece.Lore.Contains("Affixes · ")) plain++;
                    if (from.ItemLevel > level + 6) tooHigh++;
                    if (Math.Abs(from.ItemLevel - level) > 8) { farLevel++; log($"  far from level {level}: {piece.ItemName} from {from.ItemName} ({from.ItemLevel})"); }
                }
                log($"  {dungeon} (level {level}): " + string.Join("; ", pieces.Take(3).Concat(pieces.Skip(7).Take(2)).Select(piece => piece.ItemName)));
                yield return null;
            }
            foreach (var piece in DungeonLoot.AllLevelPieces(DungeonLoot.LootScenes.First()).Where(piece => piece != null))
                log("  " + piece.ItemName + " | " + string.Join(" | ", (piece.Lore ?? "").Split('\n')));
            Check(missing == 0 && built == DungeonLoot.LootScenes.Count() * 14, $"every dungeon has its 14 levelling pieces ({built} built, {missing} missing)");
            Check(numbered == 0, $"no levelling piece has a number in its name ({numbered})");
            Check(repeated == 0, $"no two levelling pieces of a dungeon share a name ({repeated})");
            Check(alike == 0, $"levelling pieces have icons of their own ({alike})");
            Check(weaker == 0, $"every levelling piece beats the item it is made from ({weaker} do not)");
            Check(unsaved == 0, $"levelling pieces come back from a save as the same item ({unsaved} do not)");
            Check(plain == 0, $"every levelling piece has an affix ({plain} without)");
            Check(tooHigh == 0, $"no levelling piece is far above its dungeon's level ({tooHigh})");
            log($"Pieces more than 8 levels from their dungeon: {farLevel} of {built}");

            // Wearing a signature piece raises its class's stats and it comes off cleanly.
            var inv = GameData.PlayerInv;
            string className = player.CharacterClass.DisplayName;
            var own = DungeonLoot.AllLevelPieces(scene).FirstOrDefault(piece => piece != null && piece.Lore.Contains(className + " signature ·"));
            if (own != null)
            {
                var slot = inv.EquipmentSlots.FirstOrDefault(icon => icon != null
                    && DungeonLoot.SlotFits(own.RequiredSlot, AccessTools.FieldRefAccess<ItemIcon, Item.SlotType>("ThisSlotType")(icon)));
                Check(slot != null, "a slot for " + own.ItemName);
                if (slot != null)
                {
                    int Total() => Enumerable.Range(0, AtlasPassives.Count).Sum(stat => DungeonLoot.AttunedBonus((AtlasStat)stat));
                    void Set(Item item) { slot.MyItem = item; inv.UpdatePlayerInventory(); EquipmentEnchantments.Invalidate(); }
                    var was = slot.MyItem;
                    Set(inv.Empty);
                    yield return null;
                    int bare = Total();
                    Set(own);
                    yield return null;
                    int worn = Total();
                    Set(was != null ? was : inv.Empty);
                    yield return null;
                    log($"{own.ItemName}: class stats {bare} -> {worn}");
                    Check(worn > bare, "a worn levelling signature raises its class's stats");
                }
            }

            // --- Champions ---
            void Warp(Character who, Vector3 at)
            {
                var agent = who.GetComponent<NavMeshAgent>();
                if (agent != null && agent.enabled && agent.isOnNavMesh) agent.Warp(at); else who.transform.position = at;
            }
            // Enemies of the high tiers resist some kinds of damage.
            void Strike(Character who, int turn, int amount)
            {
                if (turn % 3 == 0) who.MagicDamageMe(amount, true, GameData.DamageType.Magic, caster, 0f, 0);
                else if (turn % 3 == 1) who.DamageMe(amount, true, GameData.DamageType.Physical, caster, false, false, 0);
                else who.MagicDamageMe(amount, true, GameData.DamageType.Poison, caster, 0f, 0);
            }
            var foes = new Queue<Character>(UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc)
                    && !DungeonClear.Boss(npc, scene) && npc.GetSpawnPoint() != null).Select(npc => npc.GetComponent<Character>())
                .Where(foe => foe != null && foe.Alive && foe.MyStats != null && !foe.Invulnerable && foe.Master == null && !Champions.IsChampion(foe))
                .OrderBy(foe => Vector3.Distance(foe.transform.position, caster.transform.position)));
            log($"Ordinary enemies: {foes.Count}");
            foreach (var trait in new[] { Champions.Trait.Vampiric, Champions.Trait.Frenzied, Champions.Trait.Warded, Champions.Trait.Splitting })
            {
                Character foe = null;
                while (foes.Count > 0 && (foe == null || !foe.Alive)) foe = foes.Dequeue();
                Check(foe != null && foe.Alive, $"an enemy to make {trait}");
                if (foe == null) break;
                if (NavMesh.SamplePosition(foe.transform.position + 3f * Vector3.forward, out var stand, 6f, NavMesh.AllAreas))
                    caster.transform.position = stand.position + .2f * Vector3.up;
                Physics.SyncTransforms();
                foe.MyStats.Level = player.Level;
                foe.MyStats.CalcStats();
                foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP;
                int health = foe.MyStats.CurrentMaxHP, normalXp = Champions.NormalExperience(foe);
                normalXp = Mathf.RoundToInt(normalXp * HeroicRewards.CharacterExperienceMultiplier());
                float size = foe.transform.localScale.x;
                Champions.Promote(foe, trait);
                foreach (var paint in foe.GetComponentsInChildren<Renderer>().Where(r => r is SkinnedMeshRenderer || r is MeshRenderer).SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct().Take(4))
                    log($"  material {paint.name} [{paint.shader.name}] colours: " + string.Join(", ", Enumerable.Range(0, paint.shader.GetPropertyCount())
                        .Where(i => paint.shader.GetPropertyType(i) == UnityEngine.Rendering.ShaderPropertyType.Color).Select(i => paint.shader.GetPropertyName(i) + "=#" + ColorUtility.ToHtmlStringRGB(paint.GetColor(paint.shader.GetPropertyNameId(i))))));
                int raised = foe.MyStats.CurrentMaxHP;
                foe.MyStats.CalcStats();
                log($"{trait} {foe.MyStats.MyName}: health {health} -> {raised} (recalculated {foe.MyStats.CurrentMaxHP}), size {size:0.00} -> {foe.transform.localScale.x:0.00}");
                Check(Mathf.Abs(raised - health * Champions.Health) <= health * .05f && foe.MyStats.CurrentMaxHP == raised && foe.MyStats.CurrentHP == raised,
                    $"{trait}: 80% more health that stays");
                Check(foe.transform.localScale.x > size * 1.1f, $"{trait}: larger");
                // The name plate, seen as a player sees it.
                float until = Time.realtimeSinceStartup + 4f;
                while (Time.realtimeSinceStartup < until && foe.MyNPC.NamePlateTxt?.text.Contains("Champion") != true) yield return null;
                Check(foe.MyNPC.NamePlateTxt != null && foe.MyNPC.NamePlateTxt.text.Contains(trait + " Champion"), $"{trait}: named on its plate");
                {
                    Warp(foe, caster.transform.position + caster.transform.forward * 3.5f);
                    yield return new WaitForSecondsRealtime(.6f);
                    ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-champion-{trait}.png"));
                    yield return new WaitForSecondsRealtime(.6f);
                }
                if (!foe.Alive) { Check(false, trait + " died early"); continue; }
                switch (trait)
                {
                    case Champions.Trait.Vampiric:
                        foe.MyStats.CurrentHP = raised / 2;
                        int hurt = foe.MyStats.CurrentHP;
                        player.CurrentHP = player.CurrentMaxHP;
                        caster.Invulnerable = false;
                        caster.MagicDamageMe(20, false, GameData.DamageType.Magic, foe, 0f, 20);
                        caster.Invulnerable = true;
                        log($"  hit the player: {hurt} -> {foe.MyStats.CurrentHP}");
                        Check(foe.MyStats.CurrentHP > hurt, "Vampiric: its hit heals it");
                        player.CurrentHP = player.CurrentMaxHP;
                        break;
                    case Champions.Trait.Frenzied:
                        var delay = AccessTools.FieldRefAccess<Stats, float>("ActualMHAtkDelay");
                        var reset = AccessTools.DeclaredMethod(typeof(Stats), "ResetMHAtkDelay", new[] { typeof(bool), typeof(float) });
                        foe.MyStats.CurrentHP = raised;
                        reset.Invoke(foe.MyStats, new object[] { false, 0f });
                        float calm = delay(foe.MyStats);
                        foe.MyStats.CurrentHP = raised / 5;
                        reset.Invoke(foe.MyStats, new object[] { false, 0f });
                        float fast = delay(foe.MyStats);
                        log($"  attack delay {calm:0.0} -> {fast:0.0}");
                        Check(calm > 0f && fast < calm * .75f, "Frenzied: attacks faster at low health");
                        break;
                    case Champions.Trait.Warded:
                        float ward = Champions.WardOf(foe);
                        Check(Mathf.Abs(ward - raised * Champions.WardShare) < 2f, $"Warded: ward of {ward:0} on {raised} health");
                        int hits = 0;
                        foe.MyStats.CurrentHP = raised;
                        for (; hits < 200 && Champions.WardOf(foe) > 0f && foe.Alive; hits++) foe.MagicDamageMe(Math.Max(10, raised / 20), true, GameData.DamageType.Magic, caster, 0f, 0);
                        log($"  ward broke after {hits} hits, health {foe.MyStats.CurrentHP}/{raised}");
                        Check(Champions.WardOf(foe) <= 0f && foe.Alive && foe.MyStats.CurrentHP > raised / 2, "Warded: the ward absorbs damage and breaks");
                        break;
                }
                // Kill it.
                Awards.Clear();
                var loot = foe.GetComponent<LootTable>();
                foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP;
                for (int i = 0; i < 90 && foe != null && foe.Alive; i++) { Strike(foe, i, raised * 10); yield return null; }
                Check(foe == null || !foe.Alive, $"{trait}: can be killed");
                yield return new WaitForSecondsRealtime(.5f);
                log($"  experience awarded {string.Join(",", Awards)} (an ordinary one gives {normalXp})");
                Check(Awards.Any(amount => amount >= normalXp * 2.4f && amount <= normalXp * 2.6f), $"{trait}: two and a half times the experience");
                if (trait != Champions.Trait.Splitting) continue;
                until = Time.realtimeSinceStartup + 6f;
                NPC[] Halves() => UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => Champions.IsSplit(npc)).ToArray();
                while (Time.realtimeSinceStartup < until && Halves().Length < 2) yield return null;
                yield return new WaitForSecondsRealtime(1.5f);
                var halves = Halves();
                log("  halves: " + string.Join(", ", halves.Select(npc => $"{npc.NPCName} {npc.GetComponent<Stats>().CurrentHP}/{npc.GetComponent<Stats>().CurrentMaxHP}")));
                Check(halves.Length == 2 && halves.All(npc => npc.GetComponent<Stats>().CurrentMaxHP < health * .5f), $"Splitting: two weaker halves ({halves.Length})");
                foreach (var half in halves)
                {
                    var small = half.GetComponent<Character>();
                    var smallLoot = half.GetComponent<LootTable>();
                    for (int i = 0; i < 90 && small != null && small.Alive; i++) { Strike(small, i, raised * 10); yield return null; }
                    Check(small == null || !small.Alive, "a half can be killed");
                    Check(smallLoot == null || smallLoot.MyGold == 0 && (smallLoot.ActualDrops == null || smallLoot.ActualDrops.Count == 0), "a half holds nothing");
                }
                yield return new WaitForSecondsRealtime(1f);
                Check(Halves().Count(npc => npc.GetComponent<Character>().Alive) == 0, "halves do not split again");
            }
            var list = Champions.ReadList("12:3,-4:8,x,7:0,9:199");
            Check(list.Count == 2 && list[12] == (Champions.Trait.Vampiric | Champions.Trait.Frenzied), "the co-op champion list reads back, ignoring damaged entries");

            // --- Drops at this tier: roll real loot tables many times ---
            var sample = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc)
                && npc.GetComponent<Character>() is Character standing && standing.Alive && !Champions.IsChampion(standing)
                && npc.GetComponent<LootTable>() is LootTable table && DungeonLoot.InLootGroup(table)).ToArray();
            foreach (bool boss in new[] { true, false })
            {
                var from = sample.FirstOrDefault(npc => DungeonClear.Boss(npc, scene) == boss)?.GetComponent<LootTable>();
                if (from == null) { log($"no {(boss ? "boss" : "ordinary enemy")} to roll drops from"); continue; }
                var keepDrops = from.ActualDrops; var keepQuality = from.ActualDropsQual;
                int light = 0, signatures = 0;
                const int rolls = 2000;
                for (int i = 0; i < rolls; i++)
                {
                    from.ActualDrops = new List<Item>(); from.ActualDropsQual = new List<int>();
                    DungeonLoot.ReplaceRolledGear(from, tier);
                    if (from.ActualDrops.Any(item => DungeonLoot.IsLevelId(item?.Id) && !item.Lore.Contains(" signature · "))) light++;
                    if (from.ActualDrops.Any(item => DungeonLoot.IsLevelId(item?.Id) && item.Lore.Contains(" signature · "))) signatures++;
                }
                from.ActualDrops = keepDrops; from.ActualDropsQual = keepQuality;
                log($"{(boss ? "Boss" : "Ordinary")} drops over {rolls} rolls at Tier {tier}: {light} levelling pieces, {signatures} signatures");
                if (tier > 0) Check(light == 0 && signatures == 0, "no levelling gear on Heroic Tiers");
                else if (boss) Check(light > rolls * .3f && light < rolls * .4f && signatures > rolls * .09f && signatures < rolls * .15f, "bosses drop levelling gear at the set chance");
                else Check(light > rolls * .006f && light < rolls * .026f && signatures == 0, "ordinary enemies rarely drop levelling gear");
                yield return null;
            }

            // --- Champions appear by themselves ---
            int living = UnityEngine.Object.FindObjectsOfType<NPC>().Count(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc));
            log("Could be champions: " + string.Join(", ", UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene
                    && DungeonClear.Combatant(npc) && npc.GetComponent<Character>() is Character standing && standing.Alive && standing.MyStats != null)
                .GroupBy(npc => Champions.Refusal(npc, npc.GetComponent<Character>(), scene) ?? "yes").Select(group => $"{group.Key} {group.Count()}")));
            Champions.Reset();
            Champions.Paused = false;
            yield return new WaitForSecondsRealtime(6f);
            var natural = UnityEngine.Object.FindObjectsOfType<NPC>().Select(npc => npc.GetComponent<Character>()).Where(Champions.IsChampion).ToArray();
            log($"By themselves: {natural.Length} champions among {living} enemies: "
                + string.Join(", ", natural.Select(champion => $"{champion.MyStats.MyName} ({Champions.Title(Champions.TraitsOf(champion))}, level {champion.MyStats.Level})")));
            Check(natural.All(champion => !DungeonClear.Boss(champion.MyNPC, scene)), "no boss becomes a champion");
            Check(natural.Length <= Math.Max(6, living * .15f), "champions stay uncommon");
            Champions.Paused = true;

            // --- A real boss fight ---
            var bossFoe = sample.Where(npc => npc != null && DungeonClear.Boss(npc, scene)).Select(npc => npc.GetComponent<Character>())
                .FirstOrDefault(foe => foe != null && foe.Alive && !foe.Invulnerable);
            if (bossFoe == null) { log("no living boss for the fight"); yield break; }
            string bossName = DungeonClear.BossName(bossFoe.MyNPC);
            foreach (int shown in new[] { 0, 3, 6 }) log($"Journal at tier {shown}: " + string.Join(" || ", TierBossMechanics.JournalFor(bossName, shown)));
            Check(TierBossMechanics.JournalFor(bossName, 0).Any(line => line.Contains("gentle")), "the journal explains the normal mode moves");
            Check(DungeonLoot.BossDrops(scene, bossName, 0).Count() == 8, $"the journal lists the normal mode drops ({DungeonLoot.BossDrops(scene, bossName, 0).Count()})");
            var moves = new Dictionary<string, (int Percent, float Delay)>();
            float end = Time.realtimeSinceStartup + 40f, pin = 0f;
            if (NavMesh.SamplePosition(bossFoe.transform.position + 3f * Vector3.forward, out var beside, 6f, NavMesh.AllAreas)) caster.transform.position = beside.position + .2f * Vector3.up;
            Physics.SyncTransforms();
            while (Time.realtimeSinceStartup < end && bossFoe != null && bossFoe.Alive && (moves.Count == 0 || tier >= TierBossMechanics.BlowTier))
            {
                if (Time.realtimeSinceStartup >= pin)
                {
                    pin = Time.realtimeSinceStartup + .5f;
                    bossFoe.MyNPC.CurrentAggroTarget = caster;
                    if (Vector3.Distance(bossFoe.transform.position, caster.transform.position) > 6f) Warp(bossFoe, caster.transform.position + caster.transform.forward * 3f);
                    bossFoe.MyStats.CurrentHP = Math.Max(bossFoe.MyStats.CurrentHP, bossFoe.MyStats.CurrentMaxHP * 9 / 10);
                }
                foreach (var (name, percent, delay) in TierBossMechanics.Warnings()) moves[name] = (percent, delay);
                yield return null;
            }
            log($"{bossName} (level {bossFoe?.MyStats?.Level}) used on the ground: " + string.Join(", ", moves.Select(move => $"{move.Key} {move.Value.Percent}% after {move.Value.Delay:0.0}s")));
            Check(moves.Count > 0, "the boss uses a move at Tier " + tier);
            if (tier < TierBossMechanics.BlowTier) Check(moves.Values.All(move => move.Percent <= 23), "normal mode moves do at most half damage");
        }
    }
}
