using Godot;
using PixelPhysics.Sim;

namespace SandPort;

public partial class ParticleRenderer : Node2D
{
    public World World { get; set; } = null!;

    public override void _Process(double delta)
    {
        QueueRedraw(); // Se redibuja cada frame para que las partículas se muevan fluidas
    }

    public override void _Draw()
    {
        if (World == null) return;

        for (int i = 0; i < World.ParticleCount; i++)
        {
            ref readonly BallisticParticle p = ref World.Particles[i];
            
            // Las partículas de ceniza son visualmente más pequeñas
            float size = (p.Material == Materials.Ash) ? 0.5f : 1f;
            var rect = new Rect2(p.X.ToFloat(), p.Y.ToFloat(), size, size);
            DrawRect(rect, Palette.ToColor(p.Material));
        }
    }
}