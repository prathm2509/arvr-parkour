using System.Collections.Generic;
using UnityEngine;

// Curl-Charged Stone — DEMO version.
//
// How to play (right-handed default; tick off "Right Handed" to mirror):
//   1. CHARGE: curl the stone hand (right) like a dumbbell. Each curl = one buzz, stone grows and glows (max 3).
//   2. AIM:    hold the right GRIP and pull your right hand back from your left hand (the slingshot fork).
//              You launch toward where your left hand is. Pull level = low skim, pull downward = high arc.
//              A dotted arc and an orange disc show where you'll land.
//   3. LAUNCH: release the grip. You fly the arc and collect the coins you pass through.
//   With an empty stone, the pull length sets a free short hop (0-5 m).
//   A or X while flying = stop and drop. B or Y = respawn (sandbox default).
//
// Demo simplifications (see ideas/curl_charged_stone_spec.md for the full design):
//   your view rides along with the body (no eyes-stay-behind yet), energy is counted in whole curls,
//   no station lock, no logging.
public class LocomotionTechnique : MonoBehaviour
{
    public OVRInput.Controller leftController;
    public OVRInput.Controller rightController;
    public GameObject hmd;

    [Header("Curl-Charged Stone")]
    [Tooltip("Right-handed: the stone and the pull are in the right hand, the slingshot fork in the left.")]
    public bool rightHanded = true;
    public float gravity = 9.81f;
    [Tooltip("Reach (m) at a 45 degree launch for 0, 1, 2, 3 curls. Index 0 is unused: an empty stone gives the free hop.")]
    public float[] reachByCurls = { 0f, 7f, 15f, 30f };
    public float maxFreeHop = 5f;
    [Tooltip("Hand-to-hand distance (m) that gives the full free hop with an empty stone.")]
    public float pullForFullHop = 0.5f;
    [Tooltip("With a charged stone, the hands must be at least this far apart (m) to launch.")]
    public float pullClick = 0.25f;
    public float minAngle = 10f;
    public float maxAngle = 60f;
    [Tooltip("After this many seconds in the air, the body stops moving forward and drops.")]
    public float maxFlightTime = 5f;
    [Tooltip("The aim arc is drawn this high above your feet (roughly your body's centre).")]
    public float arcDrawHeight = 1.0f;

    [Header("Debug (read only)")]
    [SerializeField] bool aiming;
    [SerializeField] bool flying;
    [SerializeField] Vector3 velocity;
    [SerializeField] float flightTime;

    /////////////////////////////////////////////////////////
    // These are for the game mechanism.
    public ParkourCounter parkourCounter;
    public string stage;
    public SelectionTaskMeasure selectionTaskMeasure;

    StoneCharger stone;
    Transform stoneHand, forkHand;
    OVRInput.Controller stoneCtrl;
    LineRenderer arcLine, bandLine;
    Transform landingMarker;
    bool gripHeld;
    readonly List<float> pullTimes = new();
    readonly List<Vector3> pullSamples = new();
    readonly List<Vector3> arcPoints = new();

    static readonly string[] IgnoredTags = { "coin", "banner", "objectInteractionTask", "selectionTaskStart", "objectT" };

    void Start()
    {
        OVRCameraRig rig = GetComponent<OVRCameraRig>();
        if (rig == null) rig = GetComponentInChildren<OVRCameraRig>();
        if (rig == null) rig = FindFirstObjectByType<OVRCameraRig>();
        if (rig == null)
        {
            Debug.LogError("Curl-Charged Stone: no OVRCameraRig found in the scene.");
            enabled = false;
            return;
        }
        if (hmd == null) hmd = rig.centerEyeAnchor.gameObject;

        stoneHand = rightHanded ? rig.rightHandAnchor : rig.leftHandAnchor;
        forkHand = rightHanded ? rig.leftHandAnchor : rig.rightHandAnchor;
        stoneCtrl = rightHanded ? rightController : leftController;

        stone = GetComponent<StoneCharger>();
        if (stone == null) stone = gameObject.AddComponent<StoneCharger>();
        stone.Init(transform, stoneHand, hmd.transform, stoneCtrl);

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
        bool busyWithTask = selectionTaskMeasure != null &&
                            (selectionTaskMeasure.isTaskStart || selectionTaskMeasure.isCountdown);

        // Grip with hysteresis: press above 0.8, release below 0.5.
        float grip = OVRInput.Get(OVRInput.Axis1D.PrimaryHandTrigger, stoneCtrl);
        bool gripNow = gripHeld ? grip > 0.5f : grip > 0.8f;
        bool pressed = gripNow && !gripHeld;
        bool released = !gripNow && gripHeld;
        gripHeld = gripNow;

        if (flying)
        {
            if (OVRInput.GetDown(OVRInput.Button.One) || OVRInput.GetDown(OVRInput.Button.Three))
            {
                velocity.x = 0f; // stop and drop
                velocity.z = 0f;
                stone.Buzz(0.4f, 0.08f);
            }
            UpdateFlight(Mathf.Min(Time.deltaTime, 0.05f));
        }
        else if (!busyWithTask)
        {
            if (pressed)
            {
                aiming = true;
                pullTimes.Clear();
                pullSamples.Clear();
            }
            if (aiming)
            {
                Vector3 pull = forkHand.position - stoneHand.position; // launch goes this way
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
                    if (TryGetLaunch(PullBeforeRelease(), out Vector3 v)) Launch(v);
                }
                else
                {
                    DrawAim(pull);
                }
            }
        }
        else if (aiming)
        {
            aiming = false;
            HideAim();
        }

