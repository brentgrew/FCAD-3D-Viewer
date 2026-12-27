using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;
using FCAD3DViewer.Models;

namespace FCAD3DViewer.Loaders;

public static class PlyLoader
{
    private enum PlyFormat { Ascii, BinaryLittleEndian, BinaryBigEndian }

    private enum PlyType { Int8, UInt8, Int16, UInt16, Int32, UInt32, Float32, Float64 }

    private sealed class PlyProperty
    {
        public string Name = "";
        public bool IsList;
        public PlyType CountType;
        public PlyType ValueType;
    }

    private sealed class PlyElement
    {
        public string Name = "";
        public int Count;
        public List<PlyProperty> Properties = [];
    }

    public static MeshData Load(string path)
    {
        using var fs = File.OpenRead(path);
        return Load(fs);
    }

    public static MeshData Load(Stream fs)
    {
        var headerLines = new List<string>();
        var lineBuf = new List<byte>(128);

        // Read header line by line as raw bytes so stream position stops right after "end_header\n"
        while (true)
        {
            lineBuf.Clear();
            int b;
            while ((b = fs.ReadByte()) != -1)
            {
                if (b == '\n') break;
                if (b != '\r') lineBuf.Add((byte)b);
            }
            string line = Encoding.ASCII.GetString(lineBuf.ToArray()).Trim();
            headerLines.Add(line);
            if (line == "end_header" || b == -1)
                break;
        }

        var format = PlyFormat.Ascii;
        var elements = new List<PlyElement>();
        PlyElement? currentElem = null;

        foreach (string line in headerLines)
        {
            if (string.IsNullOrEmpty(line) || line.StartsWith("comment", StringComparison.OrdinalIgnoreCase) || line == "ply" || line == "end_header")
                continue;

            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;

            if (parts[0] == "format" && parts.Length >= 2)
            {
                format = parts[1] switch
                {
                    "ascii" => PlyFormat.Ascii,
                    "binary_little_endian" => PlyFormat.BinaryLittleEndian,
                    "binary_big_endian" => PlyFormat.BinaryBigEndian,
                    _ => throw new NotSupportedException($"Unsupported PLY format: {parts[1]}")
                };
            }
            else if (parts[0] == "element" && parts.Length >= 3)
            {
                currentElem = new PlyElement { Name = parts[1], Count = int.Parse(parts[2], CultureInfo.InvariantCulture) };
                elements.Add(currentElem);
            }
            else if (parts[0] == "property" && currentElem is not null)
            {
                if (parts.Length >= 5 && parts[1] == "list")
                {
                    currentElem.Properties.Add(new PlyProperty
                    {
                        IsList = true,
                        CountType = ParseType(parts[2]),
                        ValueType = ParseType(parts[3]),
                        Name = parts[4]
                    });
                }
                else if (parts.Length >= 3)
                {
                    currentElem.Properties.Add(new PlyProperty
                    {
                        IsList = false,
                        ValueType = ParseType(parts[1]),
                        Name = parts[2]
                    });
                }
            }
        }

        if (format == PlyFormat.Ascii)
            return ParseAscii(fs, elements);
        return ParseBinary(fs, elements, format == PlyFormat.BinaryBigEndian);
    }

