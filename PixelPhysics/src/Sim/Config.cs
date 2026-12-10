namespace PixelPhysics.Sim;

/// <summary>Constantes globales de la simulación.</summary>
public static class Config
{
    public const int Width = 240;
    public const int Height = 135;

    /// <summary>Tamaño de chunk = 2^ChunkShift. Debe ser potencia de 2: el código usa &gt;&gt; y &amp;.</summary>
    public const int ChunkShift = 5;
    public const int ChunkSize = 1 << ChunkShift;          // 32
    public const int ChunkMask = ChunkSize - 1;            // 31
    public const int ChunksX = (Width + ChunkSize - 1) >> ChunkShift;   // 8
    public const int ChunksY = (Height + ChunkSize - 1) >> ChunkShift;  // 5
    public const int ChunkCount = ChunksX * ChunksY;       // 40

    public const int TickRate = 30;

    /// <summary>Solo para el reloj de frontera (<see cref="TickClock"/>); la simulación usa ticks enteros.</summary>
    public const double TickSeconds = 1.0 / TickRate;
}
