using System;
using BepInEx.Configuration;
using UnityEngine;

namespace FpvDrone
{
    internal static class FpvConfig
    {
        private static bool _applyingRadioPreset;

        // [1. General]
        public static ConfigEntry<bool> Enabled;
        public static ConfigEntry<DronePresetId> ActiveDronePreset;
        public static ConfigEntry<KeyCode> ToggleDroneHotkey;
        public static ConfigEntry<KeyCode> KeyCyclePreset;
        public static ConfigEntry<bool> ExitOnPlayerDamage;
        public static ConfigEntry<float> DroneCooldownSeconds;
        public static ConfigEntry<bool> UnlimitedDrones;
        public static ConfigEntry<bool> AlertBotsWithSound;
        public static ConfigEntry<bool> OperatorEarsOnDrone;
        public static ConfigEntry<bool> FollowDroneLodBoost;
        public static ConfigEntry<bool> RememberFlightMode;
        public static ConfigEntry<FlightMode> SavedFlightMode;

        // [2. Flight & Physics (Mode 2)]
        public static ConfigEntry<bool> StartInAngleMode;
        public static ConfigEntry<FlightMode> CustomStartFlightMode;
        public static ConfigEntry<bool> UseBetaflightRates;
        public static ConfigEntry<bool> AngleFpvCameraMix;
        public static ConfigEntry<bool> EnablePropwashBuffet;
        public static ConfigEntry<float> CameraTiltDegrees;
        public static ConfigEntry<float> FpvFov;
        public static ConfigEntry<float> MaxThrustAccel;
        public static ConfigEntry<float> HoverThrottle;
        public static ConfigEntry<float> MaxAcroRateDegPerSec;
        public static ConfigEntry<float> AcroExpo;
        public static ConfigEntry<float> AngleMaxTiltDeg;
        public static ConfigEntry<float> AirDrag;
        public static ConfigEntry<float> GravityScale;
        public static ConfigEntry<float> BatteryDurationSeconds;
        public static ConfigEntry<float> MaxSignalRangeMeters;

        // [3. Weapons (Kamikaze + Bomber)]
        public static ConfigEntry<int> BombsPerDrone;
        public static ConfigEntry<string> BombType;
        public static ConfigEntry<bool> BombImpactDetonate;
        public static ConfigEntry<float> BombPowerMultiplier;
        public static ConfigEntry<bool> KamikazeImpactArmed;
        public static ConfigEntry<bool> AlwaysShowContactWiresWhenArmed;
        public static ConfigEntry<float> KamikazeWorldImpactSpeed;
        public static ConfigEntry<float> ProximityDetonateRadius;
        public static ConfigEntry<float> KamikazePowerMultiplier;
        public static ConfigEntry<float> KamikazeRadiusMultiplier;
        public static ConfigEntry<float> StaticFadeAfterDetonateSeconds;

        // [4. USB HID FPV Controller (winmm.dll)]
        public static ConfigEntry<bool> UseFpvController;
        public static ConfigEntry<RadioPreset> RadioPreset;
        public static ConfigEntry<KeyCode> KeyCalibrateRadio;
        public static ConfigEntry<bool> StartStickWizard;
        public static ConfigEntry<int> ControllerDeviceIndex;
        public static ConfigEntry<int> ThrottleAxis;
        public static ConfigEntry<int> YawAxis;
        public static ConfigEntry<int> PitchAxis;
        public static ConfigEntry<int> RollAxis;
        public static ConfigEntry<bool> InvertThrottle;
        public static ConfigEntry<bool> InvertYaw;
        public static ConfigEntry<bool> InvertPitch;
        public static ConfigEntry<bool> InvertRoll;
        public static ConfigEntry<float> StickDeadzone;
        public static ConfigEntry<bool> ThrottleIsZeroAtBottom;
        public static ConfigEntry<string> CalibratedTrims;
        public static ConfigEntry<string> CalibratedMinMax;
        public static ConfigEntry<int> AuxDropBombChannel;
        public static ConfigEntry<int> AuxDropBombButton;
        public static ConfigEntry<int> AuxModeToggleChannel;
        public static ConfigEntry<bool> AuxModeIs3PosSwitch;
        public static ConfigEntry<int> AuxModeToggleButton;
        public static ConfigEntry<int> AuxBellyCamChannel;
        public static ConfigEntry<bool> AuxBellyIs3PosSwitch;
        public static ConfigEntry<int> AuxBellyCamButton;
        public static ConfigEntry<int> AuxArmChannel;
        public static ConfigEntry<int> AuxArmButton;
        public static ConfigEntry<bool> AuxArmIsMomentaryToggle;
        public static ConfigEntry<int> AuxDetonateButton;
        public static ConfigEntry<bool> ShowLiveStickMonitor;

