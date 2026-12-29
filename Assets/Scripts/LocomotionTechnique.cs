using System.Collections.Generic;
using UnityEngine;

// Stone Row with dumbbell power (progress demo, December 2026).
//
// Every move works with ONE controller or TWO. With one, it becomes your dumbbell hand.
//   START: a rack with 2, 5 and 10 kg dumbbells appears in front of you. Touch one with the controller
//          (or squeeze the grip next to it) to pick it up. It stays in your hand, sagging and trailing behind
//          your hand like the gym test's dumbbells. Rowing starts once you hold one.
//   ROW:   hold GRIP and pull your hand(s) to your chest. Each pull adds speed and you glide like a boat.
//          Hold A or X to brake. The glide turns toward where you face.
//   BEAT:  a click sets the stroke rate (24, 28, 32 strokes per minute in sections 1-3). A pull that starts
//          on the click pushes 30% harder and chimes.
//   CURL:  with no button pressed on the dumbbell hand, curl. Each curl banks energy (mass x g x lift height),
//          up to a full set of 12. Power makes every pull push harder and slowly wears off (45 s from full).
//   HILLS: uphill the dumbbell sags and trails more and each pull gives less; downhill the opposite.
//   PACE:  (off by default since the 9 Dec test: it made the game harder to play) a glowing orb runs each
//          section's coin line at a target pace; turn on PaceBoat.paceOn to bring it back.
//   SLING: hold the dumbbell hand's TRIGGER, pull back, let go: you launch toward your other hand (with one
//          controller: toward where you pressed). It needs curl power, which sets the reach (up to 30 m) and is
//          used up. There is no free hop: in the first test, free 5 m hops beat rowing and replaced the workout.
//   BRAKE: hold either index TRIGGER on the ground (between pulls). The dumbbell hand's trigger also starts the
//          slingshot when you have power, so you come to a stop while you aim.
//   A or X = STOP: hold to brake on the ground, press while aiming to cancel the slingshot (power kept), press while
//   flying to stop and drop.  B or Y = respawn (sandbox).  Thumbstick left/right = snap turn.
//
// You follow the ground (roads, hills, bridges) and fall off edges. Trees and buildings don't block you,
// as with the sandbox's original technique. Your body (the coin-collecting capsule) stands under your head.
public class LocomotionTechnique : MonoBehaviour
{
    public OVRInput.Controller leftController = OVRInput.Controller.LTouch;
    public OVRInput.Controller rightController = OVRInput.Controller.RTouch;
    public GameObject hmd;

    [Header("Hands")]
    [Tooltip("With both controllers on, the dumbbell sits in the right hand (untick for left). With one controller, it goes to whichever one is on.")]
    public bool rightHanded = true;

    public enum StationTask { LockAndKey, Basketball, OriginalT, VertexLock }

    [Header("Station task")]
    [Tooltip("VertexLock (13 Dec, the pitch's pivot without ghost hands): lock the T's tip, then a bar end, then the last end. " +
             "Lock and key: the course's T task, 3 trials, a key for good alignment. Basketball: arcade hoop. OriginalT: the course's 5-trial task.")]
    // Renamed from stationTask on 14 Dec: the 13 Dec build still ran lock and key although the default had changed to
    // VertexLock (an old value of the old field survived somewhere in the build). A new name starts from its default.
    public StationTask stationKind = StationTask.VertexLock;

    [Header("Rowing")]
    [Tooltip("How much harder each pull pushes per unit of curl power (a full set with 5 kg = power 1, with 10 kg = 2).")]
    public float powerBoost = 0.6f;
    [Tooltip("Vibration while pulling, before the dumbbell's weight and the slope scale it.")]
    public float pullBuzz = 0.15f;
    [Tooltip("Speed (m/s) each curl adds with a 5 kg dumbbell (scales with the square root of the mass), so curling keeps you moving.")]
    public float curlPush = 0f; // 0 = off: in the 9 Dec test, moving while curling made curls hard
    [Tooltip("Seconds to ease your height onto the ground, so bumps in the road don't jolt you.")]
    public float heightSmoothSeconds = 0.06f;

    [Header("Natural motion")]
    [Tooltip("How much of gravity along the slope acts on your glide (1 = a frictionless sled). Downhill speeds you up, uphill slows you.")]
    public float slopeGravity = 0.5f;
    [Tooltip("Gravity share going UPHILL. Lower than downhill: test 6 stalled at 0.3-0.6 m/s on the last climb.")]
    public float slopeGravityUphill = 0.15f;
    [Tooltip("How much uphill heaviness cuts each pull (0 = not at all, 1 = fully). The dumbbell still looks and feels heavier.")]
    [Range(0f, 1f)] public float uphillPushPenalty = 0.5f;
    [Tooltip("Share of your flight's forward speed you keep when you land (you roll out of a jump).")]
    public float landingCarry = 0.5f;
    [Tooltip("The most speed (m/s) you keep from a landing. Test 9: every landing at 9 m/s, with dizziness.")]
    public float maxLandingGlide = 5f;
    [Header("Landing shake (experiment; click a thumbstick in the game to switch it on/off)")]
    [Tooltip("On landing your view stumbles: a deep bounce, a sideways sway and a nod, dying out in about a second. "
           + "For experimenting only: moving the view without your own motion can cause motion sickness.")]
    public bool landingShake = false; // off by default since test 9 (dizziness, headache)
    public float shakeDipPerSpeed = 0.025f;
    public float maxShakeDip = 0.35f;
    public float shakeRollPerSpeed = 0.6f;
    public float maxShakeRoll = 7f;
    public float shakePitch = 4f;
    public float shakeSeconds = 0.9f;
    [Tooltip("Wind noise that grows with your speed. 0 = off.")]
    [Range(0f, 1f)] public float windVolume = 0.45f;
    [Tooltip("Power added for each basket made at a station, as a share of a full bar.")]
    public float basketPowerBonus = 0.25f;

    [Header("Hills")]
    [Tooltip("Extra heaviness per unit of slope (rise over run): a 0.2 slope (11 degrees) with 2.5 makes it 1.5x heavier.")]
    public float hillGain = 2.5f;
    public float minHeaviness = 0.6f;
    public float maxHeaviness = 2f;

    [Header("Ground")]
    [Tooltip("You can row up steps and slopes this high (m) in one move.")]
    public float stepUp = 0.6f;
    [Tooltip("You stay on the ground when it drops by up to this much (m); a bigger drop makes you fall.")]
    public float snapDown = 0.8f;
    [Tooltip("Ground steeper than this can't be rowed up (the surface normal's height; 0.6 is about 53 degrees).")]
    public float minWalkableNormalY = 0.6f;

    [Header("Slingshot")]
    [Tooltip("Gravity in flight (m/s^2). The launch speed is sqrt(gravity x reach), so the arcs keep exactly the same "
           + "shape (same pads, same coins) at any value; lower gravity only flies them slower. 9.81 until 13 Dec: a "
           + "full launch hit 12.5 m/s forward and 11-14 m/s up and down in 2.5 s, twice the 6.5 m/s rowing cap, and "
           + "test 14 ended 'very motion sick'. At 4: about 7.7 m/s forward and up/down, 3.9 s in the air.")]
    public float gravity = 4f;
    [Tooltip("Reach (m) at a 45 degree launch for charge 0, 1, 2, 3 (charge 3 = a full set with 5 kg).")]
    public float[] reachByCurls = { 0f, 7f, 15f, 30f };
    [Tooltip("The slingshot needs at least this charge (0.5 = 2 curls with 5 kg, 1 curl with 10 kg).")]
    public float minLaunchCharge = 0.5f;
    [Tooltip("With power, the pull must be at least this long (m) to launch.")]
    public float pullClick = 0.25f;
    public float minAngle = 10f;
    public float maxAngle = 60f;
    [Tooltip("After this many seconds in the air, you stop moving forward and drop. 8 since the gentler gravity (a full "
           + "launch now lasts about 3.9 s, longer when landing lower down).")]
    public float maxFlightTime = 8f;
    [Tooltip("The aim arc is drawn this high above your feet (roughly your body's centre).")]
    public float arcDrawHeight = 1.0f;

    [Header("Comfort")]
    [Tooltip("Slingshot: pull back from the spot where you pressed the trigger (as in the one-controller tests), "
           + "even with two controllers. Off: aim toward your other hand, which acts as the fork.")]
    public bool slingFromPressPoint = true;
    public bool snapTurn = true;
    public float snapTurnAngle = 45f;

    [Header("Brakes")]
    [Tooltip("Hold either index trigger on the ground to brake (between pulls). A or X always brake too.")]
    public bool triggerBrakes = true;

    [Header("Thaw (13 Dec): the course starts frozen and your effort melts it (more settings on the Thaw component)")]
    public bool thawWorld = true;

    [Header("Debug (read only)")]
    [SerializeField] string mode;
    [SerializeField] bool picked;
    [SerializeField] bool aiming;
    [SerializeField] bool flying;
    [SerializeField] bool grounded;
    [SerializeField] float heaviness = 1f;
    [SerializeField] float grade;      // slope in your direction of travel: + uphill, - downhill
    [SerializeField] int section;
    [SerializeField] Vector3 velocity;
    [SerializeField] float flightTime;

