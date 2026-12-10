using PixelPhysics.Sim;
using Xunit;

namespace PixelPhysics.Sim.Tests;

public class PlayerTests
{
    [Fact]
    public void Gravity_PullsPlayerDown_UntilHittingStone()
    {
        var sim = new Simulation(1);
        sim.World.FillRect(0, 100, Config.Width, 1, Materials.Stone);
        
        var player = new PlayerBody(50, 50);
        
        for (int i = 0; i < 100; i++)
        {
            player.Step(sim.World);
        }

        Assert.Equal(88f, player.Y, 1.5f);
        Assert.True(player.IsGrounded);
        Assert.Equal(0f, player.VelY);
    }

    [Fact]
    public void Player_CannotPassThroughWall()
    {
        var sim = new Simulation(1);
        sim.World.FillRect(60, 0, 1, Config.Height, Materials.Stone);
        sim.World.FillRect(0, 100, Config.Width, 1, Materials.Stone);
        
        var player = new PlayerBody(50, 88);
        player.InputRight = true;
        
        for (int i = 0; i < 50; i++)
        {
            player.Step(sim.World);
        }

        // El jugador se detiene justo antes de la pared (X=60). 
        // Con ancho 4 y pasos de 0.5, se detiene entre 55.5 y 56.0.
        Assert.True(player.X > 55.0f && player.X <= 56.0f, $"El jugador atravesó la pared o se detuvo antes. X: {player.X}");
    }

    [Fact]
    public void AutoStep_ClimbsOneBlockHigh()
    {
        var sim = new Simulation(1);
        sim.World.FillRect(0, 100, Config.Width, 1, Materials.Stone);
        sim.World.FillRect(55, 99, 5, 1, Materials.Stone);

        var player = new PlayerBody(50, 88);
        player.InputRight = true;

        for (int i = 0; i < 20; i++)
        {
            player.Step(sim.World);
        }

        Assert.Equal(87f, player.Y, 1.0f);
        Assert.True(player.X > 55);
    }

    [Fact]
    public void CoyoteTime_AllowsJumpingShortlyAfterLeavingEdge()
    {
        var sim = new Simulation(1);
        sim.World.FillRect(0, 100, 50, 1, Materials.Stone); // Suelo de 0 a 49

        var player = new PlayerBody(40, 88); // Centro = 42. Claramente sobre el suelo.
        
        // 1. Toca suelo (activa el Coyote Time)
        player.Step(sim.World); 
        Assert.True(player.IsGrounded);

        // 2. Camina hacia la derecha hasta salirse de la plataforma
        player.InputRight = true;
        for (int i = 0; i < 8; i++) 
        {
            player.Step(sim.World); 
        }
        player.InputRight = false;
        
        // En este punto, acaba de salir de la plataforma y está en el aire
        Assert.False(player.IsGrounded); 

        // 3. Intenta saltar inmediatamente (usando el Coyote Time)
        player.InputJump = true;
        player.Step(sim.World);

        Assert.True(player.VelY < 0, $"El jugador no saltó. VelY: {player.VelY}");
    }

    // ============================================================
    // CENIZA (FlagSoft + FlagGranular): los bugs reportados
    // ============================================================

    [Fact]
    public void Ash_ShallowPile_DoesNotTrapPlayer_AndJumpWorks()
    {
        var sim = new Simulation(4);
        sim.World.FillRect(0, 100, Config.Width, 1, Materials.Stone);
        sim.World.FillRect(40, 96, 30, 4, Materials.Ash); // 4 filas: el caso que atascaba

        var player = new PlayerBody(50, 84);
        for (int i = 0; i < 30; i++) player.Step(sim.World);

        Assert.False(player.IsBuried); // se hunde un poco, no queda enterrado
        Assert.True(player.IsGrounded, "La ceniza debe contar como apoyo para armar el salto.");
        Assert.True(player.CoyoteTimer > 0);

        player.InputJump = true;
        player.Step(sim.World);

        Assert.True(player.VelY < 0, $"El jugador sigue atascado en ceniza. VelY: {player.VelY}");
    }