        // [5. Keyboard & Mouse & OSD]
        public static ConfigEntry<KeyCode> KeyDropBomb;
        public static ConfigEntry<KeyCode> KeyBellyCam;
        public static ConfigEntry<KeyCode> KeyBellyCamImaging;
        public static ConfigEntry<KeyCode> KeyDetonate;
        public static ConfigEntry<KeyCode> KeyToggleFlightMode;
        public static ConfigEntry<KeyCode> KeyToggleArm;
        public static ConfigEntry<KeyCode> KeyReconPing;
        public static ConfigEntry<float> ReconPingDurationSeconds;
        public static ConfigEntry<float> MouseSensitivity;
        public static ConfigEntry<bool> ShowBetaflightOsd;
        public static ConfigEntry<OsdColorStyle> OsdColorStyle;
        public static ConfigEntry<bool> ShowContactWires;
        public static ConfigEntry<bool> ShowAnalogStatic;
        public static ConfigEntry<bool> ShowGogglesVignette;

        // [6. Bot Anti-Air & Immersion]
        public static ConfigEntry<bool> EnableBotAntiAir;
        public static ConfigEntry<float> BotAntiAirHearDistance;
        public static ConfigEntry<float> BotAntiAirShootDistance;
        public static ConfigEntry<float> BotAntiAirAccuracy;
        public static ConfigEntry<int> DroneArmorHits;
        public static ConfigEntry<bool> BotScatterOnDroneEnabled;
        public static ConfigEntry<bool> CraterInvestigationEnabled;
        public static ConfigEntry<bool> EnableWindAndImmersionAudio;
        public static ConfigEntry<float> MotorAudioVolume;
        public static ConfigEntry<bool> EnableCameraMicroShake;

        // [7. Physical Deploy & Operator Immersion]
        public static ConfigEntry<bool> EnableDeployAnimation;
        public static ConfigEntry<bool> GroundTakeoffEnabled;
        public static ConfigEntry<bool> ShowOperatorGogglesAndRadio;

        // [8. Recon UAV BDA Kill-Cam]
        public static ConfigEntry<bool> EnableUavBdaCam;
        public static ConfigEntry<float> UavBdaDurationSeconds;
        public static ConfigEntry<float> UavBdaAltitudeMeters;
        public static ConfigEntry<float> UavBdaFovDegrees;
        public static ConfigEntry<BellyCamImagingMode> UavBdaStartImagingMode;

        // [9. Enemy FPV Drone Threat]
        public static ConfigEntry<bool> EnableEnemyFpvThreat;
        public static ConfigEntry<bool> EnemyFpvOnlyDuringHuntMode;
        public static ConfigEntry<float> EnemyFpvMinIntervalSeconds;
        public static ConfigEntry<float> EnemyFpvMaxIntervalSeconds;
        public static ConfigEntry<float> EnemyFpvDiveSpeedMps;
        public static ConfigEntry<float> EnemyFpvHealth;
        public static ConfigEntry<float> EnemyFpvDamageMultiplier;
        public static ConfigEntry<float> EnemyFpvAudioVolume;
        public static ConfigEntry<bool> ShowEnemyFpvWarningToast;
        public static ConfigEntry<bool> EnemyFpvTestSpawnNow;

        // [1. General - Performance & ORBIT Synergy]
        public static ConfigEntry<bool> DisableOcclusionWhileAirborne;
        public static ConfigEntry<float> DroneOrbitWakeRadiusMeters;

