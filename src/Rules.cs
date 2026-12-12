using System;
using System.Collections.Generic;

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

        // A lista fechada do que é "seguro apagar".
        public static List<JunkCategory> Junk(Env env)
        {
            string local = env.LocalApp;
            var temp = Category("temp", "Arquivos temporários", "Só o que tem mais de 24 horas.", env.Temp);
            temp.OldOnly = true;
            return new List<JunkCategory>
            {
                temp,
                Browser("chrome", "Chrome", local + @"\Google\Chrome\User Data"),
                Browser("edge", "Edge", local + @"\Microsoft\Edge\User Data"),
                Browser("brave", "Brave", local + @"\BraveSoftware\Brave-Browser\User Data"),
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
