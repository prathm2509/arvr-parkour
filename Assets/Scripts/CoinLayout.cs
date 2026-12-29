using System.Collections.Generic;
using UnityEngine;

// Jump arcs: makes the curl-powered slingshot necessary.
// In the course as shipped, every coin except one arc in part 3 can be collected on foot, so the jump had no purpose.
// This lifts a few coin groups onto the flight path of a FULL-power slingshot launch at 45 degrees (30 m reach) from a
// marked launch pad, and marks the existing part-3 arc's take-off spot too. The coins end up 4-8 m high: out of reach on
// foot, collected by curling a full set on the pad and launching along the arrow.
// Coin count is unchanged (69): only positions move, so the course's part totals still add up.
// Positions come from Builds/course_layout.csv (Parkour > Dump Course Layout), 9 Dec 2026.
// LocomotionTechnique adds this component automatically.
public class CoinLayout : MonoBehaviour
{
    public bool jumpArcs = true;
    [Tooltip("Lift coins onto the arcs. Off with the ice obstacles (29 Dec): there the pads are for passing high walls, not coins.")]
    public bool liftCoins = true;
    [Tooltip("What the sign at each pad says.")]
    public string padText = "JUMP PAD\ncurl a full set, then sling:\nthe pad aims for you";
    [Tooltip("Reach (m) of the launch the arcs are built for: the slingshot's full-power reach.")]
    public float designReach = 30f;
    [Tooltip("Coin centre height above the flying feet (the body capsule is 1.7 m tall).")]
    public float bodyCentre = 0.85f;

    // An arc: the launch pad (on the ground), the aim direction, and the original positions of the coins to lift.
    struct Arc
    {
        public Vector3 pad;
        public Vector3 aim;      // horizontal; coins are placed along this line from the pad
        public Vector3[] coins;  // original coin positions (to find them); empty = only mark the pad
        public Arc(Vector3 pad, Vector3 towards, params Vector3[] coins)
        {
            this.pad = pad;
            Vector3 d = towards - pad; d.y = 0f;
            aim = d.normalized;
            this.coins = coins;
        }
    }

    static readonly Arc[] Arcs =
    {
        // Part 1, the straight right after the start: three coins in a line heading north.
        new Arc(new Vector3(-0.6f, -0.2f, 15.5f), new Vector3(-0.6f, 0f, 41.4f),
                new Vector3(-0.63f, 2f, 21.80f), new Vector3(-0.63f, 2f, 30.42f), new Vector3(-0.61f, 2f, 41.40f)),
        // Part 1, the westward run in the middle of the slalom (three coins almost on one line).
        new Arc(new Vector3(29.03f, -0.2f, 81.34f), new Vector3(3.12f, 0f, 89.97f),
                new Vector3(24.76f, 2f, 82.76f), new Vector3(15.36f, 2f, 85.95f), new Vector3(3.12f, 2f, 89.97f)),
        // Part 2, the flat road: the second row of three coins becomes a high row.
        new Arc(new Vector3(43.15f, -0.2f, 177.0f), new Vector3(57.15f, 0f, 179.19f),
                new Vector3(53.15f, 1.26f, 179.19f), new Vector3(55.15f, 1.26f, 179.19f), new Vector3(57.15f, 1.26f, 179.19f)),
        // Part 3: the course's own 7-coin arc already fits a full-power 45 degree launch from here. Only mark the pad.
        new Arc(new Vector3(53.4f, -0.2f, -3.9f), new Vector3(25.4f, 0f, -3.9f)),
    };

    readonly List<TextMesh> labels = new();
    public void SetPadText(string text) { padText = text; foreach (TextMesh l in labels) l.text = text; }

    readonly List<(Vector3 pad, Vector3 aim)> pads = new();
    public int PadCount => pads.Count;

