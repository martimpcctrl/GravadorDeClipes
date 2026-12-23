using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Forms.Automation;
using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")] // recursos de acessibilidade atuais

// ---------- Tocador ----------
class Player
{
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int mciSendString(string c, StringBuilder r, int n, IntPtr h);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern bool mciGetErrorString(int e, StringBuilder r, int n);
    public string File;
    static int count; readonly string id = "clipe" + ++count; // cada tocador tem o seu nome
    static string Send(string c)
    {
        var r = new StringBuilder(260); int e = mciSendString(c, r, 260, IntPtr.Zero);
        if (e != 0) { var m = new StringBuilder(260); mciGetErrorString(e, m, 260); throw new Exception(m.ToString()); }
        return r.ToString();
    }
    public void Open(string path)
    {
        if (File == path) return;
        Close();
        Send("open \"" + path + "\" type mpegvideo alias " + id); File = path;
        Send("set " + id + " time format milliseconds");
    }
    public void Close() { if (File != null) { File = null; try { Send("close " + id); } catch (Exception) { } } }
    public bool Playing { get { return File != null && Send("status " + id + " mode") == Mode; } }
    // O nome do estado pode vir traduzido pelo Windows; aprende o texto ao tocar.
    static string Mode = "playing";
    public int Pos { get { return int.Parse(Send("status " + id + " position")); } }
    public int Length { get { return int.Parse(Send("status " + id + " length")); } }
    public void Play(int from, int to)
    {
        Send("play " + id + " from " + from + (to >= 0 ? " to " + to : ""));
        Mode = Send("status " + id + " mode");
    }
    public void Pause() { Send("pause " + id); }
    public void Seek(int ms) { Send("seek " + id + " to " + ms); }
}

class ClipItem
{
    public string Path, Text;
    public DateTime Time;
    public override string ToString() { return Text; }
}

// ---------- Diálogos ----------
class RowDialog : Form
{
    protected int y = 12; protected Control host;
    protected RowDialog(string title)
    {
        Text = title; Font = new Font("Segoe UI", 11); host = this;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
    }
    protected void Row(string label, Control c)
    {
        host.Controls.Add(new Label { Text = label, Left = 12, Top = y + 4, Width = 240 });
        c.SetBounds(255, y, 330, 30); host.Controls.Add(c); y += 38;
    }
    protected void Buttons()
    {
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK };
        var no = new Button { Text = "Cancelar", DialogResult = DialogResult.Cancel };
        ok.SetBounds(340, y + 6, 118, 34); no.SetBounds(467, y + 6, 118, 34);
        Controls.Add(ok); Controls.Add(no); AcceptButton = ok; CancelButton = no;
        ClientSize = new Size(597, y + 52);
    }
}

class RenameDialog : RowDialog
{
    readonly TextBox box = new TextBox();
    public string Value { get { return box.Text.Trim(); } }
    public RenameDialog(string name) : base("Renomear clipe") { box.Text = name; Row("&Novo nome:", box); Buttons(); box.SelectAll(); }
}

class VideoDialog : RowDialog
{
    readonly TextBox title = new TextBox(), sub = new TextBox();
    readonly ComboBox shape = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
    public string Title { get { return title.Text.Trim(); } }
    public string Sub { get { return sub.Text.Trim(); } }
    public int Kind { get { return shape.SelectedIndex + 1; } }
    public VideoDialog(string name) : base("Salvar como vídeo")
    {
        title.Text = name; title.MaxLength = 150; sub.MaxLength = 150;
        shape.Items.AddRange(new object[] { "Deitado, para YouTube", "Em pé, para status, Reels e Shorts" }); shape.SelectedIndex = 0;
        Row("&Título na tela:", title); Row("Texto &menor, opcional:", sub); Row("&Formato da tela:", shape);
        Buttons(); title.SelectAll();
    }
}

// Ordem e nome dos melhores momentos.
class BestDialog : RowDialog
{
    readonly ListBox list = new ListBox();
    readonly TextBox title = new TextBox(), sub = new TextBox();
    readonly ComboBox kind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
    public readonly List<string> Paths;
    public string Title { get { return title.Text.Trim(); } }
    public string Sub { get { return sub.Text.Trim(); } }
    public int Kind { get { return kind.SelectedIndex; } }
    public BestDialog(List<string> paths) : base("Melhores momentos")
    {
        Paths = new List<string>(paths);
        Row("&Clipes, na ordem:", list); list.Height = 180; list.IntegralHeight = false; y += 150;
        AddButton("&Subir na ordem", 12, delegate { MoveBy(-1); });
        AddButton("&Descer na ordem", 205, delegate { MoveBy(1); });
        AddButton("Ti&rar da lista", 398, Remove);
        y += 40;
        AddButton("Abrir no mini &editor, com abertura, narração e música", 12, delegate { if (Paths.Count > 0) DialogResult = DialogResult.Retry; });
        Controls[Controls.Count - 1].Width = 573;
        y += 42;
        title.Text = "Melhores momentos"; title.MaxLength = sub.MaxLength = 150;
        kind.Items.AddRange(new object[] { "Áudio", "Vídeo deitado, para YouTube", "Vídeo em pé, para status, Reels e Shorts" }); kind.SelectedIndex = 0;
        kind.SelectedIndexChanged += delegate { sub.Enabled = kind.SelectedIndex > 0; }; sub.Enabled = false;
        Row("&Título:", title); Row("Sal&var como:", kind); Row("Texto &menor no vídeo:", sub);
        Buttons(); ((Button)AcceptButton).Text = "Criar";
        list.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Delete) Remove();
            else if (e.Control && e.KeyCode == Keys.Up) MoveBy(-1);
            else if (e.Control && e.KeyCode == Keys.Down) MoveBy(1);
            else return;
            e.Handled = true;
        };
        Fill(0);
    }
    void AddButton(string text, int x, Action a)
    {
        var b = new Button { Text = text }; b.SetBounds(x, y, 187, 34); b.Click += delegate { a(); }; Controls.Add(b);
    }
    void Fill(int sel)
    {
        list.Items.Clear();
        for (int i = 0; i < Paths.Count; i++) list.Items.Add((i + 1) + ", " + Path.GetFileNameWithoutExtension(Paths[i]));
        if (Paths.Count > 0) list.SelectedIndex = Math.Max(0, Math.Min(sel, Paths.Count - 1));
        if (AcceptButton != null) ((Button)AcceptButton).Enabled = Paths.Count > 0;
    }
    void MoveBy(int d)
    {
        int i = list.SelectedIndex, j = i + d;
        if (i < 0 || j < 0 || j >= Paths.Count) return;
        string p = Paths[i]; Paths[i] = Paths[j]; Paths[j] = p; Fill(j);
    }
    void Remove() { int i = list.SelectedIndex; if (i >= 0) { Paths.RemoveAt(i); Fill(i); } }
}

