using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.XR;

// The contact sim in the headset. The prosthetic hand is placed by the controller strapped to that arm and its
// fingers follow the control layer from the laptop. The free hand is the real hand, hand tracked (Multimodal.cs),
// fingers and all; a controller held in it works too (grip, trigger, thumb). The menu is touched with the fingertip
// or pointed at with a controller, and opens from the button by the desk or B/Y. Recording sessions run from the
// menu, with each cue on a card over the desk and its target pose on a ghost hand.
public class App : MonoBehaviour
{
    public Material material, uiMaterial;
    public Transform head;
    public Camera eyes;
    // ARFoundation's camera manager on the head camera: enabled, the headset shows passthrough
    public Behaviour passthroughCamera;
    public Font interFont, interBoldFont, monoFont;

    const float GrabOn = 0.6f, GrabOff = 0.35f;
    const float DeskAhead = 0.4f;
    // The ray picks up the prosthetic hand within this of the line from its wrist to its fingertips (m)
    const float AdjustReach = 0.06f, HandLength = 0.18f;
    // The thumbstick pushes the carried hand away or pulls it in this fast (m/s)
    const float AdjustPushSpeed = 0.4f;
    // The ghost hand comes in from rest to the cue's pose over this long, as the page's target hand does
    const float FollowInS = 1.0f;
    // The prosthetic palm this far from the controller's hand pose (m, readout 17) shows a ghost hand there, so it is
    // clear the desk or an object holds the hand back; hidden again under ReachHideM. Moving fast, the palm trails by
    // about 0.04 s times the speed, so under ReachShowM for normal moves
    const float ReachShowM = 0.05f, ReachHideM = 0.03f;
    // Quit takes a second press within this long, so a stray touch doesn't close the app
    const float QuitConfirmS = 3;
    // Off the head this long, the app closes itself
    const int QuitAfterOffMs = 10 * 60 * 1000;
    System.Threading.Timer quitTimer;
    bool linkStopped;
    // The Help page opens this long after the intro on the first start
    const float HelpAfterS = 0.5f;

    [Serializable]
    class Meta
    {
        public string @object;
        public float mass_scale, max_force;
        public bool assist;
        public string[] objects, pool, joints;
        public float[] half, rest, fist, point, desk_half, park, surface_friction;
        public string rail;
        public float desk_centre_y, desk_height;
    }

    [Serializable] class ParamsMessage { public Link.Params @params; }

    [Serializable]
    class Readout
    {
        public float grip_force, palm_force, free_grip_force, speed, touch_force, touch_friction;
        public float[] finger_force;
        public int blowups, touch_surface;
        public double echo;
    }

    [Serializable] class ReadoutMessage { public Readout readout; }

    [Serializable]
    class SceneGeom
    {
        public string type, role, surface;
        public float friction;
        public int hand, finger, obj;
        public float[] size, vertices;
        public int[] faces;
    }

    [Serializable] class SceneMessage { public SceneBody scene; }

    [Serializable]
    class SceneBody
    {
        public int version;
        public bool prosthetic_left;
        public SceneGeom[] geoms;
    }

    [Serializable]
    class View
    {
        public float[] pos, mat, head;
        public bool[] parked;
        public int[] held;
        public bool menu;
        // The panels in view and the pointing ray (start and end), for the laptop's VR tab, in sim coordinates
        public Ui.PanelOut[] panels;
        public float[] ray;
        public string[] menu_pages;
        // Both real hands' joint angles while the headset tracks them (HandAngles, the camera's definitions), for
        // the laptop to keep beside a session: the free hand and the one on the prosthetic side
        public bool free_tracked, other_tracked;
        public float[] free_angles, other_angles;
        public Tracking.Out tracking;
        // The tour's progress and each check's result (Tour.State, Tour.Results), "" and empty when it isn't running
        public string tour;
        public string[] tour_checks;
    }

    [Serializable] class ViewMessage { public View view; }

    [Serializable]
    class RecordAction
    {
        public string action;
        public bool quick;
    }

    [Serializable] class RecordMessage { public RecordAction record; }

    [Serializable] class TrainAction { public string action, name; }

    [Serializable] class TrainMessage { public TrainAction train; }

    static readonly string[] GeomTypes = { "plane", "hfield", "sphere", "capsule", "ellipsoid", "cylinder", "box", "mesh" };
    // sim.SURFACES
    static readonly string[] SurfaceNames = { "slippery", "smooth", "normal", "rough" };

    Meta meta;
    Settings settings;
    string ghostLeft, ghostRight;
    Transform deskRoot, ray, grabber;
    readonly Transform[] controllerModels = new Transform[2];
    Room room;
    Sim sim;
    SimView view;
    Link link;
    Ui menu, card, dock, controls, board;
    // The board behind the desk while control runs, the Control tab's model output and readout (Noah, 2026-11-24):
    // a bar per class on the left, the grip line and the numbers on the right. Rebuilt when the classes change
    TextMeshPro boardTitle, boardSub;
    TextMeshPro[] boardRows, boardNumbers;
    Action<float>[] boardBars;
    string boardClasses;
    Link.Frame controlFrame;
    readonly Sounds sounds = new Sounds();
    Intro intro;
    float introDoneAt = float.PositiveInfinity;
    // The bare hand's ray, smoothed: hand tracking shakes a few mm, which a 1 m ray turns into cm
    Vector3 rayOrigin, rayDir;
    bool rayWarm;
    float rayShownUntil;
    bool triggerDown;
    // ghost: the cue's sign in front. The prosthetic hand itself shows the fingers. Nothing sits on either hand, an
    // overlay there confused (Noah, 2026-11-24)
    Ghost ghost, reach;
    // The ghost's forearm grows in and out for the wrist cues instead of popping (Noah, 2026-11-24)
    float armShown;
    const float ArmFadeS = 0.3f;
    Ui.Page help, advanced;
    // The Advanced tab only shows while this is on; off at every start, since patients wear the headset
    bool advancedOn;
    TrackedHand tracked;
    bool prevMenuGesture;
    Link.Params current;
    Link.Record record;
    int seq = -1, blowups, sceneSent = -1, lastCommand = -1, heldBefore = -1, cueIndex = -1;
    float cueStartedAt;
    string laptopObject;
    bool[] parked;
    int[] fingerOf;
    readonly double[] readout = new double[Native.ReadoutSize];
    readonly double[] simPos = new double[3], simQuat = new double[4], headSim = new double[3];
    readonly float[] freeAngles = new float[Sim.Joints], ghostAngles = new float[Sim.Joints];
    readonly View viewOut = new View { head = new float[9], held = new int[2] };
    readonly Ui.PanelOut[] panelsOut =
    {
        new Ui.PanelOut(), new Ui.PanelOut(), new Ui.PanelOut(), new Ui.PanelOut(), new Ui.PanelOut(), new Ui.PanelOut(),
        new Ui.PanelOut()
    };
    Tour tour;
    // The card at the end of a recording (Finish.cs): shown when a recording this headset saw running ends, once per
    // session (the laptop's last session's end time)
    Finish finish;
    bool sawRecording, finishWaitLogged;
    double lastEnded = -1;
    // What the tour's steps wait for
    bool cubeSpawned, menuMoved, menuWasGrabbed, handMoved, handWasCarried, tourHelpSeen;
    TrackedHand otherHand;
    readonly float[] rayOut = new float[6];
    bool rayOn;
    bool grabbing, prevMenuButton, movingDesk, deskDragging, adjusting, adjustDragging, showControllers, wasConnected;
    Vector3 dragStart, deskStart, adjustOffsetPos;
    Quaternion adjustOffsetRot;
    float adjustDistance;
    bool adjustHover, adjustArmed, freeBare;
    string adjustText = "";
    readonly Tracking tracking = new Tracking();
    TextMeshPro trackingText;
    float dragYaw, deskYawStart;
    readonly List<XRInputSubsystem> inputs = new List<XRInputSubsystem>();
    bool floorSet, recentered;

    TextMeshPro linkText, simText, hapticsText, trainText, trainError, calText, massText, forceText, heightText, sideText, freeText, recordText, recordError;
    TextMeshPro[] readouts, sessionButtons, quitButton;
    float quitArmedAt = -QuitConfirmS;
    TextMeshPro cueMeta, cueTitle, cueBody, cueNext, cueState;
    Action<float> cueProgress;

    XRNode ProstheticNode => settings.prostheticLeft ? XRNode.LeftHand : XRNode.RightHand;
    XRNode FreeNode => settings.prostheticLeft ? XRNode.RightHand : XRNode.LeftHand;
    bool FreeIsRight => settings.prostheticLeft;

