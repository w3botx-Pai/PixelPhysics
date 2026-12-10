using System;
using PixelPhysics.Sim;
using Xunit;

namespace PixelPhysics.Sim.Tests;

public class WorldTests
{
    private const int W = TestHelpers.W;
    private const int H = TestHelpers.H;

    [Fact]
    public void Get_OutOfBoundsIsStone()
    {
        var world = new Simulation(1).World;
        Assert.Equal(Materials.Stone, world.Get(-1, 0));
        Assert.Equal(Materials.Stone, world.Get(0, -1));
        Assert.Equal(Materials.Stone, world.Get(W, 0));
        Assert.Equal(Materials.Stone, world.Get(0, H));
    }

    [Fact]
    public void Sand_FallsSettlesConservesMassAndSleeps()
    {
        var sim = new Simulation(1);
        sim.World.FillRect(100, 10, 20, 20, Materials.Sand);
        int initial = TestHelpers.Count(sim.World, Materials.Sand);
        Assert.Equal(400, initial);

        int used = TestHelpers.RunUntilAsleep(sim, 5000);
        Assert.True(used < 5000);                                         // se asienta y los chunks duermen
        Assert.Equal(initial, TestHelpers.Count(sim.World, Materials.Sand)); // masa conservada

        // Reposo: toda celda de arena tiene algo debajo (o es el fondo del mundo).
        byte[] g = sim.World.Grid;
        for (int y = 0; y < H - 1; y++)
        {
            for (int x = 0; x < W; x++)
            {
                if (g[y * W + x] == Materials.Sand)
                {
                    Assert.NotEqual(Materials.Empty, g[(y + 1) * W + x]);
                }
            }
        }
        Assert.True(TestHelpers.CountInRows(sim.World, Materials.Sand, H - 1, H - 1) > 0); // llegó al fondo
    }

    [Fact]
    public void Sand_DoesNotPassThroughStone()
    {
        var sim = new Simulation(2);
        sim.World.FillRect(0, 100, W, 1, Materials.Stone);
        sim.World.FillRect(60, 30, 50, 30, Materials.Sand);
        int sand = TestHelpers.Count(sim.World, Materials.Sand);

        TestHelpers.Run(sim, 1500);

        Assert.Equal(0, TestHelpers.CountInRows(sim.World, Materials.Sand, 101, H - 1));
        Assert.Equal(W, TestHelpers.Count(sim.World, Materials.Stone));
        Assert.Equal(sand, TestHelpers.Count(sim.World, Materials.Sand));
    }

    [Fact]
    public void Steam_RisesButDoesNotPassStoneCeiling()
    {
        var sim = new Simulation(3);
        sim.World.FillRect(0, 50, W, 1, Materials.Stone);
        sim.World.FillRect(100, 60, 20, 10, Materials.Steam);

        TestHelpers.Run(sim, 100);
        Assert.True(TestHelpers.CountInRows(sim.World, Materials.Steam, 51, 59) > 0); // subió

        TestHelpers.Run(sim, 500);
        Assert.Equal(0, TestHelpers.CountInRows(sim.World, Materials.Steam, 0, 50)); // no atraviesa
        Assert.Equal(W, TestHelpers.Count(sim.World, Materials.Stone));
    }

    [Fact]
    public void Fire_IgnitesWoodAndEventuallyBurnsOut()
    {
        for (ulong seed = 1; seed <= 5; seed++)
        {
            var sim = new Simulation(seed);
            sim.World.FillRect(0, 110, W, 1, Materials.Stone);
            sim.World.FillRect(100, 100, 10, 10, Materials.Wood);
            sim.World.FillRect(98, 100, 2, 10, Materials.Fire);

            bool sawEmber = false;
            for (int i = 0; i < 6000; i++)
            {
                sim.Step();
                if (!sawEmber && TestHelpers.Count(sim.World, Materials.BurningWood) > 0)
                {
                    sawEmber = true;
                }
            }

            Assert.True(sawEmber);
            Assert.True(TestHelpers.Count(sim.World, Materials.Wood) < 100);            // se consumió madera
            Assert.Equal(0, TestHelpers.Count(sim.World, Materials.Fire));
            Assert.Equal(0, TestHelpers.Count(sim.World, Materials.BurningWood));
            Assert.Equal(0, sim.World.Chunks.AwakeCount());                            // todo se apagó y duerme
            Assert.Equal(W, TestHelpers.Count(sim.World, Materials.Stone));
        }
    }

