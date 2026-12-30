using System;
using System.Collections.Generic;
using UnityEngine;

// Station task: lock the T's corners (13 Dec 2026). The developer's version of the November pitch's "Past-Self Pivot",
// with locks on the T's own corner points instead of ghost copies of your hand. One T at the first two stations,
// three at the last one (WorkoutPlan.StationTries), each with exactly three locks and nothing else. A corner can only be
// locked while it is within vertexThreshold of its own spot on the see-through target (the developer's rule: a threshold
// per corner); its spot shows a dot that turns from yellow to green when it's close enough.
//   1. TIP:      carry the opaque T (grip) until its bottom tip sits on the target's tip, pull a TRIGGER. The tip
//                locks: from now on the T can only swivel around it.
//   2. BAR END:  grab the T and move your hand: the T swivels around the locked tip. Bring a bar end onto one of the
//                target's bar ends, TRIGGER. Two locks make a hinge: the T can only swing like a door.
//   3. LAST END: swing the last end onto its spot, TRIGGER. That's the trial; the error is measured.
// A locked T is steered by your hand's position only (no wrist twist), and a lever far from the lock gives fine
// control. Locks stay exactly where the corner was (no snapping), so small misses add up in the error. If an early lock
// makes a later corner unreachable, touch UNDO (the red button beside the target). X (or A) skips the station.
// Error: position = mean distance of the three corner pairs; rotation = the angle left between the two Ts. Both allow
// for the T's half-turn symmetry about its stem (the bar ends may match either way round).
// LocomotionTechnique adds this component and drives it.
public class PinStation : MonoBehaviour
{
    [Tooltip("How many Ts to lock at this station (set by LocomotionTechnique before Begin).")]
    public int trials = 1;
    [Tooltip("Seconds the result shows before the next T appears, and before the station lets you go.")]
    public float pauseBetween = 1f, pauseAtEnd = 0.6f;
    [Tooltip("A corner can only be locked within this distance (m) of its spot on the target. Also the score's accuracy " +
             "scale (lenient on purpose).")]
    public float vertexThreshold = 0.06f;
    public float grabRadius = 0.15f;
    [Tooltip("How close (m) a hand must come to touch UNDO.")]
    public float undoRadius = 0.07f;

    public bool Active { get; private set; }
    public string Status { get; private set; } = "";
    public int Locked { get; private set; }            // trials finished (all three corners locked)
    public int Taken { get; private set; }
    public float SumError { get; private set; }        // position error (m), summed
    public float SumTime { get; private set; }
    public float LastRotationError { get; private set; } // degrees
    public event Action<int, bool, float, float> TrialDone; // trial, finished, position error (m), seconds

    // The T's corners in its own coordinates: the two bar ends and the stem's bottom tip.
    static readonly Vector3[] Corner = { new(-0.2f, 0.3f, 0f), new(0.2f, 0.3f, 0f), new(0f, -0.15f, 0f) };
    const int Tip = 2;
    static readonly Color Green = new(0.25f, 1f, 0.35f);
    static readonly Color LockColour = new(1f, 0.6f, 0.1f), HintColour = new(1f, 0.95f, 0.3f, 0.85f);

    Transform rig, head, left, right;
    OVRInput.Controller leftCtrl, rightCtrl;
    GameObject objPrefab, tgtPrefab;
    Transform root, objT, tgtT, undoButton, hintOnT;
    readonly List<Transform> hintsOnTarget = new();
    readonly List<Transform> lockMarks = new();
    LineRenderer hinge;
    readonly List<MyGrab> grabs = new();
    float beganAt, trialStart, nextAt = -1f, nextUndo, refusedUntil = -1f;
    string refusedText = "";
    bool done, undoTouched;

    // The locks: step 0 = none, 1 = the tip, 2 = the tip and a bar end (a hinge).
    int step;
    Vector3 p1, p2;
    int secondCorner = -1;   // which bar end (0 or 1) was locked second
    int secondTarget = -1;   // which of the target's bar ends it was put on

    // Grabbing (either hand)
    Transform heldBy;
    Vector3 holdPos, grabHand0;
    Quaternion holdRot, grabRot0;
    readonly bool[] gripHeld = new bool[2];
    readonly bool[] trigHeld = new bool[2];
    Vector3 faceDir, rightDir, basePoint;

