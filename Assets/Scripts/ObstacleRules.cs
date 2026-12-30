using System.Collections.Generic;
using UnityEngine;

// The rules of the ice obstacles, without any scene objects, so they can be tested on a laptop
// (Tools/obstacle_tests). ObstacleCourse draws the obstacles and applies these rules.
public static class ObstacleRules
{
    public enum Kind { Beam, WallLeft, WallRight, Block, High, Tunnel }   // WallLeft = ice on your left, so lean right
    public enum Verdict { Pending, Cleared, Hit, Missed }

    // The line players really ride through each of the three parts (x, z): the middle of the recorded runs of 11, 13 and
    // 29 Dec, a point every 3 m. Riders cut the curves between the coins, so obstacles placed on straight lines between
    // coins were met 2 m off centre. Part 1 is also the line of the first version; parts 2 and 3 were added on 29 Dec
    // (riders are within 0.4 m of them half of the time, and within 1.3 m nine times out of ten).
    public static readonly Vector2[][] Paths =
    {
        new Vector2[]
        {
            new(-0.7f, 13.1f), new(-0.6f, 16.1f), new(-0.6f, 19.1f), new(-0.5f, 22.1f), new(-0.5f, 25.1f), new(-0.5f, 28.1f),
            new(-0.5f, 31.1f), new(-0.6f, 34.1f), new(-0.6f, 37.1f), new(-0.6f, 40.1f), new(-0.5f, 43.1f), new(0.0f, 46.1f),
            new(1.3f, 48.8f), new(3.2f, 51.1f), new(5.7f, 52.7f), new(8.5f, 53.9f), new(11.3f, 54.9f), new(14.2f, 55.8f),
            new(17.0f, 56.8f), new(19.8f, 58.0f), new(22.4f, 59.4f), new(24.9f, 61.0f), new(27.1f, 63.1f), new(28.7f, 65.6f),
            new(29.4f, 68.5f), new(29.4f, 71.5f), new(29.1f, 74.5f), new(28.8f, 77.5f), new(28.1f, 80.4f), new(25.9f, 82.4f),
            new(23.2f, 83.5f), new(20.3f, 84.4f), new(17.4f, 85.2f), new(14.5f, 86.2f), new(11.7f, 87.1f), new(8.8f, 88.0f),
            new(6.0f, 89.0f), new(3.3f, 90.3f), new(0.8f, 92.0f), new(-0.5f, 94.6f), new(-0.7f, 97.6f), new(-0.3f, 100.6f),
            new(0.4f, 103.5f), new(1.4f, 106.3f), new(2.6f, 109.1f), new(4.1f, 111.7f), new(6.2f, 113.8f), new(8.9f, 115.2f),
            new(11.8f, 116.1f), new(14.7f, 116.6f), new(17.7f, 117.1f), new(20.6f, 117.8f), new(23.3f, 119.0f), new(25.7f, 120.8f),
            new(27.3f, 123.3f), new(28.3f, 126.2f), new(28.7f, 129.1f), new(28.7f, 132.1f), new(28.2f, 135.1f), new(27.4f, 138.0f),
            new(26.1f, 140.7f), new(24.2f, 143.0f), new(21.7f, 144.7f), new(19.1f, 146.1f), new(16.5f, 147.6f), new(13.8f, 149.0f),
            new(11.2f, 150.5f), new(8.8f, 152.3f), new(6.7f, 154.4f), new(4.6f, 156.6f), new(2.3f, 158.5f), new(-0.2f, 160.1f),
        },
        new Vector2[]
        {
            new(-0.5f, 160.2f), new(1.7f, 162.2f), new(3.7f, 164.4f), new(5.4f, 166.9f), new(7.2f, 169.3f), new(9.1f, 171.6f),
            new(11.2f, 173.8f), new(13.7f, 175.4f), new(16.5f, 176.5f), new(19.5f, 176.6f), new(22.5f, 176.0f), new(25.3f, 175.1f),
            new(28.2f, 174.2f), new(31.1f, 173.4f), new(34.1f, 173.1f), new(37.0f, 173.7f), new(39.7f, 174.9f), new(42.4f, 176.3f),
            new(45.2f, 177.2f), new(48.2f, 177.8f), new(51.2f, 178.2f), new(54.1f, 178.7f), new(57.1f, 179.1f), new(60.1f, 179.5f),
            new(63.0f, 179.9f), new(66.0f, 180.3f), new(69.0f, 180.8f), new(72.0f, 181.0f), new(74.8f, 180.0f), new(76.9f, 177.9f),
            new(79.2f, 175.9f), new(81.8f, 174.5f), new(84.4f, 172.9f), new(86.6f, 170.9f), new(88.5f, 168.5f), new(89.8f, 165.9f),
            new(91.0f, 163.1f), new(92.0f, 160.3f), new(92.4f, 157.3f), new(92.5f, 154.3f), new(92.5f, 151.3f), new(92.4f, 148.3f),
            new(92.0f, 145.3f), new(91.2f, 142.4f), new(89.5f, 139.9f), new(87.6f, 137.6f), new(86.4f, 134.9f), new(86.1f, 131.9f),
            new(86.1f, 128.9f), new(86.3f, 125.9f), new(87.1f, 123.0f), new(88.7f, 120.4f), new(90.6f, 118.2f), new(92.2f, 115.6f),
            new(92.7f, 112.7f), new(92.6f, 109.7f), new(92.6f, 106.7f), new(92.6f, 103.7f), new(92.3f, 100.7f), new(91.7f, 97.7f),
            new(91.2f, 94.8f), new(90.7f, 91.8f), new(90.1f, 88.9f), new(89.4f, 86.6f)
        },
        new Vector2[]
        {
            new(89.4f, 86.4f), new(89.5f, 83.4f), new(89.4f, 80.4f), new(89.2f, 77.4f), new(89.1f, 74.4f), new(89.1f, 71.4f),
            new(89.2f, 68.4f), new(89.3f, 65.4f), new(89.4f, 62.4f), new(89.4f, 59.4f), new(89.4f, 56.4f), new(89.4f, 53.4f),
            new(89.4f, 50.4f), new(89.4f, 47.4f), new(89.4f, 44.4f), new(89.4f, 41.4f), new(89.4f, 38.4f), new(89.4f, 35.4f),
            new(89.4f, 32.4f), new(89.5f, 29.4f), new(89.5f, 26.4f), new(89.5f, 23.4f), new(89.5f, 20.4f), new(89.2f, 17.4f),
            new(88.7f, 14.5f), new(88.2f, 11.5f), new(87.6f, 8.6f), new(86.0f, 6.0f), new(83.9f, 3.9f), new(81.8f, 1.8f),
            new(79.7f, -0.4f), new(77.3f, -2.2f), new(74.5f, -3.3f), new(71.6f, -3.8f), new(68.6f, -3.9f), new(65.6f, -3.9f),
            new(62.6f, -4.0f), new(59.6f, -4.0f), new(56.6f, -4.0f), new(53.6f, -4.0f), new(50.6f, -3.9f), new(47.6f, -3.9f),
            new(44.6f, -3.9f), new(41.6f, -3.9f), new(38.6f, -3.9f), new(35.6f, -3.8f), new(32.6f, -3.8f), new(29.6f, -3.9f),
            new(26.6f, -3.9f), new(23.6f, -3.8f), new(20.6f, -3.8f), new(17.6f, -3.8f), new(14.6f, -3.7f), new(11.6f, -3.8f),
            new(9.1f, -4.0f)
        },
    };

