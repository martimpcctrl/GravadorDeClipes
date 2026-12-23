using System;
using System.IO;
using System.Runtime.InteropServices;

// ---------- Codificador MP3 do Windows (Media Foundation) ----------
[ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFMediaBuffer
{
    void Lock(out IntPtr data, out int max, out int cur);
    void Unlock();
    void GetCurrentLength(out int n);
    void SetCurrentLength(int n);
}
[ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFSample
{
    // 30 métodos herdados de IMFAttributes, que não usamos
    void a01(); void a02(); void a03(); void a04(); void a05(); void a06(); void a07(); void a08(); void a09(); void a10();
    void a11(); void a12(); void a13(); void a14(); void a15(); void a16(); void a17(); void a18(); void a19(); void a20();
    void a21(); void a22(); void a23(); void a24(); void a25(); void a26(); void a27(); void a28(); void a29(); void a30();
    void GetSampleFlags(out int f);
    void SetSampleFlags(int f);
    void GetSampleTime(out long t);
    void SetSampleTime(long t);
    void GetSampleDuration(out long t);
    void SetSampleDuration(long t);
    void GetBufferCount(out int n);
    void GetBufferByIndex(int i, out IMFMediaBuffer b);
    void ConvertToContiguousBuffer(out IMFMediaBuffer b);
    void AddBuffer(IMFMediaBuffer b);
}
[ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFSinkWriter
{
    void AddStream(IntPtr type, out int index);
    void SetInputMediaType(int index, IntPtr type, IntPtr prms);
    void BeginWriting();
    void WriteSample(int index, IMFSample sample);
    void SendStreamTick(int index, long time);
    void PlaceMarker(int index, IntPtr ctx);
    void NotifyEndOfSegment(int index);
    void Flush(int index);
    void DoFinalize();
}

class Mp3File : IDisposable
{
    [DllImport("mfplat.dll", PreserveSig = false)] static extern void MFStartup(int version, int flags);
    [DllImport("mfplat.dll", PreserveSig = false)] static extern void MFCreateMediaType(out IntPtr type);
    [DllImport("mfplat.dll", PreserveSig = false)] static extern void MFInitMediaTypeFromWaveFormatEx(IntPtr type, byte[] wfx, int size);
    [DllImport("mfplat.dll", PreserveSig = false)] static extern void MFCreateSample(out IMFSample s);
    [DllImport("mfplat.dll", PreserveSig = false)] static extern void MFCreateMemoryBuffer(int n, out IMFMediaBuffer b);
    [DllImport("mfreadwrite.dll", PreserveSig = false, CharSet = CharSet.Unicode)]
    static extern void MFCreateSinkWriterFromURL(string url, IntPtr stream, IntPtr attrs, out IMFSinkWriter w);

    IMFSinkWriter sink; int index; long bytes;

    static IntPtr Type(byte[] wfx)
    {
        IntPtr t; MFCreateMediaType(out t);
        MFInitMediaTypeFromWaveFormatEx(t, wfx, wfx.Length);
        return t;
    }
    static byte[] Format(int tag, int bytesPerSec, int align, int bits, params short[] extra)
    {
        var ms = new MemoryStream(); var w = new BinaryWriter(ms);
        w.Write((short)tag); w.Write((short)2); w.Write(Recorder.Rate); w.Write(bytesPerSec);
        w.Write((short)align); w.Write((short)bits); w.Write((short)(extra.Length * 2));
        foreach (short e in extra) w.Write(e);
        return ms.ToArray();
    }
    public Mp3File(string path, int kbps)
    {
        MFStartup(0x20070, 1);
        IntPtr o = IntPtr.Zero, i = IntPtr.Zero;
        try
        {
            MFCreateSinkWriterFromURL(path, IntPtr.Zero, IntPtr.Zero, out sink);
            // MPEGLAYER3WAVEFORMAT: id 1, flags 2 (sem preenchimento), tamanho do bloco, 1 quadro, atraso 0
            o = Type(Format(0x55, kbps * 125, 1, 0, 1, 2, 0, (short)(144 * kbps * 1000 / Recorder.Rate), 1, 0));
            i = Type(Format(1, Recorder.BytesPerSec, 4, 16));
            sink.AddStream(o, out index);
            sink.SetInputMediaType(index, i, IntPtr.Zero);
            sink.BeginWriting();
        }
        catch { Release(); throw; }
        finally { if (o != IntPtr.Zero) Marshal.Release(o); if (i != IntPtr.Zero) Marshal.Release(i); }
    }
    public void Write(byte[] b, int n)
    {
        IMFMediaBuffer mb; IMFSample s; IntPtr p; int max, cur;
        MFCreateMemoryBuffer(n, out mb);
        mb.Lock(out p, out max, out cur); Marshal.Copy(b, 0, p, n); mb.Unlock(); mb.SetCurrentLength(n);
        MFCreateSample(out s);
        s.AddBuffer(mb);
        s.SetSampleTime(bytes * 10000000 / Recorder.BytesPerSec);
        s.SetSampleDuration((long)n * 10000000 / Recorder.BytesPerSec);
        sink.WriteSample(index, s);
        bytes += n;
        Marshal.ReleaseComObject(s); Marshal.ReleaseComObject(mb);
    }
    public void Finish() { sink.DoFinalize(); }
    void Release() { if (sink != null) { Marshal.ReleaseComObject(sink); sink = null; } }
    public void Dispose() { Release(); }
}

// ---------- Gera o arquivo final a partir do som bruto ----------
static class Output
{
    static readonly object naming = new object();

    public static string Unique(string folder, string name, string ext)
    {
        string p = Path.Combine(folder, name);
        string r = p;
        for (int i = 2; File.Exists(r + ".mp3") || File.Exists(r + ".wav"); i++) r = p + " (" + i + ")";
        return r + ext;
    }
    public static string MoveIn(string temp, string folder, string name, string ext)
    {
        lock (naming) { string p = Unique(folder, name, ext); File.Move(temp, p); return p; }
    }
    public static int Fill(Stream s, byte[] b)
    {
        int t = 0, n;
        while (t < b.Length && (n = s.Read(b, t, b.Length - t)) > 0) t += n;
        return t & ~3;
    }
    public static string Encode(string folder, string tempDir, string name, Mix mix, Config c)
    {
        string temp = Path.Combine(tempDir, Guid.NewGuid().ToString("N")), ext = c.Mp3 ? ".mp3" : ".wav";
        try
        {
            if (c.Mp3)
            {
                try { using (var f = new Mp3File(temp + ext, c.Bitrate)) { mix.Write(f.Write); f.Finish(); } }
                catch (Exception) { File.Delete(temp + ext); ext = ".wav"; } // sem codificador MP3, salva em WAV para não perder o som
            }
            if (ext == ".wav") using (var f = new WavFile(temp + ext)) mix.Write(delegate(byte[] b, int n) { f.Write(b, 0, n); });
            return MoveIn(temp + ext, folder, name, ext);
        }
        finally { try { File.Delete(temp + ext); } catch (IOException) { } }
    }
    // "voice" é a voz do NVDA, quando ela é gravada à parte do jogo. "skipped" recebe quanto silêncio saiu do começo, em ms.
    public static string Produce(string folder, string tempDir, string name, Stream sys, Stream mic, Stream voice, Config c, out int skipped)
    {
        Directory.CreateDirectory(folder); Directory.CreateDirectory(tempDir);
        bool apart = mic != null && c.MicMode == 2;
        var main = new Mix(new Source(sys, 100), new Source(voice, 100), apart ? null : new Source(mic, c.MicVolume));
        if (c.Level || c.Trim) main.Analyze(c.Level, c.Trim);
        skipped = (int)(main.From * 1000 / Recorder.BytesPerSec);
        string p = Encode(folder, tempDir, name, main, c);
        if (apart)
        {
            var m = new Mix(new Source(mic, 100));
            if (c.Level) m.Analyze(true, false);
            m.From = main.From; m.To = main.To; // continua junto com o som do jogo
            Encode(folder, tempDir, name + " microfone", m, c);
        }
        return p;
    }
}

// ---------- Duração e corte de clipes prontos ----------
static class Media
{
    static readonly int[] Kbps = { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0 };
    static readonly int[] Rates = { 44100, 48000, 32000, 0 };

    // Lê um cabeçalho de quadro MPEG-1 camada 3. Devolve o tamanho do quadro, ou 0.
    static int Frame(byte[] h, int o, out int kbps, out int rate)
    {
        kbps = rate = 0;
        if (o + 4 > h.Length || h[o] != 0xFF || (h[o + 1] & 0xFE) != 0xFA) return 0;
        kbps = Kbps[h[o + 2] >> 4]; rate = Rates[(h[o + 2] >> 2) & 3];
        if (kbps == 0 || rate == 0) return 0;
        return 144000 * kbps / rate + ((h[o + 2] >> 1) & 1);
    }
    static long FirstFrame(Stream f, out int kbps, out int rate)
    {
        kbps = rate = 0;
        long start = 0;
        var id = new byte[10]; f.Position = 0;
        if (f.Read(id, 0, 10) == 10 && id[0] == 'I' && id[1] == 'D' && id[2] == '3')
            start = 10 + (id[6] << 21 | id[7] << 14 | id[8] << 7 | id[9]);
        var b = new byte[65536]; f.Position = start; int n = f.Read(b, 0, b.Length);
        for (int i = 0; i + 4 < n; i++)
        {
            int k, r, k2, r2, len = Frame(b, i, out k, out r);
            if (len > 0 && (start + i + len >= f.Length || Frame(b, i + len, out k2, out r2) > 0)) { kbps = k; rate = r; return start + i; }
        }
        throw new Exception("não reconheço o formato deste arquivo.");
    }
    static void WavData(Stream f, out byte[] fmt, out long off, out long len)
    {
        fmt = null; f.Position = 12; var r = new BinaryReader(f);
        while (f.Position + 8 <= f.Length)
        {
            uint id = r.ReadUInt32(), size = r.ReadUInt32();
            if (id == 0x20746D66 && size < 1000) fmt = r.ReadBytes((int)size);
            else if (id == 0x61746164 && fmt != null && fmt.Length >= 16) { off = f.Position; len = Math.Min(size, f.Length - off); return; }
            else f.Position += size;
            if ((size & 1) != 0) f.Position++;
        }
        throw new Exception("não reconheço o formato deste arquivo.");
    }
    static FileStream Open(string p) { return new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
    static bool IsMp3(string p) { return p.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase); }

    public static double Seconds(string path)
    {
        using (var f = Open(path))
        {
            if (IsMp3(path)) { int k, r; long o = FirstFrame(f, out k, out r); return (f.Length - o) / (k * 125.0); }
            byte[] fmt; long off, len; WavData(f, out fmt, out off, out len);
            return len / (double)BitConverter.ToInt32(fmt, 8);
        }
    }
    // Copia o trecho sem recodificar, então não há perda de qualidade.
    public static void Cut(string src, string dst, double from, double to)
    {
        using (var f = Open(src))
        using (var o = new FileStream(dst, FileMode.CreateNew))
        {
            if (IsMp3(src))
            {
                int k, r, wrote = 0; long p = FirstFrame(f, out k, out r);
                var h = new byte[4]; double t = 0;
                while (t < to)
                {
                    f.Position = p;
                    if (f.Read(h, 0, 4) < 4) break;
                    int len = Frame(h, 0, out k, out r);
                    if (len == 0) break;
                    if (t + 1152.0 / r > from)
                    {
                        var b = new byte[len]; f.Position = p;
                        if (f.Read(b, 0, len) < len) break;
                        o.Write(b, 0, len); wrote++;
                    }
                    t += 1152.0 / r; p += len;
                }
                if (wrote == 0) throw new Exception("o trecho ficou vazio.");
                return;
            }
            byte[] fmt; long off, size; WavData(f, out fmt, out off, out size);
            int bps = BitConverter.ToInt32(fmt, 8), al = BitConverter.ToInt16(fmt, 12);
            long s = Math.Min(size, (long)(from * bps)) / al * al, e = Math.Min(size, (long)(to * bps)) / al * al;
            if (e <= s) throw new Exception("o trecho ficou vazio.");
            var w = new BinaryWriter(o);
            w.Write(0x46464952); w.Write((uint)(20 + fmt.Length + e - s)); w.Write(0x45564157);
            w.Write(0x20746D66); w.Write(fmt.Length); w.Write(fmt); w.Write(0x61746164); w.Write((uint)(e - s));
            f.Position = off + s; var buf = new byte[65536];
            for (long left = e - s; left > 0; )
            {
                int n = f.Read(buf, 0, (int)Math.Min(left, buf.Length));
                if (n == 0) throw new EndOfStreamException();
                w.Write(buf, 0, n); left -= n;
            }
        }
    }
}
