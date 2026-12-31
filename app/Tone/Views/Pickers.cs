using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Tone.Controls;
using Tone.Core;
using Tone.Diagnostics;
using Tone.Services;
using Microsoft.Windows.Storage.Pickers;

namespace Tone.Views;

/// <summary>The dialogs behind the effect cards.</summary>
internal static class Pickers
{
    private static bool s_open;

    public static ContentDialog Dialog(string title, UIElement content, string close = "Close") => new()
    {
        XamlRoot = App.Main!.Content.XamlRoot,
        RequestedTheme = ElementTheme.Dark,
        Background = ToneBrushes.Get("ToneShellBrush"),
        Title = title,
        Content = content,
        CloseButtonText = close,
    };

    /// <summary>Only one dialog can be open in a window; a second request is dropped.</summary>
    public static async Task<ContentDialogResult> Show(ContentDialog dialog)
    {
        if (s_open)
        {
            return ContentDialogResult.None;
        }
        s_open = true;
        try
        {
            var plain = ToneStyles.GetButton("ToneDialogButton");
            dialog.PrimaryButtonStyle ??= plain;
            dialog.SecondaryButtonStyle ??= plain;
            dialog.CloseButtonStyle ??= plain;
            // the default button takes this one instead
            dialog.Resources["AccentButtonStyle"] = ToneStyles.GetButton("ToneDialogAccentButton");
            return await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Dialog", ex);
            return ContentDialogResult.None;
        }
        finally
        {
            s_open = false;
        }
    }

    public static async Task<string?> OpenFile(params string[] types)
    {
        try
        {
            // the Windows App SDK picker also works when Tone runs as administrator
            var picker = new FileOpenPicker(App.Main!.AppWindow.Id);
            foreach (var t in types)
            {
                picker.FileTypeFilter.Add(t);
            }
            return (await picker.PickSingleFileAsync())?.Path;
        }
        catch (Exception ex)
        {
            Log.Error("Open file", ex);
            await Tell("Open a file", "The file window could not be opened: " + ex.Message);
            return null;
        }
    }

    private static async Task Tell(string title, string message) =>
        await Show(Dialog(title, new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, "OK"));

