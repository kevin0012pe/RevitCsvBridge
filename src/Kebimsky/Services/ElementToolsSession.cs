using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Newtonsoft.Json;
using RevitCsvBridge.Core;

namespace Kebimsky.Services;

/// <summary>Serializes modeless requests through one Revit ExternalEvent, bound to one document.</summary>
internal sealed class ElementToolsSession : ITypeChangeSession, ITagCleanupSession, IMoveSession, IExternalEventHandler
{
    private readonly UIApplication _application;
    private readonly Document _document;
    private readonly ElementToolsService _service;
    private readonly ExternalEvent _event;
    private readonly bool _usesActiveView;
    private readonly string? _eventName;
    private ElementId? _activeViewId;
    private Action? _pending;
    private Action<Exception>? _reject;
    private bool _executing;
    private bool _disposed;
    private bool _hasPreview;
    private int _revision;

    public ElementToolsSession(UIApplication application, bool usesActiveView, string? eventName = null)
    {
        _application = application;
        _eventName = eventName;
        var uiDocument = application.ActiveUIDocument ?? throw new InvalidOperationException("Abre un proyecto editable.");
        _document = uiDocument.Document;
        _service = new ElementToolsService(uiDocument);
        _usesActiveView = usesActiveView;
        _activeViewId = usesActiveView ? uiDocument.ActiveView.Id : null;
        DocumentTitle = _document.Title;
        IsAvailable = true;
        _event = ExternalEvent.Create(this);
    }

    public string DocumentTitle { get; }
    public bool IsAvailable { get; private set; }
    public event EventHandler? ContextChanged;
    public event EventHandler? PreviewInvalidated;

    // Called only from Revit callbacks. UI reads cached state, never the Revit document.
    internal void RefreshContext()
    {
        if (_disposed) return;
        var active = _application.ActiveUIDocument;
        bool available = _document.IsValidObject && active?.Document.Equals(_document) == true;
        if (_usesActiveView && available && _activeViewId != active!.ActiveView.Id)
        {
            _activeViewId = active.ActiveView.Id;
            _revision++;
            _hasPreview = false;
            PreviewInvalidated?.Invoke(this, EventArgs.Empty);
        }
        if (available == IsAvailable) return;
        IsAvailable = available;
        // A queued request must not revive after switching away and back to the same project.
        _revision++;
        ContextChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void ModelChanged(Document changedDocument)
    {
        if (_disposed || !_document.IsValidObject || !changedDocument.Equals(_document)) return;
        _revision++;
        // The apply operation changes this document itself; its result will replace the preview.
        if (_executing) return;
        _hasPreview = false;
        PreviewInvalidated?.Invoke(this, EventArgs.Empty);
    }

    public Task<List<ElementTypeChoice>> GetTypesAsync() => Enqueue(() => _service.GetTypes());

    public Task<List<TypeChangeViewChoice>> GetViewsAsync() => Enqueue(() => _service.GetViews());

    Task<List<ElementTypeChoice>> ITagCleanupSession.GetTypesAsync() => Enqueue(() => _service.GetTagTypes());

    public Task<List<ElementOperationRow>> PreviewAsync(TypeChangeConfiguration configuration)
    {
        var snapshot = Snapshot(configuration);
        return Enqueue(() =>
        {
            _hasPreview = false;
            var rows = _service.PreviewChanges(snapshot);
            _hasPreview = true;
            return rows;
        });
    }

    public Task<int> ApplyAsync(TypeChangeConfiguration configuration, IList<ElementOperationRow> rows)
    {
        var snapshot = Snapshot(configuration);
        // Preserve row identity for the service's reviewed-plan validation; freeze the selected set.
        var selected = rows.Where(row => row.Selected).ToList();
        var revision = _revision;
        return Enqueue(() =>
        {
            if (!_hasPreview || revision != _revision)
                throw new InvalidOperationException("El modelo o el proyecto activo cambió. Actualiza la revisión antes de aplicar.");
            _hasPreview = false;
            return _service.ApplyChanges(snapshot, selected);
        });
    }

    public Task<List<TagCleanupRow>> PreviewAsync(CleanupRuleConfiguration configuration)
    {
        var snapshot = CleanupRuleStore.Deserialize(CleanupRuleStore.Serialize(configuration));
        return Enqueue(() =>
        {
            _hasPreview = false;
            var rows = _service.PreviewCleanup(snapshot);
            _hasPreview = true;
            return rows;
        });
    }

    public Task<int> ApplyAsync(CleanupRuleConfiguration configuration, IList<TagCleanupRow> rows)
    {
        var snapshot = CleanupRuleStore.Deserialize(CleanupRuleStore.Serialize(configuration));
        var selected = rows.Where(row => row.Selected).ToList();
        return Enqueue(() =>
        {
            if (!_hasPreview)
                throw new InvalidOperationException("La vista o el modelo cambió. Analiza las etiquetas de nuevo.");
            _hasPreview = false;
            return _service.ApplyCleanup(snapshot, selected);
        });
    }

    public Task<MoveResult> MoveAsync(double horizontalMeters, double verticalMeters) =>
        Enqueue(() => _service.MoveSelection(horizontalMeters, verticalMeters));

    public Task<ElementTypeChoice?> PickTypeAsync() => Enqueue(() => _service.PickType());

    public Task LocateAsync(string uniqueId) => Enqueue(() =>
    {
        _service.Locate(uniqueId, switchToOwnerView: !_usesActiveView);
        return true;
    });

    private static TypeChangeConfiguration Snapshot(TypeChangeConfiguration configuration) =>
        JsonConvert.DeserializeObject<TypeChangeConfiguration>(JsonConvert.SerializeObject(configuration))
        ?? throw new InvalidOperationException("No se pudo preparar la configuración.");

    private Task<T> Enqueue<T>(Func<T> operation)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_disposed || !IsAvailable)
        {
            completion.SetException(new InvalidOperationException("Activa el proyecto «" + DocumentTitle + "» para usar esta ventana."));
            return completion.Task;
        }
        if (_pending != null || _executing)
        {
            completion.SetException(new InvalidOperationException("Espera a que termine la operación en curso."));
            return completion.Task;
        }
        int revision = _revision;
        _reject = error => completion.TrySetException(error);
        _pending = () =>
        {
            if (revision != _revision)
                throw new InvalidOperationException("El modelo o el proyecto activo cambió mientras esperaba. Vuelve a ejecutar la operación.");
            completion.TrySetResult(operation());
        };
        try
        {
            var result = _event.Raise();
            if (result != ExternalEventRequest.Accepted)
                throw new InvalidOperationException("Revit no pudo aceptar la solicitud. Termina el comando activo y vuelve a intentarlo.");
        }
        catch (Exception error)
        {
            _pending = null;
            _reject = null;
            completion.TrySetException(error);
        }
        return completion.Task;
    }

    public void Execute(UIApplication application)
    {
        var operation = _pending;
        var reject = _reject;
        _pending = null;
        _reject = null;
        if (operation == null) return;
        _executing = true;
        try
        {
            RefreshContext();
            if (_disposed || !IsAvailable) throw new InvalidOperationException("El proyecto de esta ventana ya no está activo.");
            operation();
        }
        catch (Exception error) { reject?.Invoke(error); }
        finally { _executing = false; }
    }

    public string GetName() => _eventName ?? (_usesActiveView ? "Kebimsky · Limpiar etiquetas" : "Kebimsky · Cambiar familias y tipos");

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _reject?.Invoke(new OperationCanceledException("Se cerró la herramienta."));
        _pending = null;
        _reject = null;
        _event.Dispose();
    }
}
