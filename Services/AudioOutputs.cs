using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace DynamicIsland.Services;

/// <summary>
/// The PC's sound outputs (speakers, headphones, a monitor's speakers…) and making one of them the one everything
/// plays through — in one click, where the taskbar's sound menu takes three.
/// </summary>
public static class AudioOutputs
{
    public sealed record Output(string Id, string Name, bool Headphones, bool IsDefault);

    // IPolicyConfig: how Windows' own sound settings set the default device (not in the SDK, the same since Windows 7)
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr format);
        [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, int useDefault, IntPtr format);
        [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr endpointFormat, IntPtr mixFormat);
        [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, int useDefault, IntPtr period, IntPtr minimum);
        [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr period);
        [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);
        [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr key, IntPtr value);
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr key, IntPtr value);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }

    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
    private class PolicyConfigClient;

    /// <summary>The outputs that are plugged in and on, in Windows' order.</summary>
    public static List<Output> List()
    {
        var found = new List<(string Id, string Desc, string Full, int Form)>();
        string current = "";
        try
        {
            using var devices = new MMDeviceEnumerator();
            try { using var d = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia); current = d.ID; }
            catch (COMException) { }   // no output at all
            foreach (var d in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (d)
                {
                    var props = d.Properties;
                    string desc = props.Contains(PropertyKeys.PKEY_Device_DeviceDesc) ? props[PropertyKeys.PKEY_Device_DeviceDesc].Value as string ?? "" : "";
                    int form = props.Contains(PropertyKeys.PKEY_AudioEndpoint_FormFactor) ? Convert.ToInt32(props[PropertyKeys.PKEY_AudioEndpoint_FormFactor].Value) : 10;
                    found.Add((d.ID, desc, d.FriendlyName, form));
                }
            }
        }
        catch (Exception e) { Log.Write("audio outputs: " + e.GetType().Name + ": " + e.Message); }
        // "Динамики" alone where it is the only one so called, "Динамики (Realtek…)" where two are
        return found.Select(f => new Output(f.Id,
                                            f.Desc.Length > 0 && found.Count(o => o.Desc == f.Desc) == 1 ? f.Desc : f.Full,
                                            f.Form is 3 or 5,   // headphones, a headset
                                            f.Id == current)).ToList();
    }

    /// <summary>The one after the one playing now (with two: the other one); null with fewer than two.</summary>
    public static Output? Next(IReadOnlyList<Output> outputs)
    {
        if (outputs.Count < 2) return null;
        int i = outputs.ToList().FindIndex(o => o.IsDefault);
        return outputs[(i + 1) % outputs.Count];
    }

    /// <summary>Everything plays through this one from now on: music, games, calls.</summary>
    public static bool MakeDefault(string id)
    {
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigClient();
            try
            {
                for (int role = 0; role < 3; role++)   // console, multimedia, communications
                    if (policy.SetDefaultEndpoint(id, role) < 0) return false;
                return true;
            }
            finally { Marshal.ReleaseComObject(policy); }
        }
        catch (Exception e) { Log.Write("audio outputs: switch: " + e.GetType().Name + ": " + e.Message); return false; }
    }
}
