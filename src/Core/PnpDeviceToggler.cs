using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace EImzaOtoKurulum
{
    /// <summary>
    /// Takılı USB E-İmza / kart okuyucu aygıtlarını doğrudan Windows Configuration Manager API
    /// (cfgmgr32.dll) ile geçici olarak devre dışı bırakır ve kurulum sonunda yeniden etkinleştirir.
    /// Harici betik / PowerShell çağrısı yapmaz.
    /// </summary>
    public static class PnpDeviceToggler
    {
        private const int CR_SUCCESS = 0;
        private const uint CM_LOCATE_DEVNODE_NORMAL = 0;
        private const uint CM_DISABLE_UI_NOT_OK = 0x00000004;

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Locate_DevNodeW(out uint pdnDevInst, string pDeviceID, uint ulFlags);

        [DllImport("cfgmgr32.dll")]
        private static extern int CM_Disable_DevNode(uint dnDevInst, uint ulFlags);

        [DllImport("cfgmgr32.dll")]
        private static extern int CM_Enable_DevNode(uint dnDevInst, uint ulFlags);

        public static bool DisableDevices(IList<string> instanceIds, Action<string> log)
        {
            return ToggleDevices(instanceIds, true, log);
        }

        public static bool EnableDevices(IList<string> instanceIds, Action<string> log)
        {
            return ToggleDevices(instanceIds, false, log);
        }

        private static bool ToggleDevices(IList<string> instanceIds, bool disable, Action<string> log)
        {
            if (instanceIds == null || instanceIds.Count == 0) return true;

            int attempted = 0;
            int succeeded = 0;

            foreach (string instanceId in instanceIds)
            {
                if (string.IsNullOrEmpty(instanceId)) continue;
                attempted++;

                try
                {
                    uint devInst;
                    int locResult = CM_Locate_DevNodeW(out devInst, instanceId, CM_LOCATE_DEVNODE_NORMAL);
                    if (locResult != CR_SUCCESS)
                    {
                        if (log != null)
                        {
                            log(string.Format("Aygıt konumu bulunamadı ({0}, kod: {1}).", instanceId, locResult));
                        }
                        continue;
                    }

                    int opResult = disable
                        ? CM_Disable_DevNode(devInst, CM_DISABLE_UI_NOT_OK)
                        : CM_Enable_DevNode(devInst, 0);

                    if (opResult == CR_SUCCESS)
                    {
                        succeeded++;
                    }
                    else if (log != null)
                    {
                        log(string.Format(
                            disable ? "Aygıt geçici olarak ayrılamadı: {0} (kod: {1})" : "Aygıt yeniden etkinleştirilemedi: {0} (kod: {1})",
                            instanceId, opResult));
                    }
                }
                catch (Exception ex)
                {
                    if (log != null)
                    {
                        log("Aygıt durumu değiştirilemedi: " + ex.Message);
                    }
                }

                Thread.Sleep(350);
            }

            return attempted == 0 || succeeded == attempted;
        }
    }
}
