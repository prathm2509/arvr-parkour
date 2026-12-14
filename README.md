# Row, Curl, Launch: a VR parkour you power with your body

A Meta Quest 3 / 3S game where getting around a parkour course **is** the workout:

- you **row** to move;
- you **curl a stone** to charge a **slingshot**;
- you **lock a T-shaped object** into place, corner by corner, at three stations;
- the whole valley starts **frozen and only thaws where you row fast**, so the world shows how hard you worked.

It's built on the course sandbox of *Interaction in Virtual and Augmented Reality* (TU Darmstadt, Human-Computer Interaction group, winter term 2026/27). It runs on the headset and its two controllers alone, with no extra sensors.

## Demo

| Row fast: the frozen valley melts | The slingshot through frozen coins |
|---|---|
| ![Rowing fast melts the snow](docs/media/demo1_row_fast_melts.gif) | ![Slingshot launch from a jump pad](docs/media/demo2_slingshot.gif) |
| [full-quality clip](docs/media/demo1_row_fast_melts.mp4) | [full-quality clip](docs/media/demo2_slingshot.mp4) |

| Lock the T, corner by corner | The finish |
|---|---|
| ![Locking the T's corners at a station](docs/media/demo3_lock_the_t.gif) | ![Crossing the finish](docs/media/demo4_finish.gif) |
| [full-quality clip](docs/media/demo3_lock_the_t.mp4) | [full-quality clip](docs/media/demo4_finish.mp4) |

*Recorded in the headset during a full run (3 min 43 s, 65 of 69 coins, score 94 of 100).*

## What it does

**Moving: rowing.** Hold the grip and pull your hands to your chest:
- each pull adds speed and you glide like a boat;
- both hands together push harder;
- hills slow you down or roll you along, and rivers add water drag;
- speed is capped at 6.5 m/s and a comfort vignette darkens the edges of the view at speed, against motion sickness.

**Powering up: the stone.** Pick a 2, 5 or 10 kg stone from a rack:
- each bicep curl banks energy (mass × g × lift height) into a power bar;
- the stone glows as the bar fills;
- the weight is only *shown*: the stone and a drawn fist hang below your real hand and trail behind it, more for heavier stones. This is a pseudo-haptic weight illusion after Rietzler et al., *Breaking the Tracking*, CHI 2018.
- Curls are counted from the controller alone. The rule was validated on recordings: 35 of 35 curls counted, 35 of 35 shoulder raises rejected.

**Jumping: the slingshot.** With power, squeeze the stone hand's trigger:
- a slingshot appears where your hand is;
- pull back and let go to fly an arc, through coins placed high in the air;
- four jump pads lock the arc to the coins.

**Object interaction: lock the T.** The sandbox's task is aligning a T with a see-through target. Here you constrain it step by step:
1. Lock the tip: now the T can only swivel.
2. Lock a bar end: now it swings like a door.
3. Lock the last end.

A corner only locks within 6 cm of its spot. The error measures all three corners plus the rotation left over (the sandbox's original measure ignored twists about the stem).

**Thaw: a world that answers your effort.** The course starts in deep winter:
- rowing faster than 4 m/s melts the snow around you, and what melts stays melted;
- coins are frozen in ice until you reach them fast;
- frozen rivers are slush until you break the ice;
- your fast stretches stay green, so the course becomes a map of your effort;
- at the finish, a giant tree blooms in proportion to the run's effort.

**Workout tools:**
- a rowing monitor like a gym rowing machine (split per 500 m, strokes per minute, watts, calories);
- a ghost of your best run to race;
- a score out of 100: the average of coins, station accuracy, curls, rowing, intensity and time;
- a full event log of every stroke, curl and jump, with a laptop dashboard (`Tools/dashboard.py`).

## Controls

| Action | How |
|---|---|
| Pick a stone | Touch one on the rack at the start |
| Row | Grip + pull to your chest |
| Brake | Hold either index trigger (or A / X) |
| Curl | Curl the stone hand with no button pressed |
| Slingshot | Stone-hand trigger (with power), pull back, let go |
| Stop in mid-air / cancel the shot | A or X |
| Lock a corner (stations) | Grip to carry the T, trigger to lock |
| Snap turn | Thumbstick left / right |
| Respawn | B or Y |

## How it's built

- **Platform:** Unity 6000.0.60f1, Meta XR SDK 78, C#, the built-in render pipeline; runs on Meta Quest 3 and 3S.
- **No scene edits:** all game components add themselves at runtime from `LocomotionTechnique.cs`.
- **Thaw:**
  - one top-down "melt map" texture covers the course and is painted only where the player is fast;
  - four custom shaders read it: winter scenery, river ice, flowers that pop up on melted ground, and ice blocks around the coins.
- **Exercise detection** from controller and head tracking only. The rules were tested on labelled recordings before they went into the game.
- **Command-line Quest build** without opening Unity: `Tools/build_parkour.sh`. It exports a Gradle project and compiles it against Android platform 34.

### Code map (`Assets/Scripts/`)

| File | What it does |
|---|---|
| `LocomotionTechnique.cs` | Main script: input, ground following, slingshot and flight, stations, comfort |
| `StoneRow.cs` | Rowing as a glide (strokes, slopes, braking, water drag) |
| `StoneCharger.cs`, `CurlCounter.cs` | Curl detection, energy, felt weight (sag and lag), fatigue measure |
| `DumbbellStand.cs` | The stone rack, the held stone and the drawn fist |
| `PinStation.cs` | Lock the T, corner by corner |
| `Thaw.cs` + `Assets/Resources/Thaw/*.shader` | The frozen valley and everything that melts |
| `RowingMonitor.cs`, `GhostRace.cs`, `WorkoutHud.cs` | Monitor, ghost race, score and event log |
| `CoinLayout.cs`, `Hills.cs`, `River.cs` | Course additions: jump pads, hills, rivers |
| `LockKeyStation.cs`, `HoopStation.cs` | Earlier station designs (lock and key, basketball), still selectable |

## Credits

- **Course sandbox:** [VR-locomotion-parkour](https://github.com/TU-Darmstadt-HCI-Lab/VR-locomotion-parkour) by the TU Darmstadt HCI group (MIT license). The course, the scene, the coins, the stations' T task and the original scripts come from there. The original README is kept below.
- **Third-party content shipped with the sandbox:**
  - [Low Poly Ultimate Pack](https://assetstore.unity.com/packages/3d/props/low-poly-ultimate-pack-54733);
  - [Forest - Low Poly Toon Battle Arena](https://assetstore.unity.com/packages/3d/environments/forest-low-poly-toon-battle-arena-tower-defense-pack-100080);
  - [GingerVR](https://github.com/angsamuel/GingerVR);
  - the sounds listed below.
- **Weight illusion:** Rietzler, Geiselhart, Gugenheimer, Rukzio. *Breaking the Tracking: Enabling Weight Perception using Perceivable Tracking Offsets.* CHI 2018.
- Developed by Prathmesh Kulkarni, with AI coding assistance (Claude Code).

<details>
<summary>Original sandbox README (course material)</summary>

# VR-locomotion-parkour

## Demo Video

2022 with Object Interaction Task

<a href="http://www.youtube.com/watch?feature=player_embedded&v=ZVDoHTefdR0
" target="_blank"><img src="http://img.youtube.com/vi/ZVDoHTefdR0/0.jpg" 
alt="IMAGE ALT TEXT HERE" width="240" height="180" border="10" /></a>


2021 Version

<a href="http://www.youtube.com/watch?feature=player_embedded&v=5s-vTwTFc7U
" target="_blank"><img src="http://img.youtube.com/vi/5s-vTwTFc7U/0.jpg" 
alt="IMAGE ALT TEXT HERE" width="240" height="180" border="10" /></a>

## How to Start

```{bash}
git clone https://github.com/TU-Darmstadt-HCI-Lab/VR-locomotion-parkour.git
```

- download the GitHub repo and open __VRParkour__ folder as a Unity project
- implement your locomotion technique in `LocomotionTechnique.cs`
- Selection...
- play and see how fast and how many coins you can get!

## Misc

### Core

- Unity 6000.0.60f1 LTS
- Meta XR All-in-One SDK 78.0.0
- Oculus XR Plugin 4.5.2

### Rendering settings

- [ref](https://developer.oculus.com/documentation/unity/unity-conf-settings/#rendering-settings)
- Color space: Linear
- OpenGL ES 3.0
- Multithreaded Rendering

### Configuration settings

- [ref](https://developer.oculus.com/documentation/unity/unity-conf-settings/#configuration-settings)
- Scripting backend: IL2CPP
- Target architectures: ARM64

### Cybersickness reduction

- [Ginger VR](https://github.com/angsamuel/GingerVR) Note: This repo seems not being maintained anymore. Still, it can be a reference for implementing your cybersickness reduction technique.

### Scene

- [Low Poly Ultimate Pack](https://assetstore.unity.com/packages/3d/props/low-poly-ultimate-pack-54733)
- [Forest - Low Poly Toon Battle Arena / Tower Defense Pack](https://assetstore.unity.com/packages/3d/environments/forest-low-poly-toon-battle-arena-tower-defense-pack-100080)

### Sound effect and music

- Winner Winner Funky Chicken Dinner (YouTube Audio Library)
- [tone beep](https://freesound.org/people/pan14/sounds/263133/)
- [crowd yay](https://freesound.org/people/mlteenie/sounds/169233/)

## License

MIT

</details>
