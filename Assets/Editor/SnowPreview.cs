using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Pictures of the snow without a headset: opens the course, "rows" a fixed route (slow, then fast) and saves what the
// player would see, plus a view from behind. Used to check a change on the laptop before anyone puts the headset on.
// Command line: Unity -batchmode -projectPath <this project> -buildTarget Android -executeMethod SnowPreview.Run -shots <folder>
// (not -nographics, and no -quit: it closes Unity itself)
// SnowPreview.RunObstacles plays the whole course with the ice obstacles and the game's real movement code, tries to force its
// way through a solid wall, takes pictures, and logs what was cleared against what should have been.
public static class SnowPreview
{
    const string Key = "SnowPreview.folder", ObstacleKey = "SnowPreview.obstacles", RoutineKey = "SnowPreview.routine", RoundsKey = "SnowPreview.rounds";
    const float Fps = 36f;

    // The first part of the course, along its coins (x, z).
    static readonly Vector2[] Route =
    {
        new(0f, 0f), new(-0.6f, 21.8f), new(-0.6f, 41.4f), new(3f, 52.1f), new(15.3f, 56.1f), new(27.6f, 62.5f),
        new(29f, 74.7f), new(24.8f, 82.8f), new(15.4f, 85.9f), new(3.1f, 90f), new(-0.7f, 100.1f)
    };

    // Distance along the route at which to take a picture, and a name.
    static readonly (float at, string name)[] Shots =
    {
        (0.3f, "1_start"), (10f, "2_slow"), (17f, "3_speeding_up"), (30f, "4_fast"), (52f, "5_river"), (70f, "6_hills"), (92f, "7_trees")
    };

    static string folder;
    static LocomotionTechnique loco;
    static Thaw thaw;
    static StoneRow row;
    static River river;
    static Transform rig, head;
    static float s, started;
    static int shot, frame;
    static double wallStart;
    static Camera cam;

    public static void RunObstacles()
    {
        SessionState.SetBool(ObstacleKey, true);
        string[] a = Environment.GetCommandLineArgs();
        int r = Array.IndexOf(a, "-routine"), n = Array.IndexOf(a, "-rounds");
        SessionState.SetString(RoutineKey, r >= 0 ? a[r + 1] : "AllRound");
        SessionState.SetInt(RoundsKey, n >= 0 ? int.Parse(a[n + 1]) : 1);
        Run();
    }

