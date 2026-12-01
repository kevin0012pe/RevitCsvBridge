using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Binding = System.Windows.Data.Binding;
using Kebimsky.ViewModels;

namespace Kebimsky.Views;

/// <summary>Resizable, non-modal preview of the CSV sample produced by the export view model.</summary>
public sealed partial class ExportPreviewWindow
{
    private static readonly BooleanToVisibilityConverter VisibleWhenTrue = new();

    public ExportPreviewWindow(RevitCsvBridgeViewModel viewModel)
    {
        WpfWindowResources.Initialize(this, InitializeComponent, "views/exportpreviewwindow.xaml");
        DataContext = viewModel;
    }

    private void OnAutoGeneratingColumn(object sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        string name = e.PropertyName;
        // Column headers treat "_" as an access key, so "__UniqueId" would show as "_UniqueId".
        e.Column.Header = new TextBlock { Text = name };
        e.Column.SortMemberPath = name;
        e.Column.MaxWidth = 420;
        // Generated bindings use the header as a property path, which breaks with dots, slashes or brackets.
        if (e.Column is DataGridBoundColumn bound)
            bound.Binding = new Binding { Path = new PropertyPath("[" + EscapeIndexer(name) + "]"), Mode = BindingMode.OneWay };
        if (name.StartsWith("__", System.StringComparison.Ordinal))
            BindingOperations.SetBinding(e.Column, DataGridColumn.VisibilityProperty,
                new Binding(nameof(RevitCsvBridgeViewModel.ShowTechnicalColumns)) { Source = DataContext, Converter = VisibleWhenTrue });
    }

    internal static string EscapeIndexer(string name)
    {
        var text = new StringBuilder(name.Length + 4);
        foreach (char c in name)
        {
            if (c == '^' || c == ']' || c == '[' || c == ',') text.Append('^');
            text.Append(c);
        }
        return text.ToString();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
