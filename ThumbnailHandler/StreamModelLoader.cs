using System.Buffers.Binary;
using FCAD3DViewer.Loaders;
using FCAD3DViewer.Models;

namespace FCAD3DViewer.ThumbnailHandler;

internal static class StreamModelLoader
{
    public static (MeshData Mesh, bool IsZUp) LoadFromBytes(byte[] data, string? extensionHint = null)
    {
        if (data.Length == 0)
            throw new InvalidDataException("Empty stream.");

        // 1. Honor explicit extension hint if available
        if (!string.IsNullOrEmpty(extensionHint))
        {
            string ext = extensionHint.ToLowerInvariant();
            return ext switch
            {
                ".fcad" => (FcadLoader.Load(data), false),
                ".stl" => (StlLoader.Load(data), true),
                ".obj" => (ObjLoader.Load(data), false),
                ".3mf" => (LoadThreeMf(data), true),
                ".ply" => (LoadPly(data), false),
                ".glb" or ".gltf" => (GltfLoader.Load(data), false),
                _ => DetectAndLoad(data)
            };
        }

        return DetectAndLoad(data);
    }

    private static (MeshData Mesh, bool IsZUp) DetectAndLoad(byte[] data)
    {
        ReadOnlySpan<byte> span = data;

        // ZIP / 3MF: PK\x03\x04
        if (span.Length >= 4 && span[0] == 0x50 && span[1] == 0x4B && span[2] == 0x03 && span[3] == 0x04)
            return (LoadThreeMf(data), true);

        // GLB: "glTF"
        if (span.Length >= 12 && BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(0, 4)) == 0x46546C67)
            return (GltfLoader.Load(data), false);

        // PLY: "ply\n" or "ply\r"
        if (span.Length >= 4 && span[0] == 'p' && span[1] == 'l' && span[2] == 'y' && (span[3] == '\n' || span[3] == '\r' || span[3] == ' '))
            return (LoadPly(data), false);

        // Exact Binary STL size check (must come before ASCII heuristics since binary STL headers can contain arbitrary text)
        if (span.Length >= 84)
        {
            uint triCount = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(80, 4));
            if (84L + (long)triCount * 50L == span.Length)
                return (StlLoader.Load(data), true);
        }

        // Skip leading UTF-8 BOM / whitespace for text formats
        int start = 0;
        if (span.Length >= 3 && span[0] == 0xEF && span[1] == 0xBB && span[2] == 0xBF) start = 3;
        while (start < span.Length && (span[start] == ' ' || span[start] == '\t' || span[start] == '\r' || span[start] == '\n'))
            start++;

        // JSON: FCAD project or glTF JSON
        if (start < span.Length && span[start] == '{')
        {
            ReadOnlySpan<byte> jsonHead = span.Slice(start, Math.Min(span.Length - start, 2048));
            if (ContainsAsciiIgnoreCase(jsonHead, "\"parts\""u8) || ContainsAsciiIgnoreCase(jsonHead, "\"fcadPreview\""u8) || ContainsAsciiIgnoreCase(jsonHead, "\"voxels\""u8) || ContainsAsciiIgnoreCase(jsonHead, "\"shapes\""u8))
                return (FcadLoader.Load(data), false);
            return (GltfLoader.Load(data), false);
        }

        // ASCII STL
        ReadOnlySpan<byte> head = span.Slice(start, Math.Min(span.Length - start, 1024));
        if (ContainsAsciiIgnoreCase(head, "solid"u8) && ContainsAsciiIgnoreCase(head, "facet"u8))
            return (StlLoader.Load(data), true);

        // Wavefront OBJ (look for "v " at start or after newline in first 4 KB)
        ReadOnlySpan<byte> objHead = span.Slice(start, Math.Min(span.Length - start, 4096));
        if (LooksLikeObj(objHead))
            return (ObjLoader.Load(data), false);

        // Default fallback: STL
        return (StlLoader.Load(data), true);
    }

    private static MeshData LoadThreeMf(byte[] data)
    {
        using var ms = new MemoryStream(data, writable: false);
        return ThreeMfLoader.Load(ms);
    }

    private static MeshData LoadPly(byte[] data)
    {
        using var ms = new MemoryStream(data, writable: false);
        return PlyLoader.Load(ms);
    }

    private static bool LooksLikeObj(ReadOnlySpan<byte> s)
    {
        if (s.Length >= 2 && s[0] == 'v' && (s[1] == ' ' || s[1] == '\t'))
            return true;
        for (int i = 0; i + 2 < s.Length; i++)
        {
            if (s[i] == '\n' && s[i + 1] == 'v' && (s[i + 2] == ' ' || s[i + 2] == '\t'))
                return true;
        }
        return false;
    }

    private static bool ContainsAsciiIgnoreCase(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> needle)
    {
        if (needle.Length == 0 || haystack.Length < needle.Length) return false;
        for (int i = 0; i <= haystack.Length - needle.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < needle.Length; j++)
            {
                byte a = haystack[i + j];
                if (a >= (byte)'A' && a <= (byte)'Z') a += 32;
                if (a != needle[j]) { match = false; break; }
            }
            if (match) return true;
        }
        return false;
    }
}
