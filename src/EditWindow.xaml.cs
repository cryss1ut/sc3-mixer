using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace Sc3Mixer;

internal sealed record FolderRow(string Path)
{
    public string Name => FolderRule.Name(Path);
    public string RemoveLabel => Tr("RemoveFolderLabel", Path);
}

internal sealed record AppRow(AppEntry App, bool Selected, bool Move, string Info, bool FromFolder = false)
{
    public string Action => Selected ? Tr("Selected") : Move ? Tr("Move") : FromFolder ? Tr("Pin") : Tr("Add");
    public string Tooltip => FromFolder ? Tr("PinHint", App.Exe) : App.Exe;
    public string Label => $"{App.Name} · {Action} · {Info}";
    public string Symbol => App.GroupKey switch
    {
        "Browsers" => "\uE774",
        "Music" => "\uE8D6",
        "Chat" => "\uE8BD",
        "Games" => "\uE7FC",
        "Video" => "\uE714",
        _ => "\uECAA"
    };
}

public partial class EditWindow : Window
{
    private readonly Profile original;
    private readonly int index;
    private readonly AppSelection apps;
    private AppEntry[] visible = [];
    private Reading? start;
    private Reading last = Reading.Offline("");
    internal Profile Result { get; private set; }

    internal EditWindow(Profile profile, int index, string[] available, string[]? automatic = null,
        IEnumerable<string>? registered = null, SessionPath[]? locations = null)
    {
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        original = Result = profile;
        this.index = index;
        var c = profile.Channels[index];
        string appsTitle = c.Title, masterTitle = c.MasterTitle;
        Target.ItemsSource = new[] { Tr("Apps"), Tr("MasterVolume") };
        Target.SelectionChanged += (_, _) =>
        {
            bool master = Target.SelectedIndex == 1;
            if (TitleBox.Text.Trim() is { Length: > 0 } title)
            {
                if (master) appsTitle = title;
                else masterTitle = title;
            }
            TitleBox.Text = master ? masterTitle : appsTitle;
            Header.Text = Tr("ChannelHeader", index + 1, TitleBox.Text);
            AppOptions.Visibility = AppPicker.Visibility = master ? Visibility.Collapsed : Visibility.Visible;
            MasterInfo.Visibility = master ? Visibility.Visible : Visibility.Collapsed;
            Error.Text = "";
        };
        Target.SelectedIndex = c.Master ? 1 : 0;
        MasterHint.Text = c.Apps.Length > 0 || c.AutoGames || c.Folders is { Length: > 0 }
            ? Tr("KeepAssignments")
            : Tr("SelectApps");
        if (!c.Master && profile.Channels.FirstOrDefault(x => x.Master) is { } other)
            MoveMaster.Text = Tr("MoveMaster", other.Caption, other.Title);
        Limit.Text = c.Limit.ToString();
        Games.IsChecked = c.AutoGames;
        var gamesOwner = profile.Channels.FirstOrDefault(x => x.AutoGames);
        Games.IsEnabled = c.AutoGames || gamesOwner == null;
        GamesHint.Text = Games.IsEnabled ? Tr("GameFolders")
            : Tr("GamesOwner", gamesOwner!.Title);
        EnabledBox.IsChecked = c.Enabled;
        Slot.ItemsSource = ChannelCard.Slots;
        Slot.SelectedIndex = c.Slot;
        Slot.SelectionChanged += (_, _) => DescribeSlot();
        DescribeSlot();

        apps = new(profile, index, registered ?? AppCatalog.Registered());
        apps.Refresh(available, automatic ?? [], locations);
        Category.ItemsSource = apps.Filters;
        Category.SelectedItem = apps.SuggestedGroup();
        Category.SelectionChanged += (_, _) => RefreshPicker(true);
        Search.TextChanged += (_, _) =>
        {
            // Search across groups even if this channel initially suggested one.
            if (Search.Text.Length > 0 && Category.SelectedIndex != 0 && (string)Category.SelectedItem != AppSelection.InFolders) Category.SelectedIndex = 0;
            else RefreshPicker(true);
        };
        Games.Checked += (_, _) => RefreshPicker();
        Games.Unchecked += (_, _) => RefreshPicker();
        RefreshPicker();
    }

    private void DescribeSlot()
    {
        var other = original.Channels.Single(c => c.Slot == Slot.SelectedIndex);
        Hint.Text = Slot.SelectedIndex == original.Channels[index].Slot
            ? last.Link == Link.Patched ? Tr("DetectHint")
                : Tr("DetectUnavailable")
            : Tr("SwapChannels", other.Caption, original.Channels[index].Caption);
    }

