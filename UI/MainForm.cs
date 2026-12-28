using FCAD3DViewer.Loaders;
using FCAD3DViewer.Models;
using FCAD3DViewer.Rendering;
using OpenTK.GLControl;
using OpenTK.Windowing.Common;

namespace FCAD3DViewer.UI;

public sealed class MainForm : Form
{
    private readonly GLControl _glControl;
    private readonly MeshRenderer _renderer = new();
    private readonly OrbitCamera _camera = new();

    private readonly ToolStrip _toolbar;
    private readonly ToolStripDropDownButton _shadingMenu;
    private readonly ToolStripDropDownButton _lightingMenu;
    private readonly LightingPanel _lightingPanel;
    private readonly ToolStripButton _btnFlat;
    private readonly ToolStripButton _btnGrid;
    private readonly ToolStripButton _btnBounds;
    private readonly ToolStripButton _btnOrtho;
    private readonly ToolStripButton _btnZUp;
    private readonly ToolStripButton _btnPrev;
    private readonly ToolStripButton _btnNext;

    private readonly StatusStrip _statusStrip;
    private readonly ToolStripStatusLabel _lblFile;
    private readonly ToolStripStatusLabel _lblStats;
    private readonly ToolStripStatusLabel _lblDims;
    private readonly ToolStripStatusLabel _lblPerf;

    private MeshData? _currentMesh;
    private string[] _siblingFiles = [];
    private int _siblingIndex = -1;
    private CancellationTokenSource? _loadCts;
    private bool _glReady;

    // Mouse interaction state
    private bool _isOrbiting;
    private bool _isPanning;
    private Point _lastMouse;
    private readonly string? _initialFile;

