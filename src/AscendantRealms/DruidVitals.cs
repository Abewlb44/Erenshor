using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private readonly Vector3[] hudCorners = new Vector3[4];
        private LiveStatUpdate druidVitals;
        private LiveStatUpdate wardHudOwner;
        private Image wardHudTrack;
        private Image wardHudFill;
        private readonly Dictionary<RectTransform, Vector3> wardHudOffsets = new Dictionary<RectTransform, Vector3>();
        private GUIStyle druidTimer;
        private GUIStyle druidTooltip;
        private static Texture2D sunConvictionOrb, moonConvictionOrb;
        private static GUIStyle convictionLabel;

        private const float WardHudHeight = 6f;
        private const float WardHudGap = 1f;

        private void BindDruidVitals()
        {
            var tick = AccessTools.DeclaredMethod(typeof(LiveStatUpdate), "FixedUpdate", Type.EmptyTypes);
            if (tick != null) harmony.Patch(tick, postfix: PatchMethod(nameof(FindDruidVitals)));
        }

        private static void FindDruidVitals(LiveStatUpdate __instance)
        {
            if (active != null && __instance.PlayerStats != null && __instance.PlayerStats == GameData.PlayerStats)
                active.druidVitals = __instance;
        }

        private void UpdateWardHud(Stats player)
        {
            long points = FusionTestSession.IsActive(player) ? VisibleWardHitPoints(player.Myself) : 0;
            if (!ReferenceEquals(wardHudOwner, null) && !ReferenceEquals(wardHudOwner, druidVitals)) ClearWardHud();
            if (points == 0 || druidVitals == null || !druidVitals.isActiveAndEnabled || druidVitals.PlayerStats != player
                || druidVitals.Healthbar == null)
            {
                RestoreWardHudRows();
                if (wardHudTrack != null) wardHudTrack.gameObject.SetActive(false);
                return;
            }

            var health = druidVitals.Healthbar.rectTransform;
            if (wardHudTrack == null)
            {
                wardHudOwner = druidVitals;
                wardHudTrack = WardHudImage("Atlas Overshield", health.parent, new Color(.07f, .09f, .12f));
                wardHudFill = WardHudImage("Shield remaining", wardHudTrack.transform, new Color(.72f, .80f, .90f));
                wardHudTrack.rectTransform.sizeDelta = new Vector2(175f, WardHudHeight);
                wardHudFill.rectTransform.anchoredPosition = new Vector2(1f, 1f);
            }
            wardHudTrack.gameObject.SetActive(true);
            health.GetWorldCorners(hudCorners);
            var bottomLeft = health.parent.InverseTransformPoint(hudCorners[0]);
            wardHudTrack.rectTransform.localPosition = bottomLeft - Vector3.up * (WardHudGap + WardHudHeight);
            float fraction = Mathf.Clamp01(points / (float)Mathf.Max(1, player.CurrentMaxHP));
            wardHudFill.rectTransform.sizeDelta = new Vector2(Mathf.Max(1f, 173f * fraction), WardHudHeight - 2f);

            if (wardHudOffsets.Count > 0) return;
            var rows = new HashSet<RectTransform>();
            var manaRow = druidVitals.Manabar != null ? druidVitals.Manabar.transform.parent as RectTransform : null;
            float roomBelowHealth = 0f;
            if (manaRow != null)
            {
                rows.Add(manaRow);
                manaRow.GetWorldCorners(hudCorners);
                float manaTop = health.InverseTransformPoint(hudCorners[1]).y;
                druidVitals.Manabar.rectTransform.GetWorldCorners(hudCorners);
                manaTop = Mathf.Max(manaTop, health.InverseTransformPoint(hudCorners[1]).y);
                roomBelowHealth = health.rect.yMin - manaTop;
            }
            if (druidVitals.XPBar != null) rows.Add(druidVitals.XPBar.transform.parent as RectTransform);
            if (druidVitals.Staminabar != null) rows.Add(druidVitals.Staminabar.transform.parent as RectTransform);
            if (druidVitals.Stamina != null) rows.Add(druidVitals.Stamina.rectTransform);
            if (player.StatusIcons != null)
                foreach (var icon in player.StatusIcons)
                    if (icon != null && icon.Icon != null)
                        rows.Add(icon.transform as RectTransform ?? icon.Icon.rectTransform);
            rows.RemoveWhere(row => row == null || health.IsChildOf(row));
            float displacement = Mathf.Max(0f, WardHudHeight + 2f * WardHudGap - roomBelowHealth);
            if (displacement == 0f) return;
            var shift = health.TransformVector(Vector3.down * displacement);
            foreach (var row in rows.Where(row => !rows.Any(other => other != row && row.IsChildOf(other))))
            {
                var localShift = row.parent.InverseTransformVector(shift);
                row.localPosition += localShift;
                wardHudOffsets.Add(row, localShift);
            }
        }

        private static Image WardHudImage(string name, Transform parent, Color color)
        {
            var image = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            image.transform.SetParent(parent, false);
            image.raycastTarget = false;
            image.color = color;
            var rect = image.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
            return image;
        }

        private void RestoreWardHudRows()
        {
            foreach (var entry in wardHudOffsets)
                if (entry.Key != null) entry.Key.localPosition -= entry.Value;
            wardHudOffsets.Clear();
        }

        private void ClearWardHud()
        {
            RestoreWardHudRows();
            if (wardHudTrack != null)
            {
                wardHudTrack.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(wardHudTrack.gameObject);
            }
            wardHudTrack = wardHudFill = null;
            wardHudOwner = null;
        }

        internal void DrawDruidVitals()
        {
            var player = GameData.PlayerStats;
            if (Event.current.type != EventType.Repaint || druidVitals == null || !druidVitals.isActiveAndEnabled
                || druidVitals.Healthbar == null || druidVitals.XPBar == null || druidVitals.PlayerStats != player
                || player == null || player.Myself == null || !player.Myself.Alive || GameData.InCharSelect) return;
            bool fortressed = FortressGuardFor(player.Myself, player.Myself) > 0;
            int stonebreakBonus = StonebreakPhysicalBonus(player);
            bool covered = mountainCover.Ally == player.Myself && mountainCover.Ends > Time.time;
            bool eclipsed = InEclipse(player.Myself);
            bool sentinelReady = SentinelCoverReady(player.Myself);
            var pet = SelectedCompanion(player.Myself, GameData.PlayerControl?.CurrentTarget);
            bool alphaActive = HasAlpha(pet);
            bool bondHealing = pet != null && pet == bondRecovery.Pet && bondRecovery.End > Time.time;
            bool hasArmor = rankArmor.TryGetValue(player, out var armor) && armor.End > Time.time && armor.DefenseKey != null;
            bool wardVisible = wardHudTrack != null && wardHudTrack.isActiveAndEnabled;
            bool sealActive = PaladinSealActive(player.Myself);
            bool holyGuardActive = holyGuard.Target != null && holyGuard.Until > Time.time && holyGuard.Charges > 0;
            bool absolutionActive = absolutionGrace.Target == player.Myself && absolutionGrace.Until > Time.time;
            bool showConviction = PaladinPrototypeActive;
            bool showSouls = ReaverActive;
            var ascensionRows = WorldrootGameplay.IsDruid(player) && FusionTestSession.IsActive(player)
                ? AscensionResources.Where(ResourceUnlocked).ToArray() : Array.Empty<AscensionResource>();
            if (boons.Count == 0 && barriers.Count == 0 && !wardVisible && !fortressed && !covered && !eclipsed && !sentinelReady
                && !alphaActive && !bondHealing && !hasArmor && stonebreakBonus == 0 && !sealActive
                && !showConviction && !showSouls && ascensionRows.Length == 0 && !holyGuardActive && !absolutionActive) return;

            var health = druidVitals.Healthbar.rectTransform;
            var canvas = druidVitals.Healthbar.canvas;
            if (canvas == null) return;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Rect hp = HudRect(health, camera, fullHealthWidth: true);
            float scale = hp.width / 175f;
            if (scale <= 0f || hp.height <= 0f) return;
            string tooltip = null;
            Vector2 mouse = Event.current.mousePosition;
            bool hasShield = barriers.TryGetValue(player.Myself, out var shield) && shield.Amount > 0 && shield.Expires > Time.time;
            if (wardVisible && HudRect(wardHudTrack.rectTransform, camera).Contains(mouse))
            {
                tooltip = $"Overshield · {VisibleWardHitPoints(player.Myself)} HP";
                if (hasShield)
                {
                    string label = shield.ShellRank >= 0 ? "\nAncient Shell" : player.SpellShield > 0 ? "\nAtlas ward" : "";
                    tooltip += $"{label} · {Mathf.CeilToInt(shield.Expires - Time.time)}s"
                        + (shield.ShellRank >= 0 ? "\nShatters when depleted or expired." : "");
                }
            }

            float y = HudRect(druidVitals.XPBar.rectTransform, camera).yMax + 3f * scale;
            if (HoverText.Over(new Rect(hp.x, y, hp.width + 30f * scale, 60f * scale))) return;
            float size = 23f * scale;
            var openSlots = new List<Rect>();
            bool nativeRowFound = false;
            if (player.StatusIcons != null)
            {
                foreach (var icon in player.StatusIcons)
                {
                    if (icon == null || icon.Icon == null) continue;
                    var iconRect = HudRect(icon.Icon.rectTransform, camera);
                    if (iconRect.xMax >= hp.xMin && iconRect.x <= hp.xMax + 30f * scale
                        && Mathf.Abs(iconRect.y - y) < 18f * scale && iconRect.width > 4f * scale)
                    {
                        if (!nativeRowFound)
                        {
                            y = iconRect.y;
                            size = iconRect.width;
                            nativeRowFound = true;
                        }
                        if (icon.Duration <= 0 || !icon.Icon.isActiveAndEnabled || icon.Icon.sprite == null)
                            openSlots.Add(iconRect);
                    }
                }
                openSlots = openSlots.Distinct().OrderBy(rect => rect.x).ToList();
            }

            float x = hp.x;
            float overflowY = nativeRowFound ? y + size + 4f * scale : y;
            float statusBottom = nativeRowFound ? y + size : y;
            int drawn = 0;
            void DrawStatus(int branch, int node, float end, float duration, string description) =>
                DrawStatusSprite(KeystoneSpell(branch, node).SpellIcon, end, duration, description);
            void DrawStatusSprite(Sprite sprite, float end, float duration, string description, int stacks = 0)
            {
                var rect = drawn < openSlots.Count ? openSlots[drawn] : new Rect(x, overflowY, size, size);
                statusBottom = Mathf.Max(statusBottom, rect.yMax);
                AtlasBoardSkin.Fill(rect, new Color(.10f, .12f, .15f, .94f));
                if (sprite != null)
                {
                    Rect tex = sprite.rect;
                    GUI.DrawTextureWithTexCoords(rect, sprite.texture, new Rect(tex.x / sprite.texture.width,
                        tex.y / sprite.texture.height, tex.width / sprite.texture.width, tex.height / sprite.texture.height));
                }
                float remaining = end - Time.time;
                float progress = StatusProgress(remaining, duration);
                AtlasBoardSkin.Fill(new Rect(rect.x, rect.yMax - 3f * scale, rect.width, 3f * scale), new Color(.04f, .06f, .07f, .9f));
                AtlasBoardSkin.Fill(new Rect(rect.x, rect.yMax - 2f * scale, rect.width * progress, 2f * scale), new Color(.85f, .86f, .67f));
                if (druidTimer == null)
                    druidTimer = new GUIStyle(GUI.skin.label)
                        { alignment = TextAnchor.LowerRight, fontStyle = FontStyle.Bold, richText = true };
                druidTimer.fontSize = Mathf.Max(8, Mathf.RoundToInt(11f * scale));
                var timer = new Rect(rect.x, rect.y, rect.width - 2f * scale, rect.height - 2f * scale);
                string counter = (stacks > 0 ? stacks : Mathf.CeilToInt(remaining)).ToString();
                GUI.Label(new Rect(timer.x + 1, timer.y + 1, timer.width, timer.height), $"<color=black>{counter}</color>",
                    druidTimer);
                GUI.Label(timer, counter, druidTimer);
                if (rect.Contains(mouse)) tooltip = $"{description} · {Mathf.CeilToInt(remaining)}s";
                drawn++;
                if (drawn <= openSlots.Count) return;
                x += size + 4f * scale;
                if ((drawn - openSlots.Count) % 6 == 0) { x = hp.x; overflowY += size + 4f * scale; }
            }
            void DrawWardOrArmor(string key, float end, float duration, string description)
            {
                if (key == null) return;
                if (DecodePaladin(key, "paladin_", out var art))
                {
                    DrawStatusSprite(PaladinSpell(art).SpellIcon, end, duration, $"{PaladinArtName(art)} · {description}");
                    return;
                }
                var match = AllKeystones().FirstOrDefault(candidate => AbilityKey(candidate.Branch, candidate.Node) == key);
                if (match.Node < 18 || (fortressed && IsLivingFortress(match.Branch, match.Node))
                    || (covered && IsMountainHeart(match.Branch, match.Node)) || (eclipsed && IsTotalEclipse(match.Branch, match.Node))
                    || (IsVeil(match.Branch, match.Node) && HasBoon(player.Myself, Boon.Veil))) return;
                DrawStatus(match.Branch, match.Node, end, duration,
                    $"{GrandAtlas.Name(match.Branch, match.Node)} · {description}"
                    + (key == BloodPactKey ? " · Remaining ward HP fuels a burst on expiry" : ""));
            }
            if (hasShield)
            {
                bool sameArmor = hasArmor && armor.DefenseKey == shield.DefenseKey;
                if (shield.ShellRank >= 0)
                {
                    string armorText = sameArmor ? $"\n+{armor.Flat} AC · {Mathf.CeilToInt(armor.End - Time.time)}s" : "";
                    DrawStatus(6, 19, shield.Expires, shield.Duration,
                        $"Ancient Shell · {shield.Amount} HP overshield{armorText}\nShatters when depleted or expired.");
                }
                else
                {
                    bool armorLastsLonger = sameArmor && armor.End > shield.Expires;
                    DrawWardOrArmor(shield.DefenseKey, armorLastsLonger ? armor.End : shield.Expires,
                        armorLastsLonger ? armor.Duration : shield.Duration,
                        $"{shield.Amount} HP overshield" + (sameArmor ? $" · +{armor.Flat} AC" : ""));
                }
            }
            if (hasArmor && (!hasShield || armor.DefenseKey != shield.DefenseKey))
                DrawWardOrArmor(armor.DefenseKey, armor.End, armor.Duration, $"+{armor.Flat} AC");
            if (sealActive)
                DrawStatusSprite(PaladinSpell(paladinSeal.Art).SpellIcon, paladinSeal.Expires, PaladinSealDuration(paladinSeal.Rank),
                    $"{PaladinArtName(paladinSeal.Art)} · Releases on Judgment");
            if (holyGuardActive)
            {
                var art = holyGuard.Art;
                DrawStatusSprite(PaladinSpell(art).SpellIcon, holyGuard.Until, ExtendBuff(holyGuard.Rank >= 4 ? 9f : 6f),
                    $"{PaladinArtName(art)} · {holyGuard.Target.MyStats.MyName}", holyGuard.Charges);
            }
            if (absolutionActive)
                DrawStatusSprite(PaladinSpell(PaladinArt.RestoringVow).SpellIcon, absolutionGrace.Until, ExtendBuff(8f),
                    $"Absolution · +{absolutionGrace.Percent}% healing received");
            if (HallowedEdgeActive(player.Myself))
            {
                int edgeTier = PaladinTier(hallowedEdge.Rank);
                DrawStatusSprite(PaladinSpell(HallowedEdgeArt).SpellIcon, hallowedEdge.Expires, EdgeDuration(edgeTier),
                    $"{PaladinArtName(HallowedEdgeArt)} · Weapon hits release a Holy shock every {EdgeInterval(edgeTier):0.#}s");
            }
            if (EclipseParryActive(player.Myself))
                DrawStatusSprite(PaladinSpell(EclipseParryArt).SpellIcon, eclipseParry.Until, EclipseParrySeconds,
                    $"{PaladinArtName(EclipseParryArt)} · Parries {ParryBlockPercent(PaladinTier(eclipseParry.Rank))}% of a melee hit and counters",
                    eclipseParry.Charges);
            foreach (var aura in paladinAuras)
                if (aura.Value.Until > Time.time && OwnPaladinArt(aura.Key))
                    DrawStatusSprite(PaladinSpell(aura.Key).SpellIcon, aura.Value.Until, AuraDuration(aura.Key, PaladinTier(aura.Value.Rank)),
                        $"{PaladinArtName(aura.Key)} · Group aura within {AuraRadius(aura.Key):0}m · {AuraStatSummary(aura.Key, PaladinTier(aura.Value.Rank))}"
                        + (InAura(aura.Key, player.Myself, player.Myself) ? "" : " · You are outside its area"));
            if (EclipseReady)
                DrawStatusSprite(PaladinSpell(PaladinArt.EclipseFocus).SpellIcon, conviction.Expires, ConvictionLifetime,
                    "Eclipse · Your next Finisher costs no mana and adds a Holy burst");
            foreach (var effect in boons)
            {
                if (effect.Value.End <= Time.time || (effect.Key.Target != player.Myself
                    && (effect.Key.Target != pet || effect.Key.Kind is not (Boon.Primal or Boon.SpiritReturn or Boon.Veil)))) continue;
                var icon = BoonIcon(effect.Key.Kind);
                var description = BoonText(effect.Key.Kind, effect.Value.Potency);
                DrawStatus(icon.Branch, icon.Node, effect.Value.End, effect.Value.Length, description);
            }
            if (alphaActive)
                DrawStatus(2, 18, alphaStrike.End, AlphaDuration,
                    $"Alpha Strike · +{AlphaDamageBonus(alphaStrike.Rank)}% companion damage and +{AlphaSpeed(alphaStrike.Rank)}% speed");
            bool bondWard = pet != null && pet == packBond.Pet;
            if (bondWard || bondHealing)
            {
                var bond = barriers.TryGetValue(pet, out var current) && bondWard && current.Expires > Time.time ? current : default;
                if (bond.Amount > 0 || bondHealing)
                {
                    float end = Mathf.Max(bond.Expires, bondHealing ? bondRecovery.End : 0f);
                    string description = "Pack Bond";
                    if (bond.Amount > 0) description += $"\n{bond.Amount} companion overshield";
                    if (bondHealing)
                    {
                        description += $"\nRestores {BondHealing(bondRecovery.Rank)}% maximum health over 8s";
                        if (BondRegen(bondRecovery.Rank) > 0)
                            description += $"\n+{BondRegen(bondRecovery.Rank)}% companion health and mana regeneration";
                    }
                    if (bond.Amount > 0 && packBond.Extension > 0)
                        description += $"\nYour next useful direct heal adds {packBond.Extension}s to the shield.";
                    float recoveryDuration = BondRegen(bondRecovery.Rank) > 0 ? ExtendBuff(BondRegenDuration) : BondRecoveryDuration;
                    DrawStatus(2, 19, end, bond.Expires >= end ? bond.Duration : recoveryDuration, description);
                }
            }
            if (fortressed)
                DrawStatus(6, 18, livingFortress.Ends, livingFortress.Duration,
                    $"Living Fortress\n+{livingFortress.Guard} guard · +{livingFortress.Dodge} dodge · +{livingFortress.Resist} all resistances");
            if (covered)
                DrawStatus(14, 18, mountainCover.Ends, mountainCover.Duration,
                    MountainImmune(player.Myself) ? "Mountain Heart\nImmune to damage."
                        : $"Mountain Heart\nBlocks {MountainBlock(mountainCover.Rank)}% on the next {mountainCover.Charges} direct physical hits.");
            if (stonebreakBonus > 0)
                DrawStatus(14, 19, stonebreakMomentum.End, ExtendBuff(StonebreakMomentumDuration),
                    $"Stonebreak Geyser\n+{stonebreakBonus}% physical damage.");
            if (sentinelReady)
                DrawStatus(18, 18, sentinelCover.End, SentinelWardDuration,
                    $"Briar Challenge\nYour sentinel can spend part of its ward on one heavy hit from {sentinelCover.Enemy.MyStats.MyName}.");
            if (eclipsed)
                DrawStatus(10, 18, eclipse.End, eclipse.Duration,
                    $"Total Eclipse\nAbsorbs {EclipseAbsorbPercent}% of each hostile direct hit.\nDamage toward counter: {eclipse.IncomingDamage:N0}/{eclipse.Threshold:N0}.");
            if (showConviction)
            {
                var (sun, moon) = ConvictionOrbs;
                float left = Mathf.Clamp(hp.x, 0f, Mathf.Max(0f, Screen.width - 144f * scale));
                float top = statusBottom + 3f * scale;
                if (top + 38f * scale > Screen.height) top = Mathf.Max(0f, hp.y - 41f * scale);
                if (DrawConvictionOrbs(left, top, scale, sun, 0, lunar: false).Contains(mouse))
                    tooltip = $"Sun orbs {sun}/{MaxConviction}\nYour next Finisher spends every orb. Each adds {OrbDamagePercent}% damage, and each Sun orb adds a Sunder stack: the enemy takes {SunderStackPercent}% more damage from you for {SunderSeconds:0}s.\n{EclipseOrbs} Sun and {EclipseOrbs} Moon make an Eclipse: no mana cost and a Holy burst.";
                if (DrawConvictionOrbs(left, top + 20f * scale, scale, moon, 0, lunar: true).Contains(mouse))
                    tooltip = $"Moon orbs {moon}/{MaxConviction}\nYour next Finisher spends every orb. Each adds {OrbDamagePercent}% damage, and each Moon orb restores {MoonHealPercent}% health and {MoonManaPercent}% mana.\n{EclipseOrbs} Sun and {EclipseOrbs} Moon make an Eclipse: no mana cost and a Holy burst.";
            }
            if (showSouls)
            {
                float left = Mathf.Clamp(hp.x, 0f, Mathf.Max(0f, Screen.width - 250f * scale));
                float top = statusBottom + 3f * scale;
                if (top + 38f * scale > Screen.height) top = Mathf.Max(0f, hp.y - 41f * scale);
                tooltip = DrawReaverResources(left, top, scale, mouse) ?? tooltip;
            }
            if (ascensionRows.Length > 0)
                tooltip = DrawAscensionResources(player, ascensionRows, hp, statusBottom, scale, mouse) ?? tooltip;
            if (tooltip == null) return;
            if (druidTooltip == null)
                druidTooltip = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleLeft, wordWrap = true, padding = new RectOffset(8, 8, 4, 4) };
            const float tooltipWidth = 272f;
            var content = new GUIContent(tooltip);
            GUI.Box(new Rect(Mathf.Clamp(mouse.x + 13, 0, Screen.width - tooltipWidth), mouse.y + 13,
                tooltipWidth, druidTooltip.CalcHeight(content, tooltipWidth)), content, druidTooltip);
        }

        private static Rect DrawConvictionOrbs(float x, float y, float scale, int stacks, int other, bool lunar)
        {
            if (!sunConvictionOrb) sunConvictionOrb = CreateConvictionIcon(lunar: false);
            if (!moonConvictionOrb) moonConvictionOrb = CreateConvictionIcon(lunar: true);
            convictionLabel ??= new GUIStyle(GUI.skin.label)
                { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            convictionLabel.fontSize = Mathf.Max(8, Mathf.RoundToInt(11f * scale));
            convictionLabel.normal.textColor = lunar ? new Color(.71f, .86f, 1f) : new Color(1f, .81f, .42f);
            float labelWidth = 39f * scale, diameter = 18f * scale, step = 20f * scale;
            var bounds = new Rect(x, y, labelWidth + step * (MaxConviction - 1) + diameter + 5f * scale, diameter);
            var old = GUI.color;
            AtlasBoardSkin.Fill(bounds, new Color(.055f, .065f, .095f, .90f));
            GUI.color = Color.white;
            GUI.Label(new Rect(x + 4f * scale, y, labelWidth, diameter), lunar ? "Moon" : "Sun", convictionLabel);
            for (int i = 0; i < MaxConviction; i++)
            {
                GUI.color = i < stacks ? Color.white : i >= MaxConviction - other
                    ? new Color(.47f, .48f, .54f, .23f) : new Color(.53f, .54f, .59f, .70f);
                GUI.DrawTexture(new Rect(x + labelWidth + i * step, y, diameter, diameter),
                    lunar ? moonConvictionOrb : sunConvictionOrb);
            }
            GUI.color = old;
            return bounds;
        }

        private static Texture2D CreateConvictionIcon(bool lunar)
        {
            const int size = 48;
            var icon = new Texture2D(size, size, TextureFormat.RGBA32, false)
                { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color[size * size];
            var edge = lunar ? new Color(.36f, .64f, .91f) : new Color(.91f, .57f, .20f);
            var shadow = lunar ? new Color(.065f, .12f, .27f) : new Color(.31f, .095f, .04f);
            var light = lunar ? new Color(.81f, .94f, 1f) : new Color(1f, .84f, .38f);
            float Mask(float distance) => Mathf.Clamp01(.5f + distance * size);
            for (int row = 0; row < size; row++)
            for (int col = 0; col < size; col++)
            {
                var p = new Vector2((col + .5f) / size - .5f, (row + .5f) / size - .5f);
                float radius = p.magnitude;
                float glint = Mathf.Clamp01(.57f + p.y) * .75f;
                Color rim = Color.Lerp(edge * .68f, edge, glint);
                Color inside = Color.Lerp(shadow, edge, Mathf.Clamp01(.32f - radius * .7f + p.y * .24f));
                Color color = Color.Lerp(rim, inside, Mask(.416f - radius));
                float symbol;
                if (lunar)
                {
                    float disc = .291f - (p + new Vector2(.044f, .02f)).magnitude;
                    float bite = (p - new Vector2(.078f, .075f)).magnitude - .235f;
                    symbol = Mask(Mathf.Min(disc, bite));
                }
                else
                {
                    float ray = Mathf.Pow(Mathf.Max(0f, Mathf.Cos(Mathf.Atan2(p.y, p.x) * 8f)), 2.4f);
                    symbol = Mask(Mathf.Max(.194f - radius, Mathf.Min(radius - .222f, .225f + .127f * ray - radius)));
                }
                color = Color.Lerp(color, Color.Lerp(edge, light, Mathf.Clamp01(.76f + p.y)), symbol);
                color.a = Mask(.475f - radius);
                pixels[row * size + col] = color;
            }
            icon.SetPixels(pixels);
            icon.Apply(false, true);
            return icon;
        }

        private static void DisposeConvictionIcons()
        {
            if (sunConvictionOrb) UnityEngine.Object.Destroy(sunConvictionOrb);
            if (moonConvictionOrb) UnityEngine.Object.Destroy(moonConvictionOrb);
            sunConvictionOrb = moonConvictionOrb = null;
            convictionLabel = null;
        }

        private static float StatusProgress(float remaining, float duration) =>
            duration > 0f ? Mathf.Clamp01(remaining / duration) : 0f;

        private Rect HudRect(RectTransform transform, Camera camera, bool fullHealthWidth = false)
        {
            transform.GetWorldCorners(hudCorners);
            Vector2 bottom = RectTransformUtility.WorldToScreenPoint(camera, hudCorners[0]);
            Vector2 top = RectTransformUtility.WorldToScreenPoint(camera, hudCorners[1]);
            var far = fullHealthWidth
                ? RectTransformUtility.WorldToScreenPoint(camera, hudCorners[0] + transform.TransformVector(Vector3.right * 175f))
                : RectTransformUtility.WorldToScreenPoint(camera, hudCorners[3]);
            return Rect.MinMaxRect(bottom.x, Screen.height - top.y, far.x, Screen.height - bottom.y);
        }

        private static (int Branch, int Node) BoonIcon(Boon kind)
        {
            switch (kind)
            {
                case Boon.Veil: return (7, 18);
                case Boon.SpiritReturn: return (7, 19);
                case Boon.Starlight: return (8, 19);
                case Boon.Barkskin: return (6, 19);
                case Boon.Primal: return (9, 18);
                case Boon.Blood: return (13, 19);
                case Boon.RebirthRecovery: return (RebirthBranch, RebirthNode);
                case Boon.TwinTether: return (17, 18);
                case Boon.Sun: return (5, 19);
                case Boon.Lucid: return (15, 19);
                case Boon.Cosmic:
                case Boon.CosmicPartner: return (19, 19);
                default: return (4, 18);
            }
        }

        private string BoonText(Boon kind, int potency)
        {
            switch (kind)
            {
                case Boon.Starlight: return $"Starlight Arrow\nYour next damaging native Arcane spell refunds up to {StarlightRefundCap(starlightRefundRank)} mana.";
                case Boon.Veil: return $"Beyond the Veil\n+{veilSpeed}% movement speed, +{veilGuard} guard, and +{veilDodge} dodge."
                    + (potency > 0 ? $"\n+{potency} Armor Class." : "")
                    + (veilPhaseReady ? "\nOne heavy hit can be phased out. Spirit Return strengthens this protection." : "\nHeavy-hit protection spent.");
                case Boon.SpiritReturn: return $"Spirit Return\n+{potency} magic and elemental resistance.";
                case Boon.Barkskin: return $"Barkskin\n+{StrengthenBuff(10)} points of damage reduction. Diminishing returns above {AtlasPassives.SoftLimit(AtlasStat.Guard).Start:0}%.";
                case Boon.Primal: return PrimalAvatarHint();
                case Boon.TwinTether: return TwinVenomHint();
                case Boon.Blood: return BloodPactHint();
                case Boon.RebirthRecovery: return "Rebirth · Critical rescue healing";
                case Boon.Sun: return "Flame Crown · One flare on your next eligible fire spell";
                case Boon.Lucid: return $"Lucid Mind · +{LucidDamageBonus}% damage"
                    + (lucidMind.EchoReady ? "\nOffensive cast haste and one Arcane Echo on a landed spell hit." : "");
                case Boon.Cosmic: return "Cosmic Balance · Restores mana every two seconds";
                case Boon.CosmicPartner: return "Cosmic Balance · Receive overflow mana while within 8m of your partner";
                default: return "Lunar Cycle · Your next mana-spending damage or healing spell refunds mana";
            }
        }
    }
}
