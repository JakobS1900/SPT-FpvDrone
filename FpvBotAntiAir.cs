using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using UnityEngine;
using UnityEngine.AI;

namespace FpvDrone
{
    /// <summary>
    /// Realistic bot anti-air awareness & small-arms defense against close FPV drones.
    /// - Bots hear the drone buzzing within throttle-scaled range (default ~55m) and look skyward / shout.
    /// - Bots with clear line-of-sight inside engage range (default ~45m) aim up and fire real bursts
    ///   from their equipped weapon at the drone WITHOUT revealing the hidden PMC operator.
    /// - Evaluates realistic velocity/distance/size hit & near-miss checks so fast weaving dives can evade
    ///   while hovering low draws bullet snaps, analog VTX glitches, prop damage, or shoot-downs.
    /// </summary>
    internal sealed class FpvBotAntiAir
    {
        private const float ScanInterval = 0.12f;
        private const int MaxSimultaneousShooters = 4;

        private sealed class BotAaState
        {
            public BotOwner Bot;
            public float FirstHeardAt;
            public float FirstSeenAt;
            public float NextVoiceAt;
            public float NextBurstAt;
            public float BurstEndAt;
            public float NextBallisticCheckAt;
            public bool TriggerHeld;
            public bool SeenLastScan;
            public bool PrefersScatter;
            public float NextScatterMoveAt;
            public Vector3 AimJitter;
        }

        private readonly Dictionary<int, BotAaState> _states = new Dictionary<int, BotAaState>(16);
        private readonly List<int> _staleIds = new List<int>(16);
        private readonly List<BotAaState> _shooterCandidates = new List<BotAaState>(16);

        private float _nextScanTime;
        private int _worldMask;
        private bool _maskInit;

        public int ActiveTrackersCount { get; private set; }
        public int ActiveShootersCount { get; private set; }

        public void Reset()
        {
            ReleaseAllTriggers();
            _states.Clear();
            _staleIds.Clear();
            _shooterCandidates.Clear();
            ActiveTrackersCount = 0;
            ActiveShootersCount = 0;
            _nextScanTime = 0f;
        }

        public void ReleaseAllTriggers()
        {
            foreach (var kv in _states)
            {
                BotAaState st = kv.Value;
                if (st != null && st.TriggerHeld)
                {
                    SetBotTrigger(st.Bot, false, releaseAim: true);
                    st.TriggerHeld = false;
                }
            }
            ActiveShootersCount = 0;
        }

        public void Update(
            float now,
            Vector3 dronePos,
            Vector3 droneVel,
            float throttle,
            float droneRadius,
            Action<Vector3> onNearMiss,
            Action<Vector3> onDirectHit)
        {
            if (!FpvConfig.EnableBotAntiAir.Value)
            {
                if (_states.Count > 0)
                    Reset();
                return;
            }

            if (!_maskInit)
            {
                _worldMask = (int)LayersMaskController.HighPolyWithTerrainNoGrassMask;
                _maskInit = true;
            }

            // Maintain live aiming/trigger burst release every frame for bots currently engaging the drone
            int shootingNow = 0;
            float droneSpeed = droneVel.magnitude;

            foreach (var kv in _states)
            {
                BotAaState st = kv.Value;
                BotOwner bot = st.Bot;
                if (bot == null || bot.IsDead || bot.BotState != EBotState.Active)
                {
                    st.TriggerHeld = false;
                    continue;
                }

                if (st.TriggerHeld)
                {
                    if (now >= st.BurstEndAt || !st.SeenLastScan || IsBotBusyWithHumanCqb(bot))
                    {
                        SetBotTrigger(bot, false, releaseAim: false);
                        st.TriggerHeld = false;
                        st.NextBurstAt = now + UnityEngine.Random.Range(0.45f, 1.15f);
                    }
                    else
                    {
                        shootingNow++;
                        AimBotAtDrone(bot, dronePos, droneVel, st.AimJitter);

                        if (now >= st.NextBallisticCheckAt)
                        {
                            st.NextBallisticCheckAt = now + UnityEngine.Random.Range(0.13f, 0.21f);
                            EvaluateAntiAirRound(bot, dronePos, droneSpeed, droneRadius, onNearMiss, onDirectHit);
                        }
                    }
                }
                else if (st.SeenLastScan && !IsBotBusyWithHumanCqb(bot))
                {
                    // Keep tracking drone smoothly between bursts
                    AimBotAtDrone(bot, dronePos, droneVel, st.AimJitter);
                }
            }

            ActiveShootersCount = shootingNow;

            if (now < _nextScanTime)
                return;

            _nextScanTime = now + ScanInterval;
            ScanBots(now, dronePos, droneVel, throttle);
        }

