using System;
using System.Collections;
using UnityEngine;

// The stone in your hand: curls charge it, and it feels heavy.
//   ENERGY  every bicep curl banks mass x g x lift height. A full set (12 curls) fills the power bar; power makes your rowing
//           pulls stronger, charges the slingshot, and wears off while you move. Curls are counted by CurlCounter.
//   WEIGHT  is only shown: the stone hangs below your real hand (sag) and trails behind it (lag), more for heavier stones and
//           uphill, plus a rumble while you lift (after Rietzler et al., Breaking the Tracking, CHI 2018).
// The stone itself is drawn by StoneStand at VisualPosition.
public class StoneCharger : MonoBehaviour
{
    [Header("Energy")]
    [Tooltip("Mass (kg) of the stone in your hand; set when you pick one up.")]
    public float mass = 5f;
    [Tooltip("A full set: this many curls fill the power bar.")]
    public int repsPerSet = 12;
    [Tooltip("Lift height (m) of a typical curl; sizes the power bar.")]
    public float typicalRise = 0.35f;
    [Tooltip("Seconds a full power bar takes to wear off.")]
    public float drainSeconds = 45f;
    [Tooltip("The stone whose full set counts as power 1. Heavier stones give more power per curl.")]
    public float referenceMass = 5f;
    [Tooltip("No credit if the controller comes this close (m) to the headset (safety). In 135 recorded curls the closest was 0.22 m.")]
    public float headSafetyRadius = 0.2f;

    [Header("Set by the main script every frame")]
    [Tooltip("Curls count now: no button held on the stone hand, on the ground, no obstacle close by.")]
    public bool chargingEnabled = true;
    [Tooltip("Power wears off now (while you move, not before the start or at stations).")]
    public bool draining = false;
    [Tooltip("Multiplies sag, lag and rumble: above 1 uphill, below 1 downhill.")]
    public float heaviness = 1f;

    const float G = 9.81f;
    float energy;
    public float Energy => energy;                                               // joules banked
    public float Capacity => Mathf.Max(1f, repsPerSet * mass * G * typicalRise); // a full set with this stone
    public float Fill => energy / Capacity;                                      // 0..1, the power bar
    public float Power => energy / Mathf.Max(1f, repsPerSet * referenceMass * G * typicalRise); // 1 = a full set with 5 kg
    public float Charge => Power * 3f;                                           // slingshot level (3 = full reach)
    public int Curls => Mathf.FloorToInt(Fill * repsPerSet + 0.001f);            // curls' worth banked right now
    public int CurlsCounted { get; private set; }
    public bool IsLifting { get; private set; }                                  // a curl is going up right now
    public bool CurlingRecently => Time.time - lastCurl < 6f;
    public event Action<float> CurlCounted;                                      // joules this curl added
    public event Action<float> CurlSpeed;                                        // its mean lifting speed (m/s), for the log

    // Where the sagging, lagging stone is now.
    public Vector3 VisualPosition => rig != null ? rig.TransformPoint(stoneLocal) : Vector3.zero;
    public Quaternion VisualRotation => hand != null ? hand.rotation : Quaternion.identity;

    readonly CurlCounter counter = new();
    Transform rig, hand, head;
    OVRInput.Controller ctrl;
    Vector3 stoneLocal, stoneVel, prevHandLocal;
    float sag, lag = 0.05f, maxGap = 0.25f, rumble = 0.18f;
    float upTime, upDist, lastCurl = -100f;
    bool ready, rumbling, buzzing;
    Coroutine buzzRoutine;

    public void Init(Transform rigRoot, Transform stoneHand, Transform headTransform, OVRInput.Controller controller)
    {
        rig = rigRoot;
        head = headTransform;
        ctrl = controller;
        ready = true;
        SetHand(stoneHand, controller);
    }

