using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorldDevTests;
using UnityEngine;
using Verse;

namespace BetterLookingOverlays.DevTests;

// A home area over a whole 250x250 map, whose fill merges into a few rectangles, and a checkerboard one that cannot merge,
// whose outline passes 65k vertices and so needs 32-bit indices (the spec's open question; the fallback is chunking). Also times the rebuild and the per-frame draw
// against the spec's budgets, and takes screenshots of the whole-map area and of one that leaves the border cells out.
public sealed class HomeAreaBatch : Batch
{
    private const int MapCells = 250;
    // Spec, "Testing seams": full-map home area rebuild < 30 ms; per-frame draw no more than vanilla's.
    private const double RebuildBudgetMs = 30.0;

    public override string Id => "blo-home-area"; // not translated
    public override bool IsShowcase => true;
    public override int MapSize => MapCells;
    public override TimeSpan WallLimit => TimeSpan.FromMinutes(10);
    public override int SegmentCount => 1;
    public override IReadOnlyList<PlannedCase> Plan { get; } = new[]
    {
        new PlannedCase("homearea.whole-map-renders", Levels.Evidence),
        new PlannedCase("homearea.inset-map-renders", Levels.Evidence),
        new PlannedCase("homearea.checkerboard-32bit", Levels.Evidence),
        new PlannedCase("perf.home-area-rebuild", Levels.Mechanical),
        new PlannedCase("perf.home-area-draw", Levels.Mechanical),
    };

