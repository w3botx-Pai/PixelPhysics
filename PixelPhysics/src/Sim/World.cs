using System;
using System.Diagnostics;

namespace PixelPhysics.Sim;

public sealed class World : IWorldView, IParticleReceiver
{
    private const int W = Config.Width;
    private const int H = Config.Height;
    private const int CW = Config.ChunksX;
    private const int CH = Config.ChunksY;
    private const int Shift = Config.ChunkShift;
    private const int ChunkSize = Config.ChunkSize;

    private static readonly int[] Dir4X = { 0, -1, 1, 0 };
    private static readonly int[] Dir4Y = { -1, 0, 0, 1 };

    // Ocho direcciones unitarias aproximadas para el escombro del centro de la explosión,
    // donde el vector radial es cero y hace falta una dirección determinista.
    private static readonly Fix[] OctX =
    {
        Fix.One, Fix.FromRatio(7071, 10000), Fix.Zero, Fix.FromRatio(-7071, 10000),
        -Fix.One, Fix.FromRatio(-7071, 10000), Fix.Zero, Fix.FromRatio(7071, 10000),
    };
    private static readonly Fix[] OctY =
    {
        Fix.Zero, Fix.FromRatio(7071, 10000), Fix.One, Fix.FromRatio(7071, 10000),
        Fix.Zero, Fix.FromRatio(-7071, 10000), -Fix.One, Fix.FromRatio(-7071, 10000),
    };

    public byte[] Grid { get; private set; } = new byte[W * H];

    private byte[] _next = new byte[W * H];
    private readonly byte[] _moved = new byte[W * H];

    public ChunkManager Chunks { get; } = new ChunkManager();
    public SimRng Rng { get; }

    public byte[] WaterMask { get; } = new byte[W * H];
    public bool WaterActive { get; set; }
    public IFluid Fluid { get; }
    public bool CaptureExplosionPerformanceMetrics { get; set; }
    public long LastExplosionTotalStopwatchTicks { get; private set; }
    public long LastExplosionGridPhaseStopwatchTicks { get; private set; }
    public long LastExplosionFluidPhaseStopwatchTicks { get; private set; }
    public long LastExplosionCellsVisited { get; private set; }
    public long LastExplosionGridMutations { get; private set; }

    public readonly BallisticParticle[] Particles = new BallisticParticle[3000];
    public int ParticleCount { get; private set; }

    public World(SimRng rng)
    {
        Rng = rng;
        // El SPH Float32 es autoritativo: el agua no vive en el grid.
        Fluid = new FluidSystem(this);
    }

    public void OnFluidParticleAdded(int x, int y)
        => Chunks.Paint(x, y);

    public void OnFluidMaskCellChanged(int x, int y)
        => Chunks.Touch(x, y);

    byte[] IWorldView.Cells => Grid;
    uint[] IWorldView.ChunkVersions => Chunks.Version;
    BallisticParticle[] IWorldView.Particles => Particles;
    int IWorldView.ParticleCount => ParticleCount;

    public byte Get(int x, int y)
    {
        if ((uint)x >= W || (uint)y >= H) return Materials.Stone;
        return Grid[y * W + x];
    }

    /// <summary>¿Hay agua del SPH en esta celda? (la máscara la escribe el fluido).</summary>
    public bool HasWater(int x, int y)
        => WaterActive && (uint)x < W && (uint)y < H && WaterMask[y * W + x] != 0;

    public void SetCell(int x, int y, byte mat)
    {
        if ((uint)x >= W || (uint)y >= H) return;
        int i = y * W + x;
        if (mat == Materials.Water)
        {
            if (Grid[i] != Materials.Empty)
            {
                byte previous = Grid[i];
                Grid[i] = Materials.Empty;
                NotifyFluidSolidChange(x, y, previous, Materials.Empty);
                Chunks.Paint(x, y);
            }
            Fluid.AddAt(x, y);
            return;
        }
        if (mat == Materials.Empty) Fluid.RemoveAt(x, y);
        if (Grid[i] == mat) return;
        byte oldMaterial = Grid[i];
        Grid[i] = mat;
        NotifyFluidSolidChange(x, y, oldMaterial, mat);
        Chunks.Paint(x, y);
    }

    public void FillRect(int x, int y, int w, int h, byte mat)
    {
        for (int yy = y; yy < y + h; yy++)
            for (int xx = x; xx < x + w; xx++)
                SetCell(xx, yy, mat);
    }

