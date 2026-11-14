using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Kebimsky.Services;
using RevitCsvBridge.Core;

namespace Kebimsky.Views;

public partial class RoomTagCleanupWindow : Window
{
    private readonly ElementToolsService _service;
    private List<ElementOperationRow> _rows = new();
    private bool _initializing = true;
    private bool _previewValid;

    public RoomTagCleanupWindow(ElementToolsService service)
    {
        _service = service;
        InitializeComponent();
        _initializing = false;
    }

    private RoomTagCleanupOptions ReadOptions() => new()
    {
        OnlyQuestionMarks = OnlyQuestionBox.IsChecked == true,
        ContainsQuestionMark = ContainsQuestionBox.IsChecked == true,
        Orphaned = OrphanedBox.IsChecked == true,
        MissingRoom = MissingRoomBox.IsChecked == true
    };

    private void OptionsChanged(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        _previewValid = false;
        ApplyButton.IsEnabled = false;
        _rows = new List<ElementOperationRow>();
        PreviewGrid.ItemsSource = null;
        StatusText.Text = "Los criterios cambiaron. Analiza de nuevo las etiquetas antes de eliminar.";
    }

    private void PreviewClick(object sender, RoutedEventArgs e)
    {
        _previewValid = false;
        ApplyButton.IsEnabled = false;
        _rows = new List<ElementOperationRow>();
        PreviewGrid.ItemsSource = null;
        try
        {
            var options = ReadOptions();
            if (!options.OnlyQuestionMarks && !options.ContainsQuestionMark && !options.Orphaned && !options.MissingRoom)
                throw new InvalidOperationException("Selecciona al menos un motivo de detección.");
            _rows = _service.PreviewCleanup(options);
            PreviewGrid.ItemsSource = _rows;
            _previewValid = true;
            ApplyButton.IsEnabled = _rows.Any(row => row.Status == "Por eliminar");
            StatusText.Text = $"{_rows.Count} etiquetas analizadas · {_rows.Count(row => row.Status == "Por eliminar")} por eliminar. Revisa los motivos y la selección.";
        }
        catch (Exception error) { ShowError(error); }
    }

    private void ApplyClick(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (!_previewValid) return;
        var count = _rows.Count(row => row.Selected && row.Status == "Por eliminar");
        if (count == 0) { StatusText.Text = "Marca al menos una fila con estado «Por eliminar»."; return; }
        if (MessageBox.Show(this, $"Se eliminarán {count} etiquetas de habitaciones de la vista activa.\n\n¿Eliminar las etiquetas seleccionadas?", "Kebimsky · Confirmar eliminación", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            var deleted = _service.ApplyCleanup(ReadOptions(), _rows);
            _previewValid = false;
            ApplyButton.IsEnabled = false;
            PreviewGrid.Items.Refresh();
            StatusText.Text = $"Se eliminaron {deleted} etiquetas. Puedes deshacer la operación desde Revit. Analiza de nuevo para continuar.";
        }
        catch (Exception error)
        {
            _previewValid = false;
            ApplyButton.IsEnabled = false;
            ShowError(error);
        }
    }

    private void SelectAllClick(object sender, RoutedEventArgs e) => SelectRows(true);
    private void SelectNoneClick(object sender, RoutedEventArgs e) => SelectRows(false);
    private void SelectRows(bool selected)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        foreach (var row in _rows) row.Selected = selected && row.Status == "Por eliminar";
        PreviewGrid.Items.Refresh();
    }

    private void ShowError(Exception error)
    {
        Diagnostics.Write("Limpieza de etiquetas de habitaciones", error);
        StatusText.Text = error.Message;
        MessageBox.Show(this, error.Message, "Kebimsky · Revisar etiquetas", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
