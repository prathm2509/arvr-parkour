using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

// The main script: it reads the controllers and puts the game together. It is the one script the course's scene knows;
// it adds all the other parts at the start, so the scene file is unchanged.
//
//   MENU     pick a routine and 1 to 3 rounds (WorkoutMenu, WorkoutPlan), then a stone (StoneStand)
//   ROW      hold GRIP and pull your hands to your chest: every pull adds speed and you glide like a boat (StoneRow)
//   BRAKE    hold either index TRIGGER, or A / X
//   DODGE    squat under beams and through tunnels, lean through gaps, punch blocks (ObstacleCourse, ObstacleRules)
//   JUMP     high ice walls are solid. Two ways over them, on a jump pad or right in front of a wall:
//            squat to charge, then really jump; or curl the stone to charge, then use the slingshot
//            (stone hand's TRIGGER, pull back, let go)
//   STATION  lock the T's three corners (PinStation)
//   B or Y   back to the start of this part.   Thumbstick left / right: turn.   A or X at a station: skip it.
//
// The class is spread over three files:
//   LocomotionTechnique.cs         this one: setup, menu and rounds, the frame, stations, coins
//   LocomotionTechnique.Ground.cs  hands, feet, following the ground, hills, rivers, wind
//   LocomotionTechnique.Jumps.cs   slingshot, squat jumps, flight, landing
public partial class LocomotionTechnique : MonoBehaviour
{
    [Header("Set in the course's scene")]
    public OVRInput.Controller leftController = OVRInput.Controller.LTouch;
    public OVRInput.Controller rightController = OVRInput.Controller.RTouch;
    public GameObject hmd;
    public ParkourCounter parkourCounter;
    public string stage;
    public SelectionTaskMeasure selectionTaskMeasure;

    [Header("Hands")]
    [Tooltip("With both controllers on, the stone sits in the right hand (untick for left). With one controller, it goes to whichever one is on.")]
    public bool rightHanded = true;

    [Header("Rowing")]
    [Tooltip("How much harder each pull pushes per unit of curl power (a full set with 5 kg = power 1, with 10 kg = 2).")]
    public float powerBoost = 0.6f;
    [Tooltip("Vibration while pulling, before the stone's weight and the slope scale it.")]
    public float pullBuzz = 0.15f;
    [Tooltip("Power added for each T locked at a station, as a share of a full bar.")]
    public float stationPowerBonus = 0.25f;

    [Header("Debug (read only)")]
    [SerializeField] string mode;
    [SerializeField] bool picked;
    [SerializeField] int section;       // 0 before the start banner, then part 1 to 3, 4 after the finish

    OVRCameraRig rig;
    StoneCharger stone;
    StoneRow row;
    StoneStand stand;
    WorkoutHud hud;
    JumpPads pads;
    Hills hills;
    River river;
    Thaw thaw;
    ComfortVignette vignette;
    GhostRace ghost;
    RowingMonitor monitor;
    PinStation station;
    ObstacleCourse obstacles;
    WorkoutMenu menu;

    int stationDone = -1;               // the part whose station is finished
    float usualKick, finishedAt = -1f;
    float hideStandAt = -1f, standYaw;
    bool triggerHeld, freeTriggerHeld;
    Vector3 startPosition, standAnchorLocal, rowVelocity;

    T Part<T>() where T : Component => GetComponent<T>() is T there && there != null ? there : gameObject.AddComponent<T>();

