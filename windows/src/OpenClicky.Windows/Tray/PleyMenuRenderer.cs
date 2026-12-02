// The tray menu in PleyCompanion's graphite and violet (Mission 8, refonte visuelle, 2 December 2026), instead of the
// grey Windows menu OpenClicky kept: the colours of the Pley.* resources (Core/Appearance/PleyDesignTokens.cs), a
// rounded violet selection, a violet check, quiet separators and shortcuts in the secondary text colour. In high
// contrast the menu keeps the system renderer and colours (TrayIcon checks it each time the menu opens).

using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using OpenClicky.Core.Appearance;

namespace OpenClicky.Windows.Tray;

internal sealed class PleyMenuRenderer : ToolStripProfessionalRenderer
{
    internal static readonly Color Surface = Token("Pley.Surface.Raised");
    internal static readonly Color Border = Token("Pley.Border");
    internal static readonly Color Divider = Token("Pley.Divider");
    internal static readonly Color Text = Token("Pley.Text");
    internal static readonly Color Secondary = Token("Pley.Text.Secondary");
    internal static readonly Color Selection = Token("Pley.Selection");
    internal static readonly Color Accent = Token("Pley.Accent");
    internal static readonly Color Success = Token("Pley.Success");

    public PleyMenuRenderer() : base(new PleyMenuColors()) => RoundedEdges = true;

    internal static Color Token(string key)
    {
        var colour = Rgba.Parse(PleyDesignTokens.Value(key));
        return Color.FromArgb(colour.A, colour.R, colour.G, colour.B);
    }

    /// <summary>The menu's font: Segoe UI Variable (Windows 11), Segoe UI otherwise.</summary>
    internal static Font MenuFont(FontStyle style = FontStyle.Regular)
    {
        using var probe = new Font("Segoe UI Variable Text", 9.5f, style);
        return probe.Name == "Segoe UI Variable Text" ? new Font("Segoe UI Variable Text", 9.5f, style) : new Font("Segoe UI", 9.5f, style);
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(Surface);

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        using var brush = new SolidBrush(Surface);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(Border);
        var bounds = new Rectangle(Point.Empty, e.ToolStrip.Size);
        e.Graphics.DrawRectangle(pen, 0, 0, bounds.Width - 1, bounds.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        var bounds = new Rectangle(4, 1, e.Item.Width - 8, e.Item.Height - 2);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(Selection);
        using var path = Rounded(bounds, 5);
        e.Graphics.FillPath(brush, path);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        if (e.Item is ToolStripMenuItem item)
            e.TextColor = !item.Enabled ? Secondary
                : item.ShortcutKeyDisplayString is { Length: > 0 } shortcut && e.Text == shortcut ? Secondary
                : Text;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(Divider);
        var middle = e.Item.Height / 2;
        e.Graphics.DrawLine(pen, 10, middle, e.Item.Width - 10, middle);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var box = e.ImageRectangle;
        var size = Math.Min(box.Width, box.Height);
        var left = box.Left + (box.Width - size) / 2f;
        var top = box.Top + (box.Height - size) / 2f;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(Accent, Math.Max(1.6f, size / 8f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        e.Graphics.DrawLines(pen,
        [
            new PointF(left + size * 0.22f, top + size * 0.52f),
            new PointF(left + size * 0.42f, top + size * 0.72f),
            new PointF(left + size * 0.80f, top + size * 0.30f),
        ]);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = Secondary;
        base.OnRenderArrow(e);
    }

    private static GraphicsPath Rounded(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        var diameter = radius * 2;
        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>The professional renderer's own colours, so that nothing grey or blue is left behind.</summary>
    private sealed class PleyMenuColors : ProfessionalColorTable
    {
        public PleyMenuColors() => UseSystemColors = false;
        public override Color ToolStripDropDownBackground => Surface;
        public override Color ImageMarginGradientBegin => Surface;
        public override Color ImageMarginGradientMiddle => Surface;
        public override Color ImageMarginGradientEnd => Surface;
        public override Color MenuBorder => Border;
        public override Color MenuItemBorder => Selection;
        public override Color MenuItemSelected => Selection;
        public override Color MenuItemSelectedGradientBegin => Selection;
        public override Color MenuItemSelectedGradientEnd => Selection;
        public override Color SeparatorDark => Divider;
        public override Color SeparatorLight => Surface;
        public override Color CheckBackground => Surface;
        public override Color CheckSelectedBackground => Selection;
        public override Color CheckPressedBackground => Selection;
    }
}
