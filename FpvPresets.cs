using UnityEngine;

namespace FpvDrone
{
    public enum DronePresetId
    {
        Kamikaze7_PG7V,
        Freestyle5_Ripper,
        BabaYaga10_Bomber,
        Whoop3_Cqb,
        Custom
    }

    public enum FlightMode
    {
        Angle,
        Horizon,
        Acro
    }

    public enum BellyCamImagingMode
    {
        Day,
        ThermalWhot,
        Nvg
    }

    public enum OsdColorStyle
    {
        Max7456White,
        ClassicGreen
    }

    public enum RadioPreset
    {
        Custom,
        EdgeTX_RadioMaster_AETR,
        TBS_Spektrum_TAER,
        DJI_FPV_Controller,
        Xbox_PS_Gamepad,
        KeyboardMouseOnly
    }

    internal sealed class DronePreset
    {
        public DronePresetId Id;
        public string Callsign;
        public string DisplayName;
        public string ToastLabel;

        // Frame & mass
        public float RadiusMeters;
        public float DryMassKg;
        public float WarheadMassKg;
        public float BombUnitMassKg;
        public float MaxThrustNewtons;

        // Betaflight 4.4+ Actual Rates (deg/s & expo)
        public float RpCenterRateDeg;
        public float RpMaxRateDeg;
        public float RpExpo;
        public float YawCenterRateDeg;
        public float YawMaxRateDeg;
        public float YawExpo;

        // Attitude, aerodynamics & real sim inertia
        public float KRate;
        public float PitchRateScale;
        public float YawRateScale;
        public float MaxAngularAccelRad;
        public float MotorSpoolTau;
        public float PropPitchSpeedMps;
        public float AngleMaxDeg;
        public float RotorDragXY;
        public float RotorDragZ;
        public float QuadDragXY;
        public float QuadDragZ;
        public float BladeFlap;
        public float Propwash;

        // FPV camera
        public float CameraTiltDeg;
        public float FovDeg;

        // Battery & current
        public int CellCount;
        public float FullVoltage;
        public float EmptyVoltage;
        public float CapacityMah;
        public float BatteryDurationSeconds;
        public float HoverAmps;
        public float WotAmps;

        // Weapons & payload
        public int BombsCount;
        public string BombType;
        public float BombPowerMult;
        public bool KamikazeArmed;
        public float KamikazePowerMult;
        public float KamikazeRadiusMult;
        public string WarheadLabel;
        public bool HasContactWires;

        // Audio & start mode
        public float MotorPitchMult;
        public FlightMode StartMode;

        public static readonly DronePreset Kamikaze7 = new DronePreset
        {
            Id = DronePresetId.Kamikaze7_PG7V,
            Callsign = "STRIKE-7 PG7V",
            DisplayName = "7\" Strike Kamikaze (PG-7V)",
            ToastLabel = "FPV KIT: STRIKE-7 PG7V (7\" Kamikaze)",
            RadiusMeters = 0.21f,
            DryMassKg = 1.15f,
            WarheadMassKg = 1.45f,
            BombUnitMassKg = 0.25f,
            MaxThrustNewtons = 76f,
            RpCenterRateDeg = 130f,
            RpMaxRateDeg = 460f,
            RpExpo = 0.45f,
            YawCenterRateDeg = 110f,
            YawMaxRateDeg = 360f,
            YawExpo = 0.40f,
            KRate = 17.5f,
            PitchRateScale = 0.78f,
            YawRateScale = 0.40f,
            MaxAngularAccelRad = 48f,
            MotorSpoolTau = 0.075f,
            PropPitchSpeedMps = 46f,
            AngleMaxDeg = 48f,
            RotorDragXY = 0.085f,
            RotorDragZ = 0.14f,
            QuadDragXY = 0.012f,
            QuadDragZ = 0.024f,
            BladeFlap = 0.12f,
            Propwash = 3.0f,
            CameraTiltDeg = 25f,
            FovDeg = 108f,
            CellCount = 6,
            FullVoltage = 25.2f,
            EmptyVoltage = 19.8f,
            CapacityMah = 6000f,
            BatteryDurationSeconds = 420f,
            HoverAmps = 24f,
            WotAmps = 110f,
            BombsCount = 0,
            BombType = "F-1",
            BombPowerMult = 1.0f,
            KamikazeArmed = true,
            KamikazePowerMult = 2.6f,
            KamikazeRadiusMult = 1.9f,
            WarheadLabel = "PG-7V",
            HasContactWires = true,
            MotorPitchMult = 0.88f,
            StartMode = FlightMode.Horizon
        };

