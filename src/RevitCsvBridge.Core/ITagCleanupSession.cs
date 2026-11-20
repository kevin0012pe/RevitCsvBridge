using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;

namespace RevitCsvBridge.Core
{
    public interface ITagCleanupSession : IDisposable
    {
        string DocumentTitle { get; }
        bool IsAvailable { get; }
        event EventHandler ContextChanged;
        event EventHandler PreviewInvalidated;
        Task<List<ElementTypeChoice>> GetTypesAsync();
        Task<List<TagCleanupRow>> PreviewAsync(CleanupRuleConfiguration configuration);
        Task<int> ApplyAsync(CleanupRuleConfiguration configuration, IList<TagCleanupRow> rows);
        Task LocateAsync(string uniqueId);
    }

    public sealed class TagCleanupRow : INotifyPropertyChanged
    {
        private bool _selected;

        public event PropertyChangedEventHandler PropertyChanged;

        public bool Selected
        {
            get => _selected;
            set
            {
                if (_selected == value) return;
                _selected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Selected)));
            }
        }

        public bool CanDelete { get; set; }
        public string Id { get; set; } = "";
        public string UniqueId { get; set; } = "";
        public string Category { get; set; } = "";
        public string ElementName { get; set; } = "";
        public string Source { get; set; } = "";
        public string Target { get; set; } = "";
        public string Origin { get; set; } = "";
        public string RoomName { get; set; } = "";
        public string RoomNumber { get; set; } = "";
        public string Rule { get; set; } = "";
        public string Status { get; set; } = "";
        public string Reason { get; set; } = "";
    }
}
