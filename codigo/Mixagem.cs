using System;
using System.Collections.Generic;
using System.IO;

class Source
{
    public Stream S; public int Volume; // porcentagem
    public double Boost = 1; public bool Loop;
    public Func<double, double> Auto;   // ganho conforme o tempo, em segundos
    public Source(Stream s, int volume) { S = s; Volume = volume; }
}

// Soma as fontes, ajusta o volume e segura os picos para não distorcer.
class Mix
{
    const int Block = 480;           // amostras por bloco: 5 ms em estéreo
    const double Limit = 32700;
    readonly Source[] src; readonly long[] start;
    public long From, To = long.MaxValue; // trecho usado, em bytes
    public double Gain = 1;

    public Mix(params Source[] s)
    {
        src = Array.FindAll(s, delegate(Source x) { return x != null && x.S != null; });
        start = Array.ConvertAll(src, delegate(Source x) { return x.S.Position; });
    }
    // Entrega blocos de amostras somadas, sem corte. A primeira fonte define a duração.
    void Each(long from, long to, Action<double[], int> f)
    {
        for (int i = 0; i < src.Length; i++) src[i].S.Position = Math.Min(src[i].S.Length, start[i] + from);
        var raw = new byte[Block * 2 * 50]; var acc = new double[raw.Length / 2]; var one = new double[Block];
        for (long at = from; at < to; )
        {
            Array.Clear(acc, 0, acc.Length); int total = 0;
            for (int i = 0; i < src.Length; i++)
            {
                int n = Output.Fill(src[i].S, raw);
                while (src[i].Loop && n < raw.Length)
                {
                    src[i].S.Position = start[i];
                    var more = new byte[raw.Length - n]; int k = Output.Fill(src[i].S, more);
                    if (k == 0) break;
                    Buffer.BlockCopy(more, 0, raw, n, k); n += k;
                }
                n /= 2;
                if (i == 0) total = (int)Math.Min(n, (to - at) / 2);
                double v = src[i].Volume / 100.0 * src[i].Boost, g0 = 1, g1 = 1;
                for (int j = 0; j < n; j++)
                {
                    if (src[i].Auto != null && j % Block == 0) { g0 = src[i].Auto((at + j * 2) / (double)Recorder.BytesPerSec); g1 = src[i].Auto((at + (j + Block) * 2) / (double)Recorder.BytesPerSec); }
                    acc[j] += v * (g0 + (g1 - g0) * (j % Block) / Block) * (short)(raw[j * 2] | raw[j * 2 + 1] << 8);
                }
            }
            if (total == 0) break;
            for (int o = 0; o < total; o += Block)
            {
                int n = Math.Min(Block, total - o);
                Array.Copy(acc, o, one, 0, n); f(one, n);
            }
            at += total * 2;
        }
    }
    // Mede o som: escolhe o ganho para um volume padrão e acha o silêncio das pontas.
    public void Analyze(bool level, bool trim)
    {
        const int per = 20; // 100 ms
        var power = new List<double>(); double sum = 0; int cnt = 0, blocks = 0;
        long pos = 0, first = -1, last = 0;
        Each(0, long.MaxValue, delegate(double[] b, int n)
        {
            for (int i = 0; i < n; i++)
            {
                sum += b[i] * b[i];
                if (Math.Abs(b[i]) > 100) { if (first < 0) first = pos + i * 2; last = pos + i * 2; } // cerca de -50 dB
            }
            cnt += n; pos += n * 2;
            if (++blocks % per == 0) { power.Add(sum / cnt); sum = 0; cnt = 0; }
        });
        if (cnt > 0) power.Add(sum / cnt);
        if (trim && first >= 0)
        {
            From = Math.Max(0, first - Recorder.BytesPerSec / 5) & ~3L;
            To = Math.Min(pos, last + Recorder.BytesPerSec / 2) & ~3L;
        }
        if (!level) return;
        // Média só das partes com som; pausas não contam.
        double gate = 100 * 100;
        for (int pass = 0; pass < 2; pass++)
        {
            double t = 0; int k = 0;
            foreach (double p in power) if (p > gate) { t += p; k++; }
            if (k == 0) return;
            if (pass == 1) Gain = Math.Max(0.25, Math.Min(6, 4100 / Math.Sqrt(t / k))); // -18 dB
            gate = Math.Max(gate, t / k * 0.1);
        }
    }
    // De 0 a 1, a cada 50 ms: onde há fala, com entrada e saída suaves.
    public float[] Activity()
    {
        var p = new List<double>(); double sum = 0; int k = 0;
        Each(0, long.MaxValue, delegate(double[] b, int n)
        {
            for (int i = 0; i < n; i++) sum += b[i] * b[i];
            if (++k % 10 == 0) { p.Add(Math.Sqrt(sum / (10 * Block)) * Gain); sum = 0; }
        });
        var a = new float[p.Count + 12]; int hold = 0;
        for (int i = 0; i < a.Length; i++)
        {
            // Olha 150 ms à frente, para já estar baixo quando a fala começa.
            bool on = false; for (int j = i; j < i + 4 && j < p.Count; j++) on |= p[j] > 1000;
            hold = on ? 10 : hold - 1;
            float last = i == 0 ? 0 : a[i - 1];
            a[i] = hold > 0 ? Math.Min(1, last + 0.34f) : Math.Max(0, last - 0.1f);
        }
        return a;
    }
    public void Write(Action<byte[], int> write)
    {
        double[] held = null; int heldN = 0; double heldNeed = 1, edge = 1;
        var o = new byte[Block * 2 * 50]; int used = 0;
        // Cada bloco espera o próximo: assim o volume já baixa antes do pico.
        Action<double> flush = delegate(double nextNeed)
        {
            double end = Math.Min(Math.Min(heldNeed, nextNeed), edge + 0.01); // volta ao normal em até meio segundo
            for (int i = 0; i < heldN; i++)
            {
                double g = edge + (end - edge) * (i / 2 * 2) / heldN;
                int v = (int)Math.Round(held[i] * g);
                if (v > 32767) v = 32767; else if (v < -32768) v = -32768;
                o[used++] = (byte)v; o[used++] = (byte)(v >> 8);
            }
            edge = end;
            if (used > o.Length - Block * 2) { write(o, used); used = 0; }
        };
        Each(From, To, delegate(double[] b, int n)
        {
            var x = new double[n]; double peak = 0;
            for (int i = 0; i < n; i++) { x[i] = b[i] * Gain; peak = Math.Max(peak, Math.Abs(x[i])); }
            double need = peak > Limit ? Limit / peak : 1;
            if (held != null) flush(need); else edge = need;
            held = x; heldN = n; heldNeed = need;
        });
        if (held != null) flush(1);
        if (used > 0) write(o, used);
    }
}
