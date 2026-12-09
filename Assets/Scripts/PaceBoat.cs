using System.Collections.Generic;
using UnityEngine;

// Pace boat: a glowing orb that runs each section's coin line at a target pace, like the pace boat on a
// rowing machine. When a section starts, its path is built from where you are, through that section's coins
// (coins close together, such as a row of 3, count as one point), to the section's station, where it waits.
// GapSeconds says how far behind (positive) or ahead (negative) of the pace you are.
// LocomotionTechnique adds this component automatically and starts each section.
public class PaceBoat : MonoBehaviour
{
    [Tooltip("Off since the 9 Dec test: the user found it made the game harder to play.")]
    public bool paceOn = false;
    [Tooltip("Pace (m/s) in sections 1, 2 and 3.")]
    public float[] speedBySection = { 2.6f, 2.2f, 3.0f };
    [Tooltip("Coins closer together than this (m) count as one point on the path.")]
    public float clusterRadius = 3f;

    [Header("Debug (read only)")]
    [SerializeField] int section;
    [SerializeField] int pathPoints;
    [SerializeField] float pathLength;
    [SerializeField] float gapSeconds;

    public bool Running => running;
    public bool AtStation => atStation;
    public float GapSeconds => gapSeconds; // positive = you are behind the pace
    public int Section => section;

    readonly List<Vector3> path = new();
    readonly List<float> cum = new();
    Transform head, orb, labelT;
    TrailRenderer trail;
    bool running, atStation;
    float speed, startTime;

    public void Init(Transform headTransform)
    {
        head = headTransform;
        MakeOrb();
        orb.gameObject.SetActive(false);
    }

    public void StartSection(int s, Vector3 from, GameObject coinsParent, GameObject station)
    {
        section = s;
        atStation = false;
        if (!paceOn || s < 1) { Stop(); return; }
        speed = speedBySection[Mathf.Clamp(s - 1, 0, speedBySection.Length - 1)];
        BuildPath(from, coinsParent, station);
        startTime = Time.time;
        gapSeconds = 0f;
        running = path.Count >= 2;
        orb.gameObject.SetActive(running);
        if (running)
        {
            orb.position = path[0];
            trail.Clear();
        }
    }

    // You arrived at the station: freeze the gap (that's your result for the section).
    public void ReachedStation()
    {
        if (!running) return;
        running = false;
        atStation = true;
    }

    public void Stop()
    {
        running = false;
        atStation = false;
        if (orb != null) orb.gameObject.SetActive(false);
    }

    void Update()
    {
        if (orb == null || !orb.gameObject.activeSelf) return;
        if (labelT != null && head != null)
        {
            Vector3 look = labelT.position - head.position;
            if (look.sqrMagnitude > 1e-4f) labelT.rotation = Quaternion.LookRotation(look, Vector3.up);
        }
        if (!running) return;

        float t = Time.time - startTime;
        float ghost = Mathf.Min(speed * t, pathLength);
        orb.position = PointAt(ghost) + Vector3.up * (0.08f * Mathf.Sin(t * 4f));
        gapSeconds = t - PlayerProgress() / Mathf.Max(0.1f, speed);
    }

    void BuildPath(Vector3 from, GameObject coinsParent, GameObject station)
    {
        // 1. Coin positions, grouped.
        var clusters = new List<Vector3>();
        var counts = new List<int>();
        if (coinsParent != null)
        {
            foreach (Transform c in coinsParent.GetComponentsInChildren<Transform>(true))
            {
                if (!c.CompareTag("coin")) continue;
                Vector3 p = c.position;
                int found = -1;
                for (int i = 0; i < clusters.Count; i++)
                    if (Vector3.Distance(clusters[i], p) < clusterRadius) { found = i; break; }
                if (found < 0) { clusters.Add(p); counts.Add(1); }
                else { counts[found]++; clusters[found] += (p - clusters[found]) / counts[found]; }
            }
        }

        // 2. Chain them: always go to the nearest point not yet visited.
        path.Clear();
        path.Add(from);
        Vector3 cur = from;
        while (clusters.Count > 0)
        {
            int best = 0;
            float bestD = float.MaxValue;
            for (int i = 0; i < clusters.Count; i++)
            {
                float d = WeightedDistance(cur, clusters[i]);
                if (d < bestD) { bestD = d; best = i; }
            }
            cur = clusters[best];
            path.Add(cur);
            clusters.RemoveAt(best);
        }

        // 3. End at the station, where the orb waits.
        if (station != null) path.Add(station.transform.position + Vector3.up * 1.5f);

        cum.Clear();
        cum.Add(0f);
        for (int i = 1; i < path.Count; i++) cum.Add(cum[i - 1] + Vector3.Distance(path[i - 1], path[i]));
        pathLength = cum[cum.Count - 1];
        pathPoints = path.Count;
    }

    // Height matters less than ground distance (the coins float at different heights).
    static float WeightedDistance(Vector3 a, Vector3 b)
    {
        Vector3 d = b - a;
        return Mathf.Sqrt(d.x * d.x + d.z * d.z + 0.3f * d.y * d.y);
    }

    Vector3 PointAt(float dist)
    {
        for (int i = 1; i < path.Count; i++)
        {
            if (dist <= cum[i])
            {
                float seg = cum[i] - cum[i - 1];
                float f = seg > 1e-4f ? (dist - cum[i - 1]) / seg : 1f;
                return Vector3.Lerp(path[i - 1], path[i], f);
            }
        }
        return path[path.Count - 1];
    }

    // How far along the path you are: the closest point on any segment to your head.
    float PlayerProgress()
    {
        Vector3 p = head.position;
        float bestD = float.MaxValue, bestProgress = 0f;
        for (int i = 1; i < path.Count; i++)
        {
            Vector3 a = path[i - 1], b = path[i], ab = b - a;
            float len2 = ab.sqrMagnitude;
            float f = len2 > 1e-6f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / len2) : 0f;
            float d = WeightedDistance(p, a + ab * f);
            if (d < bestD) { bestD = d; bestProgress = cum[i - 1] + f * (cum[i] - cum[i - 1]); }
        }
        return bestProgress;
    }

    void MakeOrb()
    {
        Material glow = new(Shader.Find("Sprites/Default")) { color = new Color(0.35f, 0.9f, 1f, 0.8f) };

        orb = GameObject.CreatePrimitive(PrimitiveType.Sphere).transform;
        orb.name = "PaceBoat";
        Destroy(orb.GetComponent<Collider>()); // must never collect coins or block anything
        orb.localScale = Vector3.one * 0.4f;
        orb.GetComponent<Renderer>().material = glow;

        trail = orb.gameObject.AddComponent<TrailRenderer>();
        trail.material = glow;
        trail.time = 1.2f;
        trail.widthMultiplier = 0.3f;
        trail.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
        trail.startColor = new Color(0.35f, 0.9f, 1f, 0.6f);
        trail.endColor = new Color(0.35f, 0.9f, 1f, 0f);

        var label = new GameObject("PaceLabel").AddComponent<TextMesh>();
        labelT = label.transform;
        labelT.SetParent(orb, false);
        labelT.localPosition = new Vector3(0f, 1.1f, 0f); // above the orb (scaled by the orb's 0.4)
        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        label.font = font;
        label.GetComponent<MeshRenderer>().material = font.material;
        label.text = "PACE";
        label.fontSize = 64;
        label.characterSize = 0.06f; // about 15 cm tall after the orb's scale: readable from 10-20 m
        label.anchor = TextAnchor.MiddleCenter;
        label.color = new Color(0.35f, 0.9f, 1f);
    }
}
