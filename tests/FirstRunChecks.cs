using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Sc3Mixer;
using static Sc3Mixer.Localization;

internal static class FirstRunChecks
{
    internal static void VerifyFooter(MainWindow window, FrameworkElement control)
    {
        double bottom = control.TranslatePoint(new Point(0, control.ActualHeight), window.TitleBar).Y;
        double footer = window.Connection.TranslatePoint(new Point(), window.TitleBar).Y;
        Logic.Verify(bottom > 0 && bottom < footer && footer + window.Connection.ActualHeight < window.Height,
            "compact page keeps the channel controls and device status in view");
    }

    internal static void Run(Action<Window, string> render)
    {
        var fresh = new MainWindow(Library.Default, firstRun: true);
        var cards = fresh.Cards.Children.OfType<ChannelCard>().ToArray();
        Logic.Verify(fresh.MixerTab.IsChecked == true && cards.Skip(1).All(card =>
            (string)card.ConfigureChannel.Content == Tr("AddApplication")),
            "new users start on the mixer with an explicit way to add apps");
        Logic.Verify(cards.Select(c => AutomationProperties.GetName(c.Mute)).Distinct().Count() == 4,
            "mute controls have distinct accessible names");
        render(fresh, "first-run");
        var compact = new MainWindow(Library.Default, firstRun: true) { Width = 978, Height = 540 };
        render(compact, "first-run-compact");
        var compactButton = ((ChannelCard)compact.Cards.Children[1]).ConfigureChannel;
        VerifyFooter(compact, compactButton);
        Logic.Verify((string)compactButton.Content == Tr("Add") &&
            AutomationProperties.GetName(compactButton).Contains(Tr("AddApplication")),
            "compact buttons retain the full action in their accessible name");

        var dialog = new RoutingWindow(Profile.Default, [], []);
        var panel = (DockPanel)dialog.Content;
        var scroll = panel.Children.OfType<ScrollViewer>().Single();
        var rows = (StackPanel)scroll.Content;
        var empty = (TextBlock)rows.Children[0];
        Logic.Verify(empty.Visibility == Visibility.Visible && !string.IsNullOrEmpty(empty.Text),
            "empty routing table explains how to add an application");
        render(dialog, "routes-empty");
        dialog.RefreshApps(["one.exe"], [], null);
        var first = (DockPanel)rows.Children[1];
        var cells = (UniformGrid)first.Children[1];
        var button = (RadioButton)cells.Children[2];
        button.IsChecked = true;
        dialog.RefreshApps(["two.exe", "ONE.exe"], [], null);
        dialog.RefreshApps(["two.exe"], [], null);
        Logic.Verify(empty.Visibility == Visibility.Collapsed && rows.Children.Count == 3 && button.IsChecked == true &&
            AutomationProperties.GetName(button).Contains("one.exe") &&
            dialog.BuildProfile().Match("one.exe", "") == 2, "routing refresh keeps focusable rows and unsaved assignments");
    }
}
