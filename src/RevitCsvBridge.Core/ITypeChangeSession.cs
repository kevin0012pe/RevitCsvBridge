using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace RevitCsvBridge.Core
{
    /// <summary>A document-bound session. Implementations marshal model access to Revit's API context.</summary>
    public interface ITypeChangeSession : IDisposable
    {
        string DocumentTitle { get; }
        bool IsAvailable { get; }
        event EventHandler ContextChanged;
        event EventHandler PreviewInvalidated;
        Task<List<ElementTypeChoice>> GetTypesAsync();
        /// <summary>Views and sheets for the "marked views" scope; views selected in Revit come pre-marked.</summary>
        Task<List<TypeChangeViewChoice>> GetViewsAsync();
        Task<List<ElementOperationRow>> PreviewAsync(TypeChangeConfiguration configuration);
        Task<int> ApplyAsync(TypeChangeConfiguration configuration, IList<ElementOperationRow> rows);
        Task<ElementTypeChoice> PickTypeAsync();
        Task LocateAsync(string uniqueId);
    }
}
