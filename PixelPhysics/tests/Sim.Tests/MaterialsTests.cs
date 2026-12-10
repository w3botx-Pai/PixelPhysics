using PixelPhysics.Sim;
using Xunit;

namespace PixelPhysics.Sim.Tests;

public class MaterialsTests
{
    [Fact]
    public void Tables_HaveOneEntryPerMaterial()
    {
        Assert.Equal(Materials.Count, Materials.Kind.Length);
        Assert.Equal(Materials.Count, Materials.Density.Length);
        Assert.Equal(Materials.Count, Materials.Flags.Length);
    }

    [Fact]
    public void Powders_HavePositiveDensity()
    {
        // Invariante del camino rápido de UpdatePowder: Empty tiene densidad 0 y todo polvo > 0.
        Assert.Equal((byte)0, Materials.Density[Materials.Empty]);
        for (int m = 0; m < Materials.Count; m++)
        {
            if (Materials.Kind[m] == Materials.KindPowder)
            {
                Assert.True(Materials.Density[m] > 0);
            }
        }
    }

    [Fact]
    public void Gases_AreNeverSolid()
    {
        for (int m = 0; m < Materials.Count; m++)
        {
            if (Materials.Kind[m] == Materials.KindGas)
            {
                Assert.Equal(0, Materials.Flags[m] & Materials.FlagSolid);
            }
        }
    }

    [Fact]
    public void Water_IsStaticInGridAndLiquid()
    {
        Assert.Equal(Materials.KindStatic, Materials.Kind[Materials.Water]);
        Assert.Equal(Materials.FlagLiquid, Materials.Flags[Materials.Water] & Materials.FlagLiquid);
    }

    [Fact]
    public void Ash_IsSoftGranularAndSinks()
    {
        byte flags = Materials.Flags[Materials.Ash];
        Assert.Equal(Materials.KindPowder, Materials.Kind[Materials.Ash]);
        Assert.Equal(Materials.FlagSolid, flags & Materials.FlagSolid);
        Assert.Equal(Materials.FlagGranular, flags & Materials.FlagGranular);
        Assert.Equal(Materials.FlagSoft, flags & Materials.FlagSoft);
    }

    [Fact]
    public void Wood_IsFlammableStoneIsNot()
    {
        Assert.Equal(Materials.FlagFlammable, Materials.Flags[Materials.Wood] & Materials.FlagFlammable);
        Assert.Equal(0, Materials.Flags[Materials.Stone] & Materials.FlagFlammable);
    }
}
