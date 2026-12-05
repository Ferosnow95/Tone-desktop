using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Tone.Controls;
using Tone.Diagnostics;
using Tone.Engine;
using Tone.Services;
using Windows.Storage.Pickers;

namespace Tone.Views;

/// <summary>Preset list. Apply loads a preset into the selected output's chain. Factory presets are read-only.</summary>
public sealed partial class PresetsPage : Page, IEngineAware
{
    private readonly StackPanel _list = new() { Spacing = 0 };
    private readonly StackPanel _details = new() { Spacing = 14, Padding = new Thickness(6, 18, 4, 4) };
    private readonly TextBlock _status = Ui.Label("");
    private PresetInfo? _selected;

    public PresetsPage()
    {
        InitializeComponent();
        Shell.HeaderControls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                Ui.Secondary("Import", async (_, _) => await ImportAsync()),
                Ui.Secondary("Import from FxSound", (_, _) => Run(() =>
                {
                    int n = Presets.ImportFromFxSound();
                    _status.Text = n == 0 ? "No FxSound presets found." : $"Imported {n} preset{(n == 1 ? "" : "s")}.";
                })),
                Ui.Primary("New from current", async (_, _) => await NewFromCurrentAsync()),
            },
        };
        Shell.MainContent = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel { Spacing = 12, Padding = new Thickness(0, 0, 12, 0), Children = { _status, Ui.Card(_list, 0) } },
        };
        Shell.DetailsContent = _details;
        Loaded += (_, _) =>
        {
            OutputState.SelectionChanged += Refresh;
            OutputState.ProfileChanged += Refresh;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            OutputState.SelectionChanged -= Refresh;
            OutputState.ProfileChanged -= Refresh;
        };
    }

    private void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Log.Error("Presets", ex);
            _status.Text = ex.Message;
        }
        Refresh();
    }

    public void Refresh()
    {
        Shell.Qualifier = OutputState.Selected is { } d ? OutputState.ShortName(d) : "Global";
        _list.Children.Clear();
        if (!ToneEngine.IsAvailable)
        {
            _list.Children.Add(new Border { Padding = new Thickness(16), Child = Ui.Label("Presets need the audio engine.") });
            BuildDetails();
            return;
        }
        string? current = OutputState.EffectiveProfile(OutputState.SelectedId).Preset;
        var presets = Presets.List();
        foreach (var p in presets)
        {
            var row = new Grid { Padding = new Thickness(16, 10, 16, 10), ColumnSpacing = 12, Background = ToneBrushes.Get(p == _selected ? "ToneRaisedBrush" : "ToneTransparentBrush") };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = Ui.Text(p.Name, "ToneBodyText");
            name.Foreground = ToneBrushes.Get("ToneTextBrush");
            row.Children.Add(name);
            var type = Ui.Label(p.Factory ? "Factory" : "Yours");
            Grid.SetColumn(type, 1);
            row.Children.Add(type);
            var used = Ui.Text(p.Name == current ? "In use" : Presets.UsedBy(p.Name));
            if (p.Name == current)
            {
                used.Foreground = ToneBrushes.Get("ToneAccentBrush");
            }
            Grid.SetColumn(used, 2);
            row.Children.Add(used);
            var apply = Ui.Secondary(p.Name == current ? "Applied" : "Apply", (_, _) => Run(() => Presets.ApplyTo(p, OutputState.SelectedId)));
            Grid.SetColumn(apply, 3);
            row.Children.Add(apply);
            foreach (FrameworkElement c in row.Children)
            {
                c.VerticalAlignment = VerticalAlignment.Center;
            }
            row.Tapped += (_, _) =>
            {
                _selected = p;
                Refresh();
            };
            _list.Children.Add(row);
            _list.Children.Add(Ui.Divider());
        }
        if (presets.Count == 0)
        {
            _list.Children.Add(new Border { Padding = new Thickness(16), Child = Ui.Label("No presets yet.") });
        }
        BuildDetails();
    }

    private void BuildDetails()
    {
        _details.Children.Clear();
        if (_selected is not { } p)
        {
            _details.Children.Add(Ui.Label("Select a preset"));
            return;
        }
        _details.Children.Add(Ui.Title(p.Name));
        _details.Children.Add(Ui.Label(p.Factory ? "Factory preset · read-only" : "Your preset"));
        _details.Children.Add(Ui.Row("Used by", Ui.Value(Presets.UsedBy(p.Name) is { Length: > 0 } u ? u : "None")));
        _details.Children.Add(Ui.Divider());
        var apply = Ui.Primary("Apply to " + (OutputState.Selected is { } d ? OutputState.ShortName(d) : "global"), (_, _) => Run(() => Presets.ApplyTo(p, OutputState.SelectedId)));
        apply.HorizontalAlignment = HorizontalAlignment.Stretch;
        _details.Children.Add(apply);
        var dup = Ui.Secondary("Duplicate", (_, _) => Run(() => Presets.Duplicate(p, p.Name + " copy")));
        dup.HorizontalAlignment = HorizontalAlignment.Stretch;
        _details.Children.Add(dup);
        var export = Ui.Secondary("Export", (_, _) => Run(() =>
        {
            string dir = Presets.Export(p);
            _status.Text = "Exported to " + dir;
        }));
        export.HorizontalAlignment = HorizontalAlignment.Stretch;
        _details.Children.Add(export);
        if (!p.Factory)
        {
            var delete = Ui.Destructive("Delete preset", async (_, _) =>
            {
                var dialog = new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    Title = $"Delete {p.Name}?",
                    Content = "This can't be undone.",
                    PrimaryButtonText = "Delete",
                    CloseButtonText = "Cancel",
                    DefaultButton = ContentDialogButton.Close,
                };
                if (await dialog.ShowAsync() == ContentDialogResult.Primary)
                {
                    _selected = null;
                    Run(() => Presets.Delete(p));
                }
            });
            delete.Margin = new Thickness(0, 12, 0, 0);
            _details.Children.Add(delete);
        }
    }

    private async Task ImportAsync()
    {
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".fac");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.Main));
            var file = await picker.PickSingleFileAsync();
            if (file != null)
            {
                Run(() => _status.Text = "Imported " + Presets.Import(file.Path));
            }
        }
        catch (Exception ex)
        {
            Log.Error("Import preset", ex);
            _status.Text = ex.Message;
        }
    }

    private async Task NewFromCurrentAsync()
    {
        var box = new TextBox { PlaceholderText = "Preset name" };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "New preset",
            Content = box,
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(box.Text))
        {
            string name = string.Concat(box.Text.Trim().Split(Path.GetInvalidFileNameChars()));
            Run(() =>
            {
                Presets.SaveFrom(name, OutputState.SelectedId);
                _status.Text = "Saved " + name;
            });
        }
    }
}
