using System.Buffers.Binary;
using System.Buffers.Text;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FCAD3DViewer.Models;

namespace FCAD3DViewer.Loaders;

public static class StlLoader
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BinaryStlTriangle
    {
        public float Nx, Ny, Nz;
        public float V1x, V1y, V1z;
        public float V2x, V2y, V2z;
        public float V3x, V3y, V3z;
        public ushort Attribute;
    }

    public static MeshData Load(string path) => Load(File.ReadAllBytes(path));

    public static MeshData Load(byte[] bytes)
    {
        if (IsBinaryStl(bytes))
            return ParseBinary(bytes);
        return ParseAscii(bytes);
    }

    private static bool IsBinaryStl(byte[] data)
    {
        if (data.Length < 84)
            return false;

        uint triCount = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(80, 4));
        long expectedSize = 84L + (long)triCount * 50L;
        if (expectedSize == data.Length)
            return true;

        // Some exporters pad binary STL or write "solid" in the 80-byte header.
        // Check if "facet" appears in the first ~1024 bytes as ASCII.
        int checkLen = Math.Min(data.Length, 1024);
        ReadOnlySpan<byte> head = data.AsSpan(0, checkLen);
        bool hasSolid = IndexOfAsciiCaseInsensitive(head, "solid"u8) >= 0;
        bool hasFacet = IndexOfAsciiCaseInsensitive(head, "facet"u8) >= 0;
        if (hasSolid && hasFacet)
            return false;

        // Fall back to binary if file is large enough to hold triCount triangles
        return triCount > 0 && data.Length >= expectedSize;
    }

    private static int IndexOfAsciiCaseInsensitive(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> needle)
    {
        if (needle.Length == 0 || haystack.Length < needle.Length)
            return -1;
        for (int i = 0; i <= haystack.Length - needle.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < needle.Length; j++)
            {
                byte a = haystack[i + j];
                byte b = needle[j];
                if (a >= (byte)'A' && a <= (byte)'Z') a += 32;
                if (a != b) { match = false; break; }
            }
            if (match) return i;
        }
        return -1;
    }

    private static unsafe MeshData ParseBinary(byte[] data)
    {
        uint triCount = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(80, 4));
        int maxTris = (data.Length - 84) / 50;
        int count = (int)Math.Min(triCount, (uint)maxTris);

        var vertices = new float[count * 3 * MeshData.FloatsPerVertex];
        var defColor = MeshData.DefaultColor;

        // Check for Materialise Magics / VisCAM color header ("COLOR=")
        bool headerHasColor = IndexOfAsciiCaseInsensitive(data.AsSpan(0, 80), "color="u8) >= 0;
        bool anyColor = false;

        if (count >= 65536)
        {
            int chunkSize = 16384;
            int chunks = (count + chunkSize - 1) / chunkSize;
            Parallel.For(0, chunks, chunkIdx =>
            {
                int start = chunkIdx * chunkSize;
                int end = Math.Min(start + chunkSize, count);
                bool localColor = ProcessBinaryRange(data, vertices, start, end, defColor, headerHasColor);
                if (localColor) anyColor = true;
            });
        }
        else
        {
            anyColor = ProcessBinaryRange(data, vertices, 0, count, defColor, headerHasColor);
        }

        var mesh = new MeshData
        {
            Vertices = vertices,
            Indices = null,
            HasVertexColors = anyColor,
            FormatName = "STL (Binary)"
        };
        mesh.ComputeBounds();
        return mesh;
    }

    private static unsafe bool ProcessBinaryRange(
        byte[] data, float[] vertices, int start, int end, Vector3 defColor, bool headerHasColor)
    {
        bool anyColor = false;
        fixed (byte* pData = data)
        fixed (float* pVerts = vertices)
        {
            byte* basePtr = pData + 84;
            for (int i = start; i < end; i++)
            {
                var tri = Unsafe.ReadUnaligned<BinaryStlTriangle>(basePtr + i * 50);

                // Compute geometric face normal (STL stored normals are frequently zero or inverted)
                float e1x = tri.V2x - tri.V1x, e1y = tri.V2y - tri.V1y, e1z = tri.V2z - tri.V1z;
                float e2x = tri.V3x - tri.V1x, e2y = tri.V3y - tri.V1y, e2z = tri.V3z - tri.V1z;
                float nx = e1y * e2z - e1z * e2y;
                float ny = e1z * e2x - e1x * e2z;
                float nz = e1x * e2y - e1y * e2x;
                float lenSq = nx * nx + ny * ny + nz * nz;
                if (lenSq > 1e-20f)
                {
                    float invLen = 1.0f / MathF.Sqrt(lenSq);
                    nx *= invLen; ny *= invLen; nz *= invLen;
                }
                else
                {
                    float snLenSq = tri.Nx * tri.Nx + tri.Ny * tri.Ny + tri.Nz * tri.Nz;
                    if (snLenSq > 1e-12f)
                    {
                        float invLen = 1.0f / MathF.Sqrt(snLenSq);
                        nx = tri.Nx * invLen; ny = tri.Ny * invLen; nz = tri.Nz * invLen;
                    }
                    else
                    {
                        nx = 0; ny = 1; nz = 0;
                    }
                }

                float r = defColor.X, g = defColor.Y, b = defColor.Z;
                if (tri.Attribute != 0)
                {
                    // VisCAM/SolidView uses bit 15 = 1 for valid RGB555; Magics uses bit 15 = 0 when COLOR= in header
                    if ((tri.Attribute & 0x8000) != 0)
                    {
                        r = ((tri.Attribute >> 10) & 31) / 31f;
                        g = ((tri.Attribute >> 5) & 31) / 31f;
                        b = (tri.Attribute & 31) / 31f;
                        anyColor = true;
                    }
                    else if (headerHasColor)
                    {
                        b = ((tri.Attribute >> 10) & 31) / 31f;
                        g = ((tri.Attribute >> 5) & 31) / 31f;
                        r = (tri.Attribute & 31) / 31f;
                        anyColor = true;
                    }
                }

                float* dst = pVerts + i * (3 * MeshData.FloatsPerVertex);
                dst[0] = tri.V1x; dst[1] = tri.V1y; dst[2] = tri.V1z;
                dst[3] = nx; dst[4] = ny; dst[5] = nz;
                dst[6] = r; dst[7] = g; dst[8] = b;

                dst[9] = tri.V2x; dst[10] = tri.V2y; dst[11] = tri.V2z;
                dst[12] = nx; dst[13] = ny; dst[14] = nz;
                dst[15] = r; dst[16] = g; dst[17] = b;

                dst[18] = tri.V3x; dst[19] = tri.V3y; dst[20] = tri.V3z;
                dst[21] = nx; dst[22] = ny; dst[23] = nz;
                dst[24] = r; dst[25] = g; dst[26] = b;
            }
        }
        return anyColor;
    }

    private static MeshData ParseAscii(byte[] data)
    {
        // Estimate capacity: ~200 bytes per triangle in ASCII STL
        int estVerts = Math.Max(1024, (data.Length / 200) * 3);
        var floats = new List<float>(estVerts * MeshData.FloatsPerVertex);
        var defColor = MeshData.DefaultColor;

        ReadOnlySpan<byte> span = data;
        int pos = 0;
        int len = span.Length;

        var triPts = new Vector3[3];
        int triPtCount = 0;

        while (pos < len)
        {
            int lineStart = pos;
            int nl = span.Slice(pos).IndexOf((byte)'\n');
            int lineEnd = nl >= 0 ? pos + nl : len;
            pos = nl >= 0 ? lineEnd + 1 : len;

            ReadOnlySpan<byte> line = TrimAscii(span.Slice(lineStart, lineEnd - lineStart));
            if (line.Length < 8)
                continue;

            // Fast check for "vertex "
            if ((line[0] == 'v' || line[0] == 'V') &&
                (line[1] == 'e' || line[1] == 'E') &&
                (line[2] == 'r' || line[2] == 'R') &&
                (line[3] == 't' || line[3] == 'T') &&
                (line[4] == 'e' || line[4] == 'E') &&
                (line[5] == 'x' || line[5] == 'X') &&
                IsWhitespace(line[6]))
            {
                ReadOnlySpan<byte> rest = line.Slice(6);
                if (TryReadFloat(ref rest, out float x) &&
                    TryReadFloat(ref rest, out float y) &&
                    TryReadFloat(ref rest, out float z))
                {
                    triPts[triPtCount++] = new Vector3(x, y, z);
                    if (triPtCount == 3)
                    {
                        var n = Vector3.Cross(triPts[1] - triPts[0], triPts[2] - triPts[0]);
                        float nLen = n.Length();
                        n = nLen > 1e-8f ? n / nLen : Vector3.UnitY;

                        for (int k = 0; k < 3; k++)
                        {
                            floats.Add(triPts[k].X);
                            floats.Add(triPts[k].Y);
                            floats.Add(triPts[k].Z);
                            floats.Add(n.X);
                            floats.Add(n.Y);
                            floats.Add(n.Z);
                            floats.Add(defColor.X);
                            floats.Add(defColor.Y);
                            floats.Add(defColor.Z);
                        }
                        triPtCount = 0;
                    }
                }
            }
        }

        var mesh = new MeshData
        {
            Vertices = floats.ToArray(),
            Indices = null,
            HasVertexColors = false,
            FormatName = "STL (ASCII)"
        };
        mesh.ComputeBounds();
        return mesh;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsWhitespace(byte b) => b == ' ' || b == '\t' || b == '\r' || b == '\n';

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
        int i = 0;
        while (i < s.Length && IsWhitespace(s[i])) i++;
        s = s.Slice(i);
        if (Utf8Parser.TryParse(s, out value, out int consumed))
        {
            s = s.Slice(consumed);
            return true;
        }
        return false;
    }
}
