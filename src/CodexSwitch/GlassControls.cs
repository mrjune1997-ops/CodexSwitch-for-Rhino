using Eto.Drawing;
using Eto.Forms;

namespace CodexSwitch;

/// <summary>
/// Apple Liquid Glass inspired chrome, drawn with Eto primitives.
/// Eto has no backdrop blur, so the frosted look is faked the way it reads
/// best: a colourful aurora backdrop, translucent white gradient cards with
/// a bright rim and specular top edge, and pill glass buttons.
/// </summary>
public static class Glass
{
    public static Color Rgba(int r, int g, int b, float a) => new(r / 255f, g / 255f, b / 255f, a);

    public static readonly Color Ink = Rgba(28, 32, 48, 1f);
    public static readonly Color InkSoft = Rgba(28, 32, 48, 0.62f);
    public static readonly Color Accent = Rgba(10, 122, 255, 1f);

    public static void FillRoundRect(Graphics g, Brush brush, RectangleF rect, float radius)
    {
        using var path = GraphicsPath.GetRoundRect(rect, radius);
        g.FillPath(brush, path);
    }

    public static void StrokeRoundRect(Graphics g, Color color, RectangleF rect, float radius, float width = 1f)
    {
        using var path = GraphicsPath.GetRoundRect(rect, radius);
        using var pen = new Pen(color, width);
        g.DrawPath(pen, path);
    }

    /// <summary>Soft layered shadow + glass fill + rim + specular edge.</summary>
    public static void PaintGlassSurface(Graphics g, RectangleF rect, float radius,
        float fillTopAlpha = 0.58f, float fillBottomAlpha = 0.34f)
    {
        // Shadow: stacked translucent offsets read as blur at small sizes.
        for (var i = 6; i >= 1; i--)
        {
            var shadowRect = new RectangleF(rect.X, rect.Y + i * 1.6f, rect.Width, rect.Height);
            FillRoundRect(g, new SolidBrush(Rgba(40, 50, 90, 0.028f)), shadowRect, radius);
        }
        using (var fill = new LinearGradientBrush(
                   Rgba(255, 255, 255, fillTopAlpha), Rgba(255, 255, 255, fillBottomAlpha),
                   new PointF(rect.X, rect.Y), new PointF(rect.X, rect.Bottom)))
        {
            FillRoundRect(g, fill, rect, radius);
        }
        // Bright rim, stronger at the top like light catching an edge.
        StrokeRoundRect(g, Rgba(255, 255, 255, 0.75f),
            new RectangleF(rect.X + 0.5f, rect.Y + 0.5f, rect.Width - 1, rect.Height - 1), radius);
        using (var specular = new LinearGradientBrush(
                   Rgba(255, 255, 255, 0.55f), Rgba(255, 255, 255, 0f),
                   new PointF(rect.X, rect.Y), new PointF(rect.X, rect.Y + rect.Height * 0.45f)))
        {
            var sheen = new RectangleF(rect.X + 6, rect.Y + 2, rect.Width - 12, rect.Height * 0.42f);
            FillRoundRect(g, specular, sheen, Math.Max(4, radius - 4));
        }
    }
}

/// <summary>Aurora backdrop: diagonal wash plus soft colour blobs.</summary>
public sealed class GlassBackground : Drawable
{
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        var rect = new RectangleF(0, 0, Width, Height);

        using (var wash = new LinearGradientBrush(
                   Glass.Rgba(214, 230, 255, 1f), Glass.Rgba(238, 226, 255, 1f),
                   new PointF(0, 0), new PointF(Width, Height)))
        {
            g.FillRectangle(wash, rect);
        }

