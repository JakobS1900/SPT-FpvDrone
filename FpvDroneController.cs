using System;
using System.Collections.Generic;
using System.Reflection;
using BSG.CameraEffects;
using Comfort.Common;
using EFT;
using EFT.Ballistics;
using EFT.CameraControl;
using EFT.InputSystem;
using EFT.InventoryLogic;
using EFT.UI;
using UnityEngine;

namespace FpvDrone
{
    internal sealed class FpvDroneController : MonoBehaviour
    {
        public static bool IsFlying { get; private set; }
        public static FpvDroneController ActiveInstance { get; private set; }

        private static readonly ECommand[] BlockedCommands =
        {
            ECommand.ChangePointOfView,
            ECommand.ToggleInventory
        };

        private enum DeployPhase
        {
            None,
            PlacingDrone,
            PullingGoggles
        }

        private GameWorld _gameWorld;
        private Player _activePlayer;
        private Player _hookedPlayer;

        private FpvHidInput _hidInput;
        private FpvFlightPhysics _physics;
        private FpvOsdOverlay _osd;
        private FpvBotAntiAir _botAntiAir;
        private FpvOperatorProps _operatorProps;
        private EnemyFpvThreatManager _enemyFpvThreat;
        private DronePreset _activePreset;

        // Deploy & visor transition state
        private DeployPhase _deployPhase = DeployPhase.None;
        private float _deployTimer;
        private Vector3 _deployStartPos;
        private Vector3 _deployTargetPos;
        private float _deployYaw;
        private bool _deployClickPlayed;
        private float _vtxLockTimer;
        private float _exitLiftTimer;

        private const float DeployPlaceDuration = 0.52f;
        private const float DeployGogglesDuration = 0.30f;
        private const float VtxLockDuration = 0.26f;
        private const float ExitLiftDuration = 0.22f;

        // Session / state
        private bool _exitingGuard;
        private volatile bool _pendingDamageExit;
        private string _pendingExitReason;
        private bool _isStaticFade;
        private bool _staticFadeIsDetonation;
        private bool _staticFadeIsShotDown;
        private float _staticFadeTimer;
        private float _staticFadeDuration;

        // Recon UAV BDA Kill-Cam state (post-kamikaze overhead spotter feed)
        private bool _isUavBda;
        private float _bdaTimer;
        private float _bdaDuration;
        private Vector3 _bdaTargetPos;
        private Vector3 _bdaCamPos;
        private Quaternion _bdaCamRot;
        private float _bdaOrbitAngle;
        private float _bdaOrbitRadius;
        private float _bdaOrbitHeight;
        private float _bdaCurrentFov;
        private bool _bdaImagingApplied;
        private readonly List<BotOwner> _bdaTrackedBots = new List<BotOwner>(16);
        private int _bdaConfirmedKills;
        private int _bdaTargetsInZone;
        private const float BdaCutFlashDuration = 0.22f;

        // Tactical Drone Recon Ping (laser-mark while flying/BDA -> stays visible on-foot for ReconPingDurationSeconds!)
        private bool _hasReconPing;
        private Vector3 _reconPingWorldPos;
        private float _reconPingExpireTime;
        private bool _reconPingHitBot;
        private int _droneDamageHits;
        private int _droneMaxHits = 2;
        private float _shotDownSpiralTimer;
        private float _aaGlitchIntensity;
        private float _underAaFireUntil;
        private float _nextAllowedLaunchTime;
        private bool _launchQueued;
        private int _dronesLaunchedThisRaid;
        private bool _lastEarsOnDrone;

        // Pre-launch kit cycle & in-flight status toast
        private string _toastText = "";
        private float _toastExpireTime;
        private bool _toastIsWarning;

        // Drone runtime telemetry
        private bool _kamikazeArmed;
        private int _bombsRemaining;
        private int _bombsMax;
        private float _batteryRemaining;
        private float _batteryMax;
        private float _mahConsumed;
        private float _liveAmps;
        private float _packVoltage;
        private float _cellVoltage;
        private float _batterySagFactor = 1.0f;
        private float _flightTime;
        private float _rssiPercent = 100f;
        private int _elrsLq = 99;
        private int _elrsDbm = -48;
        private bool _isOccludedByWall;
        private float _distanceMeters;
        private float _homeBearingDeg;
        private float _nextBotSoundTime;
        private float _nextRssiSampleTime;
        private float _nextOrbitWakeTime;

        // Soft-reflected ORBIT Ghost-Sleep drone bubble wake (zero hard dependency on ORBIT)
        private static bool _orbitChecked;
        private static MethodInfo _orbitSetSleepAllowed;
        private readonly HashSet<BotOwner> _orbitWokenBots = new HashSet<BotOwner>();
        private readonly List<BotOwner> _orbitReleaseScratch = new List<BotOwner>(16);

        // Belly-Cam imaging mode & saved PMC Thermal/NVG state
        private BellyCamImagingMode _imagingMode = BellyCamImagingMode.Day;
        private bool _imagingUsingFallback;
        private bool _savedImagingCaptured;
        private bool _savedTvOn;
        private bool _savedTvNoisy;
        private bool _savedTvFpsStuck;
        private bool _savedTvMotionBlur;
        private bool _savedTvGlitch;
        private bool _savedTvPixelated;
        private ThermalVisionComponent.SelectablePalette _savedTvPalette;
        private bool _savedTvMaskEnabled;
        private bool _savedNvOn;
        private bool _savedNvMaskEnabled;

        // Saved camera, LOD, occlusion culling & terrain state to restore cleanly
        private float _savedCamFov = 75f;
        private float _savedManagerFov = 75f;
        private float _savedNearClip = 0.03f;
        private bool _savedUseOcclusionCulling = true;
        private bool _lodStateSaved;
        private float _savedLodBias = 2.0f;
        private float _savedFarClip = 1000f;
        private float _savedShadowDist = 50f;
        private CameraLodBiasController _camLodBiasCtrl;
        private bool _savedLodBiasCtrlEnabled;
        private bool _eventsHooked;

        private struct SavedTerrainLod
        {
            public Terrain Terrain;
            public float TreeBillboardStart;
            public float DetailObjectDistance;
            public float HeightmapPixelError;
        }
        private SavedTerrainLod[] _savedTerrains;

        public bool HasCullingObservePos { get; private set; }
        public Vector3 CurrentCullingObservePos { get; private set; }

        // Cached OSD snapshot & wizard snapshot (zero per-frame allocations)
        private FpvOsdOverlay.TelemetrySnapshot _snapshot;
        private StickWizardSnapshot _wizardSnap;

        public void Initialize(GameWorld gameWorld)
        {
            if (IsFlying)
            {
                ExitDrone("Reinitialized on new GameWorld");
            }
            else
            {
                try
                {
                    GamePlayerOwner.RemoveIgnoreInputCommands(BlockedCommands);
                    GamePlayerOwner.SetIgnoreInput(false);
                }
                catch { }
            }

            _gameWorld = gameWorld;
            _activePlayer = null;
            _hookedPlayer = null;
            _hidInput = _hidInput ?? new FpvHidInput();
            _osd = _osd ?? new FpvOsdOverlay();
            _botAntiAir = _botAntiAir ?? new FpvBotAntiAir();
            _botAntiAir.Reset();
            _operatorProps = _operatorProps ?? new FpvOperatorProps();
            _operatorProps.Cleanup();
            _enemyFpvThreat = _enemyFpvThreat ?? new EnemyFpvThreatManager();
            _enemyFpvThreat.Initialize(gameWorld);
            _deployPhase = DeployPhase.None;
            _deployTimer = 0f;
            _vtxLockTimer = 0f;
            _exitLiftTimer = 0f;
            _activePreset = DronePreset.Resolve(FpvConfig.ActiveDronePreset.Value);
            _dronesLaunchedThisRaid = 0;
            _nextAllowedLaunchTime = 0f;
            _launchQueued = false;
            _toastExpireTime = 0f;
            _hasReconPing = false;
            _bdaTrackedBots.Clear();
            _bdaConfirmedKills = 0;
            _bdaTargetsInZone = 0;
            ActiveInstance = this;
            IsFlying = false;
        }

        private Player ResolveCurrentMainPlayer()
        {
            return _gameWorld != null ? _gameWorld.MainPlayer : null;
        }

