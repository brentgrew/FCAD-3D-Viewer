using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Xml;
using FCAD3DViewer.Models;

namespace FCAD3DViewer.Loaders;

public static class ThreeMfLoader
{
    private sealed class RawMesh
    {
        public List<Vector3> Vertices = [];
        public List<(int V1, int V2, int V3, int Pid, int P1)> Triangles = [];
        public int DefaultPid = -1;
        public int DefaultPIndex = -1;
    }

    private sealed class ComponentRef
    {
        public string? ExternalPath;
        public int ObjectId;
        public Matrix4x4 Transform = Matrix4x4.Identity;
    }

    private sealed class ModelObject
    {
        public int Id;
        public RawMesh? Mesh;
        public List<ComponentRef> Components = [];
    }

    private sealed class ModelPart
    {
        public Dictionary<int, ModelObject> Objects = [];
        public Dictionary<int, List<Vector3>> ColorGroups = [];
        public List<(int ObjectId, Matrix4x4 Transform)> BuildItems = [];
    }

    public static MeshData Load(string path)
    {
        using var fs = File.OpenRead(path);
        return Load(fs);
    }

    public static MeshData Load(Stream stream)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);

        // Locate main .model file
        ZipArchiveEntry? mainEntry = zip.GetEntry("3D/3dmodel.model")
            ?? zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".model", StringComparison.OrdinalIgnoreCase)
                                            && !e.FullName.Contains("Objects/", StringComparison.OrdinalIgnoreCase))
            ?? zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".model", StringComparison.OrdinalIgnoreCase));

        if (mainEntry is null)
            throw new InvalidDataException("No .model file found inside 3MF archive.");

        var partCache = new Dictionary<string, ModelPart>(StringComparer.OrdinalIgnoreCase);
        var mainPart = LoadModelPart(zip, mainEntry, partCache);

        var outVerts = new List<float>(4096 * MeshData.FloatsPerVertex);
        var outIndices = new List<uint>(4096 * 3);
        bool anyColor = false;
        var defColor = MeshData.DefaultColor;

        void EmitObject(ModelPart part, int objectId, Matrix4x4 parentTransform, int depth)
        {
            if (depth > 16 || !part.Objects.TryGetValue(objectId, out var obj))
                return;

            if (obj.Mesh is { } m && m.Vertices.Count > 0 && m.Triangles.Count > 0)
            {
                // Check if mesh has per-triangle colors or uniform color
                bool perTriColors = false;
                for (int t = 0; t < m.Triangles.Count; t++)
                {
                    if (m.Triangles[t].Pid >= 0) { perTriColors = true; break; }
                }

                Vector3 uniformColor = defColor;
                if (m.DefaultPid >= 0 && part.ColorGroups.TryGetValue(m.DefaultPid, out var grp) &&
                    m.DefaultPIndex >= 0 && m.DefaultPIndex < grp.Count)
                {
                    uniformColor = grp[m.DefaultPIndex];
                    anyColor = true;
                }

                if (!perTriColors)
                {
                    uint baseIdx = (uint)(outVerts.Count / MeshData.FloatsPerVertex);
                    for (int i = 0; i < m.Vertices.Count; i++)
                    {
                        var p = Vector3.Transform(m.Vertices[i], parentTransform);
                        outVerts.Add(p.X); outVerts.Add(p.Y); outVerts.Add(p.Z);
                        outVerts.Add(0); outVerts.Add(0); outVerts.Add(0);
                        outVerts.Add(uniformColor.X); outVerts.Add(uniformColor.Y); outVerts.Add(uniformColor.Z);
                    }

                    bool flipWinding = parentTransform.GetDeterminant() < 0;
                    for (int t = 0; t < m.Triangles.Count; t++)
                    {
                        var tri = m.Triangles[t];
                        if ((uint)tri.V1 >= (uint)m.Vertices.Count ||
                            (uint)tri.V2 >= (uint)m.Vertices.Count ||
                            (uint)tri.V3 >= (uint)m.Vertices.Count)
                            continue;

                        outIndices.Add(baseIdx + (uint)tri.V1);
                        if (flipWinding)
                        {
                            outIndices.Add(baseIdx + (uint)tri.V3);
                            outIndices.Add(baseIdx + (uint)tri.V2);
                        }
                        else
                        {
                            outIndices.Add(baseIdx + (uint)tri.V2);
                            outIndices.Add(baseIdx + (uint)tri.V3);
                        }
                    }
                }
                else
                {
                    bool flipWinding = parentTransform.GetDeterminant() < 0;
                    for (int t = 0; t < m.Triangles.Count; t++)
                    {
                        var tri = m.Triangles[t];
                        if ((uint)tri.V1 >= (uint)m.Vertices.Count ||
                            (uint)tri.V2 >= (uint)m.Vertices.Count ||
                            (uint)tri.V3 >= (uint)m.Vertices.Count)
                            continue;

                        var col = uniformColor;
                        int pid = tri.Pid >= 0 ? tri.Pid : m.DefaultPid;
                        int p1 = tri.P1 >= 0 ? tri.P1 : m.DefaultPIndex;
                        if (pid >= 0 && part.ColorGroups.TryGetValue(pid, out var cgrp) && p1 >= 0 && p1 < cgrp.Count)
                        {
                            col = cgrp[p1];
                            anyColor = true;
                        }

                        var pA = Vector3.Transform(m.Vertices[tri.V1], parentTransform);
                        var pB = Vector3.Transform(m.Vertices[flipWinding ? tri.V3 : tri.V2], parentTransform);
                        var pC = Vector3.Transform(m.Vertices[flipWinding ? tri.V2 : tri.V3], parentTransform);

                        uint baseIdx = (uint)(outVerts.Count / MeshData.FloatsPerVertex);
                        AddVert(outVerts, pA, col);
                        AddVert(outVerts, pB, col);
                        AddVert(outVerts, pC, col);
                        outIndices.Add(baseIdx);
                        outIndices.Add(baseIdx + 1);
                        outIndices.Add(baseIdx + 2);
                    }
                }
            }

            foreach (var comp in obj.Components)
            {
                var nextTransform = comp.Transform * parentTransform;
                var targetPart = part;
                if (!string.IsNullOrEmpty(comp.ExternalPath))
                {
                    string normalized = comp.ExternalPath.TrimStart('/');
                    var extEntry = zip.GetEntry(normalized)
                        ?? zip.Entries.FirstOrDefault(e => e.FullName.Equals(normalized, StringComparison.OrdinalIgnoreCase));
                    if (extEntry is not null)
                        targetPart = LoadModelPart(zip, extEntry, partCache);
                }
                EmitObject(targetPart, comp.ObjectId, nextTransform, depth + 1);
            }
        }

        if (mainPart.BuildItems.Count > 0)
        {
            foreach (var (objId, xform) in mainPart.BuildItems)
                EmitObject(mainPart, objId, xform, 0);
        }
        else
        {
            foreach (var kv in mainPart.Objects)
                EmitObject(mainPart, kv.Key, Matrix4x4.Identity, 0);
        }

        var vertArr = outVerts.ToArray();
        var idxArr = outIndices.ToArray();
        MeshData.ComputeSmoothNormals(vertArr, idxArr);

        var mesh = new MeshData
        {
            Vertices = vertArr,
            Indices = idxArr,
            HasVertexColors = anyColor,
            FormatName = "3MF"
        };
        mesh.ComputeBounds();
        return mesh;
    }

    private static void AddVert(List<float> list, Vector3 p, Vector3 c)
    {
        list.Add(p.X); list.Add(p.Y); list.Add(p.Z);
        list.Add(0); list.Add(0); list.Add(0);
        list.Add(c.X); list.Add(c.Y); list.Add(c.Z);
    }

    private static ModelPart LoadModelPart(ZipArchive zip, ZipArchiveEntry entry, Dictionary<string, ModelPart> cache)
    {
        if (cache.TryGetValue(entry.FullName, out var cached))
            return cached;

        var part = new ModelPart();
        cache[entry.FullName] = part;

        using var stream = entry.Open();
        var settings = new XmlReaderSettings { IgnoreComments = true, IgnoreWhitespace = true, DtdProcessing = DtdProcessing.Ignore };
        using var reader = XmlReader.Create(stream, settings);

        ModelObject? currentObj = null;
        RawMesh? currentMesh = null;
        List<Vector3>? currentColorGroup = null;

        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element)
            {
                string name = reader.LocalName;
                switch (name)
                {
                    case "basematerials":
                    case "colorgroup":
                    {
                        if (TryGetIntAttr(reader, "id", out int gid))
                        {
                            currentColorGroup = [];
                            part.ColorGroups[gid] = currentColorGroup;
                        }
                        break;
                    }
                    case "base":
                    case "color":
                    {
                        if (currentColorGroup is not null)
                        {
                            string? hex = reader.GetAttribute("displaycolor") ?? reader.GetAttribute("color");
                            currentColorGroup.Add(ParseHexColor(hex));
                        }
                        break;
                    }
                    case "object":
                    {
                        if (TryGetIntAttr(reader, "id", out int oid))
                        {
                            currentObj = new ModelObject { Id = oid };
                            part.Objects[oid] = currentObj;
                            if (TryGetIntAttr(reader, "pid", out int pid))
                            {
                                currentObj.Mesh = new RawMesh { DefaultPid = pid };
                                if (TryGetIntAttr(reader, "pindex", out int pindex))
                                    currentObj.Mesh.DefaultPIndex = pindex;
                            }
                        }
                        break;
                    }
                    case "mesh":
                    {
                        if (currentObj is not null)
                        {
                            currentObj.Mesh ??= new RawMesh();
                            currentMesh = currentObj.Mesh;
                        }
                        break;
                    }
                    case "vertex":
                    {
                        if (currentMesh is not null &&
                            TryGetFloatAttr(reader, "x", out float x) &&
                            TryGetFloatAttr(reader, "y", out float y) &&
                            TryGetFloatAttr(reader, "z", out float z))
                        {
                            currentMesh.Vertices.Add(new Vector3(x, y, z));
                        }
                        break;
                    }
                    case "triangle":
                    {
                        if (currentMesh is not null &&
                            TryGetIntAttr(reader, "v1", out int v1) &&
                            TryGetIntAttr(reader, "v2", out int v2) &&
                            TryGetIntAttr(reader, "v3", out int v3))
                        {
                            int pid = TryGetIntAttr(reader, "pid", out int tp) ? tp : -1;
                            int p1 = TryGetIntAttr(reader, "p1", out int tp1) ? tp1 : -1;
                            currentMesh.Triangles.Add((v1, v2, v3, pid, p1));
                        }
                        break;
                    }
                    case "component":
                    {
                        if (currentObj is not null && TryGetIntAttr(reader, "objectid", out int refId))
                        {
                            var comp = new ComponentRef
                            {
                                ObjectId = refId,
                                Transform = ParseTransform(reader.GetAttribute("transform"))
                            };
                            // Production extension p:path attribute (any namespace with local name "path")
                            if (reader.MoveToFirstAttribute())
                            {
                                do
                                {
                                    if (reader.LocalName == "path")
                                    {
                                        comp.ExternalPath = reader.Value;
                                        break;
                                    }
                                } while (reader.MoveToNextAttribute());
                                reader.MoveToElement();
                            }
                            currentObj.Components.Add(comp);
                        }
                        break;
                    }
                    case "item":
                    {
                        if (TryGetIntAttr(reader, "objectid", out int itemObjId))
                        {
                            var xform = ParseTransform(reader.GetAttribute("transform"));
                            part.BuildItems.Add((itemObjId, xform));
                        }
                        break;
                    }
                }
            }
            else if (reader.NodeType == XmlNodeType.EndElement)
            {
                switch (reader.LocalName)
                {
                    case "mesh": currentMesh = null; break;
                    case "object": currentObj = null; currentMesh = null; break;
                    case "basematerials":
                    case "colorgroup": currentColorGroup = null; break;
                }
            }
        }

        return part;
    }

    private static bool TryGetFloatAttr(XmlReader r, string name, out float val)
    {
        string? s = r.GetAttribute(name);
        return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out val);
    }

    private static bool TryGetIntAttr(XmlReader r, string name, out int val)
    {
        string? s = r.GetAttribute(name);
        return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out val);
    }

    private static Matrix4x4 ParseTransform(string? attr)
    {
        if (string.IsNullOrWhiteSpace(attr))
            return Matrix4x4.Identity;

        var parts = attr.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 12)
            return Matrix4x4.Identity;

        Span<float> m = stackalloc float[12];
        for (int i = 0; i < 12; i++)
        {
            if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out m[i]))
                return Matrix4x4.Identity;
        }

        // 3MF transform is row-vector 4x3: [m00 m01 m02 0; m10 m11 m12 0; m20 m21 m22 0; m30 m31 m32 1]
        // System.Numerics.Matrix4x4 is also row-vector!
        return new Matrix4x4(
            m[0], m[1], m[2], 0,
            m[3], m[4], m[5], 0,
            m[6], m[7], m[8], 0,
            m[9], m[10], m[11], 1);
    }

    private static Vector3 ParseHexColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return MeshData.DefaultColor;

        hex = hex.Trim().TrimStart('#');
        if (hex.Length is 6 or 8 &&
            byte.TryParse(hex.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) &&
            byte.TryParse(hex.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) &&
            byte.TryParse(hex.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
        {
            return new Vector3(r / 255f, g / 255f, b / 255f);
        }
        return MeshData.DefaultColor;
    }
}
