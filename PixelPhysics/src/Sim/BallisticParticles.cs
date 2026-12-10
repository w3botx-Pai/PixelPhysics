namespace PixelPhysics.Sim;

/// <summary>
/// Escombro balístico de una explosión. Vive fuera del grid mientras vuela; al chocar o agotar su
/// vida se reinserta en la primera celda libre (la de arriba si el impacto fue contra un sólido).
/// Posición y velocidad en Q16.16: es estado autoritativo.
/// </summary>
public struct BallisticParticle
{
    public Fix X;
    public Fix Y;
    public Fix VelX;
    public Fix VelY;
    public byte Material;
    /// <summary>Ticks de vida restantes. A 30 Hz, 90 ticks = 3 s.</summary>
    public int Life;
    /// <summary>Rebotes consumidos; a partir de 3 pierde el impulso y se reinserta.</summary>
    public byte Bounces;
}
