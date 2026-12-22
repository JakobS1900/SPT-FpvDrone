# SPT-FpvDrone

[![SPT Version](https://img.shields.io/badge/SPT-4.1.6-orange.svg)](https://sp-tarkov.com/)
[![Framework](https://img.shields.io/badge/.NET-netstandard2.1-512BD4.svg)](https://dotnet.microsoft.com/)
[![Release](https://img.shields.io/badge/Release-v2.7.0-0ea5e9.svg)](https://github.com/JakobS1900/SPT-FpvDrone/releases/tag/v2.7.0)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

<p align="center">
  <img src="docs/media/nexus_cover_1920x1080.png" alt="SPT-FpvDrone v2.7.0 Banner" width="100%" />
</p>

**SPT-FpvDrone** is a BepInEx client mod for **Single Player Tarkov (SPT 4.1.6)** that adds Velocidrone/Liftoff-inspired Newtonian FPV combat quadcopters, native 8-channel USB HID radio controller support (EdgeTX / RadioMaster Pocket), tactical belly-cam bombing with thermal imaging, an **`ORLAN-10` Recon UAV Battle-Damage-Assessment (BDA) Kill-Cam**, live **Enemy Kamikaze FPV Drone Threats**, realistic AI anti-air & scatter behavior, and an authentic analog 5.8 GHz goggle HUD.

> **Portfolio Showcase & Commercial Videos:**
> - **Interactive Portfolio Page:** [docs/index.html](docs/index.html) *(GitHub Pages ready)*
> - **Official 16:9 Commercial & 9:16 Instagram Reel:** Attached to [Release v2.7.0](https://github.com/JakobS1900/SPT-FpvDrone/releases/tag/v2.7.0) *(produced with ArtCraft Suite — EffectCraft + FilmCraft — featuring original soundtrack "At The Mall In 2009")*

---

## Live Gameplay Showcase

| Live RadioMaster Pocket 8-Ch USB HID Liftoff | Direct Kamikaze Strike + `ORLAN-10` BDA Kill-Cam |
| :---: | :---: |
| ![Live RadioMaster Pocket Handcam Takeoff](docs/media/fpv_launch_handcam.gif) | ![Sawmill Kamikaze Dive & ORLAN-10 Kill-Cam](docs/media/fpv_strike_bda.gif) |
| *Real glowing RadioMaster Pocket sticks controlling snowy Woods takeoff* | *Vertical dive onto Sawmill -> EFT explosion -> live ORLAN-10 BDA feed* |

---

## Engineering & Architecture Portfolio Summary

| Subsystem | Implementation Highlights |
|---|---|
| **USB HID Input Engine** | Lock-free overlapped Win32 `hid.dll` / `setupapi.dll` reader (with `winmm.dll` fallback), 11-bit 8-channel axis + switch decoding, 0 B/frame GC allocations, interactive 10s calibration wizard (`F10`), and Harmony fix preventing latched joystick switches from blocking BepInEx `F12`. |
| **Newtonian Flight Model** | Quaternion cascaded PD attitude/rate controller (`Angle`/`Horizon`/`Acro`), Betaflight 4.4+ Actual Rates, dynamic payload mass, BLDC motor spool lag, vertical axial-inflow unloading, battery sag droop, blade-flapping torque, and VRS propwash buffeting. |
| **Culling & World Sync** | Harmony postfix on `PerfectCullingCamera.Update` projects airborne observation into valid ground-level baked cells, disables Umbra sky-cell holes, boosts terrain LOD cleanly on exit, and soft-reflects `ORBIT` to wake bots within `180m` of the drone. |
| **Procedural DSP Audio** | 100% runtime-synthesized low-pass brushless motor whine (`MotorAudioVolume`), speed-reactive wind rush, VRS rumble, BLHeli_S 5-tone ESC startup chime, servo drop clunk, supersonic bullet cracks, and analog VTX sync-tear noise — zero external audio dependencies. |
| **Tactical AI & Munitions** | Routes bomb drops & warheads through EFT `Grenade.Explosion` + `SharedBallisticsCalculator`; drives throttle-scaled bot hearing, skyward anti-air bursts, cover scatter, crater investigation, and hostile shootable kamikaze FPV drones (`BallisticCollider`). |

---

## Features

### Authentic Betaflight 4.4+ & Velocidrone-Grade Flight Physics (`v2.7.0`)
- **4 Ready-to-Fly Drone Presets** (cycle pre-launch with `F8`) + `Custom` F12 tuning:
  - `STRIKE-7 PG7V` — 7" kamikaze quad with bent copper contact-wire fuse and heavy PG-7V warhead.
  - `BABA-YAGA 10` — 10" heavy bomber carrying 6× VOG-25 grenades with armable backup kamikaze contact wires.
  - `FREESTYLE-5` — High-agility 5" ripper with 1× VOG-25 and armable impact fuse.
  - `WHOOP-3 CQB` — Compact 3" indoor ducted scout/strike quad.

### Recon UAV BDA Kill-Cam (`ORLAN-10`) & 3D Recon Ping (`G`)
- **High-Altitude Recon Orbit Kill-Cam:** Optional automatic handoff after kamikaze or bomb detonations to an orbiting high-altitude **ORLAN-10** observation feed (`DAY / THERMAL WHOT / NVG`) showing live blast smoke, fleeing bots, and an automated **KIA counter**.
- **3D Laser Recon Waypoint (`G`):** Press `G` in-flight or during the UAV BDA feed to drop a tactical 3D recon marker that remains visible on-foot after exiting your goggles (does not interfere with your on-foot grenade key).

### Enemy Kamikaze FPV Drone Threat (`EnemyFpvThreat`)
- **Symmetric Drone Warfare:** Hostile kamikaze FPV drones periodically hunt your PMC (configurable interval, dive speed, HP, audio volume, and `EnemyFpvOnlyDuringHuntMode` toggle + instant `F12` test spawn). Shoot incoming drones right out of the sky with any rifle or shotgun.

### Physical Deployment, Ground Takeoff & Operator Immersion
- **1st-Person Physical Deploy (`F7`):** Smoothly crouches your PMC, sets the 3D quadcopter onto the raycasted ground pad ~1.2m ahead while spooling props with a synthesized **BLHeli_S 5-tone ESC startup chime**, pulls down a padded matte-black FPV goggle visor, locks onto **5.8 GHz Raceband R8**, and hands control to the drone sitting on the ground for a real liftoff.
- **3D Operator Props:** Attaches procedural 3D FPV goggles and a RadioMaster-style RC transmitter to your crouched PMC so you see yourself operating the drone if you fly back past your cover.
- **Instant Combat Override:** Taking damage or dying mid-deploy or mid-flight exits in **0 ms** with full weapon/movement control restored immediately.

---

## Controls

| Action | RadioMaster Pocket (EdgeTX HID) | Keyboard / Mouse |
|---|---|---|
| Launch / Exit Drone (tap mid-deploy to skip) | — | `F7` |
| Cycle Drone Preset (pre-launch) | — | `F8` |
| Stick Auto-Calibration Wizard | — | `F10` |
| Roll / Pitch / Throttle / Yaw | `CH1 / CH2 / CH3 / CH4` (`AETR`) | `W/A/S/D`, `Q/E`, `Shift/Ctrl`, Mouse |
| Drop Bomb | `CH5 (SA)` | `Space` |
| Flight Mode (`ANGLE / HORIZON / ACRO`) | `CH6 (SB 3-pos)` | `M` |
| Camera (`NOSE / BELLY DAY / THERMAL WHOT`) | `CH7 (SC 3-pos)` | `B` / `C` |
| Arm / Disarm Kamikaze Warhead | `CH8 (SD)` | `R` |
| 3D Recon Ping (in-flight / UAV BDA) | — | `G` |
| Manual Kamikaze Detonate | Button 2 | `X` |
| Open Mod Settings | — | `F12` (BepInEx ConfigurationManager) |

---

## Requirements & Installation (SPT 4.1.6)

- **Required:** SPT `4.1.6` (EFT `0.16.9.40743`, BepInEx `5.4.23.5`)
- **Optional Soft Interop:** `ORBIT` (airborne drone bot wake), `SPT-HunterDirector` (enemy FPV hunt-mode gating), `SPT-ArcadeKillStreak` (`BIDEN BLAST!` drone kill popup).

1. Download `SPT-FpvDrone-v2.7.0.zip` from [Releases](../../releases).
2. Extract into your SPT root folder so the plugin lands at:
   ```text
   <SPT_ROOT>/BepInEx/plugins/FpvDrone/FpvDrone.dll
   ```
3. Launch `SPT.Server` and `SPT.Launcher`. Tune all flight, radio, weapon, UAV BDA, enemy FPV, anti-air, and deploy settings in-game via **`F12`**.

---

## Building from Source

Requires **.NET SDK 8.0 / 9.0** and an existing **SPT 4.1.6** installation (game assemblies are referenced locally and never redistributed in this repo).

```powershell
# 1. Copy Directory.Build.props.example -> Directory.Build.props and set <SptRoot>
Copy-Item Directory.Build.props.example Directory.Build.props

# 2. Build Release DLL
dotnet build FpvDrone.csproj -c Release

# 3. Or build & package a Nexus/GitHub release zip
.\build-release.ps1 -SptRoot "C:\Path\To\SPT"
```

---

## License

Released under the [MIT License](LICENSE).
