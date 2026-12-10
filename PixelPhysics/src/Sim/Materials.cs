namespace PixelPhysics.Sim;

/// <summary>Materiales y tablas de propiedades, indexadas por ID de material.</summary>
public static class Materials
{
    public const byte Empty = 0;
    public const byte Stone = 1;
    public const byte Sand = 2;
    /// <summary>El agua NO vive en el grid: la gestiona el SPH. El ID existe para la vista y las herramientas.</summary>
    public const byte Water = 3;
    public const byte Wood = 4;
    public const byte Fire = 5;
    public const byte Steam = 6;
    public const byte Ash = 7;
    public const byte BurningWood = 8;
    public const int Count = 9;

    // Tipo de comportamiento: UNA sola consulta por celda en el bucle caliente.
    public const byte KindStatic = 0;   // no se procesa (Empty, Stone, Wood, Water-en-grid)
    public const byte KindPowder = 1;   // cae y se desliza (Sand, Ash)
    public const byte KindGas = 2;      // sube (Fire, Steam); pasan antes por React()
    public const byte KindBurning = 3;  // lógica propia (BurningWood)

   // Flags de gameplay
    public const byte FlagSolid = 1;      // bloquea al jugador
    public const byte FlagGranular = 2;   // granular: arena bloquea lateral; ceniza cede; se nada hacia arriba
    public const byte FlagLiquid = 4;
    public const byte FlagSoft = 8;       // la ceniza cede: hundimiento leve
    public const byte FlagFlammable = 16; // puede arder si el fuego lo toca

    //                                           EMP STO SAN WAT WOO FIR STE ASH BUR
    public static readonly byte[] Kind    = {     0,  0,  1,  0,  0,  2,  2,  1,  3 };
    public static readonly byte[] Density = {     0,100, 60, 30,100,  1,  2, 50,100 };
    public static readonly byte[] Flags   = {     0,  1,  3,  4, 17,  0,  0, 11, 17 };
    // Nota: ASH = Solid | Granular | Soft (11); WOOD y EMBER son inflamables (17).
    private static readonly string[] Names =
    {
        "EMPTY", "STONE", "SAND", "WATER", "WOOD", "FIRE", "STEAM", "ASH", "EMBER",
    };

    public static string Name(byte material) => material < Names.Length ? Names[material] : "?";
}
