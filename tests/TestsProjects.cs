using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Limpeza
{
    public static partial class Tests
    {
        // Projeto falso com dependências instaladas; tudo com a mesma idade.
        static string FakeProject(string relative, int daysAgo, string lockFile = "package-lock.json")
        {
            string dir = Path.Combine(Box, relative);
            Put(relative + @"\package.json", 5);
            Put(relative + @"\src\codigo.js", 7);
            if (lockFile != null) Put(relative + "\\" + lockFile, 5);
            Put(relative + @"\node_modules\lib\index.js", 3000);
            Put(relative + @"\node_modules\lib\node_modules\outra\x.js", 100);
            Put(relative + @"\.next\cache\y.bin", 500);
            Age(dir, daysAgo);
            return dir;
        }

        static void Age(string dir, int daysAgo)
        {
            var when = DateTime.UtcNow.AddDays(-daysAgo);
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) { File.SetCreationTimeUtc(f, when); File.SetLastWriteTimeUtc(f, when); }
            foreach (var d in Directory.GetDirectories(dir, "*", SearchOption.AllDirectories)) { Directory.SetCreationTimeUtc(d, when); Directory.SetLastWriteTimeUtc(d, when); }
        }

        static List<Project> Stopped(Env env)
        {
            return Projects.Find(env, Scanner.Scan(Box, long.MaxValue, null), 0, DateTime.UtcNow);
        }

        static void t_projetos_acha_so_os_parados()
        {
            var env = BoxEnv();
            var velho = FakeProject(@"perfil\codigo\velho", 90);
            FakeProject(@"perfil\codigo\novo", 10);
            var mexido = FakeProject(@"perfil\codigo\mexido", 90);
            File.SetLastWriteTimeUtc(mexido + @"\src\codigo.js", DateTime.UtcNow.AddDays(-2));
            var fora = FakeProject(@"dev\app", 200, "pnpm-lock.yaml");
            var found = Stopped(env);
            Eq(fora + "|" + velho, string.Join("|", found.Select(p => p.Path).OrderBy(p => p)), "projetos");
            var p1 = found.Single(p => p.Path == velho);
            Eq(3600L, p1.Size, "tamanho");
            Eq(2, p1.Folders.Count, "pastas (a node_modules de dentro nao conta)");
            Eq("npm install", p1.Restore, "como voltar");
            Eq(null, found.Single(p => p.Path == fora).Restore, "com pnpm nao precisa reinstalar");
        }

        // pnpm e bun ligam os arquivos a um depósito comum: apagar a node_modules não devolve o espaço.
        static void t_projetos_nao_promete_espaco_compartilhado()
        {
            var env = BoxEnv();
            var comPnpm = FakeProject(@"perfil\codigo\com-pnpm", 90, "pnpm-lock.yaml");
            FakeProject(@"perfil\codigo\com-bun", 90, "bun.lock");
            var disfarcado = FakeProject(@"perfil\codigo\disfarcado", 90);
            Directory.CreateDirectory(disfarcado + @"\node_modules\.pnpm");
            Age(disfarcado, 90);
            var found = Stopped(env);
            Eq(3, found.Count, "projetos");
            foreach (var p in found)
            {
                Eq(500L, p.Size, "tamanho de " + p.Name);
                Eq(p.Path + @"\.next", string.Join("|", p.Folders), "pastas de " + p.Name);
            }
            Projects.Clean(env, found.Single(p => p.Path == comPnpm), DateTime.UtcNow, null);
            True(Directory.Exists(comPnpm + @"\node_modules") && !Directory.Exists(comPnpm + @"\.next"), "pastas depois");
        }

        static void t_projetos_ignora_o_que_nao_da_para_refazer()
        {
            var env = BoxEnv();
            FakeProject(@"perfil\codigo\sem-trava", 90, null);
            Put(@"perfil\codigo\solta\node_modules\a.js", 100); // sem package.json
            Age(Path.Combine(Box, @"perfil\codigo\solta"), 90);
            foreach (var lugar in new[] { @"perfil\AppData\Local\app", @"perfil\.vscode\extensions\x", @"Program Files\app", @"Windows\app", @"ProgramData\app", @"perfil\Limpeza\x" })
                FakeProject(lugar, 90);
            Eq(0, Stopped(env).Count, "ofereceu algo que nao devia");
        }

        static void t_projetos_apaga_so_as_pastas_geradas()
        {
            var env = BoxEnv();
            var dir = FakeProject(@"perfil\codigo\velho", 90);
            var fora = Put(@"perfil\Documents\precioso.txt", 30);
            Junction(dir + @"\node_modules\atalho", env.Profile + @"\Documents");
            File.SetAttributes(dir + @"\node_modules\lib\index.js", FileAttributes.ReadOnly);
            Directory.SetLastWriteTimeUtc(dir + @"\node_modules", DateTime.UtcNow.AddDays(-90));
            var p = Stopped(env).Single();
            long seen = 0;
            var r = Projects.Clean(env, p, DateTime.UtcNow, n => seen += n);
            True(!Directory.Exists(dir + @"\node_modules") && !Directory.Exists(dir + @"\.next"), "pasta gerada ficou");
            True(File.Exists(dir + @"\src\codigo.js") && File.Exists(dir + @"\package.json") && File.Exists(dir + @"\package-lock.json"), "mexeu no codigo");
            True(File.Exists(fora), "apagou atraves do atalho");
            Eq(3600L, r.Freed, "liberado");
            Eq(3600L, seen, "andamento");
        }

        static void t_projetos_confere_de_novo_antes_de_apagar()
        {
            var env = BoxEnv();
            var dir = FakeProject(@"perfil\codigo\velho", 90);
            var p = Stopped(env).Single();
            File.SetLastWriteTimeUtc(dir + @"\src\codigo.js", DateTime.UtcNow); // voltou a ser usado
            Eq(0L, Projects.Clean(env, p, DateTime.UtcNow, null).Freed, "apagou projeto que voltou a ser usado");
            True(Directory.Exists(dir + @"\node_modules"), "pasta sumiu");

            Age(dir, 90);
            var alvo = FakeProject(@"perfil\alvo", 90);
            Run("rmdir /s /q \"" + dir + "\"");
            Junction(dir, alvo);
            Projects.Clean(env, p, DateTime.UtcNow, null);
            True(Directory.Exists(alvo + @"\node_modules"), "apagou atraves de projeto trocado por atalho");
        }

        static void t_api_projetos_limpa_e_acerta_os_numeros()
        {
            var env = BoxEnv();
            var dir = FakeProject(@"perfil\codigo\velho", 90);
            FakeProject(@"perfil\codigo\outro", 90);
            var app = new App(env);
            app.ProjectMin = 0;
            app.ScanNow();
            var none = new Dictionary<string, string>();
            Func<System.Collections.ArrayList> projects = () => (System.Collections.ArrayList)Json(app.Handle("GET", "/api/summary", none, null))["projects"];
            Eq(2, projects().Count, "antes");
            long before = Part(app, "meus");
            var r = Json(app.Handle("POST", "/api/projects", none, new Dictionary<string, object> { { "paths", new object[] { dir, env.Profile, @"C:\Windows" } } }));
            Eq(3600L, Convert.ToInt64(r["freed"]), "liberado");
            Eq(1, projects().Count, "depois");
            Eq(before - 3600, Part(app, "meus"), "tamanho de seus arquivos");
            True(Directory.Exists(Box + @"\perfil\codigo\outro\node_modules"), "mexeu no que nao foi marcado");
        }
    }
}
