using System;
using System.Text;
using UnityEngine;

namespace FpvDrone
{
    /// <summary>
    /// Zero-allocation IMGUI Betaflight MAX7456 analog FPV goggles HUD:
    /// - Bent copper kamikaze contact wires ("whiskers") flexing with motor vibration & G-load
    /// - Monochrome 30x16 PAL grid OSD (4-direction 1px solid black outline) with optional ClassicGreen
    /// - Pre-baked 256x256 radial barrel-lens vignette, dynamic RSSI snow, rolling sync-tear hum bars,
    ///   wall-occlusion PAL/NTSC chroma flicker, and detonation white-flash -> 60Hz snow kill-feed
    /// - DJI / Baba Yaga Tactical Belly-Cam HUD with dotted lead vector, scaled blast brackets & bomb rack
    /// - Interactive Stick Auto-Calibration Wizard overlay, Live Stick Monitor, and Pre-Launch Kit Toast
    /// </summary>
    internal sealed class FpvOsdOverlay : IDisposable
    {
        private Texture2D _whiteTex;
        private Texture2D _noiseTex;
        private Texture2D _scanlineTex;
        private Texture2D _vignetteTex;
        private Font _ownedMonoFont;
        private readonly StringBuilder _sb = new StringBuilder(96);

        private GUIStyle _osdLeftStyle;
        private GUIStyle _osdRightStyle;
        private GUIStyle _osdCenterStyle;
        private GUIStyle _osdAlertStyle;
        private GUIStyle _bigAlertStyle;
        private GUIStyle _smallCenterStyle;
        private GUIStyle _smallLeftStyle;
        private GUIStyle _panelTitleStyle;
        private GUIStyle _outlineScratchStyle;
        private bool _stylesReady;

        // Cached telemetry strings refreshed at ~12 Hz (authentic MAX7456 refresh cadence)
        private float _nextTextRefresh;
        private string _strElrs = "2:99  -48dBm";
        private string _strCompass = "W . . . NW . . . N . . . NE . . . E";
        private string _strHome = "▲ H 0M";
        private string _strTimer = "00:00";
        private string _strVolts = "25.2V 4.20V";
        private string _strAmps = "24.0A 0mAh";
        private string _strMode = "HORIZON";
        private string _strThrottle = "THR 35%";
        private string _strCallsign = "STRIKE-7 PG7V";
        private string _strSpeed = "0 KM/H";
        private string _strAlt = "ALT 0.0M";
        private string _strPayload = "PG-7V ARMED";
        private string _strPriorityAlert = "";
        private string _strBellyRibbon = "HDG 000°  |  AGL 0.0M  |  GS 0 KM/H  |  CAM: DAY";
        private string _strBellyBay = "[■][■][■][■] VOG-25";
        private string _strBellyTti = "TTI: 0.0s";
        private string _strBottomKeys = "";
        private string _strStickHeader = "USB HID STICK MONITOR";
        private readonly string[] _strAxisLabels = new string[FpvHidInput.AxisCount];
        private string _strMappedSummary = "";
        private string _strActiveButtons = "ACTIVE BTNS: none";

        private static readonly string[] AxisNames =
        {
            "AX0 (CH1-X)",
            "AX1 (CH2-Y)",
            "AX2 (CH3-Z)",
            "AX3 (CH4-Rx)",
            "AX4 (CH5-Ry)",
            "AX5 (CH6-Rz)",
            "AX6 (CH7-SC)",
            "AX7 (CH8-SD)"
        };
        private static readonly string[] Cardinals = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };

        // Wire flex smoothing state
        private Vector2 _wireLagOffset;

        public FpvOsdOverlay()
        {
            BuildTextures();
            for (int i = 0; i < FpvHidInput.AxisCount; i++)
                _strAxisLabels[i] = $"{AxisNames[i]}: +0.00";
        }

