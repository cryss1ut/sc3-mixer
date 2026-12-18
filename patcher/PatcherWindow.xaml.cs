using Microsoft.Win32;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Sc3FirmwarePatcher;

internal enum Notice
{
    WrongType, BadPackage, BadImage, AlreadyK3, Integrity, ReadError, Conflict, WriteError
}

public partial class PatcherWindow : Window
{
    private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(192, 168, 255));
    private static readonly Brush Success = new SolidColorBrush(Color.FromRgb(100, 226, 190));
    private static readonly Brush Warning = new SolidColorBrush(Color.FromRgb(255, 193, 128));
    private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(113, 103, 131));

    private static readonly Dictionary<string, Dictionary<string, string>> Languages =
        JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(
            typeof(PatcherWindow).Assembly.GetManifestResourceStream("Patcher.Strings.json")!)!;

    private Dictionary<string, string> text;
    private Notice? issue;
    private K3Image? image;
    private string? selectedFile, savedPath;
    private bool checking, copied;

    internal PatcherWindow(string? language = null)
    {
        InitializeComponent();
        text = Languages.GetValueOrDefault(language ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName)
            ?? Languages["en"];
        var menu = new ContextMenu { Placement = PlacementMode.Bottom, PlacementTarget = LanguageButton };
        foreach (var words in Languages.Values)
        {
            var item = new MenuItem { Header = words["Language"] };
            item.Click += (_, _) => { text = words; Refresh(); };
            menu.Items.Add(item);
        }
        LanguageButton.ContextMenu = menu;
        MaxHeight = SystemParameters.WorkArea.Height;
        Refresh();
    }

    private void ChooseLanguage(object sender, RoutedEventArgs e) => LanguageButton.ContextMenu.IsOpen = true;
    private void Minimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Dismiss(object sender, RoutedEventArgs e) => Close();

    private async void Browse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = text["Browse"],
            Filter = "SC3 (*.zip, *.mva)|*.zip;*.mva",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true) await SelectFile(dialog.FileName);
    }

    private void HoverFile(object sender, DragEventArgs e)
    {
        bool allow = !checking && e.Data.GetDataPresent(DataFormats.FileDrop)
            && e.AllowedEffects.HasFlag(DragDropEffects.Copy);
        e.Effects = allow ? DragDropEffects.Copy : DragDropEffects.None;
        Outline.Stroke = allow ? Accent : Muted;
        e.Handled = true;
    }

    private void LeaveFile(object sender, DragEventArgs e) => Outline.Stroke = Muted;

    private async void DropFile(object sender, DragEventArgs e)
    {
        e.Handled = true;
        Outline.Stroke = Muted;
        if (checking) return;
        string? path = e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files ? files[0] : null;
        await SelectFile(path);
    }

    internal async Task SelectFile(string? path)
    {
        if (checking) return;
        issue = null;
        image = null;
        savedPath = null;
        copied = false;
        selectedFile = path;
        checking = true;
        Refresh();
        try
        {
            if (string.IsNullOrEmpty(path)) throw new PatchException(Notice.WrongType);
            image = await Task.Run(() => K3Image.Load(path));
        }
        catch (PatchException error) { issue = error.Reason; }
        catch (Exception error) when (Program.FileError(error)) { issue = Notice.ReadError; }
        finally
        {
            checking = false;
            Refresh();
        }
    }

    private void Perform(object sender, RoutedEventArgs e)
    {
        if (savedPath != null)
        {
            try { Clipboard.SetText(savedPath); copied = true; }
            catch (ExternalException) { MessageBox.Show(this, savedPath, Title); }
            Refresh();
            return;
        }

        if (image == null || checking) return;
        var dialog = new OpenFolderDialog { Title = text["Folder"] };
        if (dialog.ShowDialog(this) == true) SaveTo(dialog.FolderName);
    }

    internal void SaveTo(string folder)
    {
        if (image == null || checking) return;
        try
        {
            savedPath = image.Save(folder);
            issue = null;
            image = null;
        }
        catch (PatchException error) { issue = error.Reason; }
        catch (Exception error) when (Program.FileError(error)) { issue = Notice.WriteError; }
        Refresh();
    }

    private void Refresh()
    {
        LanguageName.Text = text["Language"];
        AutomationProperties.SetName(LanguageButton, LanguageName.Text);
        MinimizeButton.ToolTip = text["Minimize"];
        CloseButton.ToolTip = text["Close"];
        AutomationProperties.SetName(MinimizeButton, text["Minimize"]);
        AutomationProperties.SetName(CloseButton, text["Close"]);
        Intro.Text = text["Intro"];
        bool saved = savedPath != null;
        bool valid = image != null || saved;
        bool rejected = issue != null && !valid;
        Glyph.Foreground = valid ? Success : rejected ? Warning : Accent;
        Glyph.Text = valid ? "\uE73E" : rejected ? "\uE7BA" : "\uE898";
        Headline.Text = saved ? K3Image.OutputName : checking ? text["Checking"] :
            rejected ? text["Rejected"] : image != null ? Path.GetFileName(selectedFile) : text["Drop"];
        Headline.ToolTip = savedPath ?? selectedFile;
        Detail.Text = rejected ? text[issue!.Value.ToString()] : saved ? text["Saved"] :
            image != null ? text["Ready"] : text["Hint"];
        PickText.Text = text[valid ? "Change" : "Browse"];
        Picker.IsEnabled = !checking;
        AutomationProperties.SetName(Picker, $"{PickText.Text}. {Headline.Text}. {Detail.Text}");
        NoteIcon.Foreground = saved ? Success : Warning;
        NoteIcon.Text = saved ? "\uE8B7" : "\uE7BA";
        Note.Text = savedPath ?? (valid && issue != null ? text[issue.Value.ToString()] : text["Risk"]);
        Note.ToolTip = savedPath;
        Primary.IsEnabled = valid;
        ActionText.Text = text[saved ? copied ? "Copied" : "Copy" : "Build"];
        ActionIcon.Text = saved ? "\uE8C8" : "\uE74E";
        AutomationProperties.SetName(Primary, ActionText.Text);
    }
}
