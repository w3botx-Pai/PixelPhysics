using System;
using Godot;
using PixelPhysics.Sim;

namespace SandPort;

/// <summary>
/// M5: Orquesta entrada (teclado/ratón/táctil), simulación autoritativa, audio, explosiones,
/// partículas y cámara. La entrada del jugador se entrega POR TICK, no por evento de frame.
/// </summary>
public partial class Main : Node2D
{
    private const ulong WorldSeed = 0x9E3779B97F4A7C15UL;
    private const float StartX = 50f;
    private const float StartY = 20f;

    private Simulation _sim = null!;
    private readonly TickClock _clock = new TickClock();

    private WorldRenderer _renderer = null!;
    private ParticleRenderer _particleRenderer = null!;
    private BrushCursor _cursor = null!;
    private Hud _hud = null!;
    private AudioFx _audio = null!;

    private PlayerNode _playerNode = null!;

    private byte _tool = Materials.Sand;
    private int _brush = 3;
    private bool _eraseMode;

    // Estado del puntero
    private bool _active;
    private bool _rightButton;
    private bool _hasLast;
    private int _lastX;
    private int _lastY;
    private int _aimX;
    private int _aimY;

    // Pintado táctil: se sigue un dedo concreto para no depender del ratón emulado.
    private int _paintTouch = -1;
    private int _touchLastX;
    private int _touchLastY;
    private bool _hasTouchLast;
    private Vector2 _touchWorld;

    private double _hudTimer;
    private int _repainted;
    private float _shakeTime;
    private float _explosionCooldown;
    private float _placeSoundCooldown;

    public override void _Ready()
    {
        RegisterInputActions();

        _sim = new Simulation(WorldSeed);
        DemoWorld.Enqueue(_sim);
        _sim.RespawnPlayer(StartX, StartY);

        // 1. Render del mundo (fondo)
        _renderer = new WorldRenderer();
        AddChild(_renderer);

        // 2. Render de partículas (encima del mundo)
        _particleRenderer = new ParticleRenderer { World = _sim.World };
        AddChild(_particleRenderer);

        // 3. Jugador (encima de todo)
        _playerNode = new PlayerNode();
        _playerNode.Initialize(_sim.Player);
        AddChild(_playerNode);

        // 4. Interfaz (los botones táctiles también funcionan con ratón)
        _cursor = new BrushCursor();
        AddChild(_cursor);

        _hud = new Hud();
        AddChild(_hud);
        _hud.ToolSelected += tool => _tool = tool;
        _hud.BrushDelta += delta => _brush = Math.Clamp(_brush + delta, 1, 16);
        _hud.EraseToggled += on => _eraseMode = on;
        _hud.ResetPressed += ResetWorld;
        _hud.ExplosionPressed += () => TryExplode(_aimX, _aimY);

        // 5. Audio sintetizado (sin assets)
        _audio = new AudioFx();
        AddChild(_audio);
    }

    public override void _Process(double delta)
    {
        if (_explosionCooldown > 0f)
        {
            _explosionCooldown -= (float)delta;
        }
        if (_placeSoundCooldown > 0f)
        {
            _placeSoundCooldown -= (float)delta;
        }

        Vector2 aim = GetLocalMousePosition();
        _aimX = Math.Clamp(Mathf.FloorToInt(aim.X), -32, Config.Width + 32);
        _aimY = Math.Clamp(Mathf.FloorToInt(aim.Y), -32, Config.Height + 32);

        HandlePointer();

        // La entrada se muestrea por tick. El flanco del salto lo calcula PlayerBody.
        int ticks = _clock.Consume(delta);
        for (int i = 0; i < ticks; i++)
        {
            _sim.Step(BuildInput());
        }

        _repainted = _renderer.Redraw(_sim.View);
        _playerNode.QueueRedraw();

        UpdateCameraShake(delta);
        UpdateCursor();
        UpdateHud(delta);
    }