        private void BuildTextures()
        {
            _whiteTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            _whiteTex.SetPixel(0, 0, Color.white);
            _whiteTex.Apply(false, true);

            // 128x128 pre-baked analog TV snow texture
            const int nSize = 128;
            _noiseTex = new Texture2D(nSize, nSize, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Point
            };
            var pixels = new Color32[nSize * nSize];
            uint rng = 0xDEADBEEF;
            for (int i = 0; i < pixels.Length; i++)
            {
                rng = rng * 1664525u + 1013904223u;
                byte v = (byte)(rng >> 24);
                pixels[i] = new Color32(v, v, v, 255);
            }
            _noiseTex.SetPixels32(pixels);
            _noiseTex.Apply(false, true);

            // 2x2 CRT / analog PAL scanline texture
            _scanlineTex = new Texture2D(2, 2, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Point
            };
            _scanlineTex.SetPixels32(new[]
            {
                new Color32(0, 0, 0, 0),
                new Color32(0, 0, 0, 0),
                new Color32(0, 0, 0, 44),
                new Color32(0, 0, 0, 44)
            });
            _scanlineTex.Apply(false, true);

            // 256x256 radial barrel-lens analog FPV goggles vignette
            const int vSize = 256;
            _vignetteTex = new Texture2D(vSize, vSize, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var vPixels = new Color32[vSize * vSize];
            for (int y = 0; y < vSize; y++)
            {
                float ny = (y / (float)(vSize - 1)) * 2f - 1f;
                for (int x = 0; x < vSize; x++)
                {
                    float nx = (x / (float)(vSize - 1)) * 2f - 1f;
                    // Super-ellipse barrel goggle aperture
                    float r = Mathf.Sqrt(nx * nx * 0.92f + ny * ny * 1.05f);
                    float edge = Mathf.Clamp01((r - 0.68f) / 0.52f);
                    float alpha = Mathf.Clamp01(edge * edge * 0.88f);
                    vPixels[y * vSize + x] = new Color32(0, 0, 0, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }
            _vignetteTex.SetPixels32(vPixels);
            _vignetteTex.Apply(false, true);
        }

        private void EnsureStyles()
        {
            if (_stylesReady) return;

            Font osMono = Font.CreateDynamicFontFromOSFont("Consolas", 17)
                       ?? Font.CreateDynamicFontFromOSFont("Courier New", 17);
            _ownedMonoFont = osMono;
            Font mono = osMono ?? GUI.skin.font;

            _osdLeftStyle = new GUIStyle(GUI.skin.label)
            {
                font = mono,
                fontSize = 17,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.UpperLeft,
                wordWrap = false
            };

            _osdRightStyle = new GUIStyle(_osdLeftStyle) { alignment = TextAnchor.UpperRight };
            _osdCenterStyle = new GUIStyle(_osdLeftStyle) { alignment = TextAnchor.MiddleCenter };
            _osdAlertStyle = new GUIStyle(_osdLeftStyle) { fontSize = 19, alignment = TextAnchor.MiddleCenter };

            _bigAlertStyle = new GUIStyle(_osdLeftStyle)
            {
                fontSize = 32,
                alignment = TextAnchor.MiddleCenter
            };

            _smallCenterStyle = new GUIStyle(_osdLeftStyle)
            {
                fontSize = 13,
                alignment = TextAnchor.MiddleCenter
            };

            _smallLeftStyle = new GUIStyle(_osdLeftStyle)
            {
                fontSize = 14,
                alignment = TextAnchor.UpperLeft
            };

            _panelTitleStyle = new GUIStyle(_osdLeftStyle)
            {
                fontSize = 14,
                alignment = TextAnchor.UpperLeft
            };
            _panelTitleStyle.normal.textColor = new Color(0.58f, 0.98f, 0.68f, 1f);

            _outlineScratchStyle = new GUIStyle(_osdLeftStyle);
            _outlineScratchStyle.normal.textColor = new Color(0f, 0f, 0f, 0.95f);

            _stylesReady = true;
        }

        public struct TelemetrySnapshot
        {
            public bool IsFlying;
            public bool IsStaticFade;
            public bool IsUavBda;
            public bool UavBdaInCutFlash;
            public float UavBdaElapsed;
            public float UavBdaDuration;
            public float UavBdaSlantRange;
            public float UavBdaAltMeters;
            public float UavBdaZoomFactor;
            public float UavBdaHeadingDeg;
            public int UavBdaTargetX;
            public int UavBdaTargetZ;
            public int UavBdaConfirmedKills;
            public int UavBdaTargetsInZone;
            public bool HasReconPing;
            public Vector2 ReconPingScreenPos;
            public float ReconPingDistance;
            public float ReconPingRemaining;
            public bool ReconPingIsHostile;
            public bool StaticFadeIsDetonation;
            public bool StaticFadeIsShotDown;
            public float StaticFadeElapsed;
            public float StaticFadeProgress;
            public float AaGlitchIntensity;
            public bool UnderAaFire;
            public bool PropDamaged;

            // Physical goggles visor pull-down / lift-up & 5.8GHz VTX sync-lock transition
            public float GoggleWipeFraction; // 0 = open (off face), 1 = fully pulled down over eyes
            public float VtxLockFraction;    // >0 = initial 5.8GHz RX channel lock static sweep
            public bool IsDeploying;
            public string DeployStatusLabel;
            public bool ShowToast;
            public string ToastText;
            public float ToastAlpha;
            public bool ToastIsWarning;

            public FlightMode Mode;
            public bool IsBellyCam;
            public BellyCamImagingMode ImagingMode;
            public bool ImagingUsingFallback;
            public string Callsign;
            public string WarheadLabel;
            public bool HasContactWires;
            public bool KamikazeArmed;
            public bool KamikazeFuseReady;
            public int BombsRemaining;
            public int BombsMax;
            public string BombType;

            public float BatteryFraction;
            public float PackVoltage;
            public float CellVoltage;
            public int CellCount;
            public float LiveAmps;
            public float MahConsumed;

            public float Throttle;
            public float RssiPercent;
            public int ElrsLq;
            public int ElrsDbm;
            public bool IsOccludedByWall;
            public float DistanceMeters;
            public float HomeBearingDeg;
            public float FlightTimeSeconds;
            public float SpeedMps;
            public float AltitudeMeters;
            public float HeadingDeg;
            public float PitchDeg;
            public float RollDeg;
            public Vector3 AccelLocal;
            public float MotorVibration;

            public bool HasDropPoint;
            public Vector2 DropScreenPos;
            public float DropFallTime;
        }

        public void Draw(in TelemetrySnapshot snap, in StickWizardSnapshot wizard, FpvHidInput hid)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint)
                return;

            EnsureStyles();

            if (Time.unscaledTime >= _nextTextRefresh)
            {
                _nextTextRefresh = Time.unscaledTime + 0.08f;
                RefreshCachedStrings(in snap, hid);
            }

            float w = Screen.width;
            float h = Screen.height;

            if (snap.IsFlying)
            {
                // Recon UAV BDA Kill-Cam Mode (clean military spotter EO/IR gimbal overlay!)
                if (snap.IsUavBda)
                {
                    DrawUavBdaHud(w, h, in snap);
                }
                else
                {
                    // Fallback IMGUI imaging tint ONLY if native EFT ThermalVision/NightVision was null
                    if (snap.IsBellyCam && snap.ImagingUsingFallback && !snap.IsStaticFade)
                    {
                        DrawFallbackImagingOverlay(w, h, snap.ImagingMode);
                    }

                    // Bent copper kamikaze contact wires ("whiskers") in nose FPV view
                    if (FpvConfig.ShowContactWires.Value && snap.HasContactWires && snap.KamikazeArmed && !snap.IsBellyCam && !snap.IsStaticFade)
                    {
                        DrawContactWires(w, h, in snap);
                    }

                    // 5.8 GHz analog VTX effects (vignette, scanlines, snow, sync-tear hum bars, chroma flicker, detonation flash)
                    if (FpvConfig.ShowAnalogStatic.Value)
                    {
                        DrawAnalogVtxEffects(w, h, in snap);
                    }
                    else if (FpvConfig.ShowGogglesVignette.Value && !snap.IsBellyCam)
                    {
                        Color prev = GUI.color;
                        GUI.color = new Color(1f, 1f, 1f, 0.72f);
                        GUI.DrawTexture(new Rect(0f, 0f, w, h), _vignetteTex);
                        GUI.color = prev;
                    }

                    if (snap.IsStaticFade)
                    {
                        if (!snap.StaticFadeIsDetonation || snap.StaticFadeElapsed > 0.055f)
                        {
                            DrawSignalLostBanner(w, h, snap.StaticFadeIsDetonation, snap.StaticFadeIsShotDown);
                        }
                    }
                    else if (FpvConfig.ShowBetaflightOsd.Value)
                    {
                        if (snap.IsBellyCam)
                        {
                            DrawBellyCamHud(w, h, in snap);
                        }
                        else
                        {
                            DrawBetaflightMax7456Osd(w, h, in snap);
                        }
                    }
                }
            }

            // Tactical Drone Recon Ping marker (clean diegetic diamond + range, visible airborne & on-foot!)
            if (snap.HasReconPing && !snap.IsStaticFade && !snap.UavBdaInCutFlash)
            {
                DrawReconPingMarker(w, h, in snap);
            }

            // Pre-launch kit preset toast OR in-flight ARM/DISARM/MODE status flash
            if (snap.ShowToast && (!snap.IsFlying || !snap.IsStaticFade))
            {
                DrawStatusToast(w, h, snap.ToastText, snap.ToastAlpha, snap.IsFlying, snap.ToastIsWarning);
            }

            // 5.8GHz VTX Channel Sync-Lock static fade right as goggles finish pulling down onto live feed
            if (snap.VtxLockFraction > 0.005f)
            {
                DrawVtxSyncLockOverlay(w, h, snap.VtxLockFraction);
            }

            // 1st-Person Padded FPV Goggles Pull-Down / Flip-Up Visor Wipe
            if (snap.GoggleWipeFraction > 0.005f)
            {
                DrawGoggleVisorWipe(w, h, snap.GoggleWipeFraction);
            }
            else if (snap.IsDeploying && !string.IsNullOrEmpty(snap.DeployStatusLabel))
            {
                DrawOutlinedLabel(new Rect(w * 0.5f - 220f, h * 0.78f, 440f, 26f), snap.DeployStatusLabel, _osdCenterStyle, GetBaseOsdColor());
            }

            // Stick Calibration Wizard Overlay (works on-foot or mid-flight!)
            if (wizard.IsActive)
            {
                DrawStickWizard(w, h, in wizard, hid);
            }

            // Live USB HID Stick Monitor
            if (FpvConfig.ShowLiveStickMonitor.Value)
            {
                DrawLiveStickMonitor(w, h, wizard.IsActive, hid);
            }
        }

        private Color GetBaseOsdColor()
        {
            return FpvConfig.OsdColorStyle.Value == OsdColorStyle.ClassicGreen
                ? new Color(0.82f, 1.0f, 0.82f, 0.96f)
                : new Color(0.957f, 0.957f, 0.957f, 0.97f); // #F4F4F4 authentic MAX7456 white
        }

        private void RefreshCachedStrings(in TelemetrySnapshot snap, FpvHidInput hid)
        {
            if (snap.IsFlying)
            {
                // Top-left ELRS telemetry
                _strElrs = $"2:{snap.ElrsLq:00}  {snap.ElrsDbm}dBm";

                // Top-center compass tape + Home arrow
                BuildCompassTape(snap.HeadingDeg);
                float relHome = Mathf.DeltaAngle(snap.HeadingDeg, snap.HomeBearingDeg);
                string arrow = relHome > -45f && relHome <= 45f ? "▲"
                             : (relHome > 45f && relHome <= 135f ? "►"
                             : (relHome < -45f && relHome >= -135f ? "◄" : "▼"));
                _strHome = $"{arrow} H {Mathf.RoundToInt(snap.DistanceMeters)}M";

                // Top-right timer, voltage, amps/mAh
                int totalSec = Mathf.Max(0, Mathf.FloorToInt(snap.FlightTimeSeconds));
                _strTimer = $"{totalSec / 60:00}:{totalSec % 60:00}";
                _strVolts = $"{snap.PackVoltage:F1}V {snap.CellVoltage:F2}V";
                _strAmps = $"{snap.LiveAmps:F1}A {Mathf.RoundToInt(snap.MahConsumed)}mAh";

                // Bottom-left mode, throttle, callsign
                _strMode = snap.Mode == FlightMode.Acro ? "ACRO"
                         : (snap.Mode == FlightMode.Horizon ? "HORIZON" : "ANGLE");
                _strThrottle = $"THR {Mathf.RoundToInt(snap.Throttle * 100f)}%";
                _strCallsign = snap.Callsign ?? "FPV";

                // Bottom-right speed, altitude, payload
                int kmh = Mathf.RoundToInt(snap.SpeedMps * 3.6f);
                _strSpeed = $"{kmh} KM/H";
                _strAlt = $"ALT {snap.AltitudeMeters:F1}M";

                if (snap.BombsMax > 0)
                {
                    BuildBombRackString(snap.BombsRemaining, snap.BombsMax, snap.BombType);
                    _strBellyBay = _sb.ToString();
                    _strPayload = snap.KamikazeArmed ? $"{_strBellyBay} | {snap.WarheadLabel} LIVE" : _strBellyBay;
                }
                else
                {
                    _strBellyBay = "NO DROP BAY";
                    _strPayload = snap.KamikazeArmed
                        ? (snap.KamikazeFuseReady ? $"{snap.WarheadLabel} ARMED" : $"{snap.WarheadLabel} ARMING")
                        : $"{snap.WarheadLabel} SAFE";
                }

                // Priority center alerts
                if (snap.BatteryFraction < 0.12f)
                    _strPriorityAlert = "LAND NOW";
                else if (snap.UnderAaFire)
                    _strPriorityAlert = snap.PropDamaged ? "AA HIT // PROP DMG" : "AA FIRE";
                else if (snap.PropDamaged)
                    _strPriorityAlert = "PROP DMG";
                else if (snap.ElrsDbm < -92 || snap.ElrsLq < 60)
                    _strPriorityAlert = "LINK CRITICAL";
                else if (snap.BatteryFraction < 0.24f)
                    _strPriorityAlert = "LOW BATTERY";
                else if (snap.KamikazeArmed && snap.KamikazeFuseReady && snap.HasContactWires && snap.SpeedMps > 12f)
                    _strPriorityAlert = "CONTACT WIRE LIVE";
                else if (snap.FlightTimeSeconds < 2.2f)
                    _strPriorityAlert = "ARMED";
                else
                    _strPriorityAlert = "";

                // Belly-cam ribbon & TTI
                string camLabel = snap.ImagingMode == BellyCamImagingMode.ThermalWhot ? "WHOT"
                                : (snap.ImagingMode == BellyCamImagingMode.Nvg ? "NVG" : "DAY");
                _strBellyRibbon = $"HDG {Mathf.RoundToInt(snap.HeadingDeg):000}°  |  AGL {snap.AltitudeMeters:F1}M  |  GS {kmh} KM/H  |  CAM: {camLabel}";
                _strBellyTti = $"TTI: {snap.DropFallTime:F1}s";

                string hidTag = hid.UsingHidThisFrame ? $"TX:{hid.DeviceName}" : "KB+M";
                _strBottomKeys = snap.IsBellyCam
                    ? $"{hidTag}  |  [{FpvConfig.KeyBellyCam.Value}] FPV  [{FpvConfig.KeyBellyCamImaging.Value}] DAY/WHOT/NVG  [{FpvConfig.KeyDropBomb.Value}] DROP  [{FpvConfig.ToggleDroneHotkey.Value}] EXIT"
                    : $"{hidTag}  |  [{FpvConfig.KeyToggleFlightMode.Value}] MODE  [{FpvConfig.KeyBellyCam.Value}] BELLY  [{FpvConfig.KeyDropBomb.Value}] DROP  [{FpvConfig.KeyToggleArm.Value}] ARM  [{FpvConfig.KeyDetonate.Value}] DET  [{FpvConfig.KeyCalibrateRadio.Value}] CAL  [{FpvConfig.ToggleDroneHotkey.Value}] EXIT";
            }

            if (FpvConfig.ShowLiveStickMonitor.Value)
            {
                _strStickHeader = hid.IsHidConnected
                    ? $"{hid.DeviceName} [{hid.BackendLabel}]"
                    : $"HID: NO CONTROLLER  [{FpvConfig.RadioPreset.Value}]  ([F10] Calibrate)";

                for (int i = 0; i < FpvHidInput.AxisCount; i++)
                {
                    _strAxisLabels[i] = hid.HasAxis[i]
                        ? $"{AxisNames[i]}: {hid.RawAxes[i]:+0.00;-0.00; 0.00}"
                        : $"{AxisNames[i]}:   N/A";
                }

                _strMappedSummary = $"THR:{Mathf.RoundToInt(hid.Throttle * 100f),3}%  YAW:{Mathf.RoundToInt(hid.Yaw * 100f),4}%  PIT:{Mathf.RoundToInt(hid.Pitch * 100f),4}%  ROL:{Mathf.RoundToInt(hid.Roll * 100f),4}%";

                if (hid.RawButtonsMask == 0)
                {
                    _strActiveButtons = "ACTIVE BTNS: none";
                }
                else
                {
                    _sb.Length = 0;
                    _sb.Append("ACTIVE BTNS:");
                    for (int b = 0; b < 32; b++)
                    {
                        if ((hid.RawButtonsMask & (1u << b)) != 0)
                        {
                            _sb.Append(' ');
                            _sb.Append(b);
                        }
                    }
                    _strActiveButtons = _sb.ToString();
                }
            }
        }

        private void BuildCompassTape(float headingDeg)
        {
            _sb.Length = 0;
            int centerStep = Mathf.RoundToInt(headingDeg / 15f);
            for (int offset = -4; offset <= 4; offset++)
            {
                int deg = ((centerStep + offset) * 15) % 360;
                if (deg < 0) deg += 360;

                if (offset > -4) _sb.Append(' ');
                if (deg % 45 == 0)
                {
                    _sb.Append(Cardinals[(deg / 45) & 7]);
                }
                else
                {
                    _sb.Append('|');
                }
            }
            _strCompass = _sb.ToString();
        }

        private void BuildBombRackString(int remaining, int max, string bombType)
        {
            _sb.Length = 0;
            int clampedMax = Mathf.Clamp(max, 0, 12);
            for (int i = 0; i < clampedMax; i++)
            {
                _sb.Append(i < remaining ? "[■]" : "[□]");
            }
            _sb.Append(' ');
            _sb.Append(bombType ?? "BOMB");
        }

        private void DrawContactWires(float w, float h, in TelemetrySnapshot snap)
        {
            // Flex wires subtly with motor vibration + body G-load lag
            float vib = snap.MotorVibration;
            float t = Time.unscaledTime;
            float vibX = Mathf.Sin(t * 73.0f) * 1.4f * vib;
            float vibY = Mathf.Cos(t * 89.0f) * 1.6f * vib;

            Vector2 targetLag = new Vector2(
                Mathf.Clamp(-snap.AccelLocal.x * 0.9f, -14f, 14f),
                Mathf.Clamp((snap.AccelLocal.y - 9.81f) * 0.7f - snap.AccelLocal.z * 0.35f, -14f, 18f));
            _wireLagOffset = Vector2.Lerp(_wireLagOffset, targetLag, 0.25f);

            Vector2 jitter = _wireLagOffset + new Vector2(vibX, vibY);

            float cx = w * 0.5f;
            float cy = h * 0.5f;

            // Terminal dive sight gap ~24px wide, slightly below center crosshair
            float tipY = cy + h * 0.085f + jitter.y;
            float gapHalf = 12f;

            // Left curved copper wire: bottom-left anchor -> mid-bend -> inward loop tip
            Vector2 lP0 = new Vector2(w * 0.22f, h + 12f);
            Vector2 lP1 = new Vector2(w * 0.33f + jitter.x * 0.5f, h * 0.72f + jitter.y * 0.6f);
            Vector2 lP2 = new Vector2(cx - gapHalf + jitter.x, tipY);

            // Right curved copper wire: bottom-right anchor -> mid-bend -> inward loop tip
            Vector2 rP0 = new Vector2(w * 0.78f, h + 12f);
            Vector2 rP1 = new Vector2(w * 0.67f + jitter.x * 0.5f, h * 0.72f + jitter.y * 0.6f);
            Vector2 rP2 = new Vector2(cx + gapHalf + jitter.x, tipY);

            DrawCopperBezierWire(lP0, lP1, lP2, 12);
            DrawCopperBezierWire(rP0, rP1, rP2, 12);
        }

        private void DrawCopperBezierWire(Vector2 p0, Vector2 p1, Vector2 p2, int segments)
        {
            Color darkOutline = new Color(0.06f, 0.04f, 0.03f, 0.92f);
            Color copperBody = new Color(0.72f, 0.42f, 0.21f, 0.96f);
            Color specular = new Color(0.95f, 0.76f, 0.57f, 0.72f);

            // 3-pass rendering: dark outline -> oxidized copper -> bright specular edge
            DrawBezierPass(p0, p1, p2, segments, 6.0f, darkOutline, Vector2.zero);
            DrawBezierPass(p0, p1, p2, segments, 3.4f, copperBody, Vector2.zero);
            DrawBezierPass(p0, p1, p2, segments, 1.3f, specular, new Vector2(-0.7f, -0.7f));
        }

        private void DrawBezierPass(Vector2 p0, Vector2 p1, Vector2 p2, int segments, float thickness, Color color, Vector2 offset)
        {
            Color prevCol = GUI.color;
            Matrix4x4 prevMat = GUI.matrix;
            GUI.color = color;

            Vector2 prev = p0 + offset;
            for (int i = 1; i <= segments; i++)
            {
                float u = i / (float)segments;
                float omt = 1f - u;
                Vector2 cur = (omt * omt) * p0 + (2f * omt * u) * p1 + (u * u) * p2 + offset;
                DrawLineSegment(prev, cur, thickness);
                prev = cur;
            }

            GUI.matrix = prevMat;
            GUI.color = prevCol;
        }

        private void DrawLineSegment(Vector2 a, Vector2 b, float thickness)
        {
            Vector2 diff = b - a;
            float len = diff.magnitude;
            if (len < 0.5f) return;

            float angle = Mathf.Atan2(diff.y, diff.x) * Mathf.Rad2Deg;
            Matrix4x4 saved = GUI.matrix;
            GUIUtility.RotateAroundPivot(angle, a);
            GUI.DrawTexture(new Rect(a.x, a.y - thickness * 0.5f, len + 0.8f, thickness), _whiteTex);
            GUI.matrix = saved;
        }

        private void DrawAnalogVtxEffects(float w, float h, in TelemetrySnapshot snap)
        {
            Color prev = GUI.color;
            float t = Time.unscaledTime;

            // Detonation white sensor-overload flash (first 0.05s) + sync-tear burst!
            if (snap.IsStaticFade && snap.StaticFadeIsDetonation && snap.StaticFadeElapsed < 0.055f)
            {
                float flashAlpha = Mathf.Clamp01(1f - (snap.StaticFadeElapsed / 0.055f) * 0.35f);
                GUI.color = new Color(1f, 0.99f, 0.96f, flashAlpha);
                GUI.DrawTexture(new Rect(0f, 0f, w, h), _whiteTex);

                // Horizontal white/black sync-tear glitch bands
                GUI.color = new Color(0.1f, 0.1f, 0.1f, 0.65f);
                for (int i = 0; i < 6; i++)
                {
                    float gy = ((t * 900f + i * 173f) % h);
                    GUI.DrawTexture(new Rect(0f, gy, w, 8f + (i % 3) * 6f), _whiteTex);
                }
                GUI.color = prev;
                return;
            }

            // Subtle analog PAL scanlines
            GUI.color = new Color(1f, 1f, 1f, snap.IsBellyCam ? 0.28f : 0.48f);
            GUI.DrawTextureWithTexCoords(new Rect(0f, 0f, w, h), _scanlineTex, new Rect(0f, 0f, w * 0.5f, h * 0.5f));

            // Dynamic 5.8GHz snow (amplified by AA hits, near-miss snaps, and damaged prop interference)
            float rssiLoss = Mathf.Clamp01((72f - snap.RssiPercent) / 72f);
            float aaExtraSnow = snap.AaGlitchIntensity * 0.34f + (snap.PropDamaged ? 0.055f : 0f);
            float snowAlpha = snap.IsStaticFade
                ? Mathf.Lerp(0.92f, 0.98f, snap.StaticFadeProgress)
                : Mathf.Clamp01(0.022f + rssiLoss * rssiLoss * 0.58f + (snap.IsOccludedByWall ? 0.055f : 0f) + aaExtraSnow);

            if (snowAlpha > 0.005f)
            {
                float uOff = (t * 23.17f) % 1f;
                float vOff = (t * 37.91f) % 1f;
                GUI.color = new Color(1f, 1f, 1f, snowAlpha);
                GUI.DrawTextureWithTexCoords(new Rect(0f, 0f, w, h), _noiseTex, new Rect(uOff, vOff, w / 150f, h / 150f));
            }

            // Rolling horizontal sync-tear hum bars + PAL/NTSC chroma flicker behind concrete walls, weak RSSI, or AA impacts
            if (!snap.IsStaticFade && (snap.IsOccludedByWall || snap.RssiPercent < 65f || snap.AaGlitchIntensity > 0.05f || snap.PropDamaged))
            {
                float severity = Mathf.Clamp01(rssiLoss + (snap.IsOccludedByWall ? 0.35f : 0f) + snap.AaGlitchIntensity * 0.95f + (snap.PropDamaged ? 0.22f : 0f));
                float humY = (t * 210f) % (h + 80f) - 40f;
                GUI.color = new Color(0.05f, 0.05f, 0.05f, 0.22f * severity);
                GUI.DrawTexture(new Rect(0f, humY, w, 26f), _whiteTex);

                // Brief sync-tear horizontal jitter lines (extra violent when bullets snap nearby or hit frame!)
                float tearPulse = Mathf.Sin(t * 19.3f) * Mathf.Sin(t * 7.1f);
                if (tearPulse > 0.45f || snap.AaGlitchIntensity > 0.22f)
                {
                    int bands = snap.AaGlitchIntensity > 0.45f ? 3 : 1;
                    for (int b = 0; b < bands; b++)
                    {
                        float tearY = ((t * 640f + b * 237f) % h);
                        GUI.color = new Color(0.95f, 0.95f, 0.95f, 0.28f * severity);
                        GUI.DrawTexture(new Rect(0f, tearY, w, 3f + b * 2f), _whiteTex);

                        // Subtle PAL/NTSC chroma flicker stripe (magenta/cyan phase bleed)
                        GUI.color = ((tearPulse > 0.72f) || (b == 1))
                            ? new Color(0.85f, 0.20f, 0.85f, 0.16f * severity)
                            : new Color(0.15f, 0.85f, 0.85f, 0.16f * severity);
                        GUI.DrawTexture(new Rect(0f, tearY + 3f, w, 5f), _whiteTex);
                    }
                }
            }

            // Radial barrel-lens goggles vignette
            if (FpvConfig.ShowGogglesVignette.Value)
            {
                GUI.color = new Color(1f, 1f, 1f, snap.IsBellyCam ? 0.45f : 0.88f);
                GUI.DrawTexture(new Rect(0f, 0f, w, h), _vignetteTex);
            }

            GUI.color = prev;
        }

        private void DrawFallbackImagingOverlay(float w, float h, BellyCamImagingMode mode)
        {
            Color prev = GUI.color;
            if (mode == BellyCamImagingMode.ThermalWhot)
            {
                GUI.color = new Color(0.10f, 0.12f, 0.14f, 0.32f);
                GUI.DrawTexture(new Rect(0f, 0f, w, h), _whiteTex);
            }
            else if (mode == BellyCamImagingMode.Nvg)
            {
                GUI.color = new Color(0.06f, 0.38f, 0.14f, 0.28f);
                GUI.DrawTexture(new Rect(0f, 0f, w, h), _whiteTex);
            }
            GUI.color = prev;
        }

        private void DrawGoggleVisorWipe(float w, float h, float fraction)
        {
            float t = Mathf.Clamp01(fraction);
            Color prev = GUI.color;

            // Padded matte-black FPV goggle upper shroud sweeping smoothly down from top of screen
            float shroudH = h * t;
            GUI.color = new Color(0.02f, 0.02f, 0.025f, Mathf.Lerp(0.92f, 1.0f, t));
            GUI.DrawTexture(new Rect(0f, 0f, w, shroudH), _whiteTex);

            // Contoured foam cheek-rim strip along the descending edge
            float rimH = Mathf.Min(28f, h * 0.03f);
            if (shroudH > 2f && shroudH < h - 2f)
            {
                GUI.color = new Color(0.11f, 0.11f, 0.13f, 0.95f);
                GUI.DrawTexture(new Rect(0f, shroudH - rimH * 0.5f, w, rimH), _whiteTex);

                // Subtle dual-lens curved binocular shadow below rim
                GUI.color = new Color(0f, 0f, 0f, 0.55f * (1f - t * 0.5f));
                GUI.DrawTexture(new Rect(0f, shroudH + rimH * 0.5f, w, 18f), _whiteTex);
            }

            GUI.color = prev;
        }

        private void DrawVtxSyncLockOverlay(float w, float h, float fraction)
        {
            float f = Mathf.Clamp01(fraction);
            Color prev = GUI.color;
            float t = Time.unscaledTime;

            // Analog snow burst fading cleanly out as 5.8GHz Raceband R8 locks onto drone VTX
            float uOff = (t * 29.7f) % 1f;
            float vOff = (t * 43.3f) % 1f;
            GUI.color = new Color(1f, 1f, 1f, f * 0.92f);
            GUI.DrawTextureWithTexCoords(new Rect(0f, 0f, w, h), _noiseTex, new Rect(uOff, vOff, w / 140f, h / 140f));

            // Rolling horizontal sync-lock bar
            float barY = (1f - f) * h;
            GUI.color = new Color(0.95f, 0.95f, 0.95f, f * 0.55f);
            GUI.DrawTexture(new Rect(0f, barY, w, 6f), _whiteTex);
            GUI.color = new Color(0.15f, 0.85f, 0.85f, f * 0.28f);
            GUI.DrawTexture(new Rect(0f, barY + 6f, w, 5f), _whiteTex);

            if (f > 0.25f)
            {
                Color col = new Color(0.96f, 0.98f, 0.96f, Mathf.Clamp01(f * 1.4f));
                DrawOutlinedLabel(new Rect(w * 0.5f - 240f, h * 0.5f - 18f, 480f, 36f),
                    "5.8GHz RX  //  RACEBAND R8 5917MHz LOCK", _osdAlertStyle, col);
            }

            GUI.color = prev;
        }

        private void DrawSignalLostBanner(float w, float h, bool isDetonation, bool isShotDown)
        {
            Color prev = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.72f);
            GUI.DrawTexture(new Rect(w * 0.5f - 250f, h * 0.5f - 48f, 500f, 96f), _whiteTex);
            GUI.color = prev;

            Color white = new Color(0.96f, 0.96f, 0.96f, 0.98f);
            DrawOutlinedLabel(new Rect(w * 0.5f - 240f, h * 0.5f - 40f, 480f, 44f), "NO SIGNAL", _bigAlertStyle, white);
            string sub = isDetonation
                ? "5.8GHz VTX LINK LOST  //  WARHEAD DETONATED"
                : (isShotDown
                    ? "5.8GHz VTX LINK LOST  //  DRONE SHOT DOWN"
                    : "5.8GHz VTX LINK LOST  //  OUT OF RANGE");
            DrawOutlinedLabel(new Rect(w * 0.5f - 240f, h * 0.5f + 10f, 480f, 26f), sub, _smallCenterStyle, white);
        }

