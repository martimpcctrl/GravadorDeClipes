using System;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Threading;

// ---------- Interfaces de áudio do Windows (WASAPI) ----------
[StructLayout(LayoutKind.Sequential, Pack = 2)]
struct WaveFormat { public ushort Tag, Channels; public uint Rate, BytesPerSec; public ushort Align, Bits, Extra; }

[ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioClient
{
    void Initialize(int mode, uint flags, long duration, long period, ref WaveFormat fmt, IntPtr session);
    void GetBufferSize(out uint frames);
    void GetStreamLatency(out long latency);
    void GetCurrentPadding(out uint frames);
    void IsFormatSupported(int mode, IntPtr fmt, IntPtr closest);
    void GetMixFormat(out IntPtr fmt);
    void GetDevicePeriod(out long def, out long min);
    void Start();
    void Stop();
    void Reset();
    void SetEventHandle(IntPtr handle);
    void GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
}

[ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioCaptureClient
{
    void GetBuffer(out IntPtr data, out uint frames, out uint flags, IntPtr devPos, IntPtr qpcPos);
    void ReleaseBuffer(uint frames);
    void GetNextPacketSize(out uint frames);
}

[ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IActivateOperation
{
    void GetActivateResult(out int hr, [MarshalAs(UnmanagedType.IUnknown)] out object obj);
}

[ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IActivateHandler { void ActivateCompleted(IActivateOperation op); }

// Marca o objeto como utilizável em qualquer thread; sem isso o Windows recusa a ativação.
[ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAgileObject { }

class ActivateHandler : IActivateHandler, IAgileObject
{
    public readonly ManualResetEvent Done = new ManualResetEvent(false);
    public void ActivateCompleted(IActivateOperation op) { Done.Set(); }
}

// ---------- Arquivo WAV ----------
class WavFile : IDisposable
{
    readonly FileStream fs;
    long bytes, lastHeader;
    public long Bytes { get { return bytes; } }
    public WavFile(string path)
    {
        fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        Header();
    }
    void Header()
    {
        fs.Position = 0;
        var w = new BinaryWriter(fs);
        w.Write(0x46464952); w.Write((uint)(36 + bytes)); w.Write(0x45564157);
        w.Write(0x20746D66); w.Write(16); w.Write((short)1); w.Write((short)2);
        w.Write(Recorder.Rate); w.Write(Recorder.BytesPerSec); w.Write((short)4); w.Write((short)16);
        w.Write(0x61746164); w.Write((uint)bytes);
        w.Flush();
        fs.Position = fs.Length;
        lastHeader = bytes;
    }
    public void Write(byte[] b, int off, int n)
    {
        fs.Write(b, off, n);
        bytes += n;
        // Atualiza o cabeçalho a cada 5 segundos: se o PC travar, o arquivo ainda abre.
        if (bytes - lastHeader > Recorder.BytesPerSec * 5) { Header(); fs.Flush(); }
    }
    public void Dispose() { try { Header(); } finally { fs.Dispose(); } }
}

// ---------- Sons de confirmação ----------
static class Sounds
{
    public static readonly SoundPlayer Clip = Make(880, 1320), Start = Make(523, 659, 784), End = Make(784, 659, 523), Error = Make(220, 0, 220), Mark = Make(1568), Soon = Make(988, 0, 988);
    static SoundPlayer Make(params int[] notes)
    {
        const int rate = 44100, len = rate * 9 / 100;
        var ms = new MemoryStream(); var w = new BinaryWriter(ms);
        int bytes = notes.Length * len * 2;
        w.Write(0x46464952); w.Write(36 + bytes); w.Write(0x45564157); w.Write(0x20746D66); w.Write(16);
        w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write(0x61746164); w.Write(bytes);
        foreach (int hz in notes)
            for (int i = 0; i < len; i++)
            {
                double env = Math.Min(1, Math.Min(i, len - i) / 400.0);
                w.Write((short)(Math.Sin(2 * Math.PI * hz * i / rate) * env * 7000));
            }
        ms.Position = 0;
        var p = new SoundPlayer(ms); p.Load(); return p;
    }
}

