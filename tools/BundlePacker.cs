using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace EImzaOtoKurulum.BuildTools
{
    /// <summary>
    /// Builds clean resource artifacts for csc.exe /resource: embedding
    /// (zero PE overlay bytes — standard .NET ManifestResource inside the PE image):
    ///   - <OutputDir>\EImzaPayload.xz
    ///   - <OutputDir>\EImzaManifest.txt
    /// </summary>
    public static class BundlePacker
    {
        private static readonly string[] OrderedPackages = new[]
        {
            "E-imzatr_Windows.zip",
            "jre-8u513-windows-x64.exe",
            "E-imzatr_Akis_Windows_64_Bit.zip",
            "E-imzatr_Esya_Client_Windows_64_Bit.zip",
            "E-imzatr_Zamane_Windows-64-Bit.zip",
            "E-imzatr_Akis_Windows_32_Bit.zip",
            "E-imzatr_Esya_Client_Windows_32_Bit.zip",
            "E-imzatr_Zamane_Windows-32-Bit.zip",
            "jre-8u513-windows-i586.exe"
        };

        public static int Main(string[] args)
        {
            if (args == null || args.Length < 2)
            {
                Console.Error.WriteLine("Kullanim: BundlePacker.exe <PaketKlasoru> <CiktiKlasoru>");
                return 1;
            }

            string packagesDir = Path.GetFullPath(args[0]);
            string outputDir = Path.GetFullPath(args[1]);
            Directory.CreateDirectory(outputDir);

            string sevenZipExe = FindSevenZipExe();
            if (string.IsNullOrEmpty(sevenZipExe))
            {
                Console.Error.WriteLine("7-Zip (7z.exe) bulunamadi!");
                return 3;
            }

            string outPayloadXz = Path.Combine(outputDir, "EImzaPayload.xz");
            string outManifestTxt = Path.Combine(outputDir, "EImzaManifest.txt");
            if (File.Exists(outPayloadXz)) File.Delete(outPayloadXz);
            if (File.Exists(outManifestTxt)) File.Delete(outManifestTxt);

            string workRoot = Path.Combine(Path.GetTempPath(), "EImza_ResBuild_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(workRoot);
            string concatBinPath = Path.Combine(workRoot, "solid_payload.bin");

            try
            {
                var pkgLines = new List<string>();
                var fileLines = new List<string>();
                long rawZipAndExeBytes = 0;
                long uncompressedStreamOffset = 0;
                byte[] copyBuf = new byte[4 * 1024 * 1024];

                Console.WriteLine("  [1/2] Paketler aciliyor, SHA-256 hesaplaniyor...");

                using (var concatFs = new FileStream(concatBinPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    foreach (string pkgName in OrderedPackages)
                    {
                        string srcPath = ResolvePackageFile(packagesDir, pkgName);
                        if (string.IsNullOrEmpty(srcPath) || !File.Exists(srcPath))
                        {
                            Console.Error.WriteLine("  [HATA] Zorunlu kurulum paketi eksik: " + pkgName);
                            return 4;
                        }

                        long origPkgSize = new FileInfo(srcPath).Length;
                        rawZipAndExeBytes += origPkgSize;
                        pkgLines.Add(string.Format("PKG|{0}|{1}", pkgName, origPkgSize));

                        if (pkgName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                        {
                            string tempExtract = Path.Combine(workRoot, "ext_" + Guid.NewGuid().ToString("N").Substring(0, 6));
                            Directory.CreateDirectory(tempExtract);
                            ZipFile.ExtractToDirectory(srcPath, tempExtract);

                            string[] innerFiles = Directory.GetFiles(tempExtract, "*", SearchOption.AllDirectories);
                            Array.Sort(innerFiles, StringComparer.OrdinalIgnoreCase);

                            foreach (string innerFile in innerFiles)
                            {
                                string relPath = innerFile.Substring(tempExtract.Length).TrimStart('\\', '/').Replace('\\', '/');
                                AppendFileWithSha256(innerFile, pkgName, relPath, concatFs, copyBuf, ref uncompressedStreamOffset, fileLines);
                            }

                            Directory.Delete(tempExtract, true);
                        }
                        else
                        {
                            AppendFileWithSha256(srcPath, pkgName, pkgName, concatFs, copyBuf, ref uncompressedStreamOffset, fileLines);
                        }
                    }
                }

                Console.WriteLine(string.Format("  [2/2] Solid XZ / LZMA2 (256 MB sozluk, fb=273, mx=9) ile sikistiriliyor ({0:0.0} MB ham akis)...",
                    uncompressedStreamOffset / (1024.0 * 1024.0)));

                var psi = new ProcessStartInfo
                {
                    FileName = sevenZipExe,
                    Arguments = string.Format("a -txz -m0=lzma2:d=256m:fb=273 -mx=9 -mmt=2 \"{0}\" \"{1}\"", outPayloadXz, concatBinPath),
                    WorkingDirectory = workRoot,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using (Process p = Process.Start(psi))
                {
                    p.WaitForExit();
                    if (p.ExitCode != 0 || !File.Exists(outPayloadXz))
                    {
                        Console.Error.WriteLine("XZ/LZMA2 sikistirma hatasi! Kod: " + p.ExitCode);
                        return 5;
                    }
                }

                var sb = new StringBuilder();
                sb.AppendLine(string.Format("TOTAL|{0}", uncompressedStreamOffset));
                foreach (string pl in pkgLines) sb.AppendLine(pl);
                foreach (string fl in fileLines) sb.AppendLine(fl);
                File.WriteAllText(outManifestTxt, sb.ToString(), Encoding.UTF8);

                double origMb = rawZipAndExeBytes / (1024.0 * 1024.0);
                double xzMb = new FileInfo(outPayloadXz).Length / (1024.0 * 1024.0);
                Console.WriteLine(string.Format("  -> Orijinal (9/9): {0:0.0} MB | .NET Resource XZ: {1:0.0} MB (Kazanc: {2:0.0} MB)",
                    origMb, xzMb, origMb - xzMb));

                return 0;
            }
            finally
            {
                try { if (Directory.Exists(workRoot)) Directory.Delete(workRoot, true); } catch { }
            }
        }

        private static void AppendFileWithSha256(
            string srcFilePath,
            string pkgName,
            string relPath,
            FileStream concatFs,
            byte[] buf,
            ref long streamOffset,
            List<string> fileLines)
        {
            long start = streamOffset;
            long written = 0;
            string shaHex;

            using (var sha = SHA256.Create())
            using (var inFs = new FileStream(srcFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                int r;
                while ((r = inFs.Read(buf, 0, buf.Length)) > 0)
                {
                    concatFs.Write(buf, 0, r);
                    sha.TransformBlock(buf, 0, r, null, 0);
                    written += r;
                }
                sha.TransformFinalBlock(buf, 0, 0);
                shaHex = BitConverter.ToString(sha.Hash).Replace("-", "");
            }

            streamOffset += written;
            fileLines.Add(string.Format("FILE|{0}|{1}|{2}|{3}|{4}", pkgName, relPath, start, written, shaHex));
            Console.WriteLine(string.Format("    + {0} -> {1} ({2:0.0} MB, SHA256: {3}...)",
                pkgName, relPath, written / (1024.0 * 1024.0), shaHex.Substring(0, 12)));
        }

        private static string FindSevenZipExe()
        {
            string[] candidates = new[]
            {
                @"C:\Program Files\7-Zip\7z.exe",
                @"C:\Program Files (x86)\7-Zip\7z.exe"
            };
            foreach (string c in candidates)
            {
                if (File.Exists(c)) return c;
            }
            return null;
        }

        private static string ResolvePackageFile(string rootDir, string fileName)
        {
            string direct = Path.Combine(rootDir, fileName);
            if (File.Exists(direct)) return direct;

            if (Directory.Exists(rootDir))
            {
                string[] found = Directory.GetFiles(rootDir, fileName, SearchOption.AllDirectories);
                if (found.Length > 0) return found[0];
            }
            return null;
        }
    }
}