    internal void RefreshApps(string[] available, string[] automatic, SessionPath[]? locations = null)
    {
        if (apps.Refresh(available, automatic, locations)) RefreshPicker();
    }

    private AppRow Describe(AppEntry app)
    {
        var exe = app.Exe;
        string? other = apps.OtherChannel(exe);
        bool has = apps.Has(exe);
        if (!has && other == null && !apps.Excluded(exe) && apps.FolderStatus(exe) is string origin)
            return new(app, false, false, origin, true);
        var status = apps.Active(exe) ? Tr("Session") : apps.Registered(exe) ? Tr("Installed") :
            app.Group == AppCatalog.Other ? exe : Tr("Catalog");
        string info = other != null ? (has ? Tr("MovingFrom", other) : Tr("ChannelLabel", other))
            : apps.Excluded(exe) && !has ? Tr("Excluded") : app.Group + " · " + status;
        return new(app, has, other != null && !has, info);
    }

    private void RefreshPicker(bool resetScroll = false)
    {
        string filter = (string)Category.SelectedItem;
        string query = Search.Text.Trim();
        Placeholder.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearQuery.Visibility = Search.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        visible = apps.Find(filter, query);
        Results.ItemsSource = visible.Select(Describe).ToArray();
        if (resetScroll) ResultsScroll.ScrollToTop();
        EmptyResults.Visibility = visible.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyResults.Text = filter == AppSelection.Sessions && query.Length == 0
            ? Tr("PlayForList")
            : filter == AppSelection.InFolders && query.Length == 0
                ? apps.Folders.Count == 0 ? Tr("FolderHint")
                    : Tr("FolderWaiting")
            : Tr("NoResults");
        Count.Text = Tr("Found", visible.Length);
        int free = visible.Count(a => apps.CanAddTogether(a.Exe));
        Bulk.Visibility = AppCatalog.Groups.Contains(filter) && query.Length == 0 && free > 0
            ? Visibility.Visible : Visibility.Collapsed;
        Bulk.Content = Tr("AddFree", free);
        bool exactFile = query.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        Manual.Visibility = query.Length > 0 && (visible.Length == 0 || query.Contains(',') || query.Contains(';') ||
            (exactFile && !visible.Any(a => a.Exe.Equals(query, StringComparison.OrdinalIgnoreCase))))
            ? Visibility.Visible : Visibility.Collapsed;
        SelectedList.ItemsSource = apps.Selected.Select(n => AppCatalog.Get(n)).ToArray();
        FolderList.ItemsSource = apps.Folders.Select(path => new FolderRow(path)).ToArray();
        FolderHint.Visibility = apps.Folders.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        int total = apps.Selected.Count + apps.Folders.Count;
        SelectionTitle.Text = Tr("Assigned", total);
        EmptySelection.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptySelection.Text = Games.IsChecked == true
            ? Tr("AutoGamesHint")
            : Tr("ChooseRight");
        var from = apps.Selected.Select(apps.OtherChannel).OfType<string>().Distinct().ToArray();
        Help.Text = from.Length > 0 ? Tr("MoveFromChannels", string.Join(", ", from))
            : filter == AppSelection.InFolders ? Tr("PinByName")
            : Tr("CatalogHint");
    }

    private void ClearSearch(object sender, RoutedEventArgs e)
    {
        Search.Clear();
        Search.Focus();
    }

    private void Remove(object sender, RoutedEventArgs e)
    {
        var app = (AppEntry)((Button)sender).DataContext;
        apps.Remove(app.Exe);
        Error.Text = "";
        RefreshPicker();
    }

    private void ToggleApp(object sender, RoutedEventArgs e)
    {
        var row = (AppRow)((Button)sender).DataContext;
        if (row.Selected) apps.Remove(row.App.Exe);
        else apps.Add([row.App.Exe]);
        Error.Text = "";
        RefreshPicker();
    }

    private void AddAll(object sender, RoutedEventArgs e)
    {
        apps.Add(visible.Select(a => a.Exe).Where(apps.CanAddTogether));
        Error.Text = "";
        RefreshPicker();
    }

