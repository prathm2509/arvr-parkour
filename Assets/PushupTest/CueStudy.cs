using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

// Which cue makes a virtual dumbbell feel heavy? (30 Nov 2026)
// Six rounds in random order. In each round you curl two dumbbells one after the other (5 curls each)
// and answer "which felt heavier?" by touching FIRST or SECOND. The two differ in ONE cue only:
//   offset  - sags lower and lags behind the hand (Breaking the Tracking, CHI 2018)
//   rumble  - the controller vibrates while lifting
//   size    - the dumbbell is bigger
//   label   - "2 kg" vs "10 kg", otherwise identical
//   all     - every cue at once (should reproduce the 29 Nov result)
//   none    - identical (catch round: answers should be 50/50)
// Which one comes first is random. No weights or charge are shown.
// Lessons from 30 Nov: the stand is placed relative to the HEAD (a wrong floor height put it on the
// ground), and the test waits until a dumbbell is actually picked up instead of timing out.
public class CueStudy : MonoBehaviour
{
    public Material panelMaterial;

    enum Cue { None, Offset, Rumble, Size, Label, All }
    struct Look { public float head, sag, lag, gap, rumble; public string label; }

    static Look Base() => new() { head = 0.13f, sag = 0.01f, lag = 0.05f, gap = 0.15f, rumble = 0f, label = "" };
    static Look Light(Cue c)
    {
        var l = Base();
        if (c == Cue.Label) l.label = "2 kg";
        if (c == Cue.All) { l.head = 0.09f; l.label = "2 kg"; l.rumble = 0.04f; }
        return l;
    }
    static Look Heavy(Cue c)
    {
        var l = Base();
        if (c == Cue.Offset || c == Cue.All) { l.sag = 0.18f; l.lag = 0.22f; l.gap = 0.40f; }
        if (c == Cue.Rumble || c == Cue.All) l.rumble = 0.45f;
        if (c == Cue.Size || c == Cue.All) l.head = 0.19f;
        if (c == Cue.Label || c == Cue.All) l.label = "10 kg";
        return l;
    }

    enum Kind { Intro, Pick, Curls, Answer, Done }
    struct Step { public Kind kind; public int trial, which; }   // which: 0 = first dumbbell, 1 = second

    class Trial { public Cue cue; public bool heavyFirst; public string answer = ""; public int[] curls = new int[2]; public float[] lowerTime = new float[2]; }

    const int CurlsPerSet = 5;

    OVRCameraRig rig;
    TextMesh label, counters, readout;
    AudioSource audioSource;
    AudioClip beepHigh, beepCount, beepReject;
    StoneCharger stone;
    readonly CurlCounter curls = new();
    OVRInput.Controller ctrl = OVRInput.Controller.None;
    Transform hand;

    readonly List<Trial> trials = new();
    readonly List<Step> steps = new();
    int stepIndex = -1;
    float stepStart, startTime, doneAt = -1f, lastHandY, rumbleUntil, dwell;
    int dwellTarget = -1;

    Transform standRoot, fist, bell, btnFirst, btnSecond;
    TextMesh standLabel;
    Look look;
    bool held;

    StreamWriter frames, answers;
    readonly StringBuilder line = new();
    float lastFlush;

