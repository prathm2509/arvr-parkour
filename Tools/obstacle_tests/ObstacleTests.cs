using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using Kind = ObstacleRules.Kind;
using Verdict = ObstacleRules.Verdict;

// Laptop tests for ObstacleRules (no headset, no Unity window). Run: python Tools/obstacle_tests/run.py [ghost_run files]
static class ObstacleTests
{
    static int failed, passed;
    static void Check(bool ok, string what) { if (ok) passed++; else { failed++; Console.WriteLine("FAILED: " + what); } }

    // Ride past an obstacle at a fixed sideways position and eye height.
    static Verdict Ride(Kind k, float lateral, float eyes, float speed, float dt)
    {
        for (float a = -8f; a < 4f; a += speed * dt)
        {
            Verdict v = ObstacleRules.Judge(k, a, lateral, eyes, 1.25f, false);
            if (v != Verdict.Pending) return v;
        }
        return Verdict.Pending;
    }

    // Ride through a tunnel; eyes(along) is how high your eyes are at each metre. Also returns how many panels broke.
    static (Verdict v, int broken) Tunnel(float length, float lateral, Func<float, float> eyes, float speed, float dt)
    {
        int bits = 0;
        Verdict v = Verdict.Pending;
        for (float a = -8f; a < length + 4f && v == Verdict.Pending; a += speed * dt)
            v = ObstacleRules.JudgeTunnel(a, lateral, eyes(a), 1.25f, length, ref bits);
        int n = 0; for (int b = bits; b != 0; b &= b - 1) n++;
        return (v, n);
    }

    // Keep rowing at full speed toward a solid wall 12 m ahead for 60 s: where do you end up, and how hard is the braking
    // while you're faster than 1 m/s? (Below that, the last centimetres are a change of a few cm/s.)
    static (float end, float hardest) RowInto(float speed, float dt)
    {
        float x = -12f, before = speed, hardest = 0f;
        for (float t = 0; t < 60f; t += dt)
        {
            float v = Mathf.Min(speed, ObstacleRules.SpeedToward(-x));
            if (before > 1f) hardest = Math.Max(hardest, (before - v) / dt);
            x += v * dt;
            before = v;
        }
        return (x, hardest);
    }

