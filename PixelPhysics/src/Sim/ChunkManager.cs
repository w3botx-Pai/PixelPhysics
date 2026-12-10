using System;

namespace PixelPhysics.Sim;

/// <summary>
/// Chunks de 32x32 con dos conceptos independientes:
///  - SLEEPING (Awake / NextAwake): qué chunks simula el sim en cada tick.
///  - VERSION: qué chunks cambiaron. Cada consumidor (renderer, cada cliente de red) recuerda
///    la última versión que vio; no hay un flag compartido que alguien tenga que limpiar.
/// </summary>
public sealed class ChunkManager
{
    private const int CW = Config.ChunksX;
    private const int CH = Config.ChunksY;
    private const int Shift = Config.ChunkShift;
    private const int Mask = Config.ChunkMask;

    /// <summary>Se procesa ESTE tick.</summary>
    public byte[] Awake { get; private set; } = new byte[Config.ChunkCount];

    /// <summary>Se procesará el SIGUIENTE tick.</summary>
    public byte[] NextAwake { get; private set; } = new byte[Config.ChunkCount];

    /// <summary>Versión visible de cada chunk. Empieza en 1.</summary>
    public uint[] Version { get; } = new uint[Config.ChunkCount];

    // Chunks modificados durante el tick en curso; Commit() los convierte en un incremento de versión.
    private readonly byte[] _changed = new byte[Config.ChunkCount];

    public ChunkManager()
    {
        Array.Fill(Version, 1u);
        WakeAll();
    }

    /// <summary>
    /// Despierta todos los chunks para ESTE tick. Un tick basta para procesarlo todo: lo que esté en reposo
    /// no genera Touch() y volverá a dormirse solo. (El JS y el avance en GDScript también activaban
    /// NextAwake, lo que mantenía todo despierto un tick de más.)
    /// </summary>
    public void WakeAll()
    {
        Array.Fill(Awake, (byte)1);
    }

    public void MarkAllChanged() => Array.Fill(_changed, (byte)1);

    public bool IsAwake(int cx, int cy) => Awake[cy * CW + cx] != 0;

    /// <summary>
    /// Llamar cuando el sim MUTA la celda (x, y) durante un tick: marca su chunk como cambiado y lo
    /// despierta para el siguiente tick, y a los vecinos SOLO si (x, y) está en el borde del chunk
    /// (una celda interior solo interactúa con celdas de su propio chunk).
    /// </summary>
    public void Touch(int x, int y)
    {
        int cx = x >> Shift;
        int cy = y >> Shift;
        int ci = cy * CW + cx;
        _changed[ci] = 1;

        int lx = x & Mask;
        int ly = y & Mask;
        if (lx != 0 && lx != Mask && ly != 0 && ly != Mask)
        {
            NextAwake[ci] = 1;
            return;
        }

        GetWakeRange(cx, cy, lx, ly, out int cx0, out int cx1, out int cy0, out int cy1);
        for (int ny = cy0; ny <= cy1; ny++)
        {
            for (int nx = cx0; nx <= cx1; nx++)
            {
                NextAwake[ny * CW + nx] = 1;
            }
        }
    }

    /// <summary>
    /// Llamar cuando algo EXTERNO al tick escribe en la celda (pintar, cavar...). Como Touch(), pero además
    /// despierta para ESTE tick: lo pintado se simula en el siguiente Step(), no 33 ms después.
    /// </summary>
    public void Paint(int x, int y)
    {
        Touch(x, y);
        int cx = x >> Shift;
        int cy = y >> Shift;
        GetWakeRange(cx, cy, x & Mask, y & Mask, out int cx0, out int cx1, out int cy0, out int cy1);
        for (int ny = cy0; ny <= cy1; ny++)
        {
            for (int nx = cx0; nx <= cx1; nx++)
            {
                Awake[ny * CW + nx] = 1;
            }
        }
    }

    /// <summary>
    /// Fin de tick: Awake pasa a ser NextAwake (y NextAwake se limpia), y cada chunk cambiado sube de versión.
    /// </summary>
    public void Commit()
    {
        byte[] tmp = Awake;
        Awake = NextAwake;
        NextAwake = tmp;
        Array.Clear(NextAwake);

        for (int i = 0; i < _changed.Length; i++)
        {
            if (_changed[i] != 0)
            {
                Version[i]++;
                _changed[i] = 0;
            }
        }
    }

    public int AwakeCount()
    {
        int n = 0;
        for (int i = 0; i < Awake.Length; i++)
        {
            n += Awake[i];
        }
        return n;
    }

    private static void GetWakeRange(int cx, int cy, int lx, int ly,
        out int cx0, out int cx1, out int cy0, out int cy1)
    {
        cx0 = (lx == 0 && cx > 0) ? cx - 1 : cx;
        cx1 = (lx == Mask && cx < CW - 1) ? cx + 1 : cx;
        cy0 = (ly == 0 && cy > 0) ? cy - 1 : cy;
        cy1 = (ly == Mask && cy < CH - 1) ? cy + 1 : cy;
    }
}
