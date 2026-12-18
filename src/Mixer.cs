using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Sc3Mixer;

internal sealed class Mixer(Profile initial, Action<Snapshot> publish, Action<string> error,
    Func<IMixerAudio> openAudio, Func<Snapshot?>? displayed = null)
{
    internal Action<int[]>? Meter { get; set; }
    internal volatile bool MeterVisible;

    private void ReadPeaks(SessionMix mix, int[] bars, IOutputVolume? output)
    {
        int master = mix.Master;
        var peaks = new int[4];
        if (master >= 0 && output != null)
        {
            try { peaks[master] = Bars(output.Peak()); }
            catch (COMException) { }
        }
        static int Bars(float peak) => peak > 0 ? Math.Clamp(11 + (int)Math.Floor(4 * Math.Log10(peak)), 0, 11) : 0;
        for (int channel = 0; channel < peaks.Length; channel++)
            foreach (var session in mix.Sessions(channel))
            {
                try
                {
                    peaks[channel] = Math.Max(peaks[channel], Bars(session.Peak()));
                }
                catch (COMException) { } // an endpoint can disappear mid-read
            }
        bool changed = false;
        for (int i = 0; i < 4; i++)
        {
            int count = Math.Max(peaks[i], bars[i] - 1);
            changed |= count != bars[i];
            bars[i] = count;
        }
        if (changed) Meter?.Invoke(bars.ToArray());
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
                        mix.Refresh(audio.Sessions);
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
