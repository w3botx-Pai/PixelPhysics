namespace PixelPhysics.Sim;

/// <summary>
/// PRNG PCG32 con semilla. Toda la aleatoriedad AUTORITATIVA de la simulación sale de aquí
/// (nunca de System.Random ni de Godot), para que los tests sean reproducibles.
/// </summary>
public sealed class SimRng
{
    private const ulong Multiplier = 6364136223846793005UL;
    private const ulong Increment = 1442695040888963407UL; // impar

    private ulong _state;

    public SimRng(ulong seed)
    {
        _state = 0;
        NextUInt();
        _state += seed;
        NextUInt();
    }

    /// <summary>Estado interno completo (para snapshots y depuración).</summary>
    public ulong State
    {
        get => _state;
        set => _state = value;
    }

    public uint NextUInt()
    {
        ulong old = _state;
        _state = unchecked(old * Multiplier + Increment);
        uint xorshifted = (uint)(((old >> 18) ^ old) >> 27);
        int rot = (int)(old >> 59);
        return (xorshifted >> rot) | (xorshifted << ((-rot) & 31));
    }

    /// <summary>
    /// Entero uniforme en [minInclusive, maxExclusive). El sesgo del módulo es fijo y
    /// despreciable para los rangos pequeños que usa la simulación.
    /// </summary>
    public int Range(int minInclusive, int maxExclusive)
    {
        if (maxExclusive <= minInclusive) return minInclusive;
        uint span = (uint)(maxExclusive - minInclusive);
        return minInclusive + (int)(NextUInt() % span);
    }

    /// <summary>Moneda justa. Entero puro: nada de float en la lógica autoritativa.</summary>
    public bool NextBool() => (NextUInt() & 1u) != 0;

    /// <summary>
    /// Probabilidad numerator/denominator con enteros (p. ej. 15/1000 = 1.5%).
    /// El sesgo del módulo es despreciable para estos denominadores y, sobre todo, fijo:
    /// la misma semilla da la misma secuencia en cualquier plataforma.
    /// </summary>
    public bool Chance(int numerator, int denominator)
    {
        if (denominator <= 0 || numerator <= 0) return false;
        if (numerator >= denominator) return true;
        return NextUInt() % (uint)denominator < (uint)numerator;
    }
}
