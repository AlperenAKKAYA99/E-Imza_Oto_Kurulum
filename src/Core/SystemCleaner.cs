using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace EImzaOtoKurulum
{
    public class UninstallTarget
    {
        public string DisplayName { get; set; }
        public string DisplayVersion { get; set; }
        public string Publisher { get; set; }
        public string InstallLocation { get; set; }
        public string UninstallString { get; set; }
        public string RegistryKeyPath { get; set; }
        public RegistryHive Hive { get; set; }
        public RegistryView View { get; set; }
        public bool IsJavaJre { get; set; }
        public int PriorityOrder { get; set; } // 1=Zamane, 2=ESYA, 3=AKIS, 4=Other E-Imza, 10=Java 8 JRE
    }

    public class SystemCleaner
    {
        private readonly InstallerEngine _engine;
        private readonly Action<string> _info;
        private readonly Action<string> _warn;
        private readonly Action<string> _ok;
        private readonly Action<string> _statusUpdate;

        public SystemCleaner(
            InstallerEngine engine,
            Action<string> infoLog,
            Action<string> warnLog,
            Action<string> okLog,
            Action<string> statusUpdate)
        {
            _engine = engine;
            _info = infoLog;
            _warn = warnLog;
            _ok = okLog;
            _statusUpdate = statusUpdate;
        }

        public bool ExecuteFullCleanup(string stagingRoot, string baseDir, bool alsoRemoveJava8Jre, CancellationToken ct)
        {
            _info("=== ESKİ E-İMZA SİSTEMİ TAM TEMİZLİK AŞAMASI BAŞLATILDI ===");

            // 1. Stop running processes & services so DLLs/JARs are unlocked
            UpdateStatus("Açık e-imza servisleri ve arka plan işlemleri kapatılıyor...");
            StopActiveEImzaProcessesAndServices();
            if (ct.IsCancellationRequested) return false;

            // 2. Discover installed E-Imza packages (and optionally Java 6/7/8 JREs, strictly excluding JDKs)
            var targets = DiscoverUninstallTargets(alsoRemoveJava8Jre);
            _info(string.Format("Kaldırılacak eski kurulum kaydı sayısı: {0}", targets.Count));

            // Prepare JVM compatibility wrapper so install4j uninstallers succeed even on machines with JDK 24+
            var snap = new SystemSnapshot { Is64BitOs = Environment.Is64BitOperatingSystem };
            SystemScanner.DetectJavaInstallations(snap);

            string diagDir = _engine.GetDiagnosticsDirectoryInternal(baseDir);
            string regBackupPath = Path.Combine(stagingRoot, "Clean_JavaSoftJDK_yedek.reg");
            NativeSystemApi.RegistryKeySnapshot jdkSnapshot = _engine.SuppressModernJdkRegistryInternal(regBackupPath, diagDir, "CleanUninstall");

            try
            {
                // Sort so Zamane, ESYA, AKIS uninstall BEFORE Java 8 JRE (install4j uninstallers need JRE 8!)
                targets.Sort(delegate(UninstallTarget a, UninstallTarget b)
                {
                    return a.PriorityOrder.CompareTo(b.PriorityOrder);
                });

                for (int i = 0; i < targets.Count; i++)
                {
                    if (ct.IsCancellationRequested) return false;
                    var t = targets[i];
                    UpdateStatus(string.Format("Eski sürüm kaldırılıyor: {0}...", t.DisplayName));
                    RunSingleUninstall(t, snap, ct);
                }
            }
            finally
            {
                if (jdkSnapshot != null)
                {
                    _engine.RestoreModernJdkRegistryInternal(jdkSnapshot, regBackupPath, diagDir, "CleanUninstall");
                }
            }

            if (ct.IsCancellationRequested) return false;

            // 3. Re-stop services/processes in case an uninstaller spawned anything
            StopActiveEImzaProcessesAndServices();

            // 4. Sweep leftover folders, orphaned ESYAClient service, and dead registry keys
            UpdateStatus("Program klasörleri ve eski servis kayıtları temizleniyor...");
            CleanLeftoverFoldersAndServices(alsoRemoveJava8Jre);

            // 5. Remove stale E-Imza DLLs from System32 / SysWOW64
            UpdateStatus("Eski sistem kütüphaneleri (System32 / SysWOW64) temizleniyor...");
            CleanStaleSystemDlls();

            // 6. Clean user-level caches (.akis, .esya, .zamane, Java deployment cache) & broken shortcuts
            UpdateStatus("Kullanıcı önbellekleri ve eski kısayollar temizleniyor...");
            CleanUserCachesAndShortcuts();

            _engine.RefreshEnvironmentPathInternal();
            _ok("Eski e-imza sistemi ve kalıntıları başarıyla temizlendi.");
            return true;
        }

        private void UpdateStatus(string text)
        {
            if (_statusUpdate != null) _statusUpdate(text);
        }

        private void StopActiveEImzaProcessesAndServices()
        {
            // Stop ESYAClient background service & Smart Card service temporarily to unlock DLLs
            foreach (string svcName in new[] { "ESYAClient", "SCardSvr" })
            {
                try
                {
                    using (var sc = new ServiceController(svcName))
                    {
                        if (sc.Status == ServiceControllerStatus.Running ||
                            sc.Status == ServiceControllerStatus.StartPending)
                        {
                            _info(string.Format("Servis durduruluyor: {0}", svcName));
                            sc.Stop();
                            sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(8));
                        }
                    }
                }
                catch { }
            }

            // Terminate known E-Imza executables
            string[] exactNames = new[]
            {
                "Akia", "akis", "akiskartizleme",
                "ESYAClient", "TrustedCertificateImporter",
                "Zamane", "Zamane  3.1.19", "tss-client"
            };

            try
            {
                foreach (Process p in Process.GetProcesses())
                {
                    try
                    {
                        string pname = p.ProcessName ?? "";
                        bool shouldKill = false;

                        foreach (string target in exactNames)
                        {
                            if (pname.Equals(target, StringComparison.OrdinalIgnoreCase) ||
                                pname.StartsWith("Zamane", StringComparison.OrdinalIgnoreCase) ||
                                pname.StartsWith("Akia", StringComparison.OrdinalIgnoreCase) ||
                                pname.StartsWith("ESYAClient", StringComparison.OrdinalIgnoreCase))
                            {
                                shouldKill = true;
                                break;
                            }
                        }

                        // Check java/javaw processes ONLY if running from Akia / ESYAClient / Zamane folders
                        if (!shouldKill &&
                            (pname.Equals("java", StringComparison.OrdinalIgnoreCase) ||
                             pname.Equals("javaw", StringComparison.OrdinalIgnoreCase) ||
                             pname.Equals("jp2launcher", StringComparison.OrdinalIgnoreCase)))
                        {
                            string path = "";
                            try { path = p.MainModule != null ? (p.MainModule.FileName ?? "") : ""; } catch { }
                            if (path.IndexOf("\\Akia\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                path.IndexOf("\\AKIS", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                path.IndexOf("\\ESYAClient\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                path.IndexOf("\\Zamane\\", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                shouldKill = true;
                            }
                        }

                        if (shouldKill && p.Id != Process.GetCurrentProcess().Id)
                        {
                            _info(string.Format("Açık uygulama kapatılıyor: {0} (PID: {1})", pname, p.Id));
                            p.Kill();
                            p.WaitForExit(4000);
                        }
                    }
                    catch { }
                    finally
                    {
                        p.Dispose();
                    }
                }
            }
            catch { }
        }

        private List<UninstallTarget> DiscoverUninstallTargets(bool includeJava8Jre)
        {
            var list = new List<UninstallTarget>();
            var seenUninstallStrings = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var views = Environment.Is64BitOperatingSystem
                ? new[] { RegistryView.Registry64, RegistryView.Registry32 }
                : new[] { RegistryView.Registry32 };

            foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
            {
                foreach (var view in views)
                {
                    try
                    {
                        using (var baseKey = RegistryKey.OpenBaseKey(hive, view))
                        using (var uninstRoot = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                        {
                            if (uninstRoot == null) continue;
                            foreach (string subName in uninstRoot.GetSubKeyNames())
                            {
                                using (var item = uninstRoot.OpenSubKey(subName))
                                {
                                    if (item == null) continue;
                                    string displayName = Convert.ToString(item.GetValue("DisplayName") ?? "").Trim();
                                    if (string.IsNullOrEmpty(displayName)) continue;

                                    string publisher = Convert.ToString(item.GetValue("Publisher") ?? "").Trim();
                                    string uninstallStr = Convert.ToString(item.GetValue("UninstallString") ?? "").Trim();
                                    string quietUninstallStr = Convert.ToString(item.GetValue("QuietUninstallString") ?? "").Trim();
                                    string installLoc = Convert.ToString(item.GetValue("InstallLocation") ?? "").Trim();
                                    string displayVer = Convert.ToString(item.GetValue("DisplayVersion") ?? "").Trim();

                                    int priority = 0;
                                    bool isJre = false;

                                    if (displayName.IndexOf("Zamane", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                        displayName.IndexOf("Zaman Damg", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                        displayName.IndexOf("TSS Client", StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        priority = 1;
                                    }
                                    else if (displayName.IndexOf("ESYA Akıllı Kart", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                             displayName.IndexOf("ESYA İstemci", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                             displayName.IndexOf("ESYAClient", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                             displayName.IndexOf("Esya Client", StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        priority = 2;
                                    }
                                    else if (displayName.IndexOf("Akis Kart", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                             displayName.IndexOf("AKİA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                             displayName.Equals("AKIA", StringComparison.OrdinalIgnoreCase) ||
                                             displayName.IndexOf("AKİS Yönetici", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                             displayName.IndexOf("Akis Minidriver", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                             displayName.IndexOf("AKIS Sürücü", StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        priority = 3;
                                    }
                                    else if (includeJava8Jre && IsSafeLegacyOracleJre(displayName, publisher))
                                    {
                                        priority = 10;
                                        isJre = true;
                                    }

                                    if (priority == 0) continue;

                                    string effectiveCmd = !string.IsNullOrEmpty(quietUninstallStr) ? quietUninstallStr : uninstallStr;
                                    if (string.IsNullOrEmpty(effectiveCmd) && subName.StartsWith("{") && subName.EndsWith("}"))
                                    {
                                        effectiveCmd = "MsiExec.exe /X" + subName;
                                    }
                                    if (string.IsNullOrEmpty(effectiveCmd)) continue;

                                    string dedupKey = displayName + "|" + effectiveCmd;
                                    if (seenUninstallStrings.Contains(dedupKey)) continue;
                                    seenUninstallStrings.Add(dedupKey);

                                    list.Add(new UninstallTarget
                                    {
                                        DisplayName = displayName,
                                        DisplayVersion = displayVer,
                                        Publisher = publisher,
                                        InstallLocation = installLoc,
                                        UninstallString = effectiveCmd,
                                        RegistryKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + subName,
                                        Hive = hive,
                                        View = view,
                                        IsJavaJre = isJre,
                                        PriorityOrder = priority
                                    });
                                }
                            }
                        }
                    }
                    catch { }
                }
            }

            return list;
        }

        private static bool IsSafeLegacyOracleJre(string displayName, string publisher)
        {
            // STRICT SAFETY GUARD: NEVER touch any JDK / Development Kit / modern Java 11+ / OpenJDK!
            string dn = displayName ?? "";
            if (dn.IndexOf("Development Kit", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (dn.IndexOf("JDK", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (dn.IndexOf("SDK", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (dn.IndexOf("OpenJDK", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (dn.IndexOf("Temurin", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (dn.IndexOf("Corretto", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (dn.IndexOf("Zulu", StringComparison.OrdinalIgnoreCase) >= 0) return false;

            if (Regex.IsMatch(dn, @"^Java\s+[678]\s+Update\b", RegexOptions.IgnoreCase))
                return true;
            if (Regex.IsMatch(dn, @"^Java\(TM\)\s+[678]\s+Update\b", RegexOptions.IgnoreCase))
                return true;
            if (dn.Equals("Java Auto Updater", StringComparison.OrdinalIgnoreCase) &&
                (publisher.IndexOf("Oracle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 publisher.IndexOf("Sun", StringComparison.OrdinalIgnoreCase) >= 0))
                return true;

            return false;
        }

        private void RunSingleUninstall(
            UninstallTarget target,
            SystemSnapshot snap,
            CancellationToken ct)
        {
            try
            {
                string raw = target.UninstallString;

                // Case 1: MSI package (MsiExec.exe /X{GUID} or /I{GUID})
                Match msiMatch = Regex.Match(raw, @"\{[0-9A-Fa-f\-]{36}\}");
                if (msiMatch.Success && raw.IndexOf("msiexec", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    string guid = msiMatch.Value;
                    string msiExe = Path.Combine(Environment.SystemDirectory, "msiexec.exe");
                    string msiArgs = string.Format("/x {0} /qn /norestart", guid);
                    _info(string.Format("MSI kaldırılıyor: {0} ({1})", target.DisplayName, guid));
                    int code = _engine.RunProcessWithMsiRetryInternal(msiExe, msiArgs, null, ct);
                    if (code == 0 || code == 3010 || code == 1605)
                        _ok(string.Format("Kaldırıldı: {0}", target.DisplayName));
                    else
                        _warn(string.Format("{0} kaldırma çıkış kodu: {1}", target.DisplayName, code));
                    return;
                }

                // Case 2: Executable uninstaller (e.g. install4j uninstall.exe / ESYAClient_uninstall.exe / uninstall-3.1.19.exe)
                string exePath;
                string existingArgs;
                SplitCommandLine(raw, out exePath, out existingArgs);

                if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
                {
                    _info(string.Format("Kaldırıcı dosyası diskte yok ({0}), yetim kayıt temizlenecek.", target.DisplayName));
                    RemoveOrphanedUninstallKey(target);
                    return;
                }

                // Determine uninstaller architecture so we bind matching 64-bit or 32-bit JRE 8 for install4j
                ushort arch = PeHelper.GetPeArchitecture(exePath);
                bool is64Exe = (arch == PeHelper.IMAGE_FILE_MACHINE_AMD64);
                string jvmHome = is64Exe ? snap.Java64Home : snap.Java32Home;

                var env = new Dictionary<string, string>();
                if (!string.IsNullOrEmpty(jvmHome) && Directory.Exists(jvmHome))
                {
                    env["INSTALL4J_JVM_HOME"] = jvmHome;
                    env["EXE4J_JVM_HOME"] = jvmHome;
                    string jvmBin = Path.Combine(jvmHome, "bin");
                    if (Directory.Exists(jvmBin))
                    {
                        string curPath = Environment.GetEnvironmentVariable("Path") ?? "";
                        env["PATH"] = jvmBin + ";" + curPath;
                    }
                }

                // Detect if install4j uninstaller (.install4j sibling directory or signature)
                string exeDir = Path.GetDirectoryName(exePath) ?? "";
                string parentDir = Directory.GetParent(exeDir) != null ? Directory.GetParent(exeDir).FullName : "";
                bool isInstall4j = Directory.Exists(Path.Combine(exeDir, ".install4j")) ||
                                   Directory.Exists(Path.Combine(parentDir, ".install4j")) ||
                                   exePath.IndexOf("ESYAClient_uninstall", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   exePath.IndexOf("Akia", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   exePath.IndexOf("Zamane", StringComparison.OrdinalIgnoreCase) >= 0;

                string silentArgs = isInstall4j
                    ? "-q"
                    : (string.IsNullOrEmpty(existingArgs) ? "/S" : existingArgs);

                _info(string.Format("Kaldırılıyor: {0} -> {1} {2}", target.DisplayName, Path.GetFileName(exePath), silentArgs));
                int exitCode = _engine.RunProcessWithMsiRetryInternal(exePath, silentArgs, env, ct);

                // install4j uninstallers sometimes spawn a background helper copy in %TEMP% and return 0/83 quickly; give 1.2s settle time
                Thread.Sleep(1200);

                if (exitCode == 0 || exitCode == 3010)
                {
                    _ok(string.Format("Kaldırıldı: {0}", target.DisplayName));
                }
                else
                {
                    _warn(string.Format("{0} kaldırıcı kod {1} döndürdü; klasör ve kayıt kalıntıları süpürülecek.", target.DisplayName, exitCode));
                }
            }
            catch (Exception ex)
            {
                _warn(string.Format("{0} kaldırılırken uyarı: {1}", target.DisplayName, ex.Message));
            }
        }

        private static void SplitCommandLine(string cmd, out string exePath, out string args)
        {
            exePath = "";
            args = "";
            if (string.IsNullOrEmpty(cmd)) return;
            string trimmed = cmd.Trim();
            if (trimmed.StartsWith("\""))
            {
                int endQuote = trimmed.IndexOf('"', 1);
                if (endQuote > 1)
                {
                    exePath = trimmed.Substring(1, endQuote - 1);
                    args = trimmed.Substring(endQuote + 1).Trim();
                    return;
                }
            }

            int exeIdx = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIdx > 0)
            {
                exePath = trimmed.Substring(0, exeIdx + 4).Trim();
                args = trimmed.Substring(exeIdx + 4).Trim();
                return;
            }

            exePath = trimmed;
        }

        private void RemoveOrphanedUninstallKey(UninstallTarget t)
        {
            try
            {
                using (var baseKey = RegistryKey.OpenBaseKey(t.Hive, t.View))
                {
                    baseKey.DeleteSubKeyTree(t.RegistryKeyPath, false);
                }
            }
            catch { }
        }

        private void CleanLeftoverFoldersAndServices(bool cleanOldJreFolders)
        {
            // Delete orphaned ESYAClient service if still registered (native advapi32 API)
            try
            {
                using (var sc = new ServiceController("ESYAClient"))
                {
                    string status = sc.Status.ToString();
                    _info("Eski ESYAClient servisi siliniyor (durum: " + status + ")...");
                }
                NativeSystemApi.DeleteWindowsService("ESYAClient");
            }
            catch { }

            string pf64 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

            var dirsToClean = new List<string>();
            foreach (string root in new[] { pf64, pf86 })
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                dirsToClean.Add(Path.Combine(root, "Akia"));
                dirsToClean.Add(Path.Combine(root, "AkisKartIzlemeAraci"));
                dirsToClean.Add(Path.Combine(root, "AKIS"));
                dirsToClean.Add(Path.Combine(root, @"TUBITAK\BILGEM\ESYAClient"));
                dirsToClean.Add(Path.Combine(root, "Zamane"));

                if (cleanOldJreFolders)
                {
                    string javaDir = Path.Combine(root, "Java");
                    if (Directory.Exists(javaDir))
                    {
                        try
                        {
                            // Strictly ONLY jre1.8* / jre1.7* / jre1.6* / jre8* — NEVER jdk*!
                            foreach (string sub in Directory.GetDirectories(javaDir, "jre*"))
                            {
                                string leaf = Path.GetFileName(sub) ?? "";
                                if (leaf.StartsWith("jre1.", StringComparison.OrdinalIgnoreCase) ||
                                    leaf.StartsWith("jre8", StringComparison.OrdinalIgnoreCase) ||
                                    leaf.StartsWith("jre7", StringComparison.OrdinalIgnoreCase) ||
                                    leaf.StartsWith("jre6", StringComparison.OrdinalIgnoreCase))
                                {
                                    dirsToClean.Add(sub);
                                }
                            }
                        }
                        catch { }
                    }
                }
            }

            foreach (string dir in dirsToClean)
            {
                TryDeleteDirectoryRecursive(dir);
            }

            // Clean empty parent TUBITAK\BILGEM if empty
            foreach (string root in new[] { pf64, pf86 })
            {
                if (string.IsNullOrEmpty(root)) continue;
                TryDeleteDirectoryIfEmpty(Path.Combine(root, @"TUBITAK\BILGEM"));
                TryDeleteDirectoryIfEmpty(Path.Combine(root, "TUBITAK"));
            }

            // Clean any remaining dead Uninstall entries whose executables are now gone
            var remaining = DiscoverUninstallTargets(cleanOldJreFolders);
            foreach (var r in remaining)
            {
                string exe, a;
                SplitCommandLine(r.UninstallString, out exe, out a);
                if (!string.IsNullOrEmpty(exe) &&
                    exe.IndexOf("msiexec", StringComparison.OrdinalIgnoreCase) < 0 &&
                    !File.Exists(exe))
                {
                    RemoveOrphanedUninstallKey(r);
                }
            }
        }

        private void CleanStaleSystemDlls()
        {
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string[] sysDirs = Environment.Is64BitOperatingSystem
                ? new[] { Path.Combine(winDir, "System32"), Path.Combine(winDir, "SysWOW64") }
                : new[] { Path.Combine(winDir, "System32") };

            string[] eimzaDlls = new[]
            {
                "AkisMd.dll",
                "akisp11.dll",
                "akis_csp.dll",
                "esyajni.dll",
                "pkcs11wrapper.dll"
            };

            int removed = 0;
            foreach (string dir in sysDirs)
            {
                if (!Directory.Exists(dir)) continue;
                foreach (string dll in eimzaDlls)
                {
                    string full = Path.Combine(dir, dll);
                    if (!File.Exists(full)) continue;
                    try
                    {
                        File.SetAttributes(full, FileAttributes.Normal);
                        File.Delete(full);
                        removed++;
                        _info(string.Format("Eski sistem DLL silindi: {0}", full));
                    }
                    catch (Exception)
                    {
                        // If locked by Winlogon/SmartCard subsystem, rename to .old_temp and schedule delete on reboot
                        try
                        {
                            string moved = full + ".old_" + Guid.NewGuid().ToString("N").Substring(0, 4);
                            File.Move(full, moved);
                            removed++;
                            _info(string.Format("Kullanımdaki eski DLL kenara alındı: {0}", Path.GetFileName(full)));
                        }
                        catch { }
                    }
                }
            }

            if (removed > 0)
            {
                _ok(string.Format("{0} adet eski sistem DLL dosyası temizlendi.", removed));
            }
        }

        private void CleanUserCachesAndShortcuts()
        {
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

            string[] cacheDirs = new[]
            {
                Path.Combine(userProfile, ".akis"),
                Path.Combine(userProfile, ".akia"),
                Path.Combine(userProfile, ".esya"),
                Path.Combine(userProfile, ".zamane"),
                Path.Combine(appData, "AKIS"),
                Path.Combine(localAppData, @"Sun\Java\Deployment\cache")
            };

            foreach (string d in cacheDirs)
            {
                TryDeleteDirectoryRecursive(d);
            }

            // Remove stale shortcuts from Common Desktop & User Desktop
            foreach (var sf in new[] { Environment.SpecialFolder.CommonDesktopDirectory, Environment.SpecialFolder.DesktopDirectory })
            {
                try
                {
                    string desk = Environment.GetFolderPath(sf);
                    if (string.IsNullOrEmpty(desk) || !Directory.Exists(desk)) continue;
                    foreach (string lnk in Directory.GetFiles(desk, "*.lnk"))
                    {
                        string name = Path.GetFileNameWithoutExtension(lnk) ?? "";
                        if (name.IndexOf("Akis", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("AKİA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("ESYA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("Zamane", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            try { File.Delete(lnk); } catch { }
                        }
                    }
                }
                catch { }
            }
        }

        private void TryDeleteDirectoryRecursive(string dirPath)
        {
            try
            {
                if (string.IsNullOrEmpty(dirPath) || !Directory.Exists(dirPath)) return;
                foreach (string file in Directory.GetFiles(dirPath, "*", SearchOption.AllDirectories))
                {
                    try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
                }
                Directory.Delete(dirPath, true);
                _info("Kalıntı klasör temizlendi: " + dirPath);
            }
            catch (Exception ex)
            {
                _warn(string.Format("Klasör kısmen temizlendi ({0}): {1}", Path.GetFileName(dirPath), ex.Message));
            }
        }

        private void TryDeleteDirectoryIfEmpty(string dirPath)
        {
            try
            {
                if (string.IsNullOrEmpty(dirPath) || !Directory.Exists(dirPath)) return;
                if (Directory.GetFiles(dirPath).Length == 0 && Directory.GetDirectories(dirPath).Length == 0)
                {
                    Directory.Delete(dirPath, false);
                }
            }
            catch { }
        }
    }
}
