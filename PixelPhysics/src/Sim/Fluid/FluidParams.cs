namespace PixelPhysics.Sim;

public static class FluidParams
{
    public const int MAX_PARTICLES = 3500;
    public const int SUBSTEPS = 3;
    public const int ADAPT_N = 2200;
    public const int ITERATIONS = 3;

    public const float H_RADIUS = 2.4f;
    public const float REST_SPACING = 1.2f;
    public const float GRAVITY = 700f;
    public const float VMAX = 300f;
    public const float EPS = 0.10f;
    public const float XSPH = 0.25f;
    public const float MAX_DISP = 0.45f;
    public const float WATER_ON = 0.45f;
    public const float WATER_OFF = 0.15f;
    public const float WATER_ON_THRESH = WATER_ON;
    public const float WATER_OFF_THRESH = WATER_OFF;
    public const float FIELD_MIN_FILL = 0.05f;
    public const float PARTICLE_JITTER = 0.1f;
    public const float PAIR_DISTANCE_EPSILON = 0.0001f;
    public const float COLLISION_EPSILON = 0.001f;

    public const int INITIAL_PAIR_CAPACITY = 128_000;

    public const float INV_H = 1f / H_RADIUS;
    public const float K2 = 2f * INV_H;
    public const float H2 = H_RADIUS * H_RADIUS;
    public const float MAX_SPEED_SQUARED = VMAX * VMAX;
    public const float MAX_DISPLACEMENT_SQUARED = MAX_DISP * MAX_DISP;

    public static readonly float HEX_ROW_HEIGHT = REST_SPACING * MathF.Sqrt(3f) / 2f;
    public static readonly int HASH_WIDTH = (int)MathF.Ceiling(Config.Width / H_RADIUS);
    public static readonly int HASH_HEIGHT = (int)MathF.Ceiling(Config.Height / H_RADIUS);
    public static readonly int HCELLS = HASH_WIDTH * HASH_HEIGHT;
    public static readonly float RHO0 = CalculateRestDensity();
    public static readonly float INV_RHO0 = 1f / RHO0;
    public static readonly float INV_RHO0_SQUARED = INV_RHO0 * INV_RHO0;
    public static readonly float XSPH_INV_RHO0 = XSPH * INV_RHO0;

    private static float CalculateRestDensity()
    {
        float density = 0f;
        for (int row = -6; row <= 6; row++)
        {
            for (int column = -6; column <= 6; column++)
            {
                if (column == 0 && row == 0)
                    continue;

                float x = column * REST_SPACING + ((row & 1) != 0 ? REST_SPACING * 0.5f : 0f);
                float y = row * HEX_ROW_HEIGHT;
                float distance = MathF.Sqrt(x * x + y * y);
                if (distance >= H_RADIUS)
                    continue;

                float weight = 1f - distance * INV_H;
                density += weight * weight;
            }
        }

        return density;
    }
}
