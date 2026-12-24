using System;
using System.IO;
using System.Windows.Forms;

class Config
{
    public static readonly int[] Durations = { 15, 30, 60, 120, 300 };
    public static readonly int[] Bitrates = { 128, 192, 320 };
    public static readonly int[] Lengths = { 15, 30, 60, 120, 300, 600, 0 };
    public const int MinLength = 5, MaxLength = 18000;
    const Keys CA = Keys.Control | Keys.Alt;
    // Gravar, mostrar janela, salvar o que já passou, marcar momento, pausar, falar o tempo
    public static readonly Keys[] DefaultHot = { CA | Keys.G, CA | Keys.V, CA | Keys.S, CA | Keys.P, CA | Keys.I, CA | Keys.H };

    public int Length = 30;      // segundos gravados a cada atalho; 0 = até apertar de novo
    public int Seconds = 30, Bitrate = 192, MicVolume = 100;
    public bool Nvda = true, Mp3 = true;
    public bool Replay = false;  // guardar sempre os últimos minutos; desligado, só grava quando o usuário manda
    public bool GameOnly = false, GameName = true, Warn = true, Level = true, Trim = false, Update = true;
    public int MicMode = 0;      // 0 desligado, 1 misturado, 2 arquivo separado
    public string MicId = "";    // vazio = padrão do Windows
    public int Before = 15, After = 5; // segundos em volta da marca, no clipe automático
    public bool Remember = false;      // repetir abertura e música no mini editor
    public string Intro = "", Music = "";
    public string Seen = "";           // última versão com as novidades já mostradas
    public Keys[] Hot = (Keys[])DefaultHot.Clone();

    public Config Copy() { var c = (Config)MemberwiseClone(); c.Hot = (Keys[])Hot.Clone(); return c; }

    public static string KeyText(Keys k)
    {
        Keys c = k & Keys.KeyCode; string n = c.ToString();
        if (n.Length == 2 && n[0] == 'D' && char.IsDigit(n[1])) n = n.Substring(1);
        return ((k & Keys.Control) != 0 ? "Ctrl+" : "") + ((k & Keys.Alt) != 0 ? "Alt+" : "") + ((k & Keys.Shift) != 0 ? "Shift+" : "") + n;
    }
    public static bool GoodHot(Keys k)
    {
        // Dois modificadores, ou um com tecla F, para não roubar atalhos comuns como Ctrl+C.
        int m = ((k & Keys.Control) != 0 ? 1 : 0) + ((k & Keys.Alt) != 0 ? 1 : 0) + ((k & Keys.Shift) != 0 ? 1 : 0);
        Keys c = k & Keys.KeyCode;
        return c != Keys.None && (m >= 2 || m == 1 && c >= Keys.F1 && c <= Keys.F24 && c != Keys.F4);
    }

    public static Config Load(string path)
    {
        var c = new Config();
        string[] lines;
        try { lines = File.ReadAllLines(path); } catch (IOException) { return c; }
        for (int i = 0; i < lines.Length; i++)
        {
            string l = lines[i]; int eq = l.IndexOf('=');
            // A primeira versão guardava só duas linhas: segundos e voz do NVDA.
            string k = eq > 0 ? l.Substring(0, eq) : i == 0 ? "segundos" : i == 1 ? "nvda" : "", v = l.Substring(eq + 1);
            int n; bool num = int.TryParse(v, out n);
            if (k == "dispositivo") c.MicId = v;
            else if (k == "abertura") c.Intro = v;
            else if (k == "musica") c.Music = v;
            else if (k == "versao") c.Seen = v;
            else if (!num) continue;
            else if (k == "lembrar") c.Remember = n != 0;
            else if (k == "antes_marca" && n >= 1 && n <= 300) c.Before = n;
            else if (k == "depois_marca" && n >= 0 && n <= 300) c.After = n;
            else if (k == "segundos" && Array.IndexOf(Durations, n) >= 0) c.Seconds = n;
            else if (k == "tempo" && (n == 0 || n >= MinLength && n <= MaxLength)) c.Length = n;
            else if (k == "nvda") c.Nvda = n != 0;
            else if (k == "mp3") c.Mp3 = n != 0;
            else if (k == "sempre") c.Replay = n != 0;
            else if (k == "so_jogo") c.GameOnly = n != 0;
            else if (k == "nome_jogo") c.GameName = n != 0;
            else if (k == "aviso") c.Warn = n != 0;
            else if (k == "mesmo_volume") c.Level = n != 0;
            else if (k == "atualizar") c.Update = n != 0;
            else if (k == "tirar_silencio") c.Trim = n != 0;
            else if (k == "kbps" && Array.IndexOf(Bitrates, n) >= 0) c.Bitrate = n;
            else if (k == "microfone" && n >= 0 && n <= 2) c.MicMode = n;
            else if (k == "volume" && n >= 10 && n <= 400) c.MicVolume = n;
            else if (k.StartsWith("atalho") && k.Length == 7 && k[6] >= '1' && k[6] <= '6' && GoodHot((Keys)n)) c.Hot[k[6] - '1'] = (Keys)n;
        }
        return c;
    }
    static string B(string k, bool v) { return k + "=" + (v ? 1 : 0); }
    public void Save(string path)
    {
        File.WriteAllLines(path, new[] { "tempo=" + Length, "segundos=" + Seconds, B("nvda", Nvda), B("sempre", Replay), B("mp3", Mp3),
            "kbps=" + Bitrate, "microfone=" + MicMode, "volume=" + MicVolume, "dispositivo=" + MicId,
            B("so_jogo", GameOnly), B("nome_jogo", GameName), B("aviso", Warn), B("mesmo_volume", Level), B("tirar_silencio", Trim), B("atualizar", Update),
            "atalho1=" + (int)Hot[0], "atalho2=" + (int)Hot[1], "atalho3=" + (int)Hot[2], "atalho4=" + (int)Hot[3], "atalho5=" + (int)Hot[4], "atalho6=" + (int)Hot[5],
            "antes_marca=" + Before, "depois_marca=" + After, B("lembrar", Remember), "abertura=" + Intro, "musica=" + Music, "versao=" + Seen });
    }
}