        private void ScanBots(float now, Vector3 dronePos, Vector3 droneVel, float throttle)
        {
            IBotGame botGame = Singleton<IBotGame>.Instantiated ? Singleton<IBotGame>.Instance : null;
            BotsController bc = botGame?.BotsController;
            if (bc?.Bots?.BotOwners == null)
                return;

            float throttleScale = Mathf.Lerp(0.65f, 1.18f, Mathf.Clamp01(throttle));
            float hearRange = Mathf.Clamp(FpvConfig.BotAntiAirHearDistance.Value, 15f, 120f) * throttleScale;
            float shootRange = Mathf.Clamp(FpvConfig.BotAntiAirShootDistance.Value, 10f, 100f);
            float hearRangeSqr = hearRange * hearRange;
            float shootRangeSqr = shootRange * shootRange;

            _staleIds.Clear();
            foreach (var kv in _states)
            {
                BotOwner b = kv.Value.Bot;
                if (b == null || b.IsDead || b.BotState != EBotState.Active)
                {
                    _staleIds.Add(kv.Key);
                    continue;
                }

                float sqrD = (b.Position - dronePos).sqrMagnitude;
                if (sqrD > (hearRange + 12f) * (hearRange + 12f) || IsBotBusyWithHumanCqb(b))
                {
                    if (kv.Value.TriggerHeld)
                    {
                        SetBotTrigger(b, false, releaseAim: true);
                        kv.Value.TriggerHeld = false;
                    }
                    _staleIds.Add(kv.Key);
                }
            }

            for (int i = 0; i < _staleIds.Count; i++)
                _states.Remove(_staleIds[i]);

            _shooterCandidates.Clear();
            int trackers = 0;

            foreach (BotOwner bot in bc.Bots.BotOwners)
            {
                if (bot == null || bot.IsDead || bot.BotState != EBotState.Active)
                    continue;

                if (IsBotBusyWithHumanCqb(bot))
                    continue;

                Vector3 delta = dronePos - bot.Position;
                float sqrDist = delta.sqrMagnitude;
                if (sqrDist > hearRangeSqr)
                    continue;

                // Ignore drones flying directly 1m above ground behind thick walls outside hear range; allow normal hearing
                Vector3 botEye = GetBotEyePos(bot);
                bool hasLos = !Physics.Linecast(botEye, dronePos, _worldMask, QueryTriggerInteraction.Ignore);

                // Behind solid walls, drone sound muffles to ~60% range
                if (!hasLos && sqrDist > (hearRange * 0.60f) * (hearRange * 0.60f))
                    continue;

                if (!_states.TryGetValue(bot.Id, out BotAaState st))
                {
                    st = new BotAaState
                    {
                        Bot = bot,
                        FirstHeardAt = now,
                        FirstSeenAt = hasLos ? now : -1f,
                        NextVoiceAt = now + UnityEngine.Random.Range(0.15f, 0.9f),
                        NextBurstAt = now + UnityEngine.Random.Range(0.65f, 1.25f),
                        PrefersScatter = ShouldBotScatterFromDrone(bot),
                        NextScatterMoveAt = now + UnityEngine.Random.Range(0.15f, 0.45f),
                        AimJitter = UnityEngine.Random.insideUnitSphere * 0.75f
                    };
                    _states[bot.Id] = st;
                }

                trackers++;
                st.SeenLastScan = hasLos && sqrDist <= shootRangeSqr;

                if (hasLos)
                {
                    if (st.FirstSeenAt < 0f)
                    {
                        st.FirstSeenAt = now;
                        st.NextBurstAt = Mathf.Max(st.NextBurstAt, now + UnityEngine.Random.Range(0.55f, 1.10f));
                    }
                }
                else
                {
                    st.FirstSeenAt = -1f;
                }

                // Human scatter reaction for cautious/normal bots: shout grenade/scatter & sprint laterally into cover!
                bool shouldScatterNow = FpvConfig.BotScatterOnDroneEnabled.Value
                    && st.PrefersScatter
                    && sqrDist <= (hearRange * 0.85f) * (hearRange * 0.85f);

                if (shouldScatterNow && now >= st.NextScatterMoveAt)
                {
                    st.NextScatterMoveAt = now + UnityEngine.Random.Range(2.2f, 3.8f);
                    TryScatterBotToCover(bot, dronePos);
                    if (now >= st.NextVoiceAt)
                    {
                        st.NextVoiceAt = now + UnityEngine.Random.Range(7.0f, 13.0f);
                        try
                        {
                            EPhraseTrigger panic = UnityEngine.Random.value < 0.55f
                                ? EPhraseTrigger.OnEnemyGrenade
                                : EPhraseTrigger.GetBack;
                            bot.BotTalk?.TrySay(panic, false);
                        }
                        catch { }
                    }
                }
                else
                {
                    // Look up toward the buzzing sound / visible drone
                    try
                    {
                        bot.Steering?.LookToPoint(dronePos, hasLos ? 320f : 200f);
                    }
                    catch { }

                    // Alert voiceline when spotting or hearing the drone overhead
                    if (now >= st.NextVoiceAt)
                    {
                        st.NextVoiceAt = now + UnityEngine.Random.Range(9.0f, 16.0f);
                        try
                        {
                            EPhraseTrigger phrase = hasLos
                                ? (UnityEngine.Random.value < 0.5f ? EPhraseTrigger.Look : EPhraseTrigger.OnFirstContact)
                                : EPhraseTrigger.NoisePhrase;
                            bot.BotTalk?.TrySay(phrase, false);
                        }
                        catch { }
                    }
                }

                // Scatter-profile bots only shoot AA if the drone gets right on top of them (<16m); bold bots engage across full shootRange
                bool allowAaFire = st.SeenLastScan && CanBotFireWeapon(bot) && (!shouldScatterNow || sqrDist <= 16f * 16f);
                if (allowAaFire)
                {
                    _shooterCandidates.Add(st);
                }
            }

            ActiveTrackersCount = trackers;

            // Sort closest visible bots first and allow up to MaxSimultaneousShooters to open fire
            if (_shooterCandidates.Count > 1)
            {
                _shooterCandidates.Sort((a, b) =>
                    (a.Bot.Position - dronePos).sqrMagnitude.CompareTo((b.Bot.Position - dronePos).sqrMagnitude));
            }

            int activeFireCount = 0;
            for (int i = 0; i < _shooterCandidates.Count; i++)
            {
                if (_shooterCandidates[i].TriggerHeld)
                    activeFireCount++;
            }

            for (int i = 0; i < _shooterCandidates.Count && activeFireCount < MaxSimultaneousShooters; i++)
            {
                BotAaState st = _shooterCandidates[i];
                if (st.TriggerHeld || now < st.NextBurstAt)
                    continue;

                // Refresh scatter per burst so rounds spray realistically around the weaving drone
                st.AimJitter = UnityEngine.Random.insideUnitSphere * UnityEngine.Random.Range(0.45f, 1.35f);
                AimBotAtDrone(st.Bot, dronePos, droneVel, st.AimJitter);

                if (SetBotTrigger(st.Bot, true, releaseAim: false))
                {
                    st.TriggerHeld = true;
                    st.BurstEndAt = now + UnityEngine.Random.Range(0.20f, 0.48f);
                    st.NextBallisticCheckAt = now + 0.08f;
                    activeFireCount++;

                    if (now >= st.NextVoiceAt - 4f)
                    {
                        st.NextVoiceAt = now + UnityEngine.Random.Range(10f, 16f);
                        try { st.Bot.BotTalk?.TrySay(EPhraseTrigger.Fire, false); } catch { }
                    }
                }
            }

            ActiveShootersCount = activeFireCount;
        }

