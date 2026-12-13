using UnityEngine;

// A small stand with three stones (2, 5, 10 kg) that appears in front of you. (Until 13 Dec late these were
// dumbbells; the developer asked for "just a stone", with the same three weights.)
// Pick one up by touching it with the controller and holding still for half a second
// (or by squeezing the grip). The held stone follows the curl stone's sagging, lagging point, so heavier stones
// sag lower and trail further behind your hand (pseudo-haptic weight, after Rietzler et al. 2018). A drawn fist holds
// it (your stone hand's controller is hidden meanwhile), and it glows orange as your power bar fills.
public class DumbbellStand : MonoBehaviour
{
    public static readonly float[] Masses = { 2f, 5f, 10f };
    static readonly float[] StoneSize = { 0.10f, 0.13f, 0.17f };  // diameter (m): bigger for heavier, as real stones
    static readonly Color[] StoneColour = { new(0.62f, 0.6f, 0.57f), new(0.5f, 0.49f, 0.47f), new(0.38f, 0.37f, 0.36f) };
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
    readonly Transform[] bells = new Transform[3];          // the three stones (the name is from the dumbbell days)
    readonly Renderer[][] stoneParts = new Renderer[3][];
    readonly Vector3[] slotLocal = new Vector3[3];
    float dwell; int dwellIndex = -1;

    public void Build(Transform rigRoot)
    {
        rig = rigRoot;
        standRoot = new GameObject("StoneStand").transform;
        standRoot.SetParent(rig, false);
        Color frame = new(0.18f, 0.19f, 0.21f);
        Part(PrimitiveType.Cube, standRoot, new Vector3(0, 0.78f, 0), new Vector3(0.7f, 0.03f, 0.28f), frame);
        foreach (float x in new[] { -0.3f, 0.3f }) Part(PrimitiveType.Cube, standRoot, new Vector3(x, 0.39f, 0), new Vector3(0.04f, 0.78f, 0.04f), frame);

        for (int i = 0; i < 3; i++)
        {
            var st = new GameObject($"Stone{Masses[i]}kg").transform;
            float d = StoneSize[i];
            // A slightly flattened, lumpy sphere reads as a river stone.
            stoneParts[i] = new[]
            {
                Part(PrimitiveType.Sphere, st, Vector3.zero, new Vector3(d, d * 0.82f, d * 0.93f), StoneColour[i]),
                Part(PrimitiveType.Sphere, st, new Vector3(d * 0.18f, d * 0.12f, -d * 0.1f), new Vector3(d * 0.6f, d * 0.5f, d * 0.6f), StoneColour[i]),
            };
            slotLocal[i] = new Vector3(-0.22f + i * 0.22f, 0.795f + d * 0.41f, 0);
            st.SetParent(standRoot, false);
            bells[i] = st;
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

        // A simple fist gripping the stone from above, so you see YOUR hand being pulled down by the weight.
        fist = new GameObject("Fist").transform;
        Color skin = new(0.87f, 0.68f, 0.55f);
        Part(PrimitiveType.Cube, fist, new Vector3(0f, 0.025f, 0f), new Vector3(0.085f, 0.045f, 0.09f), skin);      // palm and knuckles on top
        Part(PrimitiveType.Cube, fist, new Vector3(0f, -0.01f, 0.045f), new Vector3(0.08f, 0.05f, 0.025f), skin);   // fingers over the front
        Part(PrimitiveType.Cube, fist, new Vector3(-0.045f, -0.005f, 0f), new Vector3(0.022f, 0.045f, 0.05f), skin); // thumb on the side
        Part(PrimitiveType.Cube, fist, new Vector3(0f, 0.03f, -0.07f), new Vector3(0.07f, 0.04f, 0.08f), skin);     // back of the hand, wrist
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
        fist.localPosition = new Vector3(0f, StoneSize[i] * 0.42f, 0f); // on top of the stone
        fist.localRotation = Quaternion.identity;
        fist.gameObject.SetActive(true);
        stone.Buzz(0.3f + 0.07f * i, 0.15f);
    }

    // The held stone follows the (sagging, lagging) weight point, turned like your hand, and glows as power fills.
    public void UpdateHeld(Transform hand, StoneCharger stone)
    {
        if (HeldIndex < 0) return;
        var b = bells[HeldIndex];
        b.position = stone.VisualPosition;
        b.rotation = stone.VisualRotation;
        Color c = Color.Lerp(StoneColour[HeldIndex], new Color(1f, 0.45f, 0.1f), 0.85f * Mathf.Clamp01(stone.Fill));
        foreach (Renderer r in stoneParts[HeldIndex]) r.material.color = c;
    }

    void PutBack(int i)
    {
        bells[i].SetParent(standRoot, false);
        bells[i].localPosition = slotLocal[i];
        bells[i].localRotation = Quaternion.identity;
        if (stoneParts[i] != null) foreach (Renderer r in stoneParts[i]) r.material.color = StoneColour[i];
    }

    static Renderer Part(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Color c)
    {
        var go = GameObject.CreatePrimitive(type);
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        var r = go.GetComponent<Renderer>();
        r.material.color = c;
        return r;
    }
}