    static int Main(string[] files)
    {
        // 6.5 m/s at the longest frame the game allows (0.05 s) must still catch every obstacle.
        foreach (float speed in new[] { 0.5f, 3f, 6.5f }) foreach (float dt in new[] { 1 / 72f, 0.05f })
        {
            string at = $" at {speed} m/s, {dt:0.000} s frames";
            Check(Ride(Kind.Beam, 0, 1.6f, speed, dt) == Verdict.Hit, "standing under a beam hits" + at);
            Check(Ride(Kind.Beam, 0, 1.2f, speed, dt) == Verdict.Cleared, "squatting clears a beam" + at);
            Check(Ride(Kind.WallLeft, 0, 1.6f, speed, dt) == Verdict.Hit, "riding straight hits a wall" + at);
            Check(Ride(Kind.WallRight, 0, 1.6f, speed, dt) == Verdict.Hit, "riding straight hits a right wall" + at);
            Check(Ride(Kind.WallLeft, 0.6f, 1.6f, speed, dt) == Verdict.Cleared, "leaning right clears a left wall" + at);
            Check(Ride(Kind.WallLeft, -0.6f, 1.6f, speed, dt) == Verdict.Hit, "leaning the wrong way hits" + at);
            Check(Ride(Kind.WallRight, -0.6f, 1.6f, speed, dt) == Verdict.Cleared, "leaning left clears a right wall" + at);
            Check(Ride(Kind.Block, 0, 1.6f, speed, dt) == Verdict.Hit, "an unsmashed block hits" + at);
            foreach (Kind k in new[] { Kind.Beam, Kind.WallLeft, Kind.WallRight, Kind.Block })
                Check(Ride(k, 4f, 1.2f, speed, dt) == Verdict.Missed, "going around is a miss: " + k + at);
            foreach (float length in new[] { 10.5f, 12f, 15f })
            {
                string t = $" of a {length} m tunnel" + at;
                int all = ObstacleRules.Panels(length);
                Check(Tunnel(length, 0, a => 1.2f, speed, dt) == (Verdict.Cleared, 0), "staying down is the way out" + t);
                Check(Tunnel(length, 0, a => 1.6f, speed, dt) == (Verdict.Hit, all), "standing breaks every panel" + t);
                Check(Tunnel(length, 0, a => a < 1f ? 1.6f : 1.2f, speed, dt) == (Verdict.Cleared, 1), "squatting 1 m late is forgiven" + t);
                Check(Tunnel(length, 0, a => a > length - 1f ? 1.6f : 1.2f, speed, dt) == (Verdict.Cleared, 1), "standing up 1 m early is forgiven" + t);
                Check(Tunnel(length, 0, a => a > length / 2 ? 1.6f : 1.2f, speed, dt).v == Verdict.Hit, "standing up halfway isn't" + t);
                Check(Tunnel(length, 0, a => a < 1f || a > length - 1f ? 1.2f : 1.6f, speed, dt).v == Verdict.Hit, "squatting only at both ends isn't enough" + t);
                Check(Tunnel(length, 4f, a => 1.2f, speed, dt).v == Verdict.Missed, "going around is a miss" + t);
            }
            Check(RowInto(speed, dt) is var (end, hardest) && end < -1.1f && end > -1.5f, $"rowing at a high wall stops in front of it, not in or behind it (at {end:0.00} m)" + at);
            Check(hardest < 7f, $"and stops gently (at most {hardest:0.0} m/s per second)" + at);
        }
        Check(ObstacleRules.Judge(Kind.Block, -2f, 0, 1.6f, 1.25f, true) == Verdict.Cleared, "a smashed block is cleared");

        // Punch versus the forward swing of a rowing pull: a smooth 0.45 m reach, slow (rowing) or quick (punch).
        bool Reach(float seconds)
        {
            var p = new ObstacleRules.Punch(); bool any = false;
            const float dt = 1 / 72f;
            for (int i = 0; i < 20; i++) p.Step(dt, Vector3.zero, Vector3.forward);
            for (float t = 0; t <= seconds; t += dt)
                any |= p.Step(dt, Vector3.forward * (0.45f * 0.5f * (1 - Mathf.Cos(Mathf.PI * Mathf.Min(1, t / seconds)))), Vector3.forward);
            return any;
        }
        Check(!Reach(0.45f), "a normal rowing swing (peak 1.6 m/s) is no punch");
        Check(!Reach(0.32f), "a hurried rowing swing (peak 2.2 m/s) is no punch");
        Check(!Reach(0.22f), "a half-hearted punch (peak 3.2 m/s) doesn't count");
        Check(Reach(0.15f), "a quick punch (peak 4.7 m/s) counts");
        Check(ObstacleRules.InReach(-1.9f, 0, 1.2f, 6f), "at 6 m/s a punch counts 1.9 m early");
        Check(!ObstacleRules.InReach(-1.9f, 0, 1.2f, 0f), "standing still you must be close");
        Check(!ObstacleRules.InReach(-0.3f, 1.5f, 1.2f, 3f), "a punch beside the block misses");

        var st = new ObstacleRules.Streak();
        st.Clear(); st.Clear();
        for (int i = 0; i < 60; i++) st.Tick(0.05f, 0, false);
        Check(st.Now == 2, "a 3 s stop keeps the streak");
        for (int i = 0; i < 200; i++) st.Tick(0.05f, 0, true);
        Check(st.Now == 2, "curling or a station keeps the streak");
        for (int i = 0; i < 90; i++) st.Tick(0.05f, 0, false);
        Check(st.Now == 0 && st.Best == 2, "a long stop breaks the streak, the best stays");

        SquatsAndJumps();
        Rowing();
        Layout();

        // Real recorded runs, replayed: the player isn't dodging, so nothing should be cleared by accident.
        foreach (string f in files) Replay(f);
        Console.WriteLine($"{passed} checks passed, {failed} failed");
        return failed;
    }

