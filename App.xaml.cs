namespace YTDLPGUI
{
    public partial class App : Application
    {
        public static event Action<string, string>? UnhandledAppError;

        public App()
        {
            InitializeComponent();

            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                if (e.ExceptionObject is Exception ex)
                {
                    NotifyUnhandledError("Unexpected Application Error", ex.ToString());
                }
            };

            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                e.SetObserved();
                NotifyUnhandledError("Background Task Error", e.Exception.ToString());
            };
        }

        public static void NotifyUnhandledError(string title, string details)
        {
            UnhandledAppError?.Invoke(title, details);
        }

        protected override Window CreateWindow(IActivationState? activationState)
        {
            return new Window(new AppShell())
            {
                Title = "YT-DLP GUI"
            };
        }
    }
}
