using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

// Race your own ghost (11 Dec): every run is recorded (head and both hands, 10 times a second, against the course
// timer), and your fastest finished run plays back as a see-through rower alongside you. GapSeconds says how far behind
// (+) or ahead (-) of it you are at this point of the course. Racing a ghost of your past self raised performance and
// motivation over four weeks in "Race Yourselves" (Michael and Lutteroth, CHI 2020). It also echoes the pitch theme,
// "leave part of yourself behind".
// 11 Dec, later: "best" is the highest combined SCORE (WorkoutHud.Score: coins, baskets, curls, rowing, intensity, time),
// not the fastest time, and only runs on the same course version are compared (a run without the rivers isn't a fair
// ghost). Files on the headset (Android/data/<app>/files): ghost_run_<time>.csv per run,
// ghost_best_<course>.csv = the best-scoring finished run on that course version.
// LocomotionTechnique adds this component automatically and calls Tick every frame.
public class GhostRace : MonoBehaviour
{
    public bool ghostOn = true;
    [Tooltip("Course version (set by LocomotionTechnique from its rivers, hills and pads). Each version has its own best.")]
    public string course = "";
    public System.Func<float> scoreProvider;   // the run's final score (set by LocomotionTechnique)
    [Tooltip("Seconds between recorded samples.")]
    public float sampleInterval = 0.1f;

    public bool HasGhost => samples.Count > 1 && BestTime > 0f;
    public bool Racing { get; private set; }
    public float BestTime { get; private set; }
    public float GapSeconds { get; private set; } // + = you are behind the ghost at this point of the course
    public bool NewBest { get; private set; }
    public float BestScore { get; private set; }
    public float RunScore { get; private set; }
    public float RunTime { get; private set; }

    struct Sample { public float t; public Vector3 head, left, right; public float yaw; }
    readonly List<Sample> samples = new();
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    ParkourCounter counter;
    Transform head, leftHand, rightHand;
    StreamWriter rec;
    string recPath;
    float nextSample;
    int written, matchIndex;
    bool recording, finished;
    Transform ghostRoot, gHead, gBody, gLeft, gRight, gLabelT;
    TextMesh gLabel;

    string Dir => Application.persistentDataPath;
    string BestPath => Path.Combine(Dir, "ghost_best_" + (course.Length > 0 ? course : "course") + ".csv");

    public void Init(ParkourCounter parkourCounter, Transform headTransform, Transform left, Transform right)
    {
        counter = parkourCounter;
        head = headTransform;
        leftHand = left;
        rightHand = right;
        LoadBest();
        MakeGhost();
    }

    // The course changed before the run (another routine or round was picked): race the best run of that one.
    public void SetCourse(string name) { course = name; LoadBest(); }

    // Call once per frame.
    public void Tick()
    {
        if (counter == null) return;
        bool running = counter.parkourStart;
        if (running && !recording && !finished) StartRecording();
        if (recording && Time.time >= nextSample)
        {
            WriteSample(counter.timeCounter);
            nextSample = Time.time + sampleInterval;
        }
        bool done = counter.endTextGO != null && counter.endTextGO.activeSelf;
        if (recording && done) FinishRecording(counter.timeCounter);

        bool show = ghostOn && HasGhost && running;
        if (ghostRoot.gameObject.activeSelf != show) ghostRoot.gameObject.SetActive(show);
        Racing = show;
        if (!show) return;
        float t = counter.timeCounter;
        PoseGhostAt(t);
        UpdateGap(t);
        if (gLabelT != null)
        {
            Vector3 look = gLabelT.position - head.position;
            if (look.sqrMagnitude > 1e-4f) gLabelT.rotation = Quaternion.LookRotation(look, Vector3.up);
        }
    }

    // ------------------------------------------------------------------ recording

