using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using FCAD3DViewer.Models;
using Microsoft.Win32;

namespace FCAD3DViewer.ThumbnailHandler;

/// <summary>
/// Ultra-fast CPU z-buffered software rasterizer with 2x SSAA and 3-point studio lighting.
/// Produces premultiplied 32-bit BGRA pixels (top-down) with transparent background.
/// </summary>
internal static class SoftwareRenderer
{
    private static readonly Vector3 DefaultThumbTint = new(0.32f, 0.52f, 0.78f);

    private static Vector3 LoadConfiguredTint()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\FCAD3DViewer");
            if (key?.GetValue("ThumbnailColor") is int rgb)
            {
                float r = ((rgb >> 16) & 0xFF) / 255f;
                float g = ((rgb >> 8) & 0xFF) / 255f;
                float b = (rgb & 0xFF) / 255f;
                return new Vector3(r, g, b);
            }
        }
        catch
        {
            // Fall back to default tint in restricted sandboxes
        }
        return DefaultThumbTint;
    }

    public static byte[] RenderBgra(MeshData? mesh, bool isZUp, int outSize, byte[]? binaryStl = null, StlBlocks? blocks = null)
    {
        Vector3 thumbTint = LoadConfiguredTint();
        outSize = Math.Clamp(outSize, 32, 512);
        int ss = outSize <= 96 ? 2 : 1; // Supersample only small icons
        int w = outSize * ss;
        int h = outSize * ss;

        const float yaw = 38f * (MathF.PI / 180f);
        const float pitch = 26f * (MathF.PI / 180f);

        byte[] fb = RenderCore(mesh, isZUp, w, h, yaw, pitch, thumbTint, binaryStl, blocks);

        if (ss == 1)
            return fb;

        // 2x2 box downsample to premultiplied BGRA
        var output = new byte[outSize * outSize * 4];
        for (int y = 0; y < outSize; y++)
        {
            int sy0 = (y * 2) * w;
            int sy1 = (y * 2 + 1) * w;
            int dy = y * outSize;
            for (int x = 0; x < outSize; x++)
            {
                int sx0 = x * 2;
                int sx1 = sx0 + 1;

                int p00 = (sy0 + sx0) * 4;
                int p10 = (sy0 + sx1) * 4;
                int p01 = (sy1 + sx0) * 4;
                int p11 = (sy1 + sx1) * 4;

                int a = fb[p00 + 3] + fb[p10 + 3] + fb[p01 + 3] + fb[p11 + 3];
                if (a == 0) continue;

                int d = (dy + x) * 4;
                output[d] = (byte)((fb[p00] + fb[p10] + fb[p01] + fb[p11]) >> 2);
                output[d + 1] = (byte)((fb[p00 + 1] + fb[p10 + 1] + fb[p01 + 1] + fb[p11 + 1]) >> 2);
                output[d + 2] = (byte)((fb[p00 + 2] + fb[p10 + 2] + fb[p01 + 2] + fb[p11 + 2]) >> 2);
                output[d + 3] = (byte)(a >> 2);
            }
        }
        return output;
    }

    private static byte[] RenderCore(
        MeshData? mesh,
        bool isZUp,
        int w,
        int h,
        float yaw,
        float pitch,
        Vector3 thumbTint,
        byte[]? binaryStl = null, StlBlocks? blocks = null)
    {
        int triCount = mesh?.TriangleCount ?? blocks?.Count ?? (binaryStl!.Length - 84) / 50;
        int vertCount = mesh?.VertexCount ?? triCount * 3;
        var fb = new byte[w * h * 4];

        if (vertCount == 0 || triCount == 0)
            return fb;

        pitch = Math.Clamp(pitch, -1.52f, 1.52f);
        float cosP = MathF.Cos(pitch), sinP = MathF.Sin(pitch);
        float sinY = MathF.Sin(yaw), cosY = MathF.Cos(yaw);

        Vector3 viewDir = isZUp
            ? Vector3.Normalize(new Vector3(cosP * sinY, -cosP * cosY, sinP))
            : Vector3.Normalize(new Vector3(cosP * sinY, sinP, cosP * cosY));

        Vector3 worldUp = isZUp ? Vector3.UnitZ : Vector3.UnitY;
        Vector3 right = Vector3.Normalize(Vector3.Cross(worldUp, viewDir));
        Vector3 up = Vector3.Cross(viewDir, right);

        // Camera-relative 3-point studio lights
        Vector3 l1 = Vector3.Normalize(viewDir * 0.65f + right * 0.55f + up * 0.55f); // Warm key
        Vector3 l2 = Vector3.Normalize(viewDir * 0.35f - right * 0.75f + up * 0.25f); // Cool fill
        Vector3 l3 = Vector3.Normalize(-viewDir * 0.55f + up * 0.75f);                // Rim
        Vector3 h1 = Vector3.Normalize(l1 + viewDir);

        var verts = mesh?.Vertices ?? Array.Empty<float>();
        Vector3 center = mesh?.Center ?? Vector3.Zero;

        // Each binary STL facet stores a 12-byte normal, three positions and two attribute bytes.
        // Read positions in place so a million facets need no expanded vertex array.
        Vector3 Position(int i) => binaryStl != null
            ? MemoryMarshal.Read<Vector3>(binaryStl.AsSpan(i, 12))
            : new Vector3(verts[i], verts[i + 1], verts[i + 2]);

        float scale, midU, midV;
        {
            // Tightly fit 2D orthographic bounds for static thumbnails
            float minU = float.MaxValue, maxU = float.MinValue;
            float minV = float.MaxValue, maxV = float.MinValue;
            for (int i = 0; i < vertCount; i++)
            {
                int offset = binaryStl != null ? (blocks?.Offset(i / 3) ?? (96 + i / 3 * 50)) + i % 3 * 12 : i * MeshData.FloatsPerVertex;
                Vector3 pos = Position(offset) - center;
                float px = pos.X, py = pos.Y, pz = pos.Z;
                float u = px * right.X + py * right.Y + pz * right.Z;
                float v = px * up.X + py * up.Y + pz * up.Z;
                if (u < minU) minU = u;
                if (u > maxU) maxU = u;
                if (v < minV) minV = v;
                if (v > maxV) maxV = v;
            }

            float spanU = MathF.Max(maxU - minU, 1e-5f);
            float spanV = MathF.Max(maxV - minV, 1e-5f);
            float maxSpan = MathF.Max(spanU, spanV);
            scale = (Math.Min(w, h) * 0.88f) / maxSpan;
            midU = (minU + maxU) * 0.5f;
            midV = (minV + maxV) * 0.5f;
        }

        float halfW = w * 0.5f;
        float halfH = h * 0.5f;

        var zb = new float[w * h];
        Array.Fill(zb, float.NegativeInfinity);

        int header = binaryStl == null ? -1 : blocks?.ColorHeader ?? binaryStl.AsSpan(0, 80).IndexOf("COLOR="u8);
        Vector3 objectColor = blocks?.ObjectColor ?? (header is >= 0 and <= 70
            ? new Vector3(binaryStl![header+6], binaryStl[header+7], binaryStl[header+8]) / 255f : thumbTint);
        bool useVertexColors = mesh?.HasVertexColors == true;
        uint[]? indices = mesh?.Indices;

        long start = Environment.TickCount64;
        for (int t = 0; t < triCount; t++)
        {
            if ((t & 255) == 0 && Environment.TickCount64 - start > (blocks == null ? 1200 : 4000))
                throw new TimeoutException("Thumbnail render budget exceeded.");
            int o0, o1, o2;
            if (binaryStl != null)
            {
                o0 = blocks?.Offset(t) ?? (96 + t * 50);
                o1 = o0 + 12;
                o2 = o1 + 12;
            }
            else if (indices is not null)
            {
                o0 = (int)indices[t * 3] * MeshData.FloatsPerVertex;
                o1 = (int)indices[t * 3 + 1] * MeshData.FloatsPerVertex;
                o2 = (int)indices[t * 3 + 2] * MeshData.FloatsPerVertex;
                if ((uint)o0 >= (uint)verts.Length || (uint)o1 >= (uint)verts.Length || (uint)o2 >= (uint)verts.Length)
                    continue;
            }
            else
            {
                o0 = t * 3 * MeshData.FloatsPerVertex;
                const int stride = MeshData.FloatsPerVertex * 3;
                if (t > 0 && verts[o0] == verts[o0-stride] &&
                    verts.AsSpan(o0,stride).SequenceEqual(verts.AsSpan(o0-stride,stride))) continue;
                o1 = o0 + MeshData.FloatsPerVertex;
                o2 = o1 + MeshData.FloatsPerVertex;
            }

            Vector3 p0 = Position(o0) - center;
            float p0x = p0.X, p0y = p0.Y, p0z = p0.Z;
            Vector3 p1 = Position(o1) - center;
            float p1x = p1.X, p1y = p1.Y, p1z = p1.Z;
            Vector3 p2 = Position(o2) - center;
            float p2x = p2.X, p2y = p2.Y, p2z = p2.Z;
            float x0 = halfW + (p0x * right.X + p0y * right.Y + p0z * right.Z - midU) * scale;
            float y0 = halfH - (p0x * up.X + p0y * up.Y + p0z * up.Z - midV) * scale;
            float z0 = p0x * viewDir.X + p0y * viewDir.Y + p0z * viewDir.Z;

            float x1 = halfW + (p1x * right.X + p1y * right.Y + p1z * right.Z - midU) * scale;
            float y1 = halfH - (p1x * up.X + p1y * up.Y + p1z * up.Z - midV) * scale;
            float z1 = p1x * viewDir.X + p1y * viewDir.Y + p1z * viewDir.Z;

            float x2 = halfW + (p2x * right.X + p2y * right.Y + p2z * right.Z - midU) * scale;
            float y2 = halfH - (p2x * up.X + p2y * up.Y + p2z * up.Z - midV) * scale;
            float z2 = p2x * viewDir.X + p2y * viewDir.Y + p2z * viewDir.Z;

            float area = (x1 - x0) * (y2 - y0) - (y1 - y0) * (x2 - x0);
            if (MathF.Abs(area) < 1e-4f)
                continue;

            int minX = Math.Max(0, (int)MathF.Ceiling(MathF.Min(x0, MathF.Min(x1, x2)) - 0.5f));
            int maxX = Math.Min(w - 1, (int)MathF.Floor(MathF.Max(x0, MathF.Max(x1, x2)) - 0.5f));
            int minY = Math.Max(0, (int)MathF.Ceiling(MathF.Min(y0, MathF.Min(y1, y2)) - 0.5f));
            int maxY = Math.Min(h - 1, (int)MathF.Floor(MathF.Max(y0, MathF.Max(y1, y2)) - 0.5f));
            if (minX > maxX || minY > maxY)
                continue;

            float e1x = p1x - p0x, e1y = p1y - p0y, e1z = p1z - p0z;
            float e2x = p2x - p0x, e2y = p2y - p0y, e2z = p2z - p0z;
            float nx = e1y * e2z - e1z * e2y;
            float ny = e1z * e2x - e1x * e2z;
            float nz = e1x * e2y - e1y * e2x;
            float nLenSq = nx * nx + ny * ny + nz * nz;
            if (nLenSq > 1e-18f)
            {
                float inv = 1f / MathF.Sqrt(nLenSq);
                nx *= inv; ny *= inv; nz *= inv;
            }
            else
            {
                nx = viewDir.X; ny = viewDir.Y; nz = viewDir.Z;
            }

            if (nx * viewDir.X + ny * viewDir.Y + nz * viewDir.Z < 0f)
            {
                nx = -nx; ny = -ny; nz = -nz;
            }

            float d1 = MathF.Max(nx * l1.X + ny * l1.Y + nz * l1.Z, 0f);
            float d2 = MathF.Max(nx * l2.X + ny * l2.Y + nz * l2.Z, 0f);
            float d3 = MathF.Max(nx * l3.X + ny * l3.Y + nz * l3.Z, 0f);
            float ndh = MathF.Max(nx * h1.X + ny * h1.Y + nz * h1.Z, 0f);
            float spec = MathF.Pow(ndh, 36f) * 0.28f;

            float hemi = (nx * up.X + ny * up.Y + nz * up.Z) * 0.5f + 0.5f;
            float ambR = 0.08f + 0.12f * hemi;
            float ambG = 0.10f + 0.12f * hemi;
            float ambB = 0.14f + 0.14f * hemi;

            float baseR, baseG, baseB;
            if (useVertexColors)
            {
                baseR = (verts[o0 + 6] + verts[o1 + 6] + verts[o2 + 6]) * (1f / 3f);
                baseG = (verts[o0 + 7] + verts[o1 + 7] + verts[o2 + 7]) * (1f / 3f);
                baseB = (verts[o0 + 8] + verts[o1 + 8] + verts[o2 + 8]) * (1f / 3f);
            }
            else if (binaryStl != null)
            {
                int attr = BitConverter.ToUInt16(binaryStl, o0 + 36);
                bool magics = header is >= 0 and <= 70;
                var color = objectColor;
                if (((attr & 0x8000) != 0) != magics)
                {
                    int low = attr & 31, high = (attr >> 10) & 31;
                    color = new Vector3(magics ? low : high, (attr >> 5) & 31, magics ? high : low) / 31f;
                }
                (baseR, baseG, baseB) = (color.X, color.Y, color.Z);
            }
            else
            {
                baseR = thumbTint.X;
                baseG = thumbTint.Y;
                baseB = thumbTint.Z;
            }

            float lr = ambR + 0.90f * d1 + 0.18f * d2 + 0.22f * d3;
            float lg = ambG + 0.88f * d1 + 0.24f * d2 + 0.24f * d3;
            float lb = ambB + 0.86f * d1 + 0.34f * d2 + 0.28f * d3;

            float cr = baseR * lr + spec;
            float cg = baseG * lg + spec;
            float cb = baseB * lb + spec;

            cr = (cr / (cr + 0.32f)) * 1.24f;
            cg = (cg / (cg + 0.32f)) * 1.24f;
            cb = (cb / (cb + 0.32f)) * 1.24f;

            byte bR = ToByte(cr);
            byte bG = ToByte(cg);
            byte bB = ToByte(cb);

            if (area < 0f)
            {
                (x1, x2) = (x2, x1);
                (y1, y2) = (y2, y1);
                (z1, z2) = (z2, z1);
                area = -area;
            }

            float invArea = 1f / area;

            float a12 = y1 - y2, b12 = x2 - x1;
            float a20 = y2 - y0, b20 = x0 - x2;
            float a01 = y0 - y1, b01 = x1 - x0;

            float startX = minX + 0.5f;
            float startY = minY + 0.5f;

            float w0Row = (x2 - x1) * (startY - y1) - (y2 - y1) * (startX - x1);
            float w1Row = (x0 - x2) * (startY - y2) - (y0 - y2) * (startX - x2);
            float w2Row = (x1 - x0) * (startY - y0) - (y1 - y0) * (startX - x0);

            for (int py = minY; py <= maxY; py++)
            {
                float w0 = w0Row;
                float w1 = w1Row;
                float w2 = w2Row;
                int rowOffset = py * w;

                for (int px = minX; px <= maxX; px++)
                {
                    if (w0 >= 0f && w1 >= 0f && w2 >= 0f)
                    {
                        float z = (w0 * z0 + w1 * z1 + w2 * z2) * invArea;
                        int idx = rowOffset + px;
                        if (z > zb[idx])
                        {
                            zb[idx] = z;
                            int p = idx * 4;
                            fb[p] = bB;
                            fb[p + 1] = bG;
                            fb[p + 2] = bR;
                            fb[p + 3] = 255;
                        }
                    }
                    w0 += a12;
                    w1 += a20;
                    w2 += a01;
                }

                w0Row += b12;
                w1Row += b20;
                w2Row += b01;
            }
        }

        return fb;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte ToByte(float v)
    {
        int i = (int)(v * 255f + 0.5f);
        return (byte)(i < 0 ? 0 : i > 255 ? 255 : i);
    }
}
