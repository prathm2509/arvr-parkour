using UnityEngine;

// Elbow-angle weight (11 Dec, the professor's suggestion: "use inverse kinematics to estimate the elbow position and add
// an angular offset"). From the headset and the controller only:
//   1. Body size from your standing eye height (height = eye height / 0.936), arm segments from standard proportions:
//      upper arm 0.186 x height, elbow to grip 0.20 x height.
//   2. Shoulder: 25 cm below the eyes and 18 cm to the side of your dumbbell hand, following your head's heading
//      (not its tilt, so looking down doesn't move your shoulders).
//   3. Elbow: two-bone inverse kinematics. Given shoulder, hand and the two lengths, the elbow lies on a circle; the
//      point nearest a "pole" below, behind and outside the shoulder is chosen (elbows hang down and back).
//   4. Your real elbow bend (flexion: 0 = straight arm) is the angle between upper arm and forearm.
//   5. The DRAWN forearm bends less and later than yours: its angle chases gain x your angle with a lag (a critically
//      damped spring). A heavier dumbbell (mass x felt weight x slope) means a lower gain and a longer lag.
//      The offset is added to the drawn elbow angle, and the dumbbell and fist are drawn at the drawn hand.
//   6. StoneCharger checks each curl with the same lag applied to your hand's height (more reliable than the estimated
//      angle, test 12): a quick flick with a heavy dumbbell doesn't count, so you have to curl slowly and under control.
// Pseudo-haptic weight by a control/display ratio, as in Rietzler et al. CHI 2018 (positional) and Moosavi et al. 2023
// (lifting), here applied to the elbow joint angle instead of the hand position.
public class ArmModel : MonoBehaviour
{
    [Header("Weight to arm behaviour (W = mass x felt weight x slope, in kg)")]
    [Tooltip("Drawn bend = gain x real bend; gain = 1 - gainPerKg x W (at least minGain).")]
    public float gainPerKg = 0.012f;
    public float minGain = 0.8f;
    [Tooltip("Lag (s) of the drawn bend = baseLag + lagPerKg x W.")]
    public float baseLag = 0.04f;
    public float lagPerKg = 0.03f;
    [Tooltip("Draw the estimated arm (upper arm, forearm).")]
    public bool drawArm = true;

    [Header("Debug (read only)")]
    [SerializeField] float eyeHeight;      // standing eye height (m), from the first frames, then the highest since
    [SerializeField] float realFlexion;    // degrees
    [SerializeField] float drawnFlexion;   // degrees
    [SerializeField] float gain = 1f;
    [SerializeField] float lag = 0.1f;

    public Vector3 Shoulder { get; private set; }
    public Vector3 Elbow { get; private set; }
    public Vector3 DrawnHand { get; private set; }
    public Quaternion DrawnRotation { get; private set; }
    public float RealFlexion => realFlexion;
    public float DrawnFlexion => drawnFlexion;
    public float Gain => gain;
    public float Lag => lag;      // seconds; StoneCharger's curl check uses the same lag
    public bool Ready { get; private set; }

    Transform rig, head, hand;
    bool rightSide;
    float drawnVel, upperLen = 0.32f, foreLen = 0.34f;
    Transform upperVis, foreVis;

    public void Init(Transform rigRoot, Transform headTransform)
    {
        rig = rigRoot;
        head = headTransform;
        Color skin = new(0.87f, 0.68f, 0.55f);
        upperVis = Limb("UpperArm", 0.075f, new Color(skin.r, skin.g, skin.b) * 0.92f);
        foreVis = Limb("Forearm", 0.065f, skin);
        SetVisible(false);
    }

    public void SetHand(Transform stoneHand, bool isRight)
    {
        hand = stoneHand;
        rightSide = isRight;
        Ready = false; // re-settle the drawn bend for the new hand
    }

    public void SetVisible(bool visible)
    {
        bool show = visible && drawArm;
        if (upperVis != null) upperVis.gameObject.SetActive(show);
        if (foreVis != null) foreVis.gameObject.SetActive(show);
    }

