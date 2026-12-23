using System.Windows;
using System.Windows.Threading;

namespace Sc3Mixer;

public partial class MainWindow
{
    private readonly LightPlayer lightPlayer = new();
    private LightPlayer.Still? stillDeck;
    private readonly DispatcherTimer lightTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(40) };
    private LightingPage? lightingEditor;
    private readonly PreviewPositions previewPositions = new();
    private StockSelection? stockSelection;
    private volatile byte[]? zoneFrame;
    private volatile int zoneRevision;
    private volatile MeterMode meterMode;
    private volatile byte hostLevel;
    private int meterVolume;
    private int meterOutputPeak;
    private int[] lightLevels = new int[4];
    private bool suspended;

    private bool WantsZones => !suspended && Profile.Mode.SupportsDeck() && Profile.Lighting?.Enabled == true;
    internal byte[]? CurrentZoneFrame() => zoneFrame;

    private void UpdateHostLevel()
    {
        hostLevel = Profile.Mode.SupportsDeck()
            ? MeterSignal.Encode(Profile.MeterSource, snapshot, lightLevels, Profile.MeterFullScale, meterVolume, meterOutputPeak)
            : (byte)0;
    }

    private byte CurrentHostLevel() => hostLevel != 0 && !mixer.PeaksFresh ? (byte)1 : hostLevel;

    private void PrepareLighting()
    {
        DeckLights.Checked += (_, _) => stillDeck = null;
        ConsoleDeck.OnMeterClick(() =>
        {
            LightingTab.IsChecked = true;
            if (lightingEditor != null) lightingEditor.MetersTab.IsChecked = true;
        });
        lightTimer.Tick += (_, _) =>
        {
            if (!mixer.PeaksFresh && (meterOutputPeak != 0 || lightLevels.Any(n => n != 0)))
            {
                meterOutputPeak = 0;
                foreach (var card in cards) card.Meter(0);
                ShowMeters([0, 0, 0, 0]);
            }
            RenderLights();
        };
        SourceInitialized += (_, _) => MeterDemand();
        ConsoleDeck.IsVisibleChanged += (_, _) => MeterDemand();
        Closed += (_, _) => { lightTimer.Stop(); zoneFrame = null; };
    }

    private void MeterDemand()
    {
        bool visible = IsVisible && WindowState != WindowState.Minimized;
        bool stream = WantsZones && last.Extension?.Zones == true;
        bool host = last.Extension?.HostLevel != null && Profile.Mode.SupportsDeck() && Profile.MeterSource != MeterSource.Device;
        mixer.TrackMeterVolume = host && Profile.MeterFullScale > 0;
        mixer.MeterVisible = visible || host || stream && Profile.Lighting!.Keys.Any(k => k.Effect == LightEffect.Audio);
        lightTimer.IsEnabled = stream || visible;
        if (!WantsZones || last.Link != Link.Patched || last.Extension is { Zones: false }) zoneFrame = null;
    }

    private void ResetLights(bool resume = true)
    {
        meterMode = Profile.Mode.SupportsDeck() ? Profile.MeterLayout : MeterMode.Native;
        UpdateHostLevel();
        stockSelection = null;
        if (resume)
        {
            suspended = false;
            zoneRevision++;
        }
        zoneFrame = null;
        MeterDemand();
        RenderLights();
    }

    private void SuspendZones()
    {
        suspended = true;
        zoneFrame = null;
        MeterDemand();
    }

    private void ToggleDeckLights(object sender, RoutedEventArgs e)
    {
        bool enabled = DeckLights.IsChecked == true;
        try { Appearance.SaveAnimation(Appearance.AnimationPath, enabled); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            DeckLights.IsChecked = !enabled;
            MessageBox.Show(this, Tr("AnimationSaveFailed"), Tr("Settings"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        RenderLights();
    }

    internal void RenderLights()
    {
        var frame = RenderLights(Environment.TickCount64, ConsoleDeck.IsVisible && WindowState != WindowState.Minimized);
        // DeckLink requires two matching reports before sending again. A null
        // frame at that point would request a switch to the built-in lighting.
        if (WantsZones && last is { Link: Link.Patched, Extension: null }) return;
        zoneFrame = frame;
    }

    internal byte[]? RenderLights(long now, bool show)
    {
        var scene = !suspended && Profile.Lighting?.Enabled == true ? Profile.Lighting : null;
        bool send = scene != null && last.Extension?.Zones == true && Profile.Mode.SupportsDeck();
        var live = send ? lightPlayer.Render(scene!, Profile, snapshot, lightLevels, now, reading: last) : null;
        var usb = live == null ? null : Lighting.Frame(live);
        if (!show) return usb;

        int rgb = panel?.Rgb ?? 1;
        if (send && last.ZoneRejected) { scene = null; live = null; }
        var display = DeckLights.IsChecked == true
            ? live ?? lightPlayer.Render(scene ?? Lighting.StockPreview(rgb, now), Profile, snapshot, lightLevels, now, reading: last)
            : (stillDeck ??= new()).Render(lightPlayer, scene, rgb, Profile, snapshot, lightLevels, now, last);
        ConsoleDeck.Illuminate(display);
        return usb;
    }

    private void OpenLighting(object sender, RoutedEventArgs e) => LightingTab.IsChecked = true;

    private void ResetLightingPage(bool keepDraft = false, bool discardSection = false)
    {
        var old = lightingEditor;
        LightingHost.Content = lightingEditor = null;
        if (LightingTab.IsChecked == true || keepDraft && old != null) ShowLightingPage();
        if (keepDraft && old != null) lightingEditor!.Resume(old, discardSection);
    }

    private void ShowLightingPage(object? sender = null, RoutedEventArgs? e = null)
    {
        if (lightingEditor == null)
        {
            lightingEditor = new LightingPage(Profile, last, previewPositions);
            lightingEditor.SaveRequested += SaveLighting;
            lightingEditor.Discard.Click += (_, _) => ResetLightingPage(keepDraft: true, discardSection: true);
            LightingHost.Content = lightingEditor;
        }
        lightingEditor.Meters(lightLevels, snapshot);
        lightingEditor.Update(last);
    }

    private void SaveLighting()
    {
        if (stockSelection != null || waiting != null || lightingEditor is not { } page) return;
        try
        {
            var updated = page.ApplySection(Profile);
            if (updated != Profile)
            {
                // A lighting edit must not reset session levels, profiles or the USB link.
                var next = library.Update(updated);
                next.Save(ProfileStore.FilePath);
                library = next;
            }
            if (!page.EditingMeters) ResetLights();
            else
            {
                meterMode = Profile.Mode.SupportsDeck() ? Profile.MeterLayout : MeterMode.Native;
                UpdateHostLevel();
                MeterDemand();
            }
            int? target = page.StockTarget;
            page.Saved(Profile, page.EditingMeters && page.NeedsHostSupport ? Tr("MeterHostPreview") :
                page.EditingMeters && (!Profile.Mode.SupportsDeck() || last.Extension?.Routing == null) ?
                Tr("MeterPreviewOnly") : !page.EditingMeters && page.Result != null && (!Profile.Mode.SupportsDeck() || last.Extension?.Zones != true) ?
                Tr("ZonePreviewHint") : Tr("Saved") + library.Selected);
            if (target is int step && Profile.Mode.SupportsDeck())
            {
                SelectPad(Pad.Lights);
                stockSelection = new(step, last);
                AdvanceStock(last);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, ex.Message, Tr("ProfileSaveFailed"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void AdvanceStock(Reading reading)
    {
        if (stockSelection is not { } cycle) return;
        if (paused || !Profile.Mode.SupportsDeck())
        {
            stockSelection = null;
            CancelNative();
            return;
        }
        var command = cycle.Step(reading, Environment.TickCount64);
        if (command != null) Interlocked.Exchange(ref outbound, command);
        if (selected == Pad.Lights)
        {
            TryAction.IsEnabled = EffectOff.IsEnabled = cycle.Done && ready;
            Notice.Text = cycle.Failed ? Tr("NoConfirmation") : cycle.Done ? panel?.Status(Pad.Lights) : Tr("WaitingReply");
        }
        if (lightingEditor != null)
            lightingEditor.Feedback.Text = cycle.Failed ? Tr("NoConfirmation") :
                cycle.Done ? Tr("Saved") + library.Selected : Tr("WaitingReply");
        if (cycle.Done)
        {
            stockSelection = null;
            CancelNative();
        }
    }
}