        private void Update()
        {
            if (!FpvConfig.Enabled.Value)
            {
                if (IsFlying) ExitDrone("Plugin disabled");
                return;
            }

            if (_gameWorld == null)
                return;

            // Check F12 StartStickWizard toggle OR F10 hotkey (works on-foot or mid-flight!)
            if (FpvConfig.StartStickWizard.Value)
            {
                FpvConfig.StartStickWizard.Value = false;
                if (_hidInput.IsWizardActive) _hidInput.CancelCalibrationWizard();
                else _hidInput.StartCalibrationWizard();
            }
            else if (Input.GetKeyDown(FpvConfig.KeyCalibrateRadio.Value))
            {
                if (_hidInput.IsWizardActive) _hidInput.CancelCalibrationWizard();
                else _hidInput.StartCalibrationWizard();
            }

            // Dynamically resolve GameWorld.MainPlayer every tick for Redeploy compatibility
            Player currentPlayer = ResolveCurrentMainPlayer();

            // Tick Enemy Kamikaze FPV Drone threat (only active on-foot; automatically retires if you launch your own drone)
            _enemyFpvThreat?.Update(currentPlayer, IsFlying || _deployPhase != DeployPhase.None, ShowToast);

            // Decay purely-visual post-exit visor lift-up wipe (player already has 100% control!)
            if (_exitLiftTimer > 0f)
            {
                _exitLiftTimer = Mathf.Max(0f, _exitLiftTimer - Time.unscaledDeltaTime);
            }

            // Active 1st-person physical deployment sequence (PlacingDrone -> PullingGoggles)
            if (_deployPhase != DeployPhase.None)
            {
                UpdateDeploySequence(currentPlayer);
                return;
            }

            // On-foot state
            if (!IsFlying)
            {
                if (FpvConfig.ShowLiveStickMonitor.Value || _hidInput.IsWizardActive)
                {
                    _hidInput.Poll(Time.unscaledDeltaTime, FlightMode.Angle, 0.35f, false);
                }

                if (!_hidInput.IsWizardActive && !IsMenuOpen())
                {
                    if (Input.GetKeyDown(FpvConfig.KeyCyclePreset.Value))
                    {
                        CycleDronePreset();
                    }

                    if (Input.GetKeyDown(FpvConfig.ToggleDroneHotkey.Value))
                    {
                        if (Time.unscaledTime < _nextAllowedLaunchTime)
                        {
                            _launchQueued = true;
                            float rem = Mathf.Max(0.05f, _nextAllowedLaunchTime - Time.unscaledTime);
                            ShowToast($"DRONE QUEUED ({rem:F1}s)...", rem + 0.3f, false);
                        }
                        else
                        {
                            _launchQueued = false;
                            TryLaunchDrone(currentPlayer);
                        }
                    }
                    else if (_launchQueued && Time.unscaledTime >= _nextAllowedLaunchTime)
                    {
                        _launchQueued = false;
                        TryLaunchDrone(currentPlayer);
                    }
                }
                return;
            }

            // Flying state checks (handle deferred damage/death exit cleanly on main Update tick — 0ms instant!)
            if (_pendingDamageExit)
            {
                string reason = _pendingExitReason ?? "PMC took damage";
                _pendingDamageExit = false;
                _pendingExitReason = null;
                ExitDrone(reason, skipVisorAnim: true);
                return;
            }

            // Catch Redeploy player swap or PMC death
            if (currentPlayer == null || currentPlayer != _activePlayer ||
                currentPlayer.HealthController == null || !currentPlayer.HealthController.IsAlive)
            {
                ExitDrone("PMC dead, missing, or redeployed", skipVisorAnim: true);
                return;
            }

            // Decay 5.8GHz VTX sync-lock overlay right after entering live flight
            if (_vtxLockTimer > 0f)
            {
                _vtxLockTimer = Mathf.Max(0f, _vtxLockTimer - Time.unscaledDeltaTime);
            }

            // Allow manual exit via hotkey EVEN IF F12 ConfigurationManager or Escape menu is open
            if (!_isStaticFade && !_isUavBda && Input.GetKeyDown(FpvConfig.ToggleDroneHotkey.Value))
            {
                ExitDrone("Operator exited");
                return;
            }

            // Recon UAV BDA Kill-Cam: overhead loitering spotter camera after kamikaze impact
            if (_isUavBda)
            {
                UpdateUavBda(currentPlayer);
                return;
            }

            // Static snow burst after kamikaze detonation or signal loss (pressing F7 skips static & queues next drone!)
            if (_isStaticFade)
            {
                if (Input.GetKeyDown(FpvConfig.ToggleDroneHotkey.Value))
                {
                    ExitDrone("Operator skipped static -> queuing next drone", skipVisorAnim: true);
                    _launchQueued = true;
                    ShowToast("LAUNCHING NEXT DRONE...", 1.0f, false);
                    return;
                }

                _staticFadeTimer += Time.unscaledDeltaTime;
                if (_staticFadeTimer >= _staticFadeDuration)
                {
                    string fadeReason = _staticFadeIsDetonation
                        ? "Signal lost after detonation"
                        : (_staticFadeIsShotDown ? "Drone shot down by bot AA fire" : "Signal lost (out of range)");
                    ExitDrone(fadeReason);
                }
                return;
            }

            float dt = Time.deltaTime;
            _flightTime += dt;

            // Live audio listener toggle support (if changed in F12 mid-flight)
            bool earsOnDrone = FpvConfig.OperatorEarsOnDrone.Value;
            if (earsOnDrone != _lastEarsOnDrone && _physics != null)
            {
                _lastEarsOnDrone = earsOnDrone;
                ApplyAudioListener(earsOnDrone ? _physics.DroneTransform : currentPlayer.CameraPosition);
            }

            // Hold auto-hover while F12 menu, Escape/Inventory menu, or Stick Calibration Wizard is active
            bool menuOpen = IsMenuOpen();
            bool holdHover = menuOpen || _hidInput.IsWizardActive;

            // Poll HID + Keyboard/Mouse controls
            _hidInput.Poll(dt, _physics.Mode, _physics.NaturalHoverThrottle, !holdHover);

            if (!holdHover)
            {
                if (_hidInput.DirectFlightModeRequest.HasValue)
                {
                    if (_physics.Mode != _hidInput.DirectFlightModeRequest.Value)
                    {
                        _physics.Mode = _hidInput.DirectFlightModeRequest.Value;
                        _physics.SyncAttitudeOnModeChange();
                        FpvConfig.SavedFlightMode.Value = _physics.Mode;
                        ShowToast($"FLIGHT MODE: {_physics.Mode.ToString().ToUpperInvariant()}", 1.4f, false);
                    }
                }
                else if (_hidInput.ModeTogglePressed)
                {
                    _physics.Mode = NextFlightMode(_physics.Mode);
                    _physics.SyncAttitudeOnModeChange();
                    FpvConfig.SavedFlightMode.Value = _physics.Mode;
                    ShowToast($"FLIGHT MODE: {_physics.Mode.ToString().ToUpperInvariant()}", 1.4f, false);
                }

                if (_hidInput.DirectArmStateRequest.HasValue)
                {
                    bool desiredArm = _hidInput.DirectArmStateRequest.Value;
                    if (_kamikazeArmed != desiredArm)
                    {
                        SetWarheadArmed(desiredArm);
                    }
                }
                else if (_hidInput.ArmTogglePressed)
                {
                    SetWarheadArmed(!_kamikazeArmed);
                }

                if (_hidInput.DirectBellyCamStateRequest.HasValue)
                {
                    int bellyReq = _hidInput.DirectBellyCamStateRequest.Value;
                    if (bellyReq == 0)
                    {
                        _physics.IsBellyCam = false;
                        if (_imagingMode != BellyCamImagingMode.Day)
                            ApplyBellyCamImaging(BellyCamImagingMode.Day);
                        ShowToast("CAM: NOSE FPV", 1.2f, false);
                    }
                    else if (bellyReq == 1)
                    {
                        _physics.IsBellyCam = true;
                        ApplyBellyCamImaging(BellyCamImagingMode.Day);
                        ShowToast("BELLY-CAM: DAY", 1.2f, false);
                    }
                    else
                    {
                        _physics.IsBellyCam = true;
                        ApplyBellyCamImaging(BellyCamImagingMode.ThermalWhot);
                        ShowToast("BELLY-CAM: THERMAL WHOT", 1.4f, false);
                    }
                }
                else if (_hidInput.BellyCamPressed)
                {
                    _physics.IsBellyCam = !_physics.IsBellyCam;
                    if (!_physics.IsBellyCam && _imagingMode != BellyCamImagingMode.Day)
                    {
                        ApplyBellyCamImaging(BellyCamImagingMode.Day);
                    }
                }

                if (_hidInput.BellyCamImagingPressed && _physics.IsBellyCam)
                {
                    ApplyBellyCamImaging(NextImagingMode(_imagingMode));
                }

                if (_hidInput.DropBombPressed)
                {
                    TryDropBomb(currentPlayer);
                }

                if (_hidInput.DetonatePressed)
                {
                    TriggerKamikaze(currentPlayer, _physics.Position, Vector3.up, "MANUAL OPERATOR DETONATE");
                    return;
                }

                if (FpvConfig.KeyReconPing.Value != KeyCode.None && Input.GetKeyDown(FpvConfig.KeyReconPing.Value))
                {
                    TryPlaceReconPing();
                }
            }

            // Step quadcopter physics & split swept collision
            _physics.Step(
                dt,
                _hidInput,
                _batterySagFactor,
                _kamikazeArmed,
                holdHover,
                out bool kamikazeImpact,
                out Vector3 impactPos,
                out Vector3 impactNormal,
                out string impactCause);

            // Same-frame camera + PerfectCulling + wide-FOV LOD sync (eliminates 1-frame culling lag!)
            if (CameraManager.Exist && CameraManager.Instance != null)
            {
                ApplyDroneCameraTransformAndCulling(CameraManager.Instance);
            }

            if (kamikazeImpact)
            {
                TriggerKamikaze(currentPlayer, impactPos, impactNormal, impactCause);
                return;
            }

            // Realistic electrical current, mAh, pack/cell voltage & sag model
            float effectiveThr = holdHover ? _physics.NaturalHoverThrottle : _hidInput.Throttle;
            UpdateBatteryElectrical(dt, effectiveThr);
            if (_batteryRemaining <= 0f)
            {
                _batteryRemaining = 0f;
                ExitDrone("Battery depleted");
                return;
            }

            // ELRS RSSI, wall occlusion & home bearing (sampled every 0.1s)
            if (Time.unscaledTime >= _nextRssiSampleTime)
            {
                _nextRssiSampleTime = Time.unscaledTime + 0.10f;
                UpdateSignalAndDistance(currentPlayer);
                if (_distanceMeters > FpvConfig.MaxSignalRangeMeters.Value * 1.15f)
                {
                    StartStaticFade(0.95f, false);
                    return;
                }
            }

            // Wake ORBIT Ghost-Sleeping bots within DroneOrbitWakeRadiusMeters of airborne drone (sampled every 0.6s)
            if (Time.unscaledTime >= _nextOrbitWakeTime)
            {
                _nextOrbitWakeTime = Time.unscaledTime + 0.60f;
                UpdateOrbitDroneBubbleWake();
            }

            // Decay analog AA hit/near-miss VTX glitch
            if (_aaGlitchIntensity > 0f)
            {
                _aaGlitchIntensity = Mathf.Max(0f, _aaGlitchIntensity - Time.unscaledDeltaTime * 2.4f);
            }

            // If shot down and death-spiraling, finish spiral into static loss after ~0.48s (unless armed impact detonates first!)
            if (_shotDownSpiralTimer > 0f)
            {
                _shotDownSpiralTimer -= dt;
                if (_shotDownSpiralTimer <= 0f)
                {
                    _botAntiAir?.ReleaseAllTriggers();
                    StartStaticFade(0.85f, isDetonation: false, isShotDown: true);
                    return;
                }
            }
            else if (!holdHover)
            {
                // Realistic Bot Anti-Air: nearby bots hear the drone, shout, look skyward, and shoot bursts at it
                _botAntiAir?.Update(
                    Time.time,
                    _physics.Position,
                    _physics.Velocity,
                    _hidInput.Throttle,
                    _activePreset.RadiusMeters,
                    OnAntiAirNearMiss,
                    OnAntiAirDirectHit);
            }

            // Pulse AI hearing ONLY if user explicitly enabled legacy AlertBotsWithSound in F12
            if (FpvConfig.AlertBotsWithSound.Value && Time.unscaledTime >= _nextBotSoundTime)
            {
                _nextBotSoundTime = Time.unscaledTime + 0.50f;
                PulseBotHearing(currentPlayer);
            }
        }

        private void LateUpdate()
        {
            if (!IsFlying || _physics == null)
                return;

            if (!CameraManager.Exist || CameraManager.Instance == null || CameraManager.Instance.Camera == null)
                return;

            var camMgr = CameraManager.Instance;
            ApplyDroneCameraTransformAndCulling(camMgr);

            // Keep procedural 3D FPV goggles & RC transmitter locked onto crouched operator PMC
            if (_activePlayer != null)
            {
                _operatorProps?.UpdateTransform(_activePlayer);
            }

            // Keep EFT circular goggle TextureMask suppressed while in drone camera view
            SuppressGoggleMasks(camMgr);
        }

