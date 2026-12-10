using Godot;
using PixelPhysics.Sim;

namespace SandPort;

/// <summary>Colores de los materiales. Es asunto de la vista: la librería de simulación no sabe de colores.</summary>
public static class Palette
{
    //                                  EMPTY     STONE     SAND      WATER     WOOD      FIRE      STEAM     ASH       EMBER
    private static readonly uint[] Rgb = { 0x14121E, 0x787878, 0xD9B66F, 0x4DA3FF, 0x825528, 0xFF6414, 0xDCDCE6, 0x463C37, 0x5A230F };

    /// <summary>Píxel como 0xAABBGGRR: en little-endian (todas las plataformas de Godot) los bytes quedan R,G,B,A = Rgba8.</summary>
    public static readonly uint[] Pixel = BuildPixels();

    public static readonly uint WaterBody = Pack(77, 163, 255);
    public static readonly uint WaterSurface = Pack(150, 210, 255);

    public static Color ToColor(byte material)
    {
        uint c = Rgb[material];
        return new Color(((c >> 16) & 255) / 255f, ((c >> 8) & 255) / 255f, (c & 255) / 255f);
    }

    public static uint Pack(uint r, uint g, uint b) => 0xFF000000u | (b << 16) | (g << 8) | r;

    private static uint[] BuildPixels()
    {
        var px = new uint[Rgb.Length];
        for (int i = 0; i < px.Length; i++)
        {
            uint c = Rgb[i];
            px[i] = Pack((c >> 16) & 255, (c >> 8) & 255, c & 255);
        }
        return px;
    }
}
