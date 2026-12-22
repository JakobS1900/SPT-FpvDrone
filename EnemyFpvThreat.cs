using System;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.Ballistics;
using EFT.InventoryLogic;
using UnityEngine;

namespace FpvDrone
{
    /// <summary>
    /// Periodic Enemy Kamikaze FPV Drone threat that stalks and dives at the player during
    /// Hunt Me Mode (or optionally Normal Raids).
    /// - Visible 3D 7" quadcopter with blinking crimson arming strobe & spatial 3D Doppler BLDC buzz.
    /// - Real Physics.Linecast LOS checks (ducking indoors breaks lock; sharp sidesteps can juke dives).
    /// - Native EFT BallisticCollider + 0.52m SphereCollider on HighPolyCollider layer so rifles &
    ///   shotguns shoot it right out of the sky!
    /// </summary>
    internal sealed class EnemyFpvThreatManager
    {
        private GameWorld _gameWorld;
        private EnemyFpvUnit _activeDrone;
        private float _nextSpawnAt;
        private bool _timerPrimed;

        // Soft-reflected HunterDirector hunt-state check (zero hard dependency)
        private static bool _hdChecked;
        private static PropertyInfo _hdInstanceProp;
        private static PropertyInfo _hdToggleOnProp;
        private static PropertyInfo _hdGunshotActiveProp;

        public bool HasActiveEnemyDrone => _activeDrone != null && !_activeDrone.IsFinished;

        public void Initialize(GameWorld gameWorld)
        {
            Cleanup();
            _gameWorld = gameWorld;
            _timerPrimed = false;
            _nextSpawnAt = 0f;
        }

        public void Update(Player mainPlayer, bool playerIsFlyingOwnDrone, Action<string, float, bool> showToast)
        {
            if (_gameWorld == null || mainPlayer == null || mainPlayer.HealthController == null || !mainPlayer.HealthController.IsAlive)
            {
                Cleanup();
                return;
            }

            // Handle 1-click F12 instant test spawn
            if (FpvConfig.EnemyFpvTestSpawnNow.Value)
            {
                FpvConfig.EnemyFpvTestSpawnNow.Value = false;
                if (!playerIsFlyingOwnDrone)
                {
                    SpawnEnemyDrone(mainPlayer, showToast, isTestSpawn: true);
                }
            }

            if (_activeDrone != null && _activeDrone.IsFinished)
            {
                UnityEngine.Object.Destroy(_activeDrone.gameObject);
                _activeDrone = null;
                ScheduleNextSpawn();
            }

            // If player launches their own FPV, gracefully retire active enemy threat so they aren't blind-killed in goggles
            if (playerIsFlyingOwnDrone && _activeDrone != null)
            {
                Cleanup();
                ScheduleNextSpawn();
                return;
            }

            if (!FpvConfig.EnableEnemyFpvThreat.Value || playerIsFlyingOwnDrone)
                return;

            bool huntRequired = FpvConfig.EnemyFpvOnlyDuringHuntMode.Value;
            if (huntRequired && !IsHunterDirectorHuntActive())
            {
                _timerPrimed = false;
                return;
            }

            if (_activeDrone != null)
                return;

            if (!_timerPrimed)
            {
                _timerPrimed = true;
                // First enemy drone arrives faster after entering Hunt Me Mode (35..65s)
                float minInt = Mathf.Clamp(FpvConfig.EnemyFpvMinIntervalSeconds.Value, 25f, 600f);
                _nextSpawnAt = Time.time + Mathf.Min(minInt, UnityEngine.Random.Range(35f, 65f));
                return;
            }

            if (Time.time >= _nextSpawnAt)
            {
                SpawnEnemyDrone(mainPlayer, showToast, isTestSpawn: false);
            }
        }

        private void ScheduleNextSpawn()
        {
            float minInt = Mathf.Clamp(FpvConfig.EnemyFpvMinIntervalSeconds.Value, 25f, 600f);
            float maxInt = Mathf.Max(minInt + 10f, Mathf.Clamp(FpvConfig.EnemyFpvMaxIntervalSeconds.Value, 35f, 900f));
            _nextSpawnAt = Time.time + UnityEngine.Random.Range(minInt, maxInt);
            _timerPrimed = true;
        }

