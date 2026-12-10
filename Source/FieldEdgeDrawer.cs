using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace BetterLookingOverlays;

// Draws a cell list as one merged outline mesh. Meshes are cached by the shape of the cell set
// (an order-independent hash relative to its bounding box), so a preview that moves without changing
// shape, or a ring drawn every frame, reuses its mesh and only pays for the hash.
public static class FieldEdgeDrawer
{
    private const int MaxCachedMeshes = 64;

    internal struct ShapeKey : System.IEquatable<ShapeKey>
    {
        public ulong sum;
        public ulong xor;
        public int count;
        public int width;
        public int height;
        public int edgeMask; // non-zero when the shape touches a map edge, where vanilla drops sides
        public float depth;
        public float radius;

        public bool Equals(ShapeKey o) => sum == o.sum && xor == o.xor && count == o.count && width == o.width
            && height == o.height && edgeMask == o.edgeMask && depth == o.depth && radius == o.radius;

        public override bool Equals(object obj) => obj is ShapeKey o && Equals(o);

        public override int GetHashCode() => (sum ^ (xor * 31UL)).GetHashCode() ^ count ^ (edgeMask * 7919);
    }

    // A caller that knows when its cell set changes keeps one of these, so a frame with no change skips the
    // per-cell hash: it holds the shape key and origin of the last draw, valid for one caller-chosen version.
    // Rings share a handle across centres; the caller moves minX and minZ.
    public sealed class ShapeHandle
    {
        internal ShapeKey shape;
        internal bool valid;
        internal int version;
        public int minX;
        public int minZ;
    }

    private class Entry
    {
        public Mesh mesh;
        public Mesh fill;
        public bool fillBuilt;
        public int lastUsedFrame;
        public MaterialSlot fillMaterial;
        public MaterialSlot patternMaterial;
        public MaterialSlot lineMaterial;
    }

    // The last material one draw of an entry used, so a frame that asks for the same one again skips the pool's
    // request hashing. Entries shared by callers with different colours just fall through to the pool.
    private struct MaterialSlot
    {
        private Texture2D texture;
        private Color color;
        private int renderQueue;
        private Material material;

        public Material Get(Texture2D texture, Color color, int renderQueue)
        {
            if (material == null || this.texture != texture || this.color != color || this.renderQueue != renderQueue)
            {
                material = MaterialPool.MatFrom(texture, ShaderDatabase.Transparent, color, renderQueue);
                this.texture = texture;
                this.color = color;
                this.renderQueue = renderQueue;
            }
            return material;
        }
    }

    private static readonly Dictionary<ShapeKey, Entry> cache = new Dictionary<ShapeKey, Entry>();
    private static readonly List<Vector3> verts = new List<Vector3>();
    private static readonly List<Vector3> uvs = new List<Vector3>();
    private static readonly List<int> tris = new List<int>();
    private static readonly ListShape listShape = new ListShape();

    // Draws the handle's last shape from the cache without touching the cells. False when it cannot (never drawn,
    // the version moved on, the entry was evicted, or the fill is not built yet); the caller then passes the cells to Draw.
    public static bool TryDrawCached(ShapeHandle handle, int version, Color color, float depth, Texture2D texture, float y,
        int renderQueue, float fillAlpha = 0f, float cornerRadius = 0f, Texture2D patternTexture = null, float patternAlpha = 0f,
        Texture2D fillTexture = null)
    {
        if (handle == null || !handle.valid || handle.version != version)
        {
            return false;
        }
        ShapeKey key = handle.shape;
        key.depth = depth;
        key.radius = cornerRadius;
        if (!cache.TryGetValue(key, out Entry entry) || (NeedsFill(fillAlpha, patternTexture) && !entry.fillBuilt))
        {
            return false;
        }
        entry.lastUsedFrame = Time.frameCount;
        DrawEntry(entry, handle.minX, handle.minZ, color, texture, y, renderQueue, fillAlpha, fillTexture, patternTexture, patternAlpha);
        return true;
    }