    /// <summary>
    /// Teclado + táctil. Los "tap" se consumen dentro del tick (no del frame) para no perder
    /// pulsaciones rápidas cuando un frame no ejecuta ningún tick.
    /// </summary>
    private PlayerInput BuildInput() => new(
        Input.IsActionPressed("move_left") || _hud.TouchLeftHeld || _hud.ConsumeLeftTap(),
        Input.IsActionPressed("move_right") || _hud.TouchRightHeld || _hud.ConsumeRightTap(),
        Input.IsActionPressed("jump") || _hud.TouchJumpHeld || _hud.ConsumeJumpTap());

    private void RegisterInputActions()
    {
        AddAction("move_left", Key.A, Key.Left);
        AddAction("move_right", Key.D, Key.Right);
        AddAction("jump", Key.Space, Key.W, Key.Up);
    }

    private static void AddAction(StringName action, params Key[] keys)
    {
        if (!InputMap.HasAction(action))
        {
            InputMap.AddAction(action);
        }
        foreach (Key key in keys)
        {
            var ev = new InputEventKey { PhysicalKeycode = key };
            InputMap.ActionAddEvent(action, ev);
        }
    }

    private void ResetWorld()
    {
        DemoWorld.Enqueue(_sim);
        _sim.RespawnPlayer(StartX, StartY);
    }

    private void UpdateCameraShake(double delta)
    {
        if (_shakeTime > 0)
        {
            _shakeTime -= (float)delta;
            float intensity = _shakeTime * 15f;
            Vector2 offset = new Vector2(
                (float)GD.RandRange(-intensity, intensity),
                (float)GD.RandRange(-intensity, intensity));

            // Movemos la vista, NO el Main, para que el ratón siga apuntando bien.
            _renderer.Position = offset;
            _particleRenderer.Position = offset;
            _playerNode.Position = offset;
        }
        else
        {
            _renderer.Position = Vector2.Zero;
            _particleRenderer.Position = Vector2.Zero;
            _playerNode.Position = Vector2.Zero;
        }
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventScreenTouch touch)
        {
            HandleTouch(touch);
            return;
        }
        if (@event is InputEventScreenDrag drag)
        {
            HandleTouchDrag(drag);
            return;
        }