    /////////////////////////////////////////////////////////
    // These are for the game mechanism.
    public ParkourCounter parkourCounter;
    public string stage;
    public SelectionTaskMeasure selectionTaskMeasure;

    OVRCameraRig rig;
    StoneCharger stone;
    StoneRow row;
    StrokeBeat beat;
    PaceBoat pace;
    DumbbellStand stand;
    WorkoutHud hud;
    HoopStation hoop;
    CoinLayout layout;
    River river;
    Thaw thaw;
    ComfortVignette vignette;
    GhostRace ghost;
    RowingMonitor monitor;
    Transform hiddenModelHand;                 // the hand whose controller model is hidden behind the drawn arm
    readonly List<Renderer> hiddenModel = new();
    bool modeArmed = true;
    bool inRiver;
    AudioClip splash;
    bool padLocked;             // aiming from a jump pad: the launch follows the pad's arc
    Vector3 padPos, padAim;
    int hoopDoneSection = -1;
    LockKeyStation lockKey;
    PinStation pin;
    Hills hills;
    WorkoutMenu menu;           // pick a routine and rounds; rest between rounds; the result (29 Dec)
    float usualKick, finishedAt = -1f;
    ObstacleCourse obstacles;   // ice beams, side walls and blocks (29 Dec); thumbstick UP before the start switches them
    bool StationActive => hoop.Active || (lockKey != null && lockKey.Active) || (pin != null && pin.Active);
    CapsuleCollider body;
    Transform stoneHand, forkHand;
    OVRInput.Controller stoneCtrl, forkCtrl;
    float switchSince = -1f, hideStandAt = -1f, standYaw;
    bool triggerHeld, freeTriggerHeld, turnArmed = true, everGrounded;
    bool forkIsAnchor;          // one controller: the fork is the spot where the trigger was pressed
    Vector3 slingAnchorLocal;   // ...stored in rig space
    Vector3 startPosition, standAnchorLocal, groundNormal = Vector3.up, rowVelocity;
    LineRenderer arcLine, bandLine;
    Transform slingshot;                                  // the Y-shaped slingshot shown while you aim (13 Dec late)
    readonly Transform[] prongTips = new Transform[2];
    readonly LineRenderer[] slingBands = new LineRenderer[2];
    AudioSource windSource, impactSource;
    AudioClip thud;
    float landTime = -10f;
    float shakeStart = -10f, shakeDip, shakeRoll;
    Vector3 shakePivot, tsBasePos;
    Quaternion tsBaseRot = Quaternion.identity;
    bool tsBaseSaved;
    Transform landingMarker;
    readonly List<float> pullTimes = new();
    readonly List<Vector3> pullSamples = new();
    readonly List<Vector3> arcPoints = new();

    static readonly string[] IgnoredTags = { "coin", "banner", "objectInteractionTask", "selectionTaskStart", "objectT" };

    void Start()
    {
        rig = GetComponent<OVRCameraRig>();
        if (rig == null) rig = GetComponentInChildren<OVRCameraRig>();
        if (rig == null) rig = FindFirstObjectByType<OVRCameraRig>();
        if (rig == null)
        {
            Debug.LogError("Stone Row: no OVRCameraRig found in the scene.");
            enabled = false;
            return;
        }
        if (hmd == null) hmd = rig.centerEyeAnchor.gameObject;
        if (leftController == OVRInput.Controller.None) leftController = OVRInput.Controller.LTouch;
        if (rightController == OVRInput.Controller.None) rightController = OVRInput.Controller.RTouch;

        stoneCtrl = WantedStoneController();
        AssignHands(stoneCtrl);

        stone = GetComponent<StoneCharger>();
        if (stone == null) stone = gameObject.AddComponent<StoneCharger>();
        stone.Init(transform, stoneHand, hmd.transform, stoneCtrl);
        stone.SetVisible(false);          // the dumbbell is drawn instead of the stone sphere
        stone.rumbleWhileLifting = true;

        // The estimated arm for the elbow-angle weight cue (inverse kinematics; the professor's suggestion, 11 Dec).
        // 13 Dec late, the developer: "remove the entire arm, I only want the fist", and count curls the old way. With
        // the drawn arm, every curl also had to pass a "too fast" check against the arm's lag, so curls made without
        // watching the weight were refused. Now the weight is shown by the hand sag and lag (a drawn fist holds the
        // stone) and curls are counted with the plain validated rule (CurlCounter: 35 of 35 in the gym test).
        stone.weightCue = StoneCharger.WeightCue.HandSag;
        stone.arm = null;

        row = GetComponent<StoneRow>();
        if (row == null) row = gameObject.AddComponent<StoneRow>();
        row.Init(transform, hmd.transform, rig.leftHandAnchor, leftController, rig.rightHandAnchor, rightController);

        beat = GetComponent<StrokeBeat>();
        if (beat == null) beat = gameObject.AddComponent<StrokeBeat>();
        beat.Init(hmd.transform);
        row.beatCheck = beat.IsOnBeat;
        stone.CurlCounted += _ => CurlPush();
        row.StrokeStartedOnBeat += beat.PlayChime;

        pace = GetComponent<PaceBoat>();
        if (pace == null) pace = gameObject.AddComponent<PaceBoat>();
        pace.Init(hmd.transform);

        stand = GetComponent<DumbbellStand>();
        if (stand == null) stand = gameObject.AddComponent<DumbbellStand>();
        stand.Build(transform);

        hud = GetComponent<WorkoutHud>();
        if (hud == null) hud = gameObject.AddComponent<WorkoutHud>();
        hud.Init(stone, row, beat, pace, parkourCounter, hmd.transform);

        // Race your own ghost: every run is recorded, the fastest finished one replays beside you.
        ghost = GetComponent<GhostRace>();
        if (ghost == null) ghost = gameObject.AddComponent<GhostRace>();
        // (initialised below, once the course is built: each course version has its own best run)

        // A rowing-machine style monitor: split per 500 m, strokes per minute, watts, kcal, ghost gap.
        monitor = GetComponent<RowingMonitor>();
        if (monitor == null) monitor = gameObject.AddComponent<RowingMonitor>();
        monitor.Init(transform, hmd.transform, row, stone, ghost, hud);
        hud.monitor = monitor;
        hud.ghost = ghost;
        hud.Log("fatigue_mode", (int)stone.fatigueMode);
        hud.Log("weight_cue", (int)stone.weightCue);
        stone.RepRejected += reason => { hud.Flash(reason, 1.3f); hud.Log("rep_rejected", stone.mass); };

        hoop = GetComponent<HoopStation>();
        if (hoop == null) hoop = gameObject.AddComponent<HoopStation>();
        hoop.Init(transform, hmd.transform);

        lockKey = GetComponent<LockKeyStation>();
        if (lockKey == null) lockKey = gameObject.AddComponent<LockKeyStation>();
        lockKey.Init(transform, hmd.transform, rig.leftHandAnchor, rig.rightHandAnchor, leftController, rightController, selectionTaskMeasure);
        lockKey.TrialDone += (trial, locked, error, seconds) =>
        {
            hud.OnLockTrial(trial, error, seconds, lockKey.keyThreshold);
            stone.AddEnergy(stone.Capacity * basketPowerBonus);
            hud.Flash($"+{basketPowerBonus * 100f:0}% POWER", 2f);
        };
        // Lock the T's corners (the default station since 13 Dec): tip, then a bar end, then the last end.
        Debug.Log("Stations: " + stationKind);
        hud.Log("station_kind:" + stationKind, (int)stationKind);
        pin = GetComponent<PinStation>();
        if (pin == null) pin = gameObject.AddComponent<PinStation>();
        pin.Init(transform, hmd.transform, rig.leftHandAnchor, rig.rightHandAnchor, leftController, rightController, selectionTaskMeasure);
        pin.TrialDone += (trial, finished, error, seconds) =>
        {
            hud.OnLockTrial(trial, error, seconds, pin.vertexThreshold);
            hud.Log("pin_rotation", pin.LastRotationError); // degrees left between the two Ts
            stone.AddEnergy(stone.Capacity * basketPowerBonus);
            hud.Flash($"+{basketPowerBonus * 100f:0}% POWER", 2f);
        };
        hoop.ShotScored += (shot, made, error, seconds) =>
        {
            hud.OnShot(shot, made, error, seconds);
            if (made)
            {
                stone.AddEnergy(stone.Capacity * basketPowerBonus);
                hud.Flash($"+{basketPowerBonus * 100f:0}% POWER", 2f);
            }
            hud.Log("shot_release", hoop.LastReleaseSpeed, hoop.LastAimDegrees); // hand speed (m/s), aim (deg, + = right)
            hud.Log("shot_offset", hoop.LastLateral, hoop.LastDepth);            // at the rim (m): + = right, + = long
        };

        // Jump arcs: lift some coin groups onto full-power slingshot paths and mark the launch pads.
        layout = GetComponent<CoinLayout>();
        if (layout == null) layout = gameObject.AddComponent<CoinLayout>();
        if (ObstacleCourse.Wanted)
        {
            layout.liftCoins = false; // with the ice obstacles, the pads are for passing high walls
            layout.padText = "JUMP PAD"; // ApplyWorkout says how many squats this round asks for
        }
        layout.Apply(parkourCounter);

        // Rolling hills on the flat stretches.
        hills = GetComponent<Hills>();
        if (hills == null) hills = gameObject.AddComponent<Hills>();
        hills.Build();

        // Comfort: the edges of the view darken while you move fast or speed up.
        vignette = GetComponent<ComfortVignette>();
        if (vignette == null) vignette = gameObject.AddComponent<ComfortVignette>();
        vignette.Init(hmd.transform);

        // The river experiment at the end of part 2's flat road.
        river = GetComponent<River>();
        if (river == null) river = gameObject.AddComponent<River>();
        river.Build();

        // Thaw: the course starts in winter and your effort melts it (frozen coins and rivers, spring waves).
        thaw = GetComponent<Thaw>();
        if (thaw == null) thaw = gameObject.AddComponent<Thaw>();
        thaw.thawOn = thawWorld;
        thaw.Init(transform, hmd.transform, stone, row, river, hud, parkourCounter);

        // Ice obstacles: squat, lean, punch and jump your way through while you row. Their own course version ("o2"; "o1" was
        // the first version with 11 obstacles in part 1).
        obstacles = GetComponent<ObstacleCourse>();
        if (obstacles == null) obstacles = gameObject.AddComponent<ObstacleCourse>();
        obstacles.Init(transform, hmd.transform, stone, hud, parkourCounter, p => FindGroundBelow(p, 3f, 8f, out RaycastHit h) ? h.point.y : p.y);
        if (obstacles.Active) hud.ObstacleScore = () => obstacles.Result;
        hud.ModeText = obstacles.Active ? "ice obstacles ON (thumbstick up: off)" : "ice obstacles OFF (thumbstick up: on)";

        // The menu, the rounds and what each of them changes (WorkoutPlan).
        usualKick = row.kick;
        menu = GetComponent<WorkoutMenu>();
        if (menu == null) menu = gameObject.AddComponent<WorkoutMenu>();
        menu.Init(hmd.transform, rig.leftHandAnchor, rig.rightHandAnchor);
        menu.Started += () => { if (obstacles.Active) obstacles.Lay(WorkoutPlan.Now); ApplyWorkout(); ghost.SetCourse(ghost.course); };
        menu.NextRound += () => StartCoroutine(LoadAgain(() => WorkoutPlan.NextRound()));
        menu.NewWorkout += () => StartCoroutine(LoadAgain(WorkoutPlan.Reset));
        ApplyWorkout();
        ghost.scoreProvider = () => hud.Score(true, parkourCounter != null ? parkourCounter.timeCounter : 0f).total;
        ghost.Init(parkourCounter, hmd.transform, rig.leftHandAnchor, rig.rightHandAnchor);

        // The sandbox's capsule (radius 0.5, height 1.7) is centred on the rig origin, which is the floor,
        // so half of it is underground and it only reaches 0.85 m: on foot it would miss the coins at 2 m.
        // Same size, moved up to span feet to 1.7 m; KeepBodyUnderHead also keeps it under your head.
        body = GetComponent<CapsuleCollider>();

        startPosition = transform.position;
        if (FindGroundBelow(BodyFeet(), 3f, 30f, out RaycastHit g))
        {
            transform.position += Vector3.up * (g.point.y - transform.position.y);
            grounded = everGrounded = true;
        }

        MakeSounds();
        arcLine = MakeLine("AimArc", 0.025f, new Color(1f, 0.85f, 0.3f));
        bandLine = MakeLine("SlingBand", 0.008f, new Color(0.95f, 0.95f, 0.95f));
        MakeSlingshot();
        landingMarker = GameObject.CreatePrimitive(PrimitiveType.Cylinder).transform;
        landingMarker.name = "LandingMarker";
        Destroy(landingMarker.GetComponent<Collider>());
        landingMarker.localScale = new Vector3(1f, 0.01f, 1f);
        landingMarker.GetComponent<Renderer>().material.color = new Color(1f, 0.55f, 0.1f);
        HideAim();
    }