    void Start()
    {
        rig = GetComponent<OVRCameraRig>();
        if (rig == null) rig = GetComponentInChildren<OVRCameraRig>();
        if (rig == null) rig = FindFirstObjectByType<OVRCameraRig>();
        if (rig == null)
        {
            Debug.LogError("LocomotionTechnique: no OVRCameraRig found in the scene.");
            enabled = false;
            return;
        }
        if (hmd == null) hmd = rig.centerEyeAnchor.gameObject;
        if (leftController == OVRInput.Controller.None) leftController = OVRInput.Controller.LTouch;
        if (rightController == OVRInput.Controller.None) rightController = OVRInput.Controller.RTouch;
        Transform head = hmd.transform, left = rig.leftHandAnchor, right = rig.rightHandAnchor;
        AssignHands(WantedStoneController());

        // Exercise: the stone and its curls, rowing.
        stone = Part<StoneCharger>();
        stone.Init(transform, stoneHand, head, stoneCtrl);
        row = Part<StoneRow>();
        row.Init(transform, head, left, leftController, right, rightController);
        usualKick = row.kick;
        stand = Part<StoneStand>();
        stand.Build(transform);

        // What you see and what is logged: the label above your hand, the rowing monitor, the ghost of your best run.
        hud = Part<WorkoutHud>();
        hud.Init(stone, row, parkourCounter, head);
        ghost = Part<GhostRace>();
        monitor = Part<RowingMonitor>();
        monitor.Init(transform, head, row, stone, ghost, hud);
        hud.monitor = monitor;
        hud.ghost = ghost;
        vignette = Part<ComfortVignette>();
        vignette.Init(head);

        // The course: stations, jump pads, hills, rivers, snow, obstacles.
        station = Part<PinStation>();
        station.Init(transform, head, left, right, leftController, rightController, selectionTaskMeasure);
        station.TrialDone += (trial, finished, error, seconds) =>
        {
            hud.OnLockTrial(error, seconds, station.vertexThreshold);
            hud.Log("pin_rotation", station.LastRotationError); // degrees left between the two Ts
            stone.AddEnergy(stone.Capacity * stationPowerBonus);
            hud.Flash($"+{stationPowerBonus * 100f:0}% POWER", 2f);
        };
        hud.stationTrialsExpected = WorkoutPlan.StationTriesInAll;
        hud.Log("station_tries", WorkoutPlan.StationTriesInAll);
        pads = Part<JumpPads>();
        pads.Build();
        hills = Part<Hills>();
        hills.Build();
        river = Part<River>();
        river.Build();
        thaw = Part<Thaw>();
        thaw.Init(transform, head, stone, row, river, hud, parkourCounter);
        obstacles = Part<ObstacleCourse>();
        obstacles.Init(transform, head, stone, hud, parkourCounter, p => FindGroundBelow(p, 3f, 8f, out RaycastHit h) ? h.point.y : p.y);
        hud.ObstacleScore = () => obstacles.Result;

        // The menu and the rounds.
        menu = Part<WorkoutMenu>();
        menu.Init(head, left, right);
        menu.Started += () => { obstacles.Lay(WorkoutPlan.Now); ApplyWorkout(); ghost.SetCourse(ghost.course); };
        menu.NextRound += () => StartCoroutine(LoadAgain(WorkoutPlan.NextRound));
        menu.NewWorkout += () => StartCoroutine(LoadAgain(WorkoutPlan.Reset));
        ApplyWorkout();
        ghost.scoreProvider = () => hud.Score(true, parkourCounter.timeCounter).total;
        ghost.Init(parkourCounter, head, left, right);

        // The course's capsule (radius 0.5, height 1.7), which collects the coins, is centred on the floor, so half of it is
        // underground. Same size, but it now stands on the floor under your head (KeepBodyUnderHead).
        body = GetComponent<CapsuleCollider>();
        startPosition = transform.position;
        if (FindGroundBelow(BodyFeet(), 3f, 30f, out RaycastHit g))
        {
            transform.position += Vector3.up * (g.point.y - transform.position.y);
            grounded = everGrounded = true;
        }
        MakeSounds();
        MakeJumpVisuals();
    }

    // ------------------------------------------------------------------ the workout: menu, rounds, rest

    // What this round of the chosen routine changes: the pull, the signs at the pads, and which best run you race.
    // Runs are only compared on the same course version: r(ivers) h(ills) p(ads), t1 = melting, o5 = with ice
    // tunnels (o1 to o4 were earlier versions), then the routine's letter and the round.
    void ApplyWorkout()
    {
        WorkoutPlan.Level level = WorkoutPlan.Now;
        ghost.course = $"r{river.Count}h{hills.Count}p{pads.Count}t1o5{WorkoutPlan.Suffix}";
        hud.Log("course:" + ghost.course, WorkoutPlan.Round, WorkoutPlan.Rounds);
        row.kick = usualKick * level.pull;
        pads.SetText($"JUMP PAD\nsquat {level.squatsPerWall}{(level.oneByOne ? "" : " or more")} times, then JUMP\n(or curl, then sling)");
    }

