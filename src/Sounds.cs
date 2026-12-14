// Efeitos sonoros das notificações em estilo 8-bit (v1.8), gerados por síntese (nenhum arquivo de som externo).
// Imita os chips de som dos videogames antigos: onda de pulso (quadrada), onda triangular em degraus, volume em
// 16 níveis atualizado 60 vezes por segundo e melodias curtas originais. Volume baixo de propósito (sutil).
using System;
using System.Collections.Generic;
using System.IO;
using System.Media;

public enum Sfx { Connect, Disconnect, Charging, Full, Unplug, Low, Hide, Show }

public static class SoundFx
{
    public const int Rate = 44100;
    /// <summary>Estilo dos sons: false = 8-bit (padrão), true = Legacy (os clássicos, LegacySounds.cs).</summary>
    public static bool Legacy;
    /// <summary>Pico do som mais alto (0..1). 0.10 = -20 dBFS: a onda quadrada soa mais forte que um sino no mesmo pico.</summary>
    public const double MaxPeak = 0.10;

    static readonly Dictionary<int, byte[]> cache = new Dictionary<int, byte[]>();
    static readonly object sync = new object();
    static SoundPlayer player;          // mantém o som vivo enquanto toca
    static MemoryStream stream;
    static DateTime lastAt = DateTime.MinValue;
    static Sfx lastKind;

    /// <summary>Uma nota do "chip". Duty = largura do pulso (0.5, 0.25 ou 0.125); 0 = onda triangular.</summary>
    struct Note
    {
        public double Start, Freq, FreqEnd, Len, Duty, Amp, VolEnd;
        public Note(double start, double freq, double len, double duty, double amp, double volEnd, double freqEnd)
        { Start = start; Freq = freq; Len = len; Duty = duty; Amp = amp; VolEnd = volEnd; FreqEnd = freqEnd; }
        public Note(double start, double freq, double len, double duty, double amp, double volEnd)
            : this(start, freq, len, duty, amp, volEnd, freq) { }
    }

    // Frequências (Hz) das notas usadas
    const double C4 = 261.63, G4 = 392.00, A4 = 440.00, B4 = 493.88, C5 = 523.25, D5 = 587.33, E5 = 659.25,
                 G5 = 783.99, A5 = 880.00, C6 = 1046.50, D6 = 1174.66, E6 = 1318.51, G6 = 1567.98;

    // Toca as notas em sequência rápida (passo fixo) e segura a última, que vai sumindo
    static Note[] Run(double step, double hold, double duty, params double[] freqs)
    {
        var r = new Note[freqs.Length];
        for (int i = 0; i < freqs.Length; i++)
            r[i] = i < freqs.Length - 1 ? new Note(i * step, freqs[i], step, duty, 1, 0.8)
                                        : new Note(i * step, freqs[i], hold, duty, 1, 0);
        return r;
    }

    static Note[] Design(Sfx k, out double gain)
    {
        gain = 1.0;
        switch (k)
        {
            case Sfx.Connect:      // arpejo subindo
                return Run(.055, .20, .25, C5, E5, G5, C6);
            case Sfx.Disconnect:   // o mesmo arpejo descendo
                gain = 0.9;
                return Run(.055, .20, .25, C6, G5, E5, C5);
            case Sfx.Charging:     // "power-up": escada bem rápida subindo (energia entrando)
                gain = 0.8;
                return Run(.030, .14, .125, A4, C5, D5, E5, G5, A5, C6, D6, E6, G6);
            case Sfx.Full:         // mini fanfarra, com o baixo triangular embaixo
                gain = 1.0;
                return new[]
                {
                    new Note(0,   G5, .08, .25, .6, .6),  new Note(.10, G5, .08, .25, .6, .6),
                    new Note(.20, C6, .12, .25, .6, .6),  new Note(.34, G5, .08, .25, .6, .6),
                    new Note(.44, E6, .42, .25, .6, 0),
                    new Note(0,   C4, .18, 0, .5, .8),    new Note(.20, G4, .22, 0, .5, .8),
                    new Note(.44, C5, .40, 0, .5, 0),
                };
            case Sfx.Unplug:       // duas notas caindo, curtas
                gain = 0.8;
                return Run(.07, .16, .25, A5, D5);
            case Sfx.Low:          // bipe duplo de "pouca vida": alerta, mas sem susto
                gain = 0.7;
                return new[] { new Note(0, B4, .10, .5, 1, .7), new Note(.18, B4, .16, .5, 1, 0) };
            case Sfx.Hide:         // "blip" escorregando para baixo
                gain = 0.4;
                return new[] { new Note(0, 1200, .12, .5, 1, .3, 450) };
            case Sfx.Show:         // "blip" escorregando para cima
                gain = 0.4;
                return new[] { new Note(0, 450, .12, .5, 1, .3, 1200) };
        }
        return new Note[0];
    }

    const int Over = 4;            // gera em 4x e tira a média: menos chiado nos agudos da onda quadrada
    const double Frame = 1.0 / 60; // volume e altura mudam em passos, 60 por segundo, como nos consoles antigos

