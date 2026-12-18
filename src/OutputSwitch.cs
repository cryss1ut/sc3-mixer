using System.Runtime.InteropServices;

namespace Sc3Mixer;

internal sealed record OutputChoice(string Id, string Name)
{
    internal bool Valid => !string.IsNullOrWhiteSpace(Id) && !string.IsNullOrWhiteSpace(Name);
    public override string ToString() => Name;
}

internal static class OutputSwitch
{
    private static IMMDeviceEnumerator Open() => (IMMDeviceEnumerator)Activator.CreateInstance(
        Type.GetTypeFromCLSID(new("BCDE0395-E52F-467C-8E3D-C4579291692E"), true)!)!;

    internal static OutputChoice[] List()
    {
        var devices = Open();
        try { return List(devices); }
        finally { Marshal.ReleaseComObject(devices); }
    }

    private static OutputChoice[] List(IMMDeviceEnumerator devices)
    {
        devices.EnumAudioEndpoints(0, 1, out var items);
        try
        {
            items.GetCount(out int count);
            var active = new List<OutputChoice>();
            for (int i = 0; i < count; i++)
            {
                try
                {
                    items.Item(i, out var device);
                    try
                    {
                        device.GetId(out string id);
                        active.Add(new(id, PlaybackOutput.FriendlyName(device)));
                    }
                    finally { Marshal.ReleaseComObject(device); }
                }
                catch (COMException) { } // disconnected during enumeration
            }
            return active.OrderBy(x => x.Name).ToArray();
        }
        finally { Marshal.ReleaseComObject(items); }
    }

    internal static OutputChoice Next(OutputChoice first, OutputChoice second, string current, IEnumerable<OutputChoice> active)
    {
        if (first.Id == second.Id) throw new InvalidDataException(Tr("DifferentOutputs"));
        string id = current == first.Id ? second.Id : first.Id;
        return active.FirstOrDefault(e => e.Id == id)
            ?? throw new InvalidOperationException(Tr("OutputDisconnected"));
    }

    private static string Current(IMMDeviceEnumerator devices, int role)
    {
        devices.GetDefaultAudioEndpoint(0, role, out var device);
        try { device.GetId(out string id); return id; }
        finally { Marshal.ReleaseComObject(device); }
    }

    private static IPolicyConfig Policy() => (IPolicyConfig)Activator.CreateInstance(
        Type.GetTypeFromCLSID(new("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9"), true)!)!;

    internal static void Probe() => Marshal.ReleaseComObject(Policy());

    internal static void Toggle(OutputChoice first, OutputChoice second, CancellationToken token)
    {
        var devices = Open();
        try
        {
            var previous = new[] { Current(devices, 0), Current(devices, 1) };
            var target = Next(first, second, previous[0], List(devices));
            var policy = Policy();
            int applied = 0;
            try
            {
                token.ThrowIfCancellationRequested();
                // Only render/console and render/multimedia. Do not select a communications or capture endpoint.
                for (; applied < 2; applied++) policy.SetDefaultEndpoint(target.Id, applied);
                if (Current(devices, 0) != target.Id || Current(devices, 1) != target.Id)
                    throw new InvalidOperationException(Tr("OutputUnconfirmed"));
            }
            catch
            {
                for (int i = applied - 1; i >= 0; --i)
                {
                    try { if (Current(devices, i) == target.Id) policy.SetDefaultEndpoint(previous[i], i); }
                    catch (COMException) { }
                }
                throw;
            }
            finally { Marshal.ReleaseComObject(policy); }
        }
        finally { Marshal.ReleaseComObject(devices); }
    }
}

// Undocumented Windows COM interface. The unused entries preserve vtable order.
// https://github.com/LizardByte/Sunshine/blob/master/src/platform/windows/PolicyConfig.h
[ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPolicyConfig
{
    void GetMixFormat();
    void GetDeviceFormat();
    void ResetDeviceFormat();
    void SetDeviceFormat();
    void GetProcessingPeriod();
    void SetProcessingPeriod();
    void GetShareMode();
    void SetShareMode();
    void GetPropertyValue();
    void SetPropertyValue();
    void SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
}