        private void ApplyDroneCameraTransformAndCulling(CameraManager camMgr)
        {
            if (camMgr == null || camMgr.Camera == null)
                return;
            if (!_isUavBda && _physics == null)
                return;

            Camera cam = camMgr.Camera;
            float targetFov;

            if (_isUavBda)
            {
                if (_bdaTimer >= BdaCutFlashDuration)
                {
                    cam.transform.SetPositionAndRotation(_bdaCamPos, _bdaCamRot);
                }
                targetFov = _bdaCurrentFov;
            }
            else
            {
                if (!_isStaticFade)
                {
                    cam.transform.SetPositionAndRotation(_physics.CameraWorldPos, _physics.CameraWorldRot);
                }
                targetFov = _physics.IsBellyCam ? 82f : _activePreset.FovDeg;
            }

            if (Mathf.Abs(cam.fieldOfView - targetFov) > 0.05f)
            {
                cam.fieldOfView = targetFov;
            }
            if (Mathf.Abs(cam.nearClipPlane - 0.08f) > 0.005f)
            {
                cam.nearClipPlane = 0.08f;
            }

            if (FpvConfig.FollowDroneLodBoost.Value)
            {
                // Optionally disable Unity baked Umbra occlusion culling while airborne so unbaked sky cells never hide walls/buildings
                // (GPU frustum culling remains active; original flag is restored cleanly in ExitDrone).
                if (FpvConfig.DisableOcclusionWhileAirborne.Value && cam.useOcclusionCulling)
                {
                    cam.useOcclusionCulling = false;
                }

                // Balanced wide-FOV LOD compensation (capped 2.4..3.4 to keep Woods/Shoreline airborne FPS high!)
                float baseFov = Mathf.Clamp(_savedCamFov > 10f ? _savedCamFov : 60f, 40f, 80f);
                float fovScale = Mathf.Tan(targetFov * 0.5f * Mathf.Deg2Rad) / Mathf.Tan(baseFov * 0.5f * Mathf.Deg2Rad);
                float targetLodBias = _isUavBda
                    ? Mathf.Clamp(_savedLodBias * 1.45f, 2.5f, 3.6f)
                    : Mathf.Clamp(_savedLodBias * fovScale * 1.12f, 2.4f, 3.4f);

                if (_camLodBiasCtrl != null && _camLodBiasCtrl.enabled)
                {
                    _camLodBiasCtrl.enabled = false;
                }

                if (Mathf.Abs(QualitySettings.lodBias - targetLodBias) > 0.05f)
                {
                    QualitySettings.lodBias = targetLodBias;
                }

                float minFarClip = Mathf.Max(_savedFarClip, 1050f);
                if (cam.farClipPlane < minFarClip - 1f)
                {
                    cam.farClipPlane = minFarClip;
                }
            }

            // Compute ground-clamped walkable PerfectCulling sample point:
            // BSG's PerfectCullingCrossSceneVolumes are only baked at walkable player height (~0-6m AGL).
            // Clamping airborne ObservePosition down to ground+2.2m directly below the drone keeps PerfectCulling
            // inside valid baked visibility cells instead of hitting empty sky cells ("weird empty patches")!
            Vector3 observePos;
            if (_isUavBda)
            {
                observePos = _bdaTargetPos + Vector3.up * 2.2f;
            }
            else
            {
                observePos = _physics.CameraWorldPos;
                float agl = _physics.AltitudeAboveGround;
                if (agl > 4.5f && agl < 250f)
                {
                    observePos.y = _physics.Position.y - agl + 2.2f;
                }
            }
            CurrentCullingObservePos = observePos;
            HasCullingObservePos = true;

            // Sync PerfectCullingCamera.ObservePosition directly to the ground-clamped drone cell
            try
            {
                var allPcc = Koenigz.PerfectCulling.PerfectCullingCamera.AllCameras;
                if (allPcc != null)
                {
                    for (int i = 0; i < allPcc.Count; i++)
                    {
                        var pcc = allPcc[i];
                        if (pcc != null && pcc.gameObject == cam.gameObject)
                        {
                            pcc.ObservePosition = observePos;
                        }
                    }
                }
            }
            catch { }
        }

        private void SetWarheadArmed(bool armed)
        {
            _kamikazeArmed = armed;
            _physics?.PlayArmChirp(armed);
            ShowToast(
                armed ? "WARHEAD ARMED — CONTACT WIRES LIVE" : "WARHEAD SAFE",
                1.8f,
                armed);
            Plugin.Log?.LogInfo($"[FpvDrone] Warhead {(armed ? "ARMED (contact wires live)" : "DISARMED (safe)")}.");
        }

        private void ShowToast(string text, float durationSec, bool isWarning)
        {
            _toastText = text;
            _toastExpireTime = Time.unscaledTime + durationSec;
            _toastIsWarning = isWarning;
        }

        private void OnGUI()
        {
            if (_osd == null)
                return;

            bool showToast = Time.unscaledTime < _toastExpireTime && !string.IsNullOrEmpty(_toastText);
            bool showWizard = _hidInput != null && _hidInput.IsWizardActive;
            bool showStick = FpvConfig.ShowLiveStickMonitor.Value;
            bool showTransitions = _deployPhase != DeployPhase.None || _vtxLockTimer > 0f || _exitLiftTimer > 0f;
            bool showReconPing = _hasReconPing && Time.unscaledTime < _reconPingExpireTime && FpvConfig.ReconPingDurationSeconds.Value > 0.5f;
            if (_hasReconPing && Time.unscaledTime >= _reconPingExpireTime)
                _hasReconPing = false;

            if (!IsFlying && !showStick && !showWizard && !showToast && !showTransitions && !showReconPing)
                return;

            BuildTelemetrySnapshot(showToast);
            if (showWizard)
            {
                _hidInput.FillWizardSnapshot(ref _wizardSnap);
            }
            else
            {
                _wizardSnap.IsActive = false;
            }

            _osd.Draw(in _snapshot, in _wizardSnap, _hidInput);
        }

        private void BuildTelemetrySnapshot(bool showToast)
        {
            _snapshot.IsFlying = IsFlying;
            _snapshot.IsStaticFade = _isStaticFade;
            _snapshot.IsUavBda = _isUavBda;
            _snapshot.UavBdaInCutFlash = _isUavBda && _bdaTimer < BdaCutFlashDuration;
            _snapshot.UavBdaElapsed = _bdaTimer;
            _snapshot.UavBdaDuration = _bdaDuration;
            _snapshot.UavBdaSlantRange = _isUavBda ? Vector3.Distance(_bdaCamPos, _bdaTargetPos) : 0f;
            _snapshot.UavBdaAltMeters = _isUavBda ? Mathf.Max(0f, _bdaCamPos.y - _bdaTargetPos.y) : 0f;
            _snapshot.UavBdaZoomFactor = _isUavBda ? Mathf.Clamp(68f / Mathf.Max(15f, _bdaCurrentFov), 0.9f, 4.0f) : 1f;
            _snapshot.UavBdaHeadingDeg = _isUavBda ? ((_bdaOrbitAngle + 180f) % 360f + 360f) % 360f : 0f;
            _snapshot.UavBdaTargetX = Mathf.RoundToInt(_bdaTargetPos.x);
            _snapshot.UavBdaTargetZ = Mathf.RoundToInt(_bdaTargetPos.z);
            _snapshot.UavBdaConfirmedKills = _bdaConfirmedKills;
            _snapshot.UavBdaTargetsInZone = _bdaTargetsInZone;
            _snapshot.StaticFadeIsDetonation = _staticFadeIsDetonation;

            // Project active Tactical Recon Ping into live screen space (works both airborne & on-foot!)
            _snapshot.HasReconPing = false;
            if (_hasReconPing && Time.unscaledTime < _reconPingExpireTime && CameraManager.Exist && CameraManager.Instance?.Camera != null)
            {
                Camera cam = CameraManager.Instance.Camera;
                Vector3 sp = cam.WorldToScreenPoint(_reconPingWorldPos);
                if (sp.z > 0.5f)
                {
                    _snapshot.HasReconPing = true;
                    _snapshot.ReconPingScreenPos = new Vector2(sp.x, sp.y);
                    _snapshot.ReconPingDistance = Vector3.Distance(cam.transform.position, _reconPingWorldPos);
                    _snapshot.ReconPingRemaining = Mathf.Max(0f, _reconPingExpireTime - Time.unscaledTime);
                    _snapshot.ReconPingIsHostile = _reconPingHitBot;
                }
            }
            _snapshot.StaticFadeIsShotDown = _staticFadeIsShotDown;
            _snapshot.StaticFadeElapsed = _staticFadeTimer;
            _snapshot.StaticFadeProgress = _staticFadeDuration > 0.01f ? Mathf.Clamp01(_staticFadeTimer / _staticFadeDuration) : 1f;
            _snapshot.AaGlitchIntensity = _aaGlitchIntensity;
            _snapshot.UnderAaFire = Time.unscaledTime < _underAaFireUntil;
            _snapshot.PropDamaged = _physics != null && _physics.IsPropDamaged;

            // Physical goggles pull-down / lift-up & 5.8GHz channel sync-lock transition state
            _snapshot.IsDeploying = _deployPhase != DeployPhase.None;
            _snapshot.DeployStatusLabel = _deployPhase == DeployPhase.PlacingDrone
                ? $"DEPLOYING {_activePreset?.Callsign ?? "FPV"}  [{FpvConfig.ToggleDroneHotkey.Value}] SKIP"
                : "";
            if (_deployPhase == DeployPhase.PullingGoggles)
            {
                float t = Mathf.Clamp01((_deployTimer - DeployPlaceDuration) / DeployGogglesDuration);
                // Smooth ease-in-out visor pull down
                _snapshot.GoggleWipeFraction = t * t * (3f - 2f * t);
            }
            else if (_exitLiftTimer > 0f)
            {
                float t = Mathf.Clamp01(_exitLiftTimer / ExitLiftDuration);
                _snapshot.GoggleWipeFraction = t * t;
            }
            else
            {
                _snapshot.GoggleWipeFraction = 0f;
            }
            _snapshot.VtxLockFraction = _vtxLockTimer > 0f ? Mathf.Clamp01(_vtxLockTimer / VtxLockDuration) : 0f;
            _snapshot.ShowToast = showToast;
            _snapshot.ToastText = _toastText;
            _snapshot.ToastAlpha = showToast ? Mathf.Clamp01((_toastExpireTime - Time.unscaledTime) * 1.4f) : 0f;
            _snapshot.ToastIsWarning = _toastIsWarning;

            if (!IsFlying || _physics == null)
                return;

            _snapshot.Mode = _physics.Mode;
            _snapshot.IsBellyCam = _physics.IsBellyCam;
            _snapshot.ImagingMode = _imagingMode;
            _snapshot.ImagingUsingFallback = _imagingUsingFallback;
            _snapshot.Callsign = _activePreset.Callsign;
            _snapshot.WarheadLabel = _activePreset.WarheadLabel;
            _snapshot.HasContactWires = FpvConfig.AlwaysShowContactWiresWhenArmed.Value
                ? _kamikazeArmed
                : _activePreset.HasContactWires;
            _snapshot.KamikazeArmed = _kamikazeArmed;
            _snapshot.KamikazeFuseReady = _physics.IsImpactFuseActive;
            _snapshot.BombsRemaining = _bombsRemaining;
            _snapshot.BombsMax = _bombsMax;
            _snapshot.BombType = _activePreset.BombType;

            _snapshot.BatteryFraction = _batteryMax > 0.01f ? Mathf.Clamp01(_batteryRemaining / _batteryMax) : 0f;
            _snapshot.PackVoltage = _packVoltage;
            _snapshot.CellVoltage = _cellVoltage;
            _snapshot.CellCount = _activePreset.CellCount;
            _snapshot.LiveAmps = _liveAmps;
            _snapshot.MahConsumed = _mahConsumed;

            _snapshot.Throttle = _hidInput.Throttle;
            _snapshot.RssiPercent = _rssiPercent;
            _snapshot.ElrsLq = _elrsLq;
            _snapshot.ElrsDbm = _elrsDbm;
            _snapshot.IsOccludedByWall = _isOccludedByWall;
            _snapshot.DistanceMeters = _distanceMeters;
            _snapshot.HomeBearingDeg = _homeBearingDeg;
            _snapshot.FlightTimeSeconds = _flightTime;
            _snapshot.SpeedMps = _physics.SpeedMps;
            _snapshot.AltitudeMeters = _physics.AltitudeAboveGround;
            _snapshot.HeadingDeg = _physics.YawDeg;
            _snapshot.PitchDeg = _physics.PitchDeg;
            _snapshot.RollDeg = _physics.RollDeg;
            _snapshot.AccelLocal = _physics.CurrentAccelLocal;
            _snapshot.MotorVibration = _physics.MotorVibrationLevel;

            if (_physics.IsBellyCam && !_isStaticFade)
            {
                Camera cam = CameraManager.Instance?.Camera;
                if (cam != null && _physics.PredictBombImpact(out Vector3 impactWorld, out float fallTime))
                {
                    Vector3 sp = cam.WorldToScreenPoint(impactWorld);
                    _snapshot.HasDropPoint = sp.z > 0.1f;
                    _snapshot.DropScreenPos = new Vector2(sp.x, sp.y);
                    _snapshot.DropFallTime = fallTime;
                }
                else
                {
                    _snapshot.HasDropPoint = false;
                    _snapshot.DropFallTime = 0f;
                }
            }
            else
            {
                _snapshot.HasDropPoint = false;
            }
        }

