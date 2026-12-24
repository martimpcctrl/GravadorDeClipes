using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;

[ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFAttributes
{
    void a01(); void a02(); void a03(); void a04();
    void GetUINT32(ref Guid k, out int v);
    void GetUINT64(ref Guid k, out long v);
    void a07(); void a08(); void a09(); void a10(); void a11(); void a12(); void a13(); void a14(); void a15(); void a16(); void a17(); void a18();
    void SetUINT32(ref Guid k, int v);
    void SetUINT64(ref Guid k, long v);
    void a21();
    void SetGUID(ref Guid k, ref Guid v);
}
[ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFSourceReader
{
    void GetStreamSelection(int i, out int on);
    void SetStreamSelection(int i, int on);
    void GetNativeMediaType(int i, int n, out IntPtr t);
    void GetCurrentMediaType(int i, out IntPtr t);
    void SetCurrentMediaType(int i, IntPtr reserved, IntPtr t);
    void SetCurrentPosition(IntPtr format, IntPtr pos);
    void ReadSample(int i, int flags, out int actual, out int streamFlags, out long time, out IMFSample s);
    void Flush(int i);
    void GetServiceForStream(int i, ref Guid a, ref Guid b, out IntPtr p);
    void GetPresentationAttribute(int i, ref Guid k, IntPtr v);
}

static class MF
{
    [DllImport("mfplat.dll", PreserveSig = false)] public static extern void MFStartup(int version, int flags);
    [DllImport("mfplat.dll", PreserveSig = false)] static extern void MFCreateMediaType(out IntPtr type);
    [DllImport("mfplat.dll", PreserveSig = false)] public static extern void MFCreateSample(out IMFSample s);
    [DllImport("mfplat.dll", PreserveSig = false)] public static extern void MFCreateMemoryBuffer(int n, out IMFMediaBuffer b);
    [DllImport("mfreadwrite.dll", PreserveSig = false, CharSet = CharSet.Unicode)]
    public static extern void MFCreateSinkWriterFromURL(string url, IntPtr stream, IntPtr attrs, out IMFSinkWriter w);
    [DllImport("mfreadwrite.dll", PreserveSig = false, CharSet = CharSet.Unicode)]
    public static extern void MFCreateSourceReaderFromURL(string url, IntPtr attrs, out IMFSourceReader r);

    public const string Channels = "37e48bf5-645e-4c5b-89de-ada9e29b696a", SampleRate = "5faeeae7-0290-4c31-9e8a-c534f68d9dba",
        AvgBytes = "1aab75c8-cfef-451c-ab95-ac034b8e1731", Bits = "f2deb57f-40fa-4764-aa33-ed4f2d1ff669",
        Bitrate = "20332624-fb0d-4d9e-bd0d-cbf6786c102e", Interlace = "e2724bb8-e676-4806-b4b2-a8d6efb44ccd",
        FrameSize = "1652c33d-d6b2-4012-b834-72030849a37d", FrameRate = "c459a2e8-3d2c-4e44-b132-fee5156c7bb0",
        PixelAspect = "c6376a1e-8d0a-4027-be45-6d9a0ad39bb6";
    public const string Audio = "73647561", Video = "73646976", Pcm = "00000001", Aac = "00001610", H264 = "34363248", Nv12 = "3231564e";

    // Tipo de mídia: pares de atributo e valor. int vira UINT32 e long vira UINT64.
    public static IntPtr Type(string major, string sub, params object[] kv)
    {
        const string tail = "-0000-0010-8000-00aa00389b71";
        IntPtr p; MFCreateMediaType(out p);
        var a = (IMFAttributes)Marshal.GetObjectForIUnknown(p);
        Guid k = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), v = new Guid(major + tail); a.SetGUID(ref k, ref v);
        k = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"); v = new Guid(sub + tail); a.SetGUID(ref k, ref v);
        for (int i = 0; i < kv.Length; i += 2)
        {
            k = new Guid((string)kv[i]);
            if (kv[i + 1] is long) a.SetUINT64(ref k, (long)kv[i + 1]); else a.SetUINT32(ref k, (int)kv[i + 1]);
        }
        return p;
    }
    public static IMFMediaBuffer Buffer(byte[] b, int n)
    {
        IMFMediaBuffer mb; IntPtr p; int max, cur;
        MFCreateMemoryBuffer(n, out mb);
        mb.Lock(out p, out max, out cur); Marshal.Copy(b, 0, p, n); mb.Unlock(); mb.SetCurrentLength(n);
        return mb;
    }
    public static void Write(IMFSinkWriter w, int stream, IMFMediaBuffer mb, long time, long dur)
    {
        IMFSample s; MFCreateSample(out s);
        s.AddBuffer(mb); s.SetSampleTime(time); s.SetSampleDuration(dur);
        w.WriteSample(stream, s);
        Marshal.ReleaseComObject(s);
    }

    static IMFSourceReader OpenSound(string path, out int ch, out int rate, bool plain)
    {
        const int first = unchecked((int)0xFFFFFFFD); // primeira faixa de áudio
        MFStartup(0x20070, 1);
        IMFSourceReader r; MFCreateSourceReaderFromURL(path, IntPtr.Zero, out r);
        IntPtr t = IntPtr.Zero, now = IntPtr.Zero;
        try
        {
            r.SetStreamSelection(-2, 0); r.SetStreamSelection(first, 1);
            // Pede já no nosso formato; se o Windows não converter, convertemos depois.
            try { if (plain) throw new COMException(); t = Type(Audio, Pcm, Bits, 16, Channels, 2, SampleRate, Recorder.Rate, "322de230-9eeb-43bd-ab7a-ff412251541d", 4, AvgBytes, Recorder.BytesPerSec); r.SetCurrentMediaType(first, IntPtr.Zero, t); }
            catch (COMException) { if (t != IntPtr.Zero) Marshal.Release(t); t = Type(Audio, Pcm, Bits, 16); r.SetCurrentMediaType(first, IntPtr.Zero, t); }
            r.GetCurrentMediaType(first, out now);
            var a = (IMFAttributes)Marshal.GetObjectForIUnknown(now);
            Guid k = new Guid(Channels); a.GetUINT32(ref k, out ch); k = new Guid(SampleRate); a.GetUINT32(ref k, out rate);
            return r;
        }
        catch { Marshal.ReleaseComObject(r); throw; }
        finally { if (t != IntPtr.Zero) Marshal.Release(t); if (now != IntPtr.Zero) Marshal.Release(now); }
    }
    public static void Check(string path)
    {
        int c, r;
        try { Marshal.ReleaseComObject(OpenSound(path, out c, out r, false)); }
        catch (COMException) { throw new Exception("o Windows não consegue ler o som de " + Path.GetFileName(path) + "."); }
    }
    // Decodifica qualquer áudio que o Windows entenda para som bruto de 48 kHz, estéreo.
    public static void Decode(string path, Action<byte[], int> write, bool plain = false)
    {
        int ch, rate; var r = OpenSound(path, out ch, out rate, plain);
        try
        {
            var conv = ch == 2 && rate == Recorder.Rate ? null : new Converter(ch, rate);
            while (true)
            {
                int i, f; long time; IMFSample s;
                r.ReadSample(unchecked((int)0xFFFFFFFD), 0, out i, out f, out time, out s);
                if (s != null)
                {
                    IMFMediaBuffer mb; IntPtr p; int max, cur;
                    s.ConvertToContiguousBuffer(out mb);
                    mb.Lock(out p, out max, out cur);
                    var b = new byte[cur]; Marshal.Copy(p, b, 0, cur);
                    mb.Unlock(); Marshal.ReleaseComObject(mb); Marshal.ReleaseComObject(s);
                    if (conv != null) b = conv.Run(b);
                    if (b.Length > 0) write(b, b.Length);
                }
                if ((f & 2) != 0) break;
            }
        }
        finally { Marshal.ReleaseComObject(r); }
    }
    // Muda canais e frequência, com interpolação cúbica.
    class Converter
    {
        readonly int ch; readonly double step; double at; readonly double[][] h = { new double[4], new double[4] };
        public Converter(int ch, int rate) { this.ch = ch; step = rate / (double)Recorder.Rate; at = 1; }
        public byte[] Run(byte[] b)
        {
            var o = new MemoryStream(b.Length * 2);
            for (int i = 0; i + ch * 2 <= b.Length; i += ch * 2)
            {
                double l = BitConverter.ToInt16(b, i), r = ch > 1 ? BitConverter.ToInt16(b, i + 2) : l;
                if (ch > 2) { double c = BitConverter.ToInt16(b, i + 4); l = l * 0.7 + c * 0.5; r = r * 0.7 + c * 0.5; } // canal central tem as falas
                for (int k = 0; k < 2; k++) { var q = h[k]; q[0] = q[1]; q[1] = q[2]; q[2] = q[3]; q[3] = k == 0 ? l : r; }
                for (at -= 1; at < 1; at += step)
                    for (int k = 0; k < 2; k++)
                    {
                        var q = h[k]; double x = at;
                        double v = q[1] + 0.5 * x * (q[2] - q[0] + x * (2 * q[0] - 5 * q[1] + 4 * q[2] - q[3] + x * (3 * (q[1] - q[2]) + q[3] - q[0])));
                        int n = (int)Math.Max(-32768, Math.Min(32767, Math.Round(v)));
                        o.WriteByte((byte)n); o.WriteByte((byte)(n >> 8));
                    }
            }
            return o.ToArray();
        }
    }
}

static class Video
{
    public const int Fps = 30;

    // Tela de título: letras grandes e claras em fundo escuro, ajustadas para caber.
    public static Bitmap Card(string title, string sub, int w, int h)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(bmp))
        using (var bg = new LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(18, 32, 74), Color.FromArgb(8, 10, 24), 90f))
        using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisWord })
        {
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.FillRectangle(bg, 0, 0, w, h);
            int m = w / 12; bool two = sub != "";
            var top = new RectangleF(m, h / 10, w - 2 * m, two ? h * 0.55f : h * 0.8f);
            Draw(g, title, FontStyle.Bold, Brushes.White, top, Math.Min(w, h) / 6, center);
            if (two)
            {
                using (var line = new SolidBrush(Color.FromArgb(255, 196, 0))) g.FillRectangle(line, w / 2 - w / 12, h * 0.68f, w / 6, 6);
                Draw(g, sub, FontStyle.Regular, Brushes.Gainsboro, new RectangleF(m, h * 0.71f, w - 2 * m, h * 0.19f), Math.Min(w, h) / 14, center);
            }
        }
        return bmp;
    }
    static void Draw(Graphics g, string text, FontStyle style, Brush b, RectangleF r, int size, StringFormat f)
    {
        for (; ; size -= 2)
            using (var font = new Font("Segoe UI", size, style, GraphicsUnit.Pixel))
            {
                // Cada palavra precisa caber inteira em uma linha, com folga.
                bool fits = g.MeasureString(text, font, (int)r.Width).Height <= r.Height;
                foreach (string x in text.Split(' ')) fits &= g.MeasureString(x, font).Width <= r.Width * 0.97f;
                if (fits || size <= 20) { g.DrawString(text, font, b, r, f); return; }
            }
    }
    static byte[] Nv12(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        var d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        var p = new byte[d.Stride * h]; Marshal.Copy(d.Scan0, p, 0, p.Length); int st = d.Stride; bmp.UnlockBits(d);
        var o = new byte[w * h * 3 / 2];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * st + x * 4; double B = p[i], G = p[i + 1], R = p[i + 2];
                o[y * w + x] = (byte)(16.5 + 0.1826 * R + 0.6142 * G + 0.0620 * B); // BT.709
                if ((x & 1) == 0 && (y & 1) == 0)
                {
                    int c = w * h + y / 2 * w + x;
                    o[c] = (byte)(128.5 - 0.1006 * R - 0.3386 * G + 0.4392 * B);
                    o[c + 1] = (byte)(128.5 + 0.4392 * R - 0.3989 * G - 0.0403 * B);
                }
            }
        return o;
    }

    // "pcm" é som bruto, da posição atual até o fim.
    public static void Make(string path, Stream pcm, string title, string sub, bool tall, string introPath)
    {
        int w = tall ? 720 : 1280, h = tall ? 1280 : 720;
        MF.MFStartup(0x20070, 1);
        var intro = introPath == null ? null : new Intro(introPath, w, h);
        long introFrames = intro == null ? 0 : EditJob.Frames(intro.Seconds);
        IMFSinkWriter sink = null; IMFMediaBuffer frame = null; var types = new List<IntPtr>();
        try
        {
            long size = (long)w << 32 | (uint)h, rate = (long)Fps << 32 | 1, square = 1L << 32 | 1;
            types.Add(MF.Type(MF.Video, MF.H264, MF.Bitrate, 1500000, MF.Interlace, 2, MF.FrameSize, size, MF.FrameRate, rate, MF.PixelAspect, square));
            types.Add(MF.Type(MF.Video, MF.Nv12, MF.Interlace, 2, MF.FrameSize, size, MF.FrameRate, rate, MF.PixelAspect, square));
            types.Add(MF.Type(MF.Audio, MF.Aac, MF.Bits, 16, MF.SampleRate, 48000, MF.Channels, 2, MF.AvgBytes, 24000));
            types.Add(MF.Type(MF.Audio, MF.Pcm, MF.Bits, 16, MF.SampleRate, 48000, MF.Channels, 2, MF.AvgBytes, 192000, "322de230-9eeb-43bd-ab7a-ff412251541d", 4));
            int v, a;
            MF.MFCreateSinkWriterFromURL(path, IntPtr.Zero, IntPtr.Zero, out sink);
            sink.AddStream(types[0], out v); sink.SetInputMediaType(v, types[1], IntPtr.Zero);
            sink.AddStream(types[2], out a); sink.SetInputMediaType(a, types[3], IntPtr.Zero);
            sink.BeginWriting();
            byte[] img; using (var card = Card(title, sub, w, h)) img = Nv12(card);
            frame = MF.Buffer(img, img.Length);
            var b = new byte[Recorder.BytesPerSec / Fps];
            for (long n = 0; ; n++)
            {
                int k = Output.Fill(pcm, b);
                if (k == 0) break;
                long t = n * 10000000 / Fps, d = (n + 1) * 10000000 / Fps - t;
                if (n < introFrames) { byte[] x = intro.At(t); var fb = MF.Buffer(x, x.Length); MF.Write(sink, v, fb, t, d); Marshal.ReleaseComObject(fb); }
                else MF.Write(sink, v, frame, t, d);
                var ab = MF.Buffer(b, k);
                MF.Write(sink, a, ab, t, (long)k * 10000000 / Recorder.BytesPerSec);
                Marshal.ReleaseComObject(ab);
            }
            sink.DoFinalize();
        }
        finally
        {
            if (intro != null) intro.Dispose();
            foreach (var t in types) Marshal.Release(t);
            if (frame != null) Marshal.ReleaseComObject(frame);
            if (sink != null) Marshal.ReleaseComObject(sink);
        }
    }
}

