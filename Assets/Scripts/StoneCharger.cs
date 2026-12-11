using System;
using System.Collections;
using UnityEngine;

// The weight in your stone hand: the dumbbell you picked at the start (or the plain stone in the gym test).
// Each bicep curl banks energy like the 29 Nov gym test: mass x g x lift height. Curls are counted with the
// strict rule from that test (CurlCounter: 35 of 35 curls counted, 35 of 35 shoulder raises rejected).
// A full set (12 curls) fills the power bar; power wears off over time, so you mix sets of curls with rowing.
// The felt weight is drawn as sag (it hangs below your hand) and lag (it trails behind your hand), plus a rumble
// while you lift: the cues from the 30 Nov cue study. "heaviness" scales them (uphill heavier, downhill lighter).
// Fatigue-adaptive felt weight (11 Dec): each curl's mean lifting speed is measured, as in velocity-based training.
// Within a set, how much slower a curl is than the fastest of the set's first two curls is the "velocity loss", a
// standard fatigue measure. The felt weight (sag, lag, rumble) then reacts: lighter as you tire (EaseWhenTired),
// heavier as you tire (HeavierWhenTired), or not at all (Off). Published pseudo-haptic studies use fixed gains per
// condition; adapting the felt weight to live fatigue is the new part.
// LocomotionTechnique adds this component automatically; the gym test scripts add it themselves.
public class StoneCharger : MonoBehaviour
{
    public enum FatigueMode { Off, EaseWhenTired, HeavierWhenTired }
    // How the weight is shown: the hand-position offset (sag and lag, Breaking the Tracking) or the elbow-angle offset
    // of an estimated arm (ArmModel, the professor's suggestion of 11 Dec).
    public enum WeightCue { HandSag, ElbowAngle }

    [Header("Dumbbell and energy")]
    [Tooltip("Mass (kg) of the dumbbell in your hand; set when you pick one up.")]
    public float mass = 5f;
    [Tooltip("A full set: this many curls fill the power bar.")]
    public int repsPerSet = 12;
    [Tooltip("Lift height (m) of a typical curl; sizes the power bar.")]
    public float typicalRise = 0.35f;
    [Tooltip("Seconds a full power bar takes to wear off.")]
    public float drainSeconds = 45f;
    [Tooltip("The dumbbell whose full set counts as power 1. Heavier dumbbells give more power per curl.")]
    public float referenceMass = 5f;
    [Tooltip("No credit if the controller comes this close (m) to the headset (safety). In 135 recorded curls the closest was 0.22 m.")]
    public float headSafetyRadius = 0.2f;
    [Tooltip("Set by LocomotionTechnique: curls only count while the stone hand holds no button and you are on the ground.")]
    public bool chargingEnabled = true;
    [Tooltip("Set by LocomotionTechnique: power only wears off while this is on (not before the start or at stations).")]
    public bool draining = false;

    [Header("Felt weight")]
    [Tooltip("Multiplies sag, lag and rumble: above 1 uphill, below 1 downhill (set by LocomotionTechnique).")]
    public float heaviness = 1f;
    [Tooltip("Rumble the controller while the hand rises (the gym's weight cue). The gym test scripts leave this off.")]
    public bool rumbleWhileLifting = false;
    public float rumbleAmplitude = 0.18f;
    [Tooltip("Sag (m) and lag (s) by power level (empty .. full). The gym dumbbells replace these with one fixed value.")]
    public float[] sagByCurls = { 0f, 0.02f, 0.07f, 0.15f };
    public float[] lagByCurls = { 0.05f, 0.065f, 0.09f, 0.11f };
    public float maxGap = 0.25f;

    [Header("Weight cue")]
    public WeightCue weightCue = WeightCue.ElbowAngle;
    [Tooltip("Set by LocomotionTechnique. Without it (the gym test scripts) the hand-sag cue is used.")]
    public ArmModel arm;