        if (@event is InputEventMouseButton mb &&
            (mb.ButtonIndex == MouseButton.Left || mb.ButtonIndex == MouseButton.Right))
        {
            if (mb.Pressed)
            {
                _active = true;
                _rightButton = mb.ButtonIndex == MouseButton.Right;
                _hasLast = false;
            }
            else
            {
                _active = false;
                _hasLast = false;
            }
        }
        else if (@event is InputEventKey key && key.Pressed && !key.Echo)
        {
            if (key.Keycode == Key.X)
            {
                TryExplode(_aimX, _aimY);
            }
            else
            {
                HandleKey(key.Keycode);
            }
        }
    }

    private void TryExplode(int x, int y)
    {
        if (_explosionCooldown > 0f) return;

        _sim.Enqueue(SimCommand.Explode(x, y, 14));
        _shakeTime = 0.3f;
        _explosionCooldown = 0.18f;
        _audio.Explosion();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut || what == NotificationWMWindowFocusOut)
        {
            _active = false;
            _hasLast = false;
            _hud?.ReleaseTouchControls();
        }
    }

    private void HandleKey(Key keycode)
    {
        byte tool = keycode switch
        {
            Key.Key1 => Materials.Stone,
            Key.Key2 => Materials.Sand,
            Key.Key3 => Materials.Water,
            Key.Key4 => Materials.Wood,
            Key.Key5 => Materials.Fire,
            Key.Key6 => Materials.Steam,
            Key.Key7 => Materials.Ash,
            _ => Materials.Empty,
        };
        if (tool != Materials.Empty)
        {
            _tool = tool;
            _hud.SelectTool(tool);
            return;
        }

        switch (keycode)
        {
            case Key.Bracketleft:
                _brush = Math.Max(1, _brush - 1);
                break;
            case Key.Bracketright:
                _brush = Math.Min(16, _brush + 1);
                break;
            case Key.E:
                _eraseMode = !_eraseMode;
                _hud.SetErase(_eraseMode);
                break;
            case Key.R:
                ResetWorld();
                break;
        }
    }

    private void HandleTouch(InputEventScreenTouch touch)
    {
        if (!touch.Pressed)
        {
            if (touch.Index == _paintTouch)
            {
                PaintTouchAt(touch.Position);
                _paintTouch = -1;
                _hasTouchLast = false;
            }
            return;
        }

        if (_paintTouch >= 0 || _hud.BlocksPoint(touch.Position)) return;

        _paintTouch = touch.Index;
        _hasTouchLast = false;
        PaintTouchAt(touch.Position);
    }

    private void HandleTouchDrag(InputEventScreenDrag drag)
    {
        if (drag.Index != _paintTouch) return;
        PaintTouchAt(drag.Position);
    }

    private void PaintTouchAt(Vector2 screenPosition)
    {
        Vector2 local = MakeCanvasPositionLocal(screenPosition);
        _touchWorld = local;
        int x = Math.Clamp(Mathf.FloorToInt(local.X), -32, Config.Width + 32);
        int y = Math.Clamp(Mathf.FloorToInt(local.Y), -32, Config.Height + 32);
        _aimX = x;
        _aimY = y;
        PaintStroke(x, y, _eraseMode ? Materials.Empty : _tool,
            ref _touchLastX, ref _touchLastY, ref _hasTouchLast);
    }

    private void HandlePointer()
    {
        if (_paintTouch >= 0 || !_active) return;

        Vector2 p = GetLocalMousePosition();
        int x = Math.Clamp(Mathf.FloorToInt(p.X), -32, Config.Width + 32);
        int y = Math.Clamp(Mathf.FloorToInt(p.Y), -32, Config.Height + 32);
        PaintStroke(x, y, (_rightButton || _eraseMode) ? Materials.Empty : _tool,
            ref _lastX, ref _lastY, ref _hasLast);
    }

    /// <summary>Pinta el segmento entre dos celdas (o solo la actual) con el pincel activo.</summary>
    private void PaintStroke(int x, int y, byte material, ref int lastX, ref int lastY, ref bool hasLast)
    {
        if (hasLast && (x != lastX || y != lastY))
        {
            int dx = x - lastX;
            int dy = y - lastY;
            int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
            int stride = Math.Max(1, _brush);
            for (int d = stride; d < dist; d += stride)
            {
                Paint(lastX + dx * d / dist, lastY + dy * d / dist, material);
            }
        }
        Paint(x, y, material);
        lastX = x;
        lastY = y;
        hasLast = true;
    }

    private void Paint(int x, int y, byte material)
    {
        _sim.Enqueue(SimCommand.PaintCircle(x, y, _brush, material, false));
        if (_placeSoundCooldown <= 0f)
        {
            _audio.Place();
            _placeSoundCooldown = 0.07f;
        }
    }

    private void UpdateCursor()
    {
        Vector2 p = _paintTouch >= 0 ? _touchWorld : GetLocalMousePosition();
        var center = new Vector2(Mathf.Floor(p.X) + 0.5f, Mathf.Floor(p.Y) + 0.5f);
        bool shown = _paintTouch >= 0 || !DisplayServer.IsTouchscreenAvailable() || _active;
        _cursor.Set(center, _brush, (_rightButton && _active) || _eraseMode, shown);
    }

    private void UpdateHud(double delta)
    {
        _hudTimer += delta;
        if (_hudTimer < 0.2) return;
        _hudTimer = 0.0;

        string erase = _eraseMode ? " (borrar)" : string.Empty;
        int water = _sim.World.Fluid is FluidSystem fluid ? fluid.Size : 0;
        _hud.SetStatus(
            $"FPS {Engine.GetFramesPerSecond():0} | tick {_sim.Tick} | chunks {_sim.World.Chunks.AwakeCount()}/{Config.ChunkCount} | repaint {_repainted} | agua {water}\n" +
            $"[{Materials.Name(_tool)}] pincel {_brush}{erase} | Jugador: {(_sim.Player.IsGrounded ? "Suelo" : (_sim.Player.IsBuried ? "Enterrado" : "Aire"))} | Escombro: {_sim.World.ParticleCount}\n" +
            "WASD/Espacio o botones táctiles. Clic o toque para pintar, clic derecho/E borrar, X o BOOM explotar. 1-7 material.");
    }
}