// Junta clipes e cria vídeos.
static class Studio
{
    const int Fade = Recorder.Rate / 50, Gap = Recorder.BytesPerSec * 3 / 10;

    public static void Append(string path, Stream o, bool gap)
    {
        if (gap) o.Write(new byte[Gap], 0, Gap);
        long start = o.Position;
        MF.Decode(path, delegate(byte[] b, int n) { o.Write(b, 0, n); });
        // Suaviza as pontas para não dar estalo na emenda.
        long end = o.Position; int f = (int)Math.Min(Fade, (end - start) / 8) * 4;
        Ramp(o, start, f, true); Ramp(o, end - f, f, false);
        o.Position = end;
    }
    // Faz o volume subir ou descer em "f" bytes.
    static void Ramp(Stream o, long at, int f, bool up)
    {
        var e = new byte[f];
        o.Position = at; Output.Fill(o, e);
        for (int i = 0; i < f; i += 2)
        {
            int s = (short)(e[i] | e[i + 1] << 8), k = up ? i : f - i;
            s = (int)((long)s * k / f); e[i] = (byte)s; e[i + 1] = (byte)(s >> 8);
        }
        o.Position = at; o.Write(e, 0, f);
    }
    // Novo clipe sem o trecho de "from" a "to", em ms, com o resto emendado.
    public static string Remove(string folder, string path, int from, int to, Config c)
    {
        string temp = Path.Combine(folder, "Em andamento"); Directory.CreateDirectory(temp);
        c = c.Copy(); c.Mp3 = path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase);
        using (var pcm = new FileStream(Path.Combine(temp, Guid.NewGuid().ToString("N") + ".pcm"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose))
        {
            long a = (long)from * Recorder.BytesPerSec / 1000 & ~3L, b = (long)to * Recorder.BytesPerSec / 1000 & ~3L, at = 0;
            MF.Decode(path, delegate(byte[] d, int n)
            {
                long s = at, e = at + n; at = e;
                if (s < a) pcm.Write(d, 0, (int)(Math.Min(e, a) - s));
                if (e > b) { int k = (int)Math.Max(0, b - s); pcm.Write(d, k, n - k); }
            });
            if (pcm.Length < Recorder.BytesPerSec / 10) throw new Exception("não sobraria nada do clipe.");
            long joint = Math.Min(a, pcm.Length); int f = (int)Math.Min(Fade * 4, Math.Min(joint, pcm.Length - joint)) & ~3;
            Ramp(pcm, joint - f, f, false); Ramp(pcm, joint, f, true);
            pcm.Position = 0;
            return Output.Encode(folder, temp, Path.GetFileNameWithoutExtension(path) + " sem trecho", new Mix(new Source(pcm, 100)), c);
        }
    }
    // kind: 0 áudio, 1 vídeo deitado, 2 vídeo em pé. Devolve o arquivo criado.
    public static string Create(string folder, List<string> clips, string title, string sub, int kind, Config c)
    {
        return Create(folder, new EditJob { Clips = clips, Title = title, Sub = sub, Kind = kind }, false, c);
    }
    // "edited": monta com abertura, narração e música.
    public static string Create(string folder, EditJob j, bool edited, Config c)
    {
        string temp = Path.Combine(folder, "Em andamento"), id = Path.Combine(temp, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        string title = j.Title, name = title; int kind = j.Kind; j.Id = j.Id ?? id;
        foreach (char x in Path.GetInvalidFileNameChars()) name = name.Replace(x, ' ');
        name = name.Trim(' ', '.'); if (name.Length > 100) name = name.Substring(0, 100).Trim(); if (name == "") name = "Clipe";
        try
        {
            using (var pcm = new FileStream(id + ".pcm", FileMode.CreateNew, FileAccess.ReadWrite))
            {
                if (edited)
                {
                    double s = 0; if (j.Intro != null) using (var i = new Intro(j.Intro, 1280, 720)) s = i.Seconds;
                    j.Compose(pcm, s, c.Level);
                }
                else for (int i = 0; i < j.Clips.Count; i++) Append(j.Clips[i], pcm, i > 0);
                if (pcm.Length == 0) throw new Exception("não há som nesses clipes.");
                pcm.Position = 0;
                if (kind == 0) return Output.Encode(folder, temp, name, new Mix(new Source(pcm, 100)), c);
                Video.Make(id + ".mp4", pcm, title, j.Sub, kind == 2, j.Intro);
            }
            string dir = Path.Combine(folder, "Vídeos"), p = Path.Combine(dir, name + ".mp4");
            Directory.CreateDirectory(dir);
            for (int i = 2; File.Exists(p); i++) p = Path.Combine(dir, name + " (" + i + ").mp4");
            File.Move(id + ".mp4", p);
            return p;
        }
        finally { foreach (string x in new[] { ".pcm", ".mp4" }) try { File.Delete(id + x); } catch (IOException) { } }
    }
}
