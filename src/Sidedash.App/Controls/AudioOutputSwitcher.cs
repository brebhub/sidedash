using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using Sidedash.Core.Storage;

namespace Sidedash.App.Controls;

/// <summary>
/// Reads and toggles the active Windows default audio playback endpoint (Headset &lt;-&gt; Speakers)
/// using NAudio's MMDeviceEnumerator + Windows CoreAudio IPolicyConfig COM interface.
/// Endpoint matching is configurable via <see cref="SidedashConfig.AudioHeadsetMatches"/>,
/// <see cref="SidedashConfig.AudioSpeakerMatches"/>, and <see cref="SidedashConfig.AudioIgnoredMatches"/>.
/// </summary>
internal static class AudioOutputSwitcher
{
    private static readonly SidedashConfig DefaultConfig = new();

    public sealed record AudioState(string ActiveId, string ShortLabel, bool IsHeadset);

    public static AudioState GetState(SidedashConfig? config = null)
    {
        var cfg = config ?? DefaultConfig;
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var def = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
            var friendly = def.FriendlyName ?? "";
            return new AudioState(def.ID, FormatShortName(friendly), IsHeadsetName(friendly, cfg));
        }
        catch (Exception ex)
        {
            Log.Info($"audio state unavailable: {ex.Message}");
            return new AudioState("", "Audio", false);
        }
    }

    public static AudioState Toggle(SidedashConfig? config = null)
    {
        var cfg = config ?? DefaultConfig;
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var current = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
            var currentId = current.ID;
            var currentIsHeadset = IsHeadsetName(current.FriendlyName ?? "", cfg);

            var active = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).ToList();
            try
            {
                MMDevice? target;
                if (currentIsHeadset)
                {
                    target = active.FirstOrDefault(d => d.ID != currentId && !IsIgnored(d.FriendlyName ?? "", cfg) && IsSpeakerName(d.FriendlyName ?? "", cfg))
                          ?? active.FirstOrDefault(d => d.ID != currentId && !IsIgnored(d.FriendlyName ?? "", cfg) && !IsHeadsetName(d.FriendlyName ?? "", cfg));
                }
                else
                {
                    target = active.FirstOrDefault(d => d.ID != currentId && !IsIgnored(d.FriendlyName ?? "", cfg) && IsHeadsetName(d.FriendlyName ?? "", cfg))
                          ?? active.FirstOrDefault(d => d.ID != currentId && !IsIgnored(d.FriendlyName ?? "", cfg));
                }

                if (target is not null)
                {
                    SetDefaultEndpoint(target.ID);
                    var friendly = target.FriendlyName ?? "";
                    var result = new AudioState(target.ID, FormatShortName(friendly), IsHeadsetName(friendly, cfg));
                    Log.Info($"audio.toggle -> {friendly} ({result.ShortLabel})");
                    return result;
                }
            }
            finally
            {
                foreach (var d in active) d.Dispose();
            }

            return GetState(cfg);
        }
        catch (Exception ex)
        {
            Log.Error("audio.toggle failed", ex);
            return GetState(cfg);
        }
    }

    private static bool IsHeadsetName(string name, SidedashConfig cfg) =>
        cfg.AudioHeadsetMatches.Any(s => !string.IsNullOrWhiteSpace(s) && name.Contains(s, StringComparison.OrdinalIgnoreCase));

    private static bool IsSpeakerName(string name, SidedashConfig cfg) =>
        cfg.AudioSpeakerMatches.Any(s => !string.IsNullOrWhiteSpace(s) && name.Contains(s, StringComparison.OrdinalIgnoreCase));

    private static bool IsIgnored(string name, SidedashConfig cfg) =>
        cfg.AudioIgnoredMatches.Any(s => !string.IsNullOrWhiteSpace(s) && name.Contains(s, StringComparison.OrdinalIgnoreCase));

    private static string FormatShortName(string friendly)
    {
        if (friendly.Contains("Voicemeeter", StringComparison.OrdinalIgnoreCase)) return "Voicemeet";
        if (friendly.Contains("Realtek", StringComparison.OrdinalIgnoreCase)) return "Speakers";
        var idx = friendly.IndexOf('(');
        var clean = (idx > 0 ? friendly[..idx] : friendly).Trim();
        return clean.Length > 10 ? clean[..10] : (clean.Length > 0 ? clean : "Audio");
    }

    private static void SetDefaultEndpoint(string deviceId)
    {
        var policy = (IPolicyConfig)new PolicyConfigClient();
        try
        {
            policy.SetDefaultEndpoint(deviceId, ERole.eConsole);
            policy.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
            policy.SetDefaultEndpoint(deviceId, ERole.eCommunications);
        }
        finally
        {
            Marshal.ReleaseComObject(policy);
        }
    }

    private enum ERole
    {
        eConsole = 0,
        eMultimedia = 1,
        eCommunications = 2,
    }

    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient { }

    [Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        int GetMixFormat(string pszDeviceName, IntPtr ppFormat);
        int GetDeviceFormat(string pszDeviceName, int bDefault, IntPtr ppFormat);
        int ResetDeviceFormat(string pszDeviceName);
        int SetDeviceFormat(string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
        int GetProcessingPeriod(string pszDeviceName, int bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
        int SetProcessingPeriod(string pszDeviceName, IntPtr pmftPeriod);
        int GetShareMode(string pszDeviceName, IntPtr pMode);
        int SetShareMode(string pszDeviceName, IntPtr mode);
        int GetPropertyValue(string pszDeviceName, IntPtr key, IntPtr pv);
        int SetPropertyValue(string pszDeviceName, IntPtr key, IntPtr pv);
        int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ERole role);
        int SetEndpointVisibility(string pszDeviceName, int bVisible);
    }
}
