using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Media;

namespace EImzaOtoKurulum
{
    // Headless test runner: InstallerEngine akışını GUI olmadan çalıştırır.
    // Çıktıyı src\test_run.log dosyasına yazar, exit code = kurulum sonucu.
    public static class TestMain
    {
        private static readonly object _sync = new object();

        [STAThread]
        public static void Main(string[] args)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
            string logPath = Path.Combine(baseDir, "src", "test_run.log");

            using (var logFile = new StreamWriter(logPath, false, Encoding.UTF8))
            {
                try
                {
                    var steps = new List<InstallStepItem>();
                    AddStep(steps, StepKind.EsyaClient, "E-imzatr_Esya_Client_Windows_64_Bit.zip", "TEST: TÜBİTAK ESYA İstemcisi", baseDir);
                    AddStep(steps, StepKind.Zamane, "E-imzatr_Zamane_Windows-64-Bit.zip", "TEST: TÜBİTAK UEKAE Zamane", baseDir);

                    var engine = new InstallerEngine(
                        delegate(string msg, Brush brush)
                        {
                            lock (_sync) { logFile.WriteLine(msg); logFile.Flush(); }
                        },
                        delegate(int pct, string label)
                        {
                            lock (_sync) { logFile.WriteLine("[%{0}] {1}", pct, label); logFile.Flush(); }
                        });

                    var options = new InstallRunOptions
                    {
                        SilentMode = true,
                        SkipAlreadyInstalled = false,
                        BaseDirectory = baseDir
                    };

                    InstallRunResult result = engine.ExecutePipelineAsync(steps, options, CancellationToken.None)
                        .GetAwaiter().GetResult();

                    logFile.WriteLine("RESULT => Basarili: {0} Atlanan: {1} Hatali: {2} Iptal: {3}",
                        result.SucceededSteps, result.SkippedSteps, result.FailedSteps, result.Cancelled);
                    logFile.WriteLine("RAPOR: " + (result.LogFilePath ?? "(yok)"));

                    Environment.Exit(result.FailedSteps == 0 && !result.Cancelled ? 0 : 1);
                }
                catch (Exception ex)
                {
                    logFile.WriteLine("FATAL: " + ex.GetType().Name + ": " + ex.Message);
                    logFile.WriteLine(ex.StackTrace);
                    Environment.Exit(99);
                }
            }
        }

        private static void AddStep(List<InstallStepItem> steps, StepKind kind, string fileName, string title, string baseDir)
        {
            string path = SystemScanner.ResolvePackagePath(baseDir, fileName);
            steps.Add(new InstallStepItem
            {
                Kind = kind,
                Order = steps.Count + 1,
                Title = title,
                PackageFileName = fileName,
                FullPackagePath = path,
                PackageSizeBytes = File.Exists(path) ? new FileInfo(path).Length : 0,
                Is64BitTarget = Environment.Is64BitOperatingSystem,
                IsSelected = true,
                State = StepState.Ready
            });
        }
    }
}
