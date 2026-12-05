using Microsoft.Gaming.XboxGameBar;
using Windows.ApplicationModel.Activation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace ToneGameBar
{
    /// <summary>Tone's Game Bar widgets ("Tone" full, "ToneCompact" pinned). Also runs as a normal window.</summary>
    sealed partial class App : Application
    {
        private XboxGameBarWidget _widget;

        public App()
        {
            InitializeComponent();
        }

        protected override void OnActivated(IActivatedEventArgs args)
        {
            if (args.Kind == ActivationKind.Protocol &&
                args is IProtocolActivatedEventArgs protocol &&
                protocol.Uri.Scheme.Equals("ms-gamebarwidget") &&
                args is XboxGameBarWidgetActivatedEventArgs widgetArgs &&
                widgetArgs.IsLaunchActivation)
            {
                var frame = new Frame();
                Window.Current.Content = frame;
                _widget = new XboxGameBarWidget(widgetArgs, Window.Current.CoreWindow, frame);
                frame.Navigate(typeof(MainPage), new WidgetContext(_widget, widgetArgs.AppExtensionId == "ToneCompact"));
                Window.Current.Closed += (s, e) => _widget = null;
                Window.Current.Activate();
            }
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            if (!(Window.Current.Content is Frame frame))
            {
                frame = new Frame();
                Window.Current.Content = frame;
            }
            if (frame.Content == null)
            {
                frame.Navigate(typeof(MainPage), new WidgetContext(null, false));
            }
            Window.Current.Activate();
        }
    }

    public sealed class WidgetContext
    {
        public WidgetContext(XboxGameBarWidget widget, bool compact)
        {
            Widget = widget;
            Compact = compact;
        }

        public XboxGameBarWidget Widget { get; }
        public bool Compact { get; }
    }
}