    // Head heights as a person makes them, at 72 frames per second. Returns the squats counted and jumps seen.
    static (int squats, int jumps) Move(ObstacleRules.Body b, params (float height, float seconds)[] steps)
    {
        const float dt = 1 / 72f;
        int squats = 0, jumps = 0;
        float at = steps[0].height;
        foreach (var (height, seconds) in steps)
        {
            float from = at;
            for (float t = dt; t <= seconds + 1e-4f; t += dt)
            {
                at = from + (height - from) * 0.5f * (1 - Mathf.Cos(Mathf.PI * Mathf.Min(1, t / seconds)));
                b.Step(dt, at);
                if (b.Squatted) squats++;
                if (b.TookOff) jumps++;
            }
            at = height;
        }
        return (squats, jumps);
    }

    // How far you get with these strokes (metres in front of the head, one value every `step` seconds, both hands gripping all the
    // time), with StoneRow's own numbers for push and glide. `old`: the rule until 29 Dec ("toward the head"), for comparison.
    static float Row(float[] hand, float step, float look, bool old, out float slowest)
    {
        const float dt = 1 / 72f;
        float x = 0f, v = 0f, pending = 0f, before = hand[0], speed = 0f; bool pulling = false; slowest = 99f;
        Vector3 facing = Vector3.forward, eyes = new(Mathf.Sin(look * Mathf.Deg2Rad), 0f, Mathf.Cos(look * Mathf.Deg2Rad));
        for (float t = dt; t < (hand.Length - 1) * step; t += dt)
        {
            int i = (int)(t / step); float k = t / step - i;
            float at = Mathf.Lerp(hand[i], hand[Math.Min(i + 1, hand.Length - 1)], 0.5f - 0.5f * Mathf.Cos(Mathf.PI * k));
            speed = Mathf.Lerp(speed, (at - before) / dt, 1f - Mathf.Exp(-dt / 0.04f)); before = at;
            if (t < 1f) facing = RowRule.Facing(facing, eyes, dt); // a glance of one second
            else facing = RowRule.Facing(facing, Vector3.forward, dt);
            pulling = old ? Mathf.Abs(at) > 0.05f && -Mathf.Sign(at) * speed > (pulling ? 0.15f : 0.35f)
                          : RowRule.Pulls(new Vector3(0f, 0f, speed), facing, pulling, 0.35f, 0.15f);
            if (pulling) pending += -speed * 5f * 1.3f * dt;
            float feed = pending * (1f - Mathf.Exp(-dt / 0.25f)); v += feed; pending -= feed;
            v = Mathf.Clamp(v * Mathf.Exp(-dt / 3.5f), -6.5f, 6.5f);
            x += v * dt; slowest = Mathf.Min(slowest, v);
        }
        return x;
    }

    static void Rowing()
    {
        // The strokes with which the player was pushed back in the run of 29 Dec, 23:01: quick, short, ending behind the head.
        float[] left = { -0.03f, -0.02f, 0.22f, -0.01f, -0.04f, 0.20f, -0.03f, -0.03f, 0.21f, -0.02f, -0.04f, 0.20f, -0.01f, -0.05f, 0.18f, 0.00f, -0.08f, 0.18f, -0.00f, -0.06f, 0.18f, -0.02f, -0.10f, 0.08f, 0.16f };
        float[] right = { -0.12f, -0.07f, 0.15f, -0.09f, -0.08f, 0.12f, -0.13f, -0.10f, 0.12f, -0.12f, -0.09f, 0.10f, -0.14f, -0.11f, 0.10f, -0.08f, -0.11f, 0.11f, -0.10f, -0.12f, 0.11f, -0.08f, -0.17f, 0.03f, 0.10f };
        const float step = 0.1111f;
        foreach (var (name, hand) in new[] { ("left", left), ("right", right) })
        {
            float was = Row(hand, step, 0f, true, out float worst), now = Row(hand, step, 0f, false, out float slowest);
            Console.WriteLine($"  the player's own strokes, {name} hand, {(hand.Length - 1) * step:0.0} s: old rule {was:0.0} m (slowest {worst:0.0} m/s), new rule {now:0.0} m");
            Check(now > 5f, $"short strokes behind the head carry you forward ({now:0.0} m)");
            Check(slowest >= 0f, $"and never backwards ({slowest:0.0} m/s)");
            Check(now > was + 1f, "and further than with the old rule");
        }
        // Long normal strokes in front of the body: both rules agree, and a glance to the side changes little.
        var normal = new float[60];
        for (int i = 0; i < normal.Length; i++) normal[i] = 0.35f + 0.22f * Mathf.Cos(i * 0.1f / 1.6f * 2f * Mathf.PI);
        float o = Row(normal, 0.1f, 0f, true, out _), n = Row(normal, 0.1f, 0f, false, out _), glance = Row(normal, 0.1f, 60f, false, out _);
        Check(Mathf.Abs(o - n) < 0.05f * o, $"normal rowing feels the same as before ({o:0.0} m and {n:0.0} m)");
        Check(glance > 0.8f * n, $"looking 60 degrees to the side for a second barely slows you ({glance:0.0} of {n:0.0} m)");
        Check(!RowRule.Pulls(Vector3.forward * 3f, Vector3.forward, true, 0.35f, 0.15f), "a hand moving forward is never a pull, wherever it is");
    }

