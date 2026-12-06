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

    public MainWindow()
    {
        InitializeComponent();
    }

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
            ? "No display adapter names could be read."
            : string.Join(Environment.NewLine, _hardware.Adapters.Select(x => "• " + x));
        SystemSummaryValue.Text =
            $"{Environment.OSVersion.VersionString} · {Environment.ProcessorCount} logical processor(s) · " +
            $"approximately {Math.Round(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1024d / 1024d / 1024d, 1)} GB available physical memory";

        if (_hardware.HasKnownUnsupportedAdapter)
        {
            HardwareStatusValue.Text = "KNOWN UNSUPPORTED GPU FAMILY DETECTED";
            HardwareDetailValue.Text = _hardware.UnsupportedDetails;
        }
        else
        {
            HardwareStatusValue.Text = "HARDWARE STATUS: NOT YET CERTIFIED";
            HardwareDetailValue.Text = _hardware.Adapters.Count == 0
                ? "Studio could not identify a GPU adapter. A successful detection is not proof of LARP compatibility."
                : "No known unsupported family was matched by name, but Studio does not yet query the complete D3D12 ray-tracing and mesh-shader feature tiers. Treat the system as unverified.";
        }

        RefreshRuntimeStatus();
        RefreshDiagnostics();
        AppendOutput("VelocityFG 3.0.0 Studio Edition foundation preview.");
        AppendOutput("Studio is a companion manager; it does not inject into or replace LARP.");
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        SaveSettings();
        // Deliberately do not terminate a game the user already launched when Studio closes.
    }

    private void BrowseRuntime_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select the LARP runtime folder",
            Multiselect = false
        };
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
        var dialog = new OpenFolderDialog
        {
            Title = "Select the folder containing sl.interposer.dll",
            Multiselect = false
        };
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

        var script = Path.Combine(root, scriptName);
        var larpExe = Path.Combine(root, "bin", "larp.exe");
        if (!File.Exists(script) || !File.Exists(larpExe))
        {
            MessageBox.Show(this,
                "This does not look like a complete LARP runtime folder.\n\nExpected both:\n" +
                Path.Combine(root, "series-s.cmd") + "\n" + larpExe +
                "\n\nUse the FULL runtime package, not just larp.exe.",
                "Incomplete LARP folder", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var gameDirectory = ReadGameDirectory(root);
        var gameExe = string.IsNullOrWhiteSpace(gameDirectory)
            ? null
            : Path.Combine(gameDirectory, "game_scarlett_master.exe");
        if (gameExe is null || !File.Exists(gameExe))
        {
            MessageBox.Show(this,
                "LARP's game folder is not configured or the expected executable was not found.\n\n" +
                "Run configure.cmd from the LARP folder and select your own valid game directory, then try again.",
                "Game folder not configured", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_hardware.HasKnownUnsupportedAdapter)
        {
            var answer = MessageBox.Show(this,
                _hardware.UnsupportedDetails +
                "\n\nLARP's own documentation marks this GPU family unsupported. Studio cannot add missing GPU features. " +
                "The game may fail to start or crash. Continue with a manual compatibility test anyway?",
                "Unsupported GPU warning", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes)
                return;
        }

        var streamline = BackendCombo.SelectedIndex == 1;
        var streamlineDirectory = StreamlinePathBox.Text.Trim();
        if (streamline)
        {
            if (!Directory.Exists(streamlineDirectory) ||
                !File.Exists(Path.Combine(streamlineDirectory, "sl.interposer.dll")))
            {
                MessageBox.Show(this,
                    "Streamline was selected, but sl.interposer.dll was not found in the chosen directory. " +
                    "Select a valid Streamline runtime folder or switch back to the LARP native NGX path.",
                    "Streamline files missing", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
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

            // Only set documented LARP variables. The runtime validates optional
            // graphics components itself, including Streamline's Authenticode signature.
            start.Environment["LARP_FG_BACKEND"] = streamline ? "streamline" : "ngx";
            start.Environment["LARP_FG_HUDLESS"] = HudlessCheckBox.IsChecked == true ? "1" : "0";
            start.Environment["LARP_FG_PACE_MADE"] = PaceMadeCheckBox.IsChecked == true ? "1" : "0";
            if (streamline)
                start.Environment["LARP_STREAMLINE_DIR"] = streamlineDirectory;
            else
                start.Environment.Remove("LARP_STREAMLINE_DIR");

            var process = new Process { StartInfo = start, EnableRaisingEvents = true };
            process.OutputDataReceived += (_, args) =>
            {
                if (args.Data is not null)
                    Dispatcher.BeginInvoke(() => AppendOutput(args.Data));
            };
            process.ErrorDataReceived += (_, args) =>
            {
                if (args.Data is not null)
                    Dispatcher.BeginInvoke(() => AppendOutput("[stderr] " + args.Data));
            };
            process.Exited += (_, _) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (ReferenceEquals(_launcherProcess, process))
                        _launcherProcess = null;
                    RunStatusValue.Text = $"Launcher exited (code {SafeExitCode(process)})";
                    AppendOutput($"Launcher process ended with exit code {SafeExitCode(process)}.");
                });
            };

            if (!process.Start())
                throw new InvalidOperationException("Windows did not start the LARP launcher process.");

            _launcherProcess = process;
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            RunStatusValue.Text = $"Starting {scriptName}…";
            AppendOutput($"Starting {scriptName} from {root}");
            AppendOutput($"Frame-generation backend: {(streamline ? "Streamline" : "LARP NGX")}");
        }
        catch (Exception ex)
        {
            RunStatusValue.Text = "Launch failed";
            AppendOutput("Launch error: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Could not start LARP", MessageBoxButton.OK, MessageBoxImage.Error);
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
            MessageBox.Show(this, ex.Message, "Could not stop LARP", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SaveProfile_Click(object sender, RoutedEventArgs e)
    {
        _settings.ProfileName = string.IsNullOrWhiteSpace(ProfileNameBox.Text)
            ? "Default"
            : ProfileNameBox.Text.Trim();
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

        var playLog = Path.Combine(root, "logs", "play.log");
        builder.AppendLine("---- logs\\play.log (last 140 lines) ----");
        if (File.Exists(playLog))
        {
            try
            {
                foreach (var line in File.ReadLines(playLog).TakeLast(140))
                    builder.AppendLine(line);
            }
            catch (Exception ex)
            {
                builder.AppendLine("Could not read play.log: " + ex.Message);
            }
        }
        else
        {
            builder.AppendLine("(No play.log found yet.)");
        }

        builder.AppendLine();
        builder.AppendLine("---- data\\7952987A\\crashes.log ----");
        var crashLog = Path.Combine(root, "data", "7952987A", "crashes.log");
        if (File.Exists(crashLog))
        {
            try
            {
                foreach (var line in File.ReadLines(crashLog).TakeLast(100))
                    builder.AppendLine(line);
            }
            catch (Exception ex)
            {
                builder.AppendLine("Could not read crashes.log: " + ex.Message);
            }
        }
        else
        {
            builder.AppendLine("(No crashes.log found at the documented path.)");
        }

        DiagnosticsText.Text = builder.ToString();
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
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            start.ArgumentList.Add("zip-logs");
            var process = Process.Start(start);
            if (process is null)
                throw new InvalidOperationException("The LARP log packager did not start.");
            AppendOutput("Started LARP's built-in sanitised log packager.");
            _ = process.WaitForExitAsync().ContinueWith(_ =>
                Dispatcher.BeginInvoke(() =>
                {
                    AppendOutput($"Log packager exited with code {SafeExitCode(process)}.");
                    RefreshDiagnostics();
                }));
        }
        catch (Exception ex)
        {
            AppendOutput("Log packaging failed: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Could not package logs", MessageBoxButton.OK, MessageBoxImage.Error);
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
            MessageBox.Show(this, ex.Message, "Could not open logs", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RefreshRuntimeStatus()
    {
        var root = RuntimeRoot;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            RuntimeStatusValue.Text = "Choose your FULL LARP runtime folder.";
            GamePathValue.Text = "Not configured";
            DlssStatusValue.Text = "Runtime folder not selected.";
            FsrStatusValue.Text = "Runtime folder not selected.";
            DittoStatusValue.Text = "Runtime folder not selected.";
            return;
        }

        var larpExe = File.Exists(Path.Combine(root, "bin", "larp.exe"));
        var seriesS = File.Exists(Path.Combine(root, "series-s.cmd"));
        var seriesX = File.Exists(Path.Combine(root, "series-x.cmd"));
        var configuredGame = ReadGameDirectory(root);
        var gameExeExists = configuredGame is not null &&
            File.Exists(Path.Combine(configuredGame, "game_scarlett_master.exe"));

        RuntimeStatusValue.Text = larpExe && seriesS && seriesX
            ? "Full runtime structure detected."
            : "Runtime package incomplete: check for bin\\larp.exe and both launcher scripts.";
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
        if (string.IsNullOrWhiteSpace(path))
        {
            StreamlineValidationValue.Text = "Streamline is optional. The default backend is LARP's native NGX path.";
            return;
        }

        StreamlineValidationValue.Text = Directory.Exists(path) &&
            File.Exists(Path.Combine(path, "sl.interposer.dll"))
            ? "Streamline interposer found. LARP will perform its own signature and component checks at startup."
            : "Streamline folder not validated: sl.interposer.dll was not found.";
    }

    private static string FolderStatus(string path) => Directory.Exists(path)
        ? $"Found: {path}"
        : $"Not found: {path}";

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
        _settings.ProfileName = string.IsNullOrWhiteSpace(ProfileNameBox.Text)
            ? _settings.ProfileName
            : ProfileNameBox.Text.Trim();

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
            {
                var data = JsonSerializer.Deserialize<StudioSettings>(File.ReadAllText(SettingsFile));
                if (data is not null)
                    return data;
            }
        }
        catch
        {
            // A damaged preferences file should never prevent the app from opening.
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
            public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceKey;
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
                // Missing display enumeration must degrade to "unverified", never "supported".
            }

            var unsupported = names.Where(IsKnownUnsupportedFamily).ToList();
            var detail = unsupported.Count == 0
                ? ""
                : "Detected: " + string.Join("; ", unsupported) +
                  ". LARP's documentation says GTX 10-series and GTX 16-series GPUs lack the required DXR / mesh-shader capability for this runtime. Software upscaling or frame generation cannot supply those missing game-rendering features.";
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