    public static void Run()
    {
        string[] a = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(a, "-shots");
        SessionState.SetString(Key, i >= 0 ? a[i + 1] : "Builds/snow_preview");
        EditorSceneManager.OpenScene("Assets/Scenes/ParkourChallenge.unity", OpenSceneMode.Single);
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    static void Resume()
    {
        folder = SessionState.GetString(Key, "");
        if (folder == "") return;
        wallStart = EditorApplication.timeSinceStartup;
        EditorApplication.update += Tick;
    }

    static void Done(int code)
    {
        SessionState.EraseString(Key);
        SessionState.EraseBool(ObstacleKey);
        EditorApplication.update -= Tick;
        Debug.Log("SnowPreview: finished with code " + code);
        EditorApplication.Exit(code);
    }

    static void Tick()
    {
        if (EditorApplication.timeSinceStartup - wallStart > 240) { Debug.LogError("SnowPreview: took too long"); Done(2); return; }
        if (!EditorApplication.isPlaying) return;
        try { Step(); }
        catch (Exception e) { Debug.LogException(e); Done(3); }
    }

    static int lastFrame = -1;
    static void Step()
    {
        if (Time.frameCount == lastFrame) return; // one step per game frame
        lastFrame = Time.frameCount;
        Time.captureFramerate = (int)Fps;
        if (loco == null)
        {
            if (++frame < 10) return;
            loco = UnityEngine.Object.FindFirstObjectByType<LocomotionTechnique>();
            if (loco == null) return;
            frame = 0; // the scene is loaded again between two rounds: wait a moment then, too
            thaw = loco.GetComponent<Thaw>();
            row = loco.GetComponent<StoneRow>();
            river = loco.GetComponent<River>();
            rig = loco.transform;
            head = loco.hmd.transform;
            loco.enabled = false; // this tool drives instead
            foreach (Canvas c in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None)) c.enabled = false;
            var go = new GameObject("PreviewCamera");
            cam = go.AddComponent<Camera>();
            cam.enabled = false;
            cam.fieldOfView = 80f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 1000f;
            Directory.CreateDirectory(folder);
            started = Time.time;
            Debug.Log("SnowPreview: thaw active " + (thaw != null && thaw.Active) + ", " + SystemInfo.graphicsDeviceName);
            return;
        }

        if (SessionState.GetBool(ObstacleKey, false)) { StepObstacles(); return; }
        float dt = 1f / Fps;
        float speed = s < 1f ? 0.6f : s < 12f ? 2.6f : Mathf.Min(6.2f, 2.6f + (s - 12f) * 0.45f);
        s += speed * dt;
        Along(s, out Vector3 p, out Vector3 dir);
        rig.position = new Vector3(p.x, Ground(p), p.z);
        rig.rotation = Quaternion.LookRotation(dir);
        head.position = rig.position + Vector3.up * 1.65f;
        bool wet = river != null && river.InRiver(rig.position);
        bool pull = (Time.time - started) % 1f < 0.45f; // one stroke a second
        Set(row, "pulling", pull);
        Set(row, "<LastStrokeTime>k__BackingField", Time.time - 0.1f);
        Set(row, "<PullSpeed>k__BackingField", pull ? 1.3f : 0f);
        if (thaw != null) thaw.Motion(speed, false, wet);

        if (shot < Shots.Length && s >= Shots[shot].at)
        {
            string n = Shots[shot].name;
            Vector3 eye = rig.position + Vector3.up * 1.65f;
            Take(n + "_a_eye", eye, Quaternion.LookRotation(dir) * Quaternion.Euler(20f, 0f, 0f));
            Take(n + "_b_behind", eye - dir * 5f + Vector3.up * 1.8f, Quaternion.LookRotation(dir) * Quaternion.Euler(28f, 0f, 0f));
            Take(n + "_c_look_back", eye, Quaternion.LookRotation(-dir) * Quaternion.Euler(22f, 0f, 0f));
            shot++;
            if (shot == Shots.Length)
            {
                Debug.Log($"SnowPreview: thawed {thaw.MeltedPercent:0.0}% of the course after {s:0} m");
                Done(0);
            }
        }
    }

    static ObstacleCourse course;
    static StoneCharger stone;
    static Transform hand;
    static WorkoutMenu menu;
    static WorkoutPlan.Level level;
    static List<(int part, ObstacleRules.Kind kind, Vector2 at)> rides;
    static int pageWait;
    static int part, padsUsed, through, jumps, stations, forced;
    static float eyes = 1.6f, lean, forward, reach, squatClock, forceClock, stuckClock, worst = -99f, fastestStop;
    static bool wasFlying;
    static readonly HashSet<string> taken = new();
    static readonly Dictionary<int, float> sideOf = new();
    static List<(Vector3 centre, Vector3 fwd, Vector3 right)> walls;

