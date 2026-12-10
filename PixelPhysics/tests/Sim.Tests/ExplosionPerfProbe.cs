using System;
using System.Collections.Generic;
using System.Diagnostics;
using PixelPhysics.Sim;
using Xunit;

namespace PixelPhysics.Sim.Tests;

public class ExplosionPerfProbe
{
    [Fact]
    public void Explosion_Benchmark()
    {
        const int runs = 3;
        const int centerX = Config.Width / 2;
        const int centerY = Config.Height / 2;

        foreach (int particleCount in new[] { 0, 1252, 3407 })
        foreach (int radius in new[] { 5, 14, 30 })
        foreach (bool checkerboardSolids in new[] { false, true })
        {
            var totalSamples = new List<double>(runs);
            var followupTickSamples = new List<double>(runs);
            var explosionSamples = new List<double>(runs);
            var gridSamples = new List<double>(runs);
            var fluidSamples = new List<double>(runs);
            var removeAtSamples = new List<double>(runs);
            var rasterizeSamples = new List<double>(runs);
            var allocatedBytes = new List<long>(runs);
            var followupAllocatedBytes = new List<long>(runs);
            long cellsVisited = 0;
            long gridMutations = 0;
            long removeAtCalls = 0;
            long particleChecks = 0;
            long removedParticles = 0;
            long rasterizeCalls = 0;
            long blastChecks = 0;
            long blastAffected = 0;
            long blastKilled = 0;
            int dirtyChunks = 0;
            int awakeChunks = 0;
            ulong expectedHash = 0;

            for (int run = 0; run < runs; run++)
            {
                Simulation simulation = CreateScenario(particleCount, checkerboardSolids);
                World world = simulation.World;
                var fluid = (FluidSystem)world.Fluid;
                world.CaptureExplosionPerformanceMetrics = true;
                fluid.CapturePerformanceMetrics = true;
                uint[] versions = (uint[])world.Chunks.Version.Clone();

                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                long allocationStart = GC.GetAllocatedBytesForCurrentThread();
                long explosionStart = Stopwatch.GetTimestamp();
                world.Explode(centerX, centerY, radius);
                long explosionEnd = Stopwatch.GetTimestamp();
                long allocationEnd = GC.GetAllocatedBytesForCurrentThread();
                long tickAllocationStart = GC.GetAllocatedBytesForCurrentThread();
                long tickStart = Stopwatch.GetTimestamp();
                simulation.Step();
                long tickEnd = Stopwatch.GetTimestamp();
                long tickAllocationEnd = GC.GetAllocatedBytesForCurrentThread();

                double explosionWall = ToMilliseconds(explosionEnd - explosionStart);
                double followupTick = ToMilliseconds(tickEnd - tickStart);
                explosionSamples.Add(explosionWall);
                totalSamples.Add(explosionWall + followupTick);
                followupTickSamples.Add(followupTick);
                gridSamples.Add(ToMilliseconds(world.LastExplosionGridPhaseStopwatchTicks));
                fluidSamples.Add(ToMilliseconds(world.LastExplosionFluidPhaseStopwatchTicks));
                removeAtSamples.Add(ToMilliseconds(fluid.LastRemoveAtStopwatchTicks));
                rasterizeSamples.Add(ToMilliseconds(fluid.LastRemoveAtRasterizeStopwatchTicks));
                allocatedBytes.Add(allocationEnd - allocationStart);
                followupAllocatedBytes.Add(tickAllocationEnd - tickAllocationStart);

                cellsVisited = world.LastExplosionCellsVisited;
                gridMutations = world.LastExplosionGridMutations;
                removeAtCalls = fluid.LastRemoveAtCalls;
                particleChecks = fluid.LastRemoveAtParticleChecks;
                removedParticles = fluid.LastRemoveAtRemovedParticles;
                rasterizeCalls = fluid.LastRemoveAtRasterizeCalls;
                blastChecks = fluid.LastBlastParticleChecks;
                blastAffected = fluid.LastBlastAffectedParticles;
                blastKilled = fluid.LastBlastKilledParticles;
                awakeChunks = world.Chunks.AwakeCount();

                world.Chunks.Commit();
                dirtyChunks = 0;
                for (int i = 0; i < versions.Length; i++)
                {
                    if (world.Chunks.Version[i] != versions[i])
                        dirtyChunks++;
                }

                ulong hash = simulation.StateHash();
                if (run == 0)
                    expectedHash = hash;
                else
                    Assert.Equal(expectedHash, hash);
            }

            Console.WriteLine(
                $"EXPLOSION particles={particleCount} radius={radius} solids={checkerboardSolids} " +
                $"event={Format(totalSamples)}ms explode={Format(explosionSamples)}ms " +
                $"followupTick={Format(followupTickSamples)}ms " +
                $"grid={Format(gridSamples)}ms blast={Format(fluidSamples)}ms " +
                $"removeAt={Format(removeAtSamples)}ms rasterize={Format(rasterizeSamples)}ms " +
                $"allocExplode={FormatLong(allocatedBytes)}B allocTick={FormatLong(followupAllocatedBytes)}B " +
                $"cells={cellsVisited} mutations={gridMutations} " +
                $"removeAtCalls={removeAtCalls} particleChecks={particleChecks} removed={removedParticles} " +
                $"rasterizeCalls={rasterizeCalls} blastChecks={blastChecks} blastAffected={blastAffected} " +
                $"blastKilled={blastKilled} " +
                $"dirtyChunks={dirtyChunks} awakeChunks={awakeChunks} stateHash={expectedHash:X16}");
        }

        MeasureWarmedExplosionTick();
    }

