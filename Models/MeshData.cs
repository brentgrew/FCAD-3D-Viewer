using System.Numerics;

namespace FCAD3DViewer.Models;

/// <summary>
/// Compact GPU-ready mesh representation.
/// Vertex layout: 9 floats per vertex = [Px, Py, Pz, Nx, Ny, Nz, R, G, B] (36 bytes/vertex).
/// </summary>
public sealed class MeshData
{
    public const int FloatsPerVertex = 9;

    public static readonly Vector3 DefaultColor = new(0.74f, 0.79f, 0.86f);

    /// <summary>
    /// Interleaved vertex data: Px, Py, Pz, Nx, Ny, Nz, R, G, B.
    /// </summary>
    public required float[] Vertices { get; init; }

    /// <summary>
    /// Optional triangle indices. When null, Vertices is drawn directly as non-indexed triangles.
    /// </summary>
    public uint[]? Indices { get; init; }

    public int VertexCount => Vertices.Length / FloatsPerVertex;
    public int TriangleCount => Indices is not null ? Indices.Length / 3 : VertexCount / 3;

    public Vector3 BoundsMin { get; private set; }
    public Vector3 BoundsMax { get; private set; }
    public Vector3 Center => (BoundsMin + BoundsMax) * 0.5f;
    public Vector3 Size => BoundsMax - BoundsMin;
    public float BoundingRadius { get; private set; }

    public bool HasVertexColors { get; init; }
    public string FilePath { get; set; } = string.Empty;
    public string FormatName { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public long LoadTimeMs { get; set; }

    public void ComputeBounds()
    {
        int count = VertexCount;
        if (count == 0)
        {
            BoundsMin = Vector3.Zero;
            BoundsMax = Vector3.Zero;
            BoundingRadius = 1f;
            return;
        }

        float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;

        var v = Vertices;
        for (int i = 0; i < v.Length; i += FloatsPerVertex)
        {
            float x = v[i];
            float y = v[i + 1];
            float z = v[i + 2];

            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
            if (z < minZ) minZ = z;
            if (z > maxZ) maxZ = z;
        }

        BoundsMin = new Vector3(minX, minY, minZ);
        BoundsMax = new Vector3(maxX, maxY, maxZ);

        var half = (BoundsMax - BoundsMin) * 0.5f;
        BoundingRadius = MathF.Max(half.Length(), 1e-4f);
    }

    /// <summary>
    /// Computes smooth area-weighted vertex normals for an indexed mesh when normals are missing.
    /// </summary>
    public static void ComputeSmoothNormals(float[] vertices, uint[] indices)
    {
        int vertCount = vertices.Length / FloatsPerVertex;
        for (int i = 0; i < vertCount; i++)
        {
            int o = i * FloatsPerVertex;
            vertices[o + 3] = 0;
            vertices[o + 4] = 0;
            vertices[o + 5] = 0;
        }

        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            int i0 = (int)indices[i] * FloatsPerVertex;
            int i1 = (int)indices[i + 1] * FloatsPerVertex;
            int i2 = (int)indices[i + 2] * FloatsPerVertex;

            if ((uint)i0 >= (uint)vertices.Length || (uint)i1 >= (uint)vertices.Length || (uint)i2 >= (uint)vertices.Length)
                continue;

            var p0 = new Vector3(vertices[i0], vertices[i0 + 1], vertices[i0 + 2]);
            var p1 = new Vector3(vertices[i1], vertices[i1 + 1], vertices[i1 + 2]);
            var p2 = new Vector3(vertices[i2], vertices[i2 + 1], vertices[i2 + 2]);

            var n = Vector3.Cross(p1 - p0, p2 - p0);
            vertices[i0 + 3] += n.X; vertices[i0 + 4] += n.Y; vertices[i0 + 5] += n.Z;
            vertices[i1 + 3] += n.X; vertices[i1 + 4] += n.Y; vertices[i1 + 5] += n.Z;
            vertices[i2 + 3] += n.X; vertices[i2 + 4] += n.Y; vertices[i2 + 5] += n.Z;
        }

        for (int i = 0; i < vertCount; i++)
        {
            int o = i * FloatsPerVertex;
            var n = new Vector3(vertices[o + 3], vertices[o + 4], vertices[o + 5]);
            float len = n.Length();
            if (len > 1e-8f)
            {
                n /= len;
                vertices[o + 3] = n.X;
                vertices[o + 4] = n.Y;
                vertices[o + 5] = n.Z;
            }
            else
            {
                vertices[o + 3] = 0;
                vertices[o + 4] = 1;
                vertices[o + 5] = 0;
            }
        }
    }

    /// <summary>
    /// Computes flat face normals for a non-indexed triangle list.
    /// </summary>
    public static void ComputeFlatNormals(float[] vertices)
    {
        const int stride = FloatsPerVertex * 3;
        for (int i = 0; i + stride <= vertices.Length; i += stride)
        {
            int o0 = i;
            int o1 = i + FloatsPerVertex;
            int o2 = i + FloatsPerVertex * 2;

            var p0 = new Vector3(vertices[o0], vertices[o0 + 1], vertices[o0 + 2]);
            var p1 = new Vector3(vertices[o1], vertices[o1 + 1], vertices[o1 + 2]);
            var p2 = new Vector3(vertices[o2], vertices[o2 + 1], vertices[o2 + 2]);

            var n = Vector3.Cross(p1 - p0, p2 - p0);
            float len = n.Length();
            if (len > 1e-8f)
                n /= len;
            else
                n = Vector3.UnitY;

            vertices[o0 + 3] = n.X; vertices[o0 + 4] = n.Y; vertices[o0 + 5] = n.Z;
            vertices[o1 + 3] = n.X; vertices[o1 + 4] = n.Y; vertices[o1 + 5] = n.Z;
            vertices[o2 + 3] = n.X; vertices[o2 + 4] = n.Y; vertices[o2 + 5] = n.Z;
        }
    }
}
