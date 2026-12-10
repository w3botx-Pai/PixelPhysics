using PixelPhysics.Sim;
using Xunit;

namespace PixelPhysics.Sim.Tests;

public class TickClockTests
{
    [Fact]
    public void AccumulatesPartialFrames()
    {
        var clock = new TickClock();
        Assert.Equal(0, clock.Consume(0.01));
        Assert.Equal(0, clock.Consume(0.01));
        Assert.Equal(0, clock.Consume(0.01));
        Assert.Equal(1, clock.Consume(0.01)); // 0.04 s > un tick (0.0333 s)
    }

    [Fact]
    public void ExactTickDuration_GivesOneTick()
    {
        var clock = new TickClock();
        Assert.Equal(1, clock.Consume(Config.TickSeconds));
    }

    [Fact]
    public void LongFrame_IsCappedAndTheBacklogIsDropped()
    {
        var clock = new TickClock(3);
        Assert.Equal(3, clock.Consume(1.0));
        Assert.Equal(0, clock.Consume(0.0)); // no queda atraso acumulado
    }

    [Fact]
    public void SixtyFpsFrames_ProduceHalfAsManyTicks()
    {
        var clock = new TickClock();
        int ticks = 0;
        for (int i = 0; i < 600; i++)
        {
            ticks += clock.Consume(1.0 / 60.0);
        }
        Assert.Equal(300, ticks); // 10 s a 60 fps = 300 ticks a 30 Hz
    }
}
