using System;
using System.Numerics;

namespace PixelPhysics.Sim;

/// <summary>
/// Punto fijo Q16.16 para toda la lógica AUTORITATIVA.
///
/// 32 bits: 16 enteros + 16 fraccionarios. Resolución 1/65536 de celda, rango ±32768.
/// Las operaciones usan intermedios de 64 bits y NO tocan float/double, así que el
/// resultado es idéntico en x64, ARM64 e iOS (solo depende de suma/resta/multiplicación
/// entera, división entera y una raíz cuadrada entera determinista).
///
/// float solo se permite en los BORDES: entrada de usuario, render y depuración.
/// </summary>
public readonly struct Fix : IEquatable<Fix>, IComparable<Fix>
{
    public const int FractionBits = 16;
    public const int OneRaw = 1 << FractionBits;   // 65536
    public const int HalfRaw = OneRaw >> 1;        // 32768

    public static readonly Fix Zero = new Fix(0);
    public static readonly Fix One = new Fix(OneRaw);
    public static readonly Fix Half = new Fix(HalfRaw);

    public readonly int Raw;

    public Fix(int raw)
    {
        Raw = raw;
    }

    // ---------- construcción desde el mundo exterior ----------

    public static Fix FromInt(int value) => new Fix(unchecked(value * OneRaw));

    /// <summary>Solo para bordes (input/render/tests). Nunca dentro de un tick.</summary>
    public static Fix FromFloat(float value) => new Fix((int)MathF.Round(value * OneRaw));

    public static Fix FromRatio(int numerator, int denominator)
        => new Fix((int)(((long)numerator << FractionBits) / denominator));

    public float ToFloat() => Raw * (1f / OneRaw);

    public Fix Floor() => new Fix(Raw & ~(OneRaw - 1));

    /// <summary>Parte entera con suelo matemático (negativos incluidos).</summary>
    public int FloorToInt() => Raw >> FractionBits;

    public int RoundToInt() => (int)(((long)Raw + HalfRaw) >> FractionBits);

    /// <summary>Techo matemático (negativos incluidos), sin float.</summary>
    public int CeilToInt() => (int)(((long)Raw + OneRaw - 1) >> FractionBits);

    // ---------- operadores ----------

    public static Fix operator +(Fix a, Fix b) => new Fix(unchecked(a.Raw + b.Raw));
    public static Fix operator -(Fix a, Fix b) => new Fix(unchecked(a.Raw - b.Raw));
    public static Fix operator -(Fix a) => new Fix(unchecked(-a.Raw));

    public static Fix operator *(Fix a, Fix b)
        => new Fix((int)(((long)a.Raw * b.Raw + HalfRaw) >> FractionBits));

    public static Fix operator *(Fix a, int k) => new Fix(unchecked(a.Raw * k));
    public static Fix operator *(int k, Fix a) => new Fix(unchecked(a.Raw * k));

    public static Fix operator /(Fix a, Fix b)
        => b.Raw == 0 ? Zero : new Fix((int)(((long)a.Raw << FractionBits) / b.Raw));

    public static Fix operator /(Fix a, int k) => k == 0 ? Zero : new Fix(a.Raw / k);

    public static bool operator ==(Fix a, Fix b) => a.Raw == b.Raw;
    public static bool operator !=(Fix a, Fix b) => a.Raw != b.Raw;
    public static bool operator <(Fix a, Fix b) => a.Raw < b.Raw;
    public static bool operator >(Fix a, Fix b) => a.Raw > b.Raw;
    public static bool operator <=(Fix a, Fix b) => a.Raw <= b.Raw;
    public static bool operator >=(Fix a, Fix b) => a.Raw >= b.Raw;

    // ---------- utilidades ----------

    public static Fix Abs(Fix a) => a.Raw < 0 ? new Fix(unchecked(-a.Raw)) : a;
    public static int Sign(Fix a) => a.Raw > 0 ? 1 : (a.Raw < 0 ? -1 : 0);
    public static Fix Min(Fix a, Fix b) => a.Raw <= b.Raw ? a : b;
    public static Fix Max(Fix a, Fix b) => a.Raw >= b.Raw ? a : b;
    public static Fix Clamp(Fix v, Fix min, Fix max) => v.Raw < min.Raw ? min : (v.Raw > max.Raw ? max : v);

    /// <summary>
    /// Raíz cuadrada determinista de un valor Q16.16.
    /// Implementa ISqrt sobre Q32.32 con Newton entero: sin libm y sin redondeos de plataforma.
    /// </summary>
    public static Fix Sqrt(Fix value)
    {
        if (value.Raw <= 0) return Zero;
        long n = (long)value.Raw << FractionBits; // Q32.32

        // Semilla por longitud de bits: sqrt(n) ≈ 2^(bits/2). Sin ella, Newton parte de n
        // y gasta ~15 divisiones de 64 bits; con ella, 2–3.
        int bits = 64 - BitOperations.LeadingZeroCount((ulong)n);
        long x = 1L << ((bits + 1) >> 1);
        long y = (x + n / x) >> 1;
        while (y < x)
        {
            x = y;
            y = (x + n / x) >> 1;
        }
        return new Fix((int)x);
    }

    public ulong Hash => (ulong)(uint)Raw;

    public bool Equals(Fix other) => Raw == other.Raw;
    public override bool Equals(object? obj) => obj is Fix other && Equals(other);
    public override int GetHashCode() => Raw;
    public int CompareTo(Fix other) => Raw.CompareTo(other.Raw);
    public override string ToString() => ToFloat().ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture);
}
