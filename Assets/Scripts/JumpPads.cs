using System.Collections.Generic;
using UnityEngine;

// The orange jump pads: a disc on the ground, three bars pointing the way you'll fly, and a sign. They stand at the four places
// in ObstacleRules.Pads, each in front of a row of high ice walls.
public class JumpPads : MonoBehaviour
{
    readonly List<(Vector3 at, Vector3 aim)> pads = new();
    readonly List<TextMesh> signs = new();
    public int Count => pads.Count;

    public void Build()
    {
        foreach (var (_, pad, towards) in ObstacleRules.Pads)
        {
            Vector2 d = (towards - pad).normalized;
            Vector3 at = new(pad.x, -0.2f, pad.y), aim = new(d.x, 0f, d.y); // all four stand on the flat road at -0.2 m
            pads.Add((at, aim));
            Make(at, aim);
        }
    }

    // The nearest pad within `radius` of your feet, if any, and the way it points.
    public bool TryGet(Vector3 feet, float radius, out Vector3 at, out Vector3 aim)
    {
        at = aim = Vector3.zero;
        float best = radius;
        bool found = false;
        foreach (var p in pads)
        {
            float d = new Vector2(p.at.x - feet.x, p.at.z - feet.z).magnitude;
            if (d < best && Mathf.Abs(p.at.y - feet.y) < 1.5f) { best = d; at = p.at; aim = p.aim; found = true; }
        }
        return found;
    }

    public void SetText(string text) { foreach (TextMesh s in signs) s.text = text; }

    void Make(Vector3 at, Vector3 aim)
    {
        var root = new GameObject("LaunchPad").transform; // Thaw keeps the snow off objects with this name
        root.SetPositionAndRotation(at + Vector3.up * 0.02f, Quaternion.LookRotation(aim, Vector3.up));
        Material glow = new(Shader.Find("Sprites/Default")) { color = new Color(1f, 0.55f, 0.1f, 0.85f) };
        Part(PrimitiveType.Cylinder, root, Vector3.zero, new Vector3(1.6f, 0.01f, 1.6f), glow);
        for (int i = 0; i < 3; i++) Part(PrimitiveType.Cube, root, new Vector3(0f, 0.02f, 1.2f + i * 0.7f), new Vector3(0.7f, 0.02f, 0.15f), glow);

        var sign = new GameObject("PadLabel").AddComponent<TextMesh>();
        sign.transform.SetParent(root, false);
        sign.transform.localPosition = new Vector3(0f, 2.2f, 2.5f); // ahead of the pad, readable from it
        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        sign.font = font;
        sign.GetComponent<MeshRenderer>().material = font.material;
        sign.fontSize = 64;
        sign.characterSize = 0.025f;
        sign.anchor = TextAnchor.MiddleCenter;
        sign.alignment = TextAlignment.Center;
        sign.color = new Color(1f, 0.7f, 0.25f);
        signs.Add(sign);
    }

    static void Part(PrimitiveType type, Transform parent, Vector3 at, Vector3 scale, Material m)
    {
        var t = GameObject.CreatePrimitive(type).transform;
        Destroy(t.GetComponent<Collider>());
        t.SetParent(parent, false);
        t.localPosition = at;
        t.localScale = scale;
        t.GetComponent<Renderer>().material = m;
    }
}