    [Fact]
    public void Ash_BuriedPlayer_CanSwimUp()
    {
        var sim = new Simulation(5);
        sim.World.FillRect(0, 110, Config.Width, 1, Materials.Stone);
        sim.World.FillRect(30, 80, 60, 30, Materials.Ash); // 30 filas: enterrado de sobra

        var player = new PlayerBody(50, 90);
        for (int i = 0; i < 5; i++) player.Step(sim.World);

        Assert.True(player.IsBuried);
        float startY = player.Y;

        // El original exige pulsaciones (jumpPressed), no mantener la tecla.
        for (int i = 0; i < 40; i++)
        {
            player.InputJump = (i % 2 == 0);
            player.Step(sim.World);
        }

        Assert.True(player.Y < startY - 2f, $"No pudo nadar fuera de la ceniza. Y: {startY} -> {player.Y}");
    }

    [Fact]
    public void Ash_JumpBuffer_StillFiresWhenLandingOnAsh()
    {
        var sim = new Simulation(6);
        sim.World.FillRect(0, 100, Config.Width, 1, Materials.Stone);
        sim.World.FillRect(40, 94, 30, 6, Materials.Ash);

        var player = new PlayerBody(50, 80); // 2 celdas por encima de la ceniza

        // Pulsación en el aire: queda en el buffer hasta aterrizar.
        player.InputJump = true;
        player.Step(sim.World);
        player.InputJump = false;

        bool jumped = false;
        for (int i = 0; i < 12; i++)
        {
            player.Step(sim.World);
            if (player.VelY < 0)
            {
                jumped = true;
                break;
            }
        }

        Assert.True(jumped, "El jump buffer se perdió al aterrizar sobre ceniza.");
    }

    [Fact]
    public void Ash_OnSandMound_BuriedPlayer_CannotPhaseThroughSand()
    {
        var sim = new Simulation(8);
        sim.World.FillRect(0, 110, Config.Width, 2, Materials.Stone);  // suelo
        sim.World.FillRect(30, 100, 40, 10, Materials.Sand);         // base del montículo
        sim.World.FillRect(30, 92, 40, 8, Materials.Ash);            // ceniza profunda en la superficie
        sim.World.FillRect(60, 88, 10, 12, Materials.Sand);          // pared alta del montículo
        sim.World.FillRect(60, 86, 10, 2, Materials.Ash);            // ceniza sobre la pared

        // Ya hundido en la ceniza: el cuerpo solapa más de 8 celdas granulares.
        var player = new PlayerBody(45, 84);
        player.Step(sim.World);

        Assert.True(player.IsBuried, $"El jugador no quedó enterrado. Y: {player.Y}");
        Assert.True(player.X < 60f, "El jugador ya atravesó la pared antes de moverse.");

        player.InputRight = true;
        for (int i = 0; i < 80; i++) player.Step(sim.World);

        // Aunque esté "enterrado", la arena de un montículo no se puede atravesar en horizontal.
        Assert.True(player.X <= 56.01f,
            $"El jugador atravesó el montículo de arena. X: {player.X}, Y: {player.Y}");
    }

    [Fact]
    public void Player_IsPartOfDeterministicStateHash()
    {
        ulong Run(bool jump)
        {
            var sim = new Simulation(42);
            sim.World.FillRect(0, 100, Config.Width, 1, Materials.Stone);
            sim.RespawnPlayer(50, 88);

            // 12 ticks: el salto sigue en el aire (a los 30 ya habría aterrizado y ambos
            // estados coincidirían). Así el hash sí distingue la entrada.
            for (int i = 0; i < 12; i++)
            {
                sim.Step(new PlayerInput(false, false, jump && i < 2));
            }
            return sim.StateHash();
        }

        Assert.Equal(Run(jump: true), Run(jump: true));
        Assert.NotEqual(Run(jump: true), Run(jump: false));
    }

    [Fact]
    public void Ash_CoyoteTime_WorksAfterLeavingAshPlatform()
    {
        var sim = new Simulation(7);
        sim.World.FillRect(0, 110, Config.Width, 1, Materials.Stone);
        sim.World.FillRect(40, 96, 20, 4, Materials.Ash); // plataforma de ceniza

        var player = new PlayerBody(48, 84);
        for (int i = 0; i < 10; i++) player.Step(sim.World);
        Assert.True(player.IsGrounded);

        player.InputRight = true;
        for (int i = 0; i < 24 && player.IsGrounded; i++) player.Step(sim.World);
        player.InputRight = false;

        Assert.False(player.IsGrounded);

        player.InputJump = true;
        player.Step(sim.World);

        Assert.True(player.VelY < 0, $"El coyote no funcionó al salir de una plataforma de ceniza. VelY: {player.VelY}");
    }
}