using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace PixelPhysics.Sim;

/// <summary>
/// Position-Based Fluids (Macklin &amp; Müller 2013) en Float32 con almacenamiento SoA preasignado.
///
/// Determinismo y PRNG:
/// - Toda la aleatoriedad usa <see cref="SimRng"/> (PCG32 con estado de 64 bits y salida de 32 bits),
///   inyectado a través de <see cref="World.Rng"/>. La semilla por defecto de <see cref="Simulation"/>
///   es <c>0xC0FFEE</c>.
/// - Toda la aritmética en coma flotante usa <c>float</c> y <see cref="MathF"/>; los resultados son
///   repetibles con la misma semilla en la misma arquitectura/host.
/// - Cero asignaciones en <see cref="Step"/>, <c>StepSubstep</c>, <c>BuildNeighborPairs</c>,
///   <c>ComputeDensityAndLambda</c>, <c>ComputePositionCorrections</c>, <c>ApplyViscosity</c> y <c>Rasterize</c>.
/// </summary>
public sealed class FluidSystem : IFluid
{
    private const int MaxParticles = FluidParams.MAX_PARTICLES;
    private const int CellCount = Config.Width * Config.Height;
    private const int MaxNeighborsPerAxis = 1;
    private const float DensityLambdaEpsilon = FluidParams.EPS;

    private static readonly float[] CoincidentDirectionX =
    {
        MathF.Cos(0f), MathF.Cos(MathF.PI / 4f), MathF.Cos(MathF.PI / 2f), MathF.Cos(3f * MathF.PI / 4f),
        MathF.Cos(MathF.PI), MathF.Cos(5f * MathF.PI / 4f), MathF.Cos(3f * MathF.PI / 2f), MathF.Cos(7f * MathF.PI / 4f),
    };

    private static readonly float[] CoincidentDirectionY =
    {
        MathF.Sin(0f), MathF.Sin(MathF.PI / 4f), MathF.Sin(MathF.PI / 2f), MathF.Sin(3f * MathF.PI / 4f),
        MathF.Sin(MathF.PI), MathF.Sin(5f * MathF.PI / 4f), MathF.Sin(3f * MathF.PI / 2f), MathF.Sin(7f * MathF.PI / 4f),
    };

    private readonly World _world;
    private readonly IParticleReceiver _receiver;
    private readonly int _hashWidth = FluidParams.HASH_WIDTH;
    private readonly int _hashHeight = FluidParams.HASH_HEIGHT;
    private readonly int _hCells = FluidParams.HCELLS;
    private readonly float _invRho0 = FluidParams.INV_RHO0;
    private readonly float _invRho0Sq = FluidParams.INV_RHO0_SQUARED;
    private readonly float _xsphInvRho0 = FluidParams.XSPH_INV_RHO0;

    private readonly float[] _x = new float[MaxParticles];
    private readonly float[] _y = new float[MaxParticles];
    private readonly float[] _vx = new float[MaxParticles];
    private readonly float[] _vy = new float[MaxParticles];
    private readonly float[] _previousX = new float[MaxParticles];
    private readonly float[] _previousY = new float[MaxParticles];
    private readonly float[] _density = new float[MaxParticles];
    private readonly float[] _lambda = new float[MaxParticles];
    private readonly float[] _pressure = new float[MaxParticles];
    private readonly float[] _gradientX = new float[MaxParticles];
    private readonly float[] _gradientY = new float[MaxParticles];
    private readonly float[] _gradientSquares = new float[MaxParticles];
    private readonly float[] _deltaX = new float[MaxParticles];
    private readonly float[] _deltaY = new float[MaxParticles];
    private readonly float[] _velocityDeltaX = new float[MaxParticles];
    private readonly float[] _velocityDeltaY = new float[MaxParticles];

    private readonly int[] _binCounts = new int[FluidParams.HCELLS];
    private readonly int[] _binStarts = new int[FluidParams.HCELLS + 1];
    private readonly int[] _binCursors = new int[FluidParams.HCELLS];
    private readonly int[] _binParticles = new int[MaxParticles];
    private readonly int[] _particleBins = new int[MaxParticles];
    private readonly byte[] _particleBinX = new byte[MaxParticles];
    private readonly byte[] _particleBinY = new byte[MaxParticles];

    private readonly int[] _pairA = new int[FluidParams.INITIAL_PAIR_CAPACITY];
    private readonly int[] _pairB = new int[FluidParams.INITIAL_PAIR_CAPACITY];
    private readonly float[] _pairK = new float[FluidParams.INITIAL_PAIR_CAPACITY];
    private readonly float[] _pairUnitX = new float[FluidParams.INITIAL_PAIR_CAPACITY];
    private readonly float[] _pairUnitY = new float[FluidParams.INITIAL_PAIR_CAPACITY];

    private readonly int[] _cellCounts = new int[CellCount];
    private readonly float[] _field = new float[CellCount];
    private readonly float[] _gridPressure = new float[CellCount];
    private readonly byte[] _previousMask = new byte[CellCount];
    private readonly byte[] _nextMask = new byte[CellCount];
    private readonly byte[] _mask;

    private int _particleCount;
    private int _pairCount;
    private int _storedPairCount;
    private bool _pairOverflowFallback;
    private bool _particleRasterDirty;
    private bool _gridChanged;

    public int Size => _particleCount;
    public int NeighborPairCount => _pairCount;
    public ulong StateHash => CalculateStateHash();
    public bool CapturePerformanceMetrics { get; set; }
    public float MaximumSpeed => GetMaximumSpeed();
    public float AverageSpeed => GetAverageSpeed();
    public bool HasOnlyFiniteState => CheckFiniteState();

    public Fix MaximumParticleSpeed => Fix.FromFloat(MaximumSpeed);
    public Fix AverageParticleSpeed => Fix.FromFloat(AverageSpeed);

    public long LastSolverStopwatchTicks { get; private set; }
    public long LastRasterStopwatchTicks { get; private set; }
    public long LastPairBuildStopwatchTicks { get; private set; }
    public long LastConstraintStopwatchTicks { get; private set; }
    public long LastMovementStopwatchTicks { get; private set; }
    public long LastViscosityStopwatchTicks { get; private set; }
    public long LastPairCandidateChecks { get; private set; }
    public long LastPairAccepted { get; private set; }
    public long LastSpatialHashStopwatchTicks { get; private set; }
    public long LastPairCandidateStopwatchTicks { get; private set; }
    public long LastGeometryDensityPassStopwatchTicks { get; private set; }
    public long LastLambdaStopwatchTicks { get; private set; }
    public long LastCorrectionStopwatchTicks { get; private set; }
    public long LastPressureRebuildStopwatchTicks { get; private set; }
    public long LastBlastStopwatchTicks { get; private set; }
    public long LastBlastParticleChecks { get; private set; }
    public long LastBlastAffectedParticles { get; private set; }
    public long LastBlastKilledParticles { get; private set; }
    public long LastRemoveAtCalls { get; private set; }
    public long LastRemoveAtParticleChecks { get; private set; }
    public long LastRemoveAtRemovedParticles { get; private set; }
    public long LastRemoveAtRasterizeCalls { get; private set; }
    public long LastRemoveAtRasterizeStopwatchTicks { get; private set; }
    public long LastRemoveAtStopwatchTicks { get; private set; }

