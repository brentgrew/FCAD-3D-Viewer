using FCAD3DViewer.Rendering;

namespace FCAD3DViewer.UI;

public sealed class LightingPanel : Panel
{
    private readonly LightingSettings _lighting;
    private readonly ComboBox _cboPreset;
    private readonly TrackBar _trkAzimuth;
    private readonly TrackBar _trkElevation;
    private readonly TrackBar _trkBrightness;
    private readonly TrackBar _trkAmbient;
    private readonly TrackBar _trkSpecular;
    private readonly CheckBox _chkLockCamera;

    private readonly Label _valAzimuth;
    private readonly Label _valElevation;
    private readonly Label _valBrightness;
    private readonly Label _valAmbient;
    private readonly Label _valSpecular;

    private bool _syncing;

    public event Action? LightingChanged;
    public event Action? CloseRequested;

    public LightingPanel(LightingSettings lighting)
    {
        _lighting = lighting;

        Dock = DockStyle.Right;
        Width = 248;
        BackColor = DarkTheme.BgSurface;
        ForeColor = DarkTheme.TextPrimary;
        Font = new Font("Segoe UI", 9f);
        Padding = new Padding(12, 10, 12, 12);
        Visible = false;

        // Subtle left divider border
        Paint += (_, e) =>
        {
            using var p = new Pen(DarkTheme.Border);
            e.Graphics.DrawLine(p, 0, 0, 0, Height);
        };

        int y = 10;

        // Header
        var lblTitle = new Label
        {
            Text = "Lighting",
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            ForeColor = DarkTheme.TextPrimary,
            Location = new Point(12, y),
            AutoSize = true
        };

        var btnClose = new Button
        {
            Text = "✕",
            FlatStyle = FlatStyle.Flat,
            BackColor = DarkTheme.BgSurface,
            ForeColor = DarkTheme.TextMuted,
            Location = new Point(Width - 36, y - 2),
            Size = new Size(24, 24),
            Cursor = Cursors.Hand,
            TabStop = false
        };
        btnClose.FlatAppearance.BorderSize = 0;
        btnClose.FlatAppearance.MouseOverBackColor = DarkTheme.BgHover;
        btnClose.Click += (_, _) => CloseRequested?.Invoke();

        Controls.Add(lblTitle);
        Controls.Add(btnClose);
        y += 32;

        // Preset selector
        Controls.Add(MakeCaption("Preset", 12, y));
        y += 18;

        _cboPreset = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Location = new Point(12, y),
            Width = Width - 24,
            BackColor = DarkTheme.BgDark,
            ForeColor = DarkTheme.TextPrimary,
            FlatStyle = FlatStyle.Flat
        };
        foreach (LightingPreset p in Enum.GetValues<LightingPreset>())
            _cboPreset.Items.Add(LightingSettings.GetPresetDisplayName(p));
        _cboPreset.SelectedIndexChanged += (_, _) =>
        {
            if (_syncing || _cboPreset.SelectedIndex < 0) return;
            _lighting.ApplyPreset((LightingPreset)_cboPreset.SelectedIndex);
            SyncFromSettings();
            LightingChanged?.Invoke();
        };
        Controls.Add(_cboPreset);
        y += 34;

        // Sliders
        (_trkAzimuth, _valAzimuth) = AddSlider("Light Angle", 0, 360, ref y, (v, lbl) =>
        {
            _lighting.AzimuthDegrees = v;
            lbl.Text = $"{v}°";
        });

        (_trkElevation, _valElevation) = AddSlider("Elevation", -60, 90, ref y, (v, lbl) =>
        {
            _lighting.ElevationDegrees = v;
            lbl.Text = $"{v}°";
        });

        (_trkBrightness, _valBrightness) = AddSlider("Brightness", 20, 220, ref y, (v, lbl) =>
        {
            _lighting.Brightness = v / 100f;
            lbl.Text = $"{v}%";
        });

        (_trkAmbient, _valAmbient) = AddSlider("Ambient Fill", 0, 150, ref y, (v, lbl) =>
        {
            _lighting.AmbientStrength = v / 100f;
            lbl.Text = $"{v}%";
        });