    void Awake()
    {
        Application.targetFrameRate = 90;
        Ui.InterFont = interFont;
        Ui.InterBoldFont = interBoldFont;
        Ui.MonoFont = monoFont;
        meta = JsonUtility.FromJson<Meta>(Resources.Load<TextAsset>("sim/scene").text);
        ghostLeft = Resources.Load<TextAsset>("sim/ghost_left").text;
        ghostRight = Resources.Load<TextAsset>("sim/ghost_right").text;
        SimView.SurfaceFriction = meta.surface_friction;
        settings = Settings.Load();
        Multimodal.Set(settings.handsWithControllers);
        current = new Link.Params
        {
            @object = meta.@object, mass_scale = meta.mass_scale, max_force = meta.max_force, assist = meta.assist,
            rail = meta.rail
        };
        fingerOf = new int[Sim.Joints];
        string[] fingers = { "thumb", "index", "middle", "ring", "pinky" };
        for (int j = 0; j < Sim.Joints; j++) fingerOf[j] = Array.IndexOf(fingers, meta.joints[j].Split('_')[0]);
        tracked = new TrackedHand(ghostLeft, ghostRight);
        otherHand = new TrackedHand(ghostLeft, ghostRight);
        grabber = new GameObject("grabber").transform;

        deskRoot = new GameObject("desk root").transform;
        room = new Room(deskRoot, material, uiMaterial, new Vector2(meta.desk_half[0], meta.desk_half[1]),
            meta.desk_centre_y, 2 * meta.desk_half[2]);
        room.SetHeight(settings.deskHeight);
        PlaceDeskFromSettings();
        view = new SimView(deskRoot, material);
        for (int i = 0; i < 2; i++)
        {
            controllerModels[i] = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
            Destroy(controllerModels[i].GetComponent<Collider>());
            controllerModels[i].localScale = new Vector3(0.04f, 0.04f, 0.1f);
            controllerModels[i].GetComponent<Renderer>().sharedMaterial = SimView.Paint(material, Ui.LineStrong);
        }
        ray = new GameObject("ray", typeof(MeshFilter), typeof(MeshRenderer)).transform;
        ray.GetComponent<MeshFilter>().sharedMesh = Ui.RoundedRect(new Vector2(1, 1), 0, Ui.Accent);
        ray.GetComponent<MeshRenderer>().sharedMaterial = uiMaterial;
        ray.gameObject.SetActive(false);
        BuildMenu();
        BuildCard();
        BuildDock();
        BuildControls();
        BuildTour();
        BuildGhost();
        SetPassthrough(settings.passthrough);
        // The room, desk and hands appear once the intro is done
        intro = new Intro(uiMaterial);
        deskRoot.gameObject.SetActive(false);
        room.SetVisible(false);

        sim = new Sim();
        LoadScene();
        sim.Start();
        link = new Link();
        link.Start();
    }

    void LoadScene()
    {
        parked = new bool[meta.pool.Length];
        for (int i = 0; i < parked.Length; i++) parked[i] = true;
        float height = settings.deskHeight;
        var p = current;
        // Set up inside the build, so nothing queued for the old scene lands on the new one
        var first = SpawnSpot(current.@object);
        // One scene per prosthetic side and rail (export_model.py)
        var xml = Resources.Load<TextAsset>($"sim/scene_{(settings.prostheticLeft ? "left" : "right")}" +
            (current.rail == "gradient" ? "_gradient" : "")).text;
        sim.Load(xml, w =>
        {
            Native.bb_set_floor(w, height);
            Native.bb_set_params(w, p.mass_scale, p.max_force, p.assist ? 1 : 0);
            if (first.i >= 0) Native.bb_place_object(w, first.i, first.pos, new double[] { 1, 0, 0, 0 }, 0);
        });
        if (first.i >= 0) parked[first.i] = false;
    }

    // Menu, card, dock and ghost

    void BuildMenu()
    {
        menu = new Ui(uiMaterial, true, 0.28f) { Scale = 0.8f };
        var play = menu.AddPage("Play");
        menu.Section(play, "Status");
        linkText = menu.Paragraph(play, "", 0.014f, false);
        simText = menu.Paragraph(play, "");
        readouts = menu.Readouts(play, "prosthetic grip", "free hand grip");
        menu.Section(play, "Haptics");
        hapticsText = menu.Paragraph(play, "", 0.014f, false);

        var objects = menu.AddPage("Objects");
        menu.Section(objects, "Spawn on the desk");
        menu.Buttons(objects, ("Can", () => Spawn("can")), ("Ball", () => Spawn("ball")), ("Block", () => Spawn("block")));
        menu.Buttons(objects, ("Cube", () => Spawn("small cube")), ("Pen", () => Spawn("pen")), ("Clear", ClearDesk));
        menu.Section(objects, "Desk");
        menu.Toggle(objects, "Move it with your hand", () => movingDesk, () => movingDesk = !movingDesk);
        heightText = menu.Slider(objects, "Height", 40, 130, 1, () => Mathf.Round(settings.deskHeight * 100),
            v => SetDeskHeight(v / 100));
        menu.Buttons(objects, ("Put it in front of me", DeskToMe), ("Set height by hand", StartHandHeight));

        var rec = menu.AddPage("Record");
        menu.Section(rec, "Protocol F");
        menu.Primary(rec, "Quick calibration", () => SendRecord("start", true));
        menu.Buttons(rec, ("Full session", () => SendRecord("start", false)));
        menu.Section(rec, "Session");
        menu.Toggle(rec, "Cue sounds", () => settings.cueSounds, () =>
        {
            settings.cueSounds = !settings.cueSounds;
            settings.Save();
        });
        recordText = menu.Paragraph(rec, "", 0.014f, false);
        recordError = menu.Paragraph(rec, "", 0.013f, false, 2);
        sessionButtons = menu.ButtonsWithLabels(rec, ("Pause", PauseOrContinue), ("Mark bad", () => SendRecord("bad")),
            ("Stop", () => SendRecord("stop")));

        var setup = menu.AddPage("Setup");
        menu.Section(setup, "Prosthetic arm");
        sideText = menu.Paragraph(setup, "", 0.014f, false);
        menu.Buttons(setup, ("Left arm", () => SetSide(true)), ("Right arm", () => SetSide(false)));
        menu.Section(setup, "Placing its hand");
        menu.Paragraph(setup, "Point at the hand and hold the trigger to move it. Thumbstick: nearer or further.",
            0.013f, true, 2);
        menu.Toggle(setup, "Adjust with the controller", () => adjusting, () => adjusting = !adjusting);
        menu.Toggle(setup, "Passthrough", () => settings.passthrough, () => SetPassthrough(!settings.passthrough));
        menu.Toggle(setup, "Show controllers", () => showControllers, () => showControllers = !showControllers);
        menu.Buttons(setup, ("Reset the hand", ResetOffset));
        menu.Section(setup, "Free hand");
        freeText = menu.Paragraph(setup, "", 0.013f, true);
        menu.Section(setup, "Clinician");
        menu.Toggle(setup, "Advanced settings", () => advancedOn, () => SetAdvanced(!advancedOn));

        help = menu.AddPage("Help");
        menu.Primary(help, "Start the tour", () =>
        {
            menu.Close();
            StartTour();
        });
        menu.Section(help, "This menu");
        menu.Paragraph(help, "B or Y, or palm to your face with the thumb on the middle fingertip.", 0.013f, true, 2);
        menu.Paragraph(help, "Touch it, or point and pull the trigger. Move it by the bar under it.", 0.013f, true, 2);
        menu.Section(help, "Hands");
        menu.Paragraph(help, "The prosthetic hand follows the laptop's EMG control. Grey hand: where your arm is.",
            0.013f, true, 2);
        menu.Paragraph(help, "Free hand: grip and trigger close it.", 0.013f, true);
        menu.Toggle(help, "Controls card at the desk", () => settings.controlsCard, () => ShowControls(!settings.controlsCard));
        menu.Section(help, "Leaving");
        menu.Paragraph(help, "Headset off pauses, 10 minutes off closes.", 0.013f, true);
        quitButton = menu.ButtonsWithLabels(help, ("Quit", Quit));

        advanced = menu.AddPage("Advanced");
        menu.Section(advanced, "Physics");
        massText = menu.Slider(advanced, "Object mass", 0.25f, 3, 0.25f, () => current.mass_scale,
            v => Change(p => p.mass_scale = v));
        forceText = menu.Slider(advanced, "Hand strength", 2, 40, 1, () => current.max_force, v => Change(p => p.max_force = v));
        menu.Toggle(advanced, "Grasp assist", () => current.assist, () => Change(p => p.assist = !p.assist));
        menu.Toggle(advanced, "Gradient rail", () => current.rail == "gradient",
            () => SetRail(current.rail == "gradient" ? "steps" : "gradient"));
        menu.Section(advanced, "Calibration and control");
        trainText = menu.Paragraph(advanced, "", 0.013f, true, 2);
        trainError = menu.Paragraph(advanced, "", 0.013f, false, 2);
        menu.Buttons(advanced, ("Calibrate on it", () => SendTrain("calibrate")));
        calText = menu.Paragraph(advanced, "", 0.013f, true, 2);
        menu.Buttons(advanced, ("Older", () => PickCalibration(1)), ("Newer", () => PickCalibration(-1)),
            ("Control with it", () => SendTrain("control", calPicked)));
        menu.Section(advanced, "Tracking");
        menu.Toggle(advanced, "Hands with controllers", () => settings.handsWithControllers, () =>
        {
            settings.handsWithControllers = !settings.handsWithControllers;
            settings.Save();
            Multimodal.Set(settings.handsWithControllers);
        });
        trackingText = menu.Paragraph(advanced, "", 0.012f, true, 4);
        menu.SetTabShown(advanced, false);
        menu.Show(play);
        menu.Close();
    }

    void BuildCard()
    {
        card = new Ui(uiMaterial, false);
        var page = card.AddPage("");
        cueMeta = card.Paragraph(page, "", 0.011f, true);
        cueTitle = card.Paragraph(page, "", 0.028f, false);
        cueBody = card.Paragraph(page, "", 0.014f, true, 3);
        cueProgress = card.Progress(page);
        cueNext = card.Paragraph(page, "", 0.012f, true);
        cueState = card.Paragraph(page, "", 0.014f, false, 2);
        card.Primary(page, "Continue", () => SendRecord("continue"));
        card.Buttons(page, ("Pause", () => SendRecord("pause")), ("Mark bad", () => SendRecord("bad")),
            ("Stop", () => SendRecord("stop")));
        card.Show(page);
        card.root.SetParent(deskRoot, false);
        card.Close();
        finish = new Finish(uiMaterial, () => SendTrain("calibrate"), () =>
        {
            SendTrain("control", controlFrame?.train?.saved ?? "");
            finish.Close();
        });
        BuildBoard(new string[0]);
    }