    public FluidSystem(World world)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _receiver = world;
        _mask = world.WaterMask;
    }

    public void AddAt(int x, int y)
    {
        if (!Inside(x, y) || IsSolid(x, y))
            return;

        int cell = Index(x, y);
        if (_cellCounts[cell] != 0)
            return;

        float jitterX = _world.Rng.Range(-1000, 1001) * (FluidParams.PARTICLE_JITTER / 1000f);
        float jitterY = _world.Rng.Range(-1000, 1001) * (FluidParams.PARTICLE_JITTER / 1000f);
        SpawnParticle(x + 0.5f + jitterX, y + 0.5f + jitterY, 0f, 0f);
    }

    public void RemoveAt(int x, int y)
    {
        if (!Inside(x, y))
            return;

        bool captureMetrics = CapturePerformanceMetrics;
        long start = captureMetrics ? Stopwatch.GetTimestamp() : 0;
        if (captureMetrics)
            LastRemoveAtCalls++;

        int removedBefore = _particleCount;
        for (int i = _particleCount - 1; i >= 0; i--)
        {
            if (captureMetrics)
                LastRemoveAtParticleChecks++;
            if (FastFloor(_x[i]) == x && FastFloor(_y[i]) == y)
                RemoveParticleAt(i);
        }

        if (captureMetrics)
        {
            LastRemoveAtRemovedParticles += removedBefore - _particleCount;
            LastRemoveAtRasterizeCalls++;
        }
        Rasterize();
        if (captureMetrics)
        {
            long end = Stopwatch.GetTimestamp();
            LastRemoveAtRasterizeStopwatchTicks += end - start;
            LastRemoveAtStopwatchTicks += end - start;
        }
    }

    internal void ResetExplosionPerformanceMetrics()
    {
        LastBlastStopwatchTicks = 0;
        LastBlastParticleChecks = 0;
        LastBlastAffectedParticles = 0;
        LastBlastKilledParticles = 0;
        LastRemoveAtCalls = 0;
        LastRemoveAtParticleChecks = 0;
        LastRemoveAtRemovedParticles = 0;
        LastRemoveAtRasterizeCalls = 0;
        LastRemoveAtRasterizeStopwatchTicks = 0;
        LastRemoveAtStopwatchTicks = 0;
    }

    internal void MarkGridCellChanged(int x, int y)
    {
        if (Inside(x, y))
            _gridChanged = true;
    }

    public bool EvaporateAt(int x, int y)
    {
        if (!Inside(x, y))
            return false;

        for (int i = 0; i < _particleCount; i++)
        {
            if (FastFloor(_x[i]) != x || FastFloor(_y[i]) != y)
                continue;

            RemoveParticleAt(i);
            Rasterize();
            return true;
        }

        return false;
    }

    public void Spawn(float x, float y)
        => SpawnParticle(x, y, 0f, 0f);

    public void Spawn(Fix x, Fix y)
        => Spawn(x.ToFloat(), y.ToFloat());

    public void Blast(in FluidBlast blast)
    {
        if (blast.Radius <= 0f)
            return;

        bool captureMetrics = CapturePerformanceMetrics;
        long start = captureMetrics ? Stopwatch.GetTimestamp() : 0;
        if (captureMetrics)
        {
            LastBlastStopwatchTicks = 0;
            LastBlastParticleChecks = 0;
            LastBlastAffectedParticles = 0;
            LastBlastKilledParticles = 0;
        }

        int n = _particleCount;
        float radiusSquared = blast.Radius * blast.Radius;
        float invRadius = 1f / blast.Radius;
        float cx = blast.CenterX;
        float cy = blast.CenterY;

        for (int i = 0; i < n; i++)
        {
            if (captureMetrics)
                LastBlastParticleChecks++;

            float dx = _x[i] - cx;
            float dy = _y[i] - cy;
            float distanceSquared = dx * dx + dy * dy;
            if (distanceSquared > radiusSquared)
                continue;
            if (captureMetrics)
                LastBlastAffectedParticles++;

            float distance = MathF.Sqrt(distanceSquared);
            float directionX;
            float directionY;
            if (distance == 0f)
            {
                int direction = (int)(_world.Rng.NextUInt() & 7u);
                directionX = CoincidentDirectionX[direction];
                directionY = CoincidentDirectionY[direction];
            }
            else
            {
                float inverseDistance = 1f / distance;
                directionX = dx * inverseDistance;
                directionY = dy * inverseDistance;
            }

            float intensity = 1f - distance * invRadius;
            float impulse = 80f + 340f * intensity;
            _vx[i] += directionX * impulse;
            _vy[i] += directionY * impulse;
            ClampVelocity(i);
        }

        if (captureMetrics)
            LastBlastStopwatchTicks += Stopwatch.GetTimestamp() - start;
    }

    public void Blast(int cellX, int cellY, int radius)
        => Blast(FluidBlast.AtCellCenter(cellX, cellY, radius));

    public void Stir(float rx, float ry, float rw, float rh, float particleVx, float particleVy)
    {
        int n = _particleCount;
        float right = rx + rw;
        float bottom = ry + rh;
        for (int i = 0; i < n; i++)
        {
            if (_x[i] < rx || _x[i] >= right || _y[i] < ry || _y[i] >= bottom)
                continue;

            _vx[i] += (particleVx - _vx[i]) * 0.25f;
            _vy[i] += (particleVy - _vy[i]) * 0.25f;
            ClampVelocity(i);
        }
    }

    public void Stir(Fix rx, Fix ry, Fix rw, Fix rh, Fix particleVx, Fix particleVy)
        => Stir(rx.ToFloat(), ry.ToFloat(), rw.ToFloat(), rh.ToFloat(), particleVx.ToFloat(), particleVy.ToFloat());

    public void Clear()
    {
        for (int cell = 0; cell < CellCount; cell++)
        {
            if (_mask[cell] == 0)
                continue;
            _mask[cell] = 0;
            _receiver.OnFluidMaskCellChanged(cell % Config.Width, cell / Config.Width);
        }

        _particleCount = 0;
        _pairCount = 0;
        _storedPairCount = 0;
        _pairOverflowFallback = false;
        _particleRasterDirty = false;
        _gridChanged = false;
        Array.Clear(_cellCounts);
        Array.Clear(_field);
        Array.Clear(_gridPressure);
        Array.Clear(_previousMask);
        Array.Clear(_nextMask);
        _world.WaterActive = false;
    }

    public void Step()
    {
        bool captureMetrics = CapturePerformanceMetrics;
        long start = captureMetrics ? Stopwatch.GetTimestamp() : 0;
        ResetStepMetrics(captureMetrics);

        if (_particleCount == 0)
        {
            if (_world.WaterActive || _gridChanged || _particleRasterDirty)
                Rasterize();
            return;
        }

        Array.Clear(_pressure, 0, _particleCount);
        _particleRasterDirty = true;
        int substeps = _particleCount > FluidParams.ADAPT_N
            ? FluidParams.SUBSTEPS - 1
            : FluidParams.SUBSTEPS;
        float dt = 1f / (Config.TickRate * substeps);
        for (int substep = 0; substep < substeps; substep++)
            StepSubstep(dt);

        long pressureStart = captureMetrics ? Stopwatch.GetTimestamp() : 0;
        UpdatePressureFromCurrentPairs();
        if (captureMetrics)
            LastPressureRebuildStopwatchTicks = Stopwatch.GetTimestamp() - pressureStart;

        long rasterStart = captureMetrics ? Stopwatch.GetTimestamp() : 0;
        if (captureMetrics)
            LastSolverStopwatchTicks = rasterStart - start;
        Rasterize();
        if (captureMetrics)
            LastRasterStopwatchTicks = Stopwatch.GetTimestamp() - rasterStart;
    }

    public Fix PressureAt(int x, int y)
        => Fix.FromFloat(PressureAtFloat(x, y));

    public float PressureAtFloat(int x, int y)
        => Inside(x, y) ? _gridPressure[Index(x, y)] : 0f;

    public void GetParticleState(int index, out float x, out float y, out float velocityX, out float velocityY)
    {
        if ((uint)index >= (uint)_particleCount)
            throw new ArgumentOutOfRangeException(nameof(index));

        x = _x[index];
        y = _y[index];
        velocityX = _vx[index];
        velocityY = _vy[index];
    }

    private void StepSubstep(float dt)
    {
        bool captureMetrics = CapturePerformanceMetrics;
        long phaseStart = captureMetrics ? Stopwatch.GetTimestamp() : 0;

        int n = _particleCount;
        byte[] grid = _world.Grid;
        byte[] flags = Materials.Flags;
        Span<float> x = _x.AsSpan(0, n);
        Span<float> y = _y.AsSpan(0, n);
        Span<float> vx = _vx.AsSpan(0, n);
        Span<float> vy = _vy.AsSpan(0, n);
        Span<float> prevX = _previousX.AsSpan(0, n);
        Span<float> prevY = _previousY.AsSpan(0, n);
        float gravityDt = FluidParams.GRAVITY * dt;

        for (int i = 0; i < n; i++)
        {
            PushOut(i, grid, flags);
            prevX[i] = x[i];
            prevY[i] = y[i];
            float newVy = vy[i] + gravityDt;
            vy[i] = newVy;
            MoveSwept(i, vx[i] * dt, newVy * dt, grid, flags);
        }

        if (captureMetrics)
        {
            LastMovementStopwatchTicks += Stopwatch.GetTimestamp() - phaseStart;
            phaseStart = Stopwatch.GetTimestamp();
        }

        BuildNeighborPairs();
        if (captureMetrics)
        {
            LastPairBuildStopwatchTicks += Stopwatch.GetTimestamp() - phaseStart;
            phaseStart = Stopwatch.GetTimestamp();
        }

        Span<float> deltaX = _deltaX.AsSpan(0, n);
        Span<float> deltaY = _deltaY.AsSpan(0, n);
        for (int iteration = 0; iteration < FluidParams.ITERATIONS; iteration++)
        {
            ComputeDensityAndLambda();
            ComputePositionCorrections();
            if (captureMetrics)
            {
                LastConstraintStopwatchTicks += Stopwatch.GetTimestamp() - phaseStart;
                phaseStart = Stopwatch.GetTimestamp();
            }

            for (int i = 0; i < n; i++)
            {
                float dx = deltaX[i];
                float dy = deltaY[i];
                if (dx != 0f || dy != 0f)
                    MoveSwept(i, dx, dy, grid, flags);
            }

            if (captureMetrics)
            {
                LastMovementStopwatchTicks += Stopwatch.GetTimestamp() - phaseStart;
                phaseStart = Stopwatch.GetTimestamp();
            }
        }

        phaseStart = captureMetrics ? Stopwatch.GetTimestamp() : 0;
        float inverseDt = 1f / dt;
        for (int i = 0; i < n; i++)
        {
            PushOut(i, grid, flags);
            float newVx = (x[i] - prevX[i]) * inverseDt;
            float newVy = (y[i] - prevY[i]) * inverseDt;
            vx[i] = newVx;
            vy[i] = newVy;
            float speedSq = newVx * newVx + newVy * newVy;
            if (speedSq > FluidParams.MAX_SPEED_SQUARED)
            {
                float scale = FluidParams.VMAX / MathF.Sqrt(speedSq);
                vx[i] = newVx * scale;
                vy[i] = newVy * scale;
            }
        }

        if (captureMetrics)
        {
            LastMovementStopwatchTicks += Stopwatch.GetTimestamp() - phaseStart;
            phaseStart = Stopwatch.GetTimestamp();
        }

        ApplyViscosity();
        if (captureMetrics)
            LastViscosityStopwatchTicks += Stopwatch.GetTimestamp() - phaseStart;
    }

    private void ComputeDensityAndLambda()
    {
        bool captureMetrics = CapturePerformanceMetrics;
        int n = _particleCount;
        Span<float> density = _density.AsSpan(0, n);
        Span<float> gx = _gradientX.AsSpan(0, n);
        Span<float> gy = _gradientY.AsSpan(0, n);
        Span<float> gs = _gradientSquares.AsSpan(0, n);
        density.Clear();
        gx.Clear();
        gy.Clear();
        gs.Clear();

        long pairPassStart = captureMetrics ? Stopwatch.GetTimestamp() : 0;
        if (_pairOverflowFallback)
        {
            ComputeDensityFromNeighbors();
        }
        else
        {
            int pairCount = _storedPairCount;
            Span<int> pairA = _pairA.AsSpan(0, pairCount);
            Span<int> pairB = _pairB.AsSpan(0, pairCount);
            Span<float> pairK = _pairK.AsSpan(0, pairCount);
            Span<float> pairUx = _pairUnitX.AsSpan(0, pairCount);
            Span<float> pairUy = _pairUnitY.AsSpan(0, pairCount);
            Span<float> x = _x.AsSpan(0, n);
            Span<float> y = _y.AsSpan(0, n);

            const float h2 = FluidParams.H2;
            const float invH = FluidParams.INV_H;
            const float k2 = FluidParams.K2;
            const float epsDist = FluidParams.PAIR_DISTANCE_EPSILON;

            for (int pair = 0; pair < pairCount; pair++)
            {
                int a = pairA[pair];
                int b = pairB[pair];
                float dx = x[b] - x[a];
                float dy = y[b] - y[a];
                float distanceSquared = dx * dx + dy * dy;
                if (distanceSquared >= h2)
                {
                    pairK[pair] = 0f;
                    continue;
                }

                float distance = MathF.Sqrt(distanceSquared);
                float unitX;
                float unitY;
                if (distance < epsDist)
                {
                    int direction = (a * 31 + b) & 7;
                    unitX = CoincidentDirectionX[direction];
                    unitY = CoincidentDirectionY[direction];
                    distance = epsDist;
                }
                else
                {
                    float inverseDistance = 1f / distance;
                    unitX = dx * inverseDistance;
                    unitY = dy * inverseDistance;
                }

                float weight = 1f - distance * invH;
                float k = k2 * weight;
                pairK[pair] = k;
                pairUx[pair] = unitX;
                pairUy[pair] = unitY;

                float weightSquared = weight * weight;
                float gradX = k * unitX;
                float gradY = k * unitY;
                float gradSq = k * k;
                density[a] += weightSquared;
                density[b] += weightSquared;
                gx[a] += gradX;
                gy[a] += gradY;
                gx[b] -= gradX;
                gy[b] -= gradY;
                gs[a] += gradSq;
                gs[b] += gradSq;
            }
        }

        if (captureMetrics)
        {
            LastGeometryDensityPassStopwatchTicks += Stopwatch.GetTimestamp() - pairPassStart;
            pairPassStart = Stopwatch.GetTimestamp();
        }

        float invRho0 = _invRho0;
        float invRho0Sq = _invRho0Sq;
        Span<float> pressure = _pressure.AsSpan(0, n);
        Span<float> lambda = _lambda.AsSpan(0, n);

        for (int i = 0; i < n; i++)
        {
            float constraint = density[i] * invRho0 - 1f;
            if (constraint > pressure[i])
                pressure[i] = constraint;

            if (constraint <= 0f)
            {
                lambda[i] = 0f;
                continue;
            }

            float gxi = gx[i];
            float gyi = gy[i];
            float denominator = (gxi * gxi + gyi * gyi + gs[i]) * invRho0Sq;
            lambda[i] = -constraint / (denominator + DensityLambdaEpsilon);
        }

        if (captureMetrics)
            LastLambdaStopwatchTicks += Stopwatch.GetTimestamp() - pairPassStart;
    }

    private void ComputeDensityFromNeighbors()
    {
        int n = _particleCount;
        int hashWidth = _hashWidth;
        int hashHeight = _hashHeight;
        int[] binStarts = _binStarts;
        int[] binParticles = _binParticles;
        byte[] binXs = _particleBinX;
        byte[] binYs = _particleBinY;
        float[] x = _x;
        float[] y = _y;

        for (int i = 0; i < n; i++)
        {
            float density = 0f;
            float gradientX = 0f;
            float gradientY = 0f;
            float gradientSquares = 0f;
            float xi = x[i];
            float yi = y[i];
            int binX = binXs[i];
            int binY = binYs[i];
            int minBinX = binX > 0 ? binX - MaxNeighborsPerAxis : 0;
            int maxBinX = binX < hashWidth - 1 ? binX + MaxNeighborsPerAxis : hashWidth - 1;
            int minBinY = binY > 0 ? binY - MaxNeighborsPerAxis : 0;
            int maxBinY = binY < hashHeight - 1 ? binY + MaxNeighborsPerAxis : hashHeight - 1;

            for (int by = minBinY; by <= maxBinY; by++)
            {
                int rowOffset = by * hashWidth;
                for (int bx = minBinX; bx <= maxBinX; bx++)
                {
                    int bin = rowOffset + bx;
                    int end = binStarts[bin + 1];
                    for (int item = binStarts[bin]; item < end; item++)
                    {
                        int j = binParticles[item];
                        if (j == i)
                            continue;

                        float dx = x[j] - xi;
                        float dy = y[j] - yi;
                        float distanceSquared = dx * dx + dy * dy;
                        if (distanceSquared >= FluidParams.H2)
                            continue;

                        ComputeGeometry(i, j, dx, dy, distanceSquared,
                            out float weightSquared, out float pairK, out float unitX, out float unitY);
                        density += weightSquared;
                        gradientX += pairK * unitX;
                        gradientY += pairK * unitY;
                        gradientSquares += pairK * pairK;
                    }
                }
            }

            _density[i] = density;
            _gradientX[i] = gradientX;
            _gradientY[i] = gradientY;
            _gradientSquares[i] = gradientSquares;
        }
    }

    private void ComputePositionCorrections()
    {
        bool captureMetrics = CapturePerformanceMetrics;
        long phaseStart = captureMetrics ? Stopwatch.GetTimestamp() : 0;
        int n = _particleCount;
        Span<float> deltaX = _deltaX.AsSpan(0, n);
        Span<float> deltaY = _deltaY.AsSpan(0, n);
        deltaX.Clear();
        deltaY.Clear();

        if (_pairOverflowFallback)
        {
            ComputeCorrectionsFromNeighbors();
        }
        else
        {
            int pairCount = _storedPairCount;
            Span<int> pairA = _pairA.AsSpan(0, pairCount);
            Span<int> pairB = _pairB.AsSpan(0, pairCount);
            Span<float> pairK = _pairK.AsSpan(0, pairCount);
            Span<float> pairUx = _pairUnitX.AsSpan(0, pairCount);
            Span<float> pairUy = _pairUnitY.AsSpan(0, pairCount);
            Span<float> lambda = _lambda.AsSpan(0, n);
            float invRho0 = _invRho0;

            for (int pair = 0; pair < pairCount; pair++)
            {
                float k = pairK[pair];
                if (k == 0f)
                    continue;

                int a = pairA[pair];
                int b = pairB[pair];
                float lambdaSum = lambda[a] + lambda[b];
                if (lambdaSum == 0f)
                    continue;

                float scale = lambdaSum * k * invRho0;
                float correctionX = scale * pairUx[pair];
                float correctionY = scale * pairUy[pair];
                deltaX[a] += correctionX;
                deltaY[a] += correctionY;
                deltaX[b] -= correctionX;
                deltaY[b] -= correctionY;
            }
        }

        const float maxDispSq = FluidParams.MAX_DISPLACEMENT_SQUARED;
        const float maxDisp = FluidParams.MAX_DISP;
        for (int i = 0; i < n; i++)
        {
            float dx = deltaX[i];
            float dy = deltaY[i];
            float lenSq = dx * dx + dy * dy;
            if (lenSq > maxDispSq)
            {
                float scale = maxDisp / MathF.Sqrt(lenSq);
                deltaX[i] = dx * scale;
                deltaY[i] = dy * scale;
            }
        }

        if (captureMetrics)
            LastCorrectionStopwatchTicks += Stopwatch.GetTimestamp() - phaseStart;
    }

    private void ComputeCorrectionsFromNeighbors()
    {
        int n = _particleCount;
        int hashWidth = _hashWidth;
        int hashHeight = _hashHeight;
        int[] binStarts = _binStarts;
        int[] binParticles = _binParticles;
        byte[] binXs = _particleBinX;
        byte[] binYs = _particleBinY;
        float[] x = _x;
        float[] y = _y;
        float[] lambda = _lambda;
        float invRho0 = _invRho0;

        for (int i = 0; i < n; i++)
        {
            float deltaX = 0f;
            float deltaY = 0f;
            float xi = x[i];
            float yi = y[i];
            float lambdaI = lambda[i];
            int binX = binXs[i];
            int binY = binYs[i];
            int minBinX = binX > 0 ? binX - MaxNeighborsPerAxis : 0;
            int maxBinX = binX < hashWidth - 1 ? binX + MaxNeighborsPerAxis : hashWidth - 1;
            int minBinY = binY > 0 ? binY - MaxNeighborsPerAxis : 0;
            int maxBinY = binY < hashHeight - 1 ? binY + MaxNeighborsPerAxis : hashHeight - 1;

            for (int by = minBinY; by <= maxBinY; by++)
            {
                int rowOffset = by * hashWidth;
                for (int bx = minBinX; bx <= maxBinX; bx++)
                {
                    int bin = rowOffset + bx;
                    int end = binStarts[bin + 1];
                    for (int item = binStarts[bin]; item < end; item++)
                    {
                        int j = binParticles[item];
                        if (j == i)
                            continue;

                        float dx = x[j] - xi;
                        float dy = y[j] - yi;
                        float distanceSquared = dx * dx + dy * dy;
                        if (distanceSquared >= FluidParams.H2)
                            continue;

                        ComputeGeometry(i, j, dx, dy, distanceSquared,
                            out _, out float pairK, out float unitX, out float unitY);
                        float scale = (lambdaI + lambda[j]) * pairK * invRho0;
                        deltaX += scale * unitX;
                        deltaY += scale * unitY;
                    }
                }
            }

            _deltaX[i] = deltaX;
            _deltaY[i] = deltaY;
        }
    }

    private void ApplyViscosity()
    {
        int n = _particleCount;
        Span<float> vdx = _velocityDeltaX.AsSpan(0, n);
        Span<float> vdy = _velocityDeltaY.AsSpan(0, n);
        vdx.Clear();
        vdy.Clear();

        Span<float> vx = _vx.AsSpan(0, n);
        Span<float> vy = _vy.AsSpan(0, n);

        if (_pairOverflowFallback)
        {
            ApplyViscosityFromNeighbors();
        }
        else
        {
            int pairCount = _storedPairCount;
            Span<int> pairA = _pairA.AsSpan(0, pairCount);
            Span<int> pairB = _pairB.AsSpan(0, pairCount);
            Span<float> x = _x.AsSpan(0, n);
            Span<float> y = _y.AsSpan(0, n);
            float xsphInvRho0 = _xsphInvRho0;
            const float h2 = FluidParams.H2;
            const float invH = FluidParams.INV_H;

            for (int pair = 0; pair < pairCount; pair++)
            {
                int a = pairA[pair];
                int b = pairB[pair];
                float dx = x[b] - x[a];
                float dy = y[b] - y[a];
                float distanceSquared = dx * dx + dy * dy;
                if (distanceSquared >= h2)
                    continue;

                float distance = MathF.Sqrt(distanceSquared);
                float weight = 1f - distance * invH;
                float factor = xsphInvRho0 * weight * weight;
                float deltaVx = (vx[b] - vx[a]) * factor;
                float deltaVy = (vy[b] - vy[a]) * factor;
                vdx[a] += deltaVx;
                vdy[a] += deltaVy;
                vdx[b] -= deltaVx;
                vdy[b] -= deltaVy;
            }
        }

        const float vMaxSq = FluidParams.MAX_SPEED_SQUARED;
        const float vMax = FluidParams.VMAX;
        for (int i = 0; i < n; i++)
        {
            float newVx = vx[i] + vdx[i];
            float newVy = vy[i] + vdy[i];
            float speedSq = newVx * newVx + newVy * newVy;
            if (speedSq > vMaxSq)
            {
                float scale = vMax / MathF.Sqrt(speedSq);
                newVx *= scale;
                newVy *= scale;
            }
            vx[i] = newVx;
            vy[i] = newVy;
        }
    }

    private void ApplyViscosityFromNeighbors()
    {
        int n = _particleCount;
        int hashWidth = _hashWidth;
        int hashHeight = _hashHeight;
        int[] binStarts = _binStarts;
        int[] binParticles = _binParticles;
        byte[] binXs = _particleBinX;
        byte[] binYs = _particleBinY;
        float[] x = _x;
        float[] y = _y;
        float[] vx = _vx;
        float[] vy = _vy;
        float xsphInvRho0 = _xsphInvRho0;

        for (int i = 0; i < n; i++)
        {
            float deltaVx = 0f;
            float deltaVy = 0f;
            float xi = x[i];
            float yi = y[i];
            float vxi = vx[i];
            float vyi = vy[i];
            int binX = binXs[i];
            int binY = binYs[i];
            int minBinX = binX > 0 ? binX - MaxNeighborsPerAxis : 0;
            int maxBinX = binX < hashWidth - 1 ? binX + MaxNeighborsPerAxis : hashWidth - 1;
            int minBinY = binY > 0 ? binY - MaxNeighborsPerAxis : 0;
            int maxBinY = binY < hashHeight - 1 ? binY + MaxNeighborsPerAxis : hashHeight - 1;

            for (int by = minBinY; by <= maxBinY; by++)
            {
                int rowOffset = by * hashWidth;
                for (int bx = minBinX; bx <= maxBinX; bx++)
                {
                    int bin = rowOffset + bx;
                    int end = binStarts[bin + 1];
                    for (int item = binStarts[bin]; item < end; item++)
                    {
                        int j = binParticles[item];
                        if (j == i)
                            continue;

                        float dx = x[j] - xi;
                        float dy = y[j] - yi;
                        float distanceSquared = dx * dx + dy * dy;
                        if (distanceSquared >= FluidParams.H2)
                            continue;

                        float distance = MathF.Sqrt(distanceSquared);
                        float weight = 1f - distance * FluidParams.INV_H;
                        float factor = xsphInvRho0 * weight * weight;
                        deltaVx += (vx[j] - vxi) * factor;
                        deltaVy += (vy[j] - vyi) * factor;
                    }
                }
            }

            _velocityDeltaX[i] = deltaVx;
            _velocityDeltaY[i] = deltaVy;
        }
    }

    private void UpdatePressureFromCurrentPairs()
    {
        int n = _particleCount;
        Span<float> density = _density.AsSpan(0, n);
        density.Clear();

        if (_pairOverflowFallback)
        {
            ComputeDensityOnlyFromNeighbors();
        }
        else
        {
            int pairCount = _storedPairCount;
            Span<int> pairA = _pairA.AsSpan(0, pairCount);
            Span<int> pairB = _pairB.AsSpan(0, pairCount);
            Span<float> x = _x.AsSpan(0, n);
            Span<float> y = _y.AsSpan(0, n);
            const float h2 = FluidParams.H2;
            const float invH = FluidParams.INV_H;
            const float epsDist = FluidParams.PAIR_DISTANCE_EPSILON;

            for (int pair = 0; pair < pairCount; pair++)
            {
                int a = pairA[pair];
                int b = pairB[pair];
                float dx = x[b] - x[a];
                float dy = y[b] - y[a];
                float distanceSquared = dx * dx + dy * dy;
                if (distanceSquared >= h2)
                    continue;

                float distance = MathF.Sqrt(distanceSquared);
                if (distance < epsDist)
                    distance = epsDist;
                float weight = 1f - distance * invH;
                float weightSquared = weight * weight;
                density[a] += weightSquared;
                density[b] += weightSquared;
            }
        }

        float invRho0 = _invRho0;
        Span<float> pressure = _pressure.AsSpan(0, n);
        for (int i = 0; i < n; i++)
        {
            float p = density[i] * invRho0 - 1f;
            if (p > pressure[i])
                pressure[i] = p;
        }
    }

    private void ComputeDensityOnlyFromNeighbors()
    {
        int n = _particleCount;
        int hashWidth = _hashWidth;
        int hashHeight = _hashHeight;
        int[] binStarts = _binStarts;
        int[] binParticles = _binParticles;
        byte[] binXs = _particleBinX;
        byte[] binYs = _particleBinY;
        float[] x = _x;
        float[] y = _y;

        for (int i = 0; i < n; i++)
        {
            float density = 0f;
            float xi = x[i];
            float yi = y[i];
            int binX = binXs[i];
            int binY = binYs[i];
            int minBinX = binX > 0 ? binX - MaxNeighborsPerAxis : 0;
            int maxBinX = binX < hashWidth - 1 ? binX + MaxNeighborsPerAxis : hashWidth - 1;
            int minBinY = binY > 0 ? binY - MaxNeighborsPerAxis : 0;
            int maxBinY = binY < hashHeight - 1 ? binY + MaxNeighborsPerAxis : hashHeight - 1;

            for (int by = minBinY; by <= maxBinY; by++)
            {
                int rowOffset = by * hashWidth;
                for (int bx = minBinX; bx <= maxBinX; bx++)
                {
                    int bin = rowOffset + bx;
                    int end = binStarts[bin + 1];
                    for (int item = binStarts[bin]; item < end; item++)
                    {
                        int j = binParticles[item];
                        if (j == i)
                            continue;

                        float dx = x[j] - xi;
                        float dy = y[j] - yi;
                        float distanceSquared = dx * dx + dy * dy;
                        if (distanceSquared >= FluidParams.H2)
                            continue;

                        float distance = MathF.Sqrt(distanceSquared);
                        if (distance < FluidParams.PAIR_DISTANCE_EPSILON)
                            distance = FluidParams.PAIR_DISTANCE_EPSILON;
                        float weight = 1f - distance * FluidParams.INV_H;
                        density += weight * weight;
                    }
                }
            }
            _density[i] = density;
        }
    }

    private void BuildSpatialHash()
    {
        int n = _particleCount;
        int hashWidth = _hashWidth;
        int maxBinX = hashWidth - 1;
        int maxBinY = _hashHeight - 1;
        int hCells = _hCells;
        const float invH = FluidParams.INV_H;

        Span<int> binCounts = _binCounts.AsSpan(0, hCells);
        binCounts.Clear();

        Span<float> x = _x.AsSpan(0, n);
        Span<float> y = _y.AsSpan(0, n);
        Span<int> particleBins = _particleBins.AsSpan(0, n);
        Span<byte> particleBinX = _particleBinX.AsSpan(0, n);
        Span<byte> particleBinY = _particleBinY.AsSpan(0, n);

        for (int i = 0; i < n; i++)
        {
            int binX = (int)(x[i] * invH);
            if (binX < 0) binX = 0;
            else if (binX > maxBinX) binX = maxBinX;

            int binY = (int)(y[i] * invH);
            if (binY < 0) binY = 0;
            else if (binY > maxBinY) binY = maxBinY;

            int bin = binY * hashWidth + binX;
            particleBins[i] = bin;
            particleBinX[i] = (byte)binX;
            particleBinY[i] = (byte)binY;
            binCounts[bin]++;
        }

        Span<int> binStarts = _binStarts.AsSpan(0, hCells + 1);
        Span<int> binCursors = _binCursors.AsSpan(0, hCells);
        int offset = 0;
        for (int bin = 0; bin < hCells; bin++)
        {
            binStarts[bin] = offset;
            binCursors[bin] = offset;
            offset += binCounts[bin];
        }
        binStarts[hCells] = offset;

        Span<int> binParticles = _binParticles.AsSpan(0, n);
        for (int i = 0; i < n; i++)
            binParticles[binCursors[particleBins[i]]++] = i;
    }

    private void BuildNeighborPairs()
    {
        bool captureMetrics = CapturePerformanceMetrics;
        long phaseStart = captureMetrics ? Stopwatch.GetTimestamp() : 0;
        BuildSpatialHash();
        if (captureMetrics)
        {
            LastSpatialHashStopwatchTicks += Stopwatch.GetTimestamp() - phaseStart;
            phaseStart = Stopwatch.GetTimestamp();
        }

        int n = _particleCount;
        int hashWidth = _hashWidth;
        int hashHeight = _hashHeight;
        int hCells = _hCells;
        const float h2 = FluidParams.H2;

        _pairCount = 0;
        _storedPairCount = 0;
        _pairOverflowFallback = false;
        long candidateChecks = 0;
        Array.Copy(_binStarts, _binCursors, hCells);

        Span<float> x = _x.AsSpan(0, n);
        Span<float> y = _y.AsSpan(0, n);
        Span<byte> binXs = _particleBinX.AsSpan(0, n);
        Span<byte> binYs = _particleBinY.AsSpan(0, n);
        Span<int> binStarts = _binStarts;
        Span<int> binCursors = _binCursors;
        Span<int> binParticles = _binParticles.AsSpan(0, n);
        Span<int> pairA = _pairA;
        Span<int> pairB = _pairB;
        int pairCapacity = pairA.Length;
        int stored = 0;
        int totalPairs = 0;

        for (int i = 0; i < n; i++)
        {
            float xi = x[i];
            float yi = y[i];
            int binX = binXs[i];
            int binY = binYs[i];
            int minBinX = binX > 0 ? binX - MaxNeighborsPerAxis : 0;
            int maxBinX = binX < hashWidth - 1 ? binX + MaxNeighborsPerAxis : hashWidth - 1;
            int minBinY = binY > 0 ? binY - MaxNeighborsPerAxis : 0;
            int maxBinY = binY < hashHeight - 1 ? binY + MaxNeighborsPerAxis : hashHeight - 1;

            for (int by = minBinY; by <= maxBinY; by++)
            {
                int rowOffset = by * hashWidth;
                for (int bx = minBinX; bx <= maxBinX; bx++)
                {
                    int bin = rowOffset + bx;
                    int item = binCursors[bin];
                    int end = binStarts[bin + 1];
                    while (item < end && binParticles[item] <= i)
                        item++;
                    binCursors[bin] = item;

                    for (; item < end; item++)
                    {
                        int j = binParticles[item];
                        if (captureMetrics)
                            candidateChecks++;

                        float dx = x[j] - xi;
                        float dy = y[j] - yi;
                        if (dx * dx + dy * dy >= h2)
                            continue;

                        if (stored < pairCapacity)
                        {
                            pairA[stored] = i;
                            pairB[stored] = j;
                            stored++;
                        }
                        else
                        {
                            _pairOverflowFallback = true;
                        }
                        totalPairs++;
                    }
                }
            }
        }

        _storedPairCount = stored;
        _pairCount = totalPairs;

        if (captureMetrics)
        {
            LastPairCandidateStopwatchTicks += Stopwatch.GetTimestamp() - phaseStart;
            LastPairCandidateChecks += candidateChecks;
            LastPairAccepted += totalPairs;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ComputeGeometry(
        int a,
        int b,
        float dx,
        float dy,
        float distanceSquared,
        out float weightSquared,
        out float pairK,
        out float unitX,
        out float unitY)
    {
        if (distanceSquared >= FluidParams.H2)
        {
            weightSquared = 0f;
            pairK = 0f;
            unitX = 0f;
            unitY = 0f;
            return;
        }

        float distance = MathF.Sqrt(distanceSquared);
        if (distance < FluidParams.PAIR_DISTANCE_EPSILON)
        {
            int first = a < b ? a : b;
            int second = a < b ? b : a;
            int direction = (first * 31 + second) & 7;
            float sign = a < b ? 1f : -1f;
            unitX = CoincidentDirectionX[direction] * sign;
            unitY = CoincidentDirectionY[direction] * sign;
            distance = FluidParams.PAIR_DISTANCE_EPSILON;
        }
        else
        {
            float inverseDistance = 1f / distance;
            unitX = dx * inverseDistance;
            unitY = dy * inverseDistance;
        }

        float weight = 1f - distance * FluidParams.INV_H;
        weightSquared = weight * weight;
        pairK = FluidParams.K2 * weight;
    }

    private void SpawnParticle(float x, float y, float vx, float vy)
    {
        int cellX = FastFloor(x);
        int cellY = FastFloor(y);
        if (!Inside(cellX, cellY))
            return;
        if (_particleCount == MaxParticles)
            throw new InvalidOperationException($"SPH particle capacity ({MaxParticles}) exceeded.");

        int index = _particleCount++;
        _particleRasterDirty = true;
        _x[index] = x;
        _y[index] = y;
        _vx[index] = vx;
        _vy[index] = vy;
        _previousX[index] = x;
        _previousY[index] = y;

        int cell = Index(cellX, cellY);
        _cellCounts[cell]++;
        if (!IsSolid(cellX, cellY))
        {
            _mask[cell] = 1;
            _receiver.OnFluidParticleAdded(cellX, cellY);
        }
        _world.WaterActive = true;
    }

    private void RemoveParticleAt(int index)
    {
        int last = --_particleCount;
        for (int i = index; i < last; i++)
        {
            _x[i] = _x[i + 1];
            _y[i] = _y[i + 1];
            _vx[i] = _vx[i + 1];
            _vy[i] = _vy[i + 1];
            _previousX[i] = _previousX[i + 1];
            _previousY[i] = _previousY[i + 1];
            _pressure[i] = _pressure[i + 1];
        }
        _particleRasterDirty = true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void MoveSwept(int particle, float dx, float dy, byte[] grid, byte[] flags)
    {
        float x = _x[particle];
        float y = _y[particle];
        float finalX = x + dx;
        float finalY = y + dy;
        if (FastFloor(finalX) == FastFloor(x) && FastFloor(finalY) == FastFloor(y))
        {
            _x[particle] = finalX;
            _y[particle] = finalY;
            return;
        }

        float absDx = MathF.Abs(dx);
        float absDy = MathF.Abs(dy);
        float maxAxis = absDx > absDy ? absDx : absDy;
        int stepCount = (int)MathF.Ceiling(maxAxis * 2f);
        if (stepCount < 1)
            stepCount = 1;

        float invSteps = 1f / stepCount;
        float stepX = dx * invSteps;
        float stepY = dy * invSteps;
        for (int step = 0; step < stepCount; step++)
        {
            float nextX = x + stepX;
            if (!IsSolidFast(grid, flags, FastFloor(nextX), FastFloor(y)))
                x = nextX;

            float nextY = y + stepY;
            if (!IsSolidFast(grid, flags, FastFloor(x), FastFloor(nextY)))
                y = nextY;
        }

        _x[particle] = x;
        _y[particle] = y;
    }

    private void PushOut(int particle, byte[] grid, byte[] flags)
    {
        const float epsilon = FluidParams.COLLISION_EPSILON;
        const float maxX = Config.Width - epsilon;
        const float maxY = Config.Height - epsilon;

        float x = _x[particle];
        float y = _y[particle];
        if (x < epsilon)
            x = epsilon;
        else if (x > maxX)
            x = maxX;
        if (y < epsilon)
            y = epsilon;
        else if (y > maxY)
            y = maxY;

        int cellX = FastFloor(x);
        int cellY = FastFloor(y);
        if (!IsSolidFast(grid, flags, cellX, cellY))
        {
            _x[particle] = x;
            _y[particle] = y;
            return;
        }

        float bestDistance = float.PositiveInfinity;
        float bestX = x;
        float bestY = y;
        if (!IsSolidFast(grid, flags, cellX - 1, cellY))
        {
            float distance = x - cellX;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestX = cellX - epsilon;
                bestY = y;
            }
        }
        if (!IsSolidFast(grid, flags, cellX + 1, cellY))
        {
            float distance = cellX + 1f - x;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestX = cellX + 1f + epsilon;
                bestY = y;
            }
        }
        if (!IsSolidFast(grid, flags, cellX, cellY - 1))
        {
            float distance = y - cellY;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestX = x;
                bestY = cellY - epsilon;
            }
        }
        if (!IsSolidFast(grid, flags, cellX, cellY + 1))
        {
            float distance = cellY + 1f - y;
            if (distance < bestDistance)
            {
                bestX = x;
                bestY = cellY + 1f + epsilon;
                bestDistance = distance;
            }
        }
        if (!float.IsPositiveInfinity(bestDistance))
        {
            _x[particle] = bestX;
            _y[particle] = bestY;
            return;
        }

        float previousX = _previousX[particle];
        float previousY = _previousY[particle];
        if (!IsSolidFast(grid, flags, FastFloor(previousX), FastFloor(previousY)))
        {
            _x[particle] = previousX;
            _y[particle] = previousY;
            return;
        }

        int bestCellDistance = int.MaxValue;
        int freeX = -1;
        int freeY = -1;
        for (int dy = -8; dy <= 8; dy++)
        {
            for (int dx = -8; dx <= 8; dx++)
            {
                int candidateX = cellX + dx;
                int candidateY = cellY + dy;
                if (IsSolidFast(grid, flags, candidateX, candidateY))
                    continue;

                int distance = dx * dx + dy * dy;
                if (distance >= bestCellDistance)
                    continue;
                bestCellDistance = distance;
                freeX = candidateX;
                freeY = candidateY;
            }
        }

        if (freeX >= 0)
        {
            _x[particle] = freeX + 0.5f;
            _y[particle] = freeY + 0.5f;
        }
        else
        {
            _x[particle] = previousX;
            _y[particle] = previousY;
        }
    }

    private void Rasterize()
    {
        Span<float> field = _field;
        Span<int> cellCounts = _cellCounts;
        Span<float> gridPressure = _gridPressure;
        Span<byte> previousMask = _previousMask;
        Span<byte> nextMask = _nextMask;
        Span<byte> mask = _mask;

        field.Clear();
        cellCounts.Clear();
        gridPressure.Clear();
        mask.CopyTo(previousMask);

        int n = _particleCount;
        Span<float> px = _x.AsSpan(0, n);
        Span<float> py = _y.AsSpan(0, n);
        Span<float> pPressure = _pressure.AsSpan(0, n);

        for (int i = 0; i < n; i++)
        {
            float xi = px[i];
            float yi = py[i];
            float fieldX = xi - 0.5f;
            float fieldY = yi - 0.5f;
            int x0 = FastFloor(fieldX);
            int y0 = FastFloor(fieldY);
            float wx = fieldX - x0;
            float wy = fieldY - y0;
            float invWx = 1f - wx;
            float invWy = 1f - wy;

            if ((uint)x0 < Config.Width - 1 && (uint)y0 < Config.Height - 1)
            {
                int idx = y0 * Config.Width + x0;
                field[idx] += invWx * invWy;
                field[idx + 1] += wx * invWy;
                field[idx + Config.Width] += invWx * wy;
                field[idx + Config.Width + 1] += wx * wy;
            }
            else
            {
                Splat(x0, y0, invWx * invWy);
                Splat(x0 + 1, y0, wx * invWy);
                Splat(x0, y0 + 1, invWx * wy);
                Splat(x0 + 1, y0 + 1, wx * wy);
            }

            int cellX = FastFloor(xi);
            int cellY = FastFloor(yi);
            if ((uint)cellX >= Config.Width || (uint)cellY >= Config.Height)
                continue;
            int cell = cellY * Config.Width + cellX;
            cellCounts[cell]++;
            float pressure = pPressure[i];
            if (pressure > gridPressure[cell])
                gridPressure[cell] = pressure;
        }

        byte[] grid = _world.Grid;
        byte[] flags = Materials.Flags;
        const float waterOn = FluidParams.WATER_ON;
        const float waterOff = FluidParams.WATER_OFF;

        for (int cell = 0; cell < CellCount; cell++)
        {
            if ((flags[grid[cell]] & Materials.FlagSolid) != 0)
            {
                nextMask[cell] = 0;
            }
            else if (cellCounts[cell] > 0)
            {
                nextMask[cell] = 1;
            }
            else
            {
                float threshold = previousMask[cell] != 0 ? waterOff : waterOn;
                nextMask[cell] = field[cell] >= threshold ? (byte)1 : (byte)0;
            }
        }

        const float minFill = FluidParams.FIELD_MIN_FILL;
        for (int y = 1; y < Config.Height - 1; y++)
        {
            int row = y * Config.Width;
            for (int x = 1; x < Config.Width - 1; x++)
            {
                int cell = row + x;
                if (nextMask[cell] != 0 || (flags[grid[cell]] & Materials.FlagSolid) != 0 || field[cell] < minFill)
                    continue;

                int neighbors =
                    (nextMask[cell - 1] != 0 ? 1 : 0) +
                    (nextMask[cell + 1] != 0 ? 1 : 0) +
                    (nextMask[cell - Config.Width] != 0 ? 1 : 0) +
                    (nextMask[cell + Config.Width] != 0 ? 1 : 0);
                if (neighbors >= 3)
                    nextMask[cell] = 1;
            }
        }

        for (int cell = 0; cell < CellCount; cell++)
        {
            byte value = nextMask[cell];
            if (mask[cell] != value)
            {
                mask[cell] = value;
                _receiver.OnFluidMaskCellChanged(cell % Config.Width, cell / Config.Width);
            }
        }

        nextMask.Clear();
        _world.WaterActive = n > 0;
        _particleRasterDirty = false;
        _gridChanged = false;
        mask.CopyTo(previousMask);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Splat(int x, int y, float weight)
    {
        if (Inside(x, y))
            _field[Index(x, y)] += weight;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ClampVelocity(int particle)
    {
        float vx = _vx[particle];
        float vy = _vy[particle];
        float lengthSquared = vx * vx + vy * vy;
        if (lengthSquared <= FluidParams.MAX_SPEED_SQUARED)
            return;

        float scale = FluidParams.VMAX / MathF.Sqrt(lengthSquared);
        _vx[particle] = vx * scale;
        _vy[particle] = vy * scale;
    }

    private float GetMaximumSpeed()
    {
        int n = _particleCount;
        float maximumSquared = 0f;
        for (int i = 0; i < n; i++)
        {
            float speedSq = _vx[i] * _vx[i] + _vy[i] * _vy[i];
            if (speedSq > maximumSquared)
                maximumSquared = speedSq;
        }
        return MathF.Sqrt(maximumSquared);
    }

    private float GetAverageSpeed()
    {
        int n = _particleCount;
        if (n == 0)
            return 0f;

        float totalSpeed = 0f;
        for (int i = 0; i < n; i++)
            totalSpeed += MathF.Sqrt(_vx[i] * _vx[i] + _vy[i] * _vy[i]);
        return totalSpeed / n;
    }

    private bool CheckFiniteState()
    {
        int n = _particleCount;
        for (int i = 0; i < n; i++)
        {
            if (!float.IsFinite(_x[i]) || !float.IsFinite(_y[i]) ||
                !float.IsFinite(_vx[i]) || !float.IsFinite(_vy[i]) ||
                !float.IsFinite(_pressure[i]))
                return false;
        }
        return true;
    }

    private void ResetStepMetrics(bool captureMetrics)
    {
        if (!captureMetrics)
            return;

        LastSolverStopwatchTicks = 0;
        LastRasterStopwatchTicks = 0;
        LastPairBuildStopwatchTicks = 0;
        LastConstraintStopwatchTicks = 0;
        LastMovementStopwatchTicks = 0;
        LastViscosityStopwatchTicks = 0;
        LastPairCandidateChecks = 0;
        LastPairAccepted = 0;
        LastSpatialHashStopwatchTicks = 0;
        LastPairCandidateStopwatchTicks = 0;
        LastGeometryDensityPassStopwatchTicks = 0;
        LastLambdaStopwatchTicks = 0;
        LastCorrectionStopwatchTicks = 0;
        LastPressureRebuildStopwatchTicks = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int FastFloor(float value)
        => value >= 0f ? (int)value : (int)MathF.Floor(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Inside(int x, int y)
        => (uint)x < Config.Width && (uint)y < Config.Height;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Index(int x, int y)
        => y * Config.Width + x;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool IsSolid(int x, int y)
    {
        byte material = _world.Get(x, y);
        return (Materials.Flags[material] & Materials.FlagSolid) != 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsSolidFast(byte[] grid, byte[] flags, int x, int y)
    {
        if ((uint)x >= Config.Width || (uint)y >= Config.Height)
            return true;
        return (flags[grid[y * Config.Width + x]] & Materials.FlagSolid) != 0;
    }

    private ulong CalculateStateHash()
    {
        ulong hash = 14695981039346656037UL;
        int n = _particleCount;
        hash = Mix(hash, (uint)n);
        for (int i = 0; i < n; i++)
        {
            hash = Mix(hash, BitConverter.SingleToUInt32Bits(_x[i]));
            hash = Mix(hash, BitConverter.SingleToUInt32Bits(_y[i]));
            hash = Mix(hash, BitConverter.SingleToUInt32Bits(_vx[i]));
            hash = Mix(hash, BitConverter.SingleToUInt32Bits(_vy[i]));
            hash = Mix(hash, BitConverter.SingleToUInt32Bits(_pressure[i]));
        }
        return hash;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Mix(ulong hash, uint value)
        => unchecked((hash ^ value) * 1099511628211UL);
}