        private void CycleDronePreset()
        {
            DronePresetId next = DronePreset.NextPreset(FpvConfig.ActiveDronePreset.Value);
            FpvConfig.ActiveDronePreset.Value = next;
            _activePreset = DronePreset.Resolve(next);
            _toastText = _activePreset.ToastLabel;
            _toastExpireTime = Time.unscaledTime + 2.8f;
            _toastIsWarning = false;
            Plugin.Log?.LogInfo($"[FpvDrone] Selected preset: {_activePreset.ToastLabel}");
        }

        private void TryLaunchDrone(Player mainPlayer)
        {
            if (mainPlayer == null || mainPlayer.HealthController == null || !mainPlayer.HealthController.IsAlive)
                return;

            if (IsMenuOpen())
                return;

            if (Time.unscaledTime < _nextAllowedLaunchTime)
                return;

            if (!FpvConfig.UnlimitedDrones.Value && _dronesLaunchedThisRaid >= 1)
                return;

            var camMgr = CameraManager.Instance;
            if (!CameraManager.Exist || camMgr == null || camMgr.Camera == null)
                return;

            Camera cam = camMgr.Camera;
            _activePreset = DronePreset.Resolve(FpvConfig.ActiveDronePreset.Value);

            ComputeDroneSpawnPose(mainPlayer, out Vector3 handStartPos, out Vector3 takeoffPos, out float initialYaw);

            // Save camera, LOD/culling & PMC imaging state
            _savedCamFov = cam.fieldOfView;
            _savedManagerFov = camMgr.Fov;
            _savedNearClip = cam.nearClipPlane;
            _savedUseOcclusionCulling = cam.useOcclusionCulling;
            _savedLodBias = QualitySettings.lodBias;
            _savedFarClip = cam.farClipPlane;
            _savedShadowDist = QualitySettings.shadowDistance;
            _camLodBiasCtrl = cam.GetComponent<CameraLodBiasController>();
            _savedLodBiasCtrlEnabled = _camLodBiasCtrl != null && _camLodBiasCtrl.enabled;
            _lodStateSaved = true;

            CapturePmcImagingState(camMgr);
            _activePlayer = mainPlayer;
            _pendingDamageExit = false;
            _pendingExitReason = null;
            _exitLiftTimer = 0f;

            // Hook damage & death callbacks IMMEDIATELY so deploy can abort in 0ms on damage
            HookPlayerHealthEvents(mainPlayer);

            // Gently crouch standing PMC into tactical operator stance
            try
            {
                if (!mainPlayer.IsInPronePose && mainPlayer.PoseLevel > 0.25f)
                {
                    mainPlayer.ChangePose(-1f);
                }
            }
            catch { }

            // Lock PMC controls while deploying/flying
            mainPlayer.EnableSprint(false);
            GamePlayerOwner.SetIgnoreInput(true);
            GamePlayerOwner.AddIgnoreInputCommands(BlockedCommands);

            // Initialize drone flight physics & weapon state from active preset
            Transform ownerRoot = mainPlayer.Transform?.Original?.root;
            _bombsMax = _activePreset.BombsCount;
            _bombsRemaining = _bombsMax;
            _kamikazeArmed = _activePreset.KamikazeArmed;

            bool playDeploy = FpvConfig.EnableDeployAnimation.Value;
            Vector3 initialPos = playDeploy ? handStartPos : takeoffPos;

            _physics?.Dispose();
            _physics = new FpvFlightPhysics(_activePreset, _bombsRemaining, initialPos, initialYaw, ownerRoot);
            _hidInput.ResetFlightState(_physics.NaturalHoverThrottle);

            if (playDeploy)
            {
                _deployPhase = DeployPhase.PlacingDrone;
                _deployTimer = 0f;
                _deployStartPos = handStartPos;
                _deployTargetPos = takeoffPos;
                _deployYaw = initialYaw;
                _deployClickPlayed = false;
                _physics.SetDeployPlacement(handStartPos, Quaternion.Euler(0f, initialYaw, 0f), 0.1f, 0.016f);
                _physics.PlayEscStartupMelody();
                return;
            }

            EnterLiveFlightFromDeploy(mainPlayer, takeoffPos, initialYaw, withVtxLock: false);
        }

        private void ComputeDroneSpawnPose(Player mainPlayer, out Vector3 handStartPos, out Vector3 takeoffPos, out float initialYaw)
        {
            Vector3 headPos = mainPlayer.CameraPosition != null
                ? mainPlayer.CameraPosition.position
                : mainPlayer.Transform.position + Vector3.up * 1.55f;

            Vector3 look = mainPlayer.LookDirection;
            Vector3 flatFwd = new Vector3(look.x, 0f, look.z);
            if (flatFwd.sqrMagnitude < 0.001f)
                flatFwd = mainPlayer.Transform.forward;
            flatFwd.Normalize();

            initialYaw = Mathf.Atan2(flatFwd.x, flatFwd.z) * Mathf.Rad2Deg;
            int worldMask = (int)LayersMaskController.HighPolyWithTerrainNoGrassMask;
            float clearRadius = Mathf.Max(0.18f, _activePreset.RadiusMeters + 0.03f);

            handStartPos = headPos + flatFwd * 0.45f + Vector3.down * 0.28f;

            if (FpvConfig.GroundTakeoffEnabled.Value)
            {
                // Place drone on actual ground/floor ~1.2m in front of PMC without clipping into walls
                float desiredFwdDist = 1.25f;
                Vector3 probeStart = headPos + Vector3.down * 0.25f;
                if (Physics.SphereCast(probeStart, clearRadius, flatFwd, out RaycastHit wallHit, desiredFwdDist, worldMask, QueryTriggerInteraction.Ignore))
                {
                    desiredFwdDist = Mathf.Clamp(wallHit.distance - clearRadius - 0.08f, 0.45f, desiredFwdDist);
                }

                Vector3 abovePad = probeStart + flatFwd * desiredFwdDist;
                if (Physics.Raycast(abovePad, Vector3.down, out RaycastHit groundHit, 3.5f, worldMask, QueryTriggerInteraction.Ignore))
                {
                    takeoffPos = groundHit.point + Vector3.up * (_activePreset.RadiusMeters + 0.03f);
                    return;
                }

                takeoffPos = mainPlayer.Transform.position + flatFwd * desiredFwdDist + Vector3.up * (_activePreset.RadiusMeters + 0.05f);
                return;
            }

            // Classic mid-air launch fallback
            Vector3 desiredSpawn = headPos + flatFwd * 1.6f + Vector3.up * 0.35f;
            Vector3 toSpawn = desiredSpawn - headPos;
            float spawnDist = toSpawn.magnitude;
            if (spawnDist > 0.05f && Physics.SphereCast(headPos, clearRadius, toSpawn / spawnDist, out RaycastHit hit, spawnDist, worldMask, QueryTriggerInteraction.Ignore))
            {
                if (hit.distance < 0.55f)
                {
                    Vector3 overhead = headPos + Vector3.up * 0.45f;
                    if (Physics.SphereCast(headPos, clearRadius, Vector3.up, out RaycastHit upHit, 0.45f, worldMask, QueryTriggerInteraction.Ignore))
                        desiredSpawn = headPos + Vector3.up * Mathf.Clamp(upHit.distance - clearRadius - 0.02f, 0.12f, 0.45f);
                    else
                        desiredSpawn = overhead;
                }
                else
                {
                    desiredSpawn = headPos + (toSpawn / spawnDist) * Mathf.Clamp(hit.distance - clearRadius - 0.05f, 0.25f, spawnDist);
                }
            }
            takeoffPos = desiredSpawn;
        }

        private void UpdateDeploySequence(Player currentPlayer)
        {
            // Instant 0ms combat abort if PMC takes damage, dies, or redeploys mid-deploy!
            if (_pendingDamageExit || currentPlayer == null || currentPlayer != _activePlayer ||
                currentPlayer.HealthController == null || !currentPlayer.HealthController.IsAlive)
            {
                AbortDeploy(_pendingExitReason ?? "PMC took damage or died during deploy");
                return;
            }

            // Tap F7 again mid-deploy to skip straight into live FPV flight
            if (Input.GetKeyDown(FpvConfig.ToggleDroneHotkey.Value))
            {
                EnterLiveFlightFromDeploy(currentPlayer, _deployTargetPos, _deployYaw, withVtxLock: true);
                return;
            }

            float dt = Time.unscaledDeltaTime;
            _deployTimer += dt;

            // Animate quadcopter lowering from operator hands onto ground pad + spooling props
            float placeU = Mathf.Clamp01(_deployTimer / DeployPlaceDuration);
            float easeOut = 1f - (1f - placeU) * (1f - placeU);
            Vector3 arcPos = Vector3.Lerp(_deployStartPos, _deployTargetPos, easeOut) + Vector3.up * (Mathf.Sin(placeU * Mathf.PI) * 0.09f);
            float pitchTilt = Mathf.Lerp(14f, 0f, easeOut);
            _physics?.SetDeployPlacement(arcPos, Quaternion.Euler(pitchTilt, _deployYaw, 0f), placeU, dt);

            if (_deployPhase == DeployPhase.PlacingDrone && _deployTimer >= DeployPlaceDuration)
            {
                _deployPhase = DeployPhase.PullingGoggles;
                if (!_deployClickPlayed)
                {
                    _deployClickPlayed = true;
                    _physics?.PlayGogglesClick();
                }
            }

            if (_deployPhase == DeployPhase.PullingGoggles && _deployTimer >= (DeployPlaceDuration + DeployGogglesDuration))
            {
                EnterLiveFlightFromDeploy(currentPlayer, _deployTargetPos, _deployYaw, withVtxLock: true);
            }
        }

