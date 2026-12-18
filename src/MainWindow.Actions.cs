using System.Runtime.InteropServices;
using System.Windows;

namespace Sc3Mixer;

public partial class MainWindow
{
    private readonly IActionHost actionHost;
    private CancellationTokenSource? actionRun;

    private void CancelMacro(object sender, RoutedEventArgs e) => actionRun?.Cancel();

    private async Task RunCustom(Pad pad, Binding binding)
    {
        if (actionRun != null)
        {
            RecentAction.Text = Tr("WaitAction");
            return;
        }
        using var run = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        actionRun = run;
        bool macro = binding.Action == Operation.Macro;
        string title = $"{Binding.Names[(int)pad]}   ·   {binding.Summary(Profile)}";
        int step = 0;
        actionTimer.Stop();
        if (macro) StopMacro.Visibility = Visibility.Visible;
        try
        {
            await ActionCatalog.Run(binding.Steps!, actionHost, i =>
            {
                step = i;
                RecentAction.Text = macro ? $"{binding.Title}   ·   {i + 1} / {binding.Steps!.Length}" : title;
            }, run.Token);
            if (!stop.IsCancellationRequested)
                RecentAction.Text = macro ? Tr("ActionDone", binding.Title) : title;
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested)
        {
            RecentAction.Text = Tr("ActionStopped");
        }
        catch (Exception ex)
        {
            string reason = ex switch
            {
                COMException or InvalidCastException => Tr("SwitchFailed"),
                TimeoutException => Tr("AudioTimeout"),
                _ => ex.Message
            };
            string message = (macro ? Tr("StepPrefix", step + 1) : "") + reason;
            RecentAction.Text = message;
            if (selected == pad) Notice.Text = message;
            if (!IsVisible && tray.Visible)
                tray.ShowBalloonTip(3000, Binding.Names[(int)pad], message, System.Windows.Forms.ToolTipIcon.Warning);
        }
        finally
        {
            actionRun = null;
            StopMacro.Visibility = Visibility.Collapsed;
            if (!stop.IsCancellationRequested) actionTimer.Start();
        }
    }
}
