using System;

namespace PixelPhysics.Sim;

/// <summary>Entrada del jugador para UN tick. En multijugador viaja con el tick, no con el frame.</summary>
public readonly struct PlayerInput
{
    public readonly bool Left;
    public readonly bool Right;
    public readonly bool Jump;

    public PlayerInput(bool left, bool right, bool jump)
    {
        Left = left;
        Right = right;
        Jump = jump;
    }

    public static PlayerInput None => default;
}

/// <summary>
/// Jugador AABB 4x12 con colisiones direccionales y barrido de 0.5 celdas.
/// Posición y velocidad en Q16.16: nada de float en la lógica autoritativa.
/// Las propiedades públicas float son solo para render/tests.
/// </summary>
public class PlayerBody
{
    private Fix _x;
    private Fix _y;
    private Fix _velX;
    private Fix _velY;

    // Tamaño exacto de Phaser: 4x12 celdas
    public const int Width = 4;
    public const int Height = 12;

    // ============================================================
    // ESTADOS FÍSICOS Y DE ENTORNO
    // ============================================================
    public bool IsGrounded;       // toca suelo firme o granular (arena/ceniza)
    public bool IsBuried;         // cubierto por más de 8 celdas de material granular
    public bool IsInSoftMaterial; // pisando ceniza (cede)

    private int _coyoteTimer;
    private int _jumpBuffer;
    private bool _jumpHeld;       // para detectar el FLANCO de la tecla (jumpPressed del JS)

    public int CoyoteTimer => _coyoteTimer;
    public int JumpBuffer => _jumpBuffer;
    public bool JumpHeld => _jumpHeld;

    // ============================================================
    // ENTRADAS DEL JUGADOR (nivel; el flanco se calcula dentro)
    // ============================================================
    public bool InputLeft;
    public bool InputRight;
    public bool InputJump;

    // ============================================================
    // CONSTANTES DE FÍSICA (todas exactas, por tick)
    // ============================================================
    private static readonly Fix GravityStep = Fix.FromRatio(900, 30);   // 30/tick
    private static readonly Fix AccelStep = Fix.FromRatio(1400, 30);    // 46.6667/tick
    private static readonly Fix MaxVx = Fix.FromInt(90);
    private static readonly Fix MaxVy = Fix.FromInt(280);
    private static readonly Fix JumpVelocity = Fix.FromInt(-240);

    private static readonly Fix StepSize = Fix.Half;                   // 0.5 celdas
    private static readonly Fix AutoStepHeight = Fix.FromRatio(3, 2);
    private static readonly Fix HeightFix = Fix.FromInt(Height);
    private static readonly Fix WidthFix = Fix.FromInt(Width);
    private static readonly Fix HalfMargin = Fix.Half;
    private static readonly Fix EdgeEpsilon = Fix.FromRatio(1, 1000);
    private static readonly Fix UnitFix = Fix.One;

    private static readonly Fix FrictionWater = Fix.FromRatio(70, 100);
    private static readonly Fix FrictionBuried = Fix.FromRatio(60, 100);
    private static readonly Fix FrictionSoft = Fix.FromRatio(70, 100);
    private static readonly Fix FrictionNormal = Fix.FromRatio(82, 100);
    private static readonly Fix SpeedWater = Fix.Half;
    private static readonly Fix SpeedBuried = Fix.FromRatio(40, 100);
    private static readonly Fix SpeedSoft = Fix.FromRatio(70, 100);
    private static readonly Fix GravityWater = Fix.FromRatio(35, 100);
    private static readonly Fix GravityBuried = Fix.Half;
    private static readonly Fix GravitySoft = Fix.FromRatio(70, 100);
    private static readonly Fix JumpWater = Fix.FromRatio(55, 100);

    private const int CoyoteTicks = 6;     // 0.2 segundos de gracia para saltar
    private const int JumpBufferTicks = 6; // 0.2 segundos de gracia para registrar el salto
    private const int GranularBuriedCells = 8; // más de 8 celdas = enterrado
    private const int GranularSinkCells = 8;   // profundidad máxima de hundimiento en ceniza

    // ============================================================
    // VISTA FLOAT (solo render/tests)
    // ============================================================
    public float X => _x.ToFloat();
    public float Y => _y.ToFloat();
    public float VelX => _velX.ToFloat();
    public float VelY => _velY.ToFloat();
    public Fix XFix => _x;
    public Fix YFix => _y;
    public Fix VelXFix => _velX;
    public Fix VelYFix => _velY;

