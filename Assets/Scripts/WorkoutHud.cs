using System;
using System.Globalization;
using System.IO;
using TMPro;
using UnityEngine;

// The workout side of the run.
// 1. A small label floating above your dumbbell hand: power bar, speed, stroke rate, beat, slope and pace gap.
//    Before you pick a dumbbell it says how to; then it shows the controls; at the finish a workout summary.
// 2. A CSV log with one line per event (dumbbell picked, row stroke, curl, launch, landing, coin, banner,
//    pace result at each station, respawn), for the evaluation and the blog. On the headset it is saved in
//    /sdcard/Android/data/com.DefaultCompany.VRParkour/files/  (copy it off with adb pull).
// LocomotionTechnique adds this component automatically.
public class WorkoutHud : MonoBehaviour
{
    public bool showLabel = true;
    public bool writeLog = true;
    [Tooltip("Show the controls for at least this many seconds after picking a dumbbell.")]
    public float hintSeconds = 20f;
    [Tooltip("Label position above the dumbbell hand (m).")]
    public float labelHeight = 0.14f;

    [Header("Debug (read only)")]
    [SerializeField] int coins;
    [SerializeField] int launches;
    [SerializeField] float movingTime;
    [SerializeField] float activeTime;
    [SerializeField] string logPath;

    StoneCharger stone;
    StoneRow row;
    StrokeBeat beat;
    PaceBoat pace;
    ParkourCounter counter;
    Transform head, labelRoot, cardT;
    TextMeshPro label;
    StreamWriter log;
    float startTime, pickTime = -1f, heaviness = 1f;
    bool finished, picked;
    string mode = "";
    string paceResults = "";
    string flashText = "";
    float flashUntil = -1f;
    public string StationText = "";   // set by LocomotionTechnique while a station task runs
    public string ObstacleText = "";  // the ice obstacles' streak (set by LocomotionTechnique)
    public string ModeText = "";      // shown while you pick a stone
    public bool Quiet;                // the workout menu is open: hide the label
    public Func<(int cleared, int total)> ObstacleScore; // ice obstacles cleared so far (set by LocomotionTechnique; null = none)
    public RowingMonitor monitor;     // set by LocomotionTechnique (for the summary)
    public GhostRace ghost;
    public float FinalScore { get; private set; }
    public string StationTitle = "LOCK AND KEY";   // set by LocomotionTechnique
    public int stationTrialsExpected = 9;          // set by LocomotionTechnique: 3 stations x trials (0 = no station part)
    float stationPoints;                           // 0-1 per trial: a lock 0.5 + up to 0.5 for accuracy; a basket 1
    int coinsOnCourse = 69;                        // counted from the course at the start
    string scoreBreakdown = "";

    [Header("Score: each part is a % of its target (capped), the score is their average")]
    [Tooltip("Target course time (s): the time part is 100 x target / your time. Chosen by the developer, 13 Dec.")]
    public float targetSeconds = 240f;
    [Tooltip("Good curls with a 10 kg dumbbell for 100% (5 kg needs twice as many, 2 kg five times).")]
    public float targetCurls10kg = 30f;
    [Tooltip("Rowing strokes for 100%.")]
    public float targetStrokes = 120f;
    [Tooltip("Calories per minute for 100%: rowing the whole run (MET 4.8 x 3.5 x 70 kg / 200).")]
    public float targetKcalPerMinute = 5.9f;
    [Tooltip("No part counts for more than this: beating a target helps, but can't dominate the score.")]
    public float partCap = 110f;