    void BuildBoard(string[] classes)
    {
        bool placed = board != null;
        if (placed) Destroy(board.root.gameObject);
        boardClasses = string.Join(",", classes);
        // Two columns: the second section always starts the right one
        board = new Ui(uiMaterial, false, 0.001f);
        var page = board.AddPage("");
        board.Section(page, "Model output");
        boardRows = new TextMeshPro[classes.Length];
        boardBars = new Action<float>[classes.Length];
        for (int i = 0; i < classes.Length; i++)
        {
            boardRows[i] = board.Paragraph(page, "", 0.014f, true);
            boardBars[i] = board.Progress(page);
        }
        board.Section(page, "Control");
        boardTitle = board.Paragraph(page, "", 0.03f, false);
        boardSub = board.Paragraph(page, "", 0.012f, true);
        var top = board.Readouts(page, "effort", "closure", "starts");
        var bottom = board.Readouts(page, "releases", "open hand picked", "distance");
        boardNumbers = new[] { top[0], top[1], top[2], bottom[0], bottom[1], bottom[2] };
        board.Show(page);
        board.root.SetParent(deskRoot, false);
        if (placed) PlaceBoard();
        board.Close();
    }

    void PlaceBoard()
    {
        board.root.SetLocalPositionAndRotation(card.root.localPosition, card.root.localRotation);
        board.root.localScale = card.root.localScale;
    }

    void BuildDock()
    {
        dock = new Ui(uiMaterial, false);
        var page = dock.AddPage("");
        dock.Buttons(page, ("Menu", ToggleMenu));
        dock.Paragraph(page, "or B / Y", 0.012f);
        dock.Show(page);
        dock.root.SetParent(deskRoot, false);
        dock.root.localScale = Vector3.one * 0.45f;
        PlaceDock();
        dock.root.gameObject.SetActive(true);
    }

    // The controls at a glance, on a card by the Menu button
    void BuildControls()
    {
        controls = new Ui(uiMaterial, false);
        var page = controls.AddPage("");
        controls.Section(page, "Controls");
        controls.Paragraph(page, "<b>Menu</b>  B or Y. Bare hand: palm to your face, thumb on the middle fingertip.",
            0.014f, true, 2);
        controls.Paragraph(page, "<b>Select</b>  touch with a fingertip, or point and pull the trigger or pinch.",
            0.014f, true, 2);
        controls.Paragraph(page, "<b>Grab</b>  grip, or close your hand. Move a panel by the bar under it.", 0.014f, true, 2);
        controls.Show(page);
        controls.root.SetParent(deskRoot, false);
        controls.root.localScale = Vector3.one * 0.5f;
        PlaceControls();
        controls.root.gameObject.SetActive(settings.controlsCard);
    }

    void PlaceControls()
    {
        // Beside the Menu button on the free hand's side, just past the desk's near edge towards the user and tilted
        // up to the face (Noah: closer)
        float x = (FreeIsRight ? 1 : -1) * (meta.desk_half[0] - 0.12f - 0.09f - Ui.Width * 0.5f / 2);
        controls.root.localPosition = new Vector3(x, 0.1f, -meta.desk_centre_y - meta.desk_half[1] - 0.1f);
        controls.root.localRotation = Quaternion.Euler(35, 0, 0);
    }

    void ShowControls(bool on)
    {
        settings.controlsCard = on;
        settings.Save();
        controls.root.gameObject.SetActive(on);
    }

    // At the desk's near corner on the free hand's side, tilted up to be read and touched
    void PlaceDock()
    {
        // The cue card as a big board behind the desk's far edge, clear of the hands (Noah, 2026-11-24: over the desk
        // it covered the hand), with the ghost beside it
        card.root.localPosition = new Vector3(0, 0.5f, -meta.desk_centre_y + meta.desk_half[1] + 0.12f);
        card.root.localRotation = Quaternion.Euler(-5, 0, 0);
        card.root.localScale = Vector3.one * 1.5f;
        PlaceBoard();
        float x = (FreeIsRight ? 1 : -1) * (meta.desk_half[0] - 0.12f);
        dock.root.localPosition = new Vector3(x, 0.05f, -meta.desk_centre_y - meta.desk_half[1] + 0.05f);
        dock.root.localRotation = Quaternion.Euler(50, 0, 0);
    }

    void BuildGhost()
    {
        ghost?.Destroy();
        ghost = new Ghost(settings.prostheticLeft ? ghostLeft : ghostRight, material, SimView.Hex(0x6b6b75));
        ghost.Root.SetParent(deskRoot, false);
        // Upright beside the card on the prosthetic side, the back of the hand towards the user, like looking at
        // your own raised hand
        ghost.Root.localPosition = new Vector3((settings.prostheticLeft ? -1 : 1) * 0.45f, 0.3f, 0.5f);
        ghost.Root.localRotation = Quaternion.Euler(90, 0, 0);
        ghost.Root.localScale = Vector3.one * 1.2f;
        ghost.Root.gameObject.SetActive(false);
        reach?.Destroy();
        reach = new Ghost(settings.prostheticLeft ? ghostLeft : ghostRight, material, SimView.Hex(0x6b6b75));
        reach.Root.gameObject.SetActive(false);
    }

    void ToggleMenu()
    {
        if (menu.Visible) menu.Close();
        else menu.Open(head, MenuAbove());
    }

    // The menu's lower edge stays this far over the desk top, so it doesn't sink into the desk and what's on it
    float MenuAbove() => deskRoot.position.y + 0.12f;

    void SendRecord(string action, bool quick = false) =>
        link.Send(JsonUtility.ToJson(new RecordMessage { record = new RecordAction { action = action, quick = quick } }));

    // Closed fully, as the Quest's own Quit does: paused, the sim and link threads keep running and drain the battery
    void Quit()
    {
        if (Time.time - quitArmedAt > QuitConfirmS)
        {
            quitArmedAt = Time.time;
            return;
        }
        settings.Save();
        Application.Quit();
    }

    void SendTrain(string action, string name = "") =>
        link.Send(JsonUtility.ToJson(new TrainMessage { train = new TrainAction { action = action, name = name ?? "" } }));

    // One of the laptop's newest calibrations (app.headset_calibrations, newest first) for Control with it, so an
    // older one can be used too (Noah, 2026-11-24). Stays on the one picked while new ones come in
    string calPicked;
    string[] calibrations = new string[0];

    void PickCalibration(int step)
    {
        if (calibrations.Length == 0) return;
        int i = Mathf.Clamp(Array.IndexOf(calibrations, calPicked) + step, 0, calibrations.Length - 1);
        calPicked = calibrations[i];
    }

    static string CalibrationText(string name)
    {
        int at = name.LastIndexOf("_cal_", StringComparison.Ordinal);
        var when = at < 0 ? name : name.Substring(at + 5).Replace(".pt", "");
        // 2026-11-24_141429 -> 2026-11-24 14:14
        if (when.Length >= 15 && when[10] == '_') when = when.Substring(0, 10) + " " + when.Substring(11, 2) + ":" + when.Substring(13, 2);
        return "Calibrated " + when;
    }

    Ray SteadyRay(Vector3 origin, Vector3 dir)
    {
        if (!rayWarm) (rayOrigin, rayDir, rayWarm) = (origin, dir, true);
        // Steadier the slower it turns, quick when it swings, like a one euro filter
        float turn = Vector3.Angle(rayDir, dir) / Mathf.Max(Time.deltaTime, 1e-4f);
        float tau = Mathf.Lerp(0.15f, 0.03f, Mathf.InverseLerp(20, 200, turn));
        float k = 1 - Mathf.Exp(-Time.deltaTime / tau);
        rayOrigin = Vector3.Lerp(rayOrigin, origin, k);
        rayDir = Vector3.Slerp(rayDir, dir, k).normalized;
        return new Ray(rayOrigin, rayDir);
    }

    // Whether the touch that started the current hold paused the recording, so the Pause it confirms doesn't
    // continue it again
    bool pausedByTouch;

    // A press through a ray is held to confirm (Noah, 2026-11-24: pinches set things off by accident); during a
    // recording the start of the hold pauses it, so a stray one costs a pause, not a cue
    void HoldStarted()
    {
        sounds.Play(Sounds.Kind.Tick, head.position);
        if (record != null && record.running) PauseForTouch();
    }

    void PauseForTouch()
    {
        pausedByTouch = record != null && !record.paused;
        if (pausedByTouch) SendRecord("pause");
    }

    void PauseOrContinue()
    {
        if (pausedByTouch)
        {
            pausedByTouch = false;
            return;
        }
        SendRecord(record != null && record.paused ? "continue" : "pause");
    }

    void ResetOffset()
    {
        settings.prosthetic.pos = Settings.HeldPos;
        settings.prosthetic.rot = Vector3.zero;
        settings.Save();
    }

    void SetSide(bool left)
    {
        if (settings.prostheticLeft == left) return;
        settings.prostheticLeft = left;
        settings.Save();
        LoadScene();
        BuildGhost();
        PlaceDock();
        PlaceControls();
    }