    public PlayerBody(float startX, float startY)
    {
        _x = Fix.FromFloat(startX);
        _y = Fix.FromFloat(startY);
    }

    /// <summary>Reaparecer en (x, y) limpiando velocidad, sensores y timers.</summary>
    public void Respawn(float x, float y)
    {
        _x = Fix.FromFloat(x);
        _y = Fix.FromFloat(y);
        _velX = Fix.Zero;
        _velY = Fix.Zero;
        IsGrounded = false;
        IsBuried = false;
        IsInSoftMaterial = false;
        _coyoteTimer = 0;
        _jumpBuffer = 0;
        _jumpHeld = false;
        InputLeft = false;
        InputRight = false;
        InputJump = false;
    }

    /// <summary>Entrada por tick, la vía que usará la simulación autoritativa.</summary>
    public void Step(World world, in PlayerInput input)
    {
        InputLeft = input.Left;
        InputRight = input.Right;
        InputJump = input.Jump;
        Step(world);
    }

    // ============================================================
    // BUCLE PRINCIPAL DE FÍSICA (Llamado en cada Tick)
    // ============================================================
    public void Step(World world)
    {
        // 0. El original usaba jumpPressed (flanco), no el nivel de la tecla.
        bool jumpPressed = InputJump && !_jumpHeld;
        _jumpHeld = InputJump;

        // 1. Evaluar el entorno
        int granularCells = CountGranular(world);
        IsBuried = granularCells > GranularBuriedCells;
        IsInSoftMaterial = CheckSoftMaterialBelow(world);
        bool water = InWater(world);

        // 2. Modificadores de velocidad y gravedad según el material
        Fix speedMod = water ? SpeedWater : (IsBuried ? SpeedBuried : (IsInSoftMaterial ? SpeedSoft : UnitFix));
        Fix gravityMod = water ? GravityWater : (IsBuried ? GravityBuried : (IsInSoftMaterial ? GravitySoft : UnitFix));
        Fix jumpMod = water ? JumpWater : UnitFix;

        // 3. Suelo. Incluye arena y ceniza: si no, no se arma el coyote ni el salto.
        //    Cuando está enterrado (>8 celdas) deja de considerarse suelo: toca nadar.
        IsGrounded = !IsBuried && HasSupportBelow(world);
        if (IsGrounded)
            _coyoteTimer = CoyoteTicks;
        else if (_coyoteTimer > 0)
            _coyoteTimer--;

        // 4. Jump Buffer (flanco de la tecla)
        if (jumpPressed)
            _jumpBuffer = JumpBufferTicks;
        else if (_jumpBuffer > 0)
            _jumpBuffer--;

        // 5. Aceleración y fricción horizontal
        if (InputLeft)
            _velX -= AccelStep * speedMod;
        if (InputRight)
            _velX += AccelStep * speedMod;

        if (!InputLeft && !InputRight)
        {
            Fix friction = water ? FrictionWater
                : IsBuried ? FrictionBuried
                : IsInSoftMaterial ? FrictionSoft
                : FrictionNormal;
            _velX = _velX * friction;
        }

        // 6. Aplicar gravedad
        _velY += GravityStep * gravityMod;
        if (water && _velY > Fix.FromInt(80))
            _velY = Fix.FromInt(80); // El agua frena la caída

        // 7. Limitar velocidades
        Fix maxVx = MaxVx * speedMod;
        _velX = Fix.Clamp(_velX, -maxVx, maxVx);
        _velY = Fix.Clamp(_velY, -MaxVy, MaxVy);

        // 8. Ejecutar salto o nado (buffered + coyote)
        if (_jumpBuffer > 0)
        {
            if (IsBuried)
            {
                // Nadar hacia arriba dentro de arena/ceniza. La cabeza nunca bloquea granular.
                _velY = Fix.FromInt(-180);
                _jumpBuffer = 0;
            }
            else if (IsGrounded || _coyoteTimer > 0)
            {
                _velY = JumpVelocity * jumpMod;
                IsGrounded = false;
                _coyoteTimer = 0;
                _jumpBuffer = 0;
            }
            else if (water)
            {
                _velY = Fix.FromInt(-120);
                _jumpBuffer = 0;
            }
        }

        // 9. Aplicar movimiento físico real (dt = 1/30)
        MoveX(world, _velX / 30);
        MoveY(world, _velY / 30);

        // 9b. El jugador desplaza el agua de su AABB (stir del original, ahora autoritativo).
        world.Fluid.Stir(
            _x.ToFloat(), _y.ToFloat(),
            WidthFix.ToFloat(), HeightFix.ToFloat(),
            _velX.ToFloat(), _velY.ToFloat());

        // 10. Actualizar el estado del suelo tras moverse
        IsGrounded = !IsBuried && HasSupportBelow(world);
        if (IsGrounded && _velY > Fix.Zero)
            _velY = Fix.Zero;
    }