    private static bool NeedsFill(float fillAlpha, Texture2D patternTexture) => fillAlpha > 0f || patternTexture != null;

    // fillAlpha > 0 also tints every cell in the set, scaled by the caller's own alpha.
    // cornerRadius > 0 rounds the convex corners of the outline and the fill.
    // handle remembers the shape for TryDrawCached at this version.
    // fillTexture replaces the plain fill with a per-cell tile (a zone pattern); null means plain.
    // patternTexture draws a per-cell tile over the fill at patternAlpha (an area pattern); null means none.
    public static void Draw(List<IntVec3> cells, Map map, Color color, float depth, Texture2D texture, float y, int renderQueue,
        float fillAlpha = 0f, float cornerRadius = 0f, ShapeHandle handle = null, int version = 0, Texture2D fillTexture = null,
        Texture2D patternTexture = null, float patternAlpha = 0f)
    {
        int count = cells.Count;
        if (count == 0)
        {
            return;
        }

        IntVec3 size = map.Size;
        int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
        int inCount = 0;
        for (int i = 0; i < count; i++)
        {
            IntVec3 c = cells[i];
            if ((uint)c.x >= (uint)size.x || (uint)c.z >= (uint)size.z)
            {
                continue;
            }
            inCount++;
            if (c.x < minX) minX = c.x;
            if (c.z < minZ) minZ = c.z;
            if (c.x > maxX) maxX = c.x;
            if (c.z > maxZ) maxZ = c.z;
        }
        if (inCount == 0)
        {
            return;
        }

        ShapeKey key = new ShapeKey { count = inCount, width = maxX - minX + 1, height = maxZ - minZ + 1, depth = depth, radius = cornerRadius };
        for (int i = 0; i < count; i++)
        {
            IntVec3 c = cells[i];
            if ((uint)c.x >= (uint)size.x || (uint)c.z >= (uint)size.z)
            {
                continue;
            }
            ulong h = Mix((uint)(c.x - minX) | ((ulong)(uint)(c.z - minZ) << 32));
            key.sum += h;
            key.xor ^= h;
        }
        if (minX == 0) key.edgeMask |= 1;
        if (minZ == 0) key.edgeMask |= 2;
        if (maxX == size.x - 1) key.edgeMask |= 4;
        if (maxZ == size.z - 1) key.edgeMask |= 8;

        if (handle != null)
        {
            handle.shape = key;
            handle.valid = true;
            handle.version = version;
            handle.minX = minX;
            handle.minZ = minZ;
        }

        if (!cache.TryGetValue(key, out Entry entry))
        {
            entry = new Entry { mesh = Build(cells, map, minX, minZ, maxX, maxZ, depth, cornerRadius) };
            if (cache.Count >= MaxCachedMeshes)
            {
                EvictOldest();
            }
            cache[key] = entry;
        }
        entry.lastUsedFrame = Time.frameCount;
        if (NeedsFill(fillAlpha, patternTexture) && !entry.fillBuilt)
        {
            entry.fill = BuildFill(cells, map, minX, minZ, maxX, maxZ, cornerRadius);
            entry.fillBuilt = true;
        }
        DrawEntry(entry, minX, minZ, color, texture, y, renderQueue, fillAlpha, fillTexture, patternTexture, patternAlpha);
    }

