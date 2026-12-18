using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Sc3Mixer;

public partial class LightingPage
{
    internal MeterMode LayoutChoice { get; private set; }
    internal bool EditingMeters => MetersTab.IsChecked == true;
    internal MeterSource SourceChoice => (MeterSource)Math.Max(0, SourceBox.SelectedIndex);
    internal int FullScaleChoice => FollowVolume.IsChecked == true ? (int)FullScale.Value : 0;
    private bool ShowsOutput => LayoutChoice is not (MeterMode.Off or MeterMode.MirrorInput or MeterMode.InputOnly);
    internal bool NeedsHostSupport => SourceChoice != MeterSource.Device &&
        (!profile.Mode.SupportsDeck() || reading.Extension?.HostLevel == null);

    private string MeterHint(bool hardware)
    {
        if (NeedsHostSupport) return Tr("MeterHostPreview");
        if (!hardware || reading.Extension?.Routing == null) return Tr("MeterPreviewOnly");
        if (SourceChoice == MeterSource.Device) return Tr("MeterSaveHint");
        if (!ShowsOutput) return Tr("MeterOutputHidden");
        return FullScaleChoice == 0 ? Tr("MeterPeaksHint") : Tr("MeterScaleHint", FullScaleChoice);
    }

    private void UpdateScale()
    {
        ScaleOptions.Visibility = VisibleIf(EditingMeters && ShowsOutput && SourceChoice != MeterSource.Device);
        ReferenceOptions.Visibility = VisibleIf(FullScaleChoice > 0);
        ScaleText.Text = $"{FullScaleChoice}%";
        if (EditingMeters)
        {
            FeedName.Text = ShowsOutput ? SourceBox.SelectedItem?.ToString() : Tr("Layout" + LayoutChoice);
            UpdateOverview();
        }
        UpdateHint();
    }

    private readonly Border[,] channelBars = new Border[4, 11];
    private readonly int[] lastCounts = [-1, -1, -1, -1];
    private (int Reference, int Volume) lastExample = (-1, -1);

    private void BuildOverview()
    {
        for (int i = 0; i < 4; i++)
        {
            string caption = profile.Channels[i].Caption;
            MeterChannels.Children.Add(new TextBlock
            {
                Text = caption, ToolTip = caption, TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new(0, 15, 0, 7)
            });
            var row = new UniformGrid { Rows = 1 };
            for (int j = 0; j < 11; j++) row.Children.Add(channelBars[i, j] = Segment());
            MeterChannels.Children.Add(row);
        }
        for (int j = 0; j < 9; j++) ExampleLamps.Children.Add(Segment());
        static Border Segment() => new() { Height = 8, CornerRadius = new(3), Margin = new(0, 0, 3, 0) };
    }

    private void UpdateOverview()
    {
        for (int i = 0; i < 4; i++)
        {
            int count = MeterSignal.Channel(audio, peaks, i);
            if (lastCounts[i] == count) continue;
            lastCounts[i] = count;
            int physical = Array.IndexOf(Binding.PhysicalOrder, profile.Channels[i].Slot);
            for (int j = 0; j < 11; j++)
                channelBars[i, j].SetResourceReference(BackgroundProperty, j < count ? "Channel" + physical : "Edge");
        }
        bool show = ShowsOutput && SourceChoice != MeterSource.Device && FullScaleChoice > 0;
        ScaleExample.Visibility = VisibleIf(show);
        if (!show) return;
        int volume = audio?.Output is { Muted: false, Available: true, Level: int n } ? n : 0;
        if (lastExample == (FullScaleChoice, volume)) return;
        lastExample = (FullScaleChoice, volume);
        int countAtPeak = MeterSignal.Segments(11, FullScaleChoice, volume);
        for (int j = 0; j < 9; j++)
            ((Border)ExampleLamps.Children[j]).Background = Deck.MeterInk(j < countAtPeak, j);
        ExampleText.Text = audio?.Output?.Available == true
            ? Tr("MeterCeiling", volume, countAtPeak) : Tr("NoWindowsOutput");
    }

    private void BuildMeterChoices()
    {
        BuildOverview();
        CurrentMeterCaption.SetResourceReference(TextBlock.TextProperty,
            reading.Extension?.Meters != null ? "Text.MeterNow" : "Text.MeterUnavailable");
        LayoutChoice = profile.MeterLayout;
        SourceBox.ItemsSource = new[] { Tr("MeterDevice"), Tr("MeterMax") }
            .Concat(profile.Channels.Select((c, i) => $"{i + 1}   ·   {c.Caption}")).ToArray();
        SourceBox.SelectedIndex = (int)profile.MeterSource;
        FullScale.Value = profile.MeterFullScale > 0 ? profile.MeterFullScale : 40;
        FollowVolume.IsChecked = profile.MeterFullScale > 0;
        SourceBox.SelectionChanged += (_, _) => UpdateScale();
        FollowVolume.Checked += (_, _) => UpdateScale();
        FollowVolume.Unchecked += (_, _) => UpdateScale();
        FullScale.ValueChanged += (_, _) => UpdateScale();
        PreviewDeck.OnMeterClick(() => MetersTab.IsChecked = true);
        MeterChoices.SizeChanged += (_, e) => MeterChoices.Columns = e.NewSize.Width < 680 ? 3 : 4;
        foreach (var mode in new[] { MeterMode.Native, MeterMode.Swap, MeterMode.Peak, MeterMode.Off,
                     MeterMode.MirrorInput, MeterMode.MirrorOutput, MeterMode.InputOnly, MeterMode.OutputOnly })
        {
            string label = Tr("Layout" + mode);
            var contents = new StackPanel();
            contents.Children.Add(Example(mode));
            contents.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 13,
                Margin = new(0, 5, 0, 0),
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            });
            var button = new RadioButton
            {
                Tag = mode,
                Style = (Style)FindResource("Choice"),
                Content = contents,
                ToolTip = label + Environment.NewLine + Tr("MeterExample"),
                IsChecked = mode == LayoutChoice
            };
            AutomationProperties.SetName(button, label);
            button.Checked += (_, _) => { LayoutChoice = mode; UpdateScale(); };
            MeterChoices.Children.Add(button);
        }
    }

    private static StackPanel Example(MeterMode mode)
    {
        // Only these labels use a fixed signal. Keep the deck itself live.
        var bars = new DeckMeters(7, 255).Preview(mode);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        for (int i = 0; i < 18; ++i)
        {
            int side = i / 9, segment = side == 0 ? 8 - i : i - 9;
            row.Children.Add(new Border
            {
                Width = 4,
                Height = 10,
                CornerRadius = new(2),
                Margin = new(i == 9 ? 7 : 1, 0, 1, 0),
                Background = Deck.MeterInk(bars.IsLit(side, segment), segment)
            });
        }
        return row;
    }

    private void MeterSectionChanged(object sender, RoutedEventArgs e)
    {
        ZoneHeader.Visibility = ButtonEditor.Visibility = VisibleIf(!EditingMeters);
        CurrentMeterCaption.Visibility = MeterOverview.Visibility = VisibleIf(EditingMeters);
        PreviewDeck.SelectLights(EditingMeters || Result == null ? 0 : selected);
        Commit.SetResourceReference(ContentControl.ContentProperty, EditingMeters ? "Text.SaveMeter" : "Text.Save");
        MeterList.Visibility = VisibleIf(EditingMeters);
        PresetList.Visibility = VisibleIf(!EditingMeters);
        FeedOptions.Visibility = VisibleIf(EditingMeters);
        ListHint.Visibility = VisibleIf(!EditingMeters);
        UpdateScale();
    }
}
