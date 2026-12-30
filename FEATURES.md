# What this game has

One page, plain language. If a feature isn't on this page, it isn't in the game. (Last updated: 30 December 2026, version 31.)

## The idea in one sentence

You pick a workout, and getting through a snowy obstacle course *is* the exercise.

## One workout, from start to finish

1. **Pick a workout** on the floating menu: a routine and 1 to 3 rounds.
2. **Pick a stone:** 2, 5 or 10 kg.
3. **Go through the course.** It has three parts, with a station in each.
4. **Rest screen:** what you did, what gets harder next, and a countdown. Then the next round.
5. **Result screen:** your totals over all rounds.

## The four routines

| Routine | What is special about it |
|---|---|
| **All-round** | A bit of everything |
| **Endurance** | Each pull carries you less far; mostly gaps to lean through; one high wall per jump pad |
| **Strength** | More beams, and lower ones; six ice tunnels instead of three; more squats needed for each wall |
| **Power** | More blocks to punch; every high wall needs its own jump |

Every round puts the obstacles closer together. Depending on the routine, it also asks for more squats, longer tunnels, lower beams or more pulls.

## What you do with your body

| You do | What happens | How the game knows |
|---|---|---|
| **Row:** hold the grip, pull to your chest | You glide forward like a boat | A controller moves backwards while you hold its grip |
| **Squat** | You pass under a beam, and charge your next jump | Your head goes down and comes back up |
| **Stay down in a squat** | You get through an ice tunnel. The faster you row, the sooner you're out | Your head stays low until the end |
| **Really jump** | You fly over a high wall. More squats before it = more walls | Your head goes above standing height, quickly |
| **Lean** | You pass through the gap in a wall | Where your head is |
| **Punch** | A block breaks, if your hand is faster than 4 m/s | Speed of the stone hand |
| **Curl the stone** | Fills the power bar: stronger pulls, and power for the slingshot | The controller rises to your shoulder |
| **Slingshot:** trigger, pull back, let go | The other way over a high wall | The stone hand |

## The obstacles

- **Beam:** squat under it.
- **Ice tunnel:** squat and stay down until you're out (10 to 15 m). Where you stand up, that piece of the roof breaks. One broken piece is forgiven.
- **Wall with a gap:** lean into the gap.
- **Orange block:** punch it.
- **High wall:** solid and as wide as the street. You can only get past by jumping, from a jump pad or right in front of it.

Hitting anything but a high wall doesn't stop you: the ice shatters and you lose your streak. Coins stand in the gaps, so you collect them by dodging well.

## The world

- **Snow** covers everything. Rowing slowly presses a groove into it. Rowing fast throws it aside and melts it, and spring comes out: grass, flowers, birdsong.
- **Rivers** slow you down, more while they are frozen.
- **Hills** are harder going up; you roll down the other side.
- **A tree at the finish** blooms more, the more you did.

## The stations (part of the course's task)

At each of the three stations you lock a T-shaped object into place, corner by corner: **once** at the first two stations, so the workout keeps going, and **three times** at the last one, as a cool-down.

## What keeps you going

- **The blue ghost** is your best run of the same routine and round. Race it.
- **The streak** counts obstacles cleared in a row.
- **The score** (out of 100) is the average of obstacles, stations, curls, rowing, intensity and time. Coins don't count.
- **The rowing monitor** in front of you shows pace, strokes per minute, watts and calories. The calories are a rough estimate and don't include squats and jumps yet.

## For your comfort

- Top speed is limited to 6.5 m/s, and flights are slow.
- The edges of your view get darker when you move fast.
- You slow down gently before a wall.
- Flying snow stays at least half a metre below your eyes.

## Buttons

| Button | What it does |
|---|---|
| Grip | Row (with a pull). At a station: hold the T |
| Index trigger | Brake. Stone hand, with power: slingshot. In the menu: press a button. At a station: lock a corner |
| A or X | In the menu: press a button. Otherwise stop: brake, cancel the slingshot, drop out of a flight, skip a station |
| B or Y | Back to the start of this part |
| Thumbstick left / right | Turn |

## Where to change something

| To change | Open | Setting |
|---|---|---|
| The routines and rounds | `WorkoutPlan.cs` | `For(...)` |
| How long the tunnels are, and how many | `WorkoutPlan.cs` | `longer`, `tunnels` |
| How hard a punch must be | `ObstacleCourse.cs` | `punchSpeed` |
| How far squats carry you | `ObstacleRules.cs` | `SquatReach` |
| How many Ts per station | `WorkoutPlan.cs` | `StationTries` |
| Top speed, how strong a pull is | `StoneRow.cs` | `maxSpeed`, `kick` |
| When snow melts | `Thaw.cs` | `meltSpeed` |
| What counts in the score | `WorkoutHud.cs` | `Score(...)` and the targets above it |

## Taken out on 29 December 2026

These were tried and replaced. The last version that has them is commit `16e51234` on GitHub.

- Basketball station, lock-and-key station
- Rowing beat, pace orb
- Drawn arm with a bending elbow, landing stumble, stone that gets lighter or heavier as you tire
- Ice around the coins, coins on jump arcs
- View from above after the finish
- Playing without obstacles
- The gym test app (only its push-up counter is kept, for a later exercise)
