using System.Collections.Generic;
using UnityEngine;

// The main script's second part: which hand holds the stone, where your feet are, and moving over the ground: hills, rivers,
// edges, wind. You follow roads, hills and bridges and fall off edges. Trees and buildings don't block you, as in the course's
// own technique; only the high ice walls do (ObstacleCourse).
public partial class LocomotionTechnique
{
    [Header("Ground")]
    [Tooltip("Seconds to ease your height onto the ground, so bumps in the road don't jolt you.")]
    public float heightSmoothSeconds = 0.06f;
    [Tooltip("You can row up steps and slopes this high (m) in one move.")]
    public float stepUp = 0.6f;
    [Tooltip("You stay on the ground when it drops by up to this much (m); a bigger drop makes you fall.")]
    public float snapDown = 0.8f;
    [Tooltip("Ground steeper than this can't be rowed up (the surface normal's height; 0.6 is about 53 degrees).")]
    public float minWalkableNormalY = 0.6f;
    public float snapTurnAngle = 45f;

    [Header("Hills")]
    [Tooltip("How much of gravity along the slope acts on your glide going down (1 = a frictionless sled), and going up.")]
    public float slopeGravity = 0.5f;
    public float slopeGravityUphill = 0.15f; // lower: test 6 stalled at 0.3-0.6 m/s on the last climb
    [Tooltip("How much uphill heaviness cuts each pull (0 = not at all, 1 = fully). The stone still looks and feels heavier.")]
    [Range(0f, 1f)] public float uphillPushPenalty = 0.5f;
    [Tooltip("Extra heaviness per unit of slope (rise over run): a 0.2 slope (11 degrees) with 2.5 makes it 1.5x heavier.")]
    public float hillGain = 2.5f;
    public float minHeaviness = 0.6f, maxHeaviness = 2f;

    [Header("Sound")]
    [Tooltip("Wind noise that grows with your speed. 0 = off.")]
    [Range(0f, 1f)] public float windVolume = 0.45f;

    Transform stoneHand;
    OVRInput.Controller stoneCtrl;
    float switchSince = -1f;
    Transform hiddenModelHand;                      // the hand whose controller model is hidden behind the drawn fist
    readonly List<Renderer> hiddenModel = new();
    CapsuleCollider body;                           // collects the coins; stands under your head
    bool grounded, everGrounded, inRiver, turnArmed = true;
    Vector3 groundNormal = Vector3.up;
    float heaviness = 1f, grade;                    // grade: slope in your direction of travel, + uphill, - downhill
    AudioSource windSource, impactSource;
    AudioClip thud, splash;

    static readonly string[] IgnoredTags = { "coin", "banner", "objectInteractionTask", "selectionTaskStart", "objectT" };

    // ------------------------------------------------------------------ hands

    // The preferred stone hand, unless only the other controller is switched on.
    OVRInput.Controller WantedStoneController()
    {
        OVRInput.Controller preferred = rightHanded ? rightController : leftController;
        OVRInput.Controller other = rightHanded ? leftController : rightController;
        return !OVRInput.IsControllerConnected(preferred) && OVRInput.IsControllerConnected(other) ? other : preferred;
    }

