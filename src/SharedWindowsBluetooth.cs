using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

internal interface IHeadset
{
    bool IsHandsfreeEnabled();
    bool IsConnected();
    void VerifyAudioControls();
    bool DisableHandsfree();
    void DisconnectAudio();
    void ConnectAudio();
}

internal sealed class HeadsetChoice
{
    internal readonly ulong Address;
    internal readonly string Name;

    internal HeadsetChoice(ulong address, string name)
    {
        Address = address;
        Name = name;
    }

    public override string ToString()
    {
        return Name;
    }
}

internal sealed class Headset : IHeadset, IDisposable
{
    private const int InvalidArgument = unchecked((int)0x80070057);
    private static readonly Guid Handsfree = new Guid("0000111e-0000-1000-8000-00805f9b34fb");
    private readonly IntPtr radio;
    private BluetoothDevice device;

    private Headset(IntPtr radio, BluetoothDevice device)
    {
        this.radio = radio;
        this.device = device;
    }

    internal static Headset Find(ulong address)
    {
        int size = sizeof(int);
        IntPtr radio;
        IntPtr search = BluetoothFindFirstRadio(ref size, out radio);
        if (search == IntPtr.Zero)
            return null;

        try
        {
            do
            {
                var device = new BluetoothDevice
                {
                    Size = Marshal.SizeOf(typeof(BluetoothDevice)),
                    Address = address
                };
                if (BluetoothGetDeviceInfo(radio, ref device) == 0 &&
                    (device.Remembered || device.Authenticated))
                    return new Headset(radio, device);

                CloseHandle(radio);
            } while (BluetoothFindNextRadio(search, out radio));

            return null;
        }
        finally
        {
            BluetoothFindRadioClose(search);
        }
    }

    internal static List<HeadsetChoice> FindPairedAudio()
    {
        var paired = new Dictionary<ulong, string>();
        int size = sizeof(int);
        IntPtr radio;
        IntPtr radios = BluetoothFindFirstRadio(ref size, out radio);
        if (radios == IntPtr.Zero)
            return new List<HeadsetChoice>();

        try
        {
            do
            {
                try
                {
                    var options = new DeviceSearch
                    {
                        Size = Marshal.SizeOf(typeof(DeviceSearch)),
                        Authenticated = true,
                        Remembered = true,
                        Connected = true,
                        Radio = radio
                    };
                    var remote = new BluetoothDevice { Size = Marshal.SizeOf(typeof(BluetoothDevice)) };
                    IntPtr search = BluetoothFindFirstDevice(ref options, ref remote);
                    if (search == IntPtr.Zero)
                        continue;
                    try
                    {
                        do
                        {
                            if (remote.Remembered || remote.Authenticated)
                                paired[remote.Address] = remote.Name;
                        } while (BluetoothFindNextDevice(search, ref remote));
                    }
                    finally { BluetoothFindDeviceClose(search); }
                }
                finally { CloseHandle(radio); }
            } while (BluetoothFindNextRadio(radios, out radio));
        }
        finally { BluetoothFindRadioClose(radios); }

        var result = new List<HeadsetChoice>();
        foreach (KeyValuePair<ulong, string> device in paired)
        {
            if (IsFindMyAlias(device.Value))
                continue;
            using (StereoEndpoint endpoint = StereoEndpoint.TryFind(device.Key))
            {
                if (endpoint != null)
                    result.Add(new HeadsetChoice(device.Key, string.IsNullOrWhiteSpace(device.Value)
                        ? "蓝牙耳机" : device.Value));
            }
        }
        result.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
        return result;
    }

