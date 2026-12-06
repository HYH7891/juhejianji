using Microsoft.UI.Xaml;

namespace DouJian
{
    public partial class App : Application
    {
        private Window _window;

        public static bool IsLightMode { get; set; }

        public App()
        {
            InitializeComponent();
        }

        protected override void OnLaunched(LaunchActivatedEventArgs args)
        {
            _window = new MainWindow();
            _window.Activate();
        }
    }
}
