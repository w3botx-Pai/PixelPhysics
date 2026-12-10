using System;

namespace PixelPhysics.Sim;

/// <summary>
/// Fachada de la simulación. Punto de entrada único: encolar comandos, avanzar ticks con la
/// entrada del jugador de ese tick, leer la vista. Un solo hilo; sin referencias a Godot.
/// </summary>
public sealed class Simulation
{
    /// <summary>Semilla reproducible de conveniencia cuando no se proporciona una semilla.</summary>
    public const ulong DefaultSeed = 0xC0FFEEUL;

    private SimCommand[] _queue = new SimCommand[256];
    private int _queued;

    public World World { get; }

    /// <summary>El jugador es parte del estado autoritativo: se simula y se hashea con el mundo.</summary>
    public PlayerBody Player { get; }

    public IWorldView View => World;

    /// <summary>Número de ticks ejecutados.</summary>
    public long Tick { get; private set; }

    public Simulation(ulong seed = DefaultSeed)
    {
        World = new World(new SimRng(seed));
        Player = new PlayerBody(Config.Width * 0.5f, 5f);
    }

    public void Enqueue(in SimCommand command)
    {
        if (_queued == _queue.Length)
        {
            Array.Resize(ref _queue, _queue.Length * 2);
        }
        _queue[_queued++] = command;
    }

    /// <summary>Un tick sin entrada (tests, mundo en reposo).</summary>
    public void Step() => Step(PlayerInput.None);

    /// <summary>Un tick: aplica los comandos pendientes y avanza mundo + jugador.</summary>
    public void Step(in PlayerInput input)
    {
        ApplyCommands();
        World.Step();
        Player.Step(World, input);
        Tick++;
    }

    public void RespawnPlayer(float x, float y) => Player.Respawn(x, y);

    private void ApplyCommands()
    {
        for (int i = 0; i < _queued; i++)
        {
            ref readonly SimCommand c = ref _queue[i];
            switch (c.Kind)
            {
                case CommandKind.PaintCircle:
                    World.FillCircle(c.X, c.Y, c.A, c.Material, c.OnlyEmpty);
                    break;
                case CommandKind.FillRect:
                    World.FillRect(c.X, c.Y, c.A, c.B, c.Material);
                    break;
                case CommandKind.Clear:
                    World.Clear();
                    break;
                case CommandKind.Explode:
                    World.Explode(c.X, c.Y, c.A);
                    break;
            }
        }
        _queued = 0;
    }

    /// <summary>
    /// Hash FNV-1a de TODO el estado que influye en ticks futuros: grid, fluido, partículas,
    /// chunks (despiertos y versiones), RNG y jugador. La igualdad Float32 del fluido está
    /// garantizada solo para el mismo host/arquitectura/semilla, no entre plataformas.
    /// </summary>
    public ulong StateHash()
    {
        ulong h = 14695981039346656037UL;

        h = Mix(h, (ulong)Tick);
        h = Mix(h, World.Rng.State);
        h = Mix(h, World.WaterActive ? 1UL : 0UL);

        foreach (byte b in World.Grid) h = Mix(h, b);
        foreach (byte b in World.WaterMask) h = Mix(h, b);
        if (World.Fluid is FluidSystem fluid) h = Mix(h, fluid.StateHash);

        // Comandos pendientes: también deciden el próximo tick.
        h = Mix(h, (ulong)_queued);
        for (int i = 0; i < _queued; i++)
        {
            ref readonly SimCommand c = ref _queue[i];
            h = Mix(h, (byte)c.Kind);
            h = Mix(h, (ulong)(ushort)c.X);
            h = Mix(h, (ulong)(ushort)c.Y);
            h = Mix(h, (ulong)(ushort)c.A);
            h = Mix(h, (ulong)(ushort)c.B);
            h = Mix(h, c.Material);
            h = Mix(h, c.OnlyEmpty ? 1UL : 0UL);
        }
        foreach (byte b in World.Chunks.Awake) h = Mix(h, b);
        foreach (byte b in World.Chunks.NextAwake) h = Mix(h, b);
        foreach (uint v in World.Chunks.Version) h = Mix(h, v);

        for (int i = 0; i < World.ParticleCount; i++)
        {
            ref readonly BallisticParticle p = ref World.Particles[i];
            h = Mix(h, p.Material);
            h = Mix(h, (ulong)p.Life);
            h = Mix(h, p.Bounces);
            h = Mix(h, p.X.Hash);
            h = Mix(h, p.Y.Hash);
            h = Mix(h, p.VelX.Hash);
            h = Mix(h, p.VelY.Hash);
        }

        h = Mix(h, Player.XFix.Hash);
        h = Mix(h, Player.YFix.Hash);
        h = Mix(h, Player.VelXFix.Hash);
        h = Mix(h, Player.VelYFix.Hash);
        h = Mix(h, Player.IsGrounded ? 1UL : 0UL);
        h = Mix(h, Player.IsBuried ? 1UL : 0UL);
        h = Mix(h, Player.IsInSoftMaterial ? 1UL : 0UL);
        h = Mix(h, (ulong)Player.CoyoteTimer);
        h = Mix(h, (ulong)Player.JumpBuffer);
        h = Mix(h, Player.JumpHeld ? 1UL : 0UL);

        return h;
    }

    private static ulong Mix(ulong h, ulong value)
        => unchecked((h ^ value) * 1099511628211UL);
}
