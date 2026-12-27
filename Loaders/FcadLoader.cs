using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Text.Json;
using FCAD3DViewer.Models;

namespace FCAD3DViewer.Loaders;

/// <summary>
/// Loads FantasyCAD (.fcad / .fantasycad / .clay) project files.
/// Supports chunked RLE/raw SDF voxel worlds (via Marching Cubes) + scene primitive shapes,
/// as well as ZIP-packaged .fcad archives.
/// </summary>
public static class FcadLoader
{
    private const int ChunkSize = 16;
    private const int ChunkVoxels = ChunkSize * ChunkSize * ChunkSize; // 4096
    private const int KeyBias = 512;

    public static MeshData Load(string path)
    {
        return Load(File.ReadAllBytes(path));
    }

    public static MeshData Load(byte[] data)
    {
        if (data.Length == 0)
            throw new InvalidDataException("Empty FCAD file.");

        // Support ZIP-wrapped .fcad archives if present
        if (data.Length >= 4 && data[0] == 0x50 && data[1] == 0x4B && data[2] == 0x03 && data[3] == 0x04)
        {
            return LoadFromZip(data);
        }

        using var doc = JsonDocument.Parse(data, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });

        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid FCAD file: expected JSON object.");

        // If it's actually a glTF JSON stored with .fcad extension
        if (root.TryGetProperty("asset", out _) && root.TryGetProperty("meshes", out _))
        {
            var gltf = GltfLoader.Load(data);
            gltf.FormatName = "FCAD";
            return gltf;
        }

        var vertices = new List<float>(65536);
        bool hasColors = false;

        if (root.TryGetProperty("parts", out var parts))
        {
            ReadDesign(root, parts, vertices);
            hasColors = true;
        }

        // 1. Extract voxel clay mesh via Marching Cubes
        if (root.TryGetProperty("voxels", out var voxelsEl) && voxelsEl.ValueKind == JsonValueKind.Object)
        {
            Matrix4x4 clayMatrix = Matrix4x4.Identity;
            if (root.TryGetProperty("clayTransform", out var transformEl) && transformEl.ValueKind == JsonValueKind.Object)
                clayMatrix = ReadTransform(transformEl);

            if (ExtractVoxels(voxelsEl, clayMatrix, vertices))
                hasColors = true;
        }