        public static readonly DronePreset Freestyle5 = new DronePreset
        {
            Id = DronePresetId.Freestyle5_Ripper,
            Callsign = "FREESTYLE-5",
            DisplayName = "5\" Freestyle Ripper",
            ToastLabel = "FPV KIT: FREESTYLE-5 (5\" Ripper)",
            RadiusMeters = 0.16f,
            DryMassKg = 0.68f,
            WarheadMassKg = 0.15f,
            BombUnitMassKg = 0.25f,
            MaxThrustNewtons = 60f,
            RpCenterRateDeg = 200f,
            RpMaxRateDeg = 720f,
            RpExpo = 0.55f,
            YawCenterRateDeg = 160f,
            YawMaxRateDeg = 580f,
            YawExpo = 0.45f,
            KRate = 32f,
            PitchRateScale = 0.90f,
            YawRateScale = 0.45f,
            MaxAngularAccelRad = 120f,
            MotorSpoolTau = 0.038f,
            PropPitchSpeedMps = 54f,
            AngleMaxDeg = 55f,
            RotorDragXY = 0.045f,
            RotorDragZ = 0.075f,
            QuadDragXY = 0.0058f,
            QuadDragZ = 0.0115f,
            BladeFlap = 0.16f,
            Propwash = 2.1f,
            CameraTiltDeg = 30f,
            FovDeg = 112f,
            CellCount = 6,
            FullVoltage = 25.2f,
            EmptyVoltage = 21.0f,
            CapacityMah = 1300f,
            BatteryDurationSeconds = 240f,
            HoverAmps = 14f,
            WotAmps = 85f,
            BombsCount = 1,
            BombType = "VOG-25",
            BombPowerMult = 1.0f,
            KamikazeArmed = true,
            KamikazePowerMult = 1.5f,
            KamikazeRadiusMult = 1.3f,
            WarheadLabel = "VOG-25",
            HasContactWires = false,
            MotorPitchMult = 1.15f,
            StartMode = FlightMode.Acro
        };

        public static readonly DronePreset BabaYaga10 = new DronePreset
        {
            Id = DronePresetId.BabaYaga10_Bomber,
            Callsign = "BABA-YAGA 10",
            DisplayName = "10\" Heavy Bomber (6x VOG-25)",
            ToastLabel = "FPV KIT: BABA-YAGA 10 (10\" Heavy Bomber)",
            RadiusMeters = 0.32f,
            DryMassKg = 2.60f,
            WarheadMassKg = 0.30f,
            BombUnitMassKg = 0.45f,
            MaxThrustNewtons = 122f,
            RpCenterRateDeg = 90f,
            RpMaxRateDeg = 280f,
            RpExpo = 0.35f,
            YawCenterRateDeg = 80f,
            YawMaxRateDeg = 220f,
            YawExpo = 0.30f,
            KRate = 12.5f,
            PitchRateScale = 0.92f,
            YawRateScale = 0.35f,
            MaxAngularAccelRad = 26f,
            MotorSpoolTau = 0.125f,
            PropPitchSpeedMps = 34f,
            AngleMaxDeg = 35f,
            RotorDragXY = 0.16f,
            RotorDragZ = 0.28f,
            QuadDragXY = 0.028f,
            QuadDragZ = 0.056f,
            BladeFlap = 0.09f,
            Propwash = 3.8f,
            CameraTiltDeg = 10f,
            FovDeg = 98f,
            CellCount = 6,
            FullVoltage = 25.2f,
            EmptyVoltage = 19.8f,
            CapacityMah = 12000f,
            BatteryDurationSeconds = 600f,
            HoverAmps = 38f,
            WotAmps = 130f,
            BombsCount = 6,
            BombType = "VOG-25",
            BombPowerMult = 1.2f,
            KamikazeArmed = false,
            KamikazePowerMult = 1.8f,
            KamikazeRadiusMult = 1.5f,
            WarheadLabel = "SCUTTLE",
            HasContactWires = false,
            MotorPitchMult = 0.58f,
            StartMode = FlightMode.Angle
        };

        public static readonly DronePreset Whoop3 = new DronePreset
        {
            Id = DronePresetId.Whoop3_Cqb,
            Callsign = "WHOOP-3 CQB",
            DisplayName = "3\" Indoor CQB Whoop",
            ToastLabel = "FPV KIT: WHOOP-3 CQB (3\" Indoor Ducted)",
            RadiusMeters = 0.09f,
            DryMassKg = 0.22f,
            WarheadMassKg = 0.12f,
            BombUnitMassKg = 0.15f,
            MaxThrustNewtons = 16.5f,
            RpCenterRateDeg = 170f,
            RpMaxRateDeg = 560f,
            RpExpo = 0.50f,
            YawCenterRateDeg = 150f,
            YawMaxRateDeg = 480f,
            YawExpo = 0.45f,
            KRate = 25f,
            PitchRateScale = 0.92f,
            YawRateScale = 0.48f,
            MaxAngularAccelRad = 95f,
            MotorSpoolTau = 0.030f,
            PropPitchSpeedMps = 36f,
            AngleMaxDeg = 40f,
            RotorDragXY = 0.055f,
            RotorDragZ = 0.095f,
            QuadDragXY = 0.0085f,
            QuadDragZ = 0.017f,
            BladeFlap = 0.18f,
            Propwash = 1.6f,
            CameraTiltDeg = 15f,
            FovDeg = 105f,
            CellCount = 4,
            FullVoltage = 16.8f,
            EmptyVoltage = 14.0f,
            CapacityMah = 650f,
            BatteryDurationSeconds = 180f,
            HoverAmps = 6f,
            WotAmps = 28f,
            BombsCount = 1,
            BombType = "RGD-5",
            BombPowerMult = 1.0f,
            KamikazeArmed = true,
            KamikazePowerMult = 1.2f,
            KamikazeRadiusMult = 1.0f,
            WarheadLabel = "RGD-5",
            HasContactWires = true,
            MotorPitchMult = 1.55f,
            StartMode = FlightMode.Horizon
        };