    [Header("Fatigue-adaptive felt weight")]
    public FatigueMode fatigueMode = FatigueMode.EaseWhenTired;
    [Tooltip("Felt-weight change per unit of velocity loss: 1.2 means curls 25% slower make it 30% lighter (or heavier).")]
    public float fatigueGain = 1.2f;
    public float minFelt = 0.5f;
    public float maxFelt = 1.5f;
    [Tooltip("A pause longer than this (s) between curls starts a new set (and the felt weight returns to normal).")]
    public float setGap = 6f;

    [Header("Debug (read only)")]
    [SerializeField] int setNumber;
    [SerializeField] int setReps;
    [SerializeField] float repVelocity;     // mean lifting speed of the last curl (m/s)
    [SerializeField] float refVelocity;     // fastest of the set's first two curls
    [SerializeField] float velocityLoss;    // 0 = as fast as the set's start, 0.3 = 30% slower
    [SerializeField] float feltFactor = 1f; // multiplies sag, lag and rumble
    [SerializeField] float energy;
    [SerializeField] int curlsCounted;
    [SerializeField] int curlsRejected;
    [SerializeField] string lastRejectReason = "";

    const float G = 9.81f;
    public float Energy => energy;                                               // joules banked
    public float Capacity => Mathf.Max(1f, repsPerSet * mass * G * typicalRise); // a full set with this dumbbell
    public float Fill => energy / Capacity;                                      // 0..1, the power bar
    public float Power => energy / Mathf.Max(1f, repsPerSet * referenceMass * G * typicalRise); // 1 = full set of 5 kg
    public float Charge => Power * 3f;                                           // slingshot level (3 = full reach)
    public int Curls => Mathf.FloorToInt(Fill * repsPerSet + 0.001f);           // curls' worth banked right now
    public int CurlsCounted => curlsCounted;
    public bool IsLifting { get; private set; }                                 // a curl is going up right now
    public event Action<float> CurlCounted;                                      // joules this curl added
    public int SetNumber => setNumber;
    public int SetReps => setReps;
    public float RepVelocity => repVelocity;
    public float VelocityLoss => velocityLoss;
    public float FeltWeight => feltFactor;
    public bool CurlingRecently => Time.time - lastRepTime < setGap;
    public event Action<float, float, float> RepMeasured;
    public event Action<string> RepRejected;                                     // why a curl didn't count
    public int TooFastCount { get; private set; }                               // curls refused as too fast
    public bool UsesArm => arm != null && weightCue == WeightCue.ElbowAngle;                        // lifting speed (m/s), velocity loss, felt-weight target

    readonly CurlCounter counter = new();
    Transform rig, hand, head;
    OVRInput.Controller ctrl;
    Transform stoneVis;
    Renderer stoneRenderer;
    Vector3 stoneLocal, stoneVel, prevHandLocal;
    float shownFill = -1f;
    float feltTarget = 1f, upTime, upDist, lastRepTime = -100f;
    bool pending, pendingTooClose, drawnInit;
    float pendingUntil, pendingVel, pendingRise;
    // The curl check: a lagging copy of your hand's height must reach most of your real lift (test 12: checking the
    // estimated elbow angle refused 23 of 48 curls almost at random, because the angle estimate is noisy).
    float drawnY, drawnYVel, liftMinY = float.MaxValue, liftMaxY = float.MinValue, drawnMaxY = float.MinValue;
    [Tooltip("With the elbow-angle cue, the lagging hand height must reach this share of the real lift for a curl to count.")]
    public float catchUpShare = 0.7f;   // test 13: 0.85 refused 28 of 44 curls with 10 kg; 0.7 refuses only real flicks
    [Tooltip("Seconds after the hand turns down that the lagging dumbbell still has to reach the top.")]
    public float catchUpWindow = 0.5f;
    bool ready, rumbling, buzzing;
    Coroutine buzzRoutine;