        private void AbortDeploy(string reason)
        {
            _deployPhase = DeployPhase.None;
            _deployTimer = 0f;
            _pendingDamageExit = false;
            _pendingExitReason = null;
            _vtxLockTimer = 0f;
            _exitLiftTimer = 0f;

            Player restorePlayer = ResolveCurrentMainPlayer() ?? _activePlayer;
            _activePlayer = null;

            UnhookPlayerHealthEvents();
            _physics?.Dispose();
            _physics = null;
            _operatorProps?.SetVisible(false);

            try
            {
                if (restorePlayer != null)
                {
                    restorePlayer.PointOfView = EPointOfView.FirstPerson;
                    restorePlayer.EnableSprint(true);
                }
            }
            catch { }

            try
            {
                GamePlayerOwner.RemoveIgnoreInputCommands(BlockedCommands);
                GamePlayerOwner.SetIgnoreInput(false);
            }
            catch { }

            _lodStateSaved = false;
            _camLodBiasCtrl = null;
            Plugin.Log?.LogInfo($"[FpvDrone] Deploy aborted ({reason}).");
        }

        private void EnterLiveFlightFromDeploy(Player mainPlayer, Vector3 takeoffPos, float initialYaw, bool withVtxLock)
        {
            var camMgr = CameraManager.Instance;
            if (!CameraManager.Exist || camMgr == null || camMgr.Camera == null || mainPlayer == null || _physics == null)
            {
                AbortDeploy("Camera or player unavailable at flight handoff");
                return;
            }

            _deployPhase = DeployPhase.None;
            _deployTimer = 0f;
            _vtxLockTimer = withVtxLock ? VtxLockDuration : 0f;

            // Lock quad cleanly onto exact takeoff pad before physics begins
            _physics.SetDeployPlacement(takeoffPos, Quaternion.Euler(0f, initialYaw, 0f), 1.0f, 0.016f);

            // Switch PMC to ThirdPerson & equip 3D FPV Goggles + RC Transmitter onto crouched PMC!
            mainPlayer.PointOfView = EPointOfView.ThirdPerson;
            if (FpvConfig.ShowOperatorGogglesAndRadio.Value)
            {
                _operatorProps?.EnsureBuilt();
                _operatorProps?.SetVisible(true);
                _operatorProps?.UpdateTransform(mainPlayer);
            }

            // Poll hardware immediately so physical 3-pos radio switch syncs on frame 0!
            _hidInput.PollHardwareNow();
            if (_hidInput.TryGetPhysicalFlightModeSwitch(out FlightMode physMode))
            {
                _physics.Mode = physMode;
            }
            else if (FpvConfig.RememberFlightMode.Value)
            {
                _physics.Mode = FpvConfig.SavedFlightMode.Value;
            }
            else
            {
                _physics.Mode = _activePreset.StartMode;
            }
            _physics.SyncAttitudeOnModeChange();

            _batteryMax = _activePreset.BatteryDurationSeconds;
            _batteryRemaining = _batteryMax;
            _mahConsumed = 0f;
            _liveAmps = _activePreset.HoverAmps;
            _packVoltage = _activePreset.FullVoltage;
            _cellVoltage = _activePreset.FullVoltage / Mathf.Max(1, _activePreset.CellCount);
            _batterySagFactor = 1.0f;

            Vector3 headPos = mainPlayer.CameraPosition != null
                ? mainPlayer.CameraPosition.position
                : mainPlayer.Transform.position + Vector3.up * 1.55f;

            _flightTime = 0f;
            _rssiPercent = 100f;
            _elrsLq = 99;
            _elrsDbm = -48;
            _isOccludedByWall = false;
            _distanceMeters = Vector3.Distance(headPos, takeoffPos);
            _homeBearingDeg = (initialYaw + 180f) % 360f;
            _isStaticFade = false;
            _staticFadeIsDetonation = false;
            _staticFadeIsShotDown = false;
            _staticFadeTimer = 0f;
            _droneDamageHits = 0;
            _droneMaxHits = _activePreset.Id == DronePresetId.Whoop3_Cqb
                ? 1
                : Mathf.Clamp(FpvConfig.DroneArmorHits.Value, 1, 6);
            _shotDownSpiralTimer = 0f;
            _aaGlitchIntensity = 0f;
            _underAaFireUntil = 0f;
            _botAntiAir?.Reset();
            _dronesLaunchedThisRaid++;
            _lastEarsOnDrone = FpvConfig.OperatorEarsOnDrone.Value;

            // Start drone camera in clean DAY optical mode (suppressing PMC NVG/Thermal if worn)
            ApplyBellyCamImaging(BellyCamImagingMode.Day);

            // Apply FPV camera + LOD boost + PerfectCulling + Terrain LOD sync immediately on launch
            BoostActiveTerrainsForDrone();
            ApplyDroneCameraTransformAndCulling(camMgr);
            MarkPerfectCullingDirty(camMgr.Camera);

            // Route EFT audio listener
            ApplyAudioListener(_lastEarsOnDrone ? _physics.DroneTransform : mainPlayer.CameraPosition);

            IsFlying = true;
            Plugin.Log?.LogInfo($"[FpvDrone] Launched {_activePreset.Callsign} ({_physics.Mode}, groundTakeoff={FpvConfig.GroundTakeoffEnabled.Value}, {_bombsRemaining}x {_activePreset.BombType}, armed={_kamikazeArmed}, mass={_physics.CurrentMassKg:F2}kg, hid={(_hidInput.IsHidConnected ? _hidInput.BackendLabel : "KB+M")}).");
        }

        private void UpdateBatteryElectrical(float dt, float throttle)
        {
            float hoverThr = Mathf.Max(0.10f, _physics.NaturalHoverThrottle);
            float amps;
            if (throttle <= hoverThr)
            {
                float t = throttle / hoverThr;
                amps = Mathf.Lerp(_activePreset.HoverAmps * 0.25f, _activePreset.HoverAmps, t);
            }
            else
            {
                float t = (throttle - hoverThr) / Mathf.Max(0.05f, 1f - hoverThr);
                amps = Mathf.Lerp(_activePreset.HoverAmps, _activePreset.WotAmps, t * t * 0.7f + t * 0.3f);
            }

            _liveAmps = Mathf.Lerp(_liveAmps, amps, 1f - Mathf.Exp(-8f * dt));
            _mahConsumed += _liveAmps * (dt / 3.6f);

            float drainMultiplier = Mathf.Clamp(_liveAmps / Mathf.Max(1f, _activePreset.HoverAmps), 0.35f, 3.2f);
            _batteryRemaining -= dt * drainMultiplier;

            float frac = _batteryMax > 0.01f ? Mathf.Clamp01(_batteryRemaining / _batteryMax) : 0f;
            float openCircuitV = Mathf.Lerp(_activePreset.EmptyVoltage, _activePreset.FullVoltage, frac);
            float sagVolts = (_liveAmps / Mathf.Max(10f, _activePreset.WotAmps)) * (0.35f * _activePreset.CellCount);
            _packVoltage = Mathf.Max(_activePreset.EmptyVoltage - 0.8f, openCircuitV - sagVolts);
            _cellVoltage = _packVoltage / Mathf.Max(1, _activePreset.CellCount);
            _batterySagFactor = Mathf.Lerp(0.84f, 1.0f, Mathf.Clamp01((_packVoltage - _activePreset.EmptyVoltage) / Mathf.Max(0.5f, _activePreset.FullVoltage - _activePreset.EmptyVoltage)));
        }

        private void TryDropBomb(Player mainPlayer)
        {
            if (_bombsRemaining <= 0 || _physics == null || mainPlayer == null)
                return;

            _bombsRemaining--;
            _physics.SetBombsRemaining(_bombsRemaining);
            _physics.PlayBombDropFeedback();
            Vector3 dropPos = _physics.Position + Vector3.down * 0.25f;
            FpvMunitions.SpawnDroppedBomb(_gameWorld, mainPlayer, dropPos, _physics.Velocity, _activePreset.BombType, _activePreset.BombPowerMult);
            Plugin.Log?.LogInfo($"[FpvDrone] Dropped {_activePreset.BombType} ({_bombsRemaining}/{_bombsMax} remaining, mass={_physics.CurrentMassKg:F2}kg).");
        }

        private void OnAntiAirNearMiss(Vector3 fromPos)
        {
            if (_isStaticFade || _physics == null)
                return;

            _underAaFireUntil = Time.unscaledTime + 1.35f;
            _aaGlitchIntensity = Mathf.Clamp01(_aaGlitchIntensity + 0.42f);
            _physics.PlayBulletSnapFeedback();
        }

        private void OnAntiAirDirectHit(Vector3 fromPos)
        {
            if (_isStaticFade || _physics == null || _shotDownSpiralTimer > 0f)
                return;

            _droneDamageHits++;
            _underAaFireUntil = Time.unscaledTime + 2.2f;
            bool fatal = _droneDamageHits >= _droneMaxHits;
            _aaGlitchIntensity = fatal ? 1.0f : 0.85f;
            _physics.ApplyAntiAirHit(fromPos, fatal);

            if (fatal)
            {
                _shotDownSpiralTimer = 0.48f;
                ShowToast("MOTOR KILLED — LOSING CONTROL!", 0.9f, true);
                Plugin.Log?.LogInfo($"[FpvDrone] SHOT DOWN by bot anti-air fire ({_droneDamageHits}/{_droneMaxHits} hits)!");
            }
            else
            {
                ShowToast($"PROP HIT! ({_droneDamageHits}/{_droneMaxHits})", 1.5f, true);
                Plugin.Log?.LogInfo($"[FpvDrone] Damaged by bot anti-air fire ({_droneDamageHits}/{_droneMaxHits} hits).");
            }
        }

