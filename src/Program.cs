using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace Limpeza
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // Cópia com permissão de administrador: cumpre uma ordem da lista fechada e sai.
            if (args.Length > 0 && args[0] == "--admin")
            {
                string order = string.Join(" ", args.Skip(1));
                Environment.ExitCode = Tuning.IsMeasure(order) ? Tuning.MeasureFor(order) : Tweaks.Admin(Env.Real(), order) ? 0 : 1;
                return;
            }

            var app = new App(Env.Real());
            var bytes = new byte[24];
            using (var random = new RNGCryptoServiceProvider()) random.GetBytes(bytes);
            string token = string.Concat(bytes.Select(b => b.ToString("x2")));

            var server = new Server(app, token);
            string url = "http://127.0.0.1:" + server.Start() + "/#" + token;
            app.StartScan();

            // Só para testes: mostra o endereço em vez de abrir a janela.
            int i = Array.IndexOf(args, "--url-file");
            if (i >= 0 && i + 1 < args.Length) File.WriteAllText(args[i + 1], url);
            else
            {
                OpenWindow(url);
                Taskbar.Watch(System.Reflection.Assembly.GetExecutingAssembly().Location);
            }

            // Encerra quando a janela é fechada.
            while (true)
            {
                Thread.Sleep(1000);
                var now = DateTime.UtcNow;
                if (app.Busy) continue;
                var bye = server.Bye;
                if (bye != null && now - bye.Value > TimeSpan.FromSeconds(5)) break;
                if (now - server.LastPing > TimeSpan.FromMinutes(3)) break;
            }
        }

        static void OpenWindow(string url)
        {
            foreach (var folder in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
            {
                string edge = Path.Combine(Environment.GetFolderPath(folder), @"Microsoft\Edge\Application\msedge.exe");
                if (!File.Exists(edge)) continue;
                Process.Start(edge, "--app=\"" + url + "\" --window-size=1280,860");
                return;
            }
            Process.Start(url); // sem Edge: abre no navegador padrão
        }
    }
}
