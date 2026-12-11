using System;
using System.IO;

namespace ReadyZoom;

/// <summary>
/// The camera click for Settings › Capture › "Play a camera sound". Windows has no shutter sound of its own, so this
/// one is made here: two short, filtered clicks (the shutter opening and closing), about a fifth of a second long.
/// </summary>
internal static class Shutter
{
    static System.Media.SoundPlayer? player;

    public static void Play()
    {
        try
        {
            if (player == null)
            {
                player = new System.Media.SoundPlayer(new MemoryStream(Make()));
                player.Load();
            }
            player.Play();     // returns at once; the sound plays on its own
        }
        catch (Exception ex) { Log.Error("camera sound", ex); }
    }

    static byte[] Make()
    {
        const int rate = 44100;
        int n = (int)(rate * 0.2);
        var v = new double[n];
        var rnd = new Random(7);
        double lp1 = 0, lp2 = 0;
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)rate;
            double noise = rnd.NextDouble() * 2 - 1;
            // Opening: a bright, very short click.
            lp1 += 0.7 * (noise - lp1);
            double a = lp1 * Math.Exp(-t / 0.004) + Math.Sin(2 * Math.PI * 1500 * t) * 0.35 * Math.Exp(-t / 0.003);
            // Closing, 85 ms later: duller, with a little mechanical thump.
            double t2 = t - 0.085, b = 0;
            if (t2 >= 0)
            {
                lp2 += 0.3 * (noise - lp2);
                b = lp2 * 0.9 * Math.Exp(-t2 / 0.012) + Math.Sin(2 * Math.PI * 210 * t2) * 0.3 * Math.Exp(-t2 / 0.02);
            }
            v[i] = a + b;
        }
        double peak = 1e-9;
        foreach (double x in v) peak = Math.Max(peak, Math.Abs(x));
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + n * 2); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(n * 2);
        foreach (double x in v) w.Write((short)Math.Round(x / peak * 0.55 * short.MaxValue));
        w.Flush();
        return ms.ToArray();
    }
}
