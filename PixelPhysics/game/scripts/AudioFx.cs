using System;
using Godot;

namespace SandPort;

/// <summary>
/// Audio 100% sintetizado en runtime: sin archivos externos, igual que el WebAudio del original.
/// Es cosmético: su PRNG y sus floats no tocan el estado autoritativo de la simulación.
/// </summary>
public partial class AudioFx : Node
{
    private const int SampleRate = 22050;
    private const int PlaceVoices = 4;

    private AudioStreamPlayer _boom = null!;
    private readonly AudioStreamPlayer[] _placeVoices = new AudioStreamPlayer[PlaceVoices];
    private int _nextPlaceVoice;

    public override void _Ready()
    {
        _boom = new AudioStreamPlayer
        {
            Stream = BuildExplosion(),
            VolumeDb = -4f,
        };
        AddChild(_boom);

        AudioStreamWav place = BuildPlace();
        for (int i = 0; i < PlaceVoices; i++)
        {
            var player = new AudioStreamPlayer
            {
                Stream = place,
                VolumeDb = -11f,
            };
            _placeVoices[i] = player;
            AddChild(player);
        }
    }

    /// <summary>"Toc" corto al pintar. Cuatro voces para que el trazo no se corte a sí mismo.</summary>
    public void Place()
    {
        AudioStreamPlayer player = _placeVoices[_nextPlaceVoice];
        _nextPlaceVoice = (_nextPlaceVoice + 1) % PlaceVoices;
        player.Play();
    }

    /// <summary>"Boom" con ruido filtrado + barrido de seno. La intensidad solo cambia el volumen.</summary>
    public void Explosion(float intensity = 1f)
    {
        _boom.VolumeDb = Mathf.LinearToDb(Mathf.Clamp(intensity, 0.15f, 1f)) - 3f;
        _boom.Play();
    }

    private static AudioStreamWav BuildExplosion()
    {
        const float duration = 0.45f;
        int count = (int)(SampleRate * duration);
        var data = new byte[count * 2];

        uint rng = 0x9E3779B9u;
        float lowpass = 0f;
        float phase = 0f;

        for (int i = 0; i < count; i++)
        {
            float t = (float)i / count;

            rng ^= rng << 13;
            rng ^= rng >> 17;
            rng ^= rng << 5;
            float noise = (rng & 0xFFFFu) / 32768f - 1f;
            lowpass += (noise - lowpass) * 0.13f;

            // Ruido con caída cuadrática (el "crunch").
            float noiseEnv = (1f - t) * (1f - t) * 0.85f;

            // Seno 120 Hz -> 30 Hz en 0.3 s (el golpe en el pecho).
            float f = 120f * MathF.Pow(0.25f, MathF.Min(1f, t * duration / 0.3f));
            phase += MathF.Tau * f / SampleRate;
            if (phase > MathF.Tau) phase -= MathF.Tau;
            float bassEnv = t < 0.78f ? (1f - t / 0.78f) * (1f - t / 0.78f) * 0.6f : 0f;

            WriteSample(data, i, lowpass * noiseEnv + MathF.Sin(phase) * bassEnv);
        }

        return MakeStream(data);
    }

    private static AudioStreamWav BuildPlace()
    {
        const float duration = 0.09f;
        int count = (int)(SampleRate * duration);
        var data = new byte[count * 2];

        float phase = 0f;
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / count;
            float f = 220f * MathF.Pow(0.5f, t); // 220 -> 110 Hz
            phase += MathF.Tau * f / SampleRate;
            if (phase > MathF.Tau) phase -= MathF.Tau;

            float env = (1f - t) * (1f - t);
            WriteSample(data, i, MathF.Sin(phase) * env * 0.18f);
        }

        return MakeStream(data);
    }

    private static void WriteSample(byte[] data, int index, float value)
    {
        short sample = (short)(Mathf.Clamp(value, -1f, 1f) * short.MaxValue);
        data[index * 2] = (byte)(sample & 0xFF);
        data[index * 2 + 1] = (byte)((sample >> 8) & 0xFF);
    }

    private static AudioStreamWav MakeStream(byte[] data) => new()
    {
        Format = AudioStreamWav.FormatEnum.Format16Bits,
        MixRate = SampleRate,
        Stereo = false,
        Data = data,
    };
}