    // The fixed course of the All-round routine, round 1: where the obstacles you ride through stand, about one every 10 m
    // (12 m on the long downhill). None on the hills, near the stations and banners, or where a jump from a pad would carry
    // you over them: in the first version (29 Dec) six of eleven were flown over. It is the course of version 26, the one the
    // developer loved, except that three tunnels (TunnelPlaces, 30 Dec) took the place of three beams and three walls.
    public static readonly (int part, Kind kind, Vector2 at)[] Spots =
    {
        (1, Kind.Block,     new Vector2(4.8f, 52.1f)),
        (1, Kind.Beam,      new Vector2(13.6f, 55.6f)),
        (1, Kind.Block,     new Vector2(28.7f, 131.0f)),
        (1, Kind.WallRight, new Vector2(26.3f, 140.3f)),
        (1, Kind.Beam,      new Vector2(9.4f, 151.9f)),
        (1, Kind.WallLeft,  new Vector2(2.4f, 158.4f)),
        (2, Kind.Beam,      new Vector2(14.6f, 175.8f)),
        (2, Kind.WallRight, new Vector2(34.3f, 173.1f)),
        (2, Kind.Block,     new Vector2(79.6f, 175.7f)),
        (2, Kind.Beam,      new Vector2(92.5f, 152.0f)),
        (2, Kind.WallRight, new Vector2(91.2f, 142.6f)),
        (2, Kind.Block,     new Vector2(86.4f, 134.4f)),
        (2, Kind.Beam,      new Vector2(86.6f, 124.9f)),
        (2, Kind.WallLeft,  new Vector2(91.5f, 116.8f)),
        (2, Kind.Beam,      new Vector2(92.6f, 107.4f)),
        (3, Kind.Block,     new Vector2(89.2f, 78.4f)),
        (3, Kind.WallLeft,  new Vector2(89.2f, 68.8f)),
        (3, Kind.Beam,      new Vector2(89.4f, 56.8f)),
        (3, Kind.WallRight, new Vector2(89.4f, 44.8f)),
        (3, Kind.Beam,      new Vector2(89.4f, 32.8f)),
        (3, Kind.Block,     new Vector2(89.5f, 20.8f)),
        (3, Kind.WallLeft,  new Vector2(88.2f, 11.3f)),
        (3, Kind.Beam,      new Vector2(83.3f, 3.3f)),
    };

