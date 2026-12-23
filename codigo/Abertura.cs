using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

// Lê um vídeo qualquer e entrega quadros no tamanho do nosso, com faixas pretas se precisar.
class Intro : IDisposable
{
    [DllImport("mfplat.dll", PreserveSig = false)] static extern void MFCreateAttributes(out IMFAttributes a, int n);
    const int VideoStream = unchecked((int)0xFFFFFFFC);
    readonly IMFSourceReader r; readonly int w, h;
    int sw, sh, stride, rot; int[] mx, my; // mapas em 1/256 de pixel
    byte[] next, cur, scaled; long nextTime; bool end;
    public readonly double Seconds;

    static double Duration(IMFSourceReader r)
    {
        IntPtr v = Marshal.AllocHGlobal(24);
        try
        {
            for (int i = 0; i < 24; i += 4) Marshal.WriteInt32(v, i, 0);
            Guid k = new Guid("6c990d33-bb8e-477a-8598-0d5d96fcd88a");
            r.GetPresentationAttribute(-1, ref k, v);
            return Marshal.ReadInt64(v, 8) / 1e7;
        }
        finally { Marshal.FreeHGlobal(v); }
    }
    static void Size(IntPtr type, out int w, out int h, out int rot)
    {
        var a = (IMFAttributes)Marshal.GetObjectForIUnknown(type); long s;
        Guid k = new Guid(MF.FrameSize); a.GetUINT64(ref k, out s); w = (int)(s >> 32); h = (int)s;
        k = new Guid("c380465d-2271-428c-9b83-ecea3b4a85c1");
        try { a.GetUINT32(ref k, out rot); } catch (COMException) { rot = 0; }
    }
    public Intro(string path, int w, int h)
    {
        this.w = w; this.h = h;
        MF.MFStartup(0x20070, 1);
        IMFAttributes at; MFCreateAttributes(out at, 1);
        Guid k = new Guid("0f81da2c-b537-4672-a8b2-a681b17307a3"); at.SetUINT32(ref k, 1); // converte qualquer formato de cor
        IntPtr p = Marshal.GetComInterfaceForObject(at, typeof(IMFAttributes)), t = IntPtr.Zero;
        try
        {
            MF.MFCreateSourceReaderFromURL(path, p, out r);
            r.SetStreamSelection(-2, 0);
            try { r.SetStreamSelection(VideoStream, 1); }
            catch (Exception) { throw new Exception("o arquivo de abertura não tem imagem."); }
            t = MF.Type(MF.Video, MF.Nv12); r.SetCurrentMediaType(VideoStream, IntPtr.Zero, t);
            Seconds = Duration(r);
            Layout();
            Advance();
            if (next == null) throw new Exception("não consegui ler a imagem do vídeo de abertura.");
        }
        catch { Dispose(); throw; }
        finally { Marshal.Release(p); if (t != IntPtr.Zero) Marshal.Release(t); }
    }
    void Layout()
    {
        IntPtr nat, now; int nw, nh, nr, cr;
        r.GetNativeMediaType(VideoStream, 0, out nat); r.GetCurrentMediaType(VideoStream, out now);
        Size(nat, out nw, out nh, out nr); Size(now, out sw, out sh, out cr);
        Marshal.Release(nat); Marshal.Release(now);
        stride = sw;
        // Vídeo de celular em pé: pode vir deitado, com um aviso de rotação.
        rot = nr != 0 && sw == nh && sh == nw && nw != nh ? 0 : nr;
        if (rot == nr) { sw = Math.Min(sw, nw); sh = Math.Min(sh, nh); } // sem as linhas de enchimento
        Maps();
    }
    void Maps()
    {
        bool side = rot == 90 || rot == 270; int uw = side ? sh : sw, uh = side ? sw : sh;
        double f = Math.Min(w / (double)uw, h / (double)uh);
        // Girar 90 graus no sentido horário: x da origem vem do y do destino; y da origem, do x invertido.
        mx = Axis(w, uw, f, rot == 90 || rot == 180); my = Axis(h, uh, f, rot == 180 || rot == 270);
        scaled = null;
    }
    static int[] Axis(int dst, int src, double f, bool flip)
    {
        var m = new int[dst]; double off = (dst - src * f) / 2;
        for (int i = 0; i < dst; i++)
        {
            double s = (i + 0.5 - off) / f;
            if (s < 0 || s >= src) { m[i] = -1; continue; }
            if (flip) s = src - s;
            m[i] = (int)(Math.Max(0, Math.Min(src - 1, s - 0.5)) * 256);
        }
        return m;
    }
    void Advance()
    {
        while (!end)
        {
            int i, f; long t; IMFSample s;
            r.ReadSample(VideoStream, 0, out i, out f, out t, out s);
            if ((f & 0x20) != 0) Layout();
            if ((f & 2) != 0) end = true;
            if (s == null) continue;
            IMFMediaBuffer mb; IntPtr p; int max, n;
            s.ConvertToContiguousBuffer(out mb); mb.Lock(out p, out max, out n);
            var b = new byte[n]; Marshal.Copy(p, b, 0, n);
            mb.Unlock(); Marshal.ReleaseComObject(mb); Marshal.ReleaseComObject(s);
            next = b; nextTime = t; return;
        }
        next = null;
    }
    // Quadro visível no instante t (em 100 ns).
    public byte[] At(long t)
    {
        while (next != null && (cur == null || nextTime <= t)) { cur = next; scaled = null; Advance(); }
        return scaled ?? (scaled = Scale(cur));
    }
    byte[] Scale(byte[] b)
    {
        var o = new byte[w * h * 3 / 2]; bool side = rot == 90 || rot == 270;
        int uv = stride * (b.Length * 2 / 3 / stride);
        Parallel.For(0, h, delegate(int y)
        {
            for (int x = 0; x < w; x++)
            {
                int a = mx[x], c = my[y]; bool off = a < 0 || c < 0;
                int sx = side ? c : a, sy = side ? a : c;
                if (off) o[y * w + x] = 16;
                else
                {
                    int x0 = sx >> 8, y0 = sy >> 8, fx = sx & 255, fy = sy & 255, x1 = Math.Min(sw - 1, x0 + 1), r0 = y0 * stride, r1 = Math.Min(sh - 1, y0 + 1) * stride;
                    o[y * w + x] = (byte)(((b[r0 + x0] * (256 - fx) + b[r0 + x1] * fx) * (256 - fy) + (b[r1 + x0] * (256 - fx) + b[r1 + x1] * fx) * fy) >> 16);
                }
                if ((x & 1) != 0 || (y & 1) != 0) continue;
                int d = w * h + y / 2 * w + x;
                if (off) { o[d] = o[d + 1] = 128; continue; }
                int q = uv + (sy >> 9) * stride + (sx >> 9) * 2;
                o[d] = b[q]; o[d + 1] = b[q + 1];
            }
        });
        return o;
    }
    public void Dispose() { if (r != null) Marshal.ReleaseComObject(r); }
}