        (_trkSpecular, _valSpecular) = AddSlider("Specular", 0, 150, ref y, (v, lbl) =>
        {
            _lighting.Specular = v / 100f;
            lbl.Text = $"{v}%";
        });

        y += 4;
        _chkLockCamera = new CheckBox
        {
            Text = "Lock light to camera",
            Location = new Point(12, y),
            AutoSize = true,
            ForeColor = DarkTheme.TextPrimary,
            BackColor = DarkTheme.BgSurface
        };
        _chkLockCamera.CheckedChanged += (_, _) =>
        {
            if (_syncing) return;
            _lighting.LockToCamera = _chkLockCamera.Checked;
            LightingChanged?.Invoke();
        };
        Controls.Add(_chkLockCamera);
        y += 32;

        var btnReset = new Button
        {
            Text = "Reset Lighting",
            Location = new Point(12, y),
            Size = new Size(Width - 24, 30),
            FlatStyle = FlatStyle.Flat,
            BackColor = DarkTheme.BgDark,
            ForeColor = DarkTheme.TextPrimary,
            Cursor = Cursors.Hand
        };
        btnReset.FlatAppearance.BorderColor = DarkTheme.Border;
        btnReset.FlatAppearance.MouseOverBackColor = DarkTheme.BgHover;
        btnReset.Click += (_, _) =>
        {
            _lighting.ApplyPreset(LightingPreset.Studio);
            SyncFromSettings();
            LightingChanged?.Invoke();
        };
        Controls.Add(btnReset);

        SyncFromSettings();
    }

    public void SyncFromSettings()
    {
        _syncing = true;
        try
        {
            _cboPreset.SelectedIndex = (int)_lighting.Preset;

            int az = Math.Clamp((int)MathF.Round(_lighting.AzimuthDegrees), 0, 360);
            int el = Math.Clamp((int)MathF.Round(_lighting.ElevationDegrees), -60, 90);
            int br = Math.Clamp((int)MathF.Round(_lighting.Brightness * 100f), 20, 220);
            int am = Math.Clamp((int)MathF.Round(_lighting.AmbientStrength * 100f), 0, 150);
            int sp = Math.Clamp((int)MathF.Round(_lighting.Specular * 100f), 0, 150);

            _trkAzimuth.Value = az;
            _valAzimuth.Text = $"{az}°";

            _trkElevation.Value = el;
            _valElevation.Text = $"{el}°";

            _trkBrightness.Value = br;
            _valBrightness.Text = $"{br}%";

            _trkAmbient.Value = am;
            _valAmbient.Text = $"{am}%";

            _trkSpecular.Value = sp;
            _valSpecular.Text = $"{sp}%";

            _chkLockCamera.Checked = _lighting.LockToCamera;
        }
        finally
        {
            _syncing = false;
        }
    }

    private (TrackBar Track, Label ValueLabel) AddSlider(
        string title, int min, int max, ref int y, Action<int, Label> onValue)
    {
        Controls.Add(MakeCaption(title, 12, y));

        var valLabel = new Label
        {
            Text = "",
            ForeColor = DarkTheme.Accent,
            Location = new Point(Width - 62, y),
            Size = new Size(50, 16),
            TextAlign = ContentAlignment.MiddleRight,
            Font = new Font("Consolas", 8.5f)
        };
        Controls.Add(valLabel);
        y += 16;

        var trk = new TrackBar
        {
            Minimum = min,
            Maximum = max,
            TickStyle = TickStyle.None,
            AutoSize = false,
            Location = new Point(8, y),
            Size = new Size(Width - 16, 26),
            BackColor = DarkTheme.BgSurface
        };
        trk.ValueChanged += (_, _) =>
        {
            if (_syncing) return;
            onValue(trk.Value, valLabel);
            LightingChanged?.Invoke();
        };
        Controls.Add(trk);
        y += 30;

        return (trk, valLabel);
    }

    private static Label MakeCaption(string text, int x, int y) => new()
    {
        Text = text,
        ForeColor = DarkTheme.TextMuted,
        Location = new Point(x, y),
        AutoSize = true,
        Font = new Font("Segoe UI", 8.5f)
    };
}