    void SetPassthrough(bool on)
    {
        settings.passthrough = on;
        settings.Save();
        if (passthroughCamera != null) passthroughCamera.enabled = on;
        // Passthrough shows through where the app draws nothing: a clear background with no alpha
        eyes.backgroundColor = on ? new Color(0, 0, 0, 0) : new Color(Ui.Bg.r, Ui.Bg.g, Ui.Bg.b, 1);
        room.SetVisible(!on);
        RenderSettings.fog = !on;
    }

    // A change made here goes to the sim and to the laptop, which shares it with its own page
    void Change(Action<Link.Params> edit)
    {
        edit(current);
        ApplyParams();
        link.Send(JsonUtility.ToJson(new ParamsMessage { @params = current }));
    }

    // Another rail is another model, as on the laptop: the scene starts over
    void SetRail(string rail)
    {
        Change(p => p.rail = rail);
        LoadScene();
    }

    void ApplyParams()
    {
        var p = current;
        sim.Do(w => Native.bb_set_params(w, p.mass_scale, p.max_force, p.assist ? 1 : 0));
    }

    // Settings changed on the laptop (its params_seq went up) replace the ones here; another object there clears the
    // desk and puts that one on it
    void TakeLaptopParams(Link.Frame f)
    {
        var p = f.@params;
        if (p == null || p.@object == null || f.params_seq == seq) return;
        seq = f.params_seq;
        current.mass_scale = p.mass_scale;
        current.max_force = p.max_force;
        current.assist = p.assist;
        ApplyParams();
        if (!string.IsNullOrEmpty(p.rail) && p.rail != current.rail)
        {
            current.rail = p.rail;
            LoadScene();
        }
        if (laptopObject != null && p.@object != laptopObject && Array.IndexOf(meta.objects, p.@object) >= 0)
        {
            ClearDesk();
            Spawn(p.@object);
        }
        laptopObject = p.@object;
        current.@object = p.@object;
    }

    // Spawn and clear from the laptop's VR tab. Commands already there when the link comes up are old, skipped
    void RunCommands(Link.Frame f)
    {
        if (f.commands == null) return;
        int newest = lastCommand;
        foreach (var c in f.commands)
        {
            if (lastCommand >= 0 && c.id > lastCommand)
            {
                if (c.kind == "spawn") Spawn(c.arg);
                else if (c.kind == "clear") ClearDesk();
                else if (c.kind == "point") PointAt(c.arg);
                else if (c.kind == "menu") OpenMenuAt(c.arg);
                else if (c.kind == "tour") StartTour();
                else if (c.kind == "grid") ShowGrid(c.arg == "1");
            }
            newest = Math.Max(newest, c.id);
        }
        lastCommand = Math.Max(newest, 0);
    }

    // The laptop's lens measurement (vr.js measureLens): white dots on black on a flat square fixed in front of the
    // eyes. Any straight row of them is straight in the picture each eye gets, so the curve they show in the recording
    // is the warp the headset adds for its lenses. Big enough to fill the view (65 degrees each way from 0.35 m)
    const float GridM = 0.35f, GridHalf = 0.75f, GridDot = 0.012f;
    const int GridDots = 25;
    Transform grid;

    void ShowGrid(bool on)
    {
        if (grid == null)
        {
            grid = new GameObject("lens grid", typeof(MeshFilter), typeof(MeshRenderer)).transform;
            grid.SetParent(head, false);
            grid.localPosition = new Vector3(0, 0, GridM);
            var v = new List<Vector3>();
            var colors = new List<Color>();
            var tris = new List<int>();
            void Quad(Vector2 c, float half, float z, Color color)
            {
                int i = v.Count;
                v.Add(new Vector3(c.x - half, c.y - half, z));
                v.Add(new Vector3(c.x + half, c.y - half, z));
                v.Add(new Vector3(c.x - half, c.y + half, z));
                v.Add(new Vector3(c.x + half, c.y + half, z));
                for (int k = 0; k < 4; k++) colors.Add(color);
                // Both faces
                tris.AddRange(new[] { i, i + 2, i + 1, i + 1, i + 2, i + 3, i, i + 1, i + 2, i + 1, i + 3, i + 2 });
            }
            Quad(Vector2.zero, GridHalf, 0.002f, Color.black);
            float step = 2 * GridHalf / (GridDots - 1);
            for (int y = 0; y < GridDots; y++)
                for (int x = 0; x < GridDots; x++)
                    Quad(new Vector2(-GridHalf + x * step, -GridHalf + y * step), GridDot, 0, Color.white);
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(v);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0);
            grid.GetComponent<MeshFilter>().sharedMesh = mesh;
            var r = grid.GetComponent<MeshRenderer>();
            r.sharedMaterial = uiMaterial;
            r.sortingOrder = 50;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        grid.gameObject.SetActive(on);
    }

    // The laptop points at a control to show the user where to press: "panel	page	name"
    void PointAt(string arg)
    {
        var parts = (arg ?? "").Split('	');
        if (parts.Length != 3) return;
        var panel = parts[0] == "menu" ? menu : parts[0] == "card" ? card : parts[0] == "dock" ? dock
            : parts[0] == "tour" ? tour.card : null;
        if (panel != null && panel.Pulse(parts[1], parts[2])) sounds.Play(Sounds.Kind.Tick, panel.root.position);
    }

    // The laptop opens the menu on a page, or closes it with an empty one
    void OpenMenuAt(string page)
    {
        if (string.IsNullOrEmpty(page))
        {
            menu.Close();
            return;
        }
        if (page == "Advanced") SetAdvanced(true);
        if (!menu.ShowPage(page)) return;
        if (!menu.Visible) menu.Open(head, MenuAbove());
        sounds.Play(Sounds.Kind.Tick, menu.root.position);
    }

    void SetAdvanced(bool on)
    {
        advancedOn = on;
        menu.SetTabShown(advanced, on);
    }

    void StartTour()
    {
        cubeSpawned = menuMoved = handMoved = tourHelpSeen = false;
        tour.Start();
    }

    // Points the user to a control: the Menu button while the menu is closed, the page's tab while it shows another
    void PointMenu(string page, string name)
    {
        if (!menu.Visible) dock.Pulse("", "Menu");
        else if (menu.PageName != page) menu.Pulse(menu.PageName, page);
        else menu.Pulse(page, name);
    }

    void BuildTour()
    {
        var steps = new[]
        {
            new Tour.Step
            {
                text = "Open the menu: press B or Y on the controller in your free hand, or turn your palm to your " +
                       "face and touch your thumb to your middle fingertip.",
                done = () => menu.Visible, point = () => dock.Pulse("", "Menu")
            },
            new Tour.Step
            {
                text = "Pick the Objects tab at the top of the menu: touch it, or point at it and pull the trigger or " +
                       "pinch.",
                done = () => menu.Visible && menu.PageName == "Objects", point = () => PointMenu("Objects", "Objects")
            },
            new Tour.Step
            {
                text = "Put a cube on the desk: hold Cube until the bar under it fills.",
                done = () => cubeSpawned, point = () => PointMenu("Objects", "Cube"), start = () => cubeSpawned = false
            },
            new Tour.Step
            {
                text = "Pick the cube up with your free hand: grip the controller, or close your real hand round it.",
                done = () => readout[9] >= 0
            },
            new Tour.Step
            {
                text = "Now the prosthetic hand. Pick the Setup tab in the menu.",
                done = () => menu.Visible && menu.PageName == "Setup", point = () => PointMenu("Setup", "Setup")
            },
            new Tour.Step
            {
                text = "Turn on Adjust with the controller.",
                done = () => adjusting, point = () => PointMenu("Setup", "Adjust with the controller")
            },
            new Tour.Step
            {
                text = "Point at the prosthetic hand, hold the trigger or pinch, move it where it feels right and let " +
                       "go. The thumbstick brings it nearer or further.",
                done = () => handMoved, start = () => handMoved = false
            },
            new Tour.Step
            {
                text = "Turn Adjust with the controller off again, so the hand stays put.",
                done = () => !adjusting, point = () => PointMenu("Setup", "Adjust with the controller")
            },
            new Tour.Step
            {
                text = "Move the menu: grab the bar under it with a fist or a pinch, drag it and let go.",
                done = () => menuMoved, point = () => PointMenu(menu.PageName, "Move bar"), start = () => menuMoved = false
            },
            new Tour.Step
            {
                text = "Pick the Help tab: all of this is there again. Need a break or help? Just say so, the person " +
                       "at the laptop hears you. Taking the headset off pauses everything.",
                done = () => menu.Visible && menu.PageName == "Help", point = () => PointMenu("Help", "Help")
            },
            new Tour.Step
            {
                text = "Pick the Record tab. While you record, Pause there or on the card behind the desk stops the " +
                       "timer until you press Continue.",
                done = () => menu.Visible && menu.PageName == "Record", point = () => PointMenu("Record", "Record")
            },
            new Tour.Step
            {
                text = "Close the menu with the × in its corner.",
                done = () => !menu.Visible, point = () => menu.Pulse(menu.PageName, "Close")
            },
        };
        // Each check starts from a state where it isn't done yet, so it can only pass by the user doing it
        var checks = new[]
        {
            new Tour.Check
            {
                name = "menu and a cube", text = "Open the menu and put a cube on the desk.",
                start = () =>
                {
                    menu.Close();
                    ClearDesk();
                    cubeSpawned = false;
                },
                done = () => cubeSpawned, review = new[] { 0, 1, 2 }
            },
            new Tour.Check
            {
                name = "pick up", text = "Pick the cube up with your free hand.",
                done = () => readout[9] >= 0, review = new[] { 3 }
            },
            new Tour.Check
            {
                name = "place the prosthetic hand", text = "Move the prosthetic hand a little, then make it stay put again.",
                start = () => handMoved = false, done = () => handMoved && !adjusting, review = new[] { 4, 5, 6, 7 }
            },
            new Tour.Check
            {
                name = "move the menu", text = "Move the menu somewhere else.",
                start = () => menuMoved = false, done = () => menuMoved, review = new[] { 8 }
            },
            new Tour.Check
            {
                name = "help and close", text = "Find the Help tab, then close the menu.",
                start = () => tourHelpSeen = false, done = () => tourHelpSeen && !menu.Visible, review = new[] { 9, 11 }
            },
        };
        // Where the cue card goes, behind the desk; the card only shows while recording, which ends the tour
        tour = new Tour(uiMaterial, steps, checks, ui =>
        {
            ui.root.SetParent(deskRoot, false);
            ui.root.SetLocalPositionAndRotation(card.root.localPosition, card.root.localRotation);
            ui.root.localScale = card.root.localScale;
        }, () => settings.controlsCard);
    }

