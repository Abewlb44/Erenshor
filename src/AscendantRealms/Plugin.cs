using Lunaris;
using UnityEngine;
using AscendantRealms;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
[LunarisPlugin("AscendantRealms","0.7.96","Abewlb44","Grand Atlas, fusion and Heroic progression")]
public partial class AscendantRealmsPlugin:LunarisPlugin {
 GrandAtlas atlas; bool open; int branch=-1,node=0,rankPreview; float zoom=1; Vector2 pan,benefitsScroll; string status="";
 GUIStyle title,heading,detail,centered;
 AtlasUiTheme theme;
 static readonly string[] Workspaces={ "Constellations", "Fusion", "Heroic", "Skill Rebirth", "Dungeons", "Stats" };
 internal const int StatsPage = 100;
 readonly AtlasBoardSkin skin=new AtlasBoardSkin();
 readonly AtlasNodeArt nodeArt=new AtlasNodeArt();
 readonly AtlasTalentIcons talentIcons = new AtlasTalentIcons();
 readonly Texture2D[] emblems=new Texture2D[24];
 static readonly string[] FamilyLabels={"Primary","Secondary","Tertiary","Quaternary"};
 WorldrootGameplay worldroot;
 FusionGameplay fusion;
 FusionPanel fusionPanel;
 bool showFusion,showSpellCatalog,showHeroic,showSkillRebirth;
 Vector2 nodeScroll;
 Vector2 windowOffset;
 AtlasPointerRaycaster pointerRaycaster;
 int dragControl;
 int escapeClosedFrame=-1;
 static AscendantRealmsPlugin activeAtlas;
 readonly Harmony atlasInput=new Harmony("com.abewlb44.ascendantrealms.atlas-input");
 int boundBranch=-1,boundNode=-1;
 void Awake()
 {
     atlas = new GrandAtlas();
     worldroot = WorldrootGameplay.TryInstall();
     fusion = FusionGameplay.TryInstall(worldroot);
     fusionPanel = new FusionPanel(fusion);
     InventoryBags.Install();
     CompanionSpellSupport.Install();
     pointerRaycaster = gameObject.AddComponent<AtlasPointerRaycaster>();
     pointerRaycaster.CoversPointer = CoversPointer;
     activeAtlas = this;
     try { CoopDifficulty.Install(atlasInput); }
     catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Could not install co-op difficulty. " + exception); }
     try { TierBossMechanics.Install(atlasInput); }
     catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Could not install boss mechanics. " + exception); }
     try { Champions.Install(atlasInput); }
     catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Could not install champion enemies. " + exception); }
     try { VillainStory.Install(atlasInput); }
     catch (Exception exception) { Debug.LogError("[AscendantRealms] The story could not be installed. " + exception); }
     try { WorldBoss.Install(atlasInput); }
     catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Could not install world bosses. " + exception); }
     try { DungeonTwists.Install(atlasInput); }
     catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Could not install dungeon twists. " + exception); }
     try { EnemyCurses.Install(atlasInput); }
     catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Could not install enemy curses. " + exception); }
     try { RaidSets.InstallMarks(); } catch (System.Exception exception) { UnityEngine.Debug.LogError("[AscendantRealms] Raid boss sets. " + exception); }
     try { TierWorlds.Install(atlasInput); Rebirth.Install(atlasInput); }
     catch (Exception ex) { Debug.LogWarning("[AscendantRealms] Tier worlds unavailable. " + ex); }
     try { BossBoons.Install(atlasInput); }
     catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Could not install boss boons. " + exception); }
     try { ClassCombos.Install(atlasInput); }
     catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Could not install class combos. " + exception); }
     try { SpellForms.Install(atlasInput); }
     catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Could not install spell choices. " + exception); }
     try { LevelSync.Install(atlasInput); }
     catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Could not install level sync. " + exception); }
     try { SavedSpellsKeeper.Install(atlasInput); }
     catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Could not install the saved spell fix. " + exception); }
     try { StormSpells.Install(atlasInput); }
     catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Could not install the storm spell fix. " + exception); }
     try { CoopMarkers.Install(atlasInput); }
     catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Could not install co-op map markers. " + exception); }
     try { CoopTrade.Install(atlasInput); }
     catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Could not install co-op trading. " + exception); }
     HalloweenEvent.Install();
     try { CoopInvites.Install(atlasInput); }
     catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Could not install co-op invites. " + exception); }
     try { DungeonRespawn.Install(atlasInput); }
     catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Could not route dungeon respawns. " + exception); }
     try { DungeonAuction.Install(atlasInput); }
     catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Could not extend auction listings. " + exception); }
     try { AuctionPages.Install(atlasInput); }
     catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Could not lift the auction listing limit. " + exception); }
     try
     {
         atlasInput.Patch(AccessTools.DeclaredMethod(typeof(GameManager), "Update"),
             transpiler: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(AscendantRealmsPlugin), nameof(RouteEscape))));
         atlasInput.Patch(AccessTools.DeclaredMethod(typeof(SetBind), nameof(SetBind.OpenBindWindow)),
             postfix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(AscendantRealmsPlugin), nameof(RememberWellWindow))));
     }
     catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Could not route the game's Escape key. " + exception); }
 }
 void Start()
 {
     HeroicEngine.Start();
     StartCoroutine(AscendantRealms.LiveDropTest.Run());
#if KRAKENGARD_FIXTURE
     StartCoroutine(AscendantRealms.KrakengardFixture.Run());
#endif
#if PALADIN_FIXTURE
     if (FusionTestSession.IsIsolatedProfile && Environment.GetEnvironmentVariable("AR_PALADIN_FIXTURE") == "1")
         StartCoroutine(fusion.PaladinFixtureDriver());
#endif
 }
 void Update()
 {
     worldroot?.SyncCharacter();
     fusion?.Tick();
     fusion?.UpdateCombatMeter();
     if (Input.GetKeyDown(KeyCode.F10) && FusionTestSession.IsActive(GameData.PlayerStats)) combatMeterOpen = !combatMeterOpen;
     UpdateCombatMeterWindow();
     UpdateWellTravel();
     dungeonFinder.Update(GameData.PlayerStats);
     AbilityIcons.Tick();
     DungeonClear.Tick();
     TierBossMechanics.Tick();
     DungeonTrials.Tick();
     DungeonRuns.Tick();
     HalloweenEvent.Tick();
     DungeonTwists.Tick();
     Champions.Tick();
     RaidScaling.Tick();
     RaidVows.Tick();
     DungeonMaps.Tick();
     BossBoons.Tick();
     TierWorlds.Tick();
     TierTrial.Tick();
     Rebirth.Tick();
     RaidVault.Tick();
     BossTrophies.Tick();
     RaidSets.Tick();
     EnemyCurses.Tick();
     ZoneEvents.Tick();
     EnemyCamps.Tick();
     BossLinks.Tick();
     Nemesis.Tick();
     WindUps.Tick();
     DangerSpells.Tick();
     ClassCombos.Tick();
     SpellForms.Tick();
     Bestiary.Tick();
     WorldBoss.Tick();
     BossBook.Tick();
     AreaLoot.Tick();
     ZoneJournal.Tick();
     SecretBosses.Tick();
     IconExport.Tick();
     DungeonContracts.Tick();
     TierLadder.Tick();
     VillainStory.Tick();
     LevelSync.Tick();
     DungeonLoot.TickPreview();
     DungeonLoot.TickDropTest();
     WeaponGlow.Tick();
            GearSpectacle.Tick();
     DungeonAuction.Tick();
     HeroicSlots.Tick();
     CoopDifficulty.Tick();
     CoopTrial.Tick();
     CoopInvites.Tick();
     CoopTrade.Tick();
     CoopMarkers.Tick();
     BossMarkers.Tick();
     StormSpells.Tick();
     ExtraHotbars.Tick();
     StatusRowCompactor.Tick();
     InventoryBags.UpdateScroll(CoversPointer(Input.mousePosition));
     if (open && Input.GetKeyDown(KeyCode.Escape)) CloseWithEscape();
     else if (Input.GetKeyDown(KeyCode.F8))
     {
         open = !open;
         if (open) ResetKeystoneRankPreview();
     }
     if (fusion != null && boundBranch >= 0 && Input.GetKeyDown(KeyCode.F9)) fusion.CastAbility(boundBranch, boundNode);
 }
 void CloseWithEscape()
 {
     open = false;
     escapeClosedFrame = Time.frameCount;
 }

 internal static void OpenInventoryWorkspace(int page)
 {
     var atlasView = activeAtlas;
     if (atlasView == null || !FusionTestSession.IsActive(GameData.PlayerStats)) return;
     atlasView.showStatSheet = page == StatsPage;
     atlasView.showFusion = page >= 0 && page != StatsPage;
     atlasView.showHeroic = false;
     atlasView.showSkillRebirth = false;
     atlasView.showDungeonFinder = false;
     atlasView.showSpellCatalog = false;
     atlasView.showPaladinSkills = false;
     if (page < 0) atlasView.ResetKeystoneRankPreview();
     if (atlasView.showFusion) atlasView.fusionPanel.SelectTab(page);
     atlasView.open = true;
 }

 internal FusionPanel FusionPanelForTest => fusionPanel;

 internal void ShowFusionPageForTest(int page)
 {
     if (page < 0) { open = false; return; }
     OpenInventoryWorkspace(3);
     fusionPanel.SelectTab(page);
 }

 internal void ShowAltarForTest(ItemIcon slot, EquipmentEnchantments.Kind kind)
 {
     if (slot == null) { open = false; return; }
     OpenInventoryWorkspace(3);
     fusionPanel.ShowAltarForTest(slot, kind);
 }

 static bool GameEscapePressed(KeyCode key)
 {
     if (!Input.GetKeyDown(key)) return false;
     if (activeAtlas == null) return true;
     if (activeAtlas.open) activeAtlas.CloseWithEscape();
     else if (!activeAtlas.CloseBuilds() && !activeAtlas.CloseContractBoard()) activeAtlas.CloseWellTravel();
     return activeAtlas.escapeClosedFrame != Time.frameCount;
 }

 static IEnumerable<CodeInstruction> RouteEscape(IEnumerable<CodeInstruction> instructions)
 {
     var code = instructions.ToList();
     var getKey = AccessTools.Method(typeof(Input), nameof(Input.GetKeyDown), new[] { typeof(KeyCode) });
     var routed = AccessTools.DeclaredMethod(typeof(AscendantRealmsPlugin), nameof(GameEscapePressed));
     int index = code.FindIndex(instruction => instruction.LoadsConstant((int)KeyCode.Escape));
     if (index < 0 || index + 1 >= code.Count || !code[index + 1].Calls(getKey))
         throw new InvalidOperationException("The game's Escape handling could not be located.");
     code[index + 1].operand = routed;
     return code;
 }
 Color Tint(int b)=>AtlasNodeArt.Tint(atlas != null ? atlas.ColorIndex(b) : b);
 void Text(Rect r,string s,GUIStyle st,Color c){var old=GUI.contentColor;GUI.contentColor=c;GUI.Label(r,s,st);GUI.contentColor=old;}
 void OnGUI()
 {
     if(theme==null)InitializeTypography();
     var matrix=GUI.matrix;
     var previousSkin=GUI.skin;
     GUI.skin=theme.Skin;
     try
     {
         fusion?.DrawDruidVitals();
         fusion?.DrawSpellCast();
         if (!open)
         {
             DrawSavedBuilds();
             DrawContractBoard();
             DrawWellTravel();
             DrawBossBanner();
             DungeonClear.Draw(skin, theme);
             if (!contractsOpen) RaidVows.Draw(skin, theme);
             BoonPanel.Draw(skin, theme);
             TierWorlds.Draw(skin, theme);
             TierTrial.Draw(skin, theme);
             EnemyCamps.Draw(skin, theme);
             BossLinks.Draw(skin, theme);
             ClassCombos.Draw(skin, theme);
             ComboHighlights.Draw();
             RaidSets.Draw(skin, theme);
             ZoneEvents.Draw(skin, theme);
             WorldBoss.Draw(skin, theme);
             DungeonRuns.Draw(skin, theme);
             ContractTracker.Draw(skin, theme);
             CoopInvites.Draw(skin, theme);
             CoopTrade.Draw(skin, theme);
             AuctionPages.Draw(skin, theme);
             AuctionCopies.Draw(skin, theme);
             LootBreakdown.Draw(skin, theme);
             ExtraHotbars.Draw();
         }
         if (!open || atlas == null)
         {
             if (dragControl != 0 && GUIUtility.hotControl == dragControl) GUIUtility.hotControl = 0;
             dragControl = 0;
             return;
         }
         if(worldroot!=null)atlas=worldroot.CurrentAtlas;
         var window=WindowBounds(out float scale, out Vector2 center);
         GUI.matrix = Matrix4x4.TRS(window.position, Quaternion.identity, new Vector3(scale, scale, 1));
         DragWindow(window.position, center, window.size, scale);
         Draw();
     }
     finally { GUI.skin=previousSkin; GUI.matrix=matrix; }
 }

 Rect WindowBounds(out float scale, out Vector2 center)
 {
     scale = Mathf.Clamp(Mathf.Min((Screen.width - 32) / (float)AtlasLayout.Width,
         (Screen.height - 32) / (float)AtlasLayout.Height), .35f, 1f);
     var size = new Vector2(AtlasLayout.Width, AtlasLayout.Height) * scale;
     center = (new Vector2(Screen.width, Screen.height) - size) / 2;
     return new Rect(ClampWindow(center + windowOffset, size), size);
 }

 bool CoversPointer(Vector2 position)
 {
     if (!open && DungeonClear.Covers(position)) return true;
     if (!open && ZoneEvents.Covers(position)) return true;
     if (!open && RaidVows.Covers(position)) return true;
     if (!open && BoonPanel.Covers(position)) return true;
     if (!open && WorldBoss.Covers(position)) return true;
     if (!open && DungeonRuns.Covers(position)) return true;
     if (!open && ContractTracker.Covers(position)) return true;
     if (!open && CoopInvites.Covers(position)) return true;
     if (!open && CoopTrade.Covers(position)) return true;
     if (!open && (AuctionPages.Covers(position) || AuctionCopies.Covers(position) || LootBreakdown.Covers(position))) return true;
     if (!open && ExtraHotbars.Covers(position)) return true;
     var mouse = new Vector2(position.x, Screen.height - position.y);
     return open && atlas != null ? WindowBounds(out _, out _).Contains(mouse)
         : travelButton.Contains(mouse) || buildsButton.Contains(mouse) || buildsWindow.Contains(mouse) || travelWindow.Contains(mouse) || contractButton.Contains(mouse) || contractWindow.Contains(mouse);
 }

 static Vector2 ClampWindow(Vector2 position, Vector2 size) => new Vector2(
     Mathf.Clamp(position.x, 0, Mathf.Max(0, Screen.width - size.x)),
     Mathf.Clamp(position.y, 0, Mathf.Max(0, Screen.height - size.y)));

 void DragWindow(Vector2 position, Vector2 center, Vector2 size, float scale)
 {
     var input = Event.current;
     int control = GUIUtility.GetControlID(FocusType.Passive);
     switch (input.GetTypeForControl(control))
     {
         case EventType.MouseDown when input.button == 0 && new Rect(0, 0, 475, 58).Contains(input.mousePosition):
             GUIUtility.hotControl = dragControl = control;
             input.Use();
             break;
         case EventType.MouseDrag when dragControl == control:
             windowOffset = ClampWindow(position + input.delta * scale, size) - center;
             input.Use();
             break;
         case EventType.MouseUp when dragControl == control && input.button == 0:
             GUIUtility.hotControl = dragControl = 0;
             input.Use();
             break;
     }
 }

 void InitializeTypography()
 {
     theme=new AtlasUiTheme(GUI.skin);
     title=theme.Label(30,Color.white,TextAnchor.MiddleLeft,FontStyle.Bold);
     heading=theme.Label(19,Color.white,TextAnchor.MiddleLeft,FontStyle.Bold,wrap:true);
     detail=theme.Label(14,Color.white,TextAnchor.UpperLeft,wrap:true);
     centered=theme.Label(14,Color.white,TextAnchor.MiddleCenter,FontStyle.Bold);
 }

 void OnApplicationQuit()
 {
     fusion?.FlushMastery();
     DungeonAuction.Flush();
 }
 void OnDestroy()
 {
     DungeonClear.Reset();
     HeroicEngine.Stop();
     RestoreVanillaMeter();
     if (combatMeterWindow != null) Destroy(combatMeterWindow.gameObject);
     if (activeAtlas == this) activeAtlas = null;
     if (pointerRaycaster != null) Destroy(pointerRaycaster);
     InventoryBags.RemoveTabs();
     atlasInput.UnpatchSelf();
     fusion?.Dispose();
     worldroot?.Dispose();
     skin.Dispose();
     nodeArt.Dispose();
     talentIcons.Dispose();
     theme?.Dispose();
     foreach(var emblem in emblems)if(emblem!=null)Destroy(emblem);
 }
 static readonly string[][] Glyphs={new string[]{"0,-.8 0,.8","0,.2 -.65,-.35 -.8,-.65 -.3,-.55 0,.2 .65,-.35 .8,-.65 .3,-.55 0,.2"},new string[]{".2,-.85 -.55,.1 -.05,.1 -.25,.85 .65,-.2 .1,-.2 .2,-.85"},new string[]{"-.6,.55 -.75,.2 -.35,-.1 .35,-.1 .75,.2 .6,.55 0,.8 -.6,.55","-.65,-.25 -.75,-.7 -.35,-.7 -.25,-.25",".25,-.25 .35,-.7 .75,-.7 .65,-.25"},new string[]{"-.7,.7 .65,-.7","-.35,.35 -.75,-.15 -.1,-.05",".1,-.1 -.05,-.65 .5,-.4"},new string[]{".35,-.8 -.25,-.65 -.65,-.15 -.55,.45 0,.8 .55,.55 .75,.15 .2,.35 -.1,.05 -.1,-.35 .35,-.8"},new string[]{"-.65,0 -.45,-.45 0,-.65 .45,-.45 .65,0 .45,.45 0,.65 -.45,.45 -.65,0","0,-.95 0,-.7","0,.7 0,.95","-.95,0 -.7,0",".7,0 .95,0"},new string[]{"-.7,-.65 .7,-.65 .6,.2 0,.85 -.6,.2 -.7,-.65","0,-.5 0,.5"},new string[]{"0,-.8 -.55,-.4 -.55,.2 -.8,.7 -.3,.45 0,.8 .3,.45 .8,.7 .55,.2 .55,-.4 0,-.8"},new string[]{"0,-.9 .2,-.2 .9,0 .2,.2 0,.9 -.2,.2 -.9,0 -.2,-.2 0,-.9"},new string[]{"-.8,-.75 -.45,-.2 -.1,-.65 .1,-.65 .45,-.2 .8,-.75 .55,.45 0,.85 -.55,.45 -.8,-.75"},new string[]{"-.7,0 -.5,-.5 0,-.7 .5,-.5 .7,0 .5,.5 0,.7 -.5,.5 -.7,0","-.45,-.5 .45,.5"},new string[]{"0,.85 0,-.65","-.75,.2 0,-.25 .75,.2","-.55,-.25 0,-.85 .55,-.25"},new string[]{"0,-.85 0,.85","-.75,-.43 .75,.43","-.75,.43 .75,-.43","-.2,-.6 0,-.4 .2,-.6"},new string[]{"0,-.85 -.65,.15 -.5,.65 0,.85 .5,.65 .65,.15 0,-.85"},new string[]{"-.9,.7 -.3,-.6 .1,.05 .45,-.75 .9,.7 -.9,.7"},new string[]{"-.85,0 -.4,-.45 0,-.6 .4,-.45 .85,0 .4,.45 0,.6 -.4,.45 -.85,0","0,-.35 .3,0 0,.35 -.3,0 0,-.35"},new string[]{"0,.8 -.15,.2 -.85,-.6 -.35,-.35 0,-.75 .35,-.35 .85,-.6 .15,.2 0,.8"},new string[]{"-.6,.8 .45,.5 .6,.1 -.5,-.1 -.6,-.5 .4,-.8 .7,-.55"},new string[]{"-.75,-.6 .75,-.6 .75,.55 .35,.85 -.35,.85 -.75,.55 -.75,-.6","-.4,-.2 .4,-.2"},new string[]{"-.8,-.5 -.4,.1 0,-.85 .4,.1 .8,-.5 .65,.65 -.65,.65 -.8,-.5"}};
 void DrawNode(Vector2 point,float size,int constellation,int tier,bool owned,bool ready,bool selected,int nodeIndex=-1)
 {
     if(Event.current.type!=EventType.Repaint)return;
     if (tier == 0 && nodeIndex >= 0)
     {
         var rewards = atlas.NodeRewards(constellation, nodeIndex);
         if (rewards.Length > 0 && talentIcons.DrawMinor(point, size * .92f, rewards[0].Stat, owned, ready, selected))
         {
             nodeArt.Draw(point, size, atlas.ColorIndex(constellation), tier, owned, ready, selected, drawFrame: false);
             return;
         }
     }
     if (atlas.IsPaladin)
     {
         DrawPaladinNodeArt(point, size, constellation, tier, owned, ready, selected, nodeIndex);
         return;
     }
     if (atlas.IsReaver)
     {
         DrawReaverNodeArt(point, size, constellation, tier, owned, ready, selected, nodeIndex);
         return;
     }
     nodeArt.Draw(point,size,constellation,tier,owned,ready,selected);
     if(tier==0)return;
     if (nodeIndex >= 0 && GrandAtlas.IsKeystone(nodeIndex) && fusion != null)
     {
         float iconSize = size * .53f;
         FusionPanel.DrawIcon(fusion.KeystoneIcon(constellation, nodeIndex),
             new Rect(point.x - iconSize / 2f, point.y - iconSize / 2f, iconSize, iconSize), frame: false);
         return;
     }
     if (tier == 1 && nodeIndex >= 0 &&
         talentIcons.Draw(point, size * .72f, constellation, nodeIndex, owned, ready, selected)) return;
     if (nodeIndex < 0 && talentIcons.DrawConstellation(point, size * (tier == 2 ? .54f : .71f),
         constellation, owned || selected)) return;
     int icon=constellation==GrandAtlas.WorldrootBranch?(tier==2?21:20):constellation;
     if(tier==1&&nodeIndex>=0&&(nodeIndex-12)%3==1)icon=22;
     if(constellation==GrandAtlas.WorldrootBranch&&nodeIndex==19)icon=23;
     Color tint=Color.Lerp(Tint(constellation),new Color(1f,.94f,.76f),tier==2?.61f:.35f);
     tint.a=owned||selected?1f:ready?.95f:.77f;
     AtlasNodeArt.DrawCentered(point,size*(tier==2?.50f:.62f),Emblem(icon),tint);
 }

 Texture2D Emblem(int icon)
 {
     var emblem=emblems[icon];
     if(emblem==null)emblems[icon]=emblem=BuildEmblem(icon);
     return emblem;
 }

 static Texture2D BuildEmblem(int icon)
 {
     var texture=new Texture2D(64,64,TextureFormat.RGBA32,false){wrapMode=TextureWrapMode.Clamp};
     var pixels=new Color32[4096];
     if(!AtlasGlyphArt.Paint(icon,pixels))
     foreach(var stroke in Glyphs[icon])
     {
         Vector2 previous=Vector2.zero;
         bool first=true;
         foreach(var pair in stroke.Trim().Split(' '))
         {
             var axes=pair.Split(',');
             var culture=System.Globalization.CultureInfo.InvariantCulture;
             var next=new Vector2(float.Parse(axes[0],culture),-float.Parse(axes[1],culture))*27+new Vector2(31,31);
             if(!first)
             {
                 int steps=Mathf.Max(1,Mathf.CeilToInt(Vector2.Distance(previous,next)*2));
                 for(int step=0;step<=steps;step++)
                 {
                     var sample=Vector2.Lerp(previous,next,step/(float)steps);
                     for(int y=-2;y<=2;y++)
                     for(int x=-2;x<=2;x++)
                     {
                         int px=Mathf.RoundToInt(sample.x)+x,py=Mathf.RoundToInt(sample.y)+y;
                         if(px>=0&&px<64&&py>=0&&py<64&&x*x+y*y<=5)pixels[py*64+px]=new Color32(255,255,255,255);
                     }
                 }
             }
             previous=next;
             first=false;
         }
     }
     texture.SetPixels32(pixels);
     texture.Apply(false,true);
     return texture;
 }
    private void Draw()
    {
        skin.Panel(new Rect(0, 0, AtlasLayout.Width, AtlasLayout.Height));
        AtlasBoardSkin.Header(new Rect(5, 5, AtlasLayout.Width - 10, 52));
        if (Event.current.type == EventType.Repaint)
            AtlasNodeArt.DrawCentered(new Vector2(41, 31), 27, Emblem(21), AtlasBoardSkin.Gold);
        Text(new Rect(65, 7, 345, 47), "Grand Atlas", title, AtlasBoardSkin.Light);
        bool atCap = FusionTestSession.IsActive(GameData.PlayerStats) && GameData.PlayerStats.Level >= GrandAtlas.MaxEarnedLevel;
        int availablePoints = atlas.Earned - atlas.Spent;
        string pointText = $"{availablePoints} available · {atlas.Earned}/{GrandAtlas.Cap} earned";
        if (atCap && atlas.Earned < GrandAtlas.Cap)
            pointText += $" · {(worldroot?.AtlasExperience ?? 0) % GrandAtlas.XpPerPoint:N0}/{GrandAtlas.XpPerPoint:N0} XP";
        if (!showFusion && !showHeroic && !showSkillRebirth && !showDungeonFinder && !showStatSheet)
            Text(new Rect(240, 17, 290, 29), pointText, centered, AtlasBoardSkin.Gold);
        bool wasInFusion = showFusion;
        int workspace = theme.Tabs(new Rect(536, 16, 594, 29),
            showStatSheet ? 5 : showDungeonFinder ? 4 : showSkillRebirth ? 3 : showHeroic ? 2 : showFusion ? 1 : 0, Workspaces);
        showFusion = workspace == 1;
        showHeroic = workspace == 2;
        showSkillRebirth = workspace == 3;
        showDungeonFinder = workspace == 4;
        showStatSheet = workspace == 5;
        if (wasInFusion && !showFusion) ResetKeystoneRankPreview();
        if (GUI.Button(new Rect(1140, 16, 38, 29), new GUIContent("×", "Close (Esc)"))) open = false;
        if (showHeroic) { DrawHeroicProgression(); return; }
        if (showSkillRebirth) { DrawSkillRebirth(); return; }
        if (showDungeonFinder) { DrawDungeonFinder(); return; }
        if (showStatSheet) { DrawStatSheet(); return; }
        if (showFusion)
        {
            skin.Panel(new Rect(18, 68, 1164, 653));
            Text(new Rect(38, 78, 530, 33), "Fusion and Enchanting", heading, AtlasBoardSkin.Light);
            GUI.BeginGroup(new Rect(100, 7, 1000, 714));
            fusionPanel.Draw(theme);
            GUI.EndGroup();
            return;
        }

        if (FusionGameplay.PaladinPrototypeActive && fusion != null) { DrawPaladinPrototype(); return; }

        if (GUI.Button(new Rect(22, 66, 138, 25), "All constellations")) SelectBranch(-1);
        if (GUI.Button(new Rect(170, 66, 98, 25), "Reset view")) ResetView();
        if (GUI.Button(new Rect(278, 66, 112, 25), "Reset talents"))
        {
            bool cleared = worldroot?.ChangeAtlas(current =>
            {
                if (current.Spent == 0) return false;
                current.Reset();
                return true;
            }) ?? false;
            if (cleared) { worldroot.Refresh(); FusionGameplay.RefreshKeystoneBook(); }
            status = cleared ? "All points refunded." : worldroot?.StorageStatus ?? "No points to refund.";
        }
        if (!showSpellCatalog)
        {
            if (GUI.Button(new Rect(408, 66, 122, 25), "Find spell tiers")) OpenSpellCatalog();
            if (GUI.Button(new Rect(540, 66, 118, 25), "Unlocked tiers")) OpenUnlockedSpellTiers();
            if (GUI.Button(new Rect(668, 66, 106, 25), "Class guide", showClassGuide ? theme.ActiveTab : theme.Tab)) OpenClassGuide();
            Text(new Rect(784, 70, 214, 23), "Scroll to zoom · Right-drag to pan", detail, AtlasBoardSkin.Muted);
        }
        Text(new Rect(1000, 66, 181, 25), worldroot?.StorageStatus ?? status, centered, AtlasBoardSkin.Gold);
        if (showSpellCatalog) DrawSpellCatalog();
        else if (showClassGuide) DrawClassGuide();
        else
        {
            DrawMap();
            DrawSidebar();
        }
    }

    private void DrawMap()
    {
        skin.Panel(AtlasLayout.Board, isMap: true);
        var viewport = AtlasLayout.Board;
        viewport.x += 5;
        viewport.y += 5;
        viewport.width -= 10;
        viewport.height -= 10;
        GUI.BeginGroup(viewport);
        var input = Event.current;
        if (new Rect(0, 0, viewport.width, viewport.height).Contains(input.mousePosition))
        {
            if (input.type == EventType.ScrollWheel)
            {
                var previous = zoom;
                zoom = Mathf.Clamp(zoom - input.delta.y * .12f, .65f, 3f);
                pan = input.mousePosition - AtlasLayout.Center -
                    (input.mousePosition - AtlasLayout.Center - pan) * (zoom / previous);
                input.Use();
            }
            if (input.type == EventType.MouseDrag && input.button == 1)
            {
                pan += input.delta;
                input.Use();
            }
        }

        if (branch < 0) DrawConstellations();
        else DrawBranch();
        GUI.EndGroup();
    }

    private void DrawConstellations()
    {
        var points = new Vector2[GrandAtlas.Specs.Length];
        for (int id = 0; id < points.Length; id++) points[id] = Transform(AtlasLayout.Constellation(id));
        for (int id = 0; id < points.Length; id++)
        {
            int parent = AtlasLayout.ClusterParent(id);
            if (parent < 0) continue;
            var from = points[parent];
            var hue = Tint(parent);
            DrawLink(from, points[id], hue, atlas.Count(parent) > 0, atlas.Count(id) > 0);
            var midpoint = Vector2.Lerp(from, points[id], .54f);
            nodeArt.Draw(midpoint, 13 * Mathf.Clamp(zoom, .8f, 1.25f),
                atlas.ColorIndex(parent), 0, false, true, false);
        }
        for (int id = 0; id < points.Length; id++)
        {
            var point = points[id];
            bool anchor = AtlasLayout.ClusterParent(id) < 0;
            float size = (anchor ? 78 : 58) * Mathf.Clamp(zoom, .8f, 1.3f);
            var hit = NodeBounds(point, size);
            int owned = atlas.Count(id);
            bool hover = hit.Contains(Event.current.mousePosition);
            if (owned > 0) nodeArt.DrawOwnedGlow(point, size, atlas.ColorIndex(id), .55f + .45f * owned / GrandAtlas.NodeCount);
            DrawNode(point, size, id, anchor ? 2 : 1, owned > 0, true, hover);
            if (owned > 0) AtlasNodeArt.DrawProgress(point, size / 2f + 5f, owned, GrandAtlas.NodeCount, atlas.ColorIndex(id));
            else nodeArt.DrawOwnership(point, size, false, false, hover);
            var label = new Rect(point.x - 68, point.y + size / 2f + (owned > 0 ? 4 : -3), 136, 25);
            Text(label, atlas.BranchName(id), centered, owned > 0 || hover ? AtlasBoardSkin.Gold : AtlasBoardSkin.Muted);
            if (owned > 0)
                Text(new Rect(point.x - 68, label.y + 17, 136, 21), owned >= GrandAtlas.NodeCount ? "Complete" : $"{owned} / {GrandAtlas.NodeCount}", centered, AtlasBoardSkin.Light);
            if (GUI.Button(hit, GUIContent.none, GUIStyle.none)
                || GUI.Button(label, GUIContent.none, GUIStyle.none))
                SelectBranch(id);
        }
    }

    // A path between two owned ends shines gold, a path leading out of one stays coloured, and the rest is faint.
    private static void DrawLink(Vector2 from, Vector2 to, Color hue, bool first, bool second)
    {
        if (first && second)
        {
            var glow = Color.Lerp(hue, AtlasBoardSkin.Gold, .5f);
            glow.a = .30f;
            AtlasBoardSkin.Line(from, to, glow, 8f);
            AtlasBoardSkin.Line(from, to, Color.Lerp(hue, new Color(1f, .9f, .6f), .65f), 3f);
            return;
        }
        hue.a = first || second ? .62f : .26f;
        AtlasBoardSkin.Line(from, to, hue, 1.65f);
    }

