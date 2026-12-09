using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Writes the course layout to Builds/course_layout.csv: every coin (with its section and the ground height under it),
// the banners, the stations and the respawn points. Used to design coin arcs offline.
// Command line: Unity -batchmode -projectPath <this project> -executeMethod CourseDump.Dump -quit
public static class CourseDump
{
    [MenuItem("Parkour/Dump Course Layout")]
    public static void Dump()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/ParkourChallenge.unity", OpenSceneMode.Single);
        Physics.SyncTransforms();
        var pc = Object.FindFirstObjectByType<ParkourCounter>(FindObjectsInactive.Include);
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder("kind,section,name,x,y,z,ground_y\n");

        void Row(string kind, int section, string name, Vector3 p)
        {
            float g = Ground(p);
            sb.AppendLine(string.Join(",", kind, section.ToString(inv), name.Replace(",", " "),
                p.x.ToString("0.###", inv), p.y.ToString("0.###", inv), p.z.ToString("0.###", inv), g.ToString("0.###", inv)));
        }

        GameObject[] coinSets = { pc.firstCoins, pc.secondCoins, pc.finalCoins };
        for (int s = 0; s < 3; s++)
            foreach (Transform t in coinSets[s].GetComponentsInChildren<Transform>(true))
                if (t.CompareTag("coin")) Row("coin", s + 1, Path(t), t.position);

        Row("banner", 0, pc.startBanner.name, pc.startBanner.transform.position);
        Row("banner", 1, pc.firstBanner.name, pc.firstBanner.transform.position);
        Row("banner", 2, pc.secondBanner.name, pc.secondBanner.transform.position);
        Row("banner", 3, pc.finalBanner.name, pc.finalBanner.transform.position);
        Row("station", 1, pc.objIX1.name, pc.objIX1.transform.position);
        Row("station", 2, pc.objIX2.name, pc.objIX2.transform.position);
        Row("station", 3, pc.objIX3.name, pc.objIX3.transform.position);
        Row("respawn", 1, pc.start2FirstRespawn.name, pc.start2FirstRespawn.position);
        Row("respawn", 2, pc.first2SecondRespawn.name, pc.first2SecondRespawn.position);
        Row("respawn", 3, pc.second2FinalRespawn.name, pc.second2FinalRespawn.position);
        var rig = Object.FindFirstObjectByType<LocomotionTechnique>(FindObjectsInactive.Include);
        if (rig != null) Row("player", 0, rig.name, rig.transform.position);

        Directory.CreateDirectory("Builds");
        File.WriteAllText("Builds/course_layout.csv", sb.ToString());
        Debug.Log("CourseDump: wrote Builds/course_layout.csv");
    }

    // The highest solid, non-trigger surface below a point (ignoring coins), or NaN.
    static float Ground(Vector3 p)
    {
        var hits = Physics.RaycastAll(p + Vector3.up * 1f, Vector3.down, 60f, ~0, QueryTriggerInteraction.Ignore);
        float best = float.NaN, bestD = float.MaxValue;
        foreach (var h in hits)
        {
            if (h.collider.CompareTag("coin") || h.collider.CompareTag("banner")) continue;
            if (h.distance < bestD) { bestD = h.distance; best = h.point.y; }
        }
        return best;
    }

    static string Path(Transform t)
    {
        var parts = new List<string>();
        for (var x = t; x != null; x = x.parent) parts.Insert(0, x.name);
        return string.Join("/", parts);
    }
}