// Caixa que recebe um atalho: basta apertar a combinação.
class HotkeyBox : TextBox
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    readonly Keys standard; Keys value;
    public Keys Value { get { return value; } set { this.value = value; Text = Config.KeyText(value); } }
    public HotkeyBox(Keys value, Keys standard) { ReadOnly = true; this.standard = standard; Value = value; }

    public static bool Register(IntPtr h, int id, Keys k)
    {
        // 0x4000: não repete ao segurar a tecla
        uint m = 0x4000u | ((k & Keys.Alt) != 0 ? 1u : 0) | ((k & Keys.Control) != 0 ? 2u : 0) | ((k & Keys.Shift) != 0 ? 4u : 0);
        return RegisterHotKey(h, id, m, (uint)(k & Keys.KeyCode));
    }
    void Tell(string m) { AccessibilityObject.RaiseAutomationNotification(AutomationNotificationKind.Other, AutomationNotificationProcessing.ImportantMostRecent, m); }
    protected override bool ProcessCmdKey(ref Message msg, Keys k)
    {
        Keys c = k & Keys.KeyCode;
        if (c == Keys.ControlKey || c == Keys.Menu || c == Keys.ShiftKey) return base.ProcessCmdKey(ref msg, k);
        if (k == Keys.Back || k == Keys.Delete) { Value = standard; Tell("Voltou para " + Text); return true; }
        if (c == Keys.Tab || !Config.GoodHot(k))
        {
            if ((k & Keys.Control) == 0 || c == Keys.Tab) return base.ProcessCmdKey(ref msg, k);
            Tell("Use duas teclas de controle, como Ctrl+Alt ou Ctrl+Shift, e uma letra."); return true;
        }
        if (!Register(Handle, 1, k)) { Sounds.Error.Play(); Tell(Config.KeyText(k) + " já é usado por outro programa. Escolha outro."); return true; }
        UnregisterHotKey(Handle, 1);
        Value = k; Tell(Text); return true;
    }
}

class SettingsDialog : RowDialog
{
    const string RunKey = Setup.RunKey, RunName = Setup.RunName;
    static readonly int[] Volumes = { 25, 50, 75, 100, 150, 200, 300, 400 };
    readonly TabControl tabs = new TabControl();
    readonly ComboBox length, duration, source, format, mic, device, volume;
    readonly NumericUpDown other = new NumericUpDown { Minimum = Config.MinLength, Maximum = Config.MaxLength };
    readonly CheckBox replay, warn, name, nvda, level, trim, startup, update;
    readonly HotkeyBox[] hot = new HotkeyBox[4];
    readonly List<string> ids = new List<string>();
    readonly Config cfg;
    int tallest;

