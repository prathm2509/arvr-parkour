using System.Collections.Generic;
using UnityEngine;

// Stone Row with the Curl-Charged Stone (progress demo, December 2026).
//
// Every move works with ONE controller or TWO. With one, it becomes your stone hand.
//   ROW:   hold GRIP and pull your hand(s) to your chest. You glide forward only while you pull.
//          Pull at an angle or turn your body to steer. Two hands = full row, one hand = one-arm row.
//   CURL:  with no button pressed on the stone hand, do a bicep curl. Each curl adds one unit of charge
//          (max 3): the stone grows, glows, sags lower and trails further behind your hand.
//          A charged stone makes every stroke carry you further; those extra metres use the charge up.
//   SLING: hold the stone hand's TRIGGER, pull back, let go. You launch toward your other hand
//          (with one controller: toward the spot where you pressed the trigger). Pull level = low skim,
//          pull downward = high arc. A charged stone throws far (up to 30 m) and is used up;
//          an empty stone gives a free short hop (up to 5 m).
//   A or X while flying = stop and drop.  B or Y = respawn (sandbox).  Thumbstick left/right = snap turn.
//
// You follow the ground (roads, hills, bridges) and fall off edges. Trees and buildings don't block you,
// as with the sandbox's original technique. Your body (the coin-collecting capsule) stands under your head.
public class LocomotionTechnique : MonoBehaviour
{
    public OVRInput.Controller leftController = OVRInput.Controller.LTouch;
    public OVRInput.Controller rightController = OVRInput.Controller.RTouch;
    public GameObject hmd;

    [Header("Hands")]
    [Tooltip("With both controllers on, the stone sits in the right hand (untick for left). With one controller, the stone goes to whichever one is on.")]
    public bool rightHanded = true;

    [Header("Ground")]
    [Tooltip("You can row up steps and slopes this high (m) in one move.")]
    public float stepUp = 0.6f;
    [Tooltip("You stay on the ground when it drops by up to this much (m); a bigger drop makes you fall.")]
    public float snapDown = 0.8f;
    [Tooltip("Ground steeper than this can't be rowed up (the surface normal's height; 0.6 is about 53 degrees).")]
    public float minWalkableNormalY = 0.6f;

    [Header("Slingshot")]
    public float gravity = 9.81f;
    [Tooltip("Reach (m) at a 45 degree launch for charge 0, 1, 2, 3 (in between is blended).")]
    public float[] reachByCurls = { 0f, 7f, 15f, 30f };
    [Tooltip("Below this much charge, the slingshot gives the free hop instead.")]
    public float minLaunchCharge = 0.5f;
    public float maxFreeHop = 5f;
    [Tooltip("Pull length (m) that gives the full free hop with an empty stone.")]
    public float pullForFullHop = 0.5f;
    [Tooltip("With a charged stone, the pull must be at least this long (m) to launch.")]
    public float pullClick = 0.25f;
    public float minAngle = 10f;
    public float maxAngle = 60f;
    [Tooltip("After this many seconds in the air, you stop moving forward and drop.")]
    public float maxFlightTime = 5f;
    [Tooltip("The aim arc is drawn this high above your feet (roughly your body's centre).")]
    public float arcDrawHeight = 1.0f;

    [Header("Comfort")]
    public bool snapTurn = true;
    public float snapTurnAngle = 45f;

    [Header("Debug (read only)")]
    [SerializeField] string mode;
    [SerializeField] bool aiming;
    [SerializeField] bool flying;
    [SerializeField] bool grounded;
    [SerializeField] Vector3 velocity;
    [SerializeField] float flightTime;

    /////////////////////////////////////////////////////////
    // These are for the game mechanism.
    public ParkourCounter parkourCounter;
    public string stage;
    public SelectionTaskMeasure selectionTaskMeasure;

