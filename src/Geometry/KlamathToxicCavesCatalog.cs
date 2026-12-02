using System;

namespace FalloutRemake.Geometry;

public enum KlamathToxicPropCategory : byte
{
    SuppressOnly = 0,
    LightSourceOnly = 1,
    RadioactiveGoo = 2,
    ToxicSteam = 3,
    RadBarrelClosed = 4,
    RadBarrelGoo = 5,
    SteelBarrel = 6,
    SewerBrickPatch = 7,
    SewerDrainGrate = 8,
    SewerFloorDrain = 9,
    LadderDown = 10,
    LadderUp = 11,
    WallTorch = 12,
    PowerGenerator = 13,
    ElevatorShaft = 14,
    RobotPod = 15,
    ServerTower = 16,
    ComputerConsole = 17,
    BrokenMonitor = 18,
    WallVentFan = 19,
    BulletproofGlass = 20,
    WallWire = 21,
    ArmoryShelf = 22,
    Furniture = 23,
    GlowingEgg = 24,
    CaveRock = 25,
    Pebbles = 26,
    EntranceScrub = 27,
    Clutter = 28
}

/// <summary>Deterministic 3D presentation mapping for a single Klamath Toxic Caves (<c>klatoxcv.map</c>, Map 12) scenery object.</summary>
public sealed record KlamathToxicPropSpec(
    string AssetPath,
    float TargetWidth,
    float TargetHeight,
    KlamathToxicPropCategory Category,
    string DisplayLabel,
    float YawRadians = 0f,
    float SinkY = 0.02f,
    float ScaleYMult = 1f,
    bool SolidBlocker = false,
    float BlockerShrink = 0.14f,
    bool CastShadow = true,
    bool PreserveNativeScale = false,
    bool WallMounted = false,
    float MountHeightY = 0f);

/// <summary>
/// Pure .NET catalog mapping every verified Fallout 2 RPU scenery FRM, item container, door, and critter on
/// Klamath Toxic Caves (<c>maps/klatoxcv.map</c>, Map 12 — Elevations 0, 1 and 2) to authentic Fallout 4 /
/// <c>Toxic Cave v1.esp</c> mod / repository 3D assets (AGENTS.md §§12, 13, 15).
/// </summary>
public static class KlamathToxicCavesCatalog
{
    public const int ToxicCavesMapId = 12;

    // Key map landmarks & interactive hexes across all 3 elevations (RPU verified)
    public const int Elev0EntryTile = 18542;
    public const int Elev0AlcoveDoorTile = 23107;
    public const int Elev0LadderDownTile = 20879;
    public const int Elev1LadderUpTile = 15148;
    public const int Elev1TorchTile = 15347;
    public const int Elev1ElevatorDoorTile = 15852;
    public const int Elev1GeneratorTile = 18647;
    public const int Elev1SmileyTile = 18651;
    public const int Elev1GeneratorDoorTile = 18252;
    public const int Elev2ElevatorDoorTile = 14280;
    public const int Elev2SentryBotTile = 15073;
    public const int Elev2RobotPodTileA = 14872;
    public const int Elev2RobotPodTileB = 15072;

    // Critter PIDs across Elevations 0, 1, 2
    public const int GoldenGeckoPid = 0x01000053;
    public const int LittleGeckoPid = 0x01000050;
    public const int RatPid = 0x0100000B;
    public const int DogPid = 0x01000009;
    public const int SmileyPid = 0x0100005F;
    public const int SentryBotPid = 0x0100004E;

    // Interactive Machinery / Scenery PIDs
    public const int LightSourcePid = 0x0200008D;
    public const int PowerGeneratorPid = 0x02000290;
    public const int ElevatorDoorPid = 0x020001D6;
    public const int LadderDownPid = 0x020003D1;
    public const int LadderUpPid = 0x0200008B;
    public const int WallTorchPid = 0x020003A7;

    // Container Item PIDs across Elevations 0, 1, 2
    public const int Locker5Pid = 0x000000BC;
    public const int Locker6Pid = 0x000000BD;
    public const int WallLockerPid = 0x0000008B;
    public const int Desk2Pid = 0x000000B6;
    public const int Desk4Pid = 0x000000B8;

    private const string ToxicDir = "res://Assets/Klamath/ToxicCaves/";
    public const string CaveKitDir = ToxicDir + "CaveKit/";
    public const string SewerKitDir = ToxicDir + "SewerKit/";
    public const string SewerPropsDir = ToxicDir + "SewerProps/";
    public const string BunkerKitDir = ToxicDir + "BunkerKit/";
    public const string BunkerPropsDir = ToxicDir + "BunkerProps/";
    public const string ToxicModCellDir = ToxicDir + "ModCell/";
    public const string ToxicTexDir = ToxicDir + "Textures/";

    // Solid double-sided meter-scale modular Fallout 4 Brick Sewer Kit (Elevation 1 — full 3.2m, 1.6m, 0.8m, 0.4m, EndCap, L/T/X junctions, broken holes & separate columns!)
    public const string BrickWall01Asset = SewerKitDir + "Kla_Tox_BrickWall01.glb";
    public const string BrickWall04Asset = SewerKitDir + "Kla_Tox_BrickWall04.glb";
    public const string BrickWallHalfAsset = SewerKitDir + "Kla_Tox_BrickWall_Half.glb";
    public const string BrickWallQuarterAsset = SewerKitDir + "Kla_Tox_BrickWall_Quarter.glb";
    public const string BrickWallShortAsset = SewerKitDir + "Kla_Tox_BrickWall_Short.glb";
    public const string BrickWallEndCapAsset = SewerKitDir + "Kla_Tox_BrickWall_EndCap.glb";
    public const string BrickCornerLAsset = SewerKitDir + "Kla_Tox_BrickCorner_L.glb";
    public const string BrickCornerTightAsset = SewerKitDir + "Kla_Tox_BrickCorner_Tight.glb";
    public const string BrickJunctionTAsset = SewerKitDir + "Kla_Tox_BrickJunction_T.glb";
    public const string BrickJunctionXAsset = SewerKitDir + "Kla_Tox_BrickJunction_X.glb";
    public const string PlasterWall03Asset = SewerKitDir + "Kla_Tox_PlasterWall03.glb";
    public const string BrickWallHole03Asset = SewerKitDir + "Kla_Tox_BrickWallHole03.glb";
    public const string BrickWallHole04Asset = SewerKitDir + "Kla_Tox_BrickWallHole04.glb";
    public const string BrickWallHole05Asset = SewerKitDir + "Kla_Tox_BrickWallHole05.glb";
    public const string BrickWallHole06Asset = SewerKitDir + "Kla_Tox_BrickWallHole06.glb";
    public const string BrickWallHole07Asset = SewerKitDir + "Kla_Tox_BrickWallHole07.glb";
    public const string BrickWallHole08Asset = SewerKitDir + "Kla_Tox_BrickWallHole08.glb";
    public const string BrickWallHole09Asset = SewerKitDir + "Kla_Tox_BrickWallHole09.glb";
    public const string BrickWallHoleHalfAsset = SewerKitDir + "Kla_Tox_BrickWallHole_Half.glb";
    public const string BrickPillarAsset = SewerKitDir + "Kla_Tox_BrickPillar.glb";
    public const string SewerColumnAsset = SewerKitDir + "Kla_Tox_SewerColumn.glb";

