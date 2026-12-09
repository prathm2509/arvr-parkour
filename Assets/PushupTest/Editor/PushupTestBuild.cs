using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Builds the gym test as its OWN app (separate app id), so the parkour demo on the headset is not
// replaced. The project's normal build scene list and settings are restored after the build.
// Because this laptop's Android SDK lacks platform 32 (the project's target), the build EXPORTS a
// Gradle project; tools/build_gym_test.sh then compiles it against platform 34 and installs it.
// Command line: Unity -batchmode -projectPath <this project> -executeMethod PushupTestBuild.BuildFromCommandLine -quit
public static class PushupTestBuild
{
    const string ScenePath = "Assets/PushupTest/PushupTest.unity";
    const string MatDir = "Assets/PushupTest/Materials";
    const string ExportPath = "Builds/PushupGradle";
    const string AppId = "com.DefaultCompany.PushupTest";
    const string RigPrefabGuid = "126d619cf4daa52469682f85c1378b4a"; // OVRCameraRig.prefab in com.meta.xr.sdk.core

    static readonly Dictionary<string, Material> mats = new();

    [MenuItem("Pushup Test/Create Gym Scene")]
    public static void CreateScene()
    {
        mats.Clear();
        if (AssetDatabase.IsValidFolder(MatDir)) AssetDatabase.DeleteAsset(MatDir); // rebuild the materials from scratch
        AssetDatabase.CreateFolder("Assets/PushupTest", "Materials");
        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        foreach (var cam in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) Object.DestroyImmediate(cam.gameObject);
        foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
        {
            l.shadows = LightShadows.None;
            l.intensity = 0.8f;
            l.transform.rotation = Quaternion.Euler(60f, 30f, 0f);
        }
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.62f, 0.62f, 0.64f);
        RenderSettings.ambientEquatorColor = new Color(0.45f, 0.44f, 0.43f);
        RenderSettings.ambientGroundColor = new Color(0.22f, 0.22f, 0.22f);

        string rigPath = AssetDatabase.GUIDToAssetPath(RigPrefabGuid);
        var rigPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(rigPath);
        if (rigPrefab == null) throw new System.Exception("OVRCameraRig prefab not found (guid " + RigPrefabGuid + ")");
        PrefabUtility.InstantiatePrefab(rigPrefab, scene);

        BuildGym(new GameObject("Gym").transform);

