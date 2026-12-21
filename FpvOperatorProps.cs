using System;
using EFT;
using UnityEngine;

namespace FpvDrone
{
    /// <summary>
    /// Lightweight procedural 3D operator props attached dynamically to the player's PMC while flying:
    /// - Matte-black FPV Goggles with foam rim, dual 5.8GHz lollipop/patch antennas, and green power LED
    /// - Compact RadioMaster-style RC Transmitter with twin metallic gimbals, ELRS T-antenna, and glowing OLED
    /// Oriented each LateUpdate directly from PlayerBones.Head / Ribcage + LookDirection so bone-local axis
    /// quirks never flip props upside-down. Guaranteed cleanup of all GameObjects and owned Materials.
    /// </summary>
    internal sealed class FpvOperatorProps : IDisposable
    {
        private GameObject _gogglesRoot;
        private GameObject _radioRoot;
        private Material[] _ownedMaterials;
        private bool _visible;

        public void EnsureBuilt()
        {
            if (_gogglesRoot != null && _radioRoot != null)
                return;

            Cleanup();

            Shader shader = Shader.Find("Standard") ?? Shader.Find("Diffuse") ?? Shader.Find("Unlit/Color");
            var bodyMat = new Material(shader) { color = new Color(0.08f, 0.09f, 0.10f, 1f) };
            var foamMat = new Material(shader) { color = new Color(0.16f, 0.16f, 0.17f, 1f) };
            var lensMat = new Material(shader) { color = new Color(0.04f, 0.06f, 0.09f, 1f) };
            var metalMat = new Material(shader) { color = new Color(0.55f, 0.57f, 0.60f, 1f) };
            var redCapMat = new Material(shader) { color = new Color(0.75f, 0.12f, 0.10f, 1f) };
            var oledMat = new Material(shader) { color = new Color(0.22f, 0.88f, 0.42f, 1f) };
            _ownedMaterials = new[] { bodyMat, foamMat, lensMat, metalMat, redCapMat, oledMat };

            // 1. FPV Goggles Rig (FatShark / Skyzone / Walksnail combat silhouette)
            _gogglesRoot = new GameObject("FpvOperatorGoggles");
            CreatePart(_gogglesRoot.transform, "VisorShell", PrimitiveType.Cube,
                Vector3.zero, Vector3.zero, new Vector3(0.175f, 0.072f, 0.075f), bodyMat);
            CreatePart(_gogglesRoot.transform, "FoamRim", PrimitiveType.Cube,
                new Vector3(0f, 0f, -0.036f), Vector3.zero, new Vector3(0.182f, 0.078f, 0.018f), foamMat);
            CreatePart(_gogglesRoot.transform, "Faceplate", PrimitiveType.Cube,
                new Vector3(0f, 0f, 0.038f), Vector3.zero, new Vector3(0.155f, 0.056f, 0.008f), lensMat);
            // Head strap band
            CreatePart(_gogglesRoot.transform, "StrapL", PrimitiveType.Cube,
                new Vector3(-0.090f, 0f, -0.095f), Vector3.zero, new Vector3(0.008f, 0.032f, 0.16f), foamMat);
            CreatePart(_gogglesRoot.transform, "StrapR", PrimitiveType.Cube,
                new Vector3(0.090f, 0f, -0.095f), Vector3.zero, new Vector3(0.008f, 0.032f, 0.16f), foamMat);
            // Left 5.8GHz Omni Lollipop Antenna (stalk + red spherical radome)
            CreatePart(_gogglesRoot.transform, "OmniStalk", PrimitiveType.Cylinder,
                new Vector3(-0.072f, 0.068f, 0.025f), new Vector3(0f, 0f, 12f), new Vector3(0.007f, 0.038f, 0.007f), metalMat);
            CreatePart(_gogglesRoot.transform, "OmniCap", PrimitiveType.Sphere,
                new Vector3(-0.080f, 0.106f, 0.025f), Vector3.zero, new Vector3(0.024f, 0.024f, 0.024f), redCapMat);
            // Right 5.8GHz Directional Patch Antenna
            CreatePart(_gogglesRoot.transform, "PatchAnt", PrimitiveType.Cube,
                new Vector3(0.065f, 0.048f, 0.042f), new Vector3(-8f, 0f, 0f), new Vector3(0.046f, 0.046f, 0.012f), foamMat);
            // Tiny green power LED
            CreatePart(_gogglesRoot.transform, "PowerLed", PrimitiveType.Sphere,
                new Vector3(0.072f, -0.018f, 0.042f), Vector3.zero, new Vector3(0.009f, 0.009f, 0.009f), oledMat);

            // 2. RadioMaster Pocket / EdgeTX RC Transmitter
            _radioRoot = new GameObject("FpvOperatorRadio");
            CreatePart(_radioRoot.transform, "Chassis", PrimitiveType.Cube,
                Vector3.zero, Vector3.zero, new Vector3(0.165f, 0.036f, 0.105f), bodyMat);
            // Glowing green telemetry OLED screen
            CreatePart(_radioRoot.transform, "OledScreen", PrimitiveType.Cube,
                new Vector3(0f, 0.019f, -0.018f), Vector3.zero, new Vector3(0.044f, 0.004f, 0.024f), oledMat);
            // Left & Right gimbals (bezel + metallic stick)
            CreatePart(_radioRoot.transform, "GimbalBaseL", PrimitiveType.Cylinder,
                new Vector3(-0.048f, 0.018f, 0.006f), Vector3.zero, new Vector3(0.038f, 0.006f, 0.038f), foamMat);
            CreatePart(_radioRoot.transform, "GimbalStickL", PrimitiveType.Cylinder,
                new Vector3(-0.048f, 0.032f, 0.006f), new Vector3(12f, 0f, 0f), new Vector3(0.006f, 0.014f, 0.006f), metalMat);
            CreatePart(_radioRoot.transform, "GimbalBaseR", PrimitiveType.Cylinder,
                new Vector3(0.048f, 0.018f, 0.006f), Vector3.zero, new Vector3(0.038f, 0.006f, 0.038f), foamMat);
            CreatePart(_radioRoot.transform, "GimbalStickR", PrimitiveType.Cylinder,
                new Vector3(0.048f, 0.032f, 0.006f), new Vector3(-8f, 0f, 8f), new Vector3(0.006f, 0.014f, 0.006f), metalMat);
            // Top ELRS 2.4GHz T-Antenna
            CreatePart(_radioRoot.transform, "ElrsStem", PrimitiveType.Cylinder,
                new Vector3(0f, 0.006f, 0.072f), new Vector3(90f, 0f, 0f), new Vector3(0.008f, 0.025f, 0.008f), foamMat);
            CreatePart(_radioRoot.transform, "ElrsTBar", PrimitiveType.Cube,
                new Vector3(0f, 0.006f, 0.098f), Vector3.zero, new Vector3(0.125f, 0.010f, 0.012f), bodyMat);

            SetVisible(false);
        }

