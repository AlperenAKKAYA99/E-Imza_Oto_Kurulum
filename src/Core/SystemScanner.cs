using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Security.Principal;
using System.ServiceProcess;
using Microsoft.Win32;

namespace EImzaOtoKurulum
{
    public class SystemSnapshot
    {
        public string OsCaption { get; set; }
        public bool Is64BitOs { get; set; }
        public bool IsAdmin { get; set; }
        public bool HasSmartCardReaderPlugged { get; set; }
        public string PluggedReaderNames { get; set; }
        public string SmartCardServiceStatus { get; set; }
        public bool IsSmartCardServiceRunning { get; set; }

        public string Java64Version { get; set; }
        public string Java64Home { get; set; }
        public string Java32Version { get; set; }
        public string Java32Home { get; set; }

        public string AkisVersion { get; set; }
        public string AkiaExePath { get; set; }
        public string EsyaVersion { get; set; }
        public string ZamaneVersion { get; set; }
        public int InstalledDllCount { get; set; }
        public int ExpectedDllCount { get; set; }

        // Takılı USB E-İmza / kart okuyucu aygıtlarının PnP örnek kimlikleri
        // (yazılımsal geçici ayırma / yeniden bağlama için)
        public List<string> SmartCardDeviceIds { get; set; }
    }

    public static class SystemScanner
    {
        public static bool IsRunningAsAdministrator()
        {
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        public static string ResolvePackagePath(string baseDir, string fileName)
        {
            string direct = Path.Combine(baseDir, fileName);
            if (File.Exists(direct)) return direct;

            string[] searchRoots = new[]
            {
                Path.Combine(baseDir, "packages"),
                Directory.GetParent(baseDir) != null ? Path.Combine(Directory.GetParent(baseDir).FullName, "packages") : null
            };

            foreach (string root in searchRoots)
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                try
                {
                    string[] matches = Directory.GetFiles(root, fileName, SearchOption.AllDirectories);
                    if (matches.Length > 0) return matches[0];
                }
                catch { }
            }

            return direct;
        }

        public static SystemSnapshot ScanSystem()
        {
            var snap = new SystemSnapshot();
            snap.Is64BitOs = Environment.Is64BitOperatingSystem;
            snap.IsAdmin = IsRunningAsAdministrator();
            snap.OsCaption = GetFriendlyOsName();
            snap.SmartCardDeviceIds = new List<string>();

            DetectSmartCardReaders(snap);
            DetectSmartCardService(snap);
            DetectJavaInstallations(snap);
            DetectUninstallEntries(snap);
            DetectSystemDlls(snap);

            return snap;
        }