    OVRCameraRig rig;
    StoneCharger stone;
    StoneRow row;
    WorkoutHud hud;
    CapsuleCollider body;
    Transform stoneHand, forkHand;
    OVRInput.Controller stoneCtrl, forkCtrl;
    float switchSince = -1f;
    bool triggerHeld, turnArmed = true, everGrounded;
    bool forkIsAnchor;          // one controller: the fork is the spot where the trigger was pressed
    Vector3 slingAnchorLocal;   // ...stored in rig space
    Vector3 startPosition;
    LineRenderer arcLine, bandLine;
    Transform landingMarker;
    readonly List<float> pullTimes = new();
    readonly List<Vector3> pullSamples = new();
    readonly List<Vector3> arcPoints = new();

    static readonly string[] IgnoredTags = { "coin", "banner", "objectInteractionTask", "selectionTaskStart", "objectT" };

    void Start()
    {
        rig = GetComponent<OVRCameraRig>();
        if (rig == null) rig = GetComponentInChildren<OVRCameraRig>();
        if (rig == null) rig = FindFirstObjectByType<OVRCameraRig>();
        if (rig == null)
        {
            Debug.LogError("Stone Row: no OVRCameraRig found in the scene.");
            enabled = false;
            return;
        }
        if (hmd == null) hmd = rig.centerEyeAnchor.gameObject;
        if (leftController == OVRInput.Controller.None) leftController = OVRInput.Controller.LTouch;
        if (rightController == OVRInput.Controller.None) rightController = OVRInput.Controller.RTouch;

        stoneCtrl = WantedStoneController();
        AssignHands(stoneCtrl);

        stone = GetComponent<StoneCharger>();
        if (stone == null) stone = gameObject.AddComponent<StoneCharger>();
        stone.Init(transform, stoneHand, hmd.transform, stoneCtrl);

        row = GetComponent<StoneRow>();
        if (row == null) row = gameObject.AddComponent<StoneRow>();
        row.Init(transform, hmd.transform, rig.leftHandAnchor, leftController, rig.rightHandAnchor, rightController);

        hud = GetComponent<WorkoutHud>();
        if (hud == null) hud = gameObject.AddComponent<WorkoutHud>();
        hud.Init(stone, row, parkourCounter, hmd.transform);

        // The sandbox's capsule (radius 0.5, height 1.7) is centred on the rig origin, which is the floor,
        // so half of it is underground and it only reaches 0.85 m: on foot it would miss the coins at 2 m.
        // Same size, moved up to span feet to 1.7 m; KeepBodyUnderHead also keeps it under your head.
        body = GetComponent<CapsuleCollider>();

        startPosition = transform.position;
        if (FindGroundBelow(BodyFeet(), 3f, 30f, out RaycastHit g))
        {
            transform.position += Vector3.up * (g.point.y - transform.position.y);
            grounded = everGrounded = true;
        }

        arcLine = MakeLine("AimArc", 0.025f, new Color(1f, 0.85f, 0.3f));
        bandLine = MakeLine("SlingBand", 0.008f, new Color(0.95f, 0.95f, 0.95f));
        landingMarker = GameObject.CreatePrimitive(PrimitiveType.Cylinder).transform;
        landingMarker.name = "LandingMarker";
        Destroy(landingMarker.GetComponent<Collider>());
        landingMarker.localScale = new Vector3(1f, 0.01f, 1f);
        landingMarker.GetComponent<Renderer>().material.color = new Color(1f, 0.55f, 0.1f);
        HideAim();
    }

    void Update()
    {
        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        UpdateStoneHand();

        bool busyWithTask = selectionTaskMeasure != null &&
                            (selectionTaskMeasure.isTaskStart || selectionTaskMeasure.isCountdown);

        // Stone-hand trigger with hysteresis: press above 0.75, release below 0.4.
        float trig = OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, stoneCtrl);
        bool trigNow = triggerHeld ? trig > 0.4f : trig > 0.75f;
        bool pressed = trigNow && !triggerHeld;
        bool released = !trigNow && triggerHeld;
        triggerHeld = trigNow;