        public static void Init(ConfigFile cfg)
        {
            const string s1 = "1. General";
            Enabled = cfg.Bind(s1, "Enabled", true, "Master enable/disable for the FPV Drone plugin.");
            ActiveDronePreset = cfg.Bind(s1, "ActiveDronePreset", DronePresetId.Kamikaze7_PG7V,
                "Active ready-to-fly FPV drone kit (cycle pre-launch with F8, or choose Custom to use manual F12 physics/payload sliders).");
            ToggleDroneHotkey = cfg.Bind(s1, "ToggleDroneHotkey", KeyCode.F7, "Hotkey to launch or exit the FPV drone in-raid.");
            KeyCyclePreset = cfg.Bind(s1, "KeyCyclePreset", KeyCode.F8, "Pre-launch hotkey to cycle between Drone Preset Kits.");
            ExitOnPlayerDamage = cfg.Bind(s1, "ExitOnPlayerDamage", true, "Immediately exit FPV goggles back to your PMC if your PMC takes damage.");
            DroneCooldownSeconds = cfg.Bind(s1, "DroneCooldownSeconds", 3f,
                new ConfigDescription("Cooldown in seconds between drone flights.", new AcceptableValueRange<float>(0f, 60f)));
            UnlimitedDrones = cfg.Bind(s1, "UnlimitedDrones", true, "If true, unlimited drones per raid; if false, 1 drone per raid.");
            AlertBotsWithSound = cfg.Bind(s1, "AlertBotsWithSound", true, "Pulse AI hearing events from the drone position so Scavs/PMCs hear the buzzing overhead.");
            OperatorEarsOnDrone = cfg.Bind(s1, "OperatorEarsOnDrone", true, "If true, audio listener follows the drone; if false, keeps your ears on your PMC body.");
            FollowDroneLodBoost = cfg.Bind(s1, "FollowDroneLodBoost", true,
                "Compensate wide-FOV LOD bias, extend render distance modestly, and sync PerfectCulling to the live drone camera position while flying.");
            DisableOcclusionWhileAirborne = cfg.Bind(s1, "DisableOcclusionWhileAirborne", true,
                "Disable Unity baked Umbra occlusion culling while airborne to prevent empty sky-cell building cutouts on urban maps (toggle off on open maps like Woods for extra FPS).");
            DroneOrbitWakeRadiusMeters = cfg.Bind(s1, "DroneOrbitWakeRadiusMeters", 180f,
                new ConfigDescription("Wake ORBIT Ghost-Sleeping bots within this radius (meters) of the airborne drone so distant POIs stay alive during long-range recon (0 = disabled).",
                    new AcceptableValueRange<float>(0f, 350f)));
            RememberFlightMode = cfg.Bind(s1, "RememberFlightMode", true,
                "Remember your last flight mode across launches (automatically synced to physical 3-pos radio switch if connected).");
            SavedFlightMode = cfg.Bind(s1, "SavedFlightMode", FlightMode.Acro,
                "Last used flight mode persisted when RememberFlightMode is enabled.");

            const string s2 = "2. Flight & Physics (Mode 2)";
            StartInAngleMode = cfg.Bind(s2, "StartInAngleMode", true, "Legacy Custom-mode flag (see CustomStartFlightMode).");
            CustomStartFlightMode = cfg.Bind(s2, "CustomStartFlightMode", FlightMode.Horizon,
                "Initial flight mode when using the Custom preset (Angle, Horizon, or Acro).");
            UseBetaflightRates = cfg.Bind(s2, "UseBetaflightRates", false,
                "If false, uses Betaflight 4.4+ Actual Rates; if true, uses classic Betaflight Super-Rate curve.");
            AngleFpvCameraMix = cfg.Bind(s2, "AngleFpvCameraMix", false,
                "In Angle/Horizon mode only, gently coordinates roll into yaw turns proportional to camera uptilt (never alters pure Acro sticks).");
            EnablePropwashBuffet = cfg.Bind(s2, "EnablePropwashBuffet", true,
                "Simulate Vortex Ring State (VRS) propwash oscillation when descending straight into your own wake.");
            CameraTiltDegrees = cfg.Bind(s2, "CameraTiltDegrees", 25f,
                new ConfigDescription("Custom preset upward FPV camera lens tilt in degrees.", new AcceptableValueRange<float>(0f, 55f)));
            FpvFov = cfg.Bind(s2, "FpvFov", 108f,
                new ConfigDescription("Custom preset FPV goggles camera field of view.", new AcceptableValueRange<float>(70f, 125f)));
            MaxThrustAccel = cfg.Bind(s2, "MaxThrustAccel", 38f,
                new ConfigDescription("Custom preset maximum upward thrust acceleration in m/s^2.", new AcceptableValueRange<float>(15f, 75f)));
            HoverThrottle = cfg.Bind(s2, "HoverThrottle", 0.35f,
                new ConfigDescription("Custom fallback hover throttle reference.", new AcceptableValueRange<float>(0.15f, 0.75f)));
            MaxAcroRateDegPerSec = cfg.Bind(s2, "MaxAcroRateDegPerSec", 520f,
                new ConfigDescription("Custom preset maximum rotational rate in degrees/sec.", new AcceptableValueRange<float>(150f, 1200f)));
            AcroExpo = cfg.Bind(s2, "AcroExpo", 0.45f,
                new ConfigDescription("Custom preset stick expo curve (0 = linear, higher = softer center).", new AcceptableValueRange<float>(0f, 0.85f)));
            AngleMaxTiltDeg = cfg.Bind(s2, "AngleMaxTiltDeg", 48f,
                new ConfigDescription("Custom preset maximum pitch/roll angle in degrees during Angle/Horizon mode.", new AcceptableValueRange<float>(15f, 75f)));
            AirDrag = cfg.Bind(s2, "AirDrag", 0.45f,
                new ConfigDescription("Custom preset aerodynamic drag coefficient.", new AcceptableValueRange<float>(0.05f, 2.0f)));
            GravityScale = cfg.Bind(s2, "GravityScale", 1.10f,
                new ConfigDescription("Flight gravity scale (1.00 = pure 9.81 m/s^2, 1.10 = authentic Velocidrone/Liftoff sim weight in wide FPV FOV; does not alter dropped bomb ballistics).",
                    new AcceptableValueRange<float>(0.85f, 1.50f)));
            BatteryDurationSeconds = cfg.Bind(s2, "BatteryDurationSeconds", 300f,
                new ConfigDescription("Custom preset flight battery life in seconds at hover.", new AcceptableValueRange<float>(30f, 1200f)));
            MaxSignalRangeMeters = cfg.Bind(s2, "MaxSignalRangeMeters", 500f,
                new ConfigDescription("Maximum 5.8GHz analog video / ELRS RC link range in meters from your PMC.", new AcceptableValueRange<float>(50f, 2000f)));

            const string s3 = "3. Weapons (Kamikaze + Bomber)";
            BombsPerDrone = cfg.Bind(s3, "BombsPerDrone", 4,
                new ConfigDescription("Custom preset number of droppable grenades carried per drone.", new AcceptableValueRange<int>(0, 12)));
            BombType = cfg.Bind(s3, "BombType", "VOG-25",
                new ConfigDescription("Custom preset munition template for dropped bombs and kamikaze warhead.",
                    new AcceptableValueList<string>("VOG-25", "F-1", "RGD-5", "M67")));
            BombImpactDetonate = cfg.Bind(s3, "BombImpactDetonate", true, "If true, dropped bombs explode instantly on impact; if false, 2.5s timed fuse.");
            BombPowerMultiplier = cfg.Bind(s3, "BombPowerMultiplier", 1.0f,
                new ConfigDescription("Custom preset blast strength multiplier for dropped bombs.", new AcceptableValueRange<float>(0.5f, 3.0f)));
            KamikazeImpactArmed = cfg.Bind(s3, "KamikazeImpactArmed", true, "Custom preset initial state of kamikaze impact fuse.");
            AlwaysShowContactWiresWhenArmed = cfg.Bind(s3, "AlwaysShowContactWiresWhenArmed", true,
                "Show bent copper contact wires and enable impact detonation on ANY drone kit (including BABA-YAGA 10 & FREESTYLE-5) whenever armed via SD / R.");
            KamikazeWorldImpactSpeed = cfg.Bind(s3, "KamikazeWorldImpactSpeed", 4.5f,
                new ConfigDescription("Minimum impact speed (m/s) against terrain/walls to detonate an armed kamikaze warhead (4.5 m/s = ~16 km/h; bot hits always detonate).",
                    new AcceptableValueRange<float>(2.0f, 25.0f)));
            ProximityDetonateRadius = cfg.Bind(s3, "ProximityDetonateRadius", 0.0f,
                new ConfigDescription("Optional airburst proximity radius (meters) around Scavs/PMCs for armed kamikaze drones (0 = direct contact/wire only).",
                    new AcceptableValueRange<float>(0.0f, 2.5f)));
            KamikazePowerMultiplier = cfg.Bind(s3, "KamikazePowerMultiplier", 1.8f,
                new ConfigDescription("Custom preset blast strength and fragment multiplier for kamikaze detonation.", new AcceptableValueRange<float>(0.5f, 3.5f)));
            KamikazeRadiusMultiplier = cfg.Bind(s3, "KamikazeRadiusMultiplier", 1.5f,
                new ConfigDescription("Custom preset blast radius and contusion multiplier for kamikaze detonation.", new AcceptableValueRange<float>(0.5f, 2.5f)));
            StaticFadeAfterDetonateSeconds = cfg.Bind(s3, "StaticFadeAfterDetonateSeconds", 1.4f,
                new ConfigDescription("Duration of full-screen FPV analog static snow after kamikaze detonation before returning to PMC.", new AcceptableValueRange<float>(0.2f, 4.0f)));

            const string s4 = "4. USB HID FPV Controller (winmm.dll)";
            UseFpvController = cfg.Bind(s4, "UseFpvController", true, "Enable direct Windows hid.dll 8-channel (with winmm.dll fallback) USB HID polling for EdgeTX/OpenTX/RadioMaster/TBS/Jumper/gamepad controllers.");
            RadioPreset = cfg.Bind(s4, "RadioPreset", FpvDrone.RadioPreset.EdgeTX_RadioMaster_AETR,
                "Quick radio channel-order preset. Changing this immediately updates axes, inversions, and throttle mode.");
            KeyCalibrateRadio = cfg.Bind(s4, "KeyCalibrateRadio", KeyCode.F10,
                "Hotkey to launch the interactive 10-second Stick Auto-Calibration Wizard (works on-foot or mid-flight).");
            StartStickWizard = cfg.Bind(s4, "StartStickWizard", false,
                "Toggle ON in F12 to immediately launch the interactive Stick Auto-Calibration Wizard.");
            ControllerDeviceIndex = cfg.Bind(s4, "ControllerDeviceIndex", -1,
                new ConfigDescription("Joystick device ID (-1 = auto-detect first plugged-in controller, prioritizing EdgeTX/RadioMaster, or 0..15).", new AcceptableValueRange<int>(-1, 15)));
            ThrottleAxis = cfg.Bind(s4, "ThrottleAxis", 2,
                new ConfigDescription("HID axis index for Throttle (0=X/CH1, 1=Y/CH2, 2=Z/CH3, 3=Rx/CH4, 4=Ry/CH5, 5=Rz/CH6, 6=Slider/CH7, 7=Dial/CH8).", new AcceptableValueRange<int>(0, 7)));
            YawAxis = cfg.Bind(s4, "YawAxis", 3,
                new ConfigDescription("HID axis index for Yaw (0=X/CH1, 1=Y/CH2, 2=Z/CH3, 3=Rx/CH4, 4=Ry/CH5, 5=Rz/CH6, 6=Slider/CH7, 7=Dial/CH8).", new AcceptableValueRange<int>(0, 7)));
            PitchAxis = cfg.Bind(s4, "PitchAxis", 1,
                new ConfigDescription("HID axis index for Pitch (0=X/CH1, 1=Y/CH2, 2=Z/CH3, 3=Rx/CH4, 4=Ry/CH5, 5=Rz/CH6, 6=Slider/CH7, 7=Dial/CH8).", new AcceptableValueRange<int>(0, 7)));
            RollAxis = cfg.Bind(s4, "RollAxis", 0,
                new ConfigDescription("HID axis index for Roll (0=X/CH1, 1=Y/CH2, 2=Z/CH3, 3=Rx/CH4, 4=Ry/CH5, 5=Rz/CH6, 6=Slider/CH7, 7=Dial/CH8).", new AcceptableValueRange<int>(0, 7)));
            InvertThrottle = cfg.Bind(s4, "InvertThrottle", false, "Invert Throttle axis.");
            InvertYaw = cfg.Bind(s4, "InvertYaw", false, "Invert Yaw axis.");
            InvertPitch = cfg.Bind(s4, "InvertPitch", false, "Invert Pitch axis.");
            InvertRoll = cfg.Bind(s4, "InvertRoll", false, "Invert Roll axis.");
            StickDeadzone = cfg.Bind(s4, "StickDeadzone", 0.04f,
                new ConfigDescription("Center deadzone for Yaw, Pitch, Roll (and centered throttle).", new AcceptableValueRange<float>(0f, 0.30f)));
            ThrottleIsZeroAtBottom = cfg.Bind(s4, "ThrottleIsZeroAtBottom", true, "True for real FPV radios (throttle -1..+1 maps to 0..1); false for spring-centered gamepads.");
            CalibratedTrims = cfg.Bind(s4, "CalibratedTrims", "0,0,0,0,0,0,0,0",
                "Auto-calibrated stick center trim offsets for axes 0..7 (populated by F10 Stick Wizard).");
            CalibratedMinMax = cfg.Bind(s4, "CalibratedMinMax", "-1:1,-1:1,-1:1,-1:1,-1:1,-1:1,-1:1,-1:1",
                "Auto-calibrated stick min:max endpoints for axes 0..7 (populated by F10 Stick Wizard).");
            AuxDropBombChannel = cfg.Bind(s4, "AuxDropBombChannel", 4,
                new ConfigDescription("HID axis index for AUX Drop Bomb switch (-1 to disable; default 4 = Ry/CH5 SA).", new AcceptableValueRange<int>(-1, 7)));
            AuxDropBombButton = cfg.Bind(s4, "AuxDropBombButton", 0,
                new ConfigDescription("HID button index fallback for Drop Bomb (-1 to disable; 0..31).", new AcceptableValueRange<int>(-1, 31)));
            AuxModeToggleChannel = cfg.Bind(s4, "AuxModeToggleChannel", 5,
                new ConfigDescription("HID axis index for AUX Flight Mode switch (-1 to disable; default 5 = Rz/CH6 SB 3-pos).", new AcceptableValueRange<int>(-1, 7)));
            AuxModeIs3PosSwitch = cfg.Bind(s4, "AuxModeIs3PosSwitch", true,
                "True = 3-position radio switch on AuxModeToggleChannel directly selects ANGLE (down), HORIZON (mid), ACRO (up). False = 2-pos toggle.");
            AuxModeToggleButton = cfg.Bind(s4, "AuxModeToggleButton", 1,
                new ConfigDescription("HID button index fallback for Flight Mode toggle (-1 to disable; 0..31).", new AcceptableValueRange<int>(-1, 31)));
            AuxBellyCamChannel = cfg.Bind(s4, "AuxBellyCamChannel", 6,
                new ConfigDescription("HID axis index for AUX Belly-Cam / Thermal switch (-1 to disable; default 6 = Slider/CH7 SC 3-pos).", new AcceptableValueRange<int>(-1, 7)));
            AuxBellyIs3PosSwitch = cfg.Bind(s4, "AuxBellyIs3PosSwitch", true,
                "True = 3-position switch on AuxBellyCamChannel selects NOSE FPV (down), BELLY DAY (mid), BELLY THERMAL WHOT (up). False = 2-pos toggle.");
            AuxBellyCamButton = cfg.Bind(s4, "AuxBellyCamButton", 3,
                new ConfigDescription("HID button index fallback for Belly-Cam Toggle (-1 to disable; 0..31).", new AcceptableValueRange<int>(-1, 31)));
            AuxArmChannel = cfg.Bind(s4, "AuxArmChannel", 7,
                new ConfigDescription("HID axis index for AUX Warhead Arm/Disarm (-1 to disable; default 7 = Dial/CH8 SD top-right button).", new AcceptableValueRange<int>(-1, 7)));
            AuxArmButton = cfg.Bind(s4, "AuxArmButton", -1,
                new ConfigDescription("HID button index fallback for Warhead Arm/Disarm (-1 to disable; 0..31).", new AcceptableValueRange<int>(-1, 31)));
            AuxArmIsMomentaryToggle = cfg.Bind(s4, "AuxArmIsMomentaryToggle", true,
                "True = pressing top-right SD button toggles Warhead ARMED <-> SAFE; False = high = ARMED, low = SAFE.");
            AuxDetonateButton = cfg.Bind(s4, "AuxDetonateButton", 2,
                new ConfigDescription("HID button index for Manual Kamikaze Detonate (-1 to disable; 0..31).", new AcceptableValueRange<int>(-1, 31)));
            ShowLiveStickMonitor = cfg.Bind(s4, "ShowLiveStickMonitor", false, "Show live USB HID 8-axis & button calibrator overlay on screen (works on-foot or flying).");

            const string s5 = "5. Keyboard & Mouse & OSD";
            KeyDropBomb = cfg.Bind(s5, "KeyDropBomb", KeyCode.Space, "Keyboard key to drop a bomb.");
            KeyBellyCam = cfg.Bind(s5, "KeyBellyCam", KeyCode.B, "Keyboard key to toggle downward Belly-Cam.");
            KeyBellyCamImaging = cfg.Bind(s5, "KeyBellyCamImaging", KeyCode.C, "Keyboard key to cycle Belly-Cam imaging mode (DAY / THERMAL WHOT / NVG).");
            KeyDetonate = cfg.Bind(s5, "KeyDetonate", KeyCode.X, "Keyboard key for manual kamikaze detonation.");
            KeyToggleFlightMode = cfg.Bind(s5, "KeyToggleFlightMode", KeyCode.M, "Keyboard key to cycle Flight Mode (ANGLE -> HORIZON -> ACRO).");
            KeyToggleArm = cfg.Bind(s5, "KeyToggleArm", KeyCode.R, "Keyboard key to arm/disarm kamikaze impact fuse.");
            KeyReconPing = cfg.Bind(s5, "KeyReconPing", KeyCode.G, "In-flight / UAV BDA key to laser-mark a tactical recon waypoint visible on-foot after exiting goggles (ignored on-foot so grenade key stays vanilla).");
            ReconPingDurationSeconds = cfg.Bind(s5, "ReconPingDurationSeconds", 30f,
                new ConfigDescription("Seconds a drone recon ping stays visible after returning to your PMC (0 = disabled).", new AcceptableValueRange<float>(0f, 120f)));
            MouseSensitivity = cfg.Bind(s5, "MouseSensitivity", 2.2f,
                new ConfigDescription("Mouse sensitivity for keyboard+mouse flight steering (muted automatically when a USB HID radio is connected).", new AcceptableValueRange<float>(0.2f, 10.0f)));
            ShowBetaflightOsd = cfg.Bind(s5, "ShowBetaflightOsd", true, "Display the Betaflight MAX7456 analog FPV goggles OSD.");
            OsdColorStyle = cfg.Bind(s5, "OsdColorStyle", FpvDrone.OsdColorStyle.Max7456White, "OSD font color palette (Max7456White = authentic monochrome PAL, ClassicGreen = v1 green).");
            ShowContactWires = cfg.Bind(s5, "ShowContactWires", true, "Draw bent copper kamikaze contact-wire whiskers in nose FPV view when armed.");
            ShowAnalogStatic = cfg.Bind(s5, "ShowAnalogStatic", true, "Display 5.8GHz analog scanlines, RSSI snow, sync-tear hum bars, and detonation static.");
            ShowGogglesVignette = cfg.Bind(s5, "ShowGogglesVignette", true, "Display radial barrel-lens analog FPV goggles vignette.");

            const string s6 = "6. Bot Anti-Air & Immersion";
            EnableBotAntiAir = cfg.Bind(s6, "EnableBotAntiAir", true,
                "When true, nearby Scavs/PMCs hear the buzzing drone overhead, shout, look up, and shoot at the drone with their rifles (without revealing your hidden PMC).");
            BotAntiAirHearDistance = cfg.Bind(s6, "BotAntiAirHearDistance", 55f,
                new ConfigDescription("Base distance (meters) at which bots hear the drone buzzing overhead (scales with throttle; high altitude stays sneaky).", new AcceptableValueRange<float>(15f, 120f)));
            BotAntiAirShootDistance = cfg.Bind(s6, "BotAntiAirShootDistance", 45f,
                new ConfigDescription("Maximum distance (meters) at which bots with clear line-of-sight open fire at the drone.", new AcceptableValueRange<float>(10f, 100f)));
            BotAntiAirAccuracy = cfg.Bind(s6, "BotAntiAirAccuracy", 1.0f,
                new ConfigDescription("Bot anti-air hit accuracy multiplier (hovering low is dangerous; fast weaving dives evade most fire).", new AcceptableValueRange<float>(0.2f, 2.5f)));
            DroneArmorHits = cfg.Bind(s6, "DroneArmorHits", 2,
                new ConfigDescription("Direct rifle hits required to shoot down a standard/heavy drone (first hit damages a prop & causes VTX interference; tiny Whoop always dies in 1).", new AcceptableValueRange<int>(1, 6)));
            BotScatterOnDroneEnabled = cfg.Bind(s6, "BotScatterOnDroneEnabled", true,
                "Cautious/normal bots (Timmy/Rat/Normal/most Scavs) shout panic lines and sprint for cover when hearing a drone overhead, while Chads & Bosses stand and fire AA bursts.");
            CraterInvestigationEnabled = cfg.Bind(s6, "CraterInvestigationEnabled", true,
                "Surviving nearby bots look toward and cautiously investigate drone blast craters (without ever revealing your hidden PMC position).");
            EnableWindAndImmersionAudio = cfg.Bind(s6, "EnableWindAndImmersionAudio", true,
                "Synthesize speed-reactive wind rush, VRS propwash rumble, bomb-release servo click, supersonic AA bullet cracks, and hit crunch audio.");
            MotorAudioVolume = cfg.Bind(s6, "MotorAudioVolume", 0.32f,
                new ConfigDescription("Master volume multiplier for your FPV drone's motor/prop hum and wind rush (0 = muted, 0.32 = comfortable goggles mix, 1.0 = loud onboard DVR mic).",
                    new AcceptableValueRange<float>(0.0f, 1.0f)));
            EnableCameraMicroShake = cfg.Bind(s6, "EnableCameraMicroShake", true,
                "Add subtle rotational FPV camera micro-shake on high-speed propwash, bomb drops, and nearby AA gunfire (purely visual; never alters Acro sticks).");

            const string s7 = "7. Physical Deploy & Operator Immersion";
            EnableDeployAnimation = cfg.Bind(s7, "EnableDeployAnimation", true,
                "Play the ~1.0s physical crouch, ground-placement, BLHeli 5-tone ESC startup chime, and FPV goggles pull-down/flip-up sequence on launch & exit (tap F7 mid-deploy to skip; damage always aborts instantly).");
            GroundTakeoffEnabled = cfg.Bind(s7, "GroundTakeoffEnabled", true,
                "Place the quadcopter resting on the ground right in front of your feet so you throttle up and take off from dirt/concrete instead of spawning mid-air.");
            ShowOperatorGogglesAndRadio = cfg.Bind(s7, "ShowOperatorGogglesAndRadio", true,
                "Attach procedural 3D FPV goggles (with dual 5.8GHz antennas) and an EdgeTX RC transmitter to your crouched PMC while flying.");

            const string s8 = "8. Recon UAV BDA Kill-Cam";
            EnableUavBdaCam = cfg.Bind(s8, "EnableUavBdaCam", true,
                "After a kamikaze impact, cut to a loitering overhead Recon UAV feed (EO/Thermal/NVG) so you can watch the explosion, ragdolls, and surviving bots scatter for kill confirmation.");
            UavBdaDurationSeconds = cfg.Bind(s8, "UavBdaDurationSeconds", 4.5f,
                new ConfigDescription("Seconds to hold the overhead Recon UAV BDA feed after kamikaze impact (press Space/Esc to exit early, F7 to launch next drone, C to toggle Thermal).",
                    new AcceptableValueRange<float>(1.5f, 12.0f)));
            UavBdaAltitudeMeters = cfg.Bind(s8, "UavBdaAltitudeMeters", 52f,
                new ConfigDescription("Preferred Recon UAV loiter height (meters) above the impact crater (automatically lowers indoors beneath ceilings).",
                    new AcceptableValueRange<float>(18f, 110f)));
            UavBdaFovDegrees = cfg.Bind(s8, "UavBdaFovDegrees", 42f,
                new ConfigDescription("Initial telephoto camera FOV (degrees) for the Recon UAV BDA gimbal (adjustable live with Mouse Wheel).",
                    new AcceptableValueRange<float>(20f, 75f)));
            UavBdaStartImagingMode = cfg.Bind(s8, "UavBdaStartImagingMode", BellyCamImagingMode.Day,
                "Default imaging feed when cutting to the Recon UAV BDA camera (press C mid-BDA to cycle DAY / THERMAL WHOT / NVG).");

            const string s9 = "9. Enemy FPV Drone Threat";
            EnableEnemyFpvThreat = cfg.Bind(s9, "EnableEnemyFpvThreat", true,
                "Periodically spawn buzzing 3D Enemy Kamikaze FPV Drones that stalk and dive at you (listen for the rising prop whine, dive into cover, or shoot them out of the sky!).");
            EnemyFpvOnlyDuringHuntMode = cfg.Bind(s9, "EnemyFpvOnlyDuringHuntMode", true,
                "When true, Enemy FPV Drones only hunt you while HunterDirector F4 Hunt Me Mode (or active gunshot heat) is ON. Turn OFF to face occasional enemy drones in Normal Raids too.");
            EnemyFpvMinIntervalSeconds = cfg.Bind(s9, "EnemyFpvMinIntervalSeconds", 95f,
                new ConfigDescription("Minimum seconds between incoming Enemy FPV Drone attacks.", new AcceptableValueRange<float>(25f, 600f)));
            EnemyFpvMaxIntervalSeconds = cfg.Bind(s9, "EnemyFpvMaxIntervalSeconds", 185f,
                new ConfigDescription("Maximum seconds between incoming Enemy FPV Drone attacks.", new AcceptableValueRange<float>(35f, 900f)));
            EnemyFpvDiveSpeedMps = cfg.Bind(s9, "EnemyFpvDiveSpeedMps", 26f,
                new ConfigDescription("Terminal dive speed (m/s) of incoming Enemy FPV Drones (lower = easier to shoot down or dodge).", new AcceptableValueRange<float>(14f, 40f)));
            EnemyFpvHealth = cfg.Bind(s9, "EnemyFpvHealth", 35f,
                new ConfigDescription("Durability HP of Enemy FPV Drones (35 = 1 rifle round or 1-2 shotgun pellets shoots it out of the sky!).", new AcceptableValueRange<float>(10f, 150f)));
            EnemyFpvDamageMultiplier = cfg.Bind(s9, "EnemyFpvDamageMultiplier", 0.85f,
                new ConfigDescription("Blast strength multiplier of Enemy FPV Drone detonations (0.85 = lethal on direct hit, survivable behind cover).", new AcceptableValueRange<float>(0.3f, 2.0f)));
            EnemyFpvAudioVolume = cfg.Bind(s9, "EnemyFpvAudioVolume", 0.72f,
                new ConfigDescription("Volume of the 3D spatial Doppler BLDC prop buzz on incoming Enemy FPV Drones.", new AcceptableValueRange<float>(0.1f, 1.0f)));
            ShowEnemyFpvWarningToast = cfg.Bind(s9, "ShowEnemyFpvWarningToast", false,
                "Show a brief warning banner when an Enemy FPV launches (OFF by default for pure diegetic listening!).");
            EnemyFpvTestSpawnNow = cfg.Bind(s9, "EnemyFpvTestSpawnNow", false,
                "Click ON in F12 to immediately spawn an incoming Enemy Kamikaze FPV ~95m out to test shooting it down (auto-resets to false).");

            RadioPreset.SettingChanged += OnRadioPresetChanged;
        }