    static void SquatsAndJumps()
    {
        foreach (float h in new[] { 1.40f, 1.60f, 1.80f }) // short to tall players (eye height)
        {
            string who = $" (eyes at {h:0.0} m)";
            ObstacleRules.Body New() { var x = new ObstacleRules.Body(); Move(x, (h, 1.5f)); return x; }
            var b = New();
            Check(Mathf.Abs(b.Standing - h) < 0.01f, "standing height is learned" + who);
            Check(Move(b, (h * 0.7f, 0.6f), (h, 0.6f), (h * 0.7f, 0.6f), (h, 0.6f), (h * 0.7f, 0.6f), (h, 0.6f)) == (3, 0), "three squats count as three, and no jump" + who);
            Check(b.Charge == 3, "three squats are saved up" + who);
            Check(Move(b, (h * 0.75f, 0.35f), (h + 0.20f, 0.30f), (h, 0.25f)) == (1, 1), "a squat and a real jump: one more squat, one jump" + who);
            Check(b.Spend() == 4 && b.Charge == 0, "the jump uses up all four" + who);
            Move(b, (h, 1f));
            Check(Mathf.Abs(b.Standing - h) < 0.02f, "jumping doesn't change the standing height" + who);
            Check(Move(New(), (h * 0.70f, 0.5f), (h, 0.35f), (h + 0.03f, 0.1f), (h, 0.2f)).jumps == 0, "standing up quickly is no jump" + who);
            Check(Move(New(), (h * 0.88f, 0.3f), (h, 0.3f), (h * 0.88f, 0.3f), (h, 0.3f)) == (0, 0), "a nod or a slight bend is no squat" + who);
            Check(Move(New(), (h + 0.05f, 0.4f), (h, 0.4f)).jumps == 0, "going up on your toes is no jump" + who);
            Check(Move(New(), (h * 0.85f, 0.25f), (h + 0.12f, 0.25f), (h, 0.2f)).jumps == 1, "a small jump (12 cm) counts" + who);
            var many = New();
            for (int i = 0; i < 8; i++) Move(many, (h * 0.7f, 0.5f), (h, 0.5f));
            Check(many.Charge == 5 && many.Total == 8, "the charge stops at five squats" + who);
        }

        int[] walls = { 0, 0, 1, 2, 3, 3 };
        for (int n = 0; n < walls.Length; n++)
            Check(ObstacleRules.WallsCleared(ObstacleRules.SquatReach[n]) == walls[n], $"{n} squats clear {walls[n]} high walls (got {ObstacleRules.WallsCleared(ObstacleRules.SquatReach[n])})");
        // Solid walls: landing between two of them must never leave you stuck. From right in front of a wall (or a few metres
        // back) two squats are always enough for the next one, and one squat never is.
        foreach (float back in new[] { 0.55f, 1f, 2f, 3f, 4.5f })
        {
            Check(ObstacleRules.WallsCleared(6f, back) == 0, $"one squat clears nothing from {back} m");
            for (int n = 2; n <= 5; n++)
                Check(ObstacleRules.WallsCleared(ObstacleRules.SquatReach[n], back, back + 7f, back + 15f) >= 1, $"{n} squats clear a wall from {back} m");
        }
        Check(ObstacleRules.PassOver(-0.6f, 0.3f, 1f) <= -ObstacleRules.Stop, "too low in the air: held in front of the wall");
        Check(ObstacleRules.PassOver(-0.6f, 0.3f, 2f) == 0.3f, "high enough: over it");
        Check(ObstacleRules.PassOver(-8f, 8f, 1f) <= -ObstacleRules.Stop, "even a huge step can't skip through a wall");
        // You don't take off exactly from the middle of the pad: 2 m early or late must still work.
        for (int n = 2; n <= 5; n++)
            foreach (float off in new[] { -2f, 2f })
                Check(ObstacleRules.WallsCleared(ObstacleRules.SquatReach[n], 5f - off, 12f - off, 20f - off) >= walls[n], $"{n} squats, taking off {off:0} m from the middle, still clear {walls[n]} walls");
    }

