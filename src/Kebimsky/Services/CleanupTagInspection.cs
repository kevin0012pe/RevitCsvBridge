using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.Mechanical;
using Newtonsoft.Json;

namespace Kebimsky.Services;

internal static class CleanupTagInspection
{
    internal sealed class Snapshot
    {
        internal string? Text { get; set; }
        internal string TextIssue { get; set; } = "";
        internal bool Orphaned { get; set; }
        internal bool ReportedOrphan { get; set; }
        internal bool HasValidReference { get; set; }
        internal bool ReferenceUnavailable { get; set; }
        internal string ReferenceText { get; set; } = "";
        internal string ReferenceName { get; set; } = "";
        internal string ReferenceOrigin { get; set; } = "";
        internal string RoomName { get; set; } = "";
        internal string RoomNumber { get; set; } = "";
        internal string Stamp { get; set; } = "";
    }

    internal static List<Element> Collect(Document document, View view, int limit)
    {
        // Room, space and area tags require their dedicated filters in Revit.
        var filter = new LogicalOrFilter(new List<ElementFilter>
        {
            new ElementClassFilter(typeof(IndependentTag)), new RoomTagFilter(), new SpaceTagFilter(), new AreaTagFilter()
        });
        using var collector = new FilteredElementCollector(document, view.Id);
        collector.WhereElementIsNotElementType().WherePasses(filter);
        return collector.Where(IsSupported).Take(limit).OrderBy(element => Id(element.Id)).ToList();
    }

    internal static bool IsSupported(Element? element)
    {
        if (element is SpatialElementTag) return true;
        if (!(element is IndependentTag) || element.Category == null) return false;

        // Revit uses IndependentTag for element tags and for structural span symbols.
        // IsTagCategory alone omits special-purpose tags, including multicategory tags.
        return !IsSpanSymbol(element.Category);
    }

    internal static bool IsTagCategory(Category category) =>
        !IsSpanSymbol(category) && (category.IsTagCategory || Id(category.Id) is
            (long)BuiltInCategory.OST_MultiCategoryTags or (long)BuiltInCategory.OST_MaterialTags or
            (long)BuiltInCategory.OST_KeynoteTags or (long)BuiltInCategory.OST_BeamSystemTags or
            (long)BuiltInCategory.OST_ElectricalCircuitTags or (long)BuiltInCategory.OST_RoomTags or
            (long)BuiltInCategory.OST_AreaTags or (long)BuiltInCategory.OST_MEPSpaceTags);

    private static bool IsSpanSymbol(Category category) => Id(category.Id) is
        (long)BuiltInCategory.OST_SpanDirectionSymbol or (long)BuiltInCategory.OST_FabricReinSpanSymbol or
        (long)BuiltInCategory.OST_PathReinSpanSymbol or (long)BuiltInCategory.OST_IOSRebarSystemSpanSymbolCtrl;

    internal static Snapshot Read(Document document, Element tag)
    {
        var result = new Snapshot();
        try
        {
            result.Text = tag is IndependentTag independent ? independent.TagText : ((SpatialElementTag)tag).TagText;
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException error)
        {
            result.TextIssue = "Revit no permite leer el texto de esta etiqueta: " + error.Message;
        }

        List<Target> targets;
        try
        {
            result.ReportedOrphan = tag is IndependentTag independent ? independent.IsOrphaned : ((SpatialElementTag)tag).IsOrphaned;
            targets = ReadTargets(document, tag, result.ReportedOrphan);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException error)
        {
            targets = new List<Target> { Unknown("No se pudieron comprobar las referencias: " + error.Message) };
        }
        if (targets.Count == 0)
            targets.Add(Unknown("La etiqueta no proporciona una referencia que se pueda verificar."));

        var valid = targets.Where(target => target.Element != null).GroupBy(target => target.Identity)
            .Select(group => group.First()).OrderBy(target => target.Identity, StringComparer.Ordinal).ToList();
        result.HasValidReference = valid.Count > 0;
        result.ReferenceUnavailable = targets.Any(target => target.State == State.Unavailable);
        result.Orphaned = !result.ReferenceUnavailable && targets.Any(target => target.State == State.Missing);
        result.ReferenceOrigin = targets.Any(target => target.Origin == Origin.Linked)
            ? targets.Any(target => target.Origin == Origin.Local) ? "Local y vinculada" : "Vinculada"
            : targets.Any(target => target.Origin == Origin.Local) ? "Local" : "Sin verificar";
        var notes = targets.Where(target => target.Note.Length != 0).Select(target => target.Note)
            .Distinct(StringComparer.Ordinal).OrderBy(note => note, StringComparer.Ordinal);
        result.ReferenceText = string.Join(" · ", notes);
        if (result.ReferenceText.Length == 0 && result.HasValidReference) result.ReferenceText = "Referencia válida";
        if (valid.Count > 1)
            result.ReferenceName = $"{valid.Count} elementos asociados";
        else if (valid.Count == 1)
        {
            var element = valid[0].Element!;
            result.ReferenceName = ElementLabel(element);
            if (element is Room room)
            {
                result.RoomName = room.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? "";
                result.RoomNumber = room.Number ?? "";
            }
        }

        result.Stamp = JsonConvert.SerializeObject(new
        {
            tag.UniqueId, Type = Id(tag.GetTypeId()), Category = Id(tag.Category?.Id), Group = Id(tag.GroupId),
            tag.Pinned, View = Id(tag.OwnerViewId), result.Text, result.TextIssue, result.ReportedOrphan,
            References = targets.OrderBy(target => target.Identity, StringComparer.Ordinal)
                .ThenBy(target => target.State).ThenBy(target => target.Note, StringComparer.Ordinal)
                .Select(target => new { target.Identity, target.State, UniqueId = target.Element?.UniqueId, target.Note }).ToArray(),
            result.RoomName, result.RoomNumber, result.ReferenceName, Position = Position(tag)
        });
        return result;
    }

