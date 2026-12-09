using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

// Hands-free gym test, third version (29 Nov 2026): CURLS ONLY.
// Fixed timeline of instructions (text in front of your eyes + beeps). You pick virtual dumbbells
// (2, 5, 10 kg) from a stand by touching them; curls are counted live with a strict curl rule
// (side raises, front raises and presses should NOT count); charge = mass x 9.81 x lift height.
// Heavier dumbbells sag and lag more, a hand grips them, and the controller rumbles while lifting.
// Logs head and hand poses in the REAL ROOM to a CSV file.
//
// File on the headset: /sdcard/Android/data/<app id>/files/curl_test_<date>.csv
public class PushupRecorder : MonoBehaviour
{
    struct Phase
    {
        public string name, text;
        public float seconds;
        public bool curls, choose;
        public Phase(string name, float seconds, string text, bool curls = false, bool choose = false)
        { this.name = name; this.seconds = seconds; this.text = text; this.curls = curls; this.choose = choose; }
    }

    static readonly Phase[] Timeline =
    {
        new("get_ready",   15f, "CURL TEST\n\nHold the working controller\nlike a dumbbell.\n\nStarting soon..."),
        new("choose_1",    15f, "CHOOSE A DUMBBELL\ntouch one and hold still", choose: true),
        new("curls_1",     40f, "10 CURLS\nslow and full", curls: true),
        new("rest_1",      10f, "REST\narm down"),
        new("choose_2",    15f, "SWAP\nchoose a DIFFERENT dumbbell", choose: true),
        new("curls_2",     40f, "10 CURLS\nslow and full\nnotice the weight", curls: true),
        new("rest_2",      10f, "REST\narm down"),
        new("choose_3",    15f, "SWAP AGAIN\nchoose the THIRD dumbbell", choose: true),
        new("curls_3",     40f, "10 CURLS\nslow and full\nnotice the weight", curls: true),
        new("done",         0f, "FINISHED\n\nWhich dumbbell felt heaviest?\nYou can take the headset off."),
    };

    [Tooltip("Dark material for the panel behind the text (set by the scene builder, so its shader is in the build).")]
    public Material panelMaterial;

    OVRCameraRig rig;
    TextMesh label, readout, counters;
    AudioSource audioSource;
    AudioClip beepHigh, beepLow, beepCount, beepReject;

    StoneCharger stone;            // used only for the sagging, lagging position of the held dumbbell
    DumbbellStand stand;
    readonly CurlCounter curls = new();
    OVRInput.Controller curlCtrl = OVRInput.Controller.None;
    Transform curlHand;
    float energy, lastCurlEnergy, lastHandY, rumbleUntil;

    int phaseIndex = -1;
    float phaseStart, startTime;
    StreamWriter writer;
    readonly StringBuilder line = new();
    float lastFlush;
    int lastCountdownSecond = -1;