    // What this round of the chosen routine changes: the pull, the signs, and which best run you race.
    // The course version: runs are only compared with runs on the same course. "t1" = Thaw is on; "c0" = no obstacles, and
    // coins don't count; "o3" = obstacles with solid walls (o1 and o2 were earlier versions), then the routine and the round.
    void ApplyWorkout()
    {
        string course = $"r{river.Count}h{hills.Count}p{layout.PadCount}" + (thaw.Active ? "t1" : "") + (obstacles.Active ? "o3" + WorkoutPlan.Suffix : "c0");
        ghost.course = course;
        hud.Log("course:" + course, WorkoutPlan.Round, WorkoutPlan.Rounds);
        if (!obstacles.Active) return;
        WorkoutPlan.Level level = WorkoutPlan.Now;
        row.kick = usualKick * level.pull;
        layout.SetPadText($"JUMP PAD\nsquat {level.squatsPerWall}{(level.oneByOne ? "" : " or more")} times, then JUMP\n(or curl, then sling)");
        thaw.allowOverlook = WorkoutPlan.Round >= WorkoutPlan.Rounds;
    }

    // Load the course again (it is winter again) after a fade: for the next round, or a new workout.
    System.Collections.IEnumerator LoadAgain(System.Action before)
    {
        if (thaw != null && thaw.Active) yield return thaw.FadeOut(0.4f);
        before();
        UnityEngine.SceneManagement.SceneManager.LoadScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex);
    }

    // The menu before the run, and the rest or result screen a moment after the finish.
    void UpdateMenu(float dt)
    {
        if (!obstacles.Active) return;
        if (WorkoutPlan.Round == 0 && menu.Open == WorkoutMenu.Page.None && !picked && Time.timeSinceLevelLoad > 0.7f) menu.ShowPick();
        if (finishedAt > 0f && Time.time - finishedAt > 3f && menu.Open == WorkoutMenu.Page.None)
        {
            finishedAt = -1f;
            WorkoutPlan.Work work = obstacles.Done(row.Strokes, stone.CurlsCounted, parkourCounter.timeCounter);
            string letter = WorkoutPlan.Infos[(int)WorkoutPlan.Chosen].letter;
            PlayerPrefs.SetString("workout_last_" + letter, $"last: round {WorkoutPlan.Round} in {(int)work.seconds / 60}:{(int)work.seconds % 60:00}, {work.cleared} of {work.met} cleared");
            PlayerPrefs.Save();
            hud.Log("round_done:" + WorkoutPlan.Chosen, WorkoutPlan.Round, WorkoutPlan.Rounds);
            if (WorkoutPlan.FinishRound(work)) menu.ShowRest(work); else menu.ShowResult(WorkoutPlan.Total);
        }
        menu.Tick(dt);
        hud.Quiet = menu.Open != WorkoutMenu.Page.None;
    }

    void Update()
    {
        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        UpdateMenu(dt);
        UpdateStoneHand();

        // Rowing pauses only while you hold a T in the station task (between touching "start" and "done"),
        // so grabbing the T can't row you away. The course's original code never locks movement at stations;
        // the earlier version of this file locked it from entering the zone, which left you stuck.
        bool tTaskRunning = selectionTaskMeasure != null && selectionTaskMeasure.donePanel != null &&
                            selectionTaskMeasure.donePanel.activeSelf;
        if (hoop.Active && hoop.Tick()) FinishHoop();
        if (lockKey.Active && lockKey.Tick()) FinishHoop();
        if (pin.Active && pin.Tick()) FinishHoop();
        bool busyWithTask = tTaskRunning || StationActive;
        hud.StationText = hoop.Active ? hoop.Status : lockKey.Active ? lockKey.Status : pin.Active ? pin.Status : "";
        hud.StationTitle = stationKind == StationTask.Basketball ? "BASKETBALL" : stationKind == StationTask.VertexLock ? "LOCK THE T" : "LOCK AND KEY";
        hud.stationTrialsExpected = stationKind == StationTask.LockAndKey ? 3 * (lockKey != null ? lockKey.trials : 3)
                                  : stationKind == StationTask.VertexLock ? 3 * pin.trials
                                  : stationKind == StationTask.Basketball ? 3 * hoop.shots : 0; // 3 stations

        // Dumbbell-hand trigger with hysteresis: press above 0.75, release below 0.4.
        float trig = OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, stoneCtrl);
        bool trigNow = triggerHeld ? trig > 0.4f : trig > 0.75f;
        bool pressed = trigNow && !triggerHeld;
        bool released = !trigNow && triggerHeld;
        triggerHeld = trigNow;

        // A or X is the STOP button: hold to brake, press to cancel the slingshot, press in the air to stop and drop.
        bool stopHeld = OVRInput.Get(OVRInput.Button.One) || OVRInput.Get(OVRInput.Button.Three);
        bool stopPressed = OVRInput.GetDown(OVRInput.Button.One) || OVRInput.GetDown(OVRInput.Button.Three);

        // Brakes on the index triggers (13 Dec, the developer: "there's still no brake"; the log showed A/X was never
        // pressed). Hold EITHER trigger on the ground to brake. The free hand's trigger only brakes; the dumbbell
        // hand's trigger also starts the slingshot when you have power, so you stop while you aim. A trigger squeezed
        // during a pull doesn't brake (a hard grip can pull the index finger along). Not in the air: there A/X stops.
        OVRInput.Controller freeCtrl = stoneCtrl == rightController ? leftController : rightController;
        float freeTrig = OVRInput.IsControllerConnected(freeCtrl) ? OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, freeCtrl) : 0f;
        bool freeNow = freeTriggerHeld ? freeTrig > 0.35f : freeTrig > 0.6f;
        bool freePressed = freeNow && !freeTriggerHeld;
        freeTriggerHeld = freeNow;
        bool triggerBrake = triggerBrakes && (freeTriggerHeld || triggerHeld) && !row.IsPulling;

        // After the finish, A or X takes you up to look down at your thawed trail (and back): hold still meanwhile.
        if (thaw != null && thaw.UpdateOverlook(stopPressed)) busyWithTask = true;

        bool started = parkourCounter != null && parkourCounter.parkourStart;
        UpdateDumbbell(started);

        // How hard each pull pushes: curl power, slope. How strongly it buzzes: dumbbell weight, slope.
        float pushDivisor = heaviness > 1f ? 1f + (heaviness - 1f) * uphillPushPenalty : Mathf.Max(0.3f, heaviness);
        float push = (1f + powerBoost * stone.Power) / pushDivisor;
        float buzz = Mathf.Clamp01(pullBuzz * heaviness * (0.6f + 0.08f * stone.mass));

        row.beatPeriod = beat.Running ? 60f / Mathf.Max(1f, beat.Spm) : 0f;

        bool moving = false;
        row.brakeHeld = false;
        if (flying)
        {
            rowVelocity = Vector3.zero;
            row.Tick(dt, push, buzz, false, true);
            if (stopPressed)
            {
                velocity.x = 0f; // stop and drop
                velocity.z = 0f;
                stone.Buzz(0.4f, 0.08f);
            }
            UpdateFlight(dt);
            mode = "flying";
            moving = true;
        }
        else if (busyWithTask)
        {
            if (aiming) CancelAim();
            rowVelocity = Vector3.zero;
            row.Tick(dt, push, buzz, false, true);
            mode = "station";
        }
        else
        {
            // STOP while aiming = cancel the slingshot. Nothing is spent (power is only used up by a launch).
            if (aiming && stopPressed)
            {
                CancelAim();
                stone.Buzz(0.3f, 0.06f);
                hud.Flash("slingshot cancelled: power kept", 1.8f);
                hud.Log("aim_cancel", stone.Charge);
            }
            else if (stopPressed)
            {
                hud.Log("brake_button", rowVelocity.magnitude);
            }

            if (triggerBrakes && (pressed || freePressed) && !row.IsPulling) hud.Log("brake_trigger", rowVelocity.magnitude);

            if (pressed && picked && !row.IsPulling && !stopHeld && menu.Open == WorkoutMenu.Page.None)
            {
                if (stone.Charge >= minLaunchCharge) StartAim();
                // Without power the trigger just brakes; explain only on a jump pad, where you'd want to launch.
                else if (layout != null && layout.TryGetPad(BodyFeet(), 2.5f, out _, out _)) hud.Flash("sling needs power: curl first");
                else if (!triggerBrakes) hud.Flash("sling needs power: curl first");
            }

            // Holding STOP (A/X) or a trigger brakes and blocks pulls (so while you aim, you come to a stop).
            bool braking = stopHeld || triggerBrake;
            row.brakeHeld = braking;
            float slopeAccel = !grounded ? 0f : -grade * 9.81f * (grade > 0f ? slopeGravityUphill : slopeGravity);
            rowVelocity = row.Tick(dt, push, buzz, picked && !aiming && !Shaking && !braking && section < 4 && menu.Open == WorkoutMenu.Page.None, false, slopeAccel);
            // The high ice walls are solid: slow down and stop in front of them.
            Vector3 held = obstacles.Hold(BodyFeet(), rowVelocity);
            if ((held - rowVelocity).sqrMagnitude > 1e-6f) { rowVelocity = held; row.SetVelocity(held); }

            if (aiming)
            {
                if (padLocked)
                {
                    // Slide onto the pad's centre while you aim.
                    Vector3 toPad = padPos - BodyFeet(); toPad.y = 0f;
                    transform.position += toPad * (1f - Mathf.Exp(-dt / 0.1f));
                }
                Vector3 pull = CurrentPull();
                pullTimes.Add(Time.time);
                pullSamples.Add(pull);
                while (pullTimes.Count > 0 && pullTimes[0] < Time.time - 0.3f)
                {
                    pullTimes.RemoveAt(0);
                    pullSamples.RemoveAt(0);
                }

                if (released)
                {
                    aiming = false;
                    HideAim();
                    if (TryGetLaunch(PullBeforeRelease(), out Vector3 v, out float reach))
                    {
                        float spent = stone.SpendAll();
                        if (thaw != null) thaw.OnLaunch(BodyFeet(), spent / stone.Capacity); // a wave of spring
                        Launch(v);
                        hud.OnLaunch(reach, spent);
                        obstacles.CountSling();
                    }
                    else
                    {
                        // Let go without pulling back far enough: the other way to cancel.
                        hud.Flash("no launch (pull was too short): power kept", 1.8f);
                        hud.Log("aim_cancel", stone.Charge);
                    }
                }
                else
                {
                    DrawAim(pull);
                }
            }

            if (!flying) MoveOnGround(rowVelocity, dt);
            moving = flying || rowVelocity.sqrMagnitude > 0.25f; // faster than 0.5 m/s
            mode = flying ? "flying"
                 : aiming ? "aiming"
                 : !picked ? "picking"
                 : row.IsBraking ? "braking"
                 : row.IsPulling ? "rowing"
                 : moving ? "gliding" : "standing";
        }

        // Curls count only on the ground, holding a dumbbell, with no button held on that hand.
        stone.chargingEnabled = picked && !flying && !busyWithTask && !aiming && !triggerHeld && !row.GripHeld(stoneCtrl) && !Shaking && !obstacles.HandsBusy;
        row.externalBrake = stone.IsLifting; // starting a curl stops you, so you can curl standing still
        stone.draining = started && !busyWithTask && moving; // power holds while you stand and curl a set
        UpdateHeaviness(dt);

        if (snapTurn && !aiming) SnapTurn();
        UpdateRiver();
        vignette.Tick(dt, flying ? velocity.magnitude : rowVelocity.magnitude);
        ghost.Tick();
        UpdateArmVisuals();
        monitor.Tick(dt, flying ? 0f : rowVelocity.magnitude, busyWithTask, picked && !hud.Quiet, started);
        // Thaw melts only where you're fast: your rowing speed, or the flight's speed across the ground.
        if (thaw != null) thaw.Motion(flying ? new Vector2(velocity.x, velocity.z).magnitude : rowVelocity.magnitude, flying, inRiver);
        UpdateFatigueModeSwitch();
        Vector3 shiftBack = obstacles.PushOut(BodyFeet()); // walking or leaning into a solid wall (in the air it only keeps track)
        if (!flying) transform.position += shiftBack;
        obstacles.Tick(dt, BodyFeet(), stoneHand.position, flying ? velocity : rowVelocity, flying, busyWithTask || aiming, section, picked);
        hud.ObstacleText = obstacles.Status;
        UpdatePadJump(busyWithTask);
        KeepBodyUnderHead();
        UpdateWind(dt);
        UpdateShake();
        foreach (OVRInput.Controller c in new[] { leftController, rightController })
        {
            if (OVRInput.GetDown(OVRInput.Button.PrimaryThumbstick, c))
            {
                landingShake = !landingShake;
                hud.Flash("landing shake " + (landingShake ? "ON" : "OFF"), 2f);
                hud.Log("shake_toggle", landingShake ? 1f : 0f);
            }
        }
        hud.Tick(dt, mode, moving, stoneHand, heaviness, picked);

        ////////////////////////////////////////////////////////////////////////////////
        // These are for the game mechanism.
        if (OVRInput.GetDown(OVRInput.Button.Two) || OVRInput.GetDown(OVRInput.Button.Four))
        {
            if (parkourCounter != null && parkourCounter.parkourStart)
            {
                Respawn(parkourCounter.currentRespawnPos);
            }
        }
    }

    // ------------------------------------------------------------------ dumbbell

    // Before picking: keep the rack in front of you (move it if you walk or turn away) and watch for a pick.
    // After picking: the dumbbell follows the sagging, lagging weight point of your hand.
    void UpdateDumbbell(bool started)
    {
        if (menu != null && menu.Open == WorkoutMenu.Page.Pick) return; // the stones come after the menu
        if (!picked && WorkoutPlan.Round > 1 && Time.timeSinceLevelLoad > 0.7f)
        {
            stand.Pick(WorkoutPlan.Stone, stone); // the next round: the same stone, straight away
            OnPicked();
            hud.Flash($"ROUND {WorkoutPlan.Round} OF {WorkoutPlan.Rounds}: go!", 5f);
        }
        if (!picked)
        {
            Vector3 headLocal = transform.InverseTransformPoint(hmd.transform.position);
            float yaw = (Quaternion.Inverse(transform.rotation) * hmd.transform.rotation).eulerAngles.y;
            bool farAway = new Vector2(headLocal.x - standAnchorLocal.x, headLocal.z - standAnchorLocal.z).magnitude > 1f;
            bool turnedAway = Mathf.Abs(Mathf.DeltaAngle(yaw, standYaw)) > 100f;
            if (headLocal.y > 0.9f && (!stand.Shown || farAway || turnedAway))
            {
                stand.Show(headLocal, yaw);
                standAnchorLocal = headLocal;
                standYaw = yaw;
            }
            if (stand.Shown && stand.UpdateChoosing(stoneHand, stoneCtrl, stone)) OnPicked();
            else if (started) { stand.Pick(1, stone); OnPicked(); } // the run started without one: take 5 kg
        }
        else
        {
            stand.UpdateHeld(stoneHand, stone);
            if (hideStandAt > 0f && Time.time > hideStandAt) { stand.Hide(); hideStandAt = -1f; }
        }
    }

    // Every curl also pushes you forward (along your glide, or where you face when standing),
    // so curling doesn't leave you standing still.
    void CurlPush()
    {
        if (flying || !picked) return;
        Vector3 dir = rowVelocity.sqrMagnitude > 0.25f ? rowVelocity : hmd.transform.forward;
        dir.y = 0f;
        if (dir.sqrMagnitude < 1e-4f) return;
        row.AddPush(dir.normalized * curlPush * Mathf.Sqrt(Mathf.Max(0.5f, stone.mass) / 5f));
    }

    // The basketball station ended (all shots, skipped, or respawned): bring the dumbbell back and
    // hand the results to the course's record (it prints the part sums divided by 5 as averages).
    // While you hold the dumbbell with the elbow-angle cue, draw the estimated arm and hide that hand's controller
    // model, so the drawn (lagging) arm reads as yours. At a station or with the hand-sag cue, the controller shows.
    // The drawn fist holding the stone stands in for your stone hand, so that hand's controller model is hidden while
    // you hold the stone (the fist sags and lags with the weight; you see your hand being pulled down).
    void UpdateArmVisuals()
    {
        bool showFist = picked && !StationActive;
        Transform want = showFist ? stoneHand : null;
        if (want == hiddenModelHand) return;
        foreach (Renderer r in hiddenModel) if (r != null) r.enabled = true;
        hiddenModel.Clear();
        hiddenModelHand = want;
        if (want == null) return;
        foreach (Renderer r in want.GetComponentsInChildren<Renderer>(true))
            if (r.enabled) { r.enabled = false; hiddenModel.Add(r); }
    }

    void FinishHoop()
    {
        hoopDoneSection = section;
        stand.SetHeldVisible(true);
        bool lk = stationKind == StationTask.LockAndKey, vl = stationKind == StationTask.VertexLock;
        int taken = vl ? pin.Taken : lk ? lockKey.Taken : hoop.Taken, made = vl ? pin.Locked : lk ? lockKey.Locked : hoop.Made;
        float sumTime = vl ? pin.SumTime : lk ? lockKey.SumTime : hoop.SumTime, sumErr = vl ? pin.SumError : lk ? lockKey.SumError : hoop.SumError;
        if (selectionTaskMeasure != null && taken > 0)
        {
            // The course's record prints the part's sums divided by 5 as averages.
            selectionTaskMeasure.partSumTime = sumTime / taken * 5f;
            selectionTaskMeasure.partSumErr = sumErr / taken * 5f;
        }
        hud.Log("station_done", made, taken);
    }

    void OnPicked()
    {
        picked = true;
        WorkoutPlan.Stone = stand.HeldIndex;
        stone.mass = stand.HeldMass;
        stone.rumbleAmplitude = stand.RumbleAmplitude;
        hideStandAt = Time.time + 0.6f;
        hud.OnPick(stone.mass);
        hud.Flash($"{stone.mass:0} kg stone   |   hold a TRIGGER = brake", 4f);
    }

    // Uphill heavier, downhill lighter: the slope of the ground in the direction you're moving
    // (or facing, when standing still), smoothed over about half a second.
    void UpdateHeaviness(float dt)
    {
        float target = 1f;
        grade = 0f;
        if (grounded && !flying)
        {
            Vector3 dir = rowVelocity.sqrMagnitude > 0.09f ? rowVelocity : hmd.transform.forward;
            dir.y = 0f;
            if (dir.sqrMagnitude > 1e-4f)
            {
                dir.Normalize();
                grade = -(groundNormal.x * dir.x + groundNormal.z * dir.z) / Mathf.Max(0.3f, groundNormal.y);
                target = Mathf.Clamp(1f + hillGain * grade, minHeaviness, maxHeaviness);
            }
        }
        heaviness = Mathf.Lerp(heaviness, target, 1f - Mathf.Exp(-dt / 0.5f));
        stone.heaviness = heaviness;
    }

    // ------------------------------------------------------------------ sections (beat and pace)

    int SectionAfterBanner(string bannerName)
    {
        ParkourCounter pc = parkourCounter;
        if (pc == null) return -1;
        if (pc.startBanner != null && bannerName == pc.startBanner.name) return 1;
        if (pc.firstBanner != null && bannerName == pc.firstBanner.name) return 2;
        if (pc.secondBanner != null && bannerName == pc.secondBanner.name) return 3;
        if (pc.finalBanner != null && bannerName == pc.finalBanner.name) return 4;
        return -1;
    }

    void OnSectionChange(int s)
    {
        if (s < 1 || s == section) return; // a banner has several colliders, so it can fire more than once
        section = s;
        hud.OnSection(s);
        if (s > 3)
        {
            beat.SetSection(0);
            pace.Stop();
            finishedAt = Time.time; // the rest or result screen follows (UpdateMenu)
            if (thaw != null) thaw.OnFinish(); // the finish tree blooms with the run's effort
            return;
        }
        ParkourCounter pc = parkourCounter;
        GameObject coins = s == 1 ? pc.firstCoins : s == 2 ? pc.secondCoins : pc.finalCoins;
        GameObject station = s == 1 ? pc.objIX1 : s == 2 ? pc.objIX2 : pc.objIX3;
        beat.SetSection(s);
        pace.StartSection(s, hmd.transform.position, coins, station);
    }

    // ------------------------------------------------------------------ hands

    // The preferred dumbbell hand, unless only the other controller is switched on.
    OVRInput.Controller WantedStoneController()
    {
        OVRInput.Controller preferred = rightHanded ? rightController : leftController;
        OVRInput.Controller other = rightHanded ? leftController : rightController;
        return !OVRInput.IsControllerConnected(preferred) && OVRInput.IsControllerConnected(other) ? other : preferred;
    }

    // Switch hands only after the change has lasted half a second,
    // so a controller that drops out for a moment doesn't make the dumbbell jump between hands.
    void UpdateStoneHand()
    {
        OVRInput.Controller want = WantedStoneController();
        if (want == stoneCtrl) { switchSince = -1f; return; }
        if (switchSince < 0f) { switchSince = Time.time; return; }
        if (Time.time - switchSince < 0.5f) return;
        switchSince = -1f;
        if (aiming) CancelAim();
        AssignHands(want);
        hoop.SetHand(stoneHand, stoneCtrl);
        stone.SetHand(stoneHand, stoneCtrl);
    }

    void AssignHands(OVRInput.Controller stoneController)
    {
        stoneCtrl = stoneController;
        bool left = stoneController == leftController;
        forkCtrl = left ? rightController : leftController;
        stoneHand = left ? rig.leftHandAnchor : rig.rightHandAnchor;
        forkHand = left ? rig.rightHandAnchor : rig.leftHandAnchor;
    }

    static bool IsTracked(OVRInput.Controller c) =>
        OVRInput.IsControllerConnected(c) && OVRInput.GetControllerPositionTracked(c);

    // ------------------------------------------------------------------ body and ground

    // Your feet: under your head, at the rig's floor height (the rig uses floor-level tracking).
    Vector3 BodyFeet()
    {
        Vector3 h = hmd.transform.position;
        return new Vector3(h.x, transform.position.y, h.z);
    }

    void KeepBodyUnderHead()
    {
        if (body == null) return;
        Vector3 h = transform.InverseTransformPoint(hmd.transform.position);
        body.center = new Vector3(h.x, body.height * 0.5f, h.z);
    }

    void MoveOnGround(Vector3 worldVelocity, float dt)
    {
        Vector3 step = new Vector3(worldVelocity.x, 0f, worldVelocity.z) * dt;
        Vector3 feet = BodyFeet();
        Vector3 next = feet + step;

        if (FindGroundBelow(next, stepUp, stepUp + snapDown, out RaycastHit g))
        {
            bool canStand = g.normal.y >= minWalkableNormalY || step.sqrMagnitude < 1e-8f;
            if (canStand)
            {
                // Ease onto the ground height: small bumps are smoothed, big steps still follow quickly.
                float dy = g.point.y - feet.y;
                float tau = Time.time - landTime < 0.6f ? 0.14f : heightSmoothSeconds; // the landing dip springs back
                float ease = Mathf.Abs(dy) > 0.4f ? 1f : 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, tau));
                transform.position += new Vector3(step.x, dy * ease, step.z);
                grounded = everGrounded = true;
                groundNormal = g.normal;
                if (step.sqrMagnitude > 0f) row.AccountMove(step.magnitude);
            }
            else
            {
                row.Stop(); // too steep to row up: stop instead of pushing into it
            }
        }
        else if (everGrounded)
        {
            // Rowed off an edge: keep your momentum and fall.
            transform.position += step;
            grounded = false;
            flying = true;
            flightTime = 0f;
            velocity = new Vector3(worldVelocity.x, 0f, worldVelocity.z);
            if (step.sqrMagnitude > 0f) row.AccountMove(step.magnitude);
        }
        else
        {
            // No ground found since the start: move freely, like the sandbox's original technique.
            transform.position += step;
            if (step.sqrMagnitude > 0f) row.AccountMove(step.magnitude);
        }
    }

    // The first surface below a point, looking from `above` metres higher down to `depth` metres below that
    // start. A thin ray first, then a fatter sphere so seams between road tiles can't let you slip through.
    bool FindGroundBelow(Vector3 point, float above, float depth, out RaycastHit best)
    {
        Vector3 origin = point + Vector3.up * above;
        RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, depth, ~0, QueryTriggerInteraction.Ignore);
        if (Nearest(hits, out best)) return true;
        hits = Physics.SphereCastAll(origin, 0.15f, Vector3.down, depth, ~0, QueryTriggerInteraction.Ignore);
        return Nearest(hits, out best);
    }

    bool Nearest(RaycastHit[] hits, out RaycastHit best)
    {
        best = default;
        float bestDist = float.MaxValue;
        bool found = false;
        foreach (RaycastHit h in hits)
        {
            if (h.distance <= 0f) continue; // a sphere cast that started inside something
            if (h.collider.transform.IsChildOf(transform)) continue;
            if (HasIgnoredTag(h.collider)) continue;
            if (h.collider.name == "Basketball" || h.collider.transform.root.name == "BasketballHoop") continue;
            if (h.distance < bestDist) { bestDist = h.distance; best = h; found = true; }
        }
        return found;
    }

    void Respawn(Vector3 position)
    {
        if (hoop.Active) { hoop.End(); FinishHoop(); }
        if (lockKey.Active) { lockKey.End(); FinishHoop(); }
        if (pin.Active) { pin.End(); FinishHoop(); }
        CancelAim();
        flying = false;
        velocity = Vector3.zero;
        row.Stop();
        Vector3 offset = BodyFeet() - transform.position; // keep your head where the respawn point is
        transform.position = position - offset;
        if (FindGroundBelow(position, 3f, 30f, out RaycastHit g))
        {
            transform.position += Vector3.up * (g.point.y - transform.position.y);
            grounded = everGrounded = true;
        }
        hud.OnRespawn();
    }

    void SnapTurn()
    {
        float x = 0f;
        foreach (OVRInput.Controller c in new[] { leftController, rightController })
        {
            if (!OVRInput.IsControllerConnected(c)) continue;
            float v = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, c).x;
            if (Mathf.Abs(v) > Mathf.Abs(x)) x = v;
        }
        if (turnArmed && Mathf.Abs(x) > 0.7f)
        {
            transform.RotateAround(hmd.transform.position, Vector3.up, Mathf.Sign(x) * snapTurnAngle);
            turnArmed = false;
        }
        else if (Mathf.Abs(x) < 0.3f)
        {
            turnArmed = true;
        }
    }

    // ------------------------------------------------------------------ slingshot

    void StartAim()
    {
        aiming = true;
        pullTimes.Clear();
        pullSamples.Clear();
        forkIsAnchor = slingFromPressPoint || !IsTracked(forkCtrl);
        slingAnchorLocal = transform.InverseTransformPoint(stoneHand.position);
        // On (or near) a jump pad, the launch locks to the pad's arc: you slide onto the pad's centre and fly
        // along its arrows at 45 degrees, through its coins. Test 5: free launches went off at about 30 degrees
        // and flew under the high coins.
        padLocked = layout != null && layout.TryGetPad(BodyFeet(), 2.5f, out padPos, out padAim);
        if (!padLocked && obstacles.AtWall(BodyFeet(), out padAim)) { padLocked = true; padPos = BodyFeet(); } // over the wall ahead
        if (padLocked)
        {
            row.Stop();
            hud.Flash(stone.Fill >= 0.99f ? "JUMP PAD: arc locked, full power!" : $"JUMP PAD: arc locked, power {stone.Fill * 100f:0}% (full reaches all coins)", 2.5f);
        }
    }

    void CancelAim()
    {
        aiming = false;
        HideAim();
    }

    // The launch goes from the dumbbell hand toward the fork (the other hand, or the anchor point).
    Vector3 CurrentPull()
    {
        Vector3 fork = forkIsAnchor ? transform.TransformPoint(slingAnchorLocal) : forkHand.position;
        return fork - stoneHand.position;
    }

    // Average of the pull from about 0.15 to 0.05 s before release, so the release jerk doesn't spoil the aim.
    Vector3 PullBeforeRelease()
    {
        Vector3 sum = Vector3.zero;
        int n = 0;
        for (int i = 0; i < pullTimes.Count; i++)
        {
            float age = Time.time - pullTimes[i];
            if (age >= 0.05f && age <= 0.15f) { sum += pullSamples[i]; n++; }
        }
        if (n > 0) return sum / n;
        return pullSamples.Count > 0 ? pullSamples[pullSamples.Count - 1] : Vector3.zero;
    }

    bool TryGetLaunch(Vector3 pull, out Vector3 v, out float reach)
    {
        v = Vector3.zero;
        reach = 0f;
        Vector3 flat = new(pull.x, 0f, pull.z);
        if (flat.magnitude < 0.03f) return false;

        float length = pull.magnitude;
        float angle = Mathf.Clamp(Mathf.Atan2(pull.y, flat.magnitude) * Mathf.Rad2Deg, minAngle, maxAngle);
        if (padLocked && Vector3.Angle(flat, padAim) < 60f)
        {
            flat = padAim * flat.magnitude; // the pad aims: along its arrows, at 45 degrees
            angle = 45f;
        }

        float c = stone.Charge;
        if (c < minLaunchCharge || length < pullClick) return false; // no power or too short a pull: no launch
        reach = SampleReach(c);
        if (padLocked) reach = Mathf.Min(reach, obstacles.MostReach);

        // Projectile: speed^2 = g * reach-at-45-degrees; the chosen angle then sets the real range.
        float speed = Mathf.Sqrt(gravity * reach);
        float a = angle * Mathf.Deg2Rad;
        v = flat.normalized * (speed * Mathf.Cos(a)) + Vector3.up * (speed * Mathf.Sin(a));
        return true;
    }

    float SampleReach(float charge)
    {
        float x = Mathf.Clamp(charge, 0f, reachByCurls.Length - 1);
        int i = Mathf.FloorToInt(x);
        if (i >= reachByCurls.Length - 1) return reachByCurls[reachByCurls.Length - 1];
        return Mathf.Lerp(reachByCurls[i], reachByCurls[i + 1], x - i);
    }

    void Launch(Vector3 v)
    {
        flying = true;
        grounded = false;
        velocity = v;
        flightTime = 0f;
        row.Stop();
        stone.Buzz(0.8f, 0.15f);
    }

    // The flight is computed at your feet (under your head) and applied to the rig as a shift.
    void UpdateFlight(float dt)
    {
        flightTime += dt;
        if (flightTime > maxFlightTime) { velocity.x = 0f; velocity.z = 0f; }

        Vector3 p0 = BodyFeet();
        velocity += Vector3.down * gravity * dt;
        Vector3 p1 = obstacles.Fly(p0, p0 + velocity * dt); // a solid ice wall holds you until you're above it

        if (WorldCast(p0, p1, out RaycastHit hit))
        {
            if (hit.normal.y > 0.5f && velocity.y <= 0f)
            {
                transform.position += hit.point - p0; // landed on walkable ground
                groundNormal = hit.normal;
                Land();
                return;
            }
            // Hit a wall or underside: lose forward speed and drop.
            velocity.x = 0f;
            velocity.z = 0f;
            if (velocity.y > 0f) velocity.y = 0f;
            return;
        }
        transform.position += p1 - p0;

        if (transform.position.y < -50f) // fell out of the world
        {
            bool started = parkourCounter != null && parkourCounter.parkourStart;
            Respawn(started ? parkourCounter.currentRespawnPos : startPosition);
        }
    }

    void Land()
    {
        flying = false;
        grounded = everGrounded = true;
        float impact = Mathf.Max(0f, -velocity.y); // falling speed at touchdown (m/s)
        row.SetVelocity(Vector3.ClampMagnitude(new Vector3(velocity.x, 0f, velocity.z) * landingCarry, maxLandingGlide)); // roll out gently
        velocity = Vector3.zero;

        // Landing impact, stronger for harder landings: a thump in both controllers, a thud, and (if landingShake
        // is on) a stumble of the view: a deep bounce, a sideways sway and a nod.
        landTime = Time.time;
        // Right after loading, the game drops you about 1 m onto the ground: no impact effects for that.
        if (Time.timeSinceLevelLoad < 3f) { hud.OnLand(); return; }
        float strength = Mathf.Clamp01(impact / 10f);
        StartCoroutine(Thump(0.5f + 0.5f * strength, 0.12f + 0.18f * strength));
        if (landingShake && impact > 2f)
        {
            shakeStart = Time.time;
            shakeDip = Mathf.Min(maxShakeDip, shakeDipPerSpeed * impact);
            shakeRoll = Mathf.Min(maxShakeRoll, shakeRollPerSpeed * impact) * (Random.value < 0.5f ? -1f : 1f);
            shakePivot = transform.InverseTransformPoint(hmd.transform.position);
            shakePivot.y = 0f; // stumble around your feet
            hud.Log("shake", impact);
        }
        if (impactSource != null && thud != null) impactSource.PlayOneShot(thud, 0.3f + 0.7f * strength);
        hud.OnLand();
    }

    // In the river: water drag on the glide, a splash and a message when you enter, logged in and out.
    void UpdateRiver()
    {
        bool now = river != null && !flying && river.InRiver(BodyFeet());
        // Thaw: ice you haven't melted is slush and drags more than open water.
        float iceDrag = now && thaw != null ? thaw.RiverDragFactor(BodyFeet()) : 1f;
        row.waterDrag = now ? river.Drag * iceDrag : 0f;
        if (now == inRiver) return;
        inRiver = now;
        float speed = rowVelocity.magnitude;
        hud.Log(now ? "river_in" : "river_out", speed, iceDrag);
        if (now)
        {
            hud.Flash(iceDrag > 1.01f ? "FROZEN RIVER: slush drags. Row hard to break the ice!" : "RIVER: water drag, row hard!", 2.5f);
            if (impactSource != null && splash != null) impactSource.PlayOneShot(splash, Mathf.Clamp01(0.3f + speed / 8f));
        }
    }

    // Flick a thumbstick down to cycle the fatigue mode, up to switch the weight cue (for comparing conditions). Logged.
    void UpdateFatigueModeSwitch()
    {
        float y = 0f;
        foreach (OVRInput.Controller c in new[] { leftController, rightController })
        {
            if (!OVRInput.IsControllerConnected(c)) continue;
            float v = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, c).y;
            if (Mathf.Abs(v) > Mathf.Abs(y)) y = v;
        }
        // Flick up before the run: ice obstacles on or off. The scene reloads, so the course is built afresh.
        if (modeArmed && y > 0.8f && (parkourCounter == null || !parkourCounter.parkourStart) && section == 0)
        {
            modeArmed = false;
            ObstacleCourse.Wanted = !ObstacleCourse.Wanted;
            UnityEngine.SceneManagement.SceneManager.LoadScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex);
            return;
        }
        if (modeArmed && y < -0.8f)
        {
            modeArmed = false;
            var next = (StoneCharger.FatigueMode)(((int)stone.fatigueMode + 1) % 3);
            stone.SetFatigueMode(next);
            hud.Flash(next switch
            {
                StoneCharger.FatigueMode.EaseWhenTired => "stone: gets LIGHTER as you tire",
                StoneCharger.FatigueMode.HeavierWhenTired => "stone: gets HEAVIER as you tire",
                _ => "stone: fatigue reaction OFF",
            }, 2.5f);
            hud.Log("fatigue_mode", (int)next);
        }
        else if (Mathf.Abs(y) < 0.3f) modeArmed = true;
    }

    bool Shaking => landingShake && Time.time - shakeStart < shakeSeconds;

    // The landing stumble, applied to the rig's tracking space (only what you see and your hands move;
    // the body capsule, coins and ground following are unaffected). Pulls and curls are ignored meanwhile.
    void UpdateShake()
    {
        Transform ts = rig.trackingSpace;
        if (ts == null) return;
        if (!tsBaseSaved) { tsBasePos = ts.localPosition; tsBaseRot = ts.localRotation; tsBaseSaved = true; }
        float t = Time.time - shakeStart;
        if (!Shaking)
        {
            if (t < shakeSeconds + 0.5f) { ts.localPosition = tsBasePos; ts.localRotation = tsBaseRot; }
            return;
        }
        float y = -shakeDip * Mathf.Exp(-t / 0.22f) * Mathf.Cos(2f * Mathf.PI * 2.5f * t);
        float roll = shakeRoll * Mathf.Exp(-t / 0.3f) * Mathf.Sin(2f * Mathf.PI * 3.5f * t);
        float pitch = shakePitch * Mathf.Exp(-t / 0.25f) * Mathf.Sin(2f * Mathf.PI * 3f * t);
        Vector3 fwd = transform.InverseTransformDirection(hmd.transform.forward); fwd.y = 0f;
        fwd = fwd.sqrMagnitude > 1e-4f ? fwd.normalized : Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        Quaternion q = Quaternion.AngleAxis(roll, fwd) * Quaternion.AngleAxis(pitch, right);
        ts.localRotation = q * tsBaseRot;
        ts.localPosition = q * (tsBasePos - shakePivot) + shakePivot + Vector3.up * y;
    }

    System.Collections.IEnumerator Thump(float amplitude, float seconds)
    {
        OVRInput.SetControllerVibration(0.4f, amplitude, OVRInput.Controller.Touch); // both controllers, low and heavy
        yield return new WaitForSeconds(seconds);
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.Touch);
    }

    // Wind that grows with your speed (rowing, rolling downhill or flying).
    void UpdateWind(float dt)
    {
        if (windSource == null) return;
        float speed = flying ? velocity.magnitude : rowVelocity.magnitude;
        float target = windVolume * Mathf.Clamp01((speed - 1.5f) / 9f);
        windSource.volume = Mathf.Lerp(windSource.volume, target, 1f - Mathf.Exp(-dt / 0.2f));
        windSource.pitch = 0.7f + Mathf.Min(speed, 15f) * 0.04f;
    }

    // Sounds made in code: soft wind noise (looped) and a low thud.
    void MakeSounds()
    {
        const int rate = 22050;
        var rng = new System.Random(3);
        var noise = new float[rate * 2];
        float lp = 0f, lp2 = 0f;
        for (int i = 0; i < noise.Length; i++)
        {
            lp += ((float)rng.NextDouble() * 2f - 1f - lp) * 0.08f; // low-passed noise: a soft rush
            lp2 += (lp - lp2) * 0.3f;
            noise[i] = lp2 * 3f;
        }
        var windClip = AudioClip.Create("Wind", noise.Length, 1, rate, false);
        windClip.SetData(noise, 0);
        windSource = hmd.AddComponent<AudioSource>();
        windSource.clip = windClip;
        windSource.loop = true;
        windSource.volume = 0f;
        windSource.spatialBlend = 0f;
        windSource.Play();

        var t = new float[rate / 3];
        for (int i = 0; i < t.Length; i++)
        {
            float s = i / (float)rate;
            t[i] = (Mathf.Sin(2f * Mathf.PI * (75f - 30f * s) * s) * 0.9f + ((float)rng.NextDouble() - 0.5f) * 0.3f * Mathf.Exp(-40f * s))
                   * Mathf.Exp(-9f * s);
        }
        thud = AudioClip.Create("Thud", t.Length, 1, rate, false);
        thud.SetData(t, 0);
        impactSource = hmd.AddComponent<AudioSource>();
        impactSource.playOnAwake = false;
        impactSource.spatialBlend = 0f;

        var sp = new float[rate / 2]; // a splash: a burst of bright noise that fades
        float hp = 0f, prev = 0f;
        for (int i = 0; i < sp.Length; i++)
        {
            float s = i / (float)rate;
            float white = (float)rng.NextDouble() * 2f - 1f;
            hp = 0.85f * (hp + white - prev); prev = white; // high-passed: hissy, watery
            sp[i] = hp * 0.7f * Mathf.Exp(-6f * s) * Mathf.Min(1f, s * 60f);
        }
        splash = AudioClip.Create("Splash", sp.Length, 1, rate, false);
        splash.SetData(sp, 0);
    }

    // Raycast along one flight step, ignoring our own colliders, triggers, coins, banners and station zones.
    bool WorldCast(Vector3 from, Vector3 to, out RaycastHit best)
    {
        best = default;
        Vector3 start = from + Vector3.up * 0.3f; // start a little above the feet so we don't begin inside the ground
        Vector3 d = to - start;
        float dist = d.magnitude;
        if (dist < 1e-5f) return false;
        return Nearest(Physics.RaycastAll(start, d / dist, dist, ~0, QueryTriggerInteraction.Ignore), out best);
    }

    static bool HasIgnoredTag(Collider c)
    {
        foreach (string tag in IgnoredTags)
            if (c.CompareTag(tag)) return true;
        return false;
    }

    // With the ice obstacles on: on a jump pad, or right in front of a high wall, with squats saved up, a real jump carries you along the pad's arrows,
    // further with every squat. The landing spot shows how far. The slingshot works as before.
    bool showingPadArc;
    void UpdatePadJump(bool busy)
    {
        Vector3 aim = default;
        bool ready = obstacles.Active && picked && !flying && !busy && !aiming;
        bool onPad = ready && ((layout != null && layout.TryGetPad(BodyFeet(), 2.5f, out _, out aim)) || obstacles.AtWall(BodyFeet(), out aim));
        obstacles.OnPad = onPad;
        int walls = onPad ? obstacles.WallsAhead(BodyFeet()) : 0;
        float reach = onPad ? obstacles.SquatReach : 0f;
        if (reach <= 0f)
        {
            if (showingPadArc) { showingPadArc = false; if (!aiming) HideAim(); }
            return;
        }
        float each = Mathf.Sqrt(gravity * reach * 0.5f); // forward and up: 45 degrees
        Vector3 v = aim * each + Vector3.up * each;
        bool enough = walls > 0;
        if (obstacles.TookOff && !enough) hud.Flash("not enough squats yet: this jump wouldn't clear the wall", 2.5f);
        if (obstacles.TookOff && enough)
        {
            showingPadArc = false;
            HideAim();
            int squats = obstacles.SpendSquats();
            if (thaw != null) thaw.OnLaunch(BodyFeet(), reach / 30f);
            Launch(v);
            hud.OnLaunch(reach, 0f);
            hud.Log("squat_jump", squats, reach);
            return;
        }
        showingPadArc = true;
        DrawArc(v);
        arcLine.enabled = false; // only the landing spot: this close, the line is a thick bar in front of your face
    }

    void DrawAim(Vector3 pull)
    {
        DrawSlingshot();

        if (!TryGetLaunch(pull, out Vector3 v, out _))
        {
            arcLine.enabled = false;
            landingMarker.gameObject.SetActive(false);
            return;
        }
        DrawArc(v);
    }

    void DrawArc(Vector3 v)
    {
        // Simulate the same flight from your feet to draw the path and find the landing spot.
        arcPoints.Clear();
        Vector3 p = BodyFeet();
        Vector3 vel = v;
        Vector3 lift = Vector3.up * arcDrawHeight;
        arcPoints.Add(p + lift);
        bool landed = false;
        Vector3 landPoint = p;
        const float step = 0.03f;
        for (float t = 0f; t < maxFlightTime; t += step)
        {
            vel += Vector3.down * gravity * step;
            Vector3 n = obstacles.Fly(p, p + vel * step);
            if (vel.y <= 0f && WorldCast(p, n, out RaycastHit hit) && hit.normal.y > 0.5f)
            {
                landPoint = hit.point;
                arcPoints.Add(hit.point + lift);
                landed = true;
                break;
            }
            arcPoints.Add(n + lift);
            p = n;
        }

        arcLine.enabled = true;
        arcLine.positionCount = arcPoints.Count;
        arcLine.SetPositions(arcPoints.ToArray());

        landingMarker.gameObject.SetActive(landed);
        // On top of the deep snow, or the marker would be buried.
        if (landed) landingMarker.position = landPoint + Vector3.up * (0.02f + (thaw != null ? thaw.SnowTop(landPoint) : 0f));
    }

    void HideAim()
    {
        if (arcLine) arcLine.enabled = false;
        if (bandLine) bandLine.enabled = false;
        if (landingMarker) landingMarker.gameObject.SetActive(false);
        if (slingshot) slingshot.gameObject.SetActive(false);
        foreach (LineRenderer b in slingBands) if (b) b.enabled = false;
    }

    // A wooden Y-shaped slingshot (13 Dec late, the developer: "whenever I pull the trigger, a slingshot should
    // appear"). It stands where you pressed the trigger, facing the way you'll fly, and two rubber bands run from its
    // prongs to the stone in your hand.
    void MakeSlingshot()
    {
        slingshot = new GameObject("Slingshot").transform;
        Color wood = new(0.45f, 0.28f, 0.14f);
        SlingPart(PrimitiveType.Cylinder, new Vector3(0f, -0.07f, 0f), Quaternion.identity, new Vector3(0.025f, 0.06f, 0.025f), wood); // handle
        SlingPart(PrimitiveType.Sphere, Vector3.zero, Quaternion.identity, Vector3.one * 0.035f, wood);                                 // fork
        for (int s = 0; s < 2; s++)
        {
            float side = s == 0 ? -1f : 1f;
            Quaternion tilt = Quaternion.Euler(0f, 0f, -side * 28f); // each prong leans outwards
            SlingPart(PrimitiveType.Cylinder, tilt * new Vector3(0f, 0.05f, 0f), tilt, new Vector3(0.02f, 0.05f, 0.02f), wood);
            var tip = new GameObject("ProngTip").transform;
            tip.SetParent(slingshot, false);
            tip.localPosition = tilt * new Vector3(0f, 0.1f, 0f);
            prongTips[s] = tip;
            slingBands[s] = MakeLine("SlingRubber", 0.008f, new Color(0.6f, 0.12f, 0.08f));
            slingBands[s].enabled = false;
        }
        slingshot.gameObject.SetActive(false);
    }

    void SlingPart(PrimitiveType type, Vector3 pos, Quaternion rot, Vector3 scale, Color c)
    {
        var go = GameObject.CreatePrimitive(type);
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(slingshot, false);
        go.transform.localPosition = pos;
        go.transform.localRotation = rot;
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().material.color = c;
    }

    void DrawSlingshot()
    {
        Vector3 fork = forkIsAnchor ? transform.TransformPoint(slingAnchorLocal) : forkHand.position;
        Vector3 pouch = stone.VisualPosition; // the (sagging) stone in your hand sits in the bands
        Vector3 aim = fork - pouch;           // you fly the way the bands would shoot the stone
        Vector3 flat = new(aim.x, 0f, aim.z);
        if (flat.sqrMagnitude < 1e-4f) flat = hmd.transform.forward;
        Quaternion rot = Quaternion.LookRotation(flat.normalized, Vector3.up);
        slingshot.gameObject.SetActive(true);
        slingshot.SetPositionAndRotation(fork - rot * new Vector3(0f, 0.09f, 0f), rot); // prong tips around your press point
        for (int s = 0; s < 2; s++)
        {
            slingBands[s].enabled = true;
            slingBands[s].SetPosition(0, prongTips[s].position);
            slingBands[s].SetPosition(1, pouch);
        }
    }

    static LineRenderer MakeLine(string name, float width, Color color)
    {
        LineRenderer line = new GameObject(name).AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.widthMultiplier = width;
        line.positionCount = 2;
        line.material = new Material(Shader.Find("Sprites/Default"));
        line.startColor = color;
        line.endColor = color;
        line.numCapVertices = 2;
        return line;
    }

    void OnTriggerEnter(Collider other)
    {

        // These are for the game mechanism.
        if (other.CompareTag("banner"))
        {
            stage = other.gameObject.name;
            parkourCounter.isStageChange = true;
            if (hud != null) hud.OnBanner(stage);
            OnSectionChange(SectionAfterBanner(stage));
        }
        else if (other.CompareTag("objectInteractionTask") && stationKind != StationTask.OriginalT)
        {
            if (pace != null && pace.Running) { pace.ReachedStation(); hud.OnStation(section, pace.GapSeconds); }
            if (StationActive || hoopDoneSection == section || flying) return; // once per section
            row.Stop();
            Vector3 face = hmd.transform.forward;
            face.y = 0f;
            if (face.sqrMagnitude < 1e-4f) face = other.transform.position - BodyFeet();
            if (stationKind == StationTask.Basketball) hoop.Begin(BodyFeet(), face, stoneHand, stoneCtrl);
            else if (stationKind == StationTask.VertexLock) pin.Begin(BodyFeet(), face);
            else lockKey.Begin(BodyFeet(), face);
            stand.SetHeldVisible(false); // that hand holds the ball, the T or the key now
            hud.Log("station_start", section);
        }
        else if (other.CompareTag("objectInteractionTask"))
        {
            if (pace != null && pace.Running) { pace.ReachedStation(); hud.OnStation(section, pace.GapSeconds); }
            // Re-entering the zone in the middle of a part (after drifting out) must not reset it.
            if (selectionTaskMeasure.completeCount > 0 || selectionTaskMeasure.donePanel.activeSelf) return;
            selectionTaskMeasure.isTaskStart = true;
            selectionTaskMeasure.scoreText.text = "";
            selectionTaskMeasure.partSumErr = 0f;
            selectionTaskMeasure.partSumTime = 0f;
            // The task is laid out for standing at the panel's centre: "start" and "done" are 0.7 m to the
            // left and right, a little ahead, at waist height. You enter the zone at its edge and a glide can't
            // stop exactly at the centre, so stop the glide and bring the panel to where you stand, facing the
            // way you face (the course's code turned it to face you from the zone centre instead).
            row.Stop();
            Vector3 face = hmd.transform.forward;
            face.y = 0f;
            if (face.sqrMagnitude < 1e-4f) face = other.transform.position - BodyFeet();
            face.y = 0f;
            face = face.sqrMagnitude > 1e-4f ? face.normalized : Vector3.forward;
            Transform ui = selectionTaskMeasure.taskUI.transform;
            ui.position = BodyFeet() + face * 0.1f;
            ui.rotation = Quaternion.LookRotation(face, Vector3.up);
            selectionTaskMeasure.taskStartPanel.SetActive(true);
            if (hud != null) hud.Flash("station: touch START (left), DONE (right)", 4f);
        }
        else if (other.CompareTag("coin"))
        {
            TryCollectCoin(other, true);
        }
        // These are for the game mechanism.
    }

    // Thaw: a frozen coin can't be collected; if it thaws while you're still inside it, it is collected then.
    void OnTriggerStay(Collider other)
    {
        if (thaw != null && thaw.Active && other.CompareTag("coin")) TryCollectCoin(other, false);
    }

    void TryCollectCoin(Collider other, bool entering)
    {
        if (!other.gameObject.activeInHierarchy) return;
        if (thaw != null && thaw.IsFrozen(other.gameObject))
        {
            if (entering) thaw.OnFrozenCoinTouched(other.gameObject);
            return;
        }
        parkourCounter.coinCount += 1;
        GetComponent<AudioSource>().Play();
        other.gameObject.SetActive(false);
        if (hud != null) hud.OnCoin();
    }
}