    // The nearest launch pad within `radius` of your feet, if any (LocomotionTechnique locks the launch to its arc).
    public bool TryGetPad(Vector3 feet, float radius, out Vector3 pad, out Vector3 aim)
    {
        pad = aim = Vector3.zero;
        float best = radius;
        bool found = false;
        foreach (var p in pads)
        {
            float d = new Vector2(p.pad.x - feet.x, p.pad.z - feet.z).magnitude;
            if (d < best && Mathf.Abs(p.pad.y - feet.y) < 1.5f) { best = d; pad = p.pad; aim = p.aim; found = true; }
        }
        return found;
    }

    public void Apply(ParkourCounter pc)
    {
        if (!jumpArcs || pc == null) return;
        var all = new List<Transform>();
        foreach (GameObject set in new[] { pc.firstCoins, pc.secondCoins, pc.finalCoins })
            if (set != null)
                foreach (Transform t in set.GetComponentsInChildren<Transform>(true))
                    if (t.CompareTag("coin")) all.Add(t);

        int moved = 0;
        foreach (Arc arc in Arcs)
        {
            foreach (Vector3 original in arc.coins)
            {
                if (!liftCoins) break;
                Transform coin = Nearest(all, original);
                if (coin == null) { Debug.LogWarning("CoinLayout: no coin near " + original); continue; }
                // Distance along the aim line, and the 45-degree flight height there: y = x (1 - x / R).
                Vector3 rel = original - arc.pad; rel.y = 0f;
                float x = Vector3.Dot(rel, arc.aim);
                float y = arc.pad.y + bodyCentre + x * (1f - x / designReach);
                coin.position = new Vector3(arc.pad.x, 0f, arc.pad.z) + arc.aim * x + Vector3.up * y;
                all.Remove(coin);
                moved++;
            }
            MakePad(arc);
            pads.Add((arc.pad, arc.aim));
        }
        Debug.Log($"CoinLayout: moved {moved} coins onto {Arcs.Length} jump arcs");
    }

    static Transform Nearest(List<Transform> coins, Vector3 p)
    {
        Transform best = null;
        float bestD = 0.6f; // must be within 0.6 m of the recorded position
        foreach (Transform t in coins)
        {
            float d = Vector3.Distance(t.position, p);
            if (d < bestD) { bestD = d; best = t; }
        }
        return best;
    }

    // A glowing ring on the ground, an arrow along the aim, and a sign.
    void MakePad(Arc arc)
    {
        var root = new GameObject("LaunchPad").transform;
        root.SetPositionAndRotation(arc.pad + Vector3.up * 0.02f, Quaternion.LookRotation(arc.aim, Vector3.up));
        Material glow = new(Shader.Find("Sprites/Default")) { color = new Color(1f, 0.55f, 0.1f, 0.85f) };

        var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder).transform;
        Destroy(ring.GetComponent<Collider>());
        ring.SetParent(root, false);
        ring.localScale = new Vector3(1.6f, 0.01f, 1.6f);
        ring.GetComponent<Renderer>().material = glow;

        for (int i = 0; i < 3; i++) // three chevrons pointing along the aim
        {
            var bar = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
            Destroy(bar.GetComponent<Collider>());
            bar.SetParent(root, false);
            bar.localPosition = new Vector3(0f, 0.02f, 1.2f + i * 0.7f);
            bar.localScale = new Vector3(0.7f, 0.02f, 0.15f);
            bar.GetComponent<Renderer>().material = glow;
        }

        var label = new GameObject("PadLabel").AddComponent<TextMesh>();
        label.transform.SetParent(root, false);
        label.transform.localPosition = new Vector3(0f, 2.2f, 2.5f); // ahead of the pad: readable on the pad, facing the arrows
        label.transform.localRotation = Quaternion.identity;
        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        label.font = font;
        label.GetComponent<MeshRenderer>().material = font.material;
        label.text = padText;
        labels.Add(label);
        label.fontSize = 64;
        label.characterSize = 0.025f;
        label.anchor = TextAnchor.MiddleCenter;
        label.alignment = TextAlignment.Center;
        label.color = new Color(1f, 0.7f, 0.25f);
    }
}
