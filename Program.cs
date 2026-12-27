using FCAD3DViewer.Integration;
using FCAD3DViewer.Loaders;
using FCAD3DViewer.UI;

namespace FCAD3DViewer;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--refresh-cached-models"])
        {
            try { WindowsFileAssociation.RefreshCachedModels(); return 0; }
            catch (Exception) { return 1; } // Background maintenance must never show a crash dialog.
        }

        // CLI support for silent file association & thumbnail registration/unregistration
        if (args.Length > 0)
        {
            if (args[0].Equals("--register", StringComparison.OrdinalIgnoreCase))
            {
                WindowsFileAssociation.Register(ModelLoader.SupportedExtensions, registerDefaultViewer: true, registerThumbnails: true);
                return 0;
            }
            if (args[0].Equals("--register-defaults", StringComparison.OrdinalIgnoreCase))
            {
                WindowsFileAssociation.Register(ModelLoader.SupportedExtensions, registerDefaultViewer: true, registerThumbnails: false);
                return 0;
            }
            if (args[0].Equals("--register-thumbnails", StringComparison.OrdinalIgnoreCase))
            {
                WindowsFileAssociation.Register(ModelLoader.SupportedExtensions, registerDefaultViewer: false, registerThumbnails: true);
                return 0;
            }
            if (args[0] == "--release-defaults")
            {
                WindowsFileAssociation.ReleaseDefaults(ModelLoader.SupportedExtensions);
                return 0;
            }
            if (args[0] == "--disable-thumbnails")
            {
                WindowsFileAssociation.SetThumbnails(false);
                return 0;
            }
            if (args[0].Equals("--unregister", StringComparison.OrdinalIgnoreCase))
            {
                WindowsFileAssociation.UnregisterAll();
                return 0;
            }
        }

        if (ViewerUpdater.Launch(args)) return 0;
        ApplicationConfiguration.Initialize();

        string? initialFile = args.Length > 0 && File.Exists(args[0]) ? args[0] : null;
        using var main = new MainForm(initialFile);
        main.Shown += (_, _) => { _ = Task.Run(ViewerUpdater.CheckAsync); };
        Application.Run(main);
        return 0;
    }
}