    void ToSimFloats(Vector3 world, float[] to, int at)
    {
        SimView.ToSim(deskRoot.InverseTransformPoint(world), headSim);
        for (int k = 0; k < 3; k++) to[at + k] = (float)headSim[k];
    }

    void ToSimVector(Vector3 world, float[] to)
    {
        SimView.ToSim(deskRoot.InverseTransformVector(world), headSim);
        for (int k = 0; k < 3; k++) to[k] = (float)headSim[k];
    }

    Ui.PanelOut[] PanelsInView()
    {
        var shown = new List<Ui.PanelOut>();
        // Every panel, the model's board and the finish card too (Noah: all the info panels on the laptop)
        var all = new[]
        {
            (menu, "menu"), (card, "card"), (dock, "dock"), (tour.card, "tour"), (board, "board"), (finish.ui, "finish"),
            (controls, "controls")
        };
        for (int i = 0; i < all.Length; i++)
        {
            var (ui, name) = all[i];
            if (!ui.Visible) continue;
            var o = panelsOut[i];
            ui.Describe(o, name);
            ToSimFloats(ui.Body.position, o.pos, 0);
            ToSimVector(ui.Body.TransformVector(Vector3.right), o.right);
            ToSimVector(ui.Body.TransformVector(Vector3.up), o.up);
            shown.Add(o);
        }
        return shown.ToArray();
    }

    // Objects

    double[] ParkPos(int i)
    {
        int kind = Array.IndexOf(meta.objects, meta.pool[i]);
        return new double[] { meta.park[0] + meta.park[2] * i, meta.park[1], -settings.deskHeight + meta.half[kind] + 0.001 };
    }

    void Park(int i)
    {
        parked[i] = true;
        var pos = ParkPos(i);
        sim.Do(w => Native.bb_place_object(w, i, pos, new double[] { 1, 0, 0, 0 }, 1));
    }

    void ClearDesk()
    {
        for (int i = 0; i < parked.Length; i++) Park(i);
    }

    // A parked object of this kind and a free spot for it on the desk; i is -1 when every one of them is out
    (int i, double[] pos) SpawnSpot(string kind)
    {
        int i = Array.FindIndex(meta.pool, k => k == kind);
        while (i >= 0 && i < parked.Length && !(parked[i] && meta.pool[i] == kind)) i++;
        if (i < 0 || i >= parked.Length || meta.pool[i] != kind) return (-1, null);
        int onDesk = 0;
        foreach (bool p in parked) if (!p) onDesk++;
        float[] spots = { 0, 0.14f, -0.14f, 0.28f, -0.28f, 0.07f, -0.07f, 0.21f, -0.21f, 0.35f };
        float half = meta.half[Array.IndexOf(meta.objects, kind)];
        return (i, new double[] { spots[onDesk % spots.Length], -0.12, half + 0.003 });
    }

    void Spawn(string kind)
    {
        var (i, pos) = SpawnSpot(kind);
        if (i < 0) return;
        parked[i] = false;
        if (kind == "small cube") cubeSpawned = true;
        sim.Do(w => Native.bb_place_object(w, i, pos, new double[] { 1, 0, 0, 0 }, 0));
    }

    // Desk

    void PlaceDeskFromSettings()
    {
        deskRoot.SetPositionAndRotation(new Vector3(settings.deskPos.x, settings.deskHeight, settings.deskPos.z),
            Quaternion.Euler(0, settings.deskYaw, 0));
    }

    void DeskToMe()
    {
        var forward = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        if (forward.sqrMagnitude < 1e-4f) forward = Vector3.forward;
        var yaw = Quaternion.LookRotation(forward.normalized, Vector3.up);
        settings.deskPos = head.position + yaw * new Vector3(0, 0, DeskAhead);
        settings.deskYaw = yaw.eulerAngles.y;
        settings.Save();
        PlaceDeskFromSettings();
    }

    bool handHeight, handHeightArmed;

    void StartHandHeight()
    {
        handHeight = true;
        handHeightArmed = false;
    }

    void SetDeskHeight(float height)
    {
        settings.deskHeight = Mathf.Clamp(height, 0.4f, 1.3f);
        settings.Save();
        room.SetHeight(settings.deskHeight);
        PlaceDeskFromSettings();
        float h = settings.deskHeight;
        sim.Do(w => Native.bb_set_floor(w, h));
        var objects = view.Objects;
        for (int i = 0; i < parked.Length; i++)
            if (parked[i] || (7 * i + 2 < objects.Length && objects[7 * i + 2] < -0.05)) Park(i);
    }

    void DragDesk(Vector3 cp, Quaternion cq, bool grip)
    {
        if (!grip)
        {
            if (deskDragging) settings.Save();
            deskDragging = false;
            return;
        }
        float yaw = cq.eulerAngles.y;
        if (!deskDragging)
        {
            deskDragging = true;
            dragStart = cp;
            dragYaw = yaw;
            deskStart = settings.deskPos;
            deskYawStart = settings.deskYaw;
        }
        // Turns about where the grab started and moves with the hand, level: the height is set on the menu
        float turned = Mathf.DeltaAngle(dragYaw, yaw);
        var moved = Vector3.ProjectOnPlane(cp - dragStart, Vector3.up);
        settings.deskPos = dragStart + moved + Quaternion.Euler(0, turned, 0) * (deskStart - dragStart);
        settings.deskYaw = deskYawStart + turned;
        PlaceDeskFromSettings();
    }

    // Tracking

    static bool Pose(XRNode node, out Vector3 p, out Quaternion q, bool eye = false) =>
        Pose(InputDevices.GetDeviceAtXRNode(node), out p, out q, eye);

    // The strapped controller: on its hand's node while a hand holds it, otherwise the headset reports it detached
    // (DetachedControllers), as it does whenever hands are tracked too and its own hand isn't on it
    bool ProstheticPose(out Vector3 p, out Quaternion q) =>
        Pose(ProstheticNode, out p, out q) || Pose(DetachedControllers.Device(settings.prostheticLeft), out p, out q);

    static bool Pose(InputDevice d, out Vector3 p, out Quaternion q, bool eye = false)
    {
        p = default;
        q = Quaternion.identity;
        if (!d.isValid) return false;
        // A position the headset only estimates (part of the ring hidden, as on the strapped controller) still counts,
        // as in the headset's own menus
        if (!eye && d.TryGetFeatureValue(CommonUsages.isTracked, out bool on) && !on
            && !(d.TryGetFeatureValue(CommonUsages.trackingState, out InputTrackingState state)
                 && (state & InputTrackingState.Position) != 0)) return false;
        return d.TryGetFeatureValue(eye ? CommonUsages.centerEyePosition : CommonUsages.devicePosition, out p)
               && d.TryGetFeatureValue(eye ? CommonUsages.centerEyeRotation : CommonUsages.deviceRotation, out q);
    }

    static bool Button(XRNode node, InputFeatureUsage<bool> usage)
    {
        var d = InputDevices.GetDeviceAtXRNode(node);
        return d.isValid && d.TryGetFeatureValue(usage, out bool on) && on;
    }

    static float Axis(XRNode node, InputFeatureUsage<float> usage)
    {
        var d = InputDevices.GetDeviceAtXRNode(node);
        return d.isValid && d.TryGetFeatureValue(usage, out float v) ? v : 0;
    }

    static void Buzz(XRNode node, float amount, float seconds) =>
        InputDevices.GetDeviceAtXRNode(node).SendHapticImpulse(0, amount, seconds);

    void OnEnable() => Application.onBeforeRender += TrackHead;

    void OnDisable() => Application.onBeforeRender -= TrackHead;

    void TrackHead()
    {
        if (Pose(XRNode.Head, out var p, out var q, true)) head.SetPositionAndRotation(p, q);
    }

    // The hand as it holds a controller (fingers forward, palm towards the controller's middle, thumb up)
    static Quaternion Held(bool leftHand) => Quaternion.LookRotation(Vector3.back, leftHand ? Vector3.right : Vector3.left);

    // The wrist pose for a hand on its controller, turned and moved by the setup's offset
    static void HandPose(Vector3 cp, Quaternion cq, bool leftHand, Settings.Offset offset, out Vector3 p, out Quaternion q)
    {
        q = cq * Quaternion.Euler(offset.rot) * Held(leftHand);
        p = cp + cq * offset.pos;
    }

    void PlaceHand(int h, Vector3 p, Quaternion q)
    {
        SimView.ToSim(deskRoot.InverseTransformPoint(p), simPos);
        SimView.QuatToSim(Quaternion.Inverse(deskRoot.rotation) * q, simQuat);
        sim.SetHand(h, simPos, simQuat);
    }

