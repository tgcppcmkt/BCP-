using System.Collections.Immutable;

namespace TaskbarMeter;

internal readonly record struct TemperatureRange(float? Minimum, float? Maximum)
{
    public TemperatureRange Include(float temperature) => new(
        Math.Min(Minimum ?? temperature, temperature),
        Math.Max(Maximum ?? temperature, temperature));
}

internal sealed record TemperatureSnapshot(Snapshot Readings, TemperatureRange CpuRange, string? CpuSource,
    ImmutableDictionary<string, TemperatureRange> GpuRanges);

internal sealed class TemperatureHistory
{
    private readonly Dictionary<string, TemperatureRange> cpuRanges = new();
    private ImmutableDictionary<string, TemperatureRange> gpuRanges = ImmutableDictionary<string, TemperatureRange>.Empty;
    private string? cpuSource;

    public TemperatureSnapshot Include(Snapshot snapshot)
    {
        if (snapshot.Cpu.Temperature is float temperature)
        {
            cpuSource = snapshot.CpuTemperatureSource;
            string key = cpuSource ?? string.Empty;
            cpuRanges[key] = cpuRanges.GetValueOrDefault(key).Include(temperature);
        }

        foreach (GpuReading gpu in snapshot.Gpus)
        {
            if (gpu.Values.Temperature is float gpuTemperature)
            {
                TemperatureRange range = gpuRanges.GetValueOrDefault(gpu.Id).Include(gpuTemperature);
                gpuRanges = gpuRanges.SetItem(gpu.Id, range);
            }
        }

        return new TemperatureSnapshot(snapshot, cpuRanges.GetValueOrDefault(cpuSource ?? string.Empty), cpuSource, gpuRanges);
    }
}