        private void SpawnEnemyDrone(Player mainPlayer, Action<string, float, bool> showToast, bool isTestSpawn)
        {
            Cleanup();

            if (!TryPickSpawnPosition(mainPlayer, out Vector3 spawnPos))
            {
                _nextSpawnAt = Time.time + 15f;
                return;
            }

            var go = new GameObject("EnemyFpvKamikaze");
            go.transform.position = spawnPos;
            _activeDrone = go.AddComponent<EnemyFpvUnit>();
            _activeDrone.Initialize(_gameWorld, mainPlayer, spawnPos, showToast);

            if (isTestSpawn || FpvConfig.ShowEnemyFpvWarningToast.Value)
            {
                float dist = Vector3.Distance(mainPlayer.Transform.position, spawnPos);
                showToast?.Invoke($"WARNING: ENEMY FPV INBOUND ({dist:F0}M)!", 2.8f, true);
            }

            Plugin.Log?.LogInfo($"[FpvDrone] Spawned Enemy Kamikaze FPV at {Vector3.Distance(mainPlayer.Transform.position, spawnPos):F0}m (test={isTestSpawn}).");
        }

        private static bool TryPickSpawnPosition(Player mainPlayer, out Vector3 spawnPos)
        {
            spawnPos = Vector3.zero;
            if (mainPlayer == null || mainPlayer.Transform == null)
                return false;

            int worldMask = (int)LayersMaskController.HighPolyWithTerrainNoGrassMask;
            Vector3 playerPos = mainPlayer.Transform.position;

            // Skip completely sealed indoor underground maps where sky spawn doesn't make sense unless open atrium exists
            for (int attempt = 0; attempt < 10; attempt++)
            {
                float angle = UnityEngine.Random.Range(0f, 360f) * Mathf.Deg2Rad;
                float dist = UnityEngine.Random.Range(82f, 118f);
                float agl = UnityEngine.Random.Range(22f, 34f);

                Vector3 horiz = new Vector3(Mathf.Sin(angle) * dist, 0f, Mathf.Cos(angle) * dist);
                Vector3 probeTop = playerPos + horiz + Vector3.up * 80f;

                float groundY = playerPos.y;
                if (Physics.Raycast(probeTop, Vector3.down, out RaycastHit gHit, 160f, worldMask, QueryTriggerInteraction.Ignore))
                {
                    groundY = gHit.point.y;
                }

                Vector3 candidate = new Vector3(playerPos.x + horiz.x, groundY + agl, playerPos.z + horiz.z);
                if (!Physics.CheckSphere(candidate, 1.5f, worldMask, QueryTriggerInteraction.Ignore))
                {
                    spawnPos = candidate;
                    return true;
                }
            }

            // Fallback: 75m ahead & 22m up
            Vector3 fwd = mainPlayer.LookDirection;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            spawnPos = playerPos + fwd.normalized * 75f + Vector3.up * 22f;
            return true;
        }

        private static bool IsHunterDirectorHuntActive()
        {
            if (!_hdChecked)
            {
                _hdChecked = true;
                try
                {
                    Assembly[] asms = AppDomain.CurrentDomain.GetAssemblies();
                    for (int i = 0; i < asms.Length; i++)
                    {
                        Type t = null;
                        try { t = asms[i].GetType("HunterDirector.HunterDirectorController", false); }
                        catch { }
                        if (t != null)
                        {
                            _hdInstanceProp = t.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
                            _hdToggleOnProp = t.GetProperty("IsHuntMeToggledOn", BindingFlags.Public | BindingFlags.Instance);
                            _hdGunshotActiveProp = t.GetProperty("IsGunshotHuntActive", BindingFlags.Public | BindingFlags.Instance);
                            break;
                        }
                    }
                }
                catch { }
            }

            if (_hdInstanceProp == null)
                return false;

            try
            {
                object inst = _hdInstanceProp.GetValue(null);
                if (inst == null) return false;

                if (_hdToggleOnProp != null && (bool)_hdToggleOnProp.GetValue(inst))
                    return true;
                if (_hdGunshotActiveProp != null && (bool)_hdGunshotActiveProp.GetValue(inst))
                    return true;
            }
            catch { }
            return false;
        }

