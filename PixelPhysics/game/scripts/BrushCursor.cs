using Godot;

namespace SandPort;

/// <summary>Círculo que muestra el tamaño del pincel. Se añade DESPUÉS del renderer para dibujarse encima.</summary>
public partial class BrushCursor : Node2D
{
    private Vector2 _center;
    private float _radius;
    private bool _erase;
    private bool _shown;

    public void Set(Vector2 cellCenter, int radius, bool erase, bool shown)
    {
        _center = cellCenter;
        _radius = radius;
        _erase = erase;
        _shown = shown;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (!_shown)
        {
            return;
        }
        Color color = _erase ? new Color(1f, 0.35f, 0.35f, 0.95f) : new Color(0.35f, 1f, 0.5f, 0.95f);
        DrawArc(_center, _radius + 0.5f, 0f, Mathf.Tau, 32, color, 1f);
    }
}
