using Godot;
using PixelPhysics.Sim;

namespace SandPort;

public partial class PlayerNode : Node2D
{
    public PlayerBody Body { get; private set; } = null!;

    public void Initialize(PlayerBody body)
    {
        Body = body;
    }

    public override void _Draw()
    {
        if (Body == null) return;

        // Dibujamos un rectángulo azul que representa al jugador (6x12)
        var rect = new Rect2(Body.X, Body.Y, PlayerBody.Width, PlayerBody.Height);
        DrawRect(rect, new Color(0.2f, 0.6f, 1f)); // Azul

        // Si está en el suelo, dibujamos una línea verde abajo para saber que pisa firme
        if (Body.IsGrounded)
        {
            DrawLine(new Vector2(Body.X, Body.Y + PlayerBody.Height), 
                     new Vector2(Body.X + PlayerBody.Width, Body.Y + PlayerBody.Height), 
                     Colors.Green, 1f);
        }
    }
}