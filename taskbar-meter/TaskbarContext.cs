using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;

namespace TaskbarMeter;

internal sealed class TaskbarContext : ApplicationContext
{
    internal const string Title = "温度見守りくん";

    private readonly ContextMenuStrip menu = new() { ShowImageMargin = false };
    private readonly ToolStripMenuItem gpuSelector = new("表示するGPU") { Visible = false };
    private readonly ToolStripMenuItem gpuName = new() { Enabled = false, Visible = false };
    private readonly NotifyIcon tray = new();
    private readonly MeterWindow window = new();
    private Icon? artwork;
    private (int? Cpu, int? Gpu, bool LightTheme, Color Accent) shownIcon;
    private readonly CancellationTokenSource shutdown = new();
    private readonly System.Windows.Forms.Timer refresh = new() { Interval = 500 };
    private readonly Task sensorWorker;

    private TemperatureSnapshot? latest;
    private TemperatureSnapshot? shownSnapshot;
    private IReadOnlyList<GpuReading> knownGpus = [];
    private string? selectedGpuId;
    private bool exiting;
    private bool disposed;

    public TaskbarContext()
    {
        var toggle = new ToolStripMenuItem("メーターを表示");
        toggle.Click += (_, _) => ToggleWindow();
        menu.Opening += (_, _) => toggle.Text = window.Visible ? "メーターを隠す" : "メーターを表示";
        var quit = new ToolStripMenuItem("終了");
        quit.Click += Exit;
        menu.AccessibleName = Title;
        menu.Items.AddRange([toggle, gpuName, gpuSelector, new ToolStripSeparator()]);
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            menu.Items.Add("管理者として再起動", null, RestartElevated);
        menu.Items.Add(quit);

        tray.ContextMenuStrip = menu;
        tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                ToggleWindow();
        };
        UpdateDisplay(new Reading(null, null), null, null, null);
        tray.Visible = true;