    // Load the course again (it is winter again) after a fade: for the next round, or a new workout.
    IEnumerator LoadAgain(System.Action before)
    {
        yield return thaw.FadeOut(0.4f);
        before();
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    // The menu before the run, and the rest or result screen a moment after the finish.
    void UpdateMenu(float dt)
    {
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

    // ------------------------------------------------------------------ every frame

    void Update()
    {
        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        UpdateMenu(dt);
        UpdateStoneHand();

        if (station.Active && station.Tick()) FinishStation();
        bool atStation = station.Active;
        hud.StationText = atStation ? station.Status : "";

        // The stone hand's trigger, with some slack: pressed above 0.75, released below 0.4. The other hand's only brakes.
        float trig = OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, stoneCtrl);
        bool trigNow = triggerHeld ? trig > 0.4f : trig > 0.75f;
        bool pressed = trigNow && !triggerHeld, released = !trigNow && triggerHeld;
        triggerHeld = trigNow;
        OVRInput.Controller freeCtrl = stoneCtrl == rightController ? leftController : rightController;
        float freeTrig = OVRInput.IsControllerConnected(freeCtrl) ? OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, freeCtrl) : 0f;
        bool freeNow = freeTriggerHeld ? freeTrig > 0.35f : freeTrig > 0.6f;
        bool freePressed = freeNow && !freeTriggerHeld;
        freeTriggerHeld = freeNow;

        // A or X = STOP: brake on the ground, cancel the slingshot, stop and drop in the air.
        bool stopHeld = OVRInput.Get(OVRInput.Button.One) || OVRInput.Get(OVRInput.Button.Three);
        bool stopPressed = OVRInput.GetDown(OVRInput.Button.One) || OVRInput.GetDown(OVRInput.Button.Three);

        bool started = parkourCounter.parkourStart, menuOpen = menu.Open != WorkoutMenu.Page.None;
        UpdateStoneInHand(started);

        // How hard each pull pushes (curl power, slope) and how strongly it buzzes (the stone's weight, slope).
        float pushDivisor = heaviness > 1f ? 1f + (heaviness - 1f) * uphillPushPenalty : Mathf.Max(0.3f, heaviness);
        float push = (1f + powerBoost * stone.Power) / pushDivisor;
        float buzz = Mathf.Clamp01(pullBuzz * heaviness * (0.6f + 0.08f * stone.mass));

        bool moving = false;
        row.brakeHeld = false;
        if (flying)
        {
            rowVelocity = Vector3.zero;
            row.Tick(dt, push, buzz, false, true);
            if (stopPressed) { velocity.x = velocity.z = 0f; stone.Buzz(0.4f, 0.08f); }
            UpdateFlight(dt);
            mode = "flying";
            moving = true;
        }
        else if (atStation)
        {
            if (aiming) CancelAim();
            rowVelocity = Vector3.zero;
            row.Tick(dt, push, buzz, false, true);
            mode = "station";
        }
        else
        {
            if (aiming && stopPressed)
            {
                CancelAim();
                stone.Buzz(0.3f, 0.06f);
                hud.Flash("slingshot cancelled: power kept", 1.8f);
                hud.Log("aim_cancel", stone.Charge);
            }
            else if (stopPressed) hud.Log("brake_button", rowVelocity.magnitude);
            if ((pressed || freePressed) && !row.IsPulling) hud.Log("brake_trigger", rowVelocity.magnitude);

            if (pressed && picked && !row.IsPulling && !stopHeld && !menuOpen)
            {
                if (stone.Charge >= minLaunchCharge) StartAim();
                // Without power the trigger just brakes; explain only on a jump pad, where you'd want to launch.
                else if (pads.TryGet(BodyFeet(), 2.5f, out _, out _)) hud.Flash("sling needs power: curl first");
            }

            // Braking blocks pulls, so while you aim you come to a stop. A trigger squeezed during a pull doesn't brake (a hard
            // grip can pull the index finger along).
            bool braking = stopHeld || ((freeTriggerHeld || triggerHeld) && !row.IsPulling);
            row.brakeHeld = braking;
            float slopeAccel = !grounded ? 0f : -grade * 9.81f * (grade > 0f ? slopeGravityUphill : slopeGravity);
            rowVelocity = row.Tick(dt, push, buzz, picked && !aiming && !braking && section < 4 && !menuOpen, false, slopeAccel);
            // The high ice walls are solid: slow down and stop in front of them.
            Vector3 held = obstacles.Hold(BodyFeet(), rowVelocity);
            if ((held - rowVelocity).sqrMagnitude > 1e-6f) { rowVelocity = held; row.SetVelocity(held); }

            if (aiming) UpdateAim(dt, released);
            if (!flying) MoveOnGround(rowVelocity, dt);
            moving = flying || rowVelocity.sqrMagnitude > 0.25f; // faster than 0.5 m/s
            mode = flying ? "flying" : aiming ? "aiming" : !picked ? "picking" : row.IsBraking ? "braking"
                 : row.IsPulling ? "rowing" : moving ? "gliding" : "standing";
        }

        // Curls count only on the ground, holding a stone, with no button held on that hand and no obstacle close by.
        stone.chargingEnabled = picked && !flying && !atStation && !aiming && !triggerHeld && !row.GripHeld(stoneCtrl) && !obstacles.HandsBusy;
        row.externalBrake = stone.IsLifting;               // starting a curl stops you, so you can curl standing still
        stone.draining = started && !atStation && moving;  // power holds while you stand and curl a set
        UpdateHeaviness(dt);

        if (!aiming) SnapTurn();
        UpdateRiver();
        float speed = flying ? velocity.magnitude : rowVelocity.magnitude;
        vignette.Tick(dt, speed);
        ghost.Tick();
        HideControllerOfStoneHand();
        monitor.Tick(dt, flying ? 0f : speed, atStation, picked && !menuOpen, started);
        thaw.Motion(flying ? new Vector2(velocity.x, velocity.z).magnitude : speed, flying, inRiver);
        Vector3 shiftBack = obstacles.PushOut(BodyFeet()); // walking or leaning into a solid wall (in the air it only keeps track)
        if (!flying) transform.position += shiftBack;
        obstacles.Tick(dt, BodyFeet(), stoneHand.position, flying ? velocity : rowVelocity, flying, atStation || aiming, section, picked);
        hud.ObstacleText = obstacles.Status;
        UpdateSquatJump(atStation);
        KeepBodyUnderHead();
        UpdateWind(dt, speed);
        hud.Tick(dt, mode, moving, stoneHand, heaviness, picked);

        if ((OVRInput.GetDown(OVRInput.Button.Two) || OVRInput.GetDown(OVRInput.Button.Four)) && started)
            Respawn(parkourCounter.currentRespawnPos);
    }