#if !KRAKENGARD_FIXTURE
    // Test only: shows the map (or one constellation) with these nodes owned. Null puts everything back.
    internal void ShowMapForTest(int constellation, Func<int, int, bool> owned)
    {
        if (mapBefore != null) { Array.Copy(mapBefore, mapShown.Owned, mapBefore.Length); mapBefore = null; }
        open = owned != null;
        if (owned == null) return;
        OpenInventoryWorkspace(-1);
        mapShown = atlas = worldroot.CurrentAtlas;
        mapBefore = (bool[,])mapShown.Owned.Clone();
        for (int id = 0; id < GrandAtlas.Specs.Length; id++)
            for (int i = 0; i < GrandAtlas.NodeCount; i++) mapShown.Owned[id, i] = owned(id, i);
        SelectBranch(constellation);
    }
    private bool[,] mapBefore;
    private GrandAtlas mapShown;
#endif

    private void DrawBranch()
    {
        var points = new Vector2[GrandAtlas.NodeCount];
        for (int i = 0; i < points.Length; i++) points[i] = Transform(AtlasLayout.Node(i, branch));
        Color theme = Tint(branch);
        foreach (var (first, second) in GrandAtlas.Connections)
        {
            DrawLink(points[first], points[second], theme, atlas.Owned[branch, first], atlas.Owned[branch, second]);
        }
        int hovered = -1;
        float hoverSize = 0f;
        for (int i = 0; i < points.Length; i++)
        {
            var point = points[i];
            int tier = AtlasNodeArt.Tier(i);
            float size = AtlasNodeArt.Size(tier) * Mathf.Clamp(zoom, .85f, 1.35f);
            var hit = NodeBounds(point, Mathf.Max(size, 29f));
            bool hover = hit.Contains(Event.current.mousePosition);
            bool owned = atlas.Owned[branch, i], ready = atlas.Ready(branch, i), selected = i == node || hover;
            if (owned) nodeArt.DrawOwnedGlow(point, size, atlas.ColorIndex(branch));
            DrawNode(point, size, branch, tier, owned, ready, selected, i);
            nodeArt.DrawOwnership(point, size, owned, ready, selected);
            int step = GrandAtlas.Step(i);
            if (!GrandAtlas.IsSecondary(i) && !GrandAtlas.IsLink(i) && (step == 5 || step == GrandAtlas.KeystoneStep))
                Text(new Rect(point.x - 13, point.y + size / 2f, 26, 19), step.ToString(), centered, AtlasBoardSkin.Muted);
            if (GUI.Button(hit, GUIContent.none, GUIStyle.none)) SelectNode(i);
            if (hover)
            {
                hovered = i;
                hoverSize = size;
            }
        }
        if (hovered >= 0)
        {
            var point = points[hovered];
            var label = new Rect(Mathf.Clamp(point.x - 116, 5, AtlasLayout.Board.width - 241),
                point.y + hoverSize / 2f + 3, 232, 24);
            AtlasBoardSkin.Fill(label, new Color(.045f, .037f, .037f, .95f));
            Text(label, atlas.NodeName(branch, hovered), centered, AtlasBoardSkin.Light);
        }
    }

    private void DrawSidebar()
    {
        var panel = AtlasLayout.Sidebar;
        skin.Panel(panel);
        GUI.BeginGroup(panel);
        if (branch < 0)
        {
            PanelHeading("Total Added Benefits", panel.width);
            DrawBenefits(panel.height);
        }
        else if (atlas.IsPaladin) DrawPaladinSelectedNode(panel.width, panel.height);
        else if (atlas.IsReaver) DrawReaverSelectedNode(panel.width, panel.height);
        else DrawSelectedNode(panel.width, panel.height);
        GUI.EndGroup();
    }

    private void DrawSelectedNode(float width, float height)
    {
        PanelHeading(GrandAtlas.Specs[branch], width);
        int tier = AtlasNodeArt.Tier(node);
        DrawNode(new Vector2(47, 77), AtlasNodeArt.Size(tier) * .85f, branch, tier, atlas.Owned[branch, node],
            atlas.Ready(branch, node), true, node);
        int step = GrandAtlas.Step(node);
        int bridgeStep = GrandAtlas.BridgePosition(node);
        string position = bridgeStep > 0 && bridgeStep < GrandAtlas.BridgeSegments ? $"Middle bridge · {bridgeStep}/{GrandAtlas.BridgeSegments - 1}"
            : GrandAtlas.IsKeystone(node) ? $"Keystone · After step {GrandAtlas.KeystoneStep}"
            : $"{(GrandAtlas.IsSecondary(node) ? "Secondary node" : GrandAtlas.IsLink(node) ? "Connector" : AtlasNodeArt.TierName(tier) + " node")} · Step {step}/{GrandAtlas.KeystoneStep}";
        Text(new Rect(91, 50, 243, 26), position, detail, Color.Lerp(Tint(branch), AtlasBoardSkin.Light, .30f));
        Text(new Rect(91, 72, 245, 50), GrandAtlas.Name(branch, node), heading, AtlasBoardSkin.Gold);

        float detailsY = 129;
        var bonuses = new AtlasTextSection(tier == 2 ? "Node bonuses" : null,
            AtlasTextSection.LinesOf(GrandAtlas.Effect(branch, node)));
        var sections = new[] { bonuses };
        if (GrandAtlas.IsKeystone(node))
        {
            DrawKeystoneRankTabs();
            int level = FusionTestSession.IsActive(GameData.PlayerStats) ? GameData.PlayerStats.Level : GrandAtlas.MaxEarnedLevel;
            var player = GameData.PlayerStats;
            string headline = fusion != null && player != null ? fusion.CurrentKeystoneHeadline(branch, node, rankPreview, player)
                : FusionGameplay.KeystoneHeadline(branch, node, rankPreview, level);
            var keystone = fusion != null && player != null ? fusion.CurrentKeystoneSections(branch, node, rankPreview, player)
                : FusionGameplay.PreviewKeystone(branch, node, rankPreview, level);
            var summary = new Rect(20, 149, 315, 22);
            summary.height = Mathf.Max(summary.height, Mathf.Ceil(detail.CalcHeight(new GUIContent(headline), summary.width)) + 2f);
            Text(summary, headline, detail, Tint(branch));
            sections = KeystoneDescriptionSections(keystone, fusion?.KeystoneSpell(branch, node), player)
                .Concat(new[] { bonuses }).ToArray();
            detailsY = summary.yMax + 3f;
        }
        float actionsY = height - 108;
        bool secondary = GrandAtlas.IsSecondary(node) || branch == 1 && node == 14;
        var linkedSpells = secondary
            ? SpellConstellations.SpellsForNode(GameData.PlayerStats?.CharacterClass ?? GameData.ClassDB?.Druid, branch, node).ToArray()
            : Array.Empty<Spell>();
        if (secondary) sections = new[] { bonuses, LinkedSpellTierSection(linkedSpells) };
        bool hasLinkedSpells = linkedSpells.Length > 0;
        float bottom = actionsY - (hasLinkedSpells ? 65 : 35);
        DrawTextSections(new Rect(19, detailsY, 317, bottom - detailsY), ref nodeScroll, sections);
        if (hasLinkedSpells && GUI.Button(new Rect(19, actionsY - 61, 317, 24), "View this node’s spell perks"))
            OpenSpellCatalog(new SpellDestination(branch, node));
        int mother = GrandAtlas.MotherOf(branch);
        int cost = atlas.PurchasePath(branch, node).Length;
        AtlasBoardSkin.Rule(19, actionsY - 34, 317);
        string path = cost == 0 ? "Allocated" : $"Path {cost} {(cost == 1 ? "pt" : "pts")}";
        Text(new Rect(20, actionsY - 29, 317, 24), $"{path} · {atlas.Count(branch)}/{GrandAtlas.NodeCount} nodes · Family {atlas.FamilySpent(mother)}/{atlas.FamilyBudget(mother)} pts",
            detail, AtlasBoardSkin.Muted);
        DrawNodeActions(actionsY);
    }

    private static AtlasTextSection LinkedSpellTierSection(Spell[] spells) => new AtlasTextSection("Spell tier unlocks",
        spells.Length == 0 ? new[] { "No spell tiers linked for your class." }
            : new[] { "Perks at +2, +4, +6, +8, and +10." }.Concat(spells
                .OrderBy(spell => spell.SpellName, StringComparer.OrdinalIgnoreCase)
                .Select(spell => spell.SpellName)).ToArray());

    private void DrawNodeActions(float y)
    {
        bool previous = GUI.enabled;
        bool owned = atlas.Owned[branch, node];
        bool canAllocate = worldroot != null && worldroot.HasActiveCharacter;
        int costToUnlock = atlas.PurchasePath(branch, node).Length;
        GUI.enabled = previous && canAllocate && atlas.CanAffordPath(branch, costToUnlock);
        string allocate = owned ? "Allocated" : costToUnlock > 1 ? $"Allocate path · {costToUnlock} pts" : "Allocate · 1 pt";
        if (GUI.Button(new Rect(20, y, 154, 28), allocate, theme.Action))
        {
            bool bought = worldroot.ChangeAtlas(current => current.BuyPath(branch, node));
            if (bought) { worldroot.Refresh(); FusionGameplay.RefreshKeystoneBook(); }
            status = bought ? $"{costToUnlock} {(costToUnlock == 1 ? "node" : "nodes")} allocated." : "Path unavailable.";
        }
        GUI.enabled = previous && canAllocate && atlas.CanRefund(branch, node);
        if (GUI.Button(new Rect(182, y, 154, 28), "Refund"))
        {
            bool refunded = worldroot.ChangeAtlas(current => current.Refund(branch, node));
            if (refunded) { worldroot.Refresh(); FusionGameplay.RefreshKeystoneBook(); }
            status = refunded ? "Node refunded." : "Node unavailable.";
        }
        GUI.enabled = previous;
        if (fusion != null && fusion.OwnAbility(branch, node))
        {
            if (FusionGameplay.IsRebirthRescue(branch, node))
                Text(new Rect(20, y + 35, 159, 24), "Automatic rescue", detail, AtlasBoardSkin.Muted);
            else
            {
                if (GUI.Button(new Rect(20, y + 35, 74, 24), "Cast"))
                {
                    fusion.CastAbility(branch, node);
                    status = fusion.Status;
                }
                if (GUI.Button(new Rect(102, y + 35, 77, 24), "Bind F9"))
                {
                    boundBranch = branch;
                    boundNode = node;
                    status = "Bound to F9.";
                }
            }
            DrawKeystoneMerge(new Rect(187, y + 35, 149, 24));
            if (fusion.AbilityRank(branch, node) < FusionLedger.MaxRank)
            {
                if (FusionTestSession.IsIsolatedProfile)
                {
                    if (GUI.Button(new Rect(187, y + 63, 149, 22), "Test copies")) fusion.SupplyTestAbilityCopies(branch, node);
                    Text(new Rect(20, y + 66, 160, 20), "In spellbook", detail, AtlasBoardSkin.Muted);
                }
                else Text(new Rect(20, y + 66, 315, 24), "In spellbook · enemies drop upgrade scrolls.", detail, AtlasBoardSkin.Muted);
            }
        }
        else if (!canAllocate)
            Text(new Rect(20, y + 35, 312, 26), worldroot == null ? "Atlas hooks unavailable." : "Load a character to allocate.", detail, AtlasBoardSkin.Muted);
        else if (!owned && atlas.FamilyPointsLeft(GrandAtlas.MotherOf(branch)) < costToUnlock)
        {
            int mother = GrandAtlas.MotherOf(branch);
            string message = atlas.FamilyBudget(mother) == 0 ? "All four families are assigned."
                : $"{GrandAtlas.Specs[mother]} has {atlas.FamilyPointsLeft(mother)} points left. This path costs {costToUnlock}.";
            Text(new Rect(20, y + 35, 312, 44), message, detail, AtlasBoardSkin.Muted);
        }
        else if (!owned && atlas.Earned - atlas.Spent < costToUnlock)
            Text(new Rect(20, y + 35, 312, 44), $"This path needs {costToUnlock} points. Earn more by leveling or gaining Atlas XP at level 35.", detail, AtlasBoardSkin.Muted);

        if (!owned && GrandAtlas.IsKeystone(node) && fusion != null && fusion.Available)
            DrawKeystoneMerge(new Rect(20, y + 73, 316, 24));
    }

    private void DrawKeystoneMerge(Rect rect)
    {
        int rank = fusion.AbilityRank(branch, node);
        int cost = FusionLedger.CopyCost(rank);
        int copies = fusion.AbilityCopies(branch, node);
        bool enabled = GUI.enabled;
        GUI.enabled = enabled && rank < FusionLedger.MaxRank && copies >= cost;
        if (GUI.Button(rect, rank == FusionLedger.MaxRank ? "Max rank" : $"Merge scrolls · {copies}/{cost}"))
        {
            bool merged = fusion.UpgradeAbility(branch, node);
            if (merged) ResetKeystoneRankPreview();
            status = merged ? $"Keystone reached +{fusion.AbilityRank(branch, node)}." : fusion.Status;
        }
        GUI.enabled = enabled;
    }

    private void DrawBenefits(float height)
    {
        float y = 62 + FamilyLabels.Length * 39;
        DrawFamilyProgress();
        if (fusion?.CanSwapSummons == true)
        {
            if (GUI.Button(new Rect(18, y, 150, 26), "Swap active pet"))
                fusion.SwapSummons();
            y += 33;
        }
        DrawTextSections(new Rect(18, y, 320, height - y - 13), ref benefitsScroll,
            AtlasBenefits.Describe(atlas, worldroot, fusion));
    }

    private void DrawFamilyProgress()
    {
        for (int order = 0; order < FamilyLabels.Length; order++)
        {
            int mother = atlas.FamilyAt(order);
            int capacity = GrandAtlas.FamilyCapacity(order);
            int assigned = mother < 0 ? 0 : atlas.FamilySpent(mother);
            string name = mother < 0 ? "Unassigned" : atlas.BranchName(mother);
            float y = 52 + order * 39;
            Text(new Rect(20, y, 75, 31), FamilyLabels[order], theme.Column, AtlasBoardSkin.Muted);
            Text(new Rect(98, y, 147, 31), name, theme.RowName, mother < 0 ? AtlasBoardSkin.Muted : Tint(mother));
            Text(new Rect(249, y, 86, 31), $"{assigned}/{capacity} pts", centered, mother < 0 ? AtlasBoardSkin.Muted : Tint(mother));
            AtlasBoardSkin.Rule(18, y + 34, 319);
        }
    }

    private void PanelHeading(string text, float width, float height = 41)
    {
        AtlasBoardSkin.Header(new Rect(5, 5, width - 10, height - 3));
        Text(new Rect(16, 5, width - 32, height - 3), text, heading, AtlasBoardSkin.Light);
    }

