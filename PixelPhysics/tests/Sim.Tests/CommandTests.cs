using System;
using PixelPhysics.Sim;
using Xunit;

namespace PixelPhysics.Sim.Tests;

public class CommandTests
{
    [Fact]
    public void Commands_AreAppliedAtTickStart_NotAtEnqueue()
    {
        var sim = new Simulation(1);
        sim.Enqueue(SimCommand.PaintCircle(50, 50, 0, Materials.Stone, false));
        Assert.Equal(Materials.Empty, sim.World.Grid[50 * Config.Width + 50]);
        sim.Step();
        Assert.Equal(Materials.Stone, sim.World.Grid[50 * Config.Width + 50]);
    }

    [Fact]
    public void Place_OnlyEmpty_DoesNotOverwrite_ButOverwriteDoes()
    {
        var sim = new Simulation(1);
        sim.World.SetCell(50, 50, Materials.Stone);

        sim.Enqueue(SimCommand.PaintCircle(50, 50, 2, Materials.Wood, true));
        sim.Step();
        Assert.Equal(Materials.Stone, sim.World.Get(50, 50));
        Assert.Equal(Materials.Wood, sim.World.Get(51, 50));

        sim.Enqueue(SimCommand.PaintCircle(50, 50, 2, Materials.Wood, false));
        sim.Step();
        Assert.Equal(Materials.Wood, sim.World.Get(50, 50));
    }

    [Fact]
    public void Erase_ClearsCells()
    {
        var sim = new Simulation(1);
        sim.World.FillRect(40, 40, 10, 10, Materials.Stone);
        sim.Enqueue(SimCommand.PaintCircle(45, 45, 3, Materials.Empty, true));
        sim.Step();
        Assert.Equal(Materials.Empty, sim.World.Get(45, 45));
        Assert.Equal(Materials.Stone, sim.World.Get(40, 40));
    }

    [Fact]
    public void Water_NeverEntersTheGrid()
    {
        var sim = new Simulation(1);
        sim.World.SetCell(30, 30, Materials.Stone);
        sim.Enqueue(SimCommand.PaintCircle(30, 30, 3, Materials.Water, false));
        sim.Step();
        Assert.Equal(0, TestHelpers.Count(sim.World, Materials.Water));
        Assert.Equal(Materials.Empty, sim.World.Get(30, 30)); // el agua desaloja la celda y la delega al SPH
    }

    [Fact]
    public void OutOfBoundsPaint_IsIgnored()
    {
        var sim = new Simulation(1);
        sim.Enqueue(SimCommand.PaintCircle(-5, -5, 3, Materials.Stone, false));
        sim.Enqueue(SimCommand.PaintCircle(500, 500, 3, Materials.Stone, false));
        sim.Enqueue(SimCommand.FillRect(-10, -10, 15, 15, Materials.Stone));
        sim.Step();
        Assert.True(TestHelpers.Count(sim.World, Materials.Stone) > 0); // lo que cae dentro (0..4) sí se pinta
    }

    [Fact]
    public void ClearCommand_EmptiesTheWorld()
    {
        var sim = new Simulation(1);
        DemoWorld.Enqueue(sim);
        TestHelpers.Run(sim, 10);
        sim.Enqueue(SimCommand.Clear());
        sim.Step();
        Assert.Equal(0, TestHelpers.Count(sim.World, Materials.Stone));
        Assert.Equal(0, TestHelpers.Count(sim.World, Materials.Sand));
    }

    [Fact]
    public void QueueGrowsBeyondInitialCapacity()
    {
        var sim = new Simulation(1);
        for (int i = 0; i < 1000; i++)
        {
            sim.Enqueue(SimCommand.PaintCircle(i % Config.Width, 10, 0, Materials.Stone, false));
        }
        sim.Step();
        Assert.Equal(Config.Width, TestHelpers.CountInRows(sim.World, Materials.Stone, 10, 10));
    }
}
