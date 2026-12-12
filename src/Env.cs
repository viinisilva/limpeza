using System;
using System.IO;
using System.Reflection;

namespace Limpeza
{
    // Pastas do sistema. Os testes trocam tudo por pastas falsas.
    public class Env
    {
        public string SystemRoot, Profile, LocalApp, Temp, Windows, ProgramFiles, ProgramFilesX86, ProgramData, AppDir;
        public string[] KnownFolders = new string[0];

        static string Folder(Environment.SpecialFolder f) { return Environment.GetFolderPath(f).TrimEnd('\\'); }

        public static Env Real()
        {
            var e = new Env();
            e.Windows = Folder(Environment.SpecialFolder.Windows);
            e.SystemRoot = Path.GetPathRoot(e.Windows);
            e.Profile = Folder(Environment.SpecialFolder.UserProfile);
            e.LocalApp = Folder(Environment.SpecialFolder.LocalApplicationData);
            // O Windows às vezes devolve o Temp no formato curto (NOME~1).
            e.Temp = Win.FullName(Path.GetTempPath().TrimEnd('\\'));
            e.ProgramFiles = Environment.GetEnvironmentVariable("ProgramW6432") ?? Folder(Environment.SpecialFolder.ProgramFiles);
            e.ProgramFilesX86 = Folder(Environment.SpecialFolder.ProgramFilesX86);
            e.ProgramData = Folder(Environment.SpecialFolder.CommonApplicationData);
            e.AppDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            e.KnownFolders = new[]
            {
                Folder(Environment.SpecialFolder.DesktopDirectory), Folder(Environment.SpecialFolder.MyDocuments),
                Folder(Environment.SpecialFolder.MyPictures), Folder(Environment.SpecialFolder.MyVideos),
                Folder(Environment.SpecialFolder.MyMusic), e.Profile + @"\Downloads"
            };
            return e;
        }
    }
}
