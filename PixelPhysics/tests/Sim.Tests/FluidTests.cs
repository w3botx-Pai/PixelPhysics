using PixelPhysics.Sim;
using Xunit;

namespace PixelPhysics.Sim.Tests;

public class FluidTests
{
    [Fact]
    public void Water_PaintSpawnsFluidParticle_NotGridCell()
    {
        var sim = new Simulation(10);
        sim.World.SetCell(50, 50, Materials.Water);

        var fluid = Assert.IsType<FluidSystem>(sim.World.Fluid);
        Assert.Equal(1, fluid.Size);
        Assert.True(sim.World.HasWater(50, 50));
        Assert.Equal(0, TestHelpers.Count(sim.World, Materials.Water));
        Assert.True(sim.World.WaterActive);
    }

    [Fact]
    public void Water_FallsAndSettlesOnTheFloor()
    {
        var sim = new Simulation(11);
        sim.World.FillRect(0, 100, Config.Width, 1, Materials.Stone);
        sim.World.FillRect(60, 55, 6, 6, Materials.Water); // 36 partículas a 45 filas del suelo

        TestHelpers.Run(sim, 150);

        var fluid = Assert.IsType<FluidSystem>(sim.World.Fluid);
        Assert.Equal(36, fluid.Size);

        int nearFloor = 0;
        int stillHigh = 0;
        for (int y = 95; y <= 99; y++)
        {
            for (int x = 0; x < Config.Width; x++)
            {
                if (sim.World.HasWater(x, y)) nearFloor++;
            }
        }
        for (int y = 55; y <= 60; y++)
        {
            for (int x = 0; x < Config.Width; x++)
            {
                if (sim.World.HasWater(x, y)) stillHigh++;
            }
        }

        Assert.True(nearFloor > 0, "El agua no llegó al suelo: la gravedad del SPH no avanza.");
        Assert.Equal(0, stillHigh);
    }

    [Fact]
    public void Fire_EvaporatesWater_AndLeavesSteam()
    {
        var sim = new Simulation(12);
        sim.World.FillRect(0, 101, Config.Width, 1, Materials.Stone);
        sim.World.SetCell(50, 100, Materials.Water);
        sim.World.SetCell(50, 99, Materials.Fire);

        sim.Step();

        var fluid = Assert.IsType<FluidSystem>(sim.World.Fluid);
        Assert.Equal(0, fluid.Size);
        Assert.Equal(Materials.Steam, sim.World.Get(50, 100));
        Assert.False(sim.World.HasWater(50, 100));
    }

    [Fact]
    public void Blast_OnWater_IsDeterministic()
    {
        ulong Run(bool explode)
        {
            var sim = new Simulation(20);
            sim.World.FillRect(0, 100, Config.Width, 1, Materials.Stone);
            sim.World.FillRect(80, 90, 20, 10, Materials.Water);
            if (explode) sim.Enqueue(SimCommand.Explode(90, 95, 8));
            TestHelpers.Run(sim, 90);
            return sim.StateHash();
        }

        Assert.Equal(Run(true), Run(true));
        Assert.NotEqual(Run(false), Run(true));
    }

    [Fact]
    public void Blast_ClampsParticleSpeedWithoutFixedPointSquareOverflow()
    {
        var sim = new Simulation(21);
        var fluid = Assert.IsType<FluidSystem>(sim.World.Fluid);
        fluid.Spawn(Fix.FromInt(100) + Fix.Half, Fix.FromInt(50) + Fix.Half);

        fluid.Blast(100, 50, 5);

        Assert.Equal(Fix.FromInt(300), fluid.MaximumParticleSpeed);
    }

    [Fact]
    public void PlayerStir_ChangesFluidState()
    {
        var sim = new Simulation(30);
        var fluid = Assert.IsType<FluidSystem>(sim.World.Fluid);
        sim.World.FillRect(90, 100, 12, 10, Materials.Water);

        ulong before = sim.StateHash();
        fluid.Stir(Fix.Zero, Fix.Zero, Fix.FromInt(Config.Width), Fix.FromInt(Config.Height),
            Fix.FromInt(50), Fix.Zero);

        Assert.NotEqual(before, sim.StateHash());
    }

