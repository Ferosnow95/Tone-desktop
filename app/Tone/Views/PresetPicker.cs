using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.Windows.Storage.Pickers;
using Tone.Controls;
using Tone.Diagnostics;
using Tone.Services;
using Grid = Microsoft.UI.Xaml.Controls.Grid;

namespace Tone.Views;

/// <summary>The preset button of the header and its list. Factory presets are read-only.</summary>
internal sealed class PresetPicker
{
    private const double Wide = 208, RowWide = 250;

    private readonly Action<FrameworkElement> _copy;
    private readonly TextBlock _label = Ui.Text("");
    private readonly StackPanel _list = new() { Width = RowWide };
    private readonly Flyout _flyout;
    private readonly ScrollViewer _scroll;
    private readonly StackPanel _commands = new() { Width = RowWide };

    public Button Button { get; }

    /// <param name="copy">Opens the menu of outputs to copy the settings to, at the given element.</param>
    public PresetPicker(Action<FrameworkElement> copy)
    {
        _copy = copy;
        _label.Foreground = ToneBrushes.Get("ToneTextBrush");
        _label.TextLineBounds = TextLineBounds.Tight;
        _label.VerticalAlignment = VerticalAlignment.Center;
        // the button's own width less its border and padding
        var content = new Grid { Width = Wide - 34, ColumnSpacing = 8 };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.Children.Add(_label);
        var chevron = Ui.Icon("\uE70D", 12);
        chevron.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(chevron, 1);
        content.Children.Add(chevron);
        Button = Ui.Secondary("");
        Button.Content = content;
        Button.Width = Wide;
        AutomationProperties.SetAutomationId(Button, "preset");

        var presenter = new Style(typeof(FlyoutPresenter));
        presenter.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(6)));
        presenter.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, RowWide + 40));
        presenter.Setters.Add(new Setter(Control.BackgroundProperty, ToneBrushes.Get("ToneCardBrush")));
        // only the presets scroll: the commands under them are always in sight
        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _list };
        _flyout = new Flyout
        {
            Content = new StackPanel { Children = { _scroll, _commands } },
            Placement = FlyoutPlacementMode.BottomEdgeAlignedRight,
            FlyoutPresenterStyle = presenter,
        };
        _flyout.Opening += (_, _) => Fill();
        Button.Flyout = _flyout;
        Update();
    }

    public void Show() => _flyout.ShowAt(Button);

    public void Update()
    {
        var text = SessionHost.Store == null ? "No preset" : Presets.Label();
        _label.Text = text;
        AutomationProperties.SetName(Button, "Preset: " + text);
        ToolTipService.SetToolTip(Button, text);
    }

    private void Fill()
    {
        _list.Children.Clear();
        _commands.Children.Clear();
        _scroll.MaxHeight = Math.Max(144, Button.XamlRoot.Size.Height - 270);
        if (SessionHost.Store != null)
        {
            var current = Presets.InUse(Live.Route.Key);
            // the user's own come first
            foreach (var p in Presets.List())
            {
                _list.Children.Add(Row(p, p.Name == current));
            }
        }
        var divider = Ui.Divider();
        divider.Margin = new Thickness(2, 6, 2, 6);
        _commands.Children.Add(divider);
        _commands.Children.Add(Command("Save as preset…", SaveAsync));
        _commands.Children.Add(Command("Import…", ImportAsync));
        _commands.Children.Add(Command("Copy to another output…", () =>
        {
            _copy(Button);
            return Task.CompletedTask;
        }));
    }

    /// <summary>Closes the list first: a dialog or a menu cannot open over it.</summary>
    private Button Command(string text, Func<Task> run)
    {
        var label = Ui.Text(text);
        label.Foreground = ToneBrushes.Get("ToneTextBrush");
        var b = Form.RowButton(label, async () =>
        {
            _flyout.Hide();
            await Run(run);
        }, text);
        b.Height = Ui.ControlHeight;
        b.Padding = new Thickness(10, 0, 10, 0);
        return b;
    }

    private Grid Row(PresetInfo preset, bool current)
    {
        var name = Ui.Text(preset.Name);
        name.Foreground = ToneBrushes.Get("ToneTextBrush");
        var content = new Grid { ColumnSpacing = 8 };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.Children.Add(name);
        if (!preset.Factory)
        {
            var yours = Ui.Label("Yours");
            Grid.SetColumn(yours, 1);
            content.Children.Add(yours);
        }
        var apply = Form.RowButton(content, async () =>
        {
            _flyout.Hide();
            await Run(() =>
            {
                Presets.Apply(preset);
                return Task.CompletedTask;
            });
        }, "Apply " + preset.Name);
        apply.Height = Ui.ControlHeight;
        apply.Padding = new Thickness(10, 0, 10, 0);
        if (current)
        {
            apply.Background = ToneBrushes.Get("ToneRaisedBrush");
        }
        // factory presets have only Export, on the right click; the user's own also have the "..." button
        var row = new Grid { ColumnSpacing = 2 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(apply);

        var menu = new MenuFlyout();
        Item(menu, "Export", () =>
        {
            App.Main?.Notice("Exported to " + Presets.Export(preset));
            return Task.CompletedTask;
        });
        if (!preset.Factory)
        {
            Item(menu, "Rename…", () => RenameAsync(preset));
            Item(menu, "Delete…", () => DeleteAsync(preset));
        }
        // the right click (or the menu key) on the row
        apply.ContextFlyout = menu;
        if (!preset.Factory)
        {
            var more = Ui.IconButton("\uE712", "More for " + preset.Name, 14);
            more.Flyout = menu;
            Grid.SetColumn(more, 1);
            row.Children.Add(more);
        }
        return row;
    }

    private void Item(MenuFlyout menu, string text, Func<Task> run)
    {
        var item = new MenuFlyoutItem { Text = text };
        item.Click += async (_, _) =>
        {
            _flyout.Hide();
            await Run(run);
        };
        menu.Items.Add(item);
    }

    private async Task Run(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            Log.Error("Presets", ex);
            App.Main?.Notice(ex.Message);
        }
        Update();
    }

    private async Task<string?> AskName(string title, string text, string accept)
    {
        var box = new TextBox { PlaceholderText = "Preset name", Text = text };
        AutomationProperties.SetName(box, "Preset name");
        var dialog = new ContentDialog
        {
            XamlRoot = Button.XamlRoot,
            Title = title,
            Content = box,
            PrimaryButtonText = accept,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        return await Pickers.Show(dialog) == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(box.Text) ? box.Text : null;
    }

    private async Task SaveAsync()
    {
        if (await AskName("New preset", "", "Save") is { } name)
        {
            App.Main?.Notice("Saved " + Presets.SaveFrom(name));
        }
    }

    private async Task RenameAsync(PresetInfo preset)
    {
        if (await AskName("Rename " + preset.Name, preset.Name, "Rename") is { } name)
        {
            Presets.Rename(preset, name);
        }
    }

    private async Task DeleteAsync(PresetInfo preset)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = Button.XamlRoot,
            Title = $"Delete {preset.Name}?",
            Content = "This can't be undone.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await Pickers.Show(dialog) == ContentDialogResult.Primary)
        {
            Presets.Delete(preset);
        }
    }

    private async Task ImportAsync()
    {
        var picker = new FileOpenPicker(App.Main!.AppWindow.Id);
        picker.FileTypeFilter.Add(".json");
        picker.FileTypeFilter.Add(".fac");
        var file = await picker.PickSingleFileAsync();
        if (file != null)
        {
            App.Main?.Notice(Presets.Import(file.Path));
        }
    }
}