    // Individual meter-scale Fallout 4 Toxic Cave v1.esp Elevation 1 Sewer Props (Map Editor & procedural E1 assembly!)
    public const string BrickWallChunk01Asset = SewerPropsDir + "Kla_Tox_BrickWallChunk01.glb";
    public const string BrickWallChunk02Asset = SewerPropsDir + "Kla_Tox_BrickWallChunk02.glb";
    public const string BrickWallChunk03Asset = SewerPropsDir + "Kla_Tox_BrickWallChunk03.glb";
    public const string BrickWallChunk04Asset = SewerPropsDir + "Kla_Tox_BrickWallChunk04.glb";
    public const string BrickDebrisLg01Asset = SewerPropsDir + "Kla_Tox_BrickDebrisLg01.glb";
    public const string BrickDebrisLg02Asset = SewerPropsDir + "Kla_Tox_BrickDebrisLg02.glb";
    public const string BrickDebrisLg03Asset = SewerPropsDir + "Kla_Tox_BrickDebrisLg03.glb";
    public const string BrickDebrisSm01Asset = SewerPropsDir + "Kla_Tox_BrickDebrisSm01.glb";
    public const string BrickDebrisSm02Asset = SewerPropsDir + "Kla_Tox_BrickDebrisSm02.glb";
    public const string BrickDebrisSm03Asset = SewerPropsDir + "Kla_Tox_BrickDebrisSm03.glb";
    public const string BrickDebrisSm04Asset = SewerPropsDir + "Kla_Tox_BrickDebrisSm04.glb";
    public const string DebrisPile01Asset = SewerPropsDir + "Kla_Tox_DebrisPile01.glb";
    public const string DebrisPile04Asset = SewerPropsDir + "Kla_Tox_DebrisPile04.glb";
    public const string HiTecDebrisExt01Asset = SewerPropsDir + "Kla_Tox_HiTecDebrisExt01.glb";
    public const string FungusStalk01Asset = SewerPropsDir + "Kla_Tox_FungusStalk01.glb";
    public const string FungusStalk02Asset = SewerPropsDir + "Kla_Tox_FungusStalk02.glb";
    public const string FungusStalk03Asset = SewerPropsDir + "Kla_Tox_FungusStalk03.glb";
    public const string FungusStalk04Asset = SewerPropsDir + "Kla_Tox_FungusStalk04.glb";
    public const string SewerPipeWall01Asset = SewerPropsDir + "Kla_Tox_SewerPipeWall01.glb";
    public const string PipeStraight01Asset = SewerPropsDir + "Kla_Tox_PipeStraight01.glb";
    public const string PipeBroken02Asset = SewerPropsDir + "Kla_Tox_PipeBroken02.glb";
    public const string ConcretePipe01Asset = SewerPropsDir + "Kla_Tox_ConcretePipe01.glb";
    public const string ACDuct01Asset = SewerPropsDir + "Kla_Tox_ACDuct01.glb";
    public const string ACDuctShortAsset = SewerPropsDir + "Kla_Tox_ACDuctShort.glb";
    public const string ACDuct2WayAsset = SewerPropsDir + "Kla_Tox_ACDuct2Way.glb";
    public const string VaultVentRectAsset = SewerPropsDir + "Kla_Tox_VaultVentRect.glb";
    public const string VaultVentHalfAsset = SewerPropsDir + "Kla_Tox_VaultVentHalf.glb";
    public const string FenceChainlinkAsset = SewerPropsDir + "Kla_Tox_FenceChainlink.glb";
    public const string SecurityGateFrameAsset = SewerPropsDir + "Kla_Tox_SecurityGateFrame.glb";
    public const string SecurityGateFillerAsset = SewerPropsDir + "Kla_Tox_SecurityGateFiller.glb";
    public const string MetalMeshDoorAsset = SewerPropsDir + "Kla_Tox_MetalMeshDoor.glb";
    public const string IndMachine02Asset = SewerPropsDir + "Kla_Tox_IndMachine02.glb";
    public const string IndMachine18Asset = SewerPropsDir + "Kla_Tox_IndMachine18.glb";
    public const string IndMachine27Asset = SewerPropsDir + "Kla_Tox_IndMachine27.glb";
    public const string IndMachine29Asset = SewerPropsDir + "Kla_Tox_IndMachine29.glb";
    public const string SignReactorRightAsset = SewerPropsDir + "Kla_Tox_SignReactorRight.glb";
    public const string SignExitLeftAsset = SewerPropsDir + "Kla_Tox_SignExitLeft.glb";
    public const string ExitSignOffAsset = SewerPropsDir + "Kla_Tox_ExitSignOff.glb";
    public const string SignSafetyBg03Asset = SewerPropsDir + "Kla_Tox_SignSafetyBg03.glb";
    public const string SignSafetyBg12Asset = SewerPropsDir + "Kla_Tox_SignSafetyBg12.glb";
    public const string GasCanisterAsset = SewerPropsDir + "Kla_Tox_GasCanister.glb";
    public const string MarshScumAsset = SewerPropsDir + "Kla_Tox_MarshScum.glb";
    public const string HitWallDmgLAsset = SewerPropsDir + "Kla_Tox_HitWallDmgL.glb";
    public const string HitWallDmgRAsset = SewerPropsDir + "Kla_Tox_HitWallDmgR.glb";

