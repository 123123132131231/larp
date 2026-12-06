using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;

namespace VelocityFG.Studio;

public partial class MainWindow : Window
{
    private static readonly string SettingsDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VelocityFG");
    private static readonly string SettingsFile = Path.Combine(SettingsDirectory, "settings.json");

    private StudioSettings _settings = new();
    private Process? _launcherProcess;
    private HardwareReport _hardware = new();

    public MainWindow() => InitializeComponent();

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _settings = LoadSettings();
        RuntimePathBox.Text = _settings.LarpRoot;
        StreamlinePathBox.Text = _settings.StreamlineDirectory;
        ProfileNameBox.Text = _settings.ProfileName;
        BackendCombo.SelectedIndex = _settings.StreamlineBackend ? 1 : 0;
        HudlessCheckBox.IsChecked = _settings.Hudless;
        PaceMadeCheckBox.IsChecked = _settings.PaceMade;

        _hardware = HardwareProbe.Read();
        GpuListValue.Text = _hardware.Adapters.Count == 0
            ? "No display adapters detected."
            : string.Join(Environment.NewLine, _hardware.Adapters.Select(name => "• " + name));
        SystemSummaryValue.Text =
            $"{Environment.OSVersion.VersionString} · {Environment.ProcessorCount} logical processor(s)";

        if (_hardware.HasKnownUnsupportedAdapter)
        {
            HardwareStatusValue.Text = "KNOWN UNSUPPORTED GPU FAMILY DETECTED";
            HardwareDetailValue.Text = _hardware.UnsupportedDetails;
        }
        else
        {
            HardwareStatusValue.Text = "HARDWARE STATUS: NOT YET CERTIFIED";
            HardwareDetailValue.Text = _hardware.Adapters.Count == 0
                ? "Studio could not identify a GPU adapter. Compatibility remains unknown."
                : "No known unsupported family was matched by name. This is not a full D3D12 feature-tier test; treat this system as unverified.";
        }

