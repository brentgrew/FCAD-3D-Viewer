using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using FCAD3DViewer.Models;

namespace FCAD3DViewer.Loaders;

public static class GltfLoader
{
    public static MeshData Load(string path) => Load(File.ReadAllBytes(path), Path.GetDirectoryName(path));

    public static MeshData Load(byte[] fileBytes, string? baseDir = null)
    {
        JsonDocument doc;
        byte[]? glbBin = null;
        bool isGlb = fileBytes.Length >= 12 &&
                     BinaryPrimitives.ReadUInt32LittleEndian(fileBytes.AsSpan(0, 4)) == 0x46546C67; // "glTF"

        if (isGlb)
        {
            uint version = BinaryPrimitives.ReadUInt32LittleEndian(fileBytes.AsSpan(4, 4));
            if (version != 2)
                throw new NotSupportedException($"Unsupported GLB version: {version}");

            int offset = 12;
            byte[]? jsonBytes = null;
            while (offset + 8 <= fileBytes.Length)
            {
                uint chunkLen = BinaryPrimitives.ReadUInt32LittleEndian(fileBytes.AsSpan(offset, 4));
                uint chunkType = BinaryPrimitives.ReadUInt32LittleEndian(fileBytes.AsSpan(offset + 4, 4));
                offset += 8;

                if (offset + chunkLen > fileBytes.Length)
                    break;

                if (chunkType == 0x4E4F534A) // JSON
                {
                    jsonBytes = fileBytes.AsSpan(offset, (int)chunkLen).ToArray();
                }
                else if (chunkType == 0x004E4942) // BIN
                {
                    glbBin = fileBytes.AsSpan(offset, (int)chunkLen).ToArray();
                }
                offset += (int)chunkLen;
            }

            if (jsonBytes is null)
                throw new InvalidDataException("GLB file missing JSON chunk.");
            doc = JsonDocument.Parse(jsonBytes);
        }
        else
        {
            doc = JsonDocument.Parse(fileBytes);
        }

        using (doc)
        {
            var root = doc.RootElement;
            var buffers = LoadBuffers(root, baseDir, glbBin);
            var bufferViews = LoadBufferViews(root);
            var accessors = LoadAccessors(root);
            var materialColors = LoadMaterialColors(root);

            var outVerts = new List<float>(4096 * MeshData.FloatsPerVertex);
            var outIndices = new List<uint>(4096 * 3);
            bool anyColor = false;
            bool anyMissingNormals = false;

            if (root.TryGetProperty("meshes", out var meshesElem) && meshesElem.ValueKind == JsonValueKind.Array)
            {
                if (root.TryGetProperty("nodes", out var nodesElem) && nodesElem.ValueKind == JsonValueKind.Array)
                {
                    var rootNodeIndices = GetRootNodes(root, nodesElem.GetArrayLength());
                    foreach (int nodeIdx in rootNodeIndices)
                    {
                        TraverseNode(nodesElem, meshesElem, nodeIdx, Matrix4x4.Identity,
                            buffers, bufferViews, accessors, materialColors,
                            outVerts, outIndices, ref anyColor, ref anyMissingNormals);
                    }
                }
                else
                {
                    for (int m = 0; m < meshesElem.GetArrayLength(); m++)
                    {
                        EmitMesh(meshesElem[m], Matrix4x4.Identity,
                            buffers, bufferViews, accessors, materialColors,
                            outVerts, outIndices, ref anyColor, ref anyMissingNormals);
                    }
                }
            }

            var vertArr = outVerts.ToArray();
            var idxArr = outIndices.ToArray();
            if (anyMissingNormals && vertArr.Length > 0 && idxArr.Length > 0)
            {
                // Recompute normals only for vertices with zero normal
                ComputeMissingNormals(vertArr, idxArr);
            }

            var mesh = new MeshData
            {
                Vertices = vertArr,
                Indices = idxArr,
                HasVertexColors = anyColor,
                FormatName = isGlb ? "GLB (glTF 2.0)" : "glTF 2.0"
            };
            mesh.ComputeBounds();
            return mesh;
        }
    }