    // 29 Dec: coins no longer count (the developer: collecting them is a chore). They are still counted and shown, because the
    // course asks for coins per part. In their place comes the share of ice obstacles cleared, when those are on.
    // The run's score (version 18, 13 Dec). Until then it was a sum of points (coins x 10, baskets x 25, curls,
    // strokes, 40 x kcal/min, 600 - seconds), in which coins made up a third and rowing, the main exercise, a twentieth.
    // The developer: "taking every aspect into average", and the time measured against a fixed target, not the best
    // run (a moving best would change old scores and leave a first run nothing to compare with). Now:
    //   obstacles % of the ice obstacles cleared (only when they are on; until 29 Dec: % of the coins)
    //   station   % of the expected trials: a lock = 50% + up to 50% for accuracy (0 at the 6 cm threshold);
    //             a basket = 100%; skipped trials = 0
    //   curls     % of 30 good curls at 10 kg (curls x kg / 10); a too-fast curl takes off a third of a good one
    //   rowing    % of 120 strokes
    //   intensity % of 5.9 kcal per minute (rowing the whole run)
    //   time      100 x 240 s / your time (at the finish; 0 before)
    // Each part is capped at 110, and the score is their average: 100 = every target met.
    // Tools/dashboard.py computes the same from the log.
    public (float total, float obstacles, float station, float curls, float strokes, float intensity, float time) Score(bool final, float seconds)
    {
        (int cleared, int total) ice = ObstacleScore != null ? ObstacleScore() : (0, 0);
        float c = Pct(ice.cleared, ice.total);
        float st = Pct(stationPoints, stationTrialsExpected);
        float cu = Pct(stone.CurlsCounted * stone.mass / 10f - stone.TooFastCount / 3f, targetCurls10kg);
        float s = Pct(row.Strokes, targetStrokes);
        float minutes = Mathf.Max(0.5f, (counter != null && counter.timeCounter > 0f ? counter.timeCounter : activeTime) / 60f);
        float i = monitor != null ? Pct(monitor.Kcal / minutes, targetKcalPerMinute) : 0f;
        float t = final && seconds > 1f ? Pct(targetSeconds, seconds) : 0f;
        int parts = 4 + (stationTrialsExpected > 0 ? 1 : 0) + (ice.total > 0 ? 1 : 0);
        return ((c + st + cu + s + i + t) / parts, c, st, cu, s, i, t);
    }

    float Pct(float value, float target) => target > 0f ? Mathf.Clamp(100f * value / target, 0f, partCap) : 0f;

    public float ScoreSoFar => Score(false, 0f).total;
    int shotsMade, shotsTaken;

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture; // dots as decimal points on any phone locale

    public void Init(StoneCharger stoneCharger, StoneRow stoneRow, StrokeBeat strokeBeat, PaceBoat paceBoat,
                     ParkourCounter parkourCounter, Transform headTransform)
    {
        stone = stoneCharger;
        row = stoneRow;
        beat = strokeBeat;
        pace = paceBoat;
        counter = parkourCounter;
        head = headTransform;
        startTime = Time.time;

        stone.CurlCounted += joules => Log("curl", joules);
        stone.RepMeasured += (speed, loss, felt) => Log("rep", speed, loss); // lifting speed (m/s), velocity loss
        row.StrokeFinished += (travel, onBeat) => Log("row", travel, onBeat ? 1f : 0f);

        if (showLabel) MakeLabel();
        if (writeLog) OpenLog();

        // The coins on the course, for the coin part of the score (69 in the course as shipped).
        int n = 0;
        if (counter != null)
            foreach (GameObject set in new[] { counter.firstCoins, counter.secondCoins, counter.finalCoins })
                if (set != null)
                    foreach (Transform t in set.GetComponentsInChildren<Transform>(true))
                        if (t.CompareTag("coin")) n++;
        if (n > 0) coinsOnCourse = n;
        Log("scoring:obstacles", targetSeconds, coinsOnCourse); // which score formula this run uses (the dashboard reads it)
    }

