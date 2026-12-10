using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using PixelPhysics.Sim;
using Xunit;

namespace PixelPhysics.Sim.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class FluidBenchmarkCollection
{
    public const string Name = "Float32 fluid benchmark";
}

[Collection(FluidBenchmarkCollection.Name)]
public class FluidBenchmarkTests
{
    private const int Runs = 3;
    private const int WarmupTicksPerRun = 120;
    private const int MeasuredTicksPerRun = 100;
    private const int ParticleCount = 3500;

    [Fact]
    public void ThreeThousandFiveHundredParticleColumn_ReportsPercentilesAndStaysUnderReleaseBudget()
    {
        var samples = new List<double>(Runs * MeasuredTicksPerRun);
        long allocatedBytes = 0;
        int finalPairs = 0;

        for (int run = 0; run < Runs; run++)
        {
            Simulation simulation = CreateBenchmarkColumn(run == 0, out BenchmarkState? benchmarkState);
            var fluid = Assert.IsType<FluidSystem>(simulation.World.Fluid);
            if (benchmarkState is not null)
                ExportBenchmarkState(benchmarkState);

            for (int tick = 0; tick < WarmupTicksPerRun; tick++)
                fluid.Step();

            Assert.Equal(ParticleCount, fluid.Size);
            Assert.True(fluid.HasOnlyFiniteState);
            finalPairs = fluid.NeighborPairCount;

            for (int tick = 0; tick < MeasuredTicksPerRun; tick++)
            {
                long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                fluid.Step();
                samples.Add((Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency);
                allocatedBytes += GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            }
        }

        (double mean, double p95, double p99) = Summarize(samples);
        double allocationsPerTick = allocatedBytes / (double)samples.Count;
        Console.WriteLine(string.Format(
            CultureInfo.InvariantCulture,
            "FLOAT32-SPH particles={0} workload=core-column ticks={1} warmup={2}x{3} " +
            "mean={4:0.000}ms p95={5:0.000}ms p99={6:0.000}ms alloc={7:0.0}B/tick pairs={8}",
            ParticleCount, samples.Count, WarmupTicksPerRun, Runs,
            mean, p95, p99, allocationsPerTick, finalPairs));

        Assert.Equal(Runs * MeasuredTicksPerRun, samples.Count);
        Assert.True(allocationsPerTick == 0d,
            $"The measured fluid hot path allocated {allocationsPerTick:0.0} bytes/tick.");
        Assert.True(finalPairs > 0);
        Assert.True(float.IsFinite((float)mean));
#if !DEBUG
        Assert.True(mean < 20d,
            $"3500-particle Float32 Fluid.Step mean was {mean:0.000}ms; target is <20ms. " +
            "Profile pair generation, PBF passes, and rasterization before claiming the target.");
#endif
    }

    private static Simulation CreateBenchmarkColumn(bool captureState, out BenchmarkState? state)
    {
        var simulation = new Simulation(0x3500_2026UL);
        simulation.World.FillRect(30, 20, 1, 81, Materials.Stone);
        simulation.World.FillRect(130, 20, 1, 81, Materials.Stone);
        simulation.World.FillRect(30, 100, 101, 1, Materials.Stone);
        var fluid = Assert.IsType<FluidSystem>(simulation.World.Fluid);

        float[]? xValues = captureState ? new float[ParticleCount] : null;
        float[]? yValues = captureState ? new float[ParticleCount] : null;
        float[]? vxValues = captureState ? new float[ParticleCount] : null;
        float[]? vyValues = captureState ? new float[ParticleCount] : null;
        for (int i = 0; i < ParticleCount; i++)
        {
            int row = i / 70;
            int column = i - row * 70;
            float x = 40f + column * FluidParams.REST_SPACING
                + ((row & 1) != 0 ? FluidParams.REST_SPACING * 0.5f : 0f);
            float y = 25f + row * FluidParams.HEX_ROW_HEIGHT;

            // The benchmark input is quantized once so Node and C# start from identical Float32 values.
            x = Fix.FromFloat(x).ToFloat();
            y = Fix.FromFloat(y).ToFloat();
            fluid.Spawn(x, y);
            if (captureState)
            {
                xValues![i] = x;
                yValues![i] = y;
                vxValues![i] = 0f;
                vyValues![i] = 0f;
            }
        }

        state = captureState
            ? new BenchmarkState
            {
                X = xValues!,
                Y = yValues!,
                Vx = vxValues!,
                Vy = vyValues!,
                Grid = CopyGrid(simulation.World.Grid),
            }
            : null;
        return simulation;
    }

    private static void ExportBenchmarkState(BenchmarkState state)
    {
        string? directory = Environment.GetEnvironmentVariable("PIXELPHYSICS_BENCHMARK_STATE_DIR");
        if (string.IsNullOrWhiteSpace(directory))
            return;

        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "fluid-3500-float32.json");
        File.WriteAllText(path, JsonSerializer.Serialize(state));
    }

    private static int[] CopyGrid(byte[] source)
    {
        var result = new int[source.Length];
        for (int i = 0; i < source.Length; i++)
            result[i] = source[i];
        return result;
    }

    private static (double mean, double p95, double p99) Summarize(List<double> samples)
    {
        samples.Sort();
        double total = 0d;
        for (int i = 0; i < samples.Count; i++)
            total += samples[i];
        int p95Index = Math.Min(samples.Count - 1, (int)Math.Ceiling(samples.Count * 0.95d) - 1);
        int p99Index = Math.Min(samples.Count - 1, (int)Math.Ceiling(samples.Count * 0.99d) - 1);
        return (total / samples.Count, samples[p95Index], samples[p99Index]);
    }

    private sealed class BenchmarkState
    {
        public float[] X { get; set; } = Array.Empty<float>();
        public float[] Y { get; set; } = Array.Empty<float>();
        public float[] Vx { get; set; } = Array.Empty<float>();
        public float[] Vy { get; set; } = Array.Empty<float>();
        public int[] Grid { get; set; } = Array.Empty<int>();
    }
}