    private static MeshData ParseAscii(Stream stream, List<PlyElement> elements)
    {
        using var reader = new StreamReader(stream, Encoding.ASCII, false, 65536, leaveOpen: true);

        float[] vertices = [];
        var indices = new List<uint>();
        bool hasNormals = false;
        bool hasColors = false;
        var defColor = MeshData.DefaultColor;
        Span<uint> poly = stackalloc uint[64];

        foreach (var elem in elements)
        {
            if (elem.Name == "vertex")
            {
                vertices = new float[elem.Count * MeshData.FloatsPerVertex];
                GetVertexPropIndices(elem.Properties, out int ix, out int iy, out int iz,
                    out int inx, out int iny, out int inz, out int ir, out int ig, out int ib, out bool colorIsInt);

                hasNormals = inx >= 0 && iny >= 0 && inz >= 0;
                hasColors = ir >= 0 && ig >= 0 && ib >= 0;

                for (int i = 0; i < elem.Count; i++)
                {
                    string? line = reader.ReadLine();
                    if (line is null) break;
                    var tok = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    int o = i * MeshData.FloatsPerVertex;

                    vertices[o] = ix >= 0 && ix < tok.Length ? ParseFloat(tok[ix]) : 0;
                    vertices[o + 1] = iy >= 0 && iy < tok.Length ? ParseFloat(tok[iy]) : 0;
                    vertices[o + 2] = iz >= 0 && iz < tok.Length ? ParseFloat(tok[iz]) : 0;

                    if (hasNormals)
                    {
                        vertices[o + 3] = inx < tok.Length ? ParseFloat(tok[inx]) : 0;
                        vertices[o + 4] = iny < tok.Length ? ParseFloat(tok[iny]) : 1;
                        vertices[o + 5] = inz < tok.Length ? ParseFloat(tok[inz]) : 0;
                    }

                    if (hasColors)
                    {
                        float scale = colorIsInt ? (1f / 255f) : 1f;
                        vertices[o + 6] = ir < tok.Length ? ParseFloat(tok[ir]) * scale : defColor.X;
                        vertices[o + 7] = ig < tok.Length ? ParseFloat(tok[ig]) * scale : defColor.Y;
                        vertices[o + 8] = ib < tok.Length ? ParseFloat(tok[ib]) * scale : defColor.Z;
                    }
                    else
                    {
                        vertices[o + 6] = defColor.X;
                        vertices[o + 7] = defColor.Y;
                        vertices[o + 8] = defColor.Z;
                    }
                }
            }
            else if (elem.Name == "face")
            {
                indices.Capacity = Math.Max(indices.Capacity, elem.Count * 3);
                for (int i = 0; i < elem.Count; i++)
                {
                    string? line = reader.ReadLine();
                    if (line is null) break;
                    var tok = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    if (tok.Length < 4) continue;
                    int cnt = int.Parse(tok[0], CultureInfo.InvariantCulture);
                    if (cnt < 3 || tok.Length < 1 + cnt) continue;

                    uint v0 = uint.Parse(tok[1], CultureInfo.InvariantCulture);
                    for (int k = 1; k < cnt - 1; k++)
                    {
                        indices.Add(v0);
                        indices.Add(uint.Parse(tok[1 + k], CultureInfo.InvariantCulture));
                        indices.Add(uint.Parse(tok[2 + k], CultureInfo.InvariantCulture));
                    }
                }
            }
            else
            {
                for (int i = 0; i < elem.Count; i++)
                    reader.ReadLine();
            }
        }

        var idxArr = indices.ToArray();
        if (!hasNormals && vertices.Length > 0 && idxArr.Length > 0)
            MeshData.ComputeSmoothNormals(vertices, idxArr);

        var mesh = new MeshData
        {
            Vertices = vertices,
            Indices = idxArr,
            HasVertexColors = hasColors,
            FormatName = "PLY (ASCII)"
        };
        mesh.ComputeBounds();
        return mesh;
    }