        private static void AimBotAtDrone(BotOwner bot, Vector3 dronePos, Vector3 droneVel, Vector3 aimJitter)
        {
            try
            {
                Vector3 botPos = bot.Position;
                float dist = Vector3.Distance(botPos, dronePos);
                // Slight imperfect lead on moving drone
                float leadTime = Mathf.Clamp(dist / 220f, 0f, 0.22f);
                Vector3 target = dronePos + droneVel * leadTime + aimJitter;

                bot.Steering?.LookToPoint(target, 360f);

                IBotAiming aiming = bot.AimingManager?.CurrentAiming;
                if (aiming != null)
                {
                    aiming.SetTarget(target);
                    aiming.NodeUpdate();
                }

                bot.WeaponManager?.ShootController?.SetAim(true);
            }
            catch { }
        }

        private static void EvaluateAntiAirRound(
            BotOwner bot,
            Vector3 dronePos,
            float droneSpeed,
            float droneRadius,
            Action<Vector3> onNearMiss,
            Action<Vector3> onDirectHit)
        {
            Vector3 muzzle = GetBotMuzzlePos(bot);
            float dist = Vector3.Distance(muzzle, dronePos);
            float maxShootDist = Mathf.Max(15f, FpvConfig.BotAntiAirShootDistance.Value);

            // Distance factor: close hovering (8m) is lethal; far (45m) is inaccurate
            float distFactor = Mathf.Clamp01(1f - (dist - 6f) / Mathf.Max(10f, maxShootDist));

            // Speed evasion factor: hovering (<3 m/s) = 1.0x; diving/weaving at 25 m/s = 0.18x!
            float speedFactor = Mathf.Lerp(1.0f, 0.16f, Mathf.Clamp01(droneSpeed / 26f));

            // Frame size factor: Baba Yaga 10" (0.28m) easier to hit than Whoop 3" (0.10m)
            float sizeFactor = Mathf.Clamp(droneRadius / 0.18f, 0.60f, 1.45f);

            float hitChance = Mathf.Clamp(
                0.015f + 0.15f * distFactor * speedFactor * sizeFactor * FpvConfig.BotAntiAirAccuracy.Value,
                0.005f,
                0.32f);

            float roll = UnityEngine.Random.value;
            if (roll < hitChance)
            {
                onDirectHit?.Invoke(muzzle);
            }
            else if (roll < hitChance + 0.45f * Mathf.Max(0.3f, distFactor))
            {
                onNearMiss?.Invoke(muzzle);
            }
        }

