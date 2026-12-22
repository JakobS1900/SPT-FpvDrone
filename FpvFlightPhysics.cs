using System;
using UnityEngine;

namespace FpvDrone
{
    /// <summary>
    /// Authentic Betaflight 4.4+ FPV flight dynamics engine:
    /// - Exact Quaternion Cascaded PD attitude/rate control (zeta = 1.0, zero gimbal lock)
    /// - Angle / Horizon / Acro flight modes + Actual Rates & Classic Betaflight Rates + FPV Camera Mix
    /// - Dynamic payload mass, quadratic brushless thrust curve, Airmode idle floor, battery sag droop
    /// - Anisotropic rotor + quadratic frame drag, blade-flapping pitch-back, and VRS propwash buffet
    /// - Split swept collision: QueryTriggerInteraction.Collide on Scav/PMC hitboxes + front contact-wire
    ///   OverlapSphere + optional proximity airburst, and QueryTriggerInteraction.Ignore on world geometry.
    /// </summary>
    internal sealed class FpvFlightPhysics : IDisposable
    {
        private const float Gravity = 9.81f;
        private const float MaxSubstepDt = 0.012f;
        private const float ThrustLinearity = 0.16f;
        private const float IdleThrottle = 0.045f;
        private const float KamikazeBotMinSpeed = 1.5f;
        public const float KamikazeArmingDelaySeconds = 0.8f;

        private static float EffectiveGravity => Gravity * Mathf.Clamp(FpvConfig.GravityScale.Value, 0.85f, 1.50f);

        private readonly Transform _ownerRoot;
        private readonly int _worldMask;
        private readonly int _botMask;
        private readonly int _combinedMask;

        // Pre-allocated NonAlloc physics query buffers (zero per-frame GC)
        private readonly RaycastHit[] _botHitBuffer = new RaycastHit[16];
        private readonly Collider[] _overlapBuffer = new Collider[16];

        public DronePreset Preset { get; }
        public GameObject DroneRoot { get; private set; }
        public Transform DroneTransform => DroneRoot != null ? DroneRoot.transform : null;

        public Vector3 Position { get; private set; }
        public Quaternion Rotation { get; private set; }
        public Vector3 Velocity { get; private set; }

        public FlightMode Mode { get; set; }
        public bool IsBellyCam { get; set; }

        public float PitchDeg { get; private set; }
        public float RollDeg { get; private set; }
        public float YawDeg { get; private set; }
        public float SpeedMps => Velocity.magnitude;
        public float AltitudeAboveGround { get; private set; }
        public bool IsImpactFuseActive => _flightAge >= KamikazeArmingDelaySeconds;

        public float CurrentMassKg { get; private set; }
        public float NaturalHoverThrottle { get; private set; }
        public Vector3 CurrentAccelLocal { get; private set; }
        public float MotorVibrationLevel { get; private set; }

        public Vector3 CameraWorldPos { get; private set; }
        public Quaternion CameraWorldRot { get; private set; }

        // Body-frame angular velocity (rad/s): x=nose-down, y=yaw-right, z=roll-left
        private Vector3 _omegaRad;
        private Vector3 _prevVelocity;
        private int _bombsRemaining;
        private float _batterySagFactor = 1.0f;
        private float _motorRpmNorm = IdleThrottle;
        private float _bellyBlend;
        private float _flightAge;
        private float _altSampleTimer;
        private float _propwashPhase;
        private float _vrsIntensity;
        private float _cameraShakeEnergy;
        private bool _propDamaged;
        private bool _motorsKilled;
        private float _damageRollSign = 1f;

        // Visuals & audio
        private GameObject _visualRoot;
        private readonly Transform[] _props = new Transform[4];
        private MeshRenderer[] _visualRenderers;
        private GameObject _motorAudioGo;
        private AudioSource _motorAudio;
        private AudioLowPassFilter _motorLowPass;
        private AudioClip _motorClip;
        private AudioSource _windAudio;
        private AudioClip _windClip;
        private AudioSource _chirpAudio;
        private AudioClip _armChirpClip;
        private AudioClip _disarmChirpClip;
        private AudioClip _bombClunkClip;
        private AudioClip _bulletSnapClip;
        private AudioClip _hitCrunchClip;
        private AudioClip _escStartupClip;
        private AudioClip _gogglesClickClip;
        private Material[] _ownedMaterials;

        public bool IsPropDamaged => _propDamaged;
        public bool AreMotorsKilled => _motorsKilled;

        public FpvFlightPhysics(DronePreset preset, int initialBombs, Vector3 spawnPos, float initialYawDeg, Transform ownerRoot)
        {
            Preset = preset ?? DronePreset.Kamikaze7;
            _ownerRoot = ownerRoot;
            _worldMask = (int)LayersMaskController.HighPolyWithTerrainNoGrassMask;
            _botMask = (int)LayersMaskController.PlayerMask | (int)LayersMaskController.HitColliderMask;
            _combinedMask = _worldMask | _botMask;

            Position = spawnPos;
            Rotation = Quaternion.Euler(0f, initialYawDeg, 0f);
            Velocity = Vector3.zero;
            _prevVelocity = Vector3.zero;
            _omegaRad = Vector3.zero;
            Mode = Preset.StartMode;
            IsBellyCam = false;

            SetBombsRemaining(initialBombs);
            UpdateNaturalHoverThrottle(1.0f);

            DroneRoot = new GameObject("FpvDroneEntity");
            DroneRoot.transform.SetPositionAndRotation(Position, Rotation);

            BuildDroneVisual();
            BuildMotorAudio();
            BuildWindAudio();
            BuildArmChirpAudio();
            UpdateEulerReadout();
            UpdateCameraTransform(0f);
            SampleAltitude();
        }

        public void SetBombsRemaining(int bombsRemaining)
        {
            _bombsRemaining = Mathf.Max(0, bombsRemaining);
            CurrentMassKg = Mathf.Max(0.15f, Preset.DryMassKg + Preset.WarheadMassKg + _bombsRemaining * Preset.BombUnitMassKg);
            UpdateNaturalHoverThrottle(_batterySagFactor);
        }

        public void UpdateNaturalHoverThrottle(float batterySagFactor)
        {
            _batterySagFactor = Mathf.Clamp(batterySagFactor, 0.80f, 1.0f);
            float maxThrustNow = Mathf.Max(1f, Preset.MaxThrustNewtons * _batterySagFactor);
            float requiredRatio = Mathf.Clamp((CurrentMassKg * EffectiveGravity) / maxThrustNow, 0.02f, 0.95f);

            // Invert quadratic thrust curve: ratio = lin*u_eff + (1 - lin)*u_eff^2
            const float a = 1f - ThrustLinearity;
            const float b = ThrustLinearity;
            float disc = b * b + 4f * a * requiredRatio;
            float uEff = (-b + Mathf.Sqrt(Mathf.Max(0f, disc))) / (2f * a);
            float uRaw = (uEff - IdleThrottle) / (1f - IdleThrottle);
            NaturalHoverThrottle = Mathf.Clamp(uRaw, 0.05f, 0.90f);
        }

        public void SyncAttitudeOnModeChange()
        {
            // Damp angular velocity slightly when dropping into Angle so transition feels crisp
            if (Mode == FlightMode.Angle)
            {
                _omegaRad *= 0.45f;
            }
        }

        public void Step(
            float dt,
            FpvHidInput input,
            float batterySagFactor,
            bool kamikazeArmed,
            bool holdHoverForMenu,
            out bool kamikazeImpact,
            out Vector3 impactPos,
            out Vector3 impactNormal,
            out string impactCause)
        {
            kamikazeImpact = false;
            impactPos = Position;
            impactNormal = Vector3.up;
            impactCause = null;

            if (DroneRoot == null)
                return;

            UpdateNaturalHoverThrottle(batterySagFactor);

            float clampedDt = Mathf.Clamp(dt, 0.0001f, 0.05f);
            _flightAge += clampedDt;
            _propwashPhase += clampedDt;

            int steps = Mathf.CeilToInt(clampedDt / MaxSubstepDt);
            float subDt = clampedDt / steps;

            for (int i = 0; i < steps; i++)
            {
                IntegrateSubstep(
                    subDt,
                    input,
                    kamikazeArmed && !holdHoverForMenu,
                    holdHoverForMenu,
                    out kamikazeImpact,
                    out impactPos,
                    out impactNormal,
                    out impactCause);

                if (kamikazeImpact)
                    break;
            }

            // Compute body-frame felt acceleration for contact-wire flex & vibration
            Vector3 worldAccel = (Velocity - _prevVelocity) / Mathf.Max(0.001f, clampedDt);
            _prevVelocity = Velocity;
            Vector3 localAccel = Quaternion.Inverse(Rotation) * (worldAccel - Vector3.down * EffectiveGravity);
            CurrentAccelLocal = Vector3.Lerp(CurrentAccelLocal, localAccel, 1f - Mathf.Exp(-14f * clampedDt));

            float effRpm = Mathf.Clamp01((_motorRpmNorm - IdleThrottle) / (1f - IdleThrottle));
            MotorVibrationLevel = Mathf.Lerp(0.12f, 1.0f, Mathf.Clamp01(effRpm * 0.85f + SpeedMps / 45f));

            DroneRoot.transform.SetPositionAndRotation(Position, Rotation);
            UpdateEulerReadout();
            UpdateCameraTransform(clampedDt);
            UpdateVisualsAndAudio(clampedDt, effRpm);

            _altSampleTimer -= clampedDt;
            if (_altSampleTimer <= 0f)
            {
                _altSampleTimer = 0.08f;
                SampleAltitude();
            }
        }