    void Update()
    {
        // Once, on the first start: the tour, once the intro is done
        if (!settings.helpSeen && Time.time > introDoneAt + HelpAfterS)
        {
            StartTour();
            settings.helpSeen = true;
            settings.Save();
        }
        if (!floorSet)
        {
            SubsystemManager.GetSubsystems(inputs);
            foreach (var s in inputs) floorSet |= s.TrySetTrackingOriginMode(TrackingOriginModeFlags.Floor);
            // Holding the Meta button recenters the tracking space: the desk comes along
            if (floorSet) foreach (var s in inputs) s.trackingOriginUpdated += _ => recentered = true;
        }
        TrackHead();
        if (!intro.Done)
        {
            intro.Update(head, sim.Geoms != null, link.Connected);
            if (!intro.Done) return;
            // In front of the user at every start: the saved spot is in tracking space, which the headset sets up
            // anew each time, so it can be behind or beside them
            DeskToMe();
            deskRoot.gameObject.SetActive(true);
            room.SetVisible(!settings.passthrough);
            introDoneAt = Time.time;
        }
        if (recentered)
        {
            recentered = false;
            DeskToMe();
        }

        tracked.Update(FreeIsRight);
        otherHand.Update(!FreeIsRight);
        bool hasP = ProstheticPose(out var pp, out var pq);
        Vector3 fp = default;
        Quaternion fq = Quaternion.identity;
        // The free hand goes by its controller while it holds one: the hand's node only has a controller while the
        // headset sees it held (a put down one is detached, DetachedControllers), and the hand can show as tracked too
        bool hasF = Pose(FreeNode, out fp, out fq);
        freeBare = tracked.Tracked && !hasF;
        controllerModels[0].gameObject.SetActive(hasP && showControllers);
        controllerModels[1].gameObject.SetActive(hasF && showControllers);
        if (hasP) controllerModels[0].SetPositionAndRotation(pp, pq);
        if (hasF) controllerModels[1].SetPositionAndRotation(fp, fq);

        // The free hand: the tracked hand if it's seen, the controller otherwise
        float grip = 0, trigger = 0;
        if (freeBare)
        {
            grabber.SetPositionAndRotation(tracked.WristPos, tracked.WristRot);
            PlaceHand(Sim.Free, tracked.WristPos, tracked.WristRot);
            grip = tracked.Closure;
        }
        else if (hasF)
        {
            grabber.SetPositionAndRotation(fp, fq);
            HandPose(fp, fq, !settings.prostheticLeft, settings.free, out var p, out var q);
            PlaceHand(Sim.Free, p, q);
            grip = Axis(FreeNode, CommonUsages.grip);
            trigger = Axis(FreeNode, CommonUsages.trigger);
        }

        // The menu, card and dock, by fingertip or by controller ray
        bool menuButton = hasF && Button(FreeNode, CommonUsages.secondaryButton);
        if (menuButton && !prevMenuButton) ToggleMenu();
        prevMenuButton = menuButton;
        // With the tracked hand: palm turned to the face and the thumb on the middle fingertip. The index pinch there is
        // the headset's own menu
        // While a timed cue runs the bare hand is making signs, so its pinches and touches don't reach the panels and
        // don't open the menu (Noah, 2026-11-27); paused, or on a cue waiting for Continue, it works as usual
        bool signing = record != null && record.running && !record.paused && record.seconds > 0;
        bool bareInput = freeBare && !signing;
        bool menuGesture = bareInput && tracked.MiddlePinching
                           && Vector3.Dot(tracked.PalmNormal, (head.position - tracked.WristPos).normalized) > 0.5f;
        if (menuGesture && !prevMenuGesture) ToggleMenu();
        prevMenuGesture = menuGesture;
        Vector3? tip = bareInput ? tracked.IndexTip : (Vector3?)null;
        // Pointing: the controller's ray, or with the bare hand a ray from about the shoulder through the pinch, as
        // the Quest's own menus do, selected by pinching
        Ray? pointer = null;
        // Pulled past 0.7, let go under 0.4, so a trigger held near one level doesn't flicker
        bool down = triggerDown = triggerDown ? trigger > 0.4f : trigger > 0.7f;
        if (hasF) pointer = new Ray(fp, fq * Vector3.forward);
        else if (bareInput)
        {
            var side = Vector3.ProjectOnPlane(head.right, Vector3.up).normalized * (FreeIsRight ? 1 : -1);
            var shoulder = head.position + Vector3.down * 0.15f + side * 0.15f;
            pointer = SteadyRay(tracked.IndexKnuckle, (tracked.IndexKnuckle - shoulder).normalized);
            down = tracked.Pinching;
        }
        if (hasF || !bareInput) rayWarm = false;
        bool grabHandle = freeBare ? tracked.Pinching : grip > GrabOn;
        float length = 0;
        bool clicked = false, hovered = false;
        // Carrying the prosthetic hand on the ray takes it off the panels
        var panelRay = adjustDragging ? null : pointer;
        foreach (var panel in new[] { menu, card, dock, tour.card, finish.ui })
        {
            float l = panel.Interact(tip, panelRay, down, grabHandle, grabber, out bool c, true, false, HoldStarted);
            if (l > 0 && length == 0) length = l;
            clicked |= c;
            hovered |= panel.HoverChanged;
        }
        if (clicked)
        {
            if (hasF) Buzz(FreeNode, 0.25f, 0.03f);
            sounds.Play(Sounds.Kind.Click, head.position);
        }
        else if (hovered)
        {
            // Onto a new control: a faint tick and the lightest buzz, so moving along the menu can be felt
            if (hasF) Buzz(FreeNode, 0.08f, 0.01f);
            sounds.Play(Sounds.Kind.Hover, head.position);
        }
        // Placing the prosthetic hand: the other controller's ray (or the bare hand's) picks it up with the trigger
        // (or pinch) and carries it; its offset from the strapped controller follows. Out of reach of the free hand, so
        // the two hands don't press into each other in the sim
        if (adjusting && hasP && pointer.HasValue)
        {
            var pointerRot = hasF ? fq : Quaternion.LookRotation(pointer.Value.direction, Vector3.up);
            float onHand = AdjustProsthetic(pp, pq, pointer.Value, pointerRot, down, length, hasF, out float miss);
            if (onHand > 0) length = onHand;
            adjustText = adjustDragging ? "Adjusting: carrying the hand" : onHand > 0 ? "Adjusting: the ray is on the hand"
                : miss < 1 ? $"Adjusting: the ray passes {miss * 100:0} cm from the hand" : "Adjusting: the ray points away";
        }
        else
        {
            if (adjustDragging) settings.Save();
            adjustDragging = adjustHover = false;
            adjustText = !adjusting ? "" : !hasP ? "Adjusting: the prosthetic controller isn't tracked"
                : "Adjusting: nothing to point with";
        }
        tracking.Extra = $"sim hand held back {readout[17] * 100:0} cm, sim {sim.Speed:0.0}x";
        tracking.Update(FreeIsRight ? otherHand : tracked, FreeIsRight ? tracked : otherHand,
            hasF ? "controller" : freeBare ? "hand" : "none", adjustText, hasP, hasF);
        // The bare hand's ray only shows while it points at a panel, so it isn't always in view
        // Kept a moment after it leaves a panel, so a shaky hand at the edge doesn't flicker it
        if (length > 0.0001f) rayShownUntil = Time.time + 0.3f;
        bool showRay = pointer.HasValue && (hasF && (menu.Visible || adjusting) || Time.time < rayShownUntil);
        ray.gameObject.SetActive(showRay);
        if (showRay)
        {
            var r = pointer.Value;
            float shown = length > 0.0001f ? length : 0.6f;
            ray.SetPositionAndRotation(r.origin + r.direction * (shown / 2), Quaternion.LookRotation(r.direction) * Quaternion.Euler(90, 0, 0));
            ray.localScale = new Vector3(0.0015f, shown, 1);
            ToSimFloats(r.origin, rayOut, 0);
            ToSimFloats(r.origin + r.direction * shown, rayOut, 3);
        }
        rayOn = showRay;
        bool busy = length > 0 || menu.Grabbed || card.Grabbed;
        // Height by hand: the hand held out flat where the desk should be, set with a pinch or trigger pull away
        // from the panels. Waits for the press that started it to end first
        if (handHeight)
        {
            bool set = freeBare ? tracked.Pinching : hasF && trigger > 0.7f;
            if (!set) handHeightArmed = true;
            else if (handHeightArmed && length == 0)
            {
                float y = freeBare ? tracked.WristPos.y : fp.y;
                SetDeskHeight(y - 0.03f);
                handHeight = false;
                sounds.Play(Sounds.Kind.Click, head.position);
            }
        }

        bool fist = grip > GrabOn;
        if (hasP)
        {
            HandPose(pp, pq, settings.prostheticLeft, settings.prosthetic, out var p, out var q);
            PlaceHand(Sim.Prosthetic, p, q);
            reach.Root.SetPositionAndRotation(p, q);
        }

        var frame = link.Latest;
        if (frame != null)
        {
            TakeLaptopParams(frame);
            RunCommands(frame);
            // While a recording shows a sign, the prosthetic hand makes it too, so the user sees it on that hand
            if (Training) sim.SetInput(Sim.Prosthetic, ghostAngles, 0, false, false);
            else sim.SetInput(Sim.Prosthetic, frame.angles, frame.effort, frame.locked, false);
        }
        else
        {
            sim.SetInput(Sim.Prosthetic, meta.rest, 0, false, false);
        }
        record = frame?.record;
        controlFrame = frame;

        if (movingDesk && (freeBare || hasF)) DragDesk(grabber.position, grabber.rotation, fist && !busy);
        FreeHandInput(grip, trigger, busy || movingDesk || adjustDragging);

        bool heldBack = reach.Root.gameObject.activeSelf ? readout[17] > ReachHideM : readout[17] > ReachShowM;
        reach.Root.gameObject.SetActive(hasP && heldBack);
        if (hasP && heldBack) reach.Pose(frame != null ? frame.angles : meta.rest);

        if (view.Update(sim, readout, parked))
        {
            int held = (int)readout[9];
            if (held >= 0 && heldBefore < 0 && hasF) Buzz(FreeNode, 0.4f, 0.04f);
            heldBefore = held;
            if ((int)readout[13] != blowups)
            {
                blowups = (int)readout[13];
                ClearDesk();
            }
            SendReadout();
            SendView();
        }
        if (link.Connected && !wasConnected) sceneSent = -1;
        wasConnected = link.Connected;
        if (!link.Connected) lastCommand = -1;
        if (menu.Grabbed) menuWasGrabbed = true;
        else if (menuWasGrabbed) (menuWasGrabbed, menuMoved) = (false, true);
        if (adjustDragging) handWasCarried = true;
        else if (handWasCarried) (handWasCarried, handMoved) = (false, true);
        if (menu.Visible && menu.PageName == "Help") tourHelpSeen = true;
        if (tour.Update()) sounds.Play(Sounds.Kind.Click, head.position);
        ShowRecording();
        ShowLabels(frame);
    }

