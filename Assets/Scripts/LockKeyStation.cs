using System;
using System.Collections.Generic;
using UnityEngine;

// Station task: lock and key (13 Dec, the developer's design). The course's own T-alignment task, made into a
// short game with 3 trials instead of 5:
//   1. The see-through target T and your opaque T appear within reach (the course's own T prefabs and its random
//      rotations), with a padlock box beside the target and a key on a small stand.
//   2. Grab the T (grip) and line it up. The target turns from red through yellow to green as you get closer.
//   3. When the error is under keyThreshold and you let go, the key unlocks (turns gold).
//   4. Grab the key and push it into the lock: it clicks, the shackle closes, the trial is done.
// The error is the mean distance between three points of the two Ts (both crossbar ends and the stem's bottom),
// taking the T's half-turn symmetry about its stem into account. The course's own measure uses only the three
// cube centres, which all lie on the stem, so a T twisted about its stem scored as perfect.
// The threshold is lenient on purpose (6 cm): "let's not keep it too strict, because then people will just waste time
// there". X (or A) skips the rest. LocomotionTechnique adds this component and drives it.
public class LockKeyStation : MonoBehaviour
{
    public int trials = 3;
    [Tooltip("Mean point error (m) under which the key unlocks.")]
    public float keyThreshold = 0.06f;
    [Tooltip("How close (m) the key's tip must come to the keyhole.")]
    public float lockRadius = 0.07f;
    public float grabRadius = 0.15f;

    public bool Active { get; private set; }
    float beganAt;   // A/X is also the brake: presses in the first second don't skip (you may be braking as you arrive)
    public string Status { get; private set; } = "";
    public int Locked { get; private set; }
    public int Taken { get; private set; }
    public float SumError { get; private set; }
    public float SumTime { get; private set; }
    public event Action<int, bool, float, float> TrialDone; // trial, locked, error (m), seconds

    enum State { Aligning, KeyReady, Done }
    State state;
    Transform rig, head, left, right;
    OVRInput.Controller leftCtrl, rightCtrl;
    GameObject objPrefab, tgtPrefab;
    Transform root, objT, tgtT, key, keyStand, lockBody, shackle, keyhole;
    Renderer[] tgtRenderers;
    Color[] tgtBase;
    readonly List<MyGrab> grabs = new();
    Transform heldBy;               // hand holding the T or the key
    bool holdingKey;
    Vector3 holdPos;
    Quaternion holdRot;
    float trialStart, releasedSince = -1f, nextAt = -1f, lastError = 1f;
    bool[] gripHeld = new bool[2];
    Renderer keyRenderer;
    Vector3 faceDir, rightDir, basePoint;

