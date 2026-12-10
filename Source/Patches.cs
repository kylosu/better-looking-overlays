using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BetterLookingOverlays;

// The one common point every field-edge overlay goes through: radius rings, placement previews,
// pens, room highlights and the selected zone. Priority.First so TD Enhancement Pack's prefix on the
// same method is skipped when we draw (Harmony skips later prefixes once one returns false).
[HarmonyPatch(typeof(GenDraw), nameof(GenDraw.DrawFieldEdges),
    new[] { typeof(List<IntVec3>), typeof(Color), typeof(float?), typeof(HashSet<IntVec3>), typeof(int) })]
public static class GenDraw_DrawFieldEdges_Patch
{
    [HarmonyPriority(Priority.First)]
    public static bool Prefix(List<IntVec3> cells, Color color, float? altOffset, HashSet<IntVec3> ignoreBorderCells, int renderQueue)
    {
        // Debug overlays and other mods' opt-out scopes keep vanilla; the only caller passing
        // altOffset or ignoreBorderCells (substructure footprints) does too.
        if (VanillaOverlayOptOut.IsActive || altOffset.HasValue || ignoreBorderCells != null || cells == null)
        {
            return true;
        }
        Map map = Find.CurrentMap;
        if (map == null)
        {
            return true;
        }

        Zone selectedZone = Find.Selector.SelectedZone;
        if (selectedZone != null && selectedZone.Map == map && cells == selectedZone.Cells)
        {
            if (ZonePatterns.IsVanilla(selectedZone))
            {
                return true;
            }
            // With the highlight on, the zone's pattern is drawn again in the line's colour, under the line.
            FillPattern pattern = ZonePatterns.SelectedPatternFor(selectedZone);
            Color lineColor = OverlayTextures.SelectedLineColor(selectedZone.color);
            float y = AltitudeLayer.Zone.AltitudeFor(2f);
            int queue = SectionLayer_ZoneBorders.RenderQueue + 1;
            float fillAlpha = pattern == FillPattern.None ? 0f : ZonePatterns.SelectedAlpha;
            float radius = BetterLookingOverlaysMod.Settings.ZoneCornerRadius;
            Texture2D fillTexture = pattern == FillPattern.None ? null : PatternTextures.For(pattern);
            // An unchanged zone draws from the cached meshes without hashing its cells every frame.
            FieldEdgeDrawer.ShapeHandle handle = SelectedZoneShapes.HandleFor(selectedZone, out int version);
            if (!FieldEdgeDrawer.TryDrawCached(handle, version, lineColor, OverlayTextures.SelectedZoneDepth, OverlayTextures.SelectedLineGlow,
                    y, queue, fillAlpha, radius, fillTexture: fillTexture))
            {
                FieldEdgeDrawer.Draw(cells, map, lineColor, OverlayTextures.SelectedZoneDepth, OverlayTextures.SelectedLineGlow, y, queue,
                    fillAlpha, radius, handle, version, fillTexture: fillTexture);
            }
            return false;
        }

        OverlayLook.Draw(cells, map, color, renderQueue);
        return false;
    }
}

// One shape handle per zone, for the selected-zone draw. The cell patches bump the version on every change; the
// cell count is checked too, in case another mod edits zone.cells directly.
public static class SelectedZoneShapes
{
    private class State
    {
        public readonly FieldEdgeDrawer.ShapeHandle handle = new FieldEdgeDrawer.ShapeHandle();
        public int version;
        public int count = -1;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Zone, State> states =
        new System.Runtime.CompilerServices.ConditionalWeakTable<Zone, State>();

    public static FieldEdgeDrawer.ShapeHandle HandleFor(Zone zone, out int version)
    {
        State state = states.GetOrCreateValue(zone);
        if (state.count != zone.cells.Count)
        {
            state.count = zone.cells.Count;
            state.version++;
        }
        version = state.version;
        return state.handle;
    }

    public static void Invalidate(Zone zone)
    {
        if (states.TryGetValue(zone, out State state))
        {
            state.version++;
        }
    }
}

// The look of every overlay that is not a zone or an area. Shared by field edges and radius rings.
public static class OverlayLook
{
    private const float Depth = OverlayTextures.ZoneBorderWidth + OverlayTextures.ZoneGlowWidth;

    // Vanilla's per-colour altitude jitter, so overlapping overlays of different colours keep their order.
    private static float Altitude(Color color) =>
        AltitudeLayer.MetaOverlays.AltitudeFor() + Rand.ValueSeeded(color.ToOpaque().GetHashCode()) * Altitudes.AltInc / 10f;

    // Same look as an unselected zone: border, inward glow and a faint fill.
    public static void Draw(List<IntVec3> cells, Map map, Color color, int renderQueue,
        FieldEdgeDrawer.ShapeHandle handle = null)
    {
        FieldEdgeDrawer.Draw(cells, map, OverlayTextures.Mute(color), Depth, OverlayTextures.ZoneBorderGlow, Altitude(color),
            renderQueue, BetterLookingOverlaysMod.Settings.overlayFill, 0f, handle);
    }

