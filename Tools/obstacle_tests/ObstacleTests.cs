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
            Check(many.Charge == ObstacleRules.MaxSquats && many.Total == 8, "the charge stops at five squats" + who);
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
        Vector2[] stations = { new(13.52f, 145.84f), new(89.7f, 92.37f), new(16.8f, -3.9f) };
        Check(ObstacleRules.Total >= 40, $"at least 40 obstacles ({ObstacleRules.Total})");
        for (int part = 1; part <= 3; part++)
        {
            float last = -99f; int n = 0; Kind before = Kind.High, twoBefore = Kind.High;
            foreach (var (p, kind, at) in ObstacleRules.Spots)
            {
                if (p != part) continue;
                string what = $"part {part} {kind} at {at}";
                float s = ObstacleRules.Project(part, at, out _, out Vector2 on, out _);
                Check(Vector2.Distance(at, on) < 0.3f, what + " is on the path");
                Check(Vector2.Distance(at, stations[part - 1]) > 6f, what + " is clear of the station");
                Check(s - last >= 9f, what + $" is at least 9 m after the one before ({s - last:0.0} m)");
                Check(!(kind == before && kind == twoBefore), what + " isn't the third of its kind in a row");
                foreach (var (pp, pad, towards) in ObstacleRules.Pads)
                {
                    if (pp != part) continue;
                    float ps = ObstacleRules.Project(part, pad, out _, out _, out _);
                    Check(s < ps - 4f || s > ps + 38f, what + $" can't be jumped over from the pad ({s - ps:0.0} m from it)");
                }
                last = s; twoBefore = before; before = kind; n++;
            }
            Console.WriteLine($"  part {part}: {n} to ride through");
        }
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
