using BepInEx;
using BepInEx.Logging;

namespace FpvDrone
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.emu.fpvdrone";
        public const string PluginName = "FpvDrone";
        public const string PluginVersion = "2.3.1";

        internal static Plugin Instance { get; private set; }
        internal static ManualLogSource Log { get; private set; }

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            FpvConfig.Init(Config);
            Patches.Apply();

            Log.LogInfo($"{PluginName} v{PluginVersion} loaded (SPT 4.1.6). [{FpvConfig.ToggleDroneHotkey.Value}] Launch  [{FpvConfig.KeyCyclePreset.Value}] Cycle Kit  [{FpvConfig.KeyCalibrateRadio.Value}] Radio Calibrate.");
        }

        private void OnDestroy()
        {
            Patches.Remove();
        }
    }
}
