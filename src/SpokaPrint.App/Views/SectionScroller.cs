using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace SpokaPrint.App.Views;

/// <summary>Fait défiler une page jusqu'à une section nommée (liens « Aller à », accès depuis l'accueil).</summary>
internal static class SectionScroller
{
    public static void ScrollTo(ScrollViewer scroller, FrameworkElement root, string name)
    {
        if (root.FindName(name) is not FrameworkElement target) return;
        // Après la mise en page (la page vient peut-être de s'afficher).
        scroller.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (scroller.Content is not Visual content || !target.IsVisible) return;
            var top = target.TransformToAncestor(content).Transform(new Point(0, 0)).Y;
            scroller.ScrollToVerticalOffset(Math.Max(0, top - 8));
            target.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First));
        });
    }
}
