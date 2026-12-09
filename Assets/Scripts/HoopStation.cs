using System;
using System.Collections.Generic;
using UnityEngine;

// Station task: basketball, arcade style (replaces the sandbox's 5-trial T task while LocomotionTechnique.useHoopTask is on).
// Raw physics throwing was too hard in VR (test 4: 6 of 6 shots landed about 3 m from the hoop), so the shot is judged
// like a sports game, and a matching shot is played:
//   1. A ball floats in front of you. Reach it and squeeze GRIP to pick it up.
//   2. Swing toward the hoop. The ball is a shot meter: it turns GREEN while your hand speed is in the sweet spot,
//      RED when you're throwing too hard.
//   3. Let go. Aim (left/right of the hoop) and power (hand speed vs the sweet spot: short/long) give the error,
//      in metres at the rim. Under makeRadius = in (a swish when very close); a bit more = it rattles out;
//      more = an airball, short or long. The ball then flies that shot, and you're told what to fix.
// After `shots` shots the hoop disappears and you can move on. X (or A) skips the rest.
// LocomotionTechnique adds this component automatically and drives it.
public class HoopStation : MonoBehaviour
{
    public int shots = 3;
    [Tooltip("Distance (m) from you to the hoop.")]
    public float hoopDistance = 3.5f;
    [Tooltip("Rim height (m) above your floor. A real hoop is 3.05 m.")]
    public float rimHeight = 2.6f;
    public float rimRadius = 0.23f;
    public float ballRadius = 0.12f;

    [Header("Shot judging")]
    [Tooltip("Hand speed (m/s) at release that gives exactly the right distance.")]
    public float idealSpeed = 4f;
    [Tooltip("The shot meter is green within this fraction of the ideal speed (0.2 = 80% to 120%).")]
    public float sweetSpot = 0.2f;
    [Tooltip("How far long/short (m at the rim) per 100% too much/too little power, per metre of distance.")]
    public float depthPerPower = 0.8f;
    [Tooltip("Error (m at the rim) under which the shot goes in. Generous on purpose: a real rim allows about 0.11 m.")]
    public float makeRadius = 0.2f;
    [Tooltip("Error under which the shot hits the rim and rattles out (above: an airball).")]
    public float rimOutRadius = 0.4f;
    [Tooltip("Letting go slower than this (m/s) doesn't shoot; the ball floats back to its spot.")]
    public float minThrowSpeed = 1.2f;

    public bool Active { get; private set; }
    public string Status { get; private set; } = "";
    public int Made { get; private set; }
    public int Taken { get; private set; }
    public float SumError { get; private set; }
    public float SumTime { get; private set; }
    public float LastReleaseSpeed { get; private set; }
    public float LastAimDegrees { get; private set; }   // + = right of the hoop
    public float LastLateral { get; private set; }      // m at the rim, + = right
    public float LastDepth { get; private set; }        // m at the rim, + = long
    public event Action<int, bool, float, float> ShotScored; // shot number, made, error (m), seconds

    enum State { Floating, Held, Flying, Settling, Done }
    State state;
    Transform rig, head, hand;
    OVRInput.Controller ctrl;
    GameObject hoopRoot;
    Transform rimCenter, net;
    Rigidbody ball;
    Renderer ballRenderer;
    Vector3 floatSpot, faceDir, rightDir, flightFrom, flightTo, lastFlightPos;
    float stateTime, shotStart, flightDur, apex, nextAt = -1f, groundY;
    bool gripHeld, made, rimOut;
    readonly List<(float t, Vector3 v)> speedSamples = new();
    static readonly Color BallOrange = new(0.95f, 0.45f, 0.1f), Green = new(0.2f, 0.9f, 0.3f), Red = new(0.95f, 0.15f, 0.1f);

    public void Init(Transform rigRoot, Transform headTransform)
    {
        rig = rigRoot;
        head = headTransform;
    }

    public void SetHand(Transform stoneHand, OVRInput.Controller controller)
    {
        hand = stoneHand;
        ctrl = controller;
    }

    // feet: where you stand; face: the horizontal direction you face.
    public void Begin(Vector3 feet, Vector3 face, Transform stoneHand, OVRInput.Controller controller)
    {
        End();
        SetHand(stoneHand, controller);
        face.y = 0f;
        faceDir = face.sqrMagnitude > 1e-4f ? face.normalized : Vector3.forward;
        rightDir = Vector3.Cross(Vector3.up, faceDir);
        groundY = feet.y;
        BuildHoop(feet + faceDir * hoopDistance);
        BuildBall();
        Made = 0; Taken = 0; SumError = 0f; SumTime = 0f;
        Active = true;
        SpawnBall();
    }