        stone.chargingEnabled = !aiming && !flying && !busyWithTask;

        ////////////////////////////////////////////////////////////////////////////////
        // These are for the game mechanism.
        if (OVRInput.Get(OVRInput.Button.Two) || OVRInput.Get(OVRInput.Button.Four))
        {
            if (parkourCounter.parkourStart)
            {
                transform.position = parkourCounter.currentRespawnPos;
                flying = false;
                velocity = Vector3.zero;
            }
        }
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

    bool TryGetLaunch(Vector3 pull, out Vector3 v)
    {
        v = Vector3.zero;
        Vector3 flat = new(pull.x, 0f, pull.z);
        if (flat.magnitude < 0.03f) return false;

        float length = pull.magnitude;
        float angle = Mathf.Clamp(Mathf.Atan2(pull.y, flat.magnitude) * Mathf.Rad2Deg, minAngle, maxAngle);

        float reach;
        int c = stone.Curls;
        if (c == 0)
        {
            reach = Mathf.Clamp01(length / pullForFullHop) * maxFreeHop; // short is free
            if (reach < 0.5f) return false;
        }
        else
        {
            if (length < pullClick) return false;                         // far is earned
            reach = reachByCurls[Mathf.Min(c, reachByCurls.Length - 1)];
        }

        // Projectile: speed^2 = g * reach-at-45-degrees; the chosen angle then sets the real range.
        float speed = Mathf.Sqrt(gravity * reach);
        float a = angle * Mathf.Deg2Rad;
        v = flat.normalized * (speed * Mathf.Cos(a)) + Vector3.up * (speed * Mathf.Sin(a));
        return true;
    }

    void Launch(Vector3 v)
    {
        flying = true;
        velocity = v;
        flightTime = 0f;
        stone.Buzz(0.8f, 0.15f);
    }

    void UpdateFlight(float dt)
    {
        flightTime += dt;
        if (flightTime > maxFlightTime) { velocity.x = 0f; velocity.z = 0f; }

        Vector3 p0 = transform.position;
        velocity += Vector3.down * gravity * dt;
        Vector3 p1 = p0 + velocity * dt;

        if (WorldCast(p0, p1, out RaycastHit hit))
        {
            if (hit.normal.y > 0.5f && velocity.y <= 0f)
            {
                transform.position = hit.point; // landed on walkable ground
                Land();
                return;
            }
            // Hit a wall or underside: lose forward speed and drop.
            velocity.x = 0f;
            velocity.z = 0f;
            if (velocity.y > 0f) velocity.y = 0f;
            return;
        }
        transform.position = p1;

        if (transform.position.y < -50f && parkourCounter != null) // fell out of the world
        {
            transform.position = parkourCounter.parkourStart ? parkourCounter.currentRespawnPos : p0;
            Land();
        }
    }

    void Land()
    {
        flying = false;
        velocity = Vector3.zero;
        stone.ResetCharge();
        stone.Buzz(0.5f, 0.1f);
    }

    // Raycast along one flight step, ignoring our own colliders, triggers, coins, banners and station zones.
    bool WorldCast(Vector3 from, Vector3 to, out RaycastHit best)
    {
        best = default;
        Vector3 start = from + Vector3.up * 0.3f; // start a little above the feet so we don't begin inside the ground
        Vector3 d = to - start;
        float dist = d.magnitude;
        if (dist < 1e-5f) return false;

        RaycastHit[] hits = Physics.RaycastAll(start, d / dist, dist, ~0, QueryTriggerInteraction.Ignore);
        float bestDist = float.MaxValue;
        bool found = false;
        foreach (RaycastHit h in hits)
        {
            if (h.collider.transform.IsChildOf(transform)) continue;
            if (HasIgnoredTag(h.collider)) continue;
            if (h.distance < bestDist) { bestDist = h.distance; best = h; found = true; }
        }
        return found;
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
        bandLine.SetPosition(0, forkHand.position);
        bandLine.SetPosition(1, stoneHand.position);

        if (!TryGetLaunch(pull, out Vector3 v))
        {
            arcLine.enabled = false;
            landingMarker.gameObject.SetActive(false);
            return;
        }

        // Simulate the same flight to draw the path and find the landing spot.
        arcPoints.Clear();
        Vector3 p = transform.position;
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
        }
        // These are for the game mechanism.
    }
}