    public void Init(Transform rigRoot, Transform stoneHand, Transform headTransform, OVRInput.Controller controller)
    {
        rig = rigRoot;
        hand = stoneHand;
        head = headTransform;
        ctrl = controller;

        if (stoneVis == null)
        {
            stoneVis = GameObject.CreatePrimitive(PrimitiveType.Sphere).transform;
            stoneVis.name = "Stone";
            Destroy(stoneVis.GetComponent<Collider>()); // purely visual, must not collect coins or block rays
            stoneRenderer = stoneVis.GetComponent<Renderer>();
        }

        stoneLocal = rig.InverseTransformPoint(hand.position);
        prevHandLocal = stoneLocal;
        stoneVel = Vector3.zero;
        counter.Reset();
        ready = true;
        UpdateLook();
    }

    // Move the weight to the other hand (used when only one controller is switched on).
    public void SetHand(Transform stoneHand, OVRInput.Controller controller)
    {
        if (!ready) return;
        if (controller != ctrl) OVRInput.SetControllerVibration(0f, 0f, ctrl);
        rumbling = false;
        hand = stoneHand;
        ctrl = controller;
        stoneLocal = rig.InverseTransformPoint(hand.position);
        prevHandLocal = stoneLocal;
        stoneVel = Vector3.zero;
        counter.Reset();
    }

    void Update()
    {
        if (!ready) return;
        float dt = Mathf.Min(Time.deltaTime, 0.03f);
        Vector3 handLocal = rig.InverseTransformPoint(hand.position);
        float riseSpeed = (handLocal.y - prevHandLocal.y) / Mathf.Max(dt, 1e-4f);
        prevHandLocal = handLocal;

        if (UsesArm) arm.Tick(dt, mass * feltFactor * heaviness);

        if (!chargingEnabled)
        {
            counter.Reset(); // start fresh when counting resumes, so a half-finished movement can't count
            upTime = upDist = 0f;
            pending = false;
            drawnInit = false;
            liftMinY = float.MaxValue; liftMaxY = drawnMaxY = float.MinValue;
        }
        else
        {
            // Lifting speed for the fatigue measure: only the upward part of the movement counts.
            if (riseSpeed > 0.05f) { upTime += dt; upDist += riseSpeed * dt; }
            // Hand relative to the head in the real room (rig space), so moving the rig never looks like a curl.
            Vector3 rel = handLocal - rig.InverseTransformPoint(head.position);

            // The lagging copy of your hand's height (same lag as the drawn arm: heavier = later).
            if (!drawnInit) { drawnY = rel.y; drawnYVel = 0f; drawnInit = true; }
            float om = 2f / Mathf.Max(0.02f, arm != null ? arm.Lag : 0.1f);
            drawnYVel += (om * om * (rel.y - drawnY) - 2f * om * drawnYVel) * dt;
            drawnY += drawnYVel * dt;
            liftMinY = Mathf.Min(liftMinY, rel.y);
            liftMaxY = Mathf.Max(liftMaxY, rel.y);
            drawnMaxY = Mathf.Max(drawnMaxY, drawnY);
            int result = counter.Step(rel);
            if (result > 0)
            {
                float v = upTime > 0.05f ? upDist / upTime : 0f;
                bool tooClose = Vector3.Distance(hand.position, head.position) < headSafetyRadius;
                if (UsesArm)
                {
                    // Elbow-angle cue: wait 0.35 s, the drawn arm may still be catching up.
                    pending = true;
                    pendingUntil = Time.time + catchUpWindow;
                    pendingVel = v;
                    pendingTooClose = tooClose;
                    pendingRise = counter.LastRise;
                }
                else Credit(v, tooClose, counter.LastRise);
            }
            else if (result < 0)
            {
                curlsRejected++;
                lastRejectReason = counter.LastReason;
                liftMinY = liftMaxY = rel.y;
                drawnMaxY = drawnY;
            }
            if (result != 0) upTime = upDist = 0f;

            // Did the lagging dumbbell reach the top? A quick flick with a heavy dumbbell doesn't.
            if (pending && Time.time >= pendingUntil)
            {
                pending = false;
                float lift = liftMaxY - liftMinY;
                bool caughtUp = lift > 0.05f && drawnMaxY - liftMinY >= catchUpShare * lift;
                if (caughtUp) Credit(pendingVel, pendingTooClose, pendingRise);
                else
                {
                    curlsRejected++;
                    TooFastCount++;
                    lastRejectReason = $"too fast for {mass:0} kg: lift over ~{Mathf.Max(0.3f, 1.5f * arm.Lag):0.0} s, or pause at the top";
                    Buzz(0.25f, 0.05f);
                    RepRejected?.Invoke(lastRejectReason);
                }
                liftMinY = liftMaxY = rel.y;
                drawnMaxY = drawnY;
            }
        }

        if (draining && energy > 0f) energy = Mathf.Max(0f, energy - Capacity / Mathf.Max(1f, drainSeconds) * dt);

        // Felt weight: back to normal after a rest; eased so the dumbbell never jumps.
        if (!CurlingRecently) feltTarget = 1f;
        feltFactor = Mathf.Lerp(feltFactor, feltTarget, 1f - Mathf.Exp(-dt / 0.6f));

        IsLifting = chargingEnabled && riseSpeed > 0.15f;

        // The gym's lifting rumble: on while the hand rises, scaled by the weight and the slope.
        bool rumbleNow = rumbleWhileLifting && chargingEnabled && riseSpeed > 0.15f && !buzzing;
        if (rumbleNow != rumbling)
        {
            rumbling = rumbleNow;
            float amp = Mathf.Clamp01(rumbleAmplitude * heaviness * feltFactor);
            OVRInput.SetControllerVibration(rumbleNow ? 0.6f : 0f, rumbleNow ? amp : 0f, ctrl);
        }

        UpdateStone(dt);
        if (Mathf.Abs(shownFill - Fill) > 0.01f) UpdateLook();
    }