    // Solid double-sided meter-scale modular Fallout 4 HighTech Military Bunker Kit (Elevations 1 & 2 — 3.2m, 1.6m, 0.8m, 0.4m, EndCap, L/T/X junctions, doorways, window & separate corners!)
    public const string HitWall01Asset = BunkerKitDir + "Kla_Tox_HitWall01.glb";
    public const string HitWall02Asset = BunkerKitDir + "Kla_Tox_HitWall02.glb";
    public const string HitWall03Asset = BunkerKitDir + "Kla_Tox_HitWall03.glb";
    public const string HitWall05Asset = BunkerKitDir + "Kla_Tox_HitWall05.glb";
    public const string HitWallHalfAsset = BunkerKitDir + "Kla_Tox_HitWall_Half.glb";
    public const string HitWallQuarterAsset = BunkerKitDir + "Kla_Tox_HitWall_Quarter.glb";
    public const string HitWallShortAsset = BunkerKitDir + "Kla_Tox_HitWall_Short.glb";
    public const string HitWallEndCapAsset = BunkerKitDir + "Kla_Tox_HitWall_EndCap.glb";
    public const string HitCornerLAsset = BunkerKitDir + "Kla_Tox_HitCorner_L.glb";
    public const string HitCornerTightAsset = BunkerKitDir + "Kla_Tox_HitCorner_Tight.glb";
    public const string HitJunctionTAsset = BunkerKitDir + "Kla_Tox_HitJunction_T.glb";
    public const string HitJunctionXAsset = BunkerKitDir + "Kla_Tox_HitJunction_X.glb";
    public const string HitWallDoorwaySmAsset = BunkerKitDir + "Kla_Tox_HitWallDoorwaySm.glb";
    public const string HitWallDoorwayLgAsset = BunkerKitDir + "Kla_Tox_HitWallDoorwayLg.glb";
    public const string HitWallWindowAsset = BunkerKitDir + "Kla_Tox_HitWallWindow.glb";
    public const string HitCornerAsset = BunkerKitDir + "Kla_Tox_HitCorner.glb";
    public const string HitPartitionCoverAsset = BunkerKitDir + "Kla_Tox_HitPartitionCover.glb";

    // Individual meter-scale Fallout 4 Toxic Cave v1.esp Elevation 2 Bunker Props (Map Editor & procedural E2 assembly!)
    public const string ServerTower02Asset = BunkerPropsDir + "Kla_Tox_ServerTower02.glb";
    public const string ConsoleBank01Asset = BunkerPropsDir + "Kla_Tox_ConsoleBank01.glb";
    public const string MainframeConsoleAsset = BunkerPropsDir + "Kla_Tox_MainframeConsole.glb";
    public const string HighTechCubicleAsset = BunkerPropsDir + "Kla_Tox_HighTechCubicle.glb";
    public const string TerminalWallBrokenAsset = BunkerPropsDir + "Kla_Tox_TerminalWallBroken.glb";
    public const string MicroficheAsset = BunkerPropsDir + "Kla_Tox_Microfiche.glb";
    public const string RadioMicAsset = BunkerPropsDir + "Kla_Tox_RadioMic.glb";
    public const string TypewriterAsset = BunkerPropsDir + "Kla_Tox_Typewriter.glb";
    public const string AmmoBoxAsset = BunkerPropsDir + "Kla_Tox_AmmoBox.glb";
    public const string VaultCrateAsset = BunkerPropsDir + "Kla_Tox_VaultCrate.glb";
    public const string FootLockerAsset = BunkerPropsDir + "Kla_Tox_FootLocker.glb";
    public const string PrewarLockerEmptyAsset = BunkerPropsDir + "Kla_Tox_PrewarLockerEmpty.glb";
    public const string SafeOpenAsset = BunkerPropsDir + "Kla_Tox_SafeOpen.glb";
    public const string SafeDoorAsset = BunkerPropsDir + "Kla_Tox_SafeDoor.glb";
    public const string ToolboxAsset = BunkerPropsDir + "Kla_Tox_Toolbox.glb";
    public const string ToolCaseAsset = BunkerPropsDir + "Kla_Tox_ToolCase.glb";
    public const string ModCrateAsset = BunkerPropsDir + "Kla_Tox_ModCrate.glb";
    public const string RefrigeratorBrokenAsset = BunkerPropsDir + "Kla_Tox_RefrigeratorBroken.glb";
    public const string CartGarageAsset = BunkerPropsDir + "Kla_Tox_CartGarage.glb";
    public const string FlatbedCartAsset = BunkerPropsDir + "Kla_Tox_FlatbedCart.glb";
    public const string StepLadderAsset = BunkerPropsDir + "Kla_Tox_StepLadder.glb";
    public const string FileCabinet01Asset = BunkerPropsDir + "Kla_Tox_FileCabinet01.glb";
    public const string FileCabinet02Asset = BunkerPropsDir + "Kla_Tox_FileCabinet02.glb";
    public const string FileCabinet03Asset = BunkerPropsDir + "Kla_Tox_FileCabinet03.glb";
    public const string FileCabinetEmptyAsset = BunkerPropsDir + "Kla_Tox_FileCabinetEmpty.glb";
    public const string FileDrawerAsset = BunkerPropsDir + "Kla_Tox_FileDrawer.glb";
    public const string BoxPapers01Asset = BunkerPropsDir + "Kla_Tox_BoxPapers01.glb";
    public const string BoxPapers02Asset = BunkerPropsDir + "Kla_Tox_BoxPapers02.glb";
    public const string BoxPapers03Asset = BunkerPropsDir + "Kla_Tox_BoxPapers03.glb";
    public const string DeskClutterAAsset = BunkerPropsDir + "Kla_Tox_DeskClutterA.glb";
    public const string DeskClutterBAsset = BunkerPropsDir + "Kla_Tox_DeskClutterB.glb";
    public const string DeskClutterCAsset = BunkerPropsDir + "Kla_Tox_DeskClutterC.glb";
    public const string DeskClutterDAsset = BunkerPropsDir + "Kla_Tox_DeskClutterD.glb";
    public const string FolderPapersAsset = BunkerPropsDir + "Kla_Tox_FolderPapers.glb";
    public const string FloorMatMedAsset = BunkerPropsDir + "Kla_Tox_FloorMatMed.glb";
    public const string FloorMatLgAsset = BunkerPropsDir + "Kla_Tox_FloorMatLg.glb";
    public const string HighTechDebris01Asset = BunkerPropsDir + "Kla_Tox_HighTechDebris01.glb";
    public const string HighTechDebris02Asset = BunkerPropsDir + "Kla_Tox_HighTechDebris02.glb";
    public const string HighTechDebris03Asset = BunkerPropsDir + "Kla_Tox_HighTechDebris03.glb";
    public const string HighTechDebris04Asset = BunkerPropsDir + "Kla_Tox_HighTechDebris04.glb";
    public const string TileDebris01Asset = BunkerPropsDir + "Kla_Tox_TileDebris01.glb";
    public const string TileDebris02Asset = BunkerPropsDir + "Kla_Tox_TileDebris02.glb";
    public const string TileDebris03Asset = BunkerPropsDir + "Kla_Tox_TileDebris03.glb";
    public const string PaperDebris01Asset = BunkerPropsDir + "Kla_Tox_PaperDebris01.glb";
    public const string PaperDebris02Asset = BunkerPropsDir + "Kla_Tox_PaperDebris02.glb";
    public const string PaperDebris03Asset = BunkerPropsDir + "Kla_Tox_PaperDebris03.glb";
    public const string ElevatorLiftButtonAsset = BunkerPropsDir + "Kla_Tox_ElevatorLiftButton.glb";
    public const string FuseboxAsset = BunkerPropsDir + "Kla_Tox_Fusebox.glb";
    public const string SignElecAsset = BunkerPropsDir + "Kla_Tox_SignElec.glb";
    public const string SignSafety01Asset = BunkerPropsDir + "Kla_Tox_SignSafety01.glb";
    public const string SignSafety03Asset = BunkerPropsDir + "Kla_Tox_SignSafety03.glb";
    public const string Poster01Asset = BunkerPropsDir + "Kla_Tox_Poster01.glb";
    public const string Poster02Asset = BunkerPropsDir + "Kla_Tox_Poster02.glb";
    public const string Poster03Asset = BunkerPropsDir + "Kla_Tox_Poster03.glb";
    public const string Poster04Asset = BunkerPropsDir + "Kla_Tox_Poster04.glb";
    public const string BunkerMetalTableAsset = ToxicDir + "Kla_Tox_RustedMetalTable.glb";