        bool moving = false;
        if (flying)
        {
            row.Tick(dt, stone.Charge, stone.Fill, false);
            if (OVRInput.GetDown(OVRInput.Button.One) || OVRInput.GetDown(OVRInput.Button.Three))
            {
                velocity.x = 0f; // stop and drop
                velocity.z = 0f;
                stone.Buzz(0.4f, 0.08f);
            }
            UpdateFlight(dt);
            mode = "flying";
            moving = true;
        }
        else if (busyWithTask)
        {
            if (aiming) CancelAim();
            row.Tick(dt, stone.Charge, stone.Fill, false);
            mode = "station";
        }
        else
        {
            if (pressed && !row.IsPulling) StartAim();
            if (aiming)
            {
                row.Tick(dt, stone.Charge, stone.Fill, false);
                Vector3 pull = CurrentPull();
                pullTimes.Add(Time.time);
                pullSamples.Add(pull);
                while (pullTimes.Count > 0 && pullTimes[0] < Time.time - 0.3f)
                {
                    pullTimes.RemoveAt(0);
                    pullSamples.RemoveAt(0);
                }

                if (released)
                {
                    aiming = false;
                    HideAim();
                    if (TryGetLaunch(PullBeforeRelease(), out Vector3 v, out float reach))
                    {
                        float spent = stone.Charge >= minLaunchCharge ? stone.SpendAll() : 0f;
                        Launch(v);
                        hud.OnLaunch(reach, spent);
                    }
                }
                else
                {
                    DrawAim(pull);
                }
                mode = "aiming";
            }
            else
            {
                Vector3 rowVelocity = row.Tick(dt, stone.Charge, stone.Fill, true);
                MoveOnGround(rowVelocity, dt);
                moving = row.IsPulling;
                mode = flying ? "falling" : (row.IsPulling ? "rowing" : "standing");
            }
        }

        // Curls count only on the ground, with no button held on the stone hand.
        stone.chargingEnabled = !flying && !busyWithTask && !aiming && !triggerHeld && !row.GripHeld(stoneCtrl);

        if (snapTurn && !aiming) SnapTurn();
        KeepBodyUnderHead();
        hud.Tick(dt, mode, moving, stoneHand);