    // The outline mesh is null when the set has no open side (a home area over the whole map), but the fill still draws.
    private static void DrawEntry(Entry entry, int minX, int minZ, Color color, Texture2D texture, float y, int renderQueue, float fillAlpha,
        Texture2D fillTexture = null, Texture2D patternTexture = null, float patternAlpha = 0f)
    {
        Matrix4x4 matrix = Matrix4x4.TRS(new Vector3(minX, y, minZ), Quaternion.identity, Vector3.one);
        if (fillAlpha > 0f && entry.fill != null)
        {
            Color fillColor = color;
            fillColor.a *= fillAlpha;
            Material fillMaterial = entry.fillMaterial.Get(fillTexture ?? BaseContent.WhiteTex, Quantise(fillColor), renderQueue);
            Graphics.DrawMesh(entry.fill, matrix, fillMaterial, 0);
        }
        if (patternTexture != null && entry.fill != null)
        {
            Color patternColor = color;
            patternColor.a = patternAlpha;
            Material patternMaterial = entry.patternMaterial.Get(patternTexture, Quantise(patternColor), renderQueue);
            Graphics.DrawMesh(entry.fill, matrix, patternMaterial, 0);
        }
        if (entry.mesh != null)
        {
            Material material = entry.lineMaterial.Get(texture, Quantise(color), renderQueue);
            Graphics.DrawMesh(entry.mesh, matrix, material, 0);
        }
    }

