using System.Collections.Generic;
using UnityEngine;

namespace BetterLookingOverlays;

// Answers "is this cell part of the shape?" for the outline builder. Cells off the map count as inside,
// so no edge is drawn along the map boundary, as vanilla does.
public abstract class CellShape
{
    public abstract bool Inside(int x, int z);
}

// Builds the outline as one mitred trapezoid per open cell side. Each corner's shape depends only on the
// 2x2 neighbourhood, so there is no loop tracing, section seams match, and neighbouring trapezoids share
// their mitre diagonals exactly, so translucent strips never overlap and double up.
// Per-side U layout (line patterns and, after them, rounded corners rely on it): on every open side U runs 0 at
// corner A to 1 at corner B, whatever the cell. So a pattern depends only on the cell and matches across section
// seams, and U is exactly 0 and 1 at the cell corners, so patterns centre on the corners and stay closed there.
// The strip sits inside the shape: from the cell edge (V = 0) inward by `depth` (V = 1).
// Rounded corners: a convex corner's two trapezoids end `radius` short of the corner and an arc piece joins them
// (AddCornerArc). U on the arc is the distance from the corner, so the patterns stay symmetric about it.
public static class OutlineGeometry
{
    // Radius of a rounded convex corner, in cells. A side keeps 1 - 2 * radius of straight run.
    public const float CornerRadius = 0.3f;
    private const int ArcSegments = 8;

    // North, east, south, west outward normals; the edge tangent is the normal rotated clockwise.
    private static readonly int[] NormalX = { 0, 1, 0, -1 };
    private static readonly int[] NormalZ = { 1, 0, -1, 0 };

    // radius > 0 rounds every convex corner; concave corners and straight runs are unchanged.
    public static void AddCellEdges(CellShape shape, int x, int z, float depth, float y, Vector3 origin,
        List<Vector3> verts, List<Vector3> uvs, List<int> tris, float radius = 0f)
    {
        for (int side = 0; side < 4; side++)
        {
            int nx = NormalX[side];
            int nz = NormalZ[side];
            if (shape.Inside(x + nx, z + nz))
            {
                continue;
            }

            int ex = nz;
            int ez = -nx;

            // Cell-corner endpoints of this side: A at the -e end, B at the +e end.
            float midX = x + 0.5f + nx * 0.5f;
            float midZ = z + 0.5f + nz * 0.5f;
            Vector3 a = new Vector3(midX - ex * 0.5f, y, midZ - ez * 0.5f) - origin;
            Vector3 b = new Vector3(midX + ex * 0.5f, y, midZ + ez * 0.5f) - origin;
            Vector3 normal = new Vector3(nx, 0f, nz);
            Vector3 along = new Vector3(ex, 0f, ez);

            int tA = CornerKind(shape, x, z, nx, nz, -ex, -ez);
            int tB = CornerKind(shape, x, z, nx, nz, ex, ez);
            bool roundA = radius > 0f && tA == 1;
            bool roundB = radius > 0f && tB == 1;

            Vector3 aInner = a - depth * CornerOffset(nx, nz, -ex, -ez, tA);
            Vector3 bInner = b - depth * CornerOffset(nx, nz, ex, ez, tB);
            Vector3 corner = b;
            float uA = 0f;
            float uB = 1f;
            if (roundA)
            {
                a += along * radius;
                uA = radius;
                // A strip thinner than the radius ends square, straight in from the arc's end.
                if (depth < radius)
                {
                    aInner = a - depth * normal;
                }
            }
            if (roundB)
            {
                b -= along * radius;
                uB = 1f - radius;
                if (depth < radius)
                {
                    bInner = b - depth * normal;
                }
            }

            int start = verts.Count;
            verts.Add(a);
            verts.Add(b);
            verts.Add(bInner);
            verts.Add(aInner);
            uvs.Add(new Vector3(uA, 0f, 0f));
            uvs.Add(new Vector3(uB, 0f, 0f));
            uvs.Add(new Vector3(uB, 1f, 0f));
            uvs.Add(new Vector3(uA, 1f, 0f));
            tris.Add(start);
            tris.Add(start + 1);
            tris.Add(start + 2);
            tris.Add(start);
            tris.Add(start + 2);
            tris.Add(start + 3);

            // One arc per corner: every convex corner is the B end of exactly one of its two sides.
            if (roundB)
            {
                AddCornerArc(normal, along, corner, depth, radius, verts, uvs, tris);
            }
        }
    }

