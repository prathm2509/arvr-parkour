using System;
using UnityEngine;

// Station task: shoot baskets (replaces the sandbox's 5-trial T-alignment while LocomotionTechnique.useHoopTask is on).
// When you enter a station zone, a hoop appears in front of you (rim 2.6 m high, a little lower than a real one)
// and a ball sits in your dumbbell hand (the dumbbell is hidden meanwhile). Hold GRIP, swing, let go to throw.
// Each shot is scored made or missed, with its error in metres:
//   - if the ball came down through the rim's height near the hoop: how far its centre was from the rim's centre
//     (a make is under the rim radius);
//   - otherwise: the closest the ball came to the rim's centre.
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
    [Tooltip("Throws in VR tend to come out weak; the hand's release speed is scaled by this.")]
    public float throwBoost = 1.25f;
    [Tooltip("Letting go of the grip slower than this (m/s) doesn't throw; the ball stays in your hand.")]
    public float minThrowSpeed = 1.0f;

    public bool Active { get; private set; }
    public string Status { get; private set; } = "";
    public int Made { get; private set; }
    public int Taken { get; private set; }
    public float SumError { get; private set; }
    public float SumTime { get; private set; }
    public event Action<int, bool, float, float> ShotScored; // shot number, made, error (m), seconds

    Transform rig, head, hand;
    OVRInput.Controller ctrl;
    GameObject hoopRoot;
    Transform rimCenter;
    Rigidbody ball;
    bool ballInHand, gripHeld, inFlight, crossed;
    float shotStart, flightStart, minDist, crossDist, nextBallAt = -1f, finishAt = -1f, groundY;
    Vector3 prevBallPos;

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
        face = face.sqrMagnitude > 1e-4f ? face.normalized : Vector3.forward;
        groundY = feet.y;
        BuildHoop(feet + face * hoopDistance, face);
        BuildBall();
        Made = 0; Taken = 0; SumError = 0f; SumTime = 0f;
        finishAt = -1f;
        Active = true;
        PutBallInHand();
        Status = $"hold GRIP, swing, let go   (shot 1 of {shots}, X skips)";
    }

    // Removes the hoop and the ball.
    public void End()
    {
        Active = false;
        inFlight = false;
        ballInHand = false;
        gripHeld = false;
        if (hoopRoot != null) Destroy(hoopRoot);
        if (ball != null) Destroy(ball.gameObject);
        hoopRoot = null;
        ball = null;
    }

    // Call once per frame while Active. Returns true on the frame the station is finished (or skipped).
    public bool Tick()
    {
        if (!Active) return false;

        if (OVRInput.GetDown(OVRInput.Button.One) || OVRInput.GetDown(OVRInput.Button.Three))
        {
            Status = $"skipped: {Made} of {Taken} made";
            End();
            return true;
        }

        if (finishAt > 0f)
        {
            if (Time.time < finishAt) return false;
            End();
            return true;
        }

        if (!ballInHand && !inFlight && nextBallAt > 0f && Time.time >= nextBallAt) PutBallInHand();

        if (ballInHand && hand != null)
        {
            // The ball sits in your palm and follows your hand until you throw it.
            ball.transform.position = hand.position + hand.rotation * new Vector3(0f, -0.03f, 0.08f);
            float g = OVRInput.Get(OVRInput.Axis1D.PrimaryHandTrigger, ctrl);
            bool gripNow = gripHeld ? g > 0.4f : g > 0.7f;
            if (gripHeld && !gripNow)
            {
                Vector3 v = rig.TransformDirection(OVRInput.GetLocalControllerVelocity(ctrl)) * throwBoost;
                if (v.magnitude >= minThrowSpeed) Throw(v);
            }
            gripHeld = gripNow;
        }

        if (inFlight) TrackShot();
        return false;
    }

    void PutBallInHand()
    {
        ball.isKinematic = true;
        ball.gameObject.SetActive(true);
        ballInHand = true;
        gripHeld = false;
        nextBallAt = -1f;
        shotStart = Time.time;
    }

    void Throw(Vector3 v)
    {
        ballInHand = false;
        ball.isKinematic = false;
        ball.linearVelocity = v;
        ball.angularVelocity = Vector3.zero;
        inFlight = true;
        crossed = false;
        flightStart = Time.time;
        minDist = float.MaxValue;
        prevBallPos = ball.position;
        OVRInput.SetControllerVibration(1f, 0.3f, ctrl);
        Invoke(nameof(StopBuzz), 0.06f);
    }

    void TrackShot()
    {
        Vector3 p = ball.position;
        Vector3 c = rimCenter.position;
        minDist = Mathf.Min(minDist, Vector3.Distance(p, c));

        // Did the ball's centre come down through the rim's height, near the hoop?
        if (!crossed && prevBallPos.y > c.y && p.y <= c.y)
        {
            float t = (prevBallPos.y - c.y) / Mathf.Max(1e-5f, prevBallPos.y - p.y);
            Vector3 x = Vector3.Lerp(prevBallPos, p, t);
            float d = new Vector2(x.x - c.x, x.z - c.z).magnitude;
            if (d < rimRadius + 0.6f) { crossed = true; crossDist = d; }
        }
        prevBallPos = p;

        bool over = crossed || p.y < groundY + ballRadius + 0.05f || Time.time - flightStart > 4f;
        if (over) Score();
    }

    void Score()
    {
        inFlight = false;
        Taken++;
        bool made = crossed && crossDist < rimRadius;
        if (made) Made++;
        float error = crossed ? crossDist : minDist;
        float seconds = Time.time - shotStart;
        SumError += error;
        SumTime += seconds;
        ShotScored?.Invoke(Taken, made, error, seconds);

        OVRInput.SetControllerVibration(1f, made ? 0.8f : 0.2f, ctrl);
        Invoke(nameof(StopBuzz), made ? 0.25f : 0.08f);

        string result = made ? "SCORE!" : $"miss by {error:0.00} m";
        if (Taken >= shots)
        {
            Status = $"{result}   done: {Made} of {Taken} made";
            finishAt = Time.time + 2f;
        }
        else
        {
            Status = $"{result}   (shot {Taken + 1} of {shots}, X skips)";
            nextBallAt = Time.time + 1.2f;
        }
    }

    void StopBuzz() => OVRInput.SetControllerVibration(0f, 0f, ctrl);

    // ------------------------------------------------------------------ building

    void BuildHoop(Vector3 basePoint, Vector3 face)
    {
        hoopRoot = new GameObject("BasketballHoop");
        hoopRoot.transform.SetPositionAndRotation(basePoint, Quaternion.LookRotation(face, Vector3.up)); // +z = away from you
        Transform r = hoopRoot.transform;
        Color orange = new(1f, 0.45f, 0.05f), white = new(0.95f, 0.95f, 0.95f), red = new(0.85f, 0.15f, 0.1f), grey = new(0.35f, 0.36f, 0.38f);

        rimCenter = new GameObject("RimCentre").transform;
        rimCenter.SetParent(r, false);
        rimCenter.localPosition = new Vector3(0f, rimHeight, 0f);

        // The rim: a ring of small spheres that the ball can bounce off.
        const int n = 20;
        for (int i = 0; i < n; i++)
        {
            float a = i * Mathf.PI * 2f / n;
            Part(PrimitiveType.Sphere, r, new Vector3(Mathf.Cos(a) * rimRadius, rimHeight, Mathf.Sin(a) * rimRadius),
                 Vector3.one * 0.04f, orange, keepCollider: true);
        }
        // Backboard (solid) with its red square, and the pole.
        float back = rimRadius + 0.16f;
        Part(PrimitiveType.Cube, r, new Vector3(0f, rimHeight + 0.3f, back), new Vector3(1.6f, 1.0f, 0.04f), white, keepCollider: true);
        Part(PrimitiveType.Cube, r, new Vector3(0f, rimHeight + 0.18f, back - 0.025f), new Vector3(0.6f, 0.45f, 0.01f), red);
        Part(PrimitiveType.Cube, r, new Vector3(0f, rimHeight + 0.18f, back - 0.03f), new Vector3(0.52f, 0.37f, 0.01f), white);
        float poleTop = rimHeight + 0.8f;
        Part(PrimitiveType.Cylinder, r, new Vector3(0f, poleTop / 2f, back + 0.4f), new Vector3(0.12f, poleTop / 2f, 0.12f), grey);
        Part(PrimitiveType.Cube, r, new Vector3(0f, rimHeight + 0.3f, back + 0.2f), new Vector3(0.1f, 0.1f, 0.4f), grey);
        // A simple net: a short see-through cone of lines under the rim.
        for (int i = 0; i < 8; i++)
        {
            float a = i * Mathf.PI * 2f / 8;
            var line = new GameObject("Net").AddComponent<LineRenderer>();
            line.transform.SetParent(r, false);
            line.useWorldSpace = false;
            line.positionCount = 2;
            line.SetPosition(0, new Vector3(Mathf.Cos(a) * rimRadius, rimHeight, Mathf.Sin(a) * rimRadius));
            line.SetPosition(1, new Vector3(Mathf.Cos(a) * rimRadius * 0.6f, rimHeight - 0.4f, Mathf.Sin(a) * rimRadius * 0.6f));
            line.widthMultiplier = 0.01f;
            line.material = new Material(Shader.Find("Sprites/Default"));
            line.startColor = line.endColor = new Color(1f, 1f, 1f, 0.8f);
        }
    }

    void BuildBall()
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = "Basketball";
        go.transform.localScale = Vector3.one * (ballRadius * 2f);
        go.GetComponent<Renderer>().material.color = new Color(0.95f, 0.45f, 0.1f);
        var col = go.GetComponent<SphereCollider>();
        col.material = new PhysicsMaterial("Ball") { bounciness = 0.6f, bounceCombine = PhysicsMaterialCombine.Maximum, dynamicFriction = 0.4f };
        ball = go.AddComponent<Rigidbody>();
        ball.mass = 0.6f;
        ball.linearDamping = 0.05f;
        ball.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic; // don't pass through the rim at speed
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
