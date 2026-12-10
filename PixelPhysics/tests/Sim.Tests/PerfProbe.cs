using System;
using System.Diagnostics;
using PixelPhysics.Sim;
using Xunit;

namespace PixelPhysics.Sim.Tests;

public class PerfProbe
{
    [Fact]
    public void Fluid_Benchmark()
    {
        foreach (int count in new[] { 400, 1200, 2400, 3200 })
        {
            var sim = new Simulation(1);
            sim.World.FillRect(0, 130, Config.Width, 5, Materials.Stone);
            sim.World.FillRect(39, 60, 1, 70, Materials.Stone);
            sim.World.FillRect(120, 60, 1, 70, Materials.Stone);

            const int width = 80;
            int height = count / width;
            sim.World.FillRect(40, 120 - height, width, height, Materials.Water);
            var fluid = (FluidSystem)sim.World.Fluid;
            Assert.Equal(count, fluid.Size);

            for (int i = 0; i < 60; i++) fluid.Step();

            var sw = Stopwatch.StartNew();
            for (int i = 0; i < 120; i++) fluid.Step();
            sw.Stop();

            Console.WriteLine($"PERF water={count} ticks=120 total={sw.ElapsedMilliseconds}ms " +
                              $"perTick={sw.Elapsed.TotalMilliseconds / 120:0.000}ms");
        }
    }
}
