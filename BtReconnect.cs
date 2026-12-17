// Asks Windows to reconnect a paired Bluetooth audio device, the same way the
// "Connect" button in Windows sound / Bluetooth settings does: the one-shot
// reconnect property of the Bluetooth audio driver (KSPROPSETID_BtAudio, ksmedia.h).
// No admin rights needed. COM layouts checked against devicetopology.h / mmdeviceapi.h.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

static class BtReconnect {
    public class Endpoint {
        public string Name;
        public uint State;            // 1 active, 2 disabled, 4 not present, 8 unplugged
        public string DriverDeviceId; // KS filter the endpoint is connected to
        public object Device;         // IMMDevice
    }

    public const uint StateActive = 1;

    // All audio endpoints (render and capture, any state) whose name contains nameFilter.
    public static List<Endpoint> Find(string nameFilter) {
        var list = new List<Endpoint>();
        var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
        IMMDeviceCollection col;
        Check(en.EnumAudioEndpoints(2 /* eAll */, 0xF /* all states */, out col));
        uint n; Check(col.GetCount(out n));
        for (uint i = 0; i < n; i++) {
            IMMDevice dev; if (col.Item(i, out dev) != 0) continue;
            string name = FriendlyName(dev);
            if (name == null || name.IndexOf(nameFilter, StringComparison.OrdinalIgnoreCase) < 0) continue;
            uint state; dev.GetState(out state);
            var ep = new Endpoint { Name = name, State = state, Device = dev };
            try { ep.DriverDeviceId = DriverId(dev); } catch { }
            list.Add(ep);
        }
        return list;
    }

    // Sends the reconnect (or disconnect) order once per distinct driver device.
    // Returns how many driver devices accepted it.
    public static int Send(List<Endpoint> endpoints, bool reconnect, List<string> errors) {
        var done = new HashSet<string>();
        int ok = 0;
        foreach (var ep in endpoints) {
            string key = ep.DriverDeviceId ?? ep.Name;
            if (!done.Add(key)) continue;
            try {
                IKsControl ks = KsControl((IMMDevice)ep.Device);
                var prop = new KSPROPERTY { Set = KSPROPSETID_BtAudio, Id = reconnect ? 0u : 1u, Flags = 1 /* GET */ };
                uint returned;
                int hr = ks.KsProperty(ref prop, (uint)Marshal.SizeOf(typeof(KSPROPERTY)), IntPtr.Zero, 0, out returned);
                if (hr == 0) ok++; else errors.Add(ep.Name + ": 0x" + hr.ToString("X8"));
            } catch (Exception ex) {
                errors.Add(ep.Name + ": " + ex.Message);
            }
        }
        return ok;
    }

    // Id of the driver device (KS filter) the endpoint's connector is wired to.
    static string DriverId(IMMDevice dev) {
        Guid iid = typeof(IDeviceTopology).GUID;
        object o; Check(dev.Activate(ref iid, 0x17 /* CLSCTX_ALL */, IntPtr.Zero, out o));
        IConnector conn; Check(((IDeviceTopology)o).GetConnector(0, out conn));
        string id; Check(conn.GetDeviceIdConnectedTo(out id));
        return id;
    }

    // The order goes to the Bluetooth audio driver device the endpoint is wired to:
    // open that device by its id and activate IKsControl on it.
    static IKsControl KsControl(IMMDevice dev) {
        string driverId = DriverId(dev);
        var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
        IMMDevice filter; Check(en.GetDevice(driverId, out filter));
        Guid iid = typeof(IKsControl).GUID;
        object o; Check(filter.Activate(ref iid, 0x17, IntPtr.Zero, out o));
        return (IKsControl)o;
    }

    static string FriendlyName(IMMDevice dev) {
        IPropertyStore ps; if (dev.OpenPropertyStore(0 /* STGM_READ */, out ps) != 0) return null;
        var key = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
        PROPVARIANT v;
        if (ps.GetValue(ref key, out v) != 0) return null;
        string s = v.vt == 31 /* VT_LPWSTR */ ? Marshal.PtrToStringUni(v.p) : null;
        PropVariantClear(ref v);
        return s;
    }

    static void Check(int hr) { if (hr != 0) Marshal.ThrowExceptionForHR(hr); }

    static readonly Guid KSPROPSETID_BtAudio = new Guid("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D");

    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT pvar);

    [StructLayout(LayoutKind.Sequential)] struct KSPROPERTY { public Guid Set; public uint Id; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] struct PROPERTYKEY { public Guid fmtid; public uint pid; }
    [StructLayout(LayoutKind.Sequential)] struct PROPVARIANT { public ushort vt; public ushort r1, r2, r3; public IntPtr p; public IntPtr p2; }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice {
        [PreserveSig] int Activate(ref Guid iid, uint clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(uint access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out uint state);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
    }

    [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceTopology {
        [PreserveSig] int GetConnectorCount(out uint count);
        [PreserveSig] int GetConnector(uint index, out IConnector connector);
    }

    [ComImport, Guid("9c2c4058-23f5-41de-877a-df3af236a09e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IConnector {
        [PreserveSig] int GetType_(out int type);
        [PreserveSig] int GetDataFlow(out int flow);
        [PreserveSig] int ConnectTo(IConnector other);
        [PreserveSig] int Disconnect();
        [PreserveSig] int IsConnected(out bool connected);
        [PreserveSig] int GetConnectedTo(out IConnector other);
        [PreserveSig] int GetConnectorIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IKsControl {
        [PreserveSig] int KsProperty(ref KSPROPERTY property, uint propertyLength, IntPtr data, uint dataLength, out uint bytesReturned);
    }
}