        private void TriggerKamikaze(Player mainPlayer, Vector3 pos, Vector3 normal, string cause)
        {
            if (_isStaticFade || _isUavBda)
                return;

            string safeCause = string.IsNullOrEmpty(cause) ? "IMPACT" : cause;
            Plugin.Log?.LogInfo($"[FpvDrone] Kamikaze impact: {safeCause}!");

            // Snapshot alive bots near impact BEFORE detonation so Recon UAV BDA displays exact live KIA confirmations!
            CaptureBdaBlastZoneBots(pos, 24f);

            _physics?.MuteAudio();
            FpvMunitions.TriggerKamikazeExplosion(
                _gameWorld,
                mainPlayer,
                pos,
                normal,
                _activePreset.BombType,
                _activePreset.KamikazePowerMult,
                _activePreset.KamikazeRadiusMult);

            if (FpvConfig.EnableUavBdaCam.Value)
            {
                StartUavBda(pos);
            }
            else
            {
                StartStaticFade(FpvConfig.StaticFadeAfterDetonateSeconds.Value, isDetonation: true, isShotDown: false);
            }
        }

        private void CaptureBdaBlastZoneBots(Vector3 impactPos, float radiusMeters)
        {
            _bdaTrackedBots.Clear();
            _bdaConfirmedKills = 0;
            _bdaTargetsInZone = 0;

            try
            {
                if (!Singleton<IBotGame>.Instantiated)
                    return;

                BotsController bc = Singleton<IBotGame>.Instance?.BotsController;
                if (bc?.Bots?.BotOwners == null)
                    return;

                float rSqr = radiusMeters * radiusMeters;
                foreach (BotOwner bot in bc.Bots.BotOwners)
                {
                    if (bot == null || bot.IsDead || bot.BotState != EBotState.Active)
                        continue;
                    if ((bot.Position - impactPos).sqrMagnitude <= rSqr)
                    {
                        _bdaTrackedBots.Add(bot);
                    }
                }
                _bdaTargetsInZone = _bdaTrackedBots.Count;
            }
            catch { }
        }

        private void RefreshBdaKillCount()
        {
            if (_bdaTrackedBots.Count == 0)
                return;

            int kia = 0;
            for (int i = 0; i < _bdaTrackedBots.Count; i++)
            {
                BotOwner b = _bdaTrackedBots[i];
                if (b == null || b.IsDead || b.HealthController == null || !b.HealthController.IsAlive)
                {
                    kia++;
                }
            }
            _bdaConfirmedKills = kia;
        }

        private void TryPlaceReconPing()
        {
            if (FpvConfig.ReconPingDurationSeconds.Value <= 0.5f)
                return;
            if (!CameraManager.Exist || CameraManager.Instance?.Camera == null)
                return;

            Camera cam = CameraManager.Instance.Camera;
            Ray ray = new Ray(cam.transform.position + cam.transform.forward * 0.45f, cam.transform.forward);
            int botMask = (int)LayersMaskController.PlayerMask | (int)LayersMaskController.HitColliderMask;
            int worldMask = (int)LayersMaskController.HighPolyWithTerrainNoGrassMask;

            bool hitBot = false;
            Vector3 markPos;
            if (Physics.Raycast(ray, out RaycastHit botHit, 450f, botMask, QueryTriggerInteraction.Collide))
            {
                markPos = botHit.point + Vector3.up * 0.35f;
                hitBot = true;
            }
            else if (Physics.Raycast(ray, out RaycastHit worldHit, 450f, worldMask, QueryTriggerInteraction.Ignore))
            {
                markPos = worldHit.point + Vector3.up * 0.35f;
            }
            else
            {
                return;
            }

            _hasReconPing = true;
            _reconPingWorldPos = markPos;
            _reconPingHitBot = hitBot;
            _reconPingExpireTime = Time.unscaledTime + FpvConfig.ReconPingDurationSeconds.Value;
            _physics?.PlayArmChirp(true);
            float dist = Vector3.Distance(cam.transform.position, markPos);
            ShowToast(hitBot ? $"HOSTILE MARKED ({dist:F0}M)" : $"RECON PING ({dist:F0}M)", 1.5f, hitBot);
        }

        private void StartUavBda(Vector3 impactPos)
        {
            _isUavBda = true;
            _isStaticFade = false;
            _bdaTimer = 0f;
            _bdaDuration = Mathf.Clamp(FpvConfig.UavBdaDurationSeconds.Value, 1.5f, 12.0f) + BdaCutFlashDuration;
            _bdaTargetPos = impactPos;
            _bdaCurrentFov = Mathf.Clamp(FpvConfig.UavBdaFovDegrees.Value, 20f, 75f);
            _bdaImagingApplied = false;
            _botAntiAir?.ReleaseAllTriggers();
            _physics?.MuteAudio();

            // Check ceiling height so indoor kamikaze hits (Factory/Interchange/Labs) stay cleanly inside the room
            int worldMask = (int)LayersMaskController.HighPolyWithTerrainNoGrassMask;
            float desiredAlt = Mathf.Clamp(FpvConfig.UavBdaAltitudeMeters.Value, 18f, 110f);
            Vector3 probeOrigin = impactPos + Vector3.up * 1.2f;
            if (Physics.Raycast(probeOrigin, Vector3.up, out RaycastHit ceilHit, desiredAlt + 3f, worldMask, QueryTriggerInteraction.Ignore))
            {
                _bdaOrbitHeight = Mathf.Clamp(ceilHit.distance - 1.4f, 4.5f, desiredAlt);
                _bdaOrbitRadius = Mathf.Clamp(_bdaOrbitHeight * 0.65f, 3.5f, 26f);
            }
            else
            {
                _bdaOrbitHeight = desiredAlt;
                _bdaOrbitRadius = Mathf.Clamp(desiredAlt * 0.48f, 14f, 44f);
            }

            _bdaOrbitAngle = (_physics != null ? _physics.YawDeg + 145f : UnityEngine.Random.Range(0f, 360f)) % 360f;
            ComputeUavBdaPose();
            Plugin.Log?.LogInfo($"[FpvDrone] Recon UAV BDA feed active ({_bdaDuration - BdaCutFlashDuration:F1}s, alt={_bdaOrbitHeight:F1}m, radius={_bdaOrbitRadius:F1}m).");
        }

        private void ComputeUavBdaPose()
        {
            int worldMask = (int)LayersMaskController.HighPolyWithTerrainNoGrassMask;
            float rad = _bdaOrbitAngle * Mathf.Deg2Rad;
            Vector3 desiredOffset = new Vector3(Mathf.Sin(rad) * _bdaOrbitRadius, _bdaOrbitHeight, Mathf.Cos(rad) * _bdaOrbitRadius);
            Vector3 anchor = _bdaTargetPos + Vector3.up * 1.2f;
            Vector3 desiredPos = anchor + desiredOffset;

            // Pull camera forward if a wall/pillar/beam sits between the impact crater and the loiter orbit
            Vector3 dir = desiredPos - anchor;
            float dist = dir.magnitude;
            if (dist > 1.0f && Physics.SphereCast(anchor, 0.35f, dir / dist, out RaycastHit hit, dist, worldMask, QueryTriggerInteraction.Ignore))
            {
                desiredPos = anchor + (dir / dist) * Mathf.Max(2.5f, hit.distance - 0.6f);
            }

            // Subtle military gimbal stabilization micro-drift
            float t = _bdaTimer;
            Vector3 aimTarget = _bdaTargetPos + new Vector3(
                Mathf.Sin(t * 1.15f) * 0.35f,
                0.7f + Mathf.Cos(t * 0.85f) * 0.18f,
                Mathf.Cos(t * 1.35f) * 0.35f);

            _bdaCamPos = desiredPos;
            Vector3 lookVec = aimTarget - _bdaCamPos;
            _bdaCamRot = lookVec.sqrMagnitude > 0.01f
                ? Quaternion.LookRotation(lookVec.normalized, Vector3.up)
                : Quaternion.Euler(70f, _bdaOrbitAngle + 180f, 0f);
        }

        private void UpdateUavBda(Player currentPlayer)
        {
            // Pressing F7 skips BDA & immediately queues next drone
            if (Input.GetKeyDown(FpvConfig.ToggleDroneHotkey.Value))
            {
                ExitDrone("Operator skipped UAV BDA -> queuing next drone", skipVisorAnim: true);
                _launchQueued = true;
                ShowToast("LAUNCHING NEXT DRONE...", 1.0f, false);
                return;
            }

            // Pressing Space or Escape exits BDA early back to PMC
            if (Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Escape))
            {
                ExitDrone("Operator exited UAV BDA feed");
                return;
            }

            // Live imaging mode flip (C = DAY EO / THERMAL WHOT / NVG) + mouse scroll telephoto zoom!
            if (_bdaTimer >= BdaCutFlashDuration)
            {
                if (!_bdaImagingApplied)
                {
                    _bdaImagingApplied = true;
                    ApplyBellyCamImaging(FpvConfig.UavBdaStartImagingMode.Value);
                    if (CameraManager.Exist && CameraManager.Instance != null && CameraManager.Instance.Camera != null)
                    {
                        MarkPerfectCullingDirty(CameraManager.Instance.Camera);
                    }
                }

                if (Input.GetKeyDown(FpvConfig.KeyBellyCamImaging.Value))
                {
                    ApplyBellyCamImaging(NextImagingMode(_imagingMode));
                }

                if (FpvConfig.KeyReconPing.Value != KeyCode.None && Input.GetKeyDown(FpvConfig.KeyReconPing.Value))
                {
                    TryPlaceReconPing();
                }

                float scroll = Input.mouseScrollDelta.y;
                if (Mathf.Abs(scroll) > 0.01f)
                {
                    _bdaCurrentFov = Mathf.Clamp(_bdaCurrentFov - scroll * 4.5f, 18f, 75f);
                }
            }

            RefreshBdaKillCount();
            float dt = Time.unscaledDeltaTime;
            _bdaTimer += dt;
            _bdaOrbitAngle = (_bdaOrbitAngle + 14.0f * dt) % 360f;
            ComputeUavBdaPose();

            if (CameraManager.Exist && CameraManager.Instance != null)
            {
                ApplyDroneCameraTransformAndCulling(CameraManager.Instance);
            }

            if (_bdaTimer >= _bdaDuration)
            {
                ExitDrone("Recon UAV BDA confirmation complete");
            }
        }

        private void StartStaticFade(float duration, bool isDetonation, bool isShotDown = false)
        {
            _isStaticFade = true;
            _staticFadeIsDetonation = isDetonation;
            _staticFadeIsShotDown = isShotDown;
            _staticFadeTimer = 0f;
            _staticFadeDuration = Mathf.Max(0.2f, duration);
            _physics?.MuteAudio();
            _botAntiAir?.ReleaseAllTriggers();
        }