    // Forma de onda do chip para uma fase de 0 a 1 (sem desvio do zero, para não dar "tum" no alto-falante)
    static double Wave(double phase, double duty)
    {
        if (duty > 0) return (phase < duty ? 1 : -1) - (2 * duty - 1);
        double tri = phase < 0.5 ? 4 * phase - 1 : 3 - 4 * phase;
        return Math.Round((tri + 1) * 7.5) / 7.5 - 1;   // 16 degraus
    }

    /// <summary>Gera o som 8-bit: amostras de -1 a 1, mono.</summary>
    static double[] Samples(Sfx k)
    {
        double gain;
        Note[] notes = Design(k, out gain);
        double len = 0;
        foreach (Note n in notes) len = Math.Max(len, n.Start + n.Len);
        int total = (int)((len + 0.02) * Rate); // 20 ms de silêncio no fim
        var buf = new double[total];

        foreach (Note n in notes)
        {
            int start = (int)(n.Start * Rate), count = (int)(n.Len * Rate);
            double phase = 0;
            for (int i = 0; i < count && start + i < total; i++)
            {
                double t = (double)i / Rate;
                double pos = Math.Min(1, Math.Floor(t / Frame) * Frame / n.Len);     // anda em passos de 1/60 s
                double f = n.Freq * Math.Pow(n.FreqEnd / n.Freq, pos);
                double vol = Math.Round(15 * (1 + (n.VolEnd - 1) * pos)) / 15;       // 16 níveis de volume
                double edge = Math.Min(1, Math.Min(i, count - 1 - i) / (Rate * 0.002)); // 2 ms nas pontas: sem estalo
                double s = 0;
                for (int o = 0; o < Over; o++)
                {
                    s += Wave(phase, n.Duty);
                    phase += f / (Rate * Over);
                    if (phase >= 1) phase -= 1;
                }
                buf[start + i] += n.Amp * vol * edge * s / Over;
            }
        }

        // normaliza para o volume-alvo
        double peak = 1e-9;
        foreach (double v in buf) peak = Math.Max(peak, Math.Abs(v));
        double scale = MaxPeak * gain / peak;
        for (int i = 0; i < total; i++) buf[i] *= scale;
        return buf;
    }

    /// <summary>Gera o som, no estilo escolhido, como um arquivo WAV (PCM 16 bits, mono, 44,1 kHz) em memória.</summary>
    public static byte[] Wav(Sfx k)
    {
        double[] buf = Legacy ? LegacySounds.Samples(k) : Samples(k);
        int total = buf.Length;
        using (var ms = new MemoryStream())
        using (var bw = new BinaryWriter(ms))
        {
            int dataLen = total * 2;
            bw.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' }); bw.Write(36 + dataLen);
            bw.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E' });
            bw.Write(new[] { (byte)'f', (byte)'m', (byte)'t', (byte)' ' }); bw.Write(16);
            bw.Write((short)1); bw.Write((short)1); bw.Write(Rate); bw.Write(Rate * 2); bw.Write((short)2); bw.Write((short)16);
            bw.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' }); bw.Write(dataLen);
            for (int i = 0; i < total; i++) bw.Write((short)Math.Round(Math.Max(-1, Math.Min(1, buf[i])) * 32767));
            bw.Flush();
            return ms.ToArray();
        }
    }

    static byte[] Get(Sfx k)
    {
        lock (sync)
        {
            byte[] w;
            int id = (int)k + (Legacy ? 100 : 0);
            if (!cache.TryGetValue(id, out w)) cache[id] = w = Wav(k);
            return w;
        }
    }

    /// <summary>Toca o som sem bloquear. Um som novo interrompe o anterior.</summary>
    public static void Play(Sfx k)
    {
        try
        {
            lock (sync)
            {
                // o mesmo som repetido em menos de 60 ms (rajada) não toca de novo
                if (k == lastKind && (DateTime.UtcNow - lastAt).TotalMilliseconds < 60) return;
                lastKind = k; lastAt = DateTime.UtcNow;
                var ms = new MemoryStream(Get(k), false);
                var p = new SoundPlayer(ms);
                p.Play();
                if (player != null) player.Dispose();
                if (stream != null) stream.Dispose();
                player = p; stream = ms;
            }
        }
        catch { } // sem placa de som / áudio indisponível: segue sem som
    }

    /// <summary>Gera os sons na hora em que o programa abre (assim o primeiro aviso não atrasa).</summary>
    public static void Preload()
    {
        foreach (Sfx k in Enum.GetValues(typeof(Sfx))) Get(k);
    }

    /// <summary>Salva todos os sons como .wav numa pasta (para ouvir / documentação).</summary>
    public static void Export(string dir)
    {
        Directory.CreateDirectory(dir);
        foreach (Sfx k in Enum.GetValues(typeof(Sfx)))
            File.WriteAllBytes(Path.Combine(dir, k.ToString().ToLowerInvariant() + ".wav"), Get(k));
    }
}
