using Autodesk.Revit.DB;

namespace Kebimsky.Rooms;

/// <summary>Crea pisos desde los rooms del nivel activo. No abre diálogos ni guarda el modelo.</summary>
public static class RoomFloorCreator
{
    public const string TransactionName = "Kebimsky - Pisos desde rooms";

    public static RoomFinishRunResult Create(Document document, string csvPath, string reportPath) =>
        RoomFinishRunner.Run(document, csvPath, reportPath, RoomFinishKind.Floor);
}

/// <summary>Crea falso cielo raso desde los rooms del nivel activo. No abre diálogos ni guarda el modelo.</summary>
public static class RoomCeilingCreator
{
    public const string TransactionName = "Kebimsky - Falso cielo raso desde rooms";

    public static RoomFinishRunResult Create(Document document, string csvPath, string reportPath) =>
        RoomFinishRunner.Run(document, csvPath, reportPath, RoomFinishKind.Ceiling);
}
