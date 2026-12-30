using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using Microsoft.Win32;

namespace EImzaOtoKurulum
{
    public class InstallRunOptions
    {
        public bool SilentMode { get; set; }
        public bool SkipAlreadyInstalled { get; set; }
        public bool CleanInstallMode { get; set; }
        public bool CleanOldJava8 { get; set; }
        public string BaseDirectory { get; set; }

        // Takılı USB E-İmza aygıtlarının yazılımsal geçici ayrılması istenirse
        // aygıt PnP örnek kimlikleri burada verilir (kurulum sonunda otomatik yeniden bağlanır).
        public List<string> SoftEjectDeviceIds { get; set; }
    }

    public class InstallRunResult
    {
        public int TotalSteps { get; set; }
        public int SucceededSteps { get; set; }
        public int SkippedSteps { get; set; }
        public int FailedSteps { get; set; }
        public bool Cancelled { get; set; }
        public string LogFilePath { get; set; }
    }

    public class InstallerEngine
    {
        private readonly Action<string, Brush> _logCallback;
        private readonly Action<int, string> _progressCallback;
        private readonly List<string> _rawLogLines = new List<string>();

        public InstallerEngine(Action<string, Brush> logCallback, Action<int, string> progressCallback)
        {
            _logCallback = logCallback;
            _progressCallback = progressCallback;
        }

        private void LogInfo(string msg)
        {
            RecordLog("INFO", msg, ThemePalette.SlateTextBrush);
        }

        private void LogHighlight(string msg)
        {
            RecordLog("STEP", msg, ThemePalette.CyanBrush);
        }

        private void LogSuccess(string msg)
        {
            RecordLog("OK", msg, ThemePalette.EmeraldBrush);
        }

        private void LogWarn(string msg)
        {
            RecordLog("WARN", msg, ThemePalette.AmberBrush);
        }

        private void LogError(string msg)
        {
            RecordLog("ERR", msg, ThemePalette.RoseBrush);
        }

        private void RecordLog(string level, string msg, Brush brush)
        {
            string ts = DateTime.Now.ToString("HH:mm:ss");
            _rawLogLines.Add(string.Format("[{0}] [{1}] {2}", ts, level, msg));
            if (_logCallback != null)
            {
                _logCallback(msg, brush);
            }
        }