#if KRAKENGARD_FIXTURE
    internal static void ShowMasteryFixture(int branch, int node)
    {
        var plugin = activeAtlas;
        if (plugin == null) throw new InvalidOperationException("The Atlas has no active window.");
        plugin.atlas = plugin.worldroot.CurrentAtlas;
        plugin.SelectBranch(branch);
        plugin.SelectNode(node);
        plugin.open = true;
    }
#endif

    private void SelectBranch(int index)
    {
        showClassGuide = false;
        branch = index;
        node = 0;
        rankPreview = 0;
        benefitsScroll = Vector2.zero;
        nodeScroll = Vector2.zero;
        showSpellCatalog = false;
        showPaladinSkills = false;
        ResetView();
    }

    private void SelectNode(int index)
    {
        node = index;
        ResetKeystoneRankPreview();
        nodeScroll = Vector2.zero;
    }

    private void ResetKeystoneRankPreview()
    {
        rankPreview = 0;
        if (branch < 0 || !GrandAtlas.IsKeystone(node) || fusion == null) return;
        if (!(worldroot?.CurrentAtlas ?? atlas).IsClassTree) rankPreview = fusion.AbilityRank(branch, node);
        else if (PaladinConstellations.TryArt(branch, node, out var art))
            rankPreview = fusion.PaladinRank(art);
    }

    private void ResetView()
    {
        zoom = 1f;
        pan = Vector2.zero;
    }

    private static Rect NodeBounds(Vector2 point, float size) =>
        new Rect(point.x - size / 2f, point.y - size / 2f, size, size);

    private Vector2 Transform(Vector2 point) => AtlasLayout.Center + (point - AtlasLayout.Center) * zoom + pan;
}