    public void Init(Transform rigRoot, Transform headTransform, Transform leftHand, Transform rightHand,
                     OVRInput.Controller lc, OVRInput.Controller rc, SelectionTaskMeasure task)
    {
        rig = rigRoot; head = headTransform; left = leftHand; right = rightHand; leftCtrl = lc; rightCtrl = rc;
        if (task != null) { objPrefab = task.objectTPrefab; tgtPrefab = task.targetTPrefab; }
    }

    public void Begin(Vector3 feet, Vector3 face)
    {
        End();
        face.y = 0f;
        faceDir = face.sqrMagnitude > 1e-4f ? face.normalized : Vector3.forward;
        rightDir = Vector3.Cross(Vector3.up, faceDir);
        basePoint = feet;
        // The course's own grab (MyGrab) would also grab the Ts; this station does its own grabbing meanwhile.
        grabs.Clear();
        foreach (MyGrab g in FindObjectsByType<MyGrab>(FindObjectsSortMode.None)) if (g.enabled) { g.enabled = false; grabs.Add(g); }
        Locked = 0; Taken = 0; SumError = 0f; SumTime = 0f;
        Active = true;
        beganAt = Time.time;
        root = new GameObject("PinStation").transform;
        BuildUndo();
        StartTrial();
    }

    public void End()
    {
        Active = false;
        heldBy = null;
        if (root != null) Destroy(root.gameObject);
        root = null;
        lockMarks.Clear();
        hintsOnTarget.Clear();
        // The course's grab stays off (it may hold a reference to a destroyed T).
        grabs.Clear();
    }

    // Call once per frame while Active. Returns true on the frame the station is finished (or skipped).
    public bool Tick()
    {
        if (!Active) return false;
        if (Time.time - beganAt > 1f && (OVRInput.GetDown(OVRInput.Button.One) || OVRInput.GetDown(OVRInput.Button.Three)))
        {
            Status = $"skipped: {Locked} of {Taken + (done ? 0 : 1)} done";
            End();
            return true;
        }
        if (done)
        {
            if (Time.time < nextAt) return false;
            if (Taken >= trials) { End(); return true; }
            StartTrial();
            return false;
        }

        UpdateGrab();
        if (TriggerPressed()) LockNext();
        if (done) return false;
        UpdateUndo();
        (int corner, int target, float dist) = NextPair();
        bool ok = dist <= vertexThreshold;
        UpdateHints(corner, target, ok);
        string name = step == 0 ? "TIP" : step == 1 ? "a BAR END" : "the LAST END";
        string how = step == 0 ? "carry the T" : step == 1 ? "swivel it (grab far from the lock)" : "swing it like a door";
        string count = trials > 1 ? $"T {Taken + 1} of {trials}, " : "";
        if (Time.time < refusedUntil) Status = refusedText;
        else Status = ok ? $"{count}lock {step + 1} of 3: GREEN, pull a TRIGGER to lock {name} ({dist * 100f:0} cm)"
                         : $"{count}lock {step + 1} of 3: {how}, bring {name} onto its dot ({dist * 100f:0} cm away, lock under {vertexThreshold * 100f:0})";
        return false;
    }

    void StartTrial()
    {
        if (objT != null) Destroy(objT.gameObject);
        if (tgtT != null) Destroy(tgtT.gameObject);
        foreach (Transform m in lockMarks) if (m != null) Destroy(m.gameObject);
        lockMarks.Clear();
        foreach (Transform h in hintsOnTarget) if (h != null) Destroy(h.gameObject);
        hintsOnTarget.Clear();
        if (hinge != null) Destroy(hinge.gameObject);
        if (hintOnT != null) Destroy(hintOnT.gameObject);

        // The course's own random rotations (four random numbers, normalised), so trials match the original task.
        Quaternion R() => new Quaternion(UnityEngine.Random.value, UnityEngine.Random.value, UnityEngine.Random.value, UnityEngine.Random.value).normalized;
        float eye = head.position.y;
        Vector3 tgtPos = basePoint + faceDir * 0.6f - rightDir * 0.12f + Vector3.up * (eye - basePoint.y - 0.3f);
        Vector3 objPos = basePoint + faceDir * 0.42f + rightDir * 0.3f + Vector3.up * (eye - basePoint.y - 0.55f);
        tgtT = (tgtPrefab != null ? Instantiate(tgtPrefab, tgtPos, R()) : FallbackT(tgtPos, true)).transform;
        objT = (objPrefab != null ? Instantiate(objPrefab, objPos, R()) : FallbackT(objPos, false)).transform;
        tgtT.SetParent(root, true);
        objT.SetParent(root, true);
        foreach (Rigidbody rb in objT.GetComponentsInChildren<Rigidbody>()) rb.isKinematic = true; // stays where you leave it

        hintOnT = Dot(root, HintColour, 0.035f);
        for (int i = 0; i < 3; i++) hintsOnTarget.Add(Dot(root, HintColour, 0.03f));
        hinge = new GameObject("Hinge").AddComponent<LineRenderer>();
        hinge.transform.SetParent(root, false);
        hinge.material = new Material(Shader.Find("Sprites/Default"));
        hinge.startColor = hinge.endColor = new Color(1f, 0.6f, 0.1f, 0.8f);
        hinge.startWidth = hinge.endWidth = 0.006f;
        hinge.positionCount = 2;
        hinge.enabled = false;

        step = 0;
        secondCorner = secondTarget = -1;
        heldBy = null;
        done = false;
        trialStart = Time.time;
    }

