using System.Diagnostics;
using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;

namespace TaskbarMeter;

internal sealed record Reading(float? Load, float? Temperature);

internal sealed record GpuReading(string Id, string Name, Reading Values, bool IsDiscrete);

internal sealed record Snapshot(Reading Cpu, IReadOnlyList<GpuReading> Gpus);

internal sealed class SensorReader : IDisposable
{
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

    private Computer? _computer;
    private bool _initializationAttempted;
    private bool _disposed;
    private (ulong Idle, ulong Total)? _previousCpuTimes;

    public Snapshot Sample()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        float? systemCpuLoad = SampleSystemCpuLoad();
        EnsureComputerOpen();
        if (_computer is null)
            return new Snapshot(new Reading(systemCpuLoad, null), Array.Empty<GpuReading>());

        int cpuCount = 0;
        float? cpuLoad = null;
        float? cpuTemperature = null;
        List<GpuReading> gpus = new();
        Dictionary<string, int> gpuIdOccurrences = new(StringComparer.Ordinal);

        foreach (IHardware hardware in _computer.Hardware)
        {
            ISensor[] sensors = UpdateSensors(hardware);
            if (hardware.HardwareType == HardwareType.Cpu)
            {
                cpuCount++;
                cpuLoad = ReadLoad(sensors, "CPU Total");

                float? temperature = ReadPreferredTemperature(sensors, CpuTemperatureNames) ??
                    sensors.Where(IsCpuCoreTemperature).Select(sensor => ReadTemperature(sensor.Value)).Max();
                if (temperature is float availableTemperature &&
                    (cpuTemperature is null || availableTemperature > cpuTemperature))
                {
                    cpuTemperature = availableTemperature;
                }
            }
            else if (hardware.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
            {
                float? load = ReadLoad(sensors, "GPU Core") ??
                    sensors.Where(IsGpuEngineLoad).Select(sensor => NormalizeLoad(sensor.Value)).Max();
                float? temperature = ReadPreferredTemperature(sensors, GpuTemperatureNames);
                string id = hardware.Identifier.ToString();
                int occurrence = gpuIdOccurrences.GetValueOrDefault(id) + 1;
                gpuIdOccurrences[id] = occurrence;
                string uniqueId = occurrence == 1 ? id : $"{id}#{occurrence}";
                gpus.Add(new GpuReading(uniqueId, hardware.Name, new Reading(load, temperature), IsDiscreteGpu(hardware, id)));
            }
        }

        float? loadToDisplay = cpuCount == 1 ? cpuLoad ?? systemCpuLoad : systemCpuLoad;
        return new Snapshot(new Reading(loadToDisplay, cpuTemperature), gpus);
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

    private static float? ReadPreferredTemperature(ISensor[] sensors, string[] names)
    {
        foreach (string name in names)
        {
            float? value = sensors.Where(sensor => sensor.SensorType == SensorType.Temperature && sensor.Name == name)
                .Select(sensor => ReadTemperature(sensor.Value))
                .Max();
            if (value.HasValue)
                return value;
        }

        return null;
    }

    // Some AMD CPUs report zero or a negative offset when PawnIO cannot read the sensor.
    private static float? ReadTemperature(float? value) => value is > 0f and <= 150f ? value : null;

    private static bool IsCpuCoreTemperature(ISensor sensor) =>
        sensor.SensorType == SensorType.Temperature &&
        (sensor.Name.StartsWith("CPU Core", StringComparison.Ordinal) ||
         sensor.Name.StartsWith("P-Core #", StringComparison.Ordinal) ||
         sensor.Name.StartsWith("E-Core #", StringComparison.Ordinal)) &&
        !sensor.Name.EndsWith("Distance to TjMax", StringComparison.Ordinal);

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

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        private uint _low;
        private uint _high;

        public readonly ulong Ticks => ((ulong)_high << 32) | _low;
    }
}
