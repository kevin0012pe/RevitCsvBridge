using System.Globalization;
using Autodesk.Revit.DB;
using Newtonsoft.Json;

namespace Kebimsky.Services;

internal static class DimensionTextChangeChecks
{
    public static string? Capture(Element element) => element switch
    {
        SpotDimension spot => JsonConvert.SerializeObject(CaptureSpot(spot)),
        Dimension dimension => JsonConvert.SerializeObject(CaptureDimension(dimension)),
        TextNote note => JsonConvert.SerializeObject(CaptureText(note)),
        _ => null
    };

    public static string PreviewNotice(Element element, Element source, Element target)
    {
        if (element is not SpotDimension || source is not SpotDimensionType spotType ||
            spotType.StyleType != DimensionStyleType.SpotElevation)
            return "";

        var from = source.get_Parameter(BuiltInParameter.SPOT_ELEV_BASE);
        var to = target.get_Parameter(BuiltInParameter.SPOT_ELEV_BASE);
        string? previous = ParameterValue(from);
        string? next = ParameterValue(to);
        if (previous == null || next == null || previous == next)
            return "";

        string? previousLabel = from?.AsValueString();
        string? nextLabel = to?.AsValueString();
        return !string.IsNullOrWhiteSpace(previousLabel) && !string.IsNullOrWhiteSpace(nextLabel)
            ? $"La base de elevación cambia de «{previousLabel}» a «{nextLabel}». El valor mostrado puede variar."
            : "La base de elevación cambia. El valor mostrado puede variar.";
    }

    private static object CaptureDimension(Dimension dimension)
    {
        var segments = dimension.Segments?.Cast<DimensionSegment>().ToArray() ?? Array.Empty<DimensionSegment>();
        return new
        {
            View = ElementIds.GetValue(dimension.OwnerViewId),
            References = References(dimension),
            Curve = CurvePoints(dimension.Curve),
            Origin = segments.Length == 0 ? Coordinates(dimension.Origin) : null,
            Locked = segments.Length == 0 && dimension.IsLocked,
            Equal = segments.Length > 1 && dimension.DimensionShape == DimensionShape.Linear && dimension.AreSegmentsEqual,
            Label = segments.Length == 0
                ? Label(dimension.ValueOverride, dimension.Above, dimension.Below, dimension.Prefix, dimension.Suffix)
                : null,
            Segments = segments.Select(segment => new
            {
                Origin = Coordinates(segment.Origin),
                Locked = segment.IsLocked,
                Label = Label(segment.ValueOverride, segment.Above, segment.Below, segment.Prefix, segment.Suffix)
            }).ToArray()
        };
    }

    private static object CaptureSpot(SpotDimension spot)
    {
        var segments = spot.Segments?.Cast<DimensionSegment>().ToArray() ?? Array.Empty<DimensionSegment>();
        return new
        {
            View = ElementIds.GetValue(spot.OwnerViewId),
            References = References(spot),
            Origin = segments.Length == 0 ? Coordinates(spot.Origin) : null,
            SegmentOrigins = segments.Select(segment => Coordinates(segment.Origin)).ToArray(),
            spot.HasLeader,
            HasShoulder = spot.HasLeader && spot.SpotDimensionType.StyleType == DimensionStyleType.SpotElevation && spot.LeaderHasShoulder,
            Display = ParameterValue(spot.get_Parameter(BuiltInParameter.SPOT_ELEV_DISPLAY_ELEVATIONS)),
            UpperPrefix = ParameterValue(spot.get_Parameter(BuiltInParameter.SPOT_ELEV_SINGLE_OR_UPPER_PREFIX)),
            UpperSuffix = ParameterValue(spot.get_Parameter(BuiltInParameter.SPOT_ELEV_SINGLE_OR_UPPER_SUFFIX)),
            LowerPrefix = ParameterValue(spot.get_Parameter(BuiltInParameter.SPOT_ELEV_LOWER_PREFIX)),
            LowerSuffix = ParameterValue(spot.get_Parameter(BuiltInParameter.SPOT_ELEV_LOWER_SUFFIX))
        };
    }

    private static object CaptureText(TextNote note) => new
    {
        View = ElementIds.GetValue(note.OwnerViewId),
        note.Text,
        Anchor = Coordinates(note.Coord),
        Direction = Coordinates(note.BaseDirection),
        note.HorizontalAlignment,
        note.VerticalAlignment,
        note.IsTextWrappingActive,
        note.LeaderLeftAttachment,
        note.LeaderRightAttachment,
        // The text-side attachment is driven by the style and the layout. The arrow end should stay put.
        LeaderEnds = note.GetLeaders().Select(leader => Coordinates(leader.End)!)
            .OrderBy(point => point[0]).ThenBy(point => point[1]).ThenBy(point => point[2]).ToArray()
    };

    private static string[] References(Dimension dimension)
    {
        var references = dimension.References;
        if (references == null || references.Size == 0)
            throw new InvalidOperationException("Revit no permite comprobar las referencias de esta cota.");
        return references.Cast<Reference>().Select(reference => reference.ConvertToStableRepresentation(dimension.Document)).ToArray();
    }

    private static string[] Label(string? value, string? above, string? below, string? prefix, string? suffix) =>
        new[] { value ?? "", above ?? "", below ?? "", prefix ?? "", suffix ?? "" };

    private static string? ParameterValue(Parameter? parameter)
    {
        if (parameter == null || !parameter.HasValue) return null;
        return parameter.StorageType switch
        {
            StorageType.String => parameter.AsString() ?? "",
            StorageType.Integer => parameter.AsInteger().ToString(CultureInfo.InvariantCulture),
            StorageType.ElementId => ElementIds.GetValue(parameter.AsElementId()).ToString(CultureInfo.InvariantCulture),
            _ => parameter.AsValueString()
        };
    }

    private static double[]?[]? CurvePoints(Curve? curve)
    {
        if (curve == null) return null;
        if (curve.IsBound)
            return new[] { Coordinates(curve.GetEndPoint(0)), Coordinates(curve.Evaluate(0.5, true)), Coordinates(curve.GetEndPoint(1)) };
        if (curve is Line line)
            return new[] { Coordinates(line.Origin), Coordinates(line.Direction) };
        if (curve is Arc arc)
            return new[] { Coordinates(arc.Center), Coordinates(arc.Normal), new[] { Round(arc.Radius) } };
        return null;
    }

    private static double[]? Coordinates(XYZ? point) =>
        point == null ? null : new[] { Round(point.X), Round(point.Y), Round(point.Z) };

    private static double Round(double value) => Math.Round(value, 7);
}