    // ------------------------------------------------------------------ locking

    // The corner to lock next, the target corner it belongs on, and how far apart they are now.
    // Step 0: the tip. Step 1: whichever bar end is nearest one of the target's bar ends. Step 2: the other pair.
    (int corner, int target, float dist) NextPair()
    {
        if (step == 0) return (Tip, Tip, CornerDistance(Tip, Tip));
        if (step == 2) return (1 - secondCorner, 1 - secondTarget, CornerDistance(1 - secondCorner, 1 - secondTarget));
        (int c, int t, float d) best = (0, 0, float.MaxValue);
        for (int c = 0; c < 2; c++)
            for (int t = 0; t < 2; t++)
            {
                float d = CornerDistance(c, t);
                if (d < best.d) best = (c, t, d);
            }
        return best;
    }

    float CornerDistance(int corner, int target) =>
        Vector3.Distance(objT.TransformPoint(Corner[corner]), tgtT.TransformPoint(Corner[target]));

    // A trigger locks the next corner, but only while it is within vertexThreshold of its spot.
    void LockNext()
    {
        (int corner, int target, float dist) = NextPair();
        if (dist > vertexThreshold)
        {
            refusedText = $"not locked: {dist * 100f:0} cm from its dot, needs under {vertexThreshold * 100f:0} cm" +
                          (step > 0 ? " (touch UNDO if it can't get closer)" : "");
            refusedUntil = Time.time + 2f;
            Buzz(0.25f, 0.04f);
            return;
        }
        Vector3 at = objT.TransformPoint(Corner[corner]); // locked where it is: no snapping
        lockMarks.Add(LockMark(at));
        if (step == 0)
        {
            p1 = at;
            step = 1;
        }
        else if (step == 1)
        {
            secondCorner = corner;
            secondTarget = target;
            p2 = at;
            hinge.enabled = true;
            Vector3 axis = (p2 - p1).normalized;
            hinge.SetPosition(0, p1 - axis * 0.06f);
            hinge.SetPosition(1, p2 + axis * 0.06f);
            step = 2;
        }
        else
        {
            Buzz(1f, 0.2f);
            CompleteTrial();
            return;
        }
        refusedUntil = -1f;
        Buzz(0.7f, 0.08f);
        RestartGrab(); // the T now moves in a new way: measure the hand from here
    }

    void Unlock()
    {
        if (step == 0) return;
        Transform last = lockMarks[lockMarks.Count - 1];
        lockMarks.RemoveAt(lockMarks.Count - 1);
        Destroy(last.gameObject);
        if (step == 2) hinge.enabled = false;
        step--;
        RestartGrab();
        Buzz(0.3f, 0.05f);
    }

    void CompleteTrial()
    {
        float seconds = Time.time - trialStart;
        float pos = PositionError();
        LastRotationError = RotationError();
        heldBy = null;
        Taken++;
        Locked++;
        SumError += pos;
        SumTime += seconds;
        TrialDone?.Invoke(Taken, true, pos, seconds);
        hintOnT.gameObject.SetActive(false);
        foreach (Transform h in hintsOnTarget) h.gameObject.SetActive(false);
        Status = Taken >= trials
            ? $"LOCKED! {(trials > 1 ? "On average " : "")}{SumError / Taken * 100f:0.0} cm off"
            : $"LOCKED! {pos * 100f:0.0} cm and {LastRotationError:0} degrees off ({seconds:0} s)";
        done = true;
        nextAt = Time.time + (Taken >= trials ? pauseAtEnd : pauseBetween);
    }