        private static void OnRadioPresetChanged(object sender, EventArgs e)
        {
            ApplyRadioPreset(RadioPreset.Value);
        }

        public static void ApplyRadioPreset(RadioPreset preset)
        {
            if (_applyingRadioPreset || preset == FpvDrone.RadioPreset.Custom)
                return;

            _applyingRadioPreset = true;
            try
            {
                switch (preset)
                {
                    case FpvDrone.RadioPreset.EdgeTX_RadioMaster_AETR:
                        UseFpvController.Value = true;
                        RollAxis.Value = 0;
                        PitchAxis.Value = 1;
                        ThrottleAxis.Value = 2;
                        YawAxis.Value = 3;
                        InvertRoll.Value = false;
                        InvertPitch.Value = false;
                        InvertThrottle.Value = false;
                        InvertYaw.Value = false;
                        ThrottleIsZeroAtBottom.Value = true;
                        break;

                    case FpvDrone.RadioPreset.TBS_Spektrum_TAER:
                        UseFpvController.Value = true;
                        ThrottleAxis.Value = 0;
                        RollAxis.Value = 1;
                        PitchAxis.Value = 2;
                        YawAxis.Value = 3;
                        InvertRoll.Value = false;
                        InvertPitch.Value = false;
                        InvertThrottle.Value = false;
                        InvertYaw.Value = false;
                        ThrottleIsZeroAtBottom.Value = true;
                        break;

                    case FpvDrone.RadioPreset.DJI_FPV_Controller:
                        UseFpvController.Value = true;
                        RollAxis.Value = 0;
                        PitchAxis.Value = 1;
                        ThrottleAxis.Value = 2;
                        YawAxis.Value = 3;
                        InvertRoll.Value = false;
                        InvertPitch.Value = false;
                        InvertThrottle.Value = false;
                        InvertYaw.Value = false;
                        ThrottleIsZeroAtBottom.Value = true;
                        break;

                    case FpvDrone.RadioPreset.Xbox_PS_Gamepad:
                        UseFpvController.Value = true;
                        RollAxis.Value = 3;
                        PitchAxis.Value = 4;
                        ThrottleAxis.Value = 1;
                        YawAxis.Value = 0;
                        InvertRoll.Value = false;
                        InvertPitch.Value = true;
                        InvertThrottle.Value = true;
                        InvertYaw.Value = false;
                        ThrottleIsZeroAtBottom.Value = false;
                        break;

                    case FpvDrone.RadioPreset.KeyboardMouseOnly:
                        UseFpvController.Value = false;
                        break;
                }

                Plugin.Log?.LogInfo($"Applied RadioPreset: {preset}");
            }
            finally
            {
                _applyingRadioPreset = false;
            }
        }
    }
}
