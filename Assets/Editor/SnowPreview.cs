using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Pictures of the snow without a headset: opens the course, "rows" a fixed route (slow, then fast) and saves what the
// player would see, plus a view from behind. Used to check a change on the laptop before anyone puts the headset on.
// Command line: Unity -batchmode -projectPath <this project> -buildTarget Android -executeMethod SnowPreview.Run -shots <folder>
// (not -nographics, and no -quit: it closes Unity itself)
public static class SnowPreview
{
    const string Key = "SnowPreview.folder";
    const float Fps = 36f;

    // The first part of the course, along its coins (x, z).
    static readonly Vector2[] Route =
    {
        new(0f, 0f), new(-0.6f, 21.8f), new(-0.6f, 41.4f), new(3f, 52.1f), new(15.3f, 56.1f), new(27.6f, 62.5f),
        new(29f, 74.7f), new(24.8f, 82.8f), new(15.4f, 85.9f), new(3.1f, 90f), new(-0.7f, 100.1f)
    };

    // Distance along the route at which to take a picture, and a name.
    static readonly (float at, string name)[] Shots =
    {
        (0.3f, "1_start"), (10f, "2_slow"), (17f, "3_speeding_up"), (30f, "4_fast"), (52f, "5_river"), (70f, "6_hills"), (92f, "7_trees")
    };

    static string folder;
    static LocomotionTechnique loco;
    static Thaw thaw;
    static StoneRow row;
    static River river;
    static Transform rig, head;
    static float s, started;
    static int shot, frame;
    static double wallStart;
    static Camera cam;

    public static void Run()
    {
        string[] a = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(a, "-shots");
        SessionState.SetString(Key, i >= 0 ? a[i + 1] : "Builds/snow_preview");
        EditorSceneManager.OpenScene("Assets/Scenes/ParkourChallenge.unity", OpenSceneMode.Single);
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    static void Resume()
    {
        folder = SessionState.GetString(Key, "");
        if (folder == "") return;
        wallStart = EditorApplication.timeSinceStartup;
        EditorApplication.update += Tick;
    }

    static void Done(int code)
    {
        SessionState.EraseString(Key);
        EditorApplication.update -= Tick;
        Debug.Log("SnowPreview: finished with code " + code);
        EditorApplication.Exit(code);
    }

    static void Tick()
    {
        if (EditorApplication.timeSinceStartup - wallStart > 150) { Debug.LogError("SnowPreview: took too long"); Done(2); return; }
        if (!EditorApplication.isPlaying) return;
        try { Step(); }
        catch (Exception e) { Debug.LogException(e); Done(3); }
    }

    static int lastFrame = -1;
    static void Step()
    {
        if (Time.frameCount == lastFrame) return; // one step per game frame
        lastFrame = Time.frameCount;
        Time.captureFramerate = (int)Fps;
        if (loco == null)
        {
            if (++frame < 10) return;
            loco = UnityEngine.Object.FindFirstObjectByType<LocomotionTechnique>();
            thaw = loco.GetComponent<Thaw>();
            row = loco.GetComponent<StoneRow>();
            river = loco.GetComponent<River>();
            rig = loco.transform;
            head = loco.hmd.transform;
            loco.enabled = false; // this tool drives instead
            foreach (Canvas c in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None)) c.enabled = false;
            var go = new GameObject("PreviewCamera");
            cam = go.AddComponent<Camera>();
            cam.enabled = false;
            cam.fieldOfView = 80f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 1000f;
            Directory.CreateDirectory(folder);
            started = Time.time;
            Debug.Log("SnowPreview: thaw active " + (thaw != null && thaw.Active) + ", " + SystemInfo.graphicsDeviceName);
            return;
        }

        float dt = 1f / Fps;
        float speed = s < 1f ? 0.6f : s < 12f ? 2.6f : Mathf.Min(6.2f, 2.6f + (s - 12f) * 0.45f);
        s += speed * dt;
        Along(s, out Vector3 p, out Vector3 dir);
        rig.position = new Vector3(p.x, Ground(p), p.z);
        rig.rotation = Quaternion.LookRotation(dir);
        head.position = rig.position + Vector3.up * 1.65f;
        bool wet = river != null && river.InRiver(rig.position);
        bool pull = (Time.time - started) % 1f < 0.45f; // one stroke a second
        Set(row, "pulling", pull);
        Set(row, "<LastStrokeTime>k__BackingField", Time.time - 0.1f);
        Set(row, "<PullSpeed>k__BackingField", pull ? 1.3f : 0f);
        if (thaw != null) thaw.Motion(speed, false, wet);

        if (shot < Shots.Length && s >= Shots[shot].at)
        {
            string n = Shots[shot].name;
            Vector3 eye = rig.position + Vector3.up * 1.65f;
            Take(n + "_a_eye", eye, Quaternion.LookRotation(dir) * Quaternion.Euler(20f, 0f, 0f));
            Take(n + "_b_behind", eye - dir * 5f + Vector3.up * 1.8f, Quaternion.LookRotation(dir) * Quaternion.Euler(28f, 0f, 0f));
            Take(n + "_c_look_back", eye, Quaternion.LookRotation(-dir) * Quaternion.Euler(22f, 0f, 0f));
            shot++;
            if (shot == Shots.Length)
            {
                Debug.Log($"SnowPreview: thawed {thaw.MeltedPercent:0.0}% of the course after {s:0} m");
                Done(0);
            }
        }
    }

    static void Set(object o, string field, object value)
    {
        FieldInfo f = o?.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance);
        if (f != null) f.SetValue(o, value);
    }

    static void Along(float dist, out Vector3 p, out Vector3 dir)
    {
        for (int i = 0; i + 1 < Route.Length; i++)
        {
            Vector2 d = Route[i + 1] - Route[i];
            if (dist <= d.magnitude || i + 2 == Route.Length)
            {
                Vector2 q = Route[i] + d.normalized * dist;
                p = new Vector3(q.x, 0f, q.y);
                dir = new Vector3(d.x, 0f, d.y).normalized;
                return;
            }
            dist -= d.magnitude;
        }
        p = default; dir = Vector3.forward;
    }

    static float Ground(Vector3 p)
    {
        float best = -0.2f;
        foreach (RaycastHit h in Physics.RaycastAll(new Vector3(p.x, 3f, p.z), Vector3.down, 6f, ~0, QueryTriggerInteraction.Ignore))
            if (h.normal.y > 0.6f && !h.collider.transform.IsChildOf(rig) && h.point.y > best && h.point.y < 2.5f) best = h.point.y;
        return best;
    }

    static void Take(string name, Vector3 pos, Quaternion rot)
    {
        cam.transform.SetPositionAndRotation(pos, rot);
        var rt = RenderTexture.GetTemporary(1200, 900, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB, 4);
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(1200, 900, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 1200, 900), 0, 0);
        tex.Apply();
        File.WriteAllBytes(Path.Combine(folder, name + ".jpg"), tex.EncodeToJPG(88));
        RenderTexture.active = null;
        cam.targetTexture = null;
        RenderTexture.ReleaseTemporary(rt);
        UnityEngine.Object.Destroy(tex);
    }
}