    void Page(string title)
    {
        tallest = Math.Max(tallest, y); y = 14;
        var p = new TabPage(title) { UseVisualStyleBackColor = true }; tabs.TabPages.Add(p); host = p;
    }
    ComboBox Combo(string label, int index, params string[] items)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        c.Items.AddRange(items); c.SelectedIndex = Math.Max(0, index);
        Row(label, c); return c;
    }
    CheckBox Check(string text, bool on)
    {
        var c = new CheckBox { Text = text, Checked = on }; c.SetBounds(12, y, 570, 30); host.Controls.Add(c); y += 34; return c;
    }

    public SettingsDialog(Config c) : base("Configurações")
    {
        cfg = c;
        Controls.Add(tabs);
        Page("Gravação");
        int li = Array.IndexOf(Config.Lengths, c.Length);
        length = Combo("&Tempo de gravação:", li < 0 ? 7 : li, "15 segundos", "30 segundos", "1 minuto", "2 minutos", "5 minutos", "10 minutos", "Até eu apertar de novo", "Outro tempo");
        other.Value = c.Length == 0 ? 45 : c.Length; Row("Outro tempo, em &segundos:", other);
        warn = Check("&Avisar com um toque 5 segundos antes do fim", c.Warn);
        source = Combo("O que &gravar:", c.GameOnly ? 1 : 0, "Tudo o que toca no computador", "Só o jogo que estiver na frente");
        nvda = Check("Incluir a &voz do NVDA nas gravações", c.Nvda);
        name = Check("Pôr o &nome do jogo no arquivo", c.GameName);
        replay = Check("Guardar sempre os últimos &minutos, para salvar o que já passou", c.Replay);
        duration = Combo("&Quanto guardar:", Array.IndexOf(Config.Durations, c.Seconds), "15 segundos", "30 segundos", "1 minuto", "2 minutos", "5 minutos");

        Page("Som e microfone");
        format = Combo("&Formato dos arquivos:", c.Mp3 ? Array.IndexOf(Config.Bitrates, c.Bitrate) : 3,
            "MP3, arquivo menor, 128 kbps", "MP3, qualidade boa, 192 kbps", "MP3, qualidade máxima, 320 kbps", "WAV, sem perda, arquivo grande");
        level = Check("&Deixar todas as gravações no mesmo volume", c.Level);
        trim = Check("Tirar o &silêncio do começo e do fim", c.Trim);
        mic = Combo("&Microfone:", c.MicMode, "Não gravar", "Gravar junto com o jogo", "Gravar em arquivo separado");
        var names = new List<string> { "Padrão do Windows" }; ids.Add("");
        try { foreach (var m in Mics.List()) { ids.Add(m.Key); names.Add(m.Value); } } catch (Exception) { }
        if (!ids.Contains(c.MicId)) { ids.Add(c.MicId); names.Add("Microfone escolhido antes, desconectado"); }
        device = Combo("&Qual microfone:", ids.IndexOf(c.MicId), names.ToArray());
        int vi = Array.IndexOf(Volumes, c.MicVolume);
        volume = Combo("V&olume do microfone:", vi < 0 ? 3 : vi, Array.ConvertAll(Volumes, delegate(int v) { return v + "%"; }));

        Page("Atalhos");
        string[] what = { "&Gravar e parar:", "&Mostrar a janela:", "&Salvar o que já passou:", "Marcar um m&omento:" };
        for (int i = 0; i < 4; i++)
        {
            hot[i] = new HotkeyBox(c.Hot[i], Config.DefaultHot[i]) { AccessibleDescription = "Aperte o novo atalho. Backspace volta ao padrão." };
            Row(what[i], hot[i]);
        }
        host.Controls.Add(new Label { Text = "Aperte o novo atalho dentro da caixa. Backspace volta ao padrão.", Left = 12, Top = y + 4, Width = 570 });
        y += 34;

        Page("Geral");
        bool on = false;
        try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) on = k != null && k.GetValue(RunName) != null; } catch (Exception) { }
        startup = Check("&Iniciar escondido junto com o Windows", on);
        update = Check("&Procurar versão nova ao abrir", c.Update);

        tallest = Math.Max(tallest, y); host = this;
        tabs.SetBounds(6, 6, 612, tallest + 42); y = tabs.Bottom;
        foreach (var x in new[] { length, mic, source }) x.SelectedIndexChanged += delegate { Enable(); };
        replay.CheckedChanged += delegate { Enable(); };
        Enable();
        Buttons(); ClientSize = new Size(624, ClientSize.Height);
    }
    void Enable()
    {
        other.Enabled = length.SelectedIndex == 7; warn.Enabled = length.SelectedIndex != 6;
        duration.Enabled = replay.Checked;
        source.Enabled = !replay.Checked; // para guardar o que já passou é preciso ouvir tudo
        device.Enabled = mic.SelectedIndex != 0; volume.Enabled = mic.SelectedIndex == 1;
    }
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (DialogResult == DialogResult.OK)
            for (int i = 0; i < 4; i++)
                for (int j = 0; j < i; j++)
                    if (hot[i].Value == hot[j].Value)
                    {
                        MessageBox.Show(this, "O atalho " + hot[i].Text + " está em duas funções. Troque um deles.", Text);
                        tabs.SelectedIndex = 2; hot[i].Focus(); e.Cancel = true; return;
                    }
        base.OnFormClosing(e);
    }

    public Config Result()
    {
        var c = cfg.Copy();
        c.Length = length.SelectedIndex == 7 ? (int)other.Value : Config.Lengths[length.SelectedIndex];
        c.Seconds = Config.Durations[duration.SelectedIndex];
        c.Mp3 = format.SelectedIndex < 3; if (c.Mp3) c.Bitrate = Config.Bitrates[format.SelectedIndex];
        c.Warn = warn.Checked; c.GameOnly = source.SelectedIndex == 1; c.GameName = name.Checked;
        c.Replay = replay.Checked; c.Nvda = nvda.Checked; c.Level = level.Checked; c.Trim = trim.Checked; c.Update = update.Checked;
        c.MicMode = mic.SelectedIndex; c.MicId = ids[device.SelectedIndex]; c.MicVolume = Volumes[volume.SelectedIndex];
        for (int i = 0; i < 4; i++) c.Hot[i] = hot[i].Value;
        return c;
    }
    public void SaveStartup()
    {
        using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            if (startup.Checked) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\" --escondido");
            else k.DeleteValue(RunName, false);
    }
}

