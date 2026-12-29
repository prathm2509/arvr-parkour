using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// The main script's third part: everything that takes you off the ground. Two ways to jump: squats and a real jump
// (UpdateSquatJump), or curls and the slingshot (StartAim, UpdateAim). Then the flight and the landing.
public partial class LocomotionTechnique
{
    [Header("Slingshot and flight")]
    [Tooltip("Gravity in flight (m/s^2). Launch speeds follow it, so the arcs keep their shape and are only flown slower. With "
           + "9.81 a full launch reached 12.5 m/s and test 14 ended 'very motion sick'; at 4 it is about 7.7 m/s.")]
    public float gravity = 4f;
    [Tooltip("Reach (m) at a 45 degree launch for curl charge 0, 1, 2, 3 (3 = a full set with 5 kg). Squats: ObstacleRules.SquatReach.")]
    public float[] reachByCurls = { 0f, 7f, 15f, 30f };
    [Tooltip("The slingshot needs at least this charge (0.5 = 2 curls with 5 kg, 1 curl with 10 kg).")]
    public float minLaunchCharge = 0.5f;
    [Tooltip("The pull must be at least this long (m) to launch.")]
    public float pullClick = 0.25f;
    public float minAngle = 10f, maxAngle = 60f;
    [Tooltip("After this many seconds in the air, you stop moving forward and drop.")]
    public float maxFlightTime = 8f;
    [Tooltip("The aim arc is drawn this high above your feet (roughly your body's centre).")]
    public float arcDrawHeight = 1.0f;
    [Tooltip("Share of your flight's forward speed you keep when you land, and the most (m/s). Test 9: dizzy at 9 m/s.")]
    public float landingCarry = 0.5f, maxLandingGlide = 5f;

    bool aiming, flying, aimLocked, showingLanding;
    Vector3 velocity, slingAnchorLocal, aimFrom, aimAlong;
    float flightTime, landTime = -10f;
    readonly List<float> pullTimes = new();
    readonly List<Vector3> pullSamples = new(), arcPoints = new();
    LineRenderer arcLine;
    Transform landingMarker, slingshot;
    readonly Transform[] prongTips = new Transform[2];
    readonly LineRenderer[] slingBands = new LineRenderer[2];

    // ------------------------------------------------------------------ squats and a real jump

    // On a jump pad, or right in front of a high wall, with squats saved up: a real jump carries you over it, further with every
    // squat. The landing spot shows how far.
    void UpdateSquatJump(bool busy)
    {
        Vector3 aim = default;
        bool ready = picked && !flying && !busy && !aiming;
        bool onPad = ready && (pads.TryGet(BodyFeet(), 2.5f, out _, out aim) || obstacles.AtWall(BodyFeet(), out aim));
        obstacles.OnPad = onPad;
        int walls = onPad ? obstacles.WallsAhead(BodyFeet()) : 0;
        float reach = onPad ? obstacles.SquatReach : 0f;
        if (reach <= 0f)
        {
            if (showingLanding) { showingLanding = false; if (!aiming) HideAim(); }
            return;
        }
        float each = Mathf.Sqrt(gravity * reach * 0.5f); // forward and up: 45 degrees
        Vector3 v = aim * each + Vector3.up * each;
        bool enough = walls > 0;
        if (obstacles.TookOff && !enough) hud.Flash("not enough squats yet: this jump wouldn't clear the wall", 2.5f);
        if (obstacles.TookOff && enough)
        {
            showingLanding = false;
            HideAim();
            int squats = obstacles.SpendSquats();
            thaw.OnLaunch(reach / 30f);
            Launch(v);
            hud.OnLaunch(reach, 0f);
            hud.Log("squat_jump", squats, reach);
            return;
        }
        showingLanding = true;
        DrawArc(v);
        arcLine.enabled = false; // only the landing spot: this close, the line is a thick bar in front of your face
    }

    // ------------------------------------------------------------------ the slingshot

    // On a jump pad, or in front of a high wall, the launch locks to 45 degrees along the pad's arrows (over the wall). Before
    // that, free launches went off at about 30 degrees and flew too low (test 5).
    void StartAim()
    {
        aiming = true;
        pullTimes.Clear();
        pullSamples.Clear();
        slingAnchorLocal = transform.InverseTransformPoint(stoneHand.position);
        aimLocked = pads.TryGet(BodyFeet(), 2.5f, out aimFrom, out aimAlong);
        if (!aimLocked && obstacles.AtWall(BodyFeet(), out aimAlong)) { aimLocked = true; aimFrom = BodyFeet(); }
        if (!aimLocked) return;
        row.Stop();
        hud.Flash($"aim locked, power {stone.Fill * 100f:0}%", 2.5f);
    }

