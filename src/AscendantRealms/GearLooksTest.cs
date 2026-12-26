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

            foreach (string model in Chainblades.Concat(new[] { "Staff", "Pathfinder's Staff", "Stirrer", "LampStaff", "FlamingStaff", "GhostStaff" }))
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
                // The new weapon, then the vanilla one it used to look like.
                foreach (bool before in new[] { false, true })
                {
                    if (before) { hand.MyItem = LevelTemplateOf(piece); for (var wait = Wait(); wait.MoveNext();) yield return null; held = Held(); if (held == null) continue; }
                    var shapes = held.GetComponentsInChildren<Renderer>().Where(one => one is MeshRenderer).ToArray();
                    if (shapes.Length == 0) continue;
                    var box = shapes[0].bounds;
                    foreach (var one in shapes) box.Encapsulate(one.bounds);
                    var eye = new GameObject("Weapon camera").AddComponent<Camera>();
                    eye.CopyFrom(camera);
                    eye.fieldOfView = 40f; eye.nearClipPlane = .05f; eye.rect = new Rect(0f, 0f, 1f, 1f);
                    var side = player.transform.right * 1.4f + player.transform.forward * .5f + Vector3.up * .25f;
                    eye.transform.position = box.center + side.normalized * Mathf.Max(1.3f, box.size.magnitude * 1.35f);
                    eye.transform.LookAt(box.center);
                    var lamp = eye.gameObject.AddComponent<UnityEngine.Light>();
                    lamp.type = LightType.Point; lamp.range = 8f; lamp.intensity = 1.6f; lamp.color = Color.white;
                    var film = new RenderTexture(900, 700, 24);
                    eye.targetTexture = film;
                    eye.Render();
                    var last0 = RenderTexture.active;
                    RenderTexture.active = film;
                    var print = new Texture2D(900, 700, TextureFormat.RGB24, false);
                    print.ReadPixels(new Rect(0, 0, 900, 700), 0, 0); print.Apply();
                    RenderTexture.active = last0;
                    string file = System.IO.Path.Combine(folder, $"ascendant-weapon-{++shot}-{(before ? "vanilla" : "new")}.png");
                    System.IO.File.WriteAllBytes(file, print.EncodeToPNG());
                    log($"  picture {shot}: {hand.MyItem.ItemName} as {hand.MyItem.EquipmentToActivate}");
                    eye.targetTexture = null; film.Release();
                    UnityEngine.Object.Destroy(eye.gameObject); UnityEngine.Object.Destroy(print);
                }
            }
            check(shown.Count == 4, $"four dungeons, four weapons: {string.Join(", ", shown)}");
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
