using System;
using PixelPhysics.Sim;
using Xunit;

namespace PixelPhysics.Sim.Tests;

public class ExplosionTests
{
    [Fact]
    public void Explode_DestroysEverythingInRadius_AndLeavesOutsideIntact()
    {
        var sim = new Simulation(1);
        sim.World.FillRect(40, 40, 20, 20, Materials.Stone);
        int initialStone = TestHelpers.Count(sim.World, Materials.Stone);

        sim.World.Explode(50, 50, 5);

        // El centro (intensidad 1.0) queda en fuego.
        Assert.Equal(Materials.Fire, sim.World.Get(50, 50));

        // El radio es inclusivo: distancia 5 también se destruye.
        Assert.NotEqual(Materials.Stone, sim.World.Get(45, 50));
        Assert.NotEqual(Materials.Stone, sim.World.Get(55, 50));

        // Fuera del radio, la piedra no se toca.
        Assert.Equal(Materials.Stone, sim.World.Get(44, 50));
        Assert.Equal(Materials.Stone, sim.World.Get(56, 50));

        Assert.True(TestHelpers.Count(sim.World, Materials.Stone) < initialStone);
    }

    [Fact]
    public void Explode_NeverTurnsStoneIntoSand()
    {
        var sim = new Simulation(1);
        sim.World.FillRect(40, 40, 20, 20, Materials.Stone);

        sim.World.Explode(50, 50, 10);

        // Prohibido: la explosión es destructiva y cinética, no alquimia.
        Assert.Equal(0, TestHelpers.Count(sim.World, Materials.Sand));

        // El escombro conserva el material original.
        Assert.True(sim.World.ParticleCount > 0);
        for (int i = 0; i < sim.World.ParticleCount; i++)
        {
            Assert.Equal(Materials.Stone, sim.World.Particles[i].Material);
        }
    }

    [Fact]
    public void Explode_DebrisFallsBouncesAndReinserts()
    {
        var sim = new Simulation(1);
        sim.World.FillRect(0, 100, Config.Width, 1, Materials.Stone); // suelo
        sim.World.FillRect(50, 90, 10, 10, Materials.Sand);           // montaña
        int sandBefore = TestHelpers.Count(sim.World, Materials.Sand);

        sim.World.Explode(55, 95, 3);
        Assert.True(sim.World.ParticleCount > 0);

        TestHelpers.Run(sim, 300);

        Assert.Equal(0, sim.World.ParticleCount);
        // La masa de arena destruida vuelve al grid como escombro (nada de arena infinita).
        Assert.InRange(TestHelpers.Count(sim.World, Materials.Sand), 1, sandBefore);
    }

    [Fact]
    public void Explode_MarksAffectedChunksDirtyAndWakesThem()
    {
        var sim = new Simulation(1);
        sim.World.FillRect(40, 40, 20, 20, Materials.Stone);
        TestHelpers.Run(sim, 2); // los chunks se duermen

        uint[] before = (uint[])sim.World.Chunks.Version.Clone();
        int awakeBefore = sim.World.Chunks.AwakeCount();
        Assert.Equal(0, awakeBefore);

        sim.Enqueue(SimCommand.Explode(50, 50, 5));
        sim.Step();

        bool anyVersionChanged = false;
        for (int i = 0; i < before.Length; i++)
        {
            if (sim.World.Chunks.Version[i] != before[i]) anyVersionChanged = true;
        }
        Assert.True(anyVersionChanged, "La explosión no invalidó ningún chunk: el renderer no la vería.");
        Assert.True(sim.World.Chunks.AwakeCount() > 0, "La explosión no despertó ningún chunk.");
    }

    [Fact]
    public void Explode_IsDeterministic()
    {
        ulong Run()
        {
            var sim = new Simulation(123);
            sim.World.FillRect(10, 40, 40, 40, Materials.Stone);
            sim.World.FillRect(30, 60, 20, 20, Materials.Wood);
            sim.Enqueue(SimCommand.Explode(30, 60, 14));
            TestHelpers.Run(sim, 120);
            return sim.StateHash();
        }

        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void Explode_AtWorldEdgeWithNearbyWater_RemainsDeterministic()
    {
        ulong Run()
        {
            var sim = new Simulation(456);
            sim.World.FillRect(0, 0, 16, 16, Materials.Stone);
            for (int y = 0; y < 9; y++)
            for (int x = 16; x < 24; x++)
                sim.World.Fluid.Spawn(Fix.FromInt(x) + Fix.Half, Fix.FromInt(y) + Fix.Half);

            sim.World.Explode(0, 0, 14);
            return sim.StateHash();
        }

        Assert.Equal(Run(), Run());
    }
}
