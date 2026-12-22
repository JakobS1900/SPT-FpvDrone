using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace FpvDrone
{
    /// <summary>
    /// Custom IExplosiveItem wrapper around a real EFT ThrowWeap so both Kamikaze warheads and
    /// Dropped Bombs get tunable strength/radius/fragments while triggering full EFT ballistics,
    /// kill credit to MainPlayer, and automatic Atsuko Blood & Gore blast dismemberment.
    /// </summary>
    internal sealed class DroneWarheadExplosive : IExplosiveItem
    {
        private readonly ThrowWeap _baseWeap;
        private readonly float _powerMult;
        private readonly float _radiusMult;

        public DroneWarheadExplosive(ThrowWeap baseWeap, float powerMult, float radiusMult)
        {
            _baseWeap = baseWeap;
            _powerMult = Mathf.Clamp(powerMult, 0.25f, 4.0f);
            _radiusMult = Mathf.Clamp(radiusMult, 0.25f, 3.0f);
        }

        public Vector3 Blindness => _baseWeap.Blindness;
        public Vector3 Contusion => _baseWeap.Contusion * _radiusMult;
        public Vector3 ArmorDistanceDistanceDamage => _baseWeap.ArmorDistanceDistanceDamage;
        public float MinExplosionDistance => _baseWeap.MinExplosionDistance * _radiusMult;
        public float MaxExplosionDistance => _baseWeap.MaxExplosionDistance * _radiusMult;
        public int FragmentsCount => Mathf.Clamp(Mathf.RoundToInt(_baseWeap.FragmentsCount * _powerMult), 10, 260);
        public float GetStrength => _baseWeap.GetStrength * _powerMult;
        public bool IsDummy => false;

        public Ammo CreateFragment()
        {
            return _baseWeap.CreateFragment();
        }
    }

    internal static class FpvMunitions
    {
        // Verified from E:\SPT\SPT_Runtime\SPT_Data\database\templates\items.json (SPT 4.1.6)
        public const string TemplateVog25 = "5e340dcdcb6d5863cc5e5efb";
        public const string TemplateF1 = "5710c24ad2720bc3458b45a3";
        public const string TemplateRgd5 = "5448be9a4bdc2dfd2f8b456a";
        public const string TemplateM67 = "58d3db5386f77426186285a0";

        private static readonly Dictionary<string, string> BombTemplates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "VOG-25", TemplateVog25 },
            { "F-1", TemplateF1 },
            { "RGD-5", TemplateRgd5 },
            { "M67", TemplateM67 }
        };

        public static string ResolveTemplateId(string bombType)
        {
            if (!string.IsNullOrEmpty(bombType) && BombTemplates.TryGetValue(bombType, out string tid))
                return tid;
            return TemplateVog25;
        }

        public static ThrowWeap CreateThrowWeap(string bombType)
        {
            if (!Singleton<ItemFactory>.Instantiated)
            {
                Plugin.Log?.LogWarning("ItemFactory singleton not instantiated; cannot create ThrowWeap.");
                return null;
            }

            var factory = Singleton<ItemFactory>.Instance;
            if (factory == null)
            {
                Plugin.Log?.LogWarning("ItemFactory singleton is null; cannot create ThrowWeap.");
                return null;
            }

            string templateId = ResolveTemplateId(bombType);
            string itemId = MongoID.Generate(true).ToString();
            return factory.CreateItem(itemId, templateId, null) as ThrowWeap;
        }

        public static void Detonate(GameWorld gameWorld, Player mainPlayer, Vector3 pos, Vector3 normal, string bombType, float powerMult, float radiusMult)
        {
            if (gameWorld == null || mainPlayer == null)
                return;

            try
            {
                ThrowWeap throwWeap = CreateThrowWeap(bombType);
                if (throwWeap == null)
                {
                    Plugin.Log?.LogWarning($"Failed to create ThrowWeap for bombType='{bombType}'.");
                    return;
                }

                string effectType = string.IsNullOrEmpty(throwWeap.ExplosionEffectType) ? "Grenade_new" : throwWeap.ExplosionEffectType;
                Vector3 safeNormal = normal.sqrMagnitude > 0.001f ? normal.normalized : Vector3.up;

                if (Singleton<Systems.Effects.Effects>.Instantiated)
                {
                    Singleton<Systems.Effects.Effects>.Instance?.EmitGrenade(effectType, pos, safeNormal, 1f);
                }

                var ballistics = gameWorld.SharedBallisticsCalculator;
                if (ballistics == null)
                {
                    Plugin.Log?.LogWarning("SharedBallisticsCalculator is null; skipping Grenade.Explosion damage call.");
                    return;
                }

                string profileId = mainPlayer.ProfileId ?? string.Empty;
                var warhead = new DroneWarheadExplosive(throwWeap, powerMult, radiusMult);
                Grenade.Explosion(
                    null,
                    warhead,
                    pos,
                    profileId,
                    ballistics,
                    throwWeap,
                    Vector3.zero,
                    false);

                // Alert nearby surviving bots to the blast crater (without ever revealing the hidden PMC!)
                FpvBotAntiAir.NotifyBlastCrater(pos, 65f);
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogError($"FpvMunitions.Detonate error: {ex}");
            }
        }

        public static void TriggerKamikazeExplosion(GameWorld gameWorld, Player mainPlayer, Vector3 pos, Vector3 normal, string bombType, float powerMult, float radiusMult)
        {
            Detonate(gameWorld, mainPlayer, pos, normal, bombType, powerMult, radiusMult);
        }

        public static DroppedBomb SpawnDroppedBomb(GameWorld gameWorld, Player mainPlayer, Vector3 spawnPos, Vector3 initialVelocity, string bombType, float powerMult)
        {
            var go = new GameObject("FpvDroppedBomb");
            go.transform.position = spawnPos;
            var bomb = go.AddComponent<DroppedBomb>();
            bomb.Initialize(
                gameWorld,
                mainPlayer,
                initialVelocity,
                bombType,
                FpvConfig.BombImpactDetonate.Value,
                powerMult);
            return bomb;
        }
    }

    internal sealed class DroppedBomb : MonoBehaviour
    {
        private const float Gravity = 9.81f;
        private const float BombRadius = 0.08f;
        private const float TimedFuseSeconds = 2.5f;
        private const float MaxLifeSeconds = 12.0f;

        private GameWorld _gameWorld;
        private Player _mainPlayer;
        private Transform _ownerRoot;
        private Vector3 _velocity;
        private string _bombType;
        private float _powerMult = 1.0f;
        private bool _impactDetonate;
        private float _age;
        private bool _detonated;
        private int _worldMask;
        private int _botMask;
        private Material _bodyMat;
        private Material _finMat;
        private readonly RaycastHit[] _botHitBuffer = new RaycastHit[8];

        public void Initialize(GameWorld gameWorld, Player mainPlayer, Vector3 initialVelocity, string bombType, bool impactDetonate, float powerMult)
        {
            _gameWorld = gameWorld;
            _mainPlayer = mainPlayer;
            _ownerRoot = mainPlayer?.Transform?.Original?.root;
            _velocity = initialVelocity + Vector3.down * 1.2f;
            _bombType = bombType;
            _impactDetonate = impactDetonate;
            _powerMult = Mathf.Clamp(powerMult, 0.4f, 3.0f);
            _worldMask = (int)LayersMaskController.HighPolyWithTerrainNoGrassMask;
            _botMask = (int)LayersMaskController.PlayerMask | (int)LayersMaskController.HitColliderMask;

            BuildVisual();
        }

        private static void StripColliderImmediate(GameObject go)
        {
            var col = go.GetComponent<Collider>();
            if (col != null)
            {
                col.enabled = false;
                DestroyImmediate(col);
            }
        }

        private void BuildVisual()
        {
            Shader shader = Shader.Find("Standard") ?? Shader.Find("Diffuse") ?? Shader.Find("Unlit/Color");
            _bodyMat = new Material(shader) { color = new Color(0.22f, 0.27f, 0.16f, 1f) };
            _finMat = new Material(shader) { color = new Color(0.12f, 0.12f, 0.12f, 1f) };

            var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            StripColliderImmediate(body);
            body.transform.SetParent(transform, false);
            body.transform.localScale = new Vector3(0.055f, 0.095f, 0.055f);
            body.GetComponent<Renderer>().sharedMaterial = _bodyMat;

            var fin1 = GameObject.CreatePrimitive(PrimitiveType.Cube);
            StripColliderImmediate(fin1);
            fin1.transform.SetParent(transform, false);
            fin1.transform.localPosition = new Vector3(0f, 0.09f, 0f);
            fin1.transform.localScale = new Vector3(0.09f, 0.045f, 0.008f);
            fin1.GetComponent<Renderer>().sharedMaterial = _finMat;

            var fin2 = GameObject.CreatePrimitive(PrimitiveType.Cube);
            StripColliderImmediate(fin2);
            fin2.transform.SetParent(transform, false);
            fin2.transform.localPosition = new Vector3(0f, 0.09f, 0f);
            fin2.transform.localScale = new Vector3(0.008f, 0.045f, 0.09f);
            fin2.GetComponent<Renderer>().sharedMaterial = _finMat;
        }

        private void FixedUpdate()
        {
            if (_detonated)
                return;

            if (_gameWorld == null || _mainPlayer == null)
            {
                Destroy(gameObject);
                return;
            }

            float dt = Time.fixedDeltaTime;
            _age += dt;

            if (_age >= MaxLifeSeconds)
            {
                DetonateAt(transform.position, Vector3.up);
                return;
            }

            if (!_impactDetonate && _age >= TimedFuseSeconds)
            {
                DetonateAt(transform.position, Vector3.up);
                return;
            }

            _velocity += Vector3.down * (Gravity * dt);
            _velocity *= Mathf.Clamp01(1f - 0.12f * dt);

            Vector3 step = _velocity * dt;
            float dist = step.magnitude;
            if (dist > 0.0001f)
            {
                Vector3 dir = step / dist;

                // 1. Check Scav/PMC trigger hitboxes first (QueryTriggerInteraction.Collide!)
                int botCount = Physics.SphereCastNonAlloc(transform.position, BombRadius + 0.06f, dir, _botHitBuffer, dist + 0.04f, _botMask, QueryTriggerInteraction.Collide);
                if (botCount > 0)
                {
                    float bestDist = float.MaxValue;
                    int bestIdx = -1;
                    for (int i = 0; i < botCount; i++)
                    {
                        Collider col = _botHitBuffer[i].collider;
                        if (col == null) continue;
                        if (_age < 0.35f && _ownerRoot != null && col.transform.root == _ownerRoot) continue;
                        if (_botHitBuffer[i].distance < bestDist)
                        {
                            bestDist = _botHitBuffer[i].distance;
                            bestIdx = i;
                        }
                    }

                    if (bestIdx >= 0)
                    {
                        RaycastHit botHit = _botHitBuffer[bestIdx];
                        Vector3 impactPos = botHit.point + botHit.normal * 0.10f;
                        if (_impactDetonate)
                        {
                            DetonateAt(impactPos, botHit.normal);
                            return;
                        }
                    }
                }

                // 2. Check world terrain/walls (QueryTriggerInteraction.Ignore)
                if (Physics.SphereCast(transform.position, BombRadius, dir, out RaycastHit hit, dist + 0.02f, _worldMask, QueryTriggerInteraction.Ignore))
                {
                    Vector3 impactPos = hit.point + hit.normal * 0.12f;
                    if (_impactDetonate)
                    {
                        DetonateAt(impactPos, hit.normal);
                        return;
                    }

                    transform.position = impactPos;
                    _velocity = Vector3.Reflect(_velocity, hit.normal) * 0.35f;
                    if (_velocity.magnitude < 0.8f)
                        _velocity = Vector3.zero;
                    return;
                }

                transform.position += step;
                if (_velocity.sqrMagnitude > 0.25f)
                {
                    transform.rotation = Quaternion.FromToRotation(Vector3.down, _velocity.normalized);
                }
            }
        }

        private void DetonateAt(Vector3 pos, Vector3 normal)
        {
            if (_detonated) return;
            _detonated = true;
            FpvMunitions.Detonate(_gameWorld, _mainPlayer, pos, normal, _bombType, _powerMult, 1.0f);
            Destroy(gameObject);
        }

        private void OnDestroy()
        {
            if (_bodyMat != null) { Destroy(_bodyMat); _bodyMat = null; }
            if (_finMat != null) { Destroy(_finMat); _finMat = null; }
        }
    }
}