    // Either hand's trigger, with hysteresis: press above 0.75, release below 0.4.
    bool TriggerPressed()
    {
        bool any = false;
        for (int h = 0; h < 2; h++)
        {
            OVRInput.Controller c = h == 0 ? leftCtrl : rightCtrl;
            float v = OVRInput.IsControllerConnected(c) ? OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, c) : 0f;
            bool now = trigHeld[h] ? v > 0.4f : v > 0.75f;
            if (now && !trigHeld[h]) any = true;
            trigHeld[h] = now;
        }
        return any && Time.time - beganAt > 0.5f;
    }

    // ------------------------------------------------------------------ moving the T

    void UpdateGrab()
    {
        for (int h = 0; h < 2; h++)
        {
            Transform hand = h == 0 ? left : right;
            OVRInput.Controller c = h == 0 ? leftCtrl : rightCtrl;
            float g = OVRInput.IsControllerConnected(c) ? OVRInput.Get(OVRInput.Axis1D.PrimaryHandTrigger, c) : 0f;
            bool now = gripHeld[h] ? g > 0.4f : g > 0.7f;
            bool pressed = now && !gripHeld[h], released = !now && gripHeld[h];
            gripHeld[h] = now;
            if (pressed && heldBy == null && NearT(hand.position))
            {
                heldBy = hand;
                RestartGrab();
                Buzz(0.3f, 0.05f);
            }
            if (released && heldBy == hand) heldBy = null;
        }
        if (heldBy == null) return;

        if (step == 0)
        {
            // Free: the T follows your hand completely.
            objT.SetPositionAndRotation(heldBy.position + heldBy.rotation * holdPos, heldBy.rotation * holdRot);
        }
        else if (step == 1)
        {
            // Swivel around the locked tip: the point you grabbed follows your hand's direction from the lock.
            Vector3 a = grabHand0 - p1, b = heldBy.position - p1;
            if (a.magnitude > 0.04f && b.magnitude > 0.04f)
                RotateKeeping(Quaternion.FromToRotation(a, b) * grabRot0, Corner[Tip], p1);
        }
        else
        {
            // Swing like a door about the line through both locks: only your hand's angle around that line counts.
            Vector3 axis = (p2 - p1).normalized;
            Vector3 a = Vector3.ProjectOnPlane(grabHand0 - p1, axis), b = Vector3.ProjectOnPlane(heldBy.position - p1, axis);
            if (a.magnitude > 0.03f && b.magnitude > 0.03f)
                RotateKeeping(Quaternion.AngleAxis(Vector3.SignedAngle(a, b, axis), axis) * grabRot0, Corner[Tip], p1);
        }
    }

    // Start measuring the hand from where it is now (on a grab, and when the way the T moves changes).
    void RestartGrab()
    {
        if (heldBy == null) return;
        holdPos = Quaternion.Inverse(heldBy.rotation) * (objT.position - heldBy.position);
        holdRot = Quaternion.Inverse(heldBy.rotation) * objT.rotation;
        grabHand0 = heldBy.position;
        grabRot0 = objT.rotation;
    }

    // Turn the T to `rot`, then shift it so its point `local` stays at `world` (the lock).
    void RotateKeeping(Quaternion rot, Vector3 local, Vector3 world)
    {
        objT.rotation = rot;
        objT.position += world - objT.TransformPoint(local);
    }

    bool NearT(Vector3 p)
    {
        foreach (Vector3 c in Corner) if (Vector3.Distance(objT.TransformPoint(c), p) < grabRadius) return true;
        return Vector3.Distance(objT.TransformPoint(new Vector3(0f, 0.1f, 0f)), p) < grabRadius;
    }

    // ------------------------------------------------------------------ errors

    // Mean distance of the three corner pairs; the bar ends may match either way round.
    float PositionError()
    {
        Vector3 o0 = objT.TransformPoint(Corner[0]), o1 = objT.TransformPoint(Corner[1]), o2 = objT.TransformPoint(Corner[Tip]);
        Vector3 t0 = tgtT.TransformPoint(Corner[0]), t1 = tgtT.TransformPoint(Corner[1]), t2 = tgtT.TransformPoint(Corner[Tip]);
        float stem = Vector3.Distance(o2, t2);
        float same = Vector3.Distance(o0, t0) + Vector3.Distance(o1, t1);
        float swapped = Vector3.Distance(o0, t1) + Vector3.Distance(o1, t0);
        return (Mathf.Min(same, swapped) + stem) / 3f;
    }

    // The angle (degrees) between the two Ts, counting a T turned half-way about its stem as the same.
    float RotationError()
    {
        float a = Quaternion.Angle(objT.rotation, tgtT.rotation);
        float b = Quaternion.Angle(objT.rotation, tgtT.rotation * Quaternion.Euler(0f, 180f, 0f));
        return Mathf.Min(a, b);
    }

    // ------------------------------------------------------------------ hints, locks and the undo button

    // A dot on the T's next corner and one on its spot on the target: yellow while too far, green when it can lock.
    void UpdateHints(int corner, int target, bool ok)
    {
        Color c = ok ? new Color(Green.r, Green.g, Green.b, 0.9f) : HintColour;
        hintOnT.gameObject.SetActive(true);
        hintOnT.position = objT.TransformPoint(Corner[corner]);
        hintOnT.GetComponent<Renderer>().material.color = c;
        for (int t = 0; t < 3; t++)
        {
            bool show = t == target;
            hintsOnTarget[t].gameObject.SetActive(show);
            if (!show) continue;
            hintsOnTarget[t].position = tgtT.TransformPoint(Corner[t]);
            hintsOnTarget[t].GetComponent<Renderer>().material.color = c;
        }
    }

    void UpdateUndo()
    {
        bool touching = Vector3.Distance(left.position, undoButton.position) < undoRadius ||
                        Vector3.Distance(right.position, undoButton.position) < undoRadius;
        if (touching && !undoTouched && Time.time > nextUndo)
        {
            Unlock();
            nextUndo = Time.time + 0.5f;
        }
        undoTouched = touching;
        undoButton.localScale = Vector3.one * (step > 0 ? 0.06f : 0.04f); // smaller (and idle) with nothing to undo
    }

    Transform LockMark(Vector3 at)
    {
        Transform m = Dot(root, LockColour, 0.03f);
        m.position = at;
        return m;
    }

    void BuildUndo()
    {
        float eye = head.position.y;
        Vector3 pos = basePoint + faceDir * 0.45f - rightDir * 0.42f + Vector3.up * (eye - basePoint.y - 0.5f);
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Destroy(go.GetComponent<Collider>());
        go.name = "Undo";
        undoButton = go.transform;
        undoButton.SetParent(root, false);
        undoButton.position = pos;
        undoButton.rotation = Quaternion.LookRotation(faceDir, Vector3.up);
        undoButton.localScale = Vector3.one * 0.05f;
        go.GetComponent<Renderer>().material.color = new Color(0.85f, 0.2f, 0.2f);

        var label = new GameObject("UndoLabel").AddComponent<TextMesh>();
        label.transform.SetParent(root, false);
        label.transform.position = pos + Vector3.up * 0.07f;
        label.transform.rotation = Quaternion.LookRotation(faceDir, Vector3.up);
        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        label.font = font;
        label.GetComponent<MeshRenderer>().material = font.material;
        label.text = "UNDO (touch)";
        label.fontSize = 48;
        label.characterSize = 0.008f;
        label.anchor = TextAnchor.MiddleCenter;
        label.alignment = TextAlignment.Center;
        label.color = new Color(1f, 0.55f, 0.5f);
    }

    static Transform Dot(Transform parent, Color c, float size)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localScale = Vector3.one * size;
        go.GetComponent<Renderer>().material = new Material(Shader.Find("Sprites/Default")) { color = c, renderQueue = 3100 };
        return go.transform;
    }

    static GameObject FallbackT(Vector3 pos, bool target)
    {
        var t = new GameObject(target ? "TargetT" : "ObjectT");
        t.transform.position = pos;
        Color c = target ? new Color(0.6f, 0.9f, 1f, 0.35f) : new Color(0.9f, 0.5f, 0.2f);
        foreach ((Vector3 p, Vector3 s) in new[] { (Vector3.zero, new Vector3(0.1f, 0.3f, 0.1f)), (new Vector3(0f, 0.3f, 0f), new Vector3(0.4f, 0.1f, 0.1f)) })
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(t.transform, false);
            go.transform.localPosition = p;
            go.transform.localScale = s;
            go.GetComponent<Renderer>().material.color = c;
        }
        return t;
    }

    void Buzz(float amp, float seconds)
    {
        OVRInput.SetControllerVibration(1f, amp, OVRInput.Controller.Touch);
        CancelInvoke(nameof(StopBuzz));
        Invoke(nameof(StopBuzz), seconds);
    }

    void StopBuzz() => OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.Touch);
}
