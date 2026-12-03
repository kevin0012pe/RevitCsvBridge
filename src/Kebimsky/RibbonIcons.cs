using System.Globalization;
using System.Windows;
using System.Windows.Media;
// The project imports Autodesk.Revit.DB globally, which also defines Color and Point.
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace Kebimsky;

/// <summary>
///     Vector ribbon icons that share one theme: a rounded tile with a gradient in the panel color,
///     a white object and, where the command acts on that object, a round action badge at the bottom right.
/// </summary>
public static class RibbonIcons
{
    private static readonly (Color Light, Color Dark) Data = (Color.FromRgb(46, 168, 110), Color.FromRgb(19, 112, 70));
    private static readonly (Color Light, Color Dark) Elements = (Color.FromRgb(52, 140, 206), Color.FromRgb(22, 90, 150));
    private static readonly (Color Light, Color Dark) Cleanup = (Color.FromRgb(232, 120, 72), Color.FromRgb(178, 64, 44));
    private static readonly (Color Light, Color Dark) Sheets = (Color.FromRgb(120, 100, 214), Color.FromRgb(74, 56, 160));

    /// <summary>Names of every icon, in ribbon order.</summary>
    public static IReadOnlyList<string> Names { get; } = new[] { "Csv", "Select", "ChangeType", "CleanTags", "Move", "TitleBlock" };

    /// <summary>Returns the icon at 32 × 32 (large) or 16 × 16 (small) device-independent pixels.</summary>
    public static ImageSource Get(string name, bool large = true) => name switch
    {
        "Csv" => Create(Data, Csv, large),
        "Select" => Create(Elements, Select, large),
        "ChangeType" => Create(Elements, ChangeType, large),
        "CleanTags" => Create(Cleanup, CleanTags, large),
        "Move" => Create(Elements, Move, large),
        "TitleBlock" => Create(Sheets, TitleBlock, large),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Icono desconocido.")
    };