    // Switch hands only after the change has lasted half a second, so a controller that drops out for a moment doesn't make the
    // stone jump between hands.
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
        stoneHand = stoneController == leftController ? rig.leftHandAnchor : rig.rightHandAnchor;
    }

    // ------------------------------------------------------------------ feet and ground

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
                // Ease onto the ground height: small bumps are smoothed, big steps still follow quickly.
                float dy = g.point.y - feet.y;
                float tau = Time.time - landTime < 0.6f ? 0.14f : heightSmoothSeconds; // the landing dip springs back
                float ease = Mathf.Abs(dy) > 0.4f ? 1f : 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, tau));
                transform.position += new Vector3(step.x, dy * ease, step.z);
                grounded = everGrounded = true;
                groundNormal = g.normal;
                if (step.sqrMagnitude > 0f) row.AccountMove(step.magnitude);
            }
            else
            {
                row.Stop(); // too steep to row up: stop instead of pushing into it
            }
        }
        else if (everGrounded)
        {
            // Rowed off an edge: keep your momentum and fall.
            transform.position += step;
            grounded = false;
            flying = true;
            flightTime = 0f;
            velocity = new Vector3(worldVelocity.x, 0f, worldVelocity.z);
            if (step.sqrMagnitude > 0f) row.AccountMove(step.magnitude);
        }
        else
        {
            // No ground found since the start: move freely, like the sandbox's original technique.
            transform.position += step;
            if (step.sqrMagnitude > 0f) row.AccountMove(step.magnitude);
        }
    }

    // The first surface below a point, looking from `above` metres higher down to `depth` metres below that
    // start. A thin ray first, then a fatter sphere so seams between road tiles can't let you slip through.
    bool FindGroundBelow(Vector3 point, float above, float depth, out RaycastHit best)
    {
        Vector3 origin = point + Vector3.up * above;
        RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, depth, ~0, QueryTriggerInteraction.Ignore);
        if (Nearest(hits, out best)) return true;
        hits = Physics.SphereCastAll(origin, 0.15f, Vector3.down, depth, ~0, QueryTriggerInteraction.Ignore);
        return Nearest(hits, out best);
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

    static bool HasIgnoredTag(Collider c)
    {
        foreach (string tag in IgnoredTags)
            if (c.CompareTag(tag)) return true;
        return false;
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

    // ------------------------------------------------------------------ hills, rivers, wind

    // Uphill heavier, downhill lighter: the slope of the ground in the direction you're moving
    // (or facing, when standing still), smoothed over about half a second.
    void UpdateHeaviness(float dt)
    {
        float target = 1f;
        grade = 0f;
        if (grounded && !flying)
        {
            Vector3 dir = rowVelocity.sqrMagnitude > 0.09f ? rowVelocity : hmd.transform.forward;
            dir.y = 0f;
            if (dir.sqrMagnitude > 1e-4f)
            {
                dir.Normalize();
                grade = -(groundNormal.x * dir.x + groundNormal.z * dir.z) / Mathf.Max(0.3f, groundNormal.y);
                target = Mathf.Clamp(1f + hillGain * grade, minHeaviness, maxHeaviness);
            }
        }
        heaviness = Mathf.Lerp(heaviness, target, 1f - Mathf.Exp(-dt / 0.5f));
        stone.heaviness = heaviness;
    }

    // In the river: water drag on the glide, a splash and a message when you enter, logged in and out.
    void UpdateRiver()
    {
        bool now = !flying && river.InRiver(BodyFeet());
        // Ice you haven't melted is slush and drags more than open water.
        float iceDrag = now ? thaw.RiverDragFactor(BodyFeet()) : 1f;
        row.waterDrag = now ? river.Drag * iceDrag : 0f;
        if (now == inRiver) return;
        inRiver = now;
        float speed = rowVelocity.magnitude;
        hud.Log(now ? "river_in" : "river_out", speed, iceDrag);
        if (now)
        {
            hud.Flash(iceDrag > 1.01f ? "FROZEN RIVER: slush drags. Row hard to break the ice!" : "RIVER: water drag, row hard!", 2.5f);
            impactSource.PlayOneShot(splash, Mathf.Clamp01(0.3f + speed / 8f));
        }
    }

    // Wind that grows with your speed (rowing, rolling downhill or flying).
    void UpdateWind(float dt, float speed)
    {
        float target = windVolume * Mathf.Clamp01((speed - 1.5f) / 9f);
        windSource.volume = Mathf.Lerp(windSource.volume, target, 1f - Mathf.Exp(-dt / 0.2f));
        windSource.pitch = 0.7f + Mathf.Min(speed, 15f) * 0.04f;
    }

    // Sounds made in code: soft wind noise (looped) and a low thud.
    void MakeSounds()
    {
        const int rate = 22050;
        var rng = new System.Random(3);
        var noise = new float[rate * 2];
        float lp = 0f, lp2 = 0f;
        for (int i = 0; i < noise.Length; i++)
        {
            lp += ((float)rng.NextDouble() * 2f - 1f - lp) * 0.08f; // low-passed noise: a soft rush
            lp2 += (lp - lp2) * 0.3f;
            noise[i] = lp2 * 3f;
        }
        var windClip = AudioClip.Create("Wind", noise.Length, 1, rate, false);
        windClip.SetData(noise, 0);
        windSource = hmd.AddComponent<AudioSource>();
        windSource.clip = windClip;
        windSource.loop = true;
        windSource.volume = 0f;
        windSource.spatialBlend = 0f;
        windSource.Play();

        var t = new float[rate / 3];
        for (int i = 0; i < t.Length; i++)
        {
            float s = i / (float)rate;
            t[i] = (Mathf.Sin(2f * Mathf.PI * (75f - 30f * s) * s) * 0.9f + ((float)rng.NextDouble() - 0.5f) * 0.3f * Mathf.Exp(-40f * s))
                   * Mathf.Exp(-9f * s);
        }
        thud = AudioClip.Create("Thud", t.Length, 1, rate, false);
        thud.SetData(t, 0);
        impactSource = hmd.AddComponent<AudioSource>();
        impactSource.playOnAwake = false;
        impactSource.spatialBlend = 0f;

        var sp = new float[rate / 2]; // a splash: a burst of bright noise that fades
        float hp = 0f, prev = 0f;
        for (int i = 0; i < sp.Length; i++)
        {
            float s = i / (float)rate;
            float white = (float)rng.NextDouble() * 2f - 1f;
            hp = 0.85f * (hp + white - prev); prev = white; // high-passed: hissy, watery
            sp[i] = hp * 0.7f * Mathf.Exp(-6f * s) * Mathf.Min(1f, s * 60f);
        }
        splash = AudioClip.Create("Splash", sp.Length, 1, rate, false);
        splash.SetData(sp, 0);
    }
}
