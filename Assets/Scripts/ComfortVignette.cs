using UnityEngine;

// Comfort vignette: the edges of your view fade dark while you move fast or speed up, and clear again when you slow
// down. Narrowing the field of view during virtual motion is a well-tested way to reduce VR sickness
// (e.g. Fernandes and Feiner 2016). Added after test 9 (11 Dec): dizziness and headache once speeds reached 8-9 m/s.
// A head-locked ring 25 cm in front of your eyes: clear in the middle, dark at the edges. Its strength (0-1) follows
// your speed and acceleration; at full strength about the middle 70 degrees stays clear.
// LocomotionTechnique adds this component and calls Tick every frame.
public class ComfortVignette : MonoBehaviour
{
    public bool vignetteOn = true;
    [Tooltip("Speed (m/s) where the vignette starts, and the speed where it reaches full strength.")]
    public float startSpeed = 2.5f;
    public float fullSpeed = 6.5f;
    [Tooltip("Acceleration (m/s^2) that alone gives full strength.")]
    public float fullAcceleration = 6f;
    [Range(0f, 1f)] public float maxStrength = 0.85f;

    [Header("Debug (read only)")]
    [SerializeField] float strength;

    Transform ring;
    Material mat;
    float lastSpeed;

    public void Init(Transform centerEye)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Destroy(go.GetComponent<Collider>());
        go.name = "ComfortVignette";
        ring = go.transform;
        ring.SetParent(centerEye, false);
        ring.localPosition = new Vector3(0f, 0f, 0.25f);
        ring.localRotation = Quaternion.identity;
        mat = new Material(Shader.Find("Sprites/Default")) { mainTexture = RingTexture(), color = new Color(0f, 0f, 0f, 0f) };
        mat.renderQueue = 4000; // drawn after the world
        go.GetComponent<Renderer>().material = mat;
        go.SetActive(false);
    }

    // speed: how fast you're moving (m/s), rowing, rolling or flying.
    public void Tick(float dt, float speed)
    {
        if (ring == null) return;
        dt = Mathf.Max(dt, 1e-4f);
        float accel = Mathf.Abs(speed - lastSpeed) / dt;
        lastSpeed = speed;
        float target = 0f;
        if (vignetteOn)
            target = Mathf.Clamp01(Mathf.Clamp01((speed - startSpeed) / Mathf.Max(0.1f, fullSpeed - startSpeed))
                                   + 0.5f * Mathf.Clamp01(accel / fullAcceleration)) * maxStrength;
        // Close in quickly, open up slowly (a flickering vignette is worse than none).
        strength = Mathf.Lerp(strength, target, 1f - Mathf.Exp(-dt / (target > strength ? 0.2f : 0.6f)));

        bool show = strength > 0.02f;
        if (ring.gameObject.activeSelf != show) ring.gameObject.SetActive(show);
        if (!show) return;
        mat.color = new Color(0f, 0f, 0f, Mathf.Clamp01(strength * 1.15f));
        // A bigger ring = a wider clear middle. Shrink it as the strength grows.
        ring.localScale = Vector3.one * Mathf.Lerp(1.7f, 1.0f, strength);
    }

    // Clear inside ~35% of the radius, fully dark from ~85% outward, smooth in between.
    static Texture2D RingTexture()
    {
        const int n = 256;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.35f, 0.85f, r));
                px[y * n + x] = new Color(0f, 0f, 0f, a);
            }
        tex.SetPixels(px);
        tex.Apply();
        return tex;
    }
}
