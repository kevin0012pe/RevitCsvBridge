using System;
using System.Threading.Tasks;
using System.Windows.Threading;
using Autodesk.Revit.UI;
using Kebimsky.ViewModels;

namespace Kebimsky.Services;

/// <summary>
///     Sends the modeless CSV window's model work to Revit through one ExternalEvent, one request at a time.
///     Revit runs the work on its main thread when it is idle, so the window never blocks Revit.
/// </summary>
internal sealed class RevitGatewayDispatcher : IGatewayDispatcher, IExternalEventHandler, IDisposable
{
    private readonly ExternalEvent _event;
    private readonly Dispatcher _ui;
    private Action? _pending;
    private Action<Exception>? _reject;
    private bool _executing;
    private bool _disposed;

    // Create on the Revit API thread (inside an external command).
    public RevitGatewayDispatcher()
    {
        _ui = Dispatcher.CurrentDispatcher;
        _event = ExternalEvent.Create(this);
    }

    public Task<T> RunAsync<T>(Func<T> work)
    {
        // The result is handed back through the window's WPF dispatcher, so the view model always continues on
        // the UI thread after Execute returns, even when no synchronization context was captured.
        var completion = new TaskCompletionSource<T>();
        if (_disposed)
        {
            completion.SetException(new InvalidOperationException("La ventana de Parámetros CSV se cerró."));
            return completion.Task;
        }
        if (_pending != null || _executing)
        {
            completion.SetException(new InvalidOperationException("Espere a que Revit termine la operación en curso."));
            return completion.Task;
        }
        _reject = error => completion.TrySetException(error);
        _pending = () =>
        {
            Action finish;
            try { var result = work(); finish = () => completion.TrySetResult(result); }
            catch (Exception error) { finish = () => completion.TrySetException(error); }
            _ui.BeginInvoke(finish);
        };
        try
        {
            var result = _event.Raise();
            if (result != ExternalEventRequest.Accepted)
                throw new InvalidOperationException("Revit no pudo aceptar la solicitud (" + result + "). Termine el comando activo y vuelva a intentarlo.");
        }
        catch (Exception error)
        {
            _pending = null; _reject = null;
            completion.TrySetException(error);
        }
        return completion.Task;
    }

    public void Execute(UIApplication application)
    {
        var operation = _pending;
        _pending = null; _reject = null;
        if (operation == null || _disposed) return;
        _executing = true;
        try { operation(); }
        finally { _executing = false; }
    }

    public string GetName() => "Kebimsky · Parámetros CSV";

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var reject = _reject;
        _pending = null; _reject = null;
        reject?.Invoke(new InvalidOperationException("La ventana de Parámetros CSV se cerró antes de que Revit procesara la solicitud."));
        _event.Dispose();
    }
}