    // ============================================================
    // MOVIMIENTO HORIZONTAL (Con Auto-Paso / Auto-Step)
    // ============================================================
    private void MoveX(World world, Fix dx)
    {
        if (dx.Raw == 0) return;

        int dir = Fix.Sign(dx);
        Fix remaining = Fix.Abs(dx);

        while (remaining.Raw > 0)
        {
            Fix step = Fix.Min(remaining, StepSize);
            Fix nx = _x + step * dir;

            if (CanMoveHorizontally(world, nx, _y, dir))
            {
                _x = nx;
            }
            else if (IsGrounded && TryStepUp(world, nx, dir))
            {
                _x = nx; // TryStepUp ya nos ha subido la Y
            }
            else
            {
                _velX = Fix.Zero; // Chocamos con una pared real
                return;
            }
            remaining -= step;
        }
    }

    // Intenta subir un escalón de 1 bloque si estamos en el suelo
    private bool TryStepUp(World world, Fix nx, int dir)
    {
        Fix lift = StepSize;
        while (lift <= AutoStepHeight)
        {
            Fix ny = _y - lift;
            if (!RockInRows(world, nx, ny.FloorToInt(), _y.FloorToInt()) &&
                CanMoveHorizontally(world, nx, ny, dir))
            {
                _y = ny;
                return true;
            }
            lift += StepSize;
        }
        return false;
    }

    // ============================================================
    // MOVIMIENTO VERTICAL (Hacia abajo y hacia arriba)
    // ============================================================
    private void MoveY(World world, Fix dy)
    {
        if (dy.Raw == 0) return;

        int dir = Fix.Sign(dy);
        Fix remaining = Fix.Abs(dy);

        while (remaining.Raw > 0)
        {
            Fix step = Fix.Min(remaining, StepSize);
            Fix ny = _y + step * dir;

            bool canMove = dir > 0 ? CanMoveDown(world, ny) : CanMoveUp(world, ny);

            if (canMove)
            {
                _y = ny;
            }
            else
            {
                _velY = Fix.Zero; // Nos frenamos contra el suelo o el techo
                return;
            }
            remaining -= step;
        }
    }

    // ============================================================
    // LÓGICA DE COLISIONES DIRECCIONALES
    // ============================================================

    // Comprueba la fila de los pies.
    private bool CanMoveDown(World world, Fix y)
    {
        int bottomRow = (y + HeightFix - EdgeEpsilon).FloorToInt();
        int x0 = _x.FloorToInt();
        int x1 = (_x + WidthFix - EdgeEpsilon).FloorToInt();

        for (int cx = x0; cx <= x1; cx++)
        {
            byte mat = world.Get(cx, bottomRow);
            byte flags = Materials.Flags[mat];

            // La ceniza cede: deja hundirse despacio mientras no esté enterrado.
            if ((flags & Materials.FlagSoft) != 0)
            {
                if (!IsBuried && CountGranular(world) < GranularSinkCells) return true;
                return false;
            }

            // Piedra, arena y demás sólidos bloquean la caída.
            if ((flags & Materials.FlagSolid) != 0) return false;
        }
        return true;
    }

    // Comprueba la fila de la cabeza.
    private bool CanMoveUp(World world, Fix y)
    {
        int topRow = y.FloorToInt();
        int x0 = _x.FloorToInt();
        int x1 = (_x + WidthFix - EdgeEpsilon).FloorToInt();

        for (int cx = x0; cx <= x1; cx++)
        {
            byte mat = world.Get(cx, topRow);
            byte flags = Materials.Flags[mat];
            // Piedra bloquea; arena/ceniza (Granular) NO bloquea hacia arriba: puedes nadar.
            if ((flags & Materials.FlagSolid) != 0 && (flags & Materials.FlagGranular) == 0) return false;
        }
        return true;
    }