        private static bool IsBotBusyWithHumanCqb(BotOwner bot)
        {
            try
            {
                EnemyInfo goal = bot.Memory?.GoalEnemy;
                if (goal?.Person != null && !goal.Person.IsAI)
                {
                    if (goal.IsVisible || (bot.Memory.LastEnemyTimeSeen > 0f && (Time.time - bot.Memory.LastEnemyTimeSeen) <= 4f))
                        return true;
                }
            }
            catch { }
            return false;
        }

        private static bool CanBotFireWeapon(BotOwner bot)
        {
            try
            {
                BotWeaponManager wm = bot.WeaponManager;
                if (wm == null || wm.IsMelee || !wm.IsWeaponReady || !wm.HaveBullets)
                    return false;
                if (wm.Reload != null && wm.Reload.Reloading)
                    return false;
                return wm.ShootController != null;
            }
            catch
            {
                return false;
            }
        }

        private static bool SetBotTrigger(BotOwner bot, bool pressed, bool releaseAim)
        {
            if (bot == null)
                return false;

            try
            {
                IFirearmHandsController sc = bot.WeaponManager?.ShootController;
                if (sc == null)
                    return false;

                if (pressed)
                {
                    if (!sc.CanPressTrigger())
                        return false;
                    sc.SetTriggerPressed(true);
                    return true;
                }
                else
                {
                    sc.SetTriggerPressed(false);
                    if (releaseAim)
                    {
                        sc.SetAim(false);
                        bot.AimingManager?.CurrentAiming?.LoseTarget();
                    }
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private static Vector3 GetBotEyePos(BotOwner bot)
        {
            try
            {
                if (bot.PlayerBones?.Head != null)
                    return bot.PlayerBones.Head.position;
            }
            catch { }
            return bot.Position + new Vector3(0f, 1.55f, 0f);
        }

        /// <summary>
        /// Alerts surviving nearby bots to a drone detonation crater so they turn, shout,
        /// scatter if very close, or cautiously investigate the blast site without revealing the PMC.
        /// </summary>
        public static void NotifyBlastCrater(Vector3 craterPos, float radiusMeters = 65f)
        {
            if (!FpvConfig.CraterInvestigationEnabled.Value)
                return;

            try
            {
                IBotGame botGame = Singleton<IBotGame>.Instantiated ? Singleton<IBotGame>.Instance : null;
                BotsController bc = botGame?.BotsController;
                if (bc?.Bots?.BotOwners == null)
                    return;

                float radiusSqr = radiusMeters * radiusMeters;
                int alerted = 0;

                foreach (BotOwner bot in bc.Bots.BotOwners)
                {
                    if (bot == null || bot.IsDead || bot.BotState != EBotState.Active)
                        continue;
                    if (IsBotBusyWithHumanCqb(bot))
                        continue;

                    Vector3 delta = bot.Position - craterPos;
                    float sqrDist = delta.sqrMagnitude;
                    if (sqrDist > radiusSqr || sqrDist < 1.5f)
                        continue;

                    alerted++;
                    if (alerted > 10)
                        break;

                    try
                    {
                        bot.Steering?.LookToPoint(craterPos, 300f);
                        EPhraseTrigger trig = sqrDist < 24f * 24f
                            ? EPhraseTrigger.OnEnemyGrenade
                            : EPhraseTrigger.NoisePhrase;
                        bot.BotTalk?.TrySay(trig, false);

                        if (sqrDist < 18f * 18f)
                        {
                            // Very close survivors scramble away from the blast crater into cover
                            TryScatterBotToCover(bot, craterPos);
                        }
                        else if (sqrDist <= 58f * 58f && UnityEngine.Random.value < 0.55f)
                        {
                            // Mid-range squads cautiously move toward a perimeter vantage ~10-16m from crater
                            Vector3 flatDir = new Vector3(delta.x, 0f, delta.z);
                            if (flatDir.sqrMagnitude > 0.1f)
                            {
                                flatDir.Normalize();
                                Vector3 side = Vector3.Cross(Vector3.up, flatDir) * UnityEngine.Random.Range(-6f, 6f);
                                Vector3 approach = craterPos + flatDir * UnityEngine.Random.Range(10f, 16f) + side;
                                if (NavMesh.SamplePosition(approach, out NavMeshHit navHit, 6f, NavMesh.AllAreas))
                                {
                                    bot.GoToPoint(navHit.position, true, -1f, false, true, true, false);
                                }
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static bool ShouldBotScatterFromDrone(BotOwner bot)
        {
            if (bot == null)
                return false;

            try
            {
                WildSpawnType role = bot.Profile?.Info?.Settings?.Role ?? WildSpawnType.assault;
                // Bosses, followers, raiders, rogues, cultists & elite faction squads hold ground and shoot AA
                if (role == WildSpawnType.pmcBot || role == WildSpawnType.exUsec || role == WildSpawnType.bossKnight
                    || role == WildSpawnType.followerBigPipe || role == WildSpawnType.followerBirdEye
                    || role == WildSpawnType.bossKilla || role == WildSpawnType.bossTagilla
                    || role == WildSpawnType.bossBully || role == WildSpawnType.bossKojaniy
                    || role == WildSpawnType.bossGluhar || role == WildSpawnType.bossSanitar
                    || role == WildSpawnType.bossZryachiy || role == WildSpawnType.bossBoar
                    || role == WildSpawnType.bossKolontay || role == WildSpawnType.bossPartisan)
                {
                    return false;
                }

                // Deterministic per-bot personality split: ~58% of Scavs and ~42% of PMCs break for cover first
                bool isPmc = role == WildSpawnType.pmcUSEC || role == WildSpawnType.pmcBEAR;
                int hash = Math.Abs(bot.Id * 2654435761.GetHashCode());
                float roll = (hash % 100) / 100f;
                return isPmc ? (roll < 0.42f) : (roll < 0.58f);
            }
            catch
            {
                return false;
            }
        }

        private static void TryScatterBotToCover(BotOwner bot, Vector3 threatPos)
        {
            if (bot == null)
                return;

            try
            {
                Vector3 away = bot.Position - threatPos;
                away.y = 0f;
                if (away.sqrMagnitude < 0.25f)
                    away = UnityEngine.Random.insideUnitSphere;
                away.y = 0f;
                away.Normalize();

                // Add lateral break angle so bots zig-zag out of the dive vector instead of running straight away
                float angle = (bot.Id % 2 == 0 ? 1f : -1f) * UnityEngine.Random.Range(32f, 72f);
                Vector3 escapeDir = Quaternion.Euler(0f, angle, 0f) * away;
                Vector3 candidate = bot.Position + escapeDir * UnityEngine.Random.Range(8.5f, 14.5f);

                if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, 5.5f, NavMesh.AllAreas))
                {
                    bot.GoToPoint(hit.position, true, -1f, false, true, true, false);
                    bot.Mover?.Sprint(true);
                }
            }
            catch { }
        }

        private static Vector3 GetBotMuzzlePos(BotOwner bot)
        {
            try
            {
                if (bot.WeaponRoot != null)
                    return bot.WeaponRoot.position;
            }
            catch { }
            return bot.Position + new Vector3(0f, 1.40f, 0f);
        }
    }
}