    [Fact]
    public void CompressedParticles_ProducePressureAndRemainConserved()
    {
        var sim = new Simulation(31);
        var fluid = Assert.IsType<FluidSystem>(sim.World.Fluid);
        Fix x = Fix.FromInt(100) + Fix.Half;
        Fix y = Fix.FromInt(60) + Fix.Half;
        for (int i = 0; i < 12; i++)
            fluid.Spawn(x, y);

        fluid.Step();

        Assert.Equal(12, fluid.Size);
        Assert.True(sim.World.WaterActive);
        bool hasPressure = false;
        for (int py = 55; py <= 65 && !hasPressure; py++)
        {
            for (int px = 95; px <= 105; px++)
            {
                if (fluid.PressureAt(px, py) > Fix.Zero)
                {
                    hasPressure = true;
                    break;
                }
            }
        }
        Assert.True(hasPressure, "La compresión no produjo presión SPH.");
    }

    [Fact]
    public void Pbf_IsRepeatableForIdenticalRunsOnTheSameHost()
    {
        ulong Run()
        {
            var sim = new Simulation(32);
            sim.World.FillRect(70, 100, 50, 1, Materials.Stone);
            sim.World.FillRect(85, 50, 8, 5, Materials.Water);
            TestHelpers.Run(sim, 60);
            return sim.StateHash();
        }

        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void FloatPbf_IsRepeatableForSameSeedAndHost()
    {
        ulong[] Run()
        {
            var sim = new Simulation(56);
            sim.World.FillRect(0, 130, Config.Width, 5, Materials.Stone);
            sim.World.FillRect(39, 60, 1, 70, Materials.Stone);
            sim.World.FillRect(120, 60, 1, 70, Materials.Stone);
            sim.World.FillRect(40, 78, 80, 42, Materials.Water);
            sim.World.FillRect(40, 77, 47, 1, Materials.Water);
            sim.RespawnPlayer(5f, 5f);

            var hashes = new ulong[12];
            for (int tick = 0; tick < hashes.Length; tick++)
            {
                sim.Step();
                hashes[tick] = sim.StateHash();
            }
            return hashes;
        }

        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void SettledPool_RemainsCohesiveAndCalms()
    {
        var sim = new Simulation(33);
        sim.World.FillRect(0, 130, Config.Width, 5, Materials.Stone);
        sim.World.FillRect(39, 60, 1, 70, Materials.Stone);
        sim.World.FillRect(120, 60, 1, 70, Materials.Stone);
        sim.World.FillRect(40, 105, 80, 15, Materials.Water);
        sim.World.FillRect(40, 104, 52, 1, Materials.Water);
        sim.RespawnPlayer(5f, 5f);

        TestHelpers.Run(sim, 180);

        var fluid = Assert.IsType<FluidSystem>(sim.World.Fluid);
        Assert.Equal(1252, fluid.Size);
        Assert.True(fluid.MaximumParticleSpeed <= Fix.FromInt(300));
        (int maskCells, int largestComponent) = MeasureWaterMask(sim.World);
        TestHelpers.Run(sim, 180);
        (int stableMaskCells, int stableLargestComponent) = MeasureWaterMask(sim.World);
        Assert.True(maskCells >= fluid.Size, "El rasterizado perdió cobertura de partículas.");
        Assert.True(largestComponent >= maskCells * 9 / 10,
            $"El agua se fragmentó: componente mayor {largestComponent}/{maskCells} celdas.");
        Assert.Equal(1252, fluid.Size);
        Assert.True(fluid.MaximumParticleSpeed <= Fix.FromInt(80),
            $"El agua sigue demasiado agitada después de asentarse: {fluid.MaximumParticleSpeed}.");
        Assert.True(fluid.AverageParticleSpeed <= Fix.FromInt(20),
            $"La velocidad media residual es alta: {fluid.AverageParticleSpeed}.");
        Assert.True(stableMaskCells >= fluid.Size,
            "La máscara estable perdió cobertura del volumen.");
        Assert.True(stableLargestComponent >= stableMaskCells * 9 / 10,
            $"El agua perdió cohesión: componente mayor {stableLargestComponent}/{stableMaskCells} celdas.");
    }

    [Fact]
    public void WaterColumn_RemainsStableAfterSettling()
    {
        var sim = new Simulation(35);
        sim.World.FillRect(99, 30, 1, 71, Materials.Stone);
        sim.World.FillRect(112, 30, 1, 71, Materials.Stone);
        sim.World.FillRect(99, 100, 14, 1, Materials.Stone);
        sim.World.FillRect(100, 40, 12, 60, Materials.Water);
        sim.RespawnPlayer(5f, 5f);

        TestHelpers.Run(sim, 540);

        var fluid = Assert.IsType<FluidSystem>(sim.World.Fluid);
        Assert.Equal(720, fluid.Size);
        Assert.True(fluid.MaximumParticleSpeed <= Fix.FromInt(160),
            $"La columna sigue agitada: {fluid.MaximumParticleSpeed}.");
        Assert.True(fluid.AverageParticleSpeed <= Fix.FromInt(32),
            $"La velocidad media residual de la columna es alta: {fluid.AverageParticleSpeed}.");
        (int maskCells, int largestComponent) = MeasureWaterMask(sim.World);
        Assert.True(largestComponent >= maskCells * 9 / 10,
            $"La columna se fragmentó: componente mayor {largestComponent}/{maskCells} celdas.");
    }

    [Fact]
    public void DamBreak_ConservesWaterAndKeepsTheBulkConnected()
    {
        var sim = new Simulation(34);
        sim.World.FillRect(39, 70, 1, 50, Materials.Stone);
        sim.World.FillRect(120, 70, 1, 50, Materials.Stone);
        sim.World.FillRect(40, 119, 80, 1, Materials.Stone);
        sim.World.FillRect(80, 90, 1, 29, Materials.Stone);
        sim.World.FillRect(40, 105, 40, 14, Materials.Water);
        sim.RespawnPlayer(5f, 5f);

        TestHelpers.Run(sim, 180);
        var fluid = Assert.IsType<FluidSystem>(sim.World.Fluid);
        Assert.Equal(560, fluid.Size);

        for (int y = 90; y < 119; y++)
            sim.World.SetCell(80, y, Materials.Empty);
        TestHelpers.Run(sim, 180);

        Assert.Equal(560, fluid.Size);
        Assert.True(fluid.MaximumParticleSpeed <= Fix.FromInt(300));
        (int maskCells, int largestComponent) = MeasureWaterMask(sim.World);
        Assert.True(maskCells >= fluid.Size * 7 / 10,
            $"La represa perdió volumen visible: {maskCells} celdas para {fluid.Size} partículas.");
        Assert.True(largestComponent >= maskCells * 9 / 10,
            $"La represa se fragmentó: componente mayor {largestComponent}/{maskCells} celdas.");
    }

    private static (int cells, int largestComponent) MeasureWaterMask(World world)
    {
        byte[] mask = world.WaterMask;
        var visited = new bool[mask.Length];
        var queue = new int[mask.Length];
        int cells = 0;
        int largest = 0;

        for (int start = 0; start < mask.Length; start++)
        {
            if (mask[start] == 0)
                continue;
            cells++;
            if (visited[start])
                continue;

            int head = 0;
            int tail = 0;
            queue[tail++] = start;
            visited[start] = true;
            while (head < tail)
            {
                int current = queue[head++];
                int x = current % Config.Width;
                int y = current / Config.Width;
                Add(x - 1, y);
                Add(x + 1, y);
                Add(x, y - 1);
                Add(x, y + 1);
            }
            largest = Math.Max(largest, tail);

            void Add(int x, int y)
            {
                if ((uint)x >= Config.Width || (uint)y >= Config.Height)
                    return;
                int index = y * Config.Width + x;
                if (mask[index] == 0 || visited[index])
                    return;
                visited[index] = true;
                queue[tail++] = index;
            }
        }
        return (cells, largest);
    }

}