    // In order, on the path, far enough apart, clear of stations, banners and the stretch a jump carries you over.
    static void Layout()
    {
        foreach (WorkoutPlan.Routine routine in Enum.GetValues(typeof(WorkoutPlan.Routine)))
            for (int round = 1; round <= 3; round++) Layout(routine, round);
        // Rounds get harder, never easier; and the version that worked stays untouched.
        foreach (WorkoutPlan.Routine routine in Enum.GetValues(typeof(WorkoutPlan.Routine)))
            for (int round = 1; round < 3; round++)
            {
                var a = WorkoutPlan.For(routine, round); var b = WorkoutPlan.For(routine, round + 1);
                Check(ObstacleRules.Lay(b).Count >= ObstacleRules.Lay(a).Count && b.squatsPerWall >= a.squatsPerWall && b.beam <= a.beam && b.pull <= a.pull && b.spacing < a.spacing, $"{routine} round {round + 1} is harder than round {round}");
            }
        var fixedCourse = ObstacleRules.Lay(WorkoutPlan.For(WorkoutPlan.Routine.AllRound, 1));
        Check(fixedCourse.Count == ObstacleRules.Spots.Length + 3 && ObstacleRules.Total(WorkoutPlan.For(WorkoutPlan.Routine.AllRound, 1)) == 38, "All-round, round 1 is the fixed course: 38 obstacles, 3 of them tunnels");
        Check(fixedCourse.FindAll(o => o.kind == Kind.Block).Count == 6, "and all 6 blocks of version 26 are still there");
        // Each routine is what it says.
        int Count(WorkoutPlan.Routine r, Kind k) { int n = 0; foreach (var (_, kind, _, _) in ObstacleRules.Lay(WorkoutPlan.For(r, 1))) if (kind == k) n++; return n; }
        foreach (WorkoutPlan.Routine other in Enum.GetValues(typeof(WorkoutPlan.Routine)))
        {
            if (other != WorkoutPlan.Routine.Endurance) Check(Count(WorkoutPlan.Routine.Endurance, Kind.WallLeft) + Count(WorkoutPlan.Routine.Endurance, Kind.WallRight) > Count(other, Kind.WallLeft) + Count(other, Kind.WallRight) && WorkoutPlan.For(WorkoutPlan.Routine.Endurance, 1).pull < WorkoutPlan.For(other, 1).pull, $"Endurance keeps you rowing more than {other}");
            if (other != WorkoutPlan.Routine.Strength) Check(Count(WorkoutPlan.Routine.Strength, Kind.Beam) + Count(WorkoutPlan.Routine.Strength, Kind.Tunnel) > Count(other, Kind.Beam) + Count(other, Kind.Tunnel) && Count(WorkoutPlan.Routine.Strength, Kind.Tunnel) == 6, $"Strength has more squats than {other}");
            if (other != WorkoutPlan.Routine.Power) Check(Count(WorkoutPlan.Routine.Power, Kind.Block) > Count(other, Kind.Block) && WorkoutPlan.For(WorkoutPlan.Routine.Power, 1).oneByOne && (WorkoutPlan.For(other, 1).wallsPerPad == 1 || !WorkoutPlan.For(other, 1).oneByOne), $"Power has more punches and jumps than {other}");
        }
        // With more squats asked per wall, the pads still work: `need` squats clear one wall, one less clears none, the most clears three.
        for (int need = 2; need <= 5; need++)
        {
            Check(ObstacleRules.WallsCleared(ObstacleRules.ReachFor(need, need)) == 1 && ObstacleRules.WallsCleared(ObstacleRules.ReachFor(need - 1, need)) == 0, $"{need} squats asked: {need} clear one wall, {need - 1} none");
            Check(ObstacleRules.WallsCleared(ObstacleRules.ReachFor(ObstacleRules.MostSquats(need), need)) == 3, $"{need} squats asked: {ObstacleRules.MostSquats(need)} clear all three");
        }
        // Power: one wall per jump, from the pad and from in front of each wall, and landing always before the next one.
        for (int squats = 2; squats <= 5; squats++)
        {
            float far = ObstacleRules.ReachFor(squats, 2, true);
            Check(ObstacleRules.WallsCleared(far, 5f, 12f, 20f) == 1 && ObstacleRules.WallsCleared(far, 1.2f, 9.2f) == 1, $"Power: {squats} squats clear exactly one wall");
        }
        Check(WorkoutPlan.StationTries(1) == 1 && WorkoutPlan.StationTries(2) == 1 && WorkoutPlan.StationTries(3) == 3 && WorkoutPlan.StationTriesInAll == 5, "one T at the first two stations, three at the last");
        WorkoutPlan.Begin(WorkoutPlan.Routine.Power, 2);
        bool more = WorkoutPlan.FinishRound(new WorkoutPlan.Work { squats = 10, seconds = 200 }); WorkoutPlan.NextRound();
        bool evenMore = WorkoutPlan.FinishRound(new WorkoutPlan.Work { squats = 12, seconds = 210 });
        Check(more && !evenMore && WorkoutPlan.Round == 2 && WorkoutPlan.Total.squats == 22 && WorkoutPlan.Total.seconds == 410, "two rounds: one more after the first, none after the second, and both are added up");
        WorkoutPlan.Reset();
        PadWalls();
    }