        private void IntegrateSubstep(
            float dt,
            FpvHidInput input,
            bool kamikazeArmed,
            bool holdHoverForMenu,
            out bool kamikazeImpact,
            out Vector3 impactPos,
            out Vector3 impactNormal,
            out string impactCause)
        {
            kamikazeImpact = false;
            impactPos = Position;
            impactNormal = Vector3.up;
            impactCause = null;

            float throttle = holdHoverForMenu ? NaturalHoverThrottle : Mathf.Clamp01(input.Throttle);
            float yawIn = holdHoverForMenu ? 0f : Mathf.Clamp(input.Yaw, -1f, 1f);
            float pitchIn = holdHoverForMenu ? 0f : Mathf.Clamp(input.Pitch, -1f, 1f);
            float rollIn = holdHoverForMenu ? 0f : Mathf.Clamp(input.Roll, -1f, 1f);

            // Optional FPV Camera Mix (Betaflight fpv_mix_degrees):
            // Couples yaw and roll sticks around the tilted camera view axis so banked turns feel effortless.
            if (!holdHoverForMenu && FpvConfig.AngleFpvCameraMix.Value && !IsBellyCam)
            {
                ApplyAngleFpvCameraMix(ref rollIn, ref yawIn, Preset.CameraTiltDeg, Mode);
            }

            float kRate = Preset.KRate;
            // Critically damped cascaded PD outer gain: zeta = 1.0 => kAngle = 0.25 * kRate
            float kAngle = 0.25f * kRate;
            Vector3 desiredOmegaRad;

            if (holdHoverForMenu)
            {
                Quaternion qHeading = ExtractHeadingQuaternion(Rotation);
                Vector3 errRad = ComputeLocalTiltErrorRad(Rotation, qHeading);
                desiredOmegaRad = new Vector3(errRad.x * kAngle, 0f, errRad.z * kAngle);
            }
            else if (Mode == FlightMode.Angle)
            {
                Quaternion qHeading = ExtractHeadingQuaternion(Rotation);
                float maxTilt = Preset.AngleMaxDeg;
                Quaternion qTarget = qHeading * Quaternion.Euler(pitchIn * maxTilt, 0f, -rollIn * maxTilt);
                Vector3 errRad = ComputeLocalTiltErrorRad(Rotation, qTarget);

                float yawDegPerSec = EvaluateRate(yawIn, Preset.YawCenterRateDeg * 0.85f, Preset.YawMaxRateDeg * 0.85f, Preset.YawExpo);
                desiredOmegaRad = new Vector3(
                    errRad.x * kAngle,
                    yawDegPerSec * Mathf.Deg2Rad,
                    errRad.z * kAngle);
            }
            else if (Mode == FlightMode.Horizon)
            {
                // Horizon mode: critically-damped self-leveling near center, smoothly transitions to pure Acro flips at full stick!
                Quaternion qHeading = ExtractHeadingQuaternion(Rotation);
                float maxTilt = Preset.AngleMaxDeg;
                Quaternion qTarget = qHeading * Quaternion.Euler(pitchIn * maxTilt, 0f, -rollIn * maxTilt);
                Vector3 errRad = ComputeLocalTiltErrorRad(Rotation, qTarget);

                float pitchRateRad = EvaluateRate(pitchIn, Preset.RpCenterRateDeg, Preset.RpMaxRateDeg, Preset.RpExpo) * Mathf.Deg2Rad;
                float rollRateRad = -EvaluateRate(rollIn, Preset.RpCenterRateDeg, Preset.RpMaxRateDeg, Preset.RpExpo) * Mathf.Deg2Rad;
                float yawRateRad = EvaluateRate(yawIn, Preset.YawCenterRateDeg, Preset.YawMaxRateDeg, Preset.YawExpo) * Mathf.Deg2Rad;

                float deflection = Mathf.Clamp01(Mathf.Max(Mathf.Abs(pitchIn), Mathf.Abs(rollIn)));
                float acroBlend = Mathf.SmoothStep(0.35f, 0.85f, deflection);

                float anglePitchOmega = errRad.x * kAngle;
                float angleRollOmega = errRad.z * kAngle;

                desiredOmegaRad = new Vector3(
                    Mathf.Lerp(anglePitchOmega, pitchRateRad, acroBlend),
                    yawRateRad,
                    Mathf.Lerp(angleRollOmega, rollRateRad, acroBlend));
            }
            else
            {
                // Authentic Betaflight Acro mode (pure rate control with Airmode authority down to IdleThrottle)
                float pitchRateRad = EvaluateRate(pitchIn, Preset.RpCenterRateDeg, Preset.RpMaxRateDeg, Preset.RpExpo) * Mathf.Deg2Rad;
                float rollRateRad = -EvaluateRate(rollIn, Preset.RpCenterRateDeg, Preset.RpMaxRateDeg, Preset.RpExpo) * Mathf.Deg2Rad;
                float yawRateRad = EvaluateRate(yawIn, Preset.YawCenterRateDeg, Preset.YawMaxRateDeg, Preset.YawExpo) * Mathf.Deg2Rad;
                desiredOmegaRad = new Vector3(pitchRateRad, yawRateRad, rollRateRad);
            }

            // Anisotropic per-axis rotational rate loop with realistic motor torque saturation (sluggish yaw, payload pitch inertia)
            float axPitch = 1f - Mathf.Exp(-kRate * Preset.PitchRateScale * dt);
            float axYaw = 1f - Mathf.Exp(-kRate * Preset.YawRateScale * dt);
            float axRoll = 1f - Mathf.Exp(-kRate * dt);
            float maxStep = Preset.MaxAngularAccelRad * dt;
            _omegaRad.x += Mathf.Clamp((desiredOmegaRad.x - _omegaRad.x) * axPitch, -maxStep, maxStep);
            _omegaRad.y += Mathf.Clamp((desiredOmegaRad.y - _omegaRad.y) * axYaw, -maxStep * 0.65f, maxStep * 0.65f);
            _omegaRad.z += Mathf.Clamp((desiredOmegaRad.z - _omegaRad.z) * axRoll, -maxStep, maxStep);

            // Body-frame local air velocity for aerodynamics, blade-flapping, and propwash
            Vector3 localVel = Quaternion.Inverse(Rotation) * Velocity;

            // Blade-flapping pitch-back / roll-back aerodynamic restoring torque (subtle, realistic)
            if (!holdHoverForMenu && Mode == FlightMode.Acro && Preset.BladeFlap > 0.001f)
            {
                // Moving forward (+localVel.z) pitches nose slightly UP (-X); moving right (+localVel.x) rolls slightly LEFT (+Z)
                float flapScale = Preset.BladeFlap * 0.015f;
                _omegaRad.x -= localVel.z * flapScale * dt;
                _omegaRad.z += localVel.x * flapScale * dt;
            }

            // VRS Propwash buffet when descending rapidly into own rotor wake
            float vrsNow = 0f;
            if (!holdHoverForMenu && FpvConfig.EnablePropwashBuffet.Value && Preset.Propwash > 0.01f)
            {
                float horizSpeed = new Vector2(Velocity.x, Velocity.z).magnitude;
                if (Velocity.y < -2.2f && horizSpeed < 5.0f)
                {
                    float descentIntensity = Mathf.Clamp01((-Velocity.y - 2.2f) / 7.5f) * Mathf.Clamp01(1f - horizSpeed / 5.0f);
                    vrsNow = descentIntensity;
                    float amp = Preset.Propwash * 0.42f * descentIntensity;
                    float t = _propwashPhase;
                    _omegaRad.x += Mathf.Sin(t * 47.0f) * amp * dt * 12f;
                    _omegaRad.z += Mathf.Cos(t * 53.3f + 1.1f) * amp * dt * 14f;
                }
            }
            _vrsIntensity = Mathf.Lerp(_vrsIntensity, vrsNow, 1f - Mathf.Exp(-10f * dt));

            // Prop damage asymmetric torque & violent death-spiral spin when shot down
            if (_motorsKilled)
            {
                _omegaRad.x += 5.5f * dt;
                _omegaRad.z += 18.0f * _damageRollSign * dt;
                _omegaRad.y += 9.5f * _damageRollSign * dt;
            }
            else if (_propDamaged && !holdHoverForMenu)
            {
                float t = _propwashPhase;
                _omegaRad.z += (_damageRollSign * 0.45f + Mathf.Sin(t * 39.0f) * 0.65f) * dt * 8f;
                _omegaRad.x += Mathf.Cos(t * 33.0f) * 0.45f * dt * 8f;
            }

            // Exact exponential-map quaternion integration
            float omegaMag = _omegaRad.magnitude;
            float angleStep = omegaMag * dt;
            if (angleStep > 1e-6f)
            {
                Vector3 axis = _omegaRad / omegaMag;
                Rotation = Quaternion.Normalize(Rotation * Quaternion.AngleAxis(angleStep * Mathf.Rad2Deg, axis));
            }

            // Thrust calculation (BLDC motor spool inertia + nonlinear prop curve + axial inflow unloading + battery sag)
            float effGravity = EffectiveGravity;
            Vector3 droneUp = Rotation * Vector3.up;
            Vector3 thrustAccel;

            if (_motorsKilled)
            {
                // Motors dead after fatal AA hit -> tumble under gravity with minimal dying prop sputter
                _motorRpmNorm = Mathf.MoveTowards(_motorRpmNorm, 0f, dt * 2.5f);
                thrustAccel = droneUp * 1.2f;
            }
            else if (holdHoverForMenu)
            {
                float upY = Mathf.Max(0.45f, droneUp.y);
                float neededVertical = effGravity - Velocity.y * 5.0f;
                float maxAccel = (Preset.MaxThrustNewtons * _batterySagFactor) / CurrentMassKg;
                float thrustMag = Mathf.Clamp(neededVertical / upY, 2f, maxAccel);
                float hoverRpm = Mathf.Sqrt(Mathf.Clamp01(thrustMag / Mathf.Max(1f, maxAccel)));
                _motorRpmNorm += (hoverRpm - _motorRpmNorm) * (1f - Mathf.Exp(-dt / Mathf.Max(0.02f, Preset.MotorSpoolTau)));
                thrustAccel = droneUp * thrustMag - new Vector3(Velocity.x, 0f, Velocity.z) * 2.5f;
            }
            else
            {
                bool kbOrCentered = !input.UsingHidThisFrame || !FpvConfig.ThrottleIsZeroAtBottom.Value;
                float maxThrustN = Preset.MaxThrustNewtons * _batterySagFactor;

                if (Mode == FlightMode.Angle && kbOrCentered)
                {
                    // Precision hover assist for KB or spring-centered gamepad in Angle mode (with preserved vertical weight)
                    float refHover = input.UsingHidThisFrame ? 0.5f : NaturalHoverThrottle;
                    float thrDelta = throttle - refHover;
                    float upY = Mathf.Max(0.35f, droneUp.y);
                    float maxAccel = maxThrustN / CurrentMassKg;
                    float thrustMag;

                    if (Mathf.Abs(thrDelta) < 0.04f)
                    {
                        float neededVertical = effGravity - Velocity.y * 2.8f;
                        thrustMag = Mathf.Clamp(neededVertical / upY, 1.0f, maxAccel);
                    }
                    else
                    {
                        float targetClimb = thrDelta > 0f
                            ? ((thrDelta - 0.04f) / Mathf.Max(0.1f, 1f - refHover - 0.04f)) * 18f
                            : ((thrDelta + 0.04f) / Mathf.Max(0.1f, refHover - 0.04f)) * 16f;
                        float verticalAccel = effGravity + (targetClimb - Velocity.y) * 2.4f;
                        thrustMag = Mathf.Clamp(verticalAccel / upY, 0.5f, maxAccel);
                    }

                    float estRpm = Mathf.Sqrt(Mathf.Clamp01(thrustMag / Mathf.Max(1f, maxAccel)));
                    float tauA = estRpm >= _motorRpmNorm ? Mathf.Max(0.015f, Preset.MotorSpoolTau) : Mathf.Max(0.020f, Preset.MotorSpoolTau * 1.25f);
                    _motorRpmNorm += (estRpm - _motorRpmNorm) * (1f - Mathf.Exp(-dt / tauA));
                    thrustAccel = droneUp * thrustMag;
                }
                else
                {
                    // Authentic Velocidrone/Liftoff BLDC motor spool + nonlinear prop thrust + axial inflow unloading!
                    float targetRpm = Mathf.Lerp(IdleThrottle, 1f, throttle);
                    float tau = targetRpm >= _motorRpmNorm
                        ? Mathf.Max(0.015f, Preset.MotorSpoolTau)
                        : Mathf.Max(0.020f, Preset.MotorSpoolTau * 1.25f);
                    _motorRpmNorm += (targetRpm - _motorRpmNorm) * (1f - Mathf.Exp(-dt / tau));

                    float thrustRatio = ThrustLinearity * _motorRpmNorm + (1f - ThrustLinearity) * _motorRpmNorm * _motorRpmNorm;

                    // Axial inflow unloading caps full-throttle top speed naturally while giving +18% prop bite on dive pull-outs!
                    float pitchSpeed = Mathf.Max(12f, Preset.PropPitchSpeedMps) * Mathf.Max(0.25f, _motorRpmNorm);
                    float inflowFactor = Mathf.Clamp(1f - 0.62f * (localVel.y / pitchSpeed), 0.25f, 1.18f);
                    float thrustAccelMag = (maxThrustN * thrustRatio * inflowFactor) / CurrentMassKg;

                    // Tightened KB Horizon neutral-throttle hover hold (only kicks in when nearly level & slow so dives keep full weight!)
                    if (!input.UsingHidThisFrame && Mode == FlightMode.Horizon && Mathf.Abs(throttle - NaturalHoverThrottle) < 0.01f && droneUp.y > 0.93f && Mathf.Abs(Velocity.y) < 3.0f)
                    {
                        float holdComp = Mathf.Clamp((effGravity / Mathf.Max(0.5f, droneUp.y)) - Velocity.y * 1.2f, 0.5f, maxThrustN / CurrentMassKg);
                        thrustAccelMag = Mathf.Lerp(thrustAccelMag, holdComp, 0.35f);
                    }

                    thrustAccel = droneUp * thrustAccelMag;
                }

                if (_propDamaged)
                {
                    // Damaged prop costs ~12% peak thrust
                    thrustAccel *= 0.88f;
                }
            }

            // True Newtonian mass-scaled aerodynamic drag (a = F_d / m -> heavy warhead sleds & 5" quads carry authentic momentum!)
            Vector3 bodyDragLocal = new Vector3(
                -(Preset.RotorDragXY * localVel.x + Preset.QuadDragXY * Mathf.Abs(localVel.x) * localVel.x),
                -(Preset.RotorDragZ * localVel.y + Preset.QuadDragZ * Mathf.Abs(localVel.y) * localVel.y),
                -(Preset.RotorDragXY * localVel.z + Preset.QuadDragXY * Mathf.Abs(localVel.z) * localVel.z));
            Vector3 dragAccelWorld = Rotation * (bodyDragLocal / Mathf.Max(0.15f, CurrentMassKg));

            Vector3 totalAccel = thrustAccel + Vector3.down * effGravity + dragAccelWorld;
            Velocity += totalAccel * dt;

            // Cap extreme terminal velocity (~223 km/h max)
            if (Velocity.sqrMagnitude > 62f * 62f)
            {
                Velocity = Velocity.normalized * 62f;
            }

            // =========================================================================
            // SPLIT SWEPT COLLISION — 100% RELIABLE SCAV/PMC TRIGGER HITBOX DETONATION
            // =========================================================================
            float radius = Preset.RadiusMeters;
            bool fuseReady = kamikazeArmed && _flightAge >= KamikazeArmingDelaySeconds;
            float impactSpeed = Velocity.magnitude;

            // 1A. Front Contact-Wire OverlapSphere check (instant trigger on Scav/PMC body touch!)
            if (fuseReady)
            {
                Vector3 wireCenter = Position + (Rotation * Vector3.forward) * (radius + 0.14f);
                int wireHits = Physics.OverlapSphereNonAlloc(wireCenter, 0.18f, _overlapBuffer, _botMask, QueryTriggerInteraction.Collide);
                if (TryFindNonOwnerCollider(wireHits, out Collider wireTarget))
                {
                    kamikazeImpact = true;
                    impactPos = wireCenter;
                    impactNormal = -(Rotation * Vector3.forward);
                    impactCause = $"CONTACT-WIRE BOT '{wireTarget.transform.root.name}' at {impactSpeed:F1} m/s";
                    return;
                }

                // 1B. Optional Proximity Airburst Fuse around Scavs/PMCs
                float proxRadius = FpvConfig.ProximityDetonateRadius.Value;
                if (proxRadius > 0.05f)
                {
                    int proxHits = Physics.OverlapSphereNonAlloc(Position, radius + proxRadius, _overlapBuffer, _botMask, QueryTriggerInteraction.Collide);
                    if (TryFindNonOwnerCollider(proxHits, out Collider proxTarget))
                    {
                        kamikazeImpact = true;
                        impactPos = Position;
                        impactNormal = Vector3.up;
                        impactCause = $"PROXIMITY ({proxRadius:F2}m) BOT '{proxTarget.transform.root.name}' at {impactSpeed:F1} m/s";
                        return;
                    }
                }
            }

            Vector3 displacement = Velocity * dt;
            float moveDist = displacement.magnitude;
            if (moveDist > 0.0001f)
            {
                Vector3 dir = displacement / moveDist;

                // 1C. Swept Bot / Scav Trigger Hitbox SphereCast (QueryTriggerInteraction.Collide!)
                if (fuseReady)
                {
                    int botHitCount = Physics.SphereCastNonAlloc(Position, radius + 0.08f, dir, _botHitBuffer, moveDist + 0.08f, _botMask, QueryTriggerInteraction.Collide);
                    if (TryFindClosestNonOwnerHit(botHitCount, out RaycastHit botHit))
                    {
                        if (impactSpeed >= KamikazeBotMinSpeed || botHit.distance <= radius + 0.12f)
                        {
                            Position = botHit.point + botHit.normal * 0.10f;
                            kamikazeImpact = true;
                            impactPos = Position;
                            impactNormal = botHit.normal.sqrMagnitude > 0.001f ? botHit.normal : -dir;
                            impactCause = $"BOT '{botHit.collider.transform.root.name}' at {impactSpeed:F1} m/s";
                            return;
                        }
                    }
                }

                // 2. World / Terrain / Wall Swept SphereCast (QueryTriggerInteraction.Ignore!)
                if (Physics.SphereCast(Position, radius, dir, out RaycastHit worldHit, moveDist + 0.02f, _worldMask, QueryTriggerInteraction.Ignore))
                {
                    float worldImpactThresh = FpvConfig.KamikazeWorldImpactSpeed.Value;
                    if (fuseReady && impactSpeed >= worldImpactThresh)
                    {
                        Position = worldHit.point + worldHit.normal * 0.12f;
                        kamikazeImpact = true;
                        impactPos = Position;
                        impactNormal = worldHit.normal;
                        impactCause = $"WORLD '{worldHit.collider.name}' at {impactSpeed:F1} m/s";
                        return;
                    }

                    // Soft landing / ground resting: sit solidly without sliding when idle on the ground
                    Position = worldHit.point + worldHit.normal * (radius + 0.02f);
                    bool flatGround = worldHit.normal.y > 0.7f;
                    if (flatGround && throttle <= NaturalHoverThrottle * 0.85f && impactSpeed < 2.2f)
                    {
                        Velocity = Vector3.zero;
                        _omegaRad *= 0.25f;
                    }
                    else
                    {
                        Velocity = Vector3.ProjectOnPlane(Velocity, worldHit.normal) * 0.45f;
                        _omegaRad *= 0.5f;
                    }
                }
                else
                {
                    Position += displacement;
                }
            }
        }

