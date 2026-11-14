using RevitCsvBridge.Core;

namespace Kebimsky.Services;

// Test double only: no Revit reference, no writes to any model.
public sealed class ElementToolsService
{
    public int ChangePreviewCalls { get; private set; }
    public int CleanupPreviewCalls { get; private set; }
    public TypeChangeConfiguration? LastConfiguration { get; private set; }
    public bool ReturnNoChanges { get; set; }

    public List<ElementTypeChoice> GetTypes() => new()
    {
        new() { Category = "Etiquetas de habitación", Family = "CSRT_Habitaciongeneral", Type = "2mm" },
        new() { Category = "Etiquetas de habitación", Family = "CSRT_HabitacionStandar", Type = "2.5mm" },
        new() { Category = "Puertas", Family = "Puerta simple", Type = "900 x 2100 mm" }
    };

    public List<ElementOperationRow> PreviewChanges(TypeChangeConfiguration configuration)
    {
        TypeChangeStore.Validate(configuration);
        LastConfiguration = configuration;
        ChangePreviewCalls++;
        if (ReturnNoChanges) return new List<ElementOperationRow>
        {
            new() { Id = "123457", Source = "Otra familia : Otro tipo", Status = "Omitido",
                Reason = "La familia o el tipo actual no coincide con el origen de los cambios activos." }
        };
        return new List<ElementOperationRow>
        {
            new() { Selected = true, Id = "123456", UniqueId = "tag-1", ElementName = "Etiqueta de habitación", RoomName = "BAÑO ACCESIBLE",
                Source = "CSRT_Habitaciongeneral : 2mm", Rule = configuration.Rules[0].Name,
                Destination = "CSRT_HabitacionStandar : 2.5mm", Status = "Por cambiar", Reason = "Primera regla que coincide" },
            new() { Id = "123457", UniqueId = "tag-2", ElementName = "Etiqueta de habitación", RoomName = "OFICINA",
                Source = "CSRT_HabitacionStandar : 2.5mm", Status = "Sin cambios", Reason = "Ninguna regla coincide" }
        };
    }

    public int ApplyChanges(TypeChangeConfiguration configuration, IList<ElementOperationRow> rows)
        => throw new InvalidOperationException("La prueba visual no ejecuta cambios.");

    public List<ElementOperationRow> PreviewCleanup(RoomTagCleanupOptions options)
    {
        CleanupPreviewCalls++;
        return new List<ElementOperationRow>
        {
            new() { Selected = true, Id = "123460", UniqueId = "tag-3", ElementName = "?", Source = "?", Status = "Por eliminar", Reason = "Solo interrogantes" },
            new() { Id = "123461", UniqueId = "tag-4", ElementName = "101 OFICINA", Source = "101 OFICINA", Status = "Conservar", Reason = "Etiqueta válida" },
            new() { Id = "123462", UniqueId = "tag-5", ElementName = "?", Source = "?", Status = "Omitida", Reason = "Vínculo descargado: no comprobable" }
        };
    }

    public int ApplyCleanup(RoomTagCleanupOptions options, IList<ElementOperationRow> rows)
        => throw new InvalidOperationException("La prueba visual no elimina elementos.");
}