    private sealed class BufferViewInfo
    {
        public int Buffer;
        public int ByteOffset;
        public int ByteLength;
        public int ByteStride;
    }

    private sealed class AccessorInfo
    {
        public int BufferView = -1;
        public int ByteOffset;
        public int ComponentType;
        public int Count;
        public string Type = "";
        public bool Normalized;
    }

    private static List<byte[]> LoadBuffers(JsonElement root, string? baseDir, byte[]? glbBin)
    {
        var result = new List<byte[]>();
        if (!root.TryGetProperty("buffers", out var buffersElem) || buffersElem.ValueKind != JsonValueKind.Array)
            return result;

        int i = 0;
        foreach (var b in buffersElem.EnumerateArray())
        {
            if (b.TryGetProperty("uri", out var uriProp) && uriProp.ValueKind == JsonValueKind.String)
            {
                string uri = uriProp.GetString() ?? "";
                if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    int comma = uri.IndexOf(',');
                    result.Add(comma >= 0 ? Convert.FromBase64String(uri.Substring(comma + 1)) : []);
                }
                else if (baseDir is not null)
                {
                    string fullPath = Path.Combine(baseDir, Uri.UnescapeDataString(uri));
                    result.Add(File.Exists(fullPath) ? File.ReadAllBytes(fullPath) : []);
                }
                else
                {
                    result.Add([]);
                }
            }
            else if (i == 0 && glbBin is not null)
            {
                result.Add(glbBin);
            }
            else
            {
                result.Add([]);
            }
            i++;
        }
        return result;
    }

    private static List<BufferViewInfo> LoadBufferViews(JsonElement root)
    {
        var list = new List<BufferViewInfo>();
        if (!root.TryGetProperty("bufferViews", out var bvElem) || bvElem.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var bv in bvElem.EnumerateArray())
        {
            list.Add(new BufferViewInfo
            {
                Buffer = bv.TryGetProperty("buffer", out var b) ? b.GetInt32() : 0,
                ByteOffset = bv.TryGetProperty("byteOffset", out var bo) ? bo.GetInt32() : 0,
                ByteLength = bv.TryGetProperty("byteLength", out var bl) ? bl.GetInt32() : 0,
                ByteStride = bv.TryGetProperty("byteStride", out var bs) ? bs.GetInt32() : 0
            });
        }
        return list;
    }

    private static List<AccessorInfo> LoadAccessors(JsonElement root)
    {
        var list = new List<AccessorInfo>();
        if (!root.TryGetProperty("accessors", out var accElem) || accElem.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var acc in accElem.EnumerateArray())
        {
            list.Add(new AccessorInfo
            {
                BufferView = acc.TryGetProperty("bufferView", out var bv) ? bv.GetInt32() : -1,
                ByteOffset = acc.TryGetProperty("byteOffset", out var bo) ? bo.GetInt32() : 0,
                ComponentType = acc.TryGetProperty("componentType", out var ct) ? ct.GetInt32() : 5126,
                Count = acc.TryGetProperty("count", out var cnt) ? cnt.GetInt32() : 0,
                Type = acc.TryGetProperty("type", out var t) ? (t.GetString() ?? "") : "",
                Normalized = acc.TryGetProperty("normalized", out var n) && n.GetBoolean()
            });
        }
        return list;
    }

    private static List<Vector3?> LoadMaterialColors(JsonElement root)
    {
        var list = new List<Vector3?>();
        if (!root.TryGetProperty("materials", out var mats) || mats.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var mat in mats.EnumerateArray())
        {
            Vector3? col = null;
            if (mat.TryGetProperty("pbrMetallicRoughness", out var pbr) &&
                pbr.TryGetProperty("baseColorFactor", out var bcf) &&
                bcf.ValueKind == JsonValueKind.Array && bcf.GetArrayLength() >= 3)
            {
                col = new Vector3(bcf[0].GetSingle(), bcf[1].GetSingle(), bcf[2].GetSingle());
            }
            list.Add(col);
        }
        return list;
    }

    private static List<int> GetRootNodes(JsonElement root, int nodeCount)
    {
        var roots = new List<int>();
        if (root.TryGetProperty("scenes", out var scenes) && scenes.ValueKind == JsonValueKind.Array && scenes.GetArrayLength() > 0)
        {
            int sceneIdx = root.TryGetProperty("scene", out var sProp) ? sProp.GetInt32() : 0;
            if (sceneIdx < 0 || sceneIdx >= scenes.GetArrayLength()) sceneIdx = 0;
            var scene = scenes[sceneIdx];
            if (scene.TryGetProperty("nodes", out var sNodes) && sNodes.ValueKind == JsonValueKind.Array)
            {
                foreach (var n in sNodes.EnumerateArray())
                    roots.Add(n.GetInt32());
                return roots;
            }
        }

        // Fallback: all nodes that are not children of any other node
        for (int i = 0; i < nodeCount; i++) roots.Add(i);
        return roots;
    }

    private static void TraverseNode(
        JsonElement nodesElem, JsonElement meshesElem, int nodeIdx, Matrix4x4 parentWorld,
        List<byte[]> buffers, List<BufferViewInfo> bvs, List<AccessorInfo> accs, List<Vector3?> matColors,
        List<float> outVerts, List<uint> outIndices, ref bool anyColor, ref bool anyMissingNormals)
    {
        if (nodeIdx < 0 || nodeIdx >= nodesElem.GetArrayLength())
            return;

        var node = nodesElem[nodeIdx];
        var local = GetNodeTransform(node);
        var world = local * parentWorld;

        if (node.TryGetProperty("mesh", out var meshProp))
        {
            int meshIdx = meshProp.GetInt32();
            if (meshIdx >= 0 && meshIdx < meshesElem.GetArrayLength())
            {
                EmitMesh(meshesElem[meshIdx], world, buffers, bvs, accs, matColors,
                    outVerts, outIndices, ref anyColor, ref anyMissingNormals);
            }
        }

        if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
        {
            foreach (var c in children.EnumerateArray())
            {
                TraverseNode(nodesElem, meshesElem, c.GetInt32(), world,
                    buffers, bvs, accs, matColors, outVerts, outIndices, ref anyColor, ref anyMissingNormals);
            }
        }
    }

    private static Matrix4x4 GetNodeTransform(JsonElement node)
    {
        if (node.TryGetProperty("matrix", out var matElem) && matElem.ValueKind == JsonValueKind.Array && matElem.GetArrayLength() == 16)
        {
            Span<float> m = stackalloc float[16];
            for (int i = 0; i < 16; i++) m[i] = matElem[i].GetSingle();
            return new Matrix4x4(
                m[0], m[1], m[2], m[3],
                m[4], m[5], m[6], m[7],
                m[8], m[9], m[10], m[11],
                m[12], m[13], m[14], m[15]);
        }

        var s = Vector3.One;
        var r = Quaternion.Identity;
        var t = Vector3.Zero;

        if (node.TryGetProperty("scale", out var sElem) && sElem.ValueKind == JsonValueKind.Array && sElem.GetArrayLength() >= 3)
            s = new Vector3(sElem[0].GetSingle(), sElem[1].GetSingle(), sElem[2].GetSingle());

        if (node.TryGetProperty("rotation", out var rElem) && rElem.ValueKind == JsonValueKind.Array && rElem.GetArrayLength() >= 4)
            r = new Quaternion(rElem[0].GetSingle(), rElem[1].GetSingle(), rElem[2].GetSingle(), rElem[3].GetSingle());

        if (node.TryGetProperty("translation", out var tElem) && tElem.ValueKind == JsonValueKind.Array && tElem.GetArrayLength() >= 3)
            t = new Vector3(tElem[0].GetSingle(), tElem[1].GetSingle(), tElem[2].GetSingle());

        return Matrix4x4.CreateScale(s) * Matrix4x4.CreateFromQuaternion(r) * Matrix4x4.CreateTranslation(t);
    }

    private static void EmitMesh(
        JsonElement meshElem, Matrix4x4 world,
        List<byte[]> buffers, List<BufferViewInfo> bvs, List<AccessorInfo> accs, List<Vector3?> matColors,
        List<float> outVerts, List<uint> outIndices, ref bool anyColor, ref bool anyMissingNormals)
    {
        if (!meshElem.TryGetProperty("primitives", out var prims) || prims.ValueKind != JsonValueKind.Array)
            return;

        bool flipWinding = world.GetDeterminant() < 0;
        Matrix4x4.Invert(world, out var invWorld);
        var normalMat = Matrix4x4.Transpose(invWorld);

        foreach (var prim in prims.EnumerateArray())
        {
            int mode = prim.TryGetProperty("mode", out var modeProp) ? modeProp.GetInt32() : 4;
            if (mode is not (4 or 5 or 6)) continue; // Only triangles, strip, fan

            if (!prim.TryGetProperty("attributes", out var attrs) || !attrs.TryGetProperty("POSITION", out var posAccProp))
                continue;

            int posAccIdx = posAccProp.GetInt32();
            var positions = ReadVec3Accessor(posAccIdx, buffers, bvs, accs);
            if (positions.Length == 0) continue;

            Vector3[]? normals = null;
            if (attrs.TryGetProperty("NORMAL", out var normAccProp))
                normals = ReadVec3Accessor(normAccProp.GetInt32(), buffers, bvs, accs);
            else
                anyMissingNormals = true;

            Vector3[]? vColors = null;
            if (attrs.TryGetProperty("COLOR_0", out var colAccProp))
            {
                vColors = ReadColorAccessor(colAccProp.GetInt32(), buffers, bvs, accs);
                anyColor = true;
            }

            Vector3 matColor = MeshData.DefaultColor;
            if (prim.TryGetProperty("material", out var matProp))
            {
                int matIdx = matProp.GetInt32();
                if (matIdx >= 0 && matIdx < matColors.Count && matColors[matIdx] is { } mc)
                {
                    matColor = mc;
                    anyColor = true;
                }
            }

            uint baseIdx = (uint)(outVerts.Count / MeshData.FloatsPerVertex);
            for (int i = 0; i < positions.Length; i++)
            {
                var p = Vector3.Transform(positions[i], world);
                var n = Vector3.Zero;
                if (normals is not null && i < normals.Length)
                {
                    n = Vector3.TransformNormal(normals[i], normalMat);
                    float nl = n.Length();
                    n = nl > 1e-8f ? n / nl : Vector3.UnitY;
                }
                var c = vColors is not null && i < vColors.Length ? vColors[i] * matColor : matColor;

                outVerts.Add(p.X); outVerts.Add(p.Y); outVerts.Add(p.Z);
                outVerts.Add(n.X); outVerts.Add(n.Y); outVerts.Add(n.Z);
                outVerts.Add(c.X); outVerts.Add(c.Y); outVerts.Add(c.Z);
            }

            uint[] rawIndices;
            if (prim.TryGetProperty("indices", out var idxAccProp))
            {
                rawIndices = ReadIndicesAccessor(idxAccProp.GetInt32(), buffers, bvs, accs);
            }
            else
            {
                rawIndices = new uint[positions.Length];
                for (uint i = 0; i < positions.Length; i++) rawIndices[i] = i;
            }

            if (mode == 4) // TRIANGLES
            {
                for (int i = 0; i + 2 < rawIndices.Length; i += 3)
                {
                    outIndices.Add(baseIdx + rawIndices[i]);
                    if (flipWinding)
                    {
                        outIndices.Add(baseIdx + rawIndices[i + 2]);
                        outIndices.Add(baseIdx + rawIndices[i + 1]);
                    }
                    else
                    {
                        outIndices.Add(baseIdx + rawIndices[i + 1]);
                        outIndices.Add(baseIdx + rawIndices[i + 2]);
                    }
                }
            }
            else if (mode == 5) // TRIANGLE_STRIP
            {
                for (int i = 0; i + 2 < rawIndices.Length; i++)
                {
                    bool odd = (i & 1) == 1;
                    bool swap = odd ^ flipWinding;
                    outIndices.Add(baseIdx + rawIndices[i]);
                    outIndices.Add(baseIdx + rawIndices[swap ? i + 2 : i + 1]);
                    outIndices.Add(baseIdx + rawIndices[swap ? i + 1 : i + 2]);
                }
            }
            else if (mode == 6) // TRIANGLE_FAN
            {
                for (int i = 1; i + 1 < rawIndices.Length; i++)
                {
                    outIndices.Add(baseIdx + rawIndices[0]);
                    outIndices.Add(baseIdx + rawIndices[flipWinding ? i + 1 : i]);
                    outIndices.Add(baseIdx + rawIndices[flipWinding ? i : i + 1]);
                }
            }
        }
    }

    private static void ComputeMissingNormals(float[] vertices, uint[] indices)
    {
        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            int i0 = (int)indices[i] * MeshData.FloatsPerVertex;
            int i1 = (int)indices[i + 1] * MeshData.FloatsPerVertex;
            int i2 = (int)indices[i + 2] * MeshData.FloatsPerVertex;
            if ((uint)i0 >= (uint)vertices.Length || (uint)i1 >= (uint)vertices.Length || (uint)i2 >= (uint)vertices.Length)
                continue;

            bool m0 = vertices[i0 + 3] == 0 && vertices[i0 + 4] == 0 && vertices[i0 + 5] == 0;
            bool m1 = vertices[i1 + 3] == 0 && vertices[i1 + 4] == 0 && vertices[i1 + 5] == 0;
            bool m2 = vertices[i2 + 3] == 0 && vertices[i2 + 4] == 0 && vertices[i2 + 5] == 0;
            if (!m0 && !m1 && !m2) continue;

            var p0 = new Vector3(vertices[i0], vertices[i0 + 1], vertices[i0 + 2]);
            var p1 = new Vector3(vertices[i1], vertices[i1 + 1], vertices[i1 + 2]);
            var p2 = new Vector3(vertices[i2], vertices[i2 + 1], vertices[i2 + 2]);
            var n = Vector3.Cross(p1 - p0, p2 - p0);
            float l = n.Length();
            n = l > 1e-8f ? n / l : Vector3.UnitY;

            if (m0) { vertices[i0 + 3] = n.X; vertices[i0 + 4] = n.Y; vertices[i0 + 5] = n.Z; }
            if (m1) { vertices[i1 + 3] = n.X; vertices[i1 + 4] = n.Y; vertices[i1 + 5] = n.Z; }
            if (m2) { vertices[i2 + 3] = n.X; vertices[i2 + 4] = n.Y; vertices[i2 + 5] = n.Z; }
        }
    }

    private static Vector3[] ReadVec3Accessor(int accIdx, List<byte[]> buffers, List<BufferViewInfo> bvs, List<AccessorInfo> accs)
    {
        if (accIdx < 0 || accIdx >= accs.Count) return [];
        var acc = accs[accIdx];
        if (acc.BufferView < 0 || acc.BufferView >= bvs.Count) return [];
        var bv = bvs[acc.BufferView];
        if (bv.Buffer < 0 || bv.Buffer >= buffers.Count) return [];
        var buf = buffers[bv.Buffer];

        int compSize = ComponentSize(acc.ComponentType);
        int stride = bv.ByteStride > 0 ? bv.ByteStride : compSize * 3;
        int start = bv.ByteOffset + acc.ByteOffset;

        var res = new Vector3[acc.Count];
        ReadOnlySpan<byte> span = buf;
        for (int i = 0; i < acc.Count; i++)
        {
            int o = start + i * stride;
            if (o + compSize * 3 > span.Length) break;
            float x = ReadComponent(span, o, acc.ComponentType, acc.Normalized);
            float y = ReadComponent(span, o + compSize, acc.ComponentType, acc.Normalized);
            float z = ReadComponent(span, o + compSize * 2, acc.ComponentType, acc.Normalized);
            res[i] = new Vector3(x, y, z);
        }
        return res;
    }

    private static Vector3[] ReadColorAccessor(int accIdx, List<byte[]> buffers, List<BufferViewInfo> bvs, List<AccessorInfo> accs)
    {
        if (accIdx < 0 || accIdx >= accs.Count) return [];
        var acc = accs[accIdx];
        if (acc.BufferView < 0 || acc.BufferView >= bvs.Count) return [];
        var bv = bvs[acc.BufferView];
        if (bv.Buffer < 0 || bv.Buffer >= buffers.Count) return [];
        var buf = buffers[bv.Buffer];

        int numComps = acc.Type == "VEC4" ? 4 : 3;
        int compSize = ComponentSize(acc.ComponentType);
        int stride = bv.ByteStride > 0 ? bv.ByteStride : compSize * numComps;
        int start = bv.ByteOffset + acc.ByteOffset;
        bool norm = acc.ComponentType != 5126;

        var res = new Vector3[acc.Count];
        ReadOnlySpan<byte> span = buf;
        for (int i = 0; i < acc.Count; i++)
        {
            int o = start + i * stride;
            if (o + compSize * 3 > span.Length) break;
            float r = ReadComponent(span, o, acc.ComponentType, norm);
            float g = ReadComponent(span, o + compSize, acc.ComponentType, norm);
            float b = ReadComponent(span, o + compSize * 2, acc.ComponentType, norm);
            res[i] = new Vector3(r, g, b);
        }
        return res;
    }

    private static uint[] ReadIndicesAccessor(int accIdx, List<byte[]> buffers, List<BufferViewInfo> bvs, List<AccessorInfo> accs)
    {
        if (accIdx < 0 || accIdx >= accs.Count) return [];
        var acc = accs[accIdx];
        if (acc.BufferView < 0 || acc.BufferView >= bvs.Count) return [];
        var bv = bvs[acc.BufferView];
        if (bv.Buffer < 0 || bv.Buffer >= buffers.Count) return [];
        var buf = buffers[bv.Buffer];

        int compSize = ComponentSize(acc.ComponentType);
        int stride = bv.ByteStride > 0 ? bv.ByteStride : compSize;
        int start = bv.ByteOffset + acc.ByteOffset;

        var res = new uint[acc.Count];
        ReadOnlySpan<byte> span = buf;
        for (int i = 0; i < acc.Count; i++)
        {
            int o = start + i * stride;
            if (o + compSize > span.Length) break;
            res[i] = acc.ComponentType switch
            {
                5121 => span[o],
                5123 => BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(o, 2)),
                5125 => BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(o, 4)),
                5122 => (uint)BinaryPrimitives.ReadInt16LittleEndian(span.Slice(o, 2)),
                _ => 0
            };
        }
        return res;
    }

    private static int ComponentSize(int ct) => ct switch
    {
        5120 or 5121 => 1,
        5122 or 5123 => 2,
        5125 or 5126 => 4,
        _ => 4
    };

    private static float ReadComponent(ReadOnlySpan<byte> span, int offset, int ct, bool normalized) => ct switch
    {
        5126 => BinaryPrimitives.ReadSingleLittleEndian(span.Slice(offset, 4)),
        5121 => normalized ? span[offset] / 255f : span[offset],
        5120 => normalized ? Math.Max((sbyte)span[offset] / 127f, -1f) : (sbyte)span[offset],
        5123 => normalized ? BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(offset, 2)) / 65535f
                           : BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(offset, 2)),
        5122 => normalized ? Math.Max(BinaryPrimitives.ReadInt16LittleEndian(span.Slice(offset, 2)) / 32767f, -1f)
                           : BinaryPrimitives.ReadInt16LittleEndian(span.Slice(offset, 2)),
        5125 => BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(offset, 4)),
        _ => 0f
    };
}
