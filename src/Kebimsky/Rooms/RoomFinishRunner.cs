using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Kebimsky.Services;
using RevitCsvBridge.Core;

namespace Kebimsky.Rooms;

public sealed class RoomFinishRunResult
{
    public string Summary { get; set; } = "";
    public string? Error { get; set; }
    public string? ReportError { get; set; }
    public string ReportPath { get; set; } = "";
    public string? LevelName { get; set; }
    public int Created { get; set; }
    public int Skipped { get; set; }
    public int Errors { get; set; }
    public bool Completed { get; set; }
    public List<RoomFinishReportRow> Rows { get; set; } = new();
}

internal enum RoomFinishKind
{
    Floor,
    Ceiling
}

/// <summary>
/// Recorre los rooms del nivel de la planta activa y crea pisos o falso cielo raso.
/// Una transacción, sin guardar el documento y sin modificar elementos que ya existían.
/// </summary>
internal static class RoomFinishRunner
{
    internal static RoomFinishRunResult Run(Document document, string csvPath, string reportPath, RoomFinishKind kind)
    {
        if (document == null) throw new ArgumentNullException(nameof(document));
        if (string.IsNullOrWhiteSpace(csvPath)) throw new ArgumentException("Falta la ruta del CSV.", nameof(csvPath));
        if (string.IsNullOrWhiteSpace(reportPath)) throw new ArgumentException("Falta la ruta del reporte.", nameof(reportPath));

        var result = new RoomFinishRunResult { ReportPath = reportPath };
        string title = kind == RoomFinishKind.Floor ? "Pisos desde rooms" : "Falso cielo raso desde rooms";
        if (document.IsFamilyDocument || document.IsLinked || document.IsReadOnly || document.IsModifiable)
            return Finish(result, title, "El proyecto debe ser editable y no tener otra transacción abierta.");

        if (document.ActiveView is not ViewPlan view || view.IsTemplate || view.ViewType != ViewType.FloorPlan)
            return Finish(result, title, "La vista activa debe ser una planta del modelo. Abra la planta del nivel cuyos rooms quiere procesar.");
        Level? level = view.GenLevel;
        if (level == null)
            return Finish(result, title, "La planta activa no tiene un nivel asociado.");
        result.LevelName = level.Name;
        RoomFinishCsvTable table;
        try
        {
            table = RoomFinishCsv.Parse(RoomFinishCsv.ReadUtf8(csvPath));
        }
        catch (Exception ex)
        {
            return Finish(result, title, "No se pudo leer el CSV: " + ex.Message);
        }

        if (kind == RoomFinishKind.Floor && !table.HasFloorTypeColumn)
            return Finish(result, title, "El CSV debe incluir la columna tipo_piso. Puede traer columnas de cielo raso: este comando las ignora.");
        if (kind == RoomFinishKind.Ceiling && (!table.HasCeilingTypeColumn || !table.HasHeightColumn))
            return Finish(result, title, "El CSV debe incluir las columnas tipo_cielo y altura_m. Puede traer tipo_piso: este comando la ignora.");

        var options = BoundaryOptions(document, kind);
        List<Room> rooms;
        try
        {
            rooms = CollectRooms(document, view, level);
        }
        catch (Exception ex)
        {
            return Finish(result, title, "No se pudieron leer los rooms del nivel: " + ex.Message);
        }

        Dictionary<string, ElementId> types;
        HashSet<string> ambiguous;
        try
        {
            LoadTypes(document, kind, out types, out ambiguous);
        }
        catch (Exception ex)
        {
            return Finish(result, title, "No se pudieron leer los tipos del modelo: " + ex.Message);
        }

        var hosts = HostsOnLevel(document, level.Id, kind);
        var rows = new List<RoomFinishReportRow>();
        var pending = new List<PendingRoom>();
        foreach (Room room in rooms)
        {
            var row = new RoomFinishReportRow
            {
                RoomNumber = room.Number ?? "",
                RoomName = RoomName(room),
                RoomAreaSquareMeters = RoomArea(room),
                Action = RoomFinishActions.Skipped,
                Reason = "",
                HostId = "",
                HostAreaSquareMeters = "",
                HeightMeters = ""
            };
            rows.Add(row);
            if (kind == RoomFinishKind.Ceiling && table.TryGetCeiling(row.RoomNumber, out _, out double parsedHeight))
                row.HeightMeters = FormatMeters(parsedHeight);

            string? placement;
            try
            {
                placement = PlacementSkip(room, options);
            }
            catch (Exception ex)
            {
                Mark(row, RoomFinishActions.Error, ex.Message);
                continue;
            }
            if (placement != null)
            {
                Mark(row, RoomFinishActions.Skipped, placement);
                continue;
            }

            if (!TryAssignment(table, kind, row.RoomNumber, types, ambiguous, out ElementId typeId, out double height, out string? problem, out bool isError))
            {
                Mark(row, isError ? RoomFinishActions.Error : RoomFinishActions.Skipped, problem ?? "sin fila en el CSV");
                continue;
            }

            Element? existing = CoveringHost(room, hosts);
            if (existing != null)
            {
                row.HostId = IdText(existing.Id);
                Mark(row, RoomFinishActions.Skipped, kind == RoomFinishKind.Floor
                    ? "el room ya tiene un piso"
                    : "el room ya tiene un falso cielo raso");
                continue;
            }

            pending.Add(new PendingRoom(room, row, typeId, height));
        }

        result.Rows = rows;
        if (pending.Count == 0) result.Completed = true;
        else CreatePending(document, kind, options, level, hosts, pending, rows, result);

        try
        {
            RoomFinishCsv.SaveReport(reportPath, rows, kind == RoomFinishKind.Floor ? RoomFinishReportKind.Floor : RoomFinishReportKind.Ceiling);
        }
        catch (Exception ex)
        {
            result.ReportError = ex.Message;
        }

        Count(result);
        result.Summary = Summary(result, title, level.Name, table);
        return result;
    }