    private static TextBlock Status() => new()
    {
        Style = ToneStyles.Get("ToneLabelText"),
        TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>A search box over a long list; only the first matches are built.</summary>
    private static async Task Search<T>(string title, Func<Task<List<T>>> load, Func<List<T>, string, List<T>> search,
        Func<T, string> name, Func<T, string> sub, Func<T, bool> inUse, Func<T, Task> use)
    {
        var box = new TextBox { PlaceholderText = "Search headphones" };
        AutomationProperties.SetName(box, "Search headphones");
        var status = Status();
        var list = new StackPanel { Spacing = 2 };
        var content = new StackPanel
        {
            Width = 420,
            Spacing = 10,
            Children = { box, status, new ScrollViewer { Height = 360, Content = list } },
        };
        var dialog = Dialog(title, content);
        List<T>? all = null;
        var busy = false;

        void Fill()
        {
            list.Children.Clear();
            if (all == null)
            {
                return;
            }
            var found = search(all, box.Text);
            foreach (var item in found.Take(50))
            {
                var used = inUse(item);
                var button = Ui.Secondary(used ? "In use" : "Use", async (_, _) =>
                {
                    if (busy)
                    {
                        return;
                    }
                    busy = true;
                    status.Text = $"Loading {name(item)}…";
                    try
                    {
                        await use(item);
                        dialog.Hide();
                    }
                    catch (Exception ex)
                    {
                        Log.Error("Load " + name(item), ex);
                        status.Text = $"Could not load {name(item)}: {ex.Message}";
                    }
                    busy = false;
                });
                button.IsEnabled = !used;
                AutomationProperties.SetName(button, "Use " + name(item));
                list.Children.Add(Form.Split(Form.Lines(name(item), sub(item)), button));
                list.Children.Add(Ui.Divider());
            }
            status.Text = found.Count == 0 ? "Nothing found." : found.Count > 50 ? $"{found.Count} matches, type to narrow them down." : "";
        }

        box.TextChanged += (_, _) => Fill();
        dialog.Opened += async (_, _) =>
        {
            status.Text = "Loading the list…";
            try
            {
                all = await load();
                Fill();
            }
            catch (Exception ex)
            {
                Log.Error(title, ex);
                status.Text = $"Could not load the list: {ex.Message}. Connect to the internet once; it is kept for offline use.";
            }
        };
        await Show(dialog);
    }

    public static async void AutoEq()
    {
        var route = Live.Route;
        var current = Live.AutoEq?.Profile.Path;
        await Search("AutoEQ profile",
            () => App.Demo ? Task.FromResult(Demo.AutoEqList) : Task.Run(() => Live.AutoEqs.Index()),
            (all, q) => AutoEqParser.Search(all, q),
            e => e.Name, e => e.Path == current ? "In use" : e.Sub, e => e.Path == current,
            async e =>
            {
                var profile = await Task.Run(() => Live.AutoEqs.Profile(e));
                Live.Store.SaveAutoEq(route.Key, route.Name, profile);
                Live.Edit(p => p.With(Toggle.Autoeq, true));
            });
    }

    public static async void Ddc()
    {
        var route = Live.Route;
        var current = Live.Ddc?.Data.Name;
        await Search("DDC library",
            () => Task.Run(() => Live.Ddcs.Index()),
            (all, q) => DdcIndex.Search(all, q),
            e => e.Name, e => e.Sub, e => e.Name == current,
            async e =>
            {
                var data = await Task.Run(() => Live.Ddcs.Load(e));
                Live.Store.SaveDdc(route.Key, route.Name, data);
                Live.Edit(p => p.With(Toggle.Ddc, true));
            });
    }

    public static async void ImportDdc()
    {
        var route = Live.Route;
        if (await OpenFile(".vdc") is not { } path)
        {
            return;
        }
        if (Live.Store.ImportDdc(path) is { } data)
        {
            Live.Store.SaveDdc(route.Key, route.Name, data);
            Live.Edit(p => p.With(Toggle.Ddc, true));
        }
        else
        {
            await Tell("DDC", "That file is not a usable .vdc file.");
        }
    }

    public static async void Impulses()
    {
        var list = new StackPanel { Spacing = 2 };
        var import = false;
        ContentDialog dialog = null!;
        foreach (var id in Live.Impulses.List())
        {
            var used = id == Live.Profile.Capture.ConvolverFile;
            var use = Ui.Secondary(used ? "In use" : "Use", (_, _) =>
            {
                Live.Edit(p => p with { Capture = p.Capture with { ConvolverFile = id }, Switches = p.Switches with { Convolver = true } });
                dialog.Hide();
            });
            AutomationProperties.SetName(use, "Use " + Convolvers.Label(id));
            list.Children.Add(Form.Split(Form.Lines(Convolvers.Label(id), Convolvers.Blurb(id)), use));
            list.Children.Add(Ui.Divider());
        }
        var file = Ui.Secondary("Import file", (_, _) =>
        {
            import = true;
            dialog.Hide();
        });
        var content = new StackPanel
        {
            Width = 420,
            Spacing = 10,
            Children = { new ScrollViewer { MaxHeight = 360, Content = list }, file },
        };
        dialog = Dialog("Impulse response", content);
        await Show(dialog);
        // only one dialog at a time: the file picker opens after this one has closed
        if (import) ImportImpulse();
    }

    public static async void ImportImpulse()
    {
        if (await OpenFile(".wav", ".flac", ".irs") is not { } path)
        {
            return;
        }
        if (Live.Impulses.Import(path) is { } id)
        {
            Live.Edit(p => p with { Capture = p.Capture with { ConvolverFile = id }, Switches = p.Switches with { Convolver = true } });
        }
        else
        {
            await Tell("Impulse response", "That file could not be imported. Use a .wav, .flac or .irs file.");
        }
    }

    /// <summary>Preamp and filters of the profile in use.</summary>
    public static async void EditAutoEq()
    {
        if (Live.AutoEq is not { } assigned)
        {
            return;
        }
        var profile = assigned.Profile;
        var dirty = false;
        var save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        void Save()
        {
            save.Stop();
            if (dirty)
            {
                dirty = false;
                Live.Store.SaveAutoEq(assigned.Key, assigned.DeviceName, profile);
            }
        }
        save.Tick += (_, _) => Save();
        void Change(IEnumerable<ParamFilter> filters, float? preamp = null)
        {
            profile = profile.WithFilters(filters.ToList(), preamp);
            dirty = true;
            save.Stop();
            save.Start();
        }

        var body = new Form();
        var scroll = new ScrollViewer { Width = 420, Height = 420, Content = body.Panel, Padding = new Thickness(0, 0, 14, 0) };
        var open = -1;
        void Build()
        {
            body.Panel.Children.Clear();
            body.Slider("Preamp", -20, 6, 0.5, profile.PreampDb, v => Fmt.Db1((float)v), v => Change(profile.Filters, (float)v));
            for (var i = 0; i < profile.Filters.Count; i++)
            {
                var index = i;
                var f = profile.Filters[i];
                void Set(ParamFilter next) => Change(profile.Filters.Select((x, k) => k == index ? next : x));
                var on = new ToneToggle { IsOn = f.Enabled };
                AutomationProperties.SetName(on, $"Filter {i + 1}");
                on.Toggled += (_, _) => Set(profile.Filters[index] with { Enabled = on.IsOn });
                var title = $"{f.Type.Label()} · {Fmt.Hz(f.Fc)}";
                var head = Form.RowButton(Form.Lines(title, $"{Fmt.Db1(f.GainDb)} · Q {f.Q:0.00}"), () =>
                {
                    open = open == index ? -1 : index;
                    Build();
                }, title);
                body.Add(Form.Split(head, on));
                if (open != i)
                {
                    continue;
                }
                var types = Enum.GetValues<FilterType>();
                body.Segment("Type", types.Select(t => t.Label()).ToList(), (int)f.Type, k => Set(profile.Filters[index] with { Type = types[k] }));
                body.Slider("Frequency", 0, 3, 0.005, Math.Log10(f.Fc / 20), v => Fmt.Hz((float)Math.Round(20 * Math.Pow(10, v))),
                    v => Set(profile.Filters[index] with { Fc = (float)Math.Round(20 * Math.Pow(10, v)) }));
                body.Slider("Gain", -15, 15, 0.1, f.GainDb, v => Fmt.Db1((float)v), v => Set(profile.Filters[index] with { GainDb = (float)Math.Round(v, 1) }));
                body.Slider("Q", 0.2, 8, 0.01, f.Q, v => v.ToString("0.00"), v => Set(profile.Filters[index] with { Q = (float)Math.Round(v, 2) }));
                body.Buttons(("Remove filter", () =>
                {
                    open = -1;
                    Change(profile.Filters.Where((_, k) => k != index));
                    Build();
                }));
            }
            body.Buttons(("Add filter", () =>
            {
                open = profile.Filters.Count;
                Change(profile.Filters.Append(new ParamFilter(FilterType.Pk, 1000f, 0f, 1f)));
                Build();
            }));
        }
        Build();
        await Show(Dialog(profile.Name, scroll, "Done"));
        Save();
    }

    /// <summary>The script picker: search, groups and import.</summary>
    public static async void Scripts(Action<string> added)
    {
        var box = new TextBox();
        AutomationProperties.SetName(box, "Search scripts");
        var tabs = new SegmentedControl { HorizontalAlignment = HorizontalAlignment.Left };
        var list = new StackPanel { Spacing = 2 };
        var status = Status();
        var import = Ui.Secondary("Import file");
        var content = new StackPanel
        {
            Width = 420,
            Spacing = 10,
            Children = { Form.Split(box, import), tabs, new ScrollViewer { Height = 340, Content = list }, status },
        };
        var dialog = Dialog("Add script", content);
        List<ScriptEntry> scripts = [];
        List<string> groups = [];

        void Use(string id)
        {
            added(id);
            Live.Edit(p => p with { Fx = p.Fx with { LiveProg = p.Fx.LiveProg.Add(id) } });
            dialog.Hide();
        }

        void Fill()
        {
            list.Children.Clear();
            var q = box.Text.Trim();
            var group = groups.ElementAtOrDefault(tabs.SelectedIndex);
            var taken = Live.Profile.Fx.LiveProg.Stack.Select(x => x.Id).ToHashSet();
            // a search looks through every group
            foreach (var s in scripts.Where(s => !taken.Contains(s.Id) &&
                (q.Length == 0 ? s.Group == group : s.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || s.Blurb.Contains(q, StringComparison.OrdinalIgnoreCase))))
            {
                var add = Ui.Secondary("Add", (_, _) => Use(s.Id));
                add.IsEnabled = !Live.Profile.Fx.LiveProg.Full;
                AutomationProperties.SetName(add, "Add " + s.Name);
                var buttons = new List<UIElement> { add };
                if (s.User)
                {
                    var delete = Ui.Secondary("Delete", (_, _) =>
                    {
                        Live.Repo.DeleteScript(s.Id);
                        Live.Edit(p => p with { Fx = p.Fx with { LiveProg = p.Fx.LiveProg.Remove(s.Id) } });
                        Load();
                    });
                    AutomationProperties.SetName(delete, "Delete " + s.Name);
                    buttons.Add(delete);
                }
                var lines = Form.Lines(s.Name, s.Blurb);
                foreach (var t in lines.Children.OfType<TextBlock>())
                {
                    t.TextWrapping = TextWrapping.Wrap;
                }
                list.Children.Add(Form.Split(lines, [.. buttons]));
                list.Children.Add(Ui.Divider());
            }
            status.Text = Live.Profile.Fx.LiveProg.Full ? "Three scripts at most. Remove one to add another." : "";
        }

        void Load()
        {
            scripts = Live.Repo.Scripts().Where(s => !s.Hidden && s.Id != LiveProgConfig.DepthId).ToList();
            groups = EelCatalog.Groups.ToList();
            if (scripts.Any(s => s.User))
            {
                groups.Add("My scripts");
            }
            tabs.Segments = string.Join(",", groups);
            box.PlaceholderText = $"Search {scripts.Count} scripts";
            Fill();
        }

        box.TextChanged += (_, _) => Fill();
        tabs.SelectionChanged += (_, _) => Fill();
        import.Click += async (_, _) =>
        {
            if (await OpenFile(".eel") is not { } path)
            {
                return;
            }
            if (Live.Repo.ImportScript(path) is not { } id)
            {
                status.Text = "That file is not a script: it needs a .eel name and @init and @sample sections.";
            }
            else if (Live.Profile.Fx.LiveProg.Full)
            {
                Load();
            }
            else
            {
                Use(id);
            }
        };
        Load();
        await Show(dialog);
    }
}