    void Start()
    {
        rig = FindFirstObjectByType<OVRCameraRig>();
        if (rig == null) { enabled = false; return; }
        if (OVRManager.instance != null) OVRManager.instance.trackingOriginType = OVRManager.TrackingOrigin.FloorLevel;

        MakePanel(new Vector3(0f, -0.02f, 0.95f), new Vector2(0.55f, 0.34f));
        label = MakeText(new Vector3(0f, 0.04f, 0.9f), 0.011f, Color.white);
        counters = MakeText(new Vector3(0f, -0.11f, 0.9f), 0.010f, new Color(0.45f, 1f, 0.6f));
        readout = MakeText(new Vector3(0f, -0.16f, 0.9f), 0.006f, new Color(1f, 0.8f, 0.3f));

        audioSource = gameObject.AddComponent<AudioSource>();
        beepHigh = MakeBeep(880f, 0.25f); beepCount = MakeBeep(1320f, 0.08f); beepReject = MakeBeep(220f, 0.15f);
        stone = gameObject.AddComponent<StoneCharger>();
        BuildStand();

        // Six rounds, one per cue, shuffled; heavy-first decided at random per round.
        var rng = new System.Random(System.Environment.TickCount);
        var cues = new List<Cue> { Cue.None, Cue.Offset, Cue.Rumble, Cue.Size, Cue.Label, Cue.All };
        for (int i = cues.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (cues[i], cues[j]) = (cues[j], cues[i]); }
        foreach (var c in cues) trials.Add(new Trial { cue = c, heavyFirst = rng.Next(2) == 0 });

        steps.Add(new Step { kind = Kind.Intro });
        for (int t = 0; t < trials.Count; t++)
        {
            steps.Add(new Step { kind = Kind.Pick, trial = t, which = 0 });
            steps.Add(new Step { kind = Kind.Curls, trial = t, which = 0 });
            steps.Add(new Step { kind = Kind.Pick, trial = t, which = 1 });
            steps.Add(new Step { kind = Kind.Curls, trial = t, which = 1 });
            steps.Add(new Step { kind = Kind.Answer, trial = t });
        }
        steps.Add(new Step { kind = Kind.Done });

        string stamp = System.DateTime.Now.ToString("yyyyMMdd_HHmmss");
        frames = new StreamWriter(Path.Combine(Application.persistentDataPath, $"cue_frames_{stamp}.csv"), false, new UTF8Encoding(false));
        frames.WriteLine("time_s,step,round,cue,which,is_heavy,head_x,head_y,head_z,pitch_deg,yaw_deg,h_x,h_y,h_z,db_x,db_y,db_z,held,curls,frame_dt");
        answers = new StreamWriter(Path.Combine(Application.persistentDataPath, $"cue_answers_{stamp}.csv"), false, new UTF8Encoding(false));
        answers.WriteLine("round,cue,heavy_first,answer,chose_heavy,curls_first,curls_second,lower_s_first,lower_s_second");
        answers.Flush();
        Debug.Log("CueStudy: writing cue_*_" + stamp + ".csv; order " + string.Join(",", cues));

        startTime = Time.time;
        NextStep();
    }

    Look LookFor(int t, int which)
    {
        var tr = trials[t];
        bool heavy = (which == 0) == tr.heavyFirst;
        return heavy ? Heavy(tr.cue) : Light(tr.cue);
    }
    bool IsHeavy(int t, int which) => (which == 0) == trials[t].heavyFirst;

    void Update()
    {
        if (frames == null) return;
        float now = Time.time;
        Step s = steps[stepIndex];

        Transform space = rig.trackingSpace, head = rig.centerEyeAnchor;
        Vector3 headPos = space.InverseTransformPoint(head.position);
        Vector3 fwd = Quaternion.Inverse(space.rotation) * head.forward;
        float pitch = Mathf.Asin(Mathf.Clamp(-fwd.y, -1f, 1f)) * Mathf.Rad2Deg;
        float yaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;

        if (ctrl == OVRInput.Controller.None) StartController();
        Vector3 handPos = hand != null ? space.InverseTransformPoint(hand.position) : Vector3.zero;

        switch (s.kind)
        {
            case Kind.Intro:
                if (ctrl != OVRInput.Controller.None && now - stepStart > 8f) NextStep();
                break;

            case Kind.Pick:
                if (!standRoot.gameObject.activeSelf) ShowStand(headPos, yaw, answer: false);
                readout.text = now - stepStart > 10f ? "reach out and touch the dumbbell, then hold still" : "";
                if (Touching(bell)) { PickUp(); audioSource.PlayOneShot(beepCount); NextStep(); }
                break;

            case Kind.Curls:
            {
                int r = curls.Step(handPos - headPos);
                if (r > 0) { audioSource.PlayOneShot(beepCount); trials[s.trial].curls[s.which] = curls.Count; }
                else if (r < 0) audioSource.PlayOneShot(beepReject);
                counters.text = $"CURLS  {curls.Count} / {CurlsPerSet}" + (curls.LastReason != "" ? $"   ({curls.LastReason})" : "");
                float vy = (handPos.y - lastHandY) / Mathf.Max(Time.deltaTime, 1e-4f);
                if (vy > 0.15f) rumbleUntil = now + 0.1f;
                float amp = now < rumbleUntil ? look.rumble : 0f;
                OVRInput.SetControllerVibration(amp > 0f ? 0.15f : 0f, amp, ctrl);
                if (curls.Count >= CurlsPerSet && doneAt < 0f) doneAt = now;
                if ((doneAt > 0f && now - doneAt > 1.2f) || now - stepStart > 40f)
                {
                    OVRInput.SetControllerVibration(0f, 0f, ctrl);
                    Release();
                    NextStep();
                }
                break;
            }

            case Kind.Answer:
                if (!standRoot.gameObject.activeSelf) ShowStand(headPos, yaw, answer: true);
                readout.text = now - stepStart > 8f ? "reach out and touch the blue FIRST or orange SECOND box" : "";
                if (Touching(btnFirst)) { Answer("first"); }
                else if (Touching(btnSecond)) { Answer("second"); }
                break;
        }
        lastHandY = handPos.y;
        if (held) { bell.position = stone.VisualPosition; bell.rotation = hand.rotation * Quaternion.Euler(40f, 0f, 0f); }

        // Frame log
        Vector3 db = held ? space.InverseTransformPoint(bell.position) : Vector3.zero;
        bool inRound = s.kind == Kind.Pick || s.kind == Kind.Curls || s.kind == Kind.Answer;
        line.Clear();
        line.Append(F(now - startTime)).Append(',').Append(s.kind).Append(',').Append(inRound ? s.trial + 1 : 0).Append(',')
            .Append(inRound ? trials[s.trial].cue.ToString() : "").Append(',').Append(inRound && s.kind != Kind.Answer ? s.which + 1 : 0).Append(',')
            .Append(inRound && s.kind != Kind.Answer && IsHeavy(s.trial, s.which) ? 1 : 0).Append(',')
            .Append(F(headPos.x)).Append(',').Append(F(headPos.y)).Append(',').Append(F(headPos.z)).Append(',')
            .Append(F(pitch)).Append(',').Append(F(yaw)).Append(',')
            .Append(F(handPos.x)).Append(',').Append(F(handPos.y)).Append(',').Append(F(handPos.z)).Append(',')
            .Append(F(db.x)).Append(',').Append(F(db.y)).Append(',').Append(F(db.z)).Append(',')
            .Append(held ? 1 : 0).Append(',').Append(curls.Count).Append(',').Append(F(Time.deltaTime));
        frames.WriteLine(line.ToString());
        if (now - lastFlush > 1f) { frames.Flush(); lastFlush = now; }
    }

