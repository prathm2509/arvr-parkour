using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

// The workout menu (29 Dec 2026): a floating panel in the style of the Quest's own menus.
//   PICK    before the run: a routine, 1 to 3 rounds, START. The stones appear afterwards.
//   REST    between two rounds: what you did, what gets harder, and a countdown (or GO NOW).
//   RESULT  after the last round: what you did in all rounds, and NEW WORKOUT.
// Point with either controller and pull its index trigger or press A / X, or touch a button with the controller.
// LocomotionTechnique adds this component, calls Tick every frame and listens to the events. The routines are in WorkoutPlan.
public class WorkoutMenu : MonoBehaviour
{
    public enum Page { None, Pick, Rest, Result }
    public Page Open { get; private set; }

    public event Action Started;     // START was pressed (WorkoutPlan.Begin was called)
    public event Action NextRound;   // the rest is over
    public event Action NewWorkout;  // back to the menu

    class Button
    {
        public Rect area;            // on the panel (m), centre = 0,0
        public Action press;
        public MeshRenderer glow;    // shown while you point at it
    }

    static readonly Color PanelColour = new(0.09f, 0.10f, 0.12f, 0.97f), Card = new(0.18f, 0.19f, 0.22f), CardOn = new(0.05f, 0.30f, 0.62f),
                          Blue = new(0.0f, 0.42f, 0.92f), Soft = new(0.68f, 0.72f, 0.78f), DotOff = new(0.36f, 0.38f, 0.42f), DotOn = new(1f, 0.62f, 0.20f);

    Transform head, left, right, panel;
    Material flat;
    readonly List<Button> buttons = new();
    readonly Dictionary<Transform, (Transform dot, LineRenderer ray)> pointers = new();
    readonly Dictionary<Transform, bool> held = new();
    Button hovered;
    WorkoutPlan.Routine routine;
    int rounds = 1;
    float restLeft, placedYaw;
    Vector3 placedFrom;
    TextMeshPro countdown;
    WorkoutPlan.Work work;
    AudioSource click;

    public void Init(Transform headTransform, Transform leftHand, Transform rightHand)
    {
        head = headTransform; left = leftHand; right = rightHand;
        flat = new Material(Shader.Find("Sprites/Default")) { name = "MenuFlat" };
        routine = WorkoutPlan.Chosen;
        rounds = WorkoutPlan.Rounds;
        foreach (Transform hand in new[] { left, right })
        {
            Transform dot = Shape(null, "MenuPointer", (m) => m.Disc(Vector2.zero, 0.009f, Color.white), 20).transform;
            var line = new GameObject("MenuRay").AddComponent<LineRenderer>();
            line.sharedMaterial = flat;
            line.startWidth = 0.004f; line.endWidth = 0.001f;
            line.startColor = new Color(1f, 1f, 1f, 0.7f); line.endColor = new Color(1f, 1f, 1f, 0.05f);
            line.positionCount = 2;
            dot.gameObject.SetActive(false); line.enabled = false;
            pointers[hand] = (dot, line);
            held[hand] = true; // a trigger already pressed when the menu opens doesn't count
        }
        click = head.gameObject.AddComponent<AudioSource>();
        click.playOnAwake = false;
        click.spatialBlend = 0f;
        click.clip = Tick440();
    }

    public void ShowPick() { Open = Page.Pick; Place(); Draw(); }

    public void ShowRest(WorkoutPlan.Work roundWork)
    {
        Open = Page.Rest;
        work = roundWork;
        restLeft = WorkoutPlan.Now.rest;
        Place(); Draw();
    }

    public void ShowResult(WorkoutPlan.Work total) { Open = Page.Result; work = total; Place(); Draw(); }

    public void Close()
    {
        Open = Page.None;
        if (panel != null) Destroy(panel.gameObject);
        panel = null;
        buttons.Clear();
        hovered = null;
        foreach (var (dot, ray) in pointers.Values) { dot.gameObject.SetActive(false); ray.enabled = false; }
    }