        public void SetVisible(bool visible)
        {
            _visible = visible;
            if (_gogglesRoot != null && _gogglesRoot.activeSelf != visible)
                _gogglesRoot.SetActive(visible);
            if (_radioRoot != null && _radioRoot.activeSelf != visible)
                _radioRoot.SetActive(visible);
        }

        public void UpdateTransform(Player player)
        {
            if (!_visible || player == null || _gogglesRoot == null || _radioRoot == null)
                return;

            try
            {
                Vector3 look = player.LookDirection;
                if (look.sqrMagnitude < 0.001f)
                    look = player.Transform != null ? player.Transform.forward : Vector3.forward;
                look.Normalize();

                Vector3 flatFwd = new Vector3(look.x, 0f, look.z);
                if (flatFwd.sqrMagnitude < 0.001f)
                    flatFwd = player.Transform != null ? player.Transform.forward : Vector3.forward;
                flatFwd.Normalize();

                Vector3 headPos = player.PlayerBones?.Head != null
                    ? player.PlayerBones.Head.position
                    : (player.Transform.position + Vector3.up * 1.42f);

                // Tilt goggles slightly downward as operator looks down at radio / immersed in flight
                Vector3 goggleLook = (flatFwd * 0.92f + Vector3.down * 0.32f).normalized;
                Quaternion goggleRot = Quaternion.LookRotation(goggleLook, Vector3.up);
                Vector3 gogglePos = headPos + goggleLook * 0.095f + Vector3.up * 0.015f;
                _gogglesRoot.transform.SetPositionAndRotation(gogglePos, goggleRot);

                Vector3 chestPos = player.PlayerBones?.Ribcage != null
                    ? player.PlayerBones.Ribcage.position
                    : (headPos + Vector3.down * 0.34f);

                Quaternion radioRot = Quaternion.LookRotation(flatFwd, Vector3.up) * Quaternion.Euler(28f, 0f, 0f);
                Vector3 radioPos = chestPos + flatFwd * 0.27f + Vector3.down * 0.07f;
                _radioRoot.transform.SetPositionAndRotation(radioPos, radioRot);
            }
            catch { }
        }

        private static void CreatePart(Transform parent, string name, PrimitiveType type, Vector3 localPos, Vector3 localEuler, Vector3 localScale, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            var col = go.GetComponent<Collider>();
            if (col != null)
            {
                col.enabled = false;
                UnityEngine.Object.DestroyImmediate(col);
            }
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localEulerAngles = localEuler;
            go.transform.localScale = localScale;
            var r = go.GetComponent<Renderer>();
            if (r != null)
            {
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }
        }

        public void Cleanup()
        {
            _visible = false;
            if (_gogglesRoot != null)
            {
                UnityEngine.Object.Destroy(_gogglesRoot);
                _gogglesRoot = null;
            }
            if (_radioRoot != null)
            {
                UnityEngine.Object.Destroy(_radioRoot);
                _radioRoot = null;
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
        }

        public void Dispose()
        {
            Cleanup();
        }
    }
}
