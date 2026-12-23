using Sc3Mixer;

static class DispatchChecks
{
    public static void Run()
    {
        var profile = Profile.Default;
        var movement = new Movement();
        var sync = new DeckSync();
        LaunchFaders? launch = null;
        int shown = 0, presses = 0;
        var levels = new List<int>();
        var dispatch = new ReadingDispatch(() =>
        {
            movement.Reset();
            sync.Reset();
            launch = null;
        }, reading =>
        {
            shown++;
            if (reading.Link == Link.Missing) return;
            launch = new(launch?.Latest, reading);
            if (sync.Accept(reading) == Pad.A) presses++;
            movement.Accept(reading, profile, (_, level) => levels.Add(level));
        });

        void Sample(long at, int step, byte sequence, long delay = 0) =>
            dispatch.Receive(new Reading(Link.Patched, [5, step, 5, 5], "",
                Extension: new DeckReport(19, sequence, 0, 60), SampledAt: at), at + delay);

        Sample(1000, 10, 1);
        Sample(1100, 31, 1);
        Sample(1200, 31, 2, 350);
        Logic.Verify(shown == 2 && launch == null && presses == 0 && levels.Count == 0,
            "a stale queued reading cannot complete a volume spike or replay a button");
        Sample(1550, 31, 2);
        Logic.Verify(launch is { Previous: null } && presses == 0 && levels.Count == 0,
            "the first fresh reading starts new launch, fader and button baselines");
        Sample(1650, 31, 2);
        Sample(1750, 20, 3);
        Sample(1850, 20, 3);
        Logic.Verify(presses == 1 && levels.SequenceEqual([65]) && launch?.Level(profile, 0, 1850) == 65,
            "fresh physical input resumes after the dispatcher catches up");

        Sample(2000, 21, 4, 200); // 350 ms between deliveries
        Sample(2350, 22, 5);      // 350 ms between samples
        Sample(7350, 31, 6, 349);
        Logic.Verify(shown == 9 && presses == 1 && levels.Count == 1 && launch is { Previous: null },
            "UI and USB gaps independently reset controls while a 349 ms old reading is accepted");
        dispatch.Receive(new Reading(Link.Stock, [-1, -1, -1, 0], "", SampledAt: 7800), 7799);
        Logic.Verify(shown == 9 && launch == null, "future-dated stock input is discarded");
        dispatch.Receive(Reading.Offline("offline"), 8000);
        Logic.Verify(shown == 10, "offline notifications do not require a sample timestamp");
    }
}