    void NextStep()
    {
        stepIndex = Mathf.Min(stepIndex + 1, steps.Count - 1);
        stepStart = Time.time;
        doneAt = -1f; dwell = 0f; dwellTarget = -1;
        Step s = steps[stepIndex];
        counters.text = ""; readout.text = "";
        HideStand();
        string round = s.kind == Kind.Done || s.kind == Kind.Intro ? "" : $"ROUND {s.trial + 1} OF {trials.Count}\n";
        switch (s.kind)
        {
            case Kind.Intro:
                label.text = "WHICH ONE FEELS HEAVIER?\n\nHold the controller like a dumbbell.\nEach round: two dumbbells, 5 curls each,\nthen touch FIRST or SECOND.";
                break;
            case Kind.Pick:
                look = LookFor(s.trial, s.which);
                BuildBell(look);
                label.text = round + (s.which == 0 ? "FIRST DUMBBELL\ntouch it and hold still" : "SECOND DUMBBELL\ntouch it and hold still");
                break;
            case Kind.Curls:
                curls.NewSet(); // each dumbbell starts at 0 (bug on 30 Nov: the second set started at 5/5)
                label.text = round + $"{CurlsPerSet} CURLS\nslow and full";
                counters.text = $"CURLS  0 / {CurlsPerSet}";
                break;
            case Kind.Answer:
                label.text = round + "WHICH FELT HEAVIER?\ntouch FIRST or SECOND";
                break;
            case Kind.Done:
                label.text = "FINISHED\n\nThank you!\nYou can take the headset off.";
                answers.Flush(); frames.Flush();
                break;
        }
        audioSource.PlayOneShot(beepHigh);
    }

    void Answer(string which)
    {
        Step s = steps[stepIndex];
        var tr = trials[s.trial];
        tr.answer = which;
        bool choseHeavy = (which == "first") == tr.heavyFirst;
        answers.WriteLine($"{s.trial + 1},{tr.cue},{(tr.heavyFirst ? 1 : 0)},{which},{(choseHeavy ? 1 : 0)},{tr.curls[0]},{tr.curls[1]},{F(tr.lowerTime[0])},{F(tr.lowerTime[1])}");
        answers.Flush();
        audioSource.PlayOneShot(beepCount);
        if (ctrl != OVRInput.Controller.None) StartCoroutine(Buzz(0.3f, 0.12f));
        NextStep();
    }

