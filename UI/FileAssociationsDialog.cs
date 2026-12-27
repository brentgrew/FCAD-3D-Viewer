using FCAD3DViewer.Integration;
using FCAD3DViewer.Loaders;

namespace FCAD3DViewer.UI;

public sealed class FileAssociationsDialog : Form
{
    private readonly CheckedListBox _extList;
    private readonly Label _statusLabel;

    public FileAssociationsDialog()
    {
        Text = "Default App & File Associations";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(460, 355);
        BackColor = DarkTheme.BgDark;
        ForeColor = DarkTheme.TextPrimary;
        Font = new Font("Segoe UI", 9.5f);

        var title = new Label
        {
            Text = "Register FCAD 3D Viewer for 3D Model Files",
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            ForeColor = DarkTheme.TextPrimary,
            Location = new Point(16, 14),
            AutoSize = true
        };

        var desc = new Label
        {
            Text = "Select the file types to associate with FCAD 3D Viewer in Windows (no admin required).\n" +
                   "If another app is currently locked as default on Windows 10/11, click\n" +
                   "\"Open Windows Default Apps\" after registering and select FCAD 3D Viewer.",
            ForeColor = DarkTheme.TextMuted,
            Location = new Point(16, 42),
            Size = new Size(428, 56)
        };

        _extList = new CheckedListBox
        {
            Location = new Point(16, 106),
            Size = new Size(428, 132),
            BackColor = DarkTheme.BgSurface,
            ForeColor = DarkTheme.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            CheckOnClick = true,
            Font = new Font("Consolas", 10f)
        };

        PopulateExtensions();

        _statusLabel = new Label
        {
            Location = new Point(16, 246),
            Size = new Size(428, 36),
            ForeColor = Color.FromArgb(120, 215, 145),
            Text = $"Executable: {WindowsFileAssociation.GetExecutablePath()}"
        };

        var btnRegister = MakeButton("Apply Selection", new Point(16, 298), 140, primary: true);
        btnRegister.Click += (_, _) => OnRegister();

        var btnWinSettings = MakeButton("Windows Default Apps", new Point(164, 298), 166, primary: false);
        btnWinSettings.Click += (_, _) => WindowsFileAssociation.OpenWindowsDefaultApps();

        var btnUnregister = MakeButton("Unregister All", new Point(338, 298), 106, primary: false);
        btnUnregister.Click += (_, _) => OnUnregister();

        Controls.AddRange([title, desc, _extList, _statusLabel, btnRegister, btnWinSettings, btnUnregister]);
        HandleCreated += (_, _) => DarkTheme.ApplyDarkTitleBar(this);
    }

    private void PopulateExtensions()
    {
        _extList.Items.Clear();
        foreach (string ext in ModelLoader.SupportedExtensions)
        {
            bool reg = WindowsFileAssociation.IsRegistered(ext);
            string label = reg ? $"{ext,-7} (Registered)" : $"{ext,-7}";
            _extList.Items.Add(label, reg);
        }
    }

    private void OnRegister()
    {
        var selected = new List<string>();
        for (int i = 0; i < _extList.Items.Count; i++)
        {
            if (_extList.GetItemChecked(i))
                selected.Add(ModelLoader.SupportedExtensions[i]);
        }

        if (selected.Count == 0 && !ModelLoader.SupportedExtensions.Any(WindowsFileAssociation.IsRegistered))
        {
            _statusLabel.ForeColor = Color.FromArgb(245, 180, 90);
            _statusLabel.Text = "Select at least one extension to register.";
            return;
        }

        try
        {
            WindowsFileAssociation.ReleaseDefaults(ModelLoader.SupportedExtensions.Except(selected));
            WindowsFileAssociation.Register(selected, true, false);
            PopulateExtensions();
            _statusLabel.ForeColor = Color.FromArgb(120, 215, 145);
            _statusLabel.Text = $"Registered {selected.Count} file type(s)! Double-click any model or use \"Windows Default Apps\" to override an existing default.";
        }
        catch (Exception ex)
        {
            _statusLabel.ForeColor = Color.FromArgb(245, 110, 110);
            _statusLabel.Text = "Registration failed: " + ex.Message;
        }
    }

    private void OnUnregister()
    {
        try
        {
            WindowsFileAssociation.UnregisterAll();
            PopulateExtensions();
            _statusLabel.ForeColor = DarkTheme.TextMuted;
            _statusLabel.Text = "Removed all FCAD 3D Viewer file associations from Windows.";
        }
        catch (Exception ex)
        {
            _statusLabel.ForeColor = Color.FromArgb(245, 110, 110);
            _statusLabel.Text = "Unregister failed: " + ex.Message;
        }
    }

    private static Button MakeButton(string text, Point loc, int width, bool primary)
    {
        var btn = new Button
        {
            Text = text,
            Location = loc,
            Size = new Size(width, 36),
            FlatStyle = FlatStyle.Flat,
            BackColor = primary ? DarkTheme.Accent : DarkTheme.BgSurface,
            ForeColor = primary ? Color.White : DarkTheme.TextPrimary,
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderColor = primary ? DarkTheme.Accent : DarkTheme.Border;
        btn.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(86, 166, 255) : DarkTheme.BgHover;
        return btn;
    }
}