        private void DrawBetaflightMax7456Osd(float w, float h, in TelemetrySnapshot snap)
        {
            float padX = Mathf.Max(28f, w * 0.028f);
            float padY = Mathf.Max(22f, h * 0.028f);
            Color baseCol = GetBaseOsdColor();
            bool blink3Hz = ((int)(Time.unscaledTime * 6f) & 1) == 0;

            // TOP-LEFT: ELRS LQ + dBm (blinks < -92dBm or LQ < 60%)
            bool linkCrit = snap.ElrsDbm < -92 || snap.ElrsLq < 60;
            if (!linkCrit || blink3Hz)
            {
                DrawOutlinedLabel(new Rect(padX, padY, 240f, 24f), _strElrs, _osdLeftStyle, baseCol);
            }

            // TOP-CENTER: Compass Tape + Home Arrow & Distance
            DrawOutlinedLabel(new Rect(w * 0.5f - 220f, padY, 440f, 24f), _strCompass, _osdCenterStyle, baseCol);
            DrawOutlinedLabel(new Rect(w * 0.5f - 110f, padY + 24f, 220f, 24f), _strHome, _osdCenterStyle, baseCol);

            // TOP-RIGHT: Flight Timer, Pack + Per-Cell Voltage, Live Amps + mAh
            DrawOutlinedLabel(new Rect(w - padX - 240f, padY, 240f, 24f), _strTimer, _osdRightStyle, baseCol);

            bool lowBat = snap.BatteryFraction < 0.22f;
            if (!lowBat || blink3Hz)
            {
                DrawOutlinedLabel(new Rect(w - padX - 240f, padY + 24f, 240f, 24f), _strVolts, _osdRightStyle, baseCol);
            }
            DrawOutlinedLabel(new Rect(w - padX - 240f, padY + 48f, 240f, 24f), _strAmps, _osdRightStyle, baseCol);

            // CENTER: Classic Betaflight "— v —" Crosshair + Monochrome Artificial Horizon + Side Roll Ticks
            DrawBetaflightHorizonAndCrosshair(w, h, snap.PitchDeg, snap.RollDeg, baseCol);

            // CENTER PRIORITY ALERT (3 Hz blink)
            if (!string.IsNullOrEmpty(_strPriorityAlert) && blink3Hz)
            {
                DrawOutlinedLabel(new Rect(w * 0.5f - 200f, h * 0.5f - 78f, 400f, 28f), _strPriorityAlert, _osdAlertStyle, baseCol);
            }

            // BOTTOM-LEFT: Flight Mode + Throttle % + Craft Callsign
            float botY = h - padY - 94f;
            DrawOutlinedLabel(new Rect(padX, botY, 260f, 24f), _strMode, _osdLeftStyle, baseCol);
            DrawOutlinedLabel(new Rect(padX, botY + 24f, 260f, 24f), _strThrottle, _osdLeftStyle, baseCol);
            DrawOutlinedLabel(new Rect(padX, botY + 48f, 280f, 24f), _strCallsign, _osdLeftStyle, baseCol);

            // BOTTOM-RIGHT: Speed KM/H + Altitude + Payload
            DrawOutlinedLabel(new Rect(w - padX - 320f, botY, 320f, 24f), _strSpeed, _osdRightStyle, baseCol);
            DrawOutlinedLabel(new Rect(w - padX - 320f, botY + 24f, 320f, 24f), _strAlt, _osdRightStyle, baseCol);
            DrawOutlinedLabel(new Rect(w - padX - 360f, botY + 48f, 360f, 24f), _strPayload, _osdRightStyle, baseCol);

            // Bottom subtle keybind footer
            DrawOutlinedLabel(new Rect(padX, h - 26f, w - padX * 2f, 22f), _strBottomKeys, _smallCenterStyle, new Color(baseCol.r, baseCol.g, baseCol.b, 0.72f));
        }