        public void Cleanup()
        {
            if (_activeDrone != null)
            {
                UnityEngine.Object.Destroy(_activeDrone.gameObject);
                _activeDrone = null;
            }
        }
    }

    internal sealed class EnemyFpvUnit : MonoBehaviour
    {
        private enum AiState
        {
            Approach,
            StalkOrbit,
            TerminalDive,
            ShotDown
        }

        private GameWorld _gameWorld;
        private Player _targetPlayer;
        private Action<string, float, bool> _showToast;

        private AiState _state = AiState.Approach;
        private Vector3 _velocity;
        private Vector3 _lastKnownTargetPos;
        private float _hp = 35f;
        private float _age;
        private float _timeWithoutLos;
        private float _orbitAngle;
        private float _orbitDir = 1f;
        private float _shotDownTimer;
        private float _nextLosCheckAt;
        private bool _hasLos;
        private int _worldMask;

        // Visual & audio components
        private Transform[] _props = new Transform[4];
        private Material _frameMat;
        private Material _propMat;
        private Material _warheadMat;
        private Material _ledMat;
        private AudioSource _motorAudio;
        private AudioClip _motorClip;
        private BallisticCollider _hitCollider;

        public bool IsFinished { get; private set; }

        public void Initialize(GameWorld gameWorld, Player targetPlayer, Vector3 spawnPos, Action<string, float, bool> showToast)
        {
            _gameWorld = gameWorld;
            _targetPlayer = targetPlayer;
            _showToast = showToast;
            _worldMask = (int)LayersMaskController.HighPolyWithTerrainNoGrassMask;
            _hp = Mathf.Clamp(FpvConfig.EnemyFpvHealth.Value, 10f, 150f);
            _orbitDir = UnityEngine.Random.value < 0.5f ? 1f : -1f;
            _orbitAngle = UnityEngine.Random.Range(0f, 360f);
            _lastKnownTargetPos = targetPlayer.Transform.position;
            transform.position = spawnPos;

            BuildVisualAndHitbox();
            BuildSpatialMotorAudio();
        }

