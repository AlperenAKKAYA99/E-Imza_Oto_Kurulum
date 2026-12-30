using System;
using System.IO;
using System.Runtime.InteropServices;

namespace EImzaOtoKurulum.BuildTools
{
    /// <summary>
    /// Computes and writes the standard Windows PE optional-header CheckSum using imagehlp.dll,
    /// matching Visual Studio / MSBuild release executables.
    /// </summary>
    public static class PeCheckSumTool
    {
        [DllImport("imagehlp.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint MapFileAndCheckSumW(
            string Filename,
            out uint HeaderSum,
            out uint CheckSum);

        public static int Main(string[] args)
        {
            if (args == null || args.Length < 1)
            {
                Console.Error.WriteLine("Kullanim: PeCheckSumTool.exe <ExeYolu>");
                return 1;
            }

            string exePath = Path.GetFullPath(args[0]);
            if (!File.Exists(exePath))
            {
                Console.Error.WriteLine("Dosya bulunamadi: " + exePath);
                return 2;
            }

            uint headerSum;
            uint calcSum;
            uint status = MapFileAndCheckSumW(exePath, out headerSum, out calcSum);
            if (status != 0)
            {
                Console.Error.WriteLine("MapFileAndCheckSumW hata kodu: " + status);
                return 3;
            }

            using (var fs = new FileStream(exePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            using (var br = new BinaryReader(fs))
            using (var bw = new BinaryWriter(fs))
            {
                fs.Seek(0x3C, SeekOrigin.Begin);
                int peOffset = br.ReadInt32();
                // PE Signature (4) + COFF Header (20) + Optional Header CheckSum offset (64)
                long checkSumOffset = peOffset + 4 + 20 + 64;
                fs.Seek(checkSumOffset, SeekOrigin.Begin);
                bw.Write(calcSum);
                bw.Flush();
            }

            Console.WriteLine(string.Format("  PE CheckSum guncellendi: 0x{0:X8} -> 0x{1:X8}", headerSum, calcSum));
            return 0;
        }
    }
}