    public MainForm(string? initialFile = null)
    {
        _initialFile = initialFile;

        Text = "FCAD 3D Viewer";
        Width = 1200;
        Height = 800;
        MinimumSize = new Size(640, 420);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = DarkTheme.BgDark;
        ForeColor = DarkTheme.TextPrimary;
        KeyPreview = true;
        AllowDrop = true;
        Icon = DarkTheme.CreateAppIcon();

        // Top toolbar
        _toolbar = new ToolStrip
        {
            GripStyle = ToolStripGripStyle.Hidden,
            RenderMode = ToolStripRenderMode.Professional,
            Renderer = new DarkTheme.DarkToolStripRenderer(),
            BackColor = DarkTheme.BgSurface,
            ForeColor = DarkTheme.TextPrimary,
            Padding = new Padding(6, 3, 6, 3),
            AutoSize = false,
            Height = 36,
            Font = new Font("Segoe UI", 9f)
        };

        var btnOpen = new ToolStripButton("Open") { ToolTipText = "Open 3D Model (Ctrl+O)" };
        btnOpen.Click += (_, _) => ShowOpenDialog();

        _btnPrev = new ToolStripButton("◀") { ToolTipText = "Previous model in folder (Left Arrow)", Enabled = false };
        _btnPrev.Click += (_, _) => NavigateSibling(-1);

        _btnNext = new ToolStripButton("▶") { ToolTipText = "Next model in folder (Right Arrow)", Enabled = false };
        _btnNext.Click += (_, _) => NavigateSibling(1);

        _shadingMenu = new ToolStripDropDownButton("Solid") { ToolTipText = "Shading Mode (W to cycle)" };
        AddShadingItem("Solid Shaded", ShadingMode.Solid);
        AddShadingItem("Wireframe Overlay", ShadingMode.WireframeOverlay);
        AddShadingItem("Wireframe Only", ShadingMode.WireframeOnly);
        AddShadingItem("X-Ray", ShadingMode.XRay);
        AddShadingItem("Normals", ShadingMode.Normals);

        _lightingMenu = new ToolStripDropDownButton("Light: Studio") { ToolTipText = "Lighting Preset (L to cycle, Shift+L to customize)" };
        foreach (LightingPreset p in Enum.GetValues<LightingPreset>())
            AddLightingItem(LightingSettings.GetPresetDisplayName(p), p);
        _lightingMenu.DropDownItems.Add(new ToolStripSeparator());
        var customLightItem = new ToolStripMenuItem("Customize Lighting... (Shift+L)");
        customLightItem.Click += (_, _) => ToggleLightingPanel();
        _lightingMenu.DropDownItems.Add(customLightItem);

        _btnFlat = new ToolStripButton("Flat") { CheckOnClick = true, ToolTipText = "Toggle Flat / Smooth Shading (F)" };
        _btnFlat.CheckedChanged += (_, _) => { _renderer.FlatShading = _btnFlat.Checked; _glControl!.Invalidate(); };

        _btnGrid = new ToolStripButton("Grid") { CheckOnClick = true, Checked = true, ToolTipText = "Toggle Ground Grid (G)" };
        _btnGrid.CheckedChanged += (_, _) => { _renderer.ShowGrid = _btnGrid.Checked; _glControl!.Invalidate(); };

        _btnBounds = new ToolStripButton("Bounds") { CheckOnClick = true, ToolTipText = "Toggle Bounding Box (B)" };
        _btnBounds.CheckedChanged += (_, _) => { _renderer.ShowBoundingBox = _btnBounds.Checked; _glControl!.Invalidate(); };

        _btnOrtho = new ToolStripButton("Ortho") { CheckOnClick = true, ToolTipText = "Toggle Orthographic / Perspective (O)" };
        _btnOrtho.CheckedChanged += (_, _) => { _camera.IsOrthographic = _btnOrtho.Checked; _glControl!.Invalidate(); };

        _btnZUp = new ToolStripButton("Z-Up") { CheckOnClick = true, ToolTipText = "Toggle Z-Up / Y-Up Orientation (Z)" };
        _btnZUp.Click += (_, _) => ApplyUpAxis(_btnZUp.Checked);

        var viewMenu = new ToolStripDropDownButton("View") { ToolTipText = "Camera View Presets (1-7, R)" };
        AddViewItem(viewMenu, "Isometric (7)", CameraPreset.Isometric);
        AddViewItem(viewMenu, "Front (1)", CameraPreset.Front);
        AddViewItem(viewMenu, "Back (2)", CameraPreset.Back);
        AddViewItem(viewMenu, "Right (3)", CameraPreset.Right);
        AddViewItem(viewMenu, "Left (4)", CameraPreset.Left);
        AddViewItem(viewMenu, "Top (5)", CameraPreset.Top);
        AddViewItem(viewMenu, "Bottom (6)", CameraPreset.Bottom);
        viewMenu.DropDownItems.Add(new ToolStripSeparator());
        var resetItem = new ToolStripMenuItem("Reset Camera (R)");
        resetItem.Click += (_, _) => { _camera.Reset(); _glControl!.Invalidate(); };
        viewMenu.DropDownItems.Add(resetItem);

        var btnDefaults = new ToolStripButton("Set as Default App")
        {
            Alignment = ToolStripItemAlignment.Right,
            ToolTipText = "Register FCAD 3D Viewer as the default Windows program for .fcad, .stl, .obj, .3mf, .ply, .glb, .gltf"
        };
        btnDefaults.Click += (_, _) =>
        {
            using var dlg = new FileAssociationsDialog();
            dlg.ShowDialog(this);
        };

        var btnThumbIcons = new ToolStripButton("Icons")
        {
            Alignment = ToolStripItemAlignment.Right,
            ToolTipText = "Change 3D Explorer thumbnail icon color & refresh/create icons"
        };
        btnThumbIcons.Click += (_, _) =>
        {
            string? folder = _currentMesh is not null ? Path.GetDirectoryName(_currentMesh.FilePath) : null;
            using var dlg = new ThumbnailSettingsDialog(folder);
            dlg.ShowDialog(this);
        };

        var btnHelp = new ToolStripButton("?")
        {
            Alignment = ToolStripItemAlignment.Right,
            ToolTipText = "Controls & Shortcuts (F1)"
        };
        btnHelp.Click += (_, _) => ShowShortcutsHelp();

        _toolbar.Items.AddRange([
            btnOpen, _btnPrev, _btnNext,
            new ToolStripSeparator(),
            _shadingMenu, _btnFlat, _lightingMenu,
            new ToolStripSeparator(),
            _btnGrid, _btnBounds, _btnOrtho, _btnZUp,
            new ToolStripSeparator(),
            viewMenu,
            btnHelp,
            btnDefaults,
            btnThumbIcons
        ]);

        // Status bar
        _statusStrip = new StatusStrip
        {
            SizingGrip = true,
            RenderMode = ToolStripRenderMode.Professional,
            Renderer = new DarkTheme.DarkToolStripRenderer(),
            BackColor = DarkTheme.BgDark,
            ForeColor = DarkTheme.TextMuted,
            Font = new Font("Segoe UI", 8.75f)
        };

        _lblFile = new ToolStripStatusLabel("Drop a 3D model here (.stl, .obj, .3mf, .ply, .glb, .gltf) or press Ctrl+O")
        {
            Spring = true,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = DarkTheme.TextPrimary
        };
        _lblStats = new ToolStripStatusLabel("") { ForeColor = DarkTheme.TextMuted, Padding = new Padding(8, 0, 8, 0) };
        _lblDims = new ToolStripStatusLabel("") { ForeColor = DarkTheme.TextMuted, Padding = new Padding(8, 0, 8, 0) };
        _lblPerf = new ToolStripStatusLabel("") { ForeColor = Color.FromArgb(120, 215, 145), Padding = new Padding(8, 0, 8, 0) };

        _statusStrip.Items.AddRange([_lblFile, _lblStats, _lblDims, _lblPerf]);

        // OpenGL Viewport
        _glControl = new GLControl(new GLControlSettings
        {
            APIVersion = new Version(3, 3),
            Profile = ContextProfile.Core,
            Flags = ContextFlags.ForwardCompatible,
            NumberOfSamples = 4,
            DepthBits = 24,
            StencilBits = 0
        })
        {
            Dock = DockStyle.Fill,
            AllowDrop = true
        };

        _glControl.Load += OnGlLoad;
        _glControl.Paint += OnGlPaint;
        _glControl.Resize += (_, _) => _glControl.Invalidate();
        _glControl.MouseDown += OnGlMouseDown;
        _glControl.MouseMove += OnGlMouseMove;
        _glControl.MouseUp += OnGlMouseUp;
        _glControl.MouseWheel += OnGlMouseWheel;
        _glControl.MouseDoubleClick += (_, _) => { _camera.Reset(); _glControl.Invalidate(); };
        _glControl.DragEnter += OnDragEnter;
        _glControl.DragDrop += OnDragDrop;

        _lightingPanel = new LightingPanel(_renderer.Lighting);
        _lightingPanel.LightingChanged += () =>
        {
            _lightingMenu.Text = $"Light: {LightingSettings.GetPresetDisplayName(_renderer.Lighting.Preset)}";
            _glControl.Invalidate();
        };
        _lightingPanel.CloseRequested += () => _lightingPanel.Visible = false;

        DragEnter += OnDragEnter;
        DragDrop += OnDragDrop;
        KeyDown += OnKeyDown;
        HandleCreated += (_, _) => DarkTheme.ApplyDarkTitleBar(this);

        Controls.Add(_glControl);
        Controls.Add(_lightingPanel);
        Controls.Add(_toolbar);
        Controls.Add(_statusStrip);
    }