    // Relative to the bounding-box origin like the outline. Cells with a rounded corner get their own cut fill;
    // the rest are merged into rectangles, so a map-sized home area is a few thousand vertices, not a quad per cell.
    private static Mesh BuildFill(List<IntVec3> cells, Map map, int minX, int minZ, int maxX, int maxZ, float radius)
    {
        listShape.Reset(map, minX, minZ, maxX, maxZ);
        for (int i = 0; i < cells.Count; i++)
        {
            IntVec3 c = cells[i];
            if (c.InBounds(map))
            {
                listShape.Add(c);
            }
        }

        verts.Clear();
        uvs.Clear();
        tris.Clear();
        Vector3 origin = new Vector3(minX, 0f, minZ);
        if (radius > 0f)
        {
            for (int z = minZ; z <= maxZ; z++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    if (listShape.IsUnmerged(x, z) && OutlineGeometry.HasRoundedCorner(listShape, x, z))
                    {
                        listShape.MarkMerged(x, z);
                        OutlineGeometry.AddCellFill(listShape, x, z, 0f, origin, radius, verts, uvs, tris);
                    }
                }
            }
        }
        // Greedy: the longest run along x, then grown along z while the whole run is free in the next row.
        for (int z = minZ; z <= maxZ; z++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                if (!listShape.IsUnmerged(x, z))
                {
                    continue;
                }
                int x1 = x;
                while (x1 < maxX && listShape.IsUnmerged(x1 + 1, z))
                {
                    x1++;
                }
                int z1 = z;
                while (z1 < maxZ && listShape.IsRunUnmerged(x, x1, z1 + 1))
                {
                    z1++;
                }
                for (int rz = z; rz <= z1; rz++)
                {
                    for (int rx = x; rx <= x1; rx++)
                    {
                        listShape.MarkMerged(rx, rz);
                    }
                }
                OutlineGeometry.AddCellRect(x, z, x1, z1, 0f, origin, verts, uvs, tris);
                x = x1;
            }
        }
        if (verts.Count == 0)
        {
            return null;
        }

        Mesh mesh = NewMesh("BLO.FieldFill");
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    private static Mesh Build(List<IntVec3> cells, Map map, int minX, int minZ, int maxX, int maxZ, float depth, float radius)
    {
        listShape.Reset(map, minX, minZ, maxX, maxZ);
        for (int i = 0; i < cells.Count; i++)
        {
            IntVec3 c = cells[i];
            if (c.InBounds(map))
            {
                listShape.Add(c);
            }
        }

        verts.Clear();
        uvs.Clear();
        tris.Clear();
        Vector3 origin = new Vector3(minX, 0f, minZ);
        for (int i = 0; i < cells.Count; i++)
        {
            IntVec3 c = cells[i];
            if (c.InBounds(map) && listShape.TryMarkEmitted(c))
            {
                OutlineGeometry.AddCellEdges(listShape, c.x, c.z, depth, 0f, origin, verts, uvs, tris, radius);
            }
        }
        if (verts.Count == 0)
        {
            return null;
        }

        Mesh mesh = NewMesh("BLO.FieldEdges");
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    // Large areas (a home area over most of the map) pass the 16-bit index limit.
    private static Mesh NewMesh(string name)
    {
        Mesh mesh = new Mesh { name = name };
        if (verts.Count > 65000)
        {
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        }
        return mesh;
    }

    private static void EvictOldest()
    {
        ShapeKey oldest = default;
        int oldestFrame = int.MaxValue;
        foreach (KeyValuePair<ShapeKey, Entry> pair in cache)
        {
            if (pair.Value.lastUsedFrame < oldestFrame)
            {
                oldestFrame = pair.Value.lastUsedFrame;
                oldest = pair.Key;
            }
        }
        if (cache.TryGetValue(oldest, out Entry entry))
        {
            if (entry.mesh != null)
            {
                Object.Destroy(entry.mesh);
            }
            if (entry.fill != null)
            {
                Object.Destroy(entry.fill);
            }
            cache.Remove(oldest);
        }
    }

    // Callers such as room highlights pulse their alpha every frame; quantising keeps the material pool small.
    private static Color Quantise(Color c)
    {
        return new Color(Mathf.Round(c.r * 32f) / 32f, Mathf.Round(c.g * 32f) / 32f, Mathf.Round(c.b * 32f) / 32f, Mathf.Round(c.a * 32f) / 32f);
    }

    private static ulong Mix(ulong v)
    {
        v ^= v >> 33;
        v *= 0xff51afd7ed558ccdUL;
        v ^= v >> 33;
        v *= 0xc4ceb9fe1a85ec53UL;
        v ^= v >> 33;
        return v;
    }

    // Occupancy over the bounding box plus a one-cell margin. 0 = empty, 1 = in the set, 2 = edges already emitted.
    private class ListShape : CellShape
    {
        private byte[] grid = new byte[256];
        private int originX, originZ, width, height;
        private Map map;

        public void Reset(Map map, int minX, int minZ, int maxX, int maxZ)
        {
            this.map = map;
            originX = minX - 1;
            originZ = minZ - 1;
            width = maxX - minX + 3;
            height = maxZ - minZ + 3;
            int size = width * height;
            if (grid.Length < size)
            {
                grid = new byte[size];
            }
            else
            {
                System.Array.Clear(grid, 0, size);
            }
        }

        public void Add(IntVec3 c)
        {
            grid[(c.z - originZ) * width + (c.x - originX)] = 1;
        }

        // Duplicate cells in a caller's list would otherwise emit the same edges twice.
        public bool TryMarkEmitted(IntVec3 c)
        {
            int i = (c.z - originZ) * width + (c.x - originX);
            if (grid[i] != 1)
            {
                return false;
            }
            grid[i] = 2;
            return true;
        }

        // Fill merging reuses state 2 for "already covered"; x and z are inside the bounding box.
        public bool IsUnmerged(int x, int z) => grid[(z - originZ) * width + (x - originX)] == 1;

        public void MarkMerged(int x, int z) => grid[(z - originZ) * width + (x - originX)] = 2;

        public bool IsRunUnmerged(int x0, int x1, int z)
        {
            int row = (z - originZ) * width - originX;
            for (int x = x0; x <= x1; x++)
            {
                if (grid[row + x] != 1)
                {
                    return false;
                }
            }
            return true;
        }

        public override bool Inside(int x, int z)
        {
            if (x < 0 || z < 0 || x >= map.Size.x || z >= map.Size.z)
            {
                return true;
            }
            int lx = x - originX;
            int lz = z - originZ;
            if (lx < 0 || lz < 0 || lx >= width || lz >= height)
            {
                return false;
            }
            return grid[lz * width + lx] != 0;
        }
    }
}
