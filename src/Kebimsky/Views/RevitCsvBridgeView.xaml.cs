using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Input;
using Kebimsky.ViewModels;

namespace Kebimsky.Views;

/// <summary>
///     Represents the add-in window.
/// </summary>
public sealed partial class RevitCsvBridgeView
{
    /// <summary>Per-user file with the window size, divider positions and text size. Tests point it elsewhere.</summary>
    internal static string LayoutPath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kebimsky", "Layouts", "parametros-csv.txt");

    private readonly RevitCsvBridgeViewModel? _viewModel;
    private bool _shown;

    /// <summary>
    ///     Initializes a new instance of the <see cref="RevitCsvBridgeView" /> class.
    /// </summary>
    /// <param name="viewModel">The view model associated with the window.</param>
    public RevitCsvBridgeView(RevitCsvBridgeViewModel viewModel)
    {
        WpfWindowResources.Initialize(this, InitializeComponent, "views/revitcsvbridgeview.xaml");
        // Register these keys with the view model types from this assembly's load context.
        Resources.Add(new DataTemplateKey(typeof(GroupEditor)), Resources["GroupEditorTemplate"]);
        Resources.Add(new DataTemplateKey(typeof(ConditionEditor)), Resources["ConditionEditorTemplate"]);
        DataContext = viewModel;
        _viewModel = viewModel;
        // The WPF load test builds the window without a view model.
        if (viewModel != null) viewModel.ExportPreviewRequested += (_, _) => ShowPreviewWindow(viewModel);
        if (viewModel != null) viewModel.ColumnSelectionRequested += (_, _) => ShowColumnSelection(viewModel);
        PreviewMouseWheel += OnPreviewMouseWheel;
        ContentRendered += (_, _) => _shown = true;
        Closing += (_, _) => { if (_shown) SaveLayout(); };
        Closed += (_, _) => _previewWindow?.Close();
        LoadLayout();
    }

    private ExportPreviewWindow? _previewWindow;
    private bool _syncingColumnSelection;

    private void OnColumnsSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_syncingColumnSelection || _viewModel == null || !ReferenceEquals(e.OriginalSource, ColumnsGrid)) return;
        _viewModel.SetSelectedColumns(ColumnsGrid.SelectedItems.OfType<ColumnEditor>());
    }

    /// <summary>Shows the view model's selected columns in the grid, for example after moving several rows.</summary>
    private void ShowColumnSelection(RevitCsvBridgeViewModel viewModel)
    {
        _syncingColumnSelection = true;
        try
        {
            ColumnsGrid.SelectedItems.Clear();
            foreach (var column in viewModel.SelectedColumns) ColumnsGrid.SelectedItems.Add(column);
            if (viewModel.SelectedColumns.Count > 0) ColumnsGrid.ScrollIntoView(viewModel.SelectedColumns[0]);
        }
        finally { _syncingColumnSelection = false; }
    }

    /// <summary>Opens the preview window once; later requests refresh and focus the same window.</summary>
    internal ExportPreviewWindow ShowPreviewWindow(RevitCsvBridgeViewModel viewModel)
    {
        if (_previewWindow != null)
        {
            if (_previewWindow.WindowState == WindowState.Minimized) _previewWindow.WindowState = WindowState.Normal;
            _previewWindow.Activate();
            return _previewWindow;
        }
        _previewWindow = new ExportPreviewWindow(viewModel);
        // Owner keeps the preview above the tool window; WPF only allows it once this window has been shown.
        if (IsVisible) _previewWindow.Owner = this;
        else _previewWindow.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _previewWindow.Closed += (_, _) => _previewWindow = null;
        _previewWindow.Show();
        return _previewWindow;
    }

    /// <summary>Ctrl + mouse wheel changes the text size of the window.</summary>
    internal static void HandleZoomWheel(RevitCsvBridgeViewModel? viewModel, MouseWheelEventArgs e)
    {
        if (viewModel == null || (Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        viewModel.StepTextScale(e.Delta > 0 ? 1 : -1);
        e.Handled = true;
    }

    private void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e) => HandleZoomWheel(_viewModel, e);

    private void LoadLayout()
    {
        Dictionary<string, double> values;
        try
        {
            if (!File.Exists(LayoutPath)) return;
            values = File.ReadAllLines(LayoutPath, Encoding.UTF8)
                .Select(line => line.Split(new[] { '=' }, 2))
                .Where(parts => parts.Length == 2 && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                .GroupBy(parts => parts[0].Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => double.Parse(group.Last()[1], CultureInfo.InvariantCulture), StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { return; }

        bool Read(string key, double min, double max, out double value) =>
            values.TryGetValue(key, out value) && !double.IsNaN(value) && value >= min && value <= max;

        var area = SystemParameters.WorkArea;
        if (Read("WindowWidth", MinWidth, area.Width + 20, out var width)) Width = width;
        if (Read("WindowHeight", MinHeight, area.Height + 20, out var height)) Height = height;
        if (Read("Maximized", 1, 1, out _)) WindowState = WindowState.Maximized;
        if (_viewModel != null && Read("TextScale", 0.5, 2, out var scale)) _viewModel.TextScale = scale;
        if (Read("LeftColumn", LeftColumn.MinWidth, LeftColumn.MaxWidth, out var left)) LeftColumn.Width = new GridLength(left);
        if (Read("SourcesRow", SourcesRow.MinHeight, 2000, out var sources)) SourcesRow.Height = new GridLength(sources);
        if (Read("TopRow", 1, 100000, out var top) && Read("FiltersRow", 1, 100000, out var filters))
        {
            TopRow.Height = new GridLength(top, GridUnitType.Star);
            FiltersRow.Height = new GridLength(filters, GridUnitType.Star);
        }
        if (Read("ParametersColumn", 1, 100000, out var parameters) && Read("CsvColumnsColumn", 1, 100000, out var columns))
        {
            ParametersColumn.Width = new GridLength(parameters, GridUnitType.Star);
            CsvColumnsColumn.Width = new GridLength(columns, GridUnitType.Star);
        }
    }

    private void SaveLayout()
    {
        var bounds = WindowState == WindowState.Normal ? new Size(ActualWidth, ActualHeight) : RestoreBounds.Size;
        var values = new List<(string Key, double Value)>
        {
            ("WindowWidth", bounds.Width), ("WindowHeight", bounds.Height),
            ("Maximized", WindowState == WindowState.Maximized ? 1 : 0),
            ("TextScale", _viewModel?.TextScale ?? 1),
            ("LeftColumn", LeftColumn.ActualWidth), ("SourcesRow", SourcesRow.ActualHeight),
            // Star rows and columns keep their proportion when the window size changes.
            ("TopRow", TopRow.ActualHeight), ("FiltersRow", FiltersRow.ActualHeight),
            ("ParametersColumn", ParametersColumn.ActualWidth), ("CsvColumnsColumn", CsvColumnsColumn.ActualWidth)
        };
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LayoutPath)!);
            File.WriteAllLines(LayoutPath, values.Where(v => !double.IsNaN(v.Value) && !double.IsInfinity(v.Value) && v.Value >= 0)
                .Select(v => v.Key + "=" + v.Value.ToString("R", CultureInfo.InvariantCulture)), new UTF8Encoding(false));
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
        {
            // The layout is a convenience; failing to save it must not interrupt closing the tool.
        }
    }
}
