using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using Microsoft.Win32;

namespace EImzaOtoKurulum
{
    /// <summary>
    /// Windows servis yapılandırması ve kayıt defteri yedekleme/geri yükleme için
    /// harici komut satırı araçları (sc.exe, reg.exe) kullanmayan native .NET / Win32 yardımcısı.
    /// </summary>
    public static class NativeSystemApi
    {
        private const uint SC_MANAGER_CONNECT = 0x0001;
        private const uint SERVICE_CHANGE_CONFIG = 0x0002;
        private const uint DELETE = 0x00010000;
        private const uint SERVICE_NO_CHANGE = 0xFFFFFFFF;

        public const uint SERVICE_AUTO_START = 0x00000002;
        public const uint SERVICE_DEMAND_START = 0x00000003;

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenSCManagerW(string lpMachineName, string lpDatabaseName, uint dwDesiredAccess);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenServiceW(IntPtr hSCManager, string lpServiceName, uint dwDesiredAccess);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ChangeServiceConfigW(
            IntPtr hService,
            uint dwServiceType,
            uint dwStartType,
            uint dwErrorControl,
            string lpBinaryPathName,
            string lpLoadOrderGroup,
            IntPtr lpdwTagId,
            string lpDependencies,
            string lpServiceStartName,
            string lpPassword,
            string lpDisplayName);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteService(IntPtr hService);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseServiceHandle(IntPtr hSCObject);

        public static bool SetServiceStartType(string serviceName, uint startType)
        {
            IntPtr scm = IntPtr.Zero;
            IntPtr svc = IntPtr.Zero;
            try
            {
                scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
                if (scm == IntPtr.Zero) return false;

                svc = OpenServiceW(scm, serviceName, SERVICE_CHANGE_CONFIG);
                if (svc == IntPtr.Zero) return false;

                return ChangeServiceConfigW(
                    svc,
                    SERVICE_NO_CHANGE,
                    startType,
                    SERVICE_NO_CHANGE,
                    null, null, IntPtr.Zero, null, null, null, null);
            }
            catch
            {
                return false;
            }
            finally
            {
                if (svc != IntPtr.Zero) CloseServiceHandle(svc);
                if (scm != IntPtr.Zero) CloseServiceHandle(scm);
            }
        }

        public static bool DeleteWindowsService(string serviceName)
        {
            IntPtr scm = IntPtr.Zero;
            IntPtr svc = IntPtr.Zero;
            try
            {
                scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
                if (scm == IntPtr.Zero) return false;

                svc = OpenServiceW(scm, serviceName, DELETE);
                if (svc == IntPtr.Zero) return false;

                return DeleteService(svc);
            }
            catch
            {
                return false;
            }
            finally
            {
                if (svc != IntPtr.Zero) CloseServiceHandle(svc);
                if (scm != IntPtr.Zero) CloseServiceHandle(scm);
            }
        }

