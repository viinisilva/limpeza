using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace Limpeza
{
    public static partial class Tests
    {
        static App BoxApp(out Env env)
        {
            env = BoxEnv();
            var app = new App(env);
            app.ScanNow();
            return app;
        }

        static Dictionary<string, object> Json(object o)
        {
            var s = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            return s.Deserialize<Dictionary<string, object>>(s.Serialize(o));
        }

        // Pedido cru, para poder mandar um cabeçalho Host errado.
        static int Http(int port, string method, string path, string host, string token)
        {
            using (var client = new System.Net.Sockets.TcpClient("127.0.0.1", port))
            using (var stream = client.GetStream())
            {
                var req = method + " " + path + " HTTP/1.1\r\nHost: " + host + "\r\n" +
                    (token == null ? "" : "X-Token: " + token + "\r\n") + "Content-Length: 0\r\nConnection: close\r\n\r\n";
                var bytes = Encoding.ASCII.GetBytes(req);
                stream.Write(bytes, 0, bytes.Length);
                var line = new StreamReader(stream).ReadLine();
                return int.Parse(line.Split(' ')[1]);
            }
        }

        static void WithServer(Action<int> test)
        {
            Env env;
            var server = new Server(BoxApp(out env), "segredo");
            int port = server.Start();
            try { test(port); }
            finally { server.Stop(); }
        }

        static void t_api_sem_token_403()
        {
            WithServer(port =>
            {
                var host = "127.0.0.1:" + port;
                Eq(403, Http(port, "GET", "/api/summary", host, null), "sem token");
                Eq(403, Http(port, "GET", "/api/summary", host, "outro"), "token errado");
                Eq(200, Http(port, "GET", "/api/summary", host, "segredo"), "token certo");
            });
        }

        static void t_api_host_errado_403()
        {
            WithServer(port => Eq(403, Http(port, "GET", "/api/summary", "site-malicioso.com", "segredo"), "host"));
        }

        static void t_api_estatico_200()
        {
            WithServer(port =>
            {
                Eq(200, Http(port, "GET", "/", "127.0.0.1:" + port, null), "pagina");
                Eq(404, Http(port, "GET", "/../src/App.cs", "127.0.0.1:" + port, null), "fora da lista");
            });
        }

        static void t_api_recycle_id_desconhecido_nao_apaga()
        {
            Env env = BoxEnv();
            var doc = Put(@"perfil\Documents\a.txt", 5);
            var app = new App(env);
            app.ScanNow();
            var r = Json(app.Handle("POST", "/api/recycle", new Dictionary<string, string>(),
                new Dictionary<string, object> { { "ids", new object[] { 999999, doc } } }));
            Eq(0, r["done"], "apagados");
            True(File.Exists(doc), "apagou");
        }

        static void t_api_resumo_marca_selos()
        {
            Env env = BoxEnv();
            Put(@"perfil\Documents\a.txt", 5);
            Put(@"Windows\b.dll", 5);
            var app = new App(env);
            app.ScanNow();
            var tree = Json(app.Handle("GET", "/api/tree", new Dictionary<string, string> { { "id", "0" } }, null));
            var children = ((System.Collections.ArrayList)tree["children"]).Cast<Dictionary<string, object>>().ToList();
            Eq("naomexer", children.Single(c => (string)c["name"] == "Windows")["seal"], "Windows");
        }

        // As fatias da barra do disco não podem se sobrepor.
        static void t_api_resumo_fatias_por_tipo()
        {
            Env env = BoxEnv();
            Put(@"Windows\b.dll", 5);
            Put("pagefile.sys", 7);
            Put(@"perfil\Documents\a.txt", 11);
            Put(@"perfil\AppData\Local\CrashDumps\x.dmp", 13);
            Put(@"Program Files\p\p.exe", 17);
            Put(@"perfil\AppData\Roaming\r.db", 19);
            var app = new App(env);
            app.ScanNow();
            var summary = Json(app.Handle("GET", "/api/summary", new Dictionary<string, string>(), null));
            var parts = ((System.Collections.ArrayList)summary["parts"]).Cast<Dictionary<string, object>>()
                .ToDictionary(p => (string)p["key"], p => Convert.ToInt64(p["size"]));
            Eq(12L, parts["windows"], "windows");
            Eq(17L, parts["programas"], "programas");
            Eq(19L, parts["apps"], "dados de aplicativos");
            Eq(11L, parts["meus"], "meus arquivos");
            Eq(13L, parts["lixo"], "lixo");
            var tree = Json(app.Handle("GET", "/api/tree", new Dictionary<string, string> { { "id", "0" } }, null));
            var rows = ((System.Collections.ArrayList)tree["children"]).Cast<Dictionary<string, object>>().ToList();
            Eq("windows", rows.Single(c => (string)c["name"] == "Windows")["group"], "cor do Windows");
            // Clicar numa camada do disco abre a pasta certa no mapa.
            var nodes = ((System.Collections.ArrayList)summary["parts"]).Cast<Dictionary<string, object>>()
                .ToDictionary(p => (string)p["key"], p => p.ContainsKey("node") ? p["node"] : null);
            var opened = Json(app.Handle("GET", "/api/tree", new Dictionary<string, string> { { "id", nodes["apps"] + "" } }, null));
            var trail = ((System.Collections.ArrayList)opened["trail"]).Cast<Dictionary<string, object>>().ToList();
            Eq("AppData", trail.Last()["name"], "camada de aplicativos");
        }

        static void t_api_mapa_aguenta_arquivo_grande_em_caminho_longo()
        {
            Env env = BoxEnv();
            var dir = @"\\?\" + Box;
            for (int i = 0; i < 5; i++)
            {
                dir += "\\" + new string('p', 60);
                True(CreateDirectoryW(dir, IntPtr.Zero), "nao criou pasta longa");
            }
            using (var h = CreateFileW(dir + "\\enorme.bin", 0x40000000, 0, IntPtr.Zero, 2, 0x80, IntPtr.Zero))
            using (var s = new FileStream(h, FileAccess.Write))
                s.SetLength(101L * 1024 * 1024);
            var app = new App(env);
            app.ScanNow();
            var tree = Json(app.Handle("GET", "/api/tree", new Dictionary<string, string> { { "id", "0" } }, null));
            True(tree.ContainsKey("children"), "mapa nao abriu");
        }

        // Um programa que diz estar instalado em Downloads não pode "tomar posse" da pasta.
        static void t_programa_nao_toma_pasta_compartilhada()
        {
            var env = BoxEnv();
            env.KnownFolders = new[] { env.Profile + @"\Downloads" };
            foreach (var shared in new[] { Box, env.Profile, env.LocalApp, env.Temp, env.Windows + @"\System32",
                env.ProgramFiles, env.ProgramData, env.Profile + @"\Downloads", env.LocalApp + @"\Programs" })
                True(!Programs.OwnFolder(env, shared), "aceitou " + shared);
            True(Programs.OwnFolder(env, env.ProgramFiles + @"\Editor"), "recusou pasta propria");
            True(Programs.OwnFolder(env, env.LocalApp + @"\Programs\Editor"), "recusou pasta do usuario");
        }

        // Downloads é "você decide" por dentro, mas a pasta inteira não pode ser marcada.
        static void t_api_downloads_aparece_como_decide_e_trancada()
        {
            var env = BoxEnv();
            env.KnownFolders = new[] { env.Profile + @"\Downloads" };
            Put(@"perfil\Downloads\a.zip", 9);
            var app = new App(env);
            app.ScanNow();
            var summary = Json(app.Handle("GET", "/api/summary", new Dictionary<string, string>(), null));
            var row = ((System.Collections.ArrayList)summary["villains"]).Cast<Dictionary<string, object>>()
                .Single(v => (string)v["name"] == "Downloads");
            Eq("decide", row["seal"], "selo");
            Eq(true, row["locked"], "trancada");
        }

        // Enquanto uma limpeza demorada roda, as telas continuam respondendo.
        static void t_api_telas_abrem_durante_a_limpeza()
        {
            var env = BoxEnv();
            for (int i = 0; i < 6000; i++) File.WriteAllBytes(Directory.CreateDirectory(env.LocalApp + @"\CrashDumps\" + (i / 100)).FullName + "\\" + i, new byte[1]);
            var app = new App(env);
            app.ScanNow();
            var none = new Dictionary<string, string>();
            bool finished = false;
            var cleaning = new System.Threading.Thread(() =>
            {
                app.Handle("POST", "/api/clean", none, new Dictionary<string, object> { { "cats", new object[] { "crash" } } });
                finished = true;
            });
            cleaning.Start();
            while (!app.Busy && !finished) System.Threading.Thread.Sleep(1);
            True(!finished, "a limpeza acabou rapido demais para o teste valer");
            Json(app.Handle("GET", "/api/duplicates", none, null));
            bool openedDuring = !finished;
            var root = Json(app.Handle("GET", "/api/tree", new Dictionary<string, string> { { "id", "0" } }, null));
            bool treeDuring = !finished;
            cleaning.Join();
            True(openedDuring, "Duplicados esperou a limpeza terminar");
            True(treeDuring && root.ContainsKey("children"), "o mapa esperou a limpeza terminar");
        }

        static long Part(App app, string key)
        {
            var summary = Json(app.Handle("GET", "/api/summary", new Dictionary<string, string>(), null));
            return ((System.Collections.ArrayList)summary["parts"]).Cast<Dictionary<string, object>>()
                .Where(p => (string)p["key"] == key).Select(p => Convert.ToInt64(p["size"])).Single();
        }

        static void t_api_limpar_nao_incha_dados_de_aplicativos()
        {
            var env = BoxEnv();
            Put(@"perfil\AppData\Local\CrashDumps\x.dmp", 5000);
            Put(@"perfil\AppData\Roaming\r.db", 19);
            var app = new App(env);
            app.ScanNow();
            Eq(19L, Part(app, "apps"), "antes");
            app.Handle("POST", "/api/clean", null, new Dictionary<string, object> { { "cats", new object[] { "crash" } } });
            Eq(19L, Part(app, "apps"), "depois");
            Eq(0L, Part(app, "lixo"), "lixo depois");
        }

        static void t_duplicados_procura_sozinho_depois_da_varredura()
        {
            var env = BoxEnv();
            env.KnownFolders = new[] { env.Profile + @"\Downloads" };
            Put(@"perfil\Downloads\a.bin", 2000000);
            Put(@"perfil\Downloads\b.bin", 2000000);
            var app = new App(env);
            app.StartScan();
            Dictionary<string, object> r = null;
            for (int i = 0; i < 100; i++)
            {
                r = Json(app.Handle("GET", "/api/duplicates", null, null));
                if (true.Equals(r["searched"])) break;
                System.Threading.Thread.Sleep(50);
            }
            Eq(true, r["searched"], "procurou");
            Eq(1, r["total"], "grupos");
        }

        static void t_servidor_entrega_a_logo()
        {
            var server = new Server(new App(BoxEnv()), "t");
            int port = server.Start();
            try
            {
                using (var web = new System.Net.WebClient())
                {
                    var logo = web.DownloadData("http://127.0.0.1:" + port + "/logo.png");
                    Eq((byte)0x89, logo[0], "assinatura PNG");
                    True(web.ResponseHeaders["Content-Type"].StartsWith("image/png"), "tipo");
                    True(web.DownloadString("http://127.0.0.1:" + port + "/").Contains("rel=\"icon\""), "icone da janela");
                }
            }
            finally { server.Stop(); }
        }

        static void t_tema_fica_salvo()
        {
            var env = BoxEnv();
            Eq("claro", Json(new App(env).Handle("GET", "/api/status", null, null))["theme"], "padrao");
            new App(env).Handle("POST", "/api/theme", null, new Dictionary<string, object> { { "theme", "escuro" } });
            Eq("escuro", Json(new App(env).Handle("GET", "/api/status", null, null))["theme"], "salvo");
            new App(env).Handle("POST", "/api/theme", null, new Dictionary<string, object> { { "theme", "<x>" } });
            Eq("escuro", Json(new App(env).Handle("GET", "/api/status", null, null))["theme"], "valor invalido");
        }

        static void t_jogos_le_manifestos_steam()
        {
            var env = BoxEnv();
            Put(@"Program Files (x86)\Steam\steamapps\x", 0);
            File.WriteAllText(env.ProgramFilesX86 + @"\Steam\steamapps\appmanifest_10.acf",
                "\"AppState\"\n{\n\t\"appid\"\t\t\"10\"\n\t\"name\"\t\t\"Jogo Falso\"\n\t\"installdir\"\t\t\"JogoFalso\"\n\t\"SizeOnDisk\"\t\t\"5000000000\"\n}\n");
            var games = Programs.SteamGames(env);
            Eq(1, games.Count, "jogos");
            Eq("Jogo Falso", games[0].Name, "nome");
            Eq(5000000000L, games[0].Size, "tamanho");
            Eq("steam://uninstall/10", games[0].Uninstall, "desinstalar");
        }
    }
}
