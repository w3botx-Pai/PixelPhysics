namespace PixelPhysics.Sim;

/// <summary>Escena de prueba inicial. Se aplica por comandos, igual que lo haría un servidor.</summary>
public static class DemoWorld
{
    public static void Enqueue(Simulation sim)
    {
        sim.Enqueue(SimCommand.Clear());
        sim.Enqueue(SimCommand.FillRect(0, Config.Height - 6, Config.Width, 6, Materials.Stone));   // suelo
        sim.Enqueue(SimCommand.FillRect(40, 90, 80, 4, Materials.Stone));                           // plataforma izquierda
        sim.Enqueue(SimCommand.FillRect(140, 70, 60, 4, Materials.Stone));                          // plataforma derecha
        sim.Enqueue(SimCommand.FillRect(90, 20, 40, 30, Materials.Sand));                           // bloque de arena (cae)
        sim.Enqueue(SimCommand.FillRect(215, Config.Height - 6 - 24, 10, 24, Materials.Wood));      // torre de madera

        // Tanque con SPH sobre la plataforma derecha: paredes de piedra y agua autoritativa
        // (el agua no vive en el grid; la plataforma hace de fondo). Lejos del montón de arena.
        sim.Enqueue(SimCommand.FillRect(145, 60, 1, 10, Materials.Stone));                         // pared izq.
        sim.Enqueue(SimCommand.FillRect(162, 60, 1, 10, Materials.Stone));                         // pared der.
        sim.Enqueue(SimCommand.FillRect(146, 61, 16, 8, Materials.Water));                         // agua
    }
}