    // Reusable sculpted solid 3D Cave Architecture Kit (Blender-sculpted, FO4 Cave Rock PBR, double-sided watertight)
    public const string CaveE0SculptedCavernAsset = CaveKitDir + "CaveE0_SculptedCavern.glb";
    public const string CaveE0WallRockPilesAsset = CaveKitDir + "CaveE0_WallRockPiles.glb";
    public const string CaveCliffWallAAsset = CaveKitDir + "CaveKit_CliffWall_A.glb";
    public const string CaveCliffWallBAsset = CaveKitDir + "CaveKit_CliffWall_B.glb";
    public const string CaveCliffWallCAsset = CaveKitDir + "CaveKit_CliffWall_C.glb";
    public const string CaveCliffCornerAAsset = CaveKitDir + "CaveKit_CliffCorner_A.glb";
    public const string CaveCliffCornerBAsset = CaveKitDir + "CaveKit_CliffCorner_B.glb";
    public const string CaveCliffRimAAsset = CaveKitDir + "CaveKit_CliffRim_A.glb";
    public const string CaveCliffRimBAsset = CaveKitDir + "CaveKit_CliffRim_B.glb";
    public const string CaveCliffRimCornerAsset = CaveKitDir + "CaveKit_CliffRimCorner.glb";
    public const string CaveMineBulkheadAsset = CaveKitDir + "CaveKit_MineBulkhead.glb";
    public const string CaveMineTimberBraceAsset = CaveKitDir + "CaveKit_MineTimberBrace.glb";
    public const string CaveMineShoringWallAsset = CaveKitDir + "CaveKit_MineShoringWall.glb";
    public const string CaveMineSupportPostAsset = CaveKitDir + "CaveKit_MineSupportPost.glb";
    public const string CaveWoodBridgeAsset = CaveKitDir + "CaveKit_WoodBridge.glb";
    public const string CaveWallPipeAsset = CaveKitDir + "CaveKit_WallPipe.glb";

