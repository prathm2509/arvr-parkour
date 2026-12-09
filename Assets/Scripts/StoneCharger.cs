using System;
using System.Collections;
using UnityEngine;

// The stone in your stone hand.
// Each bicep curl adds one unit of charge (up to 3). Curls are counted with the strict rule from the
// 29 Nov 2026 gym test (CurlCounter: 35 of 35 curls counted, 35 of 35 shoulder raises rejected).
// The fuller the stone, the heavier it looks: it sags lower and trails further behind your hand
// (sag + lag was the strongest weight cue in the 30 Nov cue study).
// Rowing (StoneRow) spends the charge a little at a time; the slingshot spends all of it at once.
// LocomotionTechnique adds this component automatically, so you don't need to add it by hand.
public class StoneCharger : MonoBehaviour
{
    [Header("Charge")]
    [Tooltip("Charge added by one counted curl.")]
    public float chargePerCurl = 1f;
    public float maxCharge = 3f;
    [Tooltip("No credit if the controller comes this close (m) to the headset (safety). In 135 recorded curls the closest was 0.22 m.")]
    public float headSafetyRadius = 0.2f;
    [Tooltip("Set by LocomotionTechnique: curls only count while the stone hand holds no button and you are on the ground.")]
    public bool chargingEnabled = true;

    [Header("Look and feel (by charge: empty, 1, 2, full; values in between are blended)")]
    public float[] sagByCurls = { 0f, 0.02f, 0.07f, 0.15f };
    public float[] lagByCurls = { 0.05f, 0.065f, 0.09f, 0.11f };
    public float maxGap = 0.25f;

    [Header("Debug (read only)")]
    [SerializeField] float charge;
    [SerializeField] int curlsCounted;
    [SerializeField] int curlsRejected;
    [SerializeField] string lastRejectReason = "";

    public float Charge => charge;
    public float Fill => maxCharge > 0f ? charge / maxCharge : 0f;
    public int Curls => Mathf.FloorToInt(charge + 0.001f); // whole units banked
    public int CurlsCounted => curlsCounted;
    public event Action CurlCounted;

    readonly CurlCounter counter = new();
    Transform rig, hand, head;
    OVRInput.Controller ctrl;
    Transform stoneVis;
    Renderer stoneRenderer;
    Vector3 stoneLocal, stoneVel;
    float shownCharge = -1f;
    bool ready;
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
        stoneVel = Vector3.zero;
        counter.Reset();
        ready = true;
        UpdateLook();
    }

    // Move the stone to the other hand (used when only one controller is switched on).
    public void SetHand(Transform stoneHand, OVRInput.Controller controller)
    {
        if (!ready) return;
        if (controller != ctrl) OVRInput.SetControllerVibration(0f, 0f, ctrl);
        hand = stoneHand;
        ctrl = controller;
        stoneLocal = rig.InverseTransformPoint(hand.position);
        stoneVel = Vector3.zero;
        counter.Reset();
    }

    void Update()
    {
        if (!ready) return;
        float dt = Mathf.Min(Time.deltaTime, 0.03f);

        if (!chargingEnabled)
        {
            counter.Reset(); // start fresh when counting resumes, so a half-finished movement can't count
        }
        else
        {
            // Hand relative to the head in the real room (rig space), so moving the rig never looks like a curl.
            Vector3 rel = rig.InverseTransformPoint(hand.position) - rig.InverseTransformPoint(head.position);
            int result = counter.Step(rel);
            if (result > 0)
            {
                if (Vector3.Distance(hand.position, head.position) < headSafetyRadius)
                {
                    Buzz(1f, 0.3f); // too close to the face: warning, no credit
                }
                else if (charge < maxCharge - 0.001f)
                {
                    charge = Mathf.Min(maxCharge, charge + chargePerCurl);
                    curlsCounted++;
                    Buzz(0.6f, 0.12f);
                    CurlCounted?.Invoke();
                }
                else
                {
                    Buzz(0.15f, 0.05f); // already full
                }
            }
            else if (result < 0)
            {
                curlsRejected++;
                lastRejectReason = counter.LastReason;
            }
        }

        UpdateStone(dt);
        if (Mathf.Abs(shownCharge - charge) > 0.01f) UpdateLook();
    }

    // The stone chases a point one sag-length below the hand with critical damping
    // (no bounce): acceleration = w^2 (target - position) - 2 w velocity, with w = 2 / lag.
    void UpdateStone(float dt)
    {
        float level = Fill * (sagByCurls.Length - 1);
        Vector3 target = rig.InverseTransformPoint(hand.position) + Vector3.down * Sample(sagByCurls, level);
        float w = 2f / Mathf.Max(0.01f, Sample(lagByCurls, Fill * (lagByCurls.Length - 1)));
        Vector3 acc = w * w * (target - stoneLocal) - 2f * w * stoneVel;
        stoneVel += acc * dt;
        stoneLocal += stoneVel * dt;

        Vector3 gap = stoneLocal - target;
        if (gap.magnitude > maxGap) stoneLocal = target + gap.normalized * maxGap;

        stoneVis.position = rig.TransformPoint(stoneLocal);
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
        shownCharge = charge;
        if (stoneVis == null) return;
        float f = Fill;
        stoneVis.localScale = Vector3.one * Mathf.Lerp(0.07f, 0.12f, f);
        stoneRenderer.material.color = Color.Lerp(new Color(0.55f, 0.55f, 0.6f), new Color(1f, 0.45f, 0.1f), f);
    }

    // Use up to this much charge; returns how much was actually used.
    public float Spend(float amount)
    {
        float used = Mathf.Clamp(amount, 0f, charge);
        charge -= used;
        return used;
    }

    public float SpendAll()
    {
        float used = charge;
        charge = 0f;
        return used;
    }

    public void ResetCharge()
    {
        charge = 0f;
        counter.Reset();
        UpdateLook();
    }

    public void SetVisible(bool visible)
    {
        if (stoneVis != null) stoneVis.gameObject.SetActive(visible);
    }

    // Where the (sagging, lagging) stone is drawn this frame, so another object, such as a
    // dumbbell, can follow it instead of the sphere. Updated even while the sphere is hidden.
    public Vector3 VisualPosition => stoneVis != null ? stoneVis.position : Vector3.zero;

    // Make the stone feel like one fixed weight: the same sag and lag at every charge level.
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
        OVRInput.SetControllerVibration(1f, amplitude, ctrl);
        yield return new WaitForSeconds(seconds);
        OVRInput.SetControllerVibration(0f, 0f, ctrl);
    }
}