    static T Get<T>(object o, string field) =>
        (T)o.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o);

    static object Call(object o, string method, params object[] args) =>
        o.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance).Invoke(o, args);

    // Plays the whole course with the game's REAL movement code (LocomotionTechnique): only the headset, the stone hand and the
    // rowing speed are simulated. It squats, leans and punches (at every third obstacle it does nothing, to see the hits). At the
    // first wall it also tries to force its way through, by rowing and by walking. Then it squats and really jumps, on the pads
    // and in front of any wall it lands at.
    static void StepObstacles()
    {
        const float dt = 1f / Fps;
        if (course == null)
        {
            course = loco.GetComponent<ObstacleCourse>();
            stone = loco.GetComponent<StoneCharger>();
            foreach (OVRCameraRig r in GameObject.FindObjectsByType<OVRCameraRig>(FindObjectsSortMode.None)) { hand = r.rightHandAnchor; r.enabled = false; }
            loco.enabled = true;
            menu = loco.GetComponent<WorkoutMenu>();
            padsUsed = 0; squatClock = 0f; wasFlying = false; sideOf.Clear(); eyes = 1.6f; lean = forward = 0f; pageWait = 0; level = null;
        }
        if (menu.Open != WorkoutMenu.Page.None || (WorkoutPlan.Round == 0)) { UseMenu(); return; }
        if (level == null)
        {
            level = WorkoutPlan.Now;
            rides = ObstacleRules.Lay(level);
            walls = new();
            foreach (var (_, pad, towards) in ObstacleRules.Pads)
                for (int k = 0; k < level.wallsPerPad; k++)
                {
                    Vector2 way = (towards - pad).normalized, on = pad + way * ObstacleRules.HighAt[k];
                    var f = new Vector3(way.x, 0f, way.y);
                    walls.Add((new Vector3(on.x, SnowCover.PathHeight(on.x, on.y), on.y), f, Vector3.Cross(Vector3.up, f)));
                }
            if (WorkoutPlan.Round > 1) rig.position += Vector3.forward * 6f;
            Debug.Log($"SnowPreview: {WorkoutPlan.Chosen} round {WorkoutPlan.Round} of {WorkoutPlan.Rounds}: {ObstacleRules.Total(level)} obstacles");
        }
        int section = Get<int>(loco, "section");
        if (section > 3)
        {
            return; // the rest or result screen comes up by itself
        }
        part = Mathf.Max(1, section);
        bool air = Get<bool>(loco, "flying");
        Vector3 feet = new(head.position.x, rig.position.y, head.position.z);
        var flat = new Vector2(feet.x, feet.z);
        float me = ObstacleRules.Project(part, flat, out Vector2 dir2, out _, out float side);

        // Did it ever get to the other side of a wall without being above it? (Checked here from the positions alone.)
        for (int k = 0; k < walls.Count; k++)
        {
            Vector3 d = feet - walls[k].centre;
            float along = Vector3.Dot(d, walls[k].fwd), across = Vector3.Dot(d, walls[k].right);
            if (Mathf.Abs(across) > 6.5f || Mathf.Abs(along) > 9f) { sideOf.Remove(k); continue; }
            if (sideOf.TryGetValue(k, out float was) && was < 0f && along >= 0f && d.y < ObstacleRules.HighTop - 0.2f) { through++; Debug.LogError($"SnowPreview: went THROUGH wall {k + 1} at height {d.y:0.0} m"); }
            if (along < 0f && d.y < 1f) worst = Mathf.Max(worst, along);
            sideOf[k] = along;
        }

        // A station: skip it, as A or X does.
        var pin = Get<PinStation>(loco, "pin");
        if (pin.Active) { pin.End(); Call(loco, "FinishHoop"); stations++; }

        // Where to go: a point on the riders' line 3 m ahead; along the pad's direction in front of a wall.
        Vector2 target = Point(part, me + 3f);
        Vector3 fwd = new Vector3(target.x - feet.x, 0f, target.y - feet.z).normalized;
        bool atWall = course.AtWall(feet, out Vector3 over);
        float speed = air ? 0f : 6f;
        int onPad = -1;
        for (int k = 0; k < ObstacleRules.Pads.Length; k++)
            if (ObstacleRules.Pads[k].part == section && Vector2.Distance(ObstacleRules.Pads[k].pad, flat) < 1.2f) onPad = k;
        bool jumpHere = !air && (onPad >= padsUsed || (atWall && WallAhead(feet) < 1.45f));
        if (atWall || onPad >= 0) fwd = atWall ? over : new Vector3((ObstacleRules.Pads[onPad].towards - ObstacleRules.Pads[onPad].pad).normalized.x, 0f, (ObstacleRules.Pads[onPad].towards - ObstacleRules.Pads[onPad].pad).normalized.y);

        // First visit to a wall: ride past the first pad without jumping, then row and walk into the wall for 3 s.
        if (forced == 0 && onPad == 0) jumpHere = false;
        forward = Mathf.MoveTowards(forward, 0f, dt);
        if (forced == 0 && atWall && WallAhead(feet) < 1.45f)
        {
            jumpHere = false;
            forceClock += dt;
            forward = Mathf.PingPong(forceClock, 0.9f); // steps up to 0.9 m forward in the real room, and back
            Shot("wall_a_forcing", 4f);
            if (forceClock > 3f) { forced++; forward = 0f; }
        }
        if (jumpHere)
        {
            speed = 0f;
            squatClock += dt;
            int need = level.squatsPerWall, goal = onPad >= padsUsed && !level.oneByOne ? need + padsUsed : need;
            goal = Mathf.Min(goal, ObstacleRules.MostSquats(need));
            bool last = course.Squats >= goal - 1;
            float t = squatClock % 1.1f;
            eyes = t < 0.5f ? Mathf.MoveTowards(eyes, 1.12f, 1.4f * dt) : Mathf.MoveTowards(eyes, last ? 1.85f : 1.6f, 2.2f * dt);
            if (course.Squats >= goal - 1 && t > 0.45f) Shot($"jump{jumps + 1}_a_ready", 4f);
        }
        else squatClock = 0f;

        // The next obstacle to ride through, and the right move for it.
        float away = 99f;
        int n = 0, next = 0;
        var kind = ObstacleRules.Kind.Beam;
        foreach (var (p, k, at) in rides)
        {
            n++;
            if (p != section) continue;
            float d = ObstacleRules.Project(p, at, out _, out _, out _) - me;
            if (d > -0.8f && d < away) { away = d; kind = k; next = n; }
        }
        bool act = !air && away < 5f && next % 3 != 0;
        if (!jumpHere) eyes = Mathf.MoveTowards(eyes, act && kind == ObstacleRules.Kind.Beam ? 1.05f : 1.6f, 1.6f * dt);
        lean = Mathf.MoveTowards(lean, !act ? 0f : kind == ObstacleRules.Kind.WallLeft ? 0.65f : kind == ObstacleRules.Kind.WallRight ? -0.65f : 0f, 1.3f * dt);
        bool punching = act && kind == ObstacleRules.Kind.Block && away < 2.2f;
        reach = Mathf.MoveTowards(reach, punching ? 0.7f : 0.1f, (punching ? 5.5f : 1.5f) * dt);

        // The simulated headset, hand and rowing. Everything else is the game itself.
        rig.rotation = Quaternion.Slerp(rig.rotation, Quaternion.LookRotation(fwd), 0.35f);
        head.localPosition = new Vector3(lean, eyes, forward);
        head.localRotation = Quaternion.identity;
        hand.localPosition = head.localPosition + new Vector3(0.15f, -0.35f, reach);
        bool pull = speed > 0f && !punching && (Time.time - started) % 1f < 0.45f;
        Set(row, "<LastStrokeTime>k__BackingField", Time.time - 0.1f);
        Set(row, "lastPullTime", Time.time);
        if (!air) row.SetVelocity(fwd * speed);

        if (air && !wasFlying)
        {
            jumps++;
            if (onPad >= padsUsed) padsUsed = onPad + 1;
            squatClock = 0f;
        }
        if (air && Mathf.Abs(Get<Vector3>(loco, "velocity").y) < 0.3f) Shot($"jump{jumps}_b_flying", 14f);
        wasFlying = air;
        if (away < 3.5f && !air) Shot($"part{part}_{next:00}_{kind}", 6f);

        stuckClock = Vector2.Distance(flat, lastFlat) > 0.05f || jumpHere || air ? 0f : stuckClock + dt;
        lastFlat = flat;
        if (stuckClock > 12f) { Debug.LogError($"SnowPreview: stuck at {feet}, part {part}"); Done(5); }

        void Shot(string name, float down)
        {
            if (taken.Add($"r{WorkoutPlan.Round}_{name}")) Take($"r{WorkoutPlan.Round}_{name}", head.position, Quaternion.LookRotation(fwd) * Quaternion.Euler(down, 0f, 0f));
        }
    }
    static Vector2 lastFlat;

    // Presses the menu's own buttons, and takes a picture of every page.
    static void UseMenu()
    {
        head.localPosition = new Vector3(0f, 1.6f, 0f);
        head.localRotation = Quaternion.identity;
        if (menu.Open == WorkoutMenu.Page.None) return;
        pageWait++;
        if (pageWait == 1 && menu.Open != WorkoutMenu.Page.Pick)
            Debug.Log($"SnowPreview: round {WorkoutPlan.Round}: cleared {Get<int>(course, "cleared")}, hit {Get<int>(course, "hit")}, missed {Get<int>(course, "missed")}, skipped {Get<int>(course, "skipped")}; meant to clear {rides.Count - rides.Count / 3 + walls.Count} of {ObstacleRules.Total(level)}; {jumps} jumps so far, got through a wall {through} times, coins {loco.parkourCounter.coinCount}, time {loco.parkourCounter.timeCounter:0} s");
        string page = $"menu_{menu.Open}_{WorkoutPlan.Round}";
        if (pageWait == 12) { Take(page + "_a", head.position, rig.rotation * Quaternion.Euler(6f, 0f, 0f)); }
        if (menu.Open == WorkoutMenu.Page.Pick && pageWait == 14)
        {
            menu.Choose((WorkoutPlan.Routine)Enum.Parse(typeof(WorkoutPlan.Routine), SessionState.GetString(RoutineKey, "AllRound")));
            menu.SetRounds(SessionState.GetInt(RoundsKey, 1));
        }
        if (menu.Open == WorkoutMenu.Page.Pick && pageWait == 20) Take(page + "_b_chosen", head.position, rig.rotation * Quaternion.Euler(6f, 0f, 0f));
        if (pageWait < 26) return;
        pageWait = 0;
        if (menu.Open == WorkoutMenu.Page.Pick) { menu.Begin(); rig.position += Vector3.forward * 6f; }
        else if (menu.Open == WorkoutMenu.Page.Rest) { Debug.Log($"SnowPreview: rest screen after round {WorkoutPlan.Round}"); menu.GoNow(); }
        else
        {
            WorkoutPlan.Work w = WorkoutPlan.Total;
            Debug.Log($"SnowPreview: result screen: {w.squats} squats, {w.jumps} jumps, {w.punches} punches, {w.cleared} of {w.met} cleared, {w.seconds:0} s in {WorkoutPlan.Rounds} rounds");
            Debug.Log($"SnowPreview: got through a wall {through} times in all");
            Done(through == 0 ? 0 : 4);
        }
    }

    static float WallAhead(Vector3 feet)
    {
        float best = 99f;
        foreach (var w in walls)
        {
            Vector3 d = feet - w.centre;
            float along = -Vector3.Dot(d, w.fwd);
            if (along > 0f && Mathf.Abs(Vector3.Dot(d, w.right)) < 14f && Mathf.Abs(d.y) < 3f) best = Mathf.Min(best, along);
        }
        return best;
    }

    static Vector2 Point(int p, float at)
    {
        Vector2[] path = ObstacleRules.Paths[p - 1];
        for (int i = 0; i + 1 < path.Length; i++)
        {
            Vector2 d = path[i + 1] - path[i];
            if (at <= d.magnitude) return path[i] + d.normalized * Mathf.Max(0f, at);
            at -= d.magnitude;
        }
        return path[^1] + (path[^1] - path[^2]).normalized * at; // past the end: on through the banner
    }

    static void Set(object o, string field, object value)
    {
        FieldInfo f = o?.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance);
        if (f != null) f.SetValue(o, value);
    }

    static void Along(float dist, out Vector3 p, out Vector3 dir)
    {
        for (int i = 0; i + 1 < Route.Length; i++)
        {
            Vector2 d = Route[i + 1] - Route[i];
            if (dist <= d.magnitude || i + 2 == Route.Length)
            {
                Vector2 q = Route[i] + d.normalized * dist;
                p = new Vector3(q.x, 0f, q.y);
                dir = new Vector3(d.x, 0f, d.y).normalized;
                return;
            }
            dist -= d.magnitude;
        }
        p = default; dir = Vector3.forward;
    }

    static float Ground(Vector3 p)
    {
        float best = -0.2f;
        foreach (RaycastHit h in Physics.RaycastAll(new Vector3(p.x, 3f, p.z), Vector3.down, 6f, ~0, QueryTriggerInteraction.Ignore))
            if (h.normal.y > 0.6f && !h.collider.transform.IsChildOf(rig) && h.point.y > best && h.point.y < 2.5f) best = h.point.y;
        return best;
    }

    static void Take(string name, Vector3 pos, Quaternion rot)
    {
        cam.transform.SetPositionAndRotation(pos, rot);
        var rt = RenderTexture.GetTemporary(1200, 900, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB, 4);
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(1200, 900, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 1200, 900), 0, 0);
        tex.Apply();
        File.WriteAllBytes(Path.Combine(folder, name + ".jpg"), tex.EncodeToJPG(88));
        RenderTexture.active = null;
        cam.targetTexture = null;
        RenderTexture.ReleaseTemporary(rt);
        UnityEngine.Object.Destroy(tex);
    }
}
