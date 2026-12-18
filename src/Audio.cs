using System.Diagnostics;
using System.Runtime.InteropServices;
using System.ComponentModel;

namespace Sc3Mixer;

// Owned by one audio worker. The original session control and its casts share an RCW.
internal sealed class AudioSession(object control, string id, string exe, string path, int pid) : IAppSession, IDisposable
{
    private readonly ISimpleAudioVolume volume = (ISimpleAudioVolume)control;
    public string Id => id;
    public string Exe => exe;
    public string Path => path;
    public int Pid => pid;
    public int Level
    {
        get { volume.GetMasterVolume(out var value); return (int)Math.Round(value * 100); }
        set => volume.SetMasterVolume(Math.Clamp(value, 0, 100) / 100f, 0);
    }
    public float Peak()
    {
        if (control is not IAudioMeterInformation meter) return 0f;
        meter.GetPeakValue(out float peak);
        return peak;
    }
    public bool Muted
    {
        get { volume.GetMute(out int value); return value != 0; }
        set => volume.SetMute(value ? 1 : 0, 0);
    }
    public void Dispose() => Marshal.ReleaseComObject(control);
}

internal sealed class AudioDevices : IMixerAudio
{
    private readonly IMMDeviceEnumerator devices = (IMMDeviceEnumerator)Activator.CreateInstance(
        Type.GetTypeFromCLSID(new("BCDE0395-E52F-467C-8E3D-C4579291692E"), true)!)!;
    public List<AudioSession> Sessions { get; private set; } = [];
    IReadOnlyList<IAppSession> IMixerAudio.Sessions => Sessions;
    public int Outputs { get; private set; }
    public int Errors { get; private set; }

    internal PlaybackOutput? Output { get; private set; }
    IOutputVolume? IMixerAudio.Output => Output;

    // Always resolve eRender/eConsole again before a write. If Windows has
    // switched outputs, discard that command and publish the new baseline.
    public bool RefreshOutput(bool enabled)
    {
        if (enabled)
        {
            try
            {
                devices.GetDefaultAudioEndpoint(0, 0, out var endpoint);
                try
                {
                    endpoint.GetId(out string id);
                    if (Output?.IsCurrent(id) == true) return true;
                    var changed = new PlaybackOutput(endpoint, id);
                    Output?.Dispose();
                    Output = changed;
                    return false;
                }
                finally { Marshal.ReleaseComObject(endpoint); }
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException) { }
        }
        Output?.Dispose();
        Output = null;
        return false;
    }

    public void Refresh()
    {
        Errors = 0;
        var found = new List<AudioSession>();
        devices.EnumAudioEndpoints(0, 1, out var outputs); // eRender, DEVICE_STATE_ACTIVE
        try
        {
            outputs.GetCount(out int count);
            Outputs = count;
            for (int i = 0; i < count; ++i)
            {
                try
                {
                    outputs.Item(i, out var device);
                    try { ReadDevice(device, found); }
                    finally { Marshal.ReleaseComObject(device); }
                }
                catch (COMException) { Errors++; } // disconnected while enumerating
            }
        }
        catch
        {
            foreach (var session in found) session.Dispose();
            throw;
        }
        finally { Marshal.ReleaseComObject(outputs); }
        foreach (var session in Sessions) session.Dispose();
        Sessions = found;
    }

    private void ReadDevice(IMMDevice device, List<AudioSession> found)
    {
        var iid = typeof(IAudioSessionManager2).GUID;
        device.Activate(in iid, 23, 0, out var manager);
        try
        {
            ((IAudioSessionManager2)manager).GetSessionEnumerator(out var sessions);
            try
            {
                sessions.GetCount(out int count);
                for (int i = 0; i < count; ++i)
                {
                    try
                    {
                        sessions.GetSession(i, out var control);
                        bool keep = false;
                        try
                        {
                            var info = (IAudioSessionControl2)control;
                            info.GetState(out int state);
                            if (state == 2 || info.IsSystemSoundsSession() == 0) continue;
                            info.GetProcessId(out int pid);
                            if (pid <= 0) continue;
                            info.GetSessionInstanceIdentifier(out var id);
                            using var process = Process.GetProcessById(pid);
                            string path;
                            try { path = process.MainModule?.FileName ?? ""; }
                            catch (Win32Exception) { path = ""; }
                            string name = path.Length > 0 ? Path.GetFileName(path) : process.ProcessName + ".exe";
                            found.Add(new AudioSession(control, id, name, path, pid));
                            keep = true;
                        }
                        finally { if (!keep) Marshal.ReleaseComObject(control); }
                    }
                    catch (Exception ex) when (ex is COMException or InvalidCastException or Win32Exception
                        or ArgumentException or InvalidOperationException)
                    { Errors++; }
                }
            }
            finally { Marshal.ReleaseComObject(sessions); }
        }
        finally { Marshal.ReleaseComObject(manager); }
    }

    public void Dispose()
    {
        foreach (var session in Sessions) session.Dispose();
        Output?.Dispose();
        Marshal.ReleaseComObject(devices);
    }
}

// Unused methods preserve the COM vtable order from mmdeviceapi.h and audiopolicy.h.
[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    void EnumAudioEndpoints(int flow, int state, out IMMDeviceCollection devices);
    void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
}
[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceCollection
{
    void GetCount(out int count);
    void Item(int index, out IMMDevice device);
}
[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    void Activate(in Guid iid, uint context, nint args, [MarshalAs(UnmanagedType.IUnknown)] out object obj);
    void OpenPropertyStore(int mode, out IPropertyStore store);
    void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
}
[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionManager2
{
    void GetAudioSessionControl();
    void GetSimpleAudioVolume();
    void GetSessionEnumerator(out IAudioSessionEnumerator sessions);
}
[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionEnumerator
{
    void GetCount(out int count);
    void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object control);
}
[ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionControl2
{
    void GetState(out int state);
    void GetDisplayName();
    void SetDisplayName();
    void GetIconPath();
    void SetIconPath();
    void GetGroupingParam();
    void SetGroupingParam();
    void RegisterAudioSessionNotification();
    void UnregisterAudioSessionNotification();
    void GetSessionIdentifier();
    void GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
    void GetProcessId(out int pid);
    [PreserveSig] int IsSystemSoundsSession();
}
[ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISimpleAudioVolume
{
    void SetMasterVolume(float level, nint context);
    void GetMasterVolume(out float level);
    void SetMute(int mute, nint context);
    void GetMute(out int mute);
}

[ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioMeterInformation
{
    void GetPeakValue(out float value);
}
