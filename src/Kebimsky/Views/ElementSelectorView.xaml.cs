using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using Kebimsky.ViewModels;

namespace Kebimsky.Views;

public sealed partial class ElementSelectorView
{
    private readonly ElementSelectorViewModel _viewModel;
    private readonly Func<SelectionReferenceRequest, SelectionReferenceResolution?> _resolveReference;

    public ElementSelectorView(ElementSelectorViewModel viewModel)
    {
        _viewModel = viewModel;
        _resolveReference = ShowReferenceDialog;
        WpfWindowResources.Initialize(this, InitializeComponent, "views/elementselectorview.xaml");
        // Register keys using the editor types from this add-in's load context.
        Resources.Add(new DataTemplateKey(typeof(GroupEditor)), Resources["GroupEditorTemplate"]);
        Resources.Add(new DataTemplateKey(typeof(ConditionEditor)), Resources["ConditionEditorTemplate"]);
        DataContext = viewModel;
        _viewModel.SelectionApplied += Close;
        _viewModel.ExampleRequested += Close;
        _viewModel.NavigationRequested += Close;
        _viewModel.PreviewRequested += ShowPreview;
        _viewModel.ResolveImportReference = _resolveReference;
    }

    private void ShowPreview(IReadOnlyList<SelectionPreviewRow> rows, int total)
    {
        var panel = new DockPanel { Margin = new Thickness(16) };
        var dialog = CreateDialog("Vista previa de la selección", 720, 485, panel);
        var summary = new TextBlock
        {
            Text = $"{total:N0} elementos únicos",
            FontSize = 18,
            FontWeight = FontWeights.SemiBold
        };
        var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        heading.Children.Add(summary);
        heading.Children.Add(new TextBlock
        {
            Text = "El total cuenta una sola vez cada elemento que aparece en varias vistas.",
            Style = (Style)FindResource("Hint"),
            Margin = new Thickness(0, 4, 0, 0)
        });
        DockPanel.SetDock(heading, Dock.Top);
        panel.Children.Add(heading);

        var table = new DataGrid
        {
            ItemsSource = rows,
            AutoGenerateColumns = false,
            IsReadOnly = true,
            CanUserAddRows = false,
            SelectionMode = DataGridSelectionMode.Single,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            RowHeaderWidth = 0,
            EnableRowVirtualization = true
        };
        AutomationProperties.SetName(table, "Coincidencias por vista y categoría");
        table.Columns.Add(PreviewColumn("Vista", nameof(SelectionPreviewRow.ViewName), 1.4));
        table.Columns.Add(PreviewColumn("Categoría", nameof(SelectionPreviewRow.Category), 1));
        table.Columns.Add(new DataGridTextColumn
        {
            Header = "Cantidad",
            Binding = new System.Windows.Data.Binding(nameof(SelectionPreviewRow.Count)) { StringFormat = "N0" },
            Width = new DataGridLength(94)
        });

        var open = new Button
        {
            Content = "Abrir vista",
            Style = (Style)FindResource("SelectButton"),
            IsDefault = true,
            IsEnabled = false
        };
        long? selectedView = null;
        table.SelectionChanged += (_, _) => open.IsEnabled = (table.SelectedItem as SelectionPreviewRow)?.ViewId != null;
        open.Click += (_, _) =>
        {
            selectedView = (table.SelectedItem as SelectionPreviewRow)?.ViewId;
            if (selectedView.HasValue) dialog.DialogResult = true;
        };
        AddDialogButtons(panel, open, new Button { Content = "Cerrar", IsCancel = true });
        panel.Children.Add(table);
        if (dialog.ShowDialog() == true && selectedView.HasValue)
            _viewModel.OpenPreviewView(selectedView.Value);
    }

    private static DataGridTextColumn PreviewColumn(string header, string property, double width) => new()
    {
        Header = header,
        Binding = new System.Windows.Data.Binding(property),
        Width = new DataGridLength(width, DataGridLengthUnitType.Star)
    };

