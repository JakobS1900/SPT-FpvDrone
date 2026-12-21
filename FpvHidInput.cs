using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using UnityEngine;

namespace FpvDrone
{
    internal enum StickWizardStep
    {
        Idle,
        SampleRest,
        MoveThrottle,
        MoveYawRight,
        MovePitchForward,
        MoveRollRight,
        CaptureCenter,
        Done,
        Failed
    }

    internal struct StickWizardSnapshot
    {
        public bool IsActive;
        public StickWizardStep Step;
        public int StepNumber;
        public int TotalSteps;
        public float StepProgress;
        public string Title;
        public string Instruction;
        public string StatusLine;
        public int DetectedAxis;
        public float DetectedDelta;
    }

    /// <summary>
    /// Native 8-channel Windows Direct HID (hid.dll / setupapi.dll) background-thread reader for
    /// EdgeTX / OpenTX / RadioMaster Pocket (VID 0x1209) / TBS / Jumper / DJI / gamepads with
    /// automatic 6-channel winmm.dll fallback, zero per-frame GC allocations, hot-plug support,
    /// interactive 10-second stick auto-calibration wizard, strict mouse-mute when a radio is active,
    /// and seamless Keyboard+Mouse fallback.
    ///
    /// Channel mapping (HID Generic Desktop Page 0x01, usages 0x30..0x37):
    ///   Axis 0 (0x30 X)      = CH1 Roll
    ///   Axis 1 (0x31 Y)      = CH2 Pitch
    ///   Axis 2 (0x32 Z)      = CH3 Throttle
    ///   Axis 3 (0x33 Rx)     = CH4 Yaw
    ///   Axis 4 (0x34 Ry)     = CH5 SA (Drop Bomb)
    ///   Axis 5 (0x35 Rz)     = CH6 SB 3-pos (ANGLE / HORIZON / ACRO)
    ///   Axis 6 (0x36 Slider) = CH7 SC 3-pos (NOSE FPV / BELLY DAY / BELLY THERMAL WHOT)
    ///   Axis 7 (0x37 Dial)   = CH8 SD (Warhead ARM / DISARM)
    /// </summary>
    internal sealed class FpvHidInput : IDisposable
    {
        public const int AxisCount = 8;