        private bool TryFindNonOwnerCollider(int count, out Collider found)
        {
            for (int i = 0; i < count; i++)
            {
                Collider col = _overlapBuffer[i];
                if (col == null) continue;
                if (_ownerRoot != null && col.transform.root == _ownerRoot) continue;
                found = col;
                return true;
            }
            found = null;
            return false;
        }

        private bool TryFindClosestNonOwnerHit(int count, out RaycastHit bestHit)
        {
            bestHit = default;
            float bestDist = float.MaxValue;
            bool found = false;

            for (int i = 0; i < count; i++)
            {
                Collider col = _botHitBuffer[i].collider;
                if (col == null) continue;
                if (_ownerRoot != null && col.transform.root == _ownerRoot) continue;
                if (_botHitBuffer[i].distance < bestDist)
                {
                    bestDist = _botHitBuffer[i].distance;
                    bestHit = _botHitBuffer[i];
                    found = true;
                }
            }
            return found;
        }

        /// <summary>
        /// Betaflight 4.4+ Actual Rates: centerSensitivity * s + (maxRate - centerSensitivity) * s * (|s|^5 * expo + |s| * (1 - expo)).
        /// </summary>
        public static float ApplyActualRates(float stick, float centerDeg, float maxDeg, float expo)
        {
            float s = Mathf.Clamp(stick, -1f, 1f);
            float abs = Mathf.Abs(s);
            float abs2 = abs * abs;
            float abs5 = abs2 * abs2 * abs;
            float expof = abs * (abs5 * expo + abs * (1f - expo));
            float diff = Mathf.Max(0f, maxDeg - centerDeg);
            return centerDeg * s + diff * expof * Mathf.Sign(s);
        }