    void Start()
    {
        rig = FindFirstObjectByType<OVRCameraRig>();
        if (rig == null) { Debug.LogError("PushupRecorder: no OVRCameraRig in the scene."); enabled = false; return; }
        if (OVRManager.instance != null) OVRManager.instance.trackingOriginType = OVRManager.TrackingOrigin.FloorLevel;

        MakePanel(new Vector3(0f, -0.02f, 0.95f), new Vector2(0.55f, 0.36f));
        label = MakeText("Instructions", new Vector3(0f, 0.04f, 0.9f), 0.011f, Color.white);
        counters = MakeText("Counters", new Vector3(0f, -0.11f, 0.9f), 0.010f, new Color(0.45f, 1f, 0.6f));
        readout = MakeText("Readout", new Vector3(0f, -0.17f, 0.9f), 0.006f, new Color(1f, 0.8f, 0.3f));

        audioSource = gameObject.AddComponent<AudioSource>();
        beepHigh = MakeBeep(880f, 0.25f);
        beepLow = MakeBeep(440f, 0.12f);
        beepCount = MakeBeep(1320f, 0.08f);
        beepReject = MakeBeep(220f, 0.15f);

        stone = gameObject.AddComponent<StoneCharger>();
        stand = gameObject.AddComponent<DumbbellStand>();
        stand.Build(rig.transform);

        string path = Path.Combine(Application.persistentDataPath, "curl_test_" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv");
        writer = new StreamWriter(path, false, new UTF8Encoding(false));
        writer.WriteLine("time_s,phase,head_x,head_y,head_z,pitch_deg,yaw_deg,roll_deg,pos_tracked," +
                         "hand,h_x,h_y,h_z,h_qx,h_qy,h_qz,h_qw,db_x,db_y,db_z,held_kg,curl_count,rejected,energy_j,frame_dt");
        writer.Flush();
        Debug.Log("PushupRecorder: writing " + path);

        startTime = Time.time;
        NextPhase();
    }

    void Update()
    {
        if (writer == null) return;
        float now = Time.time;
        Phase p = Timeline[phaseIndex];

        if (p.seconds > 0f)
        {
            float left = p.seconds - (now - phaseStart);
            int sec = Mathf.CeilToInt(left);
            if (sec <= 3 && sec >= 1 && sec != lastCountdownSecond) { audioSource.PlayOneShot(beepLow); lastCountdownSecond = sec; }
            if (left <= 0f) { NextPhase(); p = Timeline[phaseIndex]; }
        }

        Transform space = rig.trackingSpace, head = rig.centerEyeAnchor;
        Vector3 pos = space.InverseTransformPoint(head.position);
        Quaternion rot = Quaternion.Inverse(space.rotation) * head.rotation;
        Vector3 fwd = rot * Vector3.forward;
        float pitch = Mathf.Asin(Mathf.Clamp(-fwd.y, -1f, 1f)) * Mathf.Rad2Deg;
        float yaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
        Vector3 up = rot * Vector3.up, right = rot * Vector3.right;
        float roll = Mathf.Atan2(-right.y, up.y) * Mathf.Rad2Deg;

        if (curlCtrl == OVRInput.Controller.None) StartStone(); // whichever controller is switched on

        Vector3 hand = Vector3.zero, dbPos = Vector3.zero;
        Quaternion handRot = Quaternion.identity;
        if (curlCtrl != OVRInput.Controller.None)
        {
            stone.chargingEnabled = false; // the strict CurlCounter below does the counting
            hand = space.InverseTransformPoint(curlHand.position);
            handRot = Quaternion.Inverse(space.rotation) * curlHand.rotation;

            if (p.choose && !stand.Shown) stand.Show(pos, yaw);
            if (!p.choose && stand.Shown) stand.Hide();
            if (p.choose && stand.UpdateChoosing(curlHand, curlCtrl, stone)) audioSource.PlayOneShot(beepCount);
            if (p.curls && stand.HeldIndex < 0) stand.Pick(0, stone); // nothing chosen in time: take the lightest
            stand.UpdateHeld(curlHand, stone);
            dbPos = space.InverseTransformPoint(stone.VisualPosition);

            if (p.curls)
            {
                int result = curls.Step(hand - pos);
                if (result > 0)
                {
                    lastCurlEnergy = stand.HeldMass * 9.81f * curls.LastRise;
                    energy += lastCurlEnergy;
                    audioSource.PlayOneShot(beepCount);
                }
                else if (result < 0) audioSource.PlayOneShot(beepReject);

                // Rumble while lifting, stronger for heavier dumbbells (none while lowering or resting).
                float vy = (hand.y - lastHandY) / Mathf.Max(Time.deltaTime, 1e-4f);
                if (vy > 0.15f && stand.HeldIndex >= 0) rumbleUntil = now + 0.1f;
                float amp = now < rumbleUntil ? stand.RumbleAmplitude : 0f;
                OVRInput.SetControllerVibration(amp > 0f ? 0.15f : 0f, amp, curlCtrl);
            }
            else
            {
                curls.Reset();
                if (!p.choose) OVRInput.SetControllerVibration(0f, 0f, curlCtrl);
            }
            lastHandY = hand.y;
        }

        line.Clear();
        line.Append((now - startTime).ToString("F4", CultureInfo.InvariantCulture)).Append(',').Append(p.name).Append(',')
            .Append(F(pos.x)).Append(',').Append(F(pos.y)).Append(',').Append(F(pos.z)).Append(',')
            .Append(F(pitch)).Append(',').Append(F(yaw)).Append(',').Append(F(roll)).Append(',')
            .Append(OVRPlugin.GetNodePositionTracked(OVRPlugin.Node.EyeCenter) ? 1 : 0).Append(',')
            .Append(curlCtrl == OVRInput.Controller.RTouch ? "R" : curlCtrl == OVRInput.Controller.LTouch ? "L" : "-").Append(',')
            .Append(F(hand.x)).Append(',').Append(F(hand.y)).Append(',').Append(F(hand.z)).Append(',')
            .Append(F(handRot.x)).Append(',').Append(F(handRot.y)).Append(',').Append(F(handRot.z)).Append(',').Append(F(handRot.w)).Append(',')
            .Append(F(dbPos.x)).Append(',').Append(F(dbPos.y)).Append(',').Append(F(dbPos.z)).Append(',')
            .Append(F(stand.HeldMass)).Append(',').Append(curls.Count).Append(',').Append(curls.Rejected).Append(',')
            .Append(F(energy)).Append(',').Append(F(Time.deltaTime));
        writer.WriteLine(line.ToString());
        if (now - lastFlush > 1f) { writer.Flush(); lastFlush = now; }

        counters.text = $"CURLS  {curls.Count}     NOT COUNTED  {curls.Rejected}" +
            (curls.LastReason != "" ? $"  ({curls.LastReason})" : "") +
            (stand.HeldIndex >= 0 ? $"\nHOLDING {stand.HeldMass:0} kg     CHARGE {energy:0} J  (+{lastCurlEnergy:0})" : "");
        float remaining = p.seconds > 0f ? Mathf.Max(0f, p.seconds - (now - phaseStart)) : 0f;
        readout.text = p.seconds > 0f ? Mathf.CeilToInt(remaining) + " s left" : "";
    }

    void StartStone()
    {
        bool right = OVRInput.IsControllerConnected(OVRInput.Controller.RTouch);
        bool left = OVRInput.IsControllerConnected(OVRInput.Controller.LTouch);
        if (!right && !left) return; // try again next frame
        curlCtrl = right ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch;
        curlHand = right ? rig.rightHandAnchor : rig.leftHandAnchor;
        stone.Init(rig.transform, curlHand, rig.centerEyeAnchor, curlCtrl);
        stone.SetVisible(false);
        Debug.Log("PushupRecorder: curls on " + curlCtrl);
    }

    void NextPhase()
    {
        phaseIndex = Mathf.Min(phaseIndex + 1, Timeline.Length - 1);
        phaseStart = Time.time;
        lastCountdownSecond = -1;
        label.text = Timeline[phaseIndex].text;
        audioSource.PlayOneShot(beepHigh);
        if (Timeline[phaseIndex].name == "done")
        {
            writer?.Flush();
            if (curlCtrl != OVRInput.Controller.None) OVRInput.SetControllerVibration(0f, 0f, curlCtrl);
        }
    }

    static string F(float v) => v.ToString("F4", CultureInfo.InvariantCulture);

    // Everything below is fixed in front of the eyes.
    TextMesh MakeText(string name, Vector3 localPos, float size, Color color)
    {
        var go = new GameObject(name);
        go.transform.SetParent(rig.centerEyeAnchor, false);
        go.transform.localPosition = localPos;
        var tm = go.AddComponent<TextMesh>();
        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        tm.font = font;
        go.GetComponent<MeshRenderer>().material = font.material;
        tm.fontSize = 64;
        tm.characterSize = size;
        tm.anchor = TextAnchor.MiddleCenter;
        tm.alignment = TextAlignment.Center;
        tm.color = color;
        return tm;
    }

    void MakePanel(Vector3 localPos, Vector2 size)
    {
        if (panelMaterial == null) return;
        var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        q.name = "TextPanel";
        Destroy(q.GetComponent<Collider>());
        q.transform.SetParent(rig.centerEyeAnchor, false);
        q.transform.localPosition = localPos;
        q.transform.localScale = new Vector3(size.x, size.y, 1f);
        q.GetComponent<Renderer>().sharedMaterial = panelMaterial;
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

    void OnApplicationPause(bool paused) { if (paused) writer?.Flush(); }
    void OnApplicationQuit() { Close(); }
    void OnDestroy() { Close(); }

    void Close()
    {
        if (curlCtrl != OVRInput.Controller.None) OVRInput.SetControllerVibration(0f, 0f, curlCtrl);
        if (writer == null) return;
        writer.Flush();
        writer.Dispose();
        writer = null;
    }
}
