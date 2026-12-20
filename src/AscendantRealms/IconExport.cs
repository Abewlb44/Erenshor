using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace AscendantRealms
{
    // Art tool: when the game folder holds "AscendantRealms-export-icons.txt", saves every vanilla spell, skill and
    // item icon as a PNG into "AscendantRealms-icons" (a few per frame), then deletes the request file.
    // Used to build mod icons from the game's own art. Does nothing for anyone without the request file.
    internal static class IconExport
    {
        private const string RequestName = "AscendantRealms-export-icons.txt", FolderName = "AscendantRealms-icons";
        private static Queue<(string Name, Sprite Icon)> pending;
        private static StringBuilder index;
        private static string folder, request;
        private static bool checkedRequest;

        internal static void Tick()
        {
            if (!checkedRequest)
            {
                if (GameData.SpellDatabase?.SpellDatabase == null || GameData.ItemDB?.ItemDB == null || GameData.ItemDB.ItemDB.Length == 0) return;
                checkedRequest = true;
                string root = Path.GetDirectoryName(Application.dataPath) ?? "";
                request = Path.Combine(root, RequestName);
                if (!File.Exists(request)) return;
                folder = Path.Combine(root, FolderName);
                Directory.CreateDirectory(folder);
                pending = new Queue<(string, Sprite)>();
                index = new StringBuilder();
                var seen = new HashSet<Sprite>();
                void Add(string name, Sprite icon) { if (icon != null && seen.Add(icon)) pending.Enqueue((name, icon)); }
                foreach (var spell in GameData.SpellDatabase.SpellDatabase.Where(spell => spell))
                    Add($"spell_{spell.Id}|{spell.SpellName}", spell.SpellIcon);
                foreach (var skill in GameData.SkillDatabase?.SkillDatabase ?? Array.Empty<Skill>())
                    if (skill) Add($"skill_{skill.Id}|{skill.SkillName}", skill.SkillIcon);
                foreach (var item in GameData.ItemDB.ItemDB.Where(item => item))
                    Add($"item_{item.Id}|{item.ItemName}", item.ItemIcon);
                Debug.Log($"[AscendantRealms] Exporting {pending.Count} vanilla icons to {folder}.");
            }
            if (pending == null) return;
            for (int i = 0; i < 25 && pending.Count > 0; i++)
            {
                var (name, icon) = pending.Dequeue();
                string file = Safe(name.Split('|')[0]) + ".png";
                try
                {
                    File.WriteAllBytes(Path.Combine(folder, file), Capture(icon));
                    index.Append(file).Append('|').Append(name.Split('|')[1]).Append('\n');
                }
                catch (Exception ex) { Debug.LogWarning($"[AscendantRealms] Icon export skipped {name}: {ex.Message}"); }
            }
            if (pending.Count > 0) return;
            File.WriteAllText(Path.Combine(folder, "index.txt"), index.ToString(), new UTF8Encoding(false));
            try { File.Delete(request); } catch (IOException) { }
            Debug.Log("[AscendantRealms] Vanilla icon export finished.");
            UpdateSocialLog.LogAdd("Ascendant Realms: icon export finished.", "yellow");
            pending = null;
        }

        private static string Safe(string name) => new string(name.Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_').ToArray());

        // Icons are not readable textures, so draw the sprite's part of its texture into a render target and read that.
        private static byte[] Capture(Sprite icon)
        {
            var texture = icon.texture;
            var rect = icon.textureRect;
            var target = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var previous = RenderTexture.active;
            Texture2D copy = null;
            try
            {
                Graphics.Blit(texture, target);
                RenderTexture.active = target;
                copy = new Texture2D(Mathf.RoundToInt(rect.width), Mathf.RoundToInt(rect.height), TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(rect.x, rect.y, rect.width, rect.height), 0, 0);
                copy.Apply();
                return ImageConversion.EncodeToPNG(copy);
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                if (copy != null) UnityEngine.Object.Destroy(copy);
            }
        }
    }
}
