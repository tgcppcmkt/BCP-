using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Motherboard;
using LibreHardwareMonitor.PawnIo;
using Microsoft.Win32.SafeHandles;

namespace TaskbarMeter;

internal sealed record Reading(float? Load, float? Temperature);

internal sealed record GpuReading(string Id, string Name, Reading Values, bool IsDiscrete);

internal sealed record Snapshot(Reading Cpu, IReadOnlyList<GpuReading> Gpus, string? CpuTemperatureHint = null,
    string? CpuTemperatureSource = null);

internal sealed class SensorReader : IDisposable
{
    private const int AccessDenied = 5;

    private static readonly string[] CpuTemperatureNames =
    [
        "CPU Package",
        "Core (Tdie)",
        "Core (Tctl/Tdie)",
        "CPU Cores",
        "Core Max",
        "CCDs Max (Tdie)",
        "Core (Tctl)"
    ];

    private static readonly string[] GpuTemperatureNames = ["GPU Core", "GPU Hot Spot"];
    private static readonly string[] BoardCpuTemperatureNames = ["CPU Package", "CPU Socket", "CPU"];
    private readonly Lazy<string?> _pawnIoHint = new(CheckPawnIo);

    private Computer? _computer;
    private IHardware[]? _boardTemperatureChips;
    private bool _initializationAttempted;
    private bool _disposed;
    private (ulong Idle, ulong Total)? _previousCpuTimes;

    public Snapshot Sample()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        float? systemCpuLoad = SampleSystemCpuLoad();
        EnsureComputerOpen();
        if (_computer is null)
        {
            string hint = _pawnIoHint.Value ?? "CPU センサーを初期化できませんでした。";
            return new Snapshot(new Reading(systemCpuLoad, null), Array.Empty<GpuReading>(), hint);
        }

        int cpuCount = 0;
        float? cpuLoad = null;
        float? cpuTemperature = null;
        string? cpuTemperatureSource = null;
        string? cpuName = null;
        List<GpuReading> gpus = new();
        Dictionary<string, int> gpuIdOccurrences = new(StringComparer.Ordinal);

        foreach (IHardware hardware in _computer.Hardware)
        {
            if (hardware.HardwareType == HardwareType.Cpu)
            {
                ISensor[] sensors = UpdateSensors(hardware);
                cpuCount++;
                cpuName ??= hardware.Name;
                cpuLoad = ReadLoad(sensors, "CPU Total");

                float? temperature = ReadPreferredTemperature(sensors, CpuTemperatureNames).Value ??
                    sensors.Where(IsCpuCoreTemperature).Select(sensor => ReadTemperature(sensor.Value)).Max();
                if (temperature is float availableTemperature &&
                    (cpuTemperature is null || availableTemperature > cpuTemperature))
                {
                    cpuTemperature = availableTemperature;
                }
            }
            else if (hardware.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
            {
                ISensor[] sensors = UpdateSensors(hardware);
                float? load = ReadLoad(sensors, "GPU Core") ??
                    sensors.Where(IsGpuEngineLoad).Select(sensor => NormalizeLoad(sensor.Value)).Max();
                float? temperature = ReadPreferredTemperature(sensors, GpuTemperatureNames).Value;
                string id = hardware.Identifier.ToString();
                int occurrence = gpuIdOccurrences.GetValueOrDefault(id) + 1;
                gpuIdOccurrences[id] = occurrence;
                string uniqueId = occurrence == 1 ? id : $"{id}#{occurrence}";
                gpus.Add(new GpuReading(uniqueId, hardware.Name, new Reading(load, temperature), IsDiscreteGpu(hardware, id)));
            }
        }

        if (cpuTemperature is null && _pawnIoHint.Value is null)
            (cpuTemperature, cpuTemperatureSource) = SampleBoardCpuTemperature(_computer);

        float? loadToDisplay = cpuCount == 1 ? cpuLoad ?? systemCpuLoad : systemCpuLoad;
        string? cpuTemperatureHint = cpuTemperature.HasValue ? null : _pawnIoHint.Value ?? DescribeMissingCpuTemperature(cpuName);
        return new Snapshot(new Reading(loadToDisplay, cpuTemperature), gpus, cpuTemperatureHint, cpuTemperatureSource);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        try
        {
            _computer?.Close();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Trace.WriteLine($"Could not close hardware sensors: {error.Message}");
        }
    }

