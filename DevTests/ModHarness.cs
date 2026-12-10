using System;
using System.Collections.Generic;
using RimWorld;
using RimWorldDevTests;
using UnityEngine;
using Verse;

namespace BetterLookingOverlays.DevTests;

public sealed class ModHarness : HarnessSettings
{
    public override string DisplayName => "Better Looking Overlays";
    public override string ArgPrefix => "blo";
    public override string PackageId => "kylemhb.betterlookingoverlays";
    public override Type ProductionType => typeof(BetterLookingOverlaysMod);
    public override string IdentityPrefix => "BloTest-";
    public override string EvidenceFolder => "BetterLookingOverlaysTests";
    public override string ColonyName => "Overlay Test Colony";
    public override string[] RuntimeFolders => new[] { "About", "1.6", "1.7", "Defs", "Patches", "Languages", "Textures", "Extras" };
    public override string[] RuntimeFiles => new[] { "LoadFolders.xml" };
    // Any error the mod logs fails the run: a drawing mod that throws in a per-frame patch spams the log and hides the overlay.
    public override bool FailOnModErrors => true;

    public override IEnumerable<Batch> CreateBatches() => new Batch[]
    {
        new PatchesBatch(), new LookBatch(), new HomeAreaBatch(), new SettingsWindowBatch(), new TimingBatch(), new BehaviourBatch(),
        // Films the Workshop footage; run on its own with --record, never under run-all.
        new ShowcaseBatch(), new PreviewBatch(),
        // Needs Build Coverage Preview loaded: run on its own with --mods coveragepreview, never under run-all.
        new CoveragePreviewBatch(),
    };

    // The look batches are showcases (their own camera, no progress panel over the screenshots) and take long: they run
    // under run-all like any other, in this order.
    public override IEnumerable<string> RunAll => new[] { "blo-patches", "blo-look", "blo-home-area", "blo-settings-window", "blo-timing", "blo-behaviour" };

    // Drawing a batch asks for every frame (an area marked for draw, a preview ring), run from the harness's own frame hook.
    public static Action FrameHook;
    public override void OnFrame() => FrameHook?.Invoke();

    // The shared perf batch profiles a bare colony unless this puts the mod's drawing on screen. A home area over the
    // map drawn every frame (as when its designator is selected), a few stockpiles and growing zones, and one large
    // growing zone selected, so the Update view in the Dubs screenshot shows the paths a player pays for.
    public override IEnumerable<Wait> PerfSetup(BatchContext context)
    {
        Map map = context.Map;
        Kit.RemoveStartingColonists(context);
        Find.PlaySettings.showZones = true;
        Area home = map.areaManager.Home;
        foreach (IntVec3 c in map.AllCells) home[c] = c.x > 1 && c.z > 1 && c.x < map.Size.x - 2 && c.z < map.Size.z - 2;
        FrameHook = () => home.MarkForDraw();

        int third = map.Size.x / 3;
        Zone selected = null;
        for (int i = 0; i < 3; i++)
        {
            var growing = new Zone_Growing(map.zoneManager);
            map.zoneManager.RegisterZone(growing);
            foreach (IntVec3 c in new CellRect(3 + i * third, 3, third - 6, third - 6)) if (Zoneable(map, c)) growing.AddCell(c);
            var stockpile = new Zone_Stockpile(StorageSettingsPreset.DefaultStockpile, map.zoneManager);
            map.zoneManager.RegisterZone(stockpile);
            foreach (IntVec3 c in new CellRect(3 + i * third, third + 3, third - 6, third / 2)) if (Zoneable(map, c)) stockpile.AddCell(c);
            selected ??= growing;
        }
        Find.Selector.Select(selected, playSound: false, forceDesignatorDeselect: false);
        Find.CameraDriver.SetRootPosAndSize(new Vector3(map.Size.x / 2f, 0f, map.Size.z / 2f), 40f);
        context.Setup("Developer drew a home area over the map every frame, added 3 growing zones and 3 stockpiles, and selected a growing zone"); // not translated
        yield break;
    }

    // Zone.AddCell logs an error over a wall or anything else that cannot share a cell with a zone.
    private static bool Zoneable(Map map, IntVec3 c)
    {
        if (map.zoneManager.ZoneAt(c) != null) return false;
        foreach (Thing t in map.thingGrid.ThingsListAtFast(c)) if (!t.def.CanOverlapZones) return false;
        return true;
    }

    // Settings and debug flags are process-wide and outlive the colony: put the shipped look back after every batch.
    public override void OnBatchEnd()
    {
        FrameHook = null;
        OverlayProbe.ResetSettings();
        Verse.DebugViewSettings.drawRegions = false;
        Verse.DebugViewSettings.drawRegionTraversal = false;
    }
}
