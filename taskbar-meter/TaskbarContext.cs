namespace TaskbarMeter;

internal sealed class TaskbarContext : ApplicationContext
{
    internal const string Title = "CPU・GPU メーター";

    private static readonly string[] MetricNames = ["CPU 使用率", "CPU 温度", "GPU 使用率", "GPU 温度"];

    private readonly ContextMenuStrip menu = new() { ShowImageMargin = false };
    private readonly ToolStripMenuItem[] metricItems = new ToolStripMenuItem[MetricNames.Length];
    private readonly ToolStripMenuItem gpuSelector = new("表示するGPU") { Visible = false };
    private readonly ToolStripMenuItem gpuName = new() { Enabled = false, Visible = false };
    private readonly NotifyIcon[] icons = new NotifyIcon[MetricNames.Length];
    private readonly Icon?[] artwork = new Icon?[MetricNames.Length];
    private readonly int?[] shownValues = new int?[MetricNames.Length];
    private readonly CancellationTokenSource shutdown = new();
    private readonly System.Windows.Forms.Timer refresh = new() { Interval = 500 };
    private readonly Task sensorWorker;

    private Snapshot? latest;
    private Snapshot? shownSnapshot;
    private IReadOnlyList<GpuReading> knownGpus = [];
    private string? selectedGpuId;
    private bool exiting;
    private bool disposed;

    public TaskbarContext()
    {
        for (int metric = 0; metric < MetricNames.Length; metric++)
        {
            metricItems[metric] = new ToolStripMenuItem { Enabled = false };
            menu.Items.Add(metricItems[metric]);
            icons[metric] = new NotifyIcon { ContextMenuStrip = menu };
            SetMetric(metric, null);
            icons[metric].Visible = true;
        }

        var quit = new ToolStripMenuItem("終了");
        quit.Click += Exit;
        menu.AccessibleName = Title;
        menu.Items.AddRange([new ToolStripSeparator(), gpuName, gpuSelector, quit]);

        refresh.Tick += (_, _) =>
        {
            Snapshot? snapshot = Volatile.Read(ref latest);
            if (snapshot is not null && !ReferenceEquals(snapshot, shownSnapshot))
                ShowSnapshot(snapshot);
        };
        sensorWorker = Task.Run(() => ReadSensors(shutdown.Token));
        refresh.Start();
    }

    private async Task ReadSensors(CancellationToken cancellationToken)
    {
        using var reader = new SensorReader();
        using var interval = new PeriodicTimer(TimeSpan.FromSeconds(2));
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                Volatile.Write(ref latest, reader.Sample());
                if (!await interval.WaitForNextTickAsync(cancellationToken))
                    break;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void ShowSnapshot(Snapshot snapshot)
    {
        shownSnapshot = snapshot;
        GpuReading? gpu = snapshot.Gpus.FirstOrDefault(item => item.Id == selectedGpuId)
            ?? snapshot.Gpus.FirstOrDefault(item => item.IsDiscrete)
            ?? snapshot.Gpus.FirstOrDefault();

        SetMetric(0, Round(snapshot.Cpu.Load));
        SetMetric(1, Round(snapshot.Cpu.Temperature));
        SetMetric(2, Round(gpu?.Values.Load));
        SetMetric(3, Round(gpu?.Values.Temperature));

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

    private void SetMetric(int metric, int? value)
    {
        if (artwork[metric] is not null && shownValues[metric] == value)
            return;

        Icon icon = TrayArtwork.Create(metric, value);
        string label = MetricNames[metric];
        string display = value.HasValue ? $"{value.Value} {(metric % 2 == 0 ? "%" : "°C")}" : "—";

        icons[metric].Icon = icon;
        icons[metric].Text = $"{label}  {display}";
        metricItems[metric].Text = $"{label}  {display}";
        if (!value.HasValue)
            metricItems[metric].ToolTipText = "取得できるデータがありません";
        else
            metricItems[metric].ToolTipText = string.Empty;
        artwork[metric]?.Dispose();
        artwork[metric] = icon;
        shownValues[metric] = value;
    }

    private static int? Round(float? value) => value.HasValue
        ? (int)MathF.Round(value.Value, MidpointRounding.AwayFromZero)
        : null;

    private async void Exit(object? sender, EventArgs args)
    {
        if (exiting)
            return;

        exiting = true;
        refresh.Stop();
        foreach (NotifyIcon icon in icons)
            icon.Visible = false;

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
            foreach (NotifyIcon icon in icons)
                icon.Dispose();
            foreach (Icon? icon in artwork)
                icon?.Dispose();
            menu.Dispose();
            if (sensorWorker.IsCompleted)
                shutdown.Dispose();
        }
        base.Dispose(disposing);
    }
}
