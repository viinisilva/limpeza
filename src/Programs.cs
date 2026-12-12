using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Limpeza
{
    public class Game
    {
        public string Name, Where, Uninstall, Kind;
        public long Size;
    }

    public static class Programs
    {
        public const string WindowsApps = "ms-settings:appsfeatures";

        // A pasta é só do programa? Se for uma pasta de todo mundo (ou que contém uma), não.
        public static bool OwnFolder(Env env, string path)
        {
            if (!Rules.Plain(path) || path.TrimEnd('\\').Length <= 3 || Rules.Inside(path, env.Windows)) return false;
            string profile = env.Profile.TrimEnd('\\');
            var shared = new List<string>
            {
                env.SystemRoot, env.Windows, env.ProgramFiles, env.ProgramFilesX86, env.ProgramData, profile,
                profile + @"\AppData", env.LocalApp, profile + @"\AppData\Roaming", env.LocalApp + @"\Programs", env.Temp
            };
            shared.AddRange(env.KnownFolders);
            return !shared.Any(s => Rules.Same(s, path) || Rules.Inside(s, path));
        }

        static string Value(string text, string key)
        {
            var m = Regex.Match(text, "\"" + key + "\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : null;
        }

        public static List<Game> SteamGames(Env env)
        {
            var games = new List<Game>();
            var libraries = new List<string> { env.ProgramFilesX86 + @"\Steam" };
            try
            {
                string vdf = libraries[0] + @"\steamapps\libraryfolders.vdf";
                if (File.Exists(vdf))
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]*)\""))
                        libraries.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
            }
            catch (IOException) { }

            foreach (var lib in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string apps = lib + @"\steamapps";
                if (!Directory.Exists(apps)) continue;
                foreach (var file in Directory.GetFiles(apps, "appmanifest_*.acf"))
                {
                    try
                    {
                        string text = File.ReadAllText(file);
                        string id = Value(text, "appid"), name = Value(text, "name"), dir = Value(text, "installdir");
                        long size;
                        long.TryParse(Value(text, "SizeOnDisk"), out size);
                        if (id == null || !id.All(char.IsDigit) || name == null || id == "228980") continue;
                        games.Add(new Game
                        {
                            Name = name, Size = size, Kind = "Steam",
                            Where = string.IsNullOrEmpty(dir) ? null : apps + @"\common\" + dir,
                            Uninstall = "steam://uninstall/" + id
                        });
                    }
                    catch (IOException) { }
                }
            }
            return games;
        }

        // Programas registrados no Windows. O tamanho informado por eles é só uma estimativa.
        public static List<Game> Installed()
        {
            var list = new List<Game>();
            const string key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
            var places = new[]
            {
                Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry64),
                Tuple.Create(RegistryHive.LocalMachine, RegistryView.Registry32),
                Tuple.Create(RegistryHive.CurrentUser, RegistryView.Default)
            };
            foreach (var place in places)
            {
                try
                {
                    using (var hive = RegistryKey.OpenBaseKey(place.Item1, place.Item2))
                    using (var root = hive.OpenSubKey(key))
                    {
                        if (root == null) continue;
                        foreach (var sub in root.GetSubKeyNames())
                            using (var k = root.OpenSubKey(sub))
                            {
                                if (k == null) continue;
                                var name = k.GetValue("DisplayName") as string;
                                if (string.IsNullOrEmpty(name) || object.Equals(k.GetValue("SystemComponent"), 1) ||
                                    k.GetValue("ParentKeyName") != null) continue;
                                var kb = k.GetValue("EstimatedSize");
                                var where = (k.GetValue("InstallLocation") as string ?? "").Trim('"', ' ').TrimEnd('\\');
                                list.Add(new Game
                                {
                                    Name = name, Kind = "Programa", Uninstall = WindowsApps,
                                    Where = where.Length > 3 ? where : null,
                                    Size = kb is int ? (long)(int)kb * 1024 : 0
                                });
                            }
                    }
                }
                catch (System.Security.SecurityException) { }
                catch (IOException) { }
            }
            return list;
        }
    }
}
