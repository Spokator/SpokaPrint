using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SpokaPrint.App.ViewModels;

namespace SpokaPrint.App.Views;

/// <summary>
/// Assistant « Ajouter une imprimante ». Accessibilité : à chaque étape, le focus clavier va au premier élément utile
/// (carte, nom de l'imprimante, bouton du résultat) ; la zone « adresse » reçoit le focus dès qu'elle s'ouvre.
/// </summary>
public partial class AddPrinterView : UserControl
{
    private MainViewModel? _vm;

    public AddPrinterView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as MainViewModel);
    }

    private void Attach(MainViewModel? vm)
    {
        if (_vm is not null) { _vm.PropertyChanged -= OnVmChanged; _vm.ManualFocusRequested -= FocusManual; }
        _vm = vm;
        if (_vm is null) return;
        _vm.PropertyChanged += OnVmChanged;
        _vm.ManualFocusRequested += FocusManual;
    }

    /// <summary>Fait défiler l'étape « Vérifier » jusqu'aux détails techniques (captures).</summary>
    public void ScrollConfirmToEnd() => StepConfirm.ScrollToEnd();

    private void FocusManual() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => ManualBox.Focus());

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!IsVisible || _vm is null) return;
        if (e.PropertyName == nameof(MainViewModel.IsPlanReady) && _vm.IsPlanReady && _vm.WizardStep == MainViewModel.WizardConfirm)
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => NameBox.Focus());
        else if (e.PropertyName == nameof(MainViewModel.InstallOk) && _vm.InstallOk is not null)
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => (_vm.InstallOk == true ? FinishButton : RetryButton).Focus());
        else if (e.PropertyName == nameof(MainViewModel.SearchDone) && _vm.SearchDone && _vm.WizardStep == MainViewModel.WizardChoose)
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => StepChoose.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)));
    }
}
