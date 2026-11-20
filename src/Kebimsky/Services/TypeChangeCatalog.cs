using Autodesk.Revit.DB;
using RevitCsvBridge.Core;

namespace Kebimsky.Services;

internal static class TypeChangeCatalog
{
    internal sealed class Option
    {
        public Option(Element definition, ElementTypeChoice choice)
        {
            Definition = definition;
            Choice = choice;
        }

        public Element Definition { get; }
        public ElementTypeChoice Choice { get; }
        public string Label => Choice.Family + " : " + Choice.Type;
    }

    internal static List<Option> Load(Document document)
    {
        using var collector = new FilteredElementCollector(document).WhereElementIsElementType();
        var options = new List<Option>();
        foreach (var type in collector.OfType<ElementType>())
        {
            var option = Describe(type, TypeCategory(type));
            if (option != null) options.Add(option);
        }
        var lines = Category.GetCategory(document, BuiltInCategory.OST_Lines);
        if (lines != null)
        {
            foreach (Category subcategory in lines.SubCategories)
            {
                var style = subcategory.GetGraphicsStyle(GraphicsStyleType.Projection);
                if (style != null)
                    options.Add(LineOption(style, lines));
            }
        }
        return options;
    }

    internal static Option? SourceFor(Element element)
    {
        if (element is ElementType or RevitLinkInstance) return null;
        if (DetailSheetChangeChecks.IsDetailLine(element))
        {
            var style = ((DetailCurve)element).LineStyle as GraphicsStyle;
            var lines = Category.GetCategory(element.Document, BuiltInCategory.OST_Lines);
            return style == null || lines == null ? null : LineOption(style, lines);
        }
        if (CurrentDefinition(element) is not ElementType type) return null;
        if (element is Dimension)
        {
            // Dimensions can also represent constraints and other spot annotations.
            var category = element is SpotDimension ? BuiltInCategory.OST_SpotElevations : BuiltInCategory.OST_Dimensions;
            if (element.Category == null || ElementIds.GetValue(element.Category.Id) != (long)category) return null;
        }
        return Describe(type, element.Category ?? TypeCategory(type));
    }

    internal static Element? CurrentDefinition(Element element) => DetailSheetChangeChecks.IsDetailLine(element)
        ? ((DetailCurve)element).LineStyle
        : element.Document.GetElement(element.GetTypeId());

    internal static bool CanAssign(Element element, Element destination)
    {
        if (DetailSheetChangeChecks.IsDetailLine(element))
            return destination is GraphicsStyle && ((DetailCurve)element).GetLineStyleIds().Contains(destination.Id);
        return destination is ElementType && element.IsValidType(destination.Id);
    }

    internal static ElementId Assign(Element element, Element destination)
    {
        if (!DetailSheetChangeChecks.IsDetailLine(element)) return element.ChangeTypeId(destination.Id);
        ((DetailCurve)element).LineStyle = destination;
        return ElementId.InvalidElementId;
    }

    private static Category? TypeCategory(ElementType type)
    {
        var document = type.Document;
        if (type is DimensionType dimension)
        {
            if (dimension.StyleType == DimensionStyleType.SpotElevation)
                return Category.GetCategory(document, BuiltInCategory.OST_SpotElevations);
            if (type is not SpotDimensionType)
                return Category.GetCategory(document, BuiltInCategory.OST_Dimensions);
        }
        if (type is TextNoteType)
            return Category.GetCategory(document, BuiltInCategory.OST_TextNotes);
        if (type is FilledRegionType)
            return type.Category ?? Category.GetCategory(document, BuiltInCategory.OST_DetailComponents);
        // Viewport types are system ElementTypes with no specialized API class or category.
        if (type.get_Parameter(BuiltInParameter.VIEWPORT_ATTR_SHOW_EXTENSION_LINE) != null &&
            document.IsDefaultElementTypeIdValid(ElementTypeGroup.ViewportType, type.Id))
            return Category.GetCategory(document, BuiltInCategory.OST_Viewports);
        return type.Category;
    }

    private static Option? Describe(ElementType type, Category? category) =>
        category == null ? null : CreateOption(type, category, type.FamilyName);

    private static Option LineOption(GraphicsStyle style, Category category) =>
        CreateOption(style, category, "Estilos de línea");

    private static Option CreateOption(Element definition, Category category, string family)
    {
        var categoryId = ElementIds.GetValue(category.Id);
        return new Option(definition, new ElementTypeChoice
        {
            Family = family,
            Type = definition.Name,
            Category = category.Name,
            CategoryId = categoryId,
            SupportsRoomFields = categoryId == (long)BuiltInCategory.OST_RoomTags ||
                                 categoryId == (long)BuiltInCategory.OST_Rooms
        });
    }
}
