using TMPro;
using UnityEngine;

// A rowing-machine style monitor (11 Dec), floating low in front of you like the screen of a real indoor rower:
// split time per 500 m, strokes per minute, watts, distance, calories, and your gap to the ghost of your best run.
//   - Boat speed: your rowing speed averaged over ~3 s, scaled by speedScale (the game moves you faster than a real
//     boat, for fun; 0.75 brings typical play to a casual 2:30 per 500 m).
//   - Split = 500 m / boat speed. Watts = 2.8 x speed^3: the Concept2 rowing machine's own formula linking pace and
//     power. A game value from your speed, not measured muscle power.
//   - Calories: an estimate from what you're doing, with standard MET values (Compendium of Physical Activities):
//     rowing (stationary, light) 4.8, curling (light resistance training) 3.5, a station 4.5, otherwise 1.8. Squats and jumps are
//     not in it yet, so it is too low for the obstacle routines.
//     kcal per minute = MET x 3.5 x body mass / 200. Counted only while the run is on.
// The panel follows your head lazily (it turns with you only when you look more than 25 degrees away), and moves with
// the rig, so it never trails behind while you glide. Ticks are logged once a second for the dashboard.
// LocomotionTechnique adds this component automatically and calls Tick every frame.
public class RowingMonitor : MonoBehaviour
{
    public bool showMonitor = true;
    [Tooltip("Body mass (kg) for the calorie estimate.")]
    public float bodyMass = 70f;
    [Tooltip("Game speed to boat speed (the game is faster than a real boat).")]
    public float speedScale = 0.75f;
    [Tooltip("Panel distance in front of you (m) and how far below your eyes (m).")]
    public float distance = 0.7f;
    public float below = 0.45f;

    [Header("Debug (read only)")]
    [SerializeField] float boatSpeed;
    [SerializeField] float watts;
    [SerializeField] float kcal;

    public float Kcal => kcal;
    public float SplitSeconds => boatSpeed > 0.3f ? 500f / boatSpeed : 0f;
    public float AverageWatts => wattSamples > 0 ? wattSum / wattSamples : 0f;

    Transform rig, head, panel;
    StoneRow row;
    StoneCharger stone;
    GhostRace ghost;
    WorkoutHud hud;
    TextMeshPro text;
    float avgSpeed, panelYaw, nextTick, wattSum;
    int wattSamples;
    bool following, yawSet;

    public void Init(Transform rigRoot, Transform headTransform, StoneRow stoneRow, StoneCharger charger, GhostRace ghostRace, WorkoutHud workoutHud)
    {
        rig = rigRoot;
        head = headTransform;
        row = stoneRow;
        stone = charger;
        ghost = ghostRace;
        hud = workoutHud;
        MakePanel();
    }

    // speed: your rowing speed (m/s, 0 while flying). atStation: locking the T. visible: show the panel.
    public void Tick(float dt, float speed, bool atStation, bool visible, bool running)
    {
        if (panel == null) return;
        dt = Mathf.Max(dt, 1e-4f);
        avgSpeed = Mathf.Lerp(avgSpeed, speed, 1f - Mathf.Exp(-dt / 3f));
        boatSpeed = avgSpeed * speedScale;
        watts = 2.8f * boatSpeed * boatSpeed * boatSpeed;

        if (running)
        {
            bool rowing = Time.time - row.LastStrokeTime < 3f;
            float met = atStation ? 4.5f : rowing ? 4.8f : stone.CurlingRecently ? 3.5f : 1.8f;
            kcal += met * 3.5f * bodyMass / 200f / 60f * dt;
            if (rowing) { wattSum += watts; wattSamples++; }
            if (Time.time >= nextTick)
            {
                nextTick = Time.time + 1f;
                hud.Log("tick", watts, kcal);
            }
        }

        bool show = showMonitor && visible;
        if (panel.gameObject.activeSelf != show) panel.gameObject.SetActive(show);
        if (!show) return;
        Place(dt);
        text.text = Readout();
    }

    string Readout()
    {
        string split = SplitSeconds > 0f ? $"{(int)(SplitSeconds / 60f)}:{(int)(SplitSeconds % 60f):00}" : "-:--";
        string ghostLine;
        if (ghost == null) ghostLine = "";
        else if (ghost.NewBest) ghostLine = "<color=#7CFC9A>NEW BEST SCORE!</color>";
        else if (ghost.Racing)
        {
            float g = ghost.GapSeconds;
            ghostLine = g > 0f ? $"ghost: <color=#FF6B6B>{g:0.0} s behind</color>" : $"ghost: <color=#7CFC9A>{-g:0.0} s ahead</color>";
        }
        else ghostLine = ghost.HasGhost ? $"ghost: best {ghost.BestScore:0}/100" : "first finished run becomes your ghost";
        ghostLine = $"score so far {hud.ScoreSoFar:0}   " + ghostLine; // the time part is added at the finish
        return $"<size=170%><b>{split}</b></size><size=75%> /500m</size>    " +
               $"<size=170%><b>{row.StrokesPerMinute:0}</b></size><size=75%> spm</size>\n" +
               $"<size=130%>{watts:0}</size><size=75%> W</size>    {row.MetresRowed:0} m    {kcal:0} kcal\n" +
               ghostLine;
    }

    // Lazy follow, in rig space: the panel only turns with you once you look more than 25 degrees away.
    void Place(float dt)
    {
        Vector3 headLocal = rig.InverseTransformPoint(head.position);
        Vector3 fwd = rig.InverseTransformDirection(head.forward);
        fwd.y = 0f;
        if (fwd.sqrMagnitude > 1e-4f)
        {
            float targetYaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
            if (!yawSet) { panelYaw = targetYaw; yawSet = true; }
            float diff = Mathf.Abs(Mathf.DeltaAngle(panelYaw, targetYaw));
            if (diff > 25f) following = true;
            if (following)
            {
                panelYaw = Mathf.MoveTowardsAngle(panelYaw, targetYaw, 150f * dt);
                if (diff < 3f) following = false;
            }
        }
        Vector3 dir = Quaternion.Euler(0f, panelYaw, 0f) * Vector3.forward;
        Vector3 target = headLocal + dir * distance + Vector3.down * below;
        panel.localPosition = Vector3.Lerp(panel.localPosition, target, 1f - Mathf.Exp(-dt / 0.1f));
        Vector3 look = panel.localPosition - headLocal;
        if (look.sqrMagnitude > 1e-4f) panel.localRotation = Quaternion.LookRotation(look, Vector3.up);
    }

    void MakePanel()
    {
        panel = new GameObject("RowingMonitor").transform;
        panel.SetParent(rig, false);

        var textGo = new GameObject("Text");
        textGo.transform.SetParent(panel, false);
        text = textGo.AddComponent<TextMeshPro>();
        text.fontSize = 0.2f;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.color = new Color(0.85f, 1f, 0.9f);
        text.rectTransform.sizeDelta = new Vector2(0.44f, 0.18f);

        Transform card = GameObject.CreatePrimitive(PrimitiveType.Quad).transform;
        Destroy(card.GetComponent<Collider>());
        card.name = "MonitorCard";
        card.SetParent(panel, false);
        card.localPosition = new Vector3(0f, 0f, 0.004f);
        card.localScale = new Vector3(0.46f, 0.17f, 1f);
        card.GetComponent<Renderer>().material = new Material(Shader.Find("Sprites/Default")) { color = new Color(0.02f, 0.05f, 0.06f, 0.78f) };
        panel.gameObject.SetActive(false);
    }
}