        RefreshRuntimeStatus();
        RefreshDiagnostics();
        AppendOutput("VelocityFG 3.0.0 Studio Edition foundation preview.");
        AppendOutput("Studio is a companion manager. It does not inject into or replace LARP.");
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        SaveSettings();
        // Closing Studio intentionally leaves a running game alone.
    }

    private void BrowseRuntime_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Select the FULL LARP runtime folder" };
        if (Directory.Exists(RuntimePathBox.Text))
            dialog.InitialDirectory = RuntimePathBox.Text;

        if (dialog.ShowDialog(this) == true)
        {
            RuntimePathBox.Text = dialog.FolderName;
            _settings.LarpRoot = dialog.FolderName;
            SaveSettings();
            RefreshRuntimeStatus();
            RefreshDiagnostics();
        }
    }

    private void BrowseStreamline_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Select the folder containing Streamline runtime DLLs" };
        if (Directory.Exists(StreamlinePathBox.Text))
            dialog.InitialDirectory = StreamlinePathBox.Text;

        if (dialog.ShowDialog(this) == true)
        {
            StreamlinePathBox.Text = dialog.FolderName;
            _settings.StreamlineDirectory = dialog.FolderName;
            SaveSettings();
            ValidateStreamline();
        }
    }

    private void LaunchSeriesS_Click(object sender, RoutedEventArgs e) => LaunchLarp("series-s.cmd");
    private void LaunchSeriesX_Click(object sender, RoutedEventArgs e) => LaunchLarp("series-x.cmd");

    private void LaunchLarp(string scriptName)
    {
        SaveSettings();

        if (_launcherProcess is { HasExited: false })
        {
            MessageBox.Show(this, "A LARP launch process is already running. Stop it before starting another session.",
                "VelocityFG", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var root = RuntimeRoot;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            MessageBox.Show(this, "Choose the folder containing the LARP runtime first.",
                "LARP folder required", MessageBoxButton.OK, MessageBoxImage.Warning);
            MainTabs.SelectedIndex = 0;
            return;
        }

        var larpExe = Path.Combine(root, "bin", "larp.exe");
        var script = Path.Combine(root, scriptName);
        if (!File.Exists(larpExe) || !File.Exists(script))
        {
            MessageBox.Show(this,
                "This is not a complete LARP runtime folder.\n\nExpected:\n" +
                larpExe + "\n" + script +
                "\n\nUse the FULL runtime package, not just larp.exe.",
                "Incomplete LARP folder", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var gameDirectory = ReadGameDirectory(root);
        var gameExe = gameDirectory is null ? null : Path.Combine(gameDirectory, "game_scarlett_master.exe");
        if (gameExe is null || !File.Exists(gameExe))
        {
            MessageBox.Show(this,
                "LARP's game folder is not configured or the expected executable was not found.\n\n" +
                "Run configure.cmd from the LARP folder and select your own valid game directory.",
                "Game folder not configured", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_hardware.HasKnownUnsupportedAdapter)
        {
            var answer = MessageBox.Show(this,
                _hardware.UnsupportedDetails +
                "\n\nLARP's own documentation marks this GPU family unsupported. Studio cannot add missing GPU features. " +
                "The runtime may fail to start. Continue with a manual test anyway?",
                "Unsupported GPU warning", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes)
                return;
        }

        var useStreamline = BackendCombo.SelectedIndex == 1;
        var streamlineDirectory = StreamlinePathBox.Text.Trim();
        if (useStreamline && !IsStreamlineDirectoryValid(streamlineDirectory))
        {
            MessageBox.Show(this,
                "The selected Streamline folder is incomplete. Check for sl.interposer.dll, sl.dlss_g.dll, " +
                "sl.reflex.dll, sl.pcl.dll, sl.common.dll and nvngx_dlssg.dll.",
                "Streamline files missing", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var start = new ProcessStartInfo
            {
                FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
                WorkingDirectory = root,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            start.ArgumentList.Add("/d");
            start.ArgumentList.Add("/c");
            start.ArgumentList.Add(scriptName);

            // These are documented LARP variables; the selected LARP script still
            // owns the full runtime environment and working-directory setup.
            start.Environment["LARP_FG_BACKEND"] = useStreamline ? "streamline" : "ngx";
            start.Environment["LARP_FG_HUDLESS"] = HudlessCheckBox.IsChecked == true ? "1" : "0";
            start.Environment["LARP_FG_PACE_MADE"] = PaceMadeCheckBox.IsChecked == true ? "1" : "0";
            if (useStreamline)
                start.Environment["LARP_STREAMLINE_DIR"] = streamlineDirectory;
            else
                start.Environment.Remove("LARP_STREAMLINE_DIR");

            var process = new Process { StartInfo = start, EnableRaisingEvents = true };
            process.OutputDataReceived += (_, args) =>
            {
                if (args.Data is not null)
                    Dispatcher.InvokeAsync(() => AppendOutput(args.Data));
            };
            process.ErrorDataReceived += (_, args) =>
            {
                if (args.Data is not null)
                    Dispatcher.InvokeAsync(() => AppendOutput("[stderr] " + args.Data));
            };
            process.Exited += (_, _) => Dispatcher.InvokeAsync(() =>
            {
                if (ReferenceEquals(_launcherProcess, process))
                    _launcherProcess = null;
                RunStatusValue.Text = $"Launcher exited (code {SafeExitCode(process)})";
                AppendOutput($"Launcher process ended with exit code {SafeExitCode(process)}.");
            });

            if (!process.Start())
                throw new InvalidOperationException("Windows did not start the LARP launcher process.");

            _launcherProcess = process;
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            RunStatusValue.Text = $"Starting {scriptName}…";
            AppendOutput($"Starting {scriptName} from {root}");
            AppendOutput($"Frame-generation backend: {(useStreamline ? "Streamline" : "LARP native NGX")}");
        }
        catch (Exception ex)
        {
            RunStatusValue.Text = "Launch failed";
            AppendOutput("Launch error: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Could not start LARP",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (_launcherProcess is not { HasExited: false } process)
        {
            RunStatusValue.Text = "No launched process is running";
            return;
        }

        var answer = MessageBox.Show(this,
            "Stop the LARP launcher and the child processes it started?",
            "Stop LARP", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes)
            return;

        try
        {
            process.Kill(entireProcessTree: true);
            RunStatusValue.Text = "Stop requested";
            AppendOutput("Stop requested for the LARP launch process tree.");
        }
        catch (Exception ex)
        {
            AppendOutput("Stop failed: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Could not stop LARP",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SaveProfile_Click(object sender, RoutedEventArgs e)
    {
        _settings.ProfileName = string.IsNullOrWhiteSpace(ProfileNameBox.Text)
            ? "Default" : ProfileNameBox.Text.Trim();
        SaveSettings();
        ProfileStatusValue.Text = $"Saved “{_settings.ProfileName}” to {SettingsFile}";
    }

    private void RefreshDiagnostics_Click(object sender, RoutedEventArgs e) => RefreshDiagnostics();

    private void RefreshDiagnostics()
    {
        var root = RuntimeRoot;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            DiagnosticsText.Text = "Choose a LARP runtime folder to inspect its diagnostics.";
            return;
        }

        var builder = new StringBuilder();
        builder.AppendLine("VELOCITYFG / LARP DIAGNOSTICS");
        builder.AppendLine($"Runtime: {root}");
        builder.AppendLine($"Runtime executable: {File.Exists(Path.Combine(root, "bin", "larp.exe"))}");
        builder.AppendLine($"Series S launcher: {File.Exists(Path.Combine(root, "series-s.cmd"))}");
        builder.AppendLine($"Series X launcher: {File.Exists(Path.Combine(root, "series-x.cmd"))}");
        builder.AppendLine($"Game folder: {ReadGameDirectory(root) ?? "(not configured)"}");
        builder.AppendLine($"Known unsupported GPU family: {_hardware.HasKnownUnsupportedAdapter}");
        builder.AppendLine();
        AppendTail(builder, Path.Combine(root, "logs", "play.log"), "logs\\play.log", 140);
        AppendTail(builder, Path.Combine(root, "data", "7952987A", "crashes.log"),
            "data\\7952987A\\crashes.log", 100);
        DiagnosticsText.Text = builder.ToString();
    }

    private static void AppendTail(StringBuilder builder, string path, string label, int lines)
    {
        builder.AppendLine($"---- {label} (last {lines} lines) ----");
        if (!File.Exists(path))
        {
            builder.AppendLine("(Not found.)");
            builder.AppendLine();
            return;
        }

        try
        {
            foreach (var line in File.ReadLines(path).TakeLast(lines))
                builder.AppendLine(line);
        }
        catch (Exception ex)
        {
            builder.AppendLine("Could not read file: " + ex.Message);
        }
        builder.AppendLine();
    }

    private void ZipLogs_Click(object sender, RoutedEventArgs e)
    {
        var root = RuntimeRoot;
        var exe = Path.Combine(root, "bin", "larp.exe");
        if (!File.Exists(exe))
        {
            MessageBox.Show(this, "Select a complete LARP runtime folder first.",
                "LARP not found", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var start = new ProcessStartInfo
            {
                FileName = exe,
                WorkingDirectory = root,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            start.ArgumentList.Add("zip-logs");
            var process = Process.Start(start) ??
                throw new InvalidOperationException("The LARP log packager did not start.");
            AppendOutput("Started LARP's built-in sanitised log packager.");
            _ = process.WaitForExitAsync().ContinueWith(_ => Dispatcher.InvokeAsync(() =>
            {
                AppendOutput($"Log packager exited with code {SafeExitCode(process)}.");
                RefreshDiagnostics();
            }));
        }
        catch (Exception ex)
        {
            AppendOutput("Log packaging failed: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Could not package logs",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenLogs_Click(object sender, RoutedEventArgs e)
    {
        var logs = Path.Combine(RuntimeRoot, "logs");
        if (!Directory.Exists(logs))
        {
            MessageBox.Show(this, "No LARP logs folder exists yet.", "Logs not found",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", logs) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Could not open logs",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RefreshRuntimeStatus()
    {
        var root = RuntimeRoot;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            RuntimeStatusValue.Text = "Choose your FULL LARP runtime folder.";
            GamePathValue.Text = "Not configured";
            DlssStatusValue.Text = FsrStatusValue.Text = DittoStatusValue.Text = "Runtime folder not selected.";
            return;
        }

        var hasExe = File.Exists(Path.Combine(root, "bin", "larp.exe"));
        var hasSeriesS = File.Exists(Path.Combine(root, "series-s.cmd"));
        var hasSeriesX = File.Exists(Path.Combine(root, "series-x.cmd"));
        var configuredGame = ReadGameDirectory(root);
        var gameExeExists = configuredGame is not null &&
            File.Exists(Path.Combine(configuredGame, "game_scarlett_master.exe"));

        RuntimeStatusValue.Text = hasExe && hasSeriesS && hasSeriesX
            ? "Full runtime structure detected."
            : "Runtime package incomplete: check bin\\larp.exe and both launcher scripts.";
        GamePathValue.Text = configuredGame is null
            ? "Not configured — run configure.cmd."
            : gameExeExists ? configuredGame : configuredGame + " (expected executable not found)";
        DlssStatusValue.Text = FolderStatus(Path.Combine(root, "bin", "dlss"));
        FsrStatusValue.Text = FolderStatus(Path.Combine(root, "bin", "fsr"));
        DittoStatusValue.Text = FolderStatus(Path.Combine(root, "bin", "dittosr"));
        ValidateStreamline();
    }

    private void ValidateStreamline()
    {
        var path = StreamlinePathBox.Text.Trim();
        StreamlineValidationValue.Text = IsStreamlineDirectoryValid(path)
            ? "Required Streamline filenames found. LARP still performs its own Authenticode and runtime checks."
            : "Streamline is optional. Default backend is LARP's native NGX path; selected folder is incomplete.";
    }

    private static bool IsStreamlineDirectoryValid(string path)
    {
        if (!Directory.Exists(path))
            return false;
        string[] required =
        [
            "sl.interposer.dll", "sl.dlss_g.dll", "sl.reflex.dll",
            "sl.pcl.dll", "sl.common.dll", "nvngx_dlssg.dll"
        ];
        return required.All(name => File.Exists(Path.Combine(path, name)));
    }

    private static string FolderStatus(string path) => Directory.Exists(path)
        ? $"Found: {path}" : $"Not found: {path}";

    private static string? ReadGameDirectory(string root)
    {
        var file = Path.Combine(root, "game-dir.txt");
        if (!File.Exists(file))
            return null;
        try
        {
            var value = File.ReadAllText(file).Trim().Trim('"');
            return value.Length == 0 ? null : value;
        }
        catch
        {
            return null;
        }
    }

    private string RuntimeRoot => RuntimePathBox.Text.Trim();

    private void SaveSettings()
    {
        _settings.LarpRoot = RuntimePathBox.Text.Trim();
        _settings.StreamlineDirectory = StreamlinePathBox.Text.Trim();
        _settings.StreamlineBackend = BackendCombo.SelectedIndex == 1;
        _settings.Hudless = HudlessCheckBox.IsChecked == true;
        _settings.PaceMade = PaceMadeCheckBox.IsChecked == true;
        if (!string.IsNullOrWhiteSpace(ProfileNameBox.Text))
            _settings.ProfileName = ProfileNameBox.Text.Trim();

        try
        {
            Directory.CreateDirectory(SettingsDirectory);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(_settings,
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            AppendOutput("Could not save Studio settings: " + ex.Message);
        }
    }

    private static StudioSettings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsFile))
                return JsonSerializer.Deserialize<StudioSettings>(File.ReadAllText(SettingsFile))
                    ?? new StudioSettings();
        }
        catch
        {
            // A damaged preferences file must not prevent Studio from opening.
        }
        return new StudioSettings();
    }

    private void AppendOutput(string line)
    {
        ActivityLogText.AppendText($"[{DateTime.Now:HH:mm:ss}] {line}{Environment.NewLine}");
        if (ActivityLogText.Text.Length > 14_000)
            ActivityLogText.Text = ActivityLogText.Text[^10_000..];
        ActivityLogText.ScrollToEnd();
    }

    private static int SafeExitCode(Process process)
    {
        try { return process.ExitCode; }
        catch { return -1; }
    }

    private sealed class StudioSettings
    {
        public string LarpRoot { get; set; } = "";
        public string StreamlineDirectory { get; set; } = "";
        public string ProfileName { get; set; } = "Default";
        public bool StreamlineBackend { get; set; }
        public bool Hudless { get; set; } = true;
        public bool PaceMade { get; set; } = true;
    }

    private sealed class HardwareReport
    {
        public List<string> Adapters { get; init; } = [];
        public bool HasKnownUnsupportedAdapter { get; init; }
        public string UnsupportedDetails { get; init; } = "";
    }

    private static class HardwareProbe
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DisplayDevice
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string? DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string? DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string? DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string? DeviceKey;
        }

        [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", ExactSpelling = true,
            CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumDisplayDevices(
            string? device, uint deviceNumber, ref DisplayDevice displayDevice, uint flags);

        public static HardwareReport Read()
        {
            var names = new List<string>();
            try
            {
                for (uint i = 0; i < 16; i++)
                {
                    var device = new DisplayDevice { cb = Marshal.SizeOf<DisplayDevice>() };
                    if (!EnumDisplayDevices(null, i, ref device, 0))
                        break;
                    var name = device.DeviceString?.Trim();
                    if (!string.IsNullOrWhiteSpace(name) &&
                        !names.Contains(name, StringComparer.OrdinalIgnoreCase))
                        names.Add(name);
                }
            }
            catch
            {
                // Adapter enumeration failure degrades to unverified hardware.
            }

            var unsupported = names.Where(IsKnownUnsupportedFamily).ToList();
            var detail = unsupported.Count == 0
                ? ""
                : "Detected: " + string.Join("; ", unsupported) +
                  ". LARP's documentation marks GTX 10-series and GTX 16-series GPUs unsupported for the current runtime's DXR / mesh-shader requirements. Upscaling and frame generation cannot supply those missing game-rendering features.";
            return new HardwareReport
            {
                Adapters = names,
                HasKnownUnsupportedAdapter = unsupported.Count > 0,
                UnsupportedDetails = detail
            };
        }

        private static bool IsKnownUnsupportedFamily(string name)
        {
            var upper = name.ToUpperInvariant();
            return upper.Contains("GTX 10") || upper.Contains("GTX 16") ||
                   upper.Contains("GTX 1650") || upper.Contains("GTX 1660");
        }
    }
}