    // While you hold the trigger: slide onto the pad, draw where you'd land; let go to fly.
    void UpdateAim(float dt, bool released)
    {
        if (aimLocked)
        {
            Vector3 toPad = aimFrom - BodyFeet(); toPad.y = 0f;
            transform.position += toPad * (1f - Mathf.Exp(-dt / 0.1f));
        }
        Vector3 pull = CurrentPull();
        pullTimes.Add(Time.time);
        pullSamples.Add(pull);
        while (pullTimes.Count > 0 && pullTimes[0] < Time.time - 0.3f)
        {
            pullTimes.RemoveAt(0);
            pullSamples.RemoveAt(0);
        }
        if (!released) { DrawAim(pull); return; }

        aiming = false;
        HideAim();
        if (TryGetLaunch(PullBeforeRelease(), out Vector3 v, out float reach))
        {
            float spent = stone.SpendAll();
            thaw.OnLaunch(spent / stone.Capacity);
            Launch(v);
            hud.OnLaunch(reach, spent);
            obstacles.CountSling();
        }
        else
        {
            hud.Flash("no launch (pull was too short): power kept", 1.8f);
            hud.Log("aim_cancel", stone.Charge);
        }
    }

    void CancelAim()
    {
        aiming = false;
        HideAim();
    }

    // The pull goes from the stone hand to where you pressed the trigger.
    Vector3 CurrentPull() => transform.TransformPoint(slingAnchorLocal) - stoneHand.position;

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
        if (aimLocked && Vector3.Angle(flat, aimAlong) < 60f)
        {
            flat = aimAlong * flat.magnitude; // along the pad's arrows, at 45 degrees
            angle = 45f;
        }

        float c = stone.Charge;
        if (c < minLaunchCharge || length < pullClick) return false; // no power or too short a pull: no launch
        reach = SampleReach(c);
        if (aimLocked) reach = Mathf.Min(reach, obstacles.MostReach);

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

    // ------------------------------------------------------------------ flight and landing

    void Launch(Vector3 v)
    {
        flying = true;
        grounded = false;
        velocity = v;
        flightTime = 0f;
        row.Stop();
        stone.Buzz(0.8f, 0.15f);
    }

    // The flight is computed at your feet (under your head) and applied to the rig as a shift.
    void UpdateFlight(float dt)
    {
        flightTime += dt;
        if (flightTime > maxFlightTime) { velocity.x = 0f; velocity.z = 0f; }

        Vector3 p0 = BodyFeet();
        velocity += Vector3.down * gravity * dt;
        Vector3 p1 = obstacles.Fly(p0, p0 + velocity * dt); // a solid ice wall holds you until you're above it

        if (WorldCast(p0, p1, out RaycastHit hit))
        {
            if (hit.normal.y > 0.5f && velocity.y <= 0f)
            {
                transform.position += hit.point - p0; // landed on walkable ground
                groundNormal = hit.normal;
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
            Respawn(parkourCounter.parkourStart ? parkourCounter.currentRespawnPos : startPosition);
        }
    }

    void Land()
    {
        flying = false;
        grounded = everGrounded = true;
        float impact = Mathf.Max(0f, -velocity.y); // falling speed at touchdown (m/s)
        row.SetVelocity(Vector3.ClampMagnitude(new Vector3(velocity.x, 0f, velocity.z) * landingCarry, maxLandingGlide)); // roll out gently
        velocity = Vector3.zero;

        // Landing impact, stronger for harder landings: a thump in both controllers and a thud.
        landTime = Time.time;
        // Right after loading, the game drops you about 1 m onto the ground: no impact effects for that.
        if (Time.timeSinceLevelLoad < 3f) { hud.OnLand(); return; }
        float strength = Mathf.Clamp01(impact / 10f);
        StartCoroutine(Thump(0.5f + 0.5f * strength, 0.12f + 0.18f * strength));
        impactSource.PlayOneShot(thud, 0.3f + 0.7f * strength);
        hud.OnLand();
    }

    IEnumerator Thump(float amplitude, float seconds)
    {
        OVRInput.SetControllerVibration(0.4f, amplitude, OVRInput.Controller.Touch); // both controllers, low and heavy
        yield return new WaitForSeconds(seconds);
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.Touch);
    }