    private static MeshData ParseBinary(Stream stream, List<PlyElement> elements, bool bigEndian)
    {
        int remaining = (int)(stream.Length - stream.Position);
        byte[] buf = new byte[remaining];
        stream.ReadExactly(buf);
        ReadOnlySpan<byte> data = buf;
        int pos = 0;

        float[] vertices = [];
        var indices = new List<uint>();
        bool hasNormals = false;
        bool hasColors = false;
        var defColor = MeshData.DefaultColor;
        Span<uint> poly = stackalloc uint[64];

        foreach (var elem in elements)
        {
            if (elem.Name == "vertex")
            {
                vertices = new float[elem.Count * MeshData.FloatsPerVertex];
                GetVertexPropIndices(elem.Properties, out int ix, out int iy, out int iz,
                    out int inx, out int iny, out int inz, out int ir, out int ig, out int ib, out bool colorIsInt);

                hasNormals = inx >= 0 && iny >= 0 && inz >= 0;
                hasColors = ir >= 0 && ig >= 0 && ib >= 0;
                float colorScale = colorIsInt ? (1f / 255f) : 1f;

                for (int i = 0; i < elem.Count; i++)
                {
                    int o = i * MeshData.FloatsPerVertex;
                    vertices[o + 6] = defColor.X;
                    vertices[o + 7] = defColor.Y;
                    vertices[o + 8] = defColor.Z;

                    for (int p = 0; p < elem.Properties.Count; p++)
                    {
                        var prop = elem.Properties[p];
                        if (prop.IsList)
                        {
                            int cnt = (int)ReadScalarAsDouble(data, ref pos, prop.CountType, bigEndian);
                            pos += cnt * TypeSize(prop.ValueType);
                            continue;
                        }

                        float val = (float)ReadScalarAsDouble(data, ref pos, prop.ValueType, bigEndian);
                        if (p == ix) vertices[o] = val;
                        else if (p == iy) vertices[o + 1] = val;
                        else if (p == iz) vertices[o + 2] = val;
                        else if (p == inx) vertices[o + 3] = val;
                        else if (p == iny) vertices[o + 4] = val;
                        else if (p == inz) vertices[o + 5] = val;
                        else if (p == ir) vertices[o + 6] = val * colorScale;
                        else if (p == ig) vertices[o + 7] = val * colorScale;
                        else if (p == ib) vertices[o + 8] = val * colorScale;
                    }
                }
            }
            else if (elem.Name == "face")
            {
                indices.Capacity = Math.Max(indices.Capacity, elem.Count * 3);

                for (int i = 0; i < elem.Count; i++)
                {
                    for (int p = 0; p < elem.Properties.Count; p++)
                    {
                        var prop = elem.Properties[p];
                        if (prop.IsList)
                        {
                            int cnt = (int)ReadScalarAsDouble(data, ref pos, prop.CountType, bigEndian);
                            bool isFaceIdx = prop.Name is "vertex_indices" or "vertex_index";
                            if (isFaceIdx && cnt >= 3)
                            {
                                int readCnt = Math.Min(cnt, poly.Length);
                                for (int k = 0; k < cnt; k++)
                                {
                                    uint idxVal = (uint)ReadScalarAsDouble(data, ref pos, prop.ValueType, bigEndian);
                                    if (k < readCnt) poly[k] = idxVal;
                                }
                                for (int k = 1; k < readCnt - 1; k++)
                                {
                                    indices.Add(poly[0]);
                                    indices.Add(poly[k]);
                                    indices.Add(poly[k + 1]);
                                }
                            }
                            else
                            {
                                pos += cnt * TypeSize(prop.ValueType);
                            }
                        }
                        else
                        {
                            pos += TypeSize(prop.ValueType);
                        }
                    }
                }
            }
            else
            {
                // Skip other elements
                for (int i = 0; i < elem.Count; i++)
                {
                    foreach (var prop in elem.Properties)
                    {
                        if (prop.IsList)
                        {
                            int cnt = (int)ReadScalarAsDouble(data, ref pos, prop.CountType, bigEndian);
                            pos += cnt * TypeSize(prop.ValueType);
                        }
                        else
                        {
                            pos += TypeSize(prop.ValueType);
                        }
                    }
                }
            }
        }

        var idxArr = indices.ToArray();
        if (!hasNormals && vertices.Length > 0 && idxArr.Length > 0)
            MeshData.ComputeSmoothNormals(vertices, idxArr);

        var mesh = new MeshData
        {
            Vertices = vertices,
            Indices = idxArr,
            HasVertexColors = hasColors,
            FormatName = bigEndian ? "PLY (Binary BE)" : "PLY (Binary LE)"
        };
        mesh.ComputeBounds();
        return mesh;
    }