        Blob(g, Width * 0.08f, Height * 0.02f, Width * 0.85f, Glass.Rgba(90, 160, 255, 0.55f));
        Blob(g, Width * 0.95f, Height * 0.22f, Width * 0.8f, Glass.Rgba(255, 150, 200, 0.45f));
        Blob(g, Width * 0.25f, Height * 1.02f, Width * 0.9f, Glass.Rgba(120, 230, 205, 0.42f));
        Blob(g, Width * 0.85f, Height * 0.92f, Width * 0.65f, Glass.Rgba(170, 150, 255, 0.45f));
    }

    private static void Blob(Graphics g, float cx, float cy, float diameter, Color color)
    {
        var center = new PointF(cx, cy);
        using var brush = new RadialGradientBrush(
            color, Glass.Rgba(255, 255, 255, 0f),
            center, center, new SizeF(diameter, diameter));
        g.FillEllipse(brush, new RectangleF(cx - diameter / 2, cy - diameter / 2, diameter, diameter));
    }
}

/// <summary>Translucent rounded card that hosts other controls.</summary>
public sealed class GlassCard : Drawable
{
    public float Radius { get; set; } = 22f;

    public GlassCard()
    {
        Padding = new Padding(16);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var rect = new RectangleF(1, 1, Width - 2, Height - 9);
        Glass.PaintGlassSurface(e.Graphics, rect, Radius);
    }
}

/// <summary>Pill glass button with hover/press feedback.</summary>
public sealed class GlassButton : Drawable
{
    public string Text { get; set; } = "";
    public bool Primary { get; set; }
    public bool Destructive { get; set; }
    public event EventHandler? Click;

    private bool _hover;
    private bool _pressed;

    public GlassButton()
    {
        Height = 38;
        Cursor = Cursors.Pointer;
    }

    protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); _hover = false; _pressed = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); _pressed = true; Invalidate(); }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var wasPressed = _pressed;
        _pressed = false;
        Invalidate();
        if (wasPressed && new RectangleF(0, 0, Width, Height).Contains(e.Location))
            Click?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        var rect = new RectangleF(1, 1, Width - 2, Height - 8);
        var radius = rect.Height / 2f;
        var lift = _pressed ? 0.5f : _hover ? 1f : 0f;

        if (Primary)
        {
            for (var i = 5; i >= 1; i--)
            {
                var shadowRect = new RectangleF(rect.X, rect.Y + i * 1.5f + lift, rect.Width, rect.Height);
                Glass.FillRoundRect(g, new SolidBrush(Glass.Rgba(10, 100, 255, 0.05f)), shadowRect, radius);
            }
            var top = _pressed ? Glass.Rgba(0, 100, 230, 0.95f) : Glass.Rgba(40, 145, 255, 0.92f);
            var bottom = _pressed ? Glass.Rgba(0, 82, 205, 0.95f) : Glass.Rgba(0, 110, 245, 0.92f);
            using var fill = new LinearGradientBrush(top, bottom,
                new PointF(rect.X, rect.Y), new PointF(rect.X, rect.Bottom));
            Glass.FillRoundRect(g, fill, rect, radius);
            Glass.StrokeRoundRect(g, Glass.Rgba(255, 255, 255, 0.65f), rect, radius);
            // Specular cap.
            var sheen = new RectangleF(rect.X + 10, rect.Y + 2, rect.Width - 20, rect.Height * 0.45f);
            using var specular = new LinearGradientBrush(
                Glass.Rgba(255, 255, 255, 0.5f), Glass.Rgba(255, 255, 255, 0f),
                new PointF(rect.X, rect.Y), new PointF(rect.X, rect.Y + rect.Height * 0.5f));
            Glass.FillRoundRect(g, specular, sheen, radius - 4);
        }
        else
        {
            Glass.PaintGlassSurface(g, rect, radius,
                _hover ? 0.72f : 0.55f, _hover ? 0.48f : 0.34f);
        }

        var font = Fonts.Sans(13, Primary ? FontStyle.Bold : FontStyle.None);
        var textColor = Primary
            ? Colors.White
            : Destructive ? Glass.Rgba(215, 45, 55, 1f) : Glass.Ink;
        var size = g.MeasureString(font, Text);
        g.DrawText(font, textColor,
            rect.X + (rect.Width - size.Width) / 2f,
            rect.Y + (rect.Height - size.Height) / 2f, Text);
    }
}