        private void UpdateSignalAndDistance(Player mainPlayer)
        {
            if (mainPlayer == null || _physics == null)
                return;

            Vector3 pmcPos = mainPlayer.CameraPosition != null
                ? mainPlayer.CameraPosition.position
                : mainPlayer.Transform.position + Vector3.up * 1.5f;

            Vector3 dronePos = _physics.Position;
            Vector3 toHome = pmcPos - dronePos;
            _distanceMeters = toHome.magnitude;

            Vector3 flatHome = new Vector3(toHome.x, 0f, toHome.z);
            if (flatHome.sqrMagnitude > 0.25f)
            {
                _homeBearingDeg = (Mathf.Atan2(flatHome.x, flatHome.z) * Mathf.Rad2Deg + 360f) % 360f;
            }

            float maxRange = Mathf.Max(50f, FpvConfig.MaxSignalRangeMeters.Value);
            float distFrac = Mathf.Clamp01(_distanceMeters / maxRange);
            float baseRssi = Mathf.Lerp(99f, 18f, distFrac * distFrac);

            int worldMask = (int)LayersMaskController.HighPolyWithTerrainNoGrassMask;
            _isOccludedByWall = Physics.Linecast(pmcPos, dronePos, worldMask, QueryTriggerInteraction.Ignore);
            if (_isOccludedByWall)
            {
                baseRssi -= 26f;
            }

            _rssiPercent = Mathf.Clamp(baseRssi, 4f, 100f);
            _elrsLq = Mathf.Clamp(Mathf.RoundToInt(_rssiPercent), 10, 99);
            _elrsDbm = Mathf.RoundToInt(Mathf.Lerp(-108f, -46f, Mathf.Clamp01(_rssiPercent / 100f)));
        }

        private void PulseBotHearing(Player mainPlayer)
        {
            if (mainPlayer == null || _physics == null)
                return;

            if (Singleton<GlobalEventDispatcher>.Instantiated)
            {
                float power = Mathf.Lerp(12f, 45f, _hidInput.Throttle);
                Singleton<GlobalEventDispatcher>.Instance?.PlaySound(mainPlayer, _physics.Position, power, AISoundType.step);
            }
        }

