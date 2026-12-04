using System.Windows;
using System.Windows.Media;
// The project imports Autodesk.Revit.DB globally, which also defines Color and Point.
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace Kebimsky;

/// <summary>
///     Vector ribbon icons that share one theme, «plano técnico»: navy line drawings on a transparent
///     background with a single amber accent. Tools still in beta are drawn muted, towards gray.
///     Each icon has a light and a dark ribbon variant.
/// </summary>
public static class RibbonIcons
{
    private sealed class Palette
    {
        public Palette(Color ink, Color soft, Color accent, Color paper, Color alert)
        {
            Ink = Brush(ink); Soft = Brush(soft); Accent = Brush(accent); Paper = Brush(paper); Alert = Brush(alert);
        }

        public Brush Ink { get; }
        public Brush Soft { get; }
        public Brush Accent { get; }
        public Brush Paper { get; }
        public Brush Alert { get; }

        private static Brush Brush(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
    }

    private static readonly Color LightInk = Color.FromRgb(0x1F, 0x3A, 0x5F), LightSoft = Color.FromRgb(0x93, 0xA3, 0xB8),
        LightAccent = Color.FromRgb(0xF2, 0xA3, 0x3A), LightPaper = Colors.White, LightAlert = Color.FromRgb(0xD6, 0x45, 0x45),
        LightGray = Color.FromRgb(0xA6, 0xAD, 0xB7);
    private static readonly Color DarkInk = Color.FromRgb(0xDC, 0xE6, 0xF2), DarkSoft = Color.FromRgb(0x7D, 0x88, 0x96),
        DarkAccent = Color.FromRgb(0xF7, 0xB9, 0x55), DarkPaper = Color.FromRgb(0x2B, 0x31, 0x3A), DarkAlert = Color.FromRgb(0xF0, 0x70, 0x70),
        DarkGray = Color.FromRgb(0x8A, 0x93, 0x9E);

    /// <summary>Names of every icon, in ribbon order.</summary>
    public static IReadOnlyList<string> Names { get; } = new[] { "Csv", "Select", "ChangeType", "CleanTags", "Move", "TitleBlock" };

    /// <summary>Tools still in beta; their icons are drawn muted.</summary>
    public static IReadOnlyList<string> BetaNames { get; } = new[] { "Csv", "Move", "TitleBlock" };