    private static void CreatePending(
        Document document,
        RoomFinishKind kind,
        SpatialElementBoundaryOptions options,
        Level level,
        List<HostProbe> hosts,
        List<PendingRoom> pending,
        List<RoomFinishReportRow> rows,
        RoomFinishRunResult result)
    {
        string transactionName = kind == RoomFinishKind.Floor
            ? RoomFloorCreator.TransactionName
            : RoomCeilingCreator.TransactionName;
        using var transaction = new Transaction(document, transactionName);
        var gate = new FailureGate();
        try
        {
            if (transaction.Start() != TransactionStatus.Started)
                throw new InvalidOperationException("No se pudo iniciar la transacción.");
            var handling = transaction.GetFailureHandlingOptions();
            handling.SetFailuresPreprocessor(gate);
            handling.SetClearAfterRollback(true);
            handling.SetForcedModalHandling(true);
            transaction.SetFailureHandlingOptions(handling);

            foreach (PendingRoom item in pending)
            {
                gate.Reset();
                using var sub = new SubTransaction(document);
                try
                {
                    if (sub.Start() != TransactionStatus.Started)
                        throw new InvalidOperationException("No se pudo iniciar la subtransacción del room.");
                    List<Element> created = CreateHosts(document, item.Room, kind, options, item.TypeId, level.Id, item.HeightMeters);
                    document.Regenerate();
                    item.Row.HostId = string.Join(";", created.Select(element => IdText(element.Id)));
                    item.Row.HostAreaSquareMeters = SquareMeters(created.Sum(HostArea));
                    if (sub.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException(string.IsNullOrWhiteSpace(gate.Error) ? "Revit canceló el elemento de este room." : gate.Error);
                    item.Row.Action = RoomFinishActions.Created;
                    item.Row.Reason = gate.Warnings.Count == 0 ? "" : string.Join(" ", gate.Warnings);
                    foreach (Element element in created)
                        hosts.Add(new HostProbe(element, InteriorPoint(element)));
                }
                catch (Exception ex)
                {
                    if (sub.GetStatus() == TransactionStatus.Started && sub.RollBack() != TransactionStatus.RolledBack)
                        throw;
                    item.Row.HostId = "";
                    item.Row.HostAreaSquareMeters = "";
                    Mark(item.Row, RoomFinishActions.Error, ex.Message);
                }
            }

            if (transaction.Commit() != TransactionStatus.Committed)
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(gate.Error) ? "Revit canceló la operación completa." : gate.Error);
            result.Completed = true;
        }
        catch (Exception ex)
        {
            if (transaction.GetStatus() == TransactionStatus.Started)
                transaction.RollBack();
            foreach (RoomFinishReportRow row in rows)
            {
                if (row.Action != RoomFinishActions.Created) continue;
                row.HostId = "";
                row.HostAreaSquareMeters = "";
                Mark(row, RoomFinishActions.Error, "La transacción se revirtió: " + ex.Message);
            }
            result.Completed = false;
            result.Error = ex.Message;
        }
    }

