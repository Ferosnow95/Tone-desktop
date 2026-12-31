using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace Tone.Controls;

[ContentProperty(Name = nameof(MainContent))]
public sealed partial class ShellLayout : UserControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(ShellLayout), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty QualifierProperty = DependencyProperty.Register(
        nameof(Qualifier), typeof(string), typeof(ShellLayout), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty HeaderControlsProperty = DependencyProperty.Register(
        nameof(HeaderControls), typeof(object), typeof(ShellLayout), new PropertyMetadata(null));

    public static readonly DependencyProperty MainContentProperty = DependencyProperty.Register(
        nameof(MainContent), typeof(object), typeof(ShellLayout), new PropertyMetadata(null));

    public static readonly DependencyProperty DetailsContentProperty = DependencyProperty.Register(
        nameof(DetailsContent), typeof(object), typeof(ShellLayout), new PropertyMetadata(null));

    /// <summary>Whether the details column is hidden (shared by every page).</summary>
    public static bool DetailsCollapsed { get; private set; }

    /// <summary>Space under the shell, set by MainWindow so it matches the space above it (title bar included).</summary>
    public static double BottomInset { get; private set; } = 8;

    private static event Action? LayoutChanged;

    public static event Action? DetailsToggled;

    private static double s_noticeSpace;

    /// <summary>Room left free under every page's content while a notice lies there, so nothing is hidden by it.</summary>
    public static void SetNoticeSpace(double value)
    {
        s_noticeSpace = value;
        LayoutChanged?.Invoke();
    }

    public static void SetBottomInset(double value)
    {
        BottomInset = Math.Max(8, value);
        LayoutChanged?.Invoke();
    }

    public ShellLayout()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            LayoutChanged += ApplyLayout;
            ApplyLayout();
        };
        Unloaded += (_, _) => LayoutChanged -= ApplyLayout;
    }

    private void OnToggleDetails(object sender, RoutedEventArgs e)
    {
        DetailsCollapsed = !DetailsCollapsed;
        LayoutChanged?.Invoke();
        DetailsToggled?.Invoke();
    }

    private void ApplyLayout()
    {
        DetailsColumn.Width = DetailsCollapsed ? new GridLength(0) : new GridLength(280);
        DetailsPane.Visibility = DetailsCollapsed ? Visibility.Collapsed : Visibility.Visible;
        ExpandDetails.Visibility = DetailsCollapsed ? Visibility.Visible : Visibility.Collapsed;
        Root.ColumnSpacing = DetailsCollapsed ? 0 : 8;
        Root.Padding = new Thickness(0, 0, 8, BottomInset);
        MainPresenter.Margin = new Thickness(0, 0, 0, s_noticeSpace);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Qualifier
    {
        get => (string)GetValue(QualifierProperty);
        set => SetValue(QualifierProperty, value);
    }

    public object? HeaderControls
    {
        get => GetValue(HeaderControlsProperty);
        set => SetValue(HeaderControlsProperty, value);
    }

    public object? MainContent
    {
        get => GetValue(MainContentProperty);
        set => SetValue(MainContentProperty, value);
    }

    public object? DetailsContent
    {
        get => GetValue(DetailsContentProperty);
        set => SetValue(DetailsContentProperty, value);
    }

    // Headers read "Title · qualifier", never "Title / qualifier".
    public string FormatQualifier(string qualifier) =>
        string.IsNullOrEmpty(qualifier) ? string.Empty : " · " + qualifier;
}
