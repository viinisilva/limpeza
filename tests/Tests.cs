using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Limpeza
{
    // Todos os testes de exclusão trabalham dentro de uma pasta falsa criada em %TEMP%.
    public static partial class Tests
    {
        static string Box;

        public static int Main(string[] args)
        {
            int failed = 0, total = 0;
            var methods = typeof(Tests).GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
                .Where(m => m.Name.StartsWith("t_")).OrderBy(m => m.Name);
            foreach (var m in methods)
            {
                total++;
                Box = Path.Combine(Path.GetTempPath(), "limpeza-teste-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                Directory.CreateDirectory(Box);
                try { m.Invoke(null, null); Console.WriteLine("ok    " + m.Name.Substring(2)); }
                catch (TargetInvocationException e)
                {
                    failed++;
                    Console.WriteLine("FALHA " + m.Name.Substring(2) + ": " + e.InnerException.Message);
                }
                finally { Run("rmdir /s /q \"\\\\?\\" + Box + "\""); }
            }
            Console.WriteLine((total - failed) + "/" + total + " passaram");
            return failed == 0 ? 0 : 1;
        }

        static void Run(string cmd)
        {
            var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c " + cmd)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
            p.WaitForExit();
        }

        static void True(bool cond, string msg) { if (!cond) throw new Exception(msg); }
        static void Eq(object expected, object actual, string msg)
        {
            if (!object.Equals(expected, actual)) throw new Exception(msg + " (esperado " + expected + ", veio " + actual + ")");
        }

        static string Put(string relative, int bytes)
        {
            var path = Path.Combine(Box, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, new byte[bytes]);
            return path;
        }

        static void Junction(string link, string target) { Run("mklink /J \"" + link + "\" \"" + target + "\""); }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CreateDirectoryW(string path, IntPtr sa);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name, uint access, uint share,
            IntPtr sa, uint disposition, uint flags, IntPtr template);

        // ---------- varredura ----------

        static void t_scan_soma_tamanhos()
        {
            Put("a\\um.bin", 100);
            Put("a\\b\\dois.bin", 200);
            Put("solto.bin", 5);
            var r = Scanner.Scan(Box, long.MaxValue, null);
            Eq(305L, r.Root.Size, "tamanho total");
            Eq(3L, r.Root.Files, "arquivos");
            var a = r.Root.Children.Single(c => c.Name == "a");
            Eq(300L, a.Size, "pasta a");
            Eq(200L, a.Children.Single().Size, "pasta b");
        }

        static void t_scan_nao_segue_junction()
        {
            Put("fora\\grande.bin", 500);
            Put("dentro\\x.bin", 10);
            Junction(Path.Combine(Box, "dentro\\atalho"), Path.Combine(Box, "fora"));
            var r = Scanner.Scan(Path.Combine(Box, "dentro"), long.MaxValue, null);
            Eq(10L, r.Root.Size, "junction contada");
        }

        static void t_scan_conta_caminho_longo()
        {
            var dir = @"\\?\" + Box;
            for (int i = 0; i < 6; i++)
            {
                dir += "\\" + new string('p', 60);
                True(CreateDirectoryW(dir, IntPtr.Zero), "nao criou pasta longa");
            }
            using (var h = CreateFileW(dir + "\\fundo.bin", 0x40000000, 0, IntPtr.Zero, 2, 0x80, IntPtr.Zero))
            using (var s = new FileStream(h, FileAccess.Write))
                s.Write(new byte[77], 0, 77);
            var r = Scanner.Scan(Box, long.MaxValue, null);
            Eq(77L, r.Root.Size, "arquivo em caminho longo");
            Eq(0, r.Denied, "pastas sem acesso");
        }

        static void t_scan_lista_arquivo_grande()
        {
            var big = Put("a\\grande.bin", 2000);
            Put("a\\pequeno.bin", 10);
            var r = Scanner.Scan(Box, 1000, null);
            Eq(1, r.BigFiles.Count, "quantidade");
            Eq(big, r.BigFiles[0].Path, "caminho");
            Eq(2000L, r.BigFiles[0].Size, "tamanho");
        }

        // ---------- selos ----------

        static Env FakeEnv()
        {
            var e = new Env();
            e.SystemRoot = @"C:\";
            e.Profile = @"C:\Users\ana";
            e.LocalApp = @"C:\Users\ana\AppData\Local";
            e.Temp = @"C:\Users\ana\AppData\Local\Temp";
            e.Windows = @"C:\Windows";
            e.ProgramFiles = @"C:\Program Files";
            e.ProgramFilesX86 = @"C:\Program Files (x86)";
            e.ProgramData = @"C:\ProgramData";
            e.AppDir = @"C:\Users\ana\Limpeza";
            e.KnownFolders = new[] { @"C:\Users\ana\OneDrive\Documentos" };
            return e;
        }

        static void Seal(string expected, string path, bool isDir)
        {
            Eq(expected, Rules.Seal(FakeEnv(), path, isDir), path);
        }

        static void t_selo_windows_naomexer()
        {
            Seal("naomexer", @"C:\Windows\System32\x.dll", false);
            Seal("naomexer", @"C:\pagefile.sys", false);
            Seal("naomexer", @"C:\Program Files (x86)\Steam", true);
        }
        static void t_selo_arquivo_em_downloads_decide()
        {
            Seal("decide", @"C:\Users\ana\Downloads\filme.mkv", false);
            Seal("decide", @"C:\Users\ana\Downloads\pasta velha", true);
        }
        static void t_selo_pasta_downloads_naomexer()
        {
            Seal("naomexer", @"C:\Users\ana\Downloads", true);
            Seal("naomexer", @"C:\Users\ana\OneDrive\Documentos", true);
            Seal("naomexer", @"C:\Users\ana", true);
        }
        static void t_selo_appdata_naomexer()
        {
            Seal("naomexer", @"C:\Users\ana\AppData\Roaming\x\banco.db", false);
            Seal("decide", @"C:\Users\ana\AppData\Local\pnpm\store", true);
        }
        static void t_selo_dotfolder_naomexer_mas_cache_decide()
        {
            Seal("naomexer", @"C:\Users\ana\.vscode\extensions", true);
            Seal("decide", @"C:\Users\ana\.cache", true);
            Seal("decide", @"C:\Users\ana\.cache\modelo.bin", false);
        }
        static void t_selo_registro_do_usuario_naomexer()
        {
            Seal("naomexer", @"C:\Users\ana\NTUSER.DAT", false);
            Seal("naomexer", @"C:\Users\ana\.gitconfig", false);
        }
        static void t_selo_fora_do_perfil_naomexer()
        {
            Seal("naomexer", @"C:\dev\projeto\a.zip", false);
            Seal("naomexer", @"C:\Users\anabela\Downloads\a.zip", false);
        }
        static void t_selo_pasta_do_programa_naomexer()
        {
            Seal("naomexer", @"C:\Users\ana\Limpeza", true);
            Seal("naomexer", @"C:\Users\ana\Limpeza\dados\historico.json", false);
        }
        static void t_selo_caminho_com_ponto_ponto_naomexer()
        {
            Seal("naomexer", @"C:\Users\ana\Downloads\..\AppData\Roaming\x", false);
            Seal("naomexer", @"C:\Users\ana\Downloads/x.zip", false);
        }
    }
}