    private static bool TryAssignment(
        RoomFinishCsvTable table,
        RoomFinishKind kind,
        string roomNumber,
        Dictionary<string, ElementId> types,
        HashSet<string> ambiguous,
        out ElementId typeId,
        out double heightMeters,
        out string? problem,
        out bool isError)
    {
        typeId = ElementId.InvalidElementId;
        heightMeters = 0;
        problem = null;
        isError = false;
        string? typeName;
        if (kind == RoomFinishKind.Floor)
        {
            problem = table.FloorProblem(roomNumber);
            if (problem != null) { isError = true; return false; }
            if (!table.TryGetFloor(roomNumber, out typeName) || string.IsNullOrEmpty(typeName))
            {
                problem = "sin fila en el CSV";
                return false;
            }
            if (ambiguous.Contains(typeName))
            {
                problem = "hay más de un tipo de piso con el nombre: " + typeName;
                isError = true;
                return false;
            }
            if (!types.TryGetValue(typeName, out ElementId? floorTypeId) || floorTypeId == null)
            {
                problem = "tipo de piso inexistente: " + typeName;
                return false;
            }
            typeId = floorTypeId;
            return true;
        }

        problem = table.CeilingProblem(roomNumber);
        if (problem != null) { isError = true; return false; }
        if (!table.TryGetCeiling(roomNumber, out typeName, out heightMeters) || string.IsNullOrEmpty(typeName))
        {
            problem = "sin fila en el CSV";
            return false;
        }
        if (ambiguous.Contains(typeName))
        {
            problem = "hay más de un tipo de cielo con el nombre: " + typeName;
            isError = true;
            return false;
        }
        if (!types.TryGetValue(typeName, out ElementId? ceilingTypeId) || ceilingTypeId == null)
        {
            problem = "tipo de cielo inexistente: " + typeName;
            return false;
        }
        typeId = ceilingTypeId;
        return true;
    }

    private static List<Element> CreateHosts(
        Document document,
        Room room,
        RoomFinishKind kind,
        SpatialElementBoundaryOptions options,
        ElementId typeId,
        ElementId levelId,
        double heightMeters)
    {
        IList<IList<BoundarySegment>>? boundaries = room.GetBoundarySegments(options);
        if (boundaries == null || boundaries.Count == 0)
            throw new InvalidOperationException("El room no tiene contorno.");
        var created = new List<Element>();
        foreach (List<CurveLoop> profile in Profiles(boundaries))
            created.Add(CreateOne(document, kind, profile, typeId, levelId, heightMeters));
        if (created.Count == 0) throw new InvalidOperationException("El room no tiene contorno.");
        return created;
    }

    private static Element CreateOne(Document document, RoomFinishKind kind, IList<CurveLoop> profile, ElementId typeId, ElementId levelId, double heightMeters)
    {
        if (kind == RoomFinishKind.Floor)
        {
            Floor floor = Floor.Create(document, profile, typeId, levelId, false, null, 0);
            SetOffset(floor, BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM, 0);
            return floor;
        }

        Ceiling ceiling = Ceiling.Create(document, profile, typeId, levelId);
        SetOffset(ceiling, BuiltInParameter.CEILING_HEIGHTABOVELEVEL_PARAM, UnitUtils.ConvertToInternalUnits(heightMeters, UnitTypeId.Meters));
        return ceiling;
    }

    private static void SetOffset(Element element, BuiltInParameter parameter, double internalValue)
    {
        Parameter? offset = element.get_Parameter(parameter);
        if (offset == null || offset.IsReadOnly || !offset.Set(internalValue))
            throw new InvalidOperationException("No se pudo fijar el desfase del elemento.");
    }

