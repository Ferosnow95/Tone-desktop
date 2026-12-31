using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Tone.Controls;
using Tone.Core;
using Tone.Engine;
using Tone.Services;

namespace Tone.Views;

/// <summary>
/// The guided hearing test: ten tones ear by ear, each starting faint, with one button. The tones go straight to
/// the output's own device, past Tone's processing, and stop the moment the dialog is cancelled or loses its window.
/// </summary>
internal static class HearingTest
{
    /// <summary>How long a tone plays before silence counts as "not heard": three pulses.</summary>
    private const int AnswerMs = 2200;

    public static async void Show()
    {
        var route = Live.Route;
        var test = new HearingStaircase();
        using var player = new HearingTonePlayer(route.Address);
        var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(AnswerMs) };

        var ear = Ui.Label("");
        var freq = new TextBlock { FontSize = 40, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = ToneBrushes.Get("ToneTextBrush") };
        var steps = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        for (var i = 0; i < test.Total; i++)
        {
            steps.Children.Add(new Border { Width = 24, Height = 4, CornerRadius = new CornerRadius(2) });
        }
        var say = new TextBlock
        {
            Text = $"Use headphones in a quiet room, at the volume you normally listen at, with other audio paused. Each tone starts very faint and rises. Press the button as soon as you hear one.",
            Style = ToneStyles.Get("ToneBodyText"),
            TextWrapping = TextWrapping.Wrap,
        };
        var main = Ui.Primary("Start");
        main.Height = 56;
        main.MinWidth = 240;
        var skip = Ui.Secondary("Skip this tone");
        var note = Ui.Label("Not a medical test. Saved for this output.");
        var running = new StackPanel { Spacing = 12, Visibility = Visibility.Collapsed, Children = { ear, freq, steps } };
        foreach (FrameworkElement c in running.Children)
        {
            c.HorizontalAlignment = HorizontalAlignment.Center;
        }
        main.HorizontalAlignment = skip.HorizontalAlignment = HorizontalAlignment.Center;
        skip.Visibility = Visibility.Collapsed;
        var content = new StackPanel { Width = 420, Spacing = 16, Children = { say, running, main, skip, note } };
        var dialog = Pickers.Dialog("Hearing match test", content, "Cancel");
        HearingResult? result = null;

        void Stop(string why)
        {
            wait.Stop();
            player.Stop();
            say.Text = why;
            say.Visibility = Visibility.Visible;
            running.Visibility = skip.Visibility = Visibility.Collapsed;
            main.Content = "Start again";
            test = new HearingStaircase();
        }

        void Next()
        {
            wait.Stop();
            if (test.Done)
            {
                player.Stop();
                result = test.Result() with { DeviceName = route.Name };
                say.Text = "What Tone would add for each ear. Higher means that pitch needed more level.\n\n" + string.Join("\n",
                    Hearing.Freqs.Select((f, i) => $"{Fmt.Hz(f)}:  left {Fmt.Db1(result.Left.ElementAtOrDefault(i))},  right {Fmt.Db1(result.Right.ElementAtOrDefault(i))}"));
                say.Visibility = Visibility.Visible;
                running.Visibility = skip.Visibility = Visibility.Collapsed;
                main.Content = "Save and switch on";
                return;
            }
            ear.Text = $"{(test.RightEar ? "Right" : "Left")} ear · tone {test.Index + 1} of {test.Total}";
            freq.Text = Fmt.Hz(test.Freq);
            for (var i = 0; i < steps.Children.Count; i++)
            {
                ((Border)steps.Children[i]).Background = ToneBrushes.Get(i < test.Index ? "ToneTextBrush" : i == test.Index ? "ToneAccentBrush" : "ToneLine3Brush");
            }
            if (!player.Show(test))
            {
                Stop("The test tone could not be played.");
                return;
            }
            wait.Start();
        }

        void Begin()
        {
            say.Visibility = Visibility.Collapsed;
            running.Visibility = skip.Visibility = Visibility.Visible;
            main.Content = "I hear it";
            Next();
        }

        wait.Tick += (_, _) =>
        {
            if (Live.Route.Key != route.Key)
            {
                Stop("The output changed, so the test was stopped.");
                return;
            }
            test.Answer(false);
            Next();
        };
        main.Click += (_, _) =>
        {
            if (result != null)
            {
                Live.Repo.SaveHearing(route.Key, result);
                Live.Edit(p => p with { Fx = p.Fx with { Hearing = p.Fx.Hearing with { On = true } } });
                dialog.Hide();
            }
            else if (running.Visibility == Visibility.Visible)
            {
                test.Answer(true);
                Next();
            }
            else
            {
                Begin();
            }
        };
        skip.Click += (_, _) =>
        {
            test.Skip();
            Next();
        };
        AutomationProperties.SetLiveSetting(ear, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);

        void Left(object sender, WindowActivatedEventArgs e)
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated && wait.IsEnabled)
            {
                Stop("The test stopped when you left the window.");
            }
        }
        App.Main!.Activated += Left;
        // the tone ends with the click on Cancel, not after the closing animation
        dialog.Closing += (_, _) =>
        {
            wait.Stop();
            player.Stop();
        };
        if (App.DemoPage == "hearing")
        {
            say.Visibility = Visibility.Collapsed;
            running.Visibility = skip.Visibility = Visibility.Visible;
            main.Content = "I hear it";
            ear.Text = "Left ear · tone 3 of 10";
            freq.Text = "2 kHz";
            for (var i = 0; i < steps.Children.Count; i++)
            {
                ((Border)steps.Children[i]).Background = ToneBrushes.Get(i < 2 ? "ToneTextBrush" : i == 2 ? "ToneAccentBrush" : "ToneLine3Brush");
            }
        }
        await Pickers.Show(dialog);
        App.Main!.Activated -= Left;
        wait.Stop();
    }
}
