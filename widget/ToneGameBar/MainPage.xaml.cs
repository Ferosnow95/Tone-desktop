using System;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;
using Windows.Web.Http;

namespace ToneGameBar
{
    /// <summary>
    /// Talks to Tone over its loopback API (127.0.0.1:47820). Full widget: processing, outputs,
    /// volume, styles, presets, switches. Compact widget: playing output, mode and volume.
    /// </summary>
    public sealed partial class MainPage : Page
    {
        private const string Api = "http://127.0.0.1:47820";
        private static readonly SolidColorBrush Text = new SolidColorBrush(Color.FromArgb(255, 0xFA, 0xF9, 0xF5));
        private static readonly SolidColorBrush Text2 = new SolidColorBrush(Color.FromArgb(255, 0xC2, 0xC0, 0xB6));
        private static readonly SolidColorBrush Label = new SolidColorBrush(Color.FromArgb(255, 0x9C, 0x9A, 0x92));
        private static readonly SolidColorBrush Accent = new SolidColorBrush(Color.FromArgb(255, 0x5B, 0x8D, 0xEF));
        private static readonly SolidColorBrush Card = new SolidColorBrush(Color.FromArgb(230, 0x29, 0x28, 0x26));
        private static readonly SolidColorBrush Raised = new SolidColorBrush(Color.FromArgb(255, 0x32, 0x31, 0x2E));

        private readonly HttpClient _http = new HttpClient();
        private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        private bool _compact;
        private bool _updating;
        private bool _dragging;

        private readonly ToggleSwitch _power = new ToggleSwitch { OnContent = "On", OffContent = "Off" };
        private readonly Slider _volume = new Slider { Minimum = 0, Maximum = 100, StepFrequency = 1 };
        private readonly TextBlock _output = new TextBlock { FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Text, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly StackPanel _outputs = new StackPanel { Spacing = 4 };
        private readonly StackPanel _modes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        private readonly StackPanel _styles = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        private readonly StackPanel _effects = new StackPanel { Spacing = 2 };
        private readonly TextBlock _status = new TextBlock { Foreground = Label, TextWrapping = TextWrapping.Wrap };

        public MainPage()
        {
            InitializeComponent();
            _timer.Tick += async (s, e) => await PollAsync();
            _power.Toggled += async (s, e) =>
            {
                if (!_updating)
                {
                    await PostAsync("/power?on=" + (_power.IsOn ? "1" : "0"));
                }
            };
            _volume.AddHandler(PointerPressedEvent, new Windows.UI.Xaml.Input.PointerEventHandler((s, e) => _dragging = true), true);
            _volume.AddHandler(PointerReleasedEvent, new Windows.UI.Xaml.Input.PointerEventHandler((s, e) => _dragging = false), true);
            _volume.ValueChanged += async (s, e) =>
            {
                if (!_updating)
                {
                    await PostAsync("/volume?value=" + (int)e.NewValue);
                }
            };
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            _compact = (e.Parameter as WidgetContext)?.Compact == true;
            Build();
            _timer.Start();
            await PollAsync();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e) => _timer.Stop();

        private static TextBlock Section(string text) =>
            new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.Medium, Foreground = Label, Margin = new Thickness(0, 4, 0, 0) };

        private void Build()
        {
            Root.Children.Clear();
            Root.Padding = new Thickness(_compact ? 12 : 16);
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(_output);
            if (!_compact)
            {
                Grid.SetColumn(_power, 1);
                head.Children.Add(_power);
            }
            Root.Children.Add(head);
            Root.Children.Add(_volume);
            Root.Children.Add(Scroller(_modes));
            if (!_compact)
            {
                Root.Children.Add(Section("Outputs"));
                Root.Children.Add(_outputs);
                Root.Children.Add(Section("Styles"));
                Root.Children.Add(Scroller(_styles));
                Root.Children.Add(Section("Effects"));
                Root.Children.Add(_effects);
            }
            Root.Children.Add(_status);
        }