    private SelectionReferenceResolution? ShowReferenceDialog(SelectionReferenceRequest request)
    {
        var panel = new DockPanel { Margin = new Thickness(16) };
        var dialog = CreateDialog("Resolver referencia", 615, 460, panel);
        var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 9) };
        heading.Children.Add(new TextBlock
        {
            Text = request.GroupName,
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });
        heading.Children.Add(new TextBlock
        {
            Text = request.Description,
            Style = (Style)FindResource("Hint"),
            Margin = new Thickness(0, 4, 0, 12)
        });
        var searchLabel = new Label { Content = "Buscar reemplazo", Padding = new Thickness(0, 0, 0, 4) };
        var search = new TextBox { IsEnabled = request.Choices.Count > 0 };
        searchLabel.Target = search;
        heading.Children.Add(searchLabel);
        heading.Children.Add(search);
        DockPanel.SetDock(heading, Dock.Top);
        panel.Children.Add(heading);

        var choices = new ListCollectionView(request.Choices.ToList());
        var list = new ListBox
        {
            ItemsSource = choices,
            DisplayMemberPath = nameof(SelectionReferenceChoice.Label),
            Style = (Style)FindResource("ChoiceList")
        };
        AutomationProperties.SetLabeledBy(search, searchLabel);
        AutomationProperties.SetName(list, "Referencias disponibles");
        choices.Filter = item => item is SelectionReferenceChoice option &&
            option.Label.IndexOf(search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0;
        search.TextChanged += (_, _) => choices.Refresh();

        var use = new Button
        {
            Content = "Usar reemplazo",
            Style = (Style)FindResource("SelectButton"),
            IsEnabled = false,
            IsDefault = true
        };
        var disable = new Button { Content = "Desactivar grupo" };
        SelectionReferenceResolution? response = null;
        list.SelectionChanged += (_, _) => use.IsEnabled = list.SelectedItem is SelectionReferenceChoice;
        use.Click += (_, _) =>
        {
            if (list.SelectedItem is not SelectionReferenceChoice option) return;
            response = new SelectionReferenceResolution(option.Key);
            dialog.DialogResult = true;
        };
        disable.Click += (_, _) =>
        {
            response = new SelectionReferenceResolution(null);
            dialog.DialogResult = true;
        };
        AddDialogButtons(panel, use, disable, new Button { Content = "Cancelar", IsCancel = true });
        panel.Children.Add(list);
        dialog.Loaded += (_, _) =>
        {
            if (search.IsEnabled) search.Focus();
            else disable.Focus();
        };
        return dialog.ShowDialog() == true ? response : null;
    }

    private Window CreateDialog(string title, double width, double height, DockPanel panel) => new()
    {
        Title = title,
        Owner = this,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        ShowInTaskbar = false,
        Width = Math.Min(width, SystemParameters.WorkArea.Width - 24),
        Height = Math.Min(height, SystemParameters.WorkArea.Height - 24),
        MinWidth = 390,
        MinHeight = 295,
        FontFamily = FontFamily,
        FontSize = FontSize,
        Background = Background,
        Foreground = Foreground,
        Content = panel
    };

    private void AddDialogButtons(DockPanel panel, params Button[] buttons)
    {
        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        DockPanel.SetDock(footer, Dock.Bottom);
        foreach (var button in buttons)
        {
            button.Style ??= (Style)FindResource(typeof(Button));
            button.Margin = new Thickness(6, 0, 0, 0);
            footer.Children.Add(button);
        }
        panel.Children.Add(footer);
    }

    private void BindTolerance(object sender, RoutedEventArgs e)
    {
        var field = (TextBox)sender;
        field.Loaded -= BindTolerance;
        field.SetBinding(TextBox.TextProperty, new System.Windows.Data.Binding(nameof(ConditionEditor.NumericTolerance))
        {
            Converter = ToleranceConverter.Instance,
            UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
        });
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.SelectionApplied -= Close;
        _viewModel.ExampleRequested -= Close;
        _viewModel.NavigationRequested -= Close;
        _viewModel.PreviewRequested -= ShowPreview;
        if (ReferenceEquals(_viewModel.ResolveImportReference, _resolveReference))
            _viewModel.ResolveImportReference = null;
        base.OnClosed(e);
    }

    private sealed class ToleranceConverter : IValueConverter
    {
        internal static readonly ToleranceConverter Instance = new();

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is double tolerance ? tolerance.ToString(CultureInfo.InvariantCulture) : "";

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            double.TryParse(value as string, NumberStyles.Float, CultureInfo.InvariantCulture, out var tolerance)
            ? tolerance : double.NaN;
    }
}