        public static DronePreset Resolve(DronePresetId id)
        {
            switch (id)
            {
                case DronePresetId.Kamikaze7_PG7V: return Kamikaze7;
                case DronePresetId.Freestyle5_Ripper: return Freestyle5;
                case DronePresetId.BabaYaga10_Bomber: return BabaYaga10;
                case DronePresetId.Whoop3_Cqb: return Whoop3;
                case DronePresetId.Custom:
                default:
                    return BuildCustomFromConfig();
            }
        }

        public static DronePresetId NextPreset(DronePresetId current)
        {
            switch (current)
            {
                case DronePresetId.Kamikaze7_PG7V: return DronePresetId.Freestyle5_Ripper;
                case DronePresetId.Freestyle5_Ripper: return DronePresetId.BabaYaga10_Bomber;
                case DronePresetId.BabaYaga10_Bomber: return DronePresetId.Whoop3_Cqb;
                case DronePresetId.Whoop3_Cqb: return DronePresetId.Custom;
                default: return DronePresetId.Kamikaze7_PG7V;
            }
        }

        private static DronePreset BuildCustomFromConfig()
        {
            float dryMass = 0.85f;
            float warheadMass = 0.35f;
            float bombUnit = 0.25f;
            int bombs = FpvConfig.BombsPerDrone.Value;
            float totalRefMass = dryMass + warheadMass + bombs * bombUnit;
            float thrustAccel = Mathf.Max(15f, FpvConfig.MaxThrustAccel.Value);
            float maxRate = FpvConfig.MaxAcroRateDegPerSec.Value;
            float expo = FpvConfig.AcroExpo.Value;
            float drag = FpvConfig.AirDrag.Value;

            return new DronePreset
            {
                Id = DronePresetId.Custom,
                Callsign = "CUSTOM FPV",
                DisplayName = "Custom F12 Config",
                ToastLabel = "FPV KIT: CUSTOM (Manual F12 Config)",
                RadiusMeters = 0.18f,
                DryMassKg = dryMass,
                WarheadMassKg = warheadMass,
                BombUnitMassKg = bombUnit,
                MaxThrustNewtons = thrustAccel * totalRefMass,
                RpCenterRateDeg = Mathf.Clamp(maxRate * 0.28f, 60f, 300f),
                RpMaxRateDeg = maxRate,
                RpExpo = expo,
                YawCenterRateDeg = Mathf.Clamp(maxRate * 0.22f, 50f, 240f),
                YawMaxRateDeg = maxRate * 0.78f,
                YawExpo = expo * 0.85f,
                KRate = 24f,
                PitchRateScale = 0.88f,
                YawRateScale = 0.42f,
                MaxAngularAccelRad = 80f,
                MotorSpoolTau = 0.050f,
                PropPitchSpeedMps = 48f,
                AngleMaxDeg = FpvConfig.AngleMaxTiltDeg.Value,
                RotorDragXY = Mathf.Clamp(drag * 0.14f, 0.02f, 0.30f),
                RotorDragZ = Mathf.Clamp(drag * 0.24f, 0.04f, 0.50f),
                QuadDragXY = Mathf.Clamp(drag * 0.020f, 0.003f, 0.045f),
                QuadDragZ = Mathf.Clamp(drag * 0.040f, 0.006f, 0.090f),
                BladeFlap = 0.14f,
                Propwash = 2.4f,
                CameraTiltDeg = FpvConfig.CameraTiltDegrees.Value,
                FovDeg = FpvConfig.FpvFov.Value,
                CellCount = 6,
                FullVoltage = 25.2f,
                EmptyVoltage = 20.4f,
                CapacityMah = 3000f,
                BatteryDurationSeconds = FpvConfig.BatteryDurationSeconds.Value,
                HoverAmps = 18f,
                WotAmps = 90f,
                BombsCount = bombs,
                BombType = FpvConfig.BombType.Value,
                BombPowerMult = FpvConfig.BombPowerMultiplier.Value,
                KamikazeArmed = FpvConfig.KamikazeImpactArmed.Value,
                KamikazePowerMult = FpvConfig.KamikazePowerMultiplier.Value,
                KamikazeRadiusMult = FpvConfig.KamikazeRadiusMultiplier.Value,
                WarheadLabel = FpvConfig.BombType.Value,
                HasContactWires = FpvConfig.ShowContactWires.Value,
                MotorPitchMult = 1.0f,
                StartMode = FpvConfig.CustomStartFlightMode.Value
            };
        }
    }
}
