using System.Drawing.Drawing2D;
using FCAD3DViewer.Integration;

namespace FCAD3DViewer.UI;

public sealed class ThumbnailSettingsDialog : Form
{
    private static readonly (string Name, Color Color)[] Presets =
    [
        ("Steel Blue", Color.FromArgb(0x52, 0x85, 0xC7)),
        ("Silver Clay", Color.FromArgb(0xB8, 0xC0, 0xCC)),
        ("Electric Cyan", Color.FromArgb(0x2C, 0xC4, 0xE8)),
        ("Gold Brass", Color.FromArgb(0xD9, 0xA8, 0x4E)),
        ("Emerald", Color.FromArgb(0x38, 0xB2, 0x7A)),
        ("Crimson", Color.FromArgb(0xD9, 0x4A, 0x5A)),
        ("Violet", Color.FromArgb(0x8E, 0x64, 0xE0)),
        ("Sunset Orange", Color.FromArgb(0xE6, 0x7A, 0x35)),
        ("Charcoal", Color.FromArgb(0x56, 0x60, 0x70))
    ];

    private Color _selectedColor;
    private readonly Panel _previewBox;
    private readonly Label _lblHex;
    private readonly CheckBox _enableIcons;
    private readonly CheckBox _chkSubfolders;
    private readonly Label _lblStatus;
    private readonly ProgressBar _progress;
    private readonly Button _btnApplyRefresh;
    private readonly Button _btnGenFolder;
    private readonly string? _initialFolder;
    private CancellationTokenSource? _cts;

    public ThumbnailSettingsDialog(string? initialFolder = null)
    {
        _initialFolder = initialFolder;
        _selectedColor = WindowsFileAssociation.GetThumbnailColor();

        Text = "3D Explorer Thumbnail Icons";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(470, 405);
        BackColor = DarkTheme.BgDark;
        ForeColor = DarkTheme.TextPrimary;
        Font = new Font("Segoe UI", 9.5f);

        var title = new Label
        {
            Text = "Explorer 3D Thumbnail Icons",
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            ForeColor = DarkTheme.TextPrimary,
            Location = new Point(16, 14),
            AutoSize = true
        };

        var desc = new Label
        {
            Text = "Models keep their colors. Choose a color for uncolored files.\n" +
                   "You may need to restart your PC for all icon changes to take effect.",
            ForeColor = DarkTheme.TextMuted,
            Location = new Point(16, 40),
            Size = new Size(438, 38)
        };

        // Live 3D cube preview swatch
        _previewBox = new Panel
        {
            Location = new Point(16, 88),
            Size = new Size(92, 92),
            BackColor = DarkTheme.BgSurface
        };
        _previewBox.Paint += OnPaintPreview;

        _lblHex = new Label
        {
            Location = new Point(16, 184),
            Size = new Size(92, 20),
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = DarkTheme.TextMuted,
            Font = new Font("Consolas", 9f)
        };

        var lblPresets = new Label
        {
            Text = "Icon Color Presets",
            ForeColor = DarkTheme.TextMuted,
            Location = new Point(124, 86),
            AutoSize = true,
            Font = new Font("Segoe UI", 8.5f)
        };

        // 3x3 preset color swatches
        int startX = 124;
        int startY = 108;
        int btnW = 106;
        int btnH = 28;
        int gapX = 6;
        int gapY = 6;

        for (int i = 0; i < Presets.Length; i++)
        {
            var (name, col) = Presets[i];
            int row = i / 3;
            int colIdx = i % 3;
            var btn = new Button
            {
                Text = "  " + name,
                TextAlign = ContentAlignment.MiddleLeft,
                Location = new Point(startX + colIdx * (btnW + gapX), startY + row * (btnH + gapY)),
                Size = new Size(btnW, btnH),
                FlatStyle = FlatStyle.Flat,
                BackColor = DarkTheme.BgSurface,
                ForeColor = DarkTheme.TextPrimary,
                Font = new Font("Segoe UI", 8.5f),
                Cursor = Cursors.Hand,
                Padding = new Padding(14, 0, 0, 0)
            };
            btn.FlatAppearance.BorderColor = DarkTheme.Border;
            btn.FlatAppearance.MouseOverBackColor = DarkTheme.BgHover;
            Color swatchColor = col;
            btn.Paint += (_, e) =>
            {
                using var b = new SolidBrush(swatchColor);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.FillEllipse(b, 6, 8, 11, 11);
            };
            btn.Click += (_, _) => SetSelectedColor(swatchColor);
            Controls.Add(btn);
        }

        var btnCustom = MakeButton("Custom Color...", new Point(124, 212), 130, primary: false);
        btnCustom.Height = 30;
        btnCustom.Click += (_, _) =>
        {
            using var cd = new ColorDialog
            {
                Color = _selectedColor,
                FullOpen = true
            };
            if (cd.ShowDialog(this) == DialogResult.OK)
                SetSelectedColor(cd.Color);
        };

        _enableIcons = new CheckBox
        {
            Text = "Enable Explorer thumbnails",
            Location = new Point(16, 254),
            AutoSize = true,
            Checked = WindowsFileAssociation.ThumbnailsEnabled(),
            ForeColor = DarkTheme.TextPrimary,
            BackColor = DarkTheme.BgDark,
            Font = new Font("Segoe UI", 8.75f)
        };

        _chkSubfolders = new CheckBox
        {
            Text = "Include subfolders when generating folder icons",
            Location = new Point(16, 278),
            AutoSize = true,
            Checked = true,
            ForeColor = DarkTheme.TextMuted,
            BackColor = DarkTheme.BgDark,
            Font = new Font("Segoe UI", 8.75f)
        };

        _lblStatus = new Label
        {
            Location = new Point(16, 306),
            Size = new Size(438, 22),
            ForeColor = Color.FromArgb(120, 215, 145),
            Text = "Ready — pick a color and click Save & Refresh Icons."
        };

        _progress = new ProgressBar
        {
            Location = new Point(16, 330),
            Size = new Size(438, 10),
            Visible = false
        };

        _btnApplyRefresh = MakeButton("Save & Refresh Icons", new Point(16, 352), 212, primary: true);
        _btnApplyRefresh.Click += async (_, _) => await OnApplyAndRefreshAsync();

        _btnGenFolder = MakeButton("Create Icons for Folder...", new Point(242, 352), 212, primary: false);
        _btnGenFolder.Click += async (_, _) => await OnGenerateFolderAsync();

        Controls.AddRange([
            title, desc, _previewBox, _lblHex, lblPresets, btnCustom,
            _enableIcons, _chkSubfolders, _lblStatus, _progress,
            _btnApplyRefresh, _btnGenFolder
        ]);

        UpdateColorDisplay();
        HandleCreated += (_, _) => DarkTheme.ApplyDarkTitleBar(this);
        FormClosing += (_, _) => _cts?.Cancel();
    }