    // The weight chases a point one sag-length below the hand with critical damping
    // (no bounce): acceleration = w^2 (target - position) - 2 w velocity, with w = 2 / lag.
    void UpdateStone(float dt)
    {
        float h = Mathf.Clamp(heaviness * feltFactor, 0.3f, 3f);
        float level = Mathf.Clamp01(Fill) * (sagByCurls.Length - 1);
        Vector3 target = rig.InverseTransformPoint(hand.position) + Vector3.down * (Sample(sagByCurls, level) * h);
        float lag = Sample(lagByCurls, Mathf.Clamp01(Fill) * (lagByCurls.Length - 1)) * h;
        float w = 2f / Mathf.Max(0.01f, lag);
        Vector3 acc = w * w * (target - stoneLocal) - 2f * w * stoneVel;
        stoneVel += acc * dt;
        stoneLocal += stoneVel * dt;

        Vector3 gap = stoneLocal - target;
        float limit = maxGap * Mathf.Clamp(h, 0.5f, 1.5f);
        if (gap.magnitude > limit) stoneLocal = target + gap.normalized * limit;

        stoneVis.position = rig.TransformPoint(stoneLocal);
    }

    // A curl that counts: credit its energy (unless the controller came too close to the face) and measure it.
    void Credit(float v, bool tooClose, float rise)
    {
        if (tooClose) { Buzz(1f, 0.3f); return; } // too close to the face: warning, no credit
        MeasureRep(v);
        if (energy < Capacity - 0.01f)
        {
            float joules = mass * G * Mathf.Clamp(rise, 0.2f, 0.6f);
            energy = Mathf.Min(Capacity, energy + joules);
            curlsCounted++;
            Buzz(0.6f, 0.12f);
            CurlCounted?.Invoke(joules);
        }
        else Buzz(0.15f, 0.05f); // the set is already full
    }

