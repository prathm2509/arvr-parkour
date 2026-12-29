using System;
using UnityEngine;

// Rowing moves you, like a boat.
// Hold GRIP and pull your hand(s) toward your chest: each pull adds speed, and you keep gliding between pulls, slowing down
// gently. You only move while you keep rowing. The glide turns slowly toward where you face, and a pull at an angle pushes you
// that way. Two hands push 30% harder than one. Curl power and the slope scale every pull.
public class StoneRow : MonoBehaviour
{
    [Header("Stroke detection")]
    [Tooltip("A gripped hand starts counting as a pull once it moves toward your body faster than this (m/s).")]
    public float startPullSpeed = 0.35f;
    [Tooltip("It stops counting when it slows below this (m/s).")]
    public float stopPullSpeed = 0.15f;
    [Tooltip("A pull shorter than this (m of hand travel) still pushes you but isn't counted as a stroke.")]
    public float minStrokeHandTravel = 0.15f;

    [Header("Glide")]
    [Tooltip("Speed (m/s) a pull adds per metre your hand travels, with no curl power, on flat ground, off the beat.")]
    public float kick = 5f;
    [Tooltip("How long the glide carries you (seconds for the speed to drop to about a third). Longer = smoother.")]
    public float glideSeconds = 3.5f;
    [Tooltip("Each push is fed into your speed over about this long (s) instead of all at once, so speed changes smoothly.")]
    public float pushSmoothSeconds = 0.25f;
    [Tooltip("Set by LocomotionTechnique each frame: a trigger or A / X is held.")]
    public bool brakeHeld = false;
    [Tooltip("Firm brake (A/X, or starting a curl): speed lost per second (m/s per s), steady. 6.5 m/s stops in 0.8 s. "
           + "Before 13 Dec braking was exponential: 18 m/s per s in the first instant, a jolt.")]
    public float brakeDecel = 8f;
    [Tooltip("If you haven't pulled for this long (s), you slow to a stop: you only move while you keep rowing.")]
    public float idleBrakeAfter = 2.2f;
    [Tooltip("That automatic stop's speed loss per second (m/s per s). Gentle (6.5 m/s stops in about 2 s): a stop "
           + "you didn't ask for is a sickness trigger. Test 14 (13 Dec): 'very motion sick'.")]
    public float idleBrakeDecel = 3f;
    [Tooltip("Set by LocomotionTechnique each frame: brake now (e.g. while you lift a curl).")]
    public bool externalBrake = false;
    [Tooltip("Set by LocomotionTechnique each frame: quadratic water drag while you're in the river (0 elsewhere).")]
    public float waterDrag = 0f;
    [Tooltip("Top speed (m/s). 6.5 since test 9 (11 Dec): at 8-9 m/s the player got dizzy and a headache.")]
    public float maxSpeed = 6.5f;
    [Tooltip("How fast the glide turns toward where you face (degrees per second).")]
    public float steerDegreesPerSecond = 45f;
    [Tooltip("Push multiplier when both hands pull together (the full two-handed row), so it beats a one-arm row.")]
    public float twoHandBonus = 1.3f;

    [Header("Debug (read only)")]
    [SerializeField] bool pulling;
    [SerializeField] bool braking;
    [SerializeField] int strokes;
    [SerializeField] float strokesPerMinute;
    [SerializeField] float metresRowed;
    [SerializeField] Vector3 glideLocal;

    public bool IsPulling => pulling;
    public bool IsBraking => braking;
    public int Strokes => strokes;
    public float StrokesPerMinute => strokesPerMinute;
    public float MetresRowed => metresRowed;
    public float Speed => glideLocal.magnitude;
    public float PullSpeed { get; private set; }     // how fast your hands pull right now (m/s), 0 between pulls
    public int PullSide { get; private set; }        // -1 only the left hand pulls, 1 only the right, 0 both (or none)
    public event Action<float> StrokeFinished; // hand travel (m)
    public float LastStrokeTime { get; private set; } = -100f;
    class Hand
    {
        public Transform t;
        public OVRInput.Controller ctrl;
        public Vector3 prev, vel;
        public bool hasPrev, grip, pulling;
        public float buzz = -1f;
    }

    readonly Hand[] hands = { new Hand(), new Hand() };
    Transform rig, head;
    bool inStroke;
    Vector3 pendingLocal;   // push not yet turned into speed (fed in smoothly)
    float strokeTravel, quietTime, lastStrokeStart = -100f, lastPullTime = -100f;

