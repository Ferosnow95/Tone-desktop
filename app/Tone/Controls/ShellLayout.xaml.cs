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

    public ShellLayout()
    {
        InitializeComponent();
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
