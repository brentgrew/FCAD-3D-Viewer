using System.Diagnostics;
using FCAD3DViewer.Models;

namespace FCAD3DViewer.Loaders;

public static class ModelLoader
{
    public static readonly string[] SupportedExtensions = [".fcad", ".stl", ".obj", ".3mf", ".ply", ".glb", ".gltf"];

    public static string FileDialogFilter =>
        "All 3D Models (*.fcad;*.stl;*.obj;*.3mf;*.ply;*.glb;*.gltf)|*.fcad;*.stl;*.obj;*.3mf;*.ply;*.glb;*.gltf|" +
        "FantasyCAD Project (*.fcad)|*.fcad|" +
        "STL Files (*.stl)|*.stl|" +
        "Wavefront OBJ (*.obj)|*.obj|" +
        "3D Manufacturing Format (*.3mf)|*.3mf|" +
        "Polygon File Format (*.ply)|*.ply|" +
        "glTF 2.0 (*.glb;*.gltf)|*.glb;*.gltf|" +
        "All Files (*.*)|*.*";

    public static bool IsSupported(string path)
    {
        string ext = Path.GetExtension(path);
        foreach (string s in SupportedExtensions)
        {
            if (ext.Equals(s, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Returns whether the format conventionally uses Z-up (STL, 3MF) vs Y-up (OBJ, PLY, glTF).
    /// </summary>
    public static bool DefaultIsZUp(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".stl" or ".3mf";
    }

    public static MeshData Load(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Model file not found.", path);

        var sw = Stopwatch.StartNew();
        string ext = Path.GetExtension(path).ToLowerInvariant();

        MeshData mesh = ext switch
        {
            ".fcad" => FcadLoader.Load(path),
            ".stl" => StlLoader.Load(path),
            ".obj" => ObjLoader.Load(path),
            ".3mf" => ThreeMfLoader.Load(path),
            ".ply" => PlyLoader.Load(path),
            ".glb" or ".gltf" => GltfLoader.Load(path),
            _ => throw new NotSupportedException($"Unsupported 3D model format: '{ext}'")
        };

        sw.Stop();
        mesh.FilePath = Path.GetFullPath(path);
        mesh.FileSizeBytes = new FileInfo(path).Length;
        mesh.LoadTimeMs = sw.ElapsedMilliseconds;
        return mesh;
    }

    public static string[] GetSiblingModels(string currentFilePath)
    {
        string? dir = Path.GetDirectoryName(currentFilePath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            return [];

        return Directory.EnumerateFiles(dir)
            .Where(IsSupported)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