        private void BuildVisualAndHitbox()
        {
            Shader sh = Shader.Find("Standard") ?? Shader.Find("Diffuse") ?? Shader.Find("Unlit/Color");
            Shader unlit = Shader.Find("Unlit/Color") ?? sh;

            _frameMat = new Material(sh) { color = new Color(0.11f, 0.11f, 0.12f, 1f) };
            _propMat = new Material(sh) { color = new Color(0.18f, 0.18f, 0.20f, 0.85f) };
            _warheadMat = new Material(sh) { color = new Color(0.20f, 0.27f, 0.14f, 1f) };
            _ledMat = new Material(unlit) { color = new Color(1.0f, 0.12f, 0.10f, 1f) };

            // Central carbon chassis
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            DestroyImmediate(body.GetComponent<Collider>());
            body.transform.SetParent(transform, false);
            body.transform.localScale = new Vector3(0.24f, 0.08f, 0.34f);
            body.GetComponent<Renderer>().sharedMaterial = _frameMat;

            // X-arms + 4 spinning prop discs
            Vector3[] armOffsets =
            {
                new Vector3(-0.22f, 0.02f,  0.22f),
                new Vector3( 0.22f, 0.02f,  0.22f),
                new Vector3(-0.22f, 0.02f, -0.22f),
                new Vector3( 0.22f, 0.02f, -0.22f)
            };

            for (int i = 0; i < 4; i++)
            {
                var arm = GameObject.CreatePrimitive(PrimitiveType.Cube);
                DestroyImmediate(arm.GetComponent<Collider>());
                arm.transform.SetParent(transform, false);
                arm.transform.localPosition = armOffsets[i] * 0.5f;
                arm.transform.localRotation = Quaternion.Euler(0f, (i == 0 || i == 3) ? -45f : 45f, 0f);
                arm.transform.localScale = new Vector3(0.032f, 0.022f, 0.34f);
                arm.GetComponent<Renderer>().sharedMaterial = _frameMat;

                var prop = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                DestroyImmediate(prop.GetComponent<Collider>());
                prop.transform.SetParent(transform, false);
                prop.transform.localPosition = armOffsets[i] + Vector3.up * 0.03f;
                prop.transform.localScale = new Vector3(0.23f, 0.008f, 0.23f);
                prop.GetComponent<Renderer>().sharedMaterial = _propMat;
                _props[i] = prop.transform;
            }

            // Underslung warhead
            var warhead = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            DestroyImmediate(warhead.GetComponent<Collider>());
            warhead.transform.SetParent(transform, false);
            warhead.transform.localPosition = new Vector3(0f, -0.09f, 0.06f);
            warhead.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            warhead.transform.localScale = new Vector3(0.10f, 0.22f, 0.10f);
            warhead.GetComponent<Renderer>().sharedMaterial = _warheadMat;

            // Blinking crimson LED strobe (gives fair visual target acquisition against sky/foliage!)
            var led = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            DestroyImmediate(led.GetComponent<Collider>());
            led.transform.SetParent(transform, false);
            led.transform.localPosition = new Vector3(0f, 0.07f, -0.10f);
            led.transform.localScale = new Vector3(0.09f, 0.09f, 0.09f);
            led.GetComponent<Renderer>().sharedMaterial = _ledMat;

            // Shootable native EFT BallisticCollider + 0.52m SphereCollider on HighPolyCollider layer
            var hitGo = new GameObject("EnemyFpvHitbox");
            hitGo.transform.SetParent(transform, false);
            int hpLayer = LayerMask.NameToLayer("HighPolyCollider");
            if (hpLayer < 0) hpLayer = LayerMask.NameToLayer("HitCollider");
            if (hpLayer >= 0) hitGo.layer = hpLayer;

            var sphere = hitGo.AddComponent<SphereCollider>();
            sphere.radius = 0.52f;
            sphere.isTrigger = false;

            _hitCollider = hitGo.AddComponent<BallisticCollider>();
            _hitCollider.TypeOfMaterial = MaterialType.MetalThin;
            _hitCollider.OnHitAction += OnBallisticShotHit;
        }

        private void BuildSpatialMotorAudio()
        {
            const int sr = 22050;
            const float dur = 1.0f;
            int len = Mathf.RoundToInt(sr * dur);
            float[] data = new float[len];
            uint rng = 0x9E3779B9;

            // Authentic 4-motor 7" FPV quadcopter harmonic buzz (slightly detuned motors)
            float[] freqs = { 215f, 223f, 434f, 658f, 882f };
            float[] amps  = { 0.34f, 0.28f, 0.22f, 0.14f, 0.08f };

            for (int i = 0; i < len; i++)
            {
                float t = i / (float)sr;
                float s = 0f;
                for (int k = 0; k < freqs.Length; k++)
                {
                    s += Mathf.Sin(2f * Mathf.PI * freqs[k] * t) * amps[k];
                }
                rng = rng * 1664525u + 1013904223u;
                float air = (((rng >> 16) / 32768f) - 1f) * 0.09f;
                data[i] = Mathf.Clamp(s + air, -0.95f, 0.95f);
            }

            _motorClip = AudioClip.Create("EnemyFpvMotorBuzz", len, 1, sr, false);
            _motorClip.SetData(data, 0);

            _motorAudio = gameObject.AddComponent<AudioSource>();
            _motorAudio.clip = _motorClip;
            _motorAudio.loop = true;
            _motorAudio.spatialBlend = 1.0f;
            _motorAudio.dopplerLevel = 1.25f;
            _motorAudio.rolloffMode = AudioRolloffMode.Logarithmic;
            _motorAudio.minDistance = 7.5f;
            _motorAudio.maxDistance = 135f;
            _motorAudio.volume = Mathf.Clamp(FpvConfig.EnemyFpvAudioVolume.Value, 0.1f, 1.0f);
            _motorAudio.pitch = 0.92f;
            _motorAudio.Play();
        }

