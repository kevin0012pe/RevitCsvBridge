using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using RevitCsvBridge.Core;

namespace Kebimsky.Views;

/// <summary>Small modeless window: two distances in meters, saved displacements and «Mover selección».</summary>
public partial class MoveElementsWindow : Window
{
    private static readonly Brush Neutral = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x53, 0x6C, 0x7C));
    private static readonly Brush Problem = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xA5, 0x3E, 0x36));
    private readonly IMoveSession _session;
    private readonly string _storePath;
    private MoveOffsetConfiguration _configuration = new();
    private bool _loading = true;
    private bool _busy;
    private bool _closed;

    internal static string DefaultStorePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kebimsky", "Mover", "desplazamientos.json");

    public MoveElementsWindow(IMoveSession session) : this(session, DefaultStorePath) { }

    internal MoveElementsWindow(IMoveSession session, string storePath)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _storePath = storePath ?? throw new ArgumentNullException(nameof(storePath));
        WpfWindowResources.Initialize(this, InitializeComponent, "views/moveelementswindow.xaml");
        string? loadError = null;
        try { if (File.Exists(_storePath)) _configuration = MoveOffsetStore.Load(_storePath); }
        catch (Exception error)
        {
            Diagnostics.Write("Mover elementos: configuración guardada", error);
            loadError = "No se pudo leer la configuración guardada y se usan los valores iniciales: " + error.Message;
        }
        ShowValues(_configuration.Horizontal, _configuration.Vertical);
        RebuildPresets(null);
        _loading = false;
        _session.ContextChanged += SessionContextChanged;
        Closed += WindowClosed;
        RefreshControls();
        if (loadError != null) SetStatus(loadError, true);
        else SetStatus("Selecciona elementos en Revit y pulsa «Mover selección».", false);
    }

    private void ShowValues(double horizontal, double vertical)
    {
        bool loading = _loading;
        _loading = true;
        HorizontalBox.Text = MoveOffsetStore.FormatMeters(horizontal);
        VerticalBox.Text = MoveOffsetStore.FormatMeters(vertical);
        _loading = loading;
    }

    private bool TryReadValues(out double horizontal, out double vertical, out string problem)
    {
        horizontal = vertical = 0; problem = "";
        try
        {
            horizontal = MoveOffsetStore.ParseMeters(HorizontalBox.Text, "Horizontal");
            vertical = MoveOffsetStore.ParseMeters(VerticalBox.Text, "Vertical");
            return true;
        }
        catch (Exception error) { problem = error.Message; return false; }
    }

    private void RebuildPresets(string? selectName)
    {
        bool loading = _loading;
        _loading = true;
        var items = _configuration.Presets.OrderBy(preset => preset.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(preset => new PresetItem(preset)).ToList();
        PresetList.ItemsSource = items;
        PresetList.SelectedItem = selectName == null ? null
            : items.FirstOrDefault(item => string.Equals(item.Preset.Name, selectName, StringComparison.OrdinalIgnoreCase));
        _loading = loading;
    }

    private void OffsetTextChanged(object sender, TextChangedEventArgs e) { if (!_loading) RefreshControls(); }
    private void NameTextChanged(object sender, TextChangedEventArgs e) { if (!_loading) RefreshControls(); }

    private void PresetSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || PresetList.SelectedItem is not PresetItem item) { if (!_loading) RefreshControls(); return; }
        _loading = true;
        NameBox.Text = item.Preset.Name;
        _loading = false;
        ShowValues(item.Preset.Horizontal, item.Preset.Vertical);
        // The last displacement loaded is the default next time, even without moving anything.
        RememberCurrent();
        RefreshControls();
        SetStatus("Cargado «" + item.Preset.Name + "».", false);
    }

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!TryReadValues(out double horizontal, out double vertical, out string problem)) throw new FormatException(problem);
            string name = NameBox.Text.Trim();
            bool existed = _configuration.Presets.Any(preset => string.Equals(preset.Name, name, StringComparison.OrdinalIgnoreCase));
            if (existed && !SkipQuestions && MessageBox.Show(this, "Ya existe «" + name + "». ¿Reemplazar sus valores?", "Kebimsky · Mover elementos",
                    MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            MoveOffsetStore.Put(_configuration, name, horizontal, vertical);
            _configuration.Horizontal = horizontal; _configuration.Vertical = vertical;
            Persist();
            RebuildPresets(name);
            RefreshControls();
            SetStatus((existed ? "Actualizado «" : "Guardado «") + name + "»: " + MoveOffsetStore.Describe(horizontal, vertical) + ".", false);
        }
        catch (Exception error) { ShowError(error); }
    }

    private void DeleteClick(object sender, RoutedEventArgs e)
    {
        if (PresetList.SelectedItem is not PresetItem item) return;
        try
        {
            if (!SkipQuestions && MessageBox.Show(this, "¿Eliminar el desplazamiento guardado «" + item.Preset.Name + "»?", "Kebimsky · Mover elementos",
                    MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            _configuration.Presets.Remove(item.Preset);
            Persist();
            RebuildPresets(null);
            RefreshControls();
            SetStatus("Eliminado «" + item.Preset.Name + "». Los valores de arriba no cambian.", false);
        }
        catch (Exception error) { ShowError(error); }
    }

    private void ImportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Importar desplazamientos", Filter = "Configuración JSON (*.json)|*.json", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) ImportFrom(dialog.FileName);
    }

    internal void ImportFrom(string path)
    {
        try
        {
            var imported = MoveOffsetStore.Load(path);
            int count = MoveOffsetStore.Merge(_configuration, imported);
            Persist();
            ShowValues(_configuration.Horizontal, _configuration.Vertical);
            RebuildPresets(null);
            RefreshControls();
            SetStatus("Importado: " + count + " desplazamientos guardados (los de igual nombre se reemplazaron) y valores actuales " +
                MoveOffsetStore.FormatMeters(_configuration.Horizontal) + "; " + MoveOffsetStore.FormatMeters(_configuration.Vertical) + ".", false);
        }
        catch (Exception error) { ShowError(error); }
    }

    private void ExportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Exportar desplazamientos", Filter = "Configuración JSON (*.json)|*.json", FileName = "Kebimsky-mover.json",
            AddExtension = true, DefaultExt = ".json", OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) == true) ExportTo(dialog.FileName);
    }

    internal void ExportTo(string path)
    {
        try
        {
            if (!TryReadValues(out double horizontal, out double vertical, out string problem)) throw new FormatException(problem);
            _configuration.Horizontal = horizontal; _configuration.Vertical = vertical;
            MoveOffsetStore.Save(path, _configuration);
            Persist();
            SetStatus("Exportado a " + path + ": valores actuales y " + _configuration.Presets.Count + " desplazamientos guardados.", false);
        }
        catch (Exception error) { ShowError(error); }
    }

    private async void MoveClick(object sender, RoutedEventArgs e)
    {
        if (_busy || !_session.IsAvailable) return;
        if (!TryReadValues(out double horizontal, out double vertical, out string problem)) { SetStatus(problem, true); return; }
        try { MoveOffsetStore.ValidateOffset(horizontal, vertical); }
        catch (Exception error) { SetStatus(error.Message, true); return; }
        SetBusy(true);
        SetStatus("Moviendo la selección…", false);
        try
        {
            var result = await _session.MoveAsync(horizontal, vertical);
            if (_closed) return;
            _configuration.Horizontal = horizontal; _configuration.Vertical = vertical;
            string saved = "";
            try { Persist(); }
            catch (Exception error) { Diagnostics.Write("Mover elementos: guardar", error); saved = " No se pudo guardar la configuración: " + error.Message; }
            string skipped = result.Skipped.Count > 0 ? " No se movieron: " + string.Join("; ", result.Skipped) + "." : "";
            SetStatus((result.Moved == 1 ? "Se movió 1 elemento " : "Se movieron " + result.Moved + " elementos ") + MoveOffsetStore.Describe(horizontal, vertical) +
                " en «" + result.View + "»." + skipped + " Ctrl+Z en Revit lo deshace." + saved, skipped.Length > 0 || saved.Length > 0);
        }
        catch (Exception error) { if (!_closed) ShowError(error); }
        finally { if (!_closed) SetBusy(false); }
    }

    /// <summary>Keeps the values on screen as the default for the next session, when they are valid.</summary>
    private void RememberCurrent()
    {
        if (!TryReadValues(out double horizontal, out double vertical, out _)) return;
        if (horizontal == _configuration.Horizontal && vertical == _configuration.Vertical) return;
        _configuration.Horizontal = horizontal; _configuration.Vertical = vertical;
        try { Persist(); }
        catch (Exception error) { Diagnostics.Write("Mover elementos: guardar", error); }
    }

    private void Persist()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_storePath)!);
        MoveOffsetStore.Save(_storePath, _configuration);
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        RefreshControls();
    }

    private void RefreshControls()
    {
        bool available = _session.IsAvailable;
        ContextText.Text = available
            ? "Vista activa · " + _session.DocumentTitle
            : "Activa el proyecto «" + _session.DocumentTitle + "» para mover sus elementos, o cierra y abre de nuevo esta ventana en el proyecto actual.";
        bool valid = TryReadValues(out double horizontal, out double vertical, out string problem);
        bool nonZero = valid && (horizontal != 0 || vertical != 0);
        SummaryText.Text = !valid ? problem : nonZero ? "Mueve " + MoveOffsetStore.Describe(horizontal, vertical) + ", como se ve en pantalla." : "Indica una distancia distinta de 0.";
        SummaryText.Foreground = valid && nonZero ? Foreground : Problem;
        OffsetPanel.IsEnabled = !_busy;
        PresetPanel.IsEnabled = !_busy;
        MoveButton.IsEnabled = !_busy && available && nonZero;
        SaveButton.IsEnabled = valid && NameBox.Text.Trim().Length > 0;
        DeleteButton.IsEnabled = PresetList.SelectedItem != null;
    }

    private void SessionContextChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => SessionContextChanged(sender, e)));
            return;
        }
        if (!_closed) RefreshControls();
    }

    private void WindowClosed(object? sender, EventArgs e)
    {
        _closed = true;
        _session.ContextChanged -= SessionContextChanged;
        RememberCurrent();
        _session.Dispose();
    }

    private void SetStatus(string text, bool problem)
    {
        StatusText.Text = text;
        StatusText.Foreground = problem ? Problem : Neutral;
    }

    private void ShowError(Exception error)
    {
        Diagnostics.Write("Mover elementos", error);
        SetStatus(error.Message, true);
    }

    /// <summary>Set by the interface checks to answer the replace/delete questions without a dialog.</summary>
    internal static bool SkipQuestions { get; set; }

    private sealed class PresetItem
    {
        public PresetItem(MoveOffsetPreset preset) { Preset = preset; }
        public MoveOffsetPreset Preset { get; }
        public string Label => Preset.Name + "   (" + MoveOffsetStore.FormatMeters(Preset.Horizontal) + "; " + MoveOffsetStore.FormatMeters(Preset.Vertical) + ")";
    }
}
