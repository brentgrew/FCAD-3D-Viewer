using System.Diagnostics;
using System.Runtime.InteropServices;
using FCAD3DViewer.Loaders;
using Microsoft.Win32;

namespace FCAD3DViewer.Integration;

public static class WindowsFileAssociation
{
    private const string AppName = "FCAD3DViewer";
    private const string FriendlyName = "FCAD 3D Viewer";
    private const string AppDescription = "Lightweight, ultra-fast 3D model viewer for FCAD, STL, OBJ, 3MF, PLY, and glTF/GLB.";
    private const string CapabilitiesPath = @"Software\FCAD3DViewer\Capabilities";
    private const string ThumbnailClsid = "{A47E5C8B-9F2D-4C1E-8B3A-6D1F2E4C9A71}";
    private const string ThumbnailHandlerIid = "{E357FCCD-A995-4576-B01F-234630154E96}";
    private const string PreviewClsid = "{B58F6D9C-1A3E-4B2F-9C4D-7E2F3A5B8C82}";
    private const string PreviewHandlerIid = "{8895b1c6-b41f-4c1c-a562-0d564250836f}";
    private const string PrevHostAppId = "{6d2b5079-2f0b-48dd-ab7f-97cec514d30b}";

    [DllImport("shell32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    private const uint SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0x0000;

    public static string GetExecutablePath() => ViewerUpdater.StableExe;

    internal static void UpdateHandlerPaths()
    {
        // Update our COM servers only. Do not re-enable disabled file types or change defaults.
        var path=Path.Combine(AppContext.BaseDirectory,"FCAD3DViewer.ThumbnailHandler.comhost.dll");
        bool changed=false;
        foreach(var id in new[]{ThumbnailClsid,PreviewClsid})
        {
            using var key=Registry.CurrentUser.OpenSubKey($@"Software\Classes\CLSID\{id}\InprocServer32",true);
            if(key?.GetValue(null) is string old && !string.Equals(old,path,StringComparison.OrdinalIgnoreCase)
                && string.Equals(Path.GetFileName(old),Path.GetFileName(path),StringComparison.OrdinalIgnoreCase))
            {
                key.SetValue(null,path);
                changed=true;
            }
        }
        if(changed) NotifyShell();
    }

    public static string GetProgId(string extension)
    {
        string clean = extension.TrimStart('.').ToLowerInvariant();
        return $"{AppName}.{clean}";
    }

    private static string GetFormatDescription(string ext) => ext.ToLowerInvariant() switch
    {
        ".fcad" => "FantasyCAD 3D Project",
        ".stl" => "STL 3D Model",
        ".obj" => "Wavefront OBJ 3D Model",
        ".3mf" => "3D Manufacturing Format Model",
        ".ply" => "PLY 3D Polygon Model",
        ".glb" => "glTF Binary 3D Model",
        ".gltf" => "glTF 3D Model",
        _ => "3D Model File"
    };

    public static bool IsRegistered(string extension)
    {
        string ext = NormalizeExt(extension);
        string progId = GetProgId(ext);
        using var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{progId}\shell\open\command");
        string? cmd = key?.GetValue(null) as string;
        if (string.IsNullOrEmpty(cmd))
            return false;
        string exe = GetExecutablePath();
        return cmd.Contains(exe, StringComparison.OrdinalIgnoreCase);
    }

    public static void Register(
        IEnumerable<string> extensions,
        bool registerDefaultViewer = true,
        bool registerThumbnails = true)
    {
        string exePath = GetExecutablePath();
        string exeName = Path.GetFileName(exePath);
        string openCmd = $"\"{exePath}\" \"%1\"";
        string iconVal = $"\"{exePath}\",0";

        var extList = extensions.Select(NormalizeExt).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (extList.Count == 0)
            return;

        if (registerDefaultViewer)
        {
            // 1. Register Applications\<exeName>
            using (var appKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\Applications\{exeName}"))
            {
                appKey.SetValue("FriendlyAppName", FriendlyName);
                using (var cmdKey = appKey.CreateSubKey(@"shell\open\command"))
                    cmdKey.SetValue(null, openCmd);
                using (var typesKey = appKey.CreateSubKey("SupportedTypes"))
                {
                    foreach (string ext in extList)
                        typesKey.SetValue(ext, "");
                }
            }

            // 2. Register Capabilities & RegisteredApplications (required for Windows 10/11 Default Apps UI)
            using (var capKey = Registry.CurrentUser.CreateSubKey(CapabilitiesPath))
            {
                capKey.SetValue("ApplicationName", FriendlyName);
                capKey.SetValue("ApplicationDescription", AppDescription);
                using var assocKey = capKey.CreateSubKey("FileAssociations");
                foreach (string ext in extList)
                    assocKey.SetValue(ext, GetProgId(ext));
            }

            using (var regApps = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
            {
                regApps.SetValue(AppName, CapabilitiesPath);
            }
        }

        // 3. Register COM Thumbnail Provider & Interactive Preview Pane Handler
        string? exeDir = AppContext.BaseDirectory;
        string? comHostPath = exeDir is not null ? Path.Combine(exeDir, "FCAD3DViewer.ThumbnailHandler.comhost.dll") : null;
        bool hasThumbHandler = registerThumbnails && comHostPath is not null && File.Exists(comHostPath);
        if (hasThumbHandler)
        {
            using (var clsidKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\CLSID\{ThumbnailClsid}"))
            {
                clsidKey.SetValue(null, "FCAD 3D Viewer Model Thumbnail Provider");
                clsidKey.SetValue("DisableProcessIsolation", 0, RegistryValueKind.DWord);
                using var inproc = clsidKey.CreateSubKey("InprocServer32");
                inproc.SetValue(null, comHostPath!);
                inproc.SetValue("ThreadingModel", "Both");
            }

            // Interactive Explorer Preview Pane (Alt+P) via prevhost.exe
            using (var prevClsidKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\CLSID\{PreviewClsid}"))
            {
                prevClsidKey.SetValue(null, "FCAD 3D Viewer Interactive 3D Preview");
                prevClsidKey.SetValue("AppID", PrevHostAppId);
                using var inproc = prevClsidKey.CreateSubKey("InprocServer32");
                inproc.SetValue(null, comHostPath!);
                inproc.SetValue("ThreadingModel", "Apartment");
            }

            using (var prevHandlers = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\PreviewHandlers"))
            {
                prevHandlers.SetValue(PreviewClsid, "FCAD 3D Viewer Interactive 3D Preview");
            }
        }

        // 4. Register each ProgID and bind extension in HKCU\Software\Classes
        foreach (string ext in extList)
        {
            string progId = GetProgId(ext);

            if (registerDefaultViewer)
            {
                using var progKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{progId}");
                progKey.SetValue(null, GetFormatDescription(ext));
                using (var iconKey = progKey.CreateSubKey("DefaultIcon"))
                    iconKey.SetValue(null, iconVal);
                using (var cmdKey = progKey.CreateSubKey(@"shell\open\command"))
                    cmdKey.SetValue(null, openCmd);
                if (hasThumbHandler)
                {
                    using (var shellex = progKey.CreateSubKey($@"ShellEx\{ThumbnailHandlerIid}"))
                        shellex.SetValue(null, ThumbnailClsid);
                    using (var prevShellex = progKey.CreateSubKey($@"ShellEx\{PreviewHandlerIid}"))
                        prevShellex.SetValue(null, PreviewClsid);
                }
            }

            using (var extKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ext}"))
            {
                if (registerDefaultViewer)
                {
                    // Sets default for this user when no protected UserChoice hash overrides it
                    extKey.SetValue(null, progId);
                    using var owp = extKey.CreateSubKey("OpenWithProgids");
                    owp.SetValue(progId, Array.Empty<byte>(), RegistryValueKind.None);
                }
                if (hasThumbHandler)
                {
                    using (var shellex = extKey.CreateSubKey($@"ShellEx\{ThumbnailHandlerIid}"))
                        shellex.SetValue(null, ThumbnailClsid);
                    using (var prevShellex = extKey.CreateSubKey($@"ShellEx\{PreviewHandlerIid}"))
                        prevShellex.SetValue(null, PreviewClsid);
                }
            }
        }

        NotifyShell();
    }

    public static void UnregisterAll()
    {
        string exeName = Path.GetFileName(GetExecutablePath());

        foreach (string ext in ModelLoader.SupportedExtensions)
        {
            string progId = GetProgId(ext);
            Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{progId}", throwOnMissingSubKey: false);

            using var extKey = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ext}", writable: true);
            if (extKey is not null)
            {
                if (string.Equals(extKey.GetValue(null) as string, progId, StringComparison.OrdinalIgnoreCase))
                    extKey.DeleteValue("", throwOnMissingValue: false);

                using var owp = extKey.OpenSubKey("OpenWithProgids", writable: true);
                owp?.DeleteValue(progId, throwOnMissingValue: false);

                using var shellex = extKey.OpenSubKey($@"ShellEx\{ThumbnailHandlerIid}", writable: true);
                if (shellex is not null &&
                    string.Equals(shellex.GetValue(null) as string, ThumbnailClsid, StringComparison.OrdinalIgnoreCase))
                {
                    extKey.DeleteSubKeyTree($@"ShellEx\{ThumbnailHandlerIid}", throwOnMissingSubKey: false);
                }

                using var prevShellex = extKey.OpenSubKey($@"ShellEx\{PreviewHandlerIid}", writable: true);
                if (prevShellex is not null &&
                    string.Equals(prevShellex.GetValue(null) as string, PreviewClsid, StringComparison.OrdinalIgnoreCase))
                {
                    extKey.DeleteSubKeyTree($@"ShellEx\{PreviewHandlerIid}", throwOnMissingSubKey: false);
                }
            }
        }

        Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\CLSID\{ThumbnailClsid}", throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\CLSID\{PreviewClsid}", throwOnMissingSubKey: false);
        using (var prevHandlers = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\PreviewHandlers", writable: true))
            prevHandlers?.DeleteValue(PreviewClsid, throwOnMissingValue: false);
        Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\Applications\{exeName}", throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\FCAD3DViewer", throwOnMissingSubKey: false);

        using (var regApps = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", writable: true))
            regApps?.DeleteValue(AppName, throwOnMissingValue: false);

        NotifyShell();
    }

    public static void OpenWindowsDefaultApps()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "ms-settings:defaultapps",
                UseShellExecute = true
            });
        }
        catch
        {
            // Fallback to classic control panel if ms-settings URI fails
            Process.Start(new ProcessStartInfo
            {
                FileName = "control.exe",
                Arguments = "/name Microsoft.DefaultPrograms /page pageDefaultProgram",
                UseShellExecute = true
            });
        }
    }

    public static readonly Color DefaultThumbnailColor = Color.FromArgb(0x52, 0x85, 0xC7);

    public static Color GetThumbnailColor()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\FCAD3DViewer");
            if (key?.GetValue("ThumbnailColor") is int rgb)
                return Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
        }
        catch
        {
            // Ignore and use default
        }
        return DefaultThumbnailColor;
    }

