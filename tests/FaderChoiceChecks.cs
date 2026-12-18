using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Sc3Mixer;
using static Logic;

internal static class FaderChoiceChecks
{
    internal static void Run(Profile profile, Reading k3, Action<Window, string> render)
    {
        var current = profile with { HoldMask = 6 };
        var settings = new SettingsWindow(current, launch: new LaunchOptions(true, true));
        Verify(settings.AutoStart.IsChecked == true && settings.CloseToTray.IsChecked == true,
            "global launch preferences are loaded together with the selected profile");
        settings.Update(k3);
        var rows = settings.JackChoices.Children.Cast<FaderChoice>().ToArray();
        Verify(rows.Select(r => r.Title.Text).SequenceEqual(["MIC", "LINE IN", "HEADPHONE", "LINE OUT"]) &&
            rows.Select(r => r.Hold).SequenceEqual([true, false, true, false]) && settings.Result.HoldMask == 6,
            "K3 destinations reflect the physical order and existing USB mask");
        Verify((string)rows[2].WindowsOnly.Content == "Только «Музыка»" &&
            (string)rows[2].WithDevice.Content == "«Музыка» + наушники" &&
            rows.All(row => row.Details.Visibility == Visibility.Collapsed && row.Feedback.Visibility == Visibility.Collapsed),
            "plain channel and device choices without technical readouts in normal mode");
        settings.DeckPage.IsChecked = true;
        render(settings, "settings-k3");
        settings.ShowLevels.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Verify(rows[2].Details.Visibility == Visibility.Visible && rows[2].Details.Text.Contains("24") &&
            rows[2].Details.Text.Contains("SC3 8") && settings.Result == current,
            "expanded levels distinguish physical position from actual gain without changing the saved choice");

        rows[2].WithDevice.IsChecked = true;
        Verify(!rows[2].Hold && settings.Result.HoldMask == 2 && current.HoldMask == 6 && rows[2].Feedback.Text.Contains("После сохранения"),
            "selecting Windows plus headphones stages only the headphone change and explains when it applies");
        var released = k3 with { Extension = k3.Extension! with { Jacks = k3.Extension.Jacks! with { Held = 2 } } };
        var pickup = new SettingsWindow(settings.Result);
        pickup.Update(released);
        var phones = (FaderChoice)pickup.JackChoices.Children[2];
        Verify(AutomationProperties.GetHelpText(phones.WithDevice).Contains("с 24 до 8") && phones.Feedback.Text.Contains("опусти"),
            "pickup after applying the change follows actual device feedback and shows direction");
        pickup.ShowLevels.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        pickup.DeckPage.IsChecked = true;
        pickup.Height = 1000;
        render(pickup, "settings-levels");
        pickup.Update(released with { Slots = [15, 16, 5, 13] });
        Verify(phones.Feedback.Text.Contains("подними"), "pickup advises raising a lower physical fader");
        pickup.Update(released with { Slots = [15, 16, 8, 13] });
        Verify(phones.Feedback.Visibility == Visibility.Collapsed, "pickup instruction disappears at the target");
        settings.SourceChoice.SelectedIndex = 3;
        Verify(!settings.JackChoices.IsEnabled && settings.Result.HoldMask == 2 &&
            rows.All(row => row.Feedback.Visibility == Visibility.Collapsed && row.Details.Visibility == Visibility.Collapsed),
            "screen mode suspends jack controls without losing choices");
        var alternate = profile.Change(0, profile.Channels[0] with { Slot = 2, Title = "Стрим" });
        alternate = alternate.Change(3, alternate.Channels[3] with { Enabled = false });
        var moved = new SettingsWindow(alternate);
        moved.Update(k3);
        var movedRows = moved.JackChoices.Children.Cast<FaderChoice>().ToArray();
        Verify((string)movedRows[2].WindowsOnly.Content == "Только «Стрим»" &&
            (string)movedRows[3].WithDevice.Content == "Только линейный выход" &&
            (string)movedRows[3].WindowsOnly.Content == "Без действия",
            "destinations use the mapped channel and reflect disabled Windows routing");
        Verify(movedRows[2].Feedback.Text.Contains("не подтвердил"), "unconfirmed hardware choice is not presented as active");
        moved.Update(Reading.Offline("offline"));
        Verify(moved.ShowLevels.Visibility == Visibility.Collapsed && moved.JackHint.Text.Contains("K3"),
            "disconnected state keeps choices editable without showing stale measurements");

        var all = new SettingsWindow(profile with { HoldMask = 15 }, launch: new LaunchOptions(true, true)) { Height = 714 };
        all.Update(k3 with { Extension = k3.Extension with { Jacks = k3.Extension.Jacks with { Held = 15 } } });
        all.DeckPage.IsChecked = true;
        render(all, "settings-all");
        Verify(all.DeckView.ScrollableHeight == 0, "all four fader assignments fit on the SC3 tab");
        var options = all.JackChoices.Children.Cast<FaderChoice>().ToArray();
        foreach (int mask in Enumerable.Range(0, 16))
        {
            foreach (var (row, slot) in options.Zip(Sc3Mixer.Binding.PhysicalOrder))
                ((mask & (1 << slot)) != 0 ? row.WindowsOnly : row.WithDevice).IsChecked = true;
            if (all.Result.HoldMask != mask) throw new Exception("Fader option mask mismatch");
        }
        Verify(true, "all 16 combinations stay independent");
    }
}