    // Comprueba la columna lateral.
    // La arena NUNCA se atraviesa en horizontal, ni siquiera enterrado: un montículo
    // no puede convertirse en niebla. El escape de estar enterrado es nadar hacia arriba.
    // La ceniza es blanda y sí cede, para poder vadearla.
    private bool CanMoveHorizontally(World world, Fix x, Fix y, int dir)
    {
        int checkCol = dir > 0 ? (x + WidthFix - EdgeEpsilon).FloorToInt() : x.FloorToInt();
        int y0 = y.FloorToInt();
        int y1 = (y + HeightFix - EdgeEpsilon).FloorToInt();

        for (int cy = y0; cy <= y1; cy++)
        {
            byte mat = world.Get(checkCol, cy);
            byte flags = Materials.Flags[mat];

            // Piedra bloquea siempre
            if ((flags & Materials.FlagSolid) != 0 && (flags & Materials.FlagGranular) == 0) return false;

            // Arena: bloquea siempre. Ceniza (granular + soft): cede.
            if ((flags & Materials.FlagGranular) != 0 && (flags & Materials.FlagSoft) == 0) return false;
        }
        return true;
    }

    // ============================================================
    // SENSORES (Suelo, Agua y Materiales)
    // ============================================================

    // Revisa si hay una pared de piedra que impida subir el escalón
    private bool RockInRows(World world, Fix x, int rowA, int rowB)
    {
        int x0 = x.FloorToInt();
        int x1 = (x + WidthFix - EdgeEpsilon).FloorToInt();
        for (int cy = rowA; cy <= rowB; cy++)
        {
            for (int cx = x0; cx <= x1; cx++)
            {
                byte flags = Materials.Flags[world.Get(cx, cy)];
                if ((flags & Materials.FlagSolid) != 0 && (flags & Materials.FlagGranular) == 0) return true;
            }
        }
        return false;
    }

    // Sensa si hay apoyo justo debajo (piedra, arena o ceniza).
    // La ceniza cuenta como apoyo para que coyote/salto funcionen sobre ella.
    private bool HasSupportBelow(World world)
    {
        int checkY = (_y + HeightFix + HalfMargin).FloorToInt();
        int x0 = _x.FloorToInt();
        int x1 = (_x + WidthFix - EdgeEpsilon).FloorToInt();

        for (int cx = x0; cx <= x1; cx++)
        {
            byte flags = Materials.Flags[world.Get(cx, checkY)];
            if ((flags & Materials.FlagSolid) != 0) return true;
        }
        return false;
    }

    // Comprueba si estamos pisando ceniza
    private bool CheckSoftMaterialBelow(World world)
    {
        int checkY = (_y + HeightFix + HalfMargin).FloorToInt();
        int cx = (_x + Fix.FromInt(Width / 2)).FloorToInt();
        return (Materials.Flags[world.Get(cx, checkY)] & Materials.FlagSoft) != 0;
    }

    // Comprueba si estamos dentro de agua (grid o máscara del SPH)
    private bool InWater(World world)
    {
        int cx = (_x + Fix.FromInt(Width / 2)).FloorToInt();
        int cy = (_y + HeightFix - Fix.One).FloorToInt();
        return (Materials.Flags[world.Get(cx, cy)] & Materials.FlagLiquid) != 0 || world.HasWater(cx, cy);
    }

    // Cuenta cuántas celdas de arena/ceniza nos cubren
    private int CountGranular(World world)
    {
        int x0 = _x.FloorToInt();
        int x1 = (_x + WidthFix - EdgeEpsilon).FloorToInt();
        int y0 = _y.FloorToInt();
        int y1 = (_y + HeightFix - EdgeEpsilon).FloorToInt();
        int count = 0;

        for (int cy = y0; cy <= y1; cy++)
        {
            for (int cx = x0; cx <= x1; cx++)
            {
                if ((Materials.Flags[world.Get(cx, cy)] & Materials.FlagGranular) != 0) count++;
            }
        }
        return count;
    }
}
