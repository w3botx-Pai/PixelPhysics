using PixelPhysics.Sim;
using Xunit;

namespace PixelPhysics.Sim.Tests;

public class ChunkManagerTests
{
    [Fact]
    public void Versions_StartAtOne()
    {
        var chunks = new ChunkManager();
        foreach (uint v in chunks.Version)
        {
            Assert.Equal(1u, v);
        }
    }

    [Fact]
    public void EmptyWorldStep_DoesNotBumpVersions()
    {
        var sim = new Simulation(1);
        TestHelpers.Run(sim, 5);
        foreach (uint v in sim.World.Chunks.Version)
        {
            Assert.Equal(1u, v);
        }
    }

    [Fact]
    public void Paint_BumpsOnlyTheAffectedChunk_OncePerTick()
    {
        var sim = new Simulation(1);
        sim.Enqueue(SimCommand.PaintCircle(5, 5, 0, Materials.Stone, false));
        sim.Step();

        uint[] v = sim.World.Chunks.Version;
        Assert.Equal(2u, v[0]);
        for (int i = 1; i < v.Length; i++)
        {
            Assert.Equal(1u, v[i]);
        }

        sim.Step(); // la piedra es estática: no vuelve a cambiar nada
        Assert.Equal(2u, sim.World.Chunks.Version[0]);
    }

    [Fact]
    public void Sleeping_EmptyWorldFallsAsleepAfterOneTick()
    {
        var sim = new Simulation(1);
        Assert.Equal(Config.ChunkCount, sim.World.Chunks.AwakeCount());
        sim.Step();
        Assert.Equal(0, sim.World.Chunks.AwakeCount());
    }

    [Fact]
    public void InteriorCell_WakesOnlyItsOwnChunk()
    {
        var sim = new Simulation(1);
        sim.Step(); // todo dormido
        sim.World.SetCell(10, 10, Materials.Stone);

        byte[] awake = sim.World.Chunks.Awake;
        Assert.Equal(1, sim.World.Chunks.AwakeCount());
        Assert.Equal((byte)1, awake[0]);
    }

    [Fact]
    public void BorderCell_WakesNeighborChunk()
    {
        var sim = new Simulation(1);
        sim.Step();
        sim.World.SetCell(31, 10, Materials.Stone); // borde derecho del chunk 0

        byte[] awake = sim.World.Chunks.Awake;
        Assert.Equal((byte)1, awake[0]);
        Assert.Equal((byte)1, awake[1]);
        Assert.Equal(2, sim.World.Chunks.AwakeCount());
    }

    [Fact]
    public void CornerCell_WakesTheThreeDiagonalNeighbors()
    {
        var sim = new Simulation(1);
        sim.Step();
        sim.World.SetCell(31, 31, Materials.Stone); // esquina inferior derecha del chunk (0,0)

        byte[] awake = sim.World.Chunks.Awake;
        Assert.Equal((byte)1, awake[0]);
        Assert.Equal((byte)1, awake[1]);
        Assert.Equal((byte)1, awake[Config.ChunksX]);
        Assert.Equal((byte)1, awake[Config.ChunksX + 1]);
        Assert.Equal(4, sim.World.Chunks.AwakeCount());
    }
}