    // Move the weight to the other hand (when only one controller is switched on).
    public void SetHand(Transform stoneHand, OVRInput.Controller controller)
    {
        if (!ready) return;
        if (controller != ctrl) OVRInput.SetControllerVibration(0f, 0f, ctrl);
        rumbling = false;
        hand = stoneHand;
        ctrl = controller;
        stoneLocal = prevHandLocal = rig.InverseTransformPoint(hand.position);
        stoneVel = Vector3.zero;
        counter.Reset();
    }

    // How this stone feels: metres it hangs below the hand, seconds it trails, the most it may trail (m), vibration while lifting.
    public void SetWeight(float kg, float sagMetres, float lagSeconds, float gapMetres, float vibration)
    {
        mass = kg; sag = sagMetres; lag = lagSeconds; maxGap = gapMetres; rumble = vibration;
    }

    void Update()
    {
        if (!ready) return;
        float dt = Mathf.Min(Time.deltaTime, 0.03f);
        Vector3 handLocal = rig.InverseTransformPoint(hand.position);
        float riseSpeed = (handLocal.y - prevHandLocal.y) / Mathf.Max(dt, 1e-4f);
        prevHandLocal = handLocal;

        if (!chargingEnabled)
        {
            counter.Reset(); // start fresh when counting resumes, so a half-finished movement can't count
            upTime = upDist = 0f;
        }
        else
        {
            if (riseSpeed > 0.05f) { upTime += dt; upDist += riseSpeed * dt; }
            // Hand relative to the head in the real room (rig space), so moving the rig never looks like a curl.
            int result = counter.Step(handLocal - rig.InverseTransformPoint(head.position));
            if (result > 0) Credit();
            if (result != 0) upTime = upDist = 0f;
        }

        if (draining && energy > 0f) energy = Mathf.Max(0f, energy - Capacity / Mathf.Max(1f, drainSeconds) * dt);
        IsLifting = chargingEnabled && riseSpeed > 0.15f;

        bool rumbleNow = IsLifting && !buzzing;
        if (rumbleNow != rumbling)
        {
            rumbling = rumbleNow;
            OVRInput.SetControllerVibration(rumbleNow ? 0.6f : 0f, rumbleNow ? Mathf.Clamp01(rumble * heaviness) : 0f, ctrl);
        }
        MoveStone(dt, handLocal);
    }

    // The stone chases a point one sag-length below the hand with critical damping (no bounce):
    // acceleration = w^2 (target - position) - 2 w velocity, with w = 2 / lag.
    void MoveStone(float dt, Vector3 handLocal)
    {
        float h = Mathf.Clamp(heaviness, 0.3f, 3f);
        Vector3 target = handLocal + Vector3.down * (sag * h);
        float w = 2f / Mathf.Max(0.01f, lag * h);
        stoneVel += (w * w * (target - stoneLocal) - 2f * w * stoneVel) * dt;
        stoneLocal += stoneVel * dt;
        Vector3 gap = stoneLocal - target;
        float limit = maxGap * Mathf.Clamp(h, 0.5f, 1.5f);
        if (gap.magnitude > limit) stoneLocal = target + gap.normalized * limit;
    }

    // A counted curl: bank its energy, unless the controller came too close to the face (a warning instead).
    void Credit()
    {
        if (Vector3.Distance(hand.position, head.position) < headSafetyRadius) { Buzz(1f, 0.3f); return; }
        lastCurl = Time.time;
        CurlSpeed?.Invoke(upTime > 0.05f ? upDist / upTime : 0f);
        if (energy >= Capacity - 0.01f) { Buzz(0.15f, 0.05f); return; } // the bar is already full
        float joules = mass * G * Mathf.Clamp(counter.LastRise, 0.2f, 0.6f);
        energy = Mathf.Min(Capacity, energy + joules);
        CurlsCounted++;
        Buzz(0.6f, 0.12f);
        CurlCounted?.Invoke(joules);
    }

    // Bonus energy (for a T locked at a station), up to a full bar.
    public void AddEnergy(float joules) => energy = Mathf.Clamp(energy + joules, 0f, Capacity);

    // A slingshot launch uses all of it.
    public float SpendAll()
    {
        float used = energy;
        energy = 0f;
        return used;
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