        // =====================================================================
        // Win32 Direct HID (setupapi.dll / hid.dll / kernel32.dll) P/Invoke
        // =====================================================================
        private const uint DIGCF_PRESENT = 0x00000002;
        private const uint DIGCF_DEVICEINTERFACE = 0x00000010;
        private const uint GENERIC_READ = 0x80000000;
        private const uint FILE_SHARE_READ = 0x00000001;
        private const uint FILE_SHARE_WRITE = 0x00000002;
        private const uint OPEN_EXISTING = 3;
        private const uint FILE_FLAG_OVERLAPPED = 0x40000000;
        private const int ERROR_IO_PENDING = 997;
        private const uint WAIT_OBJECT_0 = 0x00000000;
        private const uint WAIT_TIMEOUT = 0x00000102;
        private const int HIDP_INPUT = 0;
        private const int HIDP_STATUS_SUCCESS = 0x00110000;
        private const ushort USAGE_PAGE_GENERIC_DESKTOP = 0x01;
        private const ushort USAGE_PAGE_BUTTON = 0x09;
        private const ushort USAGE_JOYSTICK = 0x04;
        private const ushort USAGE_GAMEPAD = 0x05;
        private const ushort VID_EDGETX_RADIOMASTER = 0x1209;
        private static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVICE_INTERFACE_DATA
        {
            public uint cbSize;
            public Guid InterfaceClassGuid;
            public uint Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HIDD_ATTRIBUTES
        {
            public uint Size;
            public ushort VendorID;
            public ushort ProductID;
            public ushort VersionNumber;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HIDP_CAPS
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps;
            public ushort NumberInputValueCaps;
            public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps;
            public ushort NumberOutputValueCaps;
            public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps;
            public ushort NumberFeatureValueCaps;
            public ushort NumberFeatureDataIndices;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HIDP_VALUE_CAPS
        {
            public ushort UsagePage;
            public byte ReportID;
            [MarshalAs(UnmanagedType.U1)]
            public bool IsAlias;
            public ushort BitField;
            public ushort LinkCollection;
            public ushort LinkUsage;
            public ushort LinkUsagePage;
            [MarshalAs(UnmanagedType.U1)]
            public bool IsRange;
            [MarshalAs(UnmanagedType.U1)]
            public bool IsStringRange;
            [MarshalAs(UnmanagedType.U1)]
            public bool IsDesignatorRange;
            [MarshalAs(UnmanagedType.U1)]
            public bool IsAbsolute;
            [MarshalAs(UnmanagedType.U1)]
            public bool HasNull;
            public byte Reserved;
            public ushort BitSize;
            public ushort ReportCount;
            public ushort Reserved2_0;
            public ushort Reserved2_1;
            public ushort Reserved2_2;
            public ushort Reserved2_3;
            public ushort Reserved2_4;
            public uint UnitsExp;
            public uint Units;
            public int LogicalMin;
            public int LogicalMax;
            public int PhysicalMin;
            public int PhysicalMax;
            public ushort UsageMin;
            public ushort UsageMax;
            public ushort StringMin;
            public ushort StringMax;
            public ushort DesignatorMin;
            public ushort DesignatorMax;
            public ushort DataIndexMin;
            public ushort DataIndexMax;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct OVERLAPPED
        {
            public IntPtr Internal;
            public IntPtr InternalHigh;
            public uint Offset;
            public uint OffsetHigh;
            public IntPtr EventHandle;
        }

        private struct HidAxisSpec
        {
            public bool Present;
            public ushort Usage;
            public int LogicalMin;
            public int LogicalMax;
            public ushort BitSize;
        }

        private sealed class HidCandidate
        {
            public string DevicePath;
            public string ProductName;
            public ushort VendorId;
            public ushort ProductId;
            public int AxisCountFound;
            public int ButtonCapCount;
        }

        [DllImport("hid.dll", SetLastError = true)]
        private static extern void HidD_GetHidGuid(out Guid hidGuid);

        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_GetAttributes(IntPtr hidDeviceObject, ref HIDD_ATTRIBUTES attributes);

        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_GetProductString(IntPtr hidDeviceObject, [Out] byte[] buffer, uint bufferLength);

        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_GetPreparsedData(IntPtr hidDeviceObject, out IntPtr preparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_SetNumInputBuffers(IntPtr hidDeviceObject, uint numberBuffers);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern int HidP_GetCaps(IntPtr preparsedData, out HIDP_CAPS capabilities);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern int HidP_GetValueCaps(int reportType, [Out] HIDP_VALUE_CAPS[] valueCaps, ref ushort valueCapsLength, IntPtr preparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern int HidP_GetUsageValue(int reportType, ushort usagePage, ushort linkCollection, ushort usage, out uint usageValue, IntPtr preparsedData, byte[] report, uint reportLength);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern int HidP_GetUsages(int reportType, ushort usagePage, ushort linkCollection, [Out] ushort[] usageList, ref uint usageLength, IntPtr preparsedData, byte[] report, uint reportLength);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, IntPtr deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize, out uint requiredSize, IntPtr deviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool ReadFile(IntPtr hFile, IntPtr lpBuffer, uint nNumberOfBytesToRead, out uint lpNumberOfBytesRead, ref OVERLAPPED lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool GetOverlappedResult(IntPtr hFile, ref OVERLAPPED lpOverlapped, out uint lpNumberOfBytesTransferred, [MarshalAs(UnmanagedType.U1)] bool bWait);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool CancelIoEx(IntPtr hFile, IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateEvent(IntPtr lpEventAttributes, [MarshalAs(UnmanagedType.U1)] bool bManualReset, [MarshalAs(UnmanagedType.U1)] bool bInitialState, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool ResetEvent(IntPtr hEvent);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool CloseHandle(IntPtr hObject);

        // =====================================================================
        // WinMM Fallback (winmm.dll, 6-axis) P/Invoke
        // =====================================================================
        private const uint JOYERR_NOERROR = 0;
        private const uint JOY_RETURNALL = 0x000000FF;

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct JOYINFOEX
        {
            public uint dwSize;
            public uint dwFlags;
            public uint dwXpos;
            public uint dwYpos;
            public uint dwZpos;
            public uint dwRpos;
            public uint dwUpos;
            public uint dwVpos;
            public uint dwButtons;
            public uint dwButtonNumber;
            public uint dwPOV;
            public uint dwReserved1;
            public uint dwReserved2;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1, CharSet = CharSet.Unicode)]
        private struct JOYCAPSW
        {
            public ushort wMid;
            public ushort wPid;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szPname;
            public uint wXmin;
            public uint wXmax;
            public uint wYmin;
            public uint wYmax;
            public uint wZmin;
            public uint wZmax;
            public uint wNumButtons;
            public uint wPeriodMin;
            public uint wPeriodMax;
            public uint wRmin;
            public uint wRmax;
            public uint wUmin;
            public uint wUmax;
            public uint wVmin;
            public uint wVmax;
            public uint wCaps;
            public uint wMaxAxes;
            public uint wNumAxes;
            public uint wMaxButtons;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szRegKey;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szOEMVxD;
        }

        [DllImport("winmm.dll")]
        private static extern uint joyGetNumDevs();

        [DllImport("winmm.dll")]
        private static extern uint joyGetPosEx(uint uJoyID, ref JOYINFOEX pji);

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern uint joyGetDevCapsW(UIntPtr uJoyID, ref JOYCAPSW pjc, uint cbjc);

        private static readonly uint JoyInfoExSize = (uint)Marshal.SizeOf<JOYINFOEX>();
        private static readonly uint JoyCapsSize = (uint)Marshal.SizeOf<JOYCAPSW>();

        // =====================================================================
        // State Buffers (zero per-frame GC)
        // =====================================================================
        public readonly float[] RawAxes = new float[AxisCount];
        public readonly bool[] HasAxis = new bool[AxisCount];
        public readonly float[] AxisCenterTrim = new float[AxisCount];
        public readonly float[] AxisCalMin = new float[AxisCount];
        public readonly float[] AxisCalMax = new float[AxisCount];
        private readonly uint[] _winmmAxisMin = new uint[6];
        private readonly uint[] _winmmAxisMax = new uint[6];

        // Direct HID background reader shared state (lock-free atomic/volatile snapshot)
        private readonly float[] _hidSharedAxes = new float[AxisCount];
        private readonly HidAxisSpec[] _hidAxisSpecs = new HidAxisSpec[AxisCount];
        private readonly object _hidStateLock = new object();
        private volatile uint _hidSharedButtons;
        private volatile bool _hidStopRequested;
        private volatile bool _hidThreadRunning;
        private volatile bool _hidThreadDisconnected;
        private int _hidReportCount;
        private Thread _hidReaderThread;
        private IntPtr _hidHandle = INVALID_HANDLE_VALUE;
        private IntPtr _hidPreparsedData = IntPtr.Zero;
        private ushort _hidInputReportLen;
        private bool _directHidUnavailable;

        private string _lastTrimConfigStr;
        private string _lastMinMaxConfigStr;

        private JOYINFOEX _joyInfo;
        private JOYCAPSW _joyCaps;

        private int _activeWinmmId = -1;
        private int _lastConfiguredDeviceIndex = int.MinValue;
        private float _nextScanTime;
        private bool _winmmUnavailable;
        private bool _disposed;

        // Edge-trigger memory for AUX switches & buttons
        private bool _prevDropState;
        private bool _prevModeState;
        private int _prevMode3Pos = -1;
        private bool _prevBellyState;
        private int _prevBelly3Pos = -1;
        private bool _prevArmState;
        private bool _prevArmAxisHigh;
        private bool _prevArmBtnDown;
        private bool _prevDetonateState;
        private bool _auxInitialized;

        // Keyboard fallback throttle memory
        private float _kbThrottle = 0.35f;

        // Interactive Stick Auto-Calibration Wizard state
        private StickWizardStep _wizStep = StickWizardStep.Idle;
        private float _wizTimer;
        private readonly float[] _wizRestSum = new float[AxisCount];
        private readonly float[] _wizRest = new float[AxisCount];
        private readonly float[] _wizMinSeen = new float[AxisCount];
        private readonly float[] _wizMaxSeen = new float[AxisCount];
        private readonly float[] _wizPeakSigned = new float[AxisCount];
        private readonly bool[] _wizAxisUsed = new bool[AxisCount];
        private int _wizSamples;
        private int _wizThrAxis = 2;
        private int _wizYawAxis = 3;
        private int _wizPitAxis = 1;
        private int _wizRolAxis = 0;
        private bool _wizInvThr;
        private bool _wizInvYaw;
        private bool _wizInvPit;
        private bool _wizInvRol;
        private bool _wizThrBottom = true;
        private string _wizStatusMsg = "";
        private int _wizLiveAxis = -1;
        private float _wizLiveDelta;

        public bool IsHidConnected { get; private set; }
        public bool UsingDirectHid { get; private set; }
        public bool UsingHidThisFrame { get; private set; }
        public bool IsWizardActive => _wizStep != StickWizardStep.Idle;
        public int ConnectedDeviceId => UsingDirectHid ? 0 : _activeWinmmId;
        public string DeviceName { get; private set; } = "NONE";
        public string BackendLabel => UsingDirectHid ? $"DirectHID {NumAxes}ch" : $"WinMM {NumAxes}ch";
        public uint RawButtonsMask { get; private set; }
        public int NumAxes { get; private set; }
        public int NumButtons { get; private set; }

        // Final flight inputs
        public float Throttle { get; private set; } // 0..1
        public float Yaw { get; private set; }      // -1..+1
        public float Pitch { get; private set; }    // -1..+1 (positive = nose down / forward)
        public float Roll { get; private set; }     // -1..+1 (positive = bank right)

        // One-shot trigger flags consumed by controller each frame
        public bool DropBombPressed { get; private set; }
        public bool ModeTogglePressed { get; private set; }
        public FlightMode? DirectFlightModeRequest { get; private set; }
        public bool DetonatePressed { get; private set; }
        public bool BellyCamPressed { get; private set; }
        public int? DirectBellyCamStateRequest { get; private set; } // 0=Nose, 1=BellyDay, 2=BellyThermalWhot
        public bool BellyCamImagingPressed { get; private set; }
        public bool ArmTogglePressed { get; private set; }
        public bool? DirectArmStateRequest { get; private set; }

        public FpvHidInput()
        {
            _joyInfo.dwSize = JoyInfoExSize;
            _joyInfo.dwFlags = JOY_RETURNALL;
            for (int i = 0; i < 6; i++)
            {
                _winmmAxisMin[i] = 0;
                _winmmAxisMax[i] = 65535;
            }
            for (int i = 0; i < AxisCount; i++)
            {
                AxisCenterTrim[i] = 0f;
                AxisCalMin[i] = -1f;
                AxisCalMax[i] = 1f;
                HasAxis[i] = false;
            }
            SyncCalibrationFromConfig();
        }

        public void ResetFlightState(float naturalHoverThrottle)
        {
            _kbThrottle = Mathf.Clamp(naturalHoverThrottle, 0.08f, 0.85f);
            _auxInitialized = false;
            ClearEdgeFlags();
        }

        public bool IsAxisAvailable(int axisIndex)
        {
            return IsHidConnected && axisIndex >= 0 && axisIndex < AxisCount && HasAxis[axisIndex];
        }

        /// <summary>
        /// Immediately polls hardware (DirectHID or WinMM) so physical switch states are fresh on launch.
        /// </summary>
        public void PollHardwareNow()
        {
            SyncCalibrationFromConfig();
            bool hidAllowed = FpvConfig.UseFpvController.Value && FpvConfig.RadioPreset.Value != RadioPreset.KeyboardMouseOnly;
            if (hidAllowed)
            {
                _nextScanTime = 0f;
                PollHardwareBackend();
            }
        }

        /// <summary>
        /// Reads the physical 3-position flight-mode switch (e.g. RadioMaster Pocket SB / CH6) if connected.
        /// </summary>
        public bool TryGetPhysicalFlightModeSwitch(out FlightMode mode)
        {
            mode = FlightMode.Acro;
            int modeAxis = FpvConfig.AuxModeToggleChannel.Value;
            if (!IsHidConnected || !FpvConfig.AuxModeIs3PosSwitch.Value || !IsAxisAvailable(modeAxis))
                return false;

            float v = RawAxes[modeAxis];
            mode = v < -0.35f ? FlightMode.Angle : (v > 0.35f ? FlightMode.Acro : FlightMode.Horizon);
            return true;
        }

        private void ClearEdgeFlags()
        {
            DropBombPressed = false;
            ModeTogglePressed = false;
            DirectFlightModeRequest = null;
            DetonatePressed = false;
            BellyCamPressed = false;
            DirectBellyCamStateRequest = null;
            BellyCamImagingPressed = false;
            ArmTogglePressed = false;
            DirectArmStateRequest = null;
        }

        public void StartCalibrationWizard()
        {
            if (FpvConfig.RadioPreset.Value == RadioPreset.KeyboardMouseOnly)
            {
                FpvConfig.RadioPreset.Value = RadioPreset.Custom;
                FpvConfig.UseFpvController.Value = true;
            }
            PollHardwareNow();

            if (!IsHidConnected)
            {
                _wizStep = StickWizardStep.Failed;
                _wizTimer = 2.6f;
                _wizStatusMsg = "No USB HID controller detected! Plug in radio in USB Joystick/HID mode and retry.";
                Plugin.Log?.LogWarning("[FpvDrone] Stick calibration wizard failed: no USB HID device connected.");
                return;
            }

            _wizStep = StickWizardStep.SampleRest;
            _wizTimer = 1.5f;
            _wizSamples = 0;
            _wizLiveAxis = -1;
            _wizLiveDelta = 0f;
            _wizStatusMsg = $"Connected: {DeviceName} [{BackendLabel}]";
            for (int i = 0; i < AxisCount; i++)
            {
                _wizRestSum[i] = 0f;
                _wizRest[i] = RawAxes[i];
                _wizMinSeen[i] = RawAxes[i];
                _wizMaxSeen[i] = RawAxes[i];
                _wizPeakSigned[i] = 0f;
                _wizAxisUsed[i] = false;
            }
            Plugin.Log?.LogInfo($"[FpvDrone] Started Stick Auto-Calibration Wizard for '{DeviceName}' ({BackendLabel}).");
        }

        public void CancelCalibrationWizard()
        {
            if (_wizStep != StickWizardStep.Idle)
            {
                _wizStep = StickWizardStep.Idle;
                Plugin.Log?.LogInfo("[FpvDrone] Stick Auto-Calibration Wizard cancelled.");
            }
        }

        public void FillWizardSnapshot(ref StickWizardSnapshot snap)
        {
            snap.IsActive = _wizStep != StickWizardStep.Idle;
            snap.Step = _wizStep;
            snap.TotalSteps = 6;
            snap.DetectedAxis = _wizLiveAxis;
            snap.DetectedDelta = _wizLiveDelta;
            snap.StatusLine = _wizStatusMsg;

            switch (_wizStep)
            {
                case StickWizardStep.SampleRest:
                    snap.StepNumber = 1;
                    snap.StepProgress = Mathf.Clamp01(1f - _wizTimer / 1.5f);
                    snap.Title = "STEP 1/6 — NEUTRAL BASELINE";
                    snap.Instruction = "KEEP ALL STICKS CENTERED (Throttle at bottom or center). Sampling rest positions...";
                    break;
                case StickWizardStep.MoveThrottle:
                    snap.StepNumber = 2;
                    snap.StepProgress = Mathf.Clamp01(1f - _wizTimer / 3.0f);
                    snap.Title = "STEP 2/6 — THROTTLE AXIS";
                    snap.Instruction = "Move ONLY THROTTLE stick full UP & DOWN (press [SPACE] or wait 3s)...";
                    break;
                case StickWizardStep.MoveYawRight:
                    snap.StepNumber = 3;
                    snap.StepProgress = Mathf.Clamp01(1f - _wizTimer / 2.5f);
                    snap.Title = "STEP 3/6 — YAW AXIS";
                    snap.Instruction = "Hold ONLY YAW stick full RIGHT (press [SPACE] or wait)...";
                    break;
                case StickWizardStep.MovePitchForward:
                    snap.StepNumber = 4;
                    snap.StepProgress = Mathf.Clamp01(1f - _wizTimer / 2.5f);
                    snap.Title = "STEP 4/6 — PITCH AXIS";
                    snap.Instruction = "Hold ONLY PITCH stick full FORWARD / UP (press [SPACE] or wait)...";
                    break;
                case StickWizardStep.MoveRollRight:
                    snap.StepNumber = 5;
                    snap.StepProgress = Mathf.Clamp01(1f - _wizTimer / 2.5f);
                    snap.Title = "STEP 5/6 — ROLL AXIS";
                    snap.Instruction = "Hold ONLY ROLL stick full RIGHT (press [SPACE] or wait)...";
                    break;
                case StickWizardStep.CaptureCenter:
                    snap.StepNumber = 6;
                    snap.StepProgress = Mathf.Clamp01(1f - _wizTimer / 1.5f);
                    snap.Title = "STEP 6/6 — CENTER TRIM & SAVE";
                    snap.Instruction = "Release sticks to CENTER — capturing exact center trim & saving to F12 config...";
                    break;
                case StickWizardStep.Done:
                    snap.StepNumber = 6;
                    snap.StepProgress = 1f;
                    snap.Title = "CALIBRATION SAVED!";
                    snap.Instruction = "All axes, polarity, endpoints, and trims persisted to F12 config.";
                    break;
                case StickWizardStep.Failed:
                    snap.StepNumber = 0;
                    snap.StepProgress = 0f;
                    snap.Title = "CALIBRATION ABORTED";
                    snap.Instruction = "Retry with [F10] or select a RadioPreset in F12.";
                    break;
                default:
                    snap.StepNumber = 0;
                    snap.StepProgress = 0f;
                    snap.Title = "";
                    snap.Instruction = "";
                    break;
            }
        }

        public void Poll(float dt, FlightMode flightMode, float naturalHoverThrottle, bool pollFlightActions)
        {
            ClearEdgeFlags();
            UsingHidThisFrame = false;
            SyncCalibrationFromConfig();

            bool hidAllowed = FpvConfig.UseFpvController.Value && FpvConfig.RadioPreset.Value != RadioPreset.KeyboardMouseOnly;
            if (hidAllowed)
            {
                PollHardwareBackend();
            }
            else if (IsHidConnected)
            {
                DisconnectHid();
            }

            if (_wizStep != StickWizardStep.Idle)
            {
                StepWizard(Time.unscaledDeltaTime);
                Throttle = Mathf.Clamp(naturalHoverThrottle, 0.1f, 0.8f);
                Yaw = 0f;
                Pitch = 0f;
                Roll = 0f;
                return;
            }

            float hidThrottle = 0f;
            float hidYaw = 0f;
            float hidPitch = 0f;
            float hidRoll = 0f;

            if (IsHidConnected)
            {
                float deadzone = FpvConfig.StickDeadzone.Value;

                float rawThr = ReadCalibratedAxis(FpvConfig.ThrottleAxis.Value, FpvConfig.InvertThrottle.Value, !FpvConfig.ThrottleIsZeroAtBottom.Value);
                float rawYaw = ReadCalibratedAxis(FpvConfig.YawAxis.Value, FpvConfig.InvertYaw.Value, true);
                float rawPit = ReadCalibratedAxis(FpvConfig.PitchAxis.Value, FpvConfig.InvertPitch.Value, true);
                float rawRol = ReadCalibratedAxis(FpvConfig.RollAxis.Value, FpvConfig.InvertRoll.Value, true);

                if (FpvConfig.ThrottleIsZeroAtBottom.Value)
                {
                    hidThrottle = Mathf.Clamp01((rawThr + 1f) * 0.5f);
                }
                else
                {
                    float centered = ApplyDeadzone(rawThr, deadzone);
                    hidThrottle = Mathf.Clamp01(0.5f + centered * 0.5f);
                }

                hidYaw = ApplyDeadzone(rawYaw, deadzone);
                hidPitch = ApplyDeadzone(rawPit, deadzone);
                hidRoll = ApplyDeadzone(rawRol, deadzone);

                if (pollFlightActions)
                {
                    EvaluateHidAuxTriggers();
                }
            }

            // Keyboard + Mouse fallback
            bool kbActive = false;
            float kbPitch = 0f;
            float kbRoll = 0f;
            float kbYaw = 0f;

            bool selfLevelMode = flightMode == FlightMode.Angle || flightMode == FlightMode.Horizon;

            if (pollFlightActions)
            {
                if (Input.GetKey(KeyCode.W)) { kbPitch += 1f; kbActive = true; }
                if (Input.GetKey(KeyCode.S)) { kbPitch -= 1f; kbActive = true; }
                if (Input.GetKey(KeyCode.D)) { kbRoll += 1f; kbActive = true; }
                if (Input.GetKey(KeyCode.A)) { kbRoll -= 1f; kbActive = true; }
                if (Input.GetKey(KeyCode.E)) { kbYaw += 1f; kbActive = true; }
                if (Input.GetKey(KeyCode.Q)) { kbYaw -= 1f; kbActive = true; }

                bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);

                if (selfLevelMode)
                {
                    float hover = Mathf.Clamp(naturalHoverThrottle, 0.08f, 0.85f);
                    if (shift)
                    {
                        _kbThrottle = Mathf.MoveTowards(_kbThrottle, 1.0f, dt * 2.4f);
                        kbActive = true;
                    }
                    else if (ctrl)
                    {
                        _kbThrottle = Mathf.MoveTowards(_kbThrottle, 0.04f, dt * 2.4f);
                        kbActive = true;
                    }
                    else
                    {
                        _kbThrottle = hover;
                    }
                }
                else
                {
                    if (shift)
                    {
                        _kbThrottle = Mathf.Clamp01(_kbThrottle + dt * 0.72f);
                        kbActive = true;
                    }
                    else if (ctrl)
                    {
                        _kbThrottle = Mathf.Clamp01(_kbThrottle - dt * 0.82f);
                        kbActive = true;
                    }
                }

                // Strictly mute Mouse X / Mouse Y whenever a USB HID radio/controller is connected
                bool allowMouseSteering = !IsHidConnected || !hidAllowed;
                if (allowMouseSteering && !Cursor.visible)
                {
                    float mx = Input.GetAxisRaw("Mouse X");
                    float my = Input.GetAxisRaw("Mouse Y");
                    if (Mathf.Abs(mx) > 0.001f || Mathf.Abs(my) > 0.001f)
                    {
                        float sens = FpvConfig.MouseSensitivity.Value * 0.22f;
                        kbPitch = Mathf.Clamp(kbPitch + my * sens, -1f, 1f);
                        if (selfLevelMode)
                        {
                            kbYaw = Mathf.Clamp(kbYaw + mx * sens, -1f, 1f);
                        }
                        else
                        {
                            kbRoll = Mathf.Clamp(kbRoll + mx * sens, -1f, 1f);
                        }
                        kbActive = true;
                    }
                }

                // Keyboard action hotkeys (edge-triggered)
                if (Input.GetKeyDown(FpvConfig.KeyDropBomb.Value)) DropBombPressed = true;
                if (Input.GetKeyDown(FpvConfig.KeyToggleFlightMode.Value)) ModeTogglePressed = true;
                if (Input.GetKeyDown(FpvConfig.KeyDetonate.Value)) DetonatePressed = true;
                if (Input.GetKeyDown(FpvConfig.KeyBellyCam.Value)) BellyCamPressed = true;
                if (Input.GetKeyDown(FpvConfig.KeyBellyCamImaging.Value)) BellyCamImagingPressed = true;
                if (Input.GetKeyDown(FpvConfig.KeyToggleArm.Value)) ArmTogglePressed = true;
            }

            bool hidSticksMoved = IsHidConnected && (Mathf.Abs(hidYaw) > 0.01f || Mathf.Abs(hidPitch) > 0.01f || Mathf.Abs(hidRoll) > 0.01f);
            if (IsHidConnected && (!kbActive || hidSticksMoved))
            {
                UsingHidThisFrame = true;
                Throttle = hidThrottle;
                Yaw = hidYaw;
                Pitch = hidPitch;
                Roll = hidRoll;
            }
            else
            {
                UsingHidThisFrame = false;
                Throttle = _kbThrottle;
                Yaw = kbYaw;
                Pitch = kbPitch;
                Roll = kbRoll;
            }
        }

        // =====================================================================
        // Hardware Polling Orchestrator (Direct HID 8ch -> WinMM 6ch fallback)
        // =====================================================================
        private void PollHardwareBackend()
        {
            if (_disposed)
                return;

            int cfgIndex = FpvConfig.ControllerDeviceIndex.Value;
            if (cfgIndex != _lastConfiguredDeviceIndex)
            {
                _lastConfiguredDeviceIndex = cfgIndex;
                DisconnectHid();
                _nextScanTime = 0f;
            }

            // 1. If already connected on Direct HID background thread, copy latest snapshot
            if (UsingDirectHid)
            {
                if (_hidThreadDisconnected || !_hidThreadRunning)
                {
                    DisconnectHid();
                    _nextScanTime = Time.unscaledTime + 1.5f;
                    return;
                }

                lock (_hidStateLock)
                {
                    for (int i = 0; i < AxisCount; i++)
                    {
                        RawAxes[i] = _hidSharedAxes[i];
                    }
                }
                RawButtonsMask = _hidSharedButtons;
                IsHidConnected = true;
                return;
            }

            // 2. If already connected on WinMM fallback, poll WinMM
            if (_activeWinmmId >= 0)
            {
                PollWinmmActive();
                return;
            }

            // 3. Not connected yet -> scan periodically (every 1.5s)
            if (Time.unscaledTime < _nextScanTime)
                return;

            _nextScanTime = Time.unscaledTime + 1.5f;

            // Prefer native 8-channel Direct HID first
            if (!_directHidUnavailable && TryOpenDirectHid(cfgIndex))
            {
                return;
            }

            // Automatic fallback to winmm.dll (6-channel)
            if (!_winmmUnavailable)
            {
                TryDiscoverWinmmDevice(cfgIndex);
            }
        }

        // =====================================================================
        // Native 8-Channel Direct HID Reader (hid.dll + setupapi.dll)
        // =====================================================================
        private bool TryOpenDirectHid(int cfgIndex)
        {
            try
            {
                HidD_GetHidGuid(out Guid hidGuid);
                IntPtr devInfo = SetupDiGetClassDevsW(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
                if (devInfo == INVALID_HANDLE_VALUE || devInfo == IntPtr.Zero)
                    return false;

                var candidates = new List<HidCandidate>(4);
                try
                {
                    var ifaceData = new SP_DEVICE_INTERFACE_DATA
                    {
                        cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>()
                    };

                    for (uint idx = 0; SetupDiEnumDeviceInterfaces(devInfo, IntPtr.Zero, ref hidGuid, idx, ref ifaceData); idx++)
                    {
                        SetupDiGetDeviceInterfaceDetailW(devInfo, ref ifaceData, IntPtr.Zero, 0, out uint reqSize, IntPtr.Zero);
                        if (reqSize == 0 || reqSize > 4096)
                            continue;

                        IntPtr detailBuf = Marshal.AllocHGlobal((int)reqSize);
                        string devicePath = null;
                        try
                        {
                            Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
                            if (SetupDiGetDeviceInterfaceDetailW(devInfo, ref ifaceData, detailBuf, reqSize, out _, IntPtr.Zero))
                            {
                                devicePath = Marshal.PtrToStringUni(IntPtr.Add(detailBuf, 4));
                            }
                        }
                        finally
                        {
                            Marshal.FreeHGlobal(detailBuf);
                        }

                        if (string.IsNullOrEmpty(devicePath))
                            continue;

                        ProbeHidCandidate(devicePath, candidates);
                    }
                }
                finally
                {
                    SetupDiDestroyDeviceInfoList(devInfo);
                }

                if (candidates.Count == 0)
                    return false;

                HidCandidate chosen = null;
                if (cfgIndex >= 0)
                {
                    if (cfgIndex < candidates.Count)
                        chosen = candidates[cfgIndex];
                    else
                        return false; // Let winmm fallback try explicit ControllerDeviceIndex
                }
                else
                {
                    // Prioritize EdgeTX/RadioMaster (VID 0x1209), then highest axis count
                    int bestScore = int.MinValue;
                    for (int i = 0; i < candidates.Count; i++)
                    {
                        HidCandidate c = candidates[i];
                        int score = c.AxisCountFound * 10;
                        if (c.VendorId == VID_EDGETX_RADIOMASTER)
                            score += 1000;
                        if (score > bestScore)
                        {
                            bestScore = score;
                            chosen = c;
                        }
                    }
                }

                if (chosen == null)
                    return false;

                return OpenDirectHidDevice(chosen);
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
            {
                _directHidUnavailable = true;
                Plugin.Log?.LogWarning($"Direct hid.dll unavailable; falling back to winmm.dll ({ex.Message}).");
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"Direct HID discovery warning: {ex.Message}");
                return false;
            }
        }

        private static void ProbeHidCandidate(string devicePath, List<HidCandidate> candidates)
        {
            IntPtr h = CreateFileW(devicePath, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            if (h == INVALID_HANDLE_VALUE || h == IntPtr.Zero)
                return;

            IntPtr preparsed = IntPtr.Zero;
            try
            {
                if (!HidD_GetPreparsedData(h, out preparsed) || preparsed == IntPtr.Zero)
                    return;

                if (HidP_GetCaps(preparsed, out HIDP_CAPS caps) != HIDP_STATUS_SUCCESS)
                    return;

                if (caps.UsagePage != USAGE_PAGE_GENERIC_DESKTOP ||
                    (caps.Usage != USAGE_JOYSTICK && caps.Usage != USAGE_GAMEPAD))
                    return;

                if (caps.InputReportByteLength == 0 || caps.NumberInputValueCaps == 0)
                    return;

                ushort vcCount = caps.NumberInputValueCaps;
                var valueCaps = new HIDP_VALUE_CAPS[vcCount];
                if (HidP_GetValueCaps(HIDP_INPUT, valueCaps, ref vcCount, preparsed) != HIDP_STATUS_SUCCESS)
                    return;

                int axesFound = 0;
                uint axisMask = 0;
                for (int i = 0; i < vcCount; i++)
                {
                    HIDP_VALUE_CAPS vc = valueCaps[i];
                    if (vc.UsagePage != USAGE_PAGE_GENERIC_DESKTOP)
                        continue;

                    ushort uStart = vc.UsageMin;
                    ushort uEnd = vc.IsRange ? vc.UsageMax : vc.UsageMin;
                    for (ushort u = uStart; u <= uEnd; u++)
                    {
                        if (u >= 0x30 && u <= 0x37)
                        {
                            int slot = u - 0x30;
                            if ((axisMask & (1u << slot)) == 0)
                            {
                                axisMask |= (1u << slot);
                                axesFound++;
                            }
                        }
                    }
                }

                if (axesFound < 4)
                    return;

                var attrs = new HIDD_ATTRIBUTES { Size = (uint)Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                HidD_GetAttributes(h, ref attrs);

                string prodName = ReadHidProductString(h);
                if (string.IsNullOrEmpty(prodName))
                    prodName = $"HID Joystick (VID:{attrs.VendorID:X4} PID:{attrs.ProductID:X4})";

                candidates.Add(new HidCandidate
                {
                    DevicePath = devicePath,
                    ProductName = prodName,
                    VendorId = attrs.VendorID,
                    ProductId = attrs.ProductID,
                    AxisCountFound = axesFound,
                    ButtonCapCount = caps.NumberInputButtonCaps
                });
            }
            finally
            {
                if (preparsed != IntPtr.Zero) HidD_FreePreparsedData(preparsed);
                CloseHandle(h);
            }
        }

        private bool OpenDirectHidDevice(HidCandidate cand)
        {
            StopDirectHid();

            IntPtr h = CreateFileW(cand.DevicePath, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            if (h == INVALID_HANDLE_VALUE || h == IntPtr.Zero)
                return false;

            IntPtr preparsed = IntPtr.Zero;
            try
            {
                HidD_SetNumInputBuffers(h, 4);

                if (!HidD_GetPreparsedData(h, out preparsed) || preparsed == IntPtr.Zero)
                {
                    CloseHandle(h);
                    return false;
                }

                if (HidP_GetCaps(preparsed, out HIDP_CAPS caps) != HIDP_STATUS_SUCCESS || caps.InputReportByteLength == 0)
                {
                    HidD_FreePreparsedData(preparsed);
                    CloseHandle(h);
                    return false;
                }

                ushort vcCount = caps.NumberInputValueCaps;
                var valueCaps = new HIDP_VALUE_CAPS[vcCount];
                if (HidP_GetValueCaps(HIDP_INPUT, valueCaps, ref vcCount, preparsed) != HIDP_STATUS_SUCCESS)
                {
                    HidD_FreePreparsedData(preparsed);
                    CloseHandle(h);
                    return false;
                }

                for (int i = 0; i < AxisCount; i++)
                {
                    _hidAxisSpecs[i] = default;
                    HasAxis[i] = false;
                    _hidSharedAxes[i] = 0f;
                    RawAxes[i] = 0f;
                }

                int foundAxes = 0;
                for (int i = 0; i < vcCount; i++)
                {
                    HIDP_VALUE_CAPS vc = valueCaps[i];
                    if (vc.UsagePage != USAGE_PAGE_GENERIC_DESKTOP)
                        continue;

                    ushort uStart = vc.UsageMin;
                    ushort uEnd = vc.IsRange ? vc.UsageMax : vc.UsageMin;
                    for (ushort u = uStart; u <= uEnd; u++)
                    {
                        if (u >= 0x30 && u <= 0x37)
                        {
                            int slot = u - 0x30;
                            if (!_hidAxisSpecs[slot].Present)
                            {
                                _hidAxisSpecs[slot] = new HidAxisSpec
                                {
                                    Present = true,
                                    Usage = u,
                                    LogicalMin = vc.LogicalMin,
                                    LogicalMax = vc.LogicalMax,
                                    BitSize = vc.BitSize
                                };
                                HasAxis[slot] = true;
                                foundAxes++;
                            }
                        }
                    }
                }

                _hidHandle = h;
                _hidPreparsedData = preparsed;
                _hidInputReportLen = caps.InputReportByteLength;
                _hidSharedButtons = 0;
                _hidStopRequested = false;
                _hidThreadDisconnected = false;
                _hidThreadRunning = true;
                Interlocked.Exchange(ref _hidReportCount, 0);

                _hidReaderThread = new Thread(DirectHidReaderLoop)
                {
                    Name = "FpvDrone-DirectHID",
                    IsBackground = true
                };
                _hidReaderThread.Start();

                // Briefly allow the first ~200Hz HID report to land (<=15ms one-time on connect) so physical switches are immediately live
                for (int wait = 0; wait < 5 && Volatile.Read(ref _hidReportCount) == 0 && _hidThreadRunning; wait++)
                {
                    Thread.Sleep(3);
                }

                lock (_hidStateLock)
                {
                    for (int i = 0; i < AxisCount; i++)
                        RawAxes[i] = _hidSharedAxes[i];
                }
                RawButtonsMask = _hidSharedButtons;

                UsingDirectHid = true;
                IsHidConnected = true;
                _activeWinmmId = -1;
                DeviceName = cand.ProductName;
                NumAxes = foundAxes;
                NumButtons = Math.Max(cand.ButtonCapCount, 24);
                _auxInitialized = false;

                Plugin.Log?.LogInfo($"[FpvDrone] Connected DirectHID {foundAxes}ch: '{DeviceName}' (VID=0x{cand.VendorId:X4} PID=0x{cand.ProductId:X4}, report={_hidInputReportLen}B)");
                return true;
            }
            catch (Exception ex)
            {
                if (preparsed != IntPtr.Zero) HidD_FreePreparsedData(preparsed);
                if (h != INVALID_HANDLE_VALUE && h != IntPtr.Zero) CloseHandle(h);
                Plugin.Log?.LogWarning($"OpenDirectHidDevice warning: {ex.Message}");
                return false;
            }
        }

        private void DirectHidReaderLoop()
        {
            IntPtr handle = _hidHandle;
            IntPtr preparsed = _hidPreparsedData;
            ushort reportLen = _hidInputReportLen;
            byte[] reportBuf = new byte[reportLen];
            ushort[] buttonUsages = new ushort[64];
            float[] localAxes = new float[AxisCount];

            GCHandle pinnedBuf = default;
            IntPtr readEvent = IntPtr.Zero;

            try
            {
                pinnedBuf = GCHandle.Alloc(reportBuf, GCHandleType.Pinned);
                IntPtr bufPtr = pinnedBuf.AddrOfPinnedObject();
                readEvent = CreateEvent(IntPtr.Zero, true, false, null);
                if (readEvent == IntPtr.Zero)
                {
                    _hidThreadDisconnected = true;
                    return;
                }

                var ov = new OVERLAPPED();

                while (!_hidStopRequested)
                {
                    ResetEvent(readEvent);
                    ov.Internal = IntPtr.Zero;
                    ov.InternalHigh = IntPtr.Zero;
                    ov.Offset = 0;
                    ov.OffsetHigh = 0;
                    ov.EventHandle = readEvent;

                    uint bytesRead;
                    bool ok = ReadFile(handle, bufPtr, reportLen, out bytesRead, ref ov);
                    if (!ok)
                    {
                        int err = Marshal.GetLastWin32Error();
                        if (err == ERROR_IO_PENDING)
                        {
                            bool completed = false;
                            while (!_hidStopRequested)
                            {
                                uint waitRes = WaitForSingleObject(readEvent, 50);
                                if (waitRes == WAIT_OBJECT_0)
                                {
                                    completed = GetOverlappedResult(handle, ref ov, out bytesRead, false);
                                    break;
                                }
                                if (waitRes != WAIT_TIMEOUT)
                                {
                                    completed = false;
                                    break;
                                }
                            }

                            if (_hidStopRequested || !completed)
                            {
                                CancelIoEx(handle, IntPtr.Zero);
                                if (!_hidStopRequested)
                                    _hidThreadDisconnected = true;
                                break;
                            }
                        }
                        else
                        {
                            if (!_hidStopRequested)
                                _hidThreadDisconnected = true;
                            break;
                        }
                    }

                    if (bytesRead == 0)
                        continue;

                    // Decode usages 0x30..0x37 -> Axes 0..7
                    for (int i = 0; i < AxisCount; i++)
                    {
                        HidAxisSpec spec = _hidAxisSpecs[i];
                        if (!spec.Present)
                        {
                            localAxes[i] = 0f;
                            continue;
                        }

                        if (HidP_GetUsageValue(HIDP_INPUT, USAGE_PAGE_GENERIC_DESKTOP, 0, spec.Usage, out uint rawVal, preparsed, reportBuf, reportLen) == HIDP_STATUS_SUCCESS)
                        {
                            int signedVal;
                            if (spec.LogicalMin < 0 && spec.BitSize > 0 && spec.BitSize < 32)
                            {
                                uint signBit = 1u << (spec.BitSize - 1);
                                signedVal = (rawVal & signBit) != 0
                                    ? unchecked((int)(rawVal | (~0u << spec.BitSize)))
                                    : (int)rawVal;
                            }
                            else
                            {
                                signedVal = unchecked((int)rawVal);
                            }

                            localAxes[i] = NormalizeSignedAxis(signedVal, spec.LogicalMin, spec.LogicalMax);
                        }
                    }

                    // Decode UsagePage 0x09 buttons -> 32-bit mask (only overwrite on valid button report)
                    uint usageLen = (uint)buttonUsages.Length;
                    if (HidP_GetUsages(HIDP_INPUT, USAGE_PAGE_BUTTON, 0, buttonUsages, ref usageLen, preparsed, reportBuf, reportLen) == HIDP_STATUS_SUCCESS)
                    {
                        uint btnMask = 0;
                        for (uint b = 0; b < usageLen; b++)
                        {
                            ushort btnUsage = buttonUsages[b];
                            if (btnUsage >= 1 && btnUsage <= 32)
                            {
                                btnMask |= 1u << (btnUsage - 1);
                            }
                        }
                        _hidSharedButtons = btnMask;
                    }

                    lock (_hidStateLock)
                    {
                        for (int i = 0; i < AxisCount; i++)
                            _hidSharedAxes[i] = localAxes[i];
                    }
                    Interlocked.Increment(ref _hidReportCount);
                }
            }
            catch
            {
                if (!_hidStopRequested)
                    _hidThreadDisconnected = true;
            }
            finally
            {
                try
                {
                    if (handle != INVALID_HANDLE_VALUE && handle != IntPtr.Zero)
                        CancelIoEx(handle, IntPtr.Zero);
                }
                catch { }

                if (readEvent != IntPtr.Zero)
                {
                    CloseHandle(readEvent);
                }
                if (pinnedBuf.IsAllocated)
                {
                    pinnedBuf.Free();
                }
                if (preparsed != IntPtr.Zero)
                {
                    try { HidD_FreePreparsedData(preparsed); } catch { }
                }
                if (handle != INVALID_HANDLE_VALUE && handle != IntPtr.Zero)
                {
                    try { CloseHandle(handle); } catch { }
                }

                _hidHandle = INVALID_HANDLE_VALUE;
                _hidPreparsedData = IntPtr.Zero;
                _hidThreadRunning = false;
            }
        }

        private void StopDirectHid()
        {
            _hidStopRequested = true;
            IntPtr h = _hidHandle;
            if (h != INVALID_HANDLE_VALUE && h != IntPtr.Zero)
            {
                try { CancelIoEx(h, IntPtr.Zero); } catch { }
            }

            Thread t = _hidReaderThread;
            _hidReaderThread = null;
            if (t != null && t.IsAlive)
            {
                try { t.Join(250); } catch { }
            }

            UsingDirectHid = false;
            _hidThreadRunning = false;
            _hidThreadDisconnected = false;
        }

        private static string ReadHidProductString(IntPtr handle)
        {
            byte[] buf = new byte[256];
            if (!HidD_GetProductString(handle, buf, (uint)buf.Length))
                return null;

            string raw = Encoding.Unicode.GetString(buf);
            int nul = raw.IndexOf('\0');
            if (nul >= 0) raw = raw.Substring(0, nul);
            return raw.Trim();
        }

        private static float NormalizeSignedAxis(int val, int min, int max)
        {
            if (max <= min) return 0f;
            double t = ((double)val - (double)min) / ((double)max - (double)min);
            return Mathf.Clamp((float)(t * 2.0 - 1.0), -1f, 1f);
        }

        // =====================================================================
        // WinMM 6-Channel Fallback (winmm.dll)
        // =====================================================================
        private void PollWinmmActive()
        {
            _joyInfo.dwSize = JoyInfoExSize;
            _joyInfo.dwFlags = JOY_RETURNALL;
            uint res;
            try
            {
                res = joyGetPosEx((uint)_activeWinmmId, ref _joyInfo);
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
            {
                _winmmUnavailable = true;
                DisconnectHid();
                Plugin.Log?.LogWarning($"winmm.dll unavailable; disabling USB HID polling ({ex.Message}).");
                return;
            }

            if (res != JOYERR_NOERROR)
            {
                DisconnectHid();
                _nextScanTime = Time.unscaledTime + 1.5f;
                return;
            }

            // Map winmm.dll fields into TRUE USB HID axis/channel order (EdgeTX/OpenTX/RadioMaster/Xbox):
            //   winmm dwXpos -> HID X  (0x30) = Axis 0 (CH1 Roll)
            //   winmm dwYpos -> HID Y  (0x31) = Axis 1 (CH2 Pitch)
            //   winmm dwZpos -> HID Z  (0x32) = Axis 2 (CH3 Throttle)
            //   winmm dwUpos -> HID Rx (0x33) = Axis 3 (CH4 Yaw)
            //   winmm dwVpos -> HID Ry (0x34) = Axis 4 (CH5 AUX1)
            //   winmm dwRpos -> HID Rz (0x35) = Axis 5 (CH6 AUX2 Mode Switch)
            RawAxes[0] = NormalizeAxis(_joyInfo.dwXpos, _winmmAxisMin[0], _winmmAxisMax[0]);
            RawAxes[1] = NormalizeAxis(_joyInfo.dwYpos, _winmmAxisMin[1], _winmmAxisMax[1]);
            RawAxes[2] = NormalizeAxis(_joyInfo.dwZpos, _winmmAxisMin[2], _winmmAxisMax[2]);
            RawAxes[3] = NormalizeAxis(_joyInfo.dwUpos, _winmmAxisMin[3], _winmmAxisMax[3]);
            RawAxes[4] = NormalizeAxis(_joyInfo.dwVpos, _winmmAxisMin[4], _winmmAxisMax[4]);
            RawAxes[5] = NormalizeAxis(_joyInfo.dwRpos, _winmmAxisMin[5], _winmmAxisMax[5]);
            RawAxes[6] = 0f;
            RawAxes[7] = 0f;
            RawButtonsMask = _joyInfo.dwButtons;
            IsHidConnected = true;
        }

        private void TryDiscoverWinmmDevice(int cfgIndex)
        {
            uint maxDevs;
            try
            {
                maxDevs = joyGetNumDevs();
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
            {
                _winmmUnavailable = true;
                Plugin.Log?.LogWarning($"winmm.dll unavailable; disabling USB HID polling ({ex.Message}).");
                return;
            }
            catch
            {
                return;
            }

            if (maxDevs == 0)
                return;

            uint limit = Math.Min(maxDevs, 16u);
            if (cfgIndex >= 0 && cfgIndex < (int)limit)
            {
                ProbeWinmmDevice((uint)cfgIndex);
                return;
            }

            for (uint id = 0; id < limit; id++)
            {
                if (ProbeWinmmDevice(id))
                    return;
            }
        }

        private bool ProbeWinmmDevice(uint id)
        {
            _joyInfo.dwSize = JoyInfoExSize;
            _joyInfo.dwFlags = JOY_RETURNALL;
            try
            {
                if (joyGetPosEx(id, ref _joyInfo) != JOYERR_NOERROR)
                    return false;
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
            {
                _winmmUnavailable = true;
                return false;
            }

            _joyCaps = default;
            uint capsRes;
            try
            {
                capsRes = joyGetDevCapsW((UIntPtr)id, ref _joyCaps, JoyCapsSize);
            }
            catch
            {
                capsRes = 1u;
            }

            if (capsRes == JOYERR_NOERROR)
            {
                _winmmAxisMin[0] = _joyCaps.wXmin; _winmmAxisMax[0] = _joyCaps.wXmax;
                _winmmAxisMin[1] = _joyCaps.wYmin; _winmmAxisMax[1] = _joyCaps.wYmax;
                _winmmAxisMin[2] = _joyCaps.wZmin; _winmmAxisMax[2] = _joyCaps.wZmax;
                _winmmAxisMin[3] = _joyCaps.wUmin; _winmmAxisMax[3] = _joyCaps.wUmax;
                _winmmAxisMin[4] = _joyCaps.wVmin; _winmmAxisMax[4] = _joyCaps.wVmax;
                _winmmAxisMin[5] = _joyCaps.wRmin; _winmmAxisMax[5] = _joyCaps.wRmax;
                NumAxes = Math.Min((int)_joyCaps.wNumAxes, 6);
                NumButtons = (int)_joyCaps.wNumButtons;
                string pname = string.IsNullOrWhiteSpace(_joyCaps.szPname) ? $"USB HID #{id}" : _joyCaps.szPname.Trim();
                DeviceName = pname;
            }
            else
            {
                for (int i = 0; i < 6; i++)
                {
                    _winmmAxisMin[i] = 0;
                    _winmmAxisMax[i] = 65535;
                }
                NumAxes = 6;
                NumButtons = 32;
                DeviceName = $"USB HID #{id}";
            }

            for (int i = 0; i < AxisCount; i++)
            {
                HasAxis[i] = i < 6;
                RawAxes[i] = 0f;
            }

            UsingDirectHid = false;
            _activeWinmmId = (int)id;
            IsHidConnected = true;
            _auxInitialized = false;
            PollWinmmActive();
            Plugin.Log?.LogInfo($"[FpvDrone] Connected WinMM 6ch fallback [{id}]: {DeviceName} ({NumAxes} axes, {NumButtons} buttons)");
            return true;
        }

        private void DisconnectHid()
        {
            bool wasConnected = IsHidConnected;
            string prevName = DeviceName;

            StopDirectHid();
            _activeWinmmId = -1;
            UsingDirectHid = false;
            IsHidConnected = false;
            DeviceName = "NONE";
            RawButtonsMask = 0;
            NumAxes = 0;
            NumButtons = 0;
            for (int i = 0; i < AxisCount; i++)
            {
                RawAxes[i] = 0f;
                HasAxis[i] = false;
            }
            _auxInitialized = false;

            if (wasConnected)
            {
                Plugin.Log?.LogInfo($"[FpvDrone] Disconnected USB HID FPV Controller: {prevName}");
            }
        }

        // =====================================================================
        // Stick Auto-Calibration Wizard (8-axis aware)
        // =====================================================================
        private void StepWizard(float dt)
        {
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                CancelCalibrationWizard();
                return;
            }

            _wizTimer -= Mathf.Clamp(dt, 0.001f, 0.1f);
            bool skipEarly = Input.GetKeyDown(KeyCode.Space);

            if (_wizStep == StickWizardStep.Done || _wizStep == StickWizardStep.Failed)
            {
                if (_wizTimer <= 0f || skipEarly)
                    _wizStep = StickWizardStep.Idle;
                return;
            }

            if (!IsHidConnected)
            {
                _wizStep = StickWizardStep.Failed;
                _wizTimer = 2.4f;
                _wizStatusMsg = "Controller disconnected mid-calibration.";
                return;
            }

            switch (_wizStep)
            {
                case StickWizardStep.SampleRest:
                    for (int i = 0; i < AxisCount; i++)
                        _wizRestSum[i] += RawAxes[i];
                    _wizSamples++;
                    if (_wizTimer <= 0f && _wizSamples > 0)
                    {
                        for (int i = 0; i < AxisCount; i++)
                        {
                            _wizRest[i] = _wizRestSum[i] / _wizSamples;
                            _wizMinSeen[i] = _wizRest[i];
                            _wizMaxSeen[i] = _wizRest[i];
                            _wizPeakSigned[i] = 0f;
                        }
                        _wizStep = StickWizardStep.MoveThrottle;
                        _wizTimer = 3.0f;
                        _wizStatusMsg = "Sweep THROTTLE full UP & DOWN now...";
                    }
                    break;

                case StickWizardStep.MoveThrottle:
                {
                    int bestAxis = -1;
                    float bestSpan = 0f;
                    for (int i = 0; i < AxisCount; i++)
                    {
                        if (!HasAxis[i]) continue;
                        float v = RawAxes[i];
                        if (v < _wizMinSeen[i]) _wizMinSeen[i] = v;
                        if (v > _wizMaxSeen[i]) _wizMaxSeen[i] = v;
                        float span = _wizMaxSeen[i] - _wizMinSeen[i];
                        if (span > bestSpan)
                        {
                            bestSpan = span;
                            bestAxis = i;
                        }
                    }
                    _wizLiveAxis = bestAxis;
                    _wizLiveDelta = bestSpan;
                    if (bestAxis >= 0 && bestSpan >= 0.25f)
                        _wizStatusMsg = $"Detected candidate: AX{bestAxis} (span {bestSpan:F2})";

                    if (_wizTimer <= 0f || (skipEarly && bestSpan >= 0.25f))
                    {
                        if (bestAxis < 0 || bestSpan < 0.25f)
                        {
                            _wizThrAxis = FpvConfig.ThrottleAxis.Value;
                            _wizInvThr = FpvConfig.InvertThrottle.Value;
                            _wizThrBottom = FpvConfig.ThrottleIsZeroAtBottom.Value;
                            _wizStatusMsg = $"No throttle movement detected — keeping AX{_wizThrAxis}.";
                        }
                        else
                        {
                            _wizThrAxis = bestAxis;
                            _wizAxisUsed[bestAxis] = true;
                            float rest = _wizRest[bestAxis];
                            float minV = _wizMinSeen[bestAxis];
                            float maxV = _wizMaxSeen[bestAxis];
                            AxisCalMin[bestAxis] = Mathf.Clamp(minV, -1f, 0.2f);
                            AxisCalMax[bestAxis] = Mathf.Clamp(maxV, -0.2f, 1f);

                            if (Mathf.Abs(rest) > 0.55f)
                            {
                                _wizThrBottom = true;
                                _wizInvThr = rest > 0f;
                            }
                            else
                            {
                                _wizThrBottom = false;
                                _wizInvThr = false;
                            }
                            _wizStatusMsg = $"THROTTLE -> AX{_wizThrAxis} ({(_wizThrBottom ? "0-Bottom" : "Centered")}, inv={_wizInvThr})";
                        }

                        ResetPeakTrackers();
                        _wizStep = StickWizardStep.MoveYawRight;
                        _wizTimer = 2.5f;
                    }
                    break;
                }

                case StickWizardStep.MoveYawRight:
                    TrackSingleAxisStep(out int yawBest, out float yawSigned);
                    if (_wizTimer <= 0f || (skipEarly && Mathf.Abs(yawSigned) >= 0.25f))
                    {
                        if (yawBest >= 0 && Mathf.Abs(yawSigned) >= 0.22f)
                        {
                            _wizYawAxis = yawBest;
                            _wizInvYaw = yawSigned < 0f;
                            _wizAxisUsed[yawBest] = true;
                            _wizStatusMsg = $"YAW -> AX{_wizYawAxis} (inv={_wizInvYaw})";
                        }
                        else
                        {
                            _wizYawAxis = FpvConfig.YawAxis.Value;
                            _wizInvYaw = FpvConfig.InvertYaw.Value;
                            _wizStatusMsg = $"No yaw movement — keeping AX{_wizYawAxis}.";
                        }
                        ResetPeakTrackers();
                        _wizStep = StickWizardStep.MovePitchForward;
                        _wizTimer = 2.5f;
                    }
                    break;

                case StickWizardStep.MovePitchForward:
                    TrackSingleAxisStep(out int pitBest, out float pitSigned);
                    if (_wizTimer <= 0f || (skipEarly && Mathf.Abs(pitSigned) >= 0.25f))
                    {
                        if (pitBest >= 0 && Mathf.Abs(pitSigned) >= 0.22f)
                        {
                            _wizPitAxis = pitBest;
                            _wizInvPit = pitSigned < 0f;
                            _wizAxisUsed[pitBest] = true;
                            _wizStatusMsg = $"PITCH -> AX{_wizPitAxis} (inv={_wizInvPit})";
                        }
                        else
                        {
                            _wizPitAxis = FpvConfig.PitchAxis.Value;
                            _wizInvPit = FpvConfig.InvertPitch.Value;
                            _wizStatusMsg = $"No pitch movement — keeping AX{_wizPitAxis}.";
                        }
                        ResetPeakTrackers();
                        _wizStep = StickWizardStep.MoveRollRight;
                        _wizTimer = 2.5f;
                    }
                    break;

                case StickWizardStep.MoveRollRight:
                    TrackSingleAxisStep(out int rolBest, out float rolSigned);
                    if (_wizTimer <= 0f || (skipEarly && Mathf.Abs(rolSigned) >= 0.25f))
                    {
                        if (rolBest >= 0 && Mathf.Abs(rolSigned) >= 0.22f)
                        {
                            _wizRolAxis = rolBest;
                            _wizInvRol = rolSigned < 0f;
                            _wizAxisUsed[rolBest] = true;
                            _wizStatusMsg = $"ROLL -> AX{_wizRolAxis} (inv={_wizInvRol})";
                        }
                        else
                        {
                            _wizRolAxis = FpvConfig.RollAxis.Value;
                            _wizInvRol = FpvConfig.InvertRoll.Value;
                            _wizStatusMsg = $"No roll movement — keeping AX{_wizRolAxis}.";
                        }

                        _wizSamples = 0;
                        for (int i = 0; i < AxisCount; i++) _wizRestSum[i] = 0f;
                        _wizStep = StickWizardStep.CaptureCenter;
                        _wizTimer = 1.5f;
                    }
                    break;

                case StickWizardStep.CaptureCenter:
                    for (int i = 0; i < AxisCount; i++)
                        _wizRestSum[i] += RawAxes[i];
                    _wizSamples++;
                    if (_wizTimer <= 0f && _wizSamples > 0)
                    {
                        for (int i = 0; i < AxisCount; i++)
                        {
                            // Only apply center trim to the 3 spring-centered flight sticks (never AUX switches or bottom-zero throttle)
                            bool isCenteredStick = (i == _wizYawAxis || i == _wizPitAxis || i == _wizRolAxis || (i == _wizThrAxis && !_wizThrBottom));
                            if (isCenteredStick)
                            {
                                float avg = _wizRestSum[i] / _wizSamples;
                                AxisCenterTrim[i] = Mathf.Clamp(avg, -0.35f, 0.35f);
                            }
                            else
                            {
                                AxisCenterTrim[i] = 0f;
                            }
                        }

                        SaveWizardToConfig();
                        _wizStep = StickWizardStep.Done;
                        _wizTimer = 2.6f;
                        _wizStatusMsg = $"SAVED: THR=AX{_wizThrAxis} YAW=AX{_wizYawAxis} PIT=AX{_wizPitAxis} ROL=AX{_wizRolAxis}";
                    }
                    break;
            }
        }

        private void ResetPeakTrackers()
        {
            _wizLiveAxis = -1;
            _wizLiveDelta = 0f;
            for (int i = 0; i < AxisCount; i++)
                _wizPeakSigned[i] = 0f;
        }

        private void TrackSingleAxisStep(out int bestAxis, out float bestSigned)
        {
            bestAxis = -1;
            bestSigned = 0f;
            float bestAbs = 0f;
            for (int i = 0; i < AxisCount; i++)
            {
                if (!HasAxis[i] || _wizAxisUsed[i]) continue;
                float delta = RawAxes[i] - _wizRest[i];
                if (Mathf.Abs(delta) > Mathf.Abs(_wizPeakSigned[i]))
                    _wizPeakSigned[i] = delta;

                float abs = Mathf.Abs(_wizPeakSigned[i]);
                if (abs > bestAbs)
                {
                    bestAbs = abs;
                    bestAxis = i;
                    bestSigned = _wizPeakSigned[i];
                }
            }

            _wizLiveAxis = bestAxis;
            _wizLiveDelta = bestSigned;
            if (bestAxis >= 0 && bestAbs >= 0.22f)
                _wizStatusMsg = $"Detected: AX{bestAxis} ({bestSigned:+0.00;-0.00; 0.00})";
        }

        private void SaveWizardToConfig()
        {
            FpvConfig.RadioPreset.Value = RadioPreset.Custom;
            FpvConfig.UseFpvController.Value = true;
            FpvConfig.ThrottleAxis.Value = _wizThrAxis;
            FpvConfig.YawAxis.Value = _wizYawAxis;
            FpvConfig.PitchAxis.Value = _wizPitAxis;
            FpvConfig.RollAxis.Value = _wizRolAxis;
            FpvConfig.InvertThrottle.Value = _wizInvThr;
            FpvConfig.InvertYaw.Value = _wizInvYaw;
            FpvConfig.InvertPitch.Value = _wizInvPit;
            FpvConfig.InvertRoll.Value = _wizInvRol;
            FpvConfig.ThrottleIsZeroAtBottom.Value = _wizThrBottom;

            var inv = CultureInfo.InvariantCulture;
            string trimStr = string.Format(inv, "{0:F4},{1:F4},{2:F4},{3:F4},{4:F4},{5:F4},{6:F4},{7:F4}",
                AxisCenterTrim[0], AxisCenterTrim[1], AxisCenterTrim[2], AxisCenterTrim[3],
                AxisCenterTrim[4], AxisCenterTrim[5], AxisCenterTrim[6], AxisCenterTrim[7]);

            string minMaxStr = string.Format(inv,
                "{0:F3}:{1:F3},{2:F3}:{3:F3},{4:F3}:{5:F3},{6:F3}:{7:F3},{8:F3}:{9:F3},{10:F3}:{11:F3},{12:F3}:{13:F3},{14:F3}:{15:F3}",
                AxisCalMin[0], AxisCalMax[0], AxisCalMin[1], AxisCalMax[1],
                AxisCalMin[2], AxisCalMax[2], AxisCalMin[3], AxisCalMax[3],
                AxisCalMin[4], AxisCalMax[4], AxisCalMin[5], AxisCalMax[5],
                AxisCalMin[6], AxisCalMax[6], AxisCalMin[7], AxisCalMax[7]);

            FpvConfig.CalibratedTrims.Value = trimStr;
            FpvConfig.CalibratedMinMax.Value = minMaxStr;
            _lastTrimConfigStr = trimStr;
            _lastMinMaxConfigStr = minMaxStr;

            Plugin.Log?.LogInfo($"[FpvDrone] Saved calibrated radio mapping: THR=AX{_wizThrAxis}(inv={_wizInvThr},btm={_wizThrBottom}) YAW=AX{_wizYawAxis}(inv={_wizInvYaw}) PIT=AX{_wizPitAxis}(inv={_wizInvPit}) ROL=AX{_wizRolAxis}(inv={_wizInvRol}) trims=[{trimStr}]");
        }

        private void SyncCalibrationFromConfig()
        {
            string trimStr = FpvConfig.CalibratedTrims.Value;
            if (!string.Equals(trimStr, _lastTrimConfigStr, StringComparison.Ordinal))
            {
                _lastTrimConfigStr = trimStr;
                for (int i = 0; i < AxisCount; i++) AxisCenterTrim[i] = 0f;
                if (!string.IsNullOrEmpty(trimStr))
                {
                    string[] parts = trimStr.Split(',');
                    int count = Math.Min(parts.Length, AxisCount);
                    for (int i = 0; i < count; i++)
                    {
                        if (float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
                            AxisCenterTrim[i] = Mathf.Clamp(v, -0.5f, 0.5f);
                    }
                }
            }

            string mmStr = FpvConfig.CalibratedMinMax.Value;
            if (!string.Equals(mmStr, _lastMinMaxConfigStr, StringComparison.Ordinal))
            {
                _lastMinMaxConfigStr = mmStr;
                for (int i = 0; i < AxisCount; i++)
                {
                    AxisCalMin[i] = -1f;
                    AxisCalMax[i] = 1f;
                }
                if (!string.IsNullOrEmpty(mmStr))
                {
                    string[] parts = mmStr.Split(',');
                    int count = Math.Min(parts.Length, AxisCount);
                    for (int i = 0; i < count; i++)
                    {
                        string[] pair = parts[i].Split(':');
                        if (pair.Length == 2 &&
                            float.TryParse(pair[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float mn) &&
                            float.TryParse(pair[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float mx) &&
                            mx - mn >= 0.25f)
                        {
                            AxisCalMin[i] = Mathf.Clamp(mn, -1f, 0.5f);
                            AxisCalMax[i] = Mathf.Clamp(mx, -0.5f, 1f);
                        }
                    }
                }
            }
        }

        private static float NormalizeAxis(uint val, uint min, uint max)
        {
            if (max <= min) return 0f;
            double t = ((double)val - (double)min) / ((double)max - (double)min);
            return Mathf.Clamp((float)(t * 2.0 - 1.0), -1f, 1f);
        }

        private float ReadCalibratedAxis(int axisIndex, bool invert, bool applyCenterTrim)
        {
            if (axisIndex < 0 || axisIndex >= AxisCount) return 0f;

            float v = RawAxes[axisIndex];
            float mn = AxisCalMin[axisIndex];
            float mx = AxisCalMax[axisIndex];
            if (mx - mn >= 0.25f && (mn > -0.999f || mx < 0.999f))
            {
                float t = (v - mn) / (mx - mn);
                v = Mathf.Clamp(t * 2f - 1f, -1f, 1f);
            }

            if (applyCenterTrim)
            {
                float trim = AxisCenterTrim[axisIndex];
                if (Mathf.Abs(trim) > 0.0001f)
                {
                    float denom = Mathf.Max(0.25f, 1f - Mathf.Abs(trim));
                    v = Mathf.Clamp((v - trim) / denom, -1f, 1f);
                }
            }

            return invert ? -v : v;
        }

        private static float ApplyDeadzone(float v, float dz)
        {
            float abs = Mathf.Abs(v);
            if (abs <= dz) return 0f;
            float scaled = (abs - dz) / Mathf.Max(0.0001f, 1f - dz);
            return Mathf.Sign(v) * Mathf.Clamp01(scaled);
        }

        public bool IsButtonDown(int buttonIndex)
        {
            if (!IsHidConnected || buttonIndex < 0 || buttonIndex >= 32) return false;
            return (RawButtonsMask & (1u << buttonIndex)) != 0;
        }

        private bool IsAuxActive(int axisIndex, int buttonIndex)
        {
            bool axisHigh = IsAxisAvailable(axisIndex) && RawAxes[axisIndex] > 0.5f;
            bool btnDown = IsButtonDown(buttonIndex);
            return axisHigh || btnDown;
        }

        private void EvaluateHidAuxTriggers()
        {
            // CH5 (SA) Drop Bomb
            bool curDrop = IsAuxActive(FpvConfig.AuxDropBombChannel.Value, FpvConfig.AuxDropBombButton.Value);

            // CH6 (SB 3-pos) Flight Mode
            int modeAxis = FpvConfig.AuxModeToggleChannel.Value;
            bool modeBtn = IsButtonDown(FpvConfig.AuxModeToggleButton.Value);
            bool useMode3Pos = FpvConfig.AuxModeIs3PosSwitch.Value && IsAxisAvailable(modeAxis);
            int curMode3Pos = -1;
            if (useMode3Pos)
            {
                float v = RawAxes[modeAxis];
                curMode3Pos = v < -0.35f ? 0 : (v > 0.35f ? 2 : 1); // 0=Angle, 1=Horizon, 2=Acro
            }
            bool curMode = useMode3Pos ? modeBtn : IsAuxActive(modeAxis, FpvConfig.AuxModeToggleButton.Value);

            // CH7 (SC 3-pos) Belly-Cam / Thermal WHOT
            int bellyAxis = FpvConfig.AuxBellyCamChannel.Value;
            bool bellyBtn = IsButtonDown(FpvConfig.AuxBellyCamButton.Value);
            bool useBelly3Pos = FpvConfig.AuxBellyIs3PosSwitch.Value && IsAxisAvailable(bellyAxis);
            int curBelly3Pos = -1;
            if (useBelly3Pos)
            {
                float v = RawAxes[bellyAxis];
                curBelly3Pos = v < -0.35f ? 0 : (v > 0.35f ? 2 : 1); // 0=Nose FPV, 1=Belly DAY, 2=Belly THERMAL WHOT
            }
            bool curBelly = useBelly3Pos ? bellyBtn : IsAuxActive(bellyAxis, FpvConfig.AuxBellyCamButton.Value);

            // CH8 (SD top-right button) Warhead ARM / DISARM
            int armAxis = FpvConfig.AuxArmChannel.Value;
            bool armAxisValid = IsAxisAvailable(armAxis);
            bool armAxisHigh = armAxisValid && RawAxes[armAxis] > 0.5f;
            bool armBtnDown = IsButtonDown(FpvConfig.AuxArmButton.Value);
            bool curArmCombined = armAxisHigh || armBtnDown;

            // Manual Detonate button
            bool curDet = IsButtonDown(FpvConfig.AuxDetonateButton.Value);

            if (!_auxInitialized)
            {
                _prevDropState = curDrop;
                _prevModeState = curMode;
                _prevMode3Pos = curMode3Pos;
                _prevBellyState = curBelly;
                _prevBelly3Pos = curBelly3Pos;
                _prevArmState = curArmCombined;
                _prevArmAxisHigh = armAxisHigh;
                _prevArmBtnDown = armBtnDown;
                _prevDetonateState = curDet;
                _auxInitialized = true;
                return;
            }

            if (curDrop && !_prevDropState) DropBombPressed = true;

            if (useMode3Pos && curMode3Pos != _prevMode3Pos && curMode3Pos >= 0)
            {
                DirectFlightModeRequest = (FlightMode)curMode3Pos;
            }
            else if (curMode && !_prevModeState)
            {
                ModeTogglePressed = true;
            }

            if (useBelly3Pos && curBelly3Pos != _prevBelly3Pos && curBelly3Pos >= 0)
            {
                DirectBellyCamStateRequest = curBelly3Pos;
            }
            else if (curBelly && !_prevBellyState)
            {
                BellyCamPressed = true;
            }

            if (FpvConfig.AuxArmIsMomentaryToggle.Value)
            {
                if (curArmCombined && !_prevArmState)
                {
                    ArmTogglePressed = true;
                }
            }
            else
            {
                if (armAxisValid && armAxisHigh != _prevArmAxisHigh)
                {
                    DirectArmStateRequest = armAxisHigh;
                }
                else if (armBtnDown && !_prevArmBtnDown)
                {
                    ArmTogglePressed = true;
                }
            }

            if (curDet && !_prevDetonateState) DetonatePressed = true;

            _prevDropState = curDrop;
            _prevModeState = curMode;
            _prevMode3Pos = curMode3Pos;
            _prevBellyState = curBelly;
            _prevBelly3Pos = curBelly3Pos;
            _prevArmState = curArmCombined;
            _prevArmAxisHigh = armAxisHigh;
            _prevArmBtnDown = armBtnDown;
            _prevDetonateState = curDet;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            DisconnectHid();
        }
    }
}
