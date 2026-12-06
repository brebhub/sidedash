using Windows.Networking.Connectivity;
using System.Runtime.InteropServices;
using Sidedash.Core.Common;

namespace Sidedash.App.Sources;

/// <summary>
/// CPU % from GetSystemTimes deltas between polls, GPU temperature via direct in-process NVML P/Invoke
/// (zero process spawns; falls back to nvidia-smi with a 5-minute retry cooldown if nvml.dll is absent),
/// free space on C:, network up/down.
/// </summary>
internal sealed class PcSource : IDisposable
{
    private const int NvmlSuccess = 0;
    private const uint NvmlTemperatureGpu = 0;
    private static readonly TimeSpan SmiRetryBackoff = TimeSpan.FromMinutes(5);

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint Low, High;
        public readonly ulong Value => ((ulong)High << 32) | Low;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int nvmlInit_v2();

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int nvmlShutdown();

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int nvmlDeviceGetTemperature(IntPtr device, uint sensorType, out uint temp);

    private readonly TimeProvider _time;
    private readonly Lock _nvmlLock = new();
    private bool _nvmlChecked;
    private bool _nvmlAvailable;
    private IntPtr _nvmlDevice;
    private DateTimeOffset _smiRetryAfter = DateTimeOffset.MinValue;
    private bool _disposed;

    private ulong _idle, _total;
    private bool _haveBaseline;

    public Poller<PcCard> Poller { get; }

    public PcSource(SourceEnv env)
    {
        _time = env.Time;
        Poller = new Poller<PcCard>("pc", TimeSpan.FromSeconds(env.Config().PcIntervalSec), Fetch, env.Bridge, env.Time);
    }

    private async Task<PcCard> Fetch(CancellationToken ct)
    {
        var cpu = SampleCpu();
        var gpu = await GpuTemp(ct);
        var free = 0;
        try { free = (int)(new DriveInfo("C").AvailableFreeSpace / (1024L * 1024 * 1024)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return new PcCard(cpu, gpu, free, HasInternet());
    }

    /// <summary>True only when Windows reports real internet access (a link with no route out is "offline").</summary>
    private static bool HasInternet()
    {
        try
        {
            return NetworkInformation.GetInternetConnectionProfile()?.GetNetworkConnectivityLevel()
                == NetworkConnectivityLevel.InternetAccess;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            return false;
        }
    }

    private int SampleCpu()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
        var idleNow = idle.Value;
        var totalNow = kernel.Value + user.Value; // kernel time already includes idle time
        var pct = 0;
        if (_haveBaseline && totalNow > _total)
        {
            var dTotal = totalNow - _total;
            var dIdle = idleNow - _idle;
            pct = (int)Math.Round(100.0 * (dTotal - Math.Min(dIdle, dTotal)) / dTotal);
        }
        (_idle, _total, _haveBaseline) = (idleNow, totalNow, true);
        return Math.Clamp(pct, 0, 100);
    }

    private int? TryReadNvmlTemp()
    {
        lock (_nvmlLock)
        {
            if (_disposed) return null;
            if (!_nvmlChecked)
            {
                _nvmlChecked = true;
                try
                {
                    if (nvmlInit_v2() == NvmlSuccess && nvmlDeviceGetHandleByIndex_v2(0, out _nvmlDevice) == NvmlSuccess)
                    {
                        _nvmlAvailable = true;
                        Log.Info("pc: using direct in-process NVML for GPU temperature");
                    }
                }
                catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
                {
                    _nvmlAvailable = false;
                }
            }

            if (!_nvmlAvailable) return null;
            try
            {
                return nvmlDeviceGetTemperature(_nvmlDevice, NvmlTemperatureGpu, out var temp) == NvmlSuccess
                    ? (int)temp
                    : null;
            }
            catch
            {
                return null;
            }
        }
    }

    private async Task<int?> GpuTemp(CancellationToken ct)
    {
        if (TryReadNvmlTemp() is { } nvmlTemp) return nvmlTemp;
        if (_nvmlAvailable) return null;

        var now = _time.GetUtcNow();
        if (now < _smiRetryAfter) return null;

        var o = await ProcessRunner.Run("nvidia-smi",
            ["--query-gpu=temperature.gpu", "--format=csv,noheader,nounits"], 5000, ct);
        var first = o?.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
        if (int.TryParse(first, out var t))
        {
            _smiRetryAfter = DateTimeOffset.MinValue;
            return t;
        }
        _smiRetryAfter = now + SmiRetryBackoff;
        return null;
    }

    public void Dispose()
    {
        lock (_nvmlLock)
        {
            if (_disposed) return;
            _disposed = true;
            if (_nvmlAvailable)
            {
                _nvmlAvailable = false;
                _nvmlDevice = IntPtr.Zero;
                try { nvmlShutdown(); } catch { }
            }
        }
    }
}
