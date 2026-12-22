using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using EFT;
using EFT.CameraControl;
using HarmonyLib;
using Koenigz.PerfectCulling;
using UnityEngine;

namespace FpvDrone
{
    internal static class Patches
    {
        private static Harmony _harmony;
        private static FieldInfo _modifierBlockField;
        private static bool _joystickBlockStripped;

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

                // Fix BepInEx KeyboardShortcut.ModifierKeyTest blocking F12 / F6 / Ctrl+F5 whenever a RadioMaster/USB HID
                // radio switch is latched ON as a Unity JoystickButton!
                _modifierBlockField = AccessTools.Field(typeof(KeyboardShortcut), "_modifierBlockKeyCodes");
                var modKeyTest = AccessTools.Method(typeof(KeyboardShortcut), "ModifierKeyTest");
                if (_modifierBlockField != null && modKeyTest != null)
                {
                    StripJoystickButtonsFromBepInExShortcuts();
                    var modPrefix = AccessTools.Method(typeof(Patches), nameof(KeyboardShortcut_ModifierKeyTest_Prefix));
                    _harmony.Patch(modKeyTest, prefix: new HarmonyMethod(modPrefix));
                    Plugin.Log?.LogInfo("Applied BepInEx KeyboardShortcut joystick-switch fix (F12/F6/hotkeys immune to latched FPV radio switches).");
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

        private static void KeyboardShortcut_ModifierKeyTest_Prefix()
        {
            if (!_joystickBlockStripped)
            {
                StripJoystickButtonsFromBepInExShortcuts();
            }
        }

        private static void StripJoystickButtonsFromBepInExShortcuts()
        {
            if (_modifierBlockField == null)
                return;

            try
            {
                KeyCode[] existing = _modifierBlockField.GetValue(null) as KeyCode[];
                IEnumerable<KeyCode> source = existing ?? UnityInput.Current?.SupportedKeyCodes;
                if (source == null)
                    return;

                var filtered = new List<KeyCode>(180);
                foreach (KeyCode k in source)
                {
                    if (k == KeyCode.None) continue;
                    if (k >= KeyCode.Mouse0 && k <= KeyCode.Mouse6) continue;
                    // Exclude ALL Unity joystick buttons (JoystickButton0 .. Joystick8Button19) so latched FPV radio switches never block F12/F6!
                    if (k >= KeyCode.JoystickButton0) continue;
                    filtered.Add(k);
                }

                _modifierBlockField.SetValue(null, filtered.ToArray());
                _joystickBlockStripped = true;
            }
            catch { }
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
