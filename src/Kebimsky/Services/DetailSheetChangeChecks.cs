using System;
using System.Linq;
using Autodesk.Revit.DB;
using Newtonsoft.Json;

namespace Kebimsky.Services;

internal static class DetailSheetChangeChecks
{
    public static bool IsDetailLine(Element element) =>
        element is DetailCurve { CurveElementType: CurveElementType.DetailCurve };

    public static string? Capture(Element element)
    {
        switch (element)
        {
            case DetailCurve detail when IsDetailLine(detail):
                return JsonConvert.SerializeObject(new
                {
                    View = ElementIds.GetValue(detail.OwnerViewId),
                    Curve = CurveSignature(detail.GeometryCurve)
                });
            case FilledRegion region:
                return JsonConvert.SerializeObject(new
                {
                    View = ElementIds.GetValue(region.OwnerViewId),
                    Boundaries = region.GetBoundaries().Select(BoundarySignature).OrderBy(value => value, StringComparer.Ordinal)
                });
            case Viewport viewport:
                return JsonConvert.SerializeObject(new
                {
                    View = ElementIds.GetValue(viewport.ViewId),
                    Sheet = ElementIds.GetValue(viewport.SheetId),
                    Center = Coordinates(viewport.GetBoxCenter()),
                    viewport.Rotation
                });
            default:
                return null;
        }
    }

    public static string PreviewNotice(Element element, Element source, Element target)
    {
        if (element is not FilledRegion || source is not FilledRegionType origin || target is not FilledRegionType destination ||
            origin.IsMasking == destination.IsMasking) return "";

        return destination.IsMasking
            ? "El tipo de destino oculta las líneas y aristas detrás de la región."
            : "El tipo de destino deja visibles las líneas y aristas detrás de la región.";
    }

    private static string BoundarySignature(CurveLoop boundary) => JsonConvert.SerializeObject(
        boundary.Select(curve => CurveSignature(curve, ignoreDirection: true)).OrderBy(value => value, StringComparer.Ordinal));

    private static string CurveSignature(Curve curve, bool ignoreDirection = false)
    {
        if (!curve.IsBound && !curve.IsCyclic)
            throw new InvalidOperationException("No se pudo comprobar la geometría de una curva sin límites.");

        var points = curve.IsBound ? curve.Tessellate() :
            Enumerable.Range(0, 8).Select(index => curve.Evaluate(curve.Period * index / 8, false)).ToList();
        var coordinates = points.Select(Coordinates).ToArray();
        string shape = JsonConvert.SerializeObject(coordinates);
        if (ignoreDirection && curve.IsBound)
        {
            string reversed = JsonConvert.SerializeObject(coordinates.Reverse());
            if (StringComparer.Ordinal.Compare(reversed, shape) < 0) shape = reversed;
        }
        return curve.GetType().Name + " " + shape;
    }

    private static double[] Coordinates(XYZ point) => new[] { Rounded(point.X), Rounded(point.Y), Rounded(point.Z) };

    private static double Rounded(double coordinate)
    {
        double value = Math.Round(coordinate, 7);
        return value == 0 ? 0 : value;
    }
}
