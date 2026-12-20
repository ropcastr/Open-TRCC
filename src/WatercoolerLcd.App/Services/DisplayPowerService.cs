using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Microsoft.Win32;
using WatercoolerLcd.Core;

namespace WatercoolerLcd.App.Services;

internal sealed class DisplayPowerService : IDisposable
{
    private const int WmPowerBroadcast = 0x0218;
    private const int PbtPowerSettingChange = 0x8013;
    private const uint DeviceNotifyWindowHandle = 0x00000000;

    private const int WmDeviceChange = 0x0219;
    private const int DbtDevNodesChanged = 0x0007;
    private const int DbtDeviceArrival = 0x8000;
    private const int DbtDeviceRemoveComplete = 0x8004;
    private const int DbtDevTypVolume = 0x00000002;
    private const int DbtDevTypDeviceInterface = 0x00000005;

    private static Guid GuidConsoleDisplayState = new("6FE69556-704A-47A0-8F24-C28D936FDA47");
    private static readonly Guid GuidDevInterfaceUsbDevice = new("A5DCBF10-6530-11D2-901F-00C04FB951ED");
    private static readonly Guid GuidDevInterfaceDisk = new("53F56307-B6BF-11D0-94F2-00A0C91EFB8B");

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PowerBroadcastSetting
    {
        public Guid PowerSetting;
        public uint DataLength;
        public byte Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DevBroadcastHdr
    {
        public int dbch_size;
        public int dbch_devicetype;
        public int dbch_reserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevBroadcastDeviceInterface
    {
        public int dbcc_size;
        public int dbcc_devicetype;
        public int dbcc_reserved;
        public Guid dbcc_classguid;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string dbcc_name;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DevBroadcastVolume
    {
        public int dbcv_size;
        public int dbcv_devicetype;
        public int dbcv_reserved;
        public int dbcv_unitmask;
        public short dbcv_flags;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid powerSettingGuid, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterPowerSettingNotification(IntPtr handle);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr RegisterDeviceNotification(IntPtr hRecipient, IntPtr notificationFilter, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterDeviceNotification(IntPtr handle);

    private HwndSource? _hwndSource;
    private IntPtr _powerNotifyHandle;
    private IntPtr _usbNotifyHandle;
    private IntPtr _diskNotifyHandle;
    private bool _isDisposed;
    private bool _isSessionLocked;
    private bool _isMonitorOff;

    public bool SleepOnSessionLock { get; set; } = true;
    public bool SleepWhenMonitorOff { get; set; } = true;

    public event Action<bool>? DisplaySleepStateChanged;
    public event Action? SystemResumedFromSleep;
    public event Action<string, string>? UsbDeviceEventDetected;

    public DisplayPowerService()
    {
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    public void AttachToWindow(System.Windows.Window window)
    {
        if (_hwndSource != null) return;
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(WndProc);
        _powerNotifyHandle = RegisterPowerSettingNotification(hwnd, ref GuidConsoleDisplayState, DeviceNotifyWindowHandle);
        _usbNotifyHandle = RegisterInterfaceNotification(hwnd, GuidDevInterfaceUsbDevice);
        _diskNotifyHandle = RegisterInterfaceNotification(hwnd, GuidDevInterfaceDisk);
    }

    private static IntPtr RegisterInterfaceNotification(IntPtr hwnd, Guid classGuid)
    {
        try
        {
            var dbi = new DevBroadcastDeviceInterface
            {
                dbcc_size = Marshal.SizeOf<DevBroadcastDeviceInterface>(),
                dbcc_devicetype = DbtDevTypDeviceInterface,
                dbcc_classguid = classGuid,
                dbcc_name = string.Empty
            };
            IntPtr buffer = Marshal.AllocHGlobal(dbi.dbcc_size);
            try
            {
                Marshal.StructureToPtr(dbi, buffer, false);
                return RegisterDeviceNotification(hwnd, buffer, DeviceNotifyWindowHandle);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmPowerBroadcast && wParam.ToInt32() == PbtPowerSettingChange && lParam != IntPtr.Zero)
        {
            var setting = Marshal.PtrToStructure<PowerBroadcastSetting>(lParam);
            if (setting.PowerSetting == GuidConsoleDisplayState && setting.DataLength >= 1)
            {
                bool monitorOff = setting.Data == 0;
                if (_isMonitorOff != monitorOff)
                {
                    _isMonitorOff = monitorOff;
                    UsbDiagnosticLogger.Log("POWER", $"GUID_CONSOLE_DISPLAY_STATE={setting.Data} (monitorOff={monitorOff})");
                    EvaluateSleepState();
                }
            }
        }
        else if (msg == WmDeviceChange)
        {
            int evt = wParam.ToInt32();
            if (evt is DbtDeviceArrival or DbtDeviceRemoveComplete or DbtDevNodesChanged)
            {
                string evtName = evt switch
                {
                    DbtDeviceArrival => "DBT_DEVICEARRIVAL",
                    DbtDeviceRemoveComplete => "DBT_DEVICEREMOVECOMPLETE",
                    _ => "DBT_DEVNODES_CHANGED"
                };
                string details = DescribeDeviceBroadcast(lParam);
                UsbDeviceEventDetected?.Invoke(evtName, details);
            }
        }
        return IntPtr.Zero;
    }

    private static string DescribeDeviceBroadcast(IntPtr lParam)
    {
        if (lParam == IntPtr.Zero) return "(sem payload)";
        try
        {
            var hdr = Marshal.PtrToStructure<DevBroadcastHdr>(lParam);
            if (hdr.dbch_devicetype == DbtDevTypDeviceInterface)
            {
                int nameOffset = Marshal.OffsetOf<DevBroadcastDeviceInterface>(nameof(DevBroadcastDeviceInterface.dbcc_name)).ToInt32();
                string? devPath = Marshal.PtrToStringUni(IntPtr.Add(lParam, nameOffset));
                return $"Interface: {devPath ?? "?"}";
            }
            if (hdr.dbch_devicetype == DbtDevTypVolume)
            {
                var vol = Marshal.PtrToStructure<DevBroadcastVolume>(lParam);
                var letters = new List<string>();
                for (int i = 0; i < 26; i++)
                {
                    if ((vol.dbcv_unitmask & (1 << i)) != 0)
                    {
                        letters.Add($"{(char)('A' + i)}:");
                    }
                }
                return $"Volume: [{string.Join(", ", letters)}] flags=0x{vol.dbcv_flags:X}";
            }
            return $"DevType={hdr.dbch_devicetype}";
        }
        catch (Exception ex)
        {
            return $"ParseError={ex.Message}";
        }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        UsbDiagnosticLogger.Log("POWER", $"PowerModeChanged={e.Mode}");
        if (e.Mode == PowerModes.Resume)
        {
            SystemResumedFromSleep?.Invoke();
        }
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        UsbDiagnosticLogger.Log("POWER", $"SessionSwitch={e.Reason}");
        if (e.Reason == SessionSwitchReason.SessionLock)
        {
            _isSessionLocked = true;
            EvaluateSleepState();
        }
        else if (e.Reason == SessionSwitchReason.SessionUnlock)
        {
            _isSessionLocked = false;
            EvaluateSleepState();
        }
    }

    public void EvaluateSleepState()
    {
        bool shouldSleep = (_isSessionLocked && SleepOnSessionLock) ||
                           (_isMonitorOff && SleepWhenMonitorOff);
        DisplaySleepStateChanged?.Invoke(shouldSleep);
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;

        if (_powerNotifyHandle != IntPtr.Zero)
        {
            try { UnregisterPowerSettingNotification(_powerNotifyHandle); } catch { }
            _powerNotifyHandle = IntPtr.Zero;
        }
        if (_usbNotifyHandle != IntPtr.Zero)
        {
            try { UnregisterDeviceNotification(_usbNotifyHandle); } catch { }
            _usbNotifyHandle = IntPtr.Zero;
        }
        if (_diskNotifyHandle != IntPtr.Zero)
        {
            try { UnregisterDeviceNotification(_diskNotifyHandle); } catch { }
            _diskNotifyHandle = IntPtr.Zero;
        }
        if (_hwndSource != null)
        {
            try { _hwndSource.RemoveHook(WndProc); } catch { }
            _hwndSource = null;
        }
    }
}