    private void SetSelectedColor(Color c)
    {
        _selectedColor = c;
        UpdateColorDisplay();
    }

    private void UpdateColorDisplay()
    {
        _lblHex.Text = $"#{_selectedColor.R:X2}{_selectedColor.G:X2}{_selectedColor.B:X2}";
        _previewBox.Invalidate();
    }

    private void OnPaintPreview(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(DarkTheme.BgSurface);

        using var borderPen = new Pen(DarkTheme.Border);
        g.DrawRectangle(borderPen, 0, 0, _previewBox.Width - 1, _previewBox.Height - 1);

        // Draw a crisp shaded isometric 3D cube using the selected thumbnail color
        float cx = _previewBox.Width * 0.5f;
        float cy = _previewBox.Height * 0.5f;
        float r = 32f;
        float dx = r * 0.866f;
        float dy = r * 0.5f;

        PointF top = new(cx, cy - r);
        PointF ul = new(cx - dx, cy - dy);
        PointF ur = new(cx + dx, cy - dy);
        PointF mid = new(cx, cy);
        PointF ll = new(cx - dx, cy + dy);
        PointF lr = new(cx + dx, cy + dy);
        PointF bot = new(cx, cy + r);

        Color cTop = ShadeColor(_selectedColor, 1.22f);
        Color cLeft = ShadeColor(_selectedColor, 0.92f);
        Color cRight = ShadeColor(_selectedColor, 0.62f);

        using var bTop = new SolidBrush(cTop);
        using var bLeft = new SolidBrush(cLeft);
        using var bRight = new SolidBrush(cRight);
        using var edgePen = new Pen(Color.FromArgb(70, 255, 255, 255), 1f);

        g.FillPolygon(bTop, [top, ur, mid, ul]);
        g.FillPolygon(bLeft, [ul, mid, bot, ll]);
        g.FillPolygon(bRight, [mid, ur, lr, bot]);
        g.DrawLines(edgePen, [ul, mid, ur]);
        g.DrawLine(edgePen, mid, bot);
    }

