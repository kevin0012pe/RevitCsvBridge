using System;
using System.Threading.Tasks;

namespace Kebimsky.ViewModels;

/// <summary>
///     Runs model work where the Revit API allows it. The modeless tool sends it through an ExternalEvent;
///     tests and simulated gateways run it immediately.
/// </summary>
public interface IGatewayDispatcher
{
    Task<T> RunAsync<T>(Func<T> work);
}

/// <summary>Runs the work synchronously and returns a completed task.</summary>
public sealed class ImmediateGatewayDispatcher : IGatewayDispatcher
{
    public static readonly ImmediateGatewayDispatcher Instance = new();

    public Task<T> RunAsync<T>(Func<T> work)
    {
        try { return Task.FromResult(work()); }
        catch (Exception error)
        {
            var failed = new TaskCompletionSource<T>();
            failed.SetException(error);
            return failed.Task;
        }
    }
}