    public static void SetThumbnailColor(Color color)
    {
        int rgb = (color.R << 16) | (color.G << 8) | color.B;
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\FCAD3DViewer");
        key.SetValue("ThumbnailColor", rgb, RegistryValueKind.DWord);
    }

    /// <summary>
    /// Refreshes Windows Explorer thumbnail icons. When clearExplorerCache is true, clears
    /// thumbcache_*.db (briefly restarting explorer.exe) so previously cached thumbnails re-render.
    /// </summary>
    public static void RefreshThumbnailIcons(bool clearExplorerCache)
    {
        // Ensure thumbnail handler registration is up to date
        Register(ModelLoader.SupportedExtensions);

        if (clearExplorerCache)
        {
            try
            {
                // Stop Explorer and any thumbnail surrogate holding cache/DLL locks
                foreach (var proc in Process.GetProcessesByName("explorer"))
                {
                    try { proc.Kill(); proc.WaitForExit(3000); } catch { }
                }

                string cacheDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"Microsoft\Windows\Explorer");

                if (Directory.Exists(cacheDir))
                {
                    foreach (string db in Directory.EnumerateFiles(cacheDir, "thumbcache_*.db"))
                    {
                        try { File.Delete(db); } catch { }
                    }
                }
            }
            finally
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        UseShellExecute = true
                    });
                }
                catch { }
            }
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "ie4uinit.exe",
                Arguments = "-show",
                UseShellExecute = false,
                CreateNoWindow = true
            })?.WaitForExit(3000);
        }
        catch { }

        NotifyShell();
    }

    /// <summary>
    /// Forces Windows Shell to generate and cache 3D thumbnails for all supported models in a folder.
    /// Returns the number of thumbnails generated.
    /// </summary>
    public static int GenerateThumbnailsForFolder(
        string folderPath,
        bool includeSubfolders,
        Action<int, int, string>? onProgress,
        CancellationToken ct)
    {
        if (!Directory.Exists(folderPath))
            return 0;

        var opt = includeSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        var files = Directory.EnumerateFiles(folderPath, "*.*", opt)
            .Where(ModelLoader.IsSupported)
            .ToList();

        int total = files.Count;
        int generated = 0;
        Guid factoryIid = new("bcc18b79-ba16-442f-80c4-8a59c30c463b");

        for (int i = 0; i < total; i++)
        {
            ct.ThrowIfCancellationRequested();
            string file = files[i];
            onProgress?.Invoke(i + 1, total, Path.GetFileName(file));

            try
            {
                SHCreateItemFromParsingName(file, IntPtr.Zero, ref factoryIid, out var factory);
                // 0x08 = SIIGBF_THUMBNAILONLY
                factory.GetImage(new ShellSize { cx = 256, cy = 256 }, 0x08, out IntPtr hbm);
                if (hbm != IntPtr.Zero)
                {
                    DeleteObject(hbm);
                    generated++;
                }
            }
            catch
            {
                // Skip individual unreadable files
            }
        }

        NotifyShell();
        return generated;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShellSize
    {
        public int cx;
        public int cy;
    }

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        void GetImage(ShellSize size, int flags, out IntPtr phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(
        string pszPath,
        IntPtr pbc,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    private static void NotifyShell()
    {
        SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
    }

    private static string NormalizeExt(string ext) =>
        ext.StartsWith('.') ? ext.ToLowerInvariant() : "." + ext.ToLowerInvariant();
}