    // ------------------------------------------------------------------ what the buttons do (also used by the laptop test)

    public void Choose(WorkoutPlan.Routine r) { routine = r; Draw(); }
    public void SetRounds(int n) { rounds = Mathf.Clamp(n, 1, 3); Draw(); }
    public void Begin() { WorkoutPlan.Begin(routine, rounds); Close(); Started?.Invoke(); }
    public void GoNow() { if (Open != Page.Rest) return; Close(); NextRound?.Invoke(); }
    public void Again() { Close(); NewWorkout?.Invoke(); }

    // ------------------------------------------------------------------ every frame

    public void Tick(float dt)
    {
        if (Open == Page.None || panel == null) return;

        // If you walk or turn away, the panel comes back in front of you (not while you're pointing at it).
        float yaw = head.eulerAngles.y;
        Vector3 moved = head.position - placedFrom; moved.y = 0f;
        if (hovered == null && (moved.magnitude > 0.9f || Mathf.Abs(Mathf.DeltaAngle(yaw, placedYaw)) > 75f)) Place();

        Button now = null;
        foreach (Transform hand in new[] { left, right })
        {
            var c = hand == left ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch;
            var (dot, ray) = pointers[hand];
            bool on = Hit(hand, out Vector2 at, out float distance) && OVRInput.IsControllerConnected(c);
            if (!on) { dot.gameObject.SetActive(false); ray.enabled = false; continue; }
            dot.gameObject.SetActive(true);
            dot.SetPositionAndRotation(panel.TransformPoint(new Vector3(at.x, at.y, -0.004f)), panel.rotation);
            ray.enabled = distance > 0.12f;
            ray.SetPosition(0, hand.position);
            ray.SetPosition(1, dot.position);

            Button b = At(at);
            if (b != null) now = b;
            float trigger = OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, c);
            // Trigger, or A / X (on 29 Dec the player pressed A 14 times before trying the trigger), or touching the panel.
            bool button = OVRInput.Get(OVRInput.Button.One, c);
            bool pressed = trigger > 0.6f || button || distance < 0.03f;
            if (pressed && !held[hand] && b != null)
            {
                held[hand] = true;
                click.Play();
                OVRInput.SetControllerVibration(0.5f, 0.4f, c);
                CancelInvoke(nameof(StopBuzz));
                Invoke(nameof(StopBuzz), 0.06f);
                b.press();
                return; // the page may have changed
            }
            if (trigger < 0.35f && !button && distance > 0.05f) held[hand] = false;
        }
        if (now != hovered)
        {
            if (hovered != null && hovered.glow != null) hovered.glow.enabled = false;
            hovered = now;
            if (hovered != null && hovered.glow != null) hovered.glow.enabled = true;
        }