    // ------------------------------------------------------------- stand, dumbbell, buttons
    void BuildStand()
    {
        standRoot = new GameObject("CueStand").transform;
        standRoot.SetParent(rig.transform, false);
        Color frame = new(0.18f, 0.19f, 0.21f);
        Part(PrimitiveType.Cube, standRoot, new Vector3(0, 0, 0), new Vector3(0.6f, 0.03f, 0.28f), frame);              // shelf (at the origin of the stand)
        Part(PrimitiveType.Cube, standRoot, new Vector3(0, -0.5f, 0), new Vector3(0.05f, 1f, 0.05f), frame);             // post
        standLabel = new GameObject("Label").AddComponent<TextMesh>();
        standLabel.transform.SetParent(standRoot, false);
        standLabel.transform.localPosition = new Vector3(0, 0.22f, 0);
        SetupText(standLabel, 0.007f, new Color(1f, 0.6f, 0.2f));

        btnFirst = MakeButton("FIRST", new Vector3(-0.2f, 0.12f, 0), new Color(0.2f, 0.45f, 0.85f));
        btnSecond = MakeButton("SECOND", new Vector3(0.2f, 0.12f, 0), new Color(0.85f, 0.45f, 0.15f));

        fist = new GameObject("Fist").transform;
        Color skin = new(0.87f, 0.68f, 0.55f);
        Part(PrimitiveType.Cube, fist, new Vector3(0.02f, 0, 0), new Vector3(0.09f, 0.1f, 0.08f), skin);
        Part(PrimitiveType.Cube, fist, new Vector3(-0.03f, 0.03f, 0.03f), new Vector3(0.03f, 0.06f, 0.03f), skin);
        Part(PrimitiveType.Cube, fist, new Vector3(0.06f, 0, -0.07f), new Vector3(0.06f, 0.08f, 0.14f), skin);
        fist.gameObject.SetActive(false);
        standRoot.gameObject.SetActive(false);
    }

    Transform MakeButton(string text, Vector3 pos, Color c)
    {
        var b = new GameObject("Button" + text).transform;
        b.SetParent(standRoot, false);
        b.localPosition = pos;
        Part(PrimitiveType.Cube, b, Vector3.zero, new Vector3(0.28f, 0.2f, 0.08f), c);
        var tm = new GameObject("Text").AddComponent<TextMesh>();
        tm.transform.SetParent(b, false);
        tm.transform.localPosition = new Vector3(0, 0, -0.045f);
        SetupText(tm, 0.007f, Color.white);
        tm.text = text;
        return b;
    }

    void BuildBell(Look l)
    {
        if (bell != null) { fist.SetParent(null, false); Destroy(bell.gameObject); }
        bell = new GameObject("Dumbbell").transform;
        Color black = new(0.08f, 0.08f, 0.09f), steel = new(0.6f, 0.6f, 0.62f);
        float d = l.head, half = 0.1f + 0.13f * 0.25f; // same handle length for every size
        Part(PrimitiveType.Cylinder, bell, Vector3.zero, new Vector3(0.03f, half + 0.03f, 0.03f), steel);
        Part(PrimitiveType.Cylinder, bell, new Vector3(0, half, 0), new Vector3(d, 0.03f + d * 0.1f, d), black);
        Part(PrimitiveType.Cylinder, bell, new Vector3(0, -half, 0), new Vector3(d, 0.03f + d * 0.1f, d), black);
        held = false;
    }

    // The stand appears 45 cm in front of you, its shelf 70 cm below your eyes, whatever the floor says.
    void ShowStand(Vector3 headPos, float yawDeg, bool answer)
    {
        Quaternion face = Quaternion.Euler(0, yawDeg, 0);
        Vector3 p = headPos + face * Vector3.forward * 0.45f;
        standRoot.localPosition = new Vector3(p.x, headPos.y - 0.70f, p.z);
        standRoot.localRotation = face;
        btnFirst.gameObject.SetActive(answer);
        btnSecond.gameObject.SetActive(answer);
        standLabel.text = answer ? "" : look.label;
        if (!answer && bell != null)
        {
            bell.SetParent(standRoot, false);
            bell.localPosition = new Vector3(0, 0.015f + look.head / 2f, 0);
            bell.localRotation = Quaternion.Euler(0, 0, 90f); // lying on the shelf, handle sideways
            bell.gameObject.SetActive(true);
        }
        standRoot.gameObject.SetActive(true);
    }