        private void OnBallisticShotHit(DamageInfo dmg)
        {
            if (IsFinished || _state == AiState.ShotDown)
                return;

            float damage = Mathf.Max(18f, dmg.Damage);
            _hp -= damage;

            if (_hp <= 0f)
            {
                EnterShotDown();
            }
            else
            {
                // Knock off course slightly when grazed
                _velocity += dmg.Direction.normalized * 6f + Vector3.up * 2.5f;
            }
        }

        private void EnterShotDown()
        {
            _state = AiState.ShotDown;
            _shotDownTimer = 0.42f;
            _velocity += new Vector3(UnityEngine.Random.Range(-5f, 5f), 2.5f, UnityEngine.Random.Range(-5f, 5f));

            // Small visual mid-air spark/pop on shoot-down
            try
            {
                if (Singleton<Systems.Effects.Effects>.Instantiated)
                {
                    Singleton<Systems.Effects.Effects>.Instance?.Emit("metal", transform.position, Vector3.up);
                }
            }
            catch { }

            _showToast?.Invoke("ENEMY FPV SHOT DOWN!", 2.4f, false);
            Plugin.Log?.LogInfo("[FpvDrone] Player shot down Enemy Kamikaze FPV!");
        }

        private void Update()
        {
            if (IsFinished)
                return;

            if (_targetPlayer == null || _targetPlayer.HealthController == null || !_targetPlayer.HealthController.IsAlive)
            {
                IsFinished = true;
                return;
            }

            float dt = Mathf.Clamp(Time.deltaTime, 0.001f, 0.05f);
            _age += dt;

            // Max battery lifetime 65s so an enemy drone never lingers forever
            if (_age > 65f)
            {
                IsFinished = true;
                return;
            }

            // Spin props & flash crimson arming LED (fast strobe during terminal dive!)
            float spinSpeed = _state == AiState.TerminalDive ? 3200f : (_state == AiState.ShotDown ? 400f : 2000f);
            for (int i = 0; i < _props.Length; i++)
            {
                if (_props[i] != null)
                    _props[i].Rotate(0f, spinSpeed * dt * (i % 2 == 0 ? 1f : -1f), 0f, Space.Self);
            }

            if (_ledMat != null)
            {
                float blinkHz = _state == AiState.TerminalDive ? 10f : 2.5f;
                bool lit = Mathf.Sin(Time.time * blinkHz * Mathf.PI * 2f) > 0f;
                _ledMat.color = lit ? new Color(1.0f, 0.14f, 0.10f, 1f) : new Color(0.22f, 0.02f, 0.02f, 1f);
            }

            // Handle shot-down death spiral
            if (_state == AiState.ShotDown)
            {
                _shotDownTimer -= dt;
                _velocity += Vector3.down * (14f * dt);
                transform.position += _velocity * dt;
                transform.Rotate(540f * dt, 780f * dt, 420f * dt, Space.Self);
                if (_motorAudio != null)
                {
                    _motorAudio.pitch = Mathf.MoveTowards(_motorAudio.pitch, 0.25f, dt * 2.2f);
                    _motorAudio.volume = Mathf.MoveTowards(_motorAudio.volume, 0f, dt * 1.8f);
                }

                if (_shotDownTimer <= 0f || Physics.CheckSphere(transform.position, 0.35f, _worldMask, QueryTriggerInteraction.Ignore))
                {
                    // Harmless small visual burst on crash (no player self-kill unfairness when you earned the shoot-down!)
                    try
                    {
                        if (Singleton<Systems.Effects.Effects>.Instantiated)
                        {
                            Singleton<Systems.Effects.Effects>.Instance?.EmitGrenade("Grenade_new", transform.position, Vector3.up, 0.45f);
                        }
                    }
                    catch { }
                    IsFinished = true;
                }
                return;
            }

            Vector3 targetBody = _targetPlayer.Transform.position + Vector3.up * 1.15f;
            Vector3 toTarget = targetBody - transform.position;
            float distToTarget = toTarget.magnitude;

            // Periodic LOS check (zero wallhack!)
            if (Time.time >= _nextLosCheckAt)
            {
                _nextLosCheckAt = Time.time + 0.18f;
                _hasLos = distToTarget <= 115f && !Physics.Linecast(transform.position, targetBody, _worldMask, QueryTriggerInteraction.Ignore);
                if (_hasLos)
                {
                    _lastKnownTargetPos = targetBody;
                    _timeWithoutLos = 0f;
                }
                else
                {
                    _timeWithoutLos += 0.18f;
                }
            }

            // If player breaks LOS indoors for >22s, drone runs low on battery and breaks off cleanly
            if (_timeWithoutLos > 22f && _state != AiState.Approach)
            {
                Plugin.Log?.LogInfo("[FpvDrone] Enemy FPV lost target indoors and broke off.");
                IsFinished = true;
                return;
            }

            // State transitions & steering
            Vector3 desiredVel;
            float turnRate;

            if (_state == AiState.Approach)
            {
                Vector3 goal = _lastKnownTargetPos + Vector3.up * 18f;
                Vector3 toGoal = goal - transform.position;
                desiredVel = toGoal.normalized * 16.5f;
                turnRate = 4.2f;

                if (distToTarget < 58f && _hasLos)
                {
                    _state = AiState.TerminalDive;
                }
                else if (toGoal.magnitude < 26f)
                {
                    _state = AiState.StalkOrbit;
                }
            }
            else if (_state == AiState.StalkOrbit)
            {
                _orbitAngle += 42f * _orbitDir * dt;
                float rad = _orbitAngle * Mathf.Deg2Rad;
                Vector3 orbitPos = _lastKnownTargetPos + new Vector3(Mathf.Sin(rad) * 26f, 16f, Mathf.Cos(rad) * 26f);
                desiredVel = (orbitPos - transform.position).normalized * 13.5f;
                turnRate = 4.5f;

                if (_hasLos && distToTarget < 64f)
                {
                    _state = AiState.TerminalDive;
                }
            }
            else // TerminalDive
            {
                float diveSpeed = Mathf.Clamp(FpvConfig.EnemyFpvDiveSpeedMps.Value, 14f, 40f);
                // Lead slightly, with limited turn rate so sharp last-second dodges behind trees/doors can juke it!
                Vector3 aimPos = _hasLos ? targetBody : _lastKnownTargetPos;
                desiredVel = (aimPos - transform.position).normalized * diveSpeed;
                turnRate = distToTarget < 12f ? 3.2f : 5.4f;

                if (!_hasLos && _timeWithoutLos > 1.8f && distToTarget > 14f)
                {
                    _state = AiState.StalkOrbit;
                }
            }

            // Maintain safe terrain clearance outside TerminalDive
            if (_state != AiState.TerminalDive && Physics.Raycast(transform.position, Vector3.down, out RaycastHit floorHit, 10f, _worldMask, QueryTriggerInteraction.Ignore))
            {
                if (floorHit.distance < 8.5f)
                    desiredVel.y = Mathf.Max(desiredVel.y, 6.5f);
            }

            _velocity = Vector3.Lerp(_velocity, desiredVel, 1f - Mathf.Exp(-turnRate * dt));
            Vector3 step = _velocity * dt;
            float stepDist = step.magnitude;

            // Check impact with player or world
            if (distToTarget <= 1.45f)
            {
                DetonateEnemyWarhead(transform.position, Vector3.up);
                return;
            }

            if (stepDist > 0.01f && Physics.SphereCast(transform.position, 0.24f, step / stepDist, out RaycastHit impactHit, stepDist + 0.1f, _worldMask, QueryTriggerInteraction.Ignore))
            {
                if (_state == AiState.TerminalDive || distToTarget < 18f)
                {
                    DetonateEnemyWarhead(impactHit.point + impactHit.normal * 0.12f, impactHit.normal);
                    return;
                }
                // Bounce cleanly off obstacle during patrol/approach
                _velocity = Vector3.Reflect(_velocity, impactHit.normal) * 0.5f + Vector3.up * 4f;
                transform.position = impactHit.point + impactHit.normal * 0.6f;
            }
            else
            {
                transform.position += step;
            }

            // Tilt chassis naturally into flight vector
            if (_velocity.sqrMagnitude > 0.5f)
            {
                Vector3 flatFwd = new Vector3(_velocity.x, 0f, _velocity.z);
                if (flatFwd.sqrMagnitude > 0.1f)
                {
                    float pitchTilt = _state == AiState.TerminalDive ? 38f : 18f;
                    Quaternion look = Quaternion.LookRotation(flatFwd.normalized, Vector3.up) * Quaternion.Euler(pitchTilt, 0f, 0f);
                    transform.rotation = Quaternion.Slerp(transform.rotation, look, 1f - Mathf.Exp(-8f * dt));
                }
            }

            // Dynamic screaming pitch ramp during dive!
            if (_motorAudio != null)
            {
                float speedFrac = Mathf.Clamp01(_velocity.magnitude / 30f);
                float targetPitch = _state == AiState.TerminalDive
                    ? Mathf.Lerp(1.30f, 1.88f, speedFrac)
                    : Mathf.Lerp(0.85f, 1.15f, speedFrac);
                _motorAudio.pitch = Mathf.Lerp(_motorAudio.pitch, targetPitch, 1f - Mathf.Exp(-6f * dt));
            }
        }