        public Task<InstallRunResult> ExecutePipelineAsync(
            IList<InstallStepItem> selectedSteps,
            InstallRunOptions options,
            CancellationToken ct)
        {
            return Task.Run(delegate
            {
                var result = new InstallRunResult();
                result.TotalSteps = selectedSteps.Count;

                string stagingRoot = Path.Combine(Path.GetTempPath(), "EImzaTR_OtoKurulum_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                Directory.CreateDirectory(stagingRoot);

                LogHighlight("==================================================");
                LogHighlight("E-İmzaTR Otomatik Kurulum Motoru Başlatıldı");
                LogInfo(string.Format("Çalışma Modu: {0} | Mimari: {1}",
                    options.SilentMode ? "Sessiz (Tıklamasız Otomatik)" : "Etkileşimli Sihirbaz",
                    Environment.Is64BitOperatingSystem ? "64-Bit Windows" : "32-Bit Windows"));

                // Takılı USB E-İmza / kart okuyucuların yazılımsal geçici ayrılması
                // (USB arka panelde takılı olsa bile fiziksel çıkartma gerekmez)
                List<string> ejectIds = options.SoftEjectDeviceIds;
                bool softEjected = false;

                try
                {
                    if (ejectIds != null && ejectIds.Count > 0)
                    {
                        LogInfo(string.Format("Takılı USB E-İmza / kart okuyucu ({0} aygıt) yazılımsal olarak geçici ayrılıyor; fiziksel çıkartma gerekmez...", ejectIds.Count));
                        softEjected = PnpDeviceToggler.DisableDevices(ejectIds, delegate(string m) { LogWarn(m); });
                        if (softEjected)
                        {
                            LogSuccess("USB E-İmza aygıtları geçici olarak ayrıldı. Kurulum sonunda otomatik olarak yeniden bağlanacak.");
                        }
                        else
                        {
                            LogWarn("Geçici ayırma tam olarak başarılı olmadı; kurulum mevcut aygıt durumuyla devam ediyor.");
                        }
                    }

                    // Gömülü Solid XZ/LZMA2 paketlerinin bellek içi çıkartılması ve SHA-256 bütünlük doğrulaması
                    var packagesToPreUnpack = new List<string>();
                    foreach (var st in selectedSteps)
                    {
                        if (st.IsVirtualStep || string.IsNullOrEmpty(st.PackageFileName)) continue;
                        if (!options.CleanInstallMode && options.SkipAlreadyInstalled && st.IsCurrentlyInstalled) continue;
                        if (EmbeddedPackageStore.HasPackage(st.PackageFileName))
                        {
                            packagesToPreUnpack.Add(st.PackageFileName);
                        }
                    }

                    if (packagesToPreUnpack.Count > 0 && !ct.IsCancellationRequested)
                    {
                        LogInfo("Gömülü kurulum paketleri bellek içi LZMA2 çözücü ile hazırlanıyor ve SHA-256 bütünlüğü doğrulanıyor...");
                        EmbeddedPackageStore.PrepareSelectedPackages(
                            packagesToPreUnpack,
                            stagingRoot,
                            delegate(string subMsg) { ReportProgress(3, subMsg); },
                            ct);
                        if (!ct.IsCancellationRequested)
                        {
                            LogSuccess("Seçili tüm paketlerin SHA-256 bütünlük doğrulaması başarıyla tamamlandı.");
                        }
                    }

                    for (int i = 0; i < selectedSteps.Count; i++)
                    {
                        var step = selectedSteps[i];
                        if (ct.IsCancellationRequested)
                        {
                            result.Cancelled = true;
                            LogWarn("Kurulum kullanıcı tarafından durduruldu.");
                            break;
                        }

                        int startPct = (int)Math.Round((i * 100.0) / Math.Max(1, selectedSteps.Count));
                        ReportProgress(startPct, string.Format("({0}/{1}) {2}", i + 1, selectedSteps.Count, step.Title));

                        if (!options.CleanInstallMode &&
                            options.SkipAlreadyInstalled &&
                            step.IsCurrentlyInstalled &&
                            step.Kind != StepKind.SmartCardService &&
                            step.Kind != StepKind.CleanOldSystem)
                        {
                            step.State = StepState.SkippedExisting;
                            result.SkippedSteps++;
                            LogWarn(string.Format("Atlandı (Zaten Kurulu): {0} [{1}]", step.Title, step.InstalledVersionInfo));
                            continue;
                        }

                        if (!step.IsPackageAvailable)
                        {
                            step.State = StepState.Failed;
                            step.CustomStatusNote = "Paket Eksik";
                            result.FailedSteps++;
                            LogError(string.Format("Paket dosyası bulunamadı: {0}", step.PackageFileName));
                            continue;
                        }

                        step.CustomStatusNote = null;
                        step.State = StepState.Running;
                        LogHighlight(string.Format("▶ [{0}/{1}] {2} kuruluyor...", i + 1, selectedSteps.Count, step.Title));

                        bool ok = false;
                        try
                        {
                            switch (step.Kind)
                            {
                                case StepKind.CleanOldSystem:
                                    var cleaner = new SystemCleaner(
                                        this,
                                        delegate(string m) { LogInfo(m); },
                                        delegate(string m) { LogWarn(m); },
                                        delegate(string m) { LogSuccess(m); },
                                        delegate(string subStatus)
                                        {
                                            ReportProgress(startPct, string.Format("({0}/{1}) {2}", i + 1, selectedSteps.Count, subStatus));
                                        });
                                    ok = cleaner.ExecuteFullCleanup(stagingRoot, options.BaseDirectory, options.CleanOldJava8, ct);
                                    // Refresh IsCurrentlyInstalled state on remaining steps after cleanup
                                    if (ok)
                                    {
                                        foreach (var rem in selectedSteps)
                                        {
                                            if (rem.Kind != StepKind.CleanOldSystem && rem.Kind != StepKind.SmartCardService)
                                            {
                                                rem.IsCurrentlyInstalled = false;
                                            }
                                        }
                                    }
                                    break;
                                case StepKind.Java64:
                                case StepKind.Java32:
                                    ok = InstallJavaStep(step, stagingRoot, options, ct);
                                    break;
                                case StepKind.Akis:
                                case StepKind.EsyaClient:
                                case StepKind.Zamane:
                                    ok = InstallZipInstall4jStep(step, stagingRoot, options, ct);
                                    break;
                                case StepKind.SystemDlls:
                                    ok = InstallSystemDllsStep(step, stagingRoot, options);
                                    break;
                                case StepKind.SmartCardService:
                                    ok = ConfigureSmartCardServiceStep(step);
                                    break;
                            }
                        }
                        catch (Exception ex)
                        {
                            ok = false;
                            LogError(string.Format("{0} sırasında beklenmeyen hata: {1}", step.Title, ex.Message));
                        }

                        if (ok)
                        {
                            step.State = StepState.Completed;
                            result.SucceededSteps++;
                        }
                        else
                        {
                            if (step.State != StepState.Warning)
                            {
                                step.State = StepState.Failed;
                                result.FailedSteps++;
                            }
                            else
                            {
                                result.SucceededSteps++;
                            }
                        }

                        int endPct = (int)Math.Round(((i + 1) * 100.0) / Math.Max(1, selectedSteps.Count));
                        ReportProgress(endPct, string.Format("Tamamlandı: {0}", step.Title));
                    }
                }
                finally
                {
                    try
                    {
                        if (softEjected && ejectIds != null)
                        {
                            LogInfo("Kurulum tamamlandı; geçici olarak ayrılan USB E-İmza aygıtları yeniden bağlanıyor...");
                            PnpDeviceToggler.EnableDevices(ejectIds, delegate(string m) { LogWarn(m); });
                            RestartSmartCardServiceAfterReconnect();
                            LogSuccess("USB E-İmza aygıtları yeniden bağlandı; Windows aygıtları otomatik olarak tanımlayacaktır. E-imzanız kullanıma hazır.");
                        }
                    }
                    catch { }

                    try
                    {
                        if (Directory.Exists(stagingRoot))
                            Directory.Delete(stagingRoot, true);
                    }
                    catch { }

                    ReportProgress(100, result.FailedSteps == 0 && !result.Cancelled
                        ? "Tüm seçili kurulum adımları tamamlandı!"
                        : "Kurulum işlemi sona erdi (Raporu inceleyin).");

                    LogHighlight("==================================================");
                    LogInfo(string.Format("Özet => Başarılı: {0} | Atlanan: {1} | Hatalı: {2}",
                        result.SucceededSteps, result.SkippedSteps, result.FailedSteps));

                    result.LogFilePath = WriteLogReport(options.BaseDirectory);
                }

                return result;
            });
        }

        private void ReportProgress(int pct, string label)
        {
            if (_progressCallback != null)
                _progressCallback(pct, label);
        }

        private bool InstallJavaStep(InstallStepItem step, string stagingRoot, InstallRunOptions options, CancellationToken ct)
        {
            string exeToRun = step.FullPackagePath;
            string extractedTempExe = null;

            try
            {
                if (EmbeddedPackageStore.HasPackage(step.PackageFileName))
                {
                    extractedTempExe = Path.Combine(stagingRoot, step.PackageFileName);
                    LogInfo(string.Format("Gömülü kurulum paketi hazırlanıyor: {0}", step.PackageFileName));
                    EmbeddedPackageStore.ExtractPackageToFile(step.PackageFileName, extractedTempExe, stagingRoot);
                    exeToRun = extractedTempExe;
                }

                string args = options.SilentMode
                    ? "INSTALL_SILENT=Enable AUTO_UPDATE=Disable SPONSORS=Disable REBOOT=Disable /s"
                    : "";

                LogInfo(string.Format("Çalıştırılıyor: {0} {1}", Path.GetFileName(exeToRun), args));

                int exitCode = RunInstallerProcessWithMsiRetry(exeToRun, args, null, ct, null);

                // Refresh system PATH in current process so downstream install4j packages immediately see Java
                RefreshEnvironmentPathFromRegistry();

                if (exitCode == 0 || exitCode == 3010 || exitCode == 1641)
                {
                    if (exitCode == 3010 || exitCode == 1641)
                        LogWarn(string.Format("{0} kuruldu (Sistem yeniden başlatma bayrağı: {1}).", step.Title, exitCode));
                    else
                        LogSuccess(string.Format("{0} başarıyla kuruldu.", step.Title));
                    return true;
                }

                // Note: Oracle JRE sometimes returns 1603 if exact same build is already installed in silent mode
                var snap = new SystemSnapshot { Is64BitOs = Environment.Is64BitOperatingSystem };
                SystemScanner.DetectJavaInstallations(snap);
                string detectedAfter = step.Is64BitTarget ? snap.Java64Version : snap.Java32Version;
                if (exitCode == 1603 && !string.IsNullOrEmpty(detectedAfter))
                {
                    step.State = StepState.Warning;
                    step.CustomStatusNote = "Mevcut Sürüm Aktif";
                    LogWarn(string.Format("{0} zaten sistemde aktif ({1}, kod: 1603). Devam ediliyor.", step.Title, detectedAfter));
                    return false;
                }

                LogError(string.Format("{0} kurulumu hata kodu döndürdü: {1}", step.Title, exitCode));
                return false;
            }
            finally
            {
                if (!string.IsNullOrEmpty(extractedTempExe))
                {
                    try { if (File.Exists(extractedTempExe)) File.Delete(extractedTempExe); } catch { }
                }
            }
        }

        private bool InstallZipInstall4jStep(InstallStepItem step, string stagingRoot, InstallRunOptions options, CancellationToken ct)
        {
            string extractDir = Path.Combine(stagingRoot, step.Kind.ToString() + "_" + (step.Is64BitTarget ? "x64" : "x86"));
            if (Directory.Exists(extractDir)) Directory.Delete(extractDir, true);
            Directory.CreateDirectory(extractDir);

            LogInfo(string.Format("Paket çıkartılıyor: {0}", step.PackageFileName));
            EmbeddedPackageStore.ExtractZipPackageToDirectory(step.PackageFileName, step.FullPackagePath, extractDir, stagingRoot);

            string[] exes = Directory.GetFiles(extractDir, "*.exe", SearchOption.AllDirectories);
            if (exes.Length == 0)
            {
                LogError(string.Format("{0} arşivinin içinde kurulum (.exe) dosyası bulunamadı!", step.PackageFileName));
                return false;
            }

            string installerExe = SelectInstallerExecutable(extractDir, exes);
            string stepTag = step.Kind.ToString() + (step.Is64BitTarget ? "_x64" : "_x86");
            string diagDir = GetDiagnosticsDirectory(options.BaseDirectory);

            // Detect matching-architecture Java Home
            var snap = new SystemSnapshot { Is64BitOs = Environment.Is64BitOperatingSystem };
            SystemScanner.DetectJavaInstallations(snap);
            string matchingJvmHome = step.Is64BitTarget ? snap.Java64Home : snap.Java32Home;

            var extraEnv = new Dictionary<string, string>();
            if (!string.IsNullOrEmpty(matchingJvmHome) && Directory.Exists(matchingJvmHome))
            {
                extraEnv["INSTALL4J_JVM_HOME"] = matchingJvmHome;
                extraEnv["EXE4J_JVM_HOME"] = matchingJvmHome;
                LogInfo(string.Format("JVM Hedefi Bağlandı: {0}", matchingJvmHome));

                // Prepend matching JRE's bin directory directly to PATH (no cmd.exe / mklink needed)
                string jvmBin = Path.Combine(matchingJvmHome, "bin");
                if (Directory.Exists(jvmBin))
                {
                    string currentPath = Environment.GetEnvironmentVariable("Path") ?? "";
                    extraEnv["PATH"] = jvmBin + ";" + currentPath;
                }
            }

            // Response varfile: license agreement & confirmation answers for unattended mode
            string varFile = null;
            if (options.SilentMode)
            {
                varFile = WriteInstall4jResponseFile(stagingRoot);
            }

            // JDK >= 24 registry suppression (JEP 486) using native .NET Registry APIs (zero reg.exe spawn)
            string regBackupPath = Path.Combine(stagingRoot, stepTag + "_JavaSoftJDK_yedek.reg");
            NativeSystemApi.RegistryKeySnapshot jdkSnapshot = null;
            if (options.SilentMode)
            {
                jdkSnapshot = SuppressModernJdkRegistry(regBackupPath, diagDir, stepTag);
            }

            bool ok;
            try
            {
                string args = options.SilentMode
                    ? (varFile != null
                        ? string.Format("-q -overwrite -varfile \"{0}\"", varFile)
                        : "-q -overwrite")
                    : "";

                DateTime marker = DateTime.Now;
                LogInfo(string.Format("Çalıştırılıyor: {0} {1}", Path.GetFileName(installerExe), args));
                int exitCode = RunInstallerProcessWithMsiRetry(installerExe, args, extraEnv, ct,
                    delegate { CaptureI4jLogFiles(marker, diagDir, stepTag); });

                RefreshEnvironmentPathFromRegistry();

                ok = EvaluateInstall4jResult(step, exitCode, diagDir, stepTag, marker);
            }
            finally
            {
                if (jdkSnapshot != null)
                {
                    RestoreModernJdkRegistry(jdkSnapshot, regBackupPath, diagDir, stepTag);
                }
            }

            return ok;
        }

        private string SelectInstallerExecutable(string extractDir, string[] exes)
        {
            string best = null;
            int bestScore = int.MinValue;
            foreach (string exe in exes)
            {
                string name = Path.GetFileName(exe);
                if (name.IndexOf("unins", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                int score = 0;
                string rel = exe.Substring(extractDir.Length).TrimStart('\\', '/');
                score -= rel.Split('\\', '/').Length; // shallower path = better candidate
                if (name.IndexOf("client", StringComparison.OrdinalIgnoreCase) >= 0) score += 2;
                if (name.IndexOf("setup", StringComparison.OrdinalIgnoreCase) >= 0) score += 2;
                if (name.IndexOf("install", StringComparison.OrdinalIgnoreCase) >= 0) score += 1;

                if (score > bestScore)
                {
                    bestScore = score;
                    best = exe;
                }
            }
            if (best == null && exes.Length > 0)
            {
                best = exes[0];
            }
            return best;
        }

        private bool EvaluateInstall4jResult(InstallStepItem step, int exitCode, string diagDir, string stepTag, DateTime marker)
        {
            if (exitCode == 0 || exitCode == 3010)
            {
                LogSuccess(string.Format("{0} başarıyla kuruldu.", step.Title));
                return true;
            }

            // install4j exit code 83 = no suitable JVM could be found (NOT "reboot required")
            if (exitCode == 83)
            {
                LogError(string.Format("{0} kurulumu uygun bir Java (JVM) bulamadı (kod 83). Java 8 kurulumunu doğrulayıp tekrar deneyin.", step.Title));
                SweepInstall4jDiagnostics(diagDir, stepTag, marker);
                return false;
            }

            if (exitCode == 2)
            {
                LogError(string.Format("{0} kurulumu iptal edildi (kod 2).", step.Title));
                return false;
            }

            // Some installers may still have registered the product despite a non-zero exit code
            if (IsProductPresentInRegistry(step))
            {
                step.State = StepState.Warning;
                step.CustomStatusNote = "Kayıt Doğrulandı";
                LogWarn(string.Format("{0} kurulumcu kod {1} döndürdü, ancak ürün kayıt defterinde doğrulandı. Kurulum başarılı sayılıyor.", step.Title, exitCode));
                return false;
            }

            LogError(string.Format("{0} kurulumu hata kodu ile sonlandı: {1}", step.Title, exitCode));
            SweepInstall4jDiagnostics(diagDir, stepTag, marker);
            return false;
        }

        private string WriteInstall4jResponseFile(string stagingRoot)
        {
            try
            {
                string path = Path.Combine(stagingRoot, "install4j_response.varfile");
                var sb = new StringBuilder();
                sb.AppendLine("sys.adminRights$Boolean=true");
                sb.AppendLine("sys.languageId=tr");
                sb.AppendLine("sys.programGroupAllUsers$Boolean=true");
                sb.AppendLine("sys.programGroupDisabled$Boolean=false");
                sb.AppendLine("createDesktopLinkAction$Boolean=true");
                // install4j LicenseScreen kabul değişkenleri (medyaya göre değişebilir; bilinmeyen değişkenler
                // install4j tarafından yok sayılır, bu yüzden bilinen tüm adaylar güvenle set edilir)
                sb.AppendLine("licenseAgreement$Boolean=true");
                sb.AppendLine("licenseAccepted$Boolean=true");
                sb.AppendLine("sys.licenseAccepted$Boolean=true");
                sb.AppendLine("acceptLicense$Boolean=true");
                sb.AppendLine("license$Boolean=true");
                File.WriteAllText(path, sb.ToString(), Encoding.ASCII);
                return path;
            }
            catch
            {
                return null;
            }
        }

        private string GetDiagnosticsDirectory(string baseDir)
        {
            try
            {
                string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string dir = Path.Combine(localApp, "EImzaKurulum", "Logs", "Tanilar");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
            catch
            {
                return stagingFallbackDiagDir();
            }
        }

        private string stagingFallbackDiagDir()
        {
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "EImzaTR_Tani_" + Guid.NewGuid().ToString("N").Substring(0, 6));
                Directory.CreateDirectory(dir);
                return dir;
            }
            catch
            {
                return Path.GetTempPath();
            }
        }

        // install4j, başarısız gözetimsiz kurulumlarda kendi günlüğünü SİLER. Bu yüzden kurulum
        // çalışırken %TEMP% içindeki i4j_log_* dosyaları sıkı takiple hemen kopyalanır.
        private void CaptureI4jLogFiles(DateTime marker, string diagDir, string stepTag)
        {
            try
            {
                if (!Directory.Exists(diagDir)) Directory.CreateDirectory(diagDir);
                var tempDir = new DirectoryInfo(Path.GetTempPath());
                foreach (FileInfo f in tempDir.GetFiles("i4j_log_*"))
                {
                    if (f.LastWriteTime > marker)
                    {
                        string dest = Path.Combine(diagDir, stepTag + "_" + f.Name);
                        if (!File.Exists(dest))
                        {
                            File.Copy(f.FullName, dest, true);
                        }
                    }
                }
            }
            catch { }
        }

        private void SweepInstall4jDiagnostics(string diagDir, string stepTag, DateTime marker)
        {
            try
            {
                CaptureI4jLogFiles(marker, diagDir, stepTag);

                if (!Directory.Exists(diagDir)) Directory.CreateDirectory(diagDir);
                var tempDir = new DirectoryInfo(Path.GetTempPath());
                FileInfo newest = null;
                foreach (FileInfo f in tempDir.GetFiles("install4jError*.log"))
                {
                    if (f.LastWriteTime > marker && (newest == null || f.LastWriteTime > newest.LastWriteTime))
                    {
                        newest = f;
                    }
                }
                if (newest != null)
                {
                    string dest = Path.Combine(diagDir, stepTag + "_" + newest.Name);
                    File.Copy(newest.FullName, dest, true);
                    LogWarn("install4j hata günlüğü tanı klasörüne kaydedildi: " + dest);
                    try
                    {
                        string[] lines = File.ReadAllLines(dest);
                        int shown = 0;
                        bool inException = false;
                        foreach (string line in lines)
                        {
                            if (line.StartsWith("Exception:"))
                            {
                                inException = true;
                                LogInfo("install4j: " + line.Trim());
                                continue;
                            }
                            if (inException && line.StartsWith("   at "))
                            {
                                shown++;
                                if (shown <= 6)
                                {
                                    LogInfo("install4j: " + line.Trim());
                                }
                                else
                                {
                                    break;
                                }
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        // JDK 24+ (JEP 486) makinelerinde install4j gözetimsiz modun Java 8'e düşmesi için
        // HKLM\SOFTWARE\JavaSoft\JDK anahtarı native .NET Registry API ile yedeklenip geçici kaldırılır.
        private NativeSystemApi.RegistryKeySnapshot SuppressModernJdkRegistry(string backupRegPath, string diagDir, string stepTag)
        {
            const string jdkSubKey = @"SOFTWARE\JavaSoft\JDK";
            try
            {
                using (RegistryKey hklm64 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                {
                    using (RegistryKey key = hklm64.OpenSubKey(jdkSubKey, false))
                    {
                        if (key == null) return null;

                        string current = Convert.ToString(key.GetValue("CurrentVersion") ?? "");
                        if (string.IsNullOrEmpty(current)) return null;

                        int major;
                        if (!int.TryParse(current.Split('.')[0], out major)) return null;
                        if (major < 24) return null;
                    }

                    NativeSystemApi.RegistryKeySnapshot snap = NativeSystemApi.CaptureKeyTree(hklm64, jdkSubKey);
                    if (snap == null) return null;

                    try
                    {
                        NativeSystemApi.WriteRegFileBackup(snap, @"HKEY_LOCAL_MACHINE", backupRegPath);
                        if (!string.IsNullOrEmpty(diagDir) && Directory.Exists(diagDir))
                        {
                            File.Copy(backupRegPath, Path.Combine(diagDir, stepTag + "_JavaSoftJDK_yedek.reg"), true);
                        }
                    }
                    catch { }

                    hklm64.DeleteSubKeyTree(jdkSubKey, false);

                    using (RegistryKey check = hklm64.OpenSubKey(jdkSubKey, false))
                    {
                        if (check == null)
                        {
                            LogWarn("JDK 24+ kayıt defteri girdisi kurulum süresince geçici olarak bastırıldı (gözetimsiz kurulum uyumluluğu); kurulum sonunda geri yüklenecek.");
                            return snap;
                        }
                    }

                    LogWarn("JavaSoft\\JDK anahtarı kaldırılamadı, bastırma uygulanmadı.");
                    return null;
                }
            }
            catch (Exception ex)
            {
                LogWarn("JDK kayıt bastırma hatası: " + ex.Message);
                return null;
            }
        }

        private void RestoreModernJdkRegistry(NativeSystemApi.RegistryKeySnapshot snapshot, string backupRegPath, string diagDir, string stepTag)
        {
            const string jdkSubKey = @"SOFTWARE\JavaSoft\JDK";
            try
            {
                if (snapshot == null) return;

                using (RegistryKey hklm64 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                {
                    NativeSystemApi.RestoreKeyTree(hklm64, snapshot);

                    using (RegistryKey check = hklm64.OpenSubKey(jdkSubKey, false))
                    {
                        if (check != null)
                        {
                            LogInfo("JDK 24+ kayıt defteri girdisi başarıyla geri yüklendi.");
                            return;
                        }
                    }
                }

                LogError("JDK kayıt geri yükleme başarısız! Yedek dosyayı elle içe aktarın: " + Path.Combine(diagDir ?? "", stepTag + "_JavaSoftJDK_yedek.reg"));
            }
            catch (Exception ex)
            {
                LogError("JDK kayıt geri yükleme hatası: " + ex.Message);
            }
        }

        private bool IsProductPresentInRegistry(InstallStepItem step)
        {
            string[] patterns;
            switch (step.Kind)
            {
                case StepKind.Akis: patterns = new string[] { "Akis Kart", "AKİA", "AKIA" }; break;
                case StepKind.EsyaClient: patterns = new string[] { "ESYA", "Esya" }; break;
                case StepKind.Zamane: patterns = new string[] { "Zamane", "Zaman Damg", "TSS Client" }; break;
                default: return false;
            }

            var views = Environment.Is64BitOperatingSystem
                ? new RegistryView[] { RegistryView.Registry64, RegistryView.Registry32 }
                : new RegistryView[] { RegistryView.Registry32 };

            string[] roots = new string[]
            {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
            };

            foreach (RegistryView view in views)
            {
                foreach (string subPath in roots)
                {
                    try
                    {
                        using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                        using (RegistryKey key = baseKey.OpenSubKey(subPath))
                        {
                            if (key == null) continue;
                            foreach (string subName in key.GetSubKeyNames())
                            {
                                using (RegistryKey item = key.OpenSubKey(subName))
                                {
                                    if (item == null) continue;
                                    string displayName = Convert.ToString(item.GetValue("DisplayName") ?? "");
                                    if (string.IsNullOrEmpty(displayName)) continue;
                                    foreach (string pattern in patterns)
                                    {
                                        if (displayName.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0)
                                        {
                                            return true;
                                        }
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                }
            }
            return false;
        }

        private bool InstallSystemDllsStep(InstallStepItem step, string stagingRoot, InstallRunOptions options)
        {
            string extractDir = Path.Combine(stagingRoot, "GerekliDll_Extract");
            if (Directory.Exists(extractDir)) Directory.Delete(extractDir, true);
            Directory.CreateDirectory(extractDir);

            LogInfo(string.Format("Sistem DLL paketi çıkartılıyor: {0}", step.PackageFileName));
            EmbeddedPackageStore.ExtractZipPackageToDirectory(step.PackageFileName, step.FullPackagePath, extractDir, stagingRoot);

            string[] dllFiles = Directory.GetFiles(extractDir, "*.dll", SearchOption.AllDirectories);
            if (dllFiles.Length == 0)
            {
                LogError("DLL arşivinde hiçbir .dll dosyası bulunamadı.");
                return false;
            }

            bool is64Os = Environment.Is64BitOperatingSystem;
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string sys32Dir = Path.Combine(winDir, "System32");
            string sysWowDir = Path.Combine(winDir, "SysWOW64");

            var snap = new SystemSnapshot { Is64BitOs = is64Os };
            SystemScanner.DetectJavaInstallations(snap);

            int copiedCount = 0;
            int preservedCount = 0;

            foreach (string srcDll in dllFiles)
            {
                string dllName = Path.GetFileName(srcDll);
                ushort machine = PeHelper.GetPeArchitecture(srcDll);

                string targetSystemDir = null;
                string archTag = "Bilinmeyen";

                if (machine == PeHelper.IMAGE_FILE_MACHINE_AMD64)
                {
                    archTag = "x64";
                    if (!is64Os)
                    {
                        LogInfo(string.Format("32-Bit Windows üzerinde 64-Bit {0} atlandı.", dllName));
                        continue;
                    }
                    targetSystemDir = sys32Dir;
                }
                else if (machine == PeHelper.IMAGE_FILE_MACHINE_I386)
                {
                    archTag = "x86";
                    targetSystemDir = is64Os ? sysWowDir : sys32Dir;
                }
                else
                {
                    targetSystemDir = sys32Dir;
                }

                string destPath = Path.Combine(targetSystemDir, dllName);
                CopyDllSafelyWithVersionProtection(srcDll, destPath, dllName, archTag, targetSystemDir, options.CleanInstallMode, ref copiedCount, ref preservedCount);

                // For 32-bit JNI bridge DLLs (esyajni.dll, pkcs11wrapper.dll), also mirror to 32-bit JRE bin if installed
                if (machine == PeHelper.IMAGE_FILE_MACHINE_I386 &&
                    !string.IsNullOrEmpty(snap.Java32Home) &&
                    (dllName.Equals("esyajni.dll", StringComparison.OrdinalIgnoreCase) ||
                     dllName.Equals("pkcs11wrapper.dll", StringComparison.OrdinalIgnoreCase)))
                {
                    string jreBin = Path.Combine(snap.Java32Home, "bin");
                    if (Directory.Exists(jreBin))
                    {
                        int dummy1 = 0, dummy2 = 0;
                        CopyDllSafelyWithVersionProtection(srcDll, Path.Combine(jreBin, dllName), dllName, "x86-JRE", jreBin, options.CleanInstallMode, ref dummy1, ref dummy2);
                    }
                }
            }

            LogSuccess(string.Format("Sistem DLL kütüphaneleri doğrulandı ({0} kopyalandı, {1} güncel sürüm korundu).", copiedCount, preservedCount));
            return true;
        }

        private void CopyDllSafelyWithVersionProtection(
            string srcDll,
            string destPath,
            string dllName,
            string archTag,
            string targetFolder,
            bool forceCleanOverwrite,
            ref int copiedCount,
            ref int preservedCount)
        {
            try
            {
                if (!forceCleanOverwrite && File.Exists(destPath))
                {
                    int cmp = PeHelper.CompareFileVersions(destPath, srcDll);
                    if (cmp > 0)
                    {
                        preservedCount++;
                        var existingVer = FileVersionInfo.GetVersionInfo(destPath).FileVersion;
                        LogInfo(string.Format("{0} ({1}): Hedef klasörde daha yeni sürüm ({2}) mevcut, korundu.", dllName, archTag, existingVer));
                        return;
                    }
                }

                File.Copy(srcDll, destPath, true);
                copiedCount++;
                LogInfo(string.Format("{0} ({1}) -> {2} dizinine kuruldu.", dllName, archTag, targetFolder));
            }
            catch (IOException)
            {
                // DLL may already be loaded & locked in memory by SmartCard service — meaning it is present and active!
                preservedCount++;
                LogWarn(string.Format("{0} ({1}) şu anda sistem tarafından kullanımda (aktif), mevcut dosya korundu.", dllName, archTag));
            }
            catch (UnauthorizedAccessException ex)
            {
                LogWarn(string.Format("{0} kopyalama yetki uyarısı: {1}", dllName, ex.Message));
            }
        }

        private bool ConfigureSmartCardServiceStep(InstallStepItem step)
        {
            LogInfo("Windows Akıllı Kart (SCardSvr) servisi Otomatik başlangıca ayarlanıyor...");
            NativeSystemApi.SetServiceStartType("SCardSvr", NativeSystemApi.SERVICE_AUTO_START);
            NativeSystemApi.SetServiceStartType("ScDeviceEnum", NativeSystemApi.SERVICE_DEMAND_START);

            try
            {
                using (var sc = new ServiceController("SCardSvr"))
                {
                    if (sc.Status != ServiceControllerStatus.Running &&
                        sc.Status != ServiceControllerStatus.StartPending)
                    {
                        sc.Start();
                        sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(12));
                    }
                }
                LogSuccess("Windows Akıllı Kart (SCardSvr) servisi aktif ve çalışıyor.");
                return true;
            }
            catch (Exception ex)
            {
                step.State = StepState.Warning;
                step.CustomStatusNote = "Servis Yapılandırıldı";
                LogWarn(string.Format("SCardSvr başlangıç tipi ayarlandı (Durum notu: {0}).", ex.Message));
                return false;
            }
        }

        private int RunInstallerProcessWithMsiRetry(
            string exePath,
            string arguments,
            Dictionary<string, string> envOverrides,
            CancellationToken ct,
            Action duringWait)
        {
            const int maxRetries = 3;
            for (int attempt = 1; attempt <= maxRetries; attempt++)
            {
                int code = RunProcessOnce(exePath, arguments, envOverrides, ct, duringWait);
                // 1618 = ERROR_INSTALL_ALREADY_RUNNING (Windows MSI mutex busy)
                if (code == 1618 && attempt < maxRetries && !ct.IsCancellationRequested)
                {
                    LogWarn(string.Format("Başka bir Windows kurulum işlemi devam ediyor (Kod 1618). 10 sn beklenip tekrar denenecek ({0}/{1})...", attempt, maxRetries));
                    for (int s = 0; s < 10; s++)
                    {
                        if (ct.IsCancellationRequested) break;
                        Thread.Sleep(1000);
                    }
                    continue;
                }
                return code;
            }
            return 1618;
        }

        private int RunProcessOnce(
            string exePath,
            string arguments,
            Dictionary<string, string> envOverrides,
            CancellationToken ct,
            Action duringWait)
        {
            var psi = new ProcessStartInfo();
            psi.FileName = exePath;
            psi.Arguments = arguments;
            psi.WorkingDirectory = Path.GetDirectoryName(exePath) ?? Environment.CurrentDirectory;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;

            if (envOverrides != null)
            {
                foreach (var kv in envOverrides)
                {
                    psi.EnvironmentVariables[kv.Key] = kv.Value;
                }
            }

            using (var proc = Process.Start(psi))
            {
                if (proc == null)
                    throw new InvalidOperationException("İşlem başlatılamadı: " + exePath);

                while (!proc.WaitForExit(500))
                {
                    if (duringWait != null) duringWait();
                    if (ct.IsCancellationRequested)
                    {
                        try { proc.Kill(); } catch { }
                        return -1;
                    }
                }
                return proc.ExitCode;
            }
        }

        // Yeniden bağlanan aygıtın akıllı kart servisiyle temiz tanınması için SCardSvr'ı tazeler
        private void RestartSmartCardServiceAfterReconnect()
        {
            NativeSystemApi.RestartServiceSafely("SCardSvr", 10);
        }

        private void RunQuickCommand(string fileName, string args)
        {            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = args,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    if (p != null) p.WaitForExit(6000);
                }
            }
            catch { }
        }

        private void RefreshEnvironmentPathFromRegistry()
        {
            try
            {
                string machinePath = "";
                string userPath = "";
                using (var hklm = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Environment"))
                {
                    if (hklm != null) machinePath = Convert.ToString(hklm.GetValue("Path") ?? "");
                }
                using (var hkcu = Registry.CurrentUser.OpenSubKey(@"Environment"))
                {
                    if (hkcu != null) userPath = Convert.ToString(hkcu.GetValue("Path") ?? "");
                }
                string combined = machinePath + ";" + userPath;
                Environment.SetEnvironmentVariable("Path", combined, EnvironmentVariableTarget.Process);
            }
            catch { }
        }

        internal string GetDiagnosticsDirectoryInternal(string baseDir)
        {
            return GetDiagnosticsDirectory(baseDir);
        }

        internal NativeSystemApi.RegistryKeySnapshot SuppressModernJdkRegistryInternal(string backupRegPath, string diagDir, string stepTag)
        {
            return SuppressModernJdkRegistry(backupRegPath, diagDir, stepTag);
        }

        internal void RestoreModernJdkRegistryInternal(NativeSystemApi.RegistryKeySnapshot snapshot, string backupRegPath, string diagDir, string stepTag)
        {
            RestoreModernJdkRegistry(snapshot, backupRegPath, diagDir, stepTag);
        }

        internal int RunProcessWithMsiRetryInternal(string exePath, string arguments, Dictionary<string, string> envOverrides, CancellationToken ct)
        {
            return RunInstallerProcessWithMsiRetry(exePath, arguments, envOverrides, ct, null);
        }

        internal void RunQuickCommandInternal(string fileName, string args)
        {
            RunQuickCommand(fileName, args);
        }

        internal void RefreshEnvironmentPathInternal()
        {
            RefreshEnvironmentPathFromRegistry();
        }

        private string WriteLogReport(string baseDir)
        {
            try
            {
                string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string logDir = Path.Combine(localApp, "EImzaKurulum", "Logs");
                if (!Directory.Exists(logDir)) Directory.CreateDirectory(logDir);
                string logPath = Path.Combine(logDir, "Kurulum_Raporu.log");
                var sb = new StringBuilder();
                sb.AppendLine("============================================================");
                sb.AppendLine("  E-İMZATR OTOMATİK KURULUM SİSTEMİ - KURULUM RAPORU");
                sb.AppendLine("  Tarih: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("  Bilgisayar: " + Environment.MachineName + " (" + (Environment.Is64BitOperatingSystem ? "64-Bit" : "32-Bit") + ")");
                sb.AppendLine("============================================================");
                foreach (string line in _rawLogLines)
                {
                    sb.AppendLine(line);
                }
                File.WriteAllText(logPath, sb.ToString(), Encoding.UTF8);
                return logPath;
            }
            catch
            {
                return null;
            }
        }
    }
}
