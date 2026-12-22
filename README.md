# SPT-FpvDrone

[![SPT Version](https://img.shields.io/badge/SPT-4.1.6-orange.svg)](https://sp-tarkov.com/)
[![Framework](https://img.shields.io/badge/.NET-netstandard2.1-512BD4.svg)](https://dotnet.microsoft.com/)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

**SPT-FpvDrone** is a BepInEx client mod for **Single Player Tarkov (SPT 4.1.6)** that adds Velocidrone/Liftoff-inspired Newtonian FPV combat quadcopters, native 8-channel USB HID radio controller support (EdgeTX / RadioMaster Pocket), tactical belly-cam bombing with thermal imaging, an **`ORLAN-10` Recon UAV Battle-Damage-Assessment (BDA) Kill-Cam**, live **Enemy Kamikaze FPV Drone Threats**, realistic AI anti-air & scatter behavior, and an authentic analog 5.8 GHz goggle HUD.

---

## Features

### Authentic Betaflight 4.4+ & Velocidrone-Grade Flight Physics (`v2.7.0`)
- **Newtonian Mass-Scaled Quad Physics:** Dynamic payload mass (heavier with loaded bombs, lighter after drops), realistic BLDC motor spool lag, vertical inflow unloading during high-speed dives, quadratic brushless thrust curve, Airmode idle floor, battery voltage sag droop, blade-flapping torque, and Vortex Ring State (VRS) propwash buffeting.
- **Quaternion Cascaded PD Attitude & Rate Control** (`Angle`, `Horizon`, and full `Acro` modes — zero gimbal lock) with Betaflight Actual Rates & Classic Super-Rate curves and configurable `GravityScale` (`1.10` default for realistic wide-FOV weight).
- **4 Ready-to-Fly Drone Presets** (cycle pre-launch with `F8`) + `Custom` F12 tuning:
  - `STRIKE-7 PG7V` — 7" kamikaze quad with bent copper contact-wire fuse and heavy PG-7V warhead.
  - `BABA-YAGA 10` — 10" heavy bomber carrying 6× VOG-25 grenades with armable backup kamikaze contact wires.
  - `FREESTYLE-5` — High-agility 5" ripper with 1× VOG-25 and armable impact fuse.
  - `WHOOP-3 CQB` — Compact 3" indoor ducted scout/strike quad.

### Recon UAV BDA Kill-Cam (`ORLAN-10`) & 3D Recon Ping (`G`)
- **High-Altitude Recon Orbit Kill-Cam:** Optional automatic handoff after kamikaze or bomb detonations to an orbiting high-altitude **ORLAN-10** observation feed (`DAY / THERMAL WHOT / NVG`) showing live blast smoke, fleeing bots, and an automated **KIA counter**.
- **3D Laser Recon Waypoint (`G`):** Press `G` in-flight or during the UAV BDA feed to drop a tactical 3D recon marker that remains visible on-foot after exiting your goggles (does not interfere with your on-foot grenade key).

### Enemy Kamikaze FPV Drone Threat (`EnemyFpvThreat`)
- **Symmetric Drone Warfare:** Hostile kamikaze FPV drones periodically hunt your PMC (configurable interval, dive speed, HP, audio volume, and `EnemyFpvOnlyDuringHuntMode` toggle + instant `F12` test spawn). Listen for the approaching high-pitched buzzing dive and shoot it out of the sky before impact.

### Native 8-Channel USB HID Radio Support (`hid.dll` + `winmm.dll` Fallback)
- Non-blocking overlapped Win32 `hid.dll` / `setupapi.dll` background reader with full 11-bit resolution (`CH1..CH8` + buttons) and zero per-frame GC allocations.
- Out-of-the-box **EdgeTX / RadioMaster Pocket (AETR)** mapping (`CH1–CH4` sticks, `CH5 SA` drop bomb, `CH6 SB` 3-pos flight mode, `CH7 SC` 3-pos Nose / Belly DAY / Belly Thermal WHOT, `CH8 SD` warhead ARM/DISARM) plus TBS/Spektrum, DJI, Gamepad, and Keyboard+Mouse fallback.
- **BepInEx `F12` Latched-Switch Fix:** Automatically strips latched USB joystick buttons from `KeyboardShortcut` modifier checks so `F12` and other mod hotkeys always work reliably even while a RadioMaster Pocket is plugged in with switches flipped.
- Built-in **10-Second Interactive Stick Auto-Calibration Wizard (`F10`)** and Live 8-Axis Stick Monitor.

### Physical Deployment, Ground Takeoff & Operator Immersion
- **1st-Person Physical Deploy (`F7`):** Smoothly crouches your PMC, sets the 3D quadcopter onto the raycasted ground pad ~1.2m ahead while spooling props with a synthesized **BLHeli_S 5-tone ESC startup chime**, pulls down a padded matte-black FPV goggle visor with strap-click SFX, locks onto **5.8 GHz Raceband R8**, and hands control to the drone sitting on the ground for a real liftoff.
- **3D Operator Props:** Attaches procedural 3D FPV goggles (dual 5.8 GHz lollipop & patch antennas) and a RadioMaster-style RC transmitter to your crouched PMC so you see yourself operating the drone if you fly back past your cover.
- **Instant Combat Override:** Taking damage or dying mid-deploy or mid-flight exits in **0 ms** with full weapon/movement control restored immediately.

### AI Anti-Air Defense, Scatter & Crater Investigation
- **Realistic Bot Anti-Air:** Nearby Scavs & PMCs hear the drone within throttle-scaled range (`~55m`, keeping high-altitude recon stealthy), shout alert voicelines, aim skyward, and fire real bursts at the drone — **without revealing your hidden PMC**.
- **Bot Scatter & Crater Investigation:** Nearby bots physically dive/scatter away from an armed diving drone and investigate bomb blast craters afterward.
- **Near-Miss & Damage Model:** Fast weaving dives evade most fire; hovering draws supersonic bullet snaps, analog VTX sync-tears, prop damage (`PROP DMG` flutter & thrust loss), and violent death-spiral shoot-downs (`DRONE SHOT DOWN`).
- **Real EFT Munitions:** Dropped VOG-25/F-1/RGD-5/M67 bombs and kamikaze warheads route through EFT's `Grenade.Explosion` + `SharedBallisticsCalculator` for full fragmentation, damage, and kill credit.

### Drone-Centered LOD, ORBIT Wake & Refined Motor Audio
- Disables baked Umbra sky-cell occlusion holes while airborne (toggleable in `F12`), projects `PerfectCullingCamera.ObservePosition` into valid ground-level baked cells, wakes **ORBIT** sleeping bots within `180m` of the airborne drone (`DroneOrbitWakeRadiusMeters`), and cleanly restores every setting on exit.
- **Refined Procedural Audio:** Low-pass filtered brushless motor sound (`MotorAudioVolume = 0.32` default so motors sound realistic without ear fatigue), speed-reactive wind rush, VRS propwash rumble, bomb-drop servo clunk, BLHeli arming chirps, bullet cracks, and hit crunches (zero external audio files required).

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

## Requirements

- **SPT 4.1.6** (EFT `0.16.9.40743`, BepInEx `5.4.23.5`)
- **Optional Soft Interop:** `ORBIT` (airborne drone bot wake), `SPT-HunterDirector` (enemy FPV hunt-mode gating), `SPT-ArcadeKillStreak` (`BIDEN BLAST!` drone kill popup).

---

## Installation (SPT 4.1.6)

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
