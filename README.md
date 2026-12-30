# A VR parkour that is a workout

A Meta Quest 3 / 3S game where getting through a snowy obstacle course **is** the exercise. You pick a routine and a number of rounds, then you:

- **row** to move;
- **squat** under ice beams and stay down through ice tunnels, **lean** through gaps and **punch** blocks;
- **squat and really jump** over solid ice walls, or **curl a stone** and use a **slingshot**;
- **lock a T-shaped object** into place at three stations.

The valley starts frozen and only thaws where you row fast, so the world shows how hard you worked.

**[Everything the game has, on one page](FEATURES.md)**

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

*Recorded in the headset on 13 December, before the obstacles, the deep snow and the workout menu were added.*

## How the exercises are detected

From the headset and the two controllers alone, with no extra sensors:

- **Rowing:** a gripped hand moves backwards, opposite to the way you face. Each pull adds speed, and you glide.
- **Squat:** the eyes go below 80% of standing height and come back above 92%.
- **Real jump:** the eyes rise more than 7 cm above standing height, quickly.
- **Punch:** the stone hand moves forward at 4 m/s or more. Rowing swings stayed under about 2.5 m/s in a recorded run.
- **Curl:** the hand rises at least 25 cm and ends close to the shoulder. Tested on recordings of one person: 35 of 35 curls counted, 30 of 30 shoulder raises rejected.

The stone's weight is only *shown*: it hangs below your real hand and trails behind it, more for heavier stones. This is a pseudo-haptic illusion after Rietzler et al., *Breaking the Tracking*, CHI 2018.

## How it's built

- **Platform:** Unity 6000.0.60f1, Meta XR SDK 78, C#, the built-in render pipeline; runs on Meta Quest 3 and 3S.
- **No scene edits:** all game components add themselves at runtime from `LocomotionTechnique.cs`.
- **Snow and melting:** one top-down "melt map" texture covers the course. The game paints it where you row, and the shaders for snow, scenery, rivers and flowers read it.
- **Checks without a headset:** `python Tools/obstacle_tests/run.py` tests the rules of all routines and rounds. `CoursePlayer` (an editor tool) plays the whole game with the real movement code and takes pictures.
- **Command-line Quest build** without opening Unity: `Tools/build_parkour.sh`. It exports a Gradle project and compiles it against Android platform 34.

### Code map (`Assets/Scripts/`)

| File | What it does |
|---|---|
| **The game** | |
| `LocomotionTechnique.cs` | Main script: sets everything up, menu and rounds, buttons, stations, coins |
| `LocomotionTechnique.Ground.cs` | Hands and feet, following the ground, hills, rivers, wind |
| `LocomotionTechnique.Jumps.cs` | Squat jumps, slingshot, flight, landing |
| **The workout** | |
| `WorkoutPlan.cs`, `WorkoutMenu.cs` | Routines and rounds; the menu, rest and result screens |
| `ObstacleRules.cs` | Where obstacles stand and what counts, squat, jump and punch detection (no scene objects, so it can be tested) |
| `ObstacleCourse.cs` | Draws the obstacles, raises and shatters them, holds you at solid walls |
| `StoneRow.cs`, `RowRule.cs` | Rowing; what counts as a pull |
| `StoneStand.cs`, `StoneCharger.cs`, `CurlCounter.cs` | The stones, their felt weight, curls and power |
| `PinStation.cs` | Lock the T, corner by corner |
| `PushupCounter.cs` | Counts push-ups (not used yet) |
| **The world** | |
| `Thaw.cs`, `Thaw.World.cs` | Melting; and the winter world that melts |
| `SnowCover.cs`, `SnowSpray.cs` | Deep snow; the snow you throw |
| `JumpPads.cs`, `Hills.cs`, `River.cs` | What we added to the course |
| **What you see and what is logged** | |
| `WorkoutHud.cs` | The label above your hand, the score, the log |
| `RowingMonitor.cs`, `GhostRace.cs`, `ComfortVignette.cs` | Rowing monitor, the ghost of your best run, darker edges at speed |
| **From the course** | |
| `ParkourCounter.cs`, `SelectionTaskMeasure.cs`, `MyGrab.cs`, `DataRecording.cs`, `CoinRotator.cs` | The course's own scripts |

## Credits

- **Course sandbox:** [VR-locomotion-parkour](https://github.com/TU-Darmstadt-HCI-Lab/VR-locomotion-parkour) by the TU Darmstadt HCI group (MIT license). The course, the scene, the coins, the stations' T task and the original scripts come from there. The original README is kept below.
- **Third-party content shipped with the sandbox:**
  - [Low Poly Ultimate Pack](https://assetstore.unity.com/packages/3d/props/low-poly-ultimate-pack-54733);
  - [Forest - Low Poly Toon Battle Arena](https://assetstore.unity.com/packages/3d/environments/forest-low-poly-toon-battle-arena-tower-defense-pack-100080);
  - [GingerVR](https://github.com/angsamuel/GingerVR);
  - the sounds listed below.
- **Snow texture:** Snow 010 A by [ambientCG](https://ambientcg.com) (CC0).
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