        // 2. Extract primitive / pottery shapes
        if (root.TryGetProperty("shapes", out var shapesEl) && shapesEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var shapeEl in shapesEl.EnumerateArray())
            {
                if (shapeEl.ValueKind != JsonValueKind.Object)
                    continue;

                string type = shapeEl.TryGetProperty("type", out var tEl) ? (tEl.GetString() ?? "box") : "box";
                Vector3 color = shapeEl.TryGetProperty("color", out var cEl)
                    ? ParseHexColor(cEl.GetString(), MeshData.DefaultColor)
                    : MeshData.DefaultColor;
                Matrix4x4 matrix = ReadTransform(shapeEl);

                AddShapeMesh(type, shapeEl, matrix, color, vertices);
                hasColors = true;
            }
        }

        var mesh = new MeshData
        {
            Vertices = vertices.ToArray(),
            Indices = null,
            HasVertexColors = hasColors,
            FormatName = "FCAD"
        };
        mesh.ComputeBounds();
        return mesh;
    }

    private static MeshData LoadFromZip(byte[] data)
    {
        using var ms = new MemoryStream(data, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);

        foreach (var entry in archive.Entries)
        {
            string ext = Path.GetExtension(entry.Name).ToLowerInvariant();
            if (ext is ".json" or ".fcad" or ".clay" or ".fantasycad")
            {
                using var es = entry.Open();
                using var copy = new MemoryStream();
                es.CopyTo(copy);
                return Load(copy.ToArray());
            }
        }

        foreach (var entry in archive.Entries)
        {
            string ext = Path.GetExtension(entry.Name).ToLowerInvariant();
            if (ext is ".stl" or ".glb" or ".obj" or ".ply")
            {
                using var es = entry.Open();
                using var copy = new MemoryStream();
                es.CopyTo(copy);
                byte[] bytes = copy.ToArray();
                MeshData m = ext switch
                {
                    ".stl" => StlLoader.Load(bytes),
                    ".glb" => GltfLoader.Load(bytes),
                    ".obj" => ObjLoader.Load(bytes),
                    ".ply" => PlyLoader.Load(new MemoryStream(bytes, writable: false)),
                    _ => throw new NotSupportedException()
                };
                m.FormatName = "FCAD";
                return m;
            }
        }

        throw new InvalidDataException("FCAD archive does not contain a recognized 3D model or project JSON.");
    }

    private sealed class VoxelChunkData
    {
        public int Cx, Cy, Cz;
        public float[] Sdf = new float[ChunkVoxels];
        public byte[] Colors = new byte[ChunkVoxels];
    }

    private static int PackChunkKey(int cx, int cy, int cz) =>
        ((cx + KeyBias) << 20) | ((cy + KeyBias) << 10) | (cz + KeyBias);

    private static bool ExtractVoxels(JsonElement voxelsEl, Matrix4x4 clayMatrix, List<float> outVerts)
    {
        if (!voxelsEl.TryGetProperty("chunks", out var chunksEl) || chunksEl.ValueKind != JsonValueKind.Array)
            return false;

        float voxelSize = voxelsEl.TryGetProperty("voxelSize", out var vsEl) && vsEl.TryGetSingle(out float vs) && vs > 0
            ? vs
            : 0.03f;

        // Parse color palette
        var palette = new List<Vector3>();
        if (voxelsEl.TryGetProperty("palette", out var palEl) && palEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in palEl.EnumerateArray())
                palette.Add(ParseHexColor(p.GetString(), MeshData.DefaultColor));
        }
        if (palette.Count == 0)
            palette.Add(MeshData.DefaultColor);

        var chunks = new Dictionary<int, VoxelChunkData>();
        foreach (var cEl in chunksEl.EnumerateArray())
        {
            if (cEl.ValueKind != JsonValueKind.Object) continue;
            if (!cEl.TryGetProperty("cx", out var cxEl) || !cEl.TryGetProperty("cy", out var cyEl) || !cEl.TryGetProperty("cz", out var czEl))
                continue;

            var chunk = new VoxelChunkData
            {
                Cx = cxEl.GetInt32(),
                Cy = cyEl.GetInt32(),
                Cz = czEl.GetInt32()
            };

            // Decode SDF
            if (cEl.TryGetProperty("sdfRle", out var sdfRleEl) && sdfRleEl.ValueKind == JsonValueKind.Array)
            {
                DecodeSdfRle(sdfRleEl, chunk.Sdf);
            }
            else if (cEl.TryGetProperty("sdf", out var sdfEl) && sdfEl.ValueKind == JsonValueKind.Array)
            {
                int idx = 0;
                foreach (var v in sdfEl.EnumerateArray())
                {
                    if (idx >= ChunkVoxels) break;
                    chunk.Sdf[idx++] = v.GetSingle();
                }
            }
            else
            {
                Array.Fill(chunk.Sdf, 32767f);
            }

            // Decode Colors
            if (cEl.TryGetProperty("colorsRle", out var colRleEl) && colRleEl.ValueKind == JsonValueKind.Array)
            {
                DecodeColorsRle(colRleEl, chunk.Colors);
            }
            else if (cEl.TryGetProperty("colors", out var colEl) && colEl.ValueKind == JsonValueKind.Array)
            {
                int count = colEl.GetArrayLength();
                if (count == ChunkVoxels)
                {
                    int idx = 0;
                    foreach (var v in colEl.EnumerateArray())
                    {
                        if (idx >= ChunkVoxels) break;
                        chunk.Colors[idx++] = (byte)(v.GetInt32() & 0xFF);
                    }
                }
                else if (count == ChunkVoxels / 2)
                {
                    int idx = 0;
                    foreach (var v in colEl.EnumerateArray())
                    {
                        int b = v.GetInt32();
                        if (idx < ChunkVoxels) chunk.Colors[idx++] = (byte)(b & 0x0F);
                        if (idx < ChunkVoxels) chunk.Colors[idx++] = (byte)((b >> 4) & 0x0F);
                    }
                }
            }

            chunks[PackChunkKey(chunk.Cx, chunk.Cy, chunk.Cz)] = chunk;
        }

        if (chunks.Count == 0)
            return false;

        Matrix4x4.Invert(clayMatrix, out var invClay);
        Matrix4x4 normalMatrix = Matrix4x4.Transpose(invClay);

        float SampleSdf(VoxelChunkData center, int lx, int ly, int lz)
        {
            int cx = center.Cx, cy = center.Cy, cz = center.Cz;
            if (lx < 0) { cx--; lx += ChunkSize; } else if (lx >= ChunkSize) { cx++; lx -= ChunkSize; }
            if (ly < 0) { cy--; ly += ChunkSize; } else if (ly >= ChunkSize) { cy++; ly -= ChunkSize; }
            if (lz < 0) { cz--; lz += ChunkSize; } else if (lz >= ChunkSize) { cz++; lz -= ChunkSize; }

            VoxelChunkData? target = (cx == center.Cx && cy == center.Cy && cz == center.Cz)
                ? center
                : (chunks.TryGetValue(PackChunkKey(cx, cy, cz), out var found) ? found : null);

            if (target is null) return 32767f;
            return target.Sdf[lx + ((ly + (lz << 4)) << 4)];
        }

        Vector3 SampleColor(VoxelChunkData center, int lx, int ly, int lz)
        {
            int cx = center.Cx, cy = center.Cy, cz = center.Cz;
            if (lx < 0) { cx--; lx += ChunkSize; } else if (lx >= ChunkSize) { cx++; lx -= ChunkSize; }
            if (ly < 0) { cy--; ly += ChunkSize; } else if (ly >= ChunkSize) { cy++; ly -= ChunkSize; }
            if (lz < 0) { cz--; lz += ChunkSize; } else if (lz >= ChunkSize) { cz++; lz -= ChunkSize; }

            VoxelChunkData? target = (cx == center.Cx && cy == center.Cy && cz == center.Cz)
                ? center
                : (chunks.TryGetValue(PackChunkKey(cx, cy, cz), out var found) ? found : null);

            if (target is null) return palette[0];
            int idx = target.Colors[lx + ((ly + (lz << 4)) << 4)];
            return (uint)idx < (uint)palette.Count ? palette[idx] : palette[0];
        }

        var cornerVal = new float[8];
        var cornerPos = new Vector3[8];
        var cornerNorm = new Vector3[8];
        var cornerCol = new Vector3[8];
        var edgePos = new Vector3[12];
        var edgeNorm = new Vector3[12];
        var edgeCol = new Vector3[12];

        foreach (var chunk in chunks.Values)
        {
            int baseX = chunk.Cx * ChunkSize;
            int baseY = chunk.Cy * ChunkSize;
            int baseZ = chunk.Cz * ChunkSize;

            for (int lz = 0; lz < ChunkSize; lz++)
            {
                for (int ly = 0; ly < ChunkSize; ly++)
                {
                    for (int lx = 0; lx < ChunkSize; lx++)
                    {
                        int cubeIndex = 0;
                        for (int c = 0; c < 8; c++)
                        {
                            var off = MarchingCubesTables.CornerOffsets[c];
                            float val = SampleSdf(chunk, lx + off[0], ly + off[1], lz + off[2]);
                            cornerVal[c] = val;
                            if (val < 0f) cubeIndex |= 1 << c;
                        }

                        int edgeMask = MarchingCubesTables.EdgeTable[cubeIndex];
                        if (edgeMask == 0) continue;

                        for (int c = 0; c < 8; c++)
                        {
                            var off = MarchingCubesTables.CornerOffsets[c];
                            int cxL = lx + off[0];
                            int cyL = ly + off[1];
                            int czL = lz + off[2];

                            cornerPos[c] = new Vector3(
                                (baseX + cxL) * voxelSize,
                                (baseY + cyL) * voxelSize,
                                (baseZ + czL) * voxelSize);

                            float nx = SampleSdf(chunk, cxL + 1, cyL, czL) - SampleSdf(chunk, cxL - 1, cyL, czL);
                            float ny = SampleSdf(chunk, cxL, cyL + 1, czL) - SampleSdf(chunk, cxL, cyL - 1, czL);
                            float nz = SampleSdf(chunk, cxL, cyL, czL + 1) - SampleSdf(chunk, cxL, cyL, czL - 1);
                            var n = new Vector3(nx, ny, nz);
                            float len = n.Length();
                            cornerNorm[c] = len > 1e-6f ? n / len : Vector3.UnitY;
                            cornerCol[c] = SampleColor(chunk, cxL, cyL, czL);
                        }

                        for (int e = 0; e < 12; e++)
                        {
                            if ((edgeMask & (1 << e)) == 0) continue;
                            int c0 = MarchingCubesTables.EdgeCorners[e][0];
                            int c1 = MarchingCubesTables.EdgeCorners[e][1];
                            float v0 = cornerVal[c0];
                            float v1 = cornerVal[c1];
                            float denom = v1 - v0;
                            float t = MathF.Abs(denom) > 1e-6f ? Math.Clamp(-v0 / denom, 0f, 1f) : 0.5f;

                            edgePos[e] = Vector3.Lerp(cornerPos[c0], cornerPos[c1], t);
                            var en = Vector3.Lerp(cornerNorm[c0], cornerNorm[c1], t);
                            float elen = en.Length();
                            edgeNorm[e] = elen > 1e-6f ? en / elen : Vector3.UnitY;
                            edgeCol[e] = Vector3.Lerp(cornerCol[c0], cornerCol[c1], t);
                        }

                        int[] tris = MarchingCubesTables.TriTable[cubeIndex];
                        for (int i = 0; i < tris.Length && tris[i] != -1; i += 3)
                        {
                            int e0 = tris[i];
                            int e1 = tris[i + 1];
                            int e2 = tris[i + 2];

                            EmitVertex(outVerts, edgePos[e0], edgeNorm[e0], edgeCol[e0], clayMatrix, normalMatrix);
                            EmitVertex(outVerts, edgePos[e1], edgeNorm[e1], edgeCol[e1], clayMatrix, normalMatrix);
                            EmitVertex(outVerts, edgePos[e2], edgeNorm[e2], edgeCol[e2], clayMatrix, normalMatrix);
                        }
                    }
                }
            }
        }

        return outVerts.Count > 0;
    }

    private static void DecodeSdfRle(JsonElement rleEl, float[] dest)
    {
        Array.Fill(dest, 32767f);
        int pos = 0;
        bool isVal = true;
        float val = 32767f;
        foreach (var item in rleEl.EnumerateArray())
        {
            if (isVal)
            {
                val = item.GetSingle();
            }
            else
            {
                int run = item.GetInt32();
                int end = Math.Min(dest.Length, pos + run);
                for (int i = pos; i < end; i++) dest[i] = val;
                pos = end;
                if (pos >= dest.Length) break;
            }
            isVal = !isVal;
        }
    }

    private static void DecodeColorsRle(JsonElement rleEl, byte[] dest)
    {
        int pos = 0;
        bool isVal = true;
        byte val = 0;
        foreach (var item in rleEl.EnumerateArray())
        {
            if (isVal)
            {
                val = (byte)(item.GetInt32() & 0xFF);
            }
            else
            {
                int run = item.GetInt32();
                int end = Math.Min(dest.Length, pos + run);
                for (int i = pos; i < end; i++) dest[i] = val;
                pos = end;
                if (pos >= dest.Length) break;
            }
            isVal = !isVal;
        }
    }

    private static void EmitVertex(
        List<float> outVerts,
        Vector3 pos,
        Vector3 norm,
        Vector3 col,
        Matrix4x4 transform,
        Matrix4x4 normalMatrix)
    {
        var p = Vector3.Transform(pos, transform);
        var n = Vector3.TransformNormal(norm, normalMatrix);
        float len = n.Length();
        if (len > 1e-6f) n /= len; else n = Vector3.UnitY;

        outVerts.Add(p.X); outVerts.Add(p.Y); outVerts.Add(p.Z);
        outVerts.Add(n.X); outVerts.Add(n.Y); outVerts.Add(n.Z);
        outVerts.Add(col.X); outVerts.Add(col.Y); outVerts.Add(col.Z);
    }

    // Studio stores Z-up parts with their origin at the bottom center.
    private static void ReadDesign(JsonElement root, JsonElement parts, List<float> output)
    {
        static Vector3 Vec(JsonElement e) => new(e[0].GetSingle(),e[1].GetSingle(),e[2].GetSingle());
        var up = Matrix4x4.CreateRotationX(-MathF.PI/2);
        bool baked = root.TryGetProperty("fcadPreview", out var preview);
        foreach (var part in (baked ? preview : parts).EnumerateArray())
        {
            if (part.TryGetProperty("hidden",out var hidden) && hidden.ValueKind==JsonValueKind.True ||
                part.TryGetProperty("negative",out var neg) && neg.ValueKind==JsonValueKind.True) continue;
            var color = part.TryGetProperty("color",out var c) ? ParseHexColor(c.GetString(),MeshData.DefaultColor) : MeshData.DefaultColor;
            var pos = Vec(part.GetProperty("pos"));
            var type = baked ? "mesh" : part.GetProperty("type").GetString();
            var size = baked ? Vector3.One : Vec(part.GetProperty("size"));
            if (type == "mesh")
            {
                var p = part.GetProperty("params");
                var points = p.GetProperty("vertices").GetBytesFromBase64();
                var indices = p.GetProperty("indices").GetBytesFromBase64();
                if (points.Length%12!=0 || indices.Length%12!=0 || points.Length==0) throw new InvalidDataException();
                Vector3 Point(int i) => new(BitConverter.ToSingle(points,i),BitConverter.ToSingle(points,i+4),BitConverter.ToSingle(points,i+8));
                var scale=Vector3.One;
                if (!baked)
                {
                    var lo=Point(0); var hi=lo;
                    for(int i=12;i<points.Length;i+=12){var v=Point(i);lo=Vector3.Min(lo,v);hi=Vector3.Max(hi,v);}
                    scale=size/Vector3.Max(hi-lo,new Vector3(1e-7f));
                    pos-=new Vector3((lo.X+hi.X)/2,(lo.Y+hi.Y)/2,lo.Z)*scale;
                }
                Vector3 At(int i) => pos + Point(checked(BitConverter.ToInt32(indices,i)*12))*scale;
                for(int i=0;i<indices.Length;i+=12)
                {
                    var a=At(i); var b=At(i+4); var d=At(i+8);
                    var n=Vector3.Cross(b-a,d-a);
                    if (!(n.LengthSquared()>0)) continue;
                    EmitVertex(output,a,n,color,up,up);
                    EmitVertex(output,b,n,color,up,up);
                    EmitVertex(output,d,n,color,up,up);
                }
                continue;
            }
            var m = Matrix4x4.CreateScale(size.X,size.Z,size.Y)*Matrix4x4.CreateTranslation(Vector3.Transform(pos+Vector3.UnitZ*size.Z/2,up));
            Matrix4x4.Invert(m,out var inv);
            var nm=Matrix4x4.Transpose(inv);
            switch(type)
            {
                case "block": AddBox(1,1,1,m,nm,color,output); break;
                case "sphere": AddUvSphere(.5f,32,16,m,nm,color,output); break;
                case "disc": case "cone": AddCylinder(type=="cone"?0:.5f,.5f,1,48,m,nm,color,output); break;
                default: throw new InvalidDataException("Re-save this design in FantasyCAD to include a 3D preview.");
            }
        }
    }

    private static Matrix4x4 ReadTransform(JsonElement el)
    {
        Vector3 pos = Vector3.Zero;
        Quaternion rot = Quaternion.Identity;
        Vector3 scale = Vector3.One;

        if (el.TryGetProperty("position", out var pEl) && pEl.ValueKind == JsonValueKind.Array && pEl.GetArrayLength() >= 3)
            pos = new Vector3(pEl[0].GetSingle(), pEl[1].GetSingle(), pEl[2].GetSingle());

        if (el.TryGetProperty("quaternion", out var qEl) && qEl.ValueKind == JsonValueKind.Array && qEl.GetArrayLength() >= 4)
            rot = Quaternion.Normalize(new Quaternion(qEl[0].GetSingle(), qEl[1].GetSingle(), qEl[2].GetSingle(), qEl[3].GetSingle()));

        if (el.TryGetProperty("scale", out var sEl) && sEl.ValueKind == JsonValueKind.Array && sEl.GetArrayLength() >= 3)
            scale = new Vector3(sEl[0].GetSingle(), sEl[1].GetSingle(), sEl[2].GetSingle());

        return Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rot) * Matrix4x4.CreateTranslation(pos);
    }

    private static Vector3 ParseHexColor(string? hex, Vector3 fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        string s = hex.Trim().TrimStart('#');
        if (s.Length == 6 &&
            int.TryParse(s.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int r) &&
            int.TryParse(s.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int g) &&
            int.TryParse(s.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int b))
        {
            return new Vector3(r / 255f, g / 255f, b / 255f);
        }
        return fallback;
    }

    private static void AddShapeMesh(string type, JsonElement shapeEl, Matrix4x4 transform, Vector3 color, List<float> outVerts)
    {
        Matrix4x4.Invert(transform, out var inv);
        Matrix4x4 normalMatrix = Matrix4x4.Transpose(inv);

        switch (type.ToLowerInvariant())
        {
            case "sphere":
            case "capsule":
            case "dome":
                AddUvSphere(0.5f, 20, 14, transform, normalMatrix, color, outVerts);
                break;
            case "cylinder":
                AddCylinder(0.5f, 0.5f, 1.0f, 24, transform, normalMatrix, color, outVerts);
                break;
            case "cone":
            case "pyramid":
                AddCylinder(0.0f, 0.5f, 1.0f, type.Equals("pyramid", StringComparison.OrdinalIgnoreCase) ? 4 : 24, transform, normalMatrix, color, outVerts);
                break;
            case "torus":
                AddTorus(0.4f, 0.16f, 24, 14, transform, normalMatrix, color, outVerts);
                break;
            default:
                AddBox(1.0f, 1.0f, 1.0f, transform, normalMatrix, color, outVerts);
                break;
        }
    }

    private static void AddBox(float w, float h, float d, Matrix4x4 m, Matrix4x4 nm, Vector3 col, List<float> outVerts)
    {
        float hx = w * 0.5f, hy = h * 0.5f, hz = d * 0.5f;
        (Vector3 n, Vector3 a, Vector3 b, Vector3 c, Vector3 e)[] faces =
        [
            (Vector3.UnitZ,  new(-hx,-hy, hz), new( hx,-hy, hz), new( hx, hy, hz), new(-hx, hy, hz)),
            (-Vector3.UnitZ, new( hx,-hy,-hz), new(-hx,-hy,-hz), new(-hx, hy,-hz), new( hx, hy,-hz)),
            (Vector3.UnitX,  new( hx,-hy, hz), new( hx,-hy,-hz), new( hx, hy,-hz), new( hx, hy, hz)),
            (-Vector3.UnitX, new(-hx,-hy,-hz), new(-hx,-hy, hz), new(-hx, hy, hz), new(-hx, hy,-hz)),
            (Vector3.UnitY,  new(-hx, hy, hz), new( hx, hy, hz), new( hx, hy,-hz), new(-hx, hy,-hz)),
            (-Vector3.UnitY, new(-hx,-hy,-hz), new( hx,-hy,-hz), new( hx,-hy, hz), new(-hx,-hy, hz)),
        ];

        foreach (var (n, a, b, c, e) in faces)
        {
            EmitVertex(outVerts, a, n, col, m, nm);
            EmitVertex(outVerts, b, n, col, m, nm);
            EmitVertex(outVerts, c, n, col, m, nm);
            EmitVertex(outVerts, a, n, col, m, nm);
            EmitVertex(outVerts, c, n, col, m, nm);
            EmitVertex(outVerts, e, n, col, m, nm);
        }
    }

    private static void AddUvSphere(float r, int segs, int rings, Matrix4x4 m, Matrix4x4 nm, Vector3 col, List<float> outVerts)
    {
        for (int y = 0; y < rings; y++)
        {
            float v0 = (float)y / rings * MathF.PI;
            float v1 = (float)(y + 1) / rings * MathF.PI;
            for (int x = 0; x < segs; x++)
            {
                float u0 = (float)x / segs * MathF.PI * 2f;
                float u1 = (float)(x + 1) / segs * MathF.PI * 2f;

                var p00 = SpherePoint(u0, v0);
                var p10 = SpherePoint(u1, v0);
                var p11 = SpherePoint(u1, v1);
                var p01 = SpherePoint(u0, v1);

                EmitVertex(outVerts, p00 * r, p00, col, m, nm);
                EmitVertex(outVerts, p01 * r, p01, col, m, nm);
                EmitVertex(outVerts, p11 * r, p11, col, m, nm);

                EmitVertex(outVerts, p00 * r, p00, col, m, nm);
                EmitVertex(outVerts, p11 * r, p11, col, m, nm);
                EmitVertex(outVerts, p10 * r, p10, col, m, nm);
            }
        }
    }

    private static Vector3 SpherePoint(float u, float v) =>
        new(MathF.Sin(v) * MathF.Cos(u), MathF.Cos(v), MathF.Sin(v) * MathF.Sin(u));

    private static void AddCylinder(float rTop, float rBot, float h, int segs, Matrix4x4 m, Matrix4x4 nm, Vector3 col, List<float> outVerts)
    {
        float hy = h * 0.5f;
        for (int i = 0; i < segs; i++)
        {
            float a0 = (float)i / segs * MathF.PI * 2f;
            float a1 = (float)(i + 1) / segs * MathF.PI * 2f;
            float c0 = MathF.Cos(a0), s0 = MathF.Sin(a0);
            float c1 = MathF.Cos(a1), s1 = MathF.Sin(a1);

            var t0 = new Vector3(c0 * rTop, hy, s0 * rTop);
            var t1 = new Vector3(c1 * rTop, hy, s1 * rTop);
            var b0 = new Vector3(c0 * rBot, -hy, s0 * rBot);
            var b1 = new Vector3(c1 * rBot, -hy, s1 * rBot);
            var n0 = new Vector3(c0, 0, s0);
            var n1 = new Vector3(c1, 0, s1);

            EmitVertex(outVerts, b0, n0, col, m, nm);
            EmitVertex(outVerts, t0, n0, col, m, nm);
            EmitVertex(outVerts, t1, n1, col, m, nm);

            EmitVertex(outVerts, b0, n0, col, m, nm);
            EmitVertex(outVerts, t1, n1, col, m, nm);
            EmitVertex(outVerts, b1, n1, col, m, nm);

            // Bottom cap
            if (rBot > 0)
            {
                EmitVertex(outVerts, new Vector3(0, -hy, 0), -Vector3.UnitY, col, m, nm);
                EmitVertex(outVerts, b0, -Vector3.UnitY, col, m, nm);
                EmitVertex(outVerts, b1, -Vector3.UnitY, col, m, nm);
            }
            // Top cap
            if (rTop > 0)
            {
                EmitVertex(outVerts, new Vector3(0, hy, 0), Vector3.UnitY, col, m, nm);
                EmitVertex(outVerts, t1, Vector3.UnitY, col, m, nm);
                EmitVertex(outVerts, t0, Vector3.UnitY, col, m, nm);
            }
        }
    }

    private static void AddTorus(float majorR, float minorR, int majorSegs, int minorSegs, Matrix4x4 m, Matrix4x4 nm, Vector3 col, List<float> outVerts)
    {
        for (int i = 0; i < majorSegs; i++)
        {
            float u0 = (float)i / majorSegs * MathF.PI * 2f;
            float u1 = (float)(i + 1) / majorSegs * MathF.PI * 2f;
            for (int j = 0; j < minorSegs; j++)
            {
                float v0 = (float)j / minorSegs * MathF.PI * 2f;
                float v1 = (float)(j + 1) / minorSegs * MathF.PI * 2f;

                var (p00, n00) = TorusPoint(majorR, minorR, u0, v0);
                var (p10, n10) = TorusPoint(majorR, minorR, u1, v0);
                var (p11, n11) = TorusPoint(majorR, minorR, u1, v1);
                var (p01, n01) = TorusPoint(majorR, minorR, u0, v1);

                EmitVertex(outVerts, p00, n00, col, m, nm);
                EmitVertex(outVerts, p10, n10, col, m, nm);
                EmitVertex(outVerts, p11, n11, col, m, nm);

                EmitVertex(outVerts, p00, n00, col, m, nm);
                EmitVertex(outVerts, p11, n11, col, m, nm);
                EmitVertex(outVerts, p01, n01, col, m, nm);
            }
        }
    }

    private static (Vector3 Pos, Vector3 Norm) TorusPoint(float R, float r, float u, float v)
    {
        float cu = MathF.Cos(u), su = MathF.Sin(u);
        float cv = MathF.Cos(v), sv = MathF.Sin(v);
        var norm = new Vector3(cu * cv, sv, su * cv);
        var pos = new Vector3((R + r * cv) * cu, r * sv, (R + r * cv) * su);
        return (pos, norm);
    }
}
