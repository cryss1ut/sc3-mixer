using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Sc3Mixer;

internal sealed class Mixer(Profile initial, Action<Snapshot> publish, Action<string> error,
    Func<IMixerAudio> openAudio, Func<Snapshot?>? displayed = null)
{
    internal Action<int[], int, int>? Meter { get; set; }
    internal volatile bool MeterVisible;
    internal volatile bool TrackMeterVolume;
    private int previousVolume;
    private int previousOutputPeak;
    private long peaksAt;
    internal bool PeaksFresh => Environment.TickCount64 - Volatile.Read(ref peaksAt) < 550;
    private volatile LaunchFaders? faders;
    internal void ObserveFaders(Reading? reading) => faders = reading == null ? null : new(faders?.Latest, reading);

    internal static int SessionBars(IReadOnlyList<IAppSession> sessions, int previous)
    {
        int peak = 0, ceiling = 0;
        foreach (var session in sessions)
        {
            try
            {
                if (session.Muted) continue;
                int level = session.Level;
                if (level <= 0) continue;
                // Windows reports this session's signal before its volume slider.
                // Pair the signal with its own gain before grouping applications.
                int signal = MeterSignal.Bars(session.Peak());
                peak = Math.Max(peak, MeterSignal.AtLevel(signal, level));
                ceiling = Math.Max(ceiling, MeterSignal.AtLevel(11, level));
            }
            catch (COMException) { } // an endpoint can disappear mid-read
        }
        return Math.Max(peak, Math.Min(ceiling, previous - 1));
    }

    private void ReadPeaks(SessionMix mix, int[] bars, IOutputVolume? output)
    {
        int master = mix.Master;
        // Wheel changes and master mute can leave the session peaks unchanged.
        // Read on the audio thread at meter cadence, independently of assigned faders.
        int volume = 0, outputPeak = 0;
        if ((TrackMeterVolume || master >= 0) && output != null)
        {
            try
            {
                if (!output.Muted) volume = output.Level;
                if (master >= 0 && volume > 0)
                    outputPeak = Math.Max(MeterSignal.Bars(output.Peak()), previousOutputPeak - 1);
            }
            catch (COMException) { } // disconnected output goes dark until refreshed
        }
        // A stalled worker can return to exactly the same signal after the UI cleared it.
        bool changed = !PeaksFresh || volume != previousVolume || outputPeak != previousOutputPeak;
        previousVolume = volume;
        previousOutputPeak = outputPeak;
        for (int i = 0; i < 4; i++)
        {
            int count = i == master ? MeterSignal.AtLevel(outputPeak, volume) : SessionBars(mix.Sessions(i), bars[i]);
            changed |= count != bars[i];
            bars[i] = count;
        }
        Volatile.Write(ref peaksAt, Environment.TickCount64);
        if (changed) Meter?.Invoke(bars.ToArray(), volume, outputPeak);
    }

    internal const int DefaultOutput = -1;
    private sealed record Command(Profile? Profile = null, AudioChange? Change = null, object? Target = null,
        TaskCompletionSource<Snapshot>? Completion = null, CancellationToken Token = default);
    private readonly BlockingCollection<Command> commands = new();
    private volatile object? outputToken;

    private void Enqueue(AudioChange change)
    {
        // The UI can be one or more snapshots behind the worker during a device switch.
        object? target = displayed == null ? outputToken : displayed()?.OutputToken;
        commands.Add(new(Change: change, Target: target));
    }

    public void SetLevel(int index, int value) => Enqueue(new(index, value));
    public void SetMute(int index, bool mute) => Enqueue(new(index, Mute: mute));
    public void ToggleMute(int index) => Enqueue(new(index));
    public void ToggleMasterMute() => ToggleMute(DefaultOutput);
    public void Configure(Profile profile) => commands.Add(new(Profile: profile));

    internal Task<Snapshot> Readback(CancellationToken token) => Request(null, null, token);
    internal Task<Snapshot> ApplyAsync(AudioChange change, Snapshot expected, CancellationToken token) =>
        Request(change, expected.OutputToken, token);

    private async Task<Snapshot> Request(AudioChange? change, object? target, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(4));
        var next = new TaskCompletionSource<Snapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        commands.Add(new(Change: change, Target: target, Completion: next, Token: deadline.Token), token);
        try { return await next.Task.WaitAsync(deadline.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new TimeoutException(); }
    }

    private bool ChangeOutput(IMixerAudio audio, Command command, int limit)
    {
        var change = command.Change!.Value;
        if (command.Target == null || command.Target != outputToken || !audio.RefreshOutput(true)) return false;
        command.Token.ThrowIfCancellationRequested();
        MasterVolume.Apply(audio.Output, limit, change.Level ?? 0, change.Mute, change is { Level: null, Mute: null });
        return true;
    }

    private static int OutputLimit(Profile profile, int channel) =>
        channel == DefaultOutput ? 100 : profile.Channels[channel].Limit;

    private void ApplyStep(Command cmd, IMixerAudio audio, SessionMix mix, Profile profile)
    {
        cmd.Token.ThrowIfCancellationRequested();
        var change = cmd.Change!.Value;
        if (change.Channel == DefaultOutput || change.Channel == mix.Master)
        {
            if (!ChangeOutput(audio, cmd, OutputLimit(profile, change.Channel)))
                throw new InvalidOperationException(Tr("NoWindowsOutputError"));
        }
        else mix.ApplyNow(change, cmd.Token);
    }

    private Snapshot Capture(IMixerAudio audio, SessionMix mix, ref IOutputVolume? observed)
    {
        int errors = audio.Errors;
        Strip output;
        try { output = MasterVolume.Read(audio.Output); }
        catch (COMException)
        {
            audio.RefreshOutput(false);
            output = MasterVolume.Read(null);
            errors++;
        }
        if (!ReferenceEquals(observed, audio.Output))
        {
            // Force a new frame even when two outputs have identical volume
            // and the rounded channel bars are zero on both devices.
            previousOutputPeak = -1;
            observed = audio.Output;
            outputToken = observed == null ? null : new object();
        }
        return mix.Read(output, errors) with { OutputToken = outputToken };
    }

    private Command? WaitForWork(long refresh, IMixerAudio audio, SessionMix mix, int[] bars, CancellationToken token)
    {
        while (Environment.TickCount64 < refresh)
        {
            if (MeterVisible) ReadPeaks(mix, bars, audio.Output);
            int delay = (int)Math.Clamp(refresh - Environment.TickCount64, 0, MeterVisible ? 65 : 950);
            if (commands.TryTake(out var cmd, delay, token)) return cmd;
        }
        return null;
    }

    internal void Run(CancellationToken token)
    {
        Profile profile = initial;
        var mix = new SessionMix(profile);
        int[] bars = new int[4];
        while (!token.IsCancellationRequested)
        {
            Command? pending = null;
            try
            {
                using var audio = openAudio();
                IOutputVolume? observed = null;
                outputToken = null;
                long refresh = 0;
                while (!token.IsCancellationRequested)
                {
                    if (Environment.TickCount64 >= refresh)
                    {
                        audio.Refresh();
                        audio.RefreshOutput(true);
                        mix.Refresh(audio.Sessions, faders);
                        refresh = Environment.TickCount64 + 950;
                    }
                    var snapshot = Capture(audio, mix, ref observed);
                    if (pending?.Change != null)
                    {
                        try
                        {
                            ApplyStep(pending, audio, mix, profile);
                            snapshot = Capture(audio, mix, ref observed);
                        }
                        catch (OperationCanceledException) when (pending.Token.IsCancellationRequested)
                        {
                            pending.Completion!.TrySetCanceled(pending.Token);
                        }
                        catch (Exception ex) when (ex is COMException or InvalidOperationException)
                        {
                            pending.Completion!.TrySetException(ex is InvalidOperationException ? ex :
                                new InvalidOperationException(Tr("CommandFailed"), ex));
                            refresh = 0;
                        }
                    }
                    publish(snapshot);
                    pending?.Completion!.TrySetResult(snapshot);
                    pending = null;

                    var cmd = WaitForWork(refresh, audio, mix, bars, token);
                    if (cmd == null) continue;
                    bool outputChanged = false;
                    do
                    {
                        if (cmd.Completion != null)
                        {
                            // A readback or macro step is a barrier. Refresh and finish it before later writes.
                            pending = cmd;
                            refresh = 0;
                            break;
                        }
                        if (cmd.Profile is { } updated)
                        {
                            Array.Clear(bars);
                            previousVolume = previousOutputPeak = 0;
                            Meter?.Invoke(bars.ToArray(), 0, 0);
                            profile = updated;
                            mix = new SessionMix(profile);
                            mix.Refresh(audio.Sessions);
                            refresh = 0;
                            continue;
                        }
                        var change = cmd.Change!.Value;
                        int channel = change.Channel;
                        if (channel == DefaultOutput || channel == mix.Master)
                        {
                            try
                            {
                                if (!outputChanged && !ChangeOutput(audio, cmd, OutputLimit(profile, channel)))
                                    outputChanged = true;
                            }
                            catch (COMException) { outputChanged = true; audio.RefreshOutput(false); }
                            if (outputChanged) refresh = 0;
                        }
                        else if (change.Level is int level) mix.SetLevel(channel, level);
                        else mix.Mute(channel, change.Mute);
                    } while (commands.TryTake(out cmd));
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException)
            {
                pending?.Completion?.TrySetException(new InvalidOperationException(Tr("CommandFailed"), ex));
                error(Tr("WindowsAudioError", ex.Message));
                token.WaitHandle.WaitOne(2000);
            }
        }
    }
}
