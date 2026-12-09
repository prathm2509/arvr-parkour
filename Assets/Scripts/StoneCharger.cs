using System.Collections;
using UnityEngine;

// The stone in your stone hand (demo version of Curl-Charged Stone).
// Each curl (hand rises 25 cm above the bottom of the movement, then comes back down)
// banks one step of energy, up to 3. The stone gets heavier as it fills:
// it sags lower and trails further behind your hand.
// LocomotionTechnique adds this component automatically, so you don't need to add it by hand.
public class StoneCharger : MonoBehaviour
{
    [Header("Curl detection")]
    [Tooltip("How far (m) the hand must rise above the bottom of the curl for it to count.")]
    public float countRise = 0.25f;
    [Tooltip("After a counted curl, the hand must come back within this distance (m) of the bottom before the next curl can count.")]
    public float rearmBand = 0.10f;
    [Tooltip("Minimum seconds between two counted curls.")]
    public float minInterval = 0.3f;
    [Tooltip("How fast (m/s) the 'bottom of the curl' estimate creeps upward, so a changed arm posture doesn't break counting.")]
    public float bottomCreep = 0.03f;
    [Tooltip("No credit if the controller comes this close (m) to the headset (safety).")]
    public float headSafetyRadius = 0.2f;
    public int maxCurls = 3;
    [Tooltip("Set by LocomotionTechnique: curls only count while you are standing and not aiming.")]
    public bool chargingEnabled = true;

    [Header("Look and feel (per charge level: empty, 1, 2, full)")]
    public float[] sagByCurls = { 0f, 0.02f, 0.07f, 0.15f };
    public float[] lagByCurls = { 0.05f, 0.065f, 0.09f, 0.11f };
    public float maxGap = 0.25f;

    [Header("Debug (read only)")]
    [SerializeField] int curls;
    [SerializeField] float rise;
    [SerializeField] bool armed = true;

    public int Curls => curls;

    Transform rig, hand, head;
    OVRInput.Controller ctrl;
    float bottomY, lastCount = -10f, disarmedSince;
    Transform stoneVis;
    Renderer stoneRenderer;
    Vector3 stoneLocal, stoneVel;
    bool ready;
    Coroutine buzzRoutine;

    public void Init(Transform rigRoot, Transform stoneHand, Transform headTransform, OVRInput.Controller controller)
    {
        rig = rigRoot;
        hand = stoneHand;
        head = headTransform;
        ctrl = controller;

        stoneVis = GameObject.CreatePrimitive(PrimitiveType.Sphere).transform;
        stoneVis.name = "Stone";
        Destroy(stoneVis.GetComponent<Collider>()); // purely visual, must not collect coins or block rays
        stoneRenderer = stoneVis.GetComponent<Renderer>();

        stoneLocal = rig.InverseTransformPoint(hand.position);
        bottomY = HandHeight();
        ready = true;
        UpdateLook();
    }

    // Hand height relative to the head, measured in the rig's own space,
    // so flying (which moves the rig) doesn't look like a curl.
    float HandHeight()
    {
        return rig.InverseTransformPoint(hand.position).y - rig.InverseTransformPoint(head.position).y;
    }

    void Update()
    {
        if (!ready) return;
        float dt = Mathf.Min(Time.deltaTime, 0.03f);
        float y = HandHeight();

        if (!chargingEnabled)
        {
            armed = true;
            bottomY = y;
            rise = 0f;
        }
        else if (armed)
        {
            bottomY = Mathf.Min(bottomY + bottomCreep * dt, y);
            rise = y - bottomY;
            if (rise > countRise && Time.time - lastCount > minInterval)
            {
                armed = false;
                disarmedSince = Time.time;
                lastCount = Time.time;
                bool tooClose = Vector3.Distance(hand.position, head.position) < headSafetyRadius;
                if (tooClose) Buzz(1f, 0.3f);                       // warning, no credit
                else if (curls < maxCurls) { curls++; UpdateLook(); Buzz(0.6f, 0.12f); }
                else Buzz(0.15f, 0.05f);                             // already full
            }
        }
        else
        {
            rise = y - bottomY;
            // Re-arm when the hand comes back down, or after 3 s if the posture changed.
            if (y < bottomY + rearmBand || Time.time - disarmedSince > 3f)
            {
                armed = true;
                bottomY = y;
            }
        }

        UpdateStone(dt);
    }

    // The stone chases a point one sag-length below the hand with critical damping
    // (no bounce): acceleration = w^2 (target - position) - 2 w velocity, with w = 2 / lag.
    void UpdateStone(float dt)
    {
        int i = Mathf.Clamp(curls, 0, sagByCurls.Length - 1);
        Vector3 target = rig.InverseTransformPoint(hand.position) + Vector3.down * sagByCurls[i];
        float w = 2f / Mathf.Max(0.01f, lagByCurls[i]);
        Vector3 acc = w * w * (target - stoneLocal) - 2f * w * stoneVel;
        stoneVel += acc * dt;
        stoneLocal += stoneVel * dt;

        Vector3 gap = stoneLocal - target;
        if (gap.magnitude > maxGap) stoneLocal = target + gap.normalized * maxGap;

        stoneVis.position = rig.TransformPoint(stoneLocal);
    }

    void UpdateLook()
    {
        if (stoneVis == null) return;
        float f = curls / (float)Mathf.Max(1, maxCurls);
        stoneVis.localScale = Vector3.one * Mathf.Lerp(0.07f, 0.12f, f);
        stoneRenderer.material.color = Color.Lerp(new Color(0.55f, 0.55f, 0.6f), new Color(1f, 0.45f, 0.1f), f);
    }

    public void ResetCharge()
    {
        curls = 0;
        armed = true;
        if (ready) bottomY = HandHeight();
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
