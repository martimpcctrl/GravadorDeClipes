using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Gravador de Clipes")]
[assembly: AssemblyProduct("Gravador de Clipes")]
[assembly: AssemblyVersion("1.2.0.0")]

class Release { public Version Version; public string Url, Hash, Notes; }

// Procura versões novas nas publicações do GitHub.
static class Updater
{
    const string Api = "https://api.github.com/repos/martimpcctrl/GravadorDeClipes/releases/latest";
    const string Asset = "GravadorDeClipes.exe";
    public static readonly Version Current = Trim(Assembly.GetExecutingAssembly().GetName().Version);
    static string Exe { get { return Application.ExecutablePath; } }

    static Version Trim(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }
    static WebClient Client()
    {
        var w = new WebClient { Encoding = System.Text.Encoding.UTF8 };
        w.Headers[HttpRequestHeader.UserAgent] = "GravadorDeClipes"; // exigido pelo GitHub
        return w;
    }
    // Devolve null se esta já é a versão mais nova.
    public static Release Find()
    {
        Dictionary<string, object> o;
        try { using (var w = Client()) o = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(w.DownloadString(Api)); }
        catch (WebException e)
        {
            var r = e.Response as HttpWebResponse;
            if (r != null && r.StatusCode == HttpStatusCode.NotFound) return null; // nenhuma versão publicada
            throw new Exception("não consegui falar com o GitHub. Veja a internet e tente de novo.");
        }
        Version v;
        if (!Version.TryParse(((string)o["tag_name"]).TrimStart('v'), out v) || Trim(v) <= Current) return null;
        foreach (Dictionary<string, object> a in (IEnumerable)o["assets"])
        {
            object d; string hash = a.TryGetValue("digest", out d) ? d as string : null;
            if ((string)a["name"] != Asset) continue;
            if (hash == null || !hash.StartsWith("sha256:")) throw new Exception("a versão nova veio sem código de conferência.");
            return new Release { Version = Trim(v), Url = (string)a["browser_download_url"], Hash = hash.Substring(7), Notes = (o["body"] as string ?? "").Replace("\r", "").Trim() };
        }
        return null;
    }
    // Baixa e confere, sem trocar nada ainda.
    public static void Download(Release r)
    {
        string fresh = Exe + ".nova"; bool ok = false;
        try
        {
            File.Delete(fresh);
            using (var w = Client()) w.DownloadFile(r.Url, fresh);
            string got;
            using (var f = File.OpenRead(fresh)) using (var s = SHA256.Create()) got = BitConverter.ToString(s.ComputeHash(f)).Replace("-", "");
            if (!string.Equals(got, r.Hash, StringComparison.OrdinalIgnoreCase)) throw new Exception("o arquivo baixado está incompleto ou foi alterado. Nada foi trocado.");
            ok = true;
        }
        catch (WebException) { throw new Exception("a internet falhou no meio do caminho. Nada foi trocado."); }
        catch (UnauthorizedAccessException) { throw new Exception("não tenho permissão para trocar o programa nesta pasta."); }
        finally { if (!ok) try { File.Delete(fresh); } catch (Exception) { } }
    }
    // Troca o programa. A versão nova começa quando esta fechar.
    public static void Swap()
    {
        string fresh = Exe + ".nova", old = Exe + ".antiga";
        File.Delete(old);
        File.Move(Exe, old); // o Windows deixa renomear um programa aberto
        try { File.Move(fresh, Exe); } catch { File.Move(old, Exe); throw; }
        Process.Start(new ProcessStartInfo(Exe, "--atualizado") { UseShellExecute = false });
    }
    public static void CleanOld() { try { File.Delete(Exe + ".antiga"); } catch (Exception) { } }
}

// Novidades de cada versão, do arquivo NOVIDADES.txt, que vai dentro do programa.
static class News
{
    public static string All()
    {
        using (var r = new StreamReader(typeof(News).Assembly.GetManifestResourceStream("novidades"), System.Text.Encoding.UTF8)) return r.ReadToEnd().Replace("\r", "").Trim();
    }
    // Só o que veio depois da versão "seen".
    public static string Since(string seen)
    {
        Version old; if (!Version.TryParse(seen, out old)) old = new Version(1, 0, 0);
        var o = new List<string>();
        foreach (string part in All().Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries))
        {
            Version v; if (Version.TryParse(part.Split('\n')[0].Replace("Versão ", ""), out v) && v > old) o.Add(part);
        }
        return string.Join("\n\n", o.ToArray());
    }
}

// Dados da instalação, usados pelo programa e pelo instalador.
static class Setup
{
    public const string Name = "Gravador de Clipes", ExeName = "GravadorDeClipes.exe", RunName = "GravadorDeClipes";
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\GravadorDeClipes";
    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "GravadorDeClipes");
    public static readonly string[] Links = {
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Name + ".lnk") };

    static bool Installed { get { return string.Equals(Application.StartupPath, Folder, StringComparison.OrdinalIgnoreCase); } }

    // Clipes e configurações: ao lado do programa se já estiverem lá; senão, em Documentos.
    public static string DataFolder()
    {
        string here = AppDomain.CurrentDomain.BaseDirectory;
        if (Directory.Exists(Path.Combine(here, "Clipes")) || File.Exists(Path.Combine(here, "config.txt"))) return here;
        string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GravadorDeClipes");
        Directory.CreateDirectory(d); return d;
    }
    // Depois de uma atualização, a lista de aplicativos do Windows mostra a versão certa.
    public static void RefreshVersion()
    {
        if (!Installed) return;
        using (var k = Registry.CurrentUser.OpenSubKey(Key, true)) if (k != null) k.SetValue("DisplayVersion", Updater.Current.ToString());
    }
    public static void Uninstall()
    {
        if (!Installed) { MessageBox.Show("Esta cópia não foi instalada. Para remover, basta apagar a pasta dela.", Name); return; }
        if (MessageBox.Show("Quer desinstalar o Gravador de Clipes?\nSeus clipes e configurações continuam na pasta Documentos.", Name, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        if (!Program.CloseRunning()) { MessageBox.Show("O Gravador de Clipes está aberto. Feche ele e tente de novo.", Name); return; }
        foreach (string l in Links) try { File.Delete(l); } catch (IOException) { }
        using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            string v = k.GetValue(RunName) as string;
            if (v != null && v.IndexOf(Folder, StringComparison.OrdinalIgnoreCase) >= 0) k.DeleteValue(RunName, false);
        }
        Registry.CurrentUser.DeleteSubKeyTree(Key, false);
        MessageBox.Show("O Gravador de Clipes foi desinstalado.", Name);
        // O programa não consegue se apagar enquanto está aberto: isso acontece logo depois de fechar.
        string exe = Application.ExecutablePath;
        Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & del /q \"" + exe + "\" \"" + exe + ".antiga\" & rmdir \"" + Folder + "\"")
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() });
    }
}