    // One counted curl: its mean lifting speed, the set's velocity loss, and the new felt-weight target.
    void MeasureRep(float v)
    {
        if (v <= 0.05f) return;
        if (Time.time - lastRepTime > setGap) { setNumber++; setReps = 0; refVelocity = 0f; }
        lastRepTime = Time.time;
        setReps++;
        repVelocity = v;
        if (setReps <= 2) { refVelocity = Mathf.Max(refVelocity, v); velocityLoss = 0f; }
        else velocityLoss = Mathf.Clamp01(1f - v / Mathf.Max(0.01f, refVelocity));
        feltTarget = fatigueMode switch
        {
            FatigueMode.EaseWhenTired => Mathf.Clamp(1f - fatigueGain * velocityLoss, minFelt, 1f),
            FatigueMode.HeavierWhenTired => Mathf.Clamp(1f + fatigueGain * velocityLoss, 1f, maxFelt),
            _ => 1f,
        };
        RepMeasured?.Invoke(v, velocityLoss, feltTarget);
    }

    public void SetFatigueMode(FatigueMode mode)
    {
        fatigueMode = mode;
        feltTarget = 1f;
    }

    static float Sample(float[] values, float x)
    {
        if (values == null || values.Length == 0) return 0f;
        x = Mathf.Clamp(x, 0f, values.Length - 1);
        int i = Mathf.FloorToInt(x);
        if (i >= values.Length - 1) return values[values.Length - 1];
        return Mathf.Lerp(values[i], values[i + 1], x - i);
    }

    void UpdateLook()
    {
        shownFill = Fill;
        if (stoneVis == null) return;
        float f = Mathf.Clamp01(Fill);
        stoneVis.localScale = Vector3.one * Mathf.Lerp(0.07f, 0.12f, f);
        stoneRenderer.material.color = Color.Lerp(new Color(0.55f, 0.55f, 0.6f), new Color(1f, 0.45f, 0.1f), f);
    }

    // Bonus energy (e.g. for making a basket), up to a full bar.
    public void AddEnergy(float joules) => energy = Mathf.Clamp(energy + joules, 0f, Capacity);

    public float SpendAll()
    {
        float used = energy;
        energy = 0f;
        return used;
    }

    public void ResetCharge()
    {
        energy = 0f;
        counter.Reset();
        UpdateLook();
    }

    public void SetVisible(bool visible)
    {
        if (stoneVis != null) stoneVis.gameObject.SetActive(visible);
    }

    // Where the (sagging, lagging) weight is drawn this frame, so another object, such as a
    // dumbbell, can follow it instead of the sphere. Updated even while the sphere is hidden.
    public Vector3 VisualPosition => UsesArm && arm.Ready ? arm.DrawnHand : stoneVis != null ? stoneVis.position : Vector3.zero;
    public Quaternion VisualRotation => UsesArm && arm.Ready ? arm.DrawnRotation : hand != null ? hand.rotation : Quaternion.identity;

    public void SetWeightCue(WeightCue cue) => weightCue = cue;

    // Make the weight feel like one fixed mass: the same sag and lag at every power level.
    public void SetFixedWeight(float sag, float lag)
    {
        for (int i = 0; i < sagByCurls.Length; i++) sagByCurls[i] = sag;
        for (int i = 0; i < lagByCurls.Length; i++) lagByCurls[i] = lag;
    }

    public void Buzz(float amplitude, float seconds)
    {
        if (buzzRoutine != null) StopCoroutine(buzzRoutine);
        buzzRoutine = StartCoroutine(BuzzRoutine(amplitude, seconds));
    }

    IEnumerator BuzzRoutine(float amplitude, float seconds)
    {
        buzzing = true;
        rumbling = false;
        OVRInput.SetControllerVibration(1f, amplitude, ctrl);
        yield return new WaitForSeconds(seconds);
        OVRInput.SetControllerVibration(0f, 0f, ctrl);
        buzzing = false;
    }
}