    // Authentic FO4 Toxic Caves mod Elevation 0 hero storytelling props (excavator, walkways, mine shoring, concrete shaft, 3D floor stone slabs, cave-in debris)
    public const string ForkliftAsset = ToxicDir + "Kla_Tox_Forklift.glb";
    public const string LadderPitCollarAsset = ToxicDir + "Kla_Tox_LadderPitCollar.glb";
    public const string WoodWalkway01Asset = ToxicDir + "Kla_Tox_WoodWalkway01.glb";
    public const string WoodWalkway02Asset = ToxicDir + "Kla_Tox_WoodWalkway02.glb";
    public const string TimberPostAsset = ToxicDir + "Kla_Tox_TimberPost.glb";
    public const string TimberShoringAsset = ToxicDir + "Kla_Tox_TimberShoring.glb";
    public const string PlywoodBoardAsset = ToxicDir + "Kla_Tox_PlywoodBoard.glb";
    public const string FloorRockSlab01Asset = ToxicDir + "Kla_Tox_FloorRockSlab01.glb";
    public const string FloorRockSlab02Asset = ToxicDir + "Kla_Tox_FloorRockSlab02.glb";
    public const string CaveMoundRocks02Asset = ToxicDir + "Kla_Tox_CaveMoundRocks02.glb";
    public const string CaveMoundRocks04Asset = ToxicDir + "Kla_Tox_CaveMoundRocks04.glb";
    public const string CaveMoundMud04Asset = ToxicDir + "Kla_Tox_CaveMoundMud04.glb";
    public const string CaveRockM01Asset = ToxicDir + "Kla_Tox_CaveRockM01.glb";
    public const string CaveRockM02Asset = ToxicDir + "Kla_Tox_CaveRockM02.glb";
    public const string CaveRockM03Asset = ToxicDir + "Kla_Tox_CaveRockM03.glb";
    public const string BlastedBoulder01Asset = ToxicDir + "Kla_Tox_BlastedBoulder01.glb";
    public const string BlastedRubble01Asset = ToxicDir + "Kla_Tox_BlastedRubble01.glb";
    public const string BlastedRubble03Asset = ToxicDir + "Kla_Tox_BlastedRubble03.glb";
    public const string CaveBoulder01Asset = ToxicDir + "Kla_Tox_CaveBoulder01.glb";
    public const string CaveRubble01Asset = ToxicDir + "Kla_Tox_CaveRubble01.glb";
    public const string CollapseDebris01Asset = ToxicDir + "Kla_Tox_CollapseDebris01.glb";
    public const string CollapseRock01Asset = ToxicDir + "Kla_Tox_CollapseRock01.glb";
    public const string WoodCrate02Asset = ToxicDir + "Kla_Tox_WoodCrate02.glb";
    public const string OrangeCrateAsset = ToxicDir + "Kla_Tox_OrangeCrate.glb";
    public const string HoodedLampAsset = ToxicDir + "Kla_Tox_HoodedLamp.glb";

    public static string ModCellFloorAsset(int elevation) => $"{ToxicModCellDir}Kla_Tox_Mod_E{Math.Clamp(elevation, 0, 2)}_Floor.glb";
    public static string ModCellWallsAsset(int elevation) => $"{ToxicModCellDir}Kla_Tox_Mod_E{Math.Clamp(elevation, 0, 2)}_Walls.glb";
    public static string ModCellPropsAsset(int elevation) => $"{ToxicModCellDir}Kla_Tox_Mod_E{Math.Clamp(elevation, 0, 2)}_Props.glb";
    private const string PropsDir = "res://Assets/Klamath/Downtown/Props/";
    private const string MallDir = "res://Assets/Klamath/Mall/";
    private const string CanyonDir = "res://Assets/Klamath/Canyon/";
    private const string ArchDir = "res://Assets/Klamath/Downtown/Architecture/";

    // Authentic Toxic Cave v1.esp mod + Fallout 4 GLB assets
    public const string PowerGeneratorAsset = ToxicDir + "Kla_Tox_PowerGenerator.glb";
    public const string ElevatorCarAsset = ToxicDir + "Kla_Tox_ElevatorCar.glb";
    public const string ElevatorShaftAsset = ToxicDir + "Kla_Tox_ElevatorShaft.glb";
    public const string ElevatorDoorAsset = ToxicDir + "Kla_Tox_ElevatorDoor.glb";
    public const string ElevatorButtonAsset = ToxicDir + "Kla_Tox_ElevatorButton.glb";
    public const string ElectronicLockpickAsset = ToxicDir + "Kla_Tox_ElectronicLockpick.glb";
    public const string BunkerDoorAsset = ToxicDir + "Kla_Tox_BunkerDoor.glb";
    public const string MineAlcoveDoorAsset = ArchDir + "Kla_Door_WoodInterior.glb";
    public const string RobotPodAsset = ToxicDir + "Kla_Tox_RobotPod.glb";
    public const string ArmoryShelfAsset = ToxicDir + "Kla_Tox_ArmoryShelf.glb";
    public const string ComputerConsoleAsset = ToxicDir + "Kla_Tox_ComputerConsole.glb";
    public const string ServerTowerAsset = ToxicDir + "Kla_Tox_ServerTower.glb";
    public const string WallTerminalAsset = ToxicDir + "Kla_Tox_WallTerminal.glb";
    public const string BrokenMonitorAsset = ToxicDir + "Kla_Tox_BrokenMonitor.glb";
    public const string BrokenCubicleMonitorAsset = ToxicDir + "Kla_Tox_BrokenCubicleMonitor.glb";
    public const string WallVentFanAsset = ToxicDir + "Kla_Tox_WallVentFan.glb";
    public const string ExhaustFanUnitAsset = ToxicDir + "Kla_Tox_ExhaustFanUnit.glb";
    public const string MilitaryLockerAsset = PropsDir + "Kla_Prop_Locker.glb";
    public const string WallLockerAsset = MallDir + "Kla_Mall_WallLocker.glb";
    public const string MilitaryDeskAsset = ToxicDir + "Kla_Tox_MilitaryDesk.glb";
    public const string RustedMetalTableAsset = PropsDir + "Kla_Prop_LargeMetalTable.glb";
    public const string BunkerTableAsset = ToxicDir + "Kla_Tox_BunkerTable.glb";
    public const string OfficeChairAsset = ToxicDir + "Kla_Tox_OfficeChair.glb";
    public const string MetalLadderAsset = ToxicDir + "Kla_Tox_MetalLadder.glb";
    public const string CaveLadderHoleAsset = ToxicDir + "Kla_Tox_CaveLadderHole.glb";
    public const string SewerBrickPatchAsset = ToxicDir + "Kla_Tox_SewerBrickPatch.glb";
    public const string SewerDrainGrateAsset = ToxicDir + "Kla_Tox_SewerDrainGrate.glb";
    public const string WallConduitWireAsset = ToxicDir + "Kla_Tox_WallConduitWire.glb";
    public const string CaveRock01Asset = ToxicDir + "Kla_Tox_CaveRock01.glb";
    public const string CaveRockMoundAsset = ToxicDir + "Kla_Tox_CaveRockMound.glb";
    public const string RadBarrelClosedAsset = ToxicDir + "Kla_Tox_RadBarrelClosed.glb";
    public const string RadBarrelOpenAsset = ToxicDir + "Kla_Tox_RadBarrelOpen.glb";
    public const string RadWarningSignAsset = ToxicDir + "Kla_Tox_RadWarningSign.glb";
    public const string GlowingFungusAsset = ToxicDir + "Kla_Tox_GlowingFungus.glb";
    public const string GlowingEgg01Asset = ToxicDir + "Kla_Tox_GlowingEgg01.glb";
    public const string GlowingEgg02Asset = ToxicDir + "Kla_Tox_GlowingEgg02.glb";

