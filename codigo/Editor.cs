using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Forms.Automation;

// Tudo o que o mini editor precisa para montar o resultado.
class EditJob
{
    public List<string> Clips; public string Id;      // Id: começo do nome dos arquivos temporários
    public string Intro, Music, Narration, Title, Sub;
    public long NarrationSkip;                        // bytes gravados antes de o clipe começar a tocar
    public int GameVolume = 100, NarrationVolume = 100, MusicVolume = 25, Kind;
    public bool Duck = true;

    // Escreve em "o" o som da abertura e depois o clipe com narração e música.
    public void Compose(Stream o, double introSeconds, bool level)
    {
        if (Intro != null)
        {
            long want = Frames(introSeconds) * (Recorder.BytesPerSec / Video.Fps), got = 0;
            try { MF.Decode(Intro, delegate(byte[] b, int n) { n = (int)Math.Min(n, want - got); o.Write(b, 0, n); got += n; }); }
            catch (System.Runtime.InteropServices.COMException) { } // vídeo sem som
            for (var z = new byte[48000]; got < want; ) { int k = (int)Math.Min(z.Length, want - got); o.Write(z, 0, k); got += k; }
        }
        using (var main = Temp(".clipe")) using (var music = Temp(".musica"))
        using (var talk = Narration == null ? null : new FileStream(Narration, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            for (int i = 0; i < Clips.Count; i++) Studio.Append(Clips[i], main, i > 0);
            if (main.Length == 0) throw new Exception("não há som nesse clipe.");
            main.Position = 0;
            double total = main.Length / (double)Recorder.BytesPerSec;
            float[] talking = null; double talkGain = 1;
            if (talk != null)
            {
                talk.Position = 44 + NarrationSkip;
                var m = new Mix(new Source(talk, 100)); m.Analyze(true, false); talkGain = m.Gain;
                if (Duck) talking = m.Activity();
                talk.Position = 44 + NarrationSkip;
            }
            var game = new Source(main, GameVolume); if (level) { var m = new Mix(new Source(main, 100)); m.Analyze(true, false); game.Boost = m.Gain; main.Position = 0; }
            game.Auto = delegate(double t) { return 1 - 0.5 * At(talking, t); };
            Source song = null;
            if (Music != null)
            {
                MF.Decode(Music, delegate(byte[] b, int n) { music.Write(b, 0, n); });
                if (music.Length == 0) throw new Exception("a música está vazia.");
                music.Position = 0; var m = new Mix(new Source(music, 100)); m.Analyze(true, false); music.Position = 0;
                // Entra em 1 segundo, sai em 2, e repete se for mais curta que o clipe.
                song = new Source(music, MusicVolume) { Loop = true, Boost = m.Gain };
                song.Auto = delegate(double t) { return (1 - 0.6 * At(talking, t)) * Math.Min(1, t) * Math.Max(0, Math.Min(1, (total - t) / 2)); };
            }
            var voice = talk == null ? null : new Source(talk, NarrationVolume) { Boost = talkGain };
            new Mix(game, voice, song).Write(delegate(byte[] b, int n) { o.Write(b, 0, n); });
        }
    }
    FileStream Temp(string ext) { return new FileStream(Id + ext, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose); }
    public static long Frames(double seconds) { return (long)Math.Round(seconds * Video.Fps); }
    static double At(float[] a, double t)
    {
        if (a == null) return 0;
        double p = t * 20; int i = (int)p;
        return i + 1 >= a.Length ? 0 : a[i] + (a[i + 1] - a[i]) * (p - i);
    }
    public void Clean() { if (Narration != null) try { File.Delete(Narration); } catch (IOException) { } }
}

// Grava o microfone só entre Start e Stop.
class Narrator
{
    volatile bool stop; long bytes; Thread thread;
    public readonly ManualResetEvent Ready = new ManualResetEvent(false);
    public volatile string Error;
    public long Bytes { get { return Interlocked.Read(ref bytes); } }
    public void Start(string micId, string path)
    {
        thread = new Thread(delegate()
        {
            try
            {
                object o; Guid iid = typeof(IAudioClient).GUID;
                Mics.Get(micId).Activate(ref iid, 23, IntPtr.Zero, out o);
                using (var f = new WavFile(path))
                    Recorder.Read((IAudioClient)o, 0, delegate { }, delegate { return stop; },
                        delegate(byte[] b, int n) { f.Write(b, 0, n); Interlocked.Add(ref bytes, n); Ready.Set(); }, delegate { });
            }
            catch (Exception e) { Error = Recorder.Why(e); }
            Ready.Set();
        });
        thread.IsBackground = true; thread.Start();
    }
    public void Stop() { stop = true; thread.Join(3000); }
}

class EditorDialog : RowDialog
{
    static readonly int[] Volumes = { 10, 15, 25, 35, 50, 75, 100, 150, 200 };
    readonly Button intro = new Button(), noIntro = new Button(), talk = new Button(), noTalk = new Button(), music = new Button(), noMusic = new Button(), listen = new Button();
    readonly ComboBox gameVol, talkVol, musicVol, kind;
    readonly CheckBox duck = new CheckBox { Checked = true };
    readonly CheckBox remember = new CheckBox();
    readonly TextBox title = new TextBox { MaxLength = 150 }, sub = new TextBox { MaxLength = 150 };
    readonly Label status = new Label();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 200 };
    readonly Player player = new Player();
    readonly Config cfg;
    public readonly EditJob Job;
    public bool Remember { get { return remember.Checked; } }
    Narrator narrator; string joined; bool synced, busy, previewing;

