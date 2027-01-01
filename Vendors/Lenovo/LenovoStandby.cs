using System.ComponentModel;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using Microsoft.Win32;

namespace ChargeKeeper.Vendors.Lenovo;

// Lenovo Smart Standby is a service that obeys a setting, the one Vantage changes: it does nothing
// at 0, reads a new value only when restarted, and writing either needs elevation.
internal sealed class LenovoStandby : IStandbyProvider
{
    private const string ServiceName  = "LenovoSmartStandby";
    private const string RegistryPath = @"SYSTEM\CurrentControlSet\Services\LenovoSmartStandby";

    // The setting lives in the 32-bit view.
    private const string SettingPath  = @"SOFTWARE\Lenovo\SmartStandby";
    private const string SettingName  = "IsEnabled";

    private static readonly TimeSpan StatusTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Whether the Lenovo power stack is installed and carries its setting. This probes rather than
    /// asserts because <c>VendorCatalog</c> falls back to this module when no vendor answers, so it
    /// is also the active module on non-Lenovo hardware.
    /// </summary>
    public bool IsSupported => ServiceIsInstalled() && ReadSetting() is not null;

    public bool IsRunning()
    {
        try
        {
            using var svc = new ServiceController(ServiceName);
            return IsOn(ReadSetting(), svc.Status == ServiceControllerStatus.Running);
        }
        catch { return false; }
    }

    /// <summary>On only when the setting is on and the service that obeys it is running.</summary>
    internal static bool IsOn(int? setting, bool serviceRunning) => setting == 1 && serviceRunning;

    public bool SetEnabled(bool enable)
    {
        try
        {
            using var svc = new ServiceController(ServiceName);

            // Automatic either way: switched off, the service stays running so Vantage can still
            // read and change the setting. First, so a reboot mid-operation lands in the same state.
            SetStartupType(ServiceStartMode.Automatic);
            if (!WriteSetting(enable ? 1 : 0)) return false;

            // A running service ignores the written value until it restarts.
            if (svc.Status == ServiceControllerStatus.Running)
            {
                svc.Stop();
                svc.WaitForStatus(ServiceControllerStatus.Stopped, StatusTimeout);
            }
            svc.Start();
            svc.WaitForStatus(ServiceControllerStatus.Running, StatusTimeout);

            return true;
        }
        catch { return false; }
    }

    private static int? ReadSetting()
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
            using var key = root.OpenSubKey(SettingPath);
            return key?.GetValue(SettingName) as int?;
        }
        catch { return null; }
    }

    /// <summary>Writes the setting only where it already exists: a missing one means not supported.</summary>
    private static bool WriteSetting(int value)
    {
        if (ReadSetting() is null) return false;
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
        using var key = root.OpenSubKey(SettingPath, writable: true);
        if (key is null) return false;
        key.SetValue(SettingName, value, RegistryValueKind.DWord);
        return true;
    }

    /// <summary>Through the service control manager: a registry write is not seen until the next boot.</summary>
    private static void SetStartupType(ServiceStartMode mode)
    {
        // ServiceController.ServiceHandle carries query rights only, so the handle is opened here.
        IntPtr manager = OpenSCManager(null, null, ScManagerConnect);
        if (manager == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            IntPtr service = OpenService(manager, ServiceName, ServiceChangeConfig);
            if (service == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                if (!ChangeServiceConfig(service, ServiceNoChange, (uint)mode, ServiceNoChange,
                        null, null, IntPtr.Zero, null, null, null, null))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(manager); }
    }

    private const uint ScManagerConnect    = 0x0001;
    private const uint ServiceChangeConfig = 0x0002;
    private const uint ServiceNoChange     = 0xFFFFFFFF;

    [DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManager(string? machineName, string? databaseName, uint access);

    [DllImport("advapi32.dll", EntryPoint = "OpenServiceW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenService(IntPtr manager, string serviceName, uint access);

    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfigW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ChangeServiceConfig(IntPtr service, uint serviceType, uint startType,
        uint errorControl, string? binaryPathName, string? loadOrderGroup, IntPtr tagId,
        string? dependencies, string? serviceStartName, string? password, string? displayName);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    /// <summary>The service's own registry key exists only where the Lenovo driver is installed.</summary>
    private static bool ServiceIsInstalled()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(RegistryPath);
            return key is not null;
        }
        catch { return false; }
    }
}