    // Called by LocomotionTechnique once per frame.
    public void Tick(float dt, string currentMode, bool moving, Transform stoneHand, float currentHeaviness, bool hasDumbbell)
    {
        mode = currentMode;
        heaviness = currentHeaviness;
        if (hasDumbbell && !picked) { picked = true; pickTime = Time.time; }

        bool running = counter == null || counter.parkourStart;
        if (running && mode != "station")
        {
            activeTime += dt;
            if (moving) movingTime += dt;
        }

        if (!finished && counter != null && counter.endTextGO != null && counter.endTextGO.activeSelf)
        {
            finished = true;
            Log("finish", counter.timeCounter);
            var sc = Score(true, counter.timeCounter);
            FinalScore = sc.total;
            scoreBreakdown = $"average of: {(ObstacleScore != null ? $"obstacles {sc.obstacles:0}, " : "")}station {sc.station:0}, curls {sc.curls:0},\n" +
                             $"rowing {sc.strokes:0}, intensity {sc.intensity:0}, time {sc.time:0} (all out of 100)";
            Log("score", sc.total, sc.time);
            Log("score_parts", sc.obstacles, sc.station);
            Log("score_parts2", sc.curls, sc.strokes);
            Log("score_parts3", sc.intensity, sc.time);
        }

        if (label == null || stoneHand == null) return;
        if (labelRoot.gameObject.activeSelf == Quiet) labelRoot.gameObject.SetActive(!Quiet);
        if (Quiet) return;
        labelRoot.position = stoneHand.position + Vector3.up * labelHeight;
        Vector3 look = labelRoot.position - head.position;
        if (look.sqrMagnitude > 1e-4f) labelRoot.rotation = Quaternion.LookRotation(look, Vector3.up);
        label.text = finished ? SummaryText() : LiveText();
        if (finished && cardT != null) cardT.localScale = new Vector3(0.46f, 0.26f, 1f); // the summary is taller
        if (finished) label.rectTransform.sizeDelta = new Vector2(0.44f, 0.25f);
    }

    const string Key = "<color=#FFB347>";

    string LiveText()
    {
        if (!picked)
            return $"{Key}PICK A STONE</color>\ntouch one with your controller\n(2, 5 or 10 kg)" + (ModeText.Length > 0 ? $"\n<size=80%>{ModeText}</size>" : "");

        if (mode == "station")
            return $"{Key}{StationTitle}</color>  (each {(StationTitle == "BASKETBALL" ? "basket" : "lock")}: +25% power)\n" +
                   $"<color=#8FD3FF>{StationText}</color>" +
                   (Time.time < flashUntil ? $"\n<color=#FFD54A>{flashText}</color>" : "") +
                   $"\nPOWER <color=#FF8C1A>{new string('|', Mathf.RoundToInt(Mathf.Clamp01(stone.Fill) * 12f))}</color>";

        bool showHint = Time.time - pickTime < hintSeconds || row.Strokes < 3;
        if (showHint)
            return $"{Key}GRIP</color> + pull to chest: row\n" +
                   $"hold a {Key}TRIGGER</color> (or A/X): brake\n" +
                   $"{Key}CURL</color> (no buttons): power\n" +
                   $"stone hand {Key}TRIGGER</color>: a slingshot appears, pull back, let go (needs power)";

        int filled = Mathf.RoundToInt(Mathf.Clamp01(stone.Fill) * 12f);
        string bar = new string('|', filled) + new string('.', 12 - filled);
        string line1 = $"{stone.mass:0} kg  POWER <color=#FF8C1A>{bar}</color> {stone.Curls}/{stone.repsPerSet}";

        // Speed and stroke rate are on the rowing monitor now; the hand label keeps the dumbbell's story.
        string hill = heaviness > 1.2f ? "   <color=#FF6B6B>UPHILL: heavy</color>"
                    : heaviness < 0.85f ? "   <color=#7CFC9A>downhill: light</color>" : "";
        string line2 = (beat != null && beat.Running ? $"on beat {row.OnBeatStrokes} of {row.Strokes}"
                                                     : $"rows {row.Strokes}   curls {stone.CurlsCounted}") + hill;
        // While you curl: the set, the rep, how much you've slowed (fatigue) and the felt weight it gives.
        string line3 = stone.CurlingRecently && stone.SetReps > 0
            ? $"set {stone.SetNumber}  rep {stone.SetReps}  slowed {stone.VelocityLoss * 100f:0}%  " +
              $"<color=#FFB347>weight {stone.FeltWeight * 100f:0}%</color>"
            : "";

        string line4 = "";
        if (pace != null && (pace.Running || pace.AtStation))
        {
            float gap = pace.GapSeconds;
            string g = gap > 0f ? $"<color=#FF6B6B>{gap.ToString("0.0", Inv)} s behind</color>"
                                : $"<color=#7CFC9A>{(-gap).ToString("0.0", Inv)} s ahead</color>";
            line4 = (pace.AtStation ? "pace result: " : "pace: ") + g;
        }
        // One extra line for a moment: a message, or how the last stroke landed on the beat.
        string line5 = "";
        if (Time.time < flashUntil) line5 = $"<color=#FFD54A>{flashText}</color>";
        else if (row.LastStrokeFeedback.Length > 0 && Time.time - row.LastStrokeTime < 1.2f)
            line5 = row.LastStrokeFeedback.StartsWith("on") ? $"<color=#7CFC9A>{row.LastStrokeFeedback}</color>"
                                                              : $"<color=#FF6B6B>{row.LastStrokeFeedback}</color>";
        return line1 + "\n" + line2 + (ObstacleText.Length > 0 ? "\n" + ObstacleText : "") + (line3.Length > 0 ? "\n" + line3 : "") + (line4.Length > 0 ? "\n" + line4 : "") + (line5.Length > 0 ? "\n" + line5 : "");
    }