        private void DetonateEnemyWarhead(Vector3 pos, Vector3 normal)
        {
            if (IsFinished)
                return;
            IsFinished = true;

            try
            {
                if (_motorAudio != null) _motorAudio.Stop();

                ThrowWeap throwWeap = FpvMunitions.CreateThrowWeap("RGD-5");
                if (throwWeap != null && _gameWorld?.SharedBallisticsCalculator != null)
                {
                    string effectType = string.IsNullOrEmpty(throwWeap.ExplosionEffectType) ? "Grenade_new" : throwWeap.ExplosionEffectType;
                    if (Singleton<Systems.Effects.Effects>.Instantiated)
                    {
                        Singleton<Systems.Effects.Effects>.Instance?.EmitGrenade(effectType, pos, normal, 1f);
                    }

                    float dmgMult = Mathf.Clamp(FpvConfig.EnemyFpvDamageMultiplier.Value, 0.3f, 2.0f);
                    var warhead = new DroneWarheadExplosive(throwWeap, dmgMult, 0.92f);
                    Grenade.Explosion(
                        null,
                        warhead,
                        pos,
                        string.Empty,
                        _gameWorld.SharedBallisticsCalculator,
                        throwWeap,
                        Vector3.zero,
                        false);
                }

                Plugin.Log?.LogInfo("[FpvDrone] Enemy Kamikaze FPV detonated!");
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"EnemyFpvUnit detonation warning: {ex.Message}");
            }
        }

        private void OnDestroy()
        {
            if (_hitCollider != null)
            {
                _hitCollider.OnHitAction -= OnBallisticShotHit;
                _hitCollider = null;
            }
            if (_motorClip != null) { Destroy(_motorClip); _motorClip = null; }
            if (_frameMat != null) { Destroy(_frameMat); _frameMat = null; }
            if (_propMat != null) { Destroy(_propMat); _propMat = null; }
            if (_warheadMat != null) { Destroy(_warheadMat); _warheadMat = null; }
            if (_ledMat != null) { Destroy(_ledMat); _ledMat = null; }
        }
    }
}