        private void CapturePmcImagingState(CameraManager camMgr)
        {
            _savedImagingCaptured = false;
            if (camMgr == null)
                return;

            try
            {
                global::ThermalVision tv = camMgr.ThermalVision;
                if (tv != null)
                {
                    _savedTvOn = tv.On;
                    _savedTvNoisy = tv.IsNoisy;
                    _savedTvFpsStuck = tv.IsFpsStuck;
                    _savedTvMotionBlur = tv.IsMotionBlurred;
                    _savedTvGlitch = tv.IsGlitch;
                    _savedTvPixelated = tv.IsPixelated;
                    if (tv.ThermalVisionUtilities != null)
                        _savedTvPalette = tv.ThermalVisionUtilities.CurrentRampPalette;
                    _savedTvMaskEnabled = tv.TextureMask != null && tv.TextureMask.enabled;
                }

                BSG.CameraEffects.NightVision nv = camMgr.NightVision;
                if (nv != null)
                {
                    _savedNvOn = nv.On;
                    _savedNvMaskEnabled = nv.TextureMask != null && nv.TextureMask.enabled;
                }

                _savedImagingCaptured = true;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"Capture PMC Thermal/NVG state warning: {ex.Message}");
            }
        }

        private void ApplyBellyCamImaging(BellyCamImagingMode mode)
        {
            _imagingMode = mode;
            _imagingUsingFallback = false;

            if (!CameraManager.Exist || CameraManager.Instance == null)
            {
                _imagingUsingFallback = mode != BellyCamImagingMode.Day;
                return;
            }

            var camMgr = CameraManager.Instance;
            try
            {
                global::ThermalVision tv = camMgr.ThermalVision;
                BSG.CameraEffects.NightVision nv = camMgr.NightVision;

                if (mode == BellyCamImagingMode.Day)
                {
                    if (tv != null) tv.On = false;
                    if (nv != null) nv.On = false;
                }
                else if (mode == BellyCamImagingMode.ThermalWhot)
                {
                    if (nv != null) nv.On = false;
                    if (tv != null)
                    {
                        tv.IsFpsStuck = false;
                        tv.IsGlitch = false;
                        tv.IsPixelated = false;
                        tv.IsMotionBlurred = false;
                        tv.IsNoisy = true;
                        if (tv.ThermalVisionUtilities != null)
                        {
                            tv.ThermalVisionUtilities.CurrentRampPalette = ThermalVisionComponent.SelectablePalette.WhiteHot;
                        }
                        tv.On = true;
                        tv.SetMaterialProperties();
                    }
                    else
                    {
                        _imagingUsingFallback = true;
                    }
                }
                else if (mode == BellyCamImagingMode.Nvg)
                {
                    if (tv != null) tv.On = false;
                    if (nv != null)
                    {
                        nv.On = true;
                        nv.ApplySettings();
                    }
                    else
                    {
                        _imagingUsingFallback = true;
                    }
                }

                SuppressGoggleMasks(camMgr);
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"Belly-Cam imaging ({mode}) warning: {ex.Message}");
                _imagingUsingFallback = mode != BellyCamImagingMode.Day;
            }
        }

        private static void SuppressGoggleMasks(CameraManager camMgr)
        {
            if (camMgr == null) return;
            try
            {
                if (camMgr.ThermalVision != null && camMgr.ThermalVision.TextureMask != null && camMgr.ThermalVision.TextureMask.enabled)
                    camMgr.ThermalVision.TextureMask.enabled = false;
                if (camMgr.NightVision != null && camMgr.NightVision.TextureMask != null && camMgr.NightVision.TextureMask.enabled)
                    camMgr.NightVision.TextureMask.enabled = false;
            }
            catch { }
        }

        private void RestorePmcImagingState()
        {
            _imagingMode = BellyCamImagingMode.Day;
            _imagingUsingFallback = false;

            if (!_savedImagingCaptured)
                return;

            _savedImagingCaptured = false;
            try
            {
                if (!CameraManager.Exist || CameraManager.Instance == null)
                    return;

                var camMgr = CameraManager.Instance;
                global::ThermalVision tv = camMgr.ThermalVision;
                if (tv != null)
                {
                    tv.IsNoisy = _savedTvNoisy;
                    tv.IsFpsStuck = _savedTvFpsStuck;
                    tv.IsMotionBlurred = _savedTvMotionBlur;
                    tv.IsGlitch = _savedTvGlitch;
                    tv.IsPixelated = _savedTvPixelated;
                    if (tv.ThermalVisionUtilities != null)
                        tv.ThermalVisionUtilities.CurrentRampPalette = _savedTvPalette;
                    tv.On = _savedTvOn;
                    tv.SetMaterialProperties();
                    if (tv.TextureMask != null)
                        tv.TextureMask.enabled = _savedTvMaskEnabled;
                }

                BSG.CameraEffects.NightVision nv = camMgr.NightVision;
                if (nv != null)
                {
                    nv.On = _savedNvOn;
                    nv.ApplySettings();
                    if (nv.TextureMask != null)
                        nv.TextureMask.enabled = _savedNvMaskEnabled;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"Restore PMC Thermal/NVG state warning: {ex.Message}");
            }
        }

        private static FlightMode NextFlightMode(FlightMode current)
        {
            switch (current)
            {
                case FlightMode.Angle: return FlightMode.Horizon;
                case FlightMode.Horizon: return FlightMode.Acro;
                default: return FlightMode.Angle;
            }
        }

        private static BellyCamImagingMode NextImagingMode(BellyCamImagingMode current)
        {
            switch (current)
            {
                case BellyCamImagingMode.Day: return BellyCamImagingMode.ThermalWhot;
                case BellyCamImagingMode.ThermalWhot: return BellyCamImagingMode.Nvg;
                default: return BellyCamImagingMode.Day;
            }
        }

        private void ApplyAudioListener(Transform target)
        {
            try
            {
                if (Singleton<AudioListenerConsistencyManager>.Instantiated)
                {
                    if (target != null)
                        Singleton<AudioListenerConsistencyManager>.Instance?.Follow(target);
                    else
                        Singleton<AudioListenerConsistencyManager>.Instance?.Reset();
                }

                if (target != null)
                {
                    _gameWorld?.AudioSourceCulling?.SetListenerTransform(target);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"Audio listener routing warning: {ex.Message}");
            }
        }

        private void HookPlayerHealthEvents(Player player)
        {
            UnhookPlayerHealthEvents();
            if (player == null || player.ActiveHealthController == null)
                return;

            player.ActiveHealthController.ApplyDamageEvent += OnPlayerDamaged;
            player.ActiveHealthController.DiedEvent += OnPlayerDied;
            _hookedPlayer = player;
            _eventsHooked = true;
        }

        private void UnhookPlayerHealthEvents()
        {
            if (!_eventsHooked)
                return;

            try
            {
                if (_hookedPlayer != null && _hookedPlayer.ActiveHealthController != null)
                {
                    _hookedPlayer.ActiveHealthController.ApplyDamageEvent -= OnPlayerDamaged;
                    _hookedPlayer.ActiveHealthController.DiedEvent -= OnPlayerDied;
                }
            }
            catch { }

            _hookedPlayer = null;
            _eventsHooked = false;
        }

        private void OnPlayerDamaged(EBodyPart bodyPart, float damage, DamageInfo damageInfo)
        {
            if ((IsFlying || _deployPhase != DeployPhase.None) && FpvConfig.ExitOnPlayerDamage.Value && damage > 0.5f)
            {
                // Defer teardown to main Update() tick instead of mutating camera/input mid-ApplyDamageEvent
                _pendingExitReason = "PMC took damage";
                _pendingDamageExit = true;
            }
        }

        private void OnPlayerDied(EDamageType damageType)
        {
            if (IsFlying || _deployPhase != DeployPhase.None)
            {
                _pendingExitReason = "PMC died";
                _pendingDamageExit = true;
            }
        }

        public void ExitDrone(string reason, bool skipVisorAnim = false)
        {
            if (!IsFlying || _exitingGuard)
                return;

            _exitingGuard = true;
            try
            {
                // 1. Immediately re-enable PlayerCameraController.LateUpdate
                IsFlying = false;
                _deployPhase = DeployPhase.None;
                _deployTimer = 0f;
                _vtxLockTimer = 0f;
                _pendingDamageExit = false;
                _pendingExitReason = null;
                _isStaticFade = false;
                _isUavBda = false;
                _bdaTimer = 0f;
                _bdaImagingApplied = false;
                _staticFadeIsDetonation = false;
                _staticFadeIsShotDown = false;
                _shotDownSpiralTimer = 0f;
                _aaGlitchIntensity = 0f;
                _underAaFireUntil = 0f;
                _botAntiAir?.Reset();
                _operatorProps?.SetVisible(false);
                ReleaseAllOrbitDroneWake();

                // Purely visual 0.22s goggles flip-up wipe on normal exit (0ms skipped on combat/damage exit!)
                if (!skipVisorAnim && FpvConfig.EnableDeployAnimation.Value)
                {
                    _exitLiftTimer = ExitLiftDuration;
                }
                else
                {
                    _exitLiftTimer = 0f;
                }

                Player restorePlayer = ResolveCurrentMainPlayer() ?? _activePlayer;
                _activePlayer = null;

                // 2. Unhook health events & dispose drone entity/audio
                UnhookPlayerHealthEvents();

                try
                {
                    _physics?.Dispose();
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning($"Physics dispose warning: {ex.Message}");
                }
                _physics = null;

                // 3. Restore PMC Thermal/NVG imaging state (isolated block!)
                RestorePmcImagingState();

                // 4. Restore PMC POV & Sprint (guarded independently so death/teardown never blocks camera/input restore)
                try
                {
                    if (restorePlayer != null)
                    {
                        restorePlayer.PointOfView = EPointOfView.FirstPerson;
                        restorePlayer.EnableSprint(true);
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning($"POV/Sprint restore warning: {ex.Message}");
                }

                // 5. Restore Camera position, FOV, nearClipPlane, occlusion culling & PerfectCulling observe position
                HasCullingObservePos = false;
                Camera cam = null;
                try
                {
                    var camMgr = CameraManager.Instance;
                    cam = (CameraManager.Exist && camMgr != null) ? camMgr.Camera : null;

                    if (cam != null)
                    {
                        cam.useOcclusionCulling = _savedUseOcclusionCulling;
                        if (restorePlayer != null && restorePlayer.CameraPosition != null)
                        {
                            cam.transform.SetPositionAndRotation(restorePlayer.CameraPosition.position, restorePlayer.CameraPosition.rotation);
                            var allPcc = Koenigz.PerfectCulling.PerfectCullingCamera.AllCameras;
                            if (allPcc != null)
                            {
                                Vector3 pmcCamPos = restorePlayer.CameraPosition.position;
                                for (int i = 0; i < allPcc.Count; i++)
                                {
                                    var pcc = allPcc[i];
                                    if (pcc != null && pcc.gameObject == cam.gameObject)
                                    {
                                        pcc.ObservePosition = pmcCamPos;
                                        pcc.SetDirty();
                                    }
                                }
                            }
                        }
                        cam.fieldOfView = _savedCamFov > 10f ? _savedCamFov : (_savedManagerFov > 10f ? _savedManagerFov : 75f);
                        cam.nearClipPlane = _savedNearClip > 0.001f ? _savedNearClip : 0.03f;
                        if (camMgr != null && _savedManagerFov > 10f)
                        {
                            camMgr.Fov = _savedManagerFov;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning($"Camera restore warning: {ex.Message}");
                }

                // 5b. Guaranteed Restore of LOD Bias, Shadow Distance, Far Clip, Terrain LOD & CameraLodBiasController
                RestoreActiveTerrains();
                try
                {
                    if (_lodStateSaved)
                    {
                        QualitySettings.lodBias = _savedLodBias > 0.1f ? _savedLodBias : 2.0f;
                        QualitySettings.shadowDistance = _savedShadowDist > 1f ? _savedShadowDist : 50f;
                        if (cam != null && _savedFarClip > 50f)
                        {
                            cam.farClipPlane = _savedFarClip;
                        }
                        if (_camLodBiasCtrl != null)
                        {
                            _camLodBiasCtrl.enabled = _savedLodBiasCtrlEnabled;
                        }
                        _lodStateSaved = false;
                        _camLodBiasCtrl = null;
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning($"LOD/culling restore warning: {ex.Message}");
                }

                // 6. Restore EFT AudioListener to main camera (or Reset if camera destroyed)
                Transform restoreListener = cam != null ? cam.transform : restorePlayer?.CameraPosition;
                ApplyAudioListener(restoreListener);

                // 7. Always unlock PMC input commands & input gate
                try
                {
                    GamePlayerOwner.RemoveIgnoreInputCommands(BlockedCommands);
                    GamePlayerOwner.SetIgnoreInput(false);
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning($"Input restore warning: {ex.Message}");
                }

                _nextAllowedLaunchTime = Time.unscaledTime + FpvConfig.DroneCooldownSeconds.Value;
                Plugin.Log?.LogInfo($"[FpvDrone] Exited ({reason}).");
            }
            finally
            {
                _exitingGuard = false;
            }
        }

        private void BoostActiveTerrainsForDrone()
        {
            if (!FpvConfig.FollowDroneLodBoost.Value)
                return;

            try
            {
                RestoreActiveTerrains();
                Terrain[] terrains = Terrain.activeTerrains;
                if (terrains == null || terrains.Length == 0)
                    return;

                _savedTerrains = new SavedTerrainLod[terrains.Length];
                for (int i = 0; i < terrains.Length; i++)
                {
                    Terrain t = terrains[i];
                    if (t == null) continue;
                    _savedTerrains[i] = new SavedTerrainLod
                    {
                        Terrain = t,
                        TreeBillboardStart = t.treeBillboardDistance,
                        DetailObjectDistance = t.detailObjectDistance,
                        HeightmapPixelError = t.heightmapPixelError
                    };
                    t.treeBillboardDistance = Mathf.Max(t.treeBillboardDistance, 125f);
                    t.heightmapPixelError = Mathf.Min(t.heightmapPixelError, 8f);
                }
            }
            catch { }
        }

        private static void EnsureOrbitWakeMethodResolved()
        {
            if (_orbitChecked)
                return;

            _orbitChecked = true;
            try
            {
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length; i++)
                {
                    Type t = null;
                    try { t = assemblies[i].GetType("Orbit.Api.OrbitBotControl", false); }
                    catch { }
                    if (t != null)
                    {
                        _orbitSetSleepAllowed = t.GetMethod(
                            "SetBotSleepAllowed",
                            BindingFlags.Public | BindingFlags.Static,
                            null,
                            new[] { typeof(BotOwner), typeof(bool), typeof(string) },
                            null);
                        break;
                    }
                }
            }
            catch { }
        }

        private void UpdateOrbitDroneBubbleWake()
        {
            float wakeRadius = FpvConfig.DroneOrbitWakeRadiusMeters.Value;
            if (wakeRadius <= 1f || _physics == null)
            {
                if (_orbitWokenBots.Count > 0)
                    ReleaseAllOrbitDroneWake();
                return;
            }

            EnsureOrbitWakeMethodResolved();
            if (_orbitSetSleepAllowed == null)
                return;

            try
            {
                if (!Singleton<IBotGame>.Instantiated)
                    return;

                BotsController botsCtrl = Singleton<IBotGame>.Instance?.BotsController;
                var botOwners = botsCtrl?.Bots?.BotOwners;
                if (botOwners == null)
                    return;

                Vector3 dronePos = _physics.Position;
                float wakeSqr = wakeRadius * wakeRadius;
                float releaseDist = wakeRadius + 40f;
                float releaseSqr = releaseDist * releaseDist;

                // Wake bots inside drone bubble
                foreach (BotOwner bot in botOwners)
                {
                    if (bot == null || bot.IsDead || bot.BotState != EBotState.Active)
                        continue;

                    if (Vector3.SqrMagnitude(bot.Position - dronePos) <= wakeSqr)
                    {
                        if (_orbitWokenBots.Add(bot))
                        {
                            try { _orbitSetSleepAllowed.Invoke(null, new object[] { bot, false, "FpvDrone" }); }
                            catch { }
                        }
                    }
                }

                // Release bots that died or moved well outside the drone bubble
                if (_orbitWokenBots.Count > 0)
                {
                    _orbitReleaseScratch.Clear();
                    foreach (BotOwner bot in _orbitWokenBots)
                    {
                        if (bot == null || bot.IsDead || bot.BotState != EBotState.Active
                            || Vector3.SqrMagnitude(bot.Position - dronePos) > releaseSqr)
                        {
                            _orbitReleaseScratch.Add(bot);
                        }
                    }

                    for (int i = 0; i < _orbitReleaseScratch.Count; i++)
                    {
                        BotOwner bot = _orbitReleaseScratch[i];
                        _orbitWokenBots.Remove(bot);
                        if (bot != null)
                        {
                            try { _orbitSetSleepAllowed.Invoke(null, new object[] { bot, true, "FpvDrone" }); }
                            catch { }
                        }
                    }
                    _orbitReleaseScratch.Clear();
                }
            }
            catch { }
        }

        private void ReleaseAllOrbitDroneWake()
        {
            if (_orbitWokenBots.Count == 0)
                return;

            if (_orbitSetSleepAllowed != null)
            {
                foreach (BotOwner bot in _orbitWokenBots)
                {
                    if (bot != null)
                    {
                        try { _orbitSetSleepAllowed.Invoke(null, new object[] { bot, true, "FpvDrone" }); }
                        catch { }
                    }
                }
            }
            _orbitWokenBots.Clear();
        }

        private void RestoreActiveTerrains()
        {
            if (_savedTerrains == null)
                return;

            try
            {
                for (int i = 0; i < _savedTerrains.Length; i++)
                {
                    Terrain t = _savedTerrains[i].Terrain;
                    if (t == null) continue;
                    t.treeBillboardDistance = _savedTerrains[i].TreeBillboardStart;
                    t.detailObjectDistance = _savedTerrains[i].DetailObjectDistance;
                    t.heightmapPixelError = _savedTerrains[i].HeightmapPixelError;
                }
            }
            catch { }
            _savedTerrains = null;
        }

        private static void MarkPerfectCullingDirty(Camera cam)
        {
            if (cam == null) return;
            try
            {
                var allPcc = Koenigz.PerfectCulling.PerfectCullingCamera.AllCameras;
                if (allPcc == null) return;
                for (int i = 0; i < allPcc.Count; i++)
                {
                    var pcc = allPcc[i];
                    if (pcc != null && pcc.gameObject == cam.gameObject)
                    {
                        pcc.SetDirty();
                    }
                }
            }
            catch { }
        }

        private static bool IsMenuOpen()
        {
            if (Cursor.visible)
                return true;

            if (MonoBehaviourSingleton<CommonUI>.Instantiated)
            {
                var ui = MonoBehaviourSingleton<CommonUI>.Instance;
                if (ui != null)
                {
                    if (ui.InventoryScreen != null && ui.InventoryScreen.gameObject.activeInHierarchy)
                        return true;
                    if (ui.MenuScreen != null && ui.MenuScreen.gameObject.activeInHierarchy)
                        return true;
                }
            }

            return false;
        }

        private void OnDisable()
        {
            if (_deployPhase != DeployPhase.None)
                AbortDeploy("Controller disabled");
            if (IsFlying)
                ExitDrone("Controller disabled", skipVisorAnim: true);
        }

        private void OnDestroy()
        {
            if (_deployPhase != DeployPhase.None)
                AbortDeploy("Raid ended / controller destroyed");
            if (IsFlying)
                ExitDrone("Raid ended / controller destroyed", skipVisorAnim: true);

            UnhookPlayerHealthEvents();
            _physics?.Dispose();
            _physics = null;
            _operatorProps?.Dispose();
            _operatorProps = null;
            _enemyFpvThreat?.Cleanup();
            _enemyFpvThreat = null;
            _hidInput?.Dispose();
            _hidInput = null;
            _osd?.Dispose();
            _osd = null;

            if (ActiveInstance == this)
                ActiveInstance = null;
        }
    }
}