    public void End()
    {
        Active = false;
        if (hoopRoot != null) Destroy(hoopRoot);
        if (ball != null) Destroy(ball.gameObject);
        hoopRoot = null;
        ball = null;
    }

    // Call once per frame while Active. Returns true on the frame the station is finished (or skipped).
    public bool Tick()
    {
        if (!Active) return false;
        float dt = Time.deltaTime;
        stateTime += dt;

        if (OVRInput.GetDown(OVRInput.Button.One) || OVRInput.GetDown(OVRInput.Button.Three))
        {
            Status = $"skipped: {Made} of {Taken} made";
            End();
            return true;
        }

        float g = OVRInput.Get(OVRInput.Axis1D.PrimaryHandTrigger, ctrl);
        bool gripNow = gripHeld ? g > 0.4f : g > 0.7f;
        bool pressed = gripNow && !gripHeld, released = !gripNow && gripHeld;
        gripHeld = gripNow;

        switch (state)
        {
            case State.Floating:
                ball.transform.position = floatSpot + Vector3.up * (0.03f * Mathf.Sin(stateTime * 3f));
                if (pressed && hand != null && Vector3.Distance(hand.position, ball.position) < 0.3f)
                {
                    state = State.Held;
                    stateTime = 0f;
                    speedSamples.Clear();
                    Status = "swing toward the hoop and let go (green = right power)";
                }
                break;

            case State.Held:
                ball.transform.position = hand.position + hand.rotation * new Vector3(0f, -0.03f, 0.08f);
                Vector3 v = rig.TransformDirection(OVRInput.GetLocalControllerVelocity(ctrl));
                speedSamples.Add((Time.time, v));
                while (speedSamples.Count > 0 && speedSamples[0].t < Time.time - 0.12f) speedSamples.RemoveAt(0);
                // Shot meter: the ball's colour follows your hand speed.
                float ratio = v.magnitude / idealSpeed;
                ballRenderer.material.color = ratio > 1f + sweetSpot ? Red
                    : ratio >= 1f - sweetSpot ? Green
                    : Color.Lerp(BallOrange, Green, Mathf.Clamp01(ratio / (1f - sweetSpot)) * 0.5f);
                if (released) Release();
                break;

            case State.Flying:
                FlyShot(dt);
                break;

            case State.Settling:
                if (Time.time >= nextAt)
                {
                    if (Taken >= shots) { End(); return true; }
                    SpawnBall();
                }
                break;
        }
        return false;
    }

    void SpawnBall()
    {
        // Float the ball in front of your chest, a little toward your ball hand.
        Vector3 headPos = head.position;
        float side = hand != null ? Mathf.Sign(Vector3.Dot(hand.position - headPos, rightDir)) : 1f;
        floatSpot = new Vector3(headPos.x, headPos.y - 0.35f, headPos.z) + faceDir * 0.4f + rightDir * (0.15f * side);
        ball.isKinematic = true;
        ball.transform.position = floatSpot;
        ballRenderer.material.color = BallOrange;
        state = State.Floating;
        stateTime = 0f;
        shotStart = Time.time;
        gripHeld = OVRInput.Get(OVRInput.Axis1D.PrimaryHandTrigger, ctrl) > 0.5f; // a grip still held from rowing must be let go first
        Status = $"pick up the ball (GRIP)   shot {Taken + 1} of {shots}, X skips";
    }

