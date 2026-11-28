using System.Windows;
using System.Windows.Controls;

namespace SpokaPrint.App.Views;

/// <summary>Paramètres : affichage, informations sur ce poste, nettoyage, recherche, sources de pilotes, console, à propos.</summary>
public partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();

    /// <summary>Section « SettingsComputer », « SettingsCleanup », « SettingsNetwork », « SettingsDrivers » ou « SettingsAbout ».</summary>
    public void ScrollToSection(string name) => SectionScroller.ScrollTo(Scroller, Root, name);

    private void OnJump(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string name }) ScrollToSection(name);
    }
}
