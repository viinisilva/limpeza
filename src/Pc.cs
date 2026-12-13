using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Limpeza
{
    public class Stick { public int Speed, Running; public string Part; }

    public class PcInfo
    {
        public string Cpu, Gpu;
        public bool Integrated, WrongPort, MemoryIntegrity; // WrongPort: monitor ligado no vídeo da placa-mãe
        public bool? SystemSsd;
        public int MemoryType, Hz, MaxHz;
        public long MemoryBytes;
        public List<Stick> Sticks = new List<Stick>();
        public DateTime DriverDate;
    }

    public class Check { public string Key, Level, Title, Text, Open; } // Level: atencao, ok, info

    // O que segura o desempenho e nenhum ajuste do Windows resolve.
    public static class Pc
    {
        static readonly int[] Speeds =
        {
            2133, 2400, 2666, 2800, 2933, 3000, 3200, 3333, 3400, 3466, 3600, 3733, 3800, 3866, 4000, 4133, 4266, 4400,
            4600, 4800, 5200, 5600, 6000, 6200, 6400, 6600, 6800, 7000, 7200, 7600, 8000, 8200, 8400
        };

        // Velocidade escrita no código do pente ("RM-D4-8G-3200Z"). Zero quando não dá para saber.
        static int SoldAs(string part)
        {
            return Regex.Matches(part ?? "", @"(?<!\d)\d{4}(?!\d)").Cast<Match>().Select(m => int.Parse(m.Value)).FirstOrDefault(Speeds.Contains);
        }

        public static List<Check> Checks(PcInfo pc)
        {
            var list = new List<Check>();
            Action<string, string, string, string, string> add = (key, level, title, text, open) =>
                list.Add(new Check { Key = key, Level = level, Title = title, Text = text, Open = open });

            if (pc.Sticks.Count > 0 && pc.Sticks.All(s => s.Running > 0))
            {
                int running = pc.Sticks.Min(s => s.Running), rated = pc.Sticks.Min(s => Math.Max(s.Speed, SoldAs(s.Part)));
                if (rated > running + 50)
                    add("memoria", "atencao", "Memória a " + running + " MHz, mas vendida como " + rated + " MHz",
                        (pc.Integrated ? "A sua placa de vídeo é integrada e usa essa memória, então costuma ser o maior ganho possível. " : "Nos testes, isto rendeu de 7% a 9%, tanto quanto todos os ajustes do Windows juntos. ") +
                        "É de graça: ao ligar o PC, aperte Del ou F2, procure " + (pc.MemoryType == 34 ? "EXPO ou XMP" : "XMP, DOCP ou A-XMP") + " e ligue. " +
                        "Se o PC não aceitar, a maioria das placas volta sozinha para a velocidade de hoje.", null);
                else add("memoria", "ok", "Memória na velocidade certa", running + " MHz.", null);

                if (pc.Sticks.Count == 1)
                    add("canal", "atencao", "Só um pente de memória",
                        "Com dois pentes iguais, o processador lê a memória por dois caminhos." + (pc.Integrated ? " Com vídeo integrado, a diferença é grande." : " Ajuda nas quedas de FPS."), null);
                else add("canal", "ok", "Memória em " + pc.Sticks.Count + " pentes", "O certo para jogos.", null);
            }
            if (pc.MemoryBytes > 0 && pc.MemoryBytes < 12L << 30)
                add("quantidade", "atencao", "Pouca memória: " + Math.Round(pc.MemoryBytes / (double)(1L << 30)) + " GB",
                    "Jogos atuais pedem 16 GB. Fechar navegador e aplicativos antes de jogar ajuda.", null);

            if (pc.WrongPort)
                add("cabo", "atencao", "O monitor está ligado na placa-mãe", "Passe o cabo para a saída da placa de vídeo. Do jeito atual, os jogos podem rodar no vídeo integrado.", null);
            if (pc.Hz > 0 && pc.MaxHz > 0)
            {
                if (pc.MaxHz > pc.Hz + 5)
                    add("monitor", "atencao", "Monitor a " + pc.Hz + " Hz, mas aceita " + pc.MaxHz + " Hz", "Você não vê os quadros acima de " + pc.Hz + ". Mude a taxa de atualização nas configurações de vídeo.", "tela");
                else add("monitor", "ok", "Monitor na taxa máxima", pc.Hz + " Hz.", null);
            }
            if (pc.SystemSsd == false)
                add("disco", "atencao", "O Windows está em um HD", "Passar o Windows para um SSD é o que mais deixa o PC rápido no dia a dia.", null);
            else if (pc.SystemSsd == true) add("disco", "ok", "Windows em SSD", "Nada a fazer.", null);

            if (pc.DriverDate > DateTime.MinValue)
            {
                string site = SiteOf(pc.Gpu);
                if (pc.DriverDate < DateTime.Today.AddYears(-1))
                    add("driver", "atencao", "Driver de vídeo de " + pc.DriverDate.ToString("MM/yyyy"),
                        "Drivers novos corrigem quedas e travamentos em jogos recentes. Baixe só no site do fabricante.", site);
                else add("driver", "ok", "Driver de vídeo recente", "De " + pc.DriverDate.ToString("MM/yyyy") + ".", null);
            }
            if (pc.MemoryIntegrity)
                add("isolamento", "info", "Integridade da memória ligada",
                    "É uma proteção do Windows que custa de 3% a 10% de FPS. O Limpeza não desliga: ela barra vírus, e alguns anticheats, como FACEIT e Vanguard, podem exigir. A escolha é sua, no Windows.", "isolamento");
            return list;
        }

        static string SiteOf(string gpu)
        {
            gpu = (gpu ?? "").ToUpperInvariant();
            return gpu.Contains("NVIDIA") || gpu.Contains("GEFORCE") ? "nvidia" : gpu.Contains("AMD") || gpu.Contains("RADEON") ? "amd" : gpu.Contains("INTEL") ? "intel" : null;
        }

        // ---------- leitura do PC de verdade ----------

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DevMode
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
            public short Spec, Driver, Size, Extra;
            public int Fields, X, Y, Orientation, FixedOutput;
            public short Color, Duplex, YResolution, TTOption, Collate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form;
            public short LogPixels;
            public int Bits, Width, Height, Flags, Frequency;
            public int ICMMethod, ICMIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplaySettingsW(string device, int mode, ref DevMode info);

        static List<ManagementBaseObject> Ask(string scope, string query)
        {
            try
            {
                using (var search = new ManagementObjectSearcher(scope, query))
                    return search.Get().Cast<ManagementBaseObject>().ToList();
            }
            catch (ManagementException) { return new List<ManagementBaseObject>(); }
            catch (UnauthorizedAccessException) { return new List<ManagementBaseObject>(); }
            catch (COMException) { return new List<ManagementBaseObject>(); }
        }
        static string Text(ManagementBaseObject o, string name) { return Convert.ToString(o[name]).Trim(); }
        static long Number(ManagementBaseObject o, string name) { return o[name] == null ? 0 : Convert.ToInt64(o[name]); }

        static bool IsIntegrated(string gpu)
        {
            // "Radeon(TM) Graphics" e "Vega 8" são do processador. "Radeon RX 7600" e "Arc A770" são placas.
            return Regex.IsMatch(gpu, @"Radeon(\(TM\))? (Graphics|Vega \d+ Graphics|[678]\d0M)|Intel.*(UHD|HD|Iris|Arc\(TM\) Graphics)", RegexOptions.IgnoreCase);
        }

        public static PcInfo Read(bool laptop, string systemRoot)
        {
            const string cim = @"root\cimv2";
            var pc = new PcInfo();
            pc.Cpu = Ask(cim, "SELECT Name FROM Win32_Processor").Select(o => Text(o, "Name")).FirstOrDefault();
            foreach (var o in Ask(cim, "SELECT * FROM Win32_PhysicalMemory"))
            {
                pc.Sticks.Add(new Stick { Speed = (int)Number(o, "Speed"), Running = (int)Number(o, "ConfiguredClockSpeed"), Part = Text(o, "PartNumber") });
                pc.MemoryBytes += Number(o, "Capacity");
                pc.MemoryType = (int)Number(o, "SMBIOSMemoryType");
            }

            // Placas virtuais de acesso remoto não contam.
            var cards = Ask(cim, "SELECT * FROM Win32_VideoController").Where(o => Text(o, "PNPDeviceID").StartsWith("PCI", StringComparison.OrdinalIgnoreCase)).ToList();
            var main = cards.OrderBy(o => IsIntegrated(Text(o, "Name")) ? 1 : 0).FirstOrDefault();
            if (main != null)
            {
                pc.Gpu = Text(main, "Name");
                pc.Integrated = IsIntegrated(pc.Gpu);
                var date = Text(main, "DriverDate");
                if (date != "") pc.DriverDate = ManagementDateTimeConverter.ToDateTime(date);
                pc.WrongPort = !laptop && !pc.Integrated && Number(main, "CurrentHorizontalResolution") == 0 &&
                    cards.Any(o => IsIntegrated(Text(o, "Name")) && Number(o, "CurrentHorizontalResolution") > 0);
            }

            var now = new DevMode { Size = (short)Marshal.SizeOf(typeof(DevMode)) };
            if (EnumDisplaySettingsW(null, -1, ref now))
            {
                pc.Hz = pc.MaxHz = now.Frequency;
                var mode = new DevMode { Size = now.Size };
                for (int i = 0; EnumDisplaySettingsW(null, i, ref mode); i++)
                    if (mode.Width == now.Width && mode.Height == now.Height) pc.MaxHz = Math.Max(pc.MaxHz, mode.Frequency);
            }

            const string storage = @"root\Microsoft\Windows\Storage";
            var part = Ask(storage, "SELECT DiskNumber FROM MSFT_Partition WHERE DriveLetter = '" + systemRoot[0] + "'").FirstOrDefault();
            if (part != null)
                foreach (var disk in Ask(storage, "SELECT MediaType FROM MSFT_PhysicalDisk WHERE DeviceId = '" + Number(part, "DiskNumber") + "'"))
                    if (Number(disk, "MediaType") >= 3) pc.SystemSsd = Number(disk, "MediaType") == 4; // 3 é HD, 4 é SSD

            // 2 na lista: a proteção está em uso, e não só marcada.
            foreach (var o in Ask(@"root\Microsoft\Windows\DeviceGuard", "SELECT SecurityServicesRunning FROM Win32_DeviceGuard"))
                pc.MemoryIntegrity = (o["SecurityServicesRunning"] as uint[] ?? new uint[0]).Contains(2u);
            return pc;
        }
    }
}