    static void Layout(WorkoutPlan.Routine routine, int round)
    {
        Vector2[] stations = { new(13.52f, 145.84f), new(89.7f, 92.37f), new(16.8f, -3.9f) };
        WorkoutPlan.Level level = WorkoutPlan.For(routine, round);
        var spots = ObstacleRules.Lay(level);
        int[] kinds = new int[6]; float metres = 0f; foreach (var (_, k, _, l) in spots) { kinds[(int)k]++; metres += l; }
        for (int part = 1; part <= 3; part++)
        {
            float last = -99f; int n = 0; Kind before = Kind.High, twoBefore = Kind.High;
            foreach (var (p, kind, at, length) in spots)
            {
                if (p != part) continue;
                string what = $"{routine} round {round}: part {part} {kind} at {at}";
                float s = ObstacleRules.Project(part, at, out _, out Vector2 on, out _);
                Check(Vector2.Distance(at, on) < 0.3f, what + " is on the path");
                Check(Vector2.Distance(at, stations[part - 1]) > 6f, what + " is clear of the station");
                float room = before == Kind.Tunnel && level.order == null ? 7.5f : 8.4f; // you leave a tunnel already in the squat
                Check(s - last >= room, what + $" is at least {room} m after the one before ({s - last:0.0} m)");
                Check((kind == Kind.Tunnel) == (length > 0f), what + " has a length only if it's a tunnel");
                if (kind == Kind.Tunnel)
                {
                    Check(length >= 10f && Mathf.Abs(length / ObstacleRules.Panel - ObstacleRules.Panels(length)) < 0.01f, what + $" is made of whole panels ({length} m)");
                    Vector2 middle = ObstacleRules.At(part, s + length / 2, out _), end = ObstacleRules.At(part, s + length, out _);
                    Check(Vector2.Distance(end, stations[part - 1]) > 5f, what + $" ends clear of the station ({Vector2.Distance(end, stations[part - 1]):0.0} m)");
                    Check(Vector2.Distance(middle, (at + end) / 2) < 1f, what + $" is nearly straight (bends {Vector2.Distance(middle, (at + end) / 2):0.0} m)");
                    foreach (var (pp, pad, _) in ObstacleRules.Pads)
                        if (pp == part && ObstacleRules.Project(part, pad, out _, out _, out _) is var padAt && padAt > s) Check(padAt - s - length > 4f, what + $" ends before the next jump pad ({padAt - s - length:0.0} m)");
                }
                Check(!(kind == before && kind == twoBefore), what + " isn't the third of its kind in a row");
                foreach (var (pp, pad, towards) in ObstacleRules.Pads)
                {
                    if (pp != part) continue;
                    float ps = ObstacleRules.Project(part, pad, out _, out _, out _);
                    Check(s < ps - 4f || s > ps + ObstacleRules.ClearAfterPad(level) - 0.5f, what + $" can't be jumped over from the pad ({s - ps:0.0} m from it)");
                }
                last = s + length; twoBefore = before; before = kind; n++;
            }
        }
        Console.WriteLine($"  {routine,-10} round {round}: {spots.Count + ObstacleRules.Pads.Length * level.wallsPerPad,3} obstacles: {kinds[0]} beams, {kinds[1] + kinds[2]} gaps, {kinds[3]} blocks, {kinds[5]} tunnels ({metres:0} m), {ObstacleRules.Pads.Length * level.wallsPerPad} high walls ({(level.oneByOne ? "one jump each" : "up to three in one jump")}, {level.squatsPerWall} squats for the first)");
    }