    public EditorDialog(List<string> clips, string name, string temp, Config c) : base("Mini editor")
    {
        cfg = c; Directory.CreateDirectory(temp);
        Job = new EditJob { Clips = clips, Id = Path.Combine(temp, "editor " + Guid.NewGuid().ToString("N")) };
        Two(intro, ChooseIntro, noIntro, "Tirar a&bertura", delegate { Job.Intro = null; });
        Two(talk, Talk, noTalk, "&Apagar narração", delegate { Job.Clean(); Job.Narration = null; });
        Two(music, ChooseMusic, noMusic, "Tirar mú&sica", delegate { Job.Music = null; });
        if (c.Remember)
        {
            if (File.Exists(c.Intro)) Job.Intro = c.Intro;
            if (File.Exists(c.Music)) Job.Music = c.Music;
        }
        gameVol = Vol("Volume do &jogo:", 100); talkVol = Vol("Volume da na&rração:", 100); musicVol = Vol("Volume da m&úsica:", 25);
        duck.Text = "Abaixar o jogo e a música enquanto eu &falo"; duck.SetBounds(12, y, 570, 30); Controls.Add(duck); y += 34;
        remember.Text = "&Lembrar a abertura e a música para os próximos"; remember.Checked = c.Remember; remember.SetBounds(12, y, 570, 30); Controls.Add(remember); y += 36;
        listen.SetBounds(12, y, 573, 34); listen.Click += delegate { Do(Listen); }; Controls.Add(listen); y += 42;
        title.Text = name; Row("&Título:", title);
        kind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        kind.Items.AddRange(new object[] { "Áudio", "Vídeo deitado, para YouTube", "Vídeo em pé, para status, Reels e Shorts" }); kind.SelectedIndex = 1;
        kind.SelectedIndexChanged += delegate { sub.Enabled = kind.SelectedIndex > 0; };
        Row("Sal&var como:", kind); Row("T&exto menor no vídeo:", sub);
        status.SetBounds(12, y, 573, 26); Controls.Add(status); y += 26;
        Buttons(); ((Button)AcceptButton).Text = "&Criar"; AcceptButton = null; // Enter nos botões não cria sem querer
        timer.Tick += delegate { Do(Tick); }; timer.Start();
        Texts();
    }
    void Two(Button a, Action fa, Button b, string text, Action fb)
    {
        a.SetBounds(12, y, 400, 34); b.SetBounds(420, y, 165, 34); b.Text = text; y += 40;
        a.Click += delegate { Do(fa); }; b.Click += delegate { Do(delegate { StopSound(); fb(); a.Focus(); Say("Tirado."); }); };
        Controls.Add(a); Controls.Add(b);
    }
    ComboBox Vol(string label, int v)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        foreach (int x in Volumes) c.Items.Add(x + "%");
        c.SelectedIndex = Array.IndexOf(Volumes, v); Row(label, c); return c;
    }
    void Do(Action a) { try { a(); } catch (Exception e) { Sounds.Error.Play(); Say("Não deu certo: " + e.Message); } Texts(); }
    void Say(string m)
    {
        status.Text = m;
        if (narrator == null) status.AccessibilityObject.RaiseAutomationNotification(AutomationNotificationKind.Other, AutomationNotificationProcessing.ImportantMostRecent, m);
    }
    static void Label(Button b, string t) { if (b.Text != t) b.Text = t; }
    void Texts()
    {
        bool rec = narrator != null;
        Label(intro, "Vídeo de a&bertura: " + (Job.Intro == null ? "nenhum" : Path.GetFileName(Job.Intro).Replace("&", "&&")));
        Label(talk, rec ? "Parar &narração" : Job.Narration == null ? "Gravar &narração" : "Gravar &narração de novo");
        Label(music, "&Música: " + (Job.Music == null ? "nenhuma" : Path.GetFileName(Job.Music).Replace("&", "&&")));
        Label(listen, previewing ? "Parar de &ouvir" : busy ? "Preparando o resultado" : "&Ouvir o resultado");
        noIntro.Enabled = Job.Intro != null; noTalk.Enabled = Job.Narration != null && !rec; noMusic.Enabled = Job.Music != null;
    }
    string Choose(string t, string filter)
    {
        StopSound();
        using (var d = new OpenFileDialog { Title = t, Filter = filter + "|Todos os arquivos|*.*" }) return d.ShowDialog(this) == DialogResult.OK ? d.FileName : null;
    }
    void ChooseIntro()
    {
        string p = Choose("Escolher vídeo de abertura", "Vídeos|*.mp4;*.mov;*.m4v;*.mkv;*.avi;*.wmv;*.webm"); if (p == null) return;
        double s; using (var i = new Intro(p, 1280, 720)) s = i.Seconds; // confere já se dá para ler
        Job.Intro = p; Say("Abertura escolhida, " + MainForm.Spoken(s) + ".");
    }
    void ChooseMusic()
    {
        string p = Choose("Escolher música", "Músicas|*.mp3;*.wav;*.m4a;*.wma;*.flac;*.aac"); if (p == null) return;
        MF.Check(p); Job.Music = p; Say("Música escolhida.");
    }
    string Base()
    {
        if (Job.Clips.Count == 1) return Job.Clips[0];
        if (joined == null)
        {
            string p = Job.Id + ".junto.wav";
            using (var m = new FileStream(Job.Id + ".junto", FileMode.Create, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose))
            {
                for (int i = 0; i < Job.Clips.Count; i++) Studio.Append(Job.Clips[i], m, i > 0);
                m.Position = 0; File.Delete(p);
                using (var w = new WavFile(p)) { var b = new byte[65536]; int n; while ((n = m.Read(b, 0, b.Length)) > 0) w.Write(b, 0, n); }
            }
            joined = p;
        }
        return joined;
    }
    void Talk()
    {
        if (narrator != null) { StopNarration(); return; }
        if (busy) throw new Exception("espere o resultado ficar pronto.");
        StopSound(); string clip = Base(), path = Job.Id + ".narracao " + DateTime.Now.Ticks + ".wav";
        player.Open(clip); // já deixa pronto para tocar
        Sounds.Start.PlaySync();
        var n = new Narrator(); n.Start(cfg.MicId, path);
        if (!n.Ready.WaitOne(4000) || n.Error != null) { n.Stop(); File.Delete(path); throw new Exception("microfone: " + (n.Error ?? "não respondeu.")); }
        Job.Clean(); Job.Narration = path; Job.NarrationSkip = n.Bytes; synced = false; narrator = n;
        player.Play(0, -1);
    }
    void StopNarration()
    {
        var n = narrator; if (n == null) return;
        player.Close(); n.Stop(); narrator = null; Sounds.End.Play();
        Job.NarrationSkip = Math.Max(0, Math.Min(Job.NarrationSkip, n.Bytes)) & ~3L;
        if (n.Error != null) throw new Exception("o microfone parou: " + n.Error);
        Say("Narração gravada, " + MainForm.Spoken((n.Bytes - Job.NarrationSkip) / (double)Recorder.BytesPerSec) + ".");
    }
    void Tick()
    {
        if (narrator != null)
        {
            if (narrator.Error != null || !player.Playing) { StopNarration(); return; }
            int pos = player.Pos;
            if (!synced && pos > 500) { Job.NarrationSkip = Math.Max(0, narrator.Bytes - (long)pos * Recorder.BytesPerSec / 1000); synced = true; } // acerta o atraso do tocador
        }
        else if (previewing && !player.Playing) { StopSound(); Say("Fim."); }
    }
    void StopSound() { if (narrator != null) StopNarration(); player.Close(); previewing = false; }
    void Collect()
    {
        Job.GameVolume = Volumes[gameVol.SelectedIndex]; Job.NarrationVolume = Volumes[talkVol.SelectedIndex]; Job.MusicVolume = Volumes[musicVol.SelectedIndex];
        Job.Duck = duck.Checked; Job.Kind = kind.SelectedIndex; Job.Title = title.Text.Trim(); Job.Sub = sub.Text.Trim();
    }
    void Listen()
    {
        if (busy) return;
        if (previewing) { StopSound(); return; }
        StopSound(); Collect(); busy = true; Say("Preparando.");
        string p = Job.Id + ".previa.wav";
        ThreadPool.QueueUserWorkItem(delegate
        {
            string err = null;
            try
            {
                double s = 0; if (Job.Intro != null) using (var i = new Intro(Job.Intro, 1280, 720)) s = i.Seconds;
                File.Delete(p);
                using (var w = new WavFile(p)) Job.Compose(new WavStream(w), s, cfg.Level);
            }
            catch (Exception e) { err = e.Message; }
            busy = false;
            try
            {
                BeginInvoke((Action)delegate { Do(delegate { if (err != null) throw new Exception(err); player.Open(p); player.Play(0, -1); previewing = true; }); });
            }
            catch (InvalidOperationException) { } // a janela já fechou
        });
    }
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (busy) { e.Cancel = true; Say("Espere o resultado ficar pronto."); return; }
        Do(StopSound);
        if (DialogResult != DialogResult.OK && Job.Narration != null &&
            MessageBox.Show(this, "Sair do editor e perder a narração?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) { e.Cancel = true; return; }
        Collect(); timer.Stop();
        foreach (string x in new[] { ".previa.wav", ".junto.wav" }) try { File.Delete(Job.Id + x); } catch (IOException) { }
        if (DialogResult != DialogResult.OK) Job.Clean();
    }
}

// Só escrita, para montar a prévia direto em WAV.
class WavStream : Stream
{
    readonly WavFile f; public WavStream(WavFile f) { this.f = f; }
    public override bool CanRead { get { return false; } }
    public override bool CanSeek { get { return false; } }
    public override bool CanWrite { get { return true; } }
    public override long Length { get { return f.Bytes; } }
    public override long Position { get { return f.Bytes; } set { throw new NotSupportedException(); } }
    public override void Flush() { }
    public override int Read(byte[] b, int o, int n) { throw new NotSupportedException(); }
    public override long Seek(long o, SeekOrigin w) { throw new NotSupportedException(); }
    public override void SetLength(long v) { throw new NotSupportedException(); }
    public override void Write(byte[] b, int o, int n) { if (n > 0) f.Write(b, o, n); }
}