        private void DrawBetaflightHorizonAndCrosshair(float w, float h, float pitchDeg, float rollDeg, Color col)
        {
            float cx = w * 0.5f;
            float cy = h * 0.5f;
            Color prev = GUI.color;

            // Classic Betaflight MAX7456 "— v —" center crosshair (with black backing)
            GUI.color = new Color(0f, 0f, 0f, 0.85f);
            GUI.DrawTexture(new Rect(cx - 25f, cy - 2f, 16f, 4f), _whiteTex);
            GUI.DrawTexture(new Rect(cx + 9f, cy - 2f, 16f, 4f), _whiteTex);
            GUI.DrawTexture(new Rect(cx - 4f, cy - 1f, 8f, 4f), _whiteTex);
            GUI.DrawTexture(new Rect(cx - 2f, cy + 1f, 4f, 5f), _whiteTex);

            GUI.color = col;
            GUI.DrawTexture(new Rect(cx - 24f, cy - 1f, 14f, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(cx + 10f, cy - 1f, 14f, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(cx - 3f, cy, 6f, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(cx - 1f, cy + 2f, 2f, 3f), _whiteTex);

            // Fixed left/right side roll/pitch index brackets
            GUI.color = new Color(col.r, col.g, col.b, 0.65f);
            for (int t = -2; t <= 2; t++)
            {
                float ty = cy + t * 28f;
                float tw = (t == 0) ? 10f : 6f;
                GUI.DrawTexture(new Rect(cx - 148f, ty - 1f, tw, 2f), _whiteTex);
                GUI.DrawTexture(new Rect(cx + 148f - tw, ty - 1f, tw, 2f), _whiteTex);
            }

            // Rotating monochrome Artificial Horizon ladder
            Matrix4x4 savedMatrix = GUI.matrix;
            GUIUtility.RotateAroundPivot(-rollDeg, new Vector2(cx, cy));

            float pitchOffset = Mathf.Clamp(pitchDeg * 3.1f, -150f, 150f);
            float hy = cy + pitchOffset;

            GUI.color = new Color(col.r, col.g, col.b, 0.72f);
            GUI.DrawTexture(new Rect(cx - 108f, hy - 1f, 58f, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(cx + 50f, hy - 1f, 58f, 2f), _whiteTex);

            // +15 / -15 deg pitch ladder bars
            GUI.color = new Color(col.r, col.g, col.b, 0.45f);
            GUI.DrawTexture(new Rect(cx - 68f, hy - 46f, 26f, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(cx + 42f, hy - 46f, 26f, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(cx - 68f, hy + 46f, 26f, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(cx + 42f, hy + 46f, 26f, 2f), _whiteTex);

            GUI.matrix = savedMatrix;
            GUI.color = prev;
        }

        private void DrawBellyCamHud(float w, float h, in TelemetrySnapshot snap)
        {
            float cx = w * 0.5f;
            float cy = h * 0.5f;
            Color prev = GUI.color;
            Color hudCol = snap.ImagingMode == BellyCamImagingMode.Nvg
                ? new Color(0.68f, 1.0f, 0.72f, 0.95f)
                : new Color(0.95f, 0.97f, 0.96f, 0.96f);

            // Top tactical telemetry ribbon
            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(new Rect(w * 0.5f - 310f, 18f, 620f, 30f), _whiteTex);
            GUI.color = hudCol;
            GUI.DrawTexture(new Rect(w * 0.5f - 310f, 47f, 620f, 1.5f), _whiteTex);
            GUI.color = prev;

            DrawOutlinedLabel(new Rect(w * 0.5f - 305f, 22f, 610f, 24f), _strBellyRibbon, _osdCenterStyle, hudCol);

            // Top-left ELRS & Top-right Battery compact readouts
            DrawOutlinedLabel(new Rect(24f, 22f, 200f, 24f), _strElrs, _osdLeftStyle, hudCol);
            DrawOutlinedLabel(new Rect(w - 224f, 22f, 200f, 24f), _strVolts, _osdRightStyle, hudCol);

            // Nadir crosshair
            GUI.color = new Color(hudCol.r, hudCol.g, hudCol.b, 0.55f);
            GUI.DrawTexture(new Rect(cx - 28f, cy - 1f, 20f, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(cx + 8f, cy - 1f, 20f, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(cx - 1f, cy - 28f, 2f, 20f), _whiteTex);
            GUI.DrawTexture(new Rect(cx - 1f, cy + 8f, 2f, 20f), _whiteTex);

            // Predicted ballistic impact pip + dotted velocity lead vector + altitude-scaled blast radius brackets
            float rx = snap.HasDropPoint ? Mathf.Clamp(snap.DropScreenPos.x, 48f, w - 48f) : cx;
            float ry = snap.HasDropPoint ? Mathf.Clamp(h - snap.DropScreenPos.y, 64f, h - 84f) : cy;

            Vector2 nadir = new Vector2(cx, cy);
            Vector2 impactPt = new Vector2(rx, ry);
            Vector2 delta = impactPt - nadir;
            float distPx = delta.magnitude;

            if (distPx > 8f)
            {
                GUI.color = new Color(1.0f, 0.88f, 0.25f, 0.80f);
                int dots = Mathf.Clamp(Mathf.FloorToInt(distPx / 10f), 2, 28);
                for (int i = 1; i < dots; i++)
                {
                    Vector2 pt = Vector2.Lerp(nadir, impactPt, i / (float)dots);
                    GUI.DrawTexture(new Rect(pt.x - 1.5f, pt.y - 1.5f, 3f, 3f), _whiteTex);
                }
            }

            // Scale blast radius corner brackets dynamically with altitude (closer ground = wider blast footprint on screen)
            float altClamped = Mathf.Clamp(snap.AltitudeMeters, 6f, 120f);
            float bracketRadius = Mathf.Clamp(520f / altClamped, 18f, 76f);
            float armLen = Mathf.Clamp(bracketRadius * 0.42f, 8f, 22f);

            Color pipCol = snap.BombsRemaining > 0
                ? new Color(1.0f, 0.86f, 0.24f, 0.96f)
                : new Color(0.85f, 0.40f, 0.35f, 0.85f);

            GUI.color = pipCol;
            // Top-left bracket
            GUI.DrawTexture(new Rect(rx - bracketRadius, ry - bracketRadius, armLen, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(rx - bracketRadius, ry - bracketRadius, 2f, armLen), _whiteTex);
            // Top-right bracket
            GUI.DrawTexture(new Rect(rx + bracketRadius - armLen, ry - bracketRadius, armLen, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(rx + bracketRadius - 2f, ry - bracketRadius, 2f, armLen), _whiteTex);
            // Bottom-left bracket
            GUI.DrawTexture(new Rect(rx - bracketRadius, ry + bracketRadius - 2f, armLen, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(rx - bracketRadius, ry + bracketRadius - armLen, 2f, armLen), _whiteTex);
            // Bottom-right bracket
            GUI.DrawTexture(new Rect(rx + bracketRadius - armLen, ry + bracketRadius - 2f, armLen, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(rx + bracketRadius - 2f, ry + bracketRadius - armLen, 2f, armLen), _whiteTex);

            // Impact center pip
            GUI.DrawTexture(new Rect(rx - 3f, ry - 3f, 6f, 6f), _whiteTex);
            GUI.color = prev;

            DrawOutlinedLabel(new Rect(rx - 70f, ry + bracketRadius + 6f, 140f, 22f), _strBellyTti, _osdCenterStyle, pipCol);

            // Bottom visual bomb bay rack
            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(new Rect(w * 0.5f - 220f, h - 68f, 440f, 34f), _whiteTex);
            GUI.color = prev;
            DrawOutlinedLabel(new Rect(w * 0.5f - 215f, h - 63f, 430f, 24f), _strBellyBay, _osdCenterStyle, hudCol);

            DrawOutlinedLabel(new Rect(24f, h - 26f, w - 48f, 22f), _strBottomKeys, _smallCenterStyle, new Color(hudCol.r, hudCol.g, hudCol.b, 0.78f));
        }

        private void DrawUavBdaHud(float w, float h, in TelemetrySnapshot snap)
        {
            Color prev = GUI.color;

            // Brief 0.22s impact flash + analog static cut into overhead Recon UAV feed
            if (snap.UavBdaInCutFlash)
            {
                float flashAlpha = Mathf.Clamp01(1f - snap.UavBdaElapsed / 0.10f);
                if (flashAlpha > 0.01f)
                {
                    GUI.color = new Color(1f, 0.96f, 0.88f, flashAlpha * 0.85f);
                    GUI.DrawTexture(new Rect(0f, 0f, w, h), _whiteTex);
                }
                float ox = UnityEngine.Random.value;
                float oy = UnityEngine.Random.value;
                GUI.color = new Color(1f, 1f, 1f, 0.78f);
                GUI.DrawTextureWithTexCoords(new Rect(0f, 0f, w, h), _noiseTex, new Rect(ox, oy, w / 128f, h / 128f));
                GUI.color = prev;
                DrawOutlinedLabel(new Rect(w * 0.5f - 280f, h * 0.46f, 560f, 36f), "FPV IMPACT — LINKING RECON UAV BDA...", _osdAlertStyle, Color.white);
                return;
            }

            if (snap.ImagingUsingFallback)
            {
                DrawFallbackImagingOverlay(w, h, snap.ImagingMode);
            }

            // Subtle EO/IR digital scanlines + light vignette
            GUI.color = new Color(1f, 1f, 1f, 0.32f);
            GUI.DrawTextureWithTexCoords(new Rect(0f, 0f, w, h), _scanlineTex, new Rect(0f, 0f, w * 0.5f, h * 0.5f));
            GUI.color = new Color(1f, 1f, 1f, 0.35f);
            GUI.DrawTexture(new Rect(0f, 0f, w, h), _vignetteTex);

            Color hudCol = snap.ImagingMode == BellyCamImagingMode.Nvg
                ? new Color(0.75f, 1.0f, 0.78f, 0.92f)
                : new Color(0.94f, 0.96f, 0.94f, 0.92f);

            // Center Recon Gimbal Reticle & Corner Tracking Brackets around impact crater
            float cx = w * 0.5f;
            float cy = h * 0.5f;
            GUI.color = new Color(hudCol.r, hudCol.g, hudCol.b, 0.72f);

            // Crosshair ticks with center gap
            GUI.DrawTexture(new Rect(cx - 42f, cy - 1f, 28f, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(cx + 14f, cy - 1f, 28f, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(cx - 1f, cy - 42f, 2f, 28f), _whiteTex);
            GUI.DrawTexture(new Rect(cx - 1f, cy + 14f, 2f, 28f), _whiteTex);

            // Gimbal lock-box brackets
            const float bw = 96f;
            const float bh = 74f;
            const float bl = 22f;
            GUI.DrawTexture(new Rect(cx - bw, cy - bh, bl, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(cx - bw, cy - bh, 2f, bl), _whiteTex);
            GUI.DrawTexture(new Rect(cx + bw - bl, cy - bh, bl, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(cx + bw - 2f, cy - bh, 2f, bl), _whiteTex);
            GUI.DrawTexture(new Rect(cx - bw, cy + bh - 2f, bl, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(cx - bw, cy + bh - bl, 2f, bl), _whiteTex);
            GUI.DrawTexture(new Rect(cx + bw - bl, cy + bh - 2f, bl, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(cx + bw - 2f, cy + bh - bl, 2f, bl), _whiteTex);

            // Top-left military UAV header + pulsing REC indicator
            string camStr = snap.ImagingMode == BellyCamImagingMode.ThermalWhot ? "IR-WHOT"
                          : (snap.ImagingMode == BellyCamImagingMode.Nvg ? "LLTV-NVG" : "EO-DAY");
            bool blink = ((int)(Time.unscaledTime * 2.5f) % 2) == 0;
            Color recCol = blink ? new Color(1.0f, 0.25f, 0.22f, 0.96f) : new Color(0.65f, 0.16f, 0.16f, 0.55f);

            DrawOutlinedLabel(new Rect(28f, 24f, 440f, 24f), "ORLAN-10 // RECON BDA FEED", _osdLeftStyle, hudCol);
            DrawOutlinedLabel(new Rect(28f, 48f, 320f, 22f), "● REC   TARGET IMPACT TRACK", _smallLeftStyle, recCol);

            // Live BDA Casualty / Kill Confirmation readout!
            if (snap.UavBdaConfirmedKills > 0)
            {
                Color kiaCol = new Color(0.32f, 1.0f, 0.48f, 0.98f);
                DrawOutlinedLabel(new Rect(28f, 74f, 420f, 26f), $"BDA CONFIRM: {snap.UavBdaConfirmedKills} KIA", _osdLeftStyle, kiaCol);
            }
            else if (snap.UavBdaTargetsInZone > 0)
            {
                Color assessCol = new Color(1.0f, 0.84f, 0.30f, 0.94f);
                DrawOutlinedLabel(new Rect(28f, 74f, 420f, 24f), $"BDA ASSESSING ({snap.UavBdaTargetsInZone} IN BLAST ZONE)", _smallLeftStyle, assessCol);
            }
            else
            {
                DrawOutlinedLabel(new Rect(28f, 74f, 420f, 22f), "BDA STATUS: IMPACT OBSERVED", _smallLeftStyle, new Color(hudCol.r, hudCol.g, hudCol.b, 0.80f));
            }

            // Top-right sensor telemetry
            float rem = Mathf.Max(0f, snap.UavBdaDuration - snap.UavBdaElapsed);
            DrawOutlinedLabel(new Rect(w - 360f, 24f, 332f, 24f), $"SENSOR: {camStr}   ZOOM: {snap.UavBdaZoomFactor:F1}x", _osdRightStyle, hudCol);
            DrawOutlinedLabel(new Rect(w - 360f, 48f, 332f, 22f), $"ALT: {snap.UavBdaAltMeters:F0}M   SLANT: {snap.UavBdaSlantRange:F0}M   HDG: {Mathf.RoundToInt(snap.UavBdaHeadingDeg):000}°", _osdRightStyle, hudCol);

            // Bottom-left grid + countdown bar
            DrawOutlinedLabel(new Rect(28f, h - 78f, 380f, 22f), $"IMPACT GRID {snap.UavBdaTargetX:+0000;-0000}E / {snap.UavBdaTargetZ:+0000;-0000}N   BDA {rem:F1}s", _smallLeftStyle, hudCol);

            float barW = 240f;
            float frac = snap.UavBdaDuration > 0.1f ? Mathf.Clamp01(rem / snap.UavBdaDuration) : 0f;
            GUI.color = new Color(0.10f, 0.12f, 0.10f, 0.72f);
            GUI.DrawTexture(new Rect(28f, h - 52f, barW, 6f), _whiteTex);
            GUI.color = new Color(hudCol.r, hudCol.g, hudCol.b, 0.88f);
            GUI.DrawTexture(new Rect(28f, h - 52f, barW * frac, 6f), _whiteTex);

            // Bottom-center crisp control strip
            DrawOutlinedLabel(
                new Rect(w * 0.5f - 340f, h - 38f, 680f, 24f),
                $"[{FpvConfig.KeyBellyCamImaging.Value}] EO/WHOT/NVG   [SCROLL] ZOOM   [SPACE] RETURN TO PMC   [{FpvConfig.ToggleDroneHotkey.Value}] NEXT DRONE",
                _smallCenterStyle,
                new Color(hudCol.r, hudCol.g, hudCol.b, 0.86f));

            GUI.color = prev;
        }

        private void DrawReconPingMarker(float w, float h, in TelemetrySnapshot snap)
        {
            float sx = snap.ReconPingScreenPos.x;
            float sy = h - snap.ReconPingScreenPos.y;
            if (sx < 16f || sx > w - 16f || sy < 16f || sy > h - 16f)
                return;

            float fade = Mathf.Clamp01(snap.ReconPingRemaining / 2.5f);
            Color col = snap.ReconPingIsHostile
                ? new Color(1.0f, 0.34f, 0.24f, 0.90f * fade)
                : new Color(0.35f, 0.92f, 1.0f, 0.88f * fade);

            Color prev = GUI.color;
            GUI.color = col;
            // Clean tactical corner diamond / bracket reticle
            const float r = 8f;
            GUI.DrawTexture(new Rect(sx - r, sy - r, 5f, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(sx - r, sy - r, 2f, 5f), _whiteTex);
            GUI.DrawTexture(new Rect(sx + r - 5f, sy - r, 5f, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(sx + r - 2f, sy - r, 2f, 5f), _whiteTex);
            GUI.DrawTexture(new Rect(sx - r, sy + r - 2f, 5f, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(sx - r, sy + r - 5f, 2f, 5f), _whiteTex);
            GUI.DrawTexture(new Rect(sx + r - 5f, sy + r - 2f, 5f, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(sx + r - 2f, sy + r - 5f, 2f, 5f), _whiteTex);
            GUI.DrawTexture(new Rect(sx - 1.5f, sy - 1.5f, 3f, 3f), _whiteTex);
            GUI.color = prev;

            string tag = snap.ReconPingIsHostile
                ? $"TGT {Mathf.RoundToInt(snap.ReconPingDistance)}M"
                : $"PING {Mathf.RoundToInt(snap.ReconPingDistance)}M";
            DrawOutlinedLabel(new Rect(sx - 56f, sy + 12f, 112f, 20f), tag, _smallCenterStyle, col);
        }

        private void DrawStatusToast(float w, float h, string text, float alpha, bool inFlight, bool isWarning)
        {
            Color prev = GUI.color;
            float boxW = inFlight ? 540f : 460f;
            float boxH = inFlight ? 42f : 38f;
            float px = w * 0.5f - boxW * 0.5f;
            float py = inFlight ? (h * 0.24f) : (h - 108f);

            Color accent = isWarning
                ? new Color(1.0f, 0.28f, 0.22f, 0.96f * alpha)
                : new Color(0.95f, 0.97f, 0.95f, 0.92f * alpha);

            GUI.color = new Color(0.05f, 0.06f, 0.07f, (inFlight ? 0.78f : 0.84f) * alpha);
            GUI.DrawTexture(new Rect(px, py, boxW, boxH), _whiteTex);
            GUI.color = accent;
            GUI.DrawTexture(new Rect(px, py, boxW, 2.5f), _whiteTex);
            if (inFlight)
            {
                GUI.DrawTexture(new Rect(px, py + boxH - 2f, boxW, 2f), _whiteTex);
            }
            GUI.color = prev;

            GUIStyle style = inFlight ? _osdAlertStyle : _osdCenterStyle;
            DrawOutlinedLabel(new Rect(px + 10f, py + 7f, boxW - 20f, boxH - 14f), text, style, accent);
        }

        private void DrawStickWizard(float w, float h, in StickWizardSnapshot wiz, FpvHidInput hid)
        {
            const float boxW = 580f;
            const float boxH = 196f;
            float px = w * 0.5f - boxW * 0.5f;
            float py = h * 0.5f - boxH * 0.5f;

            Color prev = GUI.color;
            GUI.color = new Color(0.04f, 0.06f, 0.05f, 0.92f);
            GUI.DrawTexture(new Rect(px, py, boxW, boxH), _whiteTex);

            Color borderCol = wiz.Step == StickWizardStep.Failed
                ? new Color(1.0f, 0.32f, 0.25f, 0.95f)
                : (wiz.Step == StickWizardStep.Done
                    ? new Color(0.32f, 0.98f, 0.48f, 0.95f)
                    : new Color(0.95f, 0.82f, 0.25f, 0.95f));

            GUI.color = borderCol;
            GUI.DrawTexture(new Rect(px, py, boxW, 3f), _whiteTex);
            GUI.DrawTexture(new Rect(px, py + boxH - 2f, boxW, 2f), _whiteTex);
            GUI.color = prev;

            DrawOutlinedLabel(new Rect(px + 16f, py + 12f, boxW - 32f, 26f), $"FPV RADIO AUTO-CALIBRATION  |  {wiz.Title}", _osdCenterStyle, borderCol);
            DrawOutlinedLabel(new Rect(px + 18f, py + 48f, boxW - 36f, 44f), wiz.Instruction, _smallCenterStyle, Color.white);

            // Progress bar
            float barX = px + 30f;
            float barY = py + 104f;
            float barW = boxW - 60f;
            float barH = 14f;
            GUI.color = new Color(0.18f, 0.20f, 0.18f, 0.95f);
            GUI.DrawTexture(new Rect(barX, barY, barW, barH), _whiteTex);
            GUI.color = borderCol;
            GUI.DrawTexture(new Rect(barX, barY, barW * Mathf.Clamp01(wiz.StepProgress), barH), _whiteTex);
            GUI.color = prev;

            DrawOutlinedLabel(new Rect(px + 18f, py + 128f, boxW - 36f, 24f), wiz.StatusLine ?? "", _smallCenterStyle, new Color(0.75f, 0.96f, 0.80f, 0.95f));
            DrawOutlinedLabel(new Rect(px + 18f, py + 160f, boxW - 36f, 22f), "[SPACE] Confirm Step Early    |    [ESC] or [F10] Cancel", _smallCenterStyle, new Color(0.85f, 0.85f, 0.85f, 0.80f));
        }

        private void DrawLiveStickMonitor(float w, float h, bool wizardActive, FpvHidInput hid)
        {
            const float panelW = 456f;
            const float panelH = 300f;
            float px = w * 0.5f - panelW * 0.5f;
            float py = wizardActive ? Mathf.Max(20f, h * 0.5f - 108f - panelH) : 72f;

            Color prev = GUI.color;
            GUI.color = new Color(0.05f, 0.07f, 0.06f, 0.88f);
            GUI.DrawTexture(new Rect(px, py, panelW, panelH), _whiteTex);

            GUI.color = new Color(0.35f, 0.88f, 0.48f, 0.85f);
            GUI.DrawTexture(new Rect(px, py, panelW, 2f), _whiteTex);
            GUI.DrawTexture(new Rect(px, py + panelH - 2f, panelW, 2f), _whiteTex);
            GUI.color = prev;

            GUI.Label(new Rect(px + 10f, py + 6f, panelW - 20f, 22f), _strStickHeader, _panelTitleStyle);

            float y = py + 32f;
            for (int i = 0; i < FpvHidInput.AxisCount; i++)
            {
                bool avail = hid.HasAxis[i];
                GUI.Label(new Rect(px + 10f, y - 2f, 186f, 22f), _strAxisLabels[i], _smallLeftStyle);

                float barX = px + 200f;
                float barW = 242f;
                float barH = 14f;

                GUI.color = avail ? new Color(0.18f, 0.22f, 0.18f, 0.95f) : new Color(0.12f, 0.12f, 0.12f, 0.65f);
                GUI.DrawTexture(new Rect(barX, y + 2f, barW, barH), _whiteTex);

                if (avail)
                {
                    // Center tick + trim marker
                    GUI.color = new Color(0.75f, 0.75f, 0.75f, 0.55f);
                    GUI.DrawTexture(new Rect(barX + barW * 0.5f - 1f, y + 1f, 2f, barH + 2f), _whiteTex);

                    float trim = hid.AxisCenterTrim[i];
                    if (Mathf.Abs(trim) > 0.005f)
                    {
                        float trimX = barX + barW * (0.5f + Mathf.Clamp(trim, -0.5f, 0.5f) * 0.5f);
                        GUI.color = new Color(1.0f, 0.82f, 0.25f, 0.90f);
                        GUI.DrawTexture(new Rect(trimX - 1f, y, 2f, barH + 4f), _whiteTex);
                    }

                    float val = Mathf.Clamp(hid.RawAxes[i], -1f, 1f);
                    float fillX = val >= 0f ? barX + barW * 0.5f : barX + barW * (0.5f + val * 0.5f);
                    float fillW = Mathf.Abs(val) * (barW * 0.5f);
                    GUI.color = (i >= 6) ? new Color(0.32f, 0.82f, 0.98f, 0.95f) : new Color(0.28f, 0.95f, 0.48f, 0.95f);
                    GUI.DrawTexture(new Rect(fillX, y + 3f, Mathf.Max(2f, fillW), barH - 2f), _whiteTex);
                }

                y += 24f;
            }

            GUI.color = prev;
            GUI.Label(new Rect(px + 10f, y + 6f, panelW - 20f, 22f), _strMappedSummary, _panelTitleStyle);
            GUI.Label(new Rect(px + 10f, y + 28f, panelW - 20f, 22f), _strActiveButtons, _smallLeftStyle);
        }

        /// <summary>
        /// Draws crisp MAX7456-style text with a 4-direction 1px solid black outline (zero allocations).
        /// </summary>
        private void DrawOutlinedLabel(Rect r, string text, GUIStyle style, Color color)
        {
            _outlineScratchStyle.fontSize = style.fontSize;
            _outlineScratchStyle.alignment = style.alignment;
            _outlineScratchStyle.fontStyle = style.fontStyle;

            GUI.Label(new Rect(r.x - 1f, r.y, r.width, r.height), text, _outlineScratchStyle);
            GUI.Label(new Rect(r.x + 1f, r.y, r.width, r.height), text, _outlineScratchStyle);
            GUI.Label(new Rect(r.x, r.y - 1f, r.width, r.height), text, _outlineScratchStyle);
            GUI.Label(new Rect(r.x, r.y + 1f, r.width, r.height), text, _outlineScratchStyle);

            Color prev = style.normal.textColor;
            style.normal.textColor = color;
            GUI.Label(r, text, style);
            style.normal.textColor = prev;
        }

        public void Dispose()
        {
            if (_whiteTex != null) { UnityEngine.Object.Destroy(_whiteTex); _whiteTex = null; }
            if (_noiseTex != null) { UnityEngine.Object.Destroy(_noiseTex); _noiseTex = null; }
            if (_scanlineTex != null) { UnityEngine.Object.Destroy(_scanlineTex); _scanlineTex = null; }
            if (_vignetteTex != null) { UnityEngine.Object.Destroy(_vignetteTex); _vignetteTex = null; }
            if (_ownedMonoFont != null) { UnityEngine.Object.Destroy(_ownedMonoFont); _ownedMonoFont = null; }
        }
    }
}