    // The ray's length to the prosthetic hand while it points at it or carries it, 0 otherwise. A press has to start
    // on the hand, so a trigger already held while sweeping across it doesn't pick it up
    float AdjustProsthetic(Vector3 cp, Quaternion cq, Ray r, Quaternion pointerRot, bool down, float panelLength,
        bool controller, out float miss)
    {
        HandPose(cp, cq, settings.prostheticLeft, settings.prosthetic, out var handPos, out var handRot);
        miss = 0;
        if (!adjustDragging)
        {
            float d = HandHit(r, handPos, handRot, out miss);
            bool onHand = d > 0 && (panelLength == 0 || d < panelLength);
            if (onHand && !adjustHover)
            {
                if (controller) Buzz(FreeNode, 0.08f, 0.01f);
                sounds.Play(Sounds.Kind.Hover, head.position);
            }
            adjustHover = onHand;
            if (!onHand || !down || !adjustArmed)
            {
                adjustArmed = !down;
                return onHand ? d : 0;
            }
            adjustDragging = true;
            adjustArmed = false;
            adjustDistance = d;
            var hit = r.origin + r.direction * d;
            adjustOffsetPos = Quaternion.Inverse(pointerRot) * (handPos - hit);
            adjustOffsetRot = Quaternion.Inverse(pointerRot) * handRot;
            if (controller) Buzz(FreeNode, 0.25f, 0.03f);
            sounds.Play(Sounds.Kind.Click, head.position);
            return d;
        }
        if (!down)
        {
            adjustDragging = false;
            settings.Save();
            return 0;
        }
        if (controller && InputDevices.GetDeviceAtXRNode(FreeNode).TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 stick)
                       && Mathf.Abs(stick.y) > 0.2f)
            adjustDistance = Mathf.Clamp(adjustDistance + stick.y * AdjustPushSpeed * Time.deltaTime, 0.1f, 2f);
        var newPos = r.origin + r.direction * adjustDistance + pointerRot * adjustOffsetPos;
        var newRot = pointerRot * adjustOffsetRot;
        settings.prosthetic.pos = Quaternion.Inverse(cq) * (newPos - cp);
        settings.prosthetic.rot = (Quaternion.Inverse(cq) * newRot * Quaternion.Inverse(Held(settings.prostheticLeft))).eulerAngles;
        return adjustDistance;
    }

    // Along the ray to the hand, from its wrist to its fingertips (the sim hand's +y, Unity's back), 0 when it misses;
    // miss: how far the ray passes from it
    static float HandHit(Ray r, Vector3 wrist, Quaternion rot, out float miss)
    {
        float best = float.MaxValue, at = 0;
        for (int i = 0; i <= 6; i++)
        {
            var p = wrist + rot * Vector3.back * (HandLength * i / 6);
            float t = Vector3.Dot(p - r.origin, r.direction);
            if (t <= 0) continue;
            float d = Vector3.Distance(p, r.origin + r.direction * t);
            if (d < best) (best, at) = (d, t);
        }
        miss = best;
        return best < AdjustReach ? at : 0;
    }

    // The free hand's fingers: the tracked hand's own angles, or from the controller (grip closes the middle, ring and
    // little fingers, the trigger the index, the thumb comes down on the buttons). Closing it holds what it touches,
    // except while it works the menu, moves the desk or places the other hand
    void FreeHandInput(float grip, float trigger, bool busy)
    {
        if (freeBare)
        {
            Array.Copy(tracked.Angles, freeAngles, Sim.Joints);
        }
        else
        {
            var node = FreeNode;
            bool thumbDown = Button(node, CommonUsages.primaryTouch) || Button(node, CommonUsages.secondaryTouch)
                             || Button(node, CommonUsages.primary2DAxisTouch);
            for (int j = 0; j < Sim.Joints; j++)
            {
                int f = fingerOf[j];
                float amount = f == 1 ? trigger : f == 0 ? (thumbDown ? Mathf.Max(grip, 0.5f) : 0.2f * grip) : grip;
                freeAngles[j] = Mathf.Lerp(meta.rest[j], meta.fist[j], amount);
            }
        }
        if (busy) grip = trigger = 0;
        grabbing = grabbing ? grip > GrabOff : grip > GrabOn;
        sim.SetInput(Sim.Free, freeAngles, Mathf.Max(grip, trigger), false, grabbing);
    }

        void ShowControl(Link.Frame f)
    {
        var c = f?.control;
        bool on = c != null && c.classes != null && c.classes.Length > 0;
        if (on && string.Join(",", c.classes) != boardClasses) BuildBoard(c.classes);
        if (on != board.Visible)
        {
            if (on) board.root.gameObject.SetActive(true);
            else board.Close();
        }
        if (!on) return;
        for (int i = 0; i < boardRows.Length; i++)
        {
            float p = c.probs != null && i < c.probs.Length ? c.probs[i] : 0;
            // Over the threshold in white, as the Control tab's line marks it
            boardRows[i].text = $"{c.classes[i]}   {p * 100:0} %";
            boardRows[i].color = p >= c.threshold ? Ui.Text : Ui.Muted;
            boardBars[i](p);
        }
        boardTitle.text = c.title;
        boardSub.text = c.sub;
        boardNumbers[0].text = $"{c.effort * 100:0} %";
        boardNumbers[1].text = $"{c.closure * 100:0} %";
        boardNumbers[2].text = c.starts.ToString();
        boardNumbers[3].text = c.releases.ToString();
        boardNumbers[4].text = c.opens.ToString();
        boardNumbers[5].text = c.distance;
    }

    // The cue card and ghost hand while the laptop records
    bool Training => record != null && record.running && record.has_target;

    // The cue sounds' state: the cue and countdown second last played, and whether it was running or paused
    int soundCue = -1, soundCount;
    bool soundRunning, soundPaused;

    // Sounds through a recording, so the cues can be followed without watching the card: rising notes when a sign
    // starts, falling ones for rest or a break, soft pips over a timed cue's last 3 s, a low tone on a pause and three
    // notes at the end
    void CueSounds()
    {
        bool running = record != null && record.running;
        bool ended = soundRunning && !running;
        soundRunning = running;
        if (!settings.cueSounds)
        {
            soundCue = -1;
            return;
        }
        if (ended)
        {
            sounds.Play(Sounds.Kind.Done, head.position);
            soundCue = -1;
            return;
        }
        if (!running) return;
        if (record.paused && !soundPaused) sounds.Play(Sounds.Kind.Pause, head.position);
        soundPaused = record.paused;
        if (record.index != soundCue)
        {
            soundCue = record.index;
            soundCount = 0;
            bool rest = record.label == "rest" || record.kind == "break";
            sounds.Play(rest ? Sounds.Kind.Rest : Sounds.Kind.Go, head.position);
            return;
        }
        if (record.paused || record.seconds < 4) return;
        int left = Mathf.CeilToInt(record.seconds - record.elapsed);
        if (left >= 1 && left <= 3 && left != soundCount)
        {
            soundCount = left;
            sounds.Play(Sounds.Kind.Count, head.position);
        }
    }

    void ShowRecording()
    {
        CueSounds();
        bool running = record != null && record.running;
        var last = controlFrame?.last;
        if (running)
        {
            sawRecording = true;
            if (finish.Visible) finish.Close();
        }
        if (!running && sawRecording && (last == null || last.ended == lastEnded) && !finishWaitLogged)
        {
            // The laptop sends the summary a moment after the session stops; logged once, for finding a card that
            // never shows (adb logcat -s Unity)
            Debug.Log($"[finish] recording ended, waiting for the laptop's summary (last {(last == null ? "missing" : last.ended.ToString())})");
            finishWaitLogged = true;
        }
        if (last != null && last.ended != lastEnded)
        {
            Debug.Log($"[finish] last session ended {last.ended}, saw it running {sawRecording}, running {running}");
            finishWaitLogged = false;
            if (sawRecording && !running && last.ended > 0) finish.Show(last, card.root);
            lastEnded = last.ended;
            if (!running) sawRecording = false;
        }
        finish.Update(controlFrame?.train);
        if (running && tour.Running) tour.End();
        ShowControl(!running && controlFrame != null && controlFrame.driven ? controlFrame : null);
        if (running != card.Visible)
        {
            if (running) card.root.gameObject.SetActive(true);
            else card.Close();
        }
        ghost.Root.gameObject.SetActive(running && record.has_target);
        bool wristCue = running && record.wrist_cue;
        armShown = Mathf.MoveTowards(armShown, wristCue ? 1 : 0, Time.deltaTime / ArmFadeS);
        if (!running) return;
        if (record.index != cueIndex)
        {
            cueIndex = record.index;
            cueStartedAt = Time.time - record.elapsed;
        }
        var lines = (record.text ?? "").Split('\n');
        cueMeta.text = $"CUE {record.index + 1} / {record.count}" + (record.marked_bad ? "   ·   <color=#ff3b3b>MARKED BAD</color>" : "");
        cueTitle.text = lines[0];
        cueBody.text = lines.Length > 1 ? string.Join(" ", lines, 1, lines.Length - 1) : "";
        cueProgress(record.seconds > 0 ? record.elapsed / record.seconds : 0);
        cueNext.text = string.IsNullOrEmpty(record.next) ? "" : "Next: " + record.next;
        cueState.text = record.hum ? "<color=#ffc233>Hum on the band: the cue will be redone. Check the pads, then Continue.</color>"
            : record.paused ? "<color=#ffc233>Paused. Continue when ready.</color>"
            : record.seconds <= 0 ? "Continue when ready."
            : record.has_target ? "Do it with both hands." : "";
        if (record.has_target && record.target != null && record.target.Length == Sim.Joints)
        {
            float t = Mathf.Clamp01((Time.time - cueStartedAt) / FollowInS);
            for (int j = 0; j < Sim.Joints; j++) ghostAngles[j] = Mathf.Lerp(meta.rest[j], record.target[j], t);
            float wrist = Mathf.Lerp(0, record.wrist, t);
            ghost.Pose(ghostAngles);
            ghost.SetWrist(wrist, Mathf.SmoothStep(0, 1, armShown));
        }
    }

    void ShowLabels(Link.Frame frame)
    {
        bool driven = frame != null && frame.driven;
        linkText.text = !link.Connected ? "Laptop not connected, the hand rests"
            : driven ? (frame.locked ? "Control running, locked" : "Control running")
            : "Laptop connected, no control running";
        bool recording = record != null && record.running;
        Ui.SetChip(menu, recording ? "RECORDING" : link.Connected ? "LAPTOP" : "OFFLINE",
            recording ? Ui.Bad : link.Connected ? Ui.Good : Ui.Muted);
        simText.text = sim.Error ?? $"Sim {sim.Speed:0.0}x real time";
        hapticsText.text = HapticsText(frame?.haptics);
        readouts[0].text = $"{readout[0]:0.0} N";
        readouts[1].text = $"{readout[7]:0.0} N";
        massText.text = $"x{current.mass_scale:0.00}";
        forceText.text = $"{current.max_force:0} N";
        heightText.text = handHeight ? "pinch to set"
            : $"{settings.deskHeight * 100:0} cm";
        sideText.text = settings.prostheticLeft ? "Left forearm" : "Right forearm";
        trackingText.text = tracking.Text();
        freeText.text = freeBare ? "Your real hand" : tracking.State.free == "controller" ? "The controller in it"
            : "Not seen";
        recordText.text = record == null ? "Laptop not connected"
            : recording ? $"Cue {record.index + 1} of {record.count}" + (record.paused ? ", paused" : "")
            : "Not recording";
        recordError.text = record != null && !string.IsNullOrEmpty(record.error) ? $"<color=#ff3b3b>{record.error}</color>" : "";
        sessionButtons[0].text = record != null && record.paused ? "Continue" : "Pause";
        quitButton[0].text = Time.time - quitArmedAt <= QuitConfirmS ? "Press again to quit" : "Quit";
        var train = frame?.train;
        trainText.text = train == null ? "Laptop not connected"
            : !string.IsNullOrEmpty(train.status) ? train.status
            : !string.IsNullOrEmpty(train.session) ? "Fits the sign network to where the band sits now, on the session just recorded."
            : "Record a quick calibration, then calibrate the sign network on it here.";
        calibrations = train?.calibrations ?? new string[0];
        if (Array.IndexOf(calibrations, calPicked) < 0) calPicked = calibrations.Length > 0 ? calibrations[0] : null;
        int picked = Array.IndexOf(calibrations, calPicked);
        calText.text = calPicked == null ? "No calibrated network on the laptop yet."
            : $"{CalibrationText(calPicked)}{(picked == 0 ? ", the newest" : "")} ({picked + 1} of {calibrations.Length})";
        trainError.text = train != null && !string.IsNullOrEmpty(train.error) ? $"<color=#ff3b3b>{train.error}</color>" : "";
    }

    static string HapticsText(Link.Haptics h)
    {
        if (h == null || !h.on) return "Motors off. Start them from Grip control on the laptop.";
        if (h.mode != "surface") return $"Following effort, strongest output {h.duty:0}%";
        if (string.IsNullOrEmpty(h.surface)) return h.test ? "Test touch, not touching yet" : "Not touching anything";
        string friction = h.friction >= 0 ? $", friction {h.friction:0.00}" : "";
        // No duty here: it pulses on and off with the surface and would flicker
        return $"{h.force:0.0} N on {h.surface}{friction}, {h.hz:0.#} Hz pulses" + (h.test ? ", test touch" : "");
    }

    void SendReadout()
    {
        var r = new Readout
        {
            grip_force = (float)readout[0], finger_force = new float[5], palm_force = (float)readout[6],
            free_grip_force = (float)readout[7], speed = (float)sim.Speed, blowups = (int)readout[13],
            touch_force = (float)readout[14], touch_friction = (float)readout[15], touch_surface = (int)readout[16]
        };
        for (int i = 0; i < 5; i++) r.finger_force[i] = (float)readout[1 + i];
        r.echo = link.Latest?.sent ?? 0;
        link.Readout = JsonUtility.ToJson(new ReadoutMessage { readout = r });
    }

    void SendView()
    {
        if (!link.Connected) return;
        if (sceneSent != sim.Version && sim.Geoms != null)
        {
            var geoms = new SceneGeom[sim.Geoms.Length];
            for (int g = 0; g < geoms.Length; g++)
            {
                var src = sim.Geoms[g];
                geoms[g] = new SceneGeom
                {
                    type = GeomTypes[src.type],
                    role = src.role == 1 ? "object" : src.role == 2 ? "hand" : src.role == 3 ? "rail" : "static",
                    surface = src.surface >= 0 && src.surface < SurfaceNames.Length ? SurfaceNames[src.surface] : "",
                    friction = src.friction,
                    hand = src.hand, finger = src.finger, obj = src.obj,
                    size = new[] { (float)src.size[0], (float)src.size[1], (float)src.size[2] },
                    vertices = src.vert ?? new float[0], faces = src.face ?? new int[0]
                };
            }
            link.Scene = JsonUtility.ToJson(new SceneMessage
            {
                scene = new SceneBody { version = sim.Version, prosthetic_left = settings.prostheticLeft, geoms = geoms }
            });
            sceneSent = sim.Version;
        }
        view.Poses(out viewOut.pos, out viewOut.mat);
        SimView.ToSim(deskRoot.InverseTransformPoint(head.position), headSim);
        for (int k = 0; k < 3; k++) viewOut.head[k] = (float)headSim[k];
        SimView.ToSim(deskRoot.InverseTransformDirection(head.forward), headSim);
        for (int k = 0; k < 3; k++) viewOut.head[3 + k] = (float)headSim[k];
        SimView.ToSim(deskRoot.InverseTransformDirection(head.up), headSim);
        for (int k = 0; k < 3; k++) viewOut.head[6 + k] = (float)headSim[k];
        viewOut.parked = parked;
        viewOut.held[0] = (int)readout[8];
        viewOut.held[1] = (int)readout[9];
        viewOut.menu = menu.Visible;
        viewOut.panels = PanelsInView();
        viewOut.ray = rayOn ? rayOut : new float[0];
        viewOut.menu_pages = menu.PageNames;
        viewOut.tracking = tracking.State;
        viewOut.tour = tour.State;
        viewOut.tour_checks = tour.Running ? tour.Results() : new string[0];
        viewOut.free_tracked = tracked.Tracked;
        viewOut.free_angles = tracked.Angles;
        viewOut.other_tracked = otherHand.Tracked;
        viewOut.other_angles = otherHand.Angles;
        link.View = JsonUtility.ToJson(new ViewMessage { view = viewOut });
    }

    // Off the head the sim and link threads would keep running and drain the battery: they stop, and a timer closes
    // the app if it stays off. Killing the process is what the Quest does to a paused app anyway; settings are saved
    void OnApplicationPause(bool paused)
    {
        if (sim != null) sim.Paused = paused;
        if (paused)
        {
            settings.Save();
            link?.Stop();
            linkStopped = true;
            quitTimer?.Dispose();
            quitTimer = new System.Threading.Timer(_ => System.Diagnostics.Process.GetCurrentProcess().Kill(), null,
                QuitAfterOffMs, System.Threading.Timeout.Infinite);
            return;
        }
        quitTimer?.Dispose();
        quitTimer = null;
        if (!linkStopped) return;
        linkStopped = false;
        link = new Link();
        link.Start();
        sceneSent = -1;
    }

    void OnDestroy()
    {
        sim?.Stop();
        link?.Stop();
        quitTimer?.Dispose();
    }
}
