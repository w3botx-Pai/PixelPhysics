namespace PixelPhysics.Sim;

/// <summary>
/// Acumulador de tiempo fijo: convierte el tiempo de frame (variable) en un número de ticks.
/// Es un BORDE: aquí se admite double (reloj del SO); el estado autoritativo solo avanza en ticks
/// enteros de <see cref="Config.TickRate"/> y nunca guarda float/double.
///
/// POLÍTICA DE ATRASO: si un frame se alarga demasiado se DESCARTA el atraso (la simulación va más
/// lenta durante ese rato) en lugar de recuperar sin límite, que provocaría la "espiral de la muerte"
/// (más lag → más ticks por frame → más lag). El servidor autoritativo manda; si la predicción local
/// se retrasa, el cliente se reconcilia con el siguiente snapshot.
/// </summary>
public sealed class TickClock
{
    private double _accumulator;

    public int MaxTicksPerUpdate { get; }

    public TickClock(int maxTicksPerUpdate = 3)
    {
        MaxTicksPerUpdate = maxTicksPerUpdate;
    }

    /// <summary>Número de ticks que hay que ejecutar ahora.</summary>
    public int Consume(double deltaSeconds)
    {
        _accumulator += deltaSeconds;
        int ticks = 0;
        while (_accumulator >= Config.TickSeconds && ticks < MaxTicksPerUpdate)
        {
            _accumulator -= Config.TickSeconds;
            ticks++;
        }
        if (_accumulator >= Config.TickSeconds)
        {
            _accumulator = 0.0;
        }
        return ticks;
    }
}
