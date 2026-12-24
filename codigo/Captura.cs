using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class DeviceEnumerator { }
[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDeviceEnumerator
{
    void EnumAudioEndpoints(int flow, int state, out IDeviceCollection c);
    void GetDefaultAudioEndpoint(int flow, int role, out IDevice d);
    void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice d);
}
[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDeviceCollection { void GetCount(out int n); void Item(int i, out IDevice d); }
[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDevice
{
    void Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    void OpenPropertyStore(int access, out IPropertyStore s);
    void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
}
[StructLayout(LayoutKind.Sequential, Pack = 4)] struct PropKey { public Guid Id; public int Pid; }
[ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPropertyStore { void GetCount(out int n); void GetAt(int i, out PropKey k); void GetValue(ref PropKey k, IntPtr v); }

static class Mics
{
    [DllImport("ole32.dll")] static extern int PropVariantClear(IntPtr p);

    // Pares: identificador, nome.
    public static List<KeyValuePair<string, string>> List()
    {
        var r = new List<KeyValuePair<string, string>>();
        IDeviceCollection c; int n;
        ((IDeviceEnumerator)new DeviceEnumerator()).EnumAudioEndpoints(1, 1, out c);
        c.GetCount(out n);
        for (int i = 0; i < n; i++)
        {
            IDevice d; string id, name = null; IPropertyStore s;
            c.Item(i, out d); d.GetId(out id);
            IntPtr v = Marshal.AllocHGlobal(24);
            try
            {
                for (int j = 0; j < 24; j += 4) Marshal.WriteInt32(v, j, 0);
                var k = new PropKey { Id = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 14 };
                d.OpenPropertyStore(0, out s); s.GetValue(ref k, v);
                if (Marshal.ReadInt16(v) == 31) name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(v, 8));
                PropVariantClear(v);
            }
            finally { Marshal.FreeHGlobal(v); }
            r.Add(new KeyValuePair<string, string>(id, name ?? "Microfone " + (i + 1)));
        }
        return r;
    }
    public static IDevice Get(string id)
    {
        IDevice d; var e = (IDeviceEnumerator)new DeviceEnumerator();
        if (id != "") e.GetDevice(id, out d); else e.GetDefaultAudioEndpoint(1, 0, out d);
        return d;
    }
}

// Guarda os últimos minutos de som. As posições são contadas em bytes desde o início.
class Track
{
    readonly byte[] ring = new byte[Recorder.BytesPerSec * Recorder.MaxSeconds];
    public long Total;
    public void Write(byte[] b, int off, int n)
    {
        while (n > 0)
        {
            int p = (int)(Total % ring.Length), k = Math.Min(n, ring.Length - p);
            Buffer.BlockCopy(b, off, ring, p, k);
            Total += k; off += k; n -= k;
        }
    }
    public void SilenceTo(long pos)
    {
        if (pos - Total >= ring.Length) { Array.Clear(ring, 0, ring.Length); Total = pos; }
        while (Total < pos)
        {
            int p = (int)(Total % ring.Length), k = (int)Math.Min(pos - Total, ring.Length - p);
            Array.Clear(ring, p, k); Total += k;
        }
    }
    public byte[] Read(long from, int n)
    {
        var r = new byte[n]; // o que ainda não chegou fica em silêncio
        long end = Math.Min(from + n, Total);
        for (long at = Math.Max(from, Total - ring.Length); at < end; )
        {
            int p = (int)(at % ring.Length), k = (int)Math.Min(end - at, ring.Length - p);
            Buffer.BlockCopy(ring, p, r, (int)(at - from), k); at += k;
        }
        return r;
    }
}

// Som que acompanha o principal: microfone ou voz do NVDA.
class SideFile
{
    public WavFile File; public long Pos;
    public void Write(long at, byte[] b, int n)
    {
        if (at > Pos)
        {
            var z = new byte[48000];
            while (Pos < at) { int k = (int)Math.Min(z.Length, at - Pos); File.Write(z, 0, k); Pos += k; }
        }
        int skip = (int)Math.Min(n, Pos - at);
        if (n > skip) { File.Write(b, skip, n - skip); Pos += n - skip; }
    }
}

// Gravação em andamento: som bruto em WAV, convertido no fim.
class Segment
{
    public string Title, Name, Base;
    public WavFile Sys; public SideFile Mic, Voice;
    public long Limit;        // tamanho em que a gravação para sozinha; 0 = sem limite
    public bool Warned, Paused;
    public long Gap;          // bytes que passaram em pausa e ficaram fora do arquivo
    public int Game;          // processo do jogo; 0 = todo o som do computador
    public readonly List<int> Marks = new List<int>(); // em ms
    public string SysPath { get { return Base + ".sistema.wav"; } }
    public string MicPath { get { return Base + ".microfone.wav"; } }
    public string VoicePath { get { return Base + ".nvda.wav"; } }
    public void Close()
    {
        try { Sys.Dispose(); }
        finally { if (Mic != null) Mic.File.Dispose(); if (Voice != null) Voice.File.Dispose(); }
    }
}

class Recorder
{
    public const int Rate = 48000, BytesPerSec = Rate * 4, MaxSeconds = 300;
    const long MaxFile = 3000000000L; // o formato WAV vai até 4 GB
    readonly Track sys = new Track(), mic = new Track(), voice = new Track();
    readonly object sync = new object();
    volatile Segment seg;
    long begin; // o clipe não volta para antes deste ponto
    volatile bool quit, restartSys, restartMic;
    volatile Config cfg;
    Thread sysThread, micThread, voiceThread;
    readonly string temp;
    public readonly string Folder;
    public Action<string> OnError;          // mensagem de erro
    public Action<string> OnReady;          // captura voltou a funcionar
    public Action OnTimeUp;                 // a gravação parou sozinha, no tempo escolhido
    public Action OnSoon;                   // faltam 5 segundos
    public Action<string, List<int>> OnSaved; // gravação pronta e as marcas dela

    [DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = false)]
    static extern void ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid iid,
        IntPtr prms, IActivateHandler handler, out IActivateOperation op);

    public Recorder(string folder, Config c) { Folder = folder; temp = Path.Combine(folder, "Em andamento"); cfg = c; }

    public void Apply(Config c)
    {
        var old = cfg;
        if (c.Replay && !old.Replay) lock (sync) begin = sys.Total;
        cfg = c;
        if (old.Nvda != c.Nvda) restartSys = true;
        if ((old.MicMode == 0) != (c.MicMode == 0) || old.MicId != c.MicId) restartMic = true;
    }
    // Fora de uma gravação, nada é capturado, a não ser que o usuário ligue essa opção.
    bool Needed { get { return cfg.Replay || seg != null; } }
    public bool Recording { get { lock (sync) return seg != null; } }

    public void Start()
    {
        Recover();
        sysThread = Run(delegate { Loop("o som do computador", delegate { return Needed; }, CaptureSys); });
        micThread = Run(delegate { Loop("o microfone", delegate { return Needed && cfg.MicMode != 0; }, CaptureMic); });
        voiceThread = Run(delegate { Loop("a voz do NVDA", delegate { return VoiceNeeded && NvdaPid() != 0; }, CaptureVoice); });
    }
    bool VoiceNeeded { get { var s = seg; return s != null && s.Voice != null; } }
    static Thread Run(ThreadStart f)
    {
        var t = new Thread(f); // MTA, exigido pela captura
        t.IsBackground = true; t.Priority = ThreadPriority.AboveNormal; t.Start();
        return t;
    }
    public void Stop()
    {
        quit = true;
        if (sysThread != null) { sysThread.Join(3000); micThread.Join(3000); voiceThread.Join(3000); }
        StopFile();
    }
    void Error(string m) { if (OnError != null) OnError(m); }

    // ---------- Captura ----------
    void Loop(string what, Func<bool> enabled, Action<Action> capture)
    {
        bool told = false;
        while (!quit)
        {
            if (!enabled()) { told = false; Thread.Sleep(20); continue; }
            try
            {
                capture(delegate { if (told && OnReady != null) OnReady("Voltei a gravar " + what + "."); told = false; });
            }
            catch (Exception e)
            {
                if (quit) return;
                string why = Why(e);
                if (!told) Error("Não consigo gravar " + what + ": " + why);
                told = true;
                for (int i = 0; i < 20 && !quit; i++) Thread.Sleep(100);
            }
        }
    }

    public static string Why(Exception e)
    {
        return e.HResult == unchecked((int)0x80070005) ? "o Windows não deu permissão. Veja Privacidade, Microfone, nas configurações do Windows."
            : e.HResult == unchecked((int)0x80070490) ? "nenhum aparelho encontrado." : e.Message;
    }

    static int NvdaPid()
    {
        int id = 0;
        foreach (var p in Process.GetProcessesByName("nvda")) { if (id == 0) id = p.Id; p.Dispose(); }
        return id;
    }

    static IAudioClient ActivateProcess(int pid, bool only)
    {
        IntPtr prm = Marshal.AllocHGlobal(12), pv = Marshal.AllocHGlobal(24);
        try
        {
            Marshal.WriteInt32(prm, 0, 1);    // PROCESS_LOOPBACK
            Marshal.WriteInt32(prm, 4, pid);
            Marshal.WriteInt32(prm, 8, only ? 0 : 1); // só este programa, ou tudo menos ele
            for (int i = 0; i < 24; i += 4) Marshal.WriteInt32(pv, i, 0);
            Marshal.WriteInt16(pv, 0, 65);    // VT_BLOB
            Marshal.WriteInt32(pv, 8, 12);
            Marshal.WriteIntPtr(pv, 16, prm);
            var h = new ActivateHandler();
            Guid iid = typeof(IAudioClient).GUID;
            IActivateOperation op;
            ActivateAudioInterfaceAsync("VAD\\Process_Loopback", ref iid, pv, h, out op);
            if (!h.Done.WaitOne(5000)) throw new Exception("o Windows não respondeu.");
            int hr; object o;
            op.GetActivateResult(out hr, out o);
            Marshal.ThrowExceptionForHR(hr);
            return (IAudioClient)o;
        }
        finally { Marshal.FreeHGlobal(pv); Marshal.FreeHGlobal(prm); }
    }

    // Hora em que o último pacote foi captado, em 100 ns, no relógio do Stopwatch. 0 se o Windows não disser.
    [ThreadStatic] static long stamp;
    // Lê pacotes até "stop" pedir para parar. "idle" roda a cada volta.
    public static void Read(IAudioClient client, uint flags, Action ok, Func<bool> stop, Action<byte[], int> data, Action idle)
    {
        IAudioCaptureClient cap = null; IntPtr when = Marshal.AllocHGlobal(8);
        using (var ev = new AutoResetEvent(false))
        try
        {
            var f = new WaveFormat { Tag = 1, Channels = 2, Rate = Rate, BytesPerSec = BytesPerSec, Align = 4, Bits = 16 };
            // aviso por evento + conversão automática para o nosso formato
            client.Initialize(0, flags | 0x00040000u | 0x80000000u | 0x08000000u, 2000000, 0, ref f, IntPtr.Zero);
            client.SetEventHandle(ev.SafeWaitHandle.DangerousGetHandle());
            Guid iid = typeof(IAudioCaptureClient).GUID; object o;
            client.GetService(ref iid, out o);
            cap = (IAudioCaptureClient)o;
            client.Start();
            ok();
            byte[] buf = new byte[BytesPerSec];
            while (!stop())
            {
                ev.WaitOne(100);
                uint next;
                cap.GetNextPacketSize(out next);
                while (next > 0)
                {
                    IntPtr p; uint frames, fl;
                    Marshal.WriteInt64(when, 0);
                    cap.GetBuffer(out p, out frames, out fl, IntPtr.Zero, when);
                    stamp = (fl & 4) != 0 ? 0 : Marshal.ReadInt64(when); // 4: hora inválida
                    int n = (int)frames * 4;
                    if (buf.Length < n) buf = new byte[n];
                    if ((fl & 2) != 0) Array.Clear(buf, 0, n); else Marshal.Copy(p, buf, 0, n);
                    cap.ReleaseBuffer(frames);
                    data(buf, n);
                    cap.GetNextPacketSize(out next);
                }
                idle();
            }
            client.Stop();
        }
        finally
        {
            Marshal.FreeHGlobal(when);
            if (cap != null) Marshal.ReleaseComObject(cap);
            Marshal.ReleaseComObject(client);
        }
    }

    void CaptureSys(Action ok)
    {
        restartSys = false;
        // Com a voz do NVDA incluída, ficam de fora só os sons deste programa.
        var now0 = seg; int game = now0 == null || cfg.Replay ? 0 : now0.Game;
        bool nvda = cfg.Nvda || game != 0; int skip = nvda ? 0 : NvdaPid();
        var clock = Stopwatch.StartNew(); double zero = 0; long expect = 0; // hora do começo do arquivo e do próximo pacote
        long written = 0, lastPacket = 0, lastCheck = 0;
        Read(ActivateProcess(game != 0 ? game : skip != 0 ? skip : Process.GetCurrentProcess().Id, game != 0), 0x00020000u, ok,
            delegate { return quit || restartSys || !Needed || !cfg.Replay && seg != now0; },
            delegate(byte[] b, int n)
            {
                // Se o Windows pulou um pedaço, completa com silêncio, para a gravação não encolher e o vídeo não desencontrar.
                if (stamp != 0)
                {
                    if (zero == 0) zero = stamp - written * 1e7 / Rate;
                    long late = (long)((stamp - zero) * Rate / 1e7) - written;
                    if (expect != 0 && stamp - expect > 50000 && late > Rate / 200 && late < Rate) { AppendSys(new byte[late * 4], (int)late * 4); written += late; }
                    expect = stamp + n / 4 * 10000000L / Rate;
                }
                AppendSys(b, n); written += n / 4; lastPacket = clock.ElapsedMilliseconds;
            },
            delegate
            {
                // Sem som tocando podem não chegar dados: completa com silêncio para manter o tempo certo.
                long now = clock.ElapsedMilliseconds, deficit = now * Rate / 1000 - written;
                if (deficit > Rate * 3) written += deficit; // o PC dormiu: não preenche esse intervalo
                else if (now - lastPacket > 150 && deficit > Rate / 5)
                {
                    int n = (int)(deficit - Rate / 20) * 4;
                    AppendSys(new byte[n], n); written += n / 4;
                }
                if (now - lastCheck > 3000)
                {
                    lastCheck = now;
                    if (!nvda && NvdaPid() != skip) restartSys = true; // o NVDA foi reiniciado
                }
            });
    }

    void CaptureMic(Action ok)
    {
        restartMic = false;
        string want = cfg.MicId, id, now; object o;
        var dev = Mics.Get(want); dev.GetId(out id);
        Guid iid = typeof(IAudioClient).GUID;
        dev.Activate(ref iid, 23, IntPtr.Zero, out o);
        var clock = Stopwatch.StartNew(); long last = 0;
        Read((IAudioClient)o, 0, ok, delegate { return quit || restartMic || !Needed; },
            delegate(byte[] b, int n) { AppendSide(mic, delegate(Segment s) { return s.Mic; }, b, n); }, delegate
        {
            if (want != "" || clock.ElapsedMilliseconds - last < 3000) return;
            last = clock.ElapsedMilliseconds;
            Mics.Get("").GetId(out now);
            if (now != id) restartMic = true; // mudou o microfone padrão
        });
    }

    void CaptureVoice(Action ok)
    {
        int pid = NvdaPid(); var clock = Stopwatch.StartNew(); long last = 0; bool gone = false;
        Read(ActivateProcess(pid, true), 0x00020000u, ok, delegate { return quit || gone || !VoiceNeeded; },
            delegate(byte[] b, int n) { AppendSide(voice, delegate(Segment s) { return s.Voice; }, b, n); },
            delegate
            {
                if (clock.ElapsedMilliseconds - last < 3000) return;
                last = clock.ElapsedMilliseconds; gone = NvdaPid() != pid;
            });
    }

    void AppendSys(byte[] b, int n)
    {
        bool done = false, soon = false;
        Write(delegate
        {
            sys.Write(b, 0, n);
            if (seg == null) return;
            if (seg.Paused) { seg.Gap += n; return; }
            if (seg.Limit > 0 && seg.Sys.Bytes + n >= seg.Limit)
            {
                var t = seg; seg = null;
                t.Sys.Write(b, 0, (int)(t.Limit - t.Sys.Bytes));
                t.Close(); Finish(t, cfg); done = true;
                return;
            }
            seg.Sys.Write(b, 0, n);
            if (!seg.Warned && seg.Limit >= 10L * BytesPerSec && seg.Sys.Bytes >= seg.Limit - 5L * BytesPerSec) seg.Warned = soon = true;
            if (seg.Sys.Bytes > MaxFile)
            {
                var s = seg; seg = null; s.Close(); Finish(s, cfg);
                OpenSegment(s.Title, s.Game, s.Limit > 0 ? s.Limit - s.Sys.Bytes : 0);
            }
        });
        if (soon && cfg.Warn && OnSoon != null) OnSoon();
        if (done && OnTimeUp != null) OnTimeUp();
    }
    void AppendSide(Track t, Func<Segment, SideFile> file, byte[] b, int n)
    {
        Write(delegate
        {
            // Acompanha a posição do som do computador, para os dois ficarem juntos.
            long diff = sys.Total - t.Total;
            if (diff > BytesPerSec * 3 / 10) t.SilenceTo(Math.Max(sys.Total - n, t.Total));
            else if (diff < -BytesPerSec / 2) return;
            var f = seg == null ? null : file(seg);
            if (f != null && !seg.Paused) f.Write(t.Total - seg.Gap, b, n);
            t.Write(b, 0, n);
        });
    }
    void Write(Action a)
    {
        string err = null;
        lock (sync)
        {
            try { a(); }
            catch (Exception e)
            {
                err = "A gravação parou: " + e.Message;
                var s = seg; seg = null;
                if (s != null) { try { s.Close(); } catch (Exception) { } Finish(s, cfg); }
            }
        }
        if (err != null) Error(err);
    }

    // ---------- Gravação longa ----------
    static string Stamp(string kind) { return kind + " " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss"); }
    void OpenSegment(string title, int game, long limit)
    {
        Directory.CreateDirectory(temp);
        // Gravação nova: os sons que acompanham começam juntos com o principal.
        foreach (var t in new[] { mic, voice }) if (t.Total > sys.Total && (!cfg.Replay || t == voice)) t.Total = sys.Total;
        var s = new Segment { Title = title, Name = Stamp(title), Game = game, Limit = limit };
        string p = Path.Combine(temp, s.Name); s.Base = p;
        for (int i = 2; File.Exists(s.SysPath); i++) s.Base = p + " (" + i + ")";
        s.Sys = new WavFile(s.SysPath);
        if (cfg.MicMode != 0) s.Mic = new SideFile { File = new WavFile(s.MicPath), Pos = sys.Total };
        if (game != 0 && cfg.Nvda) s.Voice = new SideFile { File = new WavFile(s.VoicePath), Pos = sys.Total };
        seg = s;
    }
    // "game" limita a gravação a um programa; 0 grava tudo.
    public void StartFile(string title, int game)
    {
        lock (sync) if (seg == null) OpenSegment(title, cfg.Replay ? 0 : game, (long)cfg.Length * BytesPerSec);
    }
    // Pausa ou continua. Devolve se ficou em pausa.
    public bool TogglePause()
    {
        lock (sync)
        {
            if (seg == null) throw new Exception("só dá para pausar durante a gravação.");
            return seg.Paused = !seg.Paused;
        }
    }
    // Segundos já gravados e limite (0 = sem limite). Falso se não estiver gravando.
    public bool Progress(out double done, out double limit, out bool paused)
    {
        lock (sync)
        {
            done = limit = 0; paused = false;
            if (seg == null) return false;
            done = seg.Sys.Bytes / (double)BytesPerSec; limit = seg.Limit / (double)BytesPerSec; paused = seg.Paused; return true;
        }
    }
    // Marca o momento atual. Devolve quantas marcas há, ou 0 se não estiver gravando.
    public int Mark()
    {
        lock (sync)
        {
            if (seg == null) return 0;
            seg.Marks.Add((int)(seg.Sys.Bytes * 1000 / BytesPerSec)); return seg.Marks.Count;
        }
    }
    public void StopFile()
    {
        Segment s;
        lock (sync) { s = seg; seg = null; if (s != null) s.Close(); }
        if (s != null) Finish(s, cfg);
    }
    void Finish(Segment s, Config c)
    {
        // Thread comum: o programa só termina de fechar depois da conversão.
        new Thread(delegate()
        {
            try
            {
                string path; int skipped;
                using (var a = Raw(s.SysPath))
                using (var m = File.Exists(s.MicPath) ? Raw(s.MicPath) : null)
                using (var v = File.Exists(s.VoicePath) ? Raw(s.VoicePath) : null)
                    path = Output.Produce(Folder, temp, s.Name, a, m, v, c, out skipped);
                File.Delete(s.SysPath); File.Delete(s.MicPath); File.Delete(s.VoicePath);
                if (OnSaved != null) OnSaved(path, s.Marks.ConvertAll<int>(delegate(int x) { return Math.Max(0, x - skipped); }));
            }
            catch (Exception e) { Error("Não consegui converter a gravação. O som original está na pasta Em andamento: " + e.Message); }
        }).Start();
    }
    static Stream Raw(string p) { return new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read) { Position = 44 }; }

    // Se o PC desligou no meio de uma gravação, aproveita o que ficou no disco.
    void Recover()
    {
        if (!Directory.Exists(temp)) return;
        // Sobras do mini editor, se o programa fechou no meio.
        foreach (string p in Directory.GetFiles(temp, "editor *")) try { File.Delete(p); } catch (IOException) { }
        foreach (string p in Directory.GetFiles(temp, "*.sistema.wav"))
        {
            if (new FileInfo(p).Length <= 44) continue;
            string b = p.Substring(0, p.Length - ".sistema.wav".Length);
            Finish(new Segment { Name = Path.GetFileName(b) + " recuperada", Base = b }, cfg);
        }
    }

    // ---------- Clipe ----------
    public string SaveClip(string title)
    {
        var c = cfg; byte[] a, m = null;
        lock (sync)
        {
            int n = (int)Math.Min(sys.Total - begin, (long)c.Seconds * BytesPerSec);
            if (n == 0) throw new Exception("ainda não há som guardado.");
            a = sys.Read(sys.Total - n, n);
            if (c.MicMode != 0) m = mic.Read(sys.Total - n, n);
        }
        int skipped;
        return Output.Produce(Folder, temp, Stamp(title), new MemoryStream(a), m == null ? null : new MemoryStream(m), null, c, out skipped);
    }
}