    // The rounded convex corner between a side (outward normal n) and the side at its +e end (outward normal e).
    // The arc is centred radius in from both sides and runs from the n-side's end to the e-side's end.
    // A strip deeper than the radius collapses to the mitre's inner corner, so the arc is a triangle fan to it;
    // a thinner strip follows the arc as a ring. Both reuse the trapezoids' end vertices, so the joins have
    // no gap or overlap.
    // U on the arc is the distance from the corner along a side (radius at both ends, 0 in the middle),
    // which is how the straight sides run, so patterns stay closed around the corner and symmetric about it.
    private static void AddCornerArc(Vector3 n, Vector3 e, Vector3 corner, float depth, float radius,
        List<Vector3> verts, List<Vector3> uvs, List<int> tris)
    {
        Vector3 centre = corner - radius * (n + e);
        bool ring = depth < radius;
        Vector3 mitreInner = corner - depth * (n + e);
        for (int k = 0; k < ArcSegments; k++)
        {
            float t0 = (float)k / ArcSegments;
            float t1 = (float)(k + 1) / ArcSegments;
            float u0 = radius * Mathf.Abs(1f - 2f * t0);
            float u1 = radius * Mathf.Abs(1f - 2f * t1);
            Vector3 d0 = ArcDirection(n, e, t0);
            Vector3 d1 = ArcDirection(n, e, t1);
            int start = verts.Count;
            verts.Add(centre + radius * d0);
            verts.Add(centre + radius * d1);
            uvs.Add(new Vector3(u0, 0f, 0f));
            uvs.Add(new Vector3(u1, 0f, 0f));
            if (ring)
            {
                verts.Add(centre + (radius - depth) * d1);
                verts.Add(centre + (radius - depth) * d0);
                uvs.Add(new Vector3(u1, 1f, 0f));
                uvs.Add(new Vector3(u0, 1f, 0f));
                tris.Add(start);
                tris.Add(start + 1);
                tris.Add(start + 2);
                tris.Add(start);
                tris.Add(start + 2);
                tris.Add(start + 3);
            }
            else
            {
                verts.Add(mitreInner);
                uvs.Add(new Vector3((u0 + u1) * 0.5f, 1f, 0f));
                tris.Add(start);
                tris.Add(start + 1);
                tris.Add(start + 2);
            }
        }
    }

    // Direction from the arc's centre to the arc at t = 0 (along n) .. 1 (along e), clockwise seen from above.
    private static Vector3 ArcDirection(Vector3 n, Vector3 e, float t)
    {
        float angle = t * Mathf.PI * 0.5f;
        return n * Mathf.Cos(angle) + e * Mathf.Sin(angle);
    }