        // The cue study (30 Nov 2026). The earlier curl/push-up test is PushupRecorder; swap the component to use it again.
        var rec = new GameObject("CueStudy").AddComponent<CueStudy>();
        rec.panelMaterial = Mat("Panel", new Color(0.06f, 0.07f, 0.09f), shader: "Unlit/Color");

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log("PushupTest: gym scene saved to " + ScenePath);
    }

    // ---------------------------------------------------------------- the room
    // The real floor is y = 0 and you start at the origin facing +z (the mirror).
    static void BuildGym(Transform g)
    {
        Color rubber = new(0.13f, 0.13f, 0.14f), wall = new(0.78f, 0.76f, 0.73f), accent = new(0.95f, 0.45f, 0.1f);
        Color steel = new(0.55f, 0.56f, 0.58f), black = new(0.08f, 0.08f, 0.09f), frame = new(0.18f, 0.19f, 0.21f);

        // Floor, walls, ceiling
        Box(g, "Floor", new Vector3(0, -0.05f, 0), new Vector3(14, 0.1f, 14), rubber, smooth: 0.15f);
        Box(g, "WallFront", new Vector3(0, 2, 7), new Vector3(14, 4, 0.2f), wall);
        Box(g, "WallBack", new Vector3(0, 2, -7), new Vector3(14, 4, 0.2f), wall);
        Box(g, "WallLeft", new Vector3(-7, 2, 0), new Vector3(0.2f, 4, 14), wall);
        Box(g, "WallRight", new Vector3(7, 2, 0), new Vector3(0.2f, 4, 14), wall);
        Box(g, "Ceiling", new Vector3(0, 4.05f, 0), new Vector3(14, 0.1f, 14), new Color(0.25f, 0.25f, 0.27f));
        for (int i = -1; i <= 1; i++)
            Box(g, "LightStrip", new Vector3(i * 3.5f, 3.98f, 0), new Vector3(0.25f, 0.04f, 10), Color.white, emission: 1.6f);
        // Orange stripe around the room
        Box(g, "StripeF", new Vector3(0, 1.1f, 6.88f), new Vector3(14, 0.12f, 0.02f), accent);
        Box(g, "StripeB", new Vector3(0, 1.1f, -6.88f), new Vector3(14, 0.12f, 0.02f), accent);
        Box(g, "StripeL", new Vector3(-6.88f, 1.1f, 0), new Vector3(0.02f, 0.12f, 14), accent);
        Box(g, "StripeR", new Vector3(6.88f, 1.1f, 0), new Vector3(0.02f, 0.12f, 14), accent);

        // Mirror wall in front, sign above it
        Box(g, "Mirror", new Vector3(0, 1.6f, 6.86f), new Vector3(6, 2.2f, 0.03f), new Color(0.72f, 0.8f, 0.86f), metal: 1f, smooth: 0.95f);
        Sign(g, "GYM", new Vector3(0, 3.15f, 6.8f), 0.12f, accent);

        // Exercise mat where you start (push-ups happen here)
        Box(g, "Mat", new Vector3(0, 0.005f, 0.35f), new Vector3(0.75f, 0.01f, 1.9f), new Color(0.1f, 0.55f, 0.55f), smooth: 0.1f);

        // Dumbbell rack on the left: 6 pairs, light to heavy
        var rack = Child(g, "DumbbellRack", new Vector3(-5.2f, 0, 0.5f));
        Box(rack, "ShelfLow", new Vector3(0, 0.38f, 0), new Vector3(0.55f, 0.05f, 4.2f), frame);
        Box(rack, "ShelfHigh", new Vector3(0.2f, 0.75f, 0), new Vector3(0.4f, 0.05f, 4.2f), frame);
        foreach (float z in new[] { -2f, 0f, 2f }) Box(rack, "Leg", new Vector3(0.1f, 0.38f, z), new Vector3(0.08f, 0.76f, 0.08f), frame);
        for (int i = 0; i < 6; i++)
        {
            float d = Mathf.Lerp(0.11f, 0.22f, i / 5f);
            float z = -1.75f + i * 0.7f;
            Dumbbell(rack, new Vector3(-0.05f, 0.41f + d / 2, z - 0.15f), d, black, steel);
            Dumbbell(rack, new Vector3(-0.05f, 0.41f + d / 2, z + 0.15f), d, black, steel);
        }

        // Flat bench, front right
        var bench = Child(g, "Bench", new Vector3(3f, 0, 2.5f));
        Box(bench, "Seat", new Vector3(0, 0.45f, 0), new Vector3(0.32f, 0.09f, 1.25f), new Color(0.7f, 0.12f, 0.12f), smooth: 0.4f);
        Box(bench, "Base", new Vector3(0, 0.2f, 0), new Vector3(0.12f, 0.4f, 1.0f), frame);
        Box(bench, "FootF", new Vector3(0, 0.03f, 0.5f), new Vector3(0.5f, 0.06f, 0.08f), frame);
        Box(bench, "FootB", new Vector3(0, 0.03f, -0.5f), new Vector3(0.5f, 0.06f, 0.08f), frame);

        // Squat rack with a loaded barbell, back right
        var sr = Child(g, "SquatRack", new Vector3(3.6f, 0, -3f));
        foreach (var c in new[] { new Vector2(-0.6f, -0.6f), new Vector2(0.6f, -0.6f), new Vector2(-0.6f, 0.6f), new Vector2(0.6f, 0.6f) })
            Box(sr, "Upright", new Vector3(c.x, 1.15f, c.y), new Vector3(0.08f, 2.3f, 0.08f), frame);
        Box(sr, "TopL", new Vector3(-0.6f, 2.3f, 0), new Vector3(0.08f, 0.08f, 1.28f), frame);
        Box(sr, "TopR", new Vector3(0.6f, 2.3f, 0), new Vector3(0.08f, 0.08f, 1.28f), frame);
        Box(sr, "TopF", new Vector3(0, 2.3f, 0.6f), new Vector3(1.28f, 0.08f, 0.08f), frame);
        Box(sr, "TopB", new Vector3(0, 2.3f, -0.6f), new Vector3(1.28f, 0.08f, 0.08f), frame);
        Cyl(sr, "Barbell", new Vector3(0, 1.4f, 0.55f), 0.03f, 2.2f, steel, alongX: true, metal: 0.9f);
        foreach (float x in new[] { -0.85f, -0.78f, 0.78f, 0.85f })
            Cyl(sr, "Plate", new Vector3(x, 1.4f, 0.55f), 0.45f, 0.05f, black, alongX: true);

        // Plate stack and kettlebells along the back wall
        for (int i = 0; i < 5; i++) Cyl(g, "PlateStack", new Vector3(-3.5f, 0.03f + i * 0.055f, -6f), 0.45f - i * 0.04f, 0.05f, black);
        for (int i = 0; i < 5; i++)
        {
            float s = Mathf.Lerp(0.18f, 0.28f, i / 4f);
            var kb = Child(g, "Kettlebell", new Vector3(-1.2f + i * 0.55f, 0, -6.2f));
            Ball(kb, "Bell", new Vector3(0, s / 2, 0), s, i % 2 == 0 ? black : accent);
            Box(kb, "Handle", new Vector3(0, s + 0.05f, 0), new Vector3(s * 0.7f, 0.035f, 0.035f), black);
            Box(kb, "HandleL", new Vector3(-s * 0.33f, s + 0.015f, 0), new Vector3(0.035f, 0.08f, 0.035f), black);
            Box(kb, "HandleR", new Vector3(s * 0.33f, s + 0.015f, 0), new Vector3(0.035f, 0.08f, 0.035f), black);
        }

        // Treadmill on the right wall
        var tm = Child(g, "Treadmill", new Vector3(6f, 0, -0.5f));
        Box(tm, "Deck", new Vector3(0, 0.12f, 0), new Vector3(0.8f, 0.2f, 1.8f), frame);
        Box(tm, "Belt", new Vector3(0, 0.225f, 0), new Vector3(0.55f, 0.01f, 1.6f), black);
        Box(tm, "PostL", new Vector3(-0.35f, 0.7f, -0.8f), new Vector3(0.06f, 1.2f, 0.06f), frame);
        Box(tm, "PostR", new Vector3(0.35f, 0.7f, -0.8f), new Vector3(0.06f, 1.2f, 0.06f), frame);
        Box(tm, "Console", new Vector3(0, 1.3f, -0.8f), new Vector3(0.8f, 0.25f, 0.12f), black);
    }

    // ---------------------------------------------------------------- helpers
    static Transform Child(Transform parent, string name, Vector3 pos)
    {
        var t = new GameObject(name).transform;
        t.SetParent(parent, false);
        t.localPosition = pos;
        return t;
    }

    static GameObject Prim(PrimitiveType type, Transform parent, string name, Vector3 pos, Vector3 scale, Material m)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        Object.DestroyImmediate(go.GetComponent<Collider>()); // decoration only: must never touch the player or rays
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().sharedMaterial = m;
        go.isStatic = true;
        return go;
    }

    static void Box(Transform p, string n, Vector3 pos, Vector3 size, Color c, float metal = 0f, float smooth = 0.3f, float emission = 0f)
        => Prim(PrimitiveType.Cube, p, n, pos, size, Mat(n, c, metal, smooth, emission));

    static void Ball(Transform p, string n, Vector3 pos, float d, Color c)
        => Prim(PrimitiveType.Sphere, p, n, pos, Vector3.one * d, Mat(n, c, 0.2f, 0.4f));

    // Cylinder of diameter d and length len, standing up or lying along x.
    static void Cyl(Transform p, string n, Vector3 pos, float d, float len, Color c, bool alongX = false, float metal = 0.2f)
    {
        var go = Prim(PrimitiveType.Cylinder, p, n, pos, new Vector3(d, len / 2f, d), Mat(n, c, metal, 0.5f));
        if (alongX) go.transform.localRotation = Quaternion.Euler(0, 0, 90);
    }

    static void Dumbbell(Transform p, Vector3 pos, float d, Color head, Color handle)
    {
        var db = Child(p, "Dumbbell", pos);
        Cyl(db, "Handle", Vector3.zero, 0.032f, 0.34f, handle, alongX: true, metal: 0.9f);
        Cyl(db, "HeadL", new Vector3(-0.14f, 0, 0), d, 0.07f, head, alongX: true);
        Cyl(db, "HeadR", new Vector3(0.14f, 0, 0), d, 0.07f, head, alongX: true);
    }

    static void Sign(Transform p, string text, Vector3 pos, float size, Color c)
    {
        var go = new GameObject("Sign");
        go.transform.SetParent(p, false);
        go.transform.localPosition = pos;
        go.transform.localRotation = Quaternion.identity; // readable when looking along +z, i.e. from where you start
        var tm = go.AddComponent<TextMesh>();
        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        tm.font = font;
        go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
        tm.text = text; tm.fontSize = 120; tm.characterSize = size; tm.color = c;
        tm.anchor = TextAnchor.MiddleCenter; tm.fontStyle = FontStyle.Bold;
    }

    // One saved material asset per colour/finish, so the build includes them.
    static Material Mat(string hint, Color c, float metal = 0f, float smooth = 0.3f, float emission = 0f, string shader = "Standard")
    {
        string key = $"{shader.Replace('/', '-')}_{ColorUtility.ToHtmlStringRGB(c)}_{metal:F1}_{smooth:F2}_{emission:F1}";
        if (mats.TryGetValue(key, out var m)) return m;
        m = new Material(Shader.Find(shader)) { color = c };
        if (shader == "Standard")
        {
            m.SetFloat("_Metallic", metal);
            m.SetFloat("_Glossiness", smooth);
            if (emission > 0f) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", c * emission); }
        }
        AssetDatabase.CreateAsset(m, $"{MatDir}/{key}.mat");
        mats[key] = m;
        return m;
    }

    // ---------------------------------------------------------------- build
    [MenuItem("Pushup Test/Export Gradle Project")]
    public static void ExportApk()
    {
        if (!File.Exists(ScenePath)) CreateScene();

        var android = UnityEditor.Build.NamedBuildTarget.Android;
        string oldId = PlayerSettings.GetApplicationIdentifier(android);
        string oldName = PlayerSettings.productName;
        bool oldExport = EditorUserBuildSettings.exportAsGoogleAndroidProject;
        try
        {
            PlayerSettings.SetApplicationIdentifier(android, AppId);
            PlayerSettings.productName = "Pushup Test";
            EditorUserBuildSettings.exportAsGoogleAndroidProject = true;
            // Keep the folder between builds: Gradle's compiled-code cache lives in it, which makes rebuilds much faster.
            Directory.CreateDirectory(ExportPath);
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = ExportPath,
                target = BuildTarget.Android,
                options = BuildOptions.None,
            });
            Debug.Log("PushupTest: export " + report.summary.result + " in " + report.summary.totalTime);
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded && Application.isBatchMode) EditorApplication.Exit(1);
        }
        finally
        {
            PlayerSettings.SetApplicationIdentifier(android, oldId);
            PlayerSettings.productName = oldName;
            EditorUserBuildSettings.exportAsGoogleAndroidProject = oldExport;
            AssetDatabase.SaveAssets();
        }
    }

    public static void BuildFromCommandLine()
    {
        CreateScene();
        ExportApk();
    }
}
