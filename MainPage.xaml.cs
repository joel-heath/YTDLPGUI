using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace YTDLPGUI;

public partial class MainPage : ContentPage
{
    private enum AudioDownloadFormat
    {
        Untouched,
        M4aAac,
        Wav
    }

    private bool _useEdgeCookies = true;
    private string _configuredDownloadsDirectory = string.Empty;
    private bool _hasCheckedOldDownloads;
    private bool _isBusy;
    private CancellationTokenSource? _activeCommandCts;

    private static string AppConfigDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YTDLPGUI");

    private static string SettingsFilePath =>
        Path.Combine(AppConfigDirectory, "settings.txt");

    private static string LegacySettingsFilePath =>
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt");

    private static string DefaultDownloadsDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "YTDLPGUI", "Downloads");

    private string DownloadsDirectory => ResolveDownloadsDirectory(_configuredDownloadsDirectory);

    private bool IsAnyPopupOpen =>
        OldDownloadsPopupOverlay.IsVisible ||
        NoticePopupOverlay.IsVisible ||
        SettingsPopupOverlay.IsVisible ||
        OutputPopupOverlay.IsVisible;

    public MainPage()
    {
        InitializeComponent();
        LoadSettingsSafe();
        UpdateEdgeCookiesButtonVisual();
        UpdateDownloadsFolderUi();
        UpdateAudioFormatOptionsState();
    }

    private void OnURLEntryLoaded(object? sender, EventArgs e)
    {
        if (!IsAnyPopupOpen)
        {
            FocusUrlEntrySafe();
        }
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();

        App.UnhandledAppError -= OnUnhandledAppError;
        App.UnhandledAppError += OnUnhandledAppError;

        if (Application.Current is not null)
        {
            Application.Current.ModalPushed -= OnAppResumed;
            Application.Current.ModalPushed += OnAppResumed; // Updated to use ModalPushed event
        }

        if (!_hasCheckedOldDownloads)
        {
            _hasCheckedOldDownloads = true;
            CheckForOldDownloadsOnStartup();
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();

        App.UnhandledAppError -= OnUnhandledAppError;

        if (Application.Current is not null)
        {
            Application.Current.ModalPushed -= OnAppResumed; // Updated to use ModalPushed event
        }
    }

    private void OnAppResumed(object? sender, EventArgs e)
    {
        Dispatcher.Dispatch(() =>
        {
            if (!IsAnyPopupOpen)
            {
                FocusUrlEntrySafe();
            }
        });
    }

    private void OnUnhandledAppError(string title, string details)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            ShowCommandOutputPopup(
                title: title,
                subtitle: "An unexpected error was caught safely instead of crashing the app:",
                historyText: details,
                isError: true);
        });
    }

    private void FocusUrlEntrySafe()
    {
        try
        {
            URLEntry.Focus();
        }
        catch
        {
            // Ignore focus exceptions during window transitions
        }
    }

    #region Settings (Edge cookies & Downloads folder)

    private static string ResolveDownloadsDirectory(string? configuredPath)
    {
        if (TryValidateDownloadsDirectory(configuredPath, out string resolvedPath, out _))
        {
            return resolvedPath;
        }

        return DefaultDownloadsDirectory;
    }

    private static bool TryValidateDownloadsDirectory(string? rawInput, out string resolvedPath, out string errorMessage)
    {
        errorMessage = string.Empty;
        string trimmed = (rawInput ?? string.Empty).Trim().Trim('"');

        if (string.IsNullOrWhiteSpace(trimmed))
        {
            resolvedPath = DefaultDownloadsDirectory;
            return true;
        }

        string expanded = Environment.ExpandEnvironmentVariables(trimmed);

        if (!Path.IsPathFullyQualified(expanded))
        {
            resolvedPath = string.Empty;
            errorMessage = "Please enter an absolute folder path (e.g. D:\\Cache\\Apps\\YTDLPGUI or %LOCALAPPDATA%\\Programs\\YTDLPGUI\\Downloads).";
            return false;
        }

        string fullPath;
        try
        {
            fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(expanded));
        }
        catch (Exception ex)
        {
            resolvedPath = string.Empty;
            errorMessage = $"Invalid folder path: {ex.Message}";
            return false;
        }

        string? pathRoot = Path.GetPathRoot(fullPath);
        if (!string.IsNullOrEmpty(pathRoot) &&
            string.Equals(fullPath, Path.TrimEndingDirectorySeparator(pathRoot), StringComparison.OrdinalIgnoreCase))
        {
            resolvedPath = string.Empty;
            errorMessage = "Please choose a subfolder rather than a drive root.";
            return false;
        }

        string[] protectedRoots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        ];

        foreach (string protectedRoot in protectedRoots)
        {
            if (!string.IsNullOrWhiteSpace(protectedRoot) &&
                string.Equals(fullPath, Path.TrimEndingDirectorySeparator(Path.GetFullPath(protectedRoot)), StringComparison.OrdinalIgnoreCase))
            {
                resolvedPath = string.Empty;
                errorMessage = $"Please choose a dedicated subfolder instead of \"{protectedRoot}\".";
                return false;
            }
        }

        resolvedPath = fullPath;
        return true;
    }

    private void LoadSettingsSafe()
    {
        try
        {
            string? pathToRead = File.Exists(SettingsFilePath)
                ? SettingsFilePath
                : (File.Exists(LegacySettingsFilePath) ? LegacySettingsFilePath : null);

            if (pathToRead is null)
                return;

            foreach (string line in File.ReadAllLines(pathToRead))
            {
                if (line.StartsWith("UseEdgeCookies=", StringComparison.OrdinalIgnoreCase))
                {
                    string valuePart = line["UseEdgeCookies=".Length..].Trim();
                    if (bool.TryParse(valuePart, out bool parsed))
                    {
                        _useEdgeCookies = parsed;
                    }
                }
                else if (line.StartsWith("DownloadsDirectory=", StringComparison.OrdinalIgnoreCase))
                {
                    string valuePart = line["DownloadsDirectory=".Length..].Trim();
                    if (TryValidateDownloadsDirectory(valuePart, out _, out _))
                    {
                        _configuredDownloadsDirectory = valuePart;
                    }
                }
            }
        }
        catch
        {
            _useEdgeCookies = true;
            _configuredDownloadsDirectory = string.Empty;
        }
    }

    private bool SaveSettingsSafe(out string? errorMessage)
    {
        errorMessage = null;
        try
        {
            Directory.CreateDirectory(AppConfigDirectory);

            var sb = new StringBuilder();
            sb.AppendLine($"UseEdgeCookies={_useEdgeCookies}");
            sb.AppendLine($"DownloadsDirectory={_configuredDownloadsDirectory}");

            File.WriteAllText(SettingsFilePath, sb.ToString());
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    private void UpdateDownloadsFolderUi()
    {
        string activeDir = DownloadsDirectory;
        ToolTipProperties.SetText(OpenDownloadsBtn, $"Open Downloads folder: {activeDir}");
    }

    private void OnToggleEdgeCookiesClicked(object? sender, EventArgs e)
    {
        _useEdgeCookies = !_useEdgeCookies;
        SaveSettingsSafe(out _);
        UpdateEdgeCookiesButtonVisual();
    }

    private void UpdateEdgeCookiesButtonVisual()
    {
        if (_useEdgeCookies)
        {
            EdgeCookiesBtn.Text = "Edge Cookies: ON";
            EdgeCookiesBtn.BackgroundColor = Color.FromArgb("#1B7F3B");
            ToolTipProperties.SetText(EdgeCookiesBtn, "--cookies-from-browser edge is ENABLED (click to disable)");
        }
        else
        {
            EdgeCookiesBtn.Text = "Edge Cookies: OFF";
            EdgeCookiesBtn.BackgroundColor = Color.FromArgb("#555555");
            ToolTipProperties.SetText(EdgeCookiesBtn, "--cookies-from-browser edge is DISABLED (click to enable)");
        }
    }

    private void OnSettingsClicked(object? sender, EventArgs e)
    {
        if (_isBusy || IsAnyPopupOpen)
            return;

        DownloadsFolderEntry.Text = string.IsNullOrWhiteSpace(_configuredDownloadsDirectory)
            ? DefaultDownloadsDirectory
            : _configuredDownloadsDirectory;
        SettingsFileInfoLabel.Text = $"Config: {SettingsFilePath}";
        SettingsErrorLabel.Text = string.Empty;
        SettingsErrorLabel.IsVisible = false;
        SettingsPopupOverlay.IsVisible = true;
    }

    private async void OnBrowseDownloadsFolderClicked(object? sender, EventArgs e)
    {
#if WINDOWS
        try
        {
            var picker = new Windows.Storage.Pickers.FolderPicker
            {
                SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.Downloads
            };
            picker.FileTypeFilter.Add("*");

            if (Window?.Handler?.PlatformView is Microsoft.UI.Xaml.Window nativeWindow)
            {
                IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(nativeWindow);
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
            }

            Windows.Storage.StorageFolder? folder = await picker.PickSingleFolderAsync();
            if (folder is not null && !string.IsNullOrWhiteSpace(folder.Path))
            {
                DownloadsFolderEntry.Text = folder.Path;
                SettingsErrorLabel.IsVisible = false;
            }
        }
        catch (Exception ex)
        {
            SettingsErrorLabel.Text = $"Could not open folder picker: {ex.Message}";
            SettingsErrorLabel.IsVisible = true;
        }
#else
        await Task.CompletedTask;
#endif
    }

    private void OnResetDownloadsFolderClicked(object? sender, EventArgs e)
    {
        DownloadsFolderEntry.Text = DefaultDownloadsDirectory;
        SettingsErrorLabel.Text = string.Empty;
        SettingsErrorLabel.IsVisible = false;
    }

    private void OnCancelSettingsClicked(object? sender, EventArgs e)
    {
        SettingsPopupOverlay.IsVisible = false;
        if (!IsAnyPopupOpen)
        {
            FocusUrlEntrySafe();
        }
    }

    private void OnSaveSettingsClicked(object? sender, EventArgs e)
    {
        string rawInput = (DownloadsFolderEntry.Text ?? string.Empty).Trim().Trim('"');

        if (!TryValidateDownloadsDirectory(rawInput, out string resolvedPath, out string validationError))
        {
            SettingsErrorLabel.Text = validationError;
            SettingsErrorLabel.IsVisible = true;
            return;
        }

        // Verify the directory can be created / accessed
        try
        {
            Directory.CreateDirectory(resolvedPath);
        }
        catch (Exception ex)
        {
            SettingsErrorLabel.Text = $"Cannot create or access folder: {ex.Message}";
            SettingsErrorLabel.IsVisible = true;
            return;
        }

        // Store empty when matching default so default behavior stays portable; otherwise store user's configured path
        string normalizedDefault = Path.TrimEndingDirectorySeparator(Path.GetFullPath(DefaultDownloadsDirectory));
        _configuredDownloadsDirectory = string.Equals(resolvedPath, normalizedDefault, StringComparison.OrdinalIgnoreCase) &&
                                        !rawInput.Contains('%')
            ? string.Empty
            : rawInput;

        if (!SaveSettingsSafe(out string? saveError))
        {
            SettingsErrorLabel.Text = $"Failed to save settings: {saveError}";
            SettingsErrorLabel.IsVisible = true;
            return;
        }

        UpdateDownloadsFolderUi();
        SettingsPopupOverlay.IsVisible = false;

        if (!IsAnyPopupOpen)
        {
            FocusUrlEntrySafe();
        }
    }

    #endregion

    #region Download Options (Audio only / Audio format)

    private void OnAudioOnlyCheckedChanged(object? sender, CheckedChangedEventArgs e)
    {
        UpdateAudioFormatOptionsState();
    }

    private void OnAudioOnlyLabelTapped(object? sender, TappedEventArgs e)
    {
        if (AudioOnlyCheckBox.IsEnabled)
        {
            AudioOnlyCheckBox.IsChecked = !AudioOnlyCheckBox.IsChecked;
        }
    }

    private AudioDownloadFormat GetSelectedAudioFormat()
    {
        if (ConvertToM4aRadio.IsChecked)
            return AudioDownloadFormat.M4aAac;

        if (ConvertToWavRadio.IsChecked)
            return AudioDownloadFormat.Wav;

        return AudioDownloadFormat.Untouched;
    }

    private void UpdateAudioFormatOptionsState()
    {
        bool audioOnly = AudioOnlyCheckBox.IsChecked;
        AudioFormatOptionsContainer.IsVisible = audioOnly;

        if (audioOnly &&
            !LeaveAudioUntouchedRadio.IsChecked &&
            !ConvertToM4aRadio.IsChecked &&
            !ConvertToWavRadio.IsChecked)
        {
            ConvertToM4aRadio.IsChecked = true;
        }

        bool optionsEnabled = !_isBusy && audioOnly;
        LeaveAudioUntouchedRadio.IsEnabled = optionsEnabled;
        ConvertToM4aRadio.IsEnabled = optionsEnabled;
        ConvertToWavRadio.IsEnabled = optionsEnabled;
        AudioFormatOptionsContainer.Opacity = optionsEnabled ? 1.0 : 0.4;
    }

    #endregion

    #region Startup Old Downloads Prompt & Cleanup

    private void CheckForOldDownloadsOnStartup()
    {
        try
        {
            string downloadsDirectory = DownloadsDirectory;
            if (!Directory.Exists(downloadsDirectory))
                return;

            string[] existingEntries = Directory.GetFileSystemEntries(downloadsDirectory);
            if (existingEntries.Length == 0)
                return;

            OldDownloadsDetailLabel.Text = existingEntries.Length == 1
                ? $"1 item was found in:\n{downloadsDirectory}"
                : $"{existingEntries.Length} items were found in:\n{downloadsDirectory}";

            OldDownloadsPopupOverlay.IsVisible = true;
        }
        catch (Exception ex)
        {
            ShowCommandOutputPopup(
                title: "Error Checking Downloads Folder",
                subtitle: "Could not inspect the Downloads folder at startup.",
                historyText: ex.ToString(),
                isError: true);
        }
    }

    private void OnKeepOldDownloadsClicked(object? sender, EventArgs e)
    {
        OldDownloadsPopupOverlay.IsVisible = false;
        FocusUrlEntrySafe();
    }

    private async void OnDeleteOldDownloadsClicked(object? sender, EventArgs e)
    {
        OldDownloadsPopupOverlay.IsVisible = false;

        string downloadsDirectory = DownloadsDirectory;
        List<string> failedItems = await Task.Run(() => ClearDownloads(downloadsDirectory));
        if (failedItems.Count > 0)
        {
            ShowNoticePopup(
                "Some Files Could Not Be Deleted",
                $"Could not delete {failedItems.Count} item(s) because they may still be open in another program:\n" +
                string.Join("\n", failedItems.Take(5)));
        }
        else
        {
            FocusUrlEntrySafe();
        }
    }

    private static List<string> ClearDownloads(string downloadsDirectory)
    {
        List<string> failed = [];
        try
        {
            if (!Directory.Exists(downloadsDirectory))
                return failed;

            foreach (string file in Directory.GetFiles(downloadsDirectory))
            {
                try
                {
                    FileAttributes attrs = File.GetAttributes(file);
                    if ((attrs & FileAttributes.ReadOnly) != 0)
                    {
                        File.SetAttributes(file, attrs & ~FileAttributes.ReadOnly);
                    }
                    File.Delete(file);
                }
                catch
                {
                    failed.Add(Path.GetFileName(file));
                }
            }

            foreach (string dir in Directory.GetDirectories(downloadsDirectory))
            {
                try
                {
                    Directory.Delete(dir, recursive: true);
                }
                catch
                {
                    failed.Add(Path.GetFileName(dir));
                }
            }
        }
        catch (Exception ex)
        {
            failed.Add(ex.Message);
        }

        return failed;
    }

    #endregion

    #region Download & Update Actions

    private async void OnTrigger(object? sender, EventArgs e)
    {
        if (_isBusy || IsAnyPopupOpen)
            return;

        await ExecuteDownloadAsync();
    }

    private async void OnUpdateClicked(object? sender, EventArgs e)
    {
        if (_isBusy || IsAnyPopupOpen)
            return;

        CommandResult result = await RunCommandWithUiAsync(
            displayCommand: "yt-dlp -U",
            statusTitle: "Updating yt-dlp...");

        if (result.WasCancelled)
            return;

        if (!result.Succeeded)
        {
            ShowCommandOutputPopup(
                title: "yt-dlp Update Failed",
                subtitle: "yt-dlp -U exited with an error. Full CMD history is shown below:",
                historyText: result.FullHistory,
                isError: true);
        }
        else
        {
            ShowCommandOutputPopup(
                title: "yt-dlp Update Complete",
                subtitle: "Output from yt-dlp -U:",
                historyText: result.FullHistory,
                isError: false);
        }
    }

    private async Task ExecuteDownloadAsync()
    {
        try
        {
            string rawUrl = URLEntry.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(rawUrl))
            {
                ShowNoticePopup("Missing URL", "Please enter a YouTube URL first.");
                return;
            }

            string rawStart = StartTimeEntry.Text?.Trim() ?? string.Empty;
            string rawEnd = EndTimeEntry.Text?.Trim() ?? string.Empty;

            bool hasStart = !string.IsNullOrWhiteSpace(rawStart);
            bool hasEnd = !string.IsNullOrWhiteSpace(rawEnd);

            double startSeconds = 0;
            double endSeconds = 0;
            string cleanStart = string.Empty;
            string cleanEnd = string.Empty;

            if (hasStart && !TryParseTimestamp(rawStart, out startSeconds, out cleanStart, out string startError))
            {
                ShowNoticePopup("Invalid Start Time", startError);
                return;
            }

            if (hasEnd && !TryParseTimestamp(rawEnd, out endSeconds, out cleanEnd, out string endError))
            {
                ShowNoticePopup("Invalid End Time", endError);
                return;
            }

            List<string> args = [];

            string safeUrl = rawUrl
                .Replace("\"", string.Empty)
                .Replace("\r", string.Empty)
                .Replace("\n", string.Empty);

            args.Add($"\"{safeUrl}\"");

            if (hasStart || hasEnd)
            {
                if (hasStart && hasEnd)
                {
                    if (endSeconds <= startSeconds)
                    {
                        ShowNoticePopup(
                            "Invalid Time Range",
                            $"End time ({cleanEnd}) must be greater than start time ({cleanStart}).");
                        return;
                    }

                    args.Add($"--download-sections \"*{cleanStart}-{cleanEnd}\"");
                }
                else if (!hasStart && hasEnd)
                {
                    if (endSeconds <= 0)
                    {
                        ShowNoticePopup(
                            "Invalid End Time",
                            "End time must be greater than 0:00.");
                        return;
                    }

                    args.Add($"--download-sections \"*0:00-{cleanEnd}\"");
                }
                else if (hasStart && !hasEnd)
                {
                    args.Add($"--download-sections \"*{cleanStart}-inf\"");
                }
            }

            bool audioOnly = AudioOnlyCheckBox.IsChecked;
            if (audioOnly)
            {
                switch (GetSelectedAudioFormat())
                {
                    case AudioDownloadFormat.M4aAac:
                        args.Add("-x");
                        args.Add("--audio-format m4a");
                        args.Add("--audio-quality 256K");
                        args.Add("--ppa \"ExtractAudio+ffmpeg_o:-profile:a aac_low -movflags +faststart\"");
                        args.Add("--ppa \"FixupM4a+ffmpeg_o:-movflags +faststart\"");
                        break;

                    case AudioDownloadFormat.Wav:
                        args.Add("-x --audio-format wav");
                        break;

                    case AudioDownloadFormat.Untouched:
                    default:
                        args.Add("-f bestaudio");
                        break;
                }
            }

            args.Add("--js-runtimes node");

            if (_useEdgeCookies)
            {
                args.Add("--cookies-from-browser edge");
            }

            string displayCommand = $"yt-dlp {string.Join(" ", args)}";

            CommandResult result = await RunCommandWithUiAsync(
                displayCommand: displayCommand,
                statusTitle: audioOnly ? "Downloading audio..." : "Downloading video...");

            if (result.WasCancelled)
                return;

            if (!result.Succeeded)
            {
                ShowCommandOutputPopup(
                    title: "Download Failed",
                    subtitle: "yt-dlp failed with an error. Full CMD history is shown below:",
                    historyText: result.FullHistory,
                    isError: true);
                return;
            }

            URLEntry.Text = string.Empty;
            StartTimeEntry.Text = string.Empty;
            EndTimeEntry.Text = string.Empty;

            OpenOrFocusDownloadsFolder();
            ShowNoticePopup("Download Finished", "Your download has completed successfully.");
        }
        catch (Exception ex)
        {
            ShowCommandOutputPopup(
                title: "Download Error",
                subtitle: "An unexpected error occurred while preparing or running the download:",
                historyText: ex.ToString(),
                isError: true);
        }
    }

    private static bool TryParseTimestamp(
        string input,
        out double totalSeconds,
        out string normalized,
        out string errorMessage)
    {
        totalSeconds = 0;
        normalized = string.Empty;
        errorMessage = string.Empty;

        string trimmed = input.Trim();
        string[] parts = trimmed.Split(':');

        if (parts.Length is < 1 or > 3)
        {
            errorMessage = "Enter timestamps as M:SS (e.g. 27:44) or H:MM:SS (e.g. 1:22:16).";
            return false;
        }

        foreach (string part in parts)
        {
            if (string.IsNullOrWhiteSpace(part) || part.Contains(' ') || part.Contains('-') || part.Contains('+'))
            {
                errorMessage = "Enter timestamps using digits and colons, e.g. 27:44 or 1:22:16.";
                return false;
            }
        }

        if (parts.Length == 1)
        {
            if (!double.TryParse(parts[0], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double sec) || sec < 0)
            {
                errorMessage = "Enter timestamps as M:SS (e.g. 27:44) or H:MM:SS (e.g. 1:22:16).";
                return false;
            }

            totalSeconds = sec;
            normalized = trimmed;
            return true;
        }

        if (parts.Length == 2)
        {
            if (!uint.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out uint minutes) ||
                !double.TryParse(parts[1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double seconds) ||
                seconds < 0 || seconds >= 60)
            {
                errorMessage = "Enter a valid M:SS timestamp where seconds are 00–59 (e.g. 27:44).";
                return false;
            }

            totalSeconds = (minutes * 60.0) + seconds;
            normalized = trimmed;
            return true;
        }

        // parts.Length == 3 (H:MM:SS)
        if (!uint.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out uint hours) ||
            !uint.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out uint hrsMinutes) ||
            hrsMinutes >= 60 ||
            !double.TryParse(parts[2], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double hrsSeconds) ||
            hrsSeconds < 0 || hrsSeconds >= 60)
        {
            errorMessage = "Enter a valid H:MM:SS timestamp where minutes and seconds are 00–59 (e.g. 1:22:16).";
            return false;
        }

        totalSeconds = (hours * 3600.0) + (hrsMinutes * 60.0) + hrsSeconds;
        normalized = trimmed;
        return true;
    }

    #endregion

    #region Error-Safe CMD Process Runner & Output Capture

    private void OnCancelClicked(object? sender, EventArgs e)
    {
        try
        {
            _activeCommandCts?.Cancel();
        }
        catch
        {
            // Ignore cancellation race
        }
    }

    private async Task<CommandResult> RunCommandWithUiAsync(string displayCommand, string statusTitle)
    {
        _isBusy = true;
        using var cts = new CancellationTokenSource();
        _activeCommandCts = cts;

        SetBusyUiState(isBusy: true, statusTitle: statusTitle, displayCommand: displayCommand);

        string downloadsDirectory = DownloadsDirectory;

        try
        {
            return await ExecuteCmdProcessAsync(
                downloadsDirectory: downloadsDirectory,
                displayCommand: displayCommand,
                onProgressLine: line =>
                {
                    MainThread.BeginInvokeOnMainThread(() =>
                    {
                        if (_isBusy && !string.IsNullOrWhiteSpace(line))
                        {
                            StatusOutputLabel.Text = line;
                        }
                    });
                },
                cancellationToken: cts.Token);
        }
        catch (Exception ex)
        {
            string fallbackHistory =
                $"{downloadsDirectory}> {displayCommand}{Environment.NewLine}{Environment.NewLine}" +
                $"Failed to execute command:{Environment.NewLine}{ex}";

            return new CommandResult(
                Succeeded: false,
                WasCancelled: false,
                ExitCode: -1,
                FullHistory: fallbackHistory);
        }
        finally
        {
            _activeCommandCts = null;
            _isBusy = false;
            SetBusyUiState(isBusy: false, statusTitle: string.Empty, displayCommand: string.Empty);
        }
    }

    private void SetBusyUiState(bool isBusy, string statusTitle, string displayCommand)
    {
        DownloadBtn.IsEnabled = !isBusy;
        UpdateBtn.IsEnabled = !isBusy;
        SettingsBtn.IsEnabled = !isBusy;
        EdgeCookiesBtn.IsEnabled = !isBusy;
        URLEntry.IsEnabled = !isBusy;
        StartTimeEntry.IsEnabled = !isBusy;
        EndTimeEntry.IsEnabled = !isBusy;
        AudioOnlyCheckBox.IsEnabled = !isBusy;
        UpdateAudioFormatOptionsState();

        StatusBorder.IsVisible = isBusy;
        if (isBusy)
        {
            StatusTitleLabel.Text = statusTitle;
            StatusCommandLabel.Text = $"> {displayCommand}";
            StatusOutputLabel.Text = "Starting CMD.exe...";
        }
    }

    private static async Task<CommandResult> ExecuteCmdProcessAsync(
        string downloadsDirectory,
        string displayCommand,
        Action<string> onProgressLine,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(downloadsDirectory);

        var terminalBuffer = new TerminalHistoryBuffer();
        string promptHeader = $"{downloadsDirectory}> {displayCommand}";

        var psi = new ProcessStartInfo
        {
            FileName = "CMD.exe",
            Arguments = $"/C {displayCommand}",
            WorkingDirectory = downloadsDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONUTF8"] = "1";

        using var process = new Process { StartInfo = psi };

        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            string startErrorHistory =
                $"{promptHeader}{Environment.NewLine}" +
                $"ERROR: Failed to start CMD.exe:{Environment.NewLine}{ex}";

            return new CommandResult(
                Succeeded: false,
                WasCancelled: false,
                ExitCode: -1,
                FullHistory: startErrorHistory);
        }

        long lastUiTick = 0;
        void ReportThrottled(string latestLine)
        {
            long now = Environment.TickCount64;
            if (now - Interlocked.Read(ref lastUiTick) >= 75)
            {
                Interlocked.Exchange(ref lastUiTick, now);
                onProgressLine(latestLine);
            }
        }

        Task stdoutTask = PumpStreamAsync(process.StandardOutput, isError: false, terminalBuffer, ReportThrottled);
        Task stderrTask = PumpStreamAsync(process.StandardError, isError: true, terminalBuffer, ReportThrottled);

        bool wasCancelled = false;
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            wasCancelled = true;
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Ignore if process already exited while cancelling
            }
        }

        try
        {
            await Task.WhenAll(stdoutTask, stderrTask);
        }
        catch
        {
            // Ignore stream teardown errors on process termination
        }

        int exitCode = -1;
        try
        {
            if (process.HasExited)
            {
                exitCode = process.ExitCode;
            }
        }
        catch
        {
            // Ignore if exit code is unavailable
        }

        string capturedOutput = terminalBuffer.BuildFinalText();
        var fullHistoryBuilder = new StringBuilder();
        fullHistoryBuilder.AppendLine(promptHeader);

        if (!string.IsNullOrWhiteSpace(capturedOutput))
        {
            fullHistoryBuilder.AppendLine(capturedOutput);
        }
        else
        {
            fullHistoryBuilder.AppendLine("(No console output was produced.)");
        }

        fullHistoryBuilder.AppendLine();
        fullHistoryBuilder.Append($"Process exited with code {exitCode}.");

        return new CommandResult(
            Succeeded: !wasCancelled && exitCode == 0,
            WasCancelled: wasCancelled,
            ExitCode: exitCode,
            FullHistory: fullHistoryBuilder.ToString());
    }

    private static async Task PumpStreamAsync(
        StreamReader reader,
        bool isError,
        TerminalHistoryBuffer buffer,
        Action<string> onLatestLine)
    {
        char[] chunk = new char[512];
        while (true)
        {
            int readCount = await reader.ReadAsync(chunk, 0, chunk.Length).ConfigureAwait(false);
            if (readCount <= 0)
                break;

            string? latestLine = buffer.AppendChunk(chunk.AsSpan(0, readCount), isError);
            if (!string.IsNullOrWhiteSpace(latestLine))
            {
                onLatestLine(latestLine);
            }
        }
    }

    private sealed record CommandResult(
        bool Succeeded,
        bool WasCancelled,
        int ExitCode,
        string FullHistory);

    /// <summary>
    /// Thread-safe console buffer that preserves chronological stdout/stderr lines while collapsing
    /// carriage-return (<c>\r</c>) progress updates just like a real CMD terminal window.
    /// </summary>
    private sealed class TerminalHistoryBuffer
    {
        private readonly object _sync = new();
        private readonly List<string> _completedLines = [];
        private readonly StringBuilder _currentLine = new();
        private bool _pendingCarriageReturn;
        private bool _currentStreamIsError;

        public string? AppendChunk(ReadOnlySpan<char> chars, bool isError)
        {
            lock (_sync)
            {
                string? latestNonEmpty = null;

                // Ensure stderr and stdout never overwrite an unfinished line from the other stream
                if (_currentLine.Length > 0 && _currentStreamIsError != isError)
                {
                    string flushed = _currentLine.ToString();
                    _completedLines.Add(flushed);
                    if (!string.IsNullOrWhiteSpace(flushed))
                        latestNonEmpty = flushed;

                    _currentLine.Clear();
                    _pendingCarriageReturn = false;
                }

                _currentStreamIsError = isError;

                for (int i = 0; i < chars.Length; i++)
                {
                    char c = chars[i];
                    if (c == '\r')
                    {
                        if (i + 1 < chars.Length && chars[i + 1] == '\n')
                        {
                            i++;
                            string line = _currentLine.ToString();
                            _completedLines.Add(line);
                            if (!string.IsNullOrWhiteSpace(line))
                                latestNonEmpty = line;

                            _currentLine.Clear();
                            _pendingCarriageReturn = false;
                        }
                        else
                        {
                            string progressSnapshot = _currentLine.ToString();
                            if (!string.IsNullOrWhiteSpace(progressSnapshot))
                                latestNonEmpty = progressSnapshot;

                            _pendingCarriageReturn = true;
                        }
                    }
                    else if (c == '\n')
                    {
                        string line = _currentLine.ToString();
                        _completedLines.Add(line);
                        if (!string.IsNullOrWhiteSpace(line))
                            latestNonEmpty = line;

                        _currentLine.Clear();
                        _pendingCarriageReturn = false;
                    }
                    else
                    {
                        if (_pendingCarriageReturn)
                        {
                            _currentLine.Clear();
                            _pendingCarriageReturn = false;
                        }

                        _currentLine.Append(c);
                    }
                }

                if (_currentLine.Length > 0)
                {
                    string active = _currentLine.ToString();
                    if (!string.IsNullOrWhiteSpace(active))
                        latestNonEmpty = active;
                }

                return latestNonEmpty;
            }
        }

        public string BuildFinalText()
        {
            lock (_sync)
            {
                if (_currentLine.Length > 0)
                {
                    _completedLines.Add(_currentLine.ToString());
                    _currentLine.Clear();
                    _pendingCarriageReturn = false;
                }

                return string.Join(Environment.NewLine, _completedLines);
            }
        }
    }

    #endregion

    #region Popups (Notice & Full CMD History with Copy)

    private void ShowNoticePopup(string title, string message)
    {
        NoticeTitleLabel.Text = title;
        NoticeMessageLabel.Text = message;
        NoticePopupOverlay.IsVisible = true;
    }

    private void OnCloseNoticePopupClicked(object? sender, EventArgs e)
    {
        NoticePopupOverlay.IsVisible = false;
        if (!IsAnyPopupOpen)
        {
            FocusUrlEntrySafe();
        }
    }

    private void ShowCommandOutputPopup(string title, string subtitle, string historyText, bool isError)
    {
        OutputPopupTitleLabel.Text = title;
        OutputPopupTitleLabel.TextColor = isError
            ? Color.FromArgb("#FF4444")
            : (Application.Current?.RequestedTheme == AppTheme.Dark ? Colors.White : Colors.Black);

        OutputPopupSubtitleLabel.Text = subtitle;
        OutputHistoryEditor.Text = historyText;
        CopyStatusLabel.Text = string.Empty;
        CopyOutputBtn.Text = "Copy";
        OutputPopupOverlay.IsVisible = true;
    }

    private async void OnCopyOutputClicked(object? sender, EventArgs e)
    {
        try
        {
            string textToCopy = OutputHistoryEditor.Text ?? string.Empty;
            await Clipboard.Default.SetTextAsync(textToCopy);

            CopyOutputBtn.Text = "Copied!";
            CopyStatusLabel.Text = "Copied CMD history to clipboard.";

            await Task.Delay(2000);
            if (OutputPopupOverlay.IsVisible)
            {
                CopyOutputBtn.Text = "Copy";
            }
        }
        catch (Exception ex)
        {
            CopyStatusLabel.Text = $"Could not copy: {ex.Message}";
        }
    }

    private void OnCloseOutputPopupClicked(object? sender, EventArgs e)
    {
        OutputPopupOverlay.IsVisible = false;
        CopyStatusLabel.Text = string.Empty;
        CopyOutputBtn.Text = "Copy";

        if (!IsAnyPopupOpen)
        {
            FocusUrlEntrySafe();
        }
    }

    #endregion

    #region Open or Focus Downloads Folder

    private void OnOpenDownloadsClicked(object? sender, EventArgs e)
    {
        OpenOrFocusDownloadsFolder();
    }

    private void OpenOrFocusDownloadsFolder()
    {
        try
        {
            string downloadsDirectory = DownloadsDirectory;

            // Ensure the directory exists
            Directory.CreateDirectory(downloadsDirectory);

            // Normalize both paths for comparison
            string normalizedDownloadsPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(downloadsDirectory));

            try
            {
                // Check for an already open File Explorer window via late-bound ShellWindows COM
                Type? shellWindowsType = Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"));
                if (shellWindowsType is not null &&
                    Activator.CreateInstance(shellWindowsType) is System.Collections.IEnumerable shellWindows)
                {
                    try
                    {
                        foreach (object? item in shellWindows)
                        {
                            if (item is null)
                                continue;

                            try
                            {
                                dynamic window = item;
                                string? locationUrl = window.LocationURL as string;
                                if (string.IsNullOrWhiteSpace(locationUrl))
                                    continue;

                                if (!Uri.TryCreate(locationUrl, UriKind.Absolute, out Uri? uri) || !uri.IsFile)
                                    continue;

                                string normalizedCurrentPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(uri.LocalPath));

                                if (string.Equals(normalizedCurrentPath, normalizedDownloadsPath, StringComparison.OrdinalIgnoreCase))
                                {
                                    IntPtr windowHandle = new(Convert.ToInt64(window.HWND));

                                    if (IsIconic(windowHandle))
                                    {
                                        ShowWindow(windowHandle, SW_RESTORE);
                                    }
                                    SetForegroundWindow(windowHandle);

                                    return;
                                }
                            }
                            catch
                            {
                                // Ignore Explorer windows that do not expose a valid file path or closed mid-iteration
                            }
                            finally
                            {
                                if (Marshal.IsComObject(item))
                                {
                                    Marshal.ReleaseComObject(item);
                                }
                            }
                        }
                    }
                    finally
                    {
                        if (Marshal.IsComObject(shellWindows))
                        {
                            Marshal.ReleaseComObject(shellWindows);
                        }
                    }
                }
            }
            catch
            {
                // Fall back to launching a new Explorer window if ShellWindows COM query fails
            }

            // If no window was found, open a new one
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{normalizedDownloadsPath}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ShowCommandOutputPopup(
                title: "Failed to Open Downloads Folder",
                subtitle: "Could not open or focus the Downloads folder in File Explorer:",
                historyText: ex.ToString(),
                isError: true);
        }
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

    #endregion
}