// ---------- Janela principal ----------
class MainForm : Form
{
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);

    // Teclas F antigas, que continuam valendo para gravar, mostrar a janela e salvar o que já passou.
    static readonly Keys[] Extra = { Keys.F10, Keys.F11, Keys.F9 };
    readonly Recorder rec;
    readonly string configPath, bestPath, marksPath;
    readonly Dictionary<string, List<int>> marks = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase); // por nome de arquivo
    readonly List<string> best = new List<string>(); // melhores momentos, na ordem
    readonly ListBox list = new ListBox();
    readonly TextBox status = new TextBox();
    readonly MenuItem recordItem = new MenuItem(), clipItem, markItem;
    readonly NotifyIcon tray = new NotifyIcon();
    readonly Player player = new Player();
    Config cfg;
    int markStart = -1, markEnd = -1; string markFile, lastVideo;
    bool preview; // tocando só para conferir o trecho
    bool startHidden, begun, updating;
    Release found; // versão nova esperando a janela ser usada

    readonly bool updated;
    public MainForm(string dir, bool hidden, bool updated = false)
    {
        startHidden = hidden; this.updated = updated;
        configPath = Path.Combine(dir, "config.txt");
        bestPath = Path.Combine(dir, "melhores.txt");
        marksPath = Path.Combine(dir, "marcas.txt");
        cfg = Config.Load(configPath);
        rec = new Recorder(Path.Combine(dir, "Clipes"), cfg);
        rec.OnError = delegate(string m) { Ui(delegate { Sounds.Error.Play(); Say(m); UpdateRecord(); }); };
        rec.OnTimeUp = delegate { Ui(delegate { Sounds.End.Play(); Say("O tempo acabou. Salvando o arquivo."); UpdateRecord(); }); };
        rec.OnReady = delegate(string m) { Ui(delegate { Say(m); }); };
        rec.OnSoon = delegate { Sounds.Soon.Play(); };
        rec.OnSaved = delegate(string p, List<int> m) { Ui(delegate { if (m.Count > 0) { marks[Path.GetFileName(p)] = m; Try(SaveMarks); } Say("Gravação salva: " + Path.GetFileNameWithoutExtension(p)); Reload(p); }); };

        Text = "Gravador de Clipes"; Font = new Font("Segoe UI", 11);
        ClientSize = new Size(700, 430); StartPosition = FormStartPosition.CenterScreen;
        Controls.Add(new Label { Text = "&Lista de clipes:", Left = 12, Top = 10, Width = 300 });
        list.SetBounds(12, 36, 676, 330); list.IntegralHeight = false;
        list.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(list);
        Controls.Add(new Label { Text = "Situação:", Left = 12, Top = 384, Width = 80, Anchor = AnchorStyles.Bottom | AnchorStyles.Left });
        status.ReadOnly = true; status.SetBounds(95, 380, 593, 30); status.AccessibleName = "Situação";
        status.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(status);
        list.KeyDown += ListKey;
        list.DoubleClick += delegate { Try(PlayPause); };

        clipItem = Item("", SaveClip); markItem = Item("", MarkMoment);
        // Menus nativos do Windows: abrem com Alt e o NVDA lê bem.
        recordItem.Click += delegate { ToggleRecord(); };
        Menu = new MainMenu(new[] {
            new MenuItem("&Gravação", new[] {
                recordItem,
                clipItem,
                markItem,
                new MenuItem("-"),
                Item("&Abrir pasta dos clipes", OpenFolder, Shortcut.CtrlO),
                Item("&Esconder janela\tEsc", Hide),
                Item("Sai&r do programa\tAlt+F4", Close) }),
            new MenuItem("&Clipe", new[] {
                Item("&Tocar ou pausar\tEnter", PlayPause),
                Item("&Voltar 5 segundos\tSeta para a esquerda", delegate { Skip(-5000); }),
                Item("&Avançar 5 segundos\tSeta para a direita", delegate { Skip(5000); }),
                Item("Próxima &marca\tN", delegate { GoMark(1); }),
                Item("Marca an&terior\tP", delegate { GoMark(-1); }),
                new MenuItem("-"),
                Item("Me&morizar o ponto onde começa o corte\tM", MarkStart),
                Item("&Ouvir trecho marcado", Preview, Shortcut.CtrlT),
                Item("&Salvar trecho como novo clipe", Cut, Shortcut.CtrlS),
                new MenuItem("-"),
                Item("Pôr ou tirar dos melhores &momentos\tB", ToggleBest),
                Item("&Juntar os melhores momentos", JoinBest, Shortcut.CtrlB),
                Item("Abrir no mini &editor\tE", EditCurrent),
                Item("Salvar como &vídeo com título\tV", MakeVideo),
                Item("Copiar o ú&ltimo vídeo criado", CopyVideo, Shortcut.CtrlShiftC),
                Item("Abrir pasta dos ví&deos", OpenVideos),
                new MenuItem("-"),
                Item("&Copiar arquivo para colar em outro programa", CopyFile, Shortcut.CtrlC),
                Item("&Renomear", Rename, Shortcut.F2),
                Item("A&pagar", Delete, Shortcut.Del) }),
            new MenuItem("C&onfigurações", new[] { Item("&Abrir configurações", Settings, Shortcut.CtrlP) }),
            new MenuItem("A&juda", new[] { Item("&Teclas do programa", Help, Shortcut.F1),
                Item("&Procurar versão nova", delegate { LookForUpdate(true); }),
                Item("&Sobre", delegate { MessageBox.Show(this, "Gravador de Clipes, versão " + Updater.Current + ".\nCódigo livre, licença MIT.\ngithub.com/martimpcctrl/GravadorDeClipes", "Sobre"); }) }) });

        tray.Icon = SystemIcons.Application; tray.Text = Text; tray.Visible = true;
        tray.Click += delegate { ShowMe(); };
        UpdateRecord();
    }
    MenuItem Item(string text, Action a, Shortcut s = Shortcut.None) { return new MenuItem(text, delegate { Try(a); }, s); }

    void Try(Action a)
    {
        try { a(); } catch (Exception e) { Sounds.Error.Play(); Say("Não deu certo: " + e.Message); }
    }
    void Ui(Action a) { try { if (IsHandleCreated) BeginInvoke(a); } catch (InvalidOperationException) { } }
    void Say(string m)
    {
        status.Text = m;
        // Pede ao NVDA para falar, só com a janela em uso, para não atrapalhar o jogo.
        if (Form.ActiveForm != null)
            status.AccessibilityObject.RaiseAutomationNotification(AutomationNotificationKind.Other, AutomationNotificationProcessing.ImportantMostRecent, m);
    }
    static string Time(int s) { return s < 60 ? s + " segundos" : s == 60 ? "1 minuto" : s % 60 == 0 ? s / 60 + " minutos" : Spoken(s); }
    public static string Spoken(double s)
    {
        if (s < 60) return s.ToString(s < 10 ? "0.#" : "0") + " segundos";
        int t = (int)Math.Round(s), h = t / 3600, m = t / 60 % 60; t %= 60;
        return (h > 0 ? h + " h " : "") + m + " min " + t + " s";
    }

    // ---------- Início e fim ----------
    protected override void SetVisibleCore(bool value)
    {
        if (startHidden) { startHidden = false; if (!IsHandleCreated) CreateHandle(); Begin(); value = false; }
        base.SetVisibleCore(value);
    }
    protected override void OnLoad(EventArgs e) { base.OnLoad(e); Begin(); }
    void Begin()
    {
        if (begun) return;
        begun = true;
        string failed = Hotkeys();
        Say(cfg.Replay ? "Pronto. Guardando os últimos minutos." : "Pronto. Não está gravando. " + Config.KeyText(cfg.Hot[0]) + " começa a gravar.");
        Try(LoadBest); Try(LoadMarks);
        if (updated) Say("Atualizado para a versão " + Updater.Current + ".");
        Reload(null);
        Try(rec.Start);
        Updater.CleanOld(); Try(Setup.RefreshVersion);
        if (cfg.Update) LookForUpdate(false);
        if (failed != "") { Sounds.Error.Play(); Say("Outro programa já usa estes atalhos, então eles não vão funcionar aqui:" + failed); }
    }
    void FreeHotkeys() { for (int i = 1; i <= 7; i++) UnregisterHotKey(Handle, i); }
    string Hotkeys()
    {
        // 1 a 4 são os atalhos escolhidos; 5 a 7, as teclas F.
        string failed = "";
        FreeHotkeys();
        clipItem.Visible = cfg.Replay;
        clipItem.Text = "&Salvar o que já passou\t" + Config.KeyText(cfg.Hot[2]);
        markItem.Text = "&Marcar este momento\t" + Config.KeyText(cfg.Hot[3]);
        for (int i = 0; i < 7; i++)
        {
            if (i % 4 == 2 && !cfg.Replay) continue; // só existe com a opção ligada
            Keys k = i < 4 ? cfg.Hot[i] : Keys.Control | Keys.Alt | Extra[i - 4];
            if (i >= 4 && Array.IndexOf(cfg.Hot, k) >= 0) continue;
            if (!HotkeyBox.Register(Handle, i + 1, k)) failed += " " + Config.KeyText(k);
        }
        return failed;
    }
    protected override void OnShown(EventArgs e) { base.OnShown(e); list.Focus(); }
    protected override void OnActivated(EventArgs e) { base.OnActivated(e); if (begun) { Reload(null); Ui(OfferUpdate); } }
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && rec.Recording &&
            MessageBox.Show(this, "Há uma gravação em andamento. Quer parar, salvar e sair?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes)
            e.Cancel = true;
        base.OnFormClosing(e);
    }
    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        FreeHotkeys();
        tray.Visible = false; tray.Dispose(); player.Close();
        rec.Stop();
        base.OnFormClosed(e);
    }
    void ShowMe() { Show(); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; Activate(); }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312)
        {
            int id = m.WParam.ToInt32(); if (id > 4) id -= 4;
            if (id == 1) ToggleRecord(); else if (id == 2) ShowMe(); else if (id == 3) SaveClip(); else if (id == 4) MarkMoment();
        }
        else if (m.Msg == Program.ShowMsg) ShowMe();
        else if (m.Msg == Program.CloseMsg && !rec.Recording && Application.OpenForms.Count == 1) Ui(Close); // pedido do instalador
        base.WndProc(ref m);
    }
    protected override bool ProcessCmdKey(ref Message m, Keys k)
    {
        if (k == Keys.Escape) { Hide(); return true; }
        // Na caixa Situação, Ctrl+C copia o texto, não o arquivo.
        if (k == (Keys.Control | Keys.C) && status.Focused) { status.Copy(); return true; }
        return base.ProcessCmdKey(ref m, k);
    }

    // ---------- Atualização ----------
    void LookForUpdate(bool asked)
    {
        if (asked) Say("Procurando versão nova.");
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                var r = Updater.Find();
                Ui(delegate
                {
                    found = r;
                    if (r != null) OfferUpdate(); else if (asked) Say("Você já tem a versão mais nova, " + Updater.Current + ".");
                });
            }
            catch (Exception e) { if (asked) Ui(delegate { Sounds.Error.Play(); Say("Não deu certo: " + e.Message); }); }
        });
    }
    // Só pergunta com esta janela em uso, para nunca interromper um jogo ou uma gravação.
    void OfferUpdate()
    {
        if (found == null || updating || rec.Recording || Form.ActiveForm != this) return;
        var r = found; found = null;
        if (MessageBox.Show(this, "Há uma versão nova, " + r.Version + ". A sua é a " + Updater.Current + ".\n\n" + (r.Notes == "" ? "" : r.Notes + "\n\n") + "Quer atualizar agora?", "Atualização", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        updating = true; Say("Baixando a versão nova.");
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                Updater.Download(r);
                Ui(delegate
                {
                    updating = false;
                    if (rec.Recording) { found = r; Say("A atualização espera a gravação terminar."); return; }
                    Try(delegate { Updater.Swap(); Close(); });
                });
            }
            catch (Exception e) { Ui(delegate { updating = false; Sounds.Error.Play(); Say("Não consegui atualizar: " + e.Message); }); }
        });
    }

    // ---------- Gravação ----------
    // Nome e processo do programa que está na frente. Processo 0: nenhum jogo.
    static string Front(out int pid)
    {
        IntPtr h = GetForegroundWindow(); pid = 0;
        if (h == IntPtr.Zero) return "";
        GetWindowThreadProcessId(h, out pid);
        string proc = "";
        try { using (var p = Process.GetProcessById(pid)) proc = p.ProcessName; } catch (Exception) { }
        if (pid == Process.GetCurrentProcess().Id || proc.ToLowerInvariant() == "explorer") { pid = 0; return ""; }
        var b = new StringBuilder(200); GetWindowText(h, b, 200);
        string t = b.ToString();
        foreach (char x in Path.GetInvalidFileNameChars()) t = t.Replace(x, ' ');
        t = t.Trim(' ', '.'); if (t.Length > 50) t = t.Substring(0, 50).Trim(' ', '.');
        return t == "" ? proc : t;
    }
    string FileTitle(string game, string normal) { return cfg.GameName && game != "" ? game : normal; }
    void MarkMoment()
    {
        int n = rec.Mark();
        if (n == 0) { Sounds.Error.Play(); Say("Só dá para marcar um momento durante a gravação."); return; }
        Sounds.Mark.Play(); Say("Momento marcado, " + n + (n == 1 ? " marca." : " marcas."));
    }
    void SaveClip()
    {
        int pid; string title = FileTitle(Front(out pid), "Clipe");
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                string path = rec.SaveClip(title); double s = Media.Seconds(path);
                Sounds.Clip.Play();
                Ui(delegate { Say("Clipe de " + Spoken(s) + " salvo."); Reload(path); });
            }
            catch (Exception e) { Sounds.Error.Play(); Ui(delegate { Say("Não consegui salvar o clipe: " + e.Message); }); }
        });
    }
    void ToggleRecord()
    {
        Try(delegate
        {
            if (rec.Recording) { rec.StopFile(); Sounds.End.Play(); Say("Gravação parada. Salvando o arquivo."); }
            else
            {
                int pid; string game = Front(out pid); bool only = cfg.GameOnly && !cfg.Replay;
                if (only && pid == 0) throw new Exception("para gravar só o jogo, use o atalho " + Config.KeyText(cfg.Hot[0]) + " de dentro dele.");
                rec.StartFile(FileTitle(game, "Gravação"), only ? pid : 0); Sounds.Start.Play(); Say(cfg.Length == 0 ? "Gravando até você apertar de novo." : "Gravando por " + Time(cfg.Length) + "."); }
        });
        UpdateRecord();
    }
    void UpdateRecord() { recordItem.Text = (rec.Recording ? "&Parar e salvar gravação" : "&Iniciar gravação") + "\t" + Config.KeyText(cfg.Hot[0]); }
    void OpenFolder() { Directory.CreateDirectory(rec.Folder); Process.Start("explorer.exe", "\"" + rec.Folder + "\""); }

    // ---------- Lista ----------
    ClipItem Current { get { return (ClipItem)list.SelectedItem; } }
    ClipItem Need() { if (Current == null) throw new Exception("não há clipe selecionado."); return Current; }

    void Reload(string select)
    {
        var items = new List<ClipItem>();
        if (Directory.Exists(rec.Folder))
            foreach (string p in Directory.GetFiles(rec.Folder))
            {
                string x = Path.GetExtension(p).ToLowerInvariant();
                if (x != ".mp3" && x != ".wav") continue;
                string t = Path.GetFileNameWithoutExtension(p);
                try { t += ", " + Spoken(Media.Seconds(p)); } catch (Exception) { t += ", não consegui ler"; }
                List<int> mk; if (marks.TryGetValue(Path.GetFileName(p), out mk)) t += mk.Count == 1 ? ", 1 marca" : ", " + mk.Count + " marcas";
                if (best.Contains(p)) t += ", nos melhores momentos";
                items.Add(new ClipItem { Path = p, Text = t, Time = File.GetLastWriteTime(p) });
            }
        items.Sort(delegate(ClipItem a, ClipItem b) { int c = b.Time.CompareTo(a.Time); return c != 0 ? c : string.Compare(a.Path, b.Path); });
        bool same = items.Count == list.Items.Count;
        for (int i = 0; same && i < items.Count; i++) { var o = (ClipItem)list.Items[i]; same = o.Path == items[i].Path && o.Text == items[i].Text; }
        if (same) return; // não mexe na lista à toa, para o NVDA não repetir
        int old = list.SelectedIndex; string keep = Current == null ? null : Current.Path;
        // Um clipe novo só ganha a seleção se nada estiver tocando.
        if (select != null && player.File == null) keep = select;
        list.BeginUpdate();
        list.Items.Clear(); list.Items.AddRange(items.ToArray());
        int at = items.FindIndex(delegate(ClipItem c) { return c.Path == keep; });
        if (at < 0) at = Math.Min(Math.Max(old, 0), items.Count - 1);
        list.SelectedIndex = at;
        list.EndUpdate();
    }
    void ListKey(object s, KeyEventArgs e)
    {
        if (e.Modifiers != Keys.None) return;
        if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) Try(PlayPause);
        else if (e.KeyCode == Keys.M) Try(MarkStart);
        else if (e.KeyCode == Keys.N) Try(delegate { GoMark(1); });
        else if (e.KeyCode == Keys.P) Try(delegate { GoMark(-1); });
        else if (e.KeyCode == Keys.B) Try(ToggleBest);
        else if (e.KeyCode == Keys.V) Try(MakeVideo);
        else if (e.KeyCode == Keys.E) Try(EditCurrent);
        else if (e.KeyCode == Keys.Left) Try(delegate { Skip(-5000); });
        else if (e.KeyCode == Keys.Right) Try(delegate { Skip(5000); });
        else return;
        e.Handled = e.SuppressKeyPress = true;
    }

    // ---------- Tocar e cortar ----------
    void OpenCurrent()
    {
        string p = Need().Path;
        player.Open(p);
        if (markFile != p) { markFile = p; markStart = markEnd = -1; }
    }
    void PlayPause()
    {
        bool other = player.File != Need().Path;
        OpenCurrent();
        if (!other && player.Playing)
        {
            player.Pause();
            if (markStart >= 0 && !preview) { EndHere(); Say("Corte de " + Spoken(markStart / 1000.0) + " até " + Spoken(markEnd / 1000.0) + ". Ctrl+S salva."); }
            return;
        }
        int pos = player.Pos;
        preview = false;
        player.Play(pos >= player.Length - 50 ? 0 : pos, -1);
    }
    void Skip(int ms) { OpenCurrent(); GoTo(player.Pos + ms); }
    void GoMark(int dir)
    {
        OpenCurrent();
        List<int> l; if (!marks.TryGetValue(Path.GetFileName(player.File), out l)) throw new Exception("este clipe não tem marcas.");
        // Ao voltar tocando, dá uma folga para não cair sempre na mesma marca.
        int p = player.Pos, i = dir > 0 ? l.FindIndex(delegate(int x) { return x > p + 50; }) : l.FindLastIndex(delegate(int x) { return x < p - (player.Playing ? 1500 : 50); });
        if (i < 0) throw new Exception(dir > 0 ? "não há marca mais para frente." : "não há marca mais para trás.");
        GoTo(l[i]); Say("Marca " + (i + 1) + " de " + l.Count + ", em " + Spoken(l[i] / 1000.0));
    }
    void LoadMarks()
    {
        if (!File.Exists(marksPath)) return;
        foreach (string x in File.ReadAllLines(marksPath))
        {
            string[] a = x.Split('|'); if (a.Length != 2 || !File.Exists(Path.Combine(rec.Folder, a[0]))) continue;
            var l = new List<int>(); foreach (string n in a[1].Split(',')) { int v; if (int.TryParse(n, out v)) l.Add(v); }
            if (l.Count > 0) marks[a[0]] = l;
        }
    }
    void SaveMarks()
    {
        var o = new List<string>(); foreach (var m in marks) o.Add(m.Key + "|" + string.Join(",", m.Value));
        File.WriteAllLines(marksPath, o.ToArray());
    }
    void GoTo(int to)
    {
        bool on = player.Playing; to = Math.Max(0, Math.Min(player.Length, to));
        if (on && to < player.Length) player.Play(to, -1); else { player.Seek(to); Say(Spoken(to / 1000.0)); }
    }
    // M memoriza o começo; o ponto onde a pessoa para de tocar vira o fim.
    void MarkStart()
    {
        OpenCurrent();
        markStart = player.Pos; markEnd = -1; preview = false;
        Say("Ponto memorizado em " + Spoken(markStart / 1000.0));
    }
    void EndHere()
    {
        int p = player.Pos;
        if (p <= markStart) { markEnd = -1; throw new Exception("você parou antes do ponto memorizado."); }
        markEnd = p;
    }
    void Range(out int a, out int b)
    {
        OpenCurrent();
        if (markStart < 0) throw new Exception("aperte M primeiro, no ponto onde o corte começa.");
        if (player.Playing && !preview) { player.Pause(); EndHere(); }
        // Sem parada, o corte vai até o final do clipe.
        a = markStart; b = markEnd < 0 ? player.Length : markEnd;
        if (b <= a) throw new Exception("o corte ficou vazio.");
    }
    void Preview() { int a, b; Range(out a, out b); markEnd = b; preview = true; player.Play(a, b); }
    void Cut()
    {
        int a, b; Range(out a, out b);
        string src = Need().Path, dst = Output.Unique(rec.Folder, Path.GetFileNameWithoutExtension(src) + " corte", Path.GetExtension(src));
        try { Media.Cut(src, dst, a / 1000.0, b / 1000.0); } catch { File.Delete(dst); throw; }
        player.Close(); markFile = null;
        Reload(dst); Sounds.Clip.Play();
        Say("Trecho de " + Spoken((b - a) / 1000.0) + " salvo como novo clipe. O original continua na lista.");
    }

    // ---------- Melhores momentos e vídeo ----------
    void LoadBest()
    {
        if (!File.Exists(bestPath)) return;
        foreach (string n in File.ReadAllLines(bestPath)) { string p = Path.Combine(rec.Folder, n); if (File.Exists(p)) best.Add(p); }
    }
    void SaveBest()
    {
        File.WriteAllLines(bestPath, best.ConvertAll<string>(Path.GetFileName));
        Reload(null);
    }
    void ToggleBest()
    {
        string p = Need().Path; bool had = best.Remove(p);
        if (!had) best.Add(p);
        SaveBest();
        Say((had ? "Tirado dos melhores momentos. " : "Colocado nos melhores momentos. ") + (best.Count == 1 ? "1 clipe" : best.Count + " clipes") + " na lista.");
    }
    void JoinBest()
    {
        best.RemoveAll(delegate(string p) { return !File.Exists(p); });
        if (best.Count == 0) throw new Exception("escolha antes os clipes, apertando B em cada um.");
        using (var d = new BestDialog(best))
        {
            var r = d.ShowDialog(this);
            best.Clear(); best.AddRange(d.Paths); SaveBest();
            if (r == DialogResult.Retry) Edit(new List<string>(best), d.Title == "" ? "Melhores momentos" : d.Title);
            if (r == DialogResult.OK) Create(new List<string>(best), d.Title == "" ? "Melhores momentos" : d.Title, d.Sub, d.Kind);
        }
    }
    void MakeVideo()
    {
        string p = Need().Path;
        using (var d = new VideoDialog(Path.GetFileNameWithoutExtension(p)))
            if (d.ShowDialog(this) == DialogResult.OK)
                Create(new List<string> { p }, d.Title == "" ? Path.GetFileNameWithoutExtension(p) : d.Title, d.Sub, d.Kind);
    }
    void EditCurrent() { string p = Need().Path; Edit(new List<string> { p }, Path.GetFileNameWithoutExtension(p)); }
    void Edit(List<string> clips, string title)
    {
        player.Close();
        using (var d = new EditorDialog(clips, title, Path.Combine(rec.Folder, "Em andamento"), cfg))
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            if (d.Job.Title == "") d.Job.Title = title;
            Create(d.Job, true);
        }
    }
    void Create(List<string> clips, string title, string sub, int kind) { Create(new EditJob { Clips = clips, Title = title, Sub = sub, Kind = kind }, false); }
    void Create(EditJob j, bool edited)
    {
        var c = cfg; int kind = j.Kind;
        Say(kind == 0 ? "Criando o áudio." : "Criando o vídeo. Eu aviso quando ficar pronto.");
        new Thread(delegate()
        {
            try
            {
                string p = Studio.Create(rec.Folder, j, edited, c); j.Clean();
                Sounds.Clip.Play();
                Ui(delegate
                {
                    if (kind > 0) lastVideo = p; else Reload(p);
                    Say(Path.GetFileNameWithoutExtension(p) + (kind > 0 ? ": vídeo pronto. Ctrl+Shift+C copia para colar em outro programa." : ": áudio pronto, na lista de clipes."));
                });
            }
            catch (Exception e) { Sounds.Error.Play(); Ui(delegate { Say("Não consegui criar: " + e.Message); }); }
        }).Start();
    }
    string VideoFolder { get { return Path.Combine(rec.Folder, "Vídeos"); } }
    void CopyVideo()
    {
        if (lastVideo == null && Directory.Exists(VideoFolder))
            foreach (string p in Directory.GetFiles(VideoFolder, "*.mp4"))
                if (lastVideo == null || File.GetLastWriteTime(p) > File.GetLastWriteTime(lastVideo)) lastVideo = p;
        if (lastVideo == null || !File.Exists(lastVideo)) { lastVideo = null; throw new Exception("ainda não há vídeo criado."); }
        Clipboard.SetFileDropList(new StringCollection { lastVideo });
        Say("Vídeo copiado: " + Path.GetFileNameWithoutExtension(lastVideo));
    }
    void OpenVideos() { Directory.CreateDirectory(VideoFolder); Process.Start("explorer.exe", "\"" + VideoFolder + "\""); }

    // ---------- Arquivos ----------
    void CopyFile()
    {
        Clipboard.SetFileDropList(new StringCollection { Need().Path });
        Say("Arquivo copiado. Use Ctrl+V na conversa ou na pasta.");
    }
    void Rename()
    {
        string p = Need().Path, old = Path.GetFileNameWithoutExtension(p);
        using (var d = new RenameDialog(old))
        {
            if (d.ShowDialog(this) != DialogResult.OK || d.Value == old) return;
            if (d.Value == "") throw new Exception("o nome ficou vazio.");
            if (d.Value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new Exception("o nome não pode ter barra, dois-pontos, asterisco, interrogação, aspas, sinal de maior ou menor.");
            string n = Path.Combine(rec.Folder, d.Value + Path.GetExtension(p));
            if (File.Exists(n) && !string.Equals(n, p, StringComparison.OrdinalIgnoreCase)) throw new Exception("já existe um clipe com esse nome.");
            player.Close(); File.Move(p, n);
            List<int> mk; if (marks.TryGetValue(Path.GetFileName(p), out mk)) { marks.Remove(Path.GetFileName(p)); marks[Path.GetFileName(n)] = mk; SaveMarks(); }
            int bi = best.IndexOf(p); if (bi >= 0) { best[bi] = n; SaveBest(); }
            Reload(n); Say("Renomeado para " + d.Value + ".");
        }
    }
    void Delete()
    {
        string p = Need().Path;
        if (MessageBox.Show(this, "Mandar para a Lixeira: " + Path.GetFileNameWithoutExtension(p) + "?", "Apagar clipe", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        player.Close();
        FileSystem.DeleteFile(p, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
        if (marks.Remove(Path.GetFileName(p))) SaveMarks();
        if (best.Remove(p)) SaveBest();
        Reload(null); Say("Clipe enviado para a Lixeira.");
    }
    void Settings()
    {
        using (var d = new SettingsDialog(cfg))
        {
            FreeHotkeys(); // livres, para poder apertar os atalhos dentro da tela
            if (d.ShowDialog(this) != DialogResult.OK) { Hotkeys(); return; }
            cfg = d.Result(); rec.Apply(cfg); UpdateRecord();
            cfg.Save(configPath); d.SaveStartup();
            string failed = Hotkeys();
            Say("Configurações salvas." + (failed == "" ? "" : " Outro programa já usa:" + failed));
        }
    }
    void Help()
    {
        MessageBox.Show(this, "Em qualquer lugar, até dentro do jogo:\n" + Config.KeyText(cfg.Hot[0]) + ": gravar pelo tempo escolhido nas configurações. De novo: parar antes e salvar.\n" + Config.KeyText(cfg.Hot[1]) + ": mostrar esta janela.\n" + Config.KeyText(cfg.Hot[3]) + ": marcar um momento durante a gravação." +
            (cfg.Replay ? "\n" + Config.KeyText(cfg.Hot[2]) + ": salvar os últimos minutos como clipe." : "") + "\n\n" +
            "Na lista de clipes:\nEnter ou Espaço: tocar ou pausar.\nSetas esquerda e direita: voltar ou avançar 5 segundos.\nN e P: próxima marca e marca anterior.\nM: memorizar onde o corte começa.\nEspaço, para parar: marca onde o corte termina.\nCtrl+T: ouvir o trecho marcado.\nCtrl+S: salvar o trecho como novo clipe.\nB: pôr ou tirar dos melhores momentos.\nCtrl+B: juntar os melhores momentos.\nE: mini editor, com abertura, narração e música.\nV: salvar como vídeo com título.\nCtrl+Shift+C: copiar o último vídeo.\nCtrl+C: copiar o arquivo.\nF2: renomear.\nDelete: apagar.\n\n" +
            "Outras:\nAlt: abrir os menus.\nCtrl+P: configurações.\nCtrl+O: abrir a pasta.\nEsc: esconder a janela.", "Teclas do programa");
    }
}

static class Program
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string s);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    public static readonly int ShowMsg = RegisterWindowMessage("GravadorDeClipes.Mostrar");

    public static readonly int CloseMsg = RegisterWindowMessage("GravadorDeClipes.Fechar");

    // Pede para a cópia aberta fechar. Ela recusa se estiver gravando.
    public static bool CloseRunning()
    {
        PostMessage((IntPtr)0xFFFF, CloseMsg, IntPtr.Zero, IntPtr.Zero);
        for (int i = 0; i < 50; i++)
        {
            try { using (Mutex.OpenExisting("GravadorDeClipes.Unico")) { } } catch (WaitHandleCannotBeOpenedException) { return true; }
            Thread.Sleep(100);
        }
        return false;
    }

    [STAThread]
    static void Main(string[] args)
    {
        string arg = args.Length > 0 ? args[0] : "";
        if (arg == "--desinstalar") { Setup.Uninstall(); return; }
        if (arg == "--atualizado") CloseRunning(); // espera a versão antiga terminar
        bool first;
        using (var mutex = new Mutex(true, "GravadorDeClipes.Unico", out first))
        {
            if (!first) { AllowSetForegroundWindow(-1); PostMessage((IntPtr)0xFFFF, ShowMsg, IntPtr.Zero, IntPtr.Zero); return; }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(Setup.DataFolder(), arg == "--escondido", arg == "--atualizado"));
        }
    }
}
