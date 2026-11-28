using System.Windows.Controls;
using System.Windows.Input;
using SpokaPrint.App.ViewModels;

namespace SpokaPrint.App.Views;

/// <summary>Imprimantes du réseau : inventaire (lecture seule), filtres, export, installation, ajout au profil.</summary>
public partial class NetworkView : UserControl
{
    public NetworkView() => InitializeComponent();

    private MainViewModel? Vm => DataContext as MainViewModel;

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Vm is { } vm) vm.SelectedDiscoveredRows = ((DataGrid)sender).SelectedItems.OfType<DiscoveredRow>().ToList();
    }

    /// <summary>Double-clic sur une imprimante : l'installer sur ce poste (assistant, étape « Vérifier »).</summary>
    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not System.Windows.DependencyObject source ||
            ItemsControl.ContainerFromElement((DataGrid)sender, source) is not DataGridRow) return;
        if (Vm is { } vm && vm.InstallDiscoveredCommand.CanExecute(null)) vm.InstallDiscoveredCommand.Execute(null);
    }
}
