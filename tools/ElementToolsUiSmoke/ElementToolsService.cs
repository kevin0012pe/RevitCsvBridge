using RevitCsvBridge.Core;

namespace Kebimsky.Services;

// Test double only: no Revit reference, no writes to any model.
public sealed class ElementToolsService : ITypeChangeSession
{
    public const long RoomTags = -2000480;
    public const long MultiCategoryTags = -2005020;
    public const long Doors = -2000014;
    private TaskCompletionSource<List<ElementOperationRow>>? _pendingPreview;
    private TypeChangeConfiguration? _pendingConfiguration;
    public string DocumentTitle => "Modelo de prueba · sin conexión con Revit";
    public bool IsAvailable { get; private set; } = true;
    public event EventHandler? ContextChanged;
    public event EventHandler? PreviewInvalidated;
    public int GetTypesCalls { get; private set; }
    public int ChangePreviewCalls { get; private set; }
    public int CleanupPreviewCalls { get; private set; }
    public TypeChangeConfiguration? LastConfiguration { get; private set; }
    public bool ReturnNoChanges { get; set; }
    public bool DelayNextPreview { get; set; }
    public ElementTypeChoice? PickResult { get; set; }
    public string? LocatedUniqueId { get; private set; }
    public bool IsDisposed { get; private set; }

    public Task<List<ElementTypeChoice>> GetTypesAsync()
    {
        GetTypesCalls++;
        return Task.FromResult(GetTypes());
    }

    public Task<List<ElementOperationRow>> PreviewAsync(TypeChangeConfiguration configuration)
    {
        if (!DelayNextPreview) return Task.FromResult(PreviewChanges(configuration));
        if (_pendingPreview != null) throw new InvalidOperationException("Ya existe un análisis pendiente.");
        DelayNextPreview = false;
        _pendingConfiguration = configuration;
        _pendingPreview = new TaskCompletionSource<List<ElementOperationRow>>();
        return _pendingPreview.Task;
    }

    public void CompletePendingPreview()
    {
        var pending = _pendingPreview ?? throw new InvalidOperationException("No existe un análisis pendiente.");
        var configuration = _pendingConfiguration!;
        _pendingPreview = null;
        _pendingConfiguration = null;
        pending.SetResult(PreviewChanges(configuration));
    }

    public Task<int> ApplyAsync(TypeChangeConfiguration configuration, IList<ElementOperationRow> rows)
        => throw new InvalidOperationException("La prueba visual no ejecuta cambios.");

    public Task<ElementTypeChoice?> PickTypeAsync() => Task.FromResult(PickResult);
    public Task LocateAsync(string uniqueId)
    {
        LocatedUniqueId = uniqueId;
        ContextChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public void SetAvailable(bool available)
    {
        IsAvailable = available;
        ContextChanged?.Invoke(this, EventArgs.Empty);
    }

    public void InvalidatePreview() => PreviewInvalidated?.Invoke(this, EventArgs.Empty);
    public void Dispose() => IsDisposed = true;

    public List<ElementTypeChoice> GetTypes() => new()
    {
        new() { CategoryId = RoomTags, Category = "Etiquetas de habitación", SupportsRoomFields = true, Family = "CSRT_Habitaciongeneral", Type = "2mm" },
        new() { CategoryId = RoomTags, Category = "Etiquetas de habitación", SupportsRoomFields = true, Family = "CSRT_HabitacionStandar", Type = "2.5mm" },
        new() { CategoryId = RoomTags, Category = "Etiquetas de habitación", SupportsRoomFields = true, Family = "Compartida", Type = "Común" },
        new() { CategoryId = RoomTags, Category = "Etiquetas de habitación", SupportsRoomFields = true, Family = "Compartida", Type = "Solo habitación" },
        new() { CategoryId = MultiCategoryTags, Category = "Etiquetas multicategoría", Family = "Etiqueta multi", Type = "3mm" },
        new() { CategoryId = MultiCategoryTags, Category = "Etiquetas multicategoría", Family = "Compartida", Type = "Común" },
        new() { CategoryId = MultiCategoryTags, Category = "Etiquetas multicategoría", Family = "Compartida", Type = "Solo multicategoría" },
        new() { CategoryId = Doors, Category = "Puertas", Family = "Puerta simple", Type = "900 x 2100 mm" },
        new() { CategoryId = Doors, Category = "Puertas", Family = "Compartida", Type = "Común" }
    };

    public List<ElementOperationRow> PreviewChanges(TypeChangeConfiguration configuration)
    {
        TypeChangeStore.Validate(configuration);
        LastConfiguration = Newtonsoft.Json.JsonConvert.DeserializeObject<TypeChangeConfiguration>(
            Newtonsoft.Json.JsonConvert.SerializeObject(configuration));
        ChangePreviewCalls++;
        var rule = configuration.Rules.First(item => item.Enabled);
        var category = GetTypes().FirstOrDefault(item => item.CategoryId == rule.CategoryId)?.Category ?? "Etiquetas de habitación";
        if (ReturnNoChanges) return new List<ElementOperationRow>
        {
            new() { Id = "123457", Source = "Otra familia : Otro tipo", Status = "Omitido",
                Reason = "La familia o el tipo actual no coincide con el origen de los cambios activos." }
        };
        return new List<ElementOperationRow>
        {
            new() { Selected = true, Id = "123456", UniqueId = "tag-1", Category = category, ElementName = "Etiqueta de habitación", RoomName = "BAÑO ACCESIBLE",
                Source = "CSRT_Habitaciongeneral : 2mm", Rule = configuration.Rules[0].Name,
                Destination = "CSRT_HabitacionStandar : 2.5mm", Status = "Por cambiar", Reason = "Primera regla que coincide" },
            new() { Id = "123457", UniqueId = "tag-2", Category = category, ElementName = "Etiqueta de habitación", RoomName = "OFICINA",
                Source = "CSRT_HabitacionStandar : 2.5mm", Status = "Sin cambios", Reason = "Ya tiene el tipo de destino" },
            new() { Selected = true, Id = "123458", UniqueId = "tag-3", Category = category, ElementName = "Etiqueta de habitación", RoomName = "COCINA",
                Source = "CSRT_Habitaciongeneral : 2mm", Rule = rule.Name, Destination = "CSRT_HabitacionStandar : 2.5mm",
                Status = "Por cambiar", Reason = "Primera regla que coincide" },
            new() { Id = "123459", UniqueId = "tag-4", Category = category, ElementName = "Etiqueta de habitación", RoomName = "ALMACÉN",
                Source = "Otra familia : 3mm", Status = "Omitido", Reason = "No coincide con el origen" },
            new() { Id = "123460", UniqueId = "tag-5", Category = category, ElementName = "Etiqueta de habitación", RoomName = "RECEPCIÓN",
                Source = "CSRT_Habitaciongeneral : 2mm", Status = "Error", Reason = "El tipo de destino no es compatible" }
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