    string SummaryText()
    {
        float minutes = Mathf.Max(0.1f, activeTime / 60f);
        int onBeatPct = row.Strokes > 0 ? Mathf.RoundToInt(100f * row.OnBeatStrokes / row.Strokes) : 0;
        string ghostLine = ghost == null ? ""
            : ghost.NewBest ? "\n<color=#7CFC9A>NEW BEST SCORE: you're the ghost now!</color>"
            : ghost.HasGhost ? $"\nbest score on this course: {ghost.BestScore:0}" : "";
        return $"{Key}SCORE {FinalScore:0}</color> <size=70%>of 100</size>\n<size=60%>{scoreBreakdown}</size>\n" +
               $"{Key}WORKOUT</color> ({stone.mass:0} kg)\n" +
               $"{row.Strokes} rows, {stone.CurlsCounted} curls" +
               (monitor != null ? $", about {monitor.Kcal:0} kcal, {monitor.AverageWatts:0} W rowing" : "") + "\n" +
               $"{row.Strokes / minutes:0} strokes/min, {row.MetresRowed:0} m, moving {MovingPercent():0}%" +
               (shotsTaken > 0 ? $"\n{(StationTitle == "BASKETBALL" ? "baskets" : "locks")}: {shotsMade} of {shotsTaken}" : "") +
               (paceResults.Length > 0 ? "\npace: " + paceResults : "") +
               ghostLine;
    }

    // A lock-and-key trial: half a trial's credit for the lock, plus up to half for accuracy (0 at the threshold).
    public void OnLockTrial(int trial, float errorMetres, float seconds, float threshold)
    {
        shotsTaken++;
        shotsMade++;
        stationPoints += 0.5f + 0.5f * Mathf.Clamp01(1f - errorMetres / Mathf.Max(0.001f, threshold));
        Log("lock", errorMetres, seconds);
    }

    public void OnShot(int shot, bool made, float errorMetres, float seconds)
    {
        shotsTaken++;
        if (made) { shotsMade++; stationPoints += 1f; }
        Log(made ? "shot_made" : "shot_missed", errorMetres, seconds);
    }

