using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Limpeza
{
    public class FpsResult
    {
        public string Stage = "esperando"; // esperando, medindo, pronto, erro
        public string Error, Game, When;
        public double Average, Low1;       // FPS médio e FPS nas piores quedas (1% mais lentos)
        public int Frames, Seconds, Left, Tweaks;
        public bool Denied;                // o Windows pediu permissão de administrador
    }

    // Conta os quadros que o jogo entrega ao Windows (eventos "Present" do DirectX).
    // Só escuta o que o Windows já anuncia: não entra no jogo nem mexe nele.
    public static class Fps
    {
        static readonly Guid Dxgi = new Guid("ca11c036-0102-4a2d-a6ad-f03cfed5d3c9"); // DirectX 10, 11 e 12
        static readonly Guid D3d9 = new Guid("783aca0a-790e-4d7f-8451-aa850511c6b9"); // DirectX 9
        const string Session = "LimpezaFps";
        const int PropertiesSize = 120, NameSize = 256;

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate void RecordCallback(IntPtr record);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern int StartTraceW(out long session, string name, IntPtr properties);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern int ControlTraceW(long session, string name, IntPtr properties, uint control);
        [DllImport("advapi32.dll")]
        static extern int EnableTraceEx2(long session, ref Guid provider, uint control, byte level, ulong any, ulong all, uint timeout, IntPtr parameters);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern long OpenTraceW(IntPtr logfile);
        [DllImport("advapi32.dll")]
        static extern int ProcessTrace(long[] handles, uint count, IntPtr start, IntPtr end);
        [DllImport("advapi32.dll")]
        static extern int CloseTrace(long handle);
        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        static extern int GetWindowThreadProcessId(IntPtr window, out int process);

        public static int Foreground()
        {
            int pid;
            GetWindowThreadProcessId(GetForegroundWindow(), out pid);
            return pid;
        }

        // EVENT_TRACE_PROPERTIES montado à mão, seguido do espaço para o nome.
        static IntPtr Properties()
        {
            int total = PropertiesSize + NameSize * 2;
            var p = Marshal.AllocHGlobal(total);
            for (int i = 0; i < total; i += 4) Marshal.WriteInt32(p, i, 0);
            Marshal.WriteInt32(p, 0, total);
            Marshal.WriteInt32(p, 40, 1);          // relógio de alta precisão
            Marshal.WriteInt32(p, 44, 0x20000);    // WNODE_FLAG_TRACED_GUID
            Marshal.WriteInt32(p, 48, 64);         // KB por bloco
            Marshal.WriteInt32(p, 52, 16);
            Marshal.WriteInt32(p, 56, 64);
            Marshal.WriteInt32(p, 64, 0x100);      // tempo real
            Marshal.WriteInt32(p, 68, 1);          // entrega a cada segundo
            Marshal.WriteInt32(p, 116, PropertiesSize);
            return p;
        }

        static void Stop(long session)
        {
            var p = Properties();
            ControlTraceW(session, session == 0 ? Session : null, p, 1);
            Marshal.FreeHGlobal(p);
        }

        // Quadros de cada (processo, janela 3D), em unidades de 100 ns.
        internal sealed class Listener
        {
            public readonly Dictionary<Tuple<int, long>, List<long>> Frames = new Dictionary<Tuple<int, long>, List<long>>();

            public void Record(IntPtr r)
            {
                try
                {
                    var buffer = new byte[16];
                    Marshal.Copy(IntPtr.Add(r, 24), buffer, 0, 16);
                    var provider = new Guid(buffer);
                    int id = (ushort)Marshal.ReadInt16(r, 40), length = (ushort)Marshal.ReadInt16(r, 86);
                    bool dxgi = provider == Dxgi && id == 42, d3d9 = provider == D3d9 && id == 1;
                    if ((!dxgi && !d3d9) || length < 12) return;
                    var data = Marshal.ReadIntPtr(r, 96);
                    if (dxgi && (Marshal.ReadInt32(data, 8) & 1) != 0) return; // DXGI_PRESENT_TEST não mostra nada
                    var key = Tuple.Create(Marshal.ReadInt32(r, 12), Marshal.ReadInt64(data));
                    lock (Frames)
                    {
                        List<long> list;
                        if (!Frames.TryGetValue(key, out list)) Frames[key] = list = new List<long>();
                        list.Add(Marshal.ReadInt64(r, 16));
                    }
                }
                catch (Exception) { } // nada pode escapar para dentro do Windows
            }

            // A janela 3D mais ativa do processo, a partir de um instante.
            public List<long> Of(int pid, long since)
            {
                lock (Frames)
                    return Frames.Where(f => f.Key.Item1 == pid).Select(f => f.Value.Where(t => t >= since).ToList())
                        .OrderByDescending(l => l.Count).FirstOrDefault() ?? new List<long>();
            }
        }

        // FPS médio e o dos 1% de quadros mais lentos.
        public static void Stats(List<long> times, FpsResult into)
        {
            var sorted = times.OrderBy(t => t).ToList();
            var gaps = new List<double>();
            for (int i = 1; i < sorted.Count; i++) gaps.Add((sorted[i] - sorted[i - 1]) / 1e7);
            into.Frames = gaps.Count;
            if (gaps.Count == 0 || gaps.Sum() <= 0) return;
            into.Average = Math.Round(gaps.Count / gaps.Sum(), 1);
            var worst = gaps.OrderByDescending(g => g).Take(Math.Max(1, gaps.Count / 100)).ToList();
            into.Low1 = Math.Round(worst.Count / worst.Sum(), 1);
        }

        // Espera o jogo aparecer na frente, dá um tempo para ele assentar e mede.
        public static FpsResult Run(int seconds, int patience, Func<int> foreground, Action<FpsResult> report)
        {
            var result = new FpsResult { Seconds = seconds, Left = seconds };
            if (report != null) report(result);
            Stop(0); // sobra de uma medição interrompida

            long session;
            var properties = Properties();
            int code = StartTraceW(out session, Session, properties);
            Marshal.FreeHGlobal(properties);
            if (code != 0)
            {
                result.Denied = code == 5;
                return Fail(result, code == 5 ? "O Windows pediu permissão para medir." : "O Windows não deixou medir (código " + code + ").");
            }

            var listener = new Listener();
            RecordCallback callback = listener.Record;
            var name = Marshal.StringToHGlobalUni(Session);
            var logfile = Marshal.AllocHGlobal(448);
            long handle = -1;
            Thread reader = null;
            try
            {
                foreach (var provider in new[] { Dxgi, D3d9 })
                {
                    var guid = provider;
                    EnableTraceEx2(session, ref guid, 1, 255, 2, 0, 0, IntPtr.Zero);
                }
                for (int i = 0; i < 448; i += 8) Marshal.WriteInt64(logfile, i, 0);
                Marshal.WriteIntPtr(logfile, 8, name);
                Marshal.WriteInt32(logfile, 28, 0x100 | 0x10000000); // tempo real, formato novo
                Marshal.WriteIntPtr(logfile, 424, Marshal.GetFunctionPointerForDelegate(callback));
                handle = OpenTraceW(logfile);
                if (handle == -1) return Fail(result, "O Windows não deixou ler a medição.");
                var handles = new[] { handle };
                reader = new Thread(() => ProcessTrace(handles, 1, IntPtr.Zero, IntPtr.Zero)) { IsBackground = true };
                reader.Start();
                return Watch(result, listener, foreground, patience, report);
            }
            finally
            {
                Stop(session);
                if (reader != null) reader.Join(5000);
                if (handle != -1) CloseTrace(handle);
                Marshal.FreeHGlobal(name);
                if (reader == null || !reader.IsAlive) Marshal.FreeHGlobal(logfile);
                GC.KeepAlive(callback);
            }
        }

        static FpsResult Fail(FpsResult r, string why) { r.Stage = "erro"; r.Error = why; return r; }

        internal static FpsResult Watch(FpsResult result, Listener listener, Func<int> foreground, int patience, Action<FpsResult> report)
        {
            int pid = 0;
            var clock = Stopwatch.StartNew();
            // Navegadores e o Explorador desenham por outro processo, então não são confundidos com jogo.
            while (clock.Elapsed.TotalSeconds < patience)
            {
                if (report != null) report(result); // também é por aqui que a pessoa consegue parar
                Thread.Sleep(500);
                int front = foreground();
                if (listener.Of(front, DateTime.UtcNow.AddSeconds(-3).ToFileTimeUtc()).Count >= 20) { pid = front; break; }
            }
            if (pid == 0)
                return Fail(result, "Nenhum jogo em DirectX apareceu na frente. Jogos em Vulkan ou OpenGL não são medidos.");

            try { using (var p = Process.GetProcessById(pid)) result.Game = p.ProcessName; }
            catch (Exception) { result.Game = "Jogo"; }
            result.Stage = "medindo";
            Thread.Sleep(2000); // o troca-troca de janela engasga os primeiros quadros

            long start = DateTime.UtcNow.ToFileTimeUtc();
            clock.Restart();
            int samples = 0, inFront = 0;
            while (clock.Elapsed.TotalSeconds < result.Seconds)
            {
                result.Left = (int)Math.Ceiling(result.Seconds - clock.Elapsed.TotalSeconds);
                if (report != null) report(result);
                Thread.Sleep(500);
                samples++;
                if (foreground() == pid) inFront++;
            }
            Thread.Sleep(1500); // os últimos quadros chegam com atraso
            long end = start + (long)result.Seconds * 10000000;
            if (inFront < samples * .9) return Fail(result, "Você saiu do jogo durante a medição. Meça de novo sem trocar de janela.");
            Stats(listener.Of(pid, start).Where(t => t <= end).ToList(), result);
            if (result.Frames < 30) return Fail(result, "O jogo parou de desenhar durante a medição.");
            result.Left = 0;
            result.Stage = "pronto";
            return result;
        }
    }
}