    void Release()
    {
        // The fastest hand velocity in the last ~0.1 s (the moment of the flick), not the slowing-down release frame.
        Vector3 best = Vector3.zero;
        foreach (var s in speedSamples) if (s.v.sqrMagnitude > best.sqrMagnitude) best = s.v;
        ballRenderer.material.color = BallOrange;
        if (best.magnitude < minThrowSpeed)
        {
            state = State.Floating; // too gentle: put it back
            stateTime = 0f;
            Status = "throw it, don't drop it: swing toward the hoop";
            return;
        }

        // Judge the shot.
        Vector3 from = ball.position;
        Vector3 toRim = rimCenter.position - from; toRim.y = 0f;
        float dist = toRim.magnitude;
        Vector3 flatV = new(best.x, 0f, best.z);
        float aimDeg = flatV.sqrMagnitude > 1e-4f ? Vector3.SignedAngle(toRim, flatV, Vector3.up) : 0f; // + = right
        aimDeg = Mathf.Clamp(aimDeg, -60f, 60f);
        float power = best.magnitude / idealSpeed;
        float lateral = Mathf.Clamp(Mathf.Tan(aimDeg * Mathf.Deg2Rad) * dist, -3f, 3f);
        float depth = Mathf.Clamp((power - 1f) * dist * depthPerPower, -3f, 3f);
        float error = Mathf.Sqrt(lateral * lateral + depth * depth);
        LastReleaseSpeed = best.magnitude; LastAimDegrees = aimDeg; LastLateral = lateral; LastDepth = depth;

        made = error <= makeRadius;
        rimOut = !made && error <= rimOutRadius;
        Vector3 awayDir = toRim.normalized;
        Vector3 rightAtRim = Vector3.Cross(Vector3.up, awayDir);
        Vector3 off = rightAtRim * lateral + awayDir * depth;
        Vector3 offDir = off.sqrMagnitude > 1e-6f ? off.normalized : awayDir;
        // Where the ball comes down: inside the rim for a make (so it visibly drops through), on the rim's edge for a
        // rattle-out, at the real offset for an airball.
        flightTo = made ? rimCenter.position + off * 0.5f
                 : rimOut ? rimCenter.position + offDir * (rimRadius + ballRadius * 0.4f)
                 : rimCenter.position + off;
        flightFrom = from;
        flightDur = Mathf.Clamp(0.55f + dist * 0.12f, 0.8f, 1.4f);
        apex = Mathf.Max(from.y, flightTo.y) + 0.9f + 0.1f * dist;
        lastFlightPos = from;

        Taken++;
        float seconds = Time.time - shotStart;
        if (made) Made++;
        SumError += error;
        SumTime += seconds;
        ShotScored?.Invoke(Taken, made, error, seconds);

        string fix = Mathf.Abs(lateral) > Mathf.Abs(depth)
            ? (lateral > 0f ? "aim more left" : "aim more right")
            : (depth > 0f ? "too long: throw softer" : "too short: throw harder");
        Status = made ? (error < makeRadius * 0.5f ? "SWISH!" : "IN!")
               : rimOut ? $"rattled out: {fix}"
               : $"miss by {error:0.00} m: {fix}";
        state = State.Flying;
        stateTime = 0f;
    }

    // The ball flies a smooth arc to flightTo, then plays the ending.
    void FlyShot(float dt)
    {
        float t = Mathf.Clamp01(stateTime / flightDur);
        Vector3 flat = Vector3.Lerp(flightFrom, flightTo, t);
        // Height: a curve through the start (t=0), the apex (around the middle) and the end (t=1).
        float a = flightFrom.y, b = flightTo.y;
        float h = apex - Mathf.Max(a, b);
        float y = Mathf.Lerp(a, b, t) + 4f * (h + Mathf.Abs(a - b) * 0.5f) * t * (1f - t);
        Vector3 p = new(flat.x, y, flat.z);
        Vector3 vel = (p - lastFlightPos) / Mathf.Max(dt, 1e-4f);
        lastFlightPos = p;
        ball.transform.position = p;

        if (t < 1f) return;

        // Arrived: hand the ball to physics for the ending.
        ball.isKinematic = false;
        if (made)
        {
            ball.position = rimCenter.position + (p - rimCenter.position) * 0.3f; // centred, dropping through the net
            ball.linearVelocity = Vector3.down * 3f;
            if (net != null) net.localScale = new Vector3(1f, 1.25f, 1f); // the net stretches as the ball drops
            Buzz(0.8f, 0.25f);
            Invoke(nameof(ResetNet), 0.3f);
        }
        else if (rimOut)
        {
            Vector3 outward = p - rimCenter.position; outward.y = 0f;
            ball.linearVelocity = outward.normalized * 2f + Vector3.up * 2.2f; // pops off the rim
            Buzz(0.4f, 0.08f);
        }
        else
        {
            ball.linearVelocity = vel; // keeps flying: into the backboard or down to the floor
            Buzz(0.15f, 0.05f);
        }
        state = State.Settling;
        nextAt = Time.time + 1.8f;
    }

    void ResetNet() { if (net != null) net.localScale = Vector3.one; }

