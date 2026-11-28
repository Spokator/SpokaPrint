using System.Windows;
using System.Windows.Controls;

namespace SpokaPrint.App.Views;

/// <summary>Déployer sur plusieurs postes : 1. préparer la liste, 2. vérifier et appliquer, 3. automatiser.</summary>
public partial class DeployView : UserControl
{
    public DeployView() => InitializeComponent();

    /// <summary>Section « DeployPrepare », « DeployVerify » ou « DeployAutomate ».</summary>
    public void ScrollToSection(string name) => SectionScroller.ScrollTo(Scroller, Root, name);

    private void OnJump(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string name }) ScrollToSection(name);
    }
}
