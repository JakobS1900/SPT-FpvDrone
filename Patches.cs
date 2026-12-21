using System;
using EFT;
using EFT.CameraControl;
using HarmonyLib;
using Koenigz.PerfectCulling;

namespace FpvDrone
{
    internal static class Patches
    {
        private static Harmony _harmony;

        public static void Apply()
        {
            _harmony = new Harmony(Plugin.PluginGuid);

            try
            {
                var onGameStarted = AccessTools.Method(typeof(GameWorld), nameof(GameWorld.OnGameStarted));
                var onGameStartedPostfix = AccessTools.Method(typeof(Patches), nameof(GameWorld_OnGameStarted_Postfix));
                _harmony.Patch(onGameStarted, postfix: new HarmonyMethod(onGameStartedPostfix));

                var camLateUpdate = AccessTools.Method(typeof(PlayerCameraController), nameof(PlayerCameraController.LateUpdate));
                var camLateUpdatePrefix = AccessTools.Method(typeof(Patches), nameof(PlayerCameraController_LateUpdate_Prefix));
                _harmony.Patch(camLateUpdate, prefix: new HarmonyMethod(camLateUpdatePrefix));

                var pccUpdate = AccessTools.Method(typeof(PerfectCullingCamera), "Update");
                if (pccUpdate != null)
                {
                    var pccUpdatePostfix = AccessTools.Method(typeof(Patches), nameof(PerfectCullingCamera_Update_Postfix));
                    _harmony.Patch(pccUpdate, postfix: new HarmonyMethod(pccUpdatePostfix));
                }

                Plugin.Log?.LogInfo("Applied Harmony patches (GameWorld.OnGameStarted, PlayerCameraController.LateUpdate, PerfectCullingCamera.Update).");
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogError($"Failed to apply Harmony patches: {ex}");
            }
        }

        public static void Remove()
        {
            _harmony?.UnpatchSelf();
            _harmony = null;
        }

        private static void GameWorld_OnGameStarted_Postfix(GameWorld __instance)
        {
            if (__instance == null)
                return;

            var existing = __instance.gameObject.GetComponent<FpvDroneController>();
            if (existing == null)
            {
                existing = __instance.gameObject.AddComponent<FpvDroneController>();
            }
            existing.Initialize(__instance);
        }

        private static bool PlayerCameraController_LateUpdate_Prefix()
        {
            return !FpvDroneController.IsFlying;
        }

        private static void PerfectCullingCamera_Update_Postfix(PerfectCullingCamera __instance)
        {
            if (!FpvDroneController.IsFlying || !FpvConfig.FollowDroneLodBoost.Value || __instance == null)
                return;

            var inst = FpvDroneController.ActiveInstance;
            if (inst != null && inst.HasCullingObservePos)
            {
                __instance.ObservePosition = inst.CurrentCullingObservePos;
            }
        }
    }
}
