using UnityEngine;

// A small stand with three virtual dumbbells (2, 5, 10 kg) that appears in front of you.
// Pick one up by touching it with the controller and holding still for half a second
// (or by squeezing the grip). The held dumbbell follows the curl stone, so heavier dumbbells
// sag lower and trail further behind your hand (pseudo-haptic weight, after Rietzler et al. 2018).
public class DumbbellStand : MonoBehaviour
{
    public static readonly float[] Masses = { 2f, 5f, 10f };
    static readonly float[] HeadSize = { 0.08f, 0.12f, 0.17f };
    // Second version, stronger: the first (1/4/10 cm, 0.05-0.11 s) was visible but did not feel different.
    // Breaking the Tracking (CHI 2018) rated offsets up to ~24 cm "good" and up to ~42 cm acceptable.
    static readonly float[] Sag = { 0.02f, 0.08f, 0.18f };   // metres below the hand at rest
    static readonly float[] Lag = { 0.05f, 0.12f, 0.22f };   // seconds the dumbbell trails the hand
    static readonly float[] MaxGap = { 0.15f, 0.28f, 0.40f }; // the most the dumbbell may trail behind the hand
    static readonly float[] Rumble = { 0.04f, 0.18f, 0.45f }; // controller vibration while lifting

    public float RumbleAmplitude => HeldIndex >= 0 ? Rumble[HeldIndex] : 0f;

    public float touchRadius = 0.13f, dwellSeconds = 0.5f;

    public int HeldIndex { get; private set; } = -1;
    public float HeldMass => HeldIndex >= 0 ? Masses[HeldIndex] : 0f;
    public bool Shown => standRoot != null && standRoot.gameObject.activeSelf;

    Transform rig, standRoot, fist;
    readonly Transform[] bells = new Transform[3];
    readonly Vector3[] slotLocal = new Vector3[3];
    float dwell; int dwellIndex = -1;

    public void Build(Transform rigRoot)
    {
        rig = rigRoot;
        standRoot = new GameObject("DumbbellStand").transform;
        standRoot.SetParent(rig, false);
        Color frame = new(0.18f, 0.19f, 0.21f), black = new(0.08f, 0.08f, 0.09f), steel = new(0.6f, 0.6f, 0.62f);
        Part(PrimitiveType.Cube, standRoot, new Vector3(0, 0.78f, 0), new Vector3(0.7f, 0.03f, 0.28f), frame);
        foreach (float x in new[] { -0.3f, 0.3f }) Part(PrimitiveType.Cube, standRoot, new Vector3(x, 0.39f, 0), new Vector3(0.04f, 0.78f, 0.04f), frame);

        for (int i = 0; i < 3; i++)
        {
            var db = new GameObject($"Dumbbell{Masses[i]}kg").transform;
            float d = HeadSize[i], half = 0.1f + d * 0.25f;
            Part(PrimitiveType.Cylinder, db, Vector3.zero, new Vector3(0.03f, half + 0.03f, 0.03f), steel);                // handle along local y
            Part(PrimitiveType.Cylinder, db, new Vector3(0, half, 0), new Vector3(d, 0.03f + d * 0.1f, d), black);        // heads
            Part(PrimitiveType.Cylinder, db, new Vector3(0, -half, 0), new Vector3(d, 0.03f + d * 0.1f, d), black);
            slotLocal[i] = new Vector3(-0.22f + i * 0.22f, 0.8f + d / 2f, 0);
            db.SetParent(standRoot, false);
            bells[i] = db;
            PutBack(i);

            var label = new GameObject("Label").AddComponent<TextMesh>();
            label.transform.SetParent(standRoot, false);
            label.transform.localPosition = slotLocal[i] + new Vector3(0, d / 2f + 0.09f, 0);
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.font = font; label.GetComponent<MeshRenderer>().material = font.material;
            label.text = $"{Masses[i]:0} kg"; label.fontSize = 64; label.characterSize = 0.006f;
            label.anchor = TextAnchor.MiddleCenter; label.color = new Color(1f, 0.6f, 0.2f);
        }
        standRoot.gameObject.SetActive(false);

        // A simple fist around the handle, so you see YOUR hand being pulled down by the weight.
        fist = new GameObject("Fist").transform;
        Color skin = new(0.87f, 0.68f, 0.55f);
        Part(PrimitiveType.Cube, fist, new Vector3(0.02f, 0, 0), new Vector3(0.09f, 0.1f, 0.08f), skin);   // knuckles around the handle
        Part(PrimitiveType.Cube, fist, new Vector3(-0.03f, 0.03f, 0.03f), new Vector3(0.03f, 0.06f, 0.03f), skin); // thumb
        Part(PrimitiveType.Cube, fist, new Vector3(0.06f, 0, -0.07f), new Vector3(0.06f, 0.08f, 0.14f), skin); // back of the hand / wrist
        fist.gameObject.SetActive(false);
    }