    // The ice tunnels (30 Dec): squat and stay down until you're out. They need a straight, level stretch, and these are the
    // ones the course has: metres along the part's path, and the longest tunnel that fits. None on the long downhill: at top
    // speed the roof would come straight at your face. A routine uses the first 3 (one per part) or all 6.
    static readonly (int part, float from, float most)[] TunnelPlaces =
    {
        (1, 122.5f, 13.5f), (2, 99.5f, 13.5f), (3, 96.5f, 15f),
        (1, 40.9f, 12f), (2, 161f, 15f), (3, 8.2f, 10.5f),
    };
    public const float Panel = 1.5f;    // the roof is made of panels this long (m); each breaks on its own
    public const int TunnelSlips = 1;   // so many broken panels still count as cleared (squatting a little late, or up a little early)

    public static int Panels(float length) => Mathf.RoundToInt(length / Panel);

    // The jump pads (JumpPads draws them). Behind each stand three high walls: you can only pass them by jumping
    // from the pad, and how many you clear depends on how much you charged the jump.
    public static readonly (int part, Vector2 pad, Vector2 towards)[] Pads =
    {
        (1, new Vector2(-0.6f, 15.5f),    new Vector2(-0.6f, 41.4f)),
        (1, new Vector2(29.03f, 81.34f),  new Vector2(3.12f, 89.97f)),
        (2, new Vector2(43.15f, 177f),    new Vector2(57.15f, 179.19f)),
        (3, new Vector2(53.4f, -3.9f),    new Vector2(25.4f, -3.9f)),
    };
    public static readonly float[] HighAt = { 5f, 12f, 20f }; // metres from the pad
    public const float HighTop = 1.9f;                        // your feet must be above this to clear one