        /// <summary>
        /// Classic Betaflight Super-Rate curve mapped from preset center/max/expo parameters.
        /// </summary>
        public static float ApplyBetaflightRates(float stick, float centerDeg, float maxDeg, float expo)
        {
            float s = Mathf.Clamp(stick, -1f, 1f);
            float abs = Mathf.Abs(s);
            float stickExp = s * (abs * abs * abs * expo + (1f - expo));
            float superRate = Mathf.Clamp(1f - (centerDeg / Mathf.Max(centerDeg + 1f, maxDeg)), 0.05f, 0.85f);
            float superFactor = 1f / Mathf.Max(0.15f, 1f - abs * superRate);
            return Mathf.Clamp(stickExp * centerDeg * superFactor, -maxDeg, maxDeg);
        }

        private static float EvaluateRate(float stick, float centerDeg, float maxDeg, float expo)
        {
            return FpvConfig.UseBetaflightRates.Value
                ? ApplyBetaflightRates(stick, centerDeg, maxDeg, expo)
                : ApplyActualRates(stick, centerDeg, maxDeg, expo);
        }

        /// <summary>
        /// Couples roll/yaw sticks with camera uptilt (Betaflight fpv_mix) so yaw turns stay horizon-aligned.
        /// </summary>
        private static void ApplyAngleFpvCameraMix(ref float rollIn, ref float yawIn, float camTiltDeg, FlightMode mode)
        {
            // Never muddy pure Acro sticks — Betaflight fpv_mix is strictly for self-leveling Angle/Horizon modes
            if (mode == FlightMode.Acro)
                return;

            float rad = Mathf.Clamp(camTiltDeg, 0f, 55f) * Mathf.Deg2Rad;
            float coord = Mathf.Sin(rad) * 0.25f;
            rollIn = Mathf.Clamp(rollIn + yawIn * coord, -1f, 1f);
        }

        /// <summary>
        /// Extracts gimbal-lock-free world heading quaternion (pure Y rotation) from current orientation.
        /// </summary>
        private static Quaternion ExtractHeadingQuaternion(Quaternion q)
        {
            Vector3 fwd = q * Vector3.forward;
            Vector3 flatFwd = new Vector3(fwd.x, 0f, fwd.z);
            if (flatFwd.sqrMagnitude < 0.002f)
            {
                Vector3 up = q * Vector3.up;
                flatFwd = new Vector3(up.x, 0f, up.z);
                if (flatFwd.sqrMagnitude < 0.002f)
                    flatFwd = Vector3.forward;
            }
            return Quaternion.LookRotation(flatFwd.normalized, Vector3.up);
        }

        /// <summary>
        /// Computes exact local-frame axis-angle rotation error vector (radians) from current to target.
        /// </summary>
        private static Vector3 ComputeLocalTiltErrorRad(Quaternion current, Quaternion target)
        {
            Quaternion qErr = Quaternion.Inverse(current) * target;
            if (qErr.w < 0f)
            {
                qErr = new Quaternion(-qErr.x, -qErr.y, -qErr.z, -qErr.w);
            }
            qErr.ToAngleAxis(out float angleDeg, out Vector3 axis);
            if (angleDeg < 0.001f || float.IsNaN(axis.x))
                return Vector3.zero;
            if (angleDeg > 180f)
                angleDeg = 360f - angleDeg;
            return axis.normalized * (angleDeg * Mathf.Deg2Rad);
        }

