using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

public partial class AscendantRealmsPlugin
{
    private readonly Dictionary<Graphic, bool> nativeDamageReadouts = new Dictionary<Graphic, bool>();
    private static readonly FieldInfo PlayerDpsReadout = AccessTools.Field(typeof(PlayerCombat), "DPS");
    private static readonly FieldInfo TargetDpsReadout = AccessTools.Field(typeof(PlayerControl), "TarDPS");
    private static readonly FieldInfo TargetDpsLines = AccessTools.Field(typeof(ShowTargetEffects), "DPSLines");
    private GameObject nativeDpsPanel;
    private bool nativeDpsPanelWasActive;

    private void LateUpdate()
    {
        AscendantRealms.TierWorlds.Shine();
        if (fusion == null || !AscendantRealms.FusionTestSession.IsActive(GameData.PlayerStats))
        {
            RestoreVanillaMeter();
            return;
        }
        if (nativeDpsPanel == null && GameData.PlayerCombat != null
            && PlayerDpsReadout?.GetValue(GameData.PlayerCombat) is Graphic nativeNumber)
        {
            for (var parent = nativeNumber.transform.parent; parent != null; parent = parent.parent)
            {
                if (parent.name != "DPSMeters") continue;
                nativeDpsPanel = parent.gameObject;
                nativeDpsPanelWasActive = nativeDpsPanel.activeSelf;
                break;
            }
        }
        if (nativeDpsPanel != null && nativeDpsPanel.activeSelf) nativeDpsPanel.SetActive(false);
        if (nativeDpsPanel == null) HideVanillaReadout(PlayerDpsReadout, GameData.PlayerCombat);
        HideVanillaReadout(TargetDpsReadout, GameData.PlayerControl);
        HideVanillaReadout(TargetDpsLines, GameData.NPCEffects);
    }

    private void HideVanillaReadout(FieldInfo field, Component owner)
    {
        if (owner == null || field == null) return;
        HideVanillaReadoutObject(field.GetValue(owner));
    }

    private void HideVanillaReadoutObject(object readout)
    {
        if (readout is Graphic graphic) HideVanillaGraphic(graphic);
        else if (readout is GameObject group && group != null)
            foreach (var child in group.GetComponentsInChildren<Graphic>(true)) HideVanillaGraphic(child);
        else if (readout is IList lines)
            foreach (var line in lines) HideVanillaReadoutObject(line);
    }

    private void HideVanillaGraphic(Graphic graphic)
    {
        if (graphic == null) return;
        if (!nativeDamageReadouts.ContainsKey(graphic)) nativeDamageReadouts.Add(graphic, graphic.enabled);
        if (graphic.enabled) graphic.enabled = false;
    }

    private void RestoreVanillaMeter()
    {
        if (nativeDpsPanel != null && nativeDpsPanelWasActive) nativeDpsPanel.SetActive(true);
        nativeDpsPanel = null;
        foreach (var saved in nativeDamageReadouts)
            if (saved.Key != null) saved.Key.enabled = saved.Value;
        nativeDamageReadouts.Clear();
    }

#if PALADIN_FIXTURE
    internal static bool VerifyVanillaReadoutFixture(out string detail)
    {
        var view = activeAtlas;
        view?.LateUpdate();
        var readout = GameData.PlayerCombat == null ? null : PlayerDpsReadout?.GetValue(GameData.PlayerCombat) as Graphic;
        var panel = view?.nativeDpsPanel;
        if (panel == null && readout != null)
            for (var parent = readout.transform.parent; parent != null; parent = parent.parent)
                if (parent.name == "DPSMeters") { panel = parent.gameObject; break; }
        var rows = panel != null ? panel.GetComponentsInChildren<TMPro.TMP_Text>(true) : System.Array.Empty<TMPro.TMP_Text>();
        string[] labels = { "Player DPS:", "Target DPS:", "Max Hit:", "Avg Hit:", "Min Hit:" };
        int hidden = 0;
        foreach (var label in labels)
            if (System.Array.Exists(rows, row => row.text.Trim() == label && !row.gameObject.activeInHierarchy)) hidden++;
        detail = $"{hidden}/{labels.Length} vanilla HUD labels hidden in {panel?.name}";
        return hidden == labels.Length && readout != null && !readout.gameObject.activeInHierarchy;
    }
#endif
}