    void HideStand() { if (standRoot != null) standRoot.gameObject.SetActive(false); }

    bool Touching(Transform target)
    {
        if (target == null || hand == null || !target.gameObject.activeInHierarchy) return false;
        int id = target.GetInstanceID();
        bool near = Vector3.Distance(hand.position, target.position) < 0.17f;
        if (!near) { if (dwellTarget == id) { dwellTarget = -1; dwell = 0f; } return false; }
        if (dwellTarget != id) { dwellTarget = id; dwell = 0f; }
        dwell += Time.deltaTime;
        bool grip = OVRInput.Get(OVRInput.Axis1D.PrimaryHandTrigger, ctrl) > 0.7f;
        return dwell >= 0.5f || grip;
    }

    void PickUp()
    {
        bell.SetParent(rig.transform, true);
        stone.SetFixedWeight(look.sag, look.lag);
        stone.maxGap = look.gap;
        fist.SetParent(bell, false);
        fist.localPosition = Vector3.zero; fist.localRotation = Quaternion.identity;
        fist.gameObject.SetActive(true);
        held = true;
        StartCoroutine(Buzz(0.3f, 0.15f));
    }

    void Release()
    {
        held = false;
        fist.gameObject.SetActive(false);
        fist.SetParent(null, false);
        if (bell != null) bell.gameObject.SetActive(false);
    }

    void StartController()
    {
        bool right = OVRInput.IsControllerConnected(OVRInput.Controller.RTouch);
        bool left = OVRInput.IsControllerConnected(OVRInput.Controller.LTouch);
        if (!right && !left) return;
        ctrl = right ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch;
        hand = right ? rig.rightHandAnchor : rig.leftHandAnchor;
        stone.Init(rig.transform, hand, rig.centerEyeAnchor, ctrl);
        stone.chargingEnabled = false;
        stone.SetVisible(false);
        Debug.Log("CueStudy: controller " + ctrl);
    }

    System.Collections.IEnumerator Buzz(float amp, float seconds)
    {
        OVRInput.SetControllerVibration(1f, amp, ctrl);
        yield return new WaitForSeconds(seconds);
        OVRInput.SetControllerVibration(0f, 0f, ctrl);
    }

    // ------------------------------------------------------------- helpers
    static string F(float v) => v.ToString("F4", CultureInfo.InvariantCulture);

    static void SetupText(TextMesh tm, float size, Color c)
    {
        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        tm.font = font; tm.GetComponent<MeshRenderer>().material = font.material;
        tm.fontSize = 64; tm.characterSize = size; tm.color = c;
        tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center;
    }

    TextMesh MakeText(Vector3 localPos, float size, Color color)
    {
        var go = new GameObject("Text");
        go.transform.SetParent(rig.centerEyeAnchor, false);
        go.transform.localPosition = localPos;
        var tm = go.AddComponent<TextMesh>();
        SetupText(tm, size, color);
        return tm;
    }

    void MakePanel(Vector3 localPos, Vector2 size)
    {
        if (panelMaterial == null) return;
        var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Destroy(q.GetComponent<Collider>());
        q.transform.SetParent(rig.centerEyeAnchor, false);
        q.transform.localPosition = localPos;
        q.transform.localScale = new Vector3(size.x, size.y, 1f);
        q.GetComponent<Renderer>().sharedMaterial = panelMaterial;
    }

    static void Part(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Color c)
    {
        var go = GameObject.CreatePrimitive(type);
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().material.color = c;
    }

    static AudioClip MakeBeep(float freq, float seconds)
    {
        int rate = 44100, n = Mathf.RoundToInt(rate * seconds);
        var data = new float[n];
        for (int i = 0; i < n; i++)
        {
            float env = Mathf.Min(1f, Mathf.Min(i, n - i) / (0.01f * rate));
            data[i] = 0.4f * env * Mathf.Sin(2f * Mathf.PI * freq * i / rate);
        }
        var clip = AudioClip.Create("beep" + freq, n, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    void OnApplicationPause(bool paused) { if (paused) { frames?.Flush(); answers?.Flush(); } }
    void OnDestroy()
    {
        if (ctrl != OVRInput.Controller.None) OVRInput.SetControllerVibration(0f, 0f, ctrl);
        frames?.Flush(); frames?.Dispose(); frames = null;
        answers?.Flush(); answers?.Dispose(); answers = null;
    }
}