        ////////////////////////////////////////////////////////////////////////////////
        // These are for the game mechanism.
        if (OVRInput.GetDown(OVRInput.Button.Two) || OVRInput.GetDown(OVRInput.Button.Four))
        {
            if (parkourCounter != null && parkourCounter.parkourStart)
            {
                Respawn(parkourCounter.currentRespawnPos);
            }
        }
    }

    // ------------------------------------------------------------------ hands

    // The preferred stone hand, unless only the other controller is switched on.
    OVRInput.Controller WantedStoneController()
    {
        OVRInput.Controller preferred = rightHanded ? rightController : leftController;
        OVRInput.Controller other = rightHanded ? leftController : rightController;
        return !OVRInput.IsControllerConnected(preferred) && OVRInput.IsControllerConnected(other) ? other : preferred;
    }

    // Switch the stone to the other hand only after the change has lasted half a second,
    // so a controller that drops out for a moment doesn't make the stone jump between hands.
    void UpdateStoneHand()
    {
        OVRInput.Controller want = WantedStoneController();
        if (want == stoneCtrl) { switchSince = -1f; return; }
        if (switchSince < 0f) { switchSince = Time.time; return; }
        if (Time.time - switchSince < 0.5f) return;
        switchSince = -1f;
        if (aiming) CancelAim();
        AssignHands(want);
        stone.SetHand(stoneHand, stoneCtrl);
    }

    void AssignHands(OVRInput.Controller stoneController)
    {
        stoneCtrl = stoneController;
        bool left = stoneController == leftController;
        forkCtrl = left ? rightController : leftController;
        stoneHand = left ? rig.leftHandAnchor : rig.rightHandAnchor;
        forkHand = left ? rig.rightHandAnchor : rig.leftHandAnchor;
    }

    static bool IsTracked(OVRInput.Controller c) =>
        OVRInput.IsControllerConnected(c) && OVRInput.GetControllerPositionTracked(c);

    // ------------------------------------------------------------------ body and ground

    // Your feet: under your head, at the rig's floor height (the rig uses floor-level tracking).
    Vector3 BodyFeet()
    {
        Vector3 h = hmd.transform.position;
        return new Vector3(h.x, transform.position.y, h.z);
    }

    void KeepBodyUnderHead()
    {
        if (body == null) return;
        Vector3 h = transform.InverseTransformPoint(hmd.transform.position);
        body.center = new Vector3(h.x, body.height * 0.5f, h.z);
    }

    void MoveOnGround(Vector3 worldVelocity, float dt)
    {
        Vector3 step = new Vector3(worldVelocity.x, 0f, worldVelocity.z) * dt;
        Vector3 feet = BodyFeet();
        Vector3 next = feet + step;

        if (FindGroundBelow(next, stepUp, stepUp + snapDown, out RaycastHit g))
        {
            bool canStand = g.normal.y >= minWalkableNormalY || step.sqrMagnitude < 1e-8f;
            if (canStand)
            {
                transform.position += new Vector3(step.x, g.point.y - feet.y, step.z);
                grounded = everGrounded = true;
                if (step.sqrMagnitude > 0f) stone.Spend(row.AccountMove(step.magnitude, stone.Charge));
            }
            // else: too steep to row up, so stay where you are
        }
        else if (everGrounded)
        {
            // Rowed off an edge: keep your momentum and fall.
            transform.position += step;
            grounded = false;
            flying = true;
            flightTime = 0f;
            velocity = new Vector3(worldVelocity.x, 0f, worldVelocity.z);
            if (step.sqrMagnitude > 0f) stone.Spend(row.AccountMove(step.magnitude, stone.Charge));
        }
        else
        {
            // No ground found since the start: move freely, like the sandbox's original technique.
            transform.position += step;
            if (step.sqrMagnitude > 0f) stone.Spend(row.AccountMove(step.magnitude, stone.Charge));
        }
    }

    // The first walkable-or-not surface below a point, looking from `above` metres higher down to
    // `depth` metres below that start. A thin ray first, then a fatter sphere so seams between road
    // tiles can't let you slip through.
    bool FindGroundBelow(Vector3 point, float above, float depth, out RaycastHit best)
    {
        Vector3 origin = point + Vector3.up * above;
        RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, depth, ~0, QueryTriggerInteraction.Ignore);
        if (Nearest(hits, out best)) return true;
        hits = Physics.SphereCastAll(origin, 0.15f, Vector3.down, depth, ~0, QueryTriggerInteraction.Ignore);
        return Nearest(hits, out best);
    }

    bool Nearest(RaycastHit[] hits, out RaycastHit best)
    {
        best = default;
        float bestDist = float.MaxValue;
        bool found = false;
        foreach (RaycastHit h in hits)
        {
            if (h.distance <= 0f) continue; // a sphere cast that started inside something
            if (h.collider.transform.IsChildOf(transform)) continue;
            if (HasIgnoredTag(h.collider)) continue;
            if (h.distance < bestDist) { bestDist = h.distance; best = h; found = true; }
        }
        return found;
    }

    void Respawn(Vector3 position)
    {
        CancelAim();
        flying = false;
        velocity = Vector3.zero;
        Vector3 offset = BodyFeet() - transform.position; // keep your head where the respawn point is
        transform.position = position - offset;
        if (FindGroundBelow(position, 3f, 30f, out RaycastHit g))
        {
            transform.position += Vector3.up * (g.point.y - transform.position.y);
            grounded = everGrounded = true;
        }
        hud.OnRespawn();
    }

    void SnapTurn()
    {
        float x = 0f;
        foreach (OVRInput.Controller c in new[] { leftController, rightController })
        {
            if (!OVRInput.IsControllerConnected(c)) continue;
            float v = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, c).x;
            if (Mathf.Abs(v) > Mathf.Abs(x)) x = v;
        }
        if (turnArmed && Mathf.Abs(x) > 0.7f)
        {
            transform.RotateAround(hmd.transform.position, Vector3.up, Mathf.Sign(x) * snapTurnAngle);
            turnArmed = false;
        }
        else if (Mathf.Abs(x) < 0.3f)
        {
            turnArmed = true;
        }
    }

    // ------------------------------------------------------------------ slingshot

    void StartAim()
    {
        aiming = true;
        pullTimes.Clear();
        pullSamples.Clear();
        forkIsAnchor = !IsTracked(forkCtrl);
        slingAnchorLocal = transform.InverseTransformPoint(stoneHand.position);
    }

    void CancelAim()
    {
        aiming = false;
        HideAim();
    }

    // The launch goes from the stone hand toward the fork (the other hand, or the anchor point).
    Vector3 CurrentPull()
    {
        Vector3 fork = forkIsAnchor ? transform.TransformPoint(slingAnchorLocal) : forkHand.position;
        return fork - stoneHand.position;
    }

    // Average of the pull from about 0.15 to 0.05 s before release, so the release jerk doesn't spoil the aim.
    Vector3 PullBeforeRelease()
    {
        Vector3 sum = Vector3.zero;
        int n = 0;
        for (int i = 0; i < pullTimes.Count; i++)
        {
            float age = Time.time - pullTimes[i];
            if (age >= 0.05f && age <= 0.15f) { sum += pullSamples[i]; n++; }
        }
        if (n > 0) return sum / n;
        return pullSamples.Count > 0 ? pullSamples[pullSamples.Count - 1] : Vector3.zero;
    }

    bool TryGetLaunch(Vector3 pull, out Vector3 v, out float reach)
    {
        v = Vector3.zero;
        reach = 0f;
        Vector3 flat = new(pull.x, 0f, pull.z);
        if (flat.magnitude < 0.03f) return false;

        float length = pull.magnitude;
        float angle = Mathf.Clamp(Mathf.Atan2(pull.y, flat.magnitude) * Mathf.Rad2Deg, minAngle, maxAngle);

        float c = stone.Charge;
        if (c < minLaunchCharge)
        {
            reach = Mathf.Clamp01(length / pullForFullHop) * maxFreeHop; // short is free
            if (reach < 0.5f) return false;
        }
        else
        {
            if (length < pullClick) return false;                         // far is earned
            reach = SampleReach(c);
        }

        // Projectile: speed^2 = g * reach-at-45-degrees; the chosen angle then sets the real range.
        float speed = Mathf.Sqrt(gravity * reach);
        float a = angle * Mathf.Deg2Rad;
        v = flat.normalized * (speed * Mathf.Cos(a)) + Vector3.up * (speed * Mathf.Sin(a));
        return true;
    }

    float SampleReach(float charge)
    {
        float x = Mathf.Clamp(charge, 0f, reachByCurls.Length - 1);
        int i = Mathf.FloorToInt(x);
        if (i >= reachByCurls.Length - 1) return reachByCurls[reachByCurls.Length - 1];
        return Mathf.Lerp(reachByCurls[i], reachByCurls[i + 1], x - i);
    }

    void Launch(Vector3 v)
    {
        flying = true;
        grounded = false;
        velocity = v;
        flightTime = 0f;
        stone.Buzz(0.8f, 0.15f);
    }

    // The flight is computed at your feet (under your head) and applied to the rig as a shift.
    void UpdateFlight(float dt)
    {
        flightTime += dt;
        if (flightTime > maxFlightTime) { velocity.x = 0f; velocity.z = 0f; }

        Vector3 p0 = BodyFeet();
        velocity += Vector3.down * gravity * dt;
        Vector3 p1 = p0 + velocity * dt;

        if (WorldCast(p0, p1, out RaycastHit hit))
        {
            if (hit.normal.y > 0.5f && velocity.y <= 0f)
            {
                transform.position += hit.point - p0; // landed on walkable ground
                Land();
                return;
            }
            // Hit a wall or underside: lose forward speed and drop.
            velocity.x = 0f;
            velocity.z = 0f;
            if (velocity.y > 0f) velocity.y = 0f;
            return;
        }
        transform.position += p1 - p0;

        if (transform.position.y < -50f) // fell out of the world
        {
            bool started = parkourCounter != null && parkourCounter.parkourStart;
            Respawn(started ? parkourCounter.currentRespawnPos : startPosition);
        }
    }

    void Land()
    {
        flying = false;
        grounded = everGrounded = true;
        velocity = Vector3.zero;
        stone.Buzz(0.5f, 0.1f);
        hud.OnLand();
    }

    // Raycast along one flight step, ignoring our own colliders, triggers, coins, banners and station zones.
    bool WorldCast(Vector3 from, Vector3 to, out RaycastHit best)
    {
        best = default;
        Vector3 start = from + Vector3.up * 0.3f; // start a little above the feet so we don't begin inside the ground
        Vector3 d = to - start;
        float dist = d.magnitude;
        if (dist < 1e-5f) return false;
        return Nearest(Physics.RaycastAll(start, d / dist, dist, ~0, QueryTriggerInteraction.Ignore), out best);
    }

    static bool HasIgnoredTag(Collider c)
    {
        foreach (string tag in IgnoredTags)
            if (c.CompareTag(tag)) return true;
        return false;
    }

    void DrawAim(Vector3 pull)
    {
        bandLine.enabled = true;
        bandLine.SetPosition(0, forkIsAnchor ? transform.TransformPoint(slingAnchorLocal) : forkHand.position);
        bandLine.SetPosition(1, stoneHand.position);

        if (!TryGetLaunch(pull, out Vector3 v, out _))
        {
            arcLine.enabled = false;
            landingMarker.gameObject.SetActive(false);
            return;
        }

        // Simulate the same flight from your feet to draw the path and find the landing spot.
        arcPoints.Clear();
        Vector3 p = BodyFeet();
        Vector3 vel = v;
        Vector3 lift = Vector3.up * arcDrawHeight;
        arcPoints.Add(p + lift);
        bool landed = false;
        Vector3 landPoint = p;
        const float step = 0.03f;
        for (float t = 0f; t < maxFlightTime; t += step)
        {
            vel += Vector3.down * gravity * step;
            Vector3 n = p + vel * step;
            if (vel.y <= 0f && WorldCast(p, n, out RaycastHit hit) && hit.normal.y > 0.5f)
            {
                landPoint = hit.point;
                arcPoints.Add(hit.point + lift);
                landed = true;
                break;
            }
            arcPoints.Add(n + lift);
            p = n;
        }

        arcLine.enabled = true;
        arcLine.positionCount = arcPoints.Count;
        arcLine.SetPositions(arcPoints.ToArray());

        landingMarker.gameObject.SetActive(landed);
        if (landed) landingMarker.position = landPoint + Vector3.up * 0.02f;
    }

    void HideAim()
    {
        if (arcLine) arcLine.enabled = false;
        if (bandLine) bandLine.enabled = false;
        if (landingMarker) landingMarker.gameObject.SetActive(false);
    }

    static LineRenderer MakeLine(string name, float width, Color color)
    {
        LineRenderer line = new GameObject(name).AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.widthMultiplier = width;
        line.positionCount = 2;
        line.material = new Material(Shader.Find("Sprites/Default"));
        line.startColor = color;
        line.endColor = color;
        line.numCapVertices = 2;
        return line;
    }

    void OnTriggerEnter(Collider other)
    {

        // These are for the game mechanism.
        if (other.CompareTag("banner"))
        {
            stage = other.gameObject.name;
            parkourCounter.isStageChange = true;
            if (hud != null) hud.OnBanner(stage);
        }
        else if (other.CompareTag("objectInteractionTask"))
        {
            selectionTaskMeasure.isTaskStart = true;
            selectionTaskMeasure.scoreText.text = "";
            selectionTaskMeasure.partSumErr = 0f;
            selectionTaskMeasure.partSumTime = 0f;
            // rotation: facing the user's entering direction
            float tempValueY = other.transform.position.y > 0 ? 12 : 0;
            Vector3 tmpTarget = new(hmd.transform.position.x, tempValueY, hmd.transform.position.z);
            selectionTaskMeasure.taskUI.transform.LookAt(tmpTarget);
            selectionTaskMeasure.taskUI.transform.Rotate(new Vector3(0, 180f, 0));
            selectionTaskMeasure.taskStartPanel.SetActive(true);
        }
        else if (other.CompareTag("coin"))
        {
            parkourCounter.coinCount += 1;
            GetComponent<AudioSource>().Play();
            other.gameObject.SetActive(false);
            if (hud != null) hud.OnCoin();
        }
        // These are for the game mechanism.
    }
}
