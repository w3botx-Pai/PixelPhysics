using Xunit;

namespace PixelPhysics.Sim.Tests;

public class SimRngTests
{
    [Fact]
    public void SameSeed_ProducesSameSequence()
    {
        var a = new SimRng(0x1234_5678_9ABC_DEF0UL);
        var b = new SimRng(0x1234_5678_9ABC_DEF0UL);
        for (int i = 0; i < 256; i++)
        {
            Assert.Equal(a.NextUInt(), b.NextUInt());
        }
    }

    [Fact]
    public void State_RestoresSequence()
    {
        var rng = new SimRng(7);
        for (int i = 0; i < 17; i++) rng.NextUInt();

        ulong saved = rng.State;
        uint expected = rng.NextUInt();

        rng.State = saved;
        Assert.Equal(expected, rng.NextUInt());
    }

    [Fact]
    public void Chance_Extremes_DoNotConsumeRng()
    {
        var rng = new SimRng(99);
        Assert.False(rng.Chance(0, 100));
        Assert.True(rng.Chance(100, 100));
        Assert.False(rng.Chance(5, 0));

        // Si los extremos consumieran estado, esto no coincidiría con un PRNG intacto.
        Assert.Equal(new SimRng(99).NextUInt(), rng.NextUInt());
    }

    [Fact]
    public void Chance_ApproximatesRequestedRatio()
    {
        const int samples = 200_000;
        const int successes = 15; // 1,5 %
        const int total = 1000;

        var rng = new SimRng(0xC0FFEE);
        int hits = 0;
        for (int i = 0; i < samples; i++)
        {
            if (rng.Chance(successes, total)) hits++;
        }

        // Tolerancia amplia (±0,25 puntos porcentuales) para no ser frágil con otra semilla.
        Assert.InRange(hits, samples * 12 / 1000, samples * 18 / 1000);
    }

    [Fact]
    public void NextBool_IsBalanced()
    {
        var rng = new SimRng(0xBEEF);
        int heads = 0;
        for (int i = 0; i < 100_000; i++)
        {
            if (rng.NextBool()) heads++;
        }
        Assert.InRange(heads, 49_000, 51_000);
    }
}
