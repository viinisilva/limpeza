using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Limpeza
{
    public static partial class Tests
    {
        // ---------- cache dos aplicativos ----------

        static void OnlyCache(string key, string[] cache, string[] keep)
        {
            var env = BoxEnv();
            var gone = cache.Select(c => Put(@"perfil\AppData\" + c, 10)).ToList();
            var stay = keep.Select(c => Put(@"perfil\AppData\" + c, 10)).ToList();
            var cat = Cat(env, key);
            Cleaner.Collect(env, cat, DateTime.UtcNow);
            Eq(gone.Count, cat.Files.Count, key + ": arquivos listados");
            Cleaner.Clean(env, cat, DateTime.UtcNow);
            foreach (var f in gone) True(!File.Exists(f), "ficou " + f);
            foreach (var f in stay) True(File.Exists(f), "apagou " + f);
        }

        static void t_apps_discord_so_cache()
        {
            OnlyCache("discord", new[] { @"Roaming\discord\Cache\Cache_Data\f_1", @"Roaming\discord\Code Cache\js\a" },
                new[] { @"Roaming\discord\Local Storage\leveldb\login.ldb", @"Roaming\discord\settings.json", @"Roaming\discord\Network\Cookies" });
        }
        static void t_apps_vscode_so_cache()
        {
            OnlyCache("vscode", new[] { @"Roaming\Code\CachedExtensionVSIXs\x.vsix", @"Roaming\Code\CachedData\a\b.code" },
                new[] { @"Roaming\Code\User\settings.json", @"Roaming\Code\Backups\nao-salvo.txt", @"Roaming\Code\User\History\h.txt" });
        }
        static void t_apps_steam_so_cache()
        {
            OnlyCache("steam", new[] { @"Local\Steam\htmlcache\Default\Cache\Cache_Data\f_1" },
                new[] { @"Local\Steam\htmlcache\Default\Network\Cookies", @"Local\Steam\local.vdf" });
        }
        static void t_apps_spotify_vem_desmarcado()
        {
            OnlyCache("spotify", new[] { @"Local\Spotify\Data\2f\musica.file" },
                new[] { @"Local\Spotify\Storage\index.dat", @"Local\Spotify\Users\u\offline2" });
            True(Cat(BoxEnv(), "spotify").Optional, "deveria vir desmarcado");
            True(!Cat(BoxEnv(), "discord").Optional, "Discord vem marcado");
        }

        static void t_apps_pasta_roaming_fora_da_lista_recusada()
        {
            var env = BoxEnv();
            Put(@"perfil\AppData\Roaming\Code\User\settings.json", 10);
            foreach (var root in new[] { @"\Code", @"\Code\User", @"\Banco\Cache", "" })
            {
                var cat = new JunkCategory { Key = "x" };
                cat.Roots.Add(env.Profile + @"\AppData\Roaming" + root);
                Cleaner.Collect(env, cat, DateTime.UtcNow);
                Eq(0, cat.Files.Count, "aceitou " + root);
            }
        }

        static string Roblox(string version, int daysAgo)
        {
            var exe = Put(@"perfil\AppData\Local\Roblox\Versions\" + version + @"\RobloxPlayerBeta.exe", 10);
            Directory.SetCreationTimeUtc(Path.GetDirectoryName(exe), DateTime.UtcNow.AddDays(-daysAgo));
            return exe;
        }

        static void t_apps_roblox_so_versao_que_ninguem_usa()
        {
            var env = BoxEnv();
            Roblox("version-inicializacao", 30);
            var velha = Roblox("version-velha", 20);
            Roblox("version-atalho", 10);
            Roblox("version-nova", 1);
            Put(@"perfil\AppData\Local\Roblox\Versions\version-studio\RobloxStudioBeta.exe", 10);
            env.RobloxInUse = () => @"C:\x\VERSION-atalho\RobloxPlayerBeta.exe C:\x\version-inicializacao\RobloxPlayerBeta.exe";
            var cat = Cat(env, "roblox");
            Cleaner.Collect(env, cat, DateTime.UtcNow);
            Eq(velha, string.Join("|", cat.Files.Select(f => f.Path)), "listados");

            env.RobloxInUse = () => ""; // não descobriu qual está em uso: não oferece nenhuma
            Eq(0, Cat(env, "roblox").Roots.Count, "sem saber o que esta em uso");
        }

        static void t_api_opcional_nao_entra_no_total()
        {
            var env = BoxEnv();
            Put(@"perfil\AppData\Local\Spotify\Data\a.file", 700);
            Put(@"perfil\AppData\Roaming\discord\Cache\b", 50);
            var app = new App(env);
            app.ScanNow();
            var s = Json(app.Handle("GET", "/api/summary", new Dictionary<string, string>(), null));
            Eq(50L, Convert.ToInt64(s["safeTotal"]), "total seguro");
            Eq(50L, Part(app, "lixo"), "fatia do lixo");
            Eq(700L, Part(app, "apps"), "fatia dos aplicativos");
        }
    }
}