    internal static bool IsFindMyAlias(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        name = name.Trim();
        return name.Equals("Find My", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(" - Find My", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(" (Find My)", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(" - 查找", StringComparison.Ordinal) ||
            name.EndsWith("（查找）", StringComparison.Ordinal);
    }

    public bool IsHandsfreeEnabled()
    {
        var services = new Guid[32];
        int count = services.Length;
        int result = BluetoothEnumerateInstalledServices(radio, ref device, ref count, services);
        if (result == 234 && count > services.Length)
        {
            services = new Guid[count];
            result = BluetoothEnumerateInstalledServices(radio, ref device, ref count, services);
        }
        if (result != 0)
            throw DeviceError("读取免提电话服务", result);

        return Array.IndexOf(services, Handsfree, 0, count) >= 0;
    }

    public bool IsConnected()
    {
        return device.Connected;
    }

    public void VerifyAudioControls()
    {
        using (StereoEndpoint endpoint = StereoEndpoint.Find(device.Address))
            endpoint.VerifyControls();
    }

    public bool DisableHandsfree()
    {
        Guid service = Handsfree;
        int result = BluetoothSetServiceState(radio, ref device, ref service, 0);
        if (result == InvalidArgument && !IsHandsfreeEnabled())
            return false;
        if (result != 0)
            throw DeviceError("关闭免提电话服务", result);

        var timer = Stopwatch.StartNew();
        do
        {
            if (!IsHandsfreeEnabled())
                return true;
            Thread.Sleep(200);
        } while (timer.ElapsedMilliseconds < 5000);

        throw new InvalidOperationException("Windows 尚未确认免提电话服务已关闭。");
    }

    public void DisconnectAudio()
    {
        StereoEndpoint.SetConnection(device.Address, false);
    }

    public void ConnectAudio()
    {
        StereoEndpoint.SetConnection(device.Address, true);
    }

    public void Dispose()
    {
        CloseHandle(radio);
    }

    private static Exception DeviceError(string action, int code)
    {
        return new InvalidOperationException(
            string.Format("{0}失败（0x{1:X8}）：{2}", action, code, new Win32Exception(code).Message));
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BluetoothDevice
    {
        internal int Size;
        internal ulong Address;
        internal uint ClassOfDevice;
        [MarshalAs(UnmanagedType.Bool)] internal bool Connected;
        [MarshalAs(UnmanagedType.Bool)] internal bool Remembered;
        [MarshalAs(UnmanagedType.Bool)] internal bool Authenticated;
        internal SystemTime LastSeen;
        internal SystemTime LastUsed;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)] internal string Name;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceSearch
    {
        internal int Size;
        [MarshalAs(UnmanagedType.Bool)] internal bool Authenticated;
        [MarshalAs(UnmanagedType.Bool)] internal bool Remembered;
        [MarshalAs(UnmanagedType.Bool)] internal bool Unknown;
        [MarshalAs(UnmanagedType.Bool)] internal bool Connected;
        [MarshalAs(UnmanagedType.Bool)] internal bool IssueInquiry;
        internal byte TimeoutMultiplier;
        internal IntPtr Radio;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemTime
    {
        internal ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
    }

    [DllImport("bthprops.cpl")]
    private static extern IntPtr BluetoothFindFirstRadio(ref int parameters, out IntPtr radio);
    [DllImport("bthprops.cpl")]
    private static extern bool BluetoothFindNextRadio(IntPtr search, out IntPtr radio);
    [DllImport("bthprops.cpl")]
    private static extern bool BluetoothFindRadioClose(IntPtr search);
    [DllImport("bthprops.cpl")]
    private static extern IntPtr BluetoothFindFirstDevice(ref DeviceSearch parameters, ref BluetoothDevice device);
    [DllImport("bthprops.cpl")]
    private static extern bool BluetoothFindNextDevice(IntPtr search, ref BluetoothDevice device);
    [DllImport("bthprops.cpl")]
    private static extern bool BluetoothFindDeviceClose(IntPtr search);
    [DllImport("bthprops.cpl")]
    private static extern int BluetoothGetDeviceInfo(IntPtr radio, ref BluetoothDevice device);
    [DllImport("bthprops.cpl")]
    private static extern int BluetoothEnumerateInstalledServices(IntPtr radio,
        ref BluetoothDevice device, ref int count, [Out] Guid[] services);
    [DllImport("bthprops.cpl")]
    private static extern int BluetoothSetServiceState(IntPtr radio,
        ref BluetoothDevice device, ref Guid service, uint flags);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}

internal sealed class StereoEndpoint : IDisposable
{
    private const int Active = 1;
    private const int Unplugged = 8;
    private const uint Reconnect = 0;
    private const uint Disconnect = 1;
    private const uint Get = 1;
    private const uint BasicSupport = 0x200;
    private static readonly Guid BluetoothAudio = new Guid("7fa06c40-b8f6-4c7e-8556-e8c33a12e54d");
    private readonly IMMDevice endpoint;
    private readonly IKsControl driver;

    private StereoEndpoint(IMMDevice endpoint, IKsControl driver)
    {
        this.endpoint = endpoint;
        this.driver = driver;
    }

    internal static StereoEndpoint Find(ulong address)
    {
        StereoEndpoint endpoint = TryFind(address);
        if (endpoint == null)
            throw new InvalidOperationException("找不到 所选耳机 的 A2DP 立体声音频端点。");
        return endpoint;
    }

    internal static StereoEndpoint TryFind(ulong address)
    {
        var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        IMMDeviceCollection endpoints = null;
        try
        {
            devices.EnumAudioEndpoints(0, Active | Unplugged, out endpoints);
            int count;
            endpoints.GetCount(out count);
            for (int index = 0; index < count; index++)
            {
                IMMDevice endpoint;
                endpoints.Item(index, out endpoint);
                try
                {
                    IKsControl driver = FindDriver(devices, endpoint, address);
                    if (driver == null)
                        continue;

                    var match = new StereoEndpoint(endpoint, driver);
                    endpoint = null; // The match owns this COM reference.
                    return match;
                }
                catch (COMException)
                {
                    // An endpoint can disappear while Windows is reconfiguring audio.
                }
                finally { Release(endpoint); }
            }
        }
        finally
        {
            Release(endpoints);
            Release(devices);
        }

        return null;
    }

    private static IKsControl FindDriver(IMMDeviceEnumerator devices, IMMDevice endpoint, ulong address)
    {
        // Follow the render endpoint to its driver filter. Match both A2DP and the
        // headset address so that another Bluetooth audio device cannot be selected.
        var topology = (IDeviceTopology)Activate(endpoint, typeof(IDeviceTopology).GUID);
        try
        {
            uint count;
            topology.GetConnectorCount(out count);
            for (uint index = 0; index < count; index++)
            {
                IConnector connector;
                topology.GetConnector(index, out connector);
                try
                {
                    string driverId;
                    if (connector.GetDeviceIdConnectedTo(out driverId) < 0 ||
                        driverId.IndexOf("BTHENUM", StringComparison.OrdinalIgnoreCase) < 0 ||
                        driverId.IndexOf("0000110b-", StringComparison.OrdinalIgnoreCase) < 0 ||
                        driverId.IndexOf(address.ToString("X12"), StringComparison.OrdinalIgnoreCase) < 0)
                        continue;

                    IMMDevice filter;
                    devices.GetDevice(driverId, out filter);
                    try { return (IKsControl)Activate(filter, typeof(IKsControl).GUID); }
                    finally { Release(filter); }
                }
                finally { Release(connector); }
            }
        }
        finally { Release(topology); }
        return null;
    }

    internal bool IsActive()
    {
        int state;
        endpoint.GetState(out state);
        return state == Active;
    }

    internal void VerifyControls()
    {
        IntPtr buffer = Marshal.AllocHGlobal(64);
        try
        {
            Request(Disconnect, BasicSupport, buffer, 64);
            Request(Reconnect, BasicSupport, buffer, 64);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    internal static void SetConnection(ulong address, bool connected)
    {
        using (StereoEndpoint endpoint = WaitForEndpoint(address))
        {
            if (endpoint.IsActive() == connected)
                return;
            endpoint.Request(connected ? Reconnect : Disconnect, Get, IntPtr.Zero, 0);
        }

        // A successful driver request only means the asynchronous operation started.
        var timer = Stopwatch.StartNew();
        do
        {
            Thread.Sleep(250);
            using (StereoEndpoint endpoint = TryFind(address))
            {
                if (endpoint != null && endpoint.IsActive() == connected)
                    return;
            }
        } while (timer.ElapsedMilliseconds < 10000);

        throw new InvalidOperationException(connected
            ? "10 秒内未确认 所选耳机 已连接。请在 Windows 蓝牙设置中检查连接。"
            : "10 秒内未确认 所选耳机 已断开，本次未继续重连。");
    }

    private static StereoEndpoint WaitForEndpoint(ulong address)
    {
        var timer = Stopwatch.StartNew();
        do
        {
            StereoEndpoint endpoint = TryFind(address);
            if (endpoint != null)
                return endpoint;
            Thread.Sleep(250);
        } while (timer.ElapsedMilliseconds < 5000);

        throw new InvalidOperationException("Windows 尚未重新提供 所选耳机 的立体声音频端点。");
    }

    private void Request(uint id, uint flags, IntPtr data, uint size)
    {
        var property = new KsProperty { Set = BluetoothAudio, Id = id, Flags = flags };
        uint bytes;
        int status = driver.KsProperty(ref property, 24, data, size, out bytes);
        Marshal.ThrowExceptionForHR(status);
    }

    public void Dispose()
    {
        Release(driver);
        Release(endpoint);
    }

    private static object Activate(IMMDevice device, Guid id)
    {
        object result;
        device.Activate(ref id, 23, IntPtr.Zero, out result);
        return result;
    }

    private static void Release(object value)
    {
        if (value != null)
            Marshal.ReleaseComObject(value);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KsProperty
    {
        internal Guid Set;
        internal uint Id;
        internal uint Flags;
    }

    [ComImport, Guid("bcde0395-e52f-467c-8e3d-c4579291692e")]
    private class MMDeviceEnumerator { }

    [ComImport, Guid("a95664d2-9614-4f35-a746-de8db63617e6"),
        InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int flow, int states, out IMMDeviceCollection collection);
        void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice endpoint);
        void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("0bd7a1be-7a1a-44db-8397-cc5392387b5e"),
        InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        void GetCount(out int count);
        void Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("d666063f-1587-4e43-81f1-b948e807363f"),
        InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(ref Guid id, int context, IntPtr parameters,
            [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        void OpenPropertyStore(int mode, out IntPtr store);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        void GetState(out int state);
    }

    [ComImport, Guid("2a07407e-6497-4a18-9787-32f79bd0d98f"),
        InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceTopology
    {
        void GetConnectorCount(out uint count);
        void GetConnector(uint index, out IConnector connector);
    }

    [ComImport, Guid("9c2c4058-23f5-41de-877a-df3af236a09e"),
        InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IConnector
    {
        void GetType(out int type);
        void GetDataFlow(out int flow);
        void ConnectTo(IConnector connector);
        void Disconnect();
        void IsConnected([MarshalAs(UnmanagedType.Bool)] out bool connected);
        void GetConnectedTo(out IConnector connector);
        void GetConnectorIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig]
        int GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("28f54685-06fd-11d2-b27a-00a0c9223196"),
        InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IKsControl
    {
        [PreserveSig]
        int KsProperty(ref KsProperty property, uint length, IntPtr data, uint dataLength, out uint bytes);
    }
}
