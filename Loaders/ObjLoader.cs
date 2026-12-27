using System.Buffers.Text;
using System.Numerics;
using System.Runtime.CompilerServices;
using FCAD3DViewer.Models;

namespace FCAD3DViewer.Loaders;

public static class ObjLoader
{
    public static MeshData Load(string path) => Load(File.ReadAllBytes(path));

    public static MeshData Load(byte[] data)
    {
        ReadOnlySpan<byte> span = data;

        var positions = new List<Vector3>(Math.Max(1024, data.Length / 64));
        var colors = new List<Vector3>();
        var normals = new List<Vector3>();
        bool hasColors = false;
        bool hasFaceNormals = false;

        // Output non-indexed triangles when normals differ per face corner, or indexed if no per-face normals.
        // Building flat triangle vertex list directly avoids hash-map overhead and supports sharp/smooth edges accurately.
        var outFloats = new List<float>(Math.Max(4096, (data.Length / 32) * MeshData.FloatsPerVertex));
        var defColor = MeshData.DefaultColor;

        Span<int> faceV = stackalloc int[64];
        Span<int> faceN = stackalloc int[64];

        int pos = 0;
        int len = span.Length;

        while (pos < len)
        {
            int lineStart = pos;
            int nl = span.Slice(pos).IndexOf((byte)'\n');
            int lineEnd = nl >= 0 ? pos + nl : len;
            pos = nl >= 0 ? lineEnd + 1 : len;

            ReadOnlySpan<byte> line = TrimAscii(span.Slice(lineStart, lineEnd - lineStart));
            if (line.Length < 3 || line[0] == '#')
                continue;

            byte c0 = line[0];
            byte c1 = line[1];

            if (c0 == 'v' && IsWhitespace(c1))
            {
                ReadOnlySpan<byte> rest = line.Slice(2);
                if (TryReadFloat(ref rest, out float x) &&
                    TryReadFloat(ref rest, out float y) &&
                    TryReadFloat(ref rest, out float z))
                {
                    positions.Add(new Vector3(x, y, z));
                    if (TryReadFloat(ref rest, out float r) &&
                        TryReadFloat(ref rest, out float g) &&
                        TryReadFloat(ref rest, out float b))
                    {
                        if (!hasColors)
                        {
                            // Backfill previous vertices with default color
                            while (colors.Count < positions.Count - 1)
                                colors.Add(defColor);
                            hasColors = true;
                        }
                        if (r > 1f || g > 1f || b > 1f) { r /= 255f; g /= 255f; b /= 255f; }
                        colors.Add(new Vector3(r, g, b));
                    }
                    else if (hasColors)
                    {
                        colors.Add(defColor);
                    }
                }
            }
            else if (c0 == 'v' && c1 == 'n' && line.Length > 3 && IsWhitespace(line[2]))
            {
                ReadOnlySpan<byte> rest = line.Slice(3);
                if (TryReadFloat(ref rest, out float nx) &&
                    TryReadFloat(ref rest, out float ny) &&
                    TryReadFloat(ref rest, out float nz))
                {
                    normals.Add(new Vector3(nx, ny, nz));
                }
            }
            else if (c0 == 'f' && IsWhitespace(c1))
            {
                ReadOnlySpan<byte> rest = line.Slice(2);
                int count = 0;

                while (rest.Length > 0 && count < faceV.Length)
                {
                    SkipWhitespace(ref rest);
                    if (rest.Length == 0 || rest[0] == '#')
                        break;

                    int tokenEnd = 0;
                    while (tokenEnd < rest.Length && !IsWhitespace(rest[tokenEnd]))
                        tokenEnd++;

                    ReadOnlySpan<byte> tok = rest.Slice(0, tokenEnd);
                    rest = rest.Slice(tokenEnd);

                    if (TryParseFaceVertex(tok, positions.Count, normals.Count, out int vi, out int ni))
                    {
                        faceV[count] = vi;
                        faceN[count] = ni;
                        if (ni >= 0) hasFaceNormals = true;
                        count++;
                    }
                }

                if (count < 3)
                    continue;

                // Fan triangulation: (0, i, i+1)
                int v0Idx = faceV[0];
                int n0Idx = faceN[0];
                var p0 = positions[v0Idx];
                var col0 = hasColors ? colors[v0Idx] : defColor;

                for (int i = 1; i < count - 1; i++)
                {
                    int v1Idx = faceV[i];
                    int v2Idx = faceV[i + 1];
                    var p1 = positions[v1Idx];
                    var p2 = positions[v2Idx];

                    Vector3 fn = Vector3.Zero;
                    bool needFaceNormal = n0Idx < 0 || faceN[i] < 0 || faceN[i + 1] < 0;
                    if (needFaceNormal)
                    {
                        fn = Vector3.Cross(p1 - p0, p2 - p0);
                        float l = fn.Length();
                        fn = l > 1e-8f ? fn / l : Vector3.UnitY;
                    }

                    var n0 = n0Idx >= 0 ? normals[n0Idx] : fn;
                    var n1 = faceN[i] >= 0 ? normals[faceN[i]] : fn;
                    var n2 = faceN[i + 1] >= 0 ? normals[faceN[i + 1]] : fn;

                    var col1 = hasColors ? colors[v1Idx] : defColor;
                    var col2 = hasColors ? colors[v2Idx] : defColor;

                    AddVertex(outFloats, p0, n0, col0);
                    AddVertex(outFloats, p1, n1, col1);
                    AddVertex(outFloats, p2, n2, col2);
                }
            }
        }

        // If OBJ had no faces at all (e.g. point cloud), nothing to draw, return empty mesh cleanly
        var mesh = new MeshData
        {
            Vertices = outFloats.ToArray(),
            Indices = null,
            HasVertexColors = hasColors,
            FormatName = hasFaceNormals ? "OBJ" : "OBJ (Computed Normals)"
        };
        mesh.ComputeBounds();
        return mesh;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void AddVertex(List<float> list, Vector3 p, Vector3 n, Vector3 c)
    {
        list.Add(p.X); list.Add(p.Y); list.Add(p.Z);
        list.Add(n.X); list.Add(n.Y); list.Add(n.Z);
        list.Add(c.X); list.Add(c.Y); list.Add(c.Z);
    }

    private static bool TryParseFaceVertex(
        ReadOnlySpan<byte> tok, int posCount, int normCount, out int vi, out int ni)
    {
        vi = -1;
        ni = -1;

        int slash1 = tok.IndexOf((byte)'/');
        ReadOnlySpan<byte> vSpan = slash1 >= 0 ? tok.Slice(0, slash1) : tok;
        if (!Utf8Parser.TryParse(vSpan, out int rawV, out _))
            return false;

        vi = rawV > 0 ? rawV - 1 : posCount + rawV;
        if ((uint)vi >= (uint)posCount)
            return false;

        if (slash1 >= 0)
        {
            ReadOnlySpan<byte> after1 = tok.Slice(slash1 + 1);
            int slash2 = after1.IndexOf((byte)'/');
            if (slash2 >= 0)
            {
                ReadOnlySpan<byte> nSpan = after1.Slice(slash2 + 1);
                if (nSpan.Length > 0 && Utf8Parser.TryParse(nSpan, out int rawN, out _))
                {
                    int resolvedN = rawN > 0 ? rawN - 1 : normCount + rawN;
                    if ((uint)resolvedN < (uint)normCount)
                        ni = resolvedN;
                }
            }
        }

        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsWhitespace(byte b) => b == ' ' || b == '\t' || b == '\r' || b == '\n';

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SkipWhitespace(ref ReadOnlySpan<byte> s)
    {
        int i = 0;
        while (i < s.Length && IsWhitespace(s[i])) i++;
        s = s.Slice(i);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ReadOnlySpan<byte> TrimAscii(ReadOnlySpan<byte> s)
    {
        int start = 0;
        while (start < s.Length && IsWhitespace(s[start])) start++;
        int end = s.Length - 1;
        while (end >= start && IsWhitespace(s[end])) end--;
        return s.Slice(start, end - start + 1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryReadFloat(ref ReadOnlySpan<byte> s, out float value)
    {
        SkipWhitespace(ref s);
        if (Utf8Parser.TryParse(s, out value, out int consumed))
        {
            s = s.Slice(consumed);
            return true;
        }
        return false;
    }
}