    float MovingPercent() => activeTime > 0.5f ? 100f * movingTime / activeTime : 0f;

    public void OnPick(float mass) => Log("pick", mass);
    public void Flash(string text, float seconds = 1.5f) { flashText = text; flashUntil = Time.time + seconds; }
    public void OnLaunch(float reach, float joulesSpent) { launches++; Log("launch", reach, joulesSpent); }
    public void OnLand() => Log("land", 0f);
    public void OnRespawn() => Log("respawn", 0f);
    public void OnCoin() { coins++; Log("coin", coins); }
    public void OnBanner(string bannerName) => Log("banner:" + bannerName, 0f);
    public void OnSection(int section) => Log("section", section);

    public void OnStation(int section, float gapSeconds)
    {
        Log("pace_at_station", section, gapSeconds);
        string g = gapSeconds > 0f ? $"-{gapSeconds.ToString("0.0", Inv)}" : $"+{(-gapSeconds).ToString("0.0", Inv)}";
        paceResults += (paceResults.Length > 0 ? ", " : "") + $"part {section} {g} s";
    }

    // ------------------------------------------------------------------ label

    void MakeLabel()
    {
        labelRoot = new GameObject("WorkoutLabel").transform;

        GameObject textGo = new("Text");
        textGo.transform.SetParent(labelRoot, false);
        label = textGo.AddComponent<TextMeshPro>();
        label.fontSize = 0.16f;                 // 3D text: font size 1 is about 0.1 m tall
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.color = Color.white;
        label.rectTransform.sizeDelta = new Vector2(0.34f, 0.14f);

        // A dark card behind the text so it stays readable against the bright sky.
        Transform card = cardT = GameObject.CreatePrimitive(PrimitiveType.Quad).transform;
        Destroy(card.GetComponent<Collider>());
        card.name = "Card";
        card.SetParent(labelRoot, false);
        card.localPosition = new Vector3(0f, 0f, 0.003f);
        card.localScale = new Vector3(0.36f, 0.13f, 1f);
        Material m = new(Shader.Find("Sprites/Default")) { color = new Color(0.05f, 0.06f, 0.08f, 0.7f) };
        card.GetComponent<Renderer>().material = m;
    }

    // ------------------------------------------------------------------ log

    void OpenLog()
    {
        try
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", Inv);
            logPath = Path.Combine(Application.persistentDataPath, $"workout_{stamp}.csv");
            log = new StreamWriter(logPath, false) { AutoFlush = true };
            log.WriteLine("time_s,run_time_s,event,value,value2,mass_kg,energy_j,power,rows,on_beat,curls,metres,speed,heaviness,x,y,z,mode,felt_weight");
            Debug.Log("WorkoutHud: logging to " + logPath);
        }
        catch (Exception e)
        {
            Debug.LogWarning("WorkoutHud: could not open the log: " + e.Message);
            log = null;
        }
    }

    public void Log(string evt, float value, float value2 = 0f)
    {
        if (log == null) return;
        Vector3 p = head != null ? head.position : transform.position;
        float run = counter != null ? counter.timeCounter : 0f;
        log.WriteLine(string.Join(",",
            F(Time.time - startTime), F(run), evt, F(value), F(value2), F(stone.mass), F(stone.Energy), F(stone.Power),
            row.Strokes.ToString(Inv), row.OnBeatStrokes.ToString(Inv), stone.CurlsCounted.ToString(Inv),
            F(row.MetresRowed), F(row.Speed), F(heaviness), F(p.x), F(p.y), F(p.z), mode, F(stone.FeltWeight)));
    }

    static string F(float v) => v.ToString("0.###", Inv);

    void OnDestroy() => CloseLog();
    void OnApplicationQuit() => CloseLog();

    void CloseLog()
    {
        if (log == null) return;
        log.Dispose();
        log = null;
    }
}
