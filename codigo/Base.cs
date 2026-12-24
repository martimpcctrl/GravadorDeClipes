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

// Arquivos que vão dentro do programa e são copiados para a pasta temporária na hora de usar.
static class Packed
{
    public static string Get(string resource, string file)
    {
        var m = new MemoryStream();
        using (var r = typeof(Packed).Assembly.GetManifestResourceStream(resource)) r.CopyTo(m);
        byte[] want = m.ToArray();
        string dir = Path.Combine(Path.GetTempPath(), "GravadorDeClipes"), p = Path.Combine(dir, file);
        Directory.CreateDirectory(dir);
        if (!File.Exists(p) || Convert.ToBase64String(File.ReadAllBytes(p)) != Convert.ToBase64String(want)) File.WriteAllBytes(p, want);
        return p;
    }
}

// ---------- Fala do NVDA ----------
// Usa a biblioteca oficial do NVDA, que fala mesmo com o jogo na frente.
static class Nvda
{
    const string Dll = "nvdaControllerClient64.dll";
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibrary(string path);
    [DllImport(Dll)] static extern int nvdaController_testIfRunning();
    [DllImport(Dll, CharSet = CharSet.Unicode)] static extern int nvdaController_speakText(string text);
    static bool loaded;

    static void Load()
    {
        if (loaded) return;
        if (LoadLibrary(Packed.Get("nvda", Dll)) == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
        loaded = true;
    }
    public static void Speak(string text)
    {
        Load();
        if (nvdaController_testIfRunning() != 0) throw new Exception("o NVDA não está aberto.");
        if (nvdaController_speakText(text) != 0) throw new Exception("o NVDA não conseguiu falar.");
    }
}

// ---------- Sons de confirmação ----------
// Ficam na pasta "sons" e vão dentro do programa. Subir quer dizer começar ou continuar; descer, parar ou pausar.
static class Sounds
{
    public static readonly SoundPlayer Start = Load("comecar"), End = Load("parar"), Pause = Load("pausar"), Resume = Load("continuar"),
        Clip = Load("salvo"), Mark = Load("marca"), Soon = Load("aviso"), Error = Load("erro");
    static SoundPlayer Load(string name)
    {
        var p = new SoundPlayer(typeof(Sounds).Assembly.GetManifestResourceStream("som_" + name)); p.Load(); return p;
    }
}