    private static void GetVertexPropIndices(
        List<PlyProperty> props,
        out int ix, out int iy, out int iz,
        out int inx, out int iny, out int inz,
        out int ir, out int ig, out int ib,
        out bool colorIsInt)
    {
        ix = iy = iz = inx = iny = inz = ir = ig = ib = -1;
        colorIsInt = true;

        for (int i = 0; i < props.Count; i++)
        {
            switch (props[i].Name)
            {
                case "x": ix = i; break;
                case "y": iy = i; break;
                case "z": iz = i; break;
                case "nx": inx = i; break;
                case "ny": iny = i; break;
                case "nz": inz = i; break;
                case "red":
                case "r":
                case "diffuse_red":
                    ir = i;
                    colorIsInt = props[i].ValueType is not (PlyType.Float32 or PlyType.Float64);
                    break;
                case "green":
                case "g":
                case "diffuse_green":
                    ig = i; break;
                case "blue":
                case "b":
                case "diffuse_blue":
                    ib = i; break;
            }
        }
    }

    private static PlyType ParseType(string t) => t switch
    {
        "char" or "int8" => PlyType.Int8,
        "uchar" or "uint8" => PlyType.UInt8,
        "short" or "int16" => PlyType.Int16,
        "ushort" or "uint16" => PlyType.UInt16,
        "int" or "int32" => PlyType.Int32,
        "uint" or "uint32" => PlyType.UInt32,
        "float" or "float32" => PlyType.Float32,
        "double" or "float64" => PlyType.Float64,
        _ => throw new NotSupportedException($"Unsupported PLY property type: {t}")
    };

    private static int TypeSize(PlyType t) => t switch
    {
        PlyType.Int8 or PlyType.UInt8 => 1,
        PlyType.Int16 or PlyType.UInt16 => 2,
        PlyType.Int32 or PlyType.UInt32 or PlyType.Float32 => 4,
        PlyType.Float64 => 8,
        _ => 4
    };

    private static double ReadScalarAsDouble(ReadOnlySpan<byte> data, ref int pos, PlyType type, bool be)
    {
        switch (type)
        {
            case PlyType.Int8: return (sbyte)data[pos++];
            case PlyType.UInt8: return data[pos++];
            case PlyType.Int16:
            {
                var v = be ? BinaryPrimitives.ReadInt16BigEndian(data.Slice(pos, 2)) : BinaryPrimitives.ReadInt16LittleEndian(data.Slice(pos, 2));
                pos += 2; return v;
            }
            case PlyType.UInt16:
            {
                var v = be ? BinaryPrimitives.ReadUInt16BigEndian(data.Slice(pos, 2)) : BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(pos, 2));
                pos += 2; return v;
            }
            case PlyType.Int32:
            {
                var v = be ? BinaryPrimitives.ReadInt32BigEndian(data.Slice(pos, 4)) : BinaryPrimitives.ReadInt32LittleEndian(data.Slice(pos, 4));
                pos += 4; return v;
            }
            case PlyType.UInt32:
            {
                var v = be ? BinaryPrimitives.ReadUInt32BigEndian(data.Slice(pos, 4)) : BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(pos, 4));
                pos += 4; return v;
            }
            case PlyType.Float32:
            {
                var v = be ? BinaryPrimitives.ReadSingleBigEndian(data.Slice(pos, 4)) : BinaryPrimitives.ReadSingleLittleEndian(data.Slice(pos, 4));
                pos += 4; return v;
            }
            case PlyType.Float64:
            {
                var v = be ? BinaryPrimitives.ReadDoubleBigEndian(data.Slice(pos, 8)) : BinaryPrimitives.ReadDoubleLittleEndian(data.Slice(pos, 8));
                pos += 8; return v;
            }
            default:
                return 0;
        }
    }

    private static float ParseFloat(string s) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : 0f;
}
