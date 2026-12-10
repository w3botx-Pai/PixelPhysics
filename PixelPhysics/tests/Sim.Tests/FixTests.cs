using PixelPhysics.Sim;
using Xunit;

namespace PixelPhysics.Sim.Tests;

public class FixTests
{
    [Fact]
    public void Arithmetic_IsExactForDyadicValues()
    {
        Fix a = Fix.FromFloat(1.5f);
        Fix b = Fix.FromFloat(0.25f);

        Assert.Equal(1.75f, (a + b).ToFloat());
        Assert.Equal(1.25f, (a - b).ToFloat());
        Assert.Equal(0.375f, (a * b).ToFloat());
        Assert.Equal(6f, (a / b).ToFloat());
    }

    [Fact]
    public void FloorToInt_WorksForNegativeValues()
    {
        Assert.Equal(2, Fix.FromFloat(2.75f).FloorToInt());
        Assert.Equal(-3, Fix.FromFloat(-2.25f).FloorToInt());
    }

    [Fact]
    public void Sqrt_IsDeterministicAndAccurate()
    {
        for (int i = 0; i <= 1000; i++)
        {
            Fix v = Fix.FromInt(i);
            Fix s = Fix.Sqrt(v);
            Fix next = new Fix(s.Raw + 1);
            long vRaw = (long)v.Raw << Fix.FractionBits;
            Assert.True((long)s.Raw * s.Raw <= vRaw, $"sqrt({i}) se pasó por abajo: {s}");
            Assert.True((long)next.Raw * next.Raw > vRaw, $"sqrt({i}) se pasó por arriba: {s}");
            if (i > 0)
            {
                Assert.Equal(System.Math.Sqrt(i), s.ToFloat(), 2);
            }
        }

        Assert.Equal(3f, Fix.Sqrt(Fix.FromInt(9)).ToFloat(), 3);
        Assert.Equal(0f, Fix.Sqrt(Fix.Zero).ToFloat());
    }

    [Fact]
    public void Sqrt_FitsWhereFloatWouldRound()
    {
        // 2.4^2 = 5.76; la raíz debe volver a 2.4 con precisión sub-milésima.
        Fix s = Fix.Sqrt(Fix.FromFloat(5.76f));
        Assert.Equal(2.4f, s.ToFloat(), 3);
    }

    [Fact]
    public void State_IsAStableIntegerHash()
    {
        Fix a = Fix.FromRatio(1, 3);
        Fix b = Fix.FromRatio(1, 3);
        Assert.Equal(a.Raw, b.Raw);
        Assert.Equal(a.Hash, b.Hash);
    }
}