    public void Init(Transform rigRoot, Transform headTransform,
                     Transform leftHand, OVRInput.Controller leftCtrl,
                     Transform rightHand, OVRInput.Controller rightCtrl)
    {
        rig = rigRoot;
        head = headTransform;
        hands[0].t = leftHand; hands[0].ctrl = leftCtrl;
        hands[1].t = rightHand; hands[1].ctrl = rightCtrl;
    }

    public bool GripHeld(OVRInput.Controller c)
    {
        foreach (Hand h in hands) if (h.ctrl == c) return h.grip;
        return false;
    }

    // Call once per frame.
    //   push:          multiplier for each pull (curl power x slope, from LocomotionTechnique)
    //   pullBuzz:      vibration strength while pulling (heavier stone / uphill = stronger)
    //   pullsAllowed:  false while aiming the slingshot (you keep gliding but can't add speed)
    //   frozen:        true while flying or at a station (no glide at all)
    //   slopeAccel:    gravity along the slope in your direction of travel (m/s^2): + downhill speeds you up,
    //                  - uphill slows you down. Downhill, you also keep rolling without rowing (no idle brake).
    // Returns your velocity in world space (horizontal).
    public Vector3 Tick(float dt, float push, float pullBuzz, bool pullsAllowed, bool frozen, float slopeAccel = 0f)
    {
        if (rig == null) return Vector3.zero;
        dt = Mathf.Clamp(dt, 1e-4f, 0.05f);
        Vector3 headLocal = rig.InverseTransformPoint(head.position);
        Vector3 sum = Vector3.zero;
        int n = 0;

        foreach (Hand h in hands)
        {
            bool connected = OVRInput.IsControllerConnected(h.ctrl);
            bool tracked = connected && OVRInput.GetControllerPositionTracked(h.ctrl);
            float g = connected ? OVRInput.Get(OVRInput.Axis1D.PrimaryHandTrigger, h.ctrl) : 0f;
            h.grip = h.grip ? g > 0.4f : g > 0.7f; // press above 0.7, release below 0.4

            // Hand position in rig space = the real room, so moving the rig never looks like a pull.
            Vector3 local = rig.InverseTransformPoint(h.t.position);
            if (!tracked || !h.hasPrev)
            {
                h.prev = local;
                h.vel = Vector3.zero;
                h.hasPrev = tracked;
                h.pulling = false;
                continue;
            }
            Vector3 raw = (local - h.prev) / dt;
            h.prev = local;
            h.vel = Vector3.Lerp(h.vel, raw, 1f - Mathf.Exp(-dt / 0.04f)); // light smoothing

            // Only the horizontal part counts, and only while the hand moves toward the body.
            Vector3 flat = new(h.vel.x, 0f, h.vel.z);
            Vector3 toBody = new(headLocal.x - local.x, 0f, headLocal.z - local.z);
            float pull = toBody.sqrMagnitude > 0.0025f ? Vector3.Dot(flat, toBody.normalized) : 0f;
            h.pulling = pullsAllowed && !frozen && h.grip && (h.pulling ? pull > stopPullSpeed : pull > startPullSpeed);
            if (h.pulling) { sum += flat; n++; }
        }

        pulling = n > 0;
        PullSpeed = pulling ? (sum / n).magnitude : 0f;
        PullSide = n == 1 ? (hands[1].pulling ? 1 : -1) : 0;
        if (pulling) lastPullTime = Time.time;
        // Firm brake: a trigger or A / X held (always wins), or a curl being lifted.
        // Gentle brake: no pull for a while (stop when you stop rowing), except while rolling downhill.
        bool rollingDownhill = slopeAccel > 0.3f;
        bool firmBrake = brakeHeld || (!pulling && externalBrake);
        bool idleBrake = !pulling && Time.time - lastPullTime > idleBrakeAfter && !rollingDownhill;
        braking = firmBrake || idleBrake;

        // Stroke start: the stroke rate.
        if (pulling && !inStroke)
        {
            inStroke = true;
            strokeTravel = 0f;
            float now = Time.time;
            float interval = now - lastStrokeStart;
            LastStrokeTime = now;
            if (interval > 0.5f && interval < 6f)
                strokesPerMinute = strokesPerMinute <= 0f ? 60f / interval : Mathf.Lerp(strokesPerMinute, 60f / interval, 0.35f);
            lastStrokeStart = now;
        }
        if (Time.time - lastStrokeStart > 6f) strokesPerMinute = Mathf.MoveTowards(strokesPerMinute, 0f, 10f * dt);

        if (frozen)
        {
            glideLocal = Vector3.zero;
            pendingLocal = Vector3.zero;
        }
        else
        {
            if (pulling)
            {
                Vector3 handVel = sum / n;
                float mult = push * (n >= 2 ? twoHandBonus : 1f);
                pendingLocal += -handVel * (kick * mult * dt);   // the pull pushes you the opposite way
                strokeTravel += handVel.magnitude * dt;
            }

            // Feed the pending push into the speed smoothly.
            Vector3 feed = pendingLocal * (1f - Mathf.Exp(-dt / Mathf.Max(0.02f, pushSmoothSeconds)));
            glideLocal += feed;
            pendingLocal -= feed;

            // The slope: once you're moving, gravity along the slope speeds you up downhill and slows you uphill.
            float speedNow = glideLocal.magnitude;
            if (speedNow > 0.2f && !braking && Mathf.Abs(slopeAccel) > 0.01f)
                glideLocal = glideLocal / speedNow * Mathf.Max(0f, speedNow + slopeAccel * dt);

            // Braking takes off a steady amount of speed per second (predictable, no jolt); gliding fades gently.
            if (braking)
            {
                glideLocal = Vector3.MoveTowards(glideLocal, Vector3.zero, (firmBrake ? brakeDecel : idleBrakeDecel) * dt);
                pendingLocal = Vector3.zero;
            }
            else
            {
                glideLocal *= Mathf.Exp(-dt / Mathf.Max(0.05f, rollingDownhill ? glideSeconds * 2f : glideSeconds));
            }

            // Water: slowing grows with the square of your speed (row harder to go faster, never pushed back).
            if (waterDrag > 0f)
            {
                float sp = glideLocal.magnitude;
                if (sp > 1e-3f) glideLocal = glideLocal / sp * Mathf.Max(0f, sp - waterDrag * sp * sp * dt);
            }
            if (!pulling && pendingLocal.sqrMagnitude < 0.01f && glideLocal.magnitude < 0.25f)
                glideLocal = Vector3.MoveTowards(glideLocal, Vector3.zero, 0.6f * dt); // come to a clean stop

            // Turn the glide toward where you face (not when you look more than 100 degrees away).
            Vector3 face = rig.InverseTransformDirection(head.forward);
            face.y = 0f;
            if (glideLocal.sqrMagnitude > 0.04f && face.sqrMagnitude > 0.01f)
            {
                float angle = Vector3.Angle(glideLocal, face);
                if (angle < 100f)
                    glideLocal = Vector3.RotateTowards(glideLocal, face.normalized * glideLocal.magnitude,
                                                       steerDegreesPerSecond * Mathf.Deg2Rad * dt, 0f);
            }
            glideLocal = Vector3.ClampMagnitude(glideLocal, maxSpeed);
        }

        // Haptics: a steady hum on each pulling hand.
        float amp = Mathf.Round(Mathf.Clamp01(pullBuzz) * 20f) / 20f;
        foreach (Hand h in hands) SetBuzz(h, h.pulling ? amp : 0f);

        // Stroke end, for the stats and the log.
        if (inStroke)
        {
            if (pulling) quietTime = 0f;
            else
            {
                quietTime += dt;
                if (quietTime > 0.15f)
                {
                    inStroke = false;
                    if (strokeTravel >= minStrokeHandTravel)
                    {
                        strokes++;
                        StrokeFinished?.Invoke(strokeTravel);
                    }
                }
            }
        }

        Vector3 world = rig.TransformDirection(glideLocal);
        world.y = 0f;
        return world;
    }

    // Distance you actually travelled this frame (after the ground check), for the stats.
    public void AccountMove(float moved) => metresRowed += moved;

    // Set the glide directly, e.g. to carry some speed out of a slingshot landing.
    public void SetVelocity(Vector3 world)
    {
        if (rig == null) return;
        Vector3 local = rig.InverseTransformDirection(world);
        local.y = 0f;
        glideLocal = Vector3.ClampMagnitude(local, maxSpeed);
    }

    public void Stop() { glideLocal = Vector3.zero; pendingLocal = Vector3.zero; }

    void SetBuzz(Hand h, float amp)
    {
        if (Mathf.Approximately(h.buzz, amp)) return;
        h.buzz = amp;
        OVRInput.SetControllerVibration(amp > 0f ? 0.5f : 0f, amp, h.ctrl);
    }

    void OnDisable()
    {
        foreach (Hand h in hands) if (h.t != null) OVRInput.SetControllerVibration(0f, 0f, h.ctrl);
    }
}
