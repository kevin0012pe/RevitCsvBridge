using System.Windows;
using Kebimsky.TitleBlocks.ViewModels;

namespace Kebimsky.TitleBlocks.Views;

public partial class TargetPickerWindow : Window
{
    private readonly TargetPickerViewModel _viewModel;

    public TargetPickerWindow(TargetPickerViewModel viewModel)
    {
        _viewModel = viewModel;
        Kebimsky.Views.WpfWindowResources.Initialize(this, InitializeComponent, "titleblocks/views/targetpickerwindow.xaml");
        DataContext = viewModel;
        Loaded += (_, _) => SearchBox.Focus();
    }

    private void ChangeClick(object sender, RoutedEventArgs args)
    {
        if (_viewModel.CanSubmit) DialogResult = true;
    }
}
