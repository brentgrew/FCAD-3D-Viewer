using System.Runtime.InteropServices;

namespace FCAD3DViewer.UI;

public static class DarkTheme
{
    public static readonly Color BgDark = Color.FromArgb(24, 26, 32);
    public static readonly Color BgSurface = Color.FromArgb(32, 35, 43);
    public static readonly Color BgHover = Color.FromArgb(48, 53, 66);
    public static readonly Color BgPressed = Color.FromArgb(62, 69, 86);
    public static readonly Color Accent = Color.FromArgb(66, 150, 250);
    public static readonly Color Border = Color.FromArgb(52, 56, 68);
    public static readonly Color TextPrimary = Color.FromArgb(232, 236, 244);
    public static readonly Color TextMuted = Color.FromArgb(154, 162, 178);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    public static void ApplyDarkTitleBar(Form form)
    {
        try
        {
            int useDark = 1;
            DwmSetWindowAttribute(form.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));
        }
        catch
        {
            // Ignore on older Windows versions
        }
    }

    public sealed class DarkToolStripRenderer : ToolStripProfessionalRenderer
    {
        public DarkToolStripRenderer() : base(new DarkColorTable())
        {
            RoundedEdges = false;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? TextPrimary : TextMuted;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
        {
            if (e.Item is ToolStripButton btn)
            {
                var rect = new Rectangle(1, 2, btn.Width - 2, btn.Height - 4);
                if (btn.Checked)
                {
                    using var b = new SolidBrush(Color.FromArgb(48, 86, 138));
                    using var p = new Pen(Accent);
                    e.Graphics.FillRectangle(b, rect);
                    e.Graphics.DrawRectangle(p, rect.X, rect.Y, rect.Width - 1, rect.Height - 1);
                    return;
                }
                if (btn.Pressed)
                {
                    using var b = new SolidBrush(BgPressed);
                    e.Graphics.FillRectangle(b, rect);
                    return;
                }
                if (btn.Selected)
                {
                    using var b = new SolidBrush(BgHover);
                    e.Graphics.FillRectangle(b, rect);
                    return;
                }
            }
            base.OnRenderButtonBackground(e);
        }

        protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e)
        {
            var rect = new Rectangle(1, 2, e.Item.Width - 2, e.Item.Height - 4);
            if (e.Item.Pressed)
            {
                using var b = new SolidBrush(BgPressed);
                e.Graphics.FillRectangle(b, rect);
                return;
            }
            if (e.Item.Selected)
            {
                using var b = new SolidBrush(BgHover);
                e.Graphics.FillRectangle(b, rect);
                return;
            }
            base.OnRenderDropDownButtonBackground(e);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var p = new Pen(Border);
            e.Graphics.DrawLine(p, 0, e.ToolStrip.Height - 1, e.ToolStrip.Width, e.ToolStrip.Height - 1);
        }
    }

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color ToolStripGradientBegin => BgSurface;
        public override Color ToolStripGradientMiddle => BgSurface;
        public override Color ToolStripGradientEnd => BgSurface;
        public override Color ToolStripBorder => Border;
        public override Color ToolStripDropDownBackground => BgSurface;
        public override Color ImageMarginGradientBegin => BgSurface;
        public override Color ImageMarginGradientMiddle => BgSurface;
        public override Color ImageMarginGradientEnd => BgSurface;
        public override Color MenuBorder => Border;
        public override Color MenuItemBorder => Accent;
        public override Color MenuItemSelected => BgHover;
        public override Color MenuItemSelectedGradientBegin => BgHover;
        public override Color MenuItemSelectedGradientEnd => BgHover;
        public override Color MenuItemPressedGradientBegin => BgPressed;
        public override Color MenuItemPressedGradientEnd => BgPressed;
        public override Color SeparatorDark => Border;
        public override Color SeparatorLight => BgSurface;
        public override Color StatusStripGradientBegin => BgDark;
        public override Color StatusStripGradientEnd => BgDark;
        public override Color CheckBackground => Color.FromArgb(48, 86, 138);
        public override Color CheckSelectedBackground => Accent;
    }

    /// <summary>
    /// Loads the embedded multi-resolution application icon from the executable, falling back to a drawn cube icon.
    /// </summary>
    public static Icon CreateAppIcon()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
            {
                var extracted = Icon.ExtractAssociatedIcon(exe);
                if (extracted is not null)
                    return extracted;
            }
        }
        catch
        {
            // Fall back to programmatic icon below
        }

        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            // Hexagon cube silhouette
            PointF[] top = [new(16, 3), new(28, 9.5f), new(16, 16), new(4, 9.5f)];
            PointF[] left = [new(4, 9.5f), new(16, 16), new(16, 29), new(4, 22.5f)];
            PointF[] right = [new(28, 9.5f), new(16, 16), new(16, 29), new(28, 22.5f)];

            using var bTop = new SolidBrush(Color.FromArgb(105, 185, 255));
            using var bLeft = new SolidBrush(Color.FromArgb(52, 122, 214));
            using var bRight = new SolidBrush(Color.FromArgb(35, 86, 165));
            using var pen = new Pen(Color.FromArgb(220, 240, 255), 1.2f);

            g.FillPolygon(bTop, top);
            g.FillPolygon(bLeft, left);
            g.FillPolygon(bRight, right);
            g.DrawPolygon(pen, top);
            g.DrawPolygon(pen, left);
            g.DrawPolygon(pen, right);
        }

        IntPtr hIcon = bmp.GetHicon();
        return Icon.FromHandle(hIcon);
    }
}