    public override IEnumerable<Wait> Segment(int index, BatchContext ctx)
    {
        var map = ctx.Map;
        Kit.RemoveStartingColonists(ctx);
        bool showZones = Find.PlaySettings.showZones;
        Area home = map.areaManager.Home;
        try
        {
            Find.PlaySettings.showZones = true;
            ModHarness.FrameHook = () => home.MarkForDraw();
            OverlayProbe.ClearCache();

            // ---- the whole map ----------------------------------------------------------------------------------------
            foreach (IntVec3 c in map.AllCells) home[c] = true;
            ctx.Setup($"Developer set every one of the map's {map.Size.x}x{map.Size.z} cells in the home area"); // not translated
            Find.CameraDriver.SetRootPosAndSize(new Vector3(map.Size.x / 2f, 0f, map.Size.z / 2f), 45f);
            var shots = new List<string>();
            foreach (var w in OverlayProbe.Shoot(ctx, "home-whole-map", shots, 20)) yield return w;
            var (maxVerts, wide) = OverlayProbe.LargestMesh();
            int drawn = OverlayProbe.UsedThisFrame(within: 3);
            var whole = ctx.Begin("homearea.whole-map-renders").Evidence("screenshot " + string.Join(", ", shots)) // not translated
                .Observe("cachedMeshes", OverlayProbe.CachedMeshes).Observe("meshesDrawnRecently", drawn)
                .Observe("largestMeshVertices", maxVerts).Observe("uses32BitIndices", wide);
            whole.Step(shots.Count == 1, "the whole-map home area was photographed");
            whole.Step(drawn >= 1, "the mod's drawer drew something for a home area over every cell");
            whole.Step(maxVerts < 1000, $"the fill merged into rectangles instead of a quad per cell (largest mesh {maxVerts} vertices)");
            whole.Step(!wide || maxVerts > 65000, "only a mesh over 65k vertices uses 32-bit indices");
            whole.Conclude();

            // ---- everything but the outermost ring of cells -----------------------------------------------------------
            foreach (IntVec3 c in map.AllCells) home[c] = c.x > 0 && c.z > 0 && c.x < map.Size.x - 1 && c.z < map.Size.z - 1;
            OverlayProbe.ClearCache();
            shots = new List<string>();
            foreach (var w in OverlayProbe.Shoot(ctx, "home-inset-map", shots, 20)) yield return w;
            (maxVerts, wide) = OverlayProbe.LargestMesh();
            drawn = OverlayProbe.UsedThisFrame(within: 3);
            var inset = ctx.Begin("homearea.inset-map-renders").Evidence("screenshot " + string.Join(", ", shots)) // not translated
                .Observe("meshesDrawnRecently", drawn).Observe("largestMeshVertices", maxVerts).Observe("uses32BitIndices", wide);
            inset.Step(shots.Count == 1, "the inset home area was photographed");
            inset.Step(drawn >= 1, "the mod's drawer drew the area");
            inset.Step(maxVerts < 65000 && !wide, $"the merged fill and the outline fit 16-bit indices (largest {maxVerts}, 32-bit {wide})");
            inset.Conclude();

            // ---- a checkerboard: no two cells merge, and the outline passes 65k vertices ----------------------------------
            foreach (IntVec3 c in map.AllCells) home[c] = ((c.x + c.z) & 1) == 0;
            OverlayProbe.ClearCache();
            shots = new List<string>();
            foreach (var w in OverlayProbe.Shoot(ctx, "home-checkerboard", shots, 20)) yield return w;
            (maxVerts, wide) = OverlayProbe.LargestMesh();
            drawn = OverlayProbe.UsedThisFrame(within: 3);
            var checker = ctx.Begin("homearea.checkerboard-32bit").Evidence("screenshot " + string.Join(", ", shots)) // not translated
                .Observe("meshesDrawnRecently", drawn).Observe("largestMeshVertices", maxVerts).Observe("uses32BitIndices", wide);
            checker.Step(shots.Count == 1, "the checkerboard home area was photographed");
            checker.Step(drawn >= 1, "the mod's drawer drew the area");
            checker.Step(maxVerts > 65000 && wide, $"a mesh over 65k vertices uses 32-bit indices (largest {maxVerts}, 32-bit {wide})");
            checker.Conclude();
            foreach (IntVec3 c in map.AllCells) home[c] = c.x > 0 && c.z > 0 && c.x < map.Size.x - 1 && c.z < map.Size.z - 1;

            // ---- timing: rebuild and draw of a map-sized area -----------------------------------------------------------
            var cells = home.ActiveCells.ToList();
            Color colour = home.Color;
            Texture2D texture = OverlayTextures.ZoneBorderFor(LineStyle.Solid);
            float y = AltitudeLayer.MapDataOverlay.AltitudeFor();
            float fill = OverlayProbe.Settings.areaFill;

            var rebuild = ctx.Begin("perf.home-area-rebuild");
            var samples = new List<double>();
            for (int i = 0; i < 7; i++)
            {
                OverlayProbe.ClearCache();
                var watch = Stopwatch.StartNew();
                FieldEdgeDrawer.Draw(cells, map, colour, 0.64f, texture, y, 3650, fill, 0f);
                watch.Stop();
                samples.Add(watch.Elapsed.TotalMilliseconds);
            }
            samples.Sort();
            double median = samples[samples.Count / 2];
            rebuild.Expect("rebuildMs", "< " + RebuildBudgetMs).Observe("cells", cells.Count).Observe("rebuildMsMedian", median)
                .Observe("rebuildMsWorst", samples[samples.Count - 1])
                .Evidence("The first draw of an area builds its outline and fill meshes; each of 7 samples cleared the cache first and timed that one call.") // not translated
                .Check(median < RebuildBudgetMs, $"a {map.Size.x}x{map.Size.z} home area rebuilds in {median:0.0} ms, budget {RebuildBudgetMs} ms"); // not translated

            // The cached draw of the same area, against vanilla's CellBoolDrawer draw of it. The mod's area state skips a second
            // call in one frame, so its frame marker is cleared before each timed call.
            var draw = ctx.Begin("perf.home-area-draw");
            var areaUpdate = AccessTools.Method(typeof(Area), nameof(Area.AreaUpdate));
            var states = AccessTools.Field(typeof(AreaOutlines), "states").GetValue(null);
            var stateOf = AccessTools.Method(states.GetType(), "GetOrCreateValue");
            var lastDrawn = AccessTools.Field(stateOf.ReturnType, "lastDrawnFrame");
            Action oneFrame = () =>
            {
                lastDrawn.SetValue(stateOf.Invoke(states, new object[] { home }), -1);
                home.MarkForDraw();
                home.AreaUpdate();
            };
            var cost = PerfTiming.PatchCost(areaUpdate, oneFrame, calls: 40);
            cost.Report(draw, 1, "one frame of the whole-map home area");
            draw.Expect("patchedMsPerCall", "<= unpatchedMsPerCall");
            // Timing noise: allow a small absolute margin on top of vanilla's cost.
            draw.Check(cost.PatchedMsPerCall <= cost.UnpatchedMsPerCall + 0.05,
                $"the mod's per-frame draw ({cost.PatchedMsPerCall:0.000} ms) costs more than vanilla's ({cost.UnpatchedMsPerCall:0.000} ms)"); // not translated
        }
        finally
        {
            ModHarness.FrameHook = null;
            foreach (IntVec3 c in home.ActiveCells.ToList()) home[c] = false;
            OverlayProbe.ClearCache();
            Find.PlaySettings.showZones = showZones;
            ctx.Setup("Developer emptied the home area and cleared the mod's mesh cache"); // not translated
        }
    }
}
