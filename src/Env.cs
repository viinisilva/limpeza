using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Microsoft.Win32;

namespace Limpeza
{
    // Pastas do sistema. Os testes trocam tudo por pastas falsas.
    public class Env
    {
        public string SystemRoot, Profile, LocalApp, Temp, Windows, ProgramFiles, ProgramFilesX86, ProgramData, AppDir;
        public string[] KnownFolders = new string[0];
        public Func<string> RobloxInUse = () => ""; // caminhos do Roblox que alguém usa, num texto só

        // Otimização. Os testes usam um pedaço falso do registro e nenhuma permissão de verdade.
        public RegistryKey User, Machine;
        public int Build;
        public bool Laptop;
        public string StartupFolder;
        public Func<string[]> PowerPlans = () => new string[0];
        public Func<string> PowerPlan = () => null;
        public Func<string, bool> SetPowerPlan = plan => false;
        public Func<string, bool> Elevate = order => false;   // executa a ordem com permissão de administrador
        public Action<List<string>> Refresh = keys => { };    // faz o Windows notar a mudança na hora
        public Func<PcInfo> ReadPc = () => new PcInfo();
        public Func<bool, Action<FpsResult>, FpsResult> MeasureFps = (admin, report) => new FpsResult();

        static string Folder(Environment.SpecialFolder f) { return Environment.GetFolderPath(f).TrimEnd('\\'); }

        // Registro, inicialização do Windows, atalhos e programas abertos.
        static string Roblox()
        {
            var found = new StringBuilder();
            foreach (var key in new[] { "roblox", "roblox-player" })
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + key + @"\shell\open\command"))
                    if (k != null) found.Append(k.GetValue("")).Append('\n');
            using (var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                if (run != null)
                    foreach (var name in run.GetValueNames()) found.Append(run.GetValue(name)).Append('\n');
            foreach (var p in Process.GetProcesses())
                using (p)
                    if (p.ProcessName.StartsWith("Roblox", StringComparison.OrdinalIgnoreCase))
                        found.Append(p.MainModule.FileName).Append('\n');
            foreach (var place in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.DesktopDirectory })
            {
                string dir = Folder(place);
                foreach (var d in new[] { dir, dir + @"\Roblox" }.Where(Directory.Exists))
                    foreach (var link in Directory.GetFiles(d, "*Roblox*.lnk"))
                    {
                        // O atalho guarda o caminho como texto, em um destes dois formatos.
                        var bytes = File.ReadAllBytes(link);
                        found.Append(Encoding.Default.GetString(bytes)).Append(Encoding.Unicode.GetString(bytes))
                            .Append(Encoding.Unicode.GetString(bytes, 1, bytes.Length - 1)).Append('\n');
                    }
            }
            return found.ToString();
        }

        public static Env Real()
        {
            var e = new Env();
            e.Windows = Folder(Environment.SpecialFolder.Windows);
            e.SystemRoot = Path.GetPathRoot(e.Windows);
            e.Profile = Folder(Environment.SpecialFolder.UserProfile);
            e.LocalApp = Folder(Environment.SpecialFolder.LocalApplicationData);
            // O Windows às vezes devolve o Temp no formato curto (NOME~1).
            e.Temp = Win.FullName(Path.GetTempPath().TrimEnd('\\'));
            e.ProgramFiles = Environment.GetEnvironmentVariable("ProgramW6432") ?? Folder(Environment.SpecialFolder.ProgramFiles);
            e.ProgramFilesX86 = Folder(Environment.SpecialFolder.ProgramFilesX86);
            e.ProgramData = Folder(Environment.SpecialFolder.CommonApplicationData);
            e.AppDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            e.KnownFolders = new[]
            {
                Folder(Environment.SpecialFolder.DesktopDirectory), Folder(Environment.SpecialFolder.MyDocuments),
                Folder(Environment.SpecialFolder.MyPictures), Folder(Environment.SpecialFolder.MyVideos),
                Folder(Environment.SpecialFolder.MyMusic), e.Profile + @"\Downloads"
            };
            e.RobloxInUse = Roblox;
            e.User = Registry.CurrentUser;
            e.Machine = Registry.LocalMachine;
            using (var k = e.Machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                if (k != null) int.TryParse(Convert.ToString(k.GetValue("CurrentBuildNumber")), out e.Build);
            e.StartupFolder = Folder(Environment.SpecialFolder.Startup);
            Tuning.Connect(e);
            return e;
        }
    }
}
