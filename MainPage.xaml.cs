namespace YTDLPGUI
{
    public partial class MainPage : ContentPage
    {
        public MainPage()
        {
            InitializeComponent();
            Task.Run(ClearDownloads);
        }

        private void OnURLEntryLoaded(object? sender, EventArgs e) => URLEntry.Focus();

        protected override void OnAppearing()
        {
            base.OnAppearing();
            Application.Current.ModalPushed += OnAppResumed; // Updated to use ModalPushed event  
        }

        protected override void OnDisappearing()
        {
            base.OnDisappearing();
            Application.Current.ModalPushed -= OnAppResumed; // Updated to use ModalPushed event  
        }

        private void OnAppResumed(object sender, EventArgs e)
        {
            Dispatcher.Dispatch(() =>
            {
                URLEntry.Focus();
            });
        }

        private void ClearDownloads()
        {
            string downloadsDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Downloads");
            if (Directory.Exists(downloadsDirectory))
            {
                string[] files = Directory.GetFiles(downloadsDirectory);
                foreach (string file in files)
                {
                    try
                    {
                        File.Delete(file);
                    }
                    catch (IOException)
                    {
                    }
                }
            }
        }

        private void OnTrigger(object? sender, EventArgs e) => Execute();

        private void Execute()
        {
            var url = URLEntry.Text;
            string command = $"/C yt-dlp {url}";
            string downloadsDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Downloads");
            Directory.CreateDirectory(downloadsDirectory);

            var processStartInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "CMD.exe",
                Arguments = command,
                UseShellExecute = false,
                CreateNoWindow = false,
                WorkingDirectory = downloadsDirectory
            };

            var process = new System.Diagnostics.Process
            {
                StartInfo = processStartInfo,
                EnableRaisingEvents = true
            };
            process.Exited += OnDownloadFinished;
            process.Start();
        }

        public void OnDownloadFinished(object? sender, EventArgs e)
        {
            if (sender is null) return;
            var process = (System.Diagnostics.Process)sender;
            int exitCode = process.ExitCode;

            MainThread.BeginInvokeOnMainThread(() =>
            {
                URLEntry.Text = string.Empty;
                if (exitCode != 0)
                    DisplayAlert("Download Failed", "There was an error during the download process. Please check the URL and try again.", "OK");
                else
                    DisplayAlert("Download Finished", "Your download has completed successfully.", "OK");
            });

            if (exitCode != 0)
                return;


            string downloadsDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Downloads");

            var processStartInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = downloadsDirectory,
                UseShellExecute = true
            };

            System.Diagnostics.Process.Start(processStartInfo);
        }
    }

}
