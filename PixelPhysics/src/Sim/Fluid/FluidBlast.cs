namespace PixelPhysics.Sim;

public readonly struct FluidBlast
{
    public readonly float CenterX;
    public readonly float CenterY;
    public readonly float Radius;

    public FluidBlast(float centerX, float centerY, float radius)
    {
        CenterX = centerX;
        CenterY = centerY;
        Radius = radius;
    }

    public static FluidBlast AtCellCenter(int cellX, int cellY, int radius)
        => new(cellX + 0.5f, cellY + 0.5f, radius);
}