    private static ImageSource Create((Color Light, Color Dark) palette, Action<DrawingContext, (Color Light, Color Dark)> glyph, bool large)
    {
        var drawing = new DrawingGroup();
        using (var context = drawing.Open())
        {
            if (!large) context.PushTransform(new ScaleTransform(0.5, 0.5));
            // Transparent frame: keeps the image exactly 32 × 32 whatever the glyph covers.
            context.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 32, 32));
            var tile = new LinearGradientBrush(palette.Light, palette.Dark, new Point(0, 0), new Point(0, 1));
            context.DrawRoundedRectangle(tile, new Pen(new SolidColorBrush(Shade(palette.Dark, 0.82)), 1), new Rect(1.5, 1.5, 29, 29), 7, 7);
            var shine = new LinearGradientBrush(Color.FromArgb(70, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), new Point(0, 0), new Point(0, 1));
            context.DrawRoundedRectangle(shine, null, new Rect(2.5, 2.5, 27, 13), 6, 6);
            glyph(context, palette);
            if (!large) context.Pop();
        }
        drawing.Freeze();
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }

    // Data panel: a CSV sheet with a header row and comma-separated cells, plus import/export arrows.
    private static void Csv(DrawingContext context, (Color Light, Color Dark) palette)
    {
        var ink = new SolidColorBrush(palette.Dark);
        var paper = Geometry.Parse("M 4.5,4.5 L 16,4.5 L 20.5,9 L 20.5,27 L 4.5,27 Z");
        context.DrawGeometry(Brushes.White, null, paper);
        context.DrawGeometry(new SolidColorBrush(Shade(palette.Light, 0.75)), null, Geometry.Parse("M 16,4.5 L 16,9 L 20.5,9 Z"));
        var grid = new Pen(new SolidColorBrush(Color.FromArgb(150, palette.Dark.R, palette.Dark.G, palette.Dark.B)), 1);
        foreach (var y in new[] { 13, 16.5 }) context.DrawLine(grid, new Point(6.5, y), new Point(18.5, y));
        context.DrawLine(grid, new Point(10.5, 10), new Point(10.5, 19));
        context.DrawLine(grid, new Point(14.5, 10), new Point(14.5, 19));
        context.DrawRectangle(ink, null, new Rect(6.5, 7.5, 8, 2.2));
        var label = Text("CSV", 6.4, FontWeights.Black);
        var bounds = label.Bounds;
        context.PushTransform(new TranslateTransform(12.3 - (bounds.Left + bounds.Width / 2), 25.2 - bounds.Bottom));
        context.DrawGeometry(ink, null, label);
        context.Pop();
        Badge(context, palette, "M 21.2,22.6 L 21.2,27.4 M 19.4,25.6 L 21.2,27.4 L 23,25.6 M 26.8,27.4 L 26.8,22.6 M 25,24.4 L 26.8,22.6 L 28.6,24.4");
    }

    // Elements panel: a dashed selection window and a pointer.
    private static void Select(DrawingContext context, (Color Light, Color Dark) palette)
    {
        var dashed = new Pen(Brushes.White, 2) { DashStyle = new DashStyle(new[] { 1.6, 1.2 }, 0), DashCap = PenLineCap.Flat };
        context.DrawRoundedRectangle(null, dashed, new Rect(6, 6, 16, 14), 1.5, 1.5);
        context.DrawRectangle(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), null, new Rect(7.5, 7.5, 13, 11));
        var pointer = Geometry.Parse("M 15,12.5 L 15,27.5 L 18.8,24 L 21.4,29.2 L 24,28 L 21.5,22.8 L 26.6,22.4 Z");
        context.DrawGeometry(Brushes.White, new Pen(new SolidColorBrush(palette.Dark), 1.4) { LineJoin = PenLineJoin.Round }, pointer);
    }

    // Elements panel: a family block whose type is swapped.
    private static void ChangeType(DrawingContext context, (Color Light, Color Dark) palette)
    {
        var top = Geometry.Parse("M 15,5.5 L 24,10 L 15,14.5 L 6,10 Z");
        var left = Geometry.Parse("M 6,10 L 15,14.5 L 15,25 L 6,20.5 Z");
        var right = Geometry.Parse("M 24,10 L 15,14.5 L 15,25 L 24,20.5 Z");
        context.DrawGeometry(Brushes.White, null, top);
        context.DrawGeometry(new SolidColorBrush(Color.FromArgb(215, 255, 255, 255)), null, left);
        context.DrawGeometry(new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), null, right);
        SwapBadge(context, palette);
    }

    // Cleanup panel: a tag with an orphan "?" that gets cleaned.
    private static void CleanTags(DrawingContext context, (Color Light, Color Dark) palette)
    {
        var tag = Geometry.Parse("M 5.5,9 L 5.5,20.5 L 16.5,20.5 L 22.5,14.75 L 16.5,9 Z");
        context.DrawGeometry(Brushes.White, null, tag);
        context.DrawEllipse(new SolidColorBrush(palette.Light), null, new Point(18.2, 14.75), 1.3, 1.3);
        var mark = Text("?", 9.5, FontWeights.Black);
        var bounds = mark.Bounds;
        context.PushTransform(new TranslateTransform(11 - (bounds.Left + bounds.Width / 2), 14.75 - (bounds.Top + bounds.Height / 2)));
        context.DrawGeometry(new SolidColorBrush(palette.Dark), null, mark);
        context.Pop();
        Badge(context, palette, "M 21.4,25 L 23.3,26.9 L 27,23.1");
    }

    // Elements panel: a selected block moved by a fixed distance along the view axes.
    private static void Move(DrawingContext context, (Color Light, Color Dark) palette)
    {
        context.DrawRoundedRectangle(Brushes.White, null, new Rect(11.5, 11.5, 9, 9), 1.5, 1.5);
        var pen = new Pen(Brushes.White, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        context.DrawGeometry(null, pen, Geometry.Parse(
            "M 16,9 L 16,5 M 13.5,7.5 L 16,5 L 18.5,7.5 " +
            "M 16,23 L 16,27 M 13.5,24.5 L 16,27 L 18.5,24.5 " +
            "M 9,16 L 5,16 M 7.5,13.5 L 5,16 L 7.5,18.5 " +
            "M 23,16 L 27,16 M 24.5,13.5 L 27,16 L 24.5,18.5"));
    }

    // Sheets panel: a sheet with its title block on the right, swapped for another one.
    private static void TitleBlock(DrawingContext context, (Color Light, Color Dark) palette)
    {
        var ink = new SolidColorBrush(palette.Dark);
        context.DrawRectangle(Brushes.White, null, new Rect(4.5, 7, 21, 15.5));
        context.DrawRectangle(null, new Pen(ink, 0.9), new Rect(6, 8.5, 18, 12.5));
        context.DrawRectangle(ink, null, new Rect(19.5, 8.5, 4.5, 12.5));
        var line = new Pen(Brushes.White, 0.9);
        foreach (var y in new[] { 11.5, 14, 16.5 }) context.DrawLine(line, new Point(20.4, y), new Point(23.1, y));
        var light = new SolidColorBrush(Color.FromArgb(120, palette.Dark.R, palette.Dark.G, palette.Dark.B));
        context.DrawRectangle(light, null, new Rect(7.5, 10, 6, 4.5));
        context.DrawRectangle(light, null, new Rect(14.5, 10, 3.5, 9.5));
        context.DrawRectangle(light, null, new Rect(7.5, 15.5, 6, 4));
        SwapBadge(context, palette);
    }

    private static void SwapBadge(DrawingContext context, (Color Light, Color Dark) palette) =>
        Badge(context, palette, "M 20.8,23.4 A 3.6,3.6 0 0 1 27.2,23.4 M 27.2,21.3 L 27.2,23.4 L 25.1,23.4 M 27.2,27.6 A 3.6,3.6 0 0 1 20.8,27.6 M 20.8,29.7 L 20.8,27.6 L 22.9,27.6");

    private static void Badge(DrawingContext context, (Color Light, Color Dark) palette, string glyph)
    {
        context.DrawEllipse(new SolidColorBrush(Shade(palette.Dark, 0.9)), new Pen(Brushes.White, 1.6), new Point(24, 25.5), 6.2, 6.2);
        var pen = new Pen(Brushes.White, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        context.DrawGeometry(null, pen, Geometry.Parse(glyph));
    }

    private static Geometry Text(string text, double size, FontWeight weight) =>
        new System.Windows.Media.FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal), size, Brushes.Black, 1.0)
            .BuildGeometry(new Point(0, 0));

    private static Color Shade(Color color, double factor) =>
        Color.FromRgb((byte)(color.R * factor), (byte)(color.G * factor), (byte)(color.B * factor));
}
