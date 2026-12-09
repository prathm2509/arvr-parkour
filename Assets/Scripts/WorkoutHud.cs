using System;
using System.Globalization;
using System.IO;
using TMPro;
using UnityEngine;

// The workout side of the run.
// 1. A small label floating above your stone hand: stone charge, rows, curls, metres, % of time moving.
//    For the first seconds it shows the controls instead; at the finish it shows a workout summary.
// 2. A CSV log with one line per event (row stroke, curl, launch, landing, coin, banner, respawn),
//    for the evaluation and the blog. On the headset it is saved in
//    /sdcard/Android/data/com.DefaultCompany.VRParkour/files/  (copy it off with adb pull).
// LocomotionTechnique adds this component automatically.
public class WorkoutHud : MonoBehaviour
{
    public bool showLabel = true;
    public bool writeLog = true;
    [Tooltip("Show the controls for at least this many seconds after the start.")]
    public float hintSeconds = 30f;
    [Tooltip("Label position above the stone hand (m).")]
    public float labelHeight = 0.13f;

    [Header("Debug (read only)")]
    [SerializeField] int coins;
    [SerializeField] int launches;
    [SerializeField] float movingTime;
    [SerializeField] float activeTime;
    [SerializeField] string logPath;

    StoneCharger stone;
    StoneRow row;
    ParkourCounter counter;
    Transform head, labelRoot;
    TextMeshPro label;
    StreamWriter log;
    float startTime;
    bool finished;
    string mode = "";

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture; // dots as decimal points on any phone locale

    public void Init(StoneCharger stoneCharger, StoneRow stoneRow, ParkourCounter parkourCounter, Transform headTransform)
    {
        stone = stoneCharger;
        row = stoneRow;
        counter = parkourCounter;
        head = headTransform;
        startTime = Time.time;

        stone.CurlCounted += () => Log("curl", stone.CurlsCounted);
        row.StrokeFinished += metres => Log("row", metres);

        if (showLabel) MakeLabel();
        if (writeLog) OpenLog();
    }

    // Called by LocomotionTechnique once per frame.
    public void Tick(float dt, string currentMode, bool moving, Transform stoneHand)
    {
        mode = currentMode;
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
        }

        if (label == null || stoneHand == null) return;
        labelRoot.position = stoneHand.position + Vector3.up * labelHeight;
        Vector3 look = labelRoot.position - head.position;
        if (look.sqrMagnitude > 1e-4f) labelRoot.rotation = Quaternion.LookRotation(look, Vector3.up);
        label.text = finished ? SummaryText() : LiveText();
    }

    string LiveText()
    {
        bool showHint = Time.time - startTime < hintSeconds || row.Strokes == 0;
        if (showHint)
            return "<color=#FFB347>GRIP</color> + pull to chest: row\n" +
                   "<color=#FFB347>CURL</color> (no buttons): charge stone\n" +
                   "<color=#FFB347>TRIGGER</color>, pull back, let go: sling";

        int filled = Mathf.RoundToInt(stone.Fill * 12f);
        string bar = new string('|', filled) + new string('.', 12 - filled);
        string line1 = mode == "station"
            ? "<color=#8FD3FF>station: rowing paused</color>"
            : $"stone <color=#FF8C1A>{bar}</color> {stone.Charge.ToString("0.0", Inv)}";
        return line1 + "\n" +
               $"rows {row.Strokes}   curls {stone.CurlsCounted}\n" +
               $"{row.MetresRowed:0} m   moving {MovingPercent():0}%";
    }

    string SummaryText()
    {
        return "<color=#FFB347>WORKOUT</color>\n" +
               $"{row.Strokes} rows, {stone.CurlsCounted} curls, {launches} launches\n" +
               $"{row.MetresRowed:0} m rowed, moving {MovingPercent():0}% of the time";
    }

    float MovingPercent() => activeTime > 0.5f ? 100f * movingTime / activeTime : 0f;

    public void OnLaunch(float reach, float chargeSpent) { launches++; Log("launch", reach, chargeSpent); }
    public void OnLand() => Log("land", 0f);
    public void OnRespawn() => Log("respawn", 0f);
    public void OnCoin() { coins++; Log("coin", coins); }
    public void OnBanner(string bannerName) => Log("banner:" + bannerName, 0f);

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
        label.rectTransform.sizeDelta = new Vector2(0.3f, 0.12f);

        // A dark card behind the text so it stays readable against the bright sky.
        Transform card = GameObject.CreatePrimitive(PrimitiveType.Quad).transform;
        Destroy(card.GetComponent<Collider>());
        card.name = "Card";
        card.SetParent(labelRoot, false);
        card.localPosition = new Vector3(0f, 0f, 0.003f);
        card.localScale = new Vector3(0.3f, 0.11f, 1f);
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
            log.WriteLine("time_s,run_time_s,event,value,value2,charge,rows,curls,metres,x,y,z,mode");
            Debug.Log("WorkoutHud: logging to " + logPath);
        }
        catch (Exception e)
        {
            Debug.LogWarning("WorkoutHud: could not open the log: " + e.Message);
            log = null;
        }
    }

    void Log(string evt, float value, float value2 = 0f)
    {
        if (log == null) return;
        Vector3 p = head != null ? head.position : transform.position;
        float run = counter != null ? counter.timeCounter : 0f;
        log.WriteLine(string.Join(",",
            F(Time.time - startTime), F(run), evt, F(value), F(value2), F(stone.Charge),
            row.Strokes.ToString(Inv), stone.CurlsCounted.ToString(Inv), F(row.MetresRowed),
            F(p.x), F(p.y), F(p.z), mode));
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