        private static ScrollViewer Scroller(StackPanel row)
        {
            // the rows outlive a rebuild: take them out of their old scroller first
            if (row.Parent is ScrollViewer old)
            {
                old.Content = null;
            }
            return new ScrollViewer
            {
                Content = row,
                HorizontalScrollMode = ScrollMode.Enabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollMode = ScrollMode.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(0, 0, 0, 10),
            };
        }

        private async Task PollAsync()
        {
            try
            {
                string json = await _http.GetStringAsync(new Uri(Api + "/state"));
                Render(JsonObject.Parse(json));
                _status.Text = "";
            }
            catch (Exception)
            {
                _status.Text = "Open Tone on this PC to use the widget.";
            }
        }

        private async Task PostAsync(string path)
        {
            try
            {
                var response = await _http.PostAsync(new Uri(Api + path), new HttpStringContent(""));
                Render(JsonObject.Parse(await response.Content.ReadAsStringAsync()));
            }
            catch (Exception)
            {
                _status.Text = "Open Tone on this PC to use the widget.";
            }
        }

        private void Render(JsonObject s)
        {
            _updating = true;
            try
            {
                _power.IsOn = s.GetNamedBoolean("power", false);
                if (!_dragging)
                {
                    _volume.Value = s.GetNamedNumber("volume", 0);
                }

                string playing = "No output";
                _outputs.Children.Clear();
                foreach (var item in s.GetNamedArray("outputs", new JsonArray()))
                {
                    var o = item.GetObject();
                    string id = o.GetNamedString("id", "");
                    string name = o.GetNamedString("name", "");
                    bool active = o.GetNamedBoolean("active", false);
                    if (active)
                    {
                        playing = name;
                    }
                    var b = new Button
                    {
                        Content = active ? name + " · In use" : name,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Left,
                        Background = active ? Raised : Card,
                        Foreground = active ? Text : Text2,
                        BorderBrush = active ? Accent : null,
                        BorderThickness = new Thickness(active ? 2 : 0, 0, 0, 0),
                        CornerRadius = new CornerRadius(6),
                    };
                    b.Click += async (x, y) => await PostAsync("/output?id=" + Uri.EscapeDataString(id));
                    _outputs.Children.Add(b);
                }
                _output.Text = playing;

                string mode = s.GetNamedString("mode", "");
                _modes.Children.Clear();
                foreach (var m in s.GetNamedArray("modes", new JsonArray()))
                {
                    string name = m.GetString();
                    var t = new ToggleButton { Content = name, IsChecked = name == mode, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 4, 10, 4) };
                    t.Click += async (x, y) => await PostAsync("/mode?name=" + Uri.EscapeDataString(name));
                    _modes.Children.Add(t);
                }

                string style = s.GetNamedString("style", "");
                _styles.Children.Clear();
                foreach (var item in s.GetNamedArray("styles", new JsonArray()))
                {
                    var x = item.GetObject();
                    string id = x.GetNamedString("id", "");
                    var t = new ToggleButton { Content = x.GetNamedString("name", ""), IsChecked = id == style, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 4, 10, 4) };
                    t.Click += async (a, b) => await PostAsync("/style?id=" + Uri.EscapeDataString(id));
                    _styles.Children.Add(t);
                }

                _effects.Children.Clear();
                int i = 0;
                foreach (var item in s.GetNamedArray("effects", new JsonArray()))
                {
                    var fx = item.GetObject();
                    int index = i++;
                    var sw = new ToggleSwitch { Header = fx.GetNamedString("name", ""), IsOn = fx.GetNamedBoolean("on", false) };
                    sw.Toggled += async (x, y) =>
                    {
                        if (!_updating)
                        {
                            await PostAsync("/effect?index=" + index + "&on=" + (sw.IsOn ? "1" : "0"));
                        }
                    };
                    _effects.Children.Add(sw);
                }
            }
            finally
            {
                _updating = false;
            }
        }
    }
}
