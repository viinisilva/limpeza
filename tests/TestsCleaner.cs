using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Limpeza
{
    public static partial class Tests
    {
        // Perfil falso dentro da caixa de testes.
        static Env BoxEnv()
        {
            var e = new Env();
            e.SystemRoot = Box;
            e.Profile = Box + @"\perfil";
            e.LocalApp = e.Profile + @"\AppData\Local";
            e.Temp = e.LocalApp + @"\Temp";
            e.Windows = Box + @"\Windows";
            e.ProgramFiles = Box + @"\Program Files";
            e.ProgramFilesX86 = Box + @"\Program Files (x86)";
            e.ProgramData = Box + @"\ProgramData";
            e.AppDir = e.Profile + @"\Limpeza";
            Directory.CreateDirectory(e.Temp);
            return e;
        }

        static JunkCategory Cat(Env env, string key) { return Rules.Junk(env).Single(c => c.Key == key); }
        static DateTime Later { get { return DateTime.UtcNow.AddHours(48); } }
        static string TempFile(string relative, int bytes) { return Put(@"perfil\AppData\Local\Temp\" + relative, bytes); }

        static void t_lixo_apaga_so_o_listado()
        {
            var env = BoxEnv();
            var velho = TempFile(@"sub\velho.tmp", 10);
            var cat = Cat(env, "temp");
            Cleaner.Collect(env, cat, Later);
            var novo = TempFile("novo.tmp", 20);
            var r = Cleaner.Clean(env, cat, Later);
            True(!File.Exists(velho), "arquivo listado continua");
            True(File.Exists(novo), "apagou o que nao estava na lista");
            Eq(10L, r.Freed, "bytes liberados");
            Eq(1, r.Deleted, "apagados");
            True(Directory.Exists(env.Temp), "apagou a propria pasta Temp");
            True(!Directory.Exists(env.Temp + @"\sub"), "subpasta vazia ficou");
        }

        static void t_lixo_junction_alvo_intacto()
        {
            var env = BoxEnv();
            var precioso = Put(@"perfil\Documents\precioso.txt", 30);
            Junction(env.Temp + @"\atalho", env.Profile + @"\Documents");
            var cat = Cat(env, "temp");
            Cleaner.Collect(env, cat, Later);
            Eq(0, cat.Files.Count, "listou arquivo de fora");
            Cleaner.Clean(env, cat, Later);
            True(File.Exists(precioso), "apagou atraves da junction");
        }

        static void t_lixo_pasta_trocada_por_junction_depois_da_lista()
        {
            var env = BoxEnv();
            var precioso = Put(@"perfil\Documents\a.txt", 10);
            TempFile(@"sub\a.txt", 10);
            var cat = Cat(env, "temp");
            Cleaner.Collect(env, cat, Later);
            File.SetLastWriteTimeUtc(precioso, cat.Files[0].Modified);
            Directory.Delete(env.Temp + @"\sub", true);
            Junction(env.Temp + @"\sub", env.Profile + @"\Documents");
            Cleaner.Clean(env, cat, Later);
            True(File.Exists(precioso), "apagou atraves da junction nova");
        }

        static void t_lixo_temp_recente_por_criacao_fica()
        {
            var env = BoxEnv();
            var f = TempFile("extraido.dll", 10);
            File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddYears(-3)); // data antiga vinda do zip
            var cat = Cat(env, "temp");
            Cleaner.Collect(env, cat, DateTime.UtcNow);
            Eq(0, cat.Files.Count, "arquivo recem-criado foi listado");
        }

        static void t_lixo_temp_no_perfil_recusado()
        {
            var env = BoxEnv();
            Put(@"perfil\Documents\x.txt", 10);
            foreach (var errado in new[] { env.Profile, env.LocalApp, Box, @"C:\" })
            {
                env.Temp = errado;
                var cat = Cat(env, "temp");
                Cleaner.Collect(env, cat, Later);
                Eq(0, cat.Files.Count, "listou usando Temp = " + errado);
            }
        }

        static void t_lixo_arquivo_em_uso_pulado()
        {
            var env = BoxEnv();
            var f = TempFile("aberto.tmp", 10);
            var cat = Cat(env, "temp");
            Cleaner.Collect(env, cat, Later);
            using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var r = Cleaner.Clean(env, cat, Later);
                Eq(1, r.Skipped, "pulados");
                Eq(0L, r.Freed, "liberado");
            }
        }

        static void t_lixo_arquivo_alterado_depois_da_lista_fica()
        {
            var env = BoxEnv();
            var f = TempFile("log.tmp", 10);
            var cat = Cat(env, "temp");
            Cleaner.Collect(env, cat, Later);
            File.WriteAllBytes(f, new byte[99]);
            Cleaner.Clean(env, cat, Later);
            True(File.Exists(f), "apagou arquivo que mudou");
        }

        static void t_lixo_cache_do_navegador_so_cache()
        {
            var env = BoxEnv();
            var cache = Put(@"perfil\AppData\Local\Google\Chrome\User Data\Profile 2\Cache\Cache_Data\f_1", 10);
            var cookies = Put(@"perfil\AppData\Local\Google\Chrome\User Data\Profile 2\Network\Cookies", 10);
            var senhas = Put(@"perfil\AppData\Local\Google\Chrome\User Data\Default\Login Data", 10);
            var cat = Cat(env, "chrome");
            Cleaner.Collect(env, cat, DateTime.UtcNow);
            Eq(1, cat.Files.Count, "arquivos listados");
            Eq(cache, cat.Files[0].Path, "arquivo");
            Cleaner.Clean(env, cat, DateTime.UtcNow);
            True(File.Exists(cookies) && File.Exists(senhas), "mexeu em cookies ou senhas");
        }

        static void t_lixeira_recusa_naomexer()
        {
            var env = BoxEnv();
            var doc = Put(@"perfil\Documents\a.txt", 5);
            var sistema = Put(@"Windows\b.dll", 5);
            var dados = Put(@"perfil\AppData\Roaming\c.db", 5);
            Put(@"perfil\Downloads\ferramentas\Limpeza\Limpeza.exe", 5);
            True(Cleaner.CanRecycle(env, doc, false), "documento comum");
            True(!Cleaner.CanRecycle(env, sistema, false), "arquivo do Windows");
            True(!Cleaner.CanRecycle(env, dados, false), "dados de aplicativo");
            True(!Cleaner.CanRecycle(env, env.Profile + @"\Documents", true), "Documentos inteiro");
            env.AppDir = env.Profile + @"\Downloads\ferramentas\Limpeza";
            True(!Cleaner.CanRecycle(env, env.Profile + @"\Downloads\ferramentas", true), "pasta que contem o programa");
            True(!Cleaner.CanRecycle(env, env.Profile + @"\Documents\nao-existe.txt", false), "inexistente");
        }

        // Deixa um arquivo de 5 bytes chamado limpeza-teste.txt na Lixeira de verdade.
        static void t_lixeira_manda_arquivo_falso()
        {
            var f = Put("limpeza-teste.txt", 5);
            True(Cleaner.Recycle(f), "Windows recusou");
            True(!File.Exists(f), "arquivo continua no lugar");
        }

        static void t_duplicados_acha_iguais_e_ignora_diferentes()
        {
            var bytes = new byte[200000];
            new Random(1).NextBytes(bytes);
            var a = Put(@"d\a.bin", 0); var b = Put(@"d\sub\b.bin", 0); var c = Put(@"d\c.bin", 0);
            File.WriteAllBytes(a, bytes);
            File.WriteAllBytes(b, bytes);
            bytes[150000] ^= 1; // mesmo tamanho e mesmo começo, conteúdo diferente
            File.WriteAllBytes(c, bytes);
            var groups = Duplicates.Find(new[] { Box + @"\d" }, 1000, null);
            Eq(1, groups.Count, "grupos");
            Eq(a + "|" + b, string.Join("|", groups[0].Select(f => f.Path).OrderBy(p => p)), "copias");
        }

        static void t_duplicados_mantem_uma_copia()
        {
            var a = Put(@"d\a.bin", 2000); var b = Put(@"d\b.bin", 2000);
            var groups = Duplicates.Find(new[] { Box + @"\d" }, 1000, null);
            Eq(1, Duplicates.Allowed(groups, new[] { a, b }).Count, "marcando todas");
            Eq(1, Duplicates.Allowed(groups, new[] { b }).Count, "marcando uma");
            File.Delete(a); // a outra cópia sumiu por fora
            Eq(0, Duplicates.Allowed(groups, new[] { b }).Count, "ultima copia");
        }

        static void t_historico_grava_e_le()
        {
            var file = Box + @"\dados\historico.json";
            Eq(0, History.Load(file).Count, "sem arquivo");
            var s = new Snapshot { When = "2026-12-12T10:00:00", Used = 300 };
            s.Folders[@"C:\Users"] = 80;
            History.Add(file, s);
            History.Add(file, s);
            var list = History.Load(file);
            Eq(2, list.Count, "registros");
            Eq(80L, list[1].Folders[@"C:\Users"], "pasta");
            File.WriteAllText(file, "{quebrado");
            Eq(0, History.Load(file).Count, "arquivo estragado");
        }
    }
}