        public static void RestartServiceSafely(string serviceName, int waitSeconds = 10)
        {
            try
            {
                using (var sc = new ServiceController(serviceName))
                {
                    if (sc.Status == ServiceControllerStatus.Running ||
                        sc.Status == ServiceControllerStatus.StartPending)
                    {
                        sc.Stop();
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(waitSeconds));
                    }
                    sc.Start();
                    sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(waitSeconds));
                }
            }
            catch { }
        }

        public sealed class RegistryKeySnapshot
        {
            public string RelativePath;
            public List<RegistryValueSnapshot> Values = new List<RegistryValueSnapshot>();
            public List<RegistryKeySnapshot> SubKeys = new List<RegistryKeySnapshot>();
        }

        public sealed class RegistryValueSnapshot
        {
            public string Name;
            public object Value;
            public RegistryValueKind Kind;
        }

        public static RegistryKeySnapshot CaptureKeyTree(RegistryKey rootHive, string subKeyPath)
        {
            using (var key = rootHive.OpenSubKey(subKeyPath, false))
            {
                if (key == null) return null;
                return CaptureNode(key, subKeyPath);
            }
        }

        private static RegistryKeySnapshot CaptureNode(RegistryKey key, string relPath)
        {
            var snap = new RegistryKeySnapshot { RelativePath = relPath };

            foreach (string valName in key.GetValueNames())
            {
                object val = key.GetValue(valName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                RegistryValueKind kind = key.GetValueKind(valName);
                snap.Values.Add(new RegistryValueSnapshot
                {
                    Name = valName,
                    Value = val,
                    Kind = kind
                });
            }

            foreach (string subName in key.GetSubKeyNames())
            {
                using (var child = key.OpenSubKey(subName, false))
                {
                    if (child == null) continue;
                    snap.SubKeys.Add(CaptureNode(child, relPath + "\\" + subName));
                }
            }

            return snap;
        }

        public static void RestoreKeyTree(RegistryKey rootHive, RegistryKeySnapshot snapshot)
        {
            if (snapshot == null) return;

            using (var key = rootHive.CreateSubKey(snapshot.RelativePath))
            {
                if (key != null)
                {
                    foreach (var v in snapshot.Values)
                    {
                        if (v.Value != null)
                        {
                            key.SetValue(v.Name, v.Value, v.Kind);
                        }
                    }
                }
            }

            foreach (var child in snapshot.SubKeys)
            {
                RestoreKeyTree(rootHive, child);
            }
        }

        public static void WriteRegFileBackup(RegistryKeySnapshot snapshot, string fullHivePrefix, string filePath)
        {
            if (snapshot == null || string.IsNullOrEmpty(filePath)) return;

            var sb = new StringBuilder();
            sb.AppendLine("Windows Registry Editor Version 5.00");
            sb.AppendLine();
            AppendRegNode(sb, snapshot, fullHivePrefix);
            File.WriteAllText(filePath, sb.ToString(), Encoding.Unicode);
        }

        private static void AppendRegNode(StringBuilder sb, RegistryKeySnapshot node, string fullHivePrefix)
        {
            sb.AppendLine(string.Format("[{0}\\{1}]", fullHivePrefix, node.RelativePath));
            foreach (var v in node.Values)
            {
                string keyLabel = string.IsNullOrEmpty(v.Name)
                    ? "@"
                    : "\"" + EscapeRegString(v.Name) + "\"";

                if (v.Kind == RegistryValueKind.String)
                {
                    sb.AppendLine(string.Format("{0}=\"{1}\"", keyLabel, EscapeRegString(Convert.ToString(v.Value ?? ""))));
                }
                else if (v.Kind == RegistryValueKind.DWord)
                {
                    uint dw = unchecked((uint)Convert.ToInt32(v.Value ?? 0));
                    sb.AppendLine(string.Format("{0}=dword:{1:x8}", keyLabel, dw));
                }
                else if (v.Kind == RegistryValueKind.ExpandString)
                {
                    byte[] raw = Encoding.Unicode.GetBytes(Convert.ToString(v.Value ?? "") + "\0");
                    sb.AppendLine(string.Format("{0}=hex(2):{1}", keyLabel, FormatHexBytes(raw)));
                }
                else if (v.Kind == RegistryValueKind.Binary && v.Value is byte[])
                {
                    sb.AppendLine(string.Format("{0}=hex:{1}", keyLabel, FormatHexBytes((byte[])v.Value)));
                }
                else if (v.Kind == RegistryValueKind.QWord)
                {
                    byte[] raw = BitConverter.GetBytes(Convert.ToInt64(v.Value ?? 0L));
                    sb.AppendLine(string.Format("{0}=hex(b):{1}", keyLabel, FormatHexBytes(raw)));
                }
            }
            sb.AppendLine();

            foreach (var child in node.SubKeys)
            {
                AppendRegNode(sb, child, fullHivePrefix);
            }
        }

        private static string EscapeRegString(string s)
        {
            return (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private static string FormatHexBytes(byte[] data)
        {
            var sb = new StringBuilder(data.Length * 3);
            for (int i = 0; i < data.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(data[i].ToString("x2"));
            }
            return sb.ToString();
        }
    }
}
