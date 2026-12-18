using System.Runtime.InteropServices;

namespace Sc3Mixer;

// Only the audio worker owns endpoint COM objects. No cached volume is replayed
// on a new output, including when a previously unplugged headset comes back.
internal interface IOutputVolume
{
    string Name { get; }
    int Level { get; set; }
    bool Muted { get; set; }
    float Peak();
}

internal static class MasterVolume
{
    internal static Strip Read(IOutputVolume? output) => output == null
        ? new(null, [], false) : new(output.Level, [], false, output.Muted, OutputName: output.Name);

    internal static void Apply(IOutputVolume? output, int limit, int level, bool? mute, bool toggle)
    {
        if (output == null) return;
        if (toggle) output.Muted = !output.Muted;
        else if (mute.HasValue) output.Muted = mute.Value;
        else output.Level = Math.Clamp(level, 0, limit);
    }
}

internal sealed class PlaybackOutput : IOutputVolume, IDisposable
{
    private readonly string id;
    private readonly IAudioEndpointVolume volume;
    private readonly IAudioMeterInformation? meter;
    public string Name { get; }

    internal PlaybackOutput(IMMDevice device, string deviceId)
    {
        id = deviceId;
        Name = FriendlyName(device);
        var iid = typeof(IAudioEndpointVolume).GUID;
        device.Activate(in iid, 23, 0, out var control);
        volume = (IAudioEndpointVolume)control;
        try
        {
            iid = typeof(IAudioMeterInformation).GUID;
            device.Activate(in iid, 23, 0, out var peak);
            meter = (IAudioMeterInformation)peak;
        }
        catch (COMException) { } // volume also works without endpoint metering
    }

    internal bool IsCurrent(string deviceId) => deviceId == id;
    public int Level
    {
        get { volume.GetMasterVolumeLevelScalar(out float v); return (int)Math.Round(100 * v); }
        set => volume.SetMasterVolumeLevelScalar(Math.Clamp(value, 0, 100) / 100f, 0);
    }
    public bool Muted
    {
        get { volume.GetMute(out int value); return value != 0; }
        set => volume.SetMute(value ? 1 : 0, 0);
    }
    public float Peak()
    {
        if (meter == null) return 0;
        meter.GetPeakValue(out float peak);
        return peak;
    }

    public void Dispose()
    {
        if (meter != null) Marshal.ReleaseComObject(meter);
        Marshal.ReleaseComObject(volume);
    }

    internal static string FriendlyName(IMMDevice device)
    {
        string fallback = Tr("DefaultOutput");
        try
        {
            device.OpenPropertyStore(0, out var store); // STGM_READ
            try
            {
                var key = new PropertyKey { Format = new("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };
                store.GetValue(in key, out var value);
                try
                {
                    if (value.Type == (ushort)VarEnum.VT_LPWSTR && Marshal.PtrToStringUni(value.Pointer) is { Length: > 0 } name)
                        return name;
                }
                finally { PropVariantClear(ref value); }
            }
            finally { Marshal.ReleaseComObject(store); }
        }
        catch (COMException) { }
        return fallback;
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropertyValue value);
}

[StructLayout(LayoutKind.Sequential)]
internal struct PropertyKey { public Guid Format; public uint Id; }

[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct PropertyValue
{
    [FieldOffset(0)] public ushort Type;
    [FieldOffset(8)] public nint Pointer;
}

[ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPropertyStore
{
    void GetCount();
    void GetAt();
    void GetValue(in PropertyKey key, out PropertyValue value);
}

// Vtable order from endpointvolume.h. Only scalar volume and mute are used.
[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioEndpointVolume
{
    void RegisterControlChangeNotify();
    void UnregisterControlChangeNotify();
    void GetChannelCount();
    void SetMasterVolumeLevel();
    void SetMasterVolumeLevelScalar(float value, nint context);
    void GetMasterVolumeLevel();
    void GetMasterVolumeLevelScalar(out float value);
    void SetChannelVolumeLevel();
    void SetChannelVolumeLevelScalar();
    void GetChannelVolumeLevel();
    void GetChannelVolumeLevelScalar();
    void SetMute(int mute, nint context);
    void GetMute(out int mute);
}