    internal static IReadOnlyList<Element> GetReferencedElements(Element tag)
    {
        if (!IsSupported(tag)) return Array.Empty<Element>();
        try
        {
            bool orphaned = tag is IndependentTag independent ? independent.IsOrphaned : ((SpatialElementTag)tag).IsOrphaned;
            return ReadTargets(tag.Document, tag, orphaned).Where(target => target.Element != null)
                .GroupBy(target => target.Identity).Select(group => group.First().Element!).ToList();
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return Array.Empty<Element>();
        }
    }

    private static List<Target> ReadTargets(Document document, Element tag, bool orphaned) =>
        tag is IndependentTag modelTag
            ? modelTag.GetTaggedElementIds().Select(reference => Resolve(document, reference, orphaned)).ToList()
            : new List<Target> { ResolveSpatial(document, (SpatialElementTag)tag, orphaned) };

    private static Target ResolveSpatial(Document document, SpatialElementTag tag, bool orphaned)
    {
        if (tag is RoomTag roomTag)
        {
            var id = roomTag.TaggedRoomId;
            if (Valid(id?.LinkInstanceId)) return Resolve(document, id!, orphaned);
            if (!tag.IsTaggingLink && !orphaned && Valid(roomTag.TaggedLocalRoomId))
                return Resolve(document, new LinkElementId(roomTag.TaggedLocalRoomId), false);
        }

        SpatialElement? target = tag switch
        {
            RoomTag room => room.Room,
            SpaceTag space => space.Space,
            AreaTag area => area.Area,
            _ => null
        };
        if (target != null && target.IsValidObject)
        {
            var origin = target.Document.Equals(document) ? Origin.Local : Origin.Linked;
            return new Target(origin, State.Valid, "espacial/" + target.UniqueId, target);
        }
        if (tag.IsTaggingLink || orphaned)
            return Unknown("La referencia espacial vinculada no se puede comprobar.", Origin.Linked);

        return new Target(Origin.Local, State.Missing, "espacial/sin-referencia", note: "Sin elemento espacial asociado");
    }

    private static Target Resolve(Document document, LinkElementId reference, bool orphaned)
    {
        var identity = $"{Id(reference.HostElementId)}/{Id(reference.LinkInstanceId)}/{Id(reference.LinkedElementId)}";
        if (Valid(reference.LinkInstanceId))
        {
            var link = document.GetElement(reference.LinkInstanceId) as RevitLinkInstance;
            var linkedDocument = link?.GetLinkDocument();
            if (linkedDocument == null)
                return Unknown("El vínculo está descargado o no disponible.", Origin.Linked, identity);

            // A loaded link can return an invalid linked element ID for a known orphaned spatial tag.
            if (!Valid(reference.LinkedElementId) && !orphaned)
                return Unknown("La referencia en el vínculo no identifica un elemento.", Origin.Linked, identity);

            var element = Valid(reference.LinkedElementId) ? linkedDocument.GetElement(reference.LinkedElementId) : null;
            return element == null
                ? new Target(Origin.Linked, State.Missing, identity, note: "Elemento ausente en el vínculo cargado")
                : new Target(Origin.Linked, State.Valid, identity, element);
        }
        if (Valid(reference.LinkedElementId))
            return Unknown("No se pudo identificar la instancia del vínculo.", Origin.Linked, identity);
        if (!Valid(reference.HostElementId))
            return Unknown("La referencia no identifica un elemento comprobable.", identity: identity);

        var local = document.GetElement(reference.HostElementId);
        return local == null
            ? new Target(Origin.Local, State.Missing, identity, note: "Elemento local ausente")
            : new Target(Origin.Local, State.Valid, identity, local);
    }

    private static string ElementLabel(Element element)
    {
        if (element is SpatialElement spatial)
        {
            var name = spatial.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? element.Name;
            return string.Join(" · ", new[] { spatial.Number, name }.Where(value => !string.IsNullOrWhiteSpace(value)));
        }
        var mark = element.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString();
        var label = string.IsNullOrWhiteSpace(mark) ? element.Name : mark + " · " + element.Name;
        return string.IsNullOrWhiteSpace(label) ? Id(element.Id).ToString(System.Globalization.CultureInfo.InvariantCulture) : label;
    }

    private static object? Position(Element tag)
    {
        try
        {
            if (tag is IndependentTag independent)
                return new { Head = Coordinates(independent.TagHeadPosition), independent.HasLeader };
            var spatial = (SpatialElementTag)tag;
            return new { Head = Coordinates(spatial.TagHeadPosition), spatial.HasLeader };
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { return null; }
    }

    private static double[] Coordinates(XYZ value) => new[] { value.X, value.Y, value.Z };
    private static bool Valid(ElementId? id) => id != null && id != ElementId.InvalidElementId;
    private static long Id(ElementId? id) => id == null ? -1 : ElementIds.GetValue(id);
    private static Target Unknown(string note, Origin origin = Origin.Unknown, string identity = "") =>
        new(origin, State.Unavailable, identity, note: note);

    private enum Origin { Unknown, Local, Linked }
    private enum State { Valid, Missing, Unavailable }

    private sealed class Target
    {
        internal readonly Origin Origin;
        internal readonly State State;
        internal readonly string Identity;
        internal readonly Element? Element;
        internal readonly string Note;

        internal Target(Origin origin, State state, string identity, Element? element = null, string note = "")
        {
            Origin = origin;
            State = state;
            Identity = identity;
            Element = element;
            Note = note;
        }
    }
}
