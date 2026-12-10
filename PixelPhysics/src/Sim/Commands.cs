namespace PixelPhysics.Sim;

public enum CommandKind : byte
{
    PaintCircle = 1,
    FillRect = 2,
    Clear = 3,
    Explode = 4,
}

/// <summary>
/// Orden externa a la simulación. Se encola con <see cref="Simulation.Enqueue"/> y se aplica
/// al INICIO del siguiente tick, nunca a mitad de él. Es la única vía de entrada al mundo
/// (en multijugador, los clientes enviarán estos mismos comandos al servidor).
/// </summary>
public readonly struct SimCommand
{
    public readonly CommandKind Kind;
    public readonly short X;
    public readonly short Y;
    /// <summary>PaintCircle: radio. FillRect: ancho. Explode: radio.</summary>
    public readonly short A;
    /// <summary>FillRect: alto.</summary>
    public readonly short B;
    public readonly byte Material;
    public readonly bool OnlyEmpty;

    private SimCommand(CommandKind kind, int x, int y, int a, int b, byte material, bool onlyEmpty)
    {
        Kind = kind;
        X = (short)x;
        Y = (short)y;
        A = (short)a;
        B = (short)b;
        Material = material;
        OnlyEmpty = onlyEmpty;
    }

    public static SimCommand PaintCircle(int x, int y, int radius, byte material, bool onlyEmpty)
        => new SimCommand(CommandKind.PaintCircle, x, y, radius, 0, material, onlyEmpty);

    public static SimCommand FillRect(int x, int y, int w, int h, byte material)
        => new SimCommand(CommandKind.FillRect, x, y, w, h, material, false);

    public static SimCommand Clear()
        => new SimCommand(CommandKind.Clear, 0, 0, 0, 0, 0, false);

    public static SimCommand Explode(int x, int y, int radius)
        => new SimCommand(CommandKind.Explode, x, y, radius, 0, 0, false);
}