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

    [DllImport("shell32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    private const uint SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0x0000;

    public static string GetExecutablePath() => ViewerUpdater.StableExe;

    // Remove only this application's old preview registrations on upgrades.
    private static bool RemoveOldPreview()
    {
        bool changed = false;
        foreach (var ext in ModelLoader.SupportedExtensions)
        foreach (var name in new[] { ext, GetProgId(ext) })
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{name}\ShellEx\{PreviewHandlerIid}", true);
            if (!string.Equals(key?.GetValue(null) as string, PreviewClsid, StringComparison.OrdinalIgnoreCase)) continue;
            key!.DeleteValue("", false);
            changed = true;
        }
        Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\CLSID\{PreviewClsid}", false);
        using var handlers = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\PreviewHandlers", true);
        handlers?.DeleteValue(PreviewClsid, false);
        return changed;
    }

    // Let Explorer compose the badge independently of embedded model colors.
    private static bool UpdateThumbnailBadges()
    {
        bool changed = false;
        string resource = $"{GetExecutablePath()},0";
        foreach (string ext in ModelLoader.SupportedExtensions)
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{GetProgId(ext)}", true);
            if (key == null || Equals(key.GetValue("TypeOverlay"), resource)) continue;
            key.SetValue("TypeOverlay", resource, RegistryValueKind.String);
            changed = true;
        }
        return changed;
    }

    internal static void UpdateHandlerPaths()
    {
        // Update our COM servers only. Do not re-enable disabled file types or change defaults.
        var path=Path.Combine(AppContext.BaseDirectory,"FCAD3DViewer.ThumbnailHandler.comhost.dll");
        bool changed = RemoveOldPreview();
        changed |= UpdateThumbnailBadges();
        foreach(var id in new[]{ThumbnailClsid})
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
        using var extensionKey = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ext}");
        return cmd.Contains(exe, StringComparison.OrdinalIgnoreCase) && Equals(extensionKey?.GetValue(null),progId);
    }

    public static void Register(
        IEnumerable<string> extensions,
        bool registerDefaultViewer = true,
        bool registerThumbnails = true)
    {
        string exePath = GetExecutablePath();
        string exeName = Path.GetFileName(exePath);
        string openCmd = $"\"{exePath}\" \"%1\"";
        string logo = Path.Combine(Path.GetDirectoryName(exePath)!,"FCAD-Logo.ico");
        string iconVal = File.Exists(logo) ? $"\"{logo}\",0" : $"\"{exePath}\",0";

        RemoveOldPreview();
        var extList = extensions.Select(NormalizeExt).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (extList.Count == 0)
            return;

        if (registerDefaultViewer)
        {
            // 1. Register Applications\<exeName>
            using (var appKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\Applications\{exeName}"))
            {
                appKey.SetValue("FriendlyAppName", FriendlyName);
                using (var icon = appKey.CreateSubKey("DefaultIcon")) icon.SetValue(null, iconVal);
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

        // 3. Register COM Thumbnail Provider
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
                }
            }
        }

        UpdateThumbnailBadges();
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
        Registry.CurrentUser.DeleteSubKeyTree(CapabilitiesPath, throwOnMissingSubKey: false);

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

    public static void ReleaseDefaults(IEnumerable<string> extensions)
    {
        foreach (var ext in extensions)
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ext}", true);
            if (Equals(key?.GetValue(null), GetProgId(ext))) key!.DeleteValue("");
        }
        NotifyShell();
    }

    public static bool ThumbnailsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\.stl\ShellEx\{ThumbnailHandlerIid}");
        return Equals(key?.GetValue(null), ThumbnailClsid);
    }

    public static void SetThumbnails(bool enabled)
    {
        RemoveOldPreview();
        if (enabled)
        {
            Register(ModelLoader.SupportedExtensions, false, true);
            return;
        }
        foreach (var ext in ModelLoader.SupportedExtensions)
        foreach (var name in new[]{ext,GetProgId(ext)})
        foreach (var (iid,id) in new[]{(ThumbnailHandlerIid,ThumbnailClsid),(PreviewHandlerIid,PreviewClsid)})
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{name}\ShellEx\{iid}", true);
            if (Equals(key?.GetValue(null),id)) key!.DeleteValue("");
        }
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
        Guid itemIid = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");
        var cacheType = Type.GetTypeFromCLSID(new Guid("50EF4544-AC9F-4A8E-B21B-8A26180DB13F"), true);
        var cache = (IThumbnailCache)Activator.CreateInstance(cacheType!)!;

        for (int i = 0; i < total; i++)
        {
            ct.ThrowIfCancellationRequested();
            string file = files[i];
            onProgress?.Invoke(i + 1, total, Path.GetFileName(file));

            try
            {
                SHCreateItemFromParsingName(file, IntPtr.Zero, ref itemIid, out var item);
                try
                {
                    // WTS_FORCEEXTRACTION replaces only this file's cached thumbnail.
                    cache.GetThumbnail(item, 256, 4, out var bitmap, IntPtr.Zero, IntPtr.Zero);
                    if (bitmap != IntPtr.Zero)
                    {
                        Marshal.Release(bitmap);
                        NotifyItem(0x2000, 0x0005, file, IntPtr.Zero); // UPDATEITEM, PATHW
                        generated++;
                    }
                }
                finally { Marshal.Release(item); }
            }
            catch
            {
                // Skip individual unreadable files
            }
        }

        if (generated > 0)
        {
            // Explorer may retain old image-list entries even after successful extraction.
            // Refresh only views in the regenerated tree, once per window.
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true)!)!;
                string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderPath));
                foreach (dynamic view in shell.Windows())
                {
                    try
                    {
                        if (!Uri.TryCreate((string)view.LocationURL, UriKind.Absolute, out Uri? uri)
                            || !uri.IsFile || uri.IsUnc) continue;
                        string path = Path.TrimEndingDirectorySeparator(uri.LocalPath);
                        string relative = Path.GetRelativePath(root, path);
                        if (relative == "." || (includeSubfolders && !Path.IsPathRooted(relative)
                            && relative != ".." && !relative.StartsWith(@"..\", StringComparison.Ordinal)))
                            view.Refresh();
                    }
                    catch (COMException) { } // Window closed while the cache was updating.
                }
            }
            catch (COMException) { } // Explorer may be restarting.
        }
        return generated;
    }

    [ComImport, Guid("F676C15D-596A-4CE2-8234-33996F445DB1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IThumbnailCache
    {
        void GetThumbnail(IntPtr item, uint size, uint flags, out IntPtr bitmap, IntPtr cacheFlags, IntPtr id);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(
        string path, IntPtr context, ref Guid iid, out IntPtr item);

    [DllImport("shell32.dll", EntryPoint = "SHChangeNotify", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern void NotifyItem(uint eventId, uint flags, string path, IntPtr unused);

    public static void QueueCacheRefresh()
    {
        using var worker = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--refresh-cached-models")
        {
            UseShellExecute = false, CreateNoWindow = true
        });
    }

    internal static void RefreshCachedModels()
    {
        Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal;
        // Serialize overlapping applies. An older pass yields when the color changes.
        using var gate = new Mutex(false, @"Local\FCAD3DViewer.ThumbnailRefresh");
        try { gate.WaitOne(); } catch (AbandonedMutexException) { }
        try
        {
            if (!ThumbnailsEnabled()) return;
            var tint = GetThumbnailColor();
            var roots = DriveInfo.GetDrives()
                .Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
                .Select(d => d.RootDirectory.FullName);
            RefreshCachedRoots(roots, () => ThumbnailsEnabled() && GetThumbnailColor() == tint);
        }
        finally { gate.ReleaseMutex(); }
    }

    internal static int RefreshCachedRoots(IEnumerable<string> roots, Func<bool> current)
    {
        var cache = (IThumbnailCache)Activator.CreateInstance(Type.GetTypeFromCLSID(
            new Guid("50EF4544-AC9F-4A8E-B21B-8A26180DB13F"), true)!)!;
        Guid iid = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.System
        };
        int refreshed = 0;
        long nextCheck = 0;
        try
        {
            foreach (var root in roots)
            {
                var pending = new Stack<string>();
                pending.Push(root);
                while (pending.TryPop(out var directory))
                {
                    try
                    {
                        foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos("*", options))
                        {
                            if (Environment.TickCount64 >= nextCheck)
                            {
                                if (!current()) return refreshed;
                                nextCheck = Environment.TickCount64 + 500;
                            }
                            if (entry is DirectoryInfo)
                            {
                                if (!entry.FullName.Equals(Environment.SystemDirectory, StringComparison.OrdinalIgnoreCase))
                                    pending.Push(entry.FullName);
                                continue;
                            }
                            if (!ModelLoader.IsSupported(entry.Name)) continue;
                            try
                            {
                                SHCreateItemFromParsingName(entry.FullName, IntPtr.Zero, ref iid, out var item);
                                try
                                {
                                    // WTS_INCACHEONLY. Avoid opening or rendering uncached models.
                                    cache.GetThumbnail(item, 32, 1, out var existing, IntPtr.Zero, IntPtr.Zero);
                                    if (existing == IntPtr.Zero) continue;
                                    Marshal.Release(existing);
                                    cache.GetThumbnail(item, 256, 4, out var replacement, IntPtr.Zero, IntPtr.Zero);
                                    if (replacement == IntPtr.Zero) continue;
                                    Marshal.Release(replacement);
                                    NotifyItem(0x2000, 0x2005, entry.FullName, IntPtr.Zero);
                                    refreshed++;
                                }
                                finally { Marshal.Release(item); }
                            }
                            catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or ArgumentException) { }
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
            }
            return refreshed;
        }
        finally { Marshal.ReleaseComObject(cache); }
    }

    // Prioritize visible folders before background cache maintenance.
    public static int RefreshOpenFolders(CancellationToken ct)
    {
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true)!)!;
        foreach (dynamic window in shell.Windows())
        {
            try
            {
                if (!Uri.TryCreate((string)window.LocationURL, UriKind.Absolute, out Uri? uri)
                    || !uri.IsFile || uri.IsUnc) continue;
                var path = uri.LocalPath;
                if (Path.IsPathFullyQualified(path) && new DriveInfo(path).DriveType == DriveType.Fixed)
                    folders.Add(path);
            }
            catch (COMException) { } // Window closed during enumeration.
        }
        int count = 0;
        foreach (var folder in folders)
        {
            ct.ThrowIfCancellationRequested();
            try { count += GenerateThumbnailsForFolder(folder, false, null, ct); }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }
        return count;
    }

    private static void NotifyShell()
    {
        SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
    }

    private static string NormalizeExt(string ext) =>
        ext.StartsWith('.') ? ext.ToLowerInvariant() : "." + ext.ToLowerInvariant();
}