    // weightKg: mass x felt weight x slope.
    public void Tick(float dt, float weightKg)
    {
        if (rig == null || hand == null) return;
        dt = Mathf.Clamp(dt, 1e-4f, 0.05f);

        // 1. Body size from the standing eye height (the highest the head has been, eased so a squat doesn't shrink you).
        float eye = rig.InverseTransformPoint(head.position).y;
        if (eyeHeight <= 0f) eyeHeight = Mathf.Max(1.2f, eye);
        else if (eye > eyeHeight) eyeHeight = Mathf.Lerp(eyeHeight, eye, 1f - Mathf.Exp(-dt / 2f));
        float height = Mathf.Clamp(eyeHeight / 0.936f, 1.4f, 2.1f);
        upperLen = 0.186f * height;
        foreLen = 0.20f * height;

        // 2. Shoulder from the head's heading.
        Vector3 fwd = head.forward; fwd.y = 0f;
        fwd = fwd.sqrMagnitude > 1e-4f ? fwd.normalized : rig.forward;
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        float side = rightSide ? 1f : -1f;
        Shoulder = head.position + Vector3.down * 0.25f + right * (0.18f * side) - fwd * 0.05f;

        // 3. Elbow by two-bone inverse kinematics, with a pole below, behind and outside the shoulder.
        Vector3 toHand = hand.position - Shoulder;
        float d = Mathf.Clamp(toHand.magnitude, Mathf.Abs(upperLen - foreLen) + 0.01f, upperLen + foreLen - 0.001f);
        Vector3 n = toHand.sqrMagnitude > 1e-6f ? toHand.normalized : Vector3.down;
        Vector3 pole = Shoulder + Vector3.down * 0.4f - fwd * 0.15f + right * (0.12f * side);
        Vector3 p = pole - Shoulder; p -= n * Vector3.Dot(p, n);
        p = p.sqrMagnitude > 1e-6f ? p.normalized : Vector3.Cross(n, right).normalized;
        float along = (upperLen * upperLen - foreLen * foreLen + d * d) / (2f * d);
        float radius = Mathf.Sqrt(Mathf.Max(0f, upperLen * upperLen - along * along));
        Elbow = Shoulder + n * along + p * radius;

        // 4. Real bend, in the arm's plane: u along the upper arm, w across it toward the forearm.
        Vector3 u = (Elbow - Shoulder).normalized;
        Vector3 f = (hand.position - Elbow).normalized;
        Vector3 w = f - u * Vector3.Dot(f, u);
        w = w.sqrMagnitude > 1e-6f ? w.normalized : p;
        realFlexion = Mathf.Atan2(Vector3.Dot(f, w), Vector3.Dot(f, u)) * Mathf.Rad2Deg;

        // 5. Drawn bend: chases gain x real bend with a lag; heavier = lower gain, longer lag.
        gain = Mathf.Clamp(1f - gainPerKg * Mathf.Max(0f, weightKg), minGain, 1f);
        lag = baseLag + lagPerKg * Mathf.Max(0f, weightKg);
        float target = gain * realFlexion;
        if (!Ready) { drawnFlexion = target; drawnVel = 0f; Ready = true; }
        float om = 2f / Mathf.Max(0.02f, lag);
        drawnVel += (om * om * (target - drawnFlexion) - 2f * om * drawnVel) * dt;
        drawnFlexion += drawnVel * dt;

        float a = drawnFlexion * Mathf.Deg2Rad;
        Vector3 drawnFore = u * Mathf.Cos(a) + w * Mathf.Sin(a);
        DrawnHand = Elbow + drawnFore * foreLen;
        // The hand's own orientation, turned about the elbow axis by the difference between drawn and real bend.
        Vector3 axis = Vector3.Cross(u, w);
        DrawnRotation = Quaternion.AngleAxis(drawnFlexion - realFlexion, axis) * hand.rotation;

        if (upperVis != null && upperVis.gameObject.activeSelf)
        {
            PlaceLimb(upperVis, Shoulder, Elbow);
            PlaceLimb(foreVis, Elbow, DrawnHand);
        }
    }

    // A curl's drawn arm has caught up when its bend reached this share of where it was heading (gain x real bend).
    public bool CaughtUp(float drawnPeak, float realPeak, float share = 0.9f) => drawnPeak >= share * gain * realPeak;

    Transform Limb(string name, float thickness, Color c)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        Destroy(go.GetComponent<Collider>()); // drawn only: never collects coins or blocks anything
        go.name = name;
        go.GetComponent<Renderer>().material.color = c;
        go.transform.localScale = new Vector3(thickness, 0.15f, thickness);
        return go.transform;
    }

    static void PlaceLimb(Transform limb, Vector3 from, Vector3 to)
    {
        Vector3 d = to - from;
        float len = d.magnitude;
        if (len < 1e-4f) return;
        limb.position = (from + to) * 0.5f;
        limb.rotation = Quaternion.FromToRotation(Vector3.up, d / len);
        Vector3 s = limb.localScale;
        limb.localScale = new Vector3(s.x, len * 0.5f, s.z); // a capsule is 2 units tall at scale 1
    }
}