    private static SpatialElementBoundaryOptions BoundaryOptions(Document document, RoomFinishKind kind)
    {
        var options = new SpatialElementBoundaryOptions();
        options.SpatialElementBoundaryLocation = kind == RoomFinishKind.Ceiling
            ? SpatialElementBoundaryLocation.Finish
            : AreaVolumeSettings.GetAreaVolumeSettings(document).GetSpatialElementBoundaryLocation(SpatialElementType.Room);
        return options;
    }

    private static List<Room> CollectRooms(Document document, ViewPlan view, Level level)
    {
        var collector = new FilteredElementCollector(document).OfClass(typeof(Room)).WhereElementIsNotElementType();
        ElementId? phaseId = view.get_Parameter(BuiltInParameter.VIEW_PHASE)?.AsElementId();
        if (phaseId != null && !phaseId.Equals(ElementId.InvalidElementId))
        {
            collector.WherePasses(new LogicalOrFilter(new List<ElementFilter>
            {
                new ElementPhaseStatusFilter(phaseId, ElementOnPhaseStatus.New),
                new ElementPhaseStatusFilter(phaseId, ElementOnPhaseStatus.Existing),
                new ElementPhaseStatusFilter(phaseId, ElementOnPhaseStatus.Temporary)
            }));
        }

        return collector.Cast<Room>()
            .Where(room => OnLevel(room, level.Id))
            .OrderBy(room => room.Number ?? "", StringComparer.Ordinal)
            .ThenBy(room => ElementIds.GetValue(room.Id))
            .ToList();
    }

    private static bool OnLevel(Room room, ElementId levelId)
    {
        if (room.LevelId != null && room.LevelId.Equals(levelId)) return true;
        ElementId? parameter = room.get_Parameter(BuiltInParameter.ROOM_LEVEL_ID)?.AsElementId();
        return parameter != null && parameter.Equals(levelId);
    }

    private static string? PlacementSkip(Room room, SpatialElementBoundaryOptions options)
    {
        if (room.Location == null) return "sin colocar";
        if (room.Area > 1e-9) return null;
        IList<IList<BoundarySegment>>? boundaries = room.GetBoundarySegments(options);
        return boundaries == null || boundaries.Count == 0 ? "sin cerrar (área 0)" : "redundante (área 0)";
    }

    private static void LoadTypes(Document document, RoomFinishKind kind, out Dictionary<string, ElementId> types, out HashSet<string> ambiguous)
    {
        Type type = kind == RoomFinishKind.Floor ? typeof(FloorType) : typeof(CeilingType);
        types = new Dictionary<string, ElementId>(StringComparer.Ordinal);
        ambiguous = new HashSet<string>(StringComparer.Ordinal);
        foreach (ElementType elementType in new FilteredElementCollector(document).OfClass(type).Cast<ElementType>())
        {
            if (string.IsNullOrEmpty(elementType.Name) || ambiguous.Contains(elementType.Name)) continue;
            if (!types.ContainsKey(elementType.Name))
            {
                types.Add(elementType.Name, elementType.Id);
                continue;
            }
            types.Remove(elementType.Name);
            ambiguous.Add(elementType.Name);
        }
    }

    private static List<HostProbe> HostsOnLevel(Document document, ElementId levelId, RoomFinishKind kind)
    {
        Type type = kind == RoomFinishKind.Floor ? typeof(Floor) : typeof(Ceiling);
        var hosts = new List<HostProbe>();
        foreach (Element element in new FilteredElementCollector(document).OfClass(type).WhereElementIsNotElementType())
        {
            if (element.LevelId == null || !element.LevelId.Equals(levelId)) continue;
            hosts.Add(new HostProbe(element, InteriorPoint(element)));
        }
        return hosts;
    }

    private static Element? CoveringHost(Room room, List<HostProbe> hosts)
    {
        foreach (HostProbe host in hosts)
        {
            if (host.Point == null) continue;
            try
            {
                if (room.IsPointInRoom(AtRoomHeight(room, host.Point))) return host.Element;
            }
            catch (Exception)
            {
                // Un punto que Revit no puede evaluar no cuenta como piso o cielo existente.
            }
        }
        return null;
    }