        if (Open == Page.Rest)
        {
            restLeft -= dt;
            if (countdown != null) countdown.text = $"{Mathf.CeilToInt(Mathf.Max(0f, restLeft))}";
            if (restLeft <= 0f) GoNow();
        }
    }

    void StopBuzz()
    {
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.LTouch);
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.RTouch);
    }

    // Where a controller points on the panel, and how far away its tip is.
    bool Hit(Transform hand, out Vector2 at, out float distance)
    {
        at = default;
        distance = 0f;
        Vector3 o = panel.InverseTransformPoint(hand.position + hand.forward * 0.03f), d = panel.InverseTransformDirection(hand.forward);
        if (o.z > 0.02f) { distance = 0f; at = new Vector2(o.x, o.y); return Inside(at) && o.z < 0.12f; } // poked through it
        if (d.z < 0.05f) return false; // pointing away
        distance = -o.z / d.z;
        at = new Vector2(o.x + d.x * distance, o.y + d.y * distance);
        return distance < 4f && Inside(at);
    }

    static bool Inside(Vector2 p) => Mathf.Abs(p.x) < Width * 0.5f && Mathf.Abs(p.y) < Height * 0.5f;

    Button At(Vector2 p)
    {
        foreach (Button b in buttons) if (b.area.Contains(p)) return b;
        return null;
    }

    // ------------------------------------------------------------------ drawing

    const float Width = 1.16f, Height = 0.80f;

    // About an arm's length away, a little below your eyes, facing you.
    void Place()
    {
        placedYaw = head.eulerAngles.y;
        placedFrom = head.position;
        if (panel == null) return;
        Quaternion face = Quaternion.Euler(0f, placedYaw, 0f);
        panel.SetPositionAndRotation(head.position + face * new Vector3(0f, -0.12f, 0.85f), face * Quaternion.Euler(8f, 0f, 0f));
    }

    void Draw()
    {
        if (Open == Page.None) return;
        if (panel != null) Destroy(panel.gameObject);
        panel = new GameObject("WorkoutMenu").transform;
        buttons.Clear();
        hovered = null;
        countdown = null;
        Quaternion face = Quaternion.Euler(0f, placedYaw, 0f);
        panel.SetPositionAndRotation(placedFrom + face * new Vector3(0f, -0.12f, 0.85f), face * Quaternion.Euler(8f, 0f, 0f));
        Shape(panel, "Panel", m => m.Round(new Rect(-Width / 2f, -Height / 2f, Width, Height), 0.04f, PanelColour), 0);
        switch (Open)
        {
            case Page.Pick: DrawPick(); break;
            case Page.Rest: DrawRest(); break;
            default: DrawResult(); break;
        }
    }

    void DrawPick()
    {
        Text("PICK YOUR WORKOUT", new Vector2(-0.53f, 0.345f), 0.42f, Color.white, TextAlignmentOptions.Left, true);
        for (int i = 0; i < WorkoutPlan.Infos.Length; i++)
        {
            var r = (WorkoutPlan.Routine)i;
            WorkoutPlan.Info info = WorkoutPlan.Infos[i];
            float x = i % 2 == 0 ? -0.545f : 0.01f, y = i < 2 ? 0.06f : -0.19f;
            var area = new Rect(x, y, 0.535f, 0.235f);
            AddButton(area, r == routine ? CardOn : Card, 0.02f, () => Choose(r));
            Text(info.name, new Vector2(x + 0.022f, y + 0.200f), 0.34f, Color.white, TextAlignmentOptions.Left, true);
            Text(info.line, new Vector2(x + 0.022f, y + 0.158f), 0.23f, r == routine ? Color.white : Soft, TextAlignmentOptions.Left);
            string last = PlayerPrefs.GetString("workout_last_" + info.letter, "");
            Text(last.Length > 0 ? last : "not tried yet", new Vector2(x + 0.022f, y + 0.120f), 0.18f, Soft, TextAlignmentOptions.Left);
            (string word, int dots)[] parts = { ("row", info.row), ("squat", info.squat), ("jump", info.jump), ("punch", info.punch) };
            for (int k = 0; k < 4; k++)
            {
                float px = x + 0.022f + k * 0.125f;
                Text(parts[k].word, new Vector2(px, y + 0.068f), 0.19f, r == routine ? Color.white : Soft, TextAlignmentOptions.Left);
                int dots = parts[k].dots;
                Shape(panel, "Dots", m => { for (int d = 0; d < 3; d++) m.Disc(new Vector2(px + 0.008f + d * 0.022f, y + 0.032f), 0.0075f, d < dots ? DotOn : DotOff); }, 3);
            }
        }
        Text("ROUNDS", new Vector2(-0.53f, -0.285f), 0.26f, Color.white, TextAlignmentOptions.Left, true);
        for (int n = 1; n <= 3; n++)
        {
            int count = n;
            var area = new Rect(-0.39f + (n - 1) * 0.105f, -0.33f, 0.09f, 0.09f);
            AddButton(area, n == rounds ? CardOn : Card, 0.02f, () => SetRounds(count));
            Text(n.ToString(), area.center, 0.34f, Color.white, TextAlignmentOptions.Center, true);
        }
        Text(rounds == 1 ? "one run through the course" : "each round is harder, with a rest between", new Vector2(-0.53f, -0.362f), 0.19f, Soft, TextAlignmentOptions.Left);
        var start = new Rect(0.225f, -0.345f, 0.32f, 0.115f);
        AddButton(start, Blue, 0.03f, Begin);
        Text("START", start.center, 0.40f, Color.white, TextAlignmentOptions.Center, true);
    }

    void DrawRest()
    {
        Text($"ROUND {WorkoutPlan.Round} OF {WorkoutPlan.Rounds} DONE", new Vector2(-0.53f, 0.335f), 0.42f, Color.white, TextAlignmentOptions.Left, true);
        DrawWork(0.055f);
        Text("NEXT ROUND", new Vector2(-0.53f, -0.045f), 0.26f, DotOn, TextAlignmentOptions.Left, true);
        Text(WorkoutPlan.Harder(WorkoutPlan.Chosen, WorkoutPlan.Round + 1), new Vector2(-0.53f, -0.095f), 0.24f, Color.white, TextAlignmentOptions.Left);
        Text("REST", new Vector2(-0.53f, -0.205f), 0.26f, Soft, TextAlignmentOptions.Left, true);
        countdown = Text("", new Vector2(-0.53f, -0.290f), 0.85f, Color.white, TextAlignmentOptions.Left, true);
        Text("breathe, drink something", new Vector2(-0.33f, -0.290f), 0.22f, Soft, TextAlignmentOptions.Left);
        var go = new Rect(0.225f, -0.345f, 0.32f, 0.115f);
        AddButton(go, Blue, 0.03f, GoNow);
        Text("GO NOW", go.center, 0.40f, Color.white, TextAlignmentOptions.Center, true);
        var stop = new Rect(0.225f, -0.205f, 0.32f, 0.10f);
        AddButton(stop, Card, 0.03f, Again);
        Text("STOP HERE", stop.center, 0.28f, Color.white, TextAlignmentOptions.Center, true);
    }

    void DrawResult()
    {
        string name = WorkoutPlan.Infos[(int)WorkoutPlan.Chosen].name;
        Text("WORKOUT DONE", new Vector2(-0.53f, 0.335f), 0.42f, Color.white, TextAlignmentOptions.Left, true);
        Text($"{name}, {WorkoutPlan.Rounds} round{(WorkoutPlan.Rounds == 1 ? "" : "s")}", new Vector2(-0.53f, 0.285f), 0.24f, DotOn, TextAlignmentOptions.Left);
        DrawWork(0.015f);
        var again = new Rect(0.165f, -0.345f, 0.38f, 0.115f);
        AddButton(again, Blue, 0.03f, Again);
        Text("NEW WORKOUT", again.center, 0.34f, Color.white, TextAlignmentOptions.Center, true);
    }

    // Six tiles: what you did.
    void DrawWork(float y)
    {
        (string number, string word)[] tiles =
        {
            (work.pulls.ToString(), "rowing pulls"), (work.squats.ToString(), "squats"), (work.jumps.ToString(), "jumps"),
            (work.punches.ToString(), "punches"), ($"{work.cleared}/{work.met}", "obstacles"), ($"{(int)work.seconds / 60}:{(int)work.seconds % 60:00}", "minutes"),
        };
        for (int i = 0; i < tiles.Length; i++)
        {
            float x = -0.545f + i * 0.183f;
            Shape(panel, "Tile", m => m.Round(new Rect(x, y, 0.173f, 0.185f), 0.018f, Card), 1);
            Text(tiles[i].number, new Vector2(x + 0.0865f, y + 0.115f), tiles[i].number.Length > 4 ? 0.34f : 0.46f, Color.white, TextAlignmentOptions.Center, true);
            Text(tiles[i].word, new Vector2(x + 0.0865f, y + 0.042f), 0.20f, Soft, TextAlignmentOptions.Center);
        }
    }

    void AddButton(Rect area, Color colour, float corner, Action press)
    {
        Shape(panel, "Button", m => m.Round(area, corner, colour), 1);
        var b = new Button { area = area, press = press };
        b.glow = Shape(panel, "Glow", m => m.Round(area, corner, new Color(1f, 1f, 1f, 0.12f)), 2);
        b.glow.enabled = false;
        buttons.Add(b);
    }

    TextMeshPro Text(string text, Vector2 at, float size, Color colour, TextAlignmentOptions align, bool bold = false)
    {
        var t = new GameObject("Text").AddComponent<TextMeshPro>();
        t.transform.SetParent(panel, false);
        t.fontSize = size;
        t.text = text;
        t.color = colour;
        t.alignment = align;
        t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.rectTransform.sizeDelta = new Vector2(1f, 0.06f);
        t.rectTransform.pivot = new Vector2(align == TextAlignmentOptions.Left ? 0f : 0.5f, 0.5f);
        t.transform.localPosition = new Vector3(at.x, at.y, -0.002f);
        t.GetComponent<MeshRenderer>().sortingOrder = 10;
        return t;
    }

    MeshRenderer Shape(Transform parent, string name, Action<Drawing> draw, int layer)
    {
        var d = new Drawing();
        draw(d);
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = d.Mesh();
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = flat;
        r.sortingOrder = layer; // all on one plane: drawn in this order
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        return r;
    }

    // Flat shapes with rounded corners, facing you (-z).
    class Drawing
    {
        readonly List<Vector3> v = new();
        readonly List<Color> c = new();
        readonly List<int> t = new();

        void Fan(Vector2 centre, List<Vector2> rim, Color colour)
        {
            float alpha = colour.a;
            colour = colour.linear; // mesh colours aren't converted by Unity; without this they look washed out
            colour.a = alpha;
            int s = v.Count;
            v.Add(centre); c.Add(colour);
            foreach (Vector2 p in rim) { v.Add(p); c.Add(colour); }
            for (int i = 0; i < rim.Count; i++) { t.Add(s); t.Add(s + 1 + (i + 1) % rim.Count); t.Add(s + 1 + i); }
        }

        public void Disc(Vector2 centre, float radius, Color colour)
        {
            var rim = new List<Vector2>();
            for (int i = 0; i < 20; i++) rim.Add(centre + radius * new Vector2(Mathf.Cos(i * Mathf.PI / 10f), Mathf.Sin(i * Mathf.PI / 10f)));
            Fan(centre, rim, colour);
        }

        public void Round(Rect r, float corner, Color colour)
        {
            var rim = new List<Vector2>();
            Vector2[] centres = { new(r.xMax - corner, r.yMax - corner), new(r.xMin + corner, r.yMax - corner), new(r.xMin + corner, r.yMin + corner), new(r.xMax - corner, r.yMin + corner) };
            for (int q = 0; q < 4; q++)
                for (int i = 0; i <= 6; i++)
                {
                    float a = (q + i / 6f) * Mathf.PI / 2f;
                    rim.Add(centres[q] + corner * new Vector2(Mathf.Cos(a), Mathf.Sin(a)));
                }
            Fan(r.center, rim, colour);
        }

        public Mesh Mesh()
        {
            var m = new Mesh { name = "MenuShape" };
            m.SetVertices(v);
            m.SetColors(c);
            m.SetUVs(0, new List<Vector2>(new Vector2[v.Count]));
            m.SetTriangles(t, 0);
            return m;
        }
    }

    static AudioClip Tick440()
    {
        const int rate = 22050;
        var s = new float[rate / 20];
        for (int i = 0; i < s.Length; i++) s[i] = 0.35f * Mathf.Sin(2f * Mathf.PI * 880f * i / rate) * Mathf.Exp(-i / (rate * 0.008f));
        var clip = AudioClip.Create("MenuClick", s.Length, 1, rate, false);
        clip.SetData(s, 0);
        return clip;
    }
}