    void Buzz(float amp, float seconds)
    {
        OVRInput.SetControllerVibration(1f, amp, ctrl);
        Invoke(nameof(StopBuzz), seconds);
    }

    void StopBuzz() => OVRInput.SetControllerVibration(0f, 0f, ctrl);

    // ------------------------------------------------------------------ building

    void BuildHoop(Vector3 basePoint)
    {
        hoopRoot = new GameObject("BasketballHoop");
        hoopRoot.transform.SetPositionAndRotation(basePoint, Quaternion.LookRotation(faceDir, Vector3.up)); // +z = away from you
        Transform r = hoopRoot.transform;
        Color orange = new(1f, 0.45f, 0.05f), white = new(0.95f, 0.95f, 0.95f), red = new(0.85f, 0.15f, 0.1f), grey = new(0.35f, 0.36f, 0.38f);

        rimCenter = new GameObject("RimCentre").transform;
        rimCenter.SetParent(r, false);
        rimCenter.localPosition = new Vector3(0f, rimHeight, 0f);

        const int n = 24; // the rim: a ring of small spheres the ball can bounce off
        for (int i = 0; i < n; i++)
        {
            float a = i * Mathf.PI * 2f / n;
            Part(PrimitiveType.Sphere, r, new Vector3(Mathf.Cos(a) * rimRadius, rimHeight, Mathf.Sin(a) * rimRadius),
                 Vector3.one * 0.035f, orange, keepCollider: true);
        }
        float back = rimRadius + 0.16f;
        Part(PrimitiveType.Cube, r, new Vector3(0f, rimHeight + 0.3f, back), new Vector3(1.6f, 1.0f, 0.04f), white, keepCollider: true);
        Part(PrimitiveType.Cube, r, new Vector3(0f, rimHeight + 0.18f, back - 0.025f), new Vector3(0.6f, 0.45f, 0.01f), red);
        Part(PrimitiveType.Cube, r, new Vector3(0f, rimHeight + 0.18f, back - 0.03f), new Vector3(0.52f, 0.37f, 0.01f), white);
        float poleTop = rimHeight + 0.8f;
        Part(PrimitiveType.Cylinder, r, new Vector3(0f, poleTop / 2f, back + 0.4f), new Vector3(0.12f, poleTop / 2f, 0.12f), grey);
        Part(PrimitiveType.Cube, r, new Vector3(0f, rimHeight + 0.3f, back + 0.2f), new Vector3(0.1f, 0.1f, 0.4f), grey);

        // Net: lines from the rim down to a narrower ring, under a pivot at the rim so it can stretch.
        net = new GameObject("Net").transform;
        net.SetParent(r, false);
        net.localPosition = new Vector3(0f, rimHeight, 0f);
        Material netMat = new(Shader.Find("Sprites/Default"));
        for (int i = 0; i < 12; i++)
        {
            float a = i * Mathf.PI * 2f / 12;
            var line = new GameObject("NetCord").AddComponent<LineRenderer>();
            line.transform.SetParent(net, false);
            line.useWorldSpace = false;
            line.positionCount = 2;
            line.SetPosition(0, new Vector3(Mathf.Cos(a) * rimRadius, 0f, Mathf.Sin(a) * rimRadius));
            line.SetPosition(1, new Vector3(Mathf.Cos(a + 0.4f) * rimRadius * 0.6f, -0.4f, Mathf.Sin(a + 0.4f) * rimRadius * 0.6f));
            line.widthMultiplier = 0.008f;
            line.material = netMat;
            line.startColor = line.endColor = new Color(1f, 1f, 1f, 0.85f);
        }
    }

    void BuildBall()
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = "Basketball";
        go.transform.localScale = Vector3.one * (ballRadius * 2f);
        ballRenderer = go.GetComponent<Renderer>();
        ballRenderer.material.color = BallOrange;
        var col = go.GetComponent<SphereCollider>();
        col.material = new PhysicsMaterial("Ball") { bounciness = 0.6f, bounceCombine = PhysicsMaterialCombine.Maximum, dynamicFriction = 0.4f };
        ball = go.AddComponent<Rigidbody>();
        ball.mass = 0.6f;
        ball.linearDamping = 0.05f;
        ball.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        ball.interpolation = RigidbodyInterpolation.Interpolate;
        ball.isKinematic = true;
    }

    static void Part(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Color c, bool keepCollider = false)
    {
        var go = GameObject.CreatePrimitive(type);
        if (!keepCollider) Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().material.color = c;
    }
}