    void StartRecording()
    {
        try
        {
            recPath = Path.Combine(Dir, "ghost_run_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", Inv) + ".csv");
            rec = new StreamWriter(recPath, false);
            rec.WriteLine("t,hx,hy,hz,yaw,lx,ly,lz,rx,ry,rz");
            recording = true;
            nextSample = 0f;
            Debug.Log("GhostRace: recording to " + recPath);
        }
        catch (Exception e) { Debug.LogWarning("GhostRace: could not record: " + e.Message); finished = true; }
    }

    void WriteSample(float t)
    {
        if (rec == null) return;
        Vector3 h = head.position, l = leftHand.position, r = rightHand.position;
        float yaw = head.eulerAngles.y;
        rec.WriteLine(string.Join(",", F(t), F(h.x), F(h.y), F(h.z), F(yaw), F(l.x), F(l.y), F(l.z), F(r.x), F(r.y), F(r.z)));
        if (++written % 50 == 0) rec.Flush();
    }

    void FinishRecording(float time)
    {
        WriteSample(time);
        RunScore = scoreProvider != null ? scoreProvider() : 0f;
        rec.WriteLine("#finish," + F(time));
        rec.WriteLine("#score," + F(RunScore));
        rec.WriteLine("#scoring," + Scoring);
        rec.WriteLine("#course," + course);
        rec.Dispose();
        rec = null;
        recording = false;
        finished = true;
        RunTime = time;
        if (BestTime <= 0f || RunScore > BestScore)
        {
            try
            {
                File.Copy(recPath, BestPath, true);
                NewBest = true;
                Debug.Log($"GhostRace: new best score {RunScore:0} ({time:0.0} s) on course {course}");
            }
            catch (Exception e) { Debug.LogWarning("GhostRace: could not save the best run: " + e.Message); }
        }
    }

    // The score formula (WorkoutHud.Score). A best run scored with another formula keeps its ghost, but its score
    // counts as 0, so the next finished run replaces it (13 Dec: 1729 on the old points scale vs about 84 of 100).
    const string Scoring = "avg6";

    void LoadBest()
    {
        samples.Clear();
        BestTime = 0f;
        BestScore = 0f;
        if (!File.Exists(BestPath)) { Debug.Log($"GhostRace: no best run yet on course {course}"); return; }
        try
        {
            string scoring = "";
            foreach (string line in File.ReadAllLines(BestPath))
            {
                if (line.StartsWith("t,")) continue;
                string[] p = line.Split(',');
                if (line.StartsWith("#finish")) { if (p.Length > 1) BestTime = P(p[1]); continue; }
                if (line.StartsWith("#scoring")) { if (p.Length > 1) scoring = p[1].Trim(); continue; }
                if (line.StartsWith("#score")) { if (p.Length > 1) BestScore = P(p[1]); continue; }
                if (line.StartsWith("#")) continue;
                if (p.Length < 11) continue;
                samples.Add(new Sample
                {
                    t = P(p[0]),
                    head = new Vector3(P(p[1]), P(p[2]), P(p[3])),
                    yaw = P(p[4]),
                    left = new Vector3(P(p[5]), P(p[6]), P(p[7])),
                    right = new Vector3(P(p[8]), P(p[9]), P(p[10])),
                });
            }
            if (BestTime <= 0f) samples.Clear(); // an unfinished run is no ghost
            if (scoring != Scoring)
            {
                Debug.Log($"GhostRace: the best run was scored with another formula ({(scoring.Length > 0 ? scoring : "points")}); its score counts as 0");
                BestScore = 0f;
            }
            Debug.Log($"GhostRace: best run on course {course}: score {BestScore:0}, {BestTime:0.0} s, {samples.Count} samples");
        }
        catch (Exception e) { Debug.LogWarning("GhostRace: could not load the best run: " + e.Message); samples.Clear(); }
    }

    // ------------------------------------------------------------------ replay

    void PoseGhostAt(float t)
    {
        int i = Index(t);
        Sample a = samples[i], b = samples[Mathf.Min(i + 1, samples.Count - 1)];
        float f = b.t > a.t ? Mathf.Clamp01((t - a.t) / (b.t - a.t)) : 0f;
        Vector3 h = Vector3.Lerp(a.head, b.head, f);
        gHead.position = h;
        gBody.SetPositionAndRotation(h + Vector3.down * 0.75f, Quaternion.Euler(0f, Mathf.LerpAngle(a.yaw, b.yaw, f), 0f));
        gLeft.position = Vector3.Lerp(a.left, b.left, f);
        gRight.position = Vector3.Lerp(a.right, b.right, f);
        gLabelT.position = h + Vector3.up * 0.3f;
        bool ended = t >= samples[samples.Count - 1].t;
        gLabel.text = ended ? $"BEST {BestScore:0}/100\nfinished" : $"BEST {BestScore:0}/100";
    }

    // The last sample at or before time t (binary search; samples are in time order).
    int Index(float t)
    {
        int lo = 0, hi = samples.Count - 1;
        if (t <= samples[0].t) return 0;
        if (t >= samples[hi].t) return hi;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (samples[mid].t <= t) lo = mid; else hi = mid;
        }
        return lo;
    }

    // Where was the ghost when it was where you are now? Search forward along its path from the last match
    // (2 s back to 12 s ahead), so crossings of the path elsewhere can't confuse it.
    void UpdateGap(float t)
    {
        Vector3 me = head.position;
        int from = Mathf.Max(0, matchIndex - 20), to = Mathf.Min(samples.Count - 1, matchIndex + 120);
        int best = matchIndex;
        float bestD = float.MaxValue;
        for (int i = from; i <= to; i++)
        {
            Vector3 d = samples[i].head - me;
            float dist = d.x * d.x + d.z * d.z + 0.3f * d.y * d.y;
            if (dist < bestD) { bestD = dist; best = i; }
        }
        if (bestD > 15f * 15f) return; // off the ghost's route (e.g. a different shortcut): keep the last gap
        matchIndex = best;
        GapSeconds = t - samples[best].t;
    }

    void MakeGhost()
    {
        ghostRoot = new GameObject("Ghost").transform;
        Material mat = new(Shader.Find("Sprites/Default")) { color = new Color(0.55f, 0.85f, 1f, 0.35f) };
        gHead = Part(PrimitiveType.Sphere, Vector3.one * 0.22f, mat);
        gBody = Part(PrimitiveType.Capsule, new Vector3(0.36f, 0.6f, 0.3f), mat);
        gLeft = Part(PrimitiveType.Sphere, Vector3.one * 0.09f, mat);
        gRight = Part(PrimitiveType.Sphere, Vector3.one * 0.09f, mat);
        var trail = gHead.gameObject.AddComponent<TrailRenderer>();
        trail.material = mat;
        trail.time = 0.8f;
        trail.widthMultiplier = 0.15f;
        trail.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
        trail.startColor = new Color(0.55f, 0.85f, 1f, 0.35f);
        trail.endColor = new Color(0.55f, 0.85f, 1f, 0f);

        gLabel = new GameObject("GhostLabel").AddComponent<TextMesh>();
        gLabelT = gLabel.transform;
        gLabelT.SetParent(ghostRoot, false); // not under the small head sphere, so it isn't shrunk
        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        gLabel.font = font;
        gLabel.GetComponent<MeshRenderer>().material = font.material;
        gLabel.fontSize = 64;
        gLabel.characterSize = 0.025f;
        gLabel.anchor = TextAnchor.LowerCenter;
        gLabel.alignment = TextAlignment.Center;
        gLabel.color = new Color(0.55f, 0.85f, 1f);
        ghostRoot.gameObject.SetActive(false);
    }

    Transform Part(PrimitiveType type, Vector3 scale, Material mat)
    {
        var go = GameObject.CreatePrimitive(type);
        Destroy(go.GetComponent<Collider>()); // a ghost: it must never collect coins or block anything
        go.transform.SetParent(ghostRoot, false);
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().material = mat;
        return go.transform;
    }

    static string F(float v) => v.ToString("0.###", Inv);
    static float P(string s) => float.Parse(s, NumberStyles.Float, Inv);

    void OnDestroy()
    {
        if (rec != null) { rec.Dispose(); rec = null; }
    }
}
