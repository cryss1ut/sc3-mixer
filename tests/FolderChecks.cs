using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Sc3Mixer;
using static Logic;

internal static class FolderChecks
{
    internal static void Run()
    {
        var original = Sample with { Excluded = ["ignore.exe"] };
        var apps = new AppSelection(original, 0, []);
        apps.AddFolder(@"R:\Games\");
        apps.AddFolder("r:/games");
        apps.AddFolder(@"S:\Jeux vidéo\Новые");
        var profile = apps.Commit(original.Channels[0] with { AutoGames = false });
        Verify(apps.Folders.Count == 2 && original.Channels[0].Folders == null &&
            profile.Match("game.exe", @"r:\GAMES\Title\bin\game.exe") == 0 &&
            profile.Match("new.exe", @"S:\Jeux vidéo\Новые\new.exe") == 0,
            "multiple staged folders, new and nested games, Unicode, case and trailing separators");
        Verify(profile.Match("game.exe", @"R:\GamesBackup\game.exe") == -1 &&
            profile.Match("game.exe", @"S:\Games\game.exe") == -1 &&
            profile.Match("game.exe", @"R:\Games\..\other\game.exe") == -1 &&
            profile.Match("game.exe", "") == -1 && profile.Match("game.exe", @"Games\game.exe") == -1,
            "folder boundary, other drive, traversal, missing path and relative process paths");
        Verify(profile.Match("brave.exe", @"R:\Games\brave.exe") == 1 &&
            profile.Match("ignore.exe", @"R:\Games\ignore.exe") == -1 &&
            profile.Match("game.exe", @"\\?\R:\Games\game.exe") == 0,
            "app overrides and exclusions precede folders, extended paths are supported");
        var nested = new AppSelection(profile, 3, []);
        nested.AddFolder(@"R:\Games\Voice");
        var split = nested.Commit(profile.Channels[3]);
        Verify(split.Match("player.exe", @"R:\Games\Voice\player.exe") == 3 &&
            split.Match("player.exe", @"R:\Games\Voices\player.exe") == 0 &&
            split.Match("player.exe", @"T:\Other\player.exe") == -1, "most specific folder and same executable name in other locations");
        var reverse = new AppSelection(split, 1, []);
        reverse.AddFolder(@"R:\Games\Voice\Call");
        Verify(reverse.Commit(split.Channels[1]).Match("x.exe", @"R:\Games\Voice\Call\x.exe") == 1,
            "a longer path wins independently of channel order");
        var parked = split.Change(3, split.Channels[3] with { Master = true });
        Verify(parked.Match("player.exe", @"R:\Games\Voice\player.exe") == 0 &&
            parked.Change(3, parked.Channels[3] with { Master = false }).Match("player.exe", @"R:\Games\Voice\player.exe") == 3,
            "Windows master parks and restores folder rules");
        var moved = new AppSelection(split, 2, []);
        Verify(moved.OtherFolderChannel("R:/GAMES/") == split.Channels[0].Title, "folder conflict detected before moving");
        moved.AddFolder("R:/Games");
        Verify(moved.Commit(split.Channels[2]).Match("g.exe", @"R:\Games\g.exe") == 2, "folder transfer staged until save");
        moved.RemoveFolder(@"R:\Games");
        Verify(moved.Commit(split.Channels[2]).Match("g.exe", @"R:\Games\g.exe") == 0, "undoing a folder transfer restores original owner");
        var custom = new AppSelection(original, 1, []);
        custom.AddFolder(@"Z:\steamapps\common");
        var steam = custom.Commit(original.Channels[1]);
        Verify(steam.Match("play.exe", @"Z:\steamapps\common\game\play.exe") == 1 &&
            steam.Match("play.exe", @"Y:\steamapps\common\game\play.exe") == 0, "folder overrides built-in game detection on one drive only");
        var root = new AppSelection(original, 1, []);
        root.AddFolder(@"R:\");
        root.AddFolder(@"\\server\share\Games");
        var network = root.Commit(original.Channels[1]);
        Verify(network.Match("a.exe", @"R:\a.exe") == 1 && network.Match("a.exe", @"\\server\share\Games\A\a.exe") == 1,
            "drive roots and UNC library rules use path comparisons");
        var path = Path.GetFullPath(".build/check-folders.json");
        Library.Default.Update(split).Save(path);
        var reloaded = ProfileStore.Load(path).Current;
        Verify(reloaded.Match("game.exe", @"R:\Games\Test\game.exe") == 0 && reloaded.Channels[0].Folders!.Length == 2,
            "folder bindings round trip even for offline disks");
        var routes = AppRouting.Reassign(reloaded, new() { ["game.exe"] = 5 });
        Verify(routes.Match("game.exe", @"R:\Games\Test\game.exe") == -1 &&
            AppRouting.Reassign(routes, new() { ["game.exe"] = 4 }).Match("game.exe", @"R:\Games\Test\game.exe") == 0,
            "routing exclusion and Auto preserve folder rules");
        foreach (var bad in new[] { "", "Games", @"R:Games", @"\Games", "R:\\bad\0path" })
        {
            try { apps.AddFolder(bad); throw new Exception("invalid folder accepted"); }
            catch (InvalidDataException) { }
        }
        try { split.Change(2, split.Channels[2] with { Folders = ["r:/games"] }); throw new Exception("duplicate folder accepted"); }
        catch (InvalidDataException) { }
        Verify(true, "malformed and duplicate folder mappings rejected");
    }

    internal static void Preview(Profile profile, Action<Window, string> render)
    {
        var edit = new EditWindow(profile, 0, ["play.exe", "other.exe"], [], [], [new("play.exe", @"D:\Games\Some Game\play.exe"), new("other.exe", @"D:\Games2\other.exe")]);
        edit.AddFolder(@"D:\Games");
        edit.AddFolder(@"E:\Games");
        edit.AddFolder("d:/games/");
        Verify(edit.FolderList.Items.Count == 2 && edit.Error.Text.Length > 0 &&
            edit.Results.Items.Count == 1 && edit.Results.Items[0] is AppRow { App.Exe: "play.exe" },
            "folder picker shows only active apps inside chosen directories and prevents duplicates");
        edit.RefreshApps(["play.exe"], [], [new("play.exe", @"C:\Other\play.exe")]);
        Verify(edit.Results.Items.Count == 0 && edit.EmptyResults.Visibility == Visibility.Visible,
            "same process name from another directory refreshes the folder filter");
        edit.AddFolder(@"E:\Library\Other");
        edit.RefreshApps(["play.exe"], [], [new("play.exe", @"E:\Games\Play\play.exe")]);
        edit.Target.SelectedIndex = 1;
        Verify(edit.BuildProfile(100).Channels[0].Folders == null, "switching to master discards uncommitted folders");
        edit.Target.SelectedIndex = 0;
        var active = edit.BuildProfile(100);
        var preview = new EditWindow(active, 0, ["play.exe", "racing.exe"], [], [],
            [new("play.exe", @"D:\Games\Example\play.exe"), new("racing.exe", @"E:\Games\Race\racing.exe")]);
        preview.Category.SelectedItem = AppSelection.InFolders;
        preview.Search.Text = "racing";
        Verify(preview.Results.Items.Count == 1 && preview.Results.Items[0] is AppRow { FromFolder: true, Action: "Закрепить" }
            && (string)preview.Category.SelectedItem == AppSelection.InFolders,
            "search inside folder sessions stays scoped and identifies the existing automatic rule");
        preview.Search.Clear();
        render(preview, "folders");
        var item = preview.FolderList.ItemContainerGenerator.ContainerFromIndex(0);
        while (item is not Button) item = VisualTreeHelper.GetChild(item, 0);
        ((Button)item).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Verify(preview.BuildProfile(100).Match("play.exe", @"D:\Games\Example\play.exe") == -1 &&
            preview.Results.Items.Count == 1 && active.Channels[0].Folders!.Length == 3,
            "removal via the folder row affects only the staged channel");
    }
}