    private void EnsureComputerOpen()
    {
        if (_initializationAttempted)
            return;

        _initializationAttempted = true;
        try
        {
            // LibreHardwareMonitor can read supported sensors with or without the PawnIO driver.
            Computer computer = new() { IsCpuEnabled = true, IsGpuEnabled = true };
            computer.Open();
            _computer = computer;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Trace.WriteLine($"Could not open hardware sensors: {error.Message}");
        }
    }

    private static ISensor[] UpdateSensors(IHardware hardware)
    {
        try
        {
            hardware.Update();
            return hardware.Sensors;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Trace.WriteLine($"Could not update {hardware.Name}: {error.Message}");
            return Array.Empty<ISensor>();
        }
    }

    private static float? ReadLoad(ISensor[] sensors, string name) =>
        sensors.Where(sensor => sensor.SensorType == SensorType.Load && sensor.Name == name)
            .Select(sensor => NormalizeLoad(sensor.Value))
            .Max();

    private static float? NormalizeLoad(float? value) =>
        value is >= 0f && float.IsFinite(value.Value) ? Math.Min(value.Value, 100f) : null;

    private (float? Value, string? Source) SampleBoardCpuTemperature(Computer computer)
    {
        _boardTemperatureChips ??= OpenBoardTemperatureChips(computer);
        ISensor[] sensors = _boardTemperatureChips.SelectMany(UpdateSensors).ToArray();
        (float? value, string? name) = ReadPreferredTemperature(sensors, BoardCpuTemperatureNames);
        string? source = name switch
        {
            "CPU Package" => "基板のCPUパッケージ",
            "CPU Socket" => "CPUソケット",
            "CPU" => "基板のCPUセンサー",
            _ => null
        };
        return (value, source);
    }

    private static IHardware[] OpenBoardTemperatureChips(Computer computer)
    {
        try
        {
            // Only known board models have trusted CPU sensor labels. Poll Super I/O separately
            // so embedded controllers and generic ACPI thermal zones are never used here.
            computer.IsMotherboardEnabled = true;
            return computer.Hardware.OfType<Motherboard>()
                .Where(board => board.Model != Model.Unknown)
                .SelectMany(board => board.SubHardware)
                .Where(hardware => hardware.HardwareType == HardwareType.SuperIO)
                .ToArray();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Trace.WriteLine($"Could not open motherboard temperatures: {error.Message}");
            return Array.Empty<IHardware>();
        }
    }

    private static (float? Value, string? Name) ReadPreferredTemperature(ISensor[] sensors, string[] names)
    {
        foreach (string name in names)
        {
            float? value = sensors.Where(sensor => sensor.SensorType == SensorType.Temperature && sensor.Name == name)
                .Select(sensor => ReadTemperature(sensor.Value))
                .Max();
            if (value.HasValue)
                return (value, name);
        }

        return default;
    }

    // Some AMD CPUs report zero or a negative offset when PawnIO cannot read the sensor.
    private static float? ReadTemperature(float? value) => value is > 0f and <= 150f ? value : null;

    private static bool IsCpuCoreTemperature(ISensor sensor) =>
        sensor.SensorType == SensorType.Temperature &&
        (sensor.Name.StartsWith("CPU Core", StringComparison.Ordinal) ||
         sensor.Name.StartsWith("P-Core #", StringComparison.Ordinal) ||
         sensor.Name.StartsWith("E-Core #", StringComparison.Ordinal) ||
         sensor.Name.StartsWith("Core #", StringComparison.Ordinal) ||
         (sensor.Name.StartsWith("CCD", StringComparison.Ordinal) && sensor.Name.EndsWith(" (Tdie)", StringComparison.Ordinal))) &&
        !sensor.Name.EndsWith("Distance to TjMax", StringComparison.Ordinal);

    private static string DescribeMissingCpuTemperature(string? cpuName) => string.IsNullOrWhiteSpace(cpuName)
        ? "このPCで読み取れる CPU 温度センサーが見つかりません。"
        : $"CPU 温度センサーの値を取得できません（{cpuName}）。";

