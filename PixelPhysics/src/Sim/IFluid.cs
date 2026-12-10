namespace PixelPhysics.Sim;

/// <summary>
/// Contrato entre el autómata celular y el sistema de fluidos (SPH, M4).
/// Las consultas por celda NO van por aquí (irían por interfaz en el bucle más caliente):
/// el SPH escribe en <see cref="World.WaterMask"/> y activa <see cref="World.WaterActive"/>.
/// Esta interfaz solo cubre eventos raros y el avance del fluido.
/// </summary>
public interface IFluid
{
    void AddAt(int x, int y);
    void RemoveAt(int x, int y);
    /// <summary>Intenta evaporar agua en la celda. true si se evaporó.</summary>
    bool EvaporateAt(int x, int y);
    /// <summary>El vapor se condensa: nace una partícula de agua en (x, y), en celdas.</summary>
    void Spawn(float x, float y);
    /// <summary>Compatibilidad con consumidores Q16.16; la conversión ocurre en el borde.</summary>
    void Spawn(Fix x, Fix y);
    /// <summary>Onda de presión de una explosión: empuja y/o vaporiza el fluido dentro del radio.</summary>
    void Blast(in FluidBlast blast);
    void Blast(int cx, int cy, int radius);
    /// <summary>El jugador desplaza el agua de su AABB, transmitiéndole su velocidad.</summary>
    void Stir(float rx, float ry, float rw, float rh, float pvx, float pvy);
    void Stir(Fix rx, Fix ry, Fix rw, Fix rh, Fix pvx, Fix pvy);
    void Clear();
    /// <summary>Avanza un tick completo a la frecuencia fijada por <see cref="Config.TickRate"/>.</summary>
    void Step();
}

/// <summary>Implementación nula (tests sin fluido).</summary>
public sealed class NullFluid : IFluid
{
    public static readonly NullFluid Instance = new NullFluid();

    private NullFluid() { }

    public void AddAt(int x, int y) { }
    public void RemoveAt(int x, int y) { }
    public bool EvaporateAt(int x, int y) => false;
    public void Spawn(float x, float y) { }
    public void Spawn(Fix x, Fix y) { }
    public void Blast(in FluidBlast blast) { }
    public void Blast(int cx, int cy, int radius) { }
    public void Stir(float rx, float ry, float rw, float rh, float pvx, float pvy) { }
    public void Stir(Fix rx, Fix ry, Fix rw, Fix rh, Fix pvx, Fix pvy) { }
    public void Clear() { }
    public void Step() { }
}
