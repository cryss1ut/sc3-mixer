namespace Sc3Mixer;

internal sealed record Library(string Selected, Dictionary<string, Profile> Profiles)
{
    internal Profile Current => Profiles[Selected];
    internal static Library Default => new(Tr("DefaultProfile"), new()
    {
        [Tr("DefaultProfile")] = Profile.Default,
        [Tr("HeadphoneProfile")] = KeepHardware(false),
        [Tr("MicProfile")] = KeepHardware(true)
    });

    // On this SC3, USB slot 2 is HEADPHONE and slot 0 is LINE OUT.
    private static Profile KeepHardware(bool keepMic)
    {
        var channels = Profile.Default.Channels;
        channels[2] = channels[2] with { Enabled = false };
        if (keepMic)
        {
            channels[0] = channels[0] with { Slot = 3 };
            channels[1] = channels[1] with { Slot = 1, Enabled = false };
        }
        return new Profile(channels);
    }

    internal Library Update(Profile profile) => this with
    { Profiles = new Dictionary<string, Profile>(Profiles) { [Selected] = profile } };

    internal Library Validate()
    {
        if (Profiles == null || string.IsNullOrEmpty(Selected) || !Profiles.ContainsKey(Selected)
            || Profiles.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != Profiles.Count
            || Profiles.Any(p => string.IsNullOrWhiteSpace(p.Key) || p.Value == null))
            throw new InvalidDataException(Tr("InvalidProfiles"));
        foreach (var p in Profiles.Values) p.Validate();
        return this;
    }
}