        private static string GetFriendlyOsName()
        {
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT Caption, BuildNumber FROM Win32_OperatingSystem"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        string cap = Convert.ToString(obj["Caption"] ?? "").Replace("Microsoft ", "").Trim();
                        if (!string.IsNullOrEmpty(cap))
                            return cap;
                    }
                }
            }
            catch { }

            return "Windows " + Environment.OSVersion.Version.ToString();
        }

        private static void DetectSmartCardReaders(SystemSnapshot snap)
        {
            var names = new List<string>();
            var deviceIds = new List<string>();
            try
            {
                using (var searcher = new ManagementObjectSearcher(
                    "SELECT Name, PNPClass, DeviceID, Status FROM Win32_PnPEntity WHERE PNPClass='SmartCardReader' OR Name LIKE '%AKIS%' OR Name LIKE '%Smart Card Reader%' OR Name LIKE '%Akilli Kart%'"))
                {
                    foreach (ManagementObject dev in searcher.Get())
                    {
                        string name = Convert.ToString(dev["Name"] ?? "").Trim();
                        string deviceId = Convert.ToString(dev["DeviceID"] ?? "").Trim();
                        string status = Convert.ToString(dev["Status"] ?? "").Trim();
                        if (string.IsNullOrEmpty(name)) continue;
                        if (name.IndexOf("Microsoft Usbccid", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("Virtual", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("Windows Hello", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("TPM", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            // Wait: Microsoft Usbccid Smartcard Reader (WUDF) IS often an actual plugged-in USB e-imza token!
                            if (name.IndexOf("Usbccid", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                string.Equals(status, "OK", StringComparison.OrdinalIgnoreCase))
                            {
                                names.Add(name);
                                if (!string.IsNullOrEmpty(deviceId)) deviceIds.Add(deviceId);
                            }
                            continue;
                        }
                        if (string.Equals(status, "OK", StringComparison.OrdinalIgnoreCase))
                        {
                            names.Add(name);
                            if (!string.IsNullOrEmpty(deviceId)) deviceIds.Add(deviceId);
                        }
                    }
                }
            }
            catch { }

            snap.HasSmartCardReaderPlugged = names.Count > 0;
            snap.PluggedReaderNames = string.Join(", ", names.ToArray());
            snap.SmartCardDeviceIds = deviceIds;
        }

        private static void DetectSmartCardService(SystemSnapshot snap)
        {
            try
            {
                using (var sc = new ServiceController("SCardSvr"))
                {
                    snap.IsSmartCardServiceRunning = (sc.Status == ServiceControllerStatus.Running);
                    snap.SmartCardServiceStatus = snap.IsSmartCardServiceRunning ? "Çalışıyor (Aktif)" : "Durdurulmuş";
                }
            }
            catch
            {
                snap.IsSmartCardServiceRunning = false;
                snap.SmartCardServiceStatus = "Yapılandırılacak";
            }
        }

        public static void DetectJavaInstallations(SystemSnapshot snap)
        {
            if (snap.Is64BitOs)
            {
                string pf64 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                string v64, h64, v32, h32;
                FindJavaInFolder(Path.Combine(pf64, "Java"), out v64, out h64);
                FindJavaInFolder(Path.Combine(pf86, "Java"), out v32, out h32);
                snap.Java64Version = v64;
                snap.Java64Home = h64;
                snap.Java32Version = v32;
                snap.Java32Home = h32;
            }
            else
            {
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string v32, h32;
                FindJavaInFolder(Path.Combine(pf, "Java"), out v32, out h32);
                snap.Java32Version = v32;
                snap.Java32Home = h32;
            }
        }

        private static void FindJavaInFolder(string javaRoot, out string bestVersion, out string bestHome)
        {
            bestVersion = null;
            bestHome = null;
            try
            {
                if (!Directory.Exists(javaRoot)) return;
                foreach (string dir in Directory.GetDirectories(javaRoot, "jre*"))
                {
                    string javaExe = Path.Combine(dir, "bin", "java.exe");
                    if (File.Exists(javaExe))
                    {
                        var fvi = FileVersionInfo.GetVersionInfo(javaExe);
                        bestVersion = !string.IsNullOrEmpty(fvi.ProductVersion) ? fvi.ProductVersion : Path.GetFileName(dir);
                        bestHome = dir;
                    }
                }
            }
            catch { }
        }

        private static void DetectUninstallEntries(SystemSnapshot snap)
        {
            var views = snap.Is64BitOs
                ? new[] { RegistryView.Registry64, RegistryView.Registry32 }
                : new[] { RegistryView.Registry32 };

            string[] roots = new[]
            {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
            };

            foreach (var view in views)
            {
                foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
                {
                    foreach (string subPath in roots)
                    {
                        try
                        {
                            using (var baseKey = RegistryKey.OpenBaseKey(hive, view))
                            using (var key = baseKey.OpenSubKey(subPath))
                            {
                                if (key == null) continue;
                                foreach (string subName in key.GetSubKeyNames())
                                {
                                    using (var item = key.OpenSubKey(subName))
                                    {
                                        if (item == null) continue;
                                        string displayName = Convert.ToString(item.GetValue("DisplayName") ?? "").Trim();
                                        if (string.IsNullOrEmpty(displayName)) continue;
                                        string displayVer = Convert.ToString(item.GetValue("DisplayVersion") ?? "").Trim();
                                        string installLoc = Convert.ToString(item.GetValue("InstallLocation") ?? "").Trim();

                                        if (displayName.IndexOf("Akis Kart", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                            displayName.IndexOf("AKİA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                            displayName.IndexOf("AKIA", StringComparison.OrdinalIgnoreCase) >= 0)
                                        {
                                            snap.AkisVersion = string.IsNullOrEmpty(displayVer) ? "Kurulu" : displayVer;
                                            if (!string.IsNullOrEmpty(installLoc))
                                            {
                                                FindAkiaExecutable(installLoc, snap);
                                            }
                                        }
                                        else if (displayName.IndexOf("ESYA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                 displayName.IndexOf("Esya", StringComparison.OrdinalIgnoreCase) >= 0)
                                        {
                                            snap.EsyaVersion = string.IsNullOrEmpty(displayVer) ? "Kurulu" : displayVer;
                                        }
                                        else if (displayName.IndexOf("Zamane", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                 displayName.IndexOf("Zaman Damg", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                 displayName.IndexOf("TSS Client", StringComparison.OrdinalIgnoreCase) >= 0)
                                        {
                                            snap.ZamaneVersion = string.IsNullOrEmpty(displayVer) ? "Kurulu" : displayVer;
                                        }
                                    }
                                }
                            }
                        }
                        catch { }
                    }
                }
            }

            // Fallback folder scan for AKIA executable shortcut/launch
            if (string.IsNullOrEmpty(snap.AkiaExePath))
            {
                string[] candidateDirs = new[]
                {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "AkisKartIzlemeAraci"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "AKIA"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "TUBITAK"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "AkisKartIzlemeAraci")
                };
                foreach (string d in candidateDirs)
                {
                    FindAkiaExecutable(d, snap);
                    if (!string.IsNullOrEmpty(snap.AkiaExePath)) break;
                }

                // Also scan Common Desktop / User Desktop for Akis shortcut
                foreach (var folder in new[] { Environment.SpecialFolder.CommonDesktopDirectory, Environment.SpecialFolder.DesktopDirectory })
                {
                    try
                    {
                        string desk = Environment.GetFolderPath(folder);
                        if (!Directory.Exists(desk)) continue;
                        foreach (var lnk in Directory.GetFiles(desk, "*Akis*.lnk"))
                        {
                            if (string.IsNullOrEmpty(snap.AkiaExePath))
                                snap.AkiaExePath = lnk;
                        }
                    }
                    catch { }
                }
            }
        }

        private static void FindAkiaExecutable(string dir, SystemSnapshot snap)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
                foreach (var exe in Directory.GetFiles(dir, "*.exe", SearchOption.AllDirectories))
                {
                    string name = Path.GetFileName(exe);
                    if (name.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (name.IndexOf("i4j", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    snap.AkiaExePath = exe;
                    return;
                }
            }
            catch { }
        }

        private static void DetectSystemDlls(SystemSnapshot snap)
        {
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string sys32 = Path.Combine(winDir, "System32");
            string sysWow = Path.Combine(winDir, "SysWOW64");

            int found = 0;
            if (snap.Is64BitOs)
            {
                snap.ExpectedDllCount = 4;
                if (File.Exists(Path.Combine(sys32, "AkisMd.dll"))) found++;
                if (File.Exists(Path.Combine(sysWow, "akisp11.dll")) || File.Exists(Path.Combine(sys32, "akisp11.dll"))) found++;
                if (File.Exists(Path.Combine(sysWow, "esyajni.dll"))) found++;
                if (File.Exists(Path.Combine(sysWow, "pkcs11wrapper.dll"))) found++;
            }
            else
            {
                snap.ExpectedDllCount = 3;
                if (File.Exists(Path.Combine(sys32, "akisp11.dll"))) found++;
                if (File.Exists(Path.Combine(sys32, "esyajni.dll"))) found++;
                if (File.Exists(Path.Combine(sys32, "pkcs11wrapper.dll"))) found++;
            }

            snap.InstalledDllCount = found;
        }
    }
}
