using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal static partial class DungeonLoot
    {
        // looks=1: themed sets use models both bodies have, and weapon size, glow and shoulder guards come and go with the gear.
        internal static IEnumerable<object> CheckLooks(Stats player, Action<string> log, Action<bool, string> check)
        {
            var inv = GameData.PlayerInv;
            var parts = UnityEngine.Object.FindObjectsOfType<ModularParts>().First(found => !found.isSimPlayer);
            var bodies = parts.transform.root.GetComponentsInChildren<Transform>(true);
            foreach (var table in Tables)
            {
                var theme = ThemeOf(table);
                check(theme != null, $"{table.Name} has a set of its own");
                if (theme == null) continue;
                foreach (var pair in Enumerable.Range(0, 3).SelectMany(form => Cuts[form][theme.Cut[form]].Models.Append(new KeyValuePair<int, string[]>(6, theme.Heads[form])).Append(new KeyValuePair<int, string[]>(14, theme.Capes[form]))).Concat(theme.Weapons))
                {
                    bool held = Category(pair.Key) == 0, cape = pair.Key == 14 || pair.Key == ShoulderBase;
                    foreach (string model in pair.Value.Distinct())
                    {
                        int count = bodies.Count(part => part.name == model);
                        check(ModelOwner(model) != null && count >= 1, $"{table.Name}: {model} exists ({count}, worn by {ModelOwner(model)?.ItemName})");
                        if (!held && !cape && pair.Key != 6)
                        {
                            var paths = bodies.Where(part => part.name == model).Select(part => part.parent.name).ToArray();
                            check(paths.Any(path => path.Contains("Male_") && !path.Contains("Female_")) && paths.Any(path => path.Contains("Female_")), $"{model} fits both bodies: {string.Join(", ", paths)}");
                        }
                    }
                }
                foreach (string trim in theme.Shoulders.SelectMany(all => all)) check(trim == "" || Child(parts.ShoulderL, "Shoulder" + trim) && Child(parts.ShoulderR, "Shoulder" + trim), $"shoulder guard {trim} exists");
                foreach (string trim in Enumerable.Range(0, 3).SelectMany(form => Cuts[form][theme.Cut[form]].Elbows)) check(trim == "" || Child(parts.ElbowL, "Elbow" + trim) && Child(parts.ElbowR, "Elbow" + trim), $"elbow guard {trim} exists");
                foreach (string trim in Enumerable.Range(0, 3).SelectMany(form => Cuts[form][theme.Cut[form]].Knees)) check(trim == "" || Child(parts.KneeL, "Knee" + trim) && Child(parts.KneeR, "Knee" + trim), $"knee guard {trim} exists");
            }

            foreach (string model in Chainblades.Concat(Staves))
                check(ModelOwner(model) != null && bodies.Any(part => part.name == model), $"{model} exists");
            foreach (var garb in new[] { Garb.Plate, Garb.Leather, Garb.Robe })
            {
                var coat = Enumerable.Range(0, Families.Length).SelectMany(family => Enumerable.Range(0, Families[family].Boss ? Bases.Length : 3).Select(entry => (family, entry)))
                    .Where(at => BaseIndex(Krakengard, at.family, 10, at.entry) == 7).Select(at => Drop(at.family, 10, at.entry)).First(item => item != null);
                var copy = CopyFor(coat, garb);
                var theme = ThemeOf(Krakengard);
                check(copy.EquipmentToActivate == Cuts[(int)garb][theme.Cut[(int)garb]].Models[7][4] && copy.ShoulderTrimL == theme.Shoulders[(int)garb][4] && copy.Id == coat.Id && copy.AC == coat.AC, $"{garb}: the same coat is worn as {copy.EquipmentToActivate} with guard {copy.ShoulderTrimL}");
            }

            var type = AccessTools.FieldRefAccess<ItemIcon, Item.SlotType>("ThisSlotType");
            var hand = inv.EquipmentSlots.First(slot => slot != null && type(slot) == Item.SlotType.Primary);
            var chest = inv.EquipmentSlots.First(slot => slot != null && type(slot) == Item.SlotType.Chest);
            var was = (hand.MyItem, hand.Quantity, chest.MyItem, chest.Quantity);
            Item Themed(int tier, int gear) => Enumerable.Range(0, Families.Length).SelectMany(family => Enumerable.Range(0, Families[family].Boss ? Bases.Length : 3).Select(entry => (family, entry)))
                .Where(at => BaseIndex(Krakengard, at.family, tier, at.entry) == gear).Select(at => Drop(at.family, tier, at.entry)).First(item => item != null);
            Transform Held() => parts.WeaponR.Cast<Transform>().FirstOrDefault(child => child.gameObject.activeSelf && child.name == hand.MyItem.EquipmentToActivate);
            bool Lit() => parts.WeaponR.GetComponentsInChildren<Transform>(true).Any(child => child.name == "AscendantRealms Blade Energy");
            Mesh Guard() => parts.ShoulderR.GetComponentsInChildren<SkinnedMeshRenderer>().FirstOrDefault()?.sharedMesh;
            IEnumerator Wait() { parts.UpdatePlayerVisuals(inv.EquipmentSlots); for (float until = Time.realtimeSinceStartup + 1.2f; Time.realtimeSinceStartup < until;) { GameData.PlayerControl.sheathed = false; yield return null; } }

            float unlit = 0f;
            foreach (var (tier, quality, glows) in new[] { (1, 1, false), (5, 1, true), (10, 1, true) })
            {
                hand.MyItem = Themed(tier, TwoHandedBase); hand.Quantity = quality;
                chest.MyItem = Themed(tier, 7); chest.Quantity = 1;
                for (var wait = Wait(); wait.MoveNext();) yield return null;
                var held = Held();
                var look = SpectacleOf(hand.MyItem, quality);
                check(held != null && look != null, $"Tier {tier}: {hand.MyItem.ItemName} is in the hand as {hand.MyItem.EquipmentToActivate}");
                check(look != null && (look.Value.Power > 0f) == glows && Lit() == glows, $"Tier {tier}: energy on the blade {Lit()}");
                if (tier == 1) unlit = look.Value.Size;
                if (tier == 10)
                {
                    check(look.Value.Size > unlit, $"a Tier 10 greatblade is larger ({look.Value.Size:0.00} against {unlit:0.00})");
                    check(SpectacleOf(hand.MyItem, EquipmentFusion.AscendedQuality).Value.Power > look.Value.Power, "fusion makes it brighter");
                    var guard = Guard();
                    check(guard != null && (guard.hideFlags & HideFlags.HideAndDontSave) != 0, "Tier 10 shoulder guards are widened");
                    var grown = held.localScale;
                    hand.MyItem = chest.MyItem = inv.Empty;
                    for (var wait = Wait(); wait.MoveNext();) yield return null;
                    check(!Lit(), "the energy goes with the weapon");
                    check(Mathf.Abs(held.localScale.x * look.Value.Size - grown.x) < .001f, $"the model is back to its own size ({grown.x:0.000} to {held.localScale.x:0.000})");
                }
            }
            // Weapons of the normal world: a model of their own, the picture that goes with it, and the dungeon's light.
            int own = 0, vanilla = 0, missing = 0, same = 0;
            var models = new HashSet<string>();
            foreach (string place in LootScenes)
            {
                var pieces = AllLevelPieces(place).Where(piece => piece != null && (piece.WeaponDmg > 0 || piece.Shield)).ToArray();
                foreach (var piece in pieces)
                {
                    models.Add(piece.EquipmentToActivate);
                    if (piece.EquipmentToActivate == LevelTemplateOf(piece).EquipmentToActivate) { vanilla++; log($"  still the vanilla model: {piece.ItemName} as {piece.EquipmentToActivate}"); } else own++;
                    if (bodies.Count(part => part.name == piece.EquipmentToActivate) == 0) { missing++; log($"  no such model: {piece.EquipmentToActivate}"); }
                }
                same += pieces.Length - pieces.Select(piece => piece.EquipmentToActivate).Distinct().Count();
            }
            check(missing == 0 && vanilla <= own / 10, $"levelling weapons have models of their own: {own}, vanilla {vanilla}, missing {missing}; {models.Count} different models, {same} repeated within a dungeon");
            // Tiered weapons: the same check for every one a dungeon can drop at a tier, by model and colour.
            int tiered = 0, twins = 0, oneModel = 0, groupsSeen = 0;
            var tieredModels = new HashSet<string>();
            foreach (var table in Tables)
            for (int tier = 1; tier <= 10; tier++)
            {
                var seen = new Dictionary<int, List<(string Model, Color Color, string Name)>>();
                for (int family = 0; family < table.Families.Length; family++)
                foreach (int entry in Enumerable.Range(0, table.Families[family].Boss ? Bases.Length : 3).Concat(table.Families[family].Boss ? AttunedEntries(table, family, tier) : Array.Empty<int>()))
                {
                    int gear = BaseIndex(table, family, tier, entry), rank = IconRank(family, entry);
                    if (Category(gear) != 0 || TemplateFor(gear) == null) continue;
                    string model = HeldModelOf(table, tier, gear, TemplateFor(gear), rank).EquipmentToActivate, id = $"looks_{family}_{entry}";
                    SetHeldTint(id, table, tier, entry, rank);
                    if (!seen.TryGetValue(gear, out var list)) seen[gear] = list = new List<(string, Color, string)>();
                    list.Add((model, HeldTints[id].Color, $"{family}/{entry}"));
                    HeldTints.Remove(id);
                    tieredModels.Add(model);
                    tiered++;
                }
                foreach (var pair in seen)
                {
                    var list = pair.Value;
                    groupsSeen++;
                    if (list.Count > 2 && list.Select(one => one.Model).Distinct().Count() == 1) { oneModel++; log($"  one model only: {table.Name} T{tier} {Bases[pair.Key].Name}, {list.Count} as {list[0].Model}"); }
                    for (int a = 0; a < list.Count; a++)
                    for (int b = a + 1; b < list.Count; b++)
                    {
                        if (list[a].Model != list[b].Model || ((Vector4)(list[a].Color - list[b].Color)).magnitude > .1f) continue;
                        if (twins++ < 12) log($"  alike: {table.Name} T{tier} {Bases[pair.Key].Name} {list[a].Name} and {list[b].Name} as {list[a].Model}");
                    }
                }
            }
            var absent = tieredModels.Where(model => bodies.All(part => part.name != model)).ToArray();
            check(absent.Length == 0 && oneModel == 0 && twins <= tiered / 100, $"{tiered} tiered weapons in {groupsSeen} groups of one dungeon, tier and kind: {tieredModels.Count} models, {twins} pairs alike, {oneModel} groups with one model, missing: {string.Join(", ", absent)}");
            var shown = new HashSet<string>();
            var folder = System.IO.Directory.GetParent(Application.dataPath).FullName;
            var camera = Camera.main ?? Camera.allCameras.Where(one => one.enabled && !one.orthographic && one.targetTexture == null).OrderBy(one => (one.transform.position - player.transform.position).sqrMagnitude).FirstOrDefault();
            check(camera != null, "there is a camera to take pictures with");
            int shot = 0;
            foreach (string place in new[] { BonepitsScene, "Krakengard", "Rockshade", "Glowmere" })
            {
                var piece = AllLevelPieces(place).Where(item => item != null && item.WeaponDmg > 0 && !item.IsBow).OrderByDescending(item => item.RequiredSlot == Item.SlotType.Primary && SameKind(item, TemplateFor(TwoHandedBase))).First();
                hand.MyItem = piece; hand.Quantity = 1;
                for (var wait = Wait(); wait.MoveNext();) yield return null;
                var held = Held();
                var part = held == null ? null : held.GetComponentsInChildren<Renderer>().FirstOrDefault(one => one is MeshRenderer);
                var block = new MaterialPropertyBlock();
                if (part != null) part.GetPropertyBlock(block, 0);
                check(held != null && part != null && !block.isEmpty, $"{piece.ItemName} is held as {piece.EquipmentToActivate}, tinted: {part != null && !block.isEmpty} ({part?.sharedMaterial?.shader?.name})");
                shown.Add(piece.EquipmentToActivate);
                if (camera == null || held == null) continue;
                Picture($"level-{place}");
            }
            // Twelve tiered weapons of all kinds, and one of the open world.
            int[] kinds = { TwoHandedBase, TwoHandedBase, TwoHandedBase, 0, 0, DaggerBase, 3, 5, 5, 1, 2, ShieldBase };
            int[] tiers = { 2, 2, 2, 5, 5, 6, 7, 8, 8, 9, 10, 10 };
            var samples = new List<Item>();
            for (int i = 0; i < kinds.Length; i++)
            {
                var table = Tables[i * 5 % Tables.Length];
                var found = Enumerable.Range(0, table.Families.Length).Where(family => table.Families[family].Boss).SelectMany(family => Enumerable.Range(0, Bases.Length).Select(entry => (family, entry)))
                    .Where(at => BaseIndex(table, at.family, tiers[i], at.entry) == kinds[i]).Select(at => Drop(table, at.family, tiers[i], at.entry, false)).FirstOrDefault(item => item != null);
                if (found != null) samples.Add(found);
            }
            foreach (var piece in samples)
            {
                var slot = piece.Shield ? inv.EquipmentSlots.First(one => one != null && type(one) == Item.SlotType.Secondary) : hand;
                var before = (slot.MyItem, slot.Quantity);
                if (piece.Shield) hand.MyItem = inv.Empty;
                slot.MyItem = piece; slot.Quantity = 1;
                for (var wait = Wait(); wait.MoveNext();) yield return null;
                var held = parts.transform.root.GetComponentsInChildren<Transform>().FirstOrDefault(one => one.name == piece.EquipmentToActivate);
                check(held != null && TintOf(piece) != null, $"{piece.ItemName} is held as {piece.EquipmentToActivate}");
                if (held != null && camera != null) Picture("tiered", held);
                if (piece.Shield) (slot.MyItem, slot.Quantity) = before;
            }
            void Picture(string name, Transform held = null)
            {
                held = held ?? Held();
                var shapes = held.GetComponentsInChildren<Renderer>().Where(one => one is MeshRenderer || one is SkinnedMeshRenderer).ToArray();
                if (shapes.Length == 0) { log($"  nothing to see of {held.name}"); return; }
                var box = shapes[0].bounds;
                foreach (var one in shapes) box.Encapsulate(one.bounds);
                var eye = new GameObject("Weapon camera").AddComponent<Camera>();
                eye.CopyFrom(camera);
                eye.fieldOfView = 40f; eye.nearClipPlane = .05f; eye.rect = new Rect(0f, 0f, 1f, 1f);
                var side = player.transform.right * 1.4f + player.transform.forward * .5f + Vector3.up * .25f;
                eye.transform.position = box.center + side.normalized * Mathf.Max(1.2f, box.size.magnitude * 1.2f);
                eye.transform.LookAt(box.center);
                var lamp = eye.gameObject.AddComponent<UnityEngine.Light>();
                lamp.type = LightType.Point; lamp.range = 8f; lamp.intensity = 1.6f; lamp.color = Color.white;
                var film = new RenderTexture(720, 560, 24);
                eye.targetTexture = film;
                eye.Render();
                var old = RenderTexture.active;
                RenderTexture.active = film;
                var print = new Texture2D(720, 560, TextureFormat.RGB24, false);
                print.ReadPixels(new Rect(0, 0, 720, 560), 0, 0); print.Apply();
                RenderTexture.active = old;
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, $"ascendant-weapon-{++shot:00}-{name}.png"), print.EncodeToPNG());
                log($"  picture {shot}: {held.name}, {held.root.name}");
                eye.targetTexture = null; film.Release();
                UnityEngine.Object.Destroy(eye.gameObject); UnityEngine.Object.Destroy(print);
            }
            check(shown.Count == 4, $"four dungeons, four weapons: {string.Join(", ", shown)}");
            hand.MyItem = samples[0]; hand.Quantity = 1;
            for (var wait = Wait(); wait.MoveNext();) yield return null;
            var last = Held();
            hand.MyItem = inv.Empty;
            for (var wait = Wait(); wait.MoveNext();) yield return null;
            check(last != null && last.GetComponentsInChildren<MeshRenderer>(true).All(one => { var block = new MaterialPropertyBlock(); one.GetPropertyBlock(block, 0); return block.isEmpty; }), "the tint goes with the weapon");
            (hand.MyItem, hand.Quantity, chest.MyItem, chest.Quantity) = was;
            for (var wait = Wait(); wait.MoveNext();) yield return null;
            bool Child(Transform at, string name) => at != null && at.Cast<Transform>().Any(child => child.name == name);
        }
    }
}
