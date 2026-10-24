using System.Diagnostics;
using System.Runtime.InteropServices;

namespace YTDLPGUI;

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
        if (Application.Current is null) return;
        Application.Current.ModalPushed += OnAppResumed; // Updated to use ModalPushed event  
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (Application.Current is null) return;
        Application.Current.ModalPushed -= OnAppResumed; // Updated to use ModalPushed event  
    }

    private void OnAppResumed(object? sender, EventArgs e)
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
        string command = $"/C yt-dlp {url} --js-runtimes node --cookies-from-browser edge";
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

        OpenOrFocusDownloadsFolder();
    }


    private void OpenOrFocusDownloadsFolder()
    {
        string downloadsDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Downloads");

        // Ensure the directory exists
        Directory.CreateDirectory(downloadsDirectory);

        // This section checks for an already open Explorer window
        SHDocVw.ShellWindows shellWindows = new();
        foreach (SHDocVw.InternetExplorer window in shellWindows)
        {
            // Get the folder path from the window's LocationURL
            string currentPath = new Uri(window.LocationURL).LocalPath;

            // Normalize both paths for comparison
            string normalizedDownloadsPath = Path.GetFullPath(downloadsDirectory);
            string normalizedCurrentPath = Path.GetFullPath(currentPath);


            // This check is a bit tricky; often, the window's location is a UNC path.
            // It's best to normalize both paths for comparison.
            if (string.Equals(normalizedCurrentPath, normalizedDownloadsPath, StringComparison.OrdinalIgnoreCase))
            {
                // Found a matching window, now bring it to the foreground
                IntPtr windowHandle = (IntPtr)window.HWND;

                // Restore and focus the window
                if (IsIconic(windowHandle))
                {
                    ShowWindow(windowHandle, SW_RESTORE);
                }
                SetForegroundWindow(windowHandle);


                // Exit the method, no need to open a new window
                return;
            }
        }

        // If no window was found, open a new one
        Process.Start("explorer.exe", downloadsDirectory);
    }

    // WinAPI imports for focusing a window
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(IntPtr hWnd);

    private const int SW_RESTORE = 9;
}