    static void PadWalls()
    {
        foreach (var (part, pad, towards) in ObstacleRules.Pads)
            foreach (float d in ObstacleRules.HighAt)
            {
                Vector2 at = pad + (towards - pad).normalized * d;
                ObstacleRules.Project(part, at, out _, out Vector2 on, out _);
                Check(Vector2.Distance(at, on) < 2f, $"the high wall {d} m after the pad at {pad} stands across the path (off by {Vector2.Distance(at, on):0.0} m)");
            }
    }

    static void Replay(string file)
    {
        var run = new List<float[]>();
        foreach (string line in File.ReadLines(file))
            if (line.Length > 0 && line[0] != 't' && line[0] != '#')
                run.Add(Array.ConvertAll(line.Split(','), x => float.Parse(x, CultureInfo.InvariantCulture)));
        var counts = new Dictionary<Verdict, int>();
        int unseen = 0; float worst = 0;
        foreach (var (part, kind, at) in ObstacleRules.Spots)
        {
            float s = ObstacleRules.Project(part, at, out Vector2 dir, out Vector2 on, out _);
            Vector2 right = new(dir.y, -dir.x);
            float slide = 0; Verdict v = Verdict.Pending; float[] prev = null;
            foreach (float[] r in run)
            {
                var p = new Vector2(r[1], r[3]);
                if (Vector2.Distance(p, at) > 25f) { prev = r; continue; }
                float me = ObstacleRules.Project(part, p, out _, out _, out float side);
                if (prev != null && s - me < 18f && s - me > -3f)
                {
                    Vector2 a = new(prev[1], prev[3]); float dt = Math.Max(0.02f, r[0] - prev[0]);
                    for (int i = 1; i <= 8 && v == Verdict.Pending; i++) // between the 10-per-second samples
                    {
                        Vector2 q = Vector2.Lerp(a, p, i / 8f) - on;
                        float along = Vector2.Dot(q, dir), across = Vector2.Dot(q, right);
                        if (along < -7f)
                        {
                            slide = Mathf.Lerp(slide, Mathf.Clamp(side, -3f, 3f), 1 - Mathf.Exp(-dt / 8f / 0.35f));
                        }
                        v = ObstacleRules.Judge(kind, along, across - slide, 1.27f, 0.99f, false);
                        if (v != Verdict.Pending)
                        {
                            counts[v] = counts.GetValueOrDefault(v) + 1;
                            worst = Math.Max(worst, Math.Abs(across - slide));
                            Console.WriteLine($"    {kind,-9} {v,-7} {across - slide,5:0.00} m from its middle");
                        }
                    }
                }
                prev = r;
                if (v != Verdict.Pending) break;
            }
            if (v == Verdict.Pending) unseen++;
        }
        Console.WriteLine($"  {Path.GetFileName(file)}: hit {counts.GetValueOrDefault(Verdict.Hit)}, cleared by accident {counts.GetValueOrDefault(Verdict.Cleared)}, " +
                          $"gone around {counts.GetValueOrDefault(Verdict.Missed)}, never reached {unseen}");
    }
}