    private static XYZ AtRoomHeight(Room room, XYZ point)
    {
        double bottom = room.Level != null ? room.Level.Elevation + room.BaseOffset : point.Z;
        double top = bottom + 8;
        Level? upper = room.UpperLimit;
        if (upper != null)
        {
            double limit = upper.Elevation + room.LimitOffset;
            if (limit > bottom + 0.1) top = limit;
        }
        double z = bottom + Math.Min(1.0, (top - bottom) * 0.5);
        if (z <= bottom) z = bottom + 0.05;
        if (z >= top) z = (bottom + top) * 0.5;
        return new XYZ(point.X, point.Y, z);
    }

    private static XYZ? InteriorPoint(Element element)
    {
        try
        {
            var options = new Options { ComputeReferences = false, IncludeNonVisibleObjects = false };
            GeometryElement? geometry = element.get_Geometry(options);
            XYZ? point = geometry == null ? null : PointFromGeometry(geometry);
            if (point != null) return point;
            BoundingBoxXYZ? box = element.get_BoundingBox(null);
            return box == null ? null : (box.Min + box.Max) * 0.5;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static XYZ? PointFromGeometry(GeometryElement geometry)
    {
        foreach (GeometryObject item in geometry)
        {
            if (item is Solid solid)
            {
                XYZ? point = PointOnSolid(solid);
                if (point != null) return point;
            }
            else if (item is GeometryInstance instance)
            {
                GeometryElement? nested = instance.GetInstanceGeometry();
                if (nested == null) continue;
                XYZ? point = PointFromGeometry(nested);
                if (point != null) return point;
            }
        }
        return null;
    }

    private static XYZ? PointOnSolid(Solid solid)
    {
        if (solid.Faces.IsEmpty || solid.Volume <= 1e-9) return null;
        foreach (Face face in solid.Faces)
        {
            BoundingBoxUV? box = face.GetBoundingBox();
            if (box == null) continue;
            for (int u = 1; u <= 4; u++)
            {
                for (int v = 1; v <= 4; v++)
                {
                    var uv = new UV(
                        box.Min.U + (box.Max.U - box.Min.U) * u / 5.0,
                        box.Min.V + (box.Max.V - box.Min.V) * v / 5.0);
                    if (!face.IsInside(uv)) continue;
                    if (face.ComputeNormal(uv).Z <= 0.5) continue;
                    return face.Evaluate(uv);
                }
            }
        }
        return null;
    }

    private static List<List<CurveLoop>> Profiles(IList<IList<BoundarySegment>> boundaries)
    {
        var loops = new List<LoopDraft>();
        foreach (IList<BoundarySegment> segments in boundaries)
        {
            var loop = new CurveLoop();
            foreach (BoundarySegment segment in segments)
            {
                Curve? curve = segment.GetCurve();
                if (curve == null || !curve.IsBound) continue;
                Curve? flat = PlanCurve(curve);
                if (flat == null) continue;
                loop.Append(flat);
            }
            if (loop.NumberOfCurves() == 0) continue;
            if (loop.IsOpen()) throw new InvalidOperationException("El contorno del room no cierra.");
            double area = SignedArea(loop);
            if (Math.Abs(area) <= 1e-8) throw new InvalidOperationException("El contorno del room tiene un loop sin área.");
            loops.Add(new LoopDraft(loop, area));
        }
        if (loops.Count == 0) throw new InvalidOperationException("El room no tiene contorno.");

        var outers = new List<LoopDraft>();
        var holes = new List<LoopDraft>();
        foreach (LoopDraft loop in loops)
        {
            bool insideLarger = loops.Any(other => !ReferenceEquals(other, loop)
                && Math.Abs(other.Area) > Math.Abs(loop.Area) + 1e-8
                && Contains(other.Loop, Centroid(loop.Loop)));
            if (insideLarger) holes.Add(loop);
            else outers.Add(loop);
        }
        if (outers.Count == 0) throw new InvalidOperationException("El contorno del room no tiene borde exterior.");
        foreach (LoopDraft outer in outers) EnsureCounterClockwise(outer);
        foreach (LoopDraft hole in holes) EnsureClockwise(hole);

        var groups = outers.Select(outer => new List<CurveLoop> { outer.Loop }).ToList();
        foreach (LoopDraft hole in holes)
        {
            int owner = 0;
            double ownerArea = double.MaxValue;
            for (int i = 0; i < outers.Count; i++)
            {
                if (!Contains(outers[i].Loop, Centroid(hole.Loop))) continue;
                double area = Math.Abs(outers[i].Area);
                if (area >= ownerArea) continue;
                owner = i;
                ownerArea = area;
            }
            groups[owner].Add(hole.Loop);
        }
        return groups;
    }

    private static Curve? PlanCurve(Curve curve)
    {
        XYZ start = curve.GetEndPoint(0);
        XYZ end = curve.GetEndPoint(1);
        var flatStart = new XYZ(start.X, start.Y, 0);
        var flatEnd = new XYZ(end.X, end.Y, 0);
        if (curve is Line)
            return flatStart.DistanceTo(flatEnd) < 1e-9 ? null : Line.CreateBound(flatStart, flatEnd);

        Curve moved = curve.CreateTransformed(Transform.CreateTranslation(new XYZ(0, 0, -start.Z)));
        if (Math.Abs(moved.GetEndPoint(0).Z) < 1e-6 && Math.Abs(moved.GetEndPoint(1).Z) < 1e-6) return moved;
        return flatStart.DistanceTo(flatEnd) < 1e-9 ? null : Line.CreateBound(flatStart, flatEnd);
    }

    private static void EnsureCounterClockwise(LoopDraft loop)
    {
        if (loop.Area >= 0) return;
        loop.Loop.Flip();
        loop.Area = -loop.Area;
    }

    private static void EnsureClockwise(LoopDraft loop)
    {
        if (loop.Area <= 0) return;
        loop.Loop.Flip();
        loop.Area = -loop.Area;
    }

    private static double SignedArea(CurveLoop loop)
    {
        double sum = 0;
        foreach (Curve curve in loop)
        {
            IList<XYZ> points = curve.Tessellate();
            for (int i = 1; i < points.Count; i++)
                sum += points[i - 1].X * points[i].Y - points[i].X * points[i - 1].Y;
        }
        return sum * 0.5;
    }

    private static XYZ Centroid(CurveLoop loop)
    {
        var points = new List<XYZ>();
        foreach (Curve curve in loop)
        {
            IList<XYZ> tessellation = curve.Tessellate();
            for (int i = 0; i < tessellation.Count - 1; i++) points.Add(tessellation[i]);
        }
        if (points.Count == 0) return XYZ.Zero;
        double area = 0, cx = 0, cy = 0;
        for (int i = 0, j = points.Count - 1; i < points.Count; j = i++)
        {
            double cross = points[j].X * points[i].Y - points[i].X * points[j].Y;
            area += cross;
            cx += (points[j].X + points[i].X) * cross;
            cy += (points[j].Y + points[i].Y) * cross;
        }
        if (Math.Abs(area) < 1e-12) return points[0];
        return new XYZ(cx / (3 * area), cy / (3 * area), 0);
    }

    private static bool Contains(CurveLoop loop, XYZ point)
    {
        var polygon = new List<XYZ>();
        foreach (Curve curve in loop)
        {
            IList<XYZ> tessellation = curve.Tessellate();
            for (int i = 0; i < tessellation.Count - 1; i++) polygon.Add(tessellation[i]);
        }
        if (polygon.Count < 3) return false;
        bool inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            double yi = polygon[i].Y, yj = polygon[j].Y;
            if ((yi > point.Y) == (yj > point.Y)) continue;
            double xi = polygon[i].X, xj = polygon[j].X;
            if (point.X < (xj - xi) * (point.Y - yi) / (yj - yi) + xi) inside = !inside;
        }
        return inside;
    }

    private static string RoomName(Room room)
    {
        return room.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? "";
    }

    private static string RoomArea(Room room)
    {
        try { return SquareMeters(room.Area); }
        catch (Exception) { return ""; }
    }

    private static double HostArea(Element element)
    {
        Parameter? area = element.get_Parameter(BuiltInParameter.HOST_AREA_COMPUTED);
        return area == null ? 0 : area.AsDouble();
    }

    private static string SquareMeters(double internalArea)
    {
        return UnitUtils.ConvertFromInternalUnits(internalArea, UnitTypeId.SquareMeters).ToString("0.00", CultureInfo.InvariantCulture);
    }

    private static string FormatMeters(double meters) => meters.ToString("0.###", CultureInfo.InvariantCulture);

    private static string IdText(ElementId id) => ElementIds.GetValue(id).ToString(CultureInfo.InvariantCulture);

    private static void Mark(RoomFinishReportRow row, string action, string reason)
    {
        row.Action = action;
        row.Reason = reason;
    }

    private static void Count(RoomFinishRunResult result)
    {
        result.Created = result.Rows.Count(row => row.Action == RoomFinishActions.Created);
        result.Skipped = result.Rows.Count(row => row.Action == RoomFinishActions.Skipped);
        result.Errors = result.Rows.Count(row => row.Action == RoomFinishActions.Error);
    }

    private static RoomFinishRunResult Finish(RoomFinishRunResult result, string title, string error)
    {
        result.Error = error;
        result.Completed = false;
        result.Summary = Summary(result, title, result.LevelName, null);
        return result;
    }

    private static string Summary(RoomFinishRunResult result, string title, string? levelName, RoomFinishCsvTable? table)
    {
        var text = new StringBuilder();
        text.AppendLine(title);
        if (!string.IsNullOrWhiteSpace(levelName)) text.Append("Nivel: ").AppendLine(levelName);
        if (!string.IsNullOrWhiteSpace(result.Error)) text.AppendLine(result.Error);
        text.Append("Creados: ").Append(result.Created).AppendLine();
        text.Append("Saltados: ").Append(result.Skipped).AppendLine();
        text.Append("Errores: ").Append(result.Errors).AppendLine();
        if (table != null && table.Issues.Count > 0)
        {
            text.AppendLine("Avisos del CSV:");
            foreach (RoomFinishCsvIssue issue in table.Issues.Take(12))
                text.Append("- fila ").Append(issue.RecordNumber).Append(": ").AppendLine(issue.Message);
            if (table.Issues.Count > 12) text.AppendLine("- ...");
        }
        if (!string.IsNullOrWhiteSpace(result.ReportError)) text.Append("No se pudo escribir el reporte: ").AppendLine(result.ReportError);
        else if (result.Rows.Count > 0 || result.Completed) text.Append("Reporte: ").AppendLine(result.ReportPath);
        return text.ToString().TrimEnd();
    }

    private sealed class PendingRoom
    {
        public PendingRoom(Room room, RoomFinishReportRow row, ElementId typeId, double heightMeters)
        {
            Room = room;
            Row = row;
            TypeId = typeId;
            HeightMeters = heightMeters;
        }

        public Room Room { get; }
        public RoomFinishReportRow Row { get; }
        public ElementId TypeId { get; }
        public double HeightMeters { get; }
    }

    private sealed class HostProbe
    {
        public HostProbe(Element element, XYZ? point)
        {
            Element = element;
            Point = point;
        }

        public Element Element { get; }
        public XYZ? Point { get; }
    }

    private sealed class LoopDraft
    {
        public LoopDraft(CurveLoop loop, double area)
        {
            Loop = loop;
            Area = area;
        }

        public CurveLoop Loop { get; }
        public double Area { get; set; }
    }

    private sealed class FailureGate : IFailuresPreprocessor
    {
        public string? Error { get; private set; }
        public List<string> Warnings { get; } = new();

        public void Reset()
        {
            Error = null;
            Warnings.Clear();
        }

        public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
        {
            var errors = new List<string>();
            foreach (FailureMessageAccessor failure in accessor.GetFailureMessages())
            {
                if (failure.GetSeverity() == FailureSeverity.Warning)
                {
                    Warnings.Add(failure.GetDescriptionText());
                    accessor.DeleteWarning(failure);
                    continue;
                }
                errors.Add(failure.GetDescriptionText());
            }
            if (errors.Count == 0) return FailureProcessingResult.Continue;
            Error = string.Join(" ", errors);
            return FailureProcessingResult.ProceedWithRollBack;
        }
    }
}