    private static void MeasureWarmedExplosionTick()
    {
        const int runs = 3;
        const int warmupTicks = 4;
        const int centerX = Config.Width / 2;
        const int centerY = Config.Height / 2;
        var baselineTicks = new List<double>(runs);
        var explosionTicks = new List<double>(runs);
        var explosionWork = new List<double>(runs);
        var explosionAllocations = new List<long>(runs);
        ulong expectedHash = 0;

        for (int run = 0; run < runs; run++)
        {
            Simulation baseline = CreateScenario(3407, checkerboardSolids: true);
            Simulation exploding = CreateScenario(3407, checkerboardSolids: true);
            for (int tick = 0; tick < warmupTicks; tick++)
            {
                baseline.Step();
                exploding.Step();
            }
            Assert.Equal(baseline.StateHash(), exploding.StateHash());

            World world = exploding.World;
            world.CaptureExplosionPerformanceMetrics = true;
            ((FluidSystem)world.Fluid).CapturePerformanceMetrics = true;

            long baselineStart = Stopwatch.GetTimestamp();
            baseline.Step();
            long baselineEnd = Stopwatch.GetTimestamp();
            long allocationStart = GC.GetAllocatedBytesForCurrentThread();
            long explosionStart = Stopwatch.GetTimestamp();
            exploding.Enqueue(SimCommand.Explode(centerX, centerY, 14));
            exploding.Step();
            long explosionEnd = Stopwatch.GetTimestamp();
            long allocationEnd = GC.GetAllocatedBytesForCurrentThread();

            baselineTicks.Add(ToMilliseconds(baselineEnd - baselineStart));
            explosionTicks.Add(ToMilliseconds(explosionEnd - explosionStart));
            explosionWork.Add(ToMilliseconds(world.LastExplosionTotalStopwatchTicks));
            explosionAllocations.Add(allocationEnd - allocationStart);

            ulong hash = exploding.StateHash();
            if (run == 0)
                expectedHash = hash;
            else
                Assert.Equal(expectedHash, hash);
        }

        Console.WriteLine(
            $"EXPLOSION warmed3407 radius=14 baselineTick={Format(baselineTicks)}ms " +
            $"eventTick={Format(explosionTicks)}ms synchronousExplode={Format(explosionWork)}ms " +
            $"eventAlloc={FormatLong(explosionAllocations)}B");
    }

    private static Simulation CreateScenario(int particleCount, bool checkerboardSolids)
    {
        var simulation = new Simulation(0xE7A10510UL);
        World world = simulation.World;
        const int centerX = Config.Width / 2;
        const int centerY = Config.Height / 2;

        if (checkerboardSolids)
        {
            for (int y = centerY - 40; y <= centerY + 40; y++)
            for (int x = centerX - 40; x <= centerX + 40; x++)
            {
                if (((x + y) & 1) == 0)
                    world.SetCell(x, y, Materials.Stone);
            }
        }

        if (particleCount != 0)
        {
            var freeCells = new List<(int DistanceSquared, int Y, int X)>();
            for (int y = centerY - 46; y <= centerY + 46; y++)
            for (int x = centerX - 46; x <= centerX + 46; x++)
            {
                if (world.Get(x, y) != Materials.Empty)
                    continue;

                int dx = x - centerX;
                int dy = y - centerY;
                freeCells.Add((dx * dx + dy * dy, y, x));
            }
            freeCells.Sort(static (left, right) =>
            {
                int distance = left.DistanceSquared.CompareTo(right.DistanceSquared);
                if (distance != 0)
                    return distance;
                int row = left.Y.CompareTo(right.Y);
                return row != 0 ? row : left.X.CompareTo(right.X);
            });

            Assert.True(freeCells.Count >= particleCount);
            for (int i = 0; i < particleCount; i++)
            {
                (int _, int y, int x) = freeCells[i];
                world.Fluid.Spawn(Fix.FromInt(x) + Fix.Half, Fix.FromInt(y) + Fix.Half);
            }
        }

        world.Chunks.Commit();
        Array.Clear(world.Chunks.Awake);
        Array.Clear(world.Chunks.NextAwake);
        return simulation;
    }

    private static double ToMilliseconds(long ticks)
        => ticks * 1000.0 / Stopwatch.Frequency;

    private static string Format(List<double> samples)
    {
        samples.Sort();
        return $"{samples[samples.Count / 2]:0.000}/{samples[(int)Math.Ceiling(samples.Count * 0.95) - 1]:0.000}";
    }

    private static string FormatLong(List<long> samples)
    {
        samples.Sort();
        return $"{samples[samples.Count / 2]}/{samples[(int)Math.Ceiling(samples.Count * 0.95) - 1]}";
    }

}
