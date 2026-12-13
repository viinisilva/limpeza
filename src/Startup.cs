using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Limpeza
{
    public class StartupItem
    {
        public string Id, Name, Title, Exe; // Exe: caminho do programa, quando dá para saber
        public bool On, Mine;               // Mine: é deste usuário, então dá para mudar sem administrador
        public long Memory;                 // quanto usa agora
    }

    // Programas que abrem com o Windows. Liga e desliga do mesmo jeito que o Gerenciador de Tarefas:
    // a entrada do programa fica onde está e só a marca de "permitido" muda.
    public static class Startup
    {
        const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Run32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
        const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

        public static List<StartupItem> List(Env env)
        {
            var list = new List<StartupItem>();
            AddRun(list, env.User, Run, "Run", true);
            AddRun(list, env.Machine, Run, "Run", false);
            AddRun(list, env.Machine, Run32, "Run32", false);
            if (env.StartupFolder != null && Directory.Exists(env.StartupFolder))
                foreach (var file in Directory.GetFiles(env.StartupFolder, "*.lnk"))
                {
                    string name = Path.GetFileName(file);
                    list.Add(new StartupItem
                    {
                        Id = "StartupFolder:" + name, Name = name, Title = Path.GetFileNameWithoutExtension(file),
                        On = Allowed(env.User, "StartupFolder", name), Mine = true
                    });
                }
            Describe(list);
            return list;
        }

        static void AddRun(List<StartupItem> list, RegistryKey root, string path, string kind, bool mine)
        {
            using (var k = root.OpenSubKey(path))
            {
                if (k == null) return;
                foreach (var name in k.GetValueNames().Where(n => n != ""))
                    list.Add(new StartupItem
                    {
                        Id = (mine ? "" : "PC-") + kind + ":" + name, Name = name, Title = name,
                        Exe = ExeOf(Convert.ToString(k.GetValue(name))), On = Allowed(root, kind, name), Mine = mine
                    });
            }
        }

        // O primeiro byte é par quando está permitido. Sem marca, o Windows permite.
        static bool Allowed(RegistryKey root, string kind, string name)
        {
            using (var k = root.OpenSubKey(Approved + kind))
            {
                var mark = k == null ? null : k.GetValue(name) as byte[];
                return mark == null || mark.Length == 0 || mark[0] % 2 == 0;
            }
        }

        public static bool Set(Env env, string id, bool on)
        {
            var item = List(env).FirstOrDefault(i => i.Id == id && i.Mine);
            if (item == null) return false;
            var mark = new byte[12];
            mark[0] = (byte)(on ? 2 : 3);
            if (!on) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(mark, 4); // quando foi desligado
            using (var k = env.User.CreateSubKey(Approved + id.Substring(0, id.IndexOf(':')))) k.SetValue(item.Name, mark, RegistryValueKind.Binary);
            return true;
        }

        static string ExeOf(string command)
        {
            command = Environment.ExpandEnvironmentVariables(command ?? "").Trim();
            var m = Regex.Match(command, "^\"([^\"]+)\"|^(.+?\\.exe)", RegexOptions.IgnoreCase);
            string exe = m.Success ? (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) : command;
            // Discord e outros abrem por um atualizador que chama o programa de verdade.
            var start = Regex.Match(command, "--processStart[ =]\"?([^\"\\s]+\\.exe)", RegexOptions.IgnoreCase);
            if (!start.Success) return exe;
            try { return Path.Combine(Path.GetDirectoryName(exe), start.Groups[1].Value); }
            catch (ArgumentException) { return exe; }
        }

        // Nome de gente e memória em uso agora.
        static void Describe(List<StartupItem> list)
        {
            var memory = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
                using (p)
                    try
                    {
                        long sum;
                        memory.TryGetValue(p.ProcessName, out sum);
                        memory[p.ProcessName] = sum + p.PrivateMemorySize64;
                    }
                    catch (Exception) { } // fechou no meio do caminho
            foreach (var i in list)
            {
                try
                {
                    string name = i.Exe == null ? i.Title : Path.GetFileNameWithoutExtension(i.Exe);
                    long used;
                    if (memory.TryGetValue(name, out used)) i.Memory = used;
                    if (i.Exe == null || !File.Exists(i.Exe)) continue;
                    var info = FileVersionInfo.GetVersionInfo(i.Exe);
                    string title = string.IsNullOrWhiteSpace(info.FileDescription) ? info.ProductName : info.FileDescription;
                    if (!string.IsNullOrWhiteSpace(title) && title.Length <= 60) i.Title = title.Trim();
                }
                catch (ArgumentException) { }
                catch (IOException) { }
            }
        }
    }
}