    static readonly Vector3[] RefPoints = { new(-0.2f, 0.3f, 0f), new(0.2f, 0.3f, 0f), new(0f, -0.15f, 0f) };
    static readonly Color Red = new(1f, 0.25f, 0.2f), Yellow = new(1f, 0.85f, 0.2f), Green = new(0.25f, 1f, 0.35f);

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
        BuildFixtures();
        StartTrial();
    }

    public void End()
    {
        Active = false;
        heldBy = null;
        if (root != null) Destroy(root.gameObject);
        root = null;
        // The course's grab stays off: Unity still sends trigger events to disabled scripts, so MyGrab may hold a
        // reference to a T destroyed here and would throw if enabled again. The original T task isn't used meanwhile.
        grabs.Clear();
    }

    // Call once per frame while Active. Returns true on the frame the station is finished (or skipped).
    public bool Tick()
    {
        if (!Active) return false;
        if (Time.time - beganAt > 1f && (OVRInput.GetDown(OVRInput.Button.One) || OVRInput.GetDown(OVRInput.Button.Three)))
        {
            Status = $"skipped: {Locked} of {Taken} locked";
            End();
            return true;
        }
        if (state == State.Done)
        {
            if (Time.time < nextAt) return false;
            if (Taken >= trials) { End(); return true; }
            StartTrial();
            return false;
        }

        UpdateGrab();
        lastError = AlignError();
        TintTarget(lastError);

        if (state == State.Aligning)
        {
            bool tHeld = heldBy != null && !holdingKey;
            if (lastError < keyThreshold && !tHeld)
            {
                if (releasedSince < 0f) releasedSince = Time.time;
                if (Time.time - releasedSince > 0.3f) UnlockKey();
            }
            else releasedSince = -1f;
            if (state == State.Aligning)
                Status = $"trial {Taken + 1} of {trials}: line up the T (error {lastError * 100f:0} cm, need under {keyThreshold * 100f:0})";
        }
        else if (state == State.KeyReady && holdingKey && Vector3.Distance(KeyTip(), keyhole.position) < lockRadius)
        {
            CompleteTrial();
        }
        return false;
    }

    void StartTrial()
    {
        if (objT != null) Destroy(objT.gameObject);
        if (tgtT != null) Destroy(tgtT.gameObject);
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
        ResetKey();
        state = State.Aligning;
        releasedSince = -1f;
        trialStart = Time.time;
    }

    void UnlockKey()
    {
        state = State.KeyReady;
        keyRenderer.material.color = new Color(1f, 0.8f, 0.2f);
        foreach (Renderer r in key.GetComponentsInChildren<Renderer>()) r.material.color = new Color(1f, 0.8f, 0.2f);
        Buzz(0.6f, 0.15f);
        Status = $"trial {Taken + 1} of {trials}: aligned ({lastError * 100f:0} cm)! Grab the key, put it in the lock";
    }

    void CompleteTrial()
    {
        float seconds = Time.time - trialStart;
        Taken++;
        Locked++;
        SumError += lastError;
        SumTime += seconds;
        TrialDone?.Invoke(Taken, true, lastError, seconds);
        // Click: the key stays in the keyhole and the shackle drops shut.
        heldBy = null;
        holdingKey = false;
        key.position = keyhole.position - faceDir * 0.03f;
        key.rotation = Quaternion.LookRotation(faceDir, Vector3.up);
        shackle.localPosition = new Vector3(0f, 0.07f, 0f);
        Buzz(1f, 0.25f);
        Status = Taken >= trials ? $"LOCKED! all {trials} done, average error {SumError / Taken * 100f:0} cm" : $"LOCKED! ({lastError * 100f:0} cm, {seconds:0} s)";
        state = State.Done;
        nextAt = Time.time + 1.2f;
    }

    // ------------------------------------------------------------------ grabbing (either hand)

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
            if (pressed && heldBy == null)
            {
                bool keyOk = state == State.KeyReady && Vector3.Distance(hand.position, key.position) < grabRadius;
                bool tOk = state == State.Aligning && NearT(hand.position);
                if (keyOk || tOk)
                {
                    heldBy = hand;
                    holdingKey = keyOk;
                    Transform held = keyOk ? key : objT;
                    holdPos = Quaternion.Inverse(hand.rotation) * (held.position - hand.position);
                    holdRot = Quaternion.Inverse(hand.rotation) * held.rotation;
                    Buzz(0.3f, 0.05f);
                }
            }
            if (released && heldBy == hand) heldBy = null;
        }
        if (heldBy != null)
        {
            Transform held = holdingKey ? key : objT;
            held.SetPositionAndRotation(heldBy.position + heldBy.rotation * holdPos, heldBy.rotation * holdRot);
        }
    }

    bool NearT(Vector3 p)
    {
        foreach (Vector3 r in RefPoints) if (Vector3.Distance(objT.TransformPoint(r), p) < grabRadius) return true;
        return Vector3.Distance(objT.TransformPoint(new Vector3(0f, 0.1f, 0f)), p) < grabRadius;
    }

    // Mean distance of three matching points; the T looks the same after a half-turn about its stem, so the
    // crossbar ends may also match the other way round.
    float AlignError()
    {
        Vector3 o0 = objT.TransformPoint(RefPoints[0]), o1 = objT.TransformPoint(RefPoints[1]), o2 = objT.TransformPoint(RefPoints[2]);
        Vector3 t0 = tgtT.TransformPoint(RefPoints[0]), t1 = tgtT.TransformPoint(RefPoints[1]), t2 = tgtT.TransformPoint(RefPoints[2]);
        float stem = Vector3.Distance(o2, t2);
        float same = Vector3.Distance(o0, t0) + Vector3.Distance(o1, t1);
        float swapped = Vector3.Distance(o0, t1) + Vector3.Distance(o1, t0);
        return (Mathf.Min(same, swapped) + stem) / 3f;
    }

    void TintTarget(float error)
    {
        float k = Mathf.Clamp01((error - keyThreshold) / (4f * keyThreshold)); // 0 = good enough, 1 = far off
        Color c = error < keyThreshold ? Green : Color.Lerp(Yellow, Red, k);
        for (int i = 0; i < tgtRenderers.Length; i++)
            if (tgtRenderers[i] != null) tgtRenderers[i].material.color = new Color(c.r, c.g, c.b, tgtBase[i].a);
    }

    Vector3 KeyTip() => key.position + key.forward * 0.07f;

    // ------------------------------------------------------------------ the lock and the key

    void BuildFixtures()
    {
        root = new GameObject("LockKeyStation").transform;
        Color steel = new(0.45f, 0.47f, 0.5f), dark = new(0.08f, 0.08f, 0.09f);
        float eye = head.position.y;
        // Padlock body beside the target, keyhole facing you.
        Vector3 lockPos = basePoint + faceDir * 0.6f - rightDir * 0.42f + Vector3.up * (eye - basePoint.y - 0.45f);
        lockBody = Part(PrimitiveType.Cube, root, lockPos, new Vector3(0.14f, 0.12f, 0.08f), steel).transform;
        lockBody.rotation = Quaternion.LookRotation(faceDir, Vector3.up);
        keyhole = Part(PrimitiveType.Cube, lockBody, Vector3.zero, Vector3.one, dark).transform;
        keyhole.localPosition = new Vector3(0f, -0.1f, -0.52f);
        keyhole.localScale = new Vector3(0.12f, 0.3f, 0.05f);
        shackle = new GameObject("Shackle").transform;
        shackle.SetParent(lockBody, false);
        shackle.localPosition = new Vector3(0f, 0.16f, 0f); // open: raised
        Part(PrimitiveType.Cube, shackle, new Vector3(-0.3f, 0.45f, 0f), new Vector3(0.1f, 0.9f, 0.3f), steel);
        Part(PrimitiveType.Cube, shackle, new Vector3(0.3f, 0.45f, 0f), new Vector3(0.1f, 0.9f, 0.3f), steel);
        Part(PrimitiveType.Cube, shackle, new Vector3(0f, 0.9f, 0f), new Vector3(0.7f, 0.12f, 0.3f), steel);
        // Key stand on your right.
        Vector3 standPos = basePoint + faceDir * 0.35f + rightDir * 0.45f;
        keyStand = Part(PrimitiveType.Cylinder, root, standPos + Vector3.up * ((eye - basePoint.y - 0.75f) / 2f),
                        new Vector3(0.06f, (eye - basePoint.y - 0.75f) / 2f, 0.06f), steel).transform;
        key = new GameObject("Key").transform;
        key.SetParent(root, false);
        keyRenderer = Part(PrimitiveType.Cylinder, key, new Vector3(0f, 0f, -0.04f), new Vector3(0.05f, 0.006f, 0.05f), steel).GetComponent<Renderer>();
        keyRenderer.transform.localRotation = Quaternion.Euler(90f, 0f, 0f); // the ring
        Part(PrimitiveType.Cube, key, new Vector3(0f, 0f, 0.025f), new Vector3(0.012f, 0.012f, 0.09f), steel);  // shaft
        Part(PrimitiveType.Cube, key, new Vector3(0f, -0.012f, 0.055f), new Vector3(0.008f, 0.016f, 0.012f), steel); // teeth
        Part(PrimitiveType.Cube, key, new Vector3(0f, -0.01f, 0.035f), new Vector3(0.008f, 0.012f, 0.01f), steel);
    }

    void ResetKey()
    {
        float eye = head.position.y;
        key.position = basePoint + faceDir * 0.35f + rightDir * 0.45f + Vector3.up * (eye - basePoint.y - 0.72f);
        key.rotation = Quaternion.LookRotation(faceDir, Vector3.up);
        foreach (Renderer r in key.GetComponentsInChildren<Renderer>()) r.material.color = new Color(0.45f, 0.47f, 0.5f); // grey: locked
        shackle.localPosition = new Vector3(0f, 0.16f, 0f);
        holdingKey = false;
        if (heldBy != null) heldBy = null;
    }

    static GameObject FallbackT(Vector3 pos, bool target)
    {
        var t = new GameObject(target ? "TargetT" : "ObjectT");
        t.transform.position = pos;
        Color c = target ? new Color(0.6f, 0.9f, 1f, 0.35f) : new Color(0.9f, 0.5f, 0.2f);
        Part(PrimitiveType.Cube, t.transform, Vector3.zero, new Vector3(0.1f, 0.3f, 0.1f), c);
        Part(PrimitiveType.Cube, t.transform, new Vector3(0f, 0.3f, 0f), new Vector3(0.4f, 0.1f, 0.1f), c);
        return t;
    }

    static GameObject Part(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Color c)
    {
        var go = GameObject.CreatePrimitive(type);
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().material.color = c;
        return go;
    }

    void Buzz(float amp, float seconds)
    {
        OVRInput.SetControllerVibration(1f, amp, OVRInput.Controller.Touch);
        Invoke(nameof(StopBuzz), seconds);
    }

    void StopBuzz() => OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.Touch);
}