    private void AddShadingItem(string text, ShadingMode mode)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += (_, _) => SetShadingMode(mode);
        _shadingMenu.DropDownItems.Add(item);
    }

    private void SetShadingMode(ShadingMode mode)
    {
        _renderer.ShadingMode = mode;
        _shadingMenu.Text = mode switch
        {
            ShadingMode.Solid => "Solid",
            ShadingMode.WireframeOverlay => "Solid + Wire",
            ShadingMode.WireframeOnly => "Wireframe",
            ShadingMode.XRay => "X-Ray",
            ShadingMode.Normals => "Normals",
            _ => "Solid"
        };
        _glControl.Invalidate();
    }

    private void AddLightingItem(string text, LightingPreset preset)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += (_, _) => ApplyLightingPreset(preset);
        _lightingMenu.DropDownItems.Add(item);
    }

    private void ApplyLightingPreset(LightingPreset preset)
    {
        _renderer.Lighting.ApplyPreset(preset);
        _lightingMenu.Text = $"Light: {LightingSettings.GetPresetDisplayName(preset)}";
        _lightingPanel.SyncFromSettings();
        _glControl.Invalidate();
    }

    private void ToggleLightingPanel()
    {
        _lightingPanel.Visible = !_lightingPanel.Visible;
        if (_lightingPanel.Visible)
            _lightingPanel.SyncFromSettings();
    }

    private void AddViewItem(ToolStripDropDownButton menu, string text, CameraPreset preset)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += (_, _) => { _camera.SetPreset(preset); _glControl.Invalidate(); };
        menu.DropDownItems.Add(item);
    }

    private void ApplyUpAxis(bool isZUp)
    {
        _camera.IsZUp = isZUp;
        if (_glReady)
        {
            _glControl.MakeCurrent();
            _renderer.RebuildGrid(_currentMesh, isZUp);
        }
        _glControl.Invalidate();
    }

    private void OnGlLoad(object? sender, EventArgs e)
    {
        _glControl.MakeCurrent();
        _renderer.Initialize();
        _renderer.RebuildGrid(null, _camera.IsZUp);
        _glReady = true;

        if (!string.IsNullOrEmpty(_initialFile) && File.Exists(_initialFile))
            _ = LoadModelAsync(_initialFile);
    }

    private void OnGlPaint(object? sender, PaintEventArgs e)
    {
        if (!_glReady) return;
        _glControl.MakeCurrent();
        _renderer.Render(_glControl.ClientSize.Width, _glControl.ClientSize.Height, _camera);
        _glControl.SwapBuffers();
    }

    private void OnGlMouseDown(object? sender, MouseEventArgs e)
    {
        _glControl.Focus();
        _lastMouse = e.Location;
        if (e.Button == MouseButtons.Left && (ModifierKeys & Keys.Shift) == 0)
            _isOrbiting = true;
        else if (e.Button is MouseButtons.Right or MouseButtons.Middle ||
                 (e.Button == MouseButtons.Left && (ModifierKeys & Keys.Shift) != 0))
            _isPanning = true;
    }

    private void OnGlMouseMove(object? sender, MouseEventArgs e)
    {
        if (!_isOrbiting && !_isPanning) return;

        int dx = e.X - _lastMouse.X;
        int dy = e.Y - _lastMouse.Y;
        _lastMouse = e.Location;

        if (_isOrbiting)
            _camera.Orbit(dx, dy);
        else if (_isPanning)
            _camera.Pan(dx, dy, _glControl.ClientSize.Width, _glControl.ClientSize.Height);

        _glControl.Invalidate();
    }

    private void OnGlMouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) { _isOrbiting = false; _isPanning = false; }
        if (e.Button is MouseButtons.Right or MouseButtons.Middle) _isPanning = false;
    }

    private void OnGlMouseWheel(object? sender, MouseEventArgs e)
    {
        _camera.Zoom(e.Delta / 120f);
        _glControl.Invalidate();
    }

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Any(ModelLoader.IsSupported))
            {
                e.Effect = DragDropEffects.Copy;
                return;
            }
        }
        e.Effect = DragDropEffects.None;
    }

    private void OnDragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] files)
        {
            string? first = files.FirstOrDefault(ModelLoader.IsSupported);
            if (first is not null)
                _ = LoadModelAsync(first);
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Control && e.KeyCode == Keys.O)
        {
            ShowOpenDialog();
            e.Handled = true;
            return;
        }

        switch (e.KeyCode)
        {
            case Keys.Left:
                if (ActiveControl is TrackBar) return;
                NavigateSibling(-1);
                e.Handled = true;
                break;
            case Keys.PageUp:
                NavigateSibling(-1);
                e.Handled = true;
                break;
            case Keys.Right:
                if (ActiveControl is TrackBar) return;
                NavigateSibling(1);
                e.Handled = true;
                break;
            case Keys.PageDown:
                NavigateSibling(1);
                e.Handled = true;
                break;
            case Keys.R:
            case Keys.Home:
                _camera.Reset();
                _glControl.Invalidate();
                break;
            case Keys.D1:
            case Keys.NumPad1:
                _camera.SetPreset(CameraPreset.Front); _glControl.Invalidate(); break;
            case Keys.D2:
            case Keys.NumPad2:
                _camera.SetPreset(CameraPreset.Back); _glControl.Invalidate(); break;
            case Keys.D3:
            case Keys.NumPad3:
                _camera.SetPreset(CameraPreset.Right); _glControl.Invalidate(); break;
            case Keys.D4:
            case Keys.NumPad4:
                _camera.SetPreset(CameraPreset.Left); _glControl.Invalidate(); break;
            case Keys.D5:
            case Keys.NumPad5:
                _camera.SetPreset(CameraPreset.Top); _glControl.Invalidate(); break;
            case Keys.D6:
            case Keys.NumPad6:
                _camera.SetPreset(CameraPreset.Bottom); _glControl.Invalidate(); break;
            case Keys.D7:
            case Keys.NumPad7:
                _camera.SetPreset(CameraPreset.Isometric); _glControl.Invalidate(); break;
            case Keys.W:
                var next = _renderer.ShadingMode switch
                {
                    ShadingMode.Solid => ShadingMode.WireframeOverlay,
                    ShadingMode.WireframeOverlay => ShadingMode.WireframeOnly,
                    _ => ShadingMode.Solid
                };
                SetShadingMode(next);
                break;
            case Keys.F:
                _btnFlat.Checked = !_btnFlat.Checked;
                break;
            case Keys.L:
                if (e.Shift)
                {
                    ToggleLightingPanel();
                }
                else
                {
                    int count = Enum.GetValues<LightingPreset>().Length;
                    var nextPreset = (LightingPreset)(((int)_renderer.Lighting.Preset + 1) % count);
                    ApplyLightingPreset(nextPreset);
                }
                e.Handled = true;
                break;
            case Keys.G:
                _btnGrid.Checked = !_btnGrid.Checked;
                break;
            case Keys.B:
                _btnBounds.Checked = !_btnBounds.Checked;
                break;
            case Keys.O:
                _btnOrtho.Checked = !_btnOrtho.Checked;
                break;
            case Keys.Z:
                _btnZUp.Checked = !_btnZUp.Checked;
                ApplyUpAxis(_btnZUp.Checked);
                break;
            case Keys.F1:
                ShowShortcutsHelp();
                break;
        }
    }

    private void ShowOpenDialog()
    {
        using var ofd = new OpenFileDialog
        {
            Title = "Open 3D Model",
            Filter = ModelLoader.FileDialogFilter
        };
        if (ofd.ShowDialog(this) == DialogResult.OK)
            _ = LoadModelAsync(ofd.FileName);
    }

    private void NavigateSibling(int delta)
    {
        if (_siblingFiles.Length <= 1 || _siblingIndex < 0) return;
        int nextIdx = (_siblingIndex + delta + _siblingFiles.Length) % _siblingFiles.Length;
        _ = LoadModelAsync(_siblingFiles[nextIdx]);
    }

    public async Task LoadModelAsync(string path)
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        string fileName = Path.GetFileName(path);
        _lblFile.Text = $"Loading {fileName}...";
        _lblStats.Text = "";
        _lblDims.Text = "";
        _lblPerf.Text = "";

        try
        {
            var mesh = await Task.Run(() => ModelLoader.Load(path), ct);
            if (ct.IsCancellationRequested || IsDisposed) return;

            _currentMesh = mesh;
            bool isZUp = ModelLoader.DefaultIsZUp(path);
            _btnZUp.Checked = isZUp;

            _camera.FrameBounds(mesh.BoundsMin, mesh.BoundsMax, isZUp);

            if (_glReady)
            {
                _glControl.MakeCurrent();
                _renderer.UploadMesh(mesh, isZUp);
            }

            // Refresh sibling list for quick folder browsing
            _siblingFiles = ModelLoader.GetSiblingModels(mesh.FilePath);
            _siblingIndex = Array.FindIndex(_siblingFiles, f => f.Equals(mesh.FilePath, StringComparison.OrdinalIgnoreCase));
            bool canNav = _siblingFiles.Length > 1;
            _btnPrev.Enabled = canNav;
            _btnNext.Enabled = canNav;

            Text = $"{fileName} — FCAD 3D Viewer";
            string navInfo = canNav ? $" [{_siblingIndex + 1}/{_siblingFiles.Length}]" : "";
            _lblFile.Text = $"{fileName}{navInfo}  •  {mesh.FormatName}";
            _lblStats.Text = $"{mesh.TriangleCount:N0} tris  |  {mesh.VertexCount:N0} verts";
            var sz = mesh.Size;
            _lblDims.Text = $"Size: {sz.X:0.##} × {sz.Y:0.##} × {sz.Z:0.##}";
            _lblPerf.Text = $"{mesh.LoadTimeMs} ms  ({FormatBytes(mesh.FileSizeBytes)})";

            _glControl.Invalidate();
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer load
        }
        catch (Exception ex)
        {
            _lblFile.Text = $"Failed to load {fileName}";
            MessageBox.Show(this, $"Could not load '{fileName}':\n\n{ex.Message}",
                "Load Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.#} KB";
        return $"{bytes / (1024.0 * 1024.0):0.##} MB";
    }

    private void ShowShortcutsHelp()
    {
        using var bold = new Font(Font, FontStyle.Bold);
        using var help = new Form
        {
            Text = "FCAD 3D Viewer — Controls & Shortcuts",
            StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false, ShowIcon = false, MinimizeBox = false,
            Font = Font, BackColor = SystemColors.Window, ForeColor = SystemColors.WindowText
        };
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var rows = new TableLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, Padding = new Padding(16, 4, 16, 14)
        };
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        rows.SuspendLayout();

        void Section(string title)
        {
            var heading = new Label
            {
                Text = title, AutoSize = true, Font = bold, ForeColor = SystemColors.HotTrack,
                Margin = new Padding(4, 12, 4, 6)
            };
            rows.Controls.Add(heading, 0, rows.RowCount++);
            rows.SetColumnSpan(heading, 2);
        }

        void Shortcut(string keys, string action)
        {
            int row = rows.RowCount++;
            rows.Controls.Add(new Label
            {
                Text = keys, Font = bold, AutoSize = true, Margin = new Padding(4, 4, 28, 4)
            }, 0, row);
            rows.Controls.Add(new Label
            {
                Text = action, AutoSize = true, Margin = new Padding(4)
            }, 1, row);
        }

        Section("Mouse");
        Shortcut("Left drag", "Orbit the model");
        Shortcut("Right or middle drag", "Pan the view (also Shift + left drag)");
        Shortcut("Scroll wheel", "Zoom in or out");
        Shortcut("Double-click", "Reset the view");

        Section("Files and navigation");
        Shortcut("Ctrl + O", "Open a file");
        Shortcut("← or Page Up", "Previous model in the folder");
        Shortcut("→ or Page Down", "Next model in the folder");
        Shortcut("R or Home", "Reset the view");
        Shortcut("1 / 2 / 3 / 4", "Front / Back / Right / Left");
        Shortcut("5 / 6 / 7", "Top / Bottom / Isometric");
        Shortcut("F1", "Show these shortcuts");

        Section("Display and lighting");
        Shortcut("W", "Cycle solid, wireframe overlay and wireframe");
        Shortcut("F", "Switch between flat and smooth shading");
        Shortcut("L", "Next lighting preset");
        Shortcut("Shift + L", "Show or hide the lighting panel");
        Shortcut("G", "Show or hide the ground grid");
        Shortcut("B", "Show or hide the bounding box");
        Shortcut("O", "Switch between orthographic and perspective");
        Shortcut("Z", "Switch between Z-up and Y-up");

        rows.ResumeLayout(true);
        scroll.Controls.Add(rows);
        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, AutoSize = true, BackColor = SystemColors.Control,
            FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8)
        };
        var close = new Button
        {
            Text = "Close", AutoSize = true, DialogResult = DialogResult.OK, UseVisualStyleBackColor = true
        };
        footer.Controls.Add(close);
        help.Controls.Add(scroll);
        help.Controls.Add(footer);
        help.AcceptButton = help.CancelButton = close;
        var area = Screen.FromControl(this).WorkingArea;
        var size = rows.GetPreferredSize(Size.Empty);
        help.ClientSize = new Size(
            Math.Min(size.Width + SystemInformation.VerticalScrollBarWidth, area.Width * 9 / 10),
            Math.Min(size.Height + footer.PreferredSize.Height, area.Height * 9 / 10));
        help.ShowDialog(this);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        if (_glReady)
        {
            _glControl.MakeCurrent();
            _renderer.Dispose();
        }
        base.OnFormClosed(e);
    }
}
