using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;

namespace Editor;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <summary>
    /// The previous attempt closed the splash on MainWindow.Opened, which
    /// never worked: Avalonia's classic desktop lifetime shows whatever is
    /// assigned to desktop.MainWindow itself, immediately once this method
    /// returns — so MainWindow always appeared straight away regardless of
    /// the splash's own timing. The fix (confirmed against Avalonia's own
    /// splash-screen examples) is to make the splash itself desktop.MainWindow
    /// first, so the framework's own auto-show displays *it*, then swap in
    /// the real window afterwards.
    /// </summary>
    /// <summary>Turns off scroll bar auto-hide app-wide. ListBox, TextBox and TreeView templates pass their own
    /// ScrollViewer.AllowAutoHide down (a template binding outranks a ScrollViewer style), so they're set too.</summary>
    private void KeepScrollBarsExpanded()
    {
        foreach (var type in new[] { typeof(ScrollViewer), typeof(ListBox), typeof(TextBox), typeof(TreeView) })
        {
            var style = new Style(x => x.OfType(type));
            style.Setters.Add(new Setter(ScrollViewer.AllowAutoHideProperty, false));
            Styles.Add(style);
        }
        // The standalone canvas bars (CanvasScrollBars) are not inside a ScrollViewer.
        var bars = new Style(x => x.OfType<CanvasScrollBars>().Descendant().OfType<ScrollBar>());
        bars.Setters.Add(new Setter(ScrollBar.AllowAutoHideProperty, false));
        Styles.Add(bars);
    }

    /// <summary>Fluent's CheckBox and RadioButton templates anchor the mark's container to the
    /// top of the control, and the container is one default-height line (32) tall. That equals
    /// the control's height at 100% Font scale, so the mark looks centered; once the scale
    /// grows the label's line past 32 the control grows but the mark stays pinned, riding
    /// above center by half the difference (3.5px at 200%). The anchor is set inside the
    /// theme, where an app style cannot reach it, so center the container as each template
    /// is applied instead. At 100% the container already fills the control, so nothing moves.</summary>
    private static void CenterToggleMarks()
    {
        TemplatedControl.TemplateAppliedEvent.AddClassHandler<CheckBox>((_, e) =>
        {
            if (e.NameScope.Find<Grid>("RootGrid") is { } root
                && root.Children.OfType<Grid>().FirstOrDefault() is { } mark)
                mark.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        });
        TemplatedControl.TemplateAppliedEvent.AddClassHandler<RadioButton>((_, e) =>
        {
            if (e.NameScope.Find<Border>("RootBorder") is { Child: Grid layout }
                && layout.Children.OfType<Grid>().FirstOrDefault() is { } mark)
                mark.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        });
    }

    /// <summary>With a number highlighted, Down only drops the highlight and Up already steps. Dropping it first makes Down step on the first press too.</summary>
    private static void StepNumberBoxesOnDown() =>
        InputElement.KeyDownEvent.AddClassHandler<NumericUpDown>((_, e) =>
        {
            if (e.Key == Key.Down && e.KeyModifiers == KeyModifiers.None
                && e.Source is TextBox { SelectionStart: var from, SelectionEnd: var to } box && from != to)
                box.ClearSelection();
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);

    public override async void OnFrameworkInitializationCompleted()
    {
        try
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                StepNumberBoxesOnDown();
                CenterToggleMarks();
                var splash = new SplashWindow();
                desktop.MainWindow = splash;
                splash.Show();
                var shown = Stopwatch.StartNew();

                var startup = Settings.Load();
                bool recoveryInterrupted = RecoveryStore.BeginRun(desktop.Args?.Contains("--test-recovery", StringComparer.Ordinal) == true);
                Sff.ImageImport.TransparentAlphaThreshold = Settings.Checked(
                    nameof(Settings.SpritesSection.NearestColorAlphaThreshold), startup.Sprites.NearestColorAlphaThreshold,
                    Settings.DefaultNearestColorAlphaThreshold, v => v is >= 0 and <= 255);
                Sff.SheetImport.MinimumSize = Settings.Checked(
                    nameof(Settings.SpritesSection.SheetMinimumSizePixels), startup.Sprites.SheetMinimumSizePixels,
                    Settings.DefaultSheetMinimumSizePixels, v => v is >= 0 and <= 4096);
                int minimum = Settings.Checked(nameof(Settings.GeneralSection.SplashMilliseconds), startup.General.SplashMilliseconds,
                    Settings.DefaultSplashMilliseconds, v => v >= 0);
                if (!startup.General.ScrollBarsAutoHide) KeepScrollBarsExpanded();

                // Let the splash paint before building the main window blocks the UI thread.
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                var window = new MainWindow { RecoveryTestMode = desktop.Args?.Contains("--test-recovery", StringComparer.Ordinal) == true };
                window.RecoveryInterrupted = recoveryInterrupted;

                // Closes only once the minimum duration has elapsed and the main window is up.
                var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                window.Opened += (_, _) => opened.TrySetResult();
                window.ShowActivated = false;
                desktop.MainWindow = window;
                window.Show();
                var ownedSplash = new SplashWindow();
                ownedSplash.Show(window);
                splash.Close();
                splash = ownedSplash;
                window.Closed += (_, _) =>
                {
                    if (splash.IsVisible) splash.Close();
                };
                await opened.Task;

                var left = TimeSpan.FromMilliseconds(minimum) - shown.Elapsed;
                if (left > TimeSpan.Zero) await Task.Delay(left);
                splash.Close();
                window.Activate();

                if (Settings.UnreadableBackupPath is { } badSettings)
                    await Dialogs.ShowMessage(window, "Settings Could Not Be Read",
                        $"settings.json has an error, so the editor started with default settings. "
                        + $"Your file was kept as {Path.GetFileName(badSettings)} in the data folder; fix it and rename it back "
                        + $"to settings.json while the editor is closed.\n\n{Settings.UnreadableReason}");

                // Recovery is always offered first. The launch file opens only if the recovered session was not restored.
                bool recovered = await window.OfferRecovery();

                string? startupPath = desktop.Args?.FirstOrDefault(a => a != "--test-recovery");
                if (startupPath is not null && !recovered)
                    await window.OpenLaunchFile(startupPath);
                else if (startupPath is not null)
                    window.NoteSkippedLaunchFile(startupPath);
                if (window.RecoveryTestMode) window.CaptureRecoveryForTest();
            }
            base.OnFrameworkInitializationCompleted();
        }
        catch (Exception ex)
        {
            CrashLog.Write("OnFrameworkInitializationCompleted", ex);
            Environment.Exit(1); // no window came up; don't leave a headless process behind
        }
    }
}
