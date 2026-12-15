using System.Drawing.Drawing2D;

namespace Framelet;

internal static class BrandTheme
{
    public const string Name = "一框 Framelet";
    public const string ShortName = "一框";
    public const string Wordmark = "FRAMELET";
    internal static bool Dark { get; private set; }
    internal static void Configure(string? mode)
    {
        Dark = mode == "dark" || mode == "system" &&
            Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0;
    }

    private static Color Tone(int light, int dark) => Color.FromArgb(unchecked((int)0xff000000) | (Dark ? dark : light));
    public static Color Background => Tone(0xf6f8fc, 0x111827);
    public static Color Surface => Tone(0xffffff, 0x1d293e);
    public static Color Ink => Tone(0x111827, 0xf6f8fc);
    public static Color Accent => Tone(0x2859e8, 0x4273ff);
    public static Color AccentText => Tone(0x2859e8, 0xa6c4ff);
    public static Color AccentPale => Tone(0xe5edff, 0x233c6a);
    public static Color Muted => Tone(0x52647e, 0xb6c5de);
    public static Color Border => Tone(0xd5dfef, 0x394962);
    public static Color Canvas => Tone(0xe8edf5, 0x0d1424);
    public static Color Coral => Tone(0xe33c4b, 0xff7481);
    public static readonly Color Blue = Color.FromArgb(53, 107, 255);
    public static readonly Color Mint = Color.FromArgb(38, 198, 160);

    public static void Apply(Form form)
    {
        form.BackColor = Background;
        form.ForeColor = Ink;
        form.Font = new Font("Microsoft YaHei UI", 9F);
        form.Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application;
    }

    public static void StyleButton(Button button, bool primary = false)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = primary ? 0 : 1;
        button.FlatAppearance.BorderColor = Border;
        button.BackColor = primary ? Accent : Surface;
        button.ForeColor = primary ? Color.White : Ink;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(26, 71, 211) : AccentPale;
        button.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(21, 61, 168) : Border;
        button.Cursor = Cursors.Hand;
        button.UseVisualStyleBackColor = false;
        button.Padding = new Padding(6, 0, 6, 0);
    }

    public static Bitmap CreateMark(int size)
    {
        var bitmap = new Bitmap(size, size);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.ScaleTransform(size / 32F, size / 32F);
        using var background = new SolidBrush(Blue);
        using var shape = Rounded(new Rectangle(1, 1, 30, 30), 7);
        g.FillPath(background, shape);
        using var pen = new Pen(Color.White, size <= 24 ? 3.4F : 3F)
        { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(pen, [new PointF(18, 8), new PointF(8, 8), new PointF(8, 18)]);
        g.DrawLines(pen, [new PointF(14, 24), new PointF(24, 24), new PointF(24, 14)]);
        pen.Color = Color.FromArgb(139, 255, 221);
        g.DrawLine(pen, 13, 16, 19, 16);
        return bitmap;
    }

    internal static GraphicsPath Rounded(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        int d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90); path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure(); return path;
    }

    public static ToolStripRenderer CreateToolStripRenderer() => new FrameletRenderer();

    private sealed class FrameletRenderer : ToolStripProfessionalRenderer
    {
        public FrameletRenderer() : base(new FrameletColors()) { RoundedEdges = false; }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            if (e.Item is ToolStripDropDownButton button && button.ForeColor == AccentText && e.Direction == ArrowDirection.Down)
            {
                float scale = button.Height / 34f;
                float x = button.Width - 11 * scale, y = button.Height / 2f;
                var state = e.Graphics.Save();
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var pen = new Pen(AccentText, 1.6f * scale) { LineJoin = LineJoin.Round };
                e.Graphics.DrawLines(pen, new PointF[] { new(x - 4 * scale, y - 2 * scale), new(x, y + 2 * scale),
                    new(x + 4 * scale, y - 2 * scale) });
                e.Graphics.Restore(state);
                return;
            }
            e.ArrowColor = Ink;
            base.OnRenderArrow(e);
        }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (e.ToolStrip is ToolStripDropDown) base.OnRenderToolStripBorder(e);
        }
        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e) => PaintButton(e);
        protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e) => PaintButton(e);
        private static void PaintButton(ToolStripItemRenderEventArgs e)
        {
            var color = e.Item.BackColor == Accent ? Accent : e.Item.Selected || (e.Item is ToolStripButton b && b.Checked) ? AccentPale : e.Item.BackColor;
            if (e.Item.Pressed) color = e.Item.BackColor == Accent ? Color.FromArgb(21, 61, 168) : Border;
            if (color == Color.Transparent || color.A == 0) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = Rounded(new Rectangle(1, 2, Math.Max(4, e.Item.Width - 3), Math.Max(4, e.Item.Height - 5)), 7);
            using var fill = new SolidBrush(color); e.Graphics.FillPath(fill, path);
            if (e.Item.Selected && e.Item.BackColor == AccentPale)
            {
                using var border = new Pen(AccentText);
                e.Graphics.DrawPath(border, path);
            }
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled ? Muted : e.Item.ForeColor == Color.White || e.Item.ForeColor == AccentText
                ? e.Item.ForeColor : Ink;
            base.OnRenderItemText(e);
        }
    }

    private sealed class FrameletColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Surface;
        public override Color ImageMarginGradientBegin => Surface;
        public override Color ImageMarginGradientMiddle => Surface;
        public override Color ImageMarginGradientEnd => Surface;
        public override Color MenuItemSelected => AccentPale;
        public override Color MenuItemSelectedGradientBegin => AccentPale;
        public override Color MenuItemSelectedGradientEnd => AccentPale;
        public override Color MenuItemBorder => AccentPale;
        public override Color MenuBorder => Border;
        public override Color SeparatorDark => Border;
        public override Color SeparatorLight => Surface;
        public override Color ToolStripGradientBegin => Background;
        public override Color ToolStripGradientMiddle => Background;
        public override Color ToolStripGradientEnd => Background;
    }
}