        refresh.Tick += (_, _) =>
        {
            TemperatureSnapshot? snapshot = Volatile.Read(ref latest);
            if (snapshot is not null && !ReferenceEquals(snapshot, shownSnapshot))
                ShowSnapshot(snapshot);
            else
                UpdateTrayIcon(shownIcon.Cpu, shownIcon.Gpu);
            RefreshColorMode();
        };
        sensorWorker = Task.Run(() => ReadSensors(shutdown.Token));
        refresh.Start();
    }

    private void RefreshColorMode()
    {
        SystemColorMode mode = Application.SystemColorMode;
        if (mode == Application.ColorMode)
            return;

        Program.ApplyColorMode(mode);
        if (exiting || disposed)
            return;

        window.RefreshColorMode(shownIcon.Accent);
        menu.Invalidate(true);
    }

    private async Task ReadSensors(CancellationToken cancellationToken)
    {
        using var reader = new SensorReader();
        using var interval = new PeriodicTimer(TimeSpan.FromSeconds(1));
        var history = new TemperatureHistory();
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                Volatile.Write(ref latest, history.Include(reader.Sample()));
                if (!await interval.WaitForNextTickAsync(cancellationToken))
                    break;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void ShowSnapshot(TemperatureSnapshot sample)
    {
        shownSnapshot = sample;
        Snapshot snapshot = sample.Readings;
        GpuReading? gpu = snapshot.Gpus.FirstOrDefault(item => item.Id == selectedGpuId)
            ?? snapshot.Gpus.FirstOrDefault(item => item.IsDiscrete)
            ?? snapshot.Gpus.FirstOrDefault();

        UpdateDisplay(snapshot.Cpu, gpu?.Values, snapshot.CpuTemperatureHint, snapshot.CpuTemperatureSource, sample.CpuSource);
        TemperatureRange gpuRange = gpu is null ? default : sample.GpuRanges.GetValueOrDefault(gpu.Id);
        window.SetTemperatureExtrema(FormatRange(sample.CpuRange), FormatRange(gpuRange));

        gpuName.Visible = gpu is not null;
        if (gpu is not null)
            gpuName.Text = gpu.Name.Replace("&", "&&");

        bool gpuListChanged = !knownGpus.Select(item => (item.Id, item.Name))
            .SequenceEqual(snapshot.Gpus.Select(item => (item.Id, item.Name)));
        if (gpuListChanged)
        {
            knownGpus = snapshot.Gpus;
            if (selectedGpuId is not null && !knownGpus.Any(item => item.Id == selectedGpuId))
                selectedGpuId = null;
            UpdateGpuMenu();
        }
    }

    private void UpdateGpuMenu()
    {
        gpuSelector.Visible = knownGpus.Count > 1;
        foreach (ToolStripItem item in gpuSelector.DropDownItems.Cast<ToolStripItem>().ToArray())
            item.Dispose();

        AddGpuOption("自動", null);
        foreach (GpuReading gpu in knownGpus)
            AddGpuOption(gpu.Name, gpu.Id);
    }

    private void AddGpuOption(string label, string? id)
    {
        var option = new ToolStripMenuItem(label.Replace("&", "&&")) { Checked = id == selectedGpuId, Tag = id };
        option.Click += (_, _) =>
        {
            selectedGpuId = id;
            foreach (ToolStripMenuItem item in gpuSelector.DropDownItems)
                item.Checked = Equals(item.Tag, selectedGpuId);
            if (shownSnapshot is not null)
                ShowSnapshot(shownSnapshot);
        };
        gpuSelector.DropDownItems.Add(option);
    }

    private void UpdateDisplay(Reading cpu, Reading? gpu, string? cpuHint, string? cpuSource, string? cpuRangeSource = null)
    {
        var loads = (Cpu: Round(cpu.Load), Gpu: Round(gpu?.Load));
        UpdateTrayIcon(loads.Cpu, loads.Gpu);

        string cpuLoad = Format(loads.Cpu, "%");
        string gpuLoad = Format(loads.Gpu, "%");
        string cpuTemp = Format(Round(cpu.Temperature), "°C");
        string gpuTemp = Format(Round(gpu?.Temperature), "°C");
        string source = cpuSource is null ? "" : $"（{cpuSource}）";
        tray.Text = $"{Title}\nCPU  {cpuLoad}  {cpuTemp}{source}\nGPU  {gpuLoad}  {gpuTemp}";
        window.SetReadings(cpuLoad, cpuTemp, gpuLoad, gpuTemp, cpuHint, cpuSource ?? cpuRangeSource);
    }

    private void UpdateTrayIcon(int? cpuLoad, int? gpuLoad)
    {
        bool lightTheme = TrayArtwork.UsesLightTheme();
        Color accent = TrayArtwork.GetAccentColor();
        var iconState = (cpuLoad, gpuLoad, lightTheme, accent);
        if (artwork is not null && shownIcon == iconState)
            return;

        Icon next = TrayArtwork.Create(cpuLoad, gpuLoad, lightTheme, accent);
        tray.Icon = next;
        artwork?.Dispose();
        artwork = next;
        if (shownIcon.Accent != accent)
            window.RefreshAccentColor(accent);
        shownIcon = iconState;
    }

    private static (string Maximum, string Minimum) FormatRange(TemperatureRange range) =>
        (Format(Round(range.Maximum), "°C"), Format(Round(range.Minimum), "°C"));

    private static string Format(int? value, string unit) => value.HasValue ? $"{value} {unit}" : "—";

    private void ToggleWindow()
    {
        if (window.Visible)
            window.Hide();
        else
            window.ShowNear(Cursor.Position);
    }

    private static int? Round(float? value) => value.HasValue
        ? (int)MathF.Round(value.Value, MidpointRounding.AwayFromZero)
        : null;

    private void RestartElevated(object? sender, EventArgs args)
    {
        if (exiting || Environment.ProcessPath is not string executable)
            return;
        try
        {
            using var elevated = Process.Start(new ProcessStartInfo(executable, Program.RestartArgument)
            {
                Verb = "runas",
                UseShellExecute = true
            });
            if (elevated is not null)
                Exit(sender, args);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // The user cancelled the Windows elevation prompt.
        }
        catch (Win32Exception ex)
        {
            MessageBox.Show(ex.Message, "管理者として再起動", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async void Exit(object? sender, EventArgs args)
    {
        if (exiting)
            return;

        exiting = true;
        refresh.Stop();
        tray.Visible = false;
        window.Hide();

        shutdown.Cancel();
        await Task.WhenAny(sensorWorker, Task.Delay(TimeSpan.FromSeconds(3)));
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            shutdown.Cancel();
            refresh.Dispose();
            tray.Dispose();
            artwork?.Dispose();
            window.Dispose();
            menu.Dispose();
            if (sensorWorker.IsCompleted)
                shutdown.Dispose();
        }
        base.Dispose(disposing);
    }
}
