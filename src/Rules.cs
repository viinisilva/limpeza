using System;
using System.Collections.Generic;
using System.Linq;

namespace Limpeza
{
    public static class Rules
    {
        public const string Safe = "seguro", Yours = "decide", Uninstall = "desinstalar", Keep = "naomexer";

        static JunkCategory Category(string key, string title, string note, params string[] roots)
        {
            var c = new JunkCategory { Key = key, Title = title, Note = note };
            c.Roots.AddRange(roots);
            return c;
        }

        static JunkCategory Browser(string key, string name, string userData)
        {
            var c = Category(key, "Cache do " + name,
                "Só o cache. Senhas, cookies e histórico ficam. Feche o " + name + " para limpar mais.");
            var entries = new List<Entry>();
            if (!Win.TryList(userData, entries)) return c;
            foreach (var e in entries)
            {
                if (!e.IsDir || e.IsLink) continue;
                if (e.Name != "Default" && !e.Name.StartsWith("Profile ")) continue;
                foreach (var folder in new[] { "Cache", "Code Cache", "GPUCache" })
                    c.Roots.Add(userData + "\\" + e.Name + "\\" + folder);
            }
            return c;
        }

        // Dentro de Roaming ficam logins e configurações; só estas pastas são cache.
        static readonly Dictionary<string, string[]> RoamingCache = new Dictionary<string, string[]>
        {
            { "discord", new[] { "Cache", "Code Cache", "GPUCache" } },
            { "Code", new[] { "Cache", "Code Cache", "GPUCache", "CachedData", "CachedExtensionVSIXs" } }
        };

        static string[] Roaming(Env env, string app)
        {
            return RoamingCache[app].Select(f => env.Profile.TrimEnd('\\') + @"\AppData\Roaming\" + app + "\\" + f).ToArray();
        }

        public static bool IsRoamingCache(Env env, string root)
        {
            return RoamingCache.Keys.Any(app => Roaming(env, app).Any(f => Same(f, root)));
        }

        // Versões antigas que sobraram das atualizações. Sem certeza de qual está em uso, não oferece nenhuma.
        static JunkCategory Roblox(Env env)
        {
            var c = Category("roblox", "Versões antigas do Roblox", "A versão que você usa fica.");
            string home = env.LocalApp + @"\Roblox\Versions";
            string used;
            try { used = env.RobloxInUse() ?? ""; }
            catch (Exception) { return c; }
            var entries = new List<Entry>();
            if (!Win.TryList(home, entries)) return c;
            Entry exe;
            var versions = entries.Where(e => e.IsDir && !e.IsLink && e.Name.StartsWith("version-", StringComparison.OrdinalIgnoreCase) &&
                Win.TryStat(home + "\\" + e.Name + @"\RobloxPlayerBeta.exe", out exe)).OrderByDescending(e => e.Created).ToList();
            Func<Entry, bool> inUse = e => used.IndexOf(e.Name, StringComparison.OrdinalIgnoreCase) >= 0;
            if (!versions.Any(inUse)) return c;
            foreach (var e in versions.Skip(1)) if (!inUse(e)) c.Roots.Add(home + "\\" + e.Name);
            return c;
        }

        // A lista fechada do que é "seguro apagar".
        public static List<JunkCategory> Junk(Env env)
        {
            string local = env.LocalApp;
            var temp = Category("temp", "Arquivos temporários", "Só o que tem mais de 24 horas.", env.Temp);
            temp.OldOnly = true;
            string steam = local + @"\Steam\htmlcache\Default\";
            var spotify = Category("spotify", "Cache do Spotify",
                "Músicas que você já ouviu. Se você baixa músicas para ouvir sem internet, talvez precise baixar de novo.", local + @"\Spotify\Data");
            spotify.Optional = true;
            return new List<JunkCategory>
            {
                temp,
                Browser("chrome", "Chrome", local + @"\Google\Chrome\User Data"),
                Browser("edge", "Edge", local + @"\Microsoft\Edge\User Data"),
                Browser("brave", "Brave", local + @"\BraveSoftware\Brave-Browser\User Data"),
                Category("discord", "Cache do Discord", "Só o cache. Sua conta e suas conversas ficam.", Roaming(env, "discord")),
                Category("steam", "Cache da Steam", "Páginas da loja. Jogos e login ficam.",
                    steam + "Cache", steam + "Code Cache", steam + "GPUCache"),
                Roblox(env),
                spotify,
                Category("vscode", "Cache do VS Code", "Instaladores de extensões já instaladas. Extensões e configurações ficam.", Roaming(env, "Code")),
                Category("npm", "Cache do npm", "O npm baixa de novo quando precisar.",
                    local + @"\npm-cache\_cacache"),
                Category("gradle", "Cache do Gradle", "Feche o Android Studio antes. A próxima compilação demora mais.",
                    env.Profile + @"\.gradle\caches"),
                Category("shaders", "Cache de vídeo (shaders)", "Os jogos recriam sozinhos; a primeira abertura pode demorar.",
                    local + @"\D3DSCache", local + @"\AMD\DxCache", local + @"\AMD\DxcCache", local + @"\AMD\VkCache",
                    local + @"\AMD\GLCache", local + @"\NVIDIA\DXCache", local + @"\NVIDIA\GLCache"),
                Category("crash", "Relatórios de travamento", "Só servem para investigar erros de programas.",
                    local + @"\CrashDumps")
            };
        }


        public static bool Same(string a, string b)
        {
            return a != null && b != null &&
                string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        // Estritamente dentro da pasta (a própria pasta não conta).
        public static bool Inside(string path, string folder)
        {
            if (string.IsNullOrEmpty(folder)) return false;
            return path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }

        // Caminho "esquisito" (.., barra invertida ao contrário) não passa por nenhuma regra.
        public static bool Plain(string path)
        {
            if (string.IsNullOrEmpty(path) || path.IndexOf('/') >= 0) return false;
            foreach (var part in path.TrimEnd('\\').Split('\\'))
                if (part == "." || part == "..") return false;
            return true;
        }

        public static string Seal(Env env, string path, bool isDir)
        {
            if (!Plain(path)) return Keep;
            path = path.TrimEnd('\\');
            if (Same(path, env.AppDir) || Inside(path, env.AppDir)) return Keep;
            if (!Inside(path, env.Profile)) return Keep;

            var parts = path.Substring(env.Profile.TrimEnd('\\').Length + 1).Split('\\');
            string first = parts[0];

            if (first.Equals("AppData", StringComparison.OrdinalIgnoreCase))
            {
                string store = env.LocalApp + @"\pnpm\store";
                return Same(path, store) ? Yours : Keep;
            }
            if (first.Equals(".cache", StringComparison.OrdinalIgnoreCase)) return Yours;
            if (first.StartsWith(".")) return Keep;
            if (parts.Length == 1)
            {
                if (isDir) return Keep; // Downloads, Documentos etc. inteiros
                if (first.StartsWith("ntuser", StringComparison.OrdinalIgnoreCase)) return Keep;
            }
            foreach (var known in env.KnownFolders)
                if (Same(path, known)) return Keep;
            return Yours;
        }
    }
}