    public void FillCircle(int cx, int cy, int r, byte mat, bool onlyEmpty)
    {
        int r2 = r * r;
        for (int dy = -r; dy <= r; dy++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                if (dx * dx + dy * dy > r2) continue;
                int x = cx + dx, y = cy + dy;
                if ((uint)x >= W || (uint)y >= H) continue;
                if (onlyEmpty && mat != Materials.Empty && Grid[y * W + x] != Materials.Empty) continue;
                SetCell(x, y, mat);
            }
        }
    }

    public void Clear()
    {
        Array.Clear(Grid);
        Array.Clear(_next);
        Array.Clear(_moved);
        Array.Clear(WaterMask);
        ParticleCount = 0;
        Fluid.Clear();
        Chunks.WakeAll();
        Chunks.MarkAllChanged();
    }

    // ============================================================
    // EXPLOSIÓN (destructiva y cinética; sin conversiones mágicas)
    // ============================================================
    public void Explode(int cx, int cy, int radius)
    {
        bool captureMetrics = CaptureExplosionPerformanceMetrics;
        long totalStart = captureMetrics ? Stopwatch.GetTimestamp() : 0;
        if (captureMetrics)
        {
            LastExplosionTotalStopwatchTicks = 0;
            LastExplosionGridPhaseStopwatchTicks = 0;
            LastExplosionFluidPhaseStopwatchTicks = 0;
            LastExplosionCellsVisited = 0;
            LastExplosionGridMutations = 0;
            if (Fluid is FluidSystem fluidSystem)
                fluidSystem.ResetExplosionPerformanceMetrics();
        }
        if (radius <= 0) return;
        int r2 = radius * radius;
        Fix invR = Fix.One / Fix.FromInt(radius);
        Fix coreThreshold = Fix.FromRatio(3, 5); // 0.6
        long gridPhaseStart = captureMetrics ? Stopwatch.GetTimestamp() : 0;

        // FASE 1: destrucción. Todo bloque dentro del radio (excepto agua) desaparece.
        // El núcleo (intensidad > 0.6) queda convertido en fuego. Cero RNG: el mismo
        // mundo y el mismo comando producen exactamente el mismo resultado.
        for (int dy = -radius; dy <= radius; dy++)
        {
            int y = cy + dy;
            if ((uint)y >= H) continue;
            for (int dx = -radius; dx <= radius; dx++)
            {
                int d2 = dx * dx + dy * dy;
                if (d2 > r2) continue;
                int x = cx + dx;
                if ((uint)x >= W) continue;

                int i = y * W + x;
                if (captureMetrics)
                    LastExplosionCellsVisited++;
                // El agua vive en el SPH: no se toca como celda sólida.
                if (WaterActive && WaterMask[i] != 0) continue;
                byte mat = Grid[i];
                if (mat == Materials.Water) continue;

                Fix d = Fix.Sqrt(Fix.FromInt(d2));
                Fix intensity = Fix.One - d * invR;
                bool core = intensity > coreThreshold;

                if (mat != Materials.Empty)
                {
                    // Escombro: conserva el material original (piedra -> piedra).
                    if (ParticleCount < Particles.Length && Materials.Kind[mat] != Materials.KindGas)
                    {
                        Fix nx;
                        Fix ny;
                        if (d.Raw > Fix.Half.Raw)
                        {
                            nx = Fix.FromInt(dx) / d;
                            ny = Fix.FromInt(dy) / d;
                        }
                        else
                        {
                            int a = Rng.Range(0, 8);
                            nx = OctX[a];
                            ny = OctY[a];
                        }

                        // Rompe la simetría radial: componente tangencial y velocidad variables.
                        Fix tangent = Fix.FromRatio(Rng.Range(0, 351), 1000); // 0..0.35
                        if (!Rng.NextBool()) tangent = -tangent;
                        Fix tx = -ny;
                        Fix ty = nx;
                        nx += tx * tangent;
                        ny += ty * tangent;

                        // La masa importa: piedra/madera salen más lentas que arena/ceniza.
                        Fix mass = Fix.FromRatio(120 - Materials.Density[mat] / 2, 100);
                        Fix speed = (Fix.FromInt(100) + intensity * Fix.FromInt(400)) * mass
                            * Fix.FromRatio(Rng.Range(80, 121), 100);

                        Fix ox = Fix.FromRatio(Rng.Range(-250, 251), 1000);
                        Fix oy = Fix.FromRatio(Rng.Range(-250, 251), 1000);

                        Particles[ParticleCount++] = new BallisticParticle
                        {
                            X = Fix.FromInt(x) + Fix.Half + ox,
                            Y = Fix.FromInt(y) + Fix.Half + oy,
                            VelX = nx * speed,
                            VelY = ny * speed,
                            Material = mat,
                            Life = 90,
                            Bounces = 0,
                        };
                    }
                    byte result = core ? Materials.Fire : Materials.Empty;
                    if (captureMetrics && Grid[i] != result)
                        LastExplosionGridMutations++;
                    SetCell(x, y, result);
                }
                else if (core)
                {
                    if (captureMetrics && Grid[i] != Materials.Fire)
                        LastExplosionGridMutations++;
                    SetCell(x, y, Materials.Fire);
                }
            }
        }
        if (captureMetrics)
            LastExplosionGridPhaseStopwatchTicks = Stopwatch.GetTimestamp() - gridPhaseStart;

        // FASE 2: onda de presión sobre el fluido autoritativo.
        long fluidPhaseStart = captureMetrics ? Stopwatch.GetTimestamp() : 0;
        Fluid.Blast(FluidBlast.AtCellCenter(cx, cy, radius));
        if (captureMetrics)
        {
            long end = Stopwatch.GetTimestamp();
            LastExplosionFluidPhaseStopwatchTicks = end - fluidPhaseStart;
            LastExplosionTotalStopwatchTicks = end - totalStart;
        }
    }

    public void Step()
    {
        Array.Copy(Grid, _next, Grid.Length);
        Array.Clear(_moved);

        byte[] g = Grid;
        byte[] moved = _moved;
        byte[] kinds = Materials.Kind;
        byte[] awake = Chunks.Awake;

        for (int cy = CH - 1; cy >= 0; cy--)
        {
            int y0 = cy << Shift;
            int y1 = Math.Min(y0 + ChunkSize, H);
            for (int cx = 0; cx < CW; cx++)
            {
                if (awake[cy * CW + cx] == 0) continue;
                int x0 = cx << Shift;
                int x1 = Math.Min(x0 + ChunkSize, W);
                for (int y = y1 - 1; y >= y0; y--)
                {
                    int row = y * W;
                    for (int x = x0; x < x1; x++)
                    {
                        byte m = g[row + x];
                        if (m == Materials.Empty) continue;
                        byte kind = kinds[m];
                        if (kind == Materials.KindStatic) continue;
                        if (moved[row + x] != 0) continue;
                        
                        switch (kind)
                        {
                            case Materials.KindPowder:
                                UpdatePowder(x, y, m);
                                break;
                            case Materials.KindGas:
                                if (!React(x, y, m)) UpdateGas(x, y, m);
                                break;
                            default:
                                UpdateBurningWood(x, y);
                                break;
                        }
                    }
                }
            }
        }

        byte[] tmp = Grid; Grid = _next; _next = tmp;

        // Orden: mundo → fluido → escombro → Commit. Así los cambios que hacen fluido y
        // partículas en el grid suben de versión en ESTE tick (el renderer los ve ya).
        Fluid.Step();
        UpdateParticles();
        Chunks.Commit();
    }

    private static readonly Fix ParticleGravityStep = Fix.FromRatio(500, 30);
    private static readonly Fix ParticleDrag = Fix.FromRatio(985, 1000);
    private static readonly Fix ParticleBounceY = Fix.FromRatio(35, 100);
    private static readonly Fix ParticleBounceX = Fix.Half;
    private const int MaxParticleBounces = 3;

    private void UpdateParticles()
    {
        for (int i = 0; i < ParticleCount; i++)
        {
            ref BallisticParticle p = ref Particles[i];
            p.VelY += ParticleGravityStep;
            p.VelX = p.VelX * ParticleDrag;
            p.VelY = p.VelY * ParticleDrag;

            Fix oldX = p.X;
            Fix oldY = p.Y;
            p.X += p.VelX / 30; // dt = 1/30 s
            p.Y += p.VelY / 30;
            if (p.Life > 0) p.Life--;

            int ix = p.X.FloorToInt();
            int iy = p.Y.FloorToInt();

            if ((uint)ix >= W || (uint)iy >= H)
            {
                RemoveParticle(i);
                i--;
                continue;
            }

            byte target = Grid[iy * W + ix];
            bool blocked = target != Materials.Empty && Materials.Kind[target] != Materials.KindGas;

            if (blocked)
            {
                // Choque contra sólido: primero intenta reinsertarse en el hueco de arriba.
                if (iy > 0 && Grid[(iy - 1) * W + ix] == Materials.Empty)
                {
                    SetCell(ix, iy - 1, p.Material);
                    RemoveParticle(i);
                    i--;
                    continue;
                }

                // Sin hueco: rebota perdiendo energía. Tras varios rebotes se rinde.
                if (p.Bounces < MaxParticleBounces)
                {
                    p.X = oldX;
                    p.Y = oldY;
                    int ox = oldX.FloorToInt();
                    int oy = oldY.FloorToInt();
                    bool hitX = ix != ox && IsBlocked(ix, oy);
                    bool hitY = iy != oy && IsBlocked(ox, iy);
                    if (hitY || !hitX) p.VelY = -(p.VelY * ParticleBounceY);
                    if (hitX) p.VelX = -(p.VelX * ParticleBounceX);
                    p.Bounces++;
                    continue;
                }

                RemoveParticle(i);
                i--;
                continue;
            }

            // Vida agotada: se deposita en la celda actual o en la de arriba.
            if (p.Life <= 0)
            {
                if (target == Materials.Empty)
                {
                    SetCell(ix, iy, p.Material);
                }
                else if (iy > 0 && Grid[(iy - 1) * W + ix] == Materials.Empty)
                {
                    SetCell(ix, iy - 1, p.Material);
                }
                RemoveParticle(i);
                i--;
            }
        }
    }

    private bool IsBlocked(int x, int y)
    {
        if ((uint)x >= W || (uint)y >= H) return true;
        byte mat = Grid[y * W + x];
        return mat != Materials.Empty && Materials.Kind[mat] != Materials.KindGas;
    }

    private void RemoveParticle(int index)
    {
        Particles[index] = Particles[ParticleCount - 1];
        ParticleCount--;
    }

    private void SetNext(int x, int y, byte mat)
    {
        int i = y * W + x;
        _next[i] = mat;
        _moved[i] = 1;
        Chunks.Touch(x, y);
    }

    private void NotifyFluidSolidChange(int x, int y, byte oldMaterial, byte newMaterial)
    {
        bool wasSolid = (Materials.Flags[oldMaterial] & Materials.FlagSolid) != 0;
        bool isSolid = (Materials.Flags[newMaterial] & Materials.FlagSolid) != 0;
        if (wasSolid != isSolid && Fluid is FluidSystem fluidSystem)
            fluidSystem.MarkGridCellChanged(x, y);
    }

    private void Move(int x, int y, int tx, int ty, byte m, byte target)
    {
        int i = y * W + x;
        int ti = ty * W + tx;
        _next[ti] = m;
        _next[i] = target;
        _moved[ti] = 1;
        _moved[i] = 1;
        Chunks.Touch(x, y);
        Chunks.Touch(tx, ty);
    }

    private void UpdatePowder(int x, int y, byte m)
    {
        if (WaterActive && y + 1 < H && WaterMask[(y + 1) * W + x] != 0 && Rng.NextBool())
        {
            Chunks.Touch(x, y);
            return;
        }
        if (y + 1 >= H) return;

        byte[] density = Materials.Density;
        byte dm = density[m];
        int below = (y + 1) * W + x;

        byte t = _next[below];
        if (density[t] < dm)
        {
            // DILATANCIA GRANULAR (Efecto Reynolds): la arena no debe disparar la ceniza
            // hacia arriba. Primero aparta la ceniza a un lado; solo si ambos lados están
            // bloqueados se produce el intercambio vertical.
            if (t == Materials.Ash)
            {
                int dir = Rng.NextBool() ? 1 : -1;
                if (TryMoveAshLateral(x, y + 1, dir) || TryMoveAshLateral(x, y + 1, -dir))
                {
                    Move(x, y, x, y + 1, m, Materials.Empty);
                    return;
                }
            }

            Move(x, y, x, y + 1, m, t);
            return;
        }

        int dir2 = Rng.NextBool() ? 1 : -1;
        int tx = x + dir2;
        if ((uint)tx < W)
        {
            t = _next[below + dir2];
            if (density[t] < dm) { Move(x, y, tx, y + 1, m, t); return; }
        }
        tx = x - dir2;
        if ((uint)tx < W)
        {
            t = _next[below - dir2];
            if (density[t] < dm) Move(x, y, tx, y + 1, m, t);
        }
    }

    private bool TryMoveAshLateral(int x, int y, int dir)
    {
        int tx = x + dir;
        if ((uint)tx >= W) return false;

        if (_next[y * W + tx] == Materials.Empty)
        {
            _next[y * W + tx] = Materials.Ash;
            _next[y * W + x] = Materials.Empty;
            _moved[y * W + tx] = 1;
            _moved[y * W + x] = 1;
            Chunks.Touch(tx, y);
            Chunks.Touch(x, y);
            return true;
        }
        return false;
    }

    private void UpdateGas(int x, int y, byte m)
    {
        if (TrySwapUp(x, y, x, y - 1, m)) return;
        int dir = Rng.NextBool() ? 1 : -1;
        if (TrySwapUp(x, y, x + dir, y - 1, m)) return;
        if (TrySwapUp(x, y, x - dir, y - 1, m)) return;
        if (TrySwapUp(x, y, x + dir, y, m)) return;
        TrySwapUp(x, y, x - dir, y, m);
    }

    private bool TrySwapUp(int x, int y, int tx, int ty, byte m)
    {
        if ((uint)tx >= W || (uint)ty >= H) return false;
        byte target = _next[ty * W + tx];
        if (target != Materials.Empty)
        {
            if (Materials.Kind[target] != Materials.KindPowder) return false;
            if (Materials.Density[target] <= Materials.Density[m]) return false;
        }
        Move(x, y, tx, ty, m, target);
        return true;
    }

    private bool React(int x, int y, byte m)
    {
        if (m == Materials.Fire)
        {
            Chunks.Touch(x, y);
            int wx = -1, wy = -1;
            for (int dy = -1; dy <= 1; dy++)
            {
                int ny = y + dy;
                if ((uint)ny >= H) continue;
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = x + dx;
                    if ((uint)nx >= W) continue;
                    int ni = ny * W + nx;
                    
                    if (_next[ni] == Materials.Wood && Rng.Chance(4, 100))
                        SetNext(nx, ny, Materials.BurningWood);
                    
                    if (wx < 0 && WaterActive && WaterMask[ni] != 0)
                    {
                        wx = nx; wy = ny;
                    }
                }
            }

            if (wx >= 0 && Fluid.EvaporateAt(wx, wy))
            {
                SetNext(x, y, Materials.Empty);
                if ((Materials.Flags[_next[wy * W + wx]] & Materials.FlagSolid) == 0)
                    SetNext(wx, wy, Materials.Steam);
                return true;
            }

            if (Rng.Chance(15, 1000))
            {
                SetNext(x, y, Rng.NextBool() ? Materials.Ash : Materials.Empty);
                return true;
            }
            return false;
        }

        if (m == Materials.Steam && Rng.Chance(5, 1000))
        {
            SetNext(x, y, Materials.Empty);
            Fluid.Spawn(x + 0.5f, y + 0.5f);

            return true;
        }
        return false;
    }

    private void UpdateBurningWood(int x, int y)
    {
        Chunks.Touch(x, y);

        if (WaterActive)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                int ny = y + dy;
                if ((uint)ny >= H) continue;
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = x + dx;
                    if ((uint)nx >= W) continue;
                    if (WaterMask[ny * W + nx] != 0 && Fluid.EvaporateAt(nx, ny))
                    {
                        SetNext(x, y, Materials.Ash);
                        if ((Materials.Flags[_next[ny * W + nx]] & Materials.FlagSolid) == 0)
                            SetNext(nx, ny, Materials.Steam);
                        return;
                    }
                }
            }
        }

        if (Rng.Chance(12, 100))
        {
            int d = (int)(Rng.NextUInt() & 3u);
            int fx = x + Dir4X[d], fy = y + Dir4Y[d];
            if ((uint)fx < W && (uint)fy < H && _next[fy * W + fx] == Materials.Empty)
                SetNext(fx, fy, Materials.Fire);
        }

        if (Rng.Chance(25, 1000))
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                int ny = y + dy;
                if ((uint)ny >= H) continue;
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = x + dx;
                    if ((uint)nx >= W) continue;
                    if (_next[ny * W + nx] == Materials.Wood)
                    {
                        SetNext(nx, ny, Materials.BurningWood);
                        return;
                    }
                }
            }
        }

        if (Rng.Chance(15, 1000))
            SetNext(x, y, Rng.Chance(3, 5) ? Materials.Ash : Materials.Empty);
    }
}