    // The cell's fill: its square (a plain quad at radius 0), with each convex corner cut to the arc when radius > 0.
    // Same cell-local rule as the edges, so fill, glow and border round together.
    public static void AddCellFill(CellShape shape, int x, int z, float y, Vector3 origin, float radius,
        List<Vector3> verts, List<Vector3> uvs, List<int> tris)
    {
        Vector3 centre = new Vector3(x + 0.5f, y, z + 0.5f) - origin;
        // UVs are the position in the cell, 0..1, so a pattern texture tiles on the world grid.
        Vector3 cellMin = centre - new Vector3(0.5f, 0f, 0.5f);
        int start = verts.Count;
        if (radius <= 0f)
        {
            // Square corners need no fan: one quad, clockwise from the south-west corner.
            verts.Add(cellMin);
            verts.Add(cellMin + new Vector3(0f, 0f, 1f));
            verts.Add(cellMin + new Vector3(1f, 0f, 1f));
            verts.Add(cellMin + new Vector3(1f, 0f, 0f));
            uvs.Add(new Vector3(0f, 0f, 0f));
            uvs.Add(new Vector3(0f, 1f, 0f));
            uvs.Add(new Vector3(1f, 1f, 0f));
            uvs.Add(new Vector3(1f, 0f, 0f));
            tris.Add(start);
            tris.Add(start + 1);
            tris.Add(start + 2);
            tris.Add(start);
            tris.Add(start + 2);
            tris.Add(start + 3);
            return;
        }
        verts.Add(centre);
        uvs.Add(new Vector3(0.5f, 0.5f, 0f));
        for (int side = 0; side < 4; side++)
        {
            int nx = NormalX[side];
            int nz = NormalZ[side];
            int ex = nz;
            int ez = -nx;
            Vector3 n = new Vector3(nx, 0f, nz);
            Vector3 e = new Vector3(ex, 0f, ez);
            // The +e end of each side, so the corners come out clockwise.
            Vector3 corner = centre + 0.5f * (n + e);
            if (!shape.Inside(x + nx, z + nz) && !shape.Inside(x + ex, z + ez))
            {
                Vector3 arcCentre = corner - radius * (n + e);
                for (int k = 0; k <= ArcSegments; k++)
                {
                    Vector3 p = arcCentre + radius * ArcDirection(n, e, (float)k / ArcSegments);
                    verts.Add(p);
                    uvs.Add(new Vector3(p.x - cellMin.x, p.z - cellMin.z, 0f));
                }
            }
            else
            {
                verts.Add(corner);
                uvs.Add(new Vector3(corner.x - cellMin.x, corner.z - cellMin.z, 0f));
            }
        }
        int ring = verts.Count - start - 1;
        for (int i = 0; i < ring; i++)
        {
            tris.Add(start);
            tris.Add(start + 1 + i);
            tris.Add(start + 1 + (i + 1) % ring);
        }
    }

    // True when AddCellFill would cut one of the cell's corners to an arc: both sides meeting at it are open.
    public static bool HasRoundedCorner(CellShape shape, int x, int z)
    {
        for (int side = 0; side < 4; side++)
        {
            int nx = NormalX[side];
            int nz = NormalZ[side];
            if (!shape.Inside(x + nx, z + nz) && !shape.Inside(x + nz, z - nx))
            {
                return true;
            }
        }
        return false;
    }

    // A rectangle of whole cells, x0..x1 by z0..z1 inclusive, as one quad. UVs count cells from the rectangle's
    // corner, which sits on the grid, so a repeating pattern tiles exactly as it does over one quad per cell.
    public static void AddCellRect(int x0, int z0, int x1, int z1, float y, Vector3 origin,
        List<Vector3> verts, List<Vector3> uvs, List<int> tris)
    {
        Vector3 min = new Vector3(x0, y, z0) - origin;
        float w = x1 - x0 + 1;
        float h = z1 - z0 + 1;
        int start = verts.Count;
        verts.Add(min);
        verts.Add(min + new Vector3(0f, 0f, h));
        verts.Add(min + new Vector3(w, 0f, h));
        verts.Add(min + new Vector3(w, 0f, 0f));
        uvs.Add(new Vector3(0f, 0f, 0f));
        uvs.Add(new Vector3(0f, h, 0f));
        uvs.Add(new Vector3(w, h, 0f));
        uvs.Add(new Vector3(w, 0f, 0f));
        tris.Add(start);
        tris.Add(start + 1);
        tris.Add(start + 2);
        tris.Add(start);
        tris.Add(start + 2);
        tris.Add(start + 3);
    }

    // 1 at a convex corner (the next cell along the side is outside), 0 where the edge runs straight on
    // and -1 at a concave corner. d points past the end of the edge.
    private static int CornerKind(CellShape shape, int x, int z, int nx, int nz, int dx, int dz)
    {
        if (!shape.Inside(x + dx, z + dz))
        {
            return 1;
        }
        return shape.Inside(x + nx + dx, z + nz + dz) ? -1 : 0;
    }

    // n + t*d: the direction from the cell corner to the strip's inner corner.
    private static Vector3 CornerOffset(int nx, int nz, int dx, int dz, int t)
    {
        return new Vector3(nx + t * dx, 0f, nz + t * dz);
    }
}
