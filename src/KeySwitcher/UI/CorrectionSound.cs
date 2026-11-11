using System.Media;

namespace KeySwitcher.UI;

/// <summary>
/// Д3: тихий короткий звук після автовиправлення. Тон синтезується в пам'яті (WAV), тож не залежить від звукової
/// схеми Windows і не гучніший за клацання клавіші.
/// </summary>
internal sealed class CorrectionSound : IDisposable
{
    private readonly MemoryStream _wave = new(Build());
    private readonly SoundPlayer _player;

    public CorrectionSound()
    {
        _player = new SoundPlayer(_wave);
        _player.Load();
    }

    /// <summary>Програти асинхронно; помилки звуку (немає пристрою) ігноруються.</summary>
    public void Play()
    {
        try
        {
            _player.Play();
        }
        catch
        {
            // немає звукового пристрою — мовчки
        }
    }

    /// <summary>WAV, 16 біт моно 22 050 Гц: 70 мс, 1320 Гц, гучність ~12 %, плавний початок і кінець.</summary>
    public static byte[] Build(int ms = 70, double hz = 1320, double volume = 0.12)
    {
        const int rate = 22050;
        int samples = rate * ms / 1000;
        int dataBytes = samples * 2;
        using var stream = new MemoryStream(44 + dataBytes);
        using var w = new BinaryWriter(stream);
        w.Write("RIFF"u8.ToArray());
        w.Write(36 + dataBytes);
        w.Write("WAVE"u8.ToArray());
        w.Write("fmt "u8.ToArray());
        w.Write(16);
        w.Write((short)1);      // PCM
        w.Write((short)1);      // моно
        w.Write(rate);
        w.Write(rate * 2);      // байтів за секунду
        w.Write((short)2);      // вирівнювання блоку
        w.Write((short)16);     // біт на відлік
        w.Write("data"u8.ToArray());
        w.Write(dataBytes);
        int fade = samples / 4;
        for (int i = 0; i < samples; i++)
        {
            double env = Math.Min(1.0, Math.Min(i, samples - 1 - i) / (double)fade);
            double v = Math.Sin(2 * Math.PI * hz * i / rate) * volume * env;
            w.Write((short)(v * short.MaxValue));
        }
        w.Flush();
        return stream.ToArray();
    }

    public void Dispose()
    {
        _player.Dispose();
        _wave.Dispose();
    }
}