    // Show the stand 45 cm in front of the head (in the real room), facing you.
    public void Show(Vector3 headRig, float yawDeg)
    {
        Quaternion face = Quaternion.Euler(0, yawDeg, 0);
        Vector3 p = headRig + face * Vector3.forward * 0.45f;
        standRoot.localPosition = new Vector3(p.x, 0f, p.z);
        standRoot.localRotation = face;
        standRoot.gameObject.SetActive(true);
        for (int i = 0; i < 3; i++) if (i != HeldIndex) PutBack(i);
    }

    public void Hide() { if (standRoot != null) standRoot.gameObject.SetActive(false); }

    // Show or hide the dumbbell you're holding (with its fist), e.g. while your hand holds a basketball.
    public void SetHeldVisible(bool visible)
    {
        if (HeldIndex >= 0) bells[HeldIndex].gameObject.SetActive(visible);
    }

    // Call every frame while choosing. Returns true on the frame a dumbbell is picked up.
    public bool UpdateChoosing(Transform hand, OVRInput.Controller ctrl, StoneCharger stone)
    {
        int near = -1; float best = touchRadius;
        for (int i = 0; i < 3; i++)
        {
            if (i == HeldIndex) continue;
            float dist = Vector3.Distance(hand.position, bells[i].position);
            if (dist < best) { best = dist; near = i; }
        }
        if (near != dwellIndex) { dwellIndex = near; dwell = 0f; }
        if (near < 0) return false;

        dwell += Time.deltaTime;
        bool grip = OVRInput.Get(OVRInput.Axis1D.PrimaryHandTrigger, ctrl) > 0.7f;
        if (dwell < dwellSeconds && !grip) return false;

        Pick(near, stone);
        dwellIndex = -1; dwell = 0f;
        return true;
    }

    public void Pick(int i, StoneCharger stone)
    {
        if (HeldIndex >= 0) PutBack(HeldIndex);
        HeldIndex = i;
        bells[i].SetParent(rig, true);
        stone.SetFixedWeight(Sag[i], Lag[i]);
        stone.maxGap = MaxGap[i];
        stone.SetVisible(false);
        fist.SetParent(bells[i], false);
        fist.gameObject.SetActive(true);
        stone.Buzz(0.3f + 0.07f * i, 0.15f);
    }

    // The held dumbbell follows the (sagging, lagging) stone, with its handle through your fist.
    public void UpdateHeld(Transform hand, StoneCharger stone)
    {
        if (HeldIndex < 0) return;
        var b = bells[HeldIndex];
        b.position = stone.VisualPosition;
        b.rotation = stone.VisualRotation * Quaternion.Euler(40f, 0f, 0f); // the drawn hand (elbow-angle cue) or the real one
    }

    void PutBack(int i)
    {
        bells[i].SetParent(standRoot, false);
        bells[i].localPosition = slotLocal[i];
        bells[i].localRotation = Quaternion.Euler(90f, 0f, 0f); // lying down, handle pointing at you
    }

    static void Part(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Color c)
    {
        var go = GameObject.CreatePrimitive(type);
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().material.color = c;
    }
}