    [Fact]
    public void SameSeed_SameHash_DifferentSeed_DifferentHash()
    {
        ulong Run(ulong seed)
        {
            var sim = new Simulation(seed);
            DemoWorld.Enqueue(sim);
            sim.Enqueue(SimCommand.FillRect(214, 80, 2, 20, Materials.Fire));
            TestHelpers.Run(sim, 300);
            return sim.StateHash();
        }

        Assert.Equal(Run(7), Run(7));
        Assert.NotEqual(Run(7), Run(8));
    }

    [Fact]
    public void DemoWorld_RunsAndConservesSand()
    {
        var sim = new Simulation(1);
        DemoWorld.Enqueue(sim);
        TestHelpers.Run(sim, 400);
        Assert.Equal(1200, TestHelpers.Count(sim.World, Materials.Sand));
        // Suelo + plataformas + paredes del tanque elevado (M4).
        const int PoolStone = 10 + 10;
        Assert.Equal(Config.Width * 6 + 80 * 4 + 60 * 4 + PoolStone, TestHelpers.Count(sim.World, Materials.Stone));
    }

    [Fact]
    public void Sand_FallingOnAsh_PushesAshSidewaysFirst()
    {
        var sim = new Simulation(8);
        sim.World.FillRect(0, 101, W, 1, Materials.Stone); // apoyo
        sim.World.SetCell(51, 100, Materials.Ash);
        sim.World.SetCell(51, 99, Materials.Sand);

        sim.Step();

        // Dilatancia: la arena ocupa el hueco, la ceniza se aparta a un lado.
        Assert.Equal(Materials.Sand, sim.World.Get(51, 100));
        bool left = sim.World.Get(50, 100) == Materials.Ash;
        bool right = sim.World.Get(52, 100) == Materials.Ash;
        Assert.True(left ^ right, "La ceniza no se apartó exactamente a un lado.");
    }

    [Fact]
    public void Sand_FallingOnBlockedAsh_ExchangesVertically()
    {
        var sim = new Simulation(9);
        sim.World.FillRect(0, 101, W, 1, Materials.Stone);
        sim.World.FillRect(50, 100, 3, 1, Materials.Ash); // ambos lados bloqueados
        sim.World.SetCell(51, 99, Materials.Sand);

        sim.Step();

        Assert.Equal(Materials.Sand, sim.World.Get(51, 100));
        Assert.Equal(Materials.Ash, sim.World.Get(51, 99));
    }

    [Fact]
    public void Tick_IsAllocationFree()
    {
        var sim = new Simulation(1);
        DemoWorld.Enqueue(sim);
        sim.Enqueue(SimCommand.FillRect(150, 30, 20, 10, Materials.Steam));
        sim.Enqueue(SimCommand.FillRect(214, 80, 2, 20, Materials.Fire));

        TestHelpers.Run(sim, 120); // calentamiento: JIT, primeras ramas

        // Calienta también la ruta exacta que se mide (FillCircle + pintado). Si no, el JIT
        // por niveles puede compilar DENTRO de la medida y contabilizar sus allocations.
        for (int i = 0; i < 60; i++)
        {
            sim.Enqueue(SimCommand.PaintCircle(60 + (i % 40), 20, 2, Materials.Sand, true));
            sim.Step();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 300; i++)
        {
            sim.Enqueue(SimCommand.PaintCircle(60 + (i % 40), 20, 2, Materials.Sand, true));
            sim.Step();
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // El bucle no asigna (medido aislado: 0 bytes). En la suite completa, el JIT por
        // niveles o el runner pueden dejar una única asignación de ~128 B. Un presupuesto
        // de 1 KB para 300 ticks sigue detectando cualquier asignación POR TICK.
        Assert.InRange(allocated, 0L, 1024L);
    }
}