    // ------------------------------------------------------------------ drawing

    void MakeJumpVisuals()
    {
        arcLine = MakeLine("AimArc", 0.025f, new Color(1f, 0.85f, 0.3f));
        MakeSlingshot();
        landingMarker = GameObject.CreatePrimitive(PrimitiveType.Cylinder).transform;
        landingMarker.name = "LandingMarker";
        Destroy(landingMarker.GetComponent<Collider>());
        landingMarker.localScale = new Vector3(1f, 0.01f, 1f);
        landingMarker.GetComponent<Renderer>().material.color = new Color(1f, 0.55f, 0.1f);
        HideAim();
    }

    void DrawAim(Vector3 pull)
    {
        DrawSlingshot();

        if (!TryGetLaunch(pull, out Vector3 v, out _))
        {
            arcLine.enabled = false;
            landingMarker.gameObject.SetActive(false);
            return;
        }
        DrawArc(v);
    }

    void DrawArc(Vector3 v)
    {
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
            Vector3 n = obstacles.Fly(p, p + vel * step);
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
        // On top of the deep snow, or the marker would be buried.
        if (landed) landingMarker.position = landPoint + Vector3.up * (0.02f + thaw.SnowTop(landPoint));
    }

    void HideAim()
    {
        if (arcLine) arcLine.enabled = false;
        if (landingMarker) landingMarker.gameObject.SetActive(false);
        if (slingshot) slingshot.gameObject.SetActive(false);
        foreach (LineRenderer b in slingBands) if (b) b.enabled = false;
    }

    // A wooden Y-shaped slingshot. It stands where you pressed the trigger, facing the way you'll fly, and two rubber bands run
    // from its prongs to the stone in your hand.
    void MakeSlingshot()
    {
        slingshot = new GameObject("Slingshot").transform;
        Color wood = new(0.45f, 0.28f, 0.14f);
        SlingPart(PrimitiveType.Cylinder, new Vector3(0f, -0.07f, 0f), Quaternion.identity, new Vector3(0.025f, 0.06f, 0.025f), wood); // handle
        SlingPart(PrimitiveType.Sphere, Vector3.zero, Quaternion.identity, Vector3.one * 0.035f, wood);                                 // fork
        for (int s = 0; s < 2; s++)
        {
            float side = s == 0 ? -1f : 1f;
            Quaternion tilt = Quaternion.Euler(0f, 0f, -side * 28f); // each prong leans outwards
            SlingPart(PrimitiveType.Cylinder, tilt * new Vector3(0f, 0.05f, 0f), tilt, new Vector3(0.02f, 0.05f, 0.02f), wood);
            var tip = new GameObject("ProngTip").transform;
            tip.SetParent(slingshot, false);
            tip.localPosition = tilt * new Vector3(0f, 0.1f, 0f);
            prongTips[s] = tip;
            slingBands[s] = MakeLine("SlingRubber", 0.008f, new Color(0.6f, 0.12f, 0.08f));
            slingBands[s].enabled = false;
        }
        slingshot.gameObject.SetActive(false);
    }

    void SlingPart(PrimitiveType type, Vector3 pos, Quaternion rot, Vector3 scale, Color c)
    {
        var go = GameObject.CreatePrimitive(type);
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(slingshot, false);
        go.transform.localPosition = pos;
        go.transform.localRotation = rot;
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().material.color = c;
    }

    void DrawSlingshot()
    {
        Vector3 fork = transform.TransformPoint(slingAnchorLocal);
        Vector3 pouch = stone.VisualPosition; // the (sagging) stone in your hand sits in the bands
        Vector3 aim = fork - pouch;           // you fly the way the bands would shoot the stone
        Vector3 flat = new(aim.x, 0f, aim.z);
        if (flat.sqrMagnitude < 1e-4f) flat = hmd.transform.forward;
        Quaternion rot = Quaternion.LookRotation(flat.normalized, Vector3.up);
        slingshot.gameObject.SetActive(true);
        slingshot.SetPositionAndRotation(fork - rot * new Vector3(0f, 0.09f, 0f), rot); // prong tips around your press point
        for (int s = 0; s < 2; s++)
        {
            slingBands[s].enabled = true;
            slingBands[s].SetPosition(0, prongTips[s].position);
            slingBands[s].SetPosition(1, pouch);
        }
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
}
