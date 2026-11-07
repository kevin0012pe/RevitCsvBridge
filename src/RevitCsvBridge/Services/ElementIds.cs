using Autodesk.Revit.DB;

namespace RevitCsvBridge.Services;

/// <summary>Preserves 64-bit identifiers while supporting the Revit 2023 API.</summary>
internal static class ElementIds
{
    internal static long GetValue(ElementId id)
    {
#if REVIT2023
        return id.IntegerValue;
#else
        return id.Value;
#endif
    }

    internal static ElementId FromValue(long value)
    {
#if REVIT2023
        return new ElementId(checked((int)value));
#else
        return new ElementId(value);
#endif
    }
}
