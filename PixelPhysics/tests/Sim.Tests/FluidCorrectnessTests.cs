using PixelPhysics.Sim;
using Xunit;

namespace PixelPhysics.Sim.Tests;

public class FluidCorrectnessTests
{
    [Fact]
    public void Conserves1000ParticlesFor300TicksWithoutReactions()
    {
        var simulation = new Simulation(0x1001);
        BuildTank(simulation.World, left: 40, right: 110, top: 40, floor: 100);
        var fluid = Assert.IsType<FluidSystem>(simulation.World.Fluid);
        SpawnLattice(fluid, count: 1000, columns: 40, startX: 50f, startY: 60f, spacing: 1.2f);

        for (int tick = 0; tick < 300; tick++)
            fluid.Step();

        Assert.Equal(1000, fluid.Size);
        Assert.True(fluid.HasOnlyFiniteState);
    }

    [Fact]
    public void Keeps3500ParticleStateFiniteFor600TicksAndTenBlasts()
    {
        var simulation = new Simulation(0x3500);
        BuildTank(simulation.World, left: 30, right: 130, top: 20, floor: 100);
        var fluid = Assert.IsType<FluidSystem>(simulation.World.Fluid);
        SpawnLattice(fluid, count: 3500, columns: 70, startX: 40f, startY: 25f, spacing: 1.2f);

        for (int tick = 0; tick < 600; tick++)
        {
            if (tick % 60 == 0)
                fluid.Blast(new FluidBlast(82.5f, 47.5f, 10f));

            fluid.Step();
            Assert.True(fluid.HasOnlyFiniteState, $"Non-finite fluid state at tick {tick}.");
        }

        Assert.Equal(3500, fluid.Size);
    }

    [Fact]
    public void SettledColumnChangesLessThanOnePercentOfMaskPer60Ticks()
    {
        var simulation = new Simulation(0xC011);
        simulation.World.FillRect(99, 30, 1, 71, Materials.Stone);
        simulation.World.FillRect(112, 30, 1, 71, Materials.Stone);
        simulation.World.FillRect(99, 100, 14, 1, Materials.Stone);
        simulation.World.FillRect(100, 40, 12, 60, Materials.Water);
        simulation.RespawnPlayer(5f, 5f);
        var fluid = Assert.IsType<FluidSystem>(simulation.World.Fluid);
        TestHelpers.Run(simulation, 540);
        Assert.Equal(720, fluid.Size);

        var previousMask = new byte[simulation.World.WaterMask.Length];
        for (int interval = 0; interval < 5; interval++)
        {
            Array.Copy(simulation.World.WaterMask, previousMask, previousMask.Length);
            TestHelpers.Run(simulation, 60);
            int changed = CountChangedCells(previousMask, simulation.World.WaterMask);
            float fraction = (float)changed / previousMask.Length;
            Assert.True(fraction < 0.01f,
                $"Mask changed {changed}/{previousMask.Length} cells ({fraction:P2}) in settled interval {interval}.");
        }
    }

    [Fact]
    public void SameSeedProducesTheSameFloat32StateFor300Ticks()
    {
        static Simulation Create()
        {
            var simulation = new Simulation(0xF10A7);
            simulation.World.FillRect(60, 100, 40, 1, Materials.Stone);
            simulation.World.FillRect(70, 65, 12, 8, Materials.Water);
            simulation.RespawnPlayer(5f, 5f);
            return simulation;
        }

        var first = Create();
        var second = Create();
        for (int tick = 0; tick < 300; tick++)
        {
            if (tick == 120)
            {
                var blast = new FluidBlast(76.5f, 69.5f, 8f);
                first.World.Fluid.Blast(blast);
                second.World.Fluid.Blast(blast);
            }

            first.Step();
            second.Step();
            Assert.Equal(first.StateHash(), second.StateHash());
        }
    }

    [Fact]
    public void Conserves500ParticlesInAClosedStoneTankFor600Ticks()
    {
        var simulation = new Simulation(0x500600);
        BuildTank(simulation.World, left: 70, right: 110, top: 20, floor: 80);
        var fluid = Assert.IsType<FluidSystem>(simulation.World.Fluid);
        SpawnLattice(fluid, count: 500, columns: 20, startX: 78f, startY: 25f, spacing: 1.2f);

        for (int tick = 0; tick < 600; tick++)
        {
            fluid.Step();
            Assert.Equal(500, fluid.Size);
            Assert.True(fluid.HasOnlyFiniteState);
        }

        for (int i = 0; i < fluid.Size; i++)
        {
            fluid.GetParticleState(i, out float x, out float y, out _, out _);
            Assert.InRange(x, 70f, 110f);
            Assert.InRange(y, 20f, 80f);
        }
    }

    private static void BuildTank(World world, int left, int right, int top, int floor)
    {
        world.FillRect(left, top, 1, floor - top + 1, Materials.Stone);
        world.FillRect(right, top, 1, floor - top + 1, Materials.Stone);
        world.FillRect(left, floor, right - left + 1, 1, Materials.Stone);
    }

    private static void SpawnLattice(
        FluidSystem fluid,
        int count,
        int columns,
        float startX,
        float startY,
        float spacing)
    {
        for (int i = 0; i < count; i++)
        {
            int row = i / columns;
            int column = i - row * columns;
            float x = startX + column * spacing + ((row & 1) != 0 ? spacing * 0.5f : 0f);
            float y = startY + row * FluidParams.HEX_ROW_HEIGHT;
            fluid.Spawn(x, y);
        }
    }

    private static int CountChangedCells(byte[] first, byte[] second)
    {
        int changed = 0;
        for (int i = 0; i < first.Length; i++)
        {
            if (first[i] != second[i])
                changed++;
        }
        return changed;
    }
}
