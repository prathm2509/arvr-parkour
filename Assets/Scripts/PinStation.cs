using System;
using System.Collections.Generic;
using UnityEngine;

// Station task: lock the T's corners (13 Dec 2026). The developer's version of the November pitch's "Past-Self Pivot",
// with locks on the T's own corner points instead of ghost copies of your hand. 3 trials, each in three locks:
//   1. TIP:      carry the opaque T (grip) until its bottom tip sits on the see-through target's tip, then pull a
//                TRIGGER. The tip locks: from now on the T can only swivel around it.
//   2. BAR END:  grab the T and move your hand: the T swivels around the locked tip. Bring a bar end onto one of the
//                target's bar ends, TRIGGER. Two locks make a hinge: the T can only swing like a door.
//   3. LAST END: swing the last end into place, TRIGGER. This final lock only works once the T's TOTAL error (the
//                mean distance of its three corners from the target's, not each corner on its own) is under
//                lockThreshold, like the lock-and-key threshold; the target turns green when it is. Then the trial
//                ends and the error is measured.
// A locked T is steered by your hand's position only (no wrist twist), and a lever far from the lock gives fine
// control. The first two locks go exactly where you put them, so if they were sloppy the final lock can't be reached:
// touch UNDO (a red button beside the target) to take back the last lock. X (or A) skips the station.
// Error: position = mean distance of the three corner pairs; rotation = the angle left between the two Ts. Both allow
// for the T's half-turn symmetry about its stem (the bar ends may match either way round).
// LocomotionTechnique adds this component and drives it (stationTask = VertexLock).
public class PinStation : MonoBehaviour
{
    public int trials = 3;
    [Tooltip("The final lock needs the T's total error (mean distance of the three corners, m) under this. Also the score's " +
             "accuracy scale (as in lock and key: lenient on purpose).")]
    public float lockThreshold = 0.06f;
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

    // The T's corners in its own coordinates: the two bar ends and the stem's bottom tip (as in LockKeyStation).
    static readonly Vector3[] Corner = { new(-0.2f, 0.3f, 0f), new(0.2f, 0.3f, 0f), new(0f, -0.15f, 0f) };
    const int Tip = 2;
    static readonly Color Red = new(1f, 0.25f, 0.2f), Yellow = new(1f, 0.85f, 0.2f), Green = new(0.25f, 1f, 0.35f);
    static readonly Color LockColour = new(1f, 0.6f, 0.1f), HintColour = new(1f, 0.95f, 0.3f, 0.85f);

    Transform rig, head, left, right;
    OVRInput.Controller leftCtrl, rightCtrl;
    GameObject objPrefab, tgtPrefab;
    Transform root, objT, tgtT, undoButton, hintOnT;
    readonly List<Transform> hintsOnTarget = new();
    readonly List<Transform> lockMarks = new();
    LineRenderer hinge;
    Renderer[] tgtRenderers;
    Color[] tgtBase;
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
        // The course's grab stays off (see LockKeyStation.End: it may hold a reference to a destroyed T).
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
        float err = PositionError();
        TintTarget(err);
        UpdateHints();
        string now = $"(now {err * 100f:0} cm off)";
        if (Time.time < refusedUntil) Status = refusedText;
        else Status = step == 0 ? $"trial {Taken + 1} of {trials}: put the T's TIP (yellow) on the target's tip, pull a TRIGGER to lock it {now}"
               : step == 1 ? $"lock 2 of 3: grab the T far from the lock, swivel a BAR END onto the target's bar end, TRIGGER {now}"
               : err < lockThreshold ? $"lock 3 of 3: GREEN, pull a TRIGGER to lock {now}"
               : $"lock 3 of 3: swing it like a door until the target turns green (under {lockThreshold * 100f:0} cm), TRIGGER {now}";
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
        tgtRenderers = tgtT.GetComponentsInChildren<Renderer>();
        tgtBase = new Color[tgtRenderers.Length];
        for (int i = 0; i < tgtRenderers.Length; i++) tgtBase[i] = tgtRenderers[i].material.color;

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

    void LockNext()
    {
        if (step == 0)
        {
            p1 = objT.TransformPoint(Corner[Tip]);
            lockMarks.Add(LockMark(p1));
            step = 1;
            Buzz(0.7f, 0.08f);
        }
        else if (step == 1)
        {
            // The bar end that is closer to one of the target's bar ends gets locked, onto that one.
            float best = float.MaxValue;
            for (int c = 0; c < 2; c++)
                for (int t = 0; t < 2; t++)
                {
                    float d = Vector3.Distance(objT.TransformPoint(Corner[c]), tgtT.TransformPoint(Corner[t]));
                    if (d < best) { best = d; secondCorner = c; secondTarget = t; }
                }
            p2 = objT.TransformPoint(Corner[secondCorner]);
            lockMarks.Add(LockMark(p2));
            hinge.enabled = true;
            Vector3 axis = (p2 - p1).normalized;
            hinge.SetPosition(0, p1 - axis * 0.06f);
            hinge.SetPosition(1, p2 + axis * 0.06f);
            step = 2;
            Buzz(0.7f, 0.08f);
        }
        else
        {
            // The final lock needs the whole T under the threshold (its total error, not each corner).
            float err = PositionError();
            if (err >= lockThreshold)
            {
                refusedText = $"not locked: {err * 100f:0} cm off, needs under {lockThreshold * 100f:0} cm. Swing closer, or touch UNDO to redo a lock";
                refusedUntil = Time.time + 2.5f;
                Buzz(0.25f, 0.04f);
                return;
            }
            lockMarks.Add(LockMark(objT.TransformPoint(Corner[1 - secondCorner])));
            Buzz(1f, 0.2f);
            CompleteTrial();
            return;
        }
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
        TintTarget(pos);
        TrialDone?.Invoke(Taken, true, pos, seconds);
        hintOnT.gameObject.SetActive(false);
        foreach (Transform h in hintsOnTarget) h.gameObject.SetActive(false);
        Status = Taken >= trials
            ? $"ALL LOCKED! {trials} done, average {SumError / Taken * 100f:0.0} cm"
            : $"LOCKED! off by {pos * 100f:0.0} cm and {LastRotationError:0} degrees ({seconds:0} s)";
        done = true;
        nextAt = Time.time + 2f;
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

    void TintTarget(float error)
    {
        float k = Mathf.Clamp01((error - lockThreshold) / (4f * lockThreshold)); // 0 = good, 1 = far off
        Color c = error < lockThreshold ? Green : Color.Lerp(Yellow, Red, k);
        for (int i = 0; i < tgtRenderers.Length; i++)
            if (tgtRenderers[i] != null) tgtRenderers[i].material.color = new Color(c.r, c.g, c.b, tgtBase[i].a);
    }

    // ------------------------------------------------------------------ hints, locks and the undo button

    // A yellow dot on the T's next corner to lock, and on the target's matching corner(s).
    void UpdateHints()
    {
        int next = step == 0 ? Tip : -1;
        if (step == 2) next = 1 - secondCorner;
        hintOnT.gameObject.SetActive(next >= 0);
        if (next >= 0) hintOnT.position = objT.TransformPoint(Corner[next]);

        for (int t = 0; t < 3; t++)
        {
            bool show = step == 0 ? t == Tip : step == 1 ? t != Tip : t == 1 - secondTarget;
            hintsOnTarget[t].gameObject.SetActive(show);
            if (show) hintsOnTarget[t].position = tgtT.TransformPoint(Corner[t]);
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
