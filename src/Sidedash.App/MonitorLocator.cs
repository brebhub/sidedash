using System.Management;

namespace Sidedash.App;

/// <summary>Finds a monitor by its EDID friendly name, never by display index.</summary>
internal static class MonitorLocator
{
    /// <summary>
    /// Bounds (physical pixels, virtual-screen coordinates) of the active monitor whose EDID
    /// <c>UserFriendlyName</c> equals <paramref name="monitorName"/>, or null when it is not connected and enabled.
    /// Never falls back to another monitor.
    /// </summary>
    public static Rectangle? Find(string monitorName)
    {
        if (string.IsNullOrWhiteSpace(monitorName)) return null;

        var instances = FindInstances(monitorName);
        if (instances.Count == 0) return null;

        // Interface names look like \\?\DISPLAY#CYS0091#5&34fc8149&0&UID4357#{e6f07b5f-...}.
        var outputs = Screen.AllScreens
            .SelectMany(s => MonitorInterfaces(s.DeviceName).Select(i => (Screen: s, Interface: i)))
            .ToList();

        // Exact instance first (tells two identical panels apart), then the PnP code the brief keys on.
        // Use WorkingArea so a vertical/docked taskbar on the side monitor never clips the edge.
        foreach (var (_, path) in instances)
            foreach (var o in outputs)
                if (o.Interface.Contains(path, StringComparison.OrdinalIgnoreCase)) return o.Screen.WorkingArea;

        foreach (var (code, _) in instances)
            foreach (var o in outputs)
                if (o.Interface.Contains($"#{code}#", StringComparison.OrdinalIgnoreCase)) return o.Screen.WorkingArea;

        return null;
    }

    /// <summary>
    /// WMI monitors with the given friendly name, as (PnP code, interface-style instance path).
    /// InstanceName looks like <c>DISPLAY\CYS0091\5&amp;34fc8149&amp;0&amp;UID4357_0</c>.
    /// </summary>
    private static List<(string PnpCode, string InstancePath)> FindInstances(string monitorName)
    {
        var found = new List<(string, string)>();
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, UserFriendlyName FROM WmiMonitorID");
            using var results = searcher.Get();
            foreach (var mo in results)
            {
                using (mo)
                {
                    var name = DecodeEdidString(mo["UserFriendlyName"]);
                    if (!string.Equals(name, monitorName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (mo["InstanceName"] is not string instance) continue;

                    var parts = instance.Split('\\');
                    if (parts.Length < 3 || parts[1].Length == 0) continue;
                    var tail = parts[2];
                    var underscore = tail.LastIndexOf('_');
                    if (underscore > 0) tail = tail[..underscore];
                    found.Add((parts[1], $"{parts[0]}#{parts[1]}#{tail}#"));
                }
            }
        }
        catch (ManagementException ex)
        {
            Log.Error("WmiMonitorID query failed", ex);
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            Log.Error("WmiMonitorID query failed", ex);
        }
        return found;
    }

    private static string DecodeEdidString(object? value) => value switch
    {
        ushort[] chars => new string(chars.TakeWhile(c => c != 0).Select(c => (char)c).ToArray()).Trim(),
        string s => s.Trim(),
        _ => "",
    };

    /// <summary>Device interface names of the active monitors attached to an adapter output like <c>\\.\DISPLAY3</c>.</summary>
    private static IEnumerable<string> MonitorInterfaces(string adapterDeviceName)
    {
        for (uint i = 0; ; i++)
        {
            var dd = new Native.DISPLAY_DEVICE { cb = System.Runtime.InteropServices.Marshal.SizeOf<Native.DISPLAY_DEVICE>() };
            if (!Native.EnumDisplayDevices(adapterDeviceName, i, ref dd, Native.EDD_GET_DEVICE_INTERFACE_NAME)) yield break;
            if ((dd.StateFlags & Native.DISPLAY_DEVICE_ACTIVE) != 0 && !string.IsNullOrEmpty(dd.DeviceID))
                yield return dd.DeviceID;
        }
    }
}