    // ---- laying out a round (29 Dec, for the workout menu)

    // Stretches of each part (metres along its path) without obstacles: hills, the banner at the start, the station.
    // (The stretch after a jump pad is kept free in Free().)
    static readonly (int part, float from, float to)[] Kept =
    {
        (1, -9f, 8f), (1, 53f, 79f), (1, 137f, 170f), (1, 187f, 200f), (1, 210.5f, 999f),
        (2, -9f, 22f), (2, 25f, 42f), (2, 176f, 999f),
        (3, -9f, 8f), (3, 147f, 999f),
    };

    // How far behind a pad the course stays free: where a jump could still carry you, plus room to see the next obstacle.
    public static float ClearAfterPad(WorkoutPlan.Level level) => level.oneByOne && level.wallsPerPad == 1 ? 21f : 38.5f;

    static bool Free(int part, float s, float afterPad)
    {
        foreach (var (p, from, to) in Kept) if (p == part && s > from && s < to) return false;
        foreach (var (p, pad, _) in Pads)
        {
            if (p != part) continue;
            float at = Project(p, pad, out _, out _, out _);
            if (s > at - 5f && s < at + afterPad) return false;
        }
        return true;
    }

    // The place on a part's path, s metres from its start.
    public static Vector2 At(int part, float s, out Vector2 dir)
    {
        Vector2[] path = Paths[part - 1];
        dir = (path[1] - path[0]).normalized;
        for (int i = 0; i + 1 < path.Length; i++)
        {
            Vector2 d = path[i + 1] - path[i];
            dir = d.normalized;
            if (s <= d.magnitude) return path[i] + dir * Mathf.Max(0f, s);
            s -= d.magnitude;
        }
        return path[^1];
    }

    // All obstacles you ride through in one round, in riding order (the high walls behind the jump pads come on top).
    // length: how long a tunnel is; `at` is its entrance. 0 for everything else.
    public static List<(int part, Kind kind, Vector2 at, float length)> Lay(WorkoutPlan.Level level)
    {
        var list = new List<(int part, Kind kind, Vector2 at, float length)>();
        for (int i = 0; i < level.tunnels; i++)
        {
            var (part, from, most) = TunnelPlaces[i];
            list.Add((part, Kind.Tunnel, At(part, from, out _), Mathf.Min(level.tunnelLength, most)));
        }
        if (level.order == null) foreach (var (part, kind, at) in Spots) list.Add((part, kind, at, 0f));
        else Fill(list, level);
        float Along((int part, Kind kind, Vector2 at, float length) o) => o.part * 1000f + Project(o.part, o.at, out _, out _, out _);
        list.Sort((a, b) => Along(a).CompareTo(Along(b)));
        return list;
    }

    // The routine's other obstacles, in its order, wherever there is room between the tunnels.
    static void Fill(List<(int part, Kind kind, Vector2 at, float length)> list, WorkoutPlan.Level level)
    {
        int next = 0;
        for (int part = 1; part <= 3; part++)
        {
            float length = 0f;
            Vector2[] path = Paths[part - 1];
            for (int i = 0; i + 1 < path.Length; i++) length += (path[i + 1] - path[i]).magnitude;
            float last = -99f;
            for (float s = 0f; s < length; s += 0.25f)
            {
                bool downhill = part == 3 && s > 22f && s < 72f; // you're at top speed there
                if (s - last < level.spacing + (downhill ? 2.5f : 0f) || !Free(part, s, ClearAfterPad(level))) continue;
                if (NearTunnel(part, s, level)) continue;
                list.Add((part, level.order[next++ % level.order.Length], At(part, s, out _), 0f));
                last = s;
            }
        }
    }

    static bool NearTunnel(int part, float s, WorkoutPlan.Level level)
    {
        for (int i = 0; i < level.tunnels; i++)
        {
            var (p, from, most) = TunnelPlaces[i];
            if (p == part && s > from - level.spacing && s < from + Mathf.Min(level.tunnelLength, most) + level.spacing) return true;
        }
        return false;
    }