    private static string? CheckPawnIo()
    {
        const uint ShareReadWrite = 0x00000003;
        const uint OpenExisting = 3;
        const uint FileAttributeNormal = 0x80;

        try
        {
            Version? version = PawnIo.Version;

            // Test whether the current process can open the same device as the sensor library.
            // The handle is closed immediately without sending any driver commands.
            using SafeFileHandle handle = CreateFileW(@"\\?\GLOBALROOT\Device\PawnIO", (uint)FileAccess.ReadWrite, ShareReadWrite,
                IntPtr.Zero, OpenExisting, FileAttributeNormal, IntPtr.Zero);
            int error = Marshal.GetLastPInvokeError();
            bool elevated = true;
            if (handle.IsInvalid && error == AccessDenied)
            {
                using WindowsIdentity identity = WindowsIdentity.GetCurrent();
                elevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }

            return DescribePawnIoIssue(version, handle.IsInvalid, error, elevated);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Trace.WriteLine($"Could not check PawnIO: {error.Message}");
            return "PawnIO の状態を確認できませんでした。";
        }
    }

    private static string? DescribePawnIoIssue(Version? version, bool invalidHandle, int error, bool elevated)
    {
        if (version?.Major is < 2)
            return "公式 PawnIO を最新版に更新し、アプリを管理者として再起動してください。";
        if (!invalidHandle)
            return null;
        if (error == AccessDenied && !elevated)
            return "CPU 温度を読むには管理者としての再起動が必要です。";
        if (version is null && error != AccessDenied)
            return "公式 PawnIO をインストールし、アプリを管理者として再起動してください。";

        return "PawnIO に接続できません。公式ドライバーの状態を確認してください。";
    }

    private static bool IsGpuEngineLoad(ISensor sensor) =>
        sensor.SensorType == SensorType.Load &&
        (sensor.Name.StartsWith("D3D ", StringComparison.Ordinal) || sensor.Name is "GPU Render/Compute" or "GPU Media");

    private static bool IsDiscreteGpu(IHardware hardware, string id) => hardware.HardwareType switch
    {
        HardwareType.GpuNvidia => true,
        HardwareType.GpuIntel => id.StartsWith("/gpu-intel/", StringComparison.Ordinal),
        // AMD's hardware records do not expose the integrated/discrete flag. Use Radeon RX
        // numbering as a default-selection hint and let users choose any detected GPU.
        HardwareType.GpuAmd => IsRadeonRxCard(hardware.Name),
        _ => false
    };

    private static bool IsRadeonRxCard(string name)
    {
        const string RadeonRx = " RX ";
        int modelStart = name.IndexOf(RadeonRx, StringComparison.OrdinalIgnoreCase);
        return modelStart >= 0 && modelStart + RadeonRx.Length < name.Length &&
            char.IsAsciiDigit(name[modelStart + RadeonRx.Length]);
    }

    private float? SampleSystemCpuLoad()
    {
        if (!GetSystemTimes(out FileTime idleTime, out FileTime kernelTime, out FileTime userTime))
        {
            _previousCpuTimes = null;
            return null;
        }

        ulong idle = idleTime.Ticks;
        // GetSystemTimes includes idle time in its kernel counter.
        ulong total = kernelTime.Ticks + userTime.Ticks;
        (ulong Idle, ulong Total)? previous = _previousCpuTimes;
        _previousCpuTimes = (idle, total);

        if (previous is not { } baseline || idle < baseline.Idle || total <= baseline.Total)
            return null;

        ulong elapsed = total - baseline.Total;
        ulong idleElapsed = idle - baseline.Idle;
        if (idleElapsed > elapsed)
            return null;

        return (float)(100.0 * (elapsed - idleElapsed) / elapsed);
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FileTime idleTime, out FileTime kernelTime, out FileTime userTime);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint shareMode, IntPtr securityAttributes,
        uint creationDisposition, uint flags, IntPtr templateFile);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        private uint _low;
        private uint _high;

        public readonly ulong Ticks => ((ulong)_high << 32) | _low;
    }
}