    // Rule 2 reused validated Klamath/Mall/Canyon assets
    public const string OilDrum01Asset = PropsDir + "Kla_Prop_OilDrum01.glb";
    public const string OilDrum02Asset = PropsDir + "Kla_Prop_OilDrum02.glb";
    public const string OilDrumStack2Asset = PropsDir + "Kla_Prop_OilDrumStack2.glb";
    public const string OilDrumStack3Asset = MallDir + "Kla_Mall_OilDrumStack3.glb";
    public const string BrokenCratesSmAsset = PropsDir + "Kla_Prop_BrokenCrates_Sm.glb";
    public const string TableBrokenHalfAsset = PropsDir + "Kla_Prop_TableBrokenHalf.glb";
    public const string ManholeOpenAsset = MallDir + "Kla_Mall_ManholeOpen.glb";
    public const string CobblesAAsset = CanyonDir + "Kla_Canyon_Cobbles_A.glb";
    public const string CobblesBAsset = CanyonDir + "Kla_Canyon_Cobbles_B.glb";
    public const string PebblesAAsset = CanyonDir + "Kla_Canyon_Pebbles_A.glb";
    public const string PebblesBAsset = CanyonDir + "Kla_Canyon_Pebbles_B.glb";
    public const string DryScrubMoundAsset = CanyonDir + "Kla_Canyon_DryScrubMound.glb";

    public static bool IsKlamathToxicCavesMap(int mapId) => mapId == ToxicCavesMapId;

    private static uint HashSeed(int tile, int offset)
    {
        unchecked
        {
            uint h = (uint)tile * 2654435761u ^ (uint)offset * 2246822519u ^ 0x9E3779B9u;
            h ^= h >> 15;
            h *= 2246822519u;
            h ^= h >> 13;
            return h;
        }
    }

    public static string DoorAsset(string artName)
    {
        string s = KlamathCanyonCatalog.NormalizeStem(artName);
        if (s == "velev08") return ElevatorDoorAsset;
        if (s is "brndor01" or "brndor02") return BunkerDoorAsset;
        return MineAlcoveDoorAsset;
    }