    // ------------------------------------------------------------------ the stone

    // Before picking: keep the rack in front of you (move it if you walk or turn away) and watch for a pick.
    // After picking: the stone follows the sagging, lagging weight point of your hand.
    void UpdateStoneInHand(bool started)
    {
        if (menu.Open == WorkoutMenu.Page.Pick) return; // the stones come after the menu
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

    void OnPicked()
    {
        picked = true;
        WorkoutPlan.Stone = stand.HeldIndex;
        hideStandAt = Time.time + 0.6f;
        hud.OnPick(stone.mass);
        hud.Flash($"{stone.mass:0} kg stone   |   hold a TRIGGER = brake", 4f);
    }

    // A drawn fist holds the stone (it sags and lags with the weight), so that hand's controller model is hidden meanwhile.
    void HideControllerOfStoneHand()
    {
        Transform want = picked && !station.Active ? stoneHand : null;
        if (want == hiddenModelHand) return;
        foreach (Renderer r in hiddenModel) if (r != null) r.enabled = true;
        hiddenModel.Clear();
        hiddenModelHand = want;
        if (want == null) return;
        foreach (Renderer r in want.GetComponentsInChildren<Renderer>(true))
            if (r.enabled) { r.enabled = false; hiddenModel.Add(r); }
    }

    // ------------------------------------------------------------------ stations, parts, coins

    void FinishStation()
    {
        stationDone = section;
        stand.SetHeldVisible(true);
        if (selectionTaskMeasure != null && station.Taken > 0)
        {
            // The course's record prints the part's sums divided by 5 as averages.
            selectionTaskMeasure.partSumTime = station.SumTime / station.Taken * 5f;
            selectionTaskMeasure.partSumErr = station.SumError / station.Taken * 5f;
        }
        hud.Log("station_done", station.Locked, station.Taken);
    }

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
        if (s <= 3) return;
        finishedAt = Time.time; // the rest or result screen follows (UpdateMenu)
        thaw.OnFinish();        // the finish tree blooms with the run's effort
    }

    void Respawn(Vector3 position)
    {
        if (station.Active) { station.End(); FinishStation(); }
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

    void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("banner"))
        {
            stage = other.gameObject.name;
            parkourCounter.isStageChange = true;
            hud.OnBanner(stage);
            OnSectionChange(SectionAfterBanner(stage));
        }
        else if (other.CompareTag("objectInteractionTask"))
        {
            if (station.Active || stationDone == section || flying) return; // once per part
            row.Stop();
            Vector3 face = hmd.transform.forward;
            face.y = 0f;
            if (face.sqrMagnitude < 1e-4f) face = other.transform.position - BodyFeet();
            station.trials = WorkoutPlan.StationTries(section);
            station.Begin(BodyFeet(), face);
            stand.SetHeldVisible(false); // that hand holds the T now
            hud.Log("station_start", section);
        }
        else if (other.CompareTag("coin") && other.gameObject.activeInHierarchy)
        {
            parkourCounter.coinCount += 1;
            GetComponent<AudioSource>().Play();
            other.gameObject.SetActive(false);
            hud.OnCoin();
        }
    }
}
