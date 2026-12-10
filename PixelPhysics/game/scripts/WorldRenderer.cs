using System;
using Godot;
using PixelPhysics.Sim;

namespace SandPort;

/// <summary>
/// Dibuja el mundo en una textura de 240x135. Solo lee un <see cref="IWorldView"/>: sirve igual para la
/// simulación local y, más adelante, para la réplica de un cliente de red.
///
/// Repinta únicamente los chunks cuya versión cambió desde la última vez que los vio, y sube la textura
/// entera si hubo alguno (129 KB: irrelevante).
/// </summary>
public partial class WorldRenderer : Sprite2D
{
    private const int W = Config.Width;
    private const int H = Config.Height;
    private const int CW = Config.ChunksX;
    private const int CH = Config.ChunksY;
    private const int Shift = Config.ChunkShift;
    private const int ChunkSize = Config.ChunkSize;

    private readonly uint[] _pixels = new uint[W * H];
    private readonly byte[] _bytes = new byte[W * H * 4];
    private readonly uint[] _seen = new uint[Config.ChunkCount]; // 0 = nunca visto (las versiones empiezan en 1)

    // RNG COSMÉTICO (parpadeo del fuego). Es independiente del de la simulación a propósito:
    // dibujar nunca debe alterar la secuencia aleatoria del mundo.
    private uint _flicker = 0x9E3779B9u;

    private Image _image = null!;
    private ImageTexture _texture = null!;

    public override void _Ready()
    {
        Centered = false;
        Position = Vector2.Zero;
        TextureFilter = CanvasItem.TextureFilterEnum.Nearest;

        Array.Fill(_pixels, Palette.Pixel[Materials.Empty]);
        _image = Image.CreateEmpty(W, H, false, Image.Format.Rgba8);
        _texture = ImageTexture.CreateFromImage(_image);
        Texture = _texture;
        Upload();
    }

    /// <summary>Repinta los chunks nuevos y devuelve cuántos fueron.</summary>
    public int Redraw(IWorldView view)
    {
        byte[] cells = view.Cells;
        byte[] water = view.WaterMask;
        bool waterActive = view.WaterActive;
        uint[] versions = view.ChunkVersions;
        int repainted = 0;

        for (int cy = 0; cy < CH; cy++)
        {
            for (int cx = 0; cx < CW; cx++)
            {
                int ci = cy * CW + cx;
                uint version = versions[ci];
                if (version == _seen[ci])
                {
                    continue;
                }
                _seen[ci] = version;
                repainted++;
                PaintChunk(cells, water, waterActive, cx, cy);
            }
        }

        if (repainted > 0)
        {
            Upload();
        }
        return repainted;
    }

    private void PaintChunk(byte[] cells, byte[] water, bool waterActive, int cx, int cy)
    {
        uint[] px = _pixels;
        uint[] pal = Palette.Pixel;
        int x0 = cx << Shift;
        int x1 = Math.Min(x0 + ChunkSize, W);
        int y0 = cy << Shift;
        int y1 = Math.Min(y0 + ChunkSize, H);

        for (int y = y0; y < y1; y++)
        {
            int row = y * W;
            for (int x = x0; x < x1; x++)
            {
                int i = row + x;
                byte m = cells[i];
                if (m == Materials.Fire)
                {
                    px[i] = Palette.Pack(255, 100u + NextFlicker() % 80u, 20);
                }
                else if (m == Materials.BurningWood)
                {
                    uint r = NextFlicker();
                    px[i] = Palette.Pack(90u + r % 40u, 30u + (r >> 8) % 20u, 15);
                }
                else if (waterActive && water[i] != 0)
                {
                    // El agua del SPH se pinta desde su máscara rasterizada.
                    bool surface = y == 0 || water[i - W] == 0;
                    px[i] = surface ? Palette.WaterSurface : Palette.WaterBody;
                }
                else if (m == Materials.Water)
                {
                    // Compatibilidad: una celda Water legacy en el grid.
                    bool surface = i < W || cells[i - W] != Materials.Water;
                    px[i] = surface ? Palette.WaterSurface : Palette.WaterBody;
                }
                else
                {
                    px[i] = pal[m];
                }
            }
        }
    }

    private uint NextFlicker()
    {
        uint s = _flicker;
        s ^= s << 13;
        s ^= s >> 17;
        s ^= s << 5;
        _flicker = s;
        return s;
    }

    private void Upload()
    {
        Buffer.BlockCopy(_pixels, 0, _bytes, 0, _bytes.Length);
        _image.SetData(W, H, false, Image.Format.Rgba8, _bytes);
        _texture.Update(_image);
    }
}
