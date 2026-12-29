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
            foreach (Kind k in Enum.GetValues(typeof(Kind)))
                Check(Ride(k, 4f, 1.2f, speed, dt) == Verdict.Missed, "going around is a miss: " + k + at);
        }
        Check(ObstacleRules.Judge(Kind.Block, -2f, 0, 1.6f, 1.25f, true) == Verdict.Cleared, "a smashed block is cleared");

        // Punch versus the forward swing of a rowing pull: a smooth 0.45 m reach, slow (rowing) or quick (punch).
        bool Reach(float seconds, bool grip)
        {
            var p = new ObstacleRules.Punch(); bool any = false;
            const float dt = 1 / 72f;
            for (int i = 0; i < 20; i++) p.Step(dt, Vector3.zero, Vector3.forward, grip);
            for (float t = 0; t <= seconds; t += dt)
                any |= p.Step(dt, Vector3.forward * (0.45f * 0.5f * (1 - Mathf.Cos(Mathf.PI * Mathf.Min(1, t / seconds)))), Vector3.forward, grip);
            return any;
        }
        Check(!Reach(0.45f, false), "a normal rowing swing (peak 1.6 m/s) is no punch");
        Check(!Reach(0.32f, false), "a hurried rowing swing (peak 2.2 m/s) is no punch");
        Check(Reach(0.18f, false), "a quick punch (peak 3.9 m/s) counts");
        Check(!Reach(0.18f, true), "no punch while gripping");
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

        // The layout: in order, close to the path, far enough apart, clear of the station's 5 m zone.
        float last = -99f, closest = 99f;
        foreach (var (kind, at) in ObstacleRules.Spots)
        {
            float s = ObstacleRules.Project(at, out Vector2 dir, out Vector2 on, out _);
            Check(Vector2.Distance(at, on) < 0.8f, $"{kind} at {at} is on the path (off by {Vector2.Distance(at, on):0.0} m)");
            Check(Vector2.Distance(at, new Vector2(13.52f, 145.84f)) > 6f, $"{kind} at {at} is clear of the station");
            Check(s - last >= 8f, $"{kind} at {at} is at least 8 m after the one before ({s - last:0.0} m)");
            closest = Math.Min(closest, s - last);
            Console.WriteLine($"  {s,6:0.0} m  {kind,-9}  {(last < 0 ? 0 : s - last),5:0.0} m after the last");
            last = s;
        }

        // Real recorded runs, replayed: the player isn't dodging, so nothing should be cleared by accident.
        foreach (string f in files) Replay(f);
        Console.WriteLine($"{passed} checks passed, {failed} failed");
        return failed;
    }

    static void Replay(string file)
    {
        var run = new List<float[]>();
        foreach (string line in File.ReadLines(file))
            if (line.Length > 0 && line[0] != 't' && line[0] != '#')
                run.Add(Array.ConvertAll(line.Split(','), x => float.Parse(x, CultureInfo.InvariantCulture)));
        var counts = new Dictionary<Verdict, int>();
        int flown = 0, unseen = 0; float worst = 0;
        foreach (var (kind, at) in ObstacleRules.Spots)
        {
            float s = ObstacleRules.Project(at, out Vector2 dir, out Vector2 on, out _);
            Vector2 right = new(dir.y, -dir.x);
            float slide = 0; Verdict v = Verdict.Pending; float[] prev = null;
            foreach (float[] r in run)
            {
                var p = new Vector2(r[1], r[3]);
                float me = ObstacleRules.Project(p, out _, out _, out float side);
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
                        if (r[2] > 3.6f && along > -1f) { flown++; v = Verdict.Cleared; break; }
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
                          $"gone around {counts.GetValueOrDefault(Verdict.Missed)}, flown over {flown}, never reached {unseen}");
    }
}
