using System.IO;
using System.Runtime.InteropServices;

namespace LifePet.App.Services;

public enum PetSound
{
    Happy,
    Whistle,
    Sad,
    Snore,
    Commit,
    BuildSuccess,
    BuildFailed,
    WhistleResponse,
    Mischief,
    KeyPress,
}

/// <summary>
/// Generated sound: simple tones synthesized in code as WAV data and played
/// through winmm. No audio files, no API, nothing downloaded.
/// </summary>
public interface ISoundService
{
    bool Enabled { get; set; }
    void Play(PetSound sound);
}

public sealed class SoundService : ISoundService
{
    public bool Enabled { get; set; } = true;

    [DllImport("winmm.dll", CharSet = CharSet.Auto)]
    private static extern bool PlaySound(byte[]? sound, IntPtr module, uint flags);

    private const uint SndMemory = 0x0004;
    private const uint SndAsync = 0x0001;

    public void Play(PetSound sound)
    {
        if (!Enabled) return;
        try
        {
            var wav = sound switch
            {
                PetSound.Happy => ToneSequence((880, 0.09), (1174, 0.09), (1568, 0.14)),
                PetSound.Whistle => ToneSequence((2093, 0.12), (2637, 0.18)),
                PetSound.Sad => ToneSequence((587, 0.14), (440, 0.2)),
                PetSound.Snore => ToneSequence((147, 0.35), (110, 0.35)),
                PetSound.Commit => ToneSequence((784, 0.08), (1047, 0.12)),
                PetSound.BuildSuccess => ToneSequence(
                    (659, 0.09), (880, 0.09), (1174, 0.09), (1568, 0.18)),
                PetSound.BuildFailed => ToneSequence((392, 0.16), (311, 0.24)),
                PetSound.WhistleResponse => ToneSequence(
                    (1568, 0.08), (2093, 0.1), (2637, 0.14)),
                PetSound.Mischief => ToneSequence(
                    (1174, 0.07), (880, 0.07), (1174, 0.1)),
                PetSound.KeyPress => ToneSequence((1800, 0.04), (1400, 0.05)),
                _ => ToneSequence((880, 0.1)),
            };
            PlaySound(wav, IntPtr.Zero, SndMemory | SndAsync);
        }
        catch
        {
            // Sound must never take the pet down.
        }
    }

    private static byte[] ToneSequence(params (double Frequency, double Seconds)[] notes)
    {
        const int sampleRate = 22050;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        var totalSamples = notes.Sum(n => (int)(n.Seconds * sampleRate));
        // WAV header (PCM, mono, 16-bit)
        writer.Write("RIFF".ToCharArray());
        writer.Write(36 + totalSamples * 2);
        writer.Write("WAVE".ToCharArray());
        writer.Write("fmt ".ToCharArray());
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(sampleRate);
        writer.Write(sampleRate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data".ToCharArray());
        writer.Write(totalSamples * 2);
        foreach (var (frequency, seconds) in notes)
        {
            var samples = (int)(seconds * sampleRate);
            for (var i = 0; i < samples; i++)
            {
                var envelope = Math.Sin(Math.PI * i / samples); // soft attack/release
                var value = Math.Sin(2 * Math.PI * frequency * i / sampleRate) * envelope;
                writer.Write((short)(value * 9000));
            }
        }
        writer.Flush();
        return stream.ToArray();
    }
}
