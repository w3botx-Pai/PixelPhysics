namespace PixelPhysics.Sim;

public interface IWorldView
{
    byte[] Cells { get; }
    uint[] ChunkVersions { get; }

    // M3: escombro balístico.
    BallisticParticle[] Particles { get; }
    int ParticleCount { get; }

    // M4: el agua vive en el SPH; la vista recibe su máscara rasterizada.
    byte[] WaterMask { get; }
    bool WaterActive { get; }
}