    /// <summary>
    /// Resolves every verified Fallout 2 RPU scenery FRM/PID on <c>maps/klatoxcv.map</c> (Elevations 0, 1 and 2).
    /// </summary>
    public static KlamathToxicPropSpec? TryResolveScenery(string artName, int pid, int tile, int offset, int elevation)
    {
        string s = KlamathCanyonCatalog.NormalizeStem(artName);
        uint h = HashSeed(tile, offset);
        float yaw = (h % 360u) * (MathF.PI / 180f);
        float jitter = 0.92f + ((h >> 8) % 17u) * 0.01f;

        // --- 1. Technical Blockers, Black Edge Fillers & Light Sources ---
        if (pid == LightSourcePid)
            return new("", 0f, 0f, KlamathToxicPropCategory.LightSourceOnly, "Light Source");
        if (s is "block" or "black002" or "black003" or "elevstub")
            return new("", 0f, 0f, KlamathToxicPropCategory.SuppressOnly, "Technical Marker");

        // --- 2. Radioactive Goo Pools & Rising Toxic Steam ---
        if (s is "goop01" or "goop02" or "goop03" or "goop04")
            return new("", 1.48f * jitter, 0.02f, KlamathToxicPropCategory.RadioactiveGoo,
                "Radioactive Goo", yaw, SinkY: 0f, CastShadow: false);
        if (s == "steam01")
            return new("", 1.10f, 1.85f, KlamathToxicPropCategory.ToxicSteam,
                "Toxic Steam", yaw, SinkY: 0f, CastShadow: false);

        // --- 3. Nuclear Trefoil & Rusted Steel Barrels (Rules 1 & 2) ---
        if (s == "barrel6")
            return new(RadBarrelClosedAsset, 0.72f, 0.98f, KlamathToxicPropCategory.RadBarrelClosed,
                "Radioactive Metal Barrel", yaw, SinkY: 0.01f, SolidBlocker: true, BlockerShrink: 0.12f);
        if (s == "barrel7")
            return new(RadBarrelOpenAsset, 0.72f, 0.98f, KlamathToxicPropCategory.RadBarrelGoo,
                "Radioactive Goo Barrel", yaw, SinkY: 0.01f, SolidBlocker: true, BlockerShrink: 0.12f);
        if (s is "barrel2" or "barrel3" or "brl1000" or "brl2000")
        {
            string drum = ((h & 1u) == 0u || s == "barrel2") ? OilDrum01Asset : OilDrum02Asset;
            return new(drum, 0.70f, 0.96f, KlamathToxicPropCategory.SteelBarrel,
                "Metal Barrel", yaw, SinkY: 0.01f, SolidBlocker: true, BlockerShrink: 0.12f);
        }
        if (s == "barrel4")
            return new(OilDrumStack2Asset, 0.76f, 1.88f, KlamathToxicPropCategory.SteelBarrel,
                "Stacked Metal Barrels", yaw, SinkY: 0.01f, SolidBlocker: true, BlockerShrink: 0.12f);
        if (s == "barrel5")
            return new(OilDrumStack3Asset, 0.78f, 2.52f, KlamathToxicPropCategory.SteelBarrel,
                "Tall Stacked Metal Barrels", yaw, SinkY: 0.01f, SolidBlocker: true, BlockerShrink: 0.12f);

        // --- 4. Subterranean Brick Sewer Wall Patches & Barred Drainage Culverts (Elev 1) ---
        if (s is "sewer01" or "sewer02" or "sewer03")
            return new(SewerBrickPatchAsset, 1.65f, 1.65f, KlamathToxicPropCategory.SewerBrickPatch,
                "Sewer Brick Wall", YawRadians: 0f, SinkY: 0.02f, CastShadow: false, WallMounted: true);
        if (s is "sewer04" or "sewer05" or "sewer06")
            return new(SewerBrickPatchAsset, 1.65f, 1.65f, KlamathToxicPropCategory.SewerBrickPatch,
                "Sewer Brick Wall", YawRadians: MathF.PI * 0.5f, SinkY: 0.02f, CastShadow: false, WallMounted: true);
        if (s == "sewer08")
            return new(ManholeOpenAsset, 1.38f, 0.12f, KlamathToxicPropCategory.SewerFloorDrain,
                "Floor Sewer Drain", YawRadians: 0f, SinkY: 0.01f, CastShadow: false);
        if (s == "sewer09")
            return new(SewerDrainGrateAsset, 1.18f, 1.18f, KlamathToxicPropCategory.SewerDrainGrate,
                "Wall Sewer Drain", YawRadians: 0f, SinkY: 0.02f, CastShadow: false, WallMounted: true, MountHeightY: 0.52f);
        if (s == "sewer10")
            return new(SewerDrainGrateAsset, 1.18f, 1.18f, KlamathToxicPropCategory.SewerDrainGrate,
                "Wall Sewer Drain", YawRadians: MathF.PI * 0.5f, SinkY: 0.02f, CastShadow: false, WallMounted: true, MountHeightY: 0.52f);

        // --- 5. Cave Ladders & Lit Wall Torch ---
        if (s == "ladrdwn" || pid == LadderDownPid)
            return new(CaveLadderHoleAsset, 1.85f, 0.52f, KlamathToxicPropCategory.LadderDown,
                "Ladder Down", YawRadians: 0f, SinkY: 0.02f, CastShadow: false);
        if (s == "ladder" || pid == LadderUpPid)
            return new(MetalLadderAsset, 0.58f, 2.55f, KlamathToxicPropCategory.LadderUp,
                "Ladder Up", YawRadians: 0f, SinkY: 0.01f, CastShadow: true, WallMounted: true);
        if (s == "atorch1" || pid == WallTorchPid)
            return new("", 0.35f, 0.65f, KlamathToxicPropCategory.WallTorch,
                "Wall Torch", YawRadians: 0f, SinkY: 0f, CastShadow: false, WallMounted: true, MountHeightY: 1.55f);

        // --- 6. Pre-War Bunker Power Generator, Elevator Shaft & Sentry Bot Bay ---
        if (s == "power1" || pid == PowerGeneratorPid)
            return new(PowerGeneratorAsset, 2.38f, 2.35f, KlamathToxicPropCategory.PowerGenerator,
                "Power Generator", YawRadians: 0f, SinkY: 0.01f, SolidBlocker: true, BlockerShrink: 0.14f);
        if (s is "velev06" or "velev07")
            return new(ElevatorCarAsset, 2.18f, 2.65f, KlamathToxicPropCategory.ElevatorShaft,
                "Elevator Shaft", YawRadians: 0f, SinkY: 0.0f, CastShadow: true);
        if (s == "robcomp2")
            return new(RobotPodAsset, 1.32f, 2.18f, KlamathToxicPropCategory.RobotPod,
                "Robot Recharging Bay", YawRadians: -MathF.PI * 0.25f, SinkY: 0.01f, SolidBlocker: false);
        if (s == "robcomp3")
            return new(elevation == 2 ? FloorMatMedAsset : RobotPodAsset,
                elevation == 2 ? 1.65f : 1.20f,
                elevation == 2 ? 0.04f : 2.05f,
                KlamathToxicPropCategory.RobotPod,
                "Robot Recharging Bay", YawRadians: 0f, SinkY: 0.005f, SolidBlocker: false, CastShadow: elevation != 2);

        // --- 7. Bunker Computers, Monitors, Wall Vents, Bulletproof Glass & Wiring ---
        if (s == "glcomp02")
            return new(((h & 1u) == 0u) ? ConsoleBank01Asset : ServerTower02Asset, 0.88f, 2.05f, KlamathToxicPropCategory.ServerTower,
                "Computer Server Tower", YawRadians: 0f, SinkY: 0.01f, SolidBlocker: true, BlockerShrink: 0.10f);
        if (s == "bvs30")
            return new(ServerTowerAsset, 0.88f, 1.98f, KlamathToxicPropCategory.ServerTower,
                "Damaged Monitor Bank", YawRadians: -MathF.PI * 0.5f, SinkY: 0.01f, SolidBlocker: true, BlockerShrink: 0.10f);
        if (s is "bvs35" or "bvs47")
            return new(elevation == 2 ? MainframeConsoleAsset : ComputerConsoleAsset, 1.72f, 1.24f, KlamathToxicPropCategory.ComputerConsole,
                "Broken Computer Console", YawRadians: 0f, SinkY: 0.01f, SolidBlocker: true, BlockerShrink: 0.12f);
        if (s == "bvs44")
            return new(ComputerConsoleAsset, 1.48f, 1.28f, KlamathToxicPropCategory.ComputerConsole,
                "Power Control Computer", YawRadians: -MathF.PI * 0.5f, SinkY: 0.01f, SolidBlocker: true, BlockerShrink: 0.12f);
        if (s == "bvs32")
            return new(BrokenCubicleMonitorAsset, 0.92f, 1.32f, KlamathToxicPropCategory.BrokenMonitor,
                "Broken Monitor", YawRadians: 0f, SinkY: 0.01f, SolidBlocker: true, BlockerShrink: 0.14f);
        if (s is "bvs21" or "bvs23")
            return new(WallVentFanAsset, 0.84f, 0.84f, KlamathToxicPropCategory.WallVentFan,
                "Wall Vent Fan", YawRadians: -MathF.PI * 0.5f, SinkY: 0f, CastShadow: false, WallMounted: true, MountHeightY: 1.56f);
        if (s == "bvs24")
            return new(WallVentFanAsset, 0.84f, 0.84f, KlamathToxicPropCategory.WallVentFan,
                "Wall Vent Fan", YawRadians: 0f, SinkY: 0f, CastShadow: false, WallMounted: true, MountHeightY: 1.56f);
        if (s is "vwin01" or "vwin04")
            return new("", 0.88f, 1.28f, KlamathToxicPropCategory.BulletproofGlass,
                "Bulletproof Glass Window", YawRadians: 0f, SinkY: 0f, CastShadow: false, WallMounted: true, MountHeightY: 1.35f);
        if (s == "wire02")
            return new(elevation is 1 or 2 ? FuseboxAsset : WallConduitWireAsset,
                elevation is 1 or 2 ? 0.56f : 0.92f,
                elevation is 1 or 2 ? 0.82f : 0.42f,
                KlamathToxicPropCategory.WallWire,
                "Computer Wiring", YawRadians: 0f, SinkY: 0f, CastShadow: false, WallMounted: true, MountHeightY: 1.32f);

        // --- 8. Heavy Metal Armory Shelves (bigshlf1 along X, bigshlf2 along Z), Tables, Chairs & Crates ---
        if (s == "bigshlf1")
            return new(ArmoryShelfAsset, 2.24f, 2.02f, KlamathToxicPropCategory.ArmoryShelf,
                "Metal Armory Shelves", YawRadians: MathF.PI * 0.5f, SinkY: 0.01f, SolidBlocker: true, BlockerShrink: 0.14f);
        if (s == "bigshlf2")
            return new(ArmoryShelfAsset, 2.24f, 2.02f, KlamathToxicPropCategory.ArmoryShelf,
                "Metal Armory Shelves", YawRadians: 0f, SinkY: 0.01f, SolidBlocker: true, BlockerShrink: 0.14f);
        if (s == "tblrust1")
            return new(elevation == 2 ? BunkerMetalTableAsset : RustedMetalTableAsset, 1.66f, 0.80f, KlamathToxicPropCategory.Furniture,
                "Rusted Metal Table", YawRadians: 0f, SinkY: 0.01f, SolidBlocker: true, BlockerShrink: 0.14f);
        if (s == "tblrust3")
            return new(elevation == 2 ? BunkerMetalTableAsset : RustedMetalTableAsset, 1.66f, 0.80f, KlamathToxicPropCategory.Furniture,
                "Rusted Metal Table", YawRadians: elevation == 2 ? 0f : MathF.PI * 0.5f, SinkY: 0.01f, SolidBlocker: true, BlockerShrink: 0.14f);
        if (s == "bvs25")
            return new(BunkerTableAsset, 1.62f, 0.78f, KlamathToxicPropCategory.Furniture,
                "Damaged Bunker Table", YawRadians: 0f, SinkY: 0.01f, SolidBlocker: true, BlockerShrink: 0.14f);
        if (s == "table3")
            return new(TableBrokenHalfAsset, 1.15f, 0.76f, KlamathToxicPropCategory.Furniture,
                "Broken Wooden Table", YawRadians: 0.55f, SinkY: 0.02f, SolidBlocker: true, BlockerShrink: 0.16f);
        if (s == "chair7")
            return new(OfficeChairAsset, 0.62f, 0.96f, KlamathToxicPropCategory.Furniture,
                "Old Office Chair", YawRadians: MathF.PI * 0.5f, SinkY: 0.01f, SolidBlocker: false);
        if (s is "bvs37" or "bvs38")
            return new(OfficeChairAsset, 0.62f, 0.96f, KlamathToxicPropCategory.Furniture,
                "Ruined Office Chair", YawRadians: MathF.PI, SinkY: 0.01f, SolidBlocker: false);
        if (s is "boxes2" or "boxes3" or "boxes4")
            return new(BrokenCratesSmAsset, 0.98f, 0.86f, KlamathToxicPropCategory.Clutter,
                "Wooden Crates", YawRadians: (h % 4u) * (MathF.PI * 0.5f), SinkY: 0.015f, SolidBlocker: true, BlockerShrink: 0.14f);

        // --- 9. Glowing Gecko Egg Shells (MREGGS1/3/4/8 on Elev 1) ---
        if (s is "mreggs1" or "mreggs3" or "mreggs4" or "mreggs8")
        {
            string eggAsset = (s is "mreggs1" or "mreggs8") ? GlowingEgg01Asset : GlowingEgg02Asset;
            return new(eggAsset, 0.66f * jitter, 0f, KlamathToxicPropCategory.GlowingEgg,
                "Glowing Egg Shell", yaw, SinkY: 0.02f, CastShadow: false);
        }

        // --- 10. Authentic FO4 Cave Boulders, Rock Mounds & Wall-Foot Rubble (Elev 0 — zero pitch-black river rocks!) ---
        if (s is "rock03" or "rock06")
            return new((h & 1u) == 0u ? CaveMoundRocks02Asset : CaveMoundRocks04Asset, 1.48f * jitter, 0.54f,
                KlamathToxicPropCategory.CaveRock, "Cave Rocks", yaw, SinkY: 0.08f, SolidBlocker: false, CastShadow: true);
        if (s is "rock01" or "rock02" or "rock04" or "rock05")
        {
            string rAsset = (s is "rock01" or "rock04")
                ? (((h & 1u) == 0u) ? CaveRockM01Asset : CaveRockM02Asset)
                : (((h & 1u) == 0u) ? BlastedRubble01Asset : BlastedRubble03Asset);
            return new(rAsset, (s is "rock01" or "rock04" ? 1.08f : 1.18f) * jitter, 0.34f, KlamathToxicPropCategory.CaveRock,
                "Cave Rocks", yaw, SinkY: 0.05f, SolidBlocker: false, CastShadow: true);
        }
        if (s is "eggs6" or "eggs7")
            return new(((h & 1u) == 0u) ? BlastedRubble01Asset : BlastedRubble03Asset, 0.78f * jitter, 0.14f,
                KlamathToxicPropCategory.Pebbles, "Small Rocks", yaw, SinkY: 0.03f, CastShadow: false);
        if (s is "weed02" or "weed04" or "weed07" or "weed25" or "bush3")
            return new(BlastedRubble03Asset, 0.92f * jitter, 0.20f, KlamathToxicPropCategory.EntranceScrub,
                "Desert Scrub", yaw, SinkY: 0.04f, CastShadow: false);
        if (s is "weed19" or "weed20" or "weed21" or "weed22" or "weed23")
            return new(BlastedRubble01Asset, 0.72f * jitter, 0.12f, KlamathToxicPropCategory.Pebbles,
                "Dirt Pile", yaw, SinkY: 0.03f, CastShadow: false);

        return null;
    }
}