    private static Color ShadeColor(Color c, float factor)
    {
        int r = Math.Clamp((int)(c.R * factor), 0, 255);
        int g = Math.Clamp((int)(c.G * factor), 0, 255);
        int b = Math.Clamp((int)(c.B * factor), 0, 255);
        return Color.FromArgb(r, g, b);
    }

    private async Task OnApplyAndRefreshAsync()
    {
        SetBusy(true, "Saving icon color and refreshing Windows Explorer...");
        bool enabled = _enableIcons.Checked;

        try
        {
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            var color = _selectedColor;
            int updated = await Task.Run(() =>
            {
                WindowsFileAssociation.SetThumbnailColor(color);
                WindowsFileAssociation.SetThumbnails(enabled);
                if (!enabled) return 0;
                int count = WindowsFileAssociation.RefreshOpenFolders(token);
                WindowsFileAssociation.QueueCacheRefresh();
                return count;
            });

            _lblStatus.ForeColor = Color.FromArgb(120, 215, 145);
            _lblStatus.Text = enabled
                ? $"Refreshed {updated} icons in open folders. Other cached models refresh in the background."
                : "Color saved. Explorer thumbnails disabled.";
        }
        catch (Exception ex)
        {
            _lblStatus.ForeColor = Color.FromArgb(245, 110, 110);
            _lblStatus.Text = "Refresh failed: " + ex.Message;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task OnGenerateFolderAsync()
    {
        using var fbd = new FolderBrowserDialog
        {
            Description = "Select a folder containing 3D models (.stl, .obj, .3mf, .ply, .glb, .gltf)",
            UseDescriptionForTitle = true,
            InitialDirectory = !string.IsNullOrEmpty(_initialFolder) && Directory.Exists(_initialFolder)
                ? _initialFolder
                : Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
        };

        if (fbd.ShowDialog(this) != DialogResult.OK)
            return;

        string folder = fbd.SelectedPath;
        bool includeSub = _chkSubfolders.Checked;

        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        SetBusy(true, "Generating 3D thumbnails...");
        _progress.Visible = true;
        _progress.Style = ProgressBarStyle.Continuous;
        _progress.Value = 0;

        try
        {
            if (!_enableIcons.Checked) throw new InvalidOperationException("Enable thumbnails first.");
            bool changed = WindowsFileAssociation.GetThumbnailColor().ToArgb() != _selectedColor.ToArgb()
                || !WindowsFileAssociation.ThumbnailsEnabled();
            WindowsFileAssociation.SetThumbnailColor(_selectedColor);
            WindowsFileAssociation.SetThumbnails(true);
            if (changed) WindowsFileAssociation.QueueCacheRefresh();
            int generated = await Task.Run(() =>
                WindowsFileAssociation.GenerateThumbnailsForFolder(
                    folder,
                    includeSub,
                    (done, total, name) =>
                    {
                        if (IsDisposed) return;
                        BeginInvoke(() =>
                        {
                            _progress.Maximum = Math.Max(total, 1);
                            _progress.Value = Math.Min(done, _progress.Maximum);
                            _lblStatus.ForeColor = DarkTheme.TextPrimary;
                            _lblStatus.Text = $"Creating icons ({done}/{total}): {name}";
                        });
                    },
                    ct), ct);

            _lblStatus.ForeColor = Color.FromArgb(120, 215, 145);
            _lblStatus.Text = generated > 0
                ? $"Created {generated} 3D thumbnail icon(s)! Press F5 in Explorer to view."
                : "No supported 3D model files found in that folder.";
        }
        catch (OperationCanceledException)
        {
            _lblStatus.ForeColor = DarkTheme.TextMuted;
            _lblStatus.Text = "Icon generation cancelled.";
        }
        catch (Exception ex)
        {
            _lblStatus.ForeColor = Color.FromArgb(245, 110, 110);
            _lblStatus.Text = "Failed: " + ex.Message;
        }
        finally
        {
            _progress.Visible = false;
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy, string? message = null)
    {
        _btnApplyRefresh.Enabled = !busy;
        _btnGenFolder.Enabled = !busy;
        if (message is not null)
        {
            _lblStatus.ForeColor = DarkTheme.TextPrimary;
            _lblStatus.Text = message;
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
