using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyTitle("Instalador do Gravador de Clipes")]
[assembly: AssemblyProduct("Gravador de Clipes")]

// Instala só para o usuário atual, sem pedir senha de administrador.
class InstallForm : Form
{
    const string Name_ = "Gravador de Clipes", RunName = "GravadorDeClipes";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\GravadorDeClipes";
    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "GravadorDeClipes");
    static readonly string Exe = Path.Combine(Folder, "GravadorDeClipes.exe");
    readonly CheckBox desktop = new CheckBox { Text = "Criar atalho na área de &trabalho", Checked = true };
    readonly CheckBox startup = new CheckBox { Text = "Iniciar &escondido junto com o Windows" };
    readonly CheckBox open = new CheckBox { Text = "&Abrir o programa ao terminar", Checked = true };
    readonly Button go = new Button { Text = "&Instalar" }, cancel = new Button { Text = "Cancelar" };

    InstallForm()
    {
        Text = "Instalar o Gravador de Clipes"; Font = new Font("Segoe UI", 11);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(560, 250);
        string about = "Grava clipes de áudio dos seus jogos, tudo pelo teclado. Se já estiver instalado, só atualiza. Seus clipes não são apagados.";
        Controls.Add(new Label { Text = about, Left = 12, Top = 12, Width = 536, Height = 50 });
        AccessibleDescription = about;
        int y = 72;
        foreach (var c in new[] { desktop, startup, open }) { c.SetBounds(12, y, 536, 30); Controls.Add(c); y += 34; }
        go.SetBounds(290, 196, 124, 38); cancel.SetBounds(424, 196, 124, 38);
        Controls.Add(go); Controls.Add(cancel); AcceptButton = go; CancelButton = cancel;
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) startup.Checked = k != null && k.GetValue(RunName) != null;
        go.Click += delegate
        {
            go.Enabled = false;
            try
            {
                Install(desktop.Checked, startup.Checked);
                MessageBox.Show(this, "Instalação concluída." + (open.Checked ? " O programa vai abrir agora." : " Procure por Gravador de Clipes no menu Iniciar."), Text);
                if (open.Checked) Process.Start(Exe);
                Close();
            }
            catch (Exception e) { MessageBox.Show(this, "Não consegui instalar: " + e.Message, Text); go.Enabled = true; go.Focus(); }
        };
        cancel.Click += delegate { Close(); };
        Shown += delegate { go.Focus(); };
    }

    static bool Running()
    {
        try { using (Mutex.OpenExisting("GravadorDeClipes.Unico")) return true; } catch (WaitHandleCannotBeOpenedException) { return false; }
    }
    static void Install(bool desktop, bool startup)
    {
        if (Running())
        {
            PostMessage((IntPtr)0xFFFF, RegisterWindowMessage("GravadorDeClipes.Fechar"), IntPtr.Zero, IntPtr.Zero);
            for (int i = 0; i < 50 && Running(); i++) Thread.Sleep(100);
            if (Running()) throw new Exception("o Gravador de Clipes está aberto. Feche ele com Alt+F4 e tente de novo.");
        }
        Directory.CreateDirectory(Folder);
        string fresh = Exe + ".nova";
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("programa")) using (var f = File.Create(fresh)) s.CopyTo(f);
        for (int i = 0; ; i++)
        {
            // O processo antigo pode levar um instante para soltar o arquivo.
            try { File.Delete(Exe); File.Move(fresh, Exe); break; }
            catch (Exception e) { if (i == 20 || !(e is IOException || e is UnauthorizedAccessException)) throw; Thread.Sleep(200); }
        }
        string menu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name_ + ".lnk");
        string desk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Name_ + ".lnk");
        Link(menu); if (desktop) Link(desk); else File.Delete(desk);
        var v = FileVersionInfo.GetVersionInfo(Exe);
        using (var k = Registry.CurrentUser.CreateSubKey(Key))
        {
            k.SetValue("DisplayName", Name_); k.SetValue("DisplayVersion", v.FileMajorPart + "." + v.FileMinorPart + "." + v.FileBuildPart);
            k.SetValue("Publisher", "martimpcctrl"); k.SetValue("DisplayIcon", Exe); k.SetValue("InstallLocation", Folder);
            k.SetValue("UninstallString", "\"" + Exe + "\" --desinstalar"); k.SetValue("URLInfoAbout", "https://github.com/martimpcctrl/GravadorDeClipes");
            k.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024)); k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1);
        }
        using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            if (startup) k.SetValue(RunName, "\"" + Exe + "\" --escondido"); else k.DeleteValue(RunName, false);
    }
    static void Link(string path)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic l = shell.CreateShortcut(path);
        l.TargetPath = Exe; l.WorkingDirectory = Folder; l.Description = "Grava clipes de áudio dos seus jogos"; l.Save();
    }
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int RegisterWindowMessage(string s);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new InstallForm());
    }
}