    /// <summary>Returns the icon at 32 × 32 (large) or 16 × 16 (small) device-independent pixels, for a light or dark ribbon.</summary>
    public static ImageSource Get(string name, bool large = true, bool dark = false)
    {
        Action<DrawingContext, Palette, bool> glyph = name switch
        {
            "Csv" => Csv,
            "Select" => Select,
            "ChangeType" => ChangeType,
            "CleanTags" => CleanTags,
            "Move" => Move,
            "TitleBlock" => TitleBlock,
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Icono desconocido.")
        };
        var drawing = new DrawingGroup();
        using (var context = drawing.Open())
        {
            if (!large) context.PushTransform(new ScaleTransform(0.5, 0.5));
            // Transparent frame: keeps the image exactly 32 × 32 whatever the glyph covers.
            context.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 32, 32));
            glyph(context, CreatePalette(dark, BetaNames.Contains(name)), large);
            if (!large) context.Pop();
        }
        drawing.Freeze();
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }

    private static Palette CreatePalette(bool dark, bool beta)
    {
        Color ink = dark ? DarkInk : LightInk, soft = dark ? DarkSoft : LightSoft, accent = dark ? DarkAccent : LightAccent,
            paper = dark ? DarkPaper : LightPaper, alert = dark ? DarkAlert : LightAlert, gray = dark ? DarkGray : LightGray;
        if (!beta) return new Palette(ink, soft, accent, paper, alert);
        // Beta: every color moves most of the way to a neutral gray, keeping only a hint of its hue.
        return new Palette(Mix(ink, gray, 0.72), Mix(soft, gray, 0.5), Mix(accent, gray, 0.62), paper, Mix(alert, gray, 0.62));
    }

    // Data panel: a table with an accent header row, plus export (down) and import (up) arrows.
    private static void Csv(DrawingContext context, Palette palette, bool large)
    {
        context.DrawRoundedRectangle(palette.Paper, null, new Rect(4, 4, 24, 17), 2, 2);
        context.DrawGeometry(palette.Accent, null, Geometry.Parse("M 5,5 L 27,5 L 27,10 L 5,10 Z"));
        context.DrawGeometry(null, Line(palette.Ink, 1.5), Geometry.Parse(large
            ? "M 4,10 L 28,10 M 4,15.5 L 28,15.5 M 12,10 L 12,21 M 20,10 L 20,21"
            : "M 4,10 L 28,10 M 16,10 L 16,21"));
        context.DrawRoundedRectangle(null, Line(palette.Ink, 2), new Rect(4, 4, 24, 17), 2, 2);
        context.DrawGeometry(null, Line(palette.Accent, 2), Geometry.Parse(
            "M 10,24 L 10,29 M 7.5,26.5 L 10,29 L 12.5,26.5 M 22,29 L 22,24 M 19.5,26.5 L 22,24 L 24.5,26.5"));
    }

    // Elements panel: a dashed selection window and an accent pointer.
    private static void Select(DrawingContext context, Palette palette, bool large)
    {
        var dashed = Line(palette.Ink, 2);
        dashed.DashStyle = new DashStyle(new[] { 1.5, 1.5 }, 0);
        dashed.DashCap = PenLineCap.Flat;
        context.DrawRoundedRectangle(null, dashed, new Rect(4, 4, 19, 16), 1.5, 1.5);
        context.DrawGeometry(palette.Accent, Line(palette.Paper, 1.5),
            Geometry.Parse("M 15,12 L 15,28 L 19,24.4 L 21.6,30 L 24.4,28.7 L 21.8,23.2 L 27.2,22.8 Z"));
    }

    // Elements panel: one type (square) swapped for another (accent circle).
    private static void ChangeType(DrawingContext context, Palette palette, bool large)
    {
        context.DrawRoundedRectangle(palette.Paper, Line(palette.Ink, 2), new Rect(4, 4, 12, 12), 1.5, 1.5);
        context.DrawEllipse(palette.Accent, null, new Point(22, 22), 6, 6);
        context.DrawGeometry(null, Line(palette.Accent, 2), Geometry.Parse("M 20,5 C 24,5 27,8 27,12 M 24.5,9.5 L 27,12 L 29.5,9.5"));
        context.DrawGeometry(null, Line(palette.Ink, 2), Geometry.Parse("M 12,27 C 8,27 5,24 5,20 M 2.5,22.5 L 5,20 L 7.5,22.5"));
    }

    // Elements panel: a tag showing «?» and the cross that removes it.
    private static void CleanTags(DrawingContext context, Palette palette, bool large)
    {
        context.DrawGeometry(palette.Paper, Line(palette.Ink, 2), Geometry.Parse("M 3,6 L 17,6 L 25,14 L 17,22 L 3,22 Z"));
        context.DrawGeometry(null, Line(palette.Ink, large ? 1.8 : 2.2),
            Geometry.Parse("M 9,11.5 C 9,9.9 10.2,9 11.6,9 C 13,9 14.2,9.9 14.2,11.3 C 14.2,13 11.8,13.2 11.8,15.2"));
        context.DrawEllipse(palette.Ink, null, new Point(11.8, 18.3), large ? 1.1 : 1.4, large ? 1.1 : 1.4);
        context.DrawGeometry(null, Line(palette.Alert, 2.6), Geometry.Parse("M 21,21 L 29,29 M 29,21 L 21,29"));
    }

    // Elements panel: the original position (dashed), the element moved (accent) and the direction.
    private static void Move(DrawingContext context, Palette palette, bool large)
    {
        var dashed = Line(palette.Soft, 2);
        dashed.DashStyle = new DashStyle(new[] { 1.5, 1.5 }, 0);
        dashed.DashCap = PenLineCap.Flat;
        context.DrawRoundedRectangle(null, dashed, new Rect(15, 3, 13, 13), 1.5, 1.5);
        context.DrawRoundedRectangle(palette.Accent, Line(palette.Paper, 1.5), new Rect(4, 15, 13, 13), 1.5, 1.5);
        context.DrawGeometry(null, Line(palette.Ink, 2), Geometry.Parse("M 28,21 L 22,27 M 22,22.5 L 22,27 L 26.5,27"));
    }

    // Sheets panel: a sheet with its title block highlighted.
    private static void TitleBlock(DrawingContext context, Palette palette, bool large)
    {
        context.DrawRoundedRectangle(palette.Paper, Line(palette.Ink, 2), new Rect(3, 6, 26, 20), 1.5, 1.5);
        context.DrawGeometry(null, Line(palette.Soft, 1.8), Geometry.Parse(large ? "M 7,11 L 15,11 M 7,15 L 12,15" : "M 7,11.5 L 14,11.5"));
        context.DrawRectangle(palette.Accent, null, new Rect(16, 17, 10.5, 6.5));
        if (large) context.DrawGeometry(null, Line(palette.Paper, 1.2), Geometry.Parse("M 18,19.3 L 24.5,19.3 M 18,21.6 L 22,21.6"));
    }

    private static Pen Line(Brush brush, double thickness) =>
        new(brush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };

    private static Color Mix(Color color, Color target, double amount) => Color.FromRgb(
        (byte)Math.Round(color.R + (target.R - color.R) * amount),
        (byte)Math.Round(color.G + (target.G - color.G) * amount),
        (byte)Math.Round(color.B + (target.B - color.B) * amount));
}