        private void UpdateEulerReadout()
        {
            Vector3 fwd = Rotation * Vector3.forward;
            Vector3 flatFwd = new Vector3(fwd.x, 0f, fwd.z);
            YawDeg = flatFwd.sqrMagnitude > 0.0001f
                ? (Mathf.Atan2(flatFwd.x, flatFwd.z) * Mathf.Rad2Deg + 360f) % 360f
                : 0f;

            PitchDeg = Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) * Mathf.Rad2Deg;

            Vector3 right = Rotation * Vector3.right;
            Vector3 up = Rotation * Vector3.up;
            RollDeg = Mathf.Atan2(-right.y, up.y) * Mathf.Rad2Deg;
        }

        private void UpdateCameraTransform(float dt)
        {
            float targetBelly = IsBellyCam ? 1f : 0f;
            _bellyBlend = dt > 0f
                ? Mathf.MoveTowards(_bellyBlend, targetBelly, dt * 6.5f)
                : targetBelly;

            float tiltDeg = Preset.CameraTiltDeg;
            float noseOffset = Mathf.Max(0.10f, Preset.RadiusMeters * 0.78f);
            Vector3 fpvPos = Position + Rotation * new Vector3(0f, 0.03f, noseOffset);
            Quaternion fpvRot = Rotation * Quaternion.Euler(-tiltDeg, 0f, 0f);

            Vector3 bellyPos = Position + Vector3.down * Mathf.Max(0.12f, Preset.RadiusMeters * 0.72f);
            Quaternion bellyRot = Quaternion.Euler(90f, YawDeg, 0f);

            CameraWorldPos = Vector3.Lerp(fpvPos, bellyPos, _bellyBlend);
            Quaternion baseCamRot = Quaternion.Slerp(fpvRot, bellyRot, _bellyBlend);

            if (dt > 0f)
            {
                _cameraShakeEnergy = Mathf.Max(0f, _cameraShakeEnergy - dt * 2.8f);
            }

            if (FpvConfig.EnableCameraMicroShake.Value && _bellyBlend < 0.8f)
            {
                float speedShake = Mathf.Clamp01((SpeedMps - 14f) / 30f) * 0.32f;
                float propShake = _vrsIntensity * 0.85f + (_propDamaged ? 0.55f : 0f) + _cameraShakeEnergy * 2.4f;
                float ampDeg = speedShake + propShake;
                if (ampDeg > 0.01f)
                {
                    float t = Time.unscaledTime;
                    float rx = (Mathf.Sin(t * 67.3f) * 0.6f + Mathf.Cos(t * 113.1f) * 0.4f) * ampDeg;
                    float ry = (Mathf.Cos(t * 79.7f) * 0.6f + Mathf.Sin(t * 97.9f) * 0.4f) * ampDeg;
                    float rz = Mathf.Sin(t * 53.9f) * ampDeg * 0.7f;
                    baseCamRot = baseCamRot * Quaternion.Euler(rx, ry, rz);
                }
            }

            CameraWorldRot = baseCamRot;
        }

        private void SampleAltitude()
        {
            if (Physics.Raycast(Position, Vector3.down, out RaycastHit hit, 500f, _worldMask, QueryTriggerInteraction.Ignore))
            {
                AltitudeAboveGround = hit.distance;
            }
            else
            {
                AltitudeAboveGround = Mathf.Max(0f, Position.y);
            }
        }

        /// <summary>
        /// Simulates parabolic trajectory of a bomb dropped right now for the Belly-Cam impact pip.
        /// </summary>
        public bool PredictBombImpact(out Vector3 impactWorldPos, out float fallTimeSeconds)
        {
            Vector3 p = Position + Vector3.down * 0.25f;
            Vector3 v = Velocity + Vector3.down * 1.2f;
            const float stepDt = 0.16f;
            const int maxSteps = 30; // up to 4.8 seconds

            for (int i = 0; i < maxSteps; i++)
            {
                Vector3 nextV = v + Vector3.down * (Gravity * stepDt);
                nextV *= Mathf.Clamp01(1f - 0.12f * stepDt);
                Vector3 delta = (v + nextV) * (0.5f * stepDt);
                float dist = delta.magnitude;

                if (dist > 0.001f && Physics.Raycast(p, delta / dist, out RaycastHit hit, dist, _combinedMask, QueryTriggerInteraction.Ignore))
                {
                    bool hitOwner = _ownerRoot != null && hit.collider.transform.root == _ownerRoot;
                    if (!hitOwner)
                    {
                        float frac = hit.distance / dist;
                        impactWorldPos = hit.point;
                        fallTimeSeconds = (i + frac) * stepDt;
                        return true;
                    }
                }

                p += delta;
                v = nextV;
            }

            impactWorldPos = p;
            fallTimeSeconds = maxSteps * stepDt;
            return false;
        }

        private void BuildDroneVisual()
        {
            _visualRoot = new GameObject("Visual");
            _visualRoot.transform.SetParent(DroneRoot.transform, false);

            float s = Mathf.Clamp(Preset.RadiusMeters / 0.18f, 0.55f, 1.85f);
            _visualRoot.transform.localPosition = new Vector3(0f, 0f, -0.05f * s);

            Shader shader = Shader.Find("Standard") ?? Shader.Find("Diffuse") ?? Shader.Find("Unlit/Color");
            var carbonMat = new Material(shader) { color = new Color(0.11f, 0.12f, 0.13f, 1f) };
            var motorMat = new Material(shader) { color = new Color(0.28f, 0.28f, 0.30f, 1f) };
            var propMat = new Material(shader) { color = new Color(0.18f, 0.18f, 0.20f, 0.7f) };
            var warheadMat = new Material(shader) { color = new Color(0.22f, 0.27f, 0.16f, 1f) };
            var ledMat = new Material(shader) { color = new Color(0.95f, 0.12f, 0.12f, 1f) };
            var copperMat = new Material(shader) { color = new Color(0.72f, 0.42f, 0.21f, 1f) };
            _ownedMaterials = new[] { carbonMat, motorMat, propMat, warheadMat, ledMat, copperMat };

            CreatePart("Body", PrimitiveType.Cube, Vector3.zero, Vector3.zero, new Vector3(0.08f, 0.03f, 0.16f) * s, carbonMat);
            CreatePart("ArmA", PrimitiveType.Cube, Vector3.zero, new Vector3(0f, 45f, 0f), new Vector3(0.025f, 0.012f, 0.38f) * s, carbonMat);
            CreatePart("ArmB", PrimitiveType.Cube, Vector3.zero, new Vector3(0f, -45f, 0f), new Vector3(0.025f, 0.012f, 0.38f) * s, carbonMat);

            Vector3[] motorOffsets =
            {
                new Vector3(-0.135f, 0.018f,  0.135f) * s,
                new Vector3( 0.135f, 0.018f,  0.135f) * s,
                new Vector3(-0.135f, 0.018f, -0.135f) * s,
                new Vector3( 0.135f, 0.018f, -0.135f) * s
            };

            for (int i = 0; i < 4; i++)
            {
                CreatePart($"Motor{i}", PrimitiveType.Cylinder, motorOffsets[i], Vector3.zero, new Vector3(0.032f, 0.018f, 0.032f) * s, motorMat);
                GameObject prop = CreatePart($"Prop{i}", PrimitiveType.Cube, motorOffsets[i] + new Vector3(0f, 0.022f * s, 0f), Vector3.zero, new Vector3(0.13f, 0.004f, 0.016f) * s, propMat);
                _props[i] = prop.transform;
            }

            CreatePart("RearLed", PrimitiveType.Sphere, new Vector3(0f, 0.01f, -0.09f) * s, Vector3.zero, new Vector3(0.022f, 0.022f, 0.022f) * s, ledMat);

            // Payload visual tailored to preset
            if (Preset.Id == DronePresetId.Kamikaze7_PG7V)
            {
                CreatePart("WarheadPG7V", PrimitiveType.Capsule, new Vector3(0f, -0.06f * s, 0.02f * s), new Vector3(90f, 0f, 0f), new Vector3(0.075f, 0.15f, 0.075f) * s, warheadMat);
                CreatePart("ContactWireL", PrimitiveType.Cube, new Vector3(-0.04f * s, -0.02f * s, 0.16f * s), new Vector3(0f, 18f, 0f), new Vector3(0.005f, 0.005f, 0.11f * s), copperMat);
                CreatePart("ContactWireR", PrimitiveType.Cube, new Vector3( 0.04f * s, -0.02f * s, 0.16f * s), new Vector3(0f, -18f, 0f), new Vector3(0.005f, 0.005f, 0.11f * s), copperMat);
            }
            else if (Preset.Id == DronePresetId.BabaYaga10_Bomber)
            {
                CreatePart("BombRack", PrimitiveType.Cylinder, new Vector3(0f, -0.06f * s, 0f), Vector3.zero, new Vector3(0.14f, 0.025f, 0.14f) * s, warheadMat);
            }
            else
            {
                CreatePart("Warhead", PrimitiveType.Capsule, new Vector3(0f, -0.055f * s, 0f), new Vector3(90f, 0f, 0f), new Vector3(0.055f, 0.09f, 0.055f) * s, warheadMat);
            }

            _visualRenderers = _visualRoot.GetComponentsInChildren<MeshRenderer>(true);
        }