    public static int Total(WorkoutPlan.Level level) => Lay(level).Count + Pads.Length * level.wallsPerPad;

    // How far a pad jump goes with these squats, when the first wall takes `need` of them (2 = the table below as it is).
    // oneByOne: a jump never carries you over more than one wall, however many squats you saved (the Power routine).
    public static float ReachFor(int squats, int need, bool oneByOne = false)
    {
        int step = Mathf.Clamp(squats - (need - 2), 0, SquatReach.Length - 1);
        return SquatReach[oneByOne ? Mathf.Min(step, 2) : step];
    }
    public static int MostSquats(int need) => SquatReach.Length - 1 + need - 2;

    // Shape (m), measured from the obstacle's centre line. All obstacles are 7 m wide: going around one is a miss.
    public const float HalfWidth = 3.5f;
    public const float BlockHalf = 0.6f;
    public const float GapCentre = 0.65f, GapHalf = 0.45f;   // a side wall leaves this gap: you must move over 0.3 m or more
    public const float HeadRadius = 0.1f;
    public const float HeadAboveEyes = 0.12f;
    public const float HalfDepth = 0.3f;                     // how long (each way along the path) your head is under a beam

    // The nearest point on a part's path (part 1-3): how far along it you are (m), the path's direction there, and how
    // far to the side of it you ride (m, + = right).
    public static float Project(int part, Vector2 p, out Vector2 dir, out Vector2 onPath, out float side)
    {
        Vector2[] Path = Paths[part - 1];
        float best = float.MaxValue, bestS = 0f, s = 0f;
        dir = Vector2.up;
        onPath = Path[0];
        for (int i = 0; i + 1 < Path.Length; i++)
        {
            Vector2 a = Path[i], ab = Path[i + 1] - a;
            float len = ab.magnitude;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / (len * len));
            Vector2 q = a + ab * t;
            float d = (p - q).sqrMagnitude;
            if (d < best) { best = d; bestS = s + len * t; dir = ab / len; onPath = q; }
            s += len;
        }
        side = Vector2.Dot(p - onPath, new Vector2(dir.y, -dir.x));
        return bestS;
    }

    // Your eyes must come down to this height (m above the floor) to pass under a beam.
    public static float BeamEyeLimit(float standingEyes, float share) => standingEyes * share;

    // along: head position past the obstacle's plane (m, negative = before it). lateral: + = right of its centre line.
    // Call every frame while the obstacle stands; a verdict other than Pending is final.
    public static Verdict Judge(Kind kind, float along, float lateral, float eyes, float eyeLimit, bool smashed)
    {
        if (kind == Kind.Block && smashed) return Verdict.Cleared;
        float reach = kind == Kind.Block ? 0.35f : HalfDepth; // the block is judged as you run into its front
        if (along < -reach) return Verdict.Pending;
        if (kind != Kind.High && Mathf.Abs(lateral) > HalfWidth) return Verdict.Missed;
        switch (kind)
        {
            case Kind.Block:
                return Verdict.Hit;
            case Kind.High: // solid: you can't get past it other than over it
                return along > HalfDepth ? Verdict.Cleared : Verdict.Pending;
            case Kind.Beam:
                if (eyes > eyeLimit + 0.03f) return Verdict.Hit;
                return along > HalfDepth ? Verdict.Cleared : Verdict.Pending;
            default:
                if (along < 0f) return Verdict.Pending;
                float side = kind == Kind.WallLeft ? 1f : -1f;
                return Mathf.Abs(lateral - side * GapCentre) <= GapHalf - HeadRadius ? Verdict.Cleared : Verdict.Hit;
        }
    }

    // A tunnel: stay under the beam height from its entrance (along = 0) to its end. Where your head is too high, that roof
    // panel breaks (one bit each in `broken`) and the rest stays: if the whole tunnel broke, standing up once would be the
    // easy way through. Call every frame; a verdict other than Pending is final, and comes when you're out.
    public static Verdict JudgeTunnel(float along, float lateral, float eyes, float eyeLimit, float length, ref int broken)
    {
        if (along < -HalfDepth) return Verdict.Pending;
        if (along > length + HalfDepth)
        {
            int slips = 0;
            for (int bits = broken; bits != 0; bits &= bits - 1) slips++;
            return slips <= TunnelSlips ? Verdict.Cleared : Verdict.Hit;
        }
        if (Mathf.Abs(lateral) > HalfWidth) return Verdict.Missed;
        if (eyes > eyeLimit + 0.03f)
            for (int i = 0; i < Panels(length); i++)
                if (along + HalfDepth > i * Panel && along < (i + 1) * Panel) broken |= 1 << i;
        return Verdict.Pending;
    }

    // ------------------------------------------------------------------ squats and real jumps (29 Dec)

    // Jumping from a pad, charged by squats: how far you fly (m) after 0, 1, 2 ... squats, at 45 degrees. Two squats clear
    // the first high wall, three the second, four the third; five also fly furthest.
    public static readonly float[] SquatReach = { 0f, 6f, 10f, 17f, 25f, 30f };

    // ---- the high walls are solid (30 Dec: "completely non permeable, width as same as the road")

    public const float Stop = 0.55f;       // your body stays this far (m) from the wall's middle
    public const float RowStop = 1.2f;     // rowing stops you here: closer, the wall fills your whole view
    const float GentleBrake = 5f;          // m/s per second

    // The fastest you may still move toward a wall `distance` metres ahead: you slow down gently and stop in front of it
    // (a sudden stop from full speed is a sickness trigger).
    public static float SpeedToward(float distance) => Mathf.Sqrt(2f * GentleBrake * Mathf.Max(0f, distance - RowStop));

    // In the air: may you move from `from` to `to` (metres past the wall's middle, negative = before it)? Below its top you
    // are held in front of it, and go on over it as soon as your feet are high enough. Returns where you end up.
    public static float PassOver(float from, float to, float feet)
    {
        if (feet >= HighTop || from > 0f || to < -Stop) return to;
        return Mathf.Max(from > -Stop ? from : -Stop, -Stop);
    }

    // How many high walls a real jump with this reach clears. walls: their distances ahead of you (m), nearest first.
    public static int WallsCleared(float reach, params float[] walls)
    {
        if (reach <= 0f) return 0;
        const float g = 4f, dt = 0.01f; // the flight's own gravity (LocomotionTechnique.gravity)
        float each = Mathf.Sqrt(g * reach * 0.5f), x = 0f, y = 0f, vy = each;
        int n = 0;
        while (n < walls.Length)
        {
            vy -= g * dt;
            y += vy * dt;
            if (y <= 0f && vy < 0f) break;
            x = walls[n] + PassOver(x - walls[n], x + each * dt - walls[n], y);
            if (x > walls[n]) n++;
        }
        return n;
    }

    public static int WallsCleared(float reach) => WallsCleared(reach, HighAt);

    // Reads squats and jumps from the headset's height alone (eyes = height above the floor in the real room, m).
    //   squat: the eyes go below 80% of standing height and come back above 92%
    //   jump:  the eyes rise more than 7 cm above standing height, quickly
    // Standing height is only learned while the head is still, so jumping or stretching doesn't change it.
    public class Body
    {
        public int most = 5;                         // squats you can save up
        public float down = 0.80f, up = 0.92f, jumpRise = 0.07f, jumpSpeed = 0.6f;
        public float Standing { get; private set; }
        public int Charge { get; private set; }     // squats saved up for the next jump
        public int Total { get; private set; }
        public bool Squatted { get; private set; }  // a squat was completed in this step
        public bool TookOff { get; private set; }   // a real jump started in this step
        float prev, vel, still;
        bool has, low, inJump;

        public void Step(float dt, float eyes)
        {
            Squatted = TookOff = false;
            if (eyes < 0.5f || eyes > 2.5f) return; // headset off or on the floor
            if (!has) { prev = eyes; has = true; }
            vel = Mathf.Lerp(vel, (eyes - prev) / Mathf.Max(dt, 1e-4f), 1f - Mathf.Exp(-dt / 0.03f));
            prev = eyes;
            still = Mathf.Abs(vel) < 0.12f ? still + dt : 0f;
            if (still > 0.4f && eyes > Standing) Standing = eyes;
            if (Standing <= 0f) return;

            if (eyes < down * Standing) low = true;
            else if (low && eyes > up * Standing)
            {
                low = false;
                Squatted = true;
                Total++;
                Charge = Mathf.Min(Charge + 1, most);
            }

            if (!inJump && eyes > Standing + jumpRise && vel > jumpSpeed) { inJump = true; TookOff = true; }
            else if (inJump && eyes < Standing + 0.03f) inJump = false;
        }

        // Use up saved squats for a jump (all of them, or at most `n`). Returns how many were used.
        public int Spend(int n = 99) { n = Mathf.Min(n, Charge); Charge -= n; return n; }
    }

    // A punch: the stone hand moves away from your head, forward, much faster than the forward swing between two rowing
    // pulls. 4 m/s since 30 Dec ("punches should only work at a certain speed"): in the run of 29 Dec the rowing swings
    // stayed under about 2.5 m/s and the real punches reached 3 to 4.5; the old limit of 2.8 was too close to rowing.
    // Since 29 Dec it also counts with the grip held (a fist is the natural way to punch); only the speed decides.
    // In six recorded runs that swing stayed under 2.4 m/s 97% of the time.
    // Positions are relative to the head in the real room, so the ride itself never counts as a punch.
    public class Punch
    {
        public float minSpeed = 4f;
        public float Speed { get; private set; }      // forward speed now (m/s), lightly smoothed
        Vector3 prev, vel;
        bool has;

        public bool Step(float dt, Vector3 handFromHead, Vector3 forward)
        {
            if (!has) { prev = handFromHead; has = true; return false; }
            Vector3 raw = (handFromHead - prev) / Mathf.Max(dt, 1e-4f);
            prev = handFromHead;
            vel = Vector3.Lerp(vel, raw, 1f - Mathf.Exp(-dt / 0.03f));
            Speed = Vector3.Dot(vel, forward);
            return Speed >= minSpeed;
        }
    }

    // Is the block in reach of the punch? Up close it must nearly touch; at speed it counts a little early (about a
    // quarter of a second of travel), or the window at 6 m/s would be too short for anyone to hit.
    public static bool InReach(float handAlong, float handLateral, float handHeight, float speed)
    {
        float ahead = -handAlong; // metres from the hand to the block's plane
        return ahead < Mathf.Max(0.45f, 0.45f + speed * 0.25f) && ahead > -0.5f
            && Mathf.Abs(handLateral) < BlockHalf + 0.3f && handHeight > 0.5f && handHeight < 2.1f;
    }

    // The streak: up by one per obstacle cleared; back to zero when you hit or go around one, or stop for too long.
    public class Streak
    {
        public float graceSeconds = 4f;
        public int Now { get; private set; }
        public int Best { get; private set; }
        float still;

        public void Clear() { Now++; Best = Mathf.Max(Best, Now); }
        public bool Break() { bool had = Now > 0; Now = 0; return had; }

        // excused: curling, aiming, flying or at a station. Those are part of the workout, not stopping.
        public bool Tick(float dt, float speed, bool excused)
        {
            still = excused || speed > 0.5f ? 0f : still + dt;
            return still > graceSeconds && Break();
        }
    }
}