    public static bool TryDrawCached(FieldEdgeDrawer.ShapeHandle handle, Color color, int renderQueue)
    {
        return FieldEdgeDrawer.TryDrawCached(handle, 0, OverlayTextures.Mute(color), Depth, OverlayTextures.ZoneBorderGlow,
            Altitude(color), renderQueue, BetterLookingOverlaysMod.Settings.overlayFill);
    }
}

// A radius ring has the same shape wherever it is centred, so rings are cached by their cell count and a ring
// drawn every frame (a turret or ability range) costs no hashing. Rings with a predicate, or touching the map edge
// (where vanilla's edge handling makes the shape depend on the position), take the normal path.
[HarmonyPatch(typeof(GenDraw), nameof(GenDraw.DrawRadiusRing),
    new[] { typeof(IntVec3), typeof(float), typeof(Color), typeof(System.Func<IntVec3, bool>) })]
public static class GenDraw_DrawRadiusRing_Patch
{
    private const int DefaultRenderQueue = 2900;

    private class Ring
    {
        public readonly List<IntVec3> offsets = new List<IntVec3>();
        public readonly FieldEdgeDrawer.ShapeHandle handle = new FieldEdgeDrawer.ShapeHandle();
        public int minOffsetX = int.MaxValue;
        public int minOffsetZ = int.MaxValue;
        public int extent;
    }

    private static readonly Dictionary<int, Ring> rings = new Dictionary<int, Ring>();
    private static readonly List<IntVec3> scratch = new List<IntVec3>();

    [HarmonyPriority(Priority.First)]
    public static bool Prefix(IntVec3 center, float radius, Color color, System.Func<IntVec3, bool> predicate)
    {
        Map map = Find.CurrentMap;
        // Vanilla reports an oversized radius itself.
        if (VanillaOverlayOptOut.IsActive || predicate != null || map == null || radius > GenRadial.MaxRadialPatternRadius)
        {
            return true;
        }
        int count = GenRadial.NumCellsInRadius(radius);
        if (!rings.TryGetValue(count, out Ring ring))
        {
            ring = new Ring();
            for (int i = 0; i < count; i++)
            {
                IntVec3 o = GenRadial.RadialPattern[i];
                ring.offsets.Add(o);
                ring.minOffsetX = Mathf.Min(ring.minOffsetX, o.x);
                ring.minOffsetZ = Mathf.Min(ring.minOffsetZ, o.z);
                ring.extent = Mathf.Max(ring.extent, Mathf.Max(Mathf.Abs(o.x), Mathf.Abs(o.z)));
            }
            rings[count] = ring;
        }

        // Strictly inside the map, so the shape key never depends on the position.
        bool interior = center.x - ring.extent >= 1 && center.z - ring.extent >= 1
            && center.x + ring.extent <= map.Size.x - 2 && center.z + ring.extent <= map.Size.z - 2;
        if (interior)
        {
            ring.handle.minX = center.x + ring.minOffsetX;
            ring.handle.minZ = center.z + ring.minOffsetZ;
            if (OverlayLook.TryDrawCached(ring.handle, color, DefaultRenderQueue))
            {
                return false;
            }
            scratch.Clear();
            for (int i = 0; i < count; i++)
            {
                scratch.Add(center + ring.offsets[i]);
            }
        }
        else
        {
            scratch.Clear();
            for (int i = 0; i < count; i++)
            {
                IntVec3 c = center + ring.offsets[i];
                if (c.InBounds(map))
                {
                    scratch.Add(c);
                }
            }
        }
        OverlayLook.Draw(scratch, map, color, DefaultRenderQueue, interior ? ring.handle : null);
        return false;
    }
}

// Areas draw through CellBoolDrawer, not DrawFieldEdges, so they need their own takeover.
// Vanilla's MarkForDraw only sets wantDraw; the draw happens here, in Update. Hover widgets
// (allowed area selectors, the expand/clear gizmo menus) mark the area from OnGUI, after the
// frame has rendered, so drawing at the mark would miss the frame.
[HarmonyPatch(typeof(Area), nameof(Area.AreaUpdate))]
public static class Area_AreaUpdate_Patch
{
    private static readonly AccessTools.FieldRef<Area, CellBoolDrawer> drawerRef =
        AccessTools.FieldRefAccess<Area, CellBoolDrawer>("drawer");
    private static readonly AccessTools.FieldRef<CellBoolDrawer, bool> wantDrawRef =
        AccessTools.FieldRefAccess<CellBoolDrawer, bool>("wantDraw");

    [HarmonyPriority(Priority.First)]
    public static bool Prefix(Area __instance)
    {
        CellBoolDrawer drawer = drawerRef(__instance);
        if (drawer != null && wantDrawRef(drawer))
        {
            wantDrawRef(drawer) = false;
            AreaOutlines.Draw(__instance);
        }
        return false;
    }
}

// Vanilla dirties only the edited cell's section. A border also depends on the neighbours' zone,
// so an edit on a section edge must regenerate the section next door too.
[HarmonyPatch(typeof(Zone), nameof(Zone.AddCell))]
public static class Zone_AddCell_Patch
{
    public static void Postfix(Zone __instance, IntVec3 c)
    {
        __instance.Map?.mapDrawer.MapMeshDirty(c, MapMeshFlagDefOf.Zone, true, false);
        FloorLabels.Invalidate(__instance);
        SelectedZoneShapes.Invalidate(__instance);
    }
}

// Prefix rather than postfix: removing the last cell deregisters the zone, which drops its map.
[HarmonyPatch(typeof(Zone), nameof(Zone.RemoveCell))]
public static class Zone_RemoveCell_Patch
{
    public static void Prefix(Zone __instance, IntVec3 c)
    {
        __instance.Map?.mapDrawer.MapMeshDirty(c, MapMeshFlagDefOf.Zone, true, false);
        FloorLabels.Invalidate(__instance);
        SelectedZoneShapes.Invalidate(__instance);
    }
}