        private GameObject CreatePart(string name, PrimitiveType type, Vector3 localPos, Vector3 localEuler, Vector3 localScale, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            var col = go.GetComponent<Collider>();
            if (col != null)
            {
                // Disable and DestroyImmediate so PhysX drops the primitive collider on frame 0
                col.enabled = false;
                UnityEngine.Object.DestroyImmediate(col);
            }
            go.transform.SetParent(_visualRoot.transform, false);
            go.transform.localPosition = localPos;
            go.transform.localEulerAngles = localEuler;
            go.transform.localScale = localScale;
            var r = go.GetComponent<Renderer>();
            if (r != null)
            {
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }
            return go;
        }

        private void BuildMotorAudio()
        {
            try
            {
                const int sampleRate = 44100;
                const int samples = sampleRate;
                float[] data = new float[samples];

                // Deeper, warm BLDC fundamentals with softened upper harmonics (eliminates piercing >2kHz fan whine)
                float[] freqs = { 148f, 153f, 159f, 164f };
                uint rng = 0x51A7F00D;
                float lpNoise1 = 0f;
                float lpNoise2 = 0f;

                for (int i = 0; i < samples; i++)
                {
                    float t = (float)i / sampleRate;
                    float sum = 0f;
                    for (int m = 0; m < freqs.Length; m++)
                    {
                        float w = 2f * Mathf.PI * freqs[m] * t;
                        sum += 0.58f * Mathf.Sin(w)
                             + 0.24f * Mathf.Sin(2f * w + m * 0.7f)
                             + 0.07f * Mathf.Sin(3f * w + m * 1.3f);
                    }

                    rng = rng * 1664525u + 1013904223u;
                    float noise = ((rng >> 9) / (float)(1 << 23)) * 2f - 1f;
                    lpNoise1 += (noise - lpNoise1) * 0.06f;
                    lpNoise2 += (lpNoise1 - lpNoise2) * 0.06f;
                    data[i] = Mathf.Clamp((sum * 0.14f) + (lpNoise2 * 0.020f), -0.8f, 0.8f);
                }

                _motorClip = AudioClip.Create("FpvMotorBuzz", samples, 1, sampleRate, false);
                if (_motorClip == null)
                    return;

                _motorClip.SetData(data, 0);

                // Dedicated child GameObject so AudioLowPassFilter smooths ONLY the motor hum (never ESC beeps/bullet snaps!)
                _motorAudioGo = new GameObject("MotorAudio");
                _motorAudioGo.transform.SetParent(DroneRoot.transform, false);
                _motorAudio = _motorAudioGo.AddComponent<AudioSource>();
                _motorLowPass = _motorAudioGo.AddComponent<AudioLowPassFilter>();
                _motorLowPass.cutoffFrequency = 950f;
                _motorLowPass.lowpassResonanceQ = 1.0f;

                _motorAudio.clip = _motorClip;
                _motorAudio.loop = true;
                _motorAudio.playOnAwake = false;
                _motorAudio.spatialBlend = FpvConfig.OperatorEarsOnDrone.Value ? 0.2f : 0.85f;
                _motorAudio.minDistance = 2f;
                _motorAudio.maxDistance = 85f;
                _motorAudio.rolloffMode = AudioRolloffMode.Logarithmic;
                _motorAudio.volume = 0.05f * Mathf.Clamp01(FpvConfig.MotorAudioVolume.Value);
                _motorAudio.pitch = 0.78f * Preset.MotorPitchMult;
                _motorAudio.Play();
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"Motor audio synth warning: {ex.Message}");
                if (_motorClip != null)
                {
                    UnityEngine.Object.Destroy(_motorClip);
                    _motorClip = null;
                }
                _motorAudio = null;
                _motorLowPass = null;
            }
        }

        private void UpdateVisualsAndAudio(float dt, float rpmDrive)
        {
            bool showMesh = _bellyBlend < 0.25f;
            if (_visualRenderers != null)
            {
                for (int i = 0; i < _visualRenderers.Length; i++)
                {
                    if (_visualRenderers[i] != null && _visualRenderers[i].enabled != showMesh)
                        _visualRenderers[i].enabled = showMesh;
                }
            }

            float spinSpeed = (1400f + rpmDrive * 3200f) * dt;
            for (int i = 0; i < 4; i++)
            {
                if (_props[i] != null)
                {
                    float dir = (i == 0 || i == 3) ? 1f : -1f;
                    _props[i].Rotate(0f, spinSpeed * dir, 0f, Space.Self);
                }
            }

            float volScale = Mathf.Clamp01(FpvConfig.MotorAudioVolume.Value);

            if (_motorAudio != null)
            {
                float speedFactor = Mathf.Clamp01(SpeedMps / 40f);
                float basePitch = _motorsKilled
                    ? 0.35f
                    : Mathf.Lerp(0.68f, 1.80f, Mathf.Clamp01(rpmDrive * 0.85f + speedFactor * 0.18f));
                if (!_motorsKilled && _propDamaged)
                {
                    // Audible damaged-blade buzz flutter
                    basePitch *= 1f + Mathf.Sin(Time.unscaledTime * 34f) * 0.09f;
                }
                float targetPitch = Mathf.Clamp(basePitch * Preset.MotorPitchMult, 0.35f, 2.45f);
                float baseMotorVol = _motorsKilled
                    ? 0.025f
                    : Mathf.Lerp(0.055f, 0.165f, Mathf.Clamp01(rpmDrive * 0.75f + speedFactor * 0.25f));
                float targetVol = baseMotorVol * volScale;

                _motorAudio.pitch = Mathf.Lerp(_motorAudio.pitch, targetPitch, 1f - Mathf.Exp(-12f * dt));
                _motorAudio.volume = Mathf.Lerp(_motorAudio.volume, targetVol, 1f - Mathf.Exp(-8f * dt));
                _motorAudio.spatialBlend = FpvConfig.OperatorEarsOnDrone.Value ? 0.2f : 0.85f;

                if (_motorLowPass != null)
                {
                    float targetCutoff = _motorsKilled
                        ? 500f
                        : Mathf.Lerp(650f, 1850f, Mathf.Clamp01(rpmDrive * 0.75f + speedFactor * 0.25f));
                    _motorLowPass.cutoffFrequency = Mathf.Lerp(_motorLowPass.cutoffFrequency, targetCutoff, 1f - Mathf.Exp(-10f * dt));
                }
            }

            if (_windAudio != null)
            {
                if (FpvConfig.EnableWindAndImmersionAudio.Value)
                {
                    float speedNorm = Mathf.Clamp01((SpeedMps - 10f) / 34f);
                    float windTargetVol = Mathf.Clamp01(speedNorm * speedNorm * 0.11f + _vrsIntensity * 0.10f) * volScale;
                    float windTargetPitch = Mathf.Lerp(0.60f, 1.35f, speedNorm) - _vrsIntensity * 0.20f;
                    _windAudio.volume = Mathf.Lerp(_windAudio.volume, windTargetVol, 1f - Mathf.Exp(-7f * dt));
                    _windAudio.pitch = Mathf.Lerp(_windAudio.pitch, Mathf.Clamp(windTargetPitch, 0.4f, 1.85f), 1f - Mathf.Exp(-7f * dt));
                }
                else
                {
                    _windAudio.volume = 0f;
                }
            }
        }

        private void BuildWindAudio()
        {
            try
            {
                const int sampleRate = 22050;
                const int samples = sampleRate * 2;
                float[] data = new float[samples];
                uint rng = 0x9E3779B9;
                float lp1 = 0f;
                float lp2 = 0f;

                // Soft deep slipstream air-rush (heavy low-pass to prevent harsh fan roar)
                for (int i = 0; i < samples; i++)
                {
                    rng = rng * 1664525u + 1013904223u;
                    float w = ((rng >> 9) / (float)(1 << 23)) * 2f - 1f;
                    lp1 += (w - lp1) * 0.09f;
                    lp2 += (lp1 - lp2) * 0.05f;
                    data[i] = Mathf.Clamp((lp1 * 0.30f + lp2 * 0.65f), -0.8f, 0.8f);
                }

                _windClip = AudioClip.Create("FpvWindRush", samples, 1, sampleRate, false);
                if (_windClip == null)
                    return;

                _windClip.SetData(data, 0);
                _windAudio = DroneRoot.AddComponent<AudioSource>();
                _windAudio.clip = _windClip;
                _windAudio.loop = true;
                _windAudio.playOnAwake = false;
                _windAudio.spatialBlend = 0.05f;
                _windAudio.volume = 0f;
                _windAudio.pitch = 0.8f;
                _windAudio.Play();
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"Wind audio synth warning: {ex.Message}");
            }
        }

        private void BuildArmChirpAudio()
        {
            try
            {
                // Synthesize crisp BLHeli / Betaflight two-tone arming & disarming chirps + tactical immersion SFX
                _armChirpClip = SynthesizeDualToneChirp("FpvArmChirp", 1180f, 1760f);
                _disarmChirpClip = SynthesizeDualToneChirp("FpvDisarmChirp", 1560f, 960f);
                _bombClunkClip = SynthesizeBombDropClunk("FpvBombClunk");
                _bulletSnapClip = SynthesizeBulletSnap("FpvBulletSnap");
                _hitCrunchClip = SynthesizeHitCrunch("FpvHitCrunch");
                _escStartupClip = SynthesizeEscStartupMelody("FpvEscStartup");
                _gogglesClickClip = SynthesizeGogglesClick("FpvGogglesClick");

                _chirpAudio = DroneRoot.AddComponent<AudioSource>();
                _chirpAudio.loop = false;
                _chirpAudio.playOnAwake = false;
                _chirpAudio.spatialBlend = 0.08f;
                _chirpAudio.volume = 0.38f;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"Arm chirp audio synth warning: {ex.Message}");
            }
        }

        private static AudioClip SynthesizeEscStartupMelody(string clipName)
        {
            // Authentic BLHeli_S 5-tone startup melody: 3 quick rising ESC beeps + low-high throttle-lock confirm!
            const int sampleRate = 44100;
            float[] freqs = { 1046f, 1318f, 1568f, 1175f, 1976f };
            float[] starts = { 0.00f, 0.075f, 0.150f, 0.275f, 0.385f };
            float[] durs = { 0.055f, 0.055f, 0.060f, 0.085f, 0.125f };
            int totalSamples = (int)(sampleRate * 0.54f);
            float[] data = new float[totalSamples];

            for (int n = 0; n < freqs.Length; n++)
            {
                int sIdx = (int)(starts[n] * sampleRate);
                int len = (int)(durs[n] * sampleRate);
                for (int i = 0; i < len && (sIdx + i) < totalSamples; i++)
                {
                    float t = (float)i / sampleRate;
                    float u = (float)i / len;
                    float env = Mathf.Clamp01(u / 0.10f) * Mathf.Clamp01((1f - u) / 0.18f);
                    float w = 2f * Mathf.PI * freqs[n] * t;
                    float sample = (0.78f * Mathf.Sin(w) + 0.22f * Mathf.Sin(3f * w)) * env * 0.55f;
                    data[sIdx + i] = Mathf.Clamp(data[sIdx + i] + sample, -0.95f, 0.95f);
                }
            }

            AudioClip clip = AudioClip.Create(clipName, totalSamples, 1, sampleRate, false);
            clip?.SetData(data, 0);
            return clip;
        }

        private static AudioClip SynthesizeGogglesClick(string clipName)
        {
            // Crisp padded strap thump + plastic visor detent click
            const int sampleRate = 44100;
            const int totalSamples = (int)(sampleRate * 0.14f);
            float[] data = new float[totalSamples];
            uint rng = 0x55AA33CC;
            float lp = 0f;
            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                rng = rng * 1664525u + 1013904223u;
                float w = ((rng >> 9) / (float)(1 << 23)) * 2f - 1f;
                lp += (w - lp) * 0.18f;
                float cloth = lp * Mathf.Exp(-t * 32f) * 0.48f;
                float clickT = Mathf.Max(0f, t - 0.045f);
                float click = t >= 0.045f
                    ? (Mathf.Sin(2f * Mathf.PI * 640f * clickT) * 0.45f + Mathf.Sin(2f * Mathf.PI * 190f * clickT) * 0.55f) * Mathf.Exp(-clickT * 90f)
                    : 0f;
                data[i] = Mathf.Clamp((cloth + click) * 0.9f, -0.95f, 0.95f);
            }
            AudioClip clip = AudioClip.Create(clipName, totalSamples, 1, sampleRate, false);
            clip?.SetData(data, 0);
            return clip;
        }

        /// <summary>
        /// Drives the physical 1st-person ground placement & prop spool-up animation before active flight starts.
        /// </summary>
        public void SetDeployPlacement(Vector3 pos, Quaternion rot, float spoolNorm, float dt)
        {
            Position = pos;
            Rotation = rot;
            Velocity = Vector3.zero;
            _prevVelocity = Vector3.zero;
            _omegaRad = Vector3.zero;
            if (DroneRoot != null)
            {
                DroneRoot.transform.SetPositionAndRotation(pos, rot);
            }
            UpdateEulerReadout();
            UpdateCameraTransform(0f);

            // Keep 3D quadcopter visible in front of PMC eyes while placing it on the ground
            if (_visualRenderers != null)
            {
                for (int i = 0; i < _visualRenderers.Length; i++)
                {
                    if (_visualRenderers[i] != null && !_visualRenderers[i].enabled)
                        _visualRenderers[i].enabled = true;
                }
            }

            float spinSpeed = Mathf.Lerp(0f, 1650f, Mathf.Clamp01(spoolNorm)) * dt;
            for (int i = 0; i < 4; i++)
            {
                if (_props[i] != null)
                {
                    float dir = (i == 0 || i == 3) ? 1f : -1f;
                    _props[i].Rotate(0f, spinSpeed * dir, 0f, Space.Self);
                }
            }

            _motorRpmNorm = Mathf.Lerp(IdleThrottle, NaturalHoverThrottle * 0.65f, Mathf.Clamp01(spoolNorm));
            if (_motorAudio != null)
            {
                _motorAudio.spatialBlend = 0.75f;
                _motorAudio.pitch = Mathf.Lerp(0.35f, 0.72f * Preset.MotorPitchMult, Mathf.Clamp01(spoolNorm));
                _motorAudio.volume = Mathf.Lerp(0.0f, 0.075f, Mathf.Clamp01(spoolNorm)) * Mathf.Clamp01(FpvConfig.MotorAudioVolume.Value);
            }
            if (_windAudio != null)
            {
                _windAudio.volume = 0f;
            }
        }

        public void PlayEscStartupMelody()
        {
            if (_chirpAudio != null && _escStartupClip != null)
            {
                _chirpAudio.PlayOneShot(_escStartupClip, 0.95f);
            }
        }

        public void PlayGogglesClick()
        {
            if (_chirpAudio != null && _gogglesClickClip != null)
            {
                _chirpAudio.PlayOneShot(_gogglesClickClip, 1.0f);
            }
        }

        private static AudioClip SynthesizeBombDropClunk(string clipName)
        {
            const int sampleRate = 44100;
            const int totalSamples = (int)(sampleRate * 0.11f);
            float[] data = new float[totalSamples];
            uint rng = 0x13579BDF;
            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                float click = Mathf.Exp(-t * 95f) * Mathf.Sin(2f * Mathf.PI * 820f * t);
                float thud = Mathf.Exp(-t * 38f) * Mathf.Sin(2f * Mathf.PI * 165f * t);
                rng = rng * 1664525u + 1013904223u;
                float n = (((rng >> 9) / (float)(1 << 23)) * 2f - 1f) * Mathf.Exp(-t * 65f) * 0.35f;
                data[i] = Mathf.Clamp((click * 0.45f + thud * 0.55f + n) * 0.8f, -0.95f, 0.95f);
            }
            AudioClip clip = AudioClip.Create(clipName, totalSamples, 1, sampleRate, false);
            clip?.SetData(data, 0);
            return clip;
        }

        private static AudioClip SynthesizeBulletSnap(string clipName)
        {
            const int sampleRate = 44100;
            const int totalSamples = (int)(sampleRate * 0.16f);
            float[] data = new float[totalSamples];
            uint rng = 0xCAFEBABE;
            float lp = 0f;
            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                rng = rng * 1664525u + 1013904223u;
                float w = ((rng >> 9) / (float)(1 << 23)) * 2f - 1f;
                // Sharp supersonic crack followed by brief trailing whiz
                float crack = w * Mathf.Exp(-t * 140f) * 1.15f;
                lp += (w - lp) * 0.25f;
                float tail = lp * Mathf.Exp(-t * 24f) * 0.42f;
                float whiz = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(2600f, 900f, Mathf.Clamp01(t / 0.14f)) * t) * Mathf.Exp(-t * 28f) * 0.22f;
                data[i] = Mathf.Clamp(crack + tail + whiz, -0.98f, 0.98f);
            }
            AudioClip clip = AudioClip.Create(clipName, totalSamples, 1, sampleRate, false);
            clip?.SetData(data, 0);
            return clip;
        }

        private static AudioClip SynthesizeHitCrunch(string clipName)
        {
            const int sampleRate = 44100;
            const int totalSamples = (int)(sampleRate * 0.22f);
            float[] data = new float[totalSamples];
            uint rng = 0x77771234;
            for (int i = 0; i < totalSamples; i++)
            {
                float t = (float)i / sampleRate;
                rng = rng * 1664525u + 1013904223u;
                float w = ((rng >> 9) / (float)(1 << 23)) * 2f - 1f;
                float crunch = w * Mathf.Exp(-t * 36f) * 0.95f;
                float ring = (Mathf.Sin(2f * Mathf.PI * 1420f * t) + 0.6f * Mathf.Sin(2f * Mathf.PI * 2280f * t)) * Mathf.Exp(-t * 26f) * 0.42f;
                float thump = Mathf.Sin(2f * Mathf.PI * 115f * t) * Mathf.Exp(-t * 22f) * 0.65f;
                data[i] = Mathf.Clamp(crunch + ring + thump, -0.98f, 0.98f);
            }
            AudioClip clip = AudioClip.Create(clipName, totalSamples, 1, sampleRate, false);
            clip?.SetData(data, 0);
            return clip;
        }

        public void AddCameraKick(float energy)
        {
            _cameraShakeEnergy = Mathf.Clamp(_cameraShakeEnergy + energy, 0f, 1.5f);
        }

        public void PlayBombDropFeedback()
        {
            // Subtle realistic upward pop as grenade weight drops off the rack
            Velocity += Vector3.up * 0.45f;
            AddCameraKick(0.32f);
            if (_chirpAudio != null && _bombClunkClip != null && FpvConfig.EnableWindAndImmersionAudio.Value)
            {
                _chirpAudio.PlayOneShot(_bombClunkClip, 0.95f);
            }
        }

        public void PlayBulletSnapFeedback()
        {
            AddCameraKick(0.45f);
            if (_chirpAudio != null && _bulletSnapClip != null && FpvConfig.EnableWindAndImmersionAudio.Value)
            {
                _chirpAudio.PlayOneShot(_bulletSnapClip, 1.0f);
            }
        }

        public void ApplyAntiAirHit(Vector3 fromPos, bool fatal)
        {
            Vector3 pushDir = (Position - fromPos);
            pushDir = pushDir.sqrMagnitude > 0.01f ? pushDir.normalized : Vector3.up;
            Velocity += pushDir * (fatal ? 5.5f : 2.6f);
            _damageRollSign = UnityEngine.Random.value < 0.5f ? -1f : 1f;
            _omegaRad += new Vector3(UnityEngine.Random.Range(-4f, 4f), UnityEngine.Random.Range(-5f, 5f), _damageRollSign * (fatal ? 11f : 5.5f));
            _propDamaged = true;
            if (fatal)
                _motorsKilled = true;

            AddCameraKick(fatal ? 1.4f : 0.95f);
            if (_chirpAudio != null && _hitCrunchClip != null && FpvConfig.EnableWindAndImmersionAudio.Value)
            {
                _chirpAudio.PlayOneShot(_hitCrunchClip, 1.15f);
            }
        }

        private static AudioClip SynthesizeDualToneChirp(string clipName, float freq1, float freq2)
        {
            const int sampleRate = 44100;
            const int tone1Samples = (int)(sampleRate * 0.068f);
            const int gapSamples = (int)(sampleRate * 0.022f);
            const int tone2Samples = (int)(sampleRate * 0.095f);
            int totalSamples = tone1Samples + gapSamples + tone2Samples;
            float[] data = new float[totalSamples];

            for (int i = 0; i < totalSamples; i++)
            {
                float freq;
                int localIdx;
                int segLen;
                if (i < tone1Samples)
                {
                    freq = freq1;
                    localIdx = i;
                    segLen = tone1Samples;
                }
                else if (i < tone1Samples + gapSamples)
                {
                    data[i] = 0f;
                    continue;
                }
                else
                {
                    freq = freq2;
                    localIdx = i - (tone1Samples + gapSamples);
                    segLen = tone2Samples;
                }

                float t = (float)localIdx / sampleRate;
                float u = (float)localIdx / segLen;
                // Smooth attack/release envelope to prevent speaker clicks
                float env = Mathf.Clamp01(u / 0.08f) * Mathf.Clamp01((1f - u) / 0.16f);
                float w = 2f * Mathf.PI * freq * t;
                // Slightly crisp ESC buzzer timbre (fundamental + light 3rd harmonic)
                float sample = (0.82f * Mathf.Sin(w) + 0.18f * Mathf.Sin(3f * w)) * env * 0.65f;
                data[i] = Mathf.Clamp(sample, -0.95f, 0.95f);
            }

            AudioClip clip = AudioClip.Create(clipName, totalSamples, 1, sampleRate, false);
            if (clip != null)
            {
                clip.SetData(data, 0);
            }
            return clip;
        }

        public void PlayArmChirp(bool armed)
        {
            if (_chirpAudio == null)
                return;

            AudioClip clip = armed ? _armChirpClip : _disarmChirpClip;
            if (clip != null)
            {
                _chirpAudio.PlayOneShot(clip, 1.0f);
            }
        }

        public void MuteAudio()
        {
            if (_motorAudio != null)
            {
                _motorAudio.Stop();
            }
            if (_windAudio != null)
            {
                _windAudio.Stop();
            }
        }

        public void Dispose()
        {
            try
            {
                if (_motorAudio != null)
                {
                    _motorAudio.Stop();
                    _motorAudio.clip = null;
                    _motorAudio = null;
                }
                _motorLowPass = null;
                _motorAudioGo = null;
                if (_windAudio != null)
                {
                    _windAudio.Stop();
                    _windAudio.clip = null;
                    _windAudio = null;
                }
                if (_chirpAudio != null)
                {
                    _chirpAudio.Stop();
                    _chirpAudio = null;
                }
            }
            catch { _motorAudio = null; _windAudio = null; _chirpAudio = null; }

            if (_motorClip != null)
            {
                UnityEngine.Object.Destroy(_motorClip);
                _motorClip = null;
            }
            if (_windClip != null)
            {
                UnityEngine.Object.Destroy(_windClip);
                _windClip = null;
            }
            if (_armChirpClip != null)
            {
                UnityEngine.Object.Destroy(_armChirpClip);
                _armChirpClip = null;
            }
            if (_disarmChirpClip != null)
            {
                UnityEngine.Object.Destroy(_disarmChirpClip);
                _disarmChirpClip = null;
            }
            if (_bombClunkClip != null)
            {
                UnityEngine.Object.Destroy(_bombClunkClip);
                _bombClunkClip = null;
            }
            if (_bulletSnapClip != null)
            {
                UnityEngine.Object.Destroy(_bulletSnapClip);
                _bulletSnapClip = null;
            }
            if (_hitCrunchClip != null)
            {
                UnityEngine.Object.Destroy(_hitCrunchClip);
                _hitCrunchClip = null;
            }
            if (_escStartupClip != null)
            {
                UnityEngine.Object.Destroy(_escStartupClip);
                _escStartupClip = null;
            }
            if (_gogglesClickClip != null)
            {
                UnityEngine.Object.Destroy(_gogglesClickClip);
                _gogglesClickClip = null;
            }
            if (_ownedMaterials != null)
            {
                for (int i = 0; i < _ownedMaterials.Length; i++)
                {
                    if (_ownedMaterials[i] != null)
                        UnityEngine.Object.Destroy(_ownedMaterials[i]);
                }
                _ownedMaterials = null;
            }
            if (DroneRoot != null)
            {
                UnityEngine.Object.Destroy(DroneRoot);
                DroneRoot = null;
            }
        }
    }
}