    private void SearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (Manual.Visibility == Visibility.Visible) AddManual(sender, e);
        else if (visible.Length == 1) AddNames([visible[0].Exe]);
        else if (visible.FirstOrDefault(a => a.Exe.Equals(Search.Text.Trim(), StringComparison.OrdinalIgnoreCase)) is { } exact)
            AddNames([exact.Exe]);
    }

    private void AddManual(object sender, RoutedEventArgs e)
    {
        try
        {
            var names = Profile.ParseApps(Search.Text);
            if (names.Length == 0) throw new InvalidDataException(Tr("EnterFileName"));
            AddNames(names);
        }
        catch (InvalidDataException ex) { Error.Text = ex.Message; }
    }

    private void AddNames(string[] names)
    {
        var conflicts = names.Where(n => !apps.Has(n) && apps.OtherChannel(n) != null).ToArray();
        if (conflicts.Length > 0)
        {
            var list = string.Join("\n", conflicts.Take(5).Select(n => $"• {AppCatalog.Name(n)}  ·  {apps.OtherChannel(n)}"));
            if (conflicts.Length > 5) list += Tr("More", conflicts.Length - 5);
            if (MessageBox.Show(this, Tr("MoveAppsQuestion", list),
                Tr("MoveApps"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
        }
        apps.Add(names);
        Error.Text = "";
        Search.Clear();
        RefreshPicker();
    }

    private void Browse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = Tr("AppFilter"), Multiselect = true };
        if (dialog.ShowDialog(this) == true)
        {
            if (dialog.SafeFileNames.Any(n => !n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                Error.Text = Tr("ChooseExeFiles");
            else AddNames(dialog.SafeFileNames);
        }
    }

    private void BrowseFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = Tr("AppFolder"), Multiselect = true };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            foreach (string folder in dialog.FolderNames)
            {
                if (apps.OtherFolderChannel(folder) is string other && !apps.HasFolder(folder) &&
                    MessageBox.Show(this, Tr("MoveFolderQuestion", other, folder),
                        Tr("MoveFolder"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                    continue;
                AddFolder(folder);
            }
        }
        catch (InvalidDataException ex) { Error.Text = ex.Message; }
    }

    internal void AddFolder(string path)
    {
        bool duplicate = apps.HasFolder(path);
        apps.AddFolder(path);
        Search.Clear();
        Category.SelectedItem = AppSelection.InFolders;
        RefreshPicker(true);
        Error.Text = duplicate ? Tr("DuplicateFolder") : "";
        FolderList.BringIntoView();
    }

    private void RemoveFolder(object sender, RoutedEventArgs e)
    {
        apps.RemoveFolder(((FolderRow)((Button)sender).DataContext).Path);
        Error.Text = "";
        if (apps.Folders.Count == 0 && (string)Category.SelectedItem == AppSelection.InFolders)
            Category.SelectedItem = apps.SuggestedGroup();
        RefreshPicker();
    }

    internal Profile BuildProfile(int limit)
    {
        // Switching to master keeps the saved app list and discards uncommitted transfers.
        var c = original.Channels[index] with
        {
            Slot = Slot.SelectedIndex,
            Enabled = EnabledBox.IsChecked == true,
            Limit = limit,
            Master = Target.SelectedIndex == 1
        };
        return c.Master ? original.Change(index, c with { MasterTitle = TitleBox.Text.Trim() })
            : apps.Commit(c with { Title = TitleBox.Text.Trim(), AutoGames = Games.IsChecked == true });
    }

    private void Learn(object sender, RoutedEventArgs e)
    {
        start = last;
        Hint.Text = Tr("MoveFader");
    }
    internal void Update(Reading r)
    {
        bool changed = r.Link != last.Link;
        last = r;
        if (changed && start == null) DescribeSlot();
        LearnButton.IsEnabled = r.Link == Link.Patched && start == null;
        if (start == null) return;
        if (r.Link != Link.Patched || r.Generation != start.Generation)
        {
            start = null;
            Hint.Text = Tr("LostFaders");
            return;
        }
        var changes = Enumerable.Range(0, 4).Where(i => Math.Abs(r.Slots[i] - start.Slots[i]) >= 2).ToArray();
        if (changes.Length == 0) return;
        start = null;
        if (changes.Length != 1)
        {
            Hint.Text = Tr("SeveralFaders");
            return;
        }
        Slot.SelectedIndex = changes[0];
        EnabledBox.IsChecked = true;
        Hint.Text = Slot.SelectedIndex == original.Channels[index].Slot
            ? Tr("AlreadyAssigned", ChannelCard.Slots[changes[0]]) : Hint.Text;
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(Limit.Text, out int limit) || limit is < 1 or > 100)
        {
            Error.Text = Tr("LimitRange");
            return;
        }
        try
        {
            Result = BuildProfile(limit);
            DialogResult = true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Error.Text = ex.Message;
        }
    }
}
