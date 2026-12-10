namespace PixelPhysics.Sim;

public interface IParticleReceiver
{
    void OnFluidParticleAdded(int x, int y);
    void OnFluidMaskCellChanged(int x, int y);
}
