using System;
using UnityEngine;

// Stone Row: rowing moves you.
// Hold GRIP and pull your hand(s) toward your chest: you glide forward, but only while the pull lasts,
// so you stop a moment after your hands stop. Your body moves the opposite way to your hands, like
// pulling yourself along a rope: pull straight back to go straight, turn your body or pull at an
// angle to steer. Two hands = the full row; one hand = a one-arm row (handy with one controller).
// A charged stone carries you further per stroke, and those extra metres slowly use the charge up.
// LocomotionTechnique adds this component automatically and calls Tick once per frame.
public class StoneRow : MonoBehaviour
{
    [Header("Stroke detection")]
    [Tooltip("A gripped hand starts counting as a pull once it moves toward your body faster than this (m/s).")]
    public float startPullSpeed = 0.35f;
    [Tooltip("It stops counting when it slows below this (m/s).")]
    public float stopPullSpeed = 0.15f;
    [Tooltip("A stroke that carries you less than this (m) still moves you but isn't counted as a stroke.")]
    public float minStrokeDistance = 0.4f;

    [Header("Distance per stroke")]
    [Tooltip("Metres you travel per metre of hand pull with an empty stone.")]
    public float baseGain = 5f;
    [Tooltip("Extra metres per metre of hand pull for each unit of charge (a full stone has 3).")]
    public float gainPerCharge = 1.5f;
    [Tooltip("Top speed (m/s) while pulling.")]
    public float maxSpeed = 7f;
    [Tooltip("Seconds to ease your speed in and out (smaller = snappier).")]
    public float easeTime = 0.06f;
    [Tooltip("How many bonus metres (the part beyond what an empty stone gives) one unit of charge pays for.")]
    public float bonusMetresPerCharge = 12f;

    [Header("Haptics while pulling (empty stone -> full stone)")]
    public float pullBuzzEmpty = 0.05f;
    public float pullBuzzFull = 0.3f;

    [Header("Debug (read only)")]
    [SerializeField] bool pulling;
    [SerializeField] int strokes;
    [SerializeField] float metresRowed;
    [SerializeField] Vector3 bodyVelocityLocal;

    public bool IsPulling => pulling;
    public int Strokes => strokes;
    public float MetresRowed => metresRowed;
    public bool AnyGrip => hands[0].grip || hands[1].grip;
    public event Action<float> StrokeFinished; // metres travelled in the stroke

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
    float strokeDistance, quietTime;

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

    // Call once per frame. charge and fill (0..1) come from the stone. allowed = false (aiming,
    // flying, at a station) stops rowing at once. Returns your velocity in world space (horizontal).
    public Vector3 Tick(float dt, float charge, float fill, bool allowed)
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
                SetBuzz(h, 0f);
                continue;
            }
            Vector3 raw = (local - h.prev) / dt;
            h.prev = local;
            h.vel = Vector3.Lerp(h.vel, raw, 1f - Mathf.Exp(-dt / 0.04f)); // light smoothing

            // Only the horizontal part counts, and only while the hand moves toward the body.
            Vector3 flat = new(h.vel.x, 0f, h.vel.z);
            Vector3 toBody = new(headLocal.x - local.x, 0f, headLocal.z - local.z);
            float pull = toBody.sqrMagnitude > 0.0025f ? Vector3.Dot(flat, toBody.normalized) : 0f;
            h.pulling = allowed && h.grip && (h.pulling ? pull > stopPullSpeed : pull > startPullSpeed);
            if (h.pulling) { sum += flat; n++; }
        }

        pulling = n > 0;
        float gain = baseGain + gainPerCharge * Mathf.Max(0f, charge);
        Vector3 target = pulling ? Vector3.ClampMagnitude(-(sum / n) * gain, maxSpeed) : Vector3.zero;
        if (!allowed) bodyVelocityLocal = Vector3.zero;
        else bodyVelocityLocal = Vector3.Lerp(bodyVelocityLocal, target, 1f - Mathf.Exp(-dt / Mathf.Max(0.001f, easeTime)));

        // Haptics: a steady hum on each pulling hand, stronger with a fuller (heavier) stone.
        float amp = Mathf.Round(Mathf.Lerp(pullBuzzEmpty, pullBuzzFull, fill) * 20f) / 20f;
        foreach (Hand h in hands) SetBuzz(h, h.pulling ? amp : 0f);

        // Stroke bookkeeping, for the stats and the log.
        float speed = bodyVelocityLocal.magnitude;
        if (pulling)
        {
            if (!inStroke) { inStroke = true; strokeDistance = 0f; }
            quietTime = 0f;
        }
        if (inStroke)
        {
            strokeDistance += speed * dt;
            if (!pulling)
            {
                quietTime += dt;
                if (quietTime > 0.15f)
                {
                    inStroke = false;
                    if (strokeDistance >= minStrokeDistance)
                    {
                        strokes++;
                        StrokeFinished?.Invoke(strokeDistance);
                    }
                }
            }
        }

        Vector3 world = rig.TransformDirection(bodyVelocityLocal);
        world.y = 0f;
        return world;
    }

    // LocomotionTechnique reports the distance you actually travelled this frame (after the ground
    // check). Returns how much stone charge that distance used: only the bonus metres cost charge.
    public float AccountMove(float moved, float charge)
    {
        metresRowed += moved;
        float gain = baseGain + gainPerCharge * Mathf.Max(0f, charge);
        float bonus = moved * (gain - baseGain) / gain;
        return bonus / Mathf.Max(0.01f, bonusMetresPerCharge);
    }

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
