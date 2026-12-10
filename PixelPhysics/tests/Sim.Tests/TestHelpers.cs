using PixelPhysics.Sim;

namespace PixelPhysics.Sim.Tests;

internal static class TestHelpers
{
    public const int W = Config.Width;
    public const int H = Config.Height;

    public static int Count(World world, byte material)
    {
        int n = 0;
        foreach (byte b in world.Grid)
        {
            if (b == material)
            {
                n++;
            }
        }
        return n;
    }

    public static int CountInRows(World world, byte material, int yFrom, int yTo)
    {
        int n = 0;
        for (int y = yFrom; y <= yTo; y++)
        {
            for (int x = 0; x < W; x++)
            {
                if (world.Grid[y * W + x] == material)
                {
                    n++;
                }
            }
        }
        return n;
    }

    public static void Run(Simulation sim, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            sim.Step();
        }
    }

    /// <summary>Avanza hasta que todos los chunks duermen (o se agota el límite). Devuelve los ticks usados.</summary>
    public static int RunUntilAsleep(Simulation sim, int maxTicks)
    {
        for (int i = 1; i <= maxTicks; i++)
        {
            sim.Step();
            if (sim.World.Chunks.AwakeCount() == 0)
            {
                return i;
            }
        }
        return maxTicks;
    }
}
