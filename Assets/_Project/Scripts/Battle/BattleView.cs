using System;
using System.Collections.Generic;
using DamageNumbersPro;
using MoreMountains.Feedbacks;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;
using Random = UnityEngine.Random;

/// <summary>
/// Runs a <see cref="BattleSim"/> in the scene: spawns a figure for every unit, moves them as the battle plays,
/// flies the arrows and logs the result. In the battle scene Enter starts another battle with the same armies; on the
/// map a <see cref="BattleLink"/> hands it the armies from trading (<see cref="Begin(IList{ArmyEntry}, IList{ArmyEntry})"/>)
/// and waits for <see cref="Finished"/>.
/// The feel: Feel (More Mountains), driven from code, for slow motion and freeze frames (MMTimeManager) and a scale
/// spring on every figure that squashes when it's hit; Cinemachine impulses for the camera's jolts, which push along
/// the blow; and a closer Cinemachine camera that the view cuts to for big moments.
/// </summary>
public class BattleView : MonoBehaviour
{
    [Header("Armies")]
    [SerializeField] List<ArmyEntry> armyA = new List<ArmyEntry>();
    [SerializeField] List<ArmyEntry> armyB = new List<ArmyEntry>();
    [Tooltip("0 picks a new seed for every battle. Any other number replays the same battle.")]
    [SerializeField] int seed;
    [Tooltip("The army stands its ground and lets the enemy come to it. Use it for the side that holds the terrain.")]
    [SerializeField] bool armyAHolds;
    [SerializeField] bool armyBHolds = true;

    [Header("Field")]
    [Tooltip("Each army's formation is centred on its spawn point.")]
    [SerializeField] Transform spawnA;
    [SerializeField] Transform spawnB;
    [Tooltip("Spawn area size, only drawn as a guide: x across the field (towards the enemy), y along the line.")]
    [SerializeField] Vector2 spawnSize = new Vector2(8f, 22f);
    [Tooltip("Units can't leave this area, centred on this object: x across, y deep.")]
    [SerializeField] Vector2 fieldSize = new Vector2(48f, 28f);
    [SerializeField] BattleSim.Settings simSettings = BattleSim.Settings.Default;
    [Tooltip("Active Terrain Zones under this object are part of the battlefield. Empty means the whole scene is searched.")]
    [SerializeField] Transform terrainRoot;
    [Tooltip("The land the battle is fought on. Units stand on its surface, and its slopes and heights count in the fight. Empty: the first active Terrain under Terrain Root, or flat ground.")]
    [SerializeField] Terrain ground;

    [Header("Playback")]
    [Tooltip("Battle seconds per real second.")]
    [SerializeField, Min(0f)] float speed = 1f;
    [SerializeField] bool startOnPlay = true;
    [Tooltip("Enter starts another battle. Off on the map, where trading decides when battles happen.")]
    [SerializeField] bool enterRestarts = true;

    [Header("Camera")]
    [Tooltip("Every living unit is kept in this group, so a Cinemachine camera following it frames the fight. Optional.")]
    [SerializeField] CinemachineTargetGroup cameraGroup;
    [Tooltip("Room the camera leaves around each unit.")]
    [SerializeField, Min(0f)] float cameraUnitRadius = 1.5f;
    [Tooltip("Seconds over which a dead unit stops counting for the camera, so the view drifts instead of jumping.")]
    [SerializeField, Min(0.01f)] float cameraForgetTime = 2.5f;
    [Tooltip("How much the camera weighs a unit that isn't fighting, shooting or charging, against 1 for one that is: the view leans to the clash while keeping the armies in it.")]
    [SerializeField, Range(0f, 1f)] float cameraIdleWeight = 0.5f;
    [Tooltip("Units further than this many metres from the fighting (riders out on a flank, men running away) drop out of the camera's framing.")]
    [SerializeField, Min(1f)] float cameraOutlierDistance = 28f;
    [Tooltip("How fast a unit's weight in the camera's framing follows what it's doing, per second.")]
    [SerializeField, Min(0.1f)] float cameraWeightRate = 1.5f;

    [Header("Figures")]
    [Tooltip("The figures' own material. On each figure it's swapped for its side's outfit material, the same atlas with the clothing recoloured (Tools > Battle > Build Team Colours makes them).")]
    [SerializeField] Material outfitSource;
    [SerializeField] Material outfitA;
    [SerializeField] Material outfitB;
    [Tooltip("Skin figures on the GPU from their unit type's bake (Tools > Battle > Bake Figures), which costs the CPU almost nothing; off, or for a type with no bake, they use SkinnedMeshRenderers, which WebGL skins on the CPU every frame.")]
    [SerializeField] bool bakedFigures = true;
    [Tooltip("Name of the bone a weapon is parented to.")]
    [SerializeField] string weaponBone = "Hand_R";
    [SerializeField] Vector3 weaponPosition;
    [SerializeField] Vector3 weaponRotation;
    [Tooltip("How quickly a figure catches up with its unit's position. The battle moves in small steps; this smooths them out.")]
    [SerializeField, Min(1f)] float followSharpness = 18f;
    [Tooltip("Degrees per second a figure turns towards where its unit faces.")]
    [SerializeField, Min(1f)] float turnSpeed = 540f;
    [Tooltip("How far a figure jabs forward when it lands a melee hit, and for how long.")]
    [SerializeField, Min(0f)] float lungeDistance = 0.45f;
    [SerializeField, Min(0.01f)] float lungeTime = 0.25f;
    [Tooltip("Seconds a dying figure takes to fall over, then how long it lies there before it's removed.")]
    [SerializeField, Min(0.01f)] float fallTime = 0.35f;
    [SerializeField, Min(0f)] float corpseTime = 4f;
    [Tooltip("With a death clip: seconds into it that the body hits the ground and raises dust.")]
    [SerializeField, Min(0.01f)] float deathLandTime = 0.9f;
    [Tooltip("How quickly a figure's walk or run follows changes in its speed.")]
    [SerializeField, Min(0.1f)] float speedSmoothing = 8f;
    [Tooltip("How hard a hit squashes the figure it lands on, through its scale spring. A charge squashes three times as hard.")]
    [SerializeField, Min(0f)] float hitSquash = 4f;

    [Header("Arrows")]
    [SerializeField] Mesh arrowMesh;
    [SerializeField] Material arrowMaterial;
    [SerializeField] Vector3 arrowScale = new Vector3(0.05f, 0.05f, 0.8f);
    [Tooltip("Height of an arrow's arc as a share of the distance it flies.")]
    [SerializeField, Min(0f)] float arrowArc = 0.18f;
    [SerializeField, Min(0f)] float arrowStartHeight = 1.4f;

    [Header("Effects")]
    [Tooltip("Soft round particle material that uses the particle's colour, for dust and hits.")]
    [SerializeField] Material particleMaterial;
    [SerializeField] Color dustColour = new Color(0.66f, 0.58f, 0.46f, 0.6f);
    [SerializeField] Color hitColour = new Color(0.45f, 0.06f, 0.05f, 1f);
    [SerializeField] Color sparkColour = new Color(1f, 0.85f, 0.55f, 1f);
    [Tooltip("Dust puffs a second kicked up by riding cavalry.")]
    [SerializeField, Min(0f)] float cavalryDust = 14f;

    [Header("Damage numbers (Damage Numbers Pro)")]
    [Tooltip("A 3D preset popped over a unit for every melee hit and arrow. The view spawns from its own hidden copy, set up with the values below, so the preset itself is never changed.")]
    [SerializeField] DamageNumber hitNumber;
    [Tooltip("Show a small number for every hit and arrow (see Every-hit numbers), not only big gold ones for charges and blows from behind.")]
    [SerializeField] bool everyHitNumber;
    [Tooltip("The preset for charges and hits from behind.")]
    [SerializeField] DamageNumber heavyNumber;
    [Tooltip("Metres above a unit's feet a number starts.")]
    [SerializeField] float numberHeight = 2.2f;
    [Tooltip("Numbers keep the size they'd have at this camera distance, however far the camera is, times Number Scale.")]
    [SerializeField, Min(1f)] float numberBaseDistance = 15f;
    [SerializeField, Min(0.01f)] float numberScale = 0.7f;
    [SerializeField, Min(0.01f)] float heavyNumberScale = 1.5f;
    [Tooltip("Neutral colours, so a number never reads as one side's.")]
    [SerializeField] Color hitNumberColour = new Color(1f, 0.95f, 0.86f);
    [SerializeField] Color heavyNumberColour = new Color(1f, 0.72f, 0.2f);
    [Tooltip("Seconds a number stays up; 0 keeps the preset's own.")]
    [SerializeField, Min(0f)] float numberLifetime = 1f;
    [Tooltip("Most numbers of each kind on screen at once; each costs a few draw calls.")]
    [SerializeField, Min(1)] int maxNumbers = 16;
    [Tooltip("Seconds between a number's animation steps. Each step rebuilds its mesh, which is most of their cost.")]
    [SerializeField, Min(0f)] float numberUpdateDelay = 0.03f;
    [Tooltip("Hits close together add up into one running total that new hits fly into, instead of a number per hit.")]
    [SerializeField] bool numberMerging = true;
    [Tooltip("Metres within which a new hit joins a number already up.")]
    [SerializeField, Min(0.1f)] float mergeRadius = 4f;
    [Tooltip("Seconds a new hit takes to fly into the total, how much the total swells when it lands, and how many extra seconds it stays up.")]
    [SerializeField, Min(0.01f)] float mergeTime = 0.25f;
    [SerializeField, Min(1f)] float mergeBump = 1.35f;
    [SerializeField, Min(0f)] float mergeLinger = 0.6f;
    [Tooltip("A total grows from its normal size to this many times it as it climbs to Number Grow Until.")]
    [SerializeField, Min(1f)] float numberGrowth = 1.6f;
    [SerializeField, Min(2f)] float numberGrowUntil = 60f;

    [Header("Hit flash and knock (after Feel's Barbarians demo)")]
    [Tooltip("Emission added to a struck figure at the height of its flash, for a normal hit (blows from behind, arrows and charges scale it). Baked figures only.")]
    [SerializeField, Min(0f)] float hitFlash = 0.9f;
    [Tooltip("How many times brighter a struck figure's tint goes at the height of its flash, on top of the emission (emission alone only lightened its own colours, which hardly showed).")]
    [SerializeField, Min(0f)] float hitFlashBright = 2.5f;
    [Tooltip("Seconds a hit's flash takes to fade (game time, so slow motion stretches it).")]
    [SerializeField, Min(0.01f)] float hitFlashTime = 0.16f;
    [Tooltip("Metres a struck body is knocked along the blow, for a normal hit.")]
    [SerializeField, Min(0f)] float hitKnock = 0.16f;
    [Tooltip("Seconds a knock takes, out and back.")]
    [SerializeField, Min(0.01f)] float hitKnockTime = 0.3f;
    [Tooltip("How hard each kind of blow flashes and knocks, against a normal hit's 1: from behind, an arrow, a charge, a charge braced against.")]
    [SerializeField] Vector4 hitStrengths = new Vector4(1.4f, 0.5f, 2f, 1.2f);
    [Tooltip("The player's side (A in battles: BattleLink puts the player's army first). Its soldiers flash and number in the \"taken\" colours, the enemy in the \"dealt\" ones, so the player sees at a glance which way the blows go.")]
    [SerializeField, Range(0, 1)] int playerSide = 0;
    [Tooltip("The colour a struck soldier's flash brightens towards: the player's soldiers (damage taken) and the enemy's (damage dealt).")]
    [SerializeField] Color takenFlash = new Color(1f, 0.22f, 0.16f);
    [SerializeField] Color dealtFlash = Color.white;
    [Tooltip("Numbers over the enemy (damage dealt) use the hit preset's font in these face and outline colours; numbers over the player's soldiers keep the preset's own (Blood Spread's red).")]
    [SerializeField] Color dealtNumberFace = new Color(1f, 0.94f, 0.82f);
    [SerializeField] Color dealtNumberOutline = new Color(0.22f, 0.12f, 0.06f);

    [Header("Every-hit numbers")]
    [Tooltip("Times Number Scale: every hit's number is drawn small, under the big gold ones for charges and blows from behind.")]
    [SerializeField, Min(0.01f)] float hitNumberSize = 0.75f;
    [Tooltip("How see-through every hit's number is (1 solid).")]
    [SerializeField, Range(0f, 1f)] float hitNumberAlpha = 0.85f;
    [Tooltip("Most every-hit numbers on screen at once: the oldest go early past this.")]
    [SerializeField, Min(1)] int maxHitNumbers = 10;
    [Tooltip("Seconds an every-hit number is up, fades included.")]
    [SerializeField, Min(0.1f)] float hitNumberLifetime = 0.5f;
    [Tooltip("Off: each hit has its own number (merging piled them into totals of 400 at a hundred a side).")]
    [SerializeField] bool hitNumberMerging;
    [Tooltip("How far each hit's number flies sideways, either way at random (metres, across the screen), so they fan out round the fight instead of stacking in a column.")]
    [SerializeField] Vector2 hitSpreadSideways = new Vector2(2.5f, 7f);
    [Tooltip("How far each hit's number flies up (or a little down).")]
    [SerializeField] Vector2 hitSpreadUp = new Vector2(-1.5f, 3f);
    [Tooltip("Keep the presets' own colours instead of Hit Number Colour and Heavy Number Colour (then heavy numbers stand out by size only).")]
    [SerializeField] bool keepPresetColours;

    [Header("Camera jolts")]
    [Tooltip("The camera is knocked along the blow (Cinemachine impulse, a recoil shape) for three things only: the lines meeting, a cavalry charge landing on screen, and the final kill. Metres for each.")]
    [SerializeField, Min(0f)] float contactJolt = 0.3f;
    [SerializeField, Min(0f)] float chargeJolt = 0.18f;
    [SerializeField, Min(0f)] float endJolt = 0.35f;
    [Tooltip("Seconds a jolt lasts, in real time, and the fewest real seconds between two charge jolts.")]
    [SerializeField, Min(0.05f)] float joltTime = 0.3f;
    [SerializeField, Min(0f)] float chargeJoltGap = 1.2f;
    [Tooltip("Seconds the battle freezes when the charge a moment is showing lands.")]
    [SerializeField, Min(0f)] float chargeFreeze = 0.07f;

    [Header("Big moments")]
    [Tooltip("A closer camera, off until a moment, that looks the same way as the battle camera from nearer. The view moves its target to the moment and turns it on; the Cinemachine Brain blends to it and back.")]
    [SerializeField] CinemachineCamera momentCamera;
    [Tooltip("Time slows and the moment camera pushes in just before the lines meet: when the two lines' nearest soldiers are this many metres apart.")]
    [SerializeField, Min(0f)] float contactWarnGap = 3.5f;
    [Tooltip("The same for a cavalry charge: metres the riders still have to ride. Only the battle's first Charge Moments charges get a moment, so moments stay rare.")]
    [SerializeField, Min(0f)] float chargeWarnGap = 3.5f;
    [SerializeField, Min(0)] int chargeMoments = 1;
    [Tooltip("Real seconds after one moment ends before another can start (the final kill always gets one).")]
    [SerializeField, Min(0f)] float momentGap = 5f;
    [Tooltip("Time scale and real seconds of slow motion for the lines meeting, a charge, and the final kill.")]
    [SerializeField] Vector2 contactSlowMotion = new Vector2(0.3f, 1.8f);
    [SerializeField] Vector2 chargeSlowMotion = new Vector2(0.25f, 1.6f);
    [SerializeField] Vector2 endSlowMotion = new Vector2(0.25f, 2.4f);
    [Tooltip("How fast slow motion eases in and out.")]
    [SerializeField, Min(0.1f)] float slowLerpSpeed = 6f;

    [Header("Sounds (all optional)")]
    [Tooltip("Its settings (mixer group, spatial blend) are copied to the voices the sounds play on.")]
    [SerializeField] AudioSource audioSource;
    [Tooltip("Sounds that can play at once; the oldest is cut off past this.")]
    [SerializeField, Min(1)] int voices = 16;
    [Tooltip("A melee blow lands.")]
    [SerializeField] BattleSound meleeHit = new BattleSound();
    [Tooltip("An archer shoots.")]
    [SerializeField] BattleSound arrowShot = new BattleSound();
    [Tooltip("An arrow hits.")]
    [SerializeField] BattleSound arrowHit = new BattleSound();
    [Tooltip("A unit dies.")]
    [SerializeField] BattleSound death = new BattleSound();
    // TODO: galloping hooves into a crash of bodies and shields would suit it better; no owned pack has hooves yet
    [Tooltip("A cavalry charge lands.")]
    [SerializeField] BattleSound charge = new BattleSound();
    [Tooltip("The two battle lines meet.")]
    [SerializeField] BattleSound contact = new BattleSound();
    [Tooltip("The battle ends.")]
    [SerializeField] BattleSound battleEnd = new BattleSound();

    sealed class Figure
    {
        /// <summary>Follows the unit smoothly; the camera watches this.</summary>
        public Transform root;
        /// <summary>The body. Lunges, squashes and falling over happen here, so they don't shake the camera.</summary>
        public Transform visual;
        public MMSpringScale spring;
        /// <summary>The figure's own baked materials (body, and mount), whose emission flashes when it's hit, and their resting emission.</summary>
        public readonly List<Material> flashMaterials = new List<Material>();
        public readonly List<float> flashRest = new List<float>();
        public readonly List<Color> flashTint = new List<Color>();
        public float flash;
        public int side;
        /// <summary>The last knock: its direction in the figure root's space, strength and sim time.</summary>
        public Vector3 knockDirection;
        public float knockStrength, knockTime = -1f;
        /// <summary>Plays the figure's clips, or null for a unit type without animation.</summary>
        public IFigureAnimation animation;
        /// <summary>Smoothed ground speed, which picks idle, walk or run.</summary>
        public float speed;
        public bool placed;
        public float seenAttackTime = -1f;
        public bool seenDeath;
        public bool landed;
        public float yaw;
        public float dustDebt;
        /// <summary>This rider's current charge has already been checked for a moment.</summary>
        public bool chargeSeen;
        /// <summary>A mounted figure: the mount's animation, the bone the rider sits on, and the rider's body.</summary>
        public IFigureAnimation mountAnimation;
        public Transform seat;
        public Transform rider;
        public SkinnedMeshRenderer mountFace;
        /// <summary>A baked mount's mesh, swapped for its dead-faced copy when it falls.</summary>
        public MeshFilter bakedMount;
        public Mesh bakedMountDead;
        /// <summary>The mount has fallen and the rider is on the ground beside it.</summary>
        public bool dismounted;
        /// <summary>The figure's weight in the camera group, easing towards what it's doing.</summary>
        public float cameraWeight = 1f;
    }

    BattleSim sim;
    Transform figureRoot;
    readonly List<Figure> figures = new List<Figure>();
    readonly List<Transform> arrows = new List<Transform>();
    float stepDebt;
    bool reported;
    ParticleSystem dust, hits;
    // per side taking the damage: [playerSide] the preset as it is, the other recoloured
    readonly DamageNumber[] hitTemplates = new DamageNumber[2], heavyTemplates = new DamageNumber[2];
    readonly List<Material> numberMaterials = new List<Material>();
    CinemachineImpulseSource jolts;
    /// <summary>Spine, head and arms: what an action moves while the figure's legs keep walking or running.</summary>
    AvatarMask upperBodyMask;
    float nextChargeJoltAt;
    /// <summary>What the moment camera follows.</summary>
    Transform focus;
    /// <summary>The moment follows the point between these two, or stays where it started when they're null.</summary>
    BattleSim.Unit focusUnit, focusOther;
    float momentUntil, nextMomentAt;
    bool contactMomentSeen;
    int chargeMomentsSeen;

    /// <summary>The battle being shown, or null before the first one.</summary>
    public BattleSim Sim => sim;

    /// <summary>How many battlefields the terrain root holds (its children), or 0.</summary>
    public int BattlefieldCount => terrainRoot != null ? terrainRoot.childCount : 0;

    /// <summary>Shows one battlefield (a child of the terrain root) and hides the others; battles are fought on the shown one.</summary>
    public void UseBattlefield(int index)
    {
        if (terrainRoot == null)
            return;
        for (int i = 0; i < terrainRoot.childCount; i++)
            terrainRoot.GetChild(i).gameObject.SetActive(i == index);
    }

    /// <summary>Whether battles started from now on skin their figures on the GPU (see the field's tooltip).</summary>
    public bool BakedFigures
    {
        get => bakedFigures;
        set => bakedFigures = value;
    }

    // Switches for BattleStress, which turns costs off one at a time in test builds; never saved.
    [NonSerialized] public bool stressNoNumbers, stressNoEffects;
    long simTime, eventTime, unitTime, otherTime;
    int timedFrames, timedSteps;

    /// <summary>
    /// What this view's own work cost per frame since the last call, in ms: the battle's steps, turning their events
    /// into effects, moving the figures, and the rest (arrows, moments). Starts counting again.
    /// </summary>
    public string TakeTimings()
    {
        double ms = 1000.0 / System.Diagnostics.Stopwatch.Frequency / Mathf.Max(1, timedFrames);
        string text = $"steps {(float)timedSteps / Mathf.Max(1, timedFrames):0.0}/frame, sim {simTime * ms:0.0} ms, " +
                      $"events {eventTime * ms:0.0}, figures {unitTime * ms:0.0}, other {otherTime * ms:0.0}";
        simTime = eventTime = unitTime = otherTime = 0;
        timedFrames = timedSteps = 0;
        return text;
    }

    /// <summary>For BattleStress: stops every figure's animation (it holds its pose) or starts it again.</summary>
    public void StressFreeze(bool freezeAnimation)
    {
        foreach (var figure in figures)
        {
            figure.animation?.SetPaused(freezeAnimation);
            figure.mountAnimation?.SetPaused(freezeAnimation);
        }
    }

    /// <summary>For BattleStress: every figure's root, the object its body, mount and props hang under.</summary>
    public List<Transform> StressFigureRoots()
    {
        var roots = new List<Transform>();
        foreach (var figure in figures)
            if (figure.root != null)
                roots.Add(figure.root);
        return roots;
    }

    /// <summary>The battle has ended: the winning side (0, 1) or <see cref="BattleSim.Draw"/>.</summary>
    public event Action<int> Finished;

    void Awake()
    {
        upperBodyMask = new AvatarMask { name = "Battle Upper Body" };
        for (var part = AvatarMaskBodyPart.Root; part < AvatarMaskBodyPart.LastBodyPart; part++)
            upperBodyMask.SetHumanoidBodyPartActive(part, part is AvatarMaskBodyPart.Body or AvatarMaskBodyPart.Head
                or AvatarMaskBodyPart.LeftArm or AvatarMaskBodyPart.RightArm or AvatarMaskBodyPart.LeftFingers
                or AvatarMaskBodyPart.RightFingers or AvatarMaskBodyPart.LeftHandIK or AvatarMaskBodyPart.RightHandIK);
        // jolts: one sharp push along the blow and back, felt the same everywhere, in real time so slow motion
        // and freeze frames don't drag them out (the cameras listen with a CinemachineImpulseListener)
        jolts = gameObject.AddComponent<CinemachineImpulseSource>();
        jolts.ImpulseDefinition.ImpulseChannel = 1;
        jolts.ImpulseDefinition.ImpulseShape = CinemachineImpulseDefinition.ImpulseShapes.Recoil;
        jolts.ImpulseDefinition.ImpulseType = CinemachineImpulseDefinition.ImpulseTypes.Uniform;
        jolts.ImpulseDefinition.ImpulseDuration = joltTime;
        CinemachineImpulseManager.Instance.IgnoreTimeScale = true;
        if (momentCamera != null)
            momentCamera.enabled = false;
        // freeze frames and slow motion. It reads the normal fixed and maximum delta times when it initialises, and
        // Begin resets the time scale from Start, so it has to be initialised before any Start runs: a reset sent to
        // an uninitialised manager sets both to zero (which Unity clamps to 0.0001 s, and the battle crawls).
        if (FindAnyObjectByType<MMTimeManager>() == null)
            gameObject.AddComponent<MMTimeManager>().Initialization();
        dust = MakeParticles("Dust", new Vector2(0.8f, 1.6f), new Vector2(0.5f, 1.8f), new Vector2(0.9f, 1.9f), -0.05f);
        hits = MakeParticles("Hits", new Vector2(0.3f, 0.6f), new Vector2(2f, 5f), new Vector2(0.18f, 0.35f), 1.2f);
        focus = new GameObject("Moment Focus").transform;
        focus.SetParent(transform, false);
        if (momentCamera != null)
            momentCamera.Follow = focus;
        // hidden copies of the presets to spawn from; under an inactive parent they never run themselves
        var templates = new GameObject("Damage Number Templates");
        templates.SetActive(false);
        templates.transform.SetParent(transform, false);
        numberTemplates = templates.transform;
        BuildNumberTemplates();
    }

    Transform numberTemplates;
    readonly Queue<float> hitNumberTimes = new Queue<float>();

    /// <summary>Makes the hidden copies numbers spawn from, from the presets and settings (again after changing them).</summary>
    void BuildNumberTemplates()
    {
        if (numberTemplates == null)
            return;
        for (int i = numberTemplates.childCount - 1; i >= 0; i--)
            Destroy(numberTemplates.GetChild(i).gameObject);
        foreach (var material in numberMaterials)
            Destroy(material);
        numberMaterials.Clear();
        for (int side = 0; side < 2; side++)
        {
            hitTemplates[side] = MakeNumberTemplate(hitNumber, numberTemplates, numberScale * hitNumberSize, "battle hits " + side + " ", false);
            heavyTemplates[side] = MakeNumberTemplate(heavyNumber != null ? heavyNumber : hitNumber, numberTemplates, numberScale * heavyNumberScale, "battle heavy hits " + side + " ", true);
            if (side != playerSide && keepPresetColours)
            {
                Recolour(hitTemplates[side]);
                Recolour(heavyTemplates[side]);
            }
        }
    }

    /// <summary>Gives a number template's text a copy of its font material in the "dealt" colours (damage to the enemy).</summary>
    void Recolour(DamageNumber template)
    {
        if (template == null)
            return;
        foreach (var text in template.GetComponentsInChildren<TMPro.TMP_Text>(true))
        {
            var source = text.fontSharedMaterial;
            if (source == null)
                continue;
            var material = new Material(source) { name = source.name + " (dealt)" };
            if (material.HasColor("_FaceColor")) material.SetColor("_FaceColor", dealtNumberFace);
            if (material.HasColor("_OutlineColor")) material.SetColor("_OutlineColor", dealtNumberOutline);
            numberMaterials.Add(material);
            text.fontSharedMaterial = material;
        }
    }

    /// <param name="group">Numbers only merge with numbers of the same group on the same unit.</param>
    DamageNumber MakeNumberTemplate(DamageNumber preset, Transform parent, float scale, string group, bool heavy)
    {
        if (preset == null)
            return null;
        var template = Instantiate(preset, parent);
        template.name = preset.name + " (battle)";
        template.transform.localScale = preset.transform.localScale * scale;
        // the camera sits 30 to 60 m away and zooms in for moments, so keep numbers one size on screen
        // (its size is distance / base distance times a factor running from close scale to far scale; 1 and 1 keeps it plain)
        template.consistentScreenSize = true;
        template.distanceScalingSettings.baseDistance = numberBaseDistance;
        template.distanceScalingSettings.closeDistance = 0f;
        template.distanceScalingSettings.farDistance = 1000f;
        template.distanceScalingSettings.closeScale = 1f;
        template.distanceScalingSettings.farScale = 1f;
        if (!heavy)
        {
            // short, and flung out round the fight: the lifetime is counted before the fade out
            template.durationFadeIn = Mathf.Min(template.durationFadeIn, 0.08f);
            template.durationFadeOut = Mathf.Min(template.durationFadeOut, 0.2f);
            template.lifetime = Mathf.Max(0.05f, hitNumberLifetime - template.durationFadeOut);
            template.enableLerp = true;
            template.lerpSettings.minX = hitSpreadSideways.x;
            template.lerpSettings.maxX = hitSpreadSideways.y;
            template.lerpSettings.randomFlip = true;
            template.lerpSettings.minY = hitSpreadUp.x;
            template.lerpSettings.maxY = hitSpreadUp.y;
            template.lerpSettings.speed = Mathf.Max(template.lerpSettings.speed, 8f);
        }
        else if (numberLifetime > 0f)
            template.lifetime = numberLifetime;
        int most = heavy ? maxNumbers : maxHitNumbers;
        bool merging = heavy ? numberMerging : hitNumberMerging;
        // slow motion slows them too
        template.unscaledTime = false;
        template.enablePooling = true;
        template.poolSize = most;
        // the oldest fade out early when a big melee would put more than this on screen
        template.limitActiveInstances = true;
        template.maxActiveInstances = most;
        // damage in an area adds up: a new hit within Merge Radius of a number already up flies into it, and that
        // number adds it, swells and stays up a little longer. The oldest number in reach absorbs. Numbers don't
        // follow their unit, since following would put each unit's numbers in a group of their own.
        template.spamGroup = group;
        template.enableCombination = merging;
        template.combinationSettings.method = DamageNumbersPro.CombinationMethod.ABSORB_NEW;
        template.combinationSettings.maxDistance = mergeRadius;
        template.combinationSettings.spawnDelay = 0.08f;
        template.combinationSettings.absorbDuration = mergeTime;
        template.combinationSettings.absorberScaleFactor = mergeBump;
        template.combinationSettings.bonusLifetime = mergeLinger;
        template.combinationSettings.moveToAbsorber = true;
        template.combinationSettings.teleportToAbsorber = false;
        // and the bigger the total, the bigger it's drawn
        template.enableScaleByNumber = merging;
        template.scaleByNumberSettings.fromNumber = 1f;
        template.scaleByNumberSettings.toNumber = numberGrowUntil;
        template.scaleByNumberSettings.fromScale = 1f;
        template.scaleByNumberSettings.toScale = numberGrowth;
        // every number rebuilds its mesh this often; the preset's 0.0125 s cost about 7 ms a frame for 35 numbers
        template.updateDelay = numberUpdateDelay;
        // the preset's own colour gradient would override the colours set per number
        if (!keepPresetColours)
            foreach (var text in template.GetComponentsInChildren<TMPro.TMP_Text>(true))
                text.enableVertexGradient = false;
        // numbers casting shadows added a shadow pass draw for every one of them
        foreach (var renderer in template.GetComponentsInChildren<Renderer>(true))
        {
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
        return template;
    }

    void ShowNumber(BattleSim.Unit unit, float damage, bool heavy)
    {
        var template = unit == null ? null : heavy ? heavyTemplates[unit.side & 1] : hitTemplates[unit.side & 1];
        // with armies of a hundred, a number for every blow piled into totals of 400 over the clash
        if (template == null || unit == null || unit.id >= figures.Count || stressNoNumbers || (!heavy && !everyHitNumber))
            return;
        var figure = figures[unit.id];
        if (figure.root == null)
            return;
        if (!heavy)
        {
            // Damage Numbers Pro's own cap only fades the oldest once there are too many, and a big clash lands dozens
            // of blows at once: a hit only gets a number while fewer than Max Hit Numbers went up in its lifetime
            float now = Time.time;
            while (hitNumberTimes.Count > 0 && now - hitNumberTimes.Peek() > hitNumberLifetime)
                hitNumberTimes.Dequeue();
            if (hitNumberTimes.Count >= maxHitNumbers)
                return;
            hitNumberTimes.Enqueue(now);
        }
        var number = template.Spawn(figure.root.position + Vector3.up * numberHeight, Mathf.Max(1, Mathf.RoundToInt(damage)));
        // with the preset's own colours, a charge or blow from behind stands out by its size alone
        if (keepPresetColours)
            return;
        if (heavy)
            number.SetColor(heavyNumberColour);
        else
            number.SetColor(new Color(hitNumberColour.r, hitNumberColour.g, hitNumberColour.b, hitNumberAlpha));
    }

    void Start()
    {
        if (startOnPlay)
            Begin();
    }

    void Update()
    {
        var keyboard = Keyboard.current;
        if (enterRestarts && keyboard != null && !GameInput.Blocked
            && (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame))
            Begin();
        if (sim == null)
            return;

        stepDebt += Time.deltaTime * speed;
        // cap the catch-up so one long frame can't freeze the game
        int steps = Mathf.Min(Mathf.FloorToInt(stepDebt / BattleSim.Step), 50);
        stepDebt = Mathf.Min(stepDebt - steps * BattleSim.Step, BattleSim.Step);
        timedFrames++;
        timedSteps += steps;
        for (int i = 0; i < steps; i++)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            sim.Tick();
            long ticked = System.Diagnostics.Stopwatch.GetTimestamp();
            ShowEvents();
            simTime += ticked - start;
            eventTime += System.Diagnostics.Stopwatch.GetTimestamp() - ticked;
        }

        long shown = System.Diagnostics.Stopwatch.GetTimestamp();
        ShowUnits();
        long unitsShown = System.Diagnostics.Stopwatch.GetTimestamp();
        ShowArrows();
        WatchForMoments();
        ShowMoment();
        unitTime += unitsShown - shown;
        otherTime += System.Diagnostics.Stopwatch.GetTimestamp() - unitsShown;

        if (sim.Winner != BattleSim.Running && !reported)
        {
            reported = true;
            Debug.Log("[Battle] " + sim.Describe());
            Play(battleEnd);
            Finished?.Invoke(sim.Winner);
        }
    }

    /// <summary>Starts a battle between these armies (side A is the player's, side B the enemy's).</summary>
    public void Begin(IList<ArmyEntry> a, IList<ArmyEntry> b) => Begin(a, b, armyBHolds);

    /// <summary>As <see cref="Begin(IList{ArmyEntry}, IList{ArmyEntry})"/>, choosing whether side B holds its ground
    /// in this battle only.</summary>
    public void Begin(IList<ArmyEntry> a, IList<ArmyEntry> b, bool bHolds)
    {
        armyA = new List<ArmyEntry>(a);
        armyB = new List<ArmyEntry>(b);
        bool holds = armyBHolds;
        armyBHolds = bHolds;
        Begin();
        armyBHolds = holds;
    }

    /// <summary>The living units of a side, counted by type.</summary>
    public List<ArmyEntry> Survivors(int side)
    {
        var counts = new List<ArmyEntry>();
        if (sim == null)
            return counts;
        foreach (var unit in sim.units)
        {
            if (unit.side != side || !unit.Alive)
                continue;
            int i = counts.FindIndex(e => e.type == unit.type);
            if (i < 0) counts.Add(new ArmyEntry(unit.type, 1));
            else counts[i] = new ArmyEntry(unit.type, counts[i].count + 1);
        }
        return counts;
    }

    /// <summary>Takes every figure and arrow off the field and stops the battle.</summary>
    public void Clear()
    {
        DisposeAnimations();
        if (figureRoot != null)
            Destroy(figureRoot.gameObject);
        figureRoot = null;
        figures.Clear();
        arrows.Clear();
        if (cameraGroup != null)
            cameraGroup.Targets.Clear();
        if (momentCamera != null)
            momentCamera.enabled = false;
        if (dust != null) dust.Clear();
        if (hits != null) hits.Clear();
        MMTimeScaleEvent.Trigger(MMTimeScaleMethods.Reset, 1f, 0f, false, 0f, false);
        sim = null;
    }

    /// <summary>Clears the field and starts a new battle with the armies set in the Inspector.</summary>
    public void Begin()
    {
        // called in Edit mode, it built a whole army into the scene, which then got saved with it
        if (!Application.isPlaying)
        {
            Debug.LogWarning("BattleView.Begin only runs in Play mode.", this);
            return;
        }
        if (spawnA == null || spawnB == null)
        {
            Debug.LogError("BattleView needs both spawn points set.", this);
            return;
        }
        DisposeAnimations();
        if (figureRoot != null)
            Destroy(figureRoot.gameObject);
        figureRoot = new GameObject("Figures").transform;
        figureRoot.SetParent(transform, false);
        figures.Clear();
        arrows.Clear();
        if (cameraGroup != null)
            cameraGroup.Targets.Clear();
        stepDebt = 0f;
        reported = false;
        momentUntil = nextMomentAt = nextChargeJoltAt = 0f;
        focusUnit = focusOther = null;
        contactMomentSeen = false;
        chargeMomentsSeen = 0;
        if (momentCamera != null)
            momentCamera.enabled = false;
        MMTimeScaleEvent.Trigger(MMTimeScaleMethods.Reset, 1f, 0f, false, 0f, false);
        if (dust != null) dust.Clear();
        if (hits != null) hits.Clear();

        int battleSeed = seed != 0 ? seed : UnityEngine.Random.Range(1, int.MaxValue);
        var zones = TerrainZones();
        var land = ground != null && ground.isActiveAndEnabled ? ground
            : terrainRoot != null ? terrainRoot.GetComponentInChildren<Terrain>(false) : null;
        System.Func<Vector2, float> heightAt = null;
        if (land != null)
            heightAt = point => land.SampleHeight(transform.TransformPoint(new Vector3(point.x, 0f, point.y))) + land.transform.position.y - transform.position.y;
        else if (ground == null && terrainRoot == null && Terrain.activeTerrains.Length > 0)
            // on the map: whichever of its terrain tiles is under the point
            heightAt = point => GroundHeight(transform.TransformPoint(new Vector3(point.x, 0f, point.y))) - transform.position.y;
        sim = new BattleSim(armyA, armyB, Zone(spawnA), Zone(spawnB), FieldBounds(), battleSeed, simSettings, zones, armyAHolds, armyBHolds, heightAt);
        Debug.Log("[Battle] started with seed " + battleSeed + ", " + sim.units.Count + " units, " + zones.Count + " terrain zones");
        foreach (var unit in sim.units)
        {
            var figure = MakeFigure(unit);
            figures.Add(figure);
        }
        ShowUnits();
        // added once the figures are in place, so the camera doesn't start from a pile at the origin
        if (cameraGroup != null)
        {
            foreach (var figure in figures)
                cameraGroup.AddMember(figure.root, 1f, cameraUnitRadius);
        }
    }

    /// <summary>The height of the active terrain tile under a world point, or the view's own height off every tile.</summary>
    float GroundHeight(Vector3 world)
    {
        foreach (var tile in Terrain.activeTerrains)
        {
            var corner = tile.transform.position;
            var size = tile.terrainData.size;
            if (world.x >= corner.x && world.x <= corner.x + size.x && world.z >= corner.z && world.z <= corner.z + size.z)
                return tile.SampleHeight(world) + corner.y;
        }
        return transform.position.y;
    }

    Rect Zone(Transform centre)
    {
        var local = transform.InverseTransformPoint(centre.position);
        return new Rect(local.x - spawnSize.x * 0.5f, local.z - spawnSize.y * 0.5f, spawnSize.x, spawnSize.y);
    }

    List<BattleSim.Zone> TerrainZones()
    {
        var found = terrainRoot != null
            ? terrainRoot.GetComponentsInChildren<TerrainZone>(false)
            : FindObjectsByType<TerrainZone>(FindObjectsSortMode.None);
        var zones = new List<BattleSim.Zone>();
        foreach (var zone in found)
        {
            if (!zone.isActiveAndEnabled || zone.Terrain == null)
                continue;
            var local = transform.InverseTransformPoint(zone.transform.position);
            zones.Add(new BattleSim.Zone { centre = new Vector2(local.x, local.z), radii = zone.Radii, terrain = zone.Terrain });
        }
        return zones;
    }

    Rect FieldBounds() => new Rect(-fieldSize.x * 0.5f, -fieldSize.y * 0.5f, fieldSize.x, fieldSize.y);

    Figure MakeFigure(BattleSim.Unit unit)
    {
        var root = new GameObject(unit.type.name + " " + unit.id).transform;
        root.SetParent(figureRoot, false);
        var visual = new GameObject("Visual").transform;
        visual.SetParent(root, false);
        var figure = new Figure { root = root, visual = visual, side = unit.side, yaw = Mathf.Atan2(unit.facing.x, unit.facing.y) * Mathf.Rad2Deg };
        var outfit = unit.side == 0 ? outfitA : outfitB;

        var bakedBody = bakedFigures && unit.type.Animated ? unit.type.baked : null;
        if (bakedBody != null && Usable(bakedBody, unit.type, Clips(unit.type)))
        {
            // skinned on the GPU: one mesh with the props merged in, and this figure's own copy of the material
            var type = unit.type;
            var body = BakedBody(bakedBody, outfit != null ? outfit : outfitSource, visual, type.visualScale, type.name);
            AddFlash(figure, body.material);
            figure.animation = new BakedFigureAnimation(bakedBody, body.material, type.idleClip, type.walkClip, type.runClip,
                type.walkClipSpeed, type.runClipSpeed, Random.value, upperBodyMask != null);
            if (type.mount != null && type.mount.prefab != null)
                Mount(figure, type.mount, body.renderer.transform);
        }
        else if (unit.type.visualPrefab != null)
        {
            var body = Instantiate(unit.type.visualPrefab, visual);
            body.transform.localPosition = Vector3.zero;
            body.transform.localRotation = Quaternion.identity;
            body.transform.localScale = Vector3.one * unit.type.visualScale;
            var animators = body.GetComponentsInChildren<Animator>();
            var type = unit.type;
            if (type.Animated && animators.Length > 0)
            {
                // the sim moves the figure, so the clips play in place
                animators[0].enabled = true;
                animators[0].applyRootMotion = false;
                animators[0].cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                figure.animation = new FigureAnimation(animators[0], type.idleClip, type.walkClip, type.runClip,
                    type.walkClipSpeed, type.runClipSpeed, Random.value, upperBodyMask);
            }
            else
                // unanimated figures stay in their bind pose, and their Animators would only cost time
                foreach (var animator in animators)
                    animator.enabled = false;
            foreach (var collider in body.GetComponentsInChildren<Collider>())
                collider.enabled = false;
            if (unit.type.weaponPrefab != null)
                Attach(body.transform, unit.type.weaponPrefab, weaponBone, weaponPosition, weaponRotation);
            foreach (var attachment in unit.type.attachments)
                Attach(body.transform, attachment.prefab, attachment.bone, attachment.position, attachment.rotation);
            if (unit.type.mount != null && unit.type.mount.prefab != null)
                Mount(figure, unit.type.mount, body.transform);
        }

        // dressed in the side's colour (a baked body already is)
        if (outfitSource != null && outfit != null)
            foreach (var renderer in visual.GetComponentsInChildren<Renderer>(true))
            {
                var materials = renderer.sharedMaterials;
                bool changed = false;
                for (int m = 0; m < materials.Length; m++)
                    if (materials[m] == outfitSource)
                    {
                        materials[m] = outfit;
                        changed = true;
                    }
                if (changed)
                    renderer.sharedMaterials = materials;
            }

        figure.spring = visual.gameObject.AddComponent<MMSpringScale>();
        figure.spring.Target = visual;
        return figure;
    }

    /// <summary>Puts a mount under the figure and the rider on its back.</summary>
    void Mount(Figure figure, MountType mount, Transform rider)
    {
        if (bakedFigures && mount.Animated && mount.baked != null && Usable(mount.baked, mount, Clips(mount)))
        {
            // skinned on the GPU; the seat is an empty that follows the baked seat bone
            var horse = BakedBody(mount.baked, mount.coat, figure.visual, mount.scale, mount.name);
            AddFlash(figure, horse.material);
            figure.bakedMount = horse.filter;
            figure.bakedMountDead = mount.baked.deadMesh;
            var seat = new GameObject("Seat").transform;
            seat.SetParent(horse.renderer.transform, false);
            figure.seat = seat;
            figure.rider = rider;
            figure.mountAnimation = new BakedFigureAnimation(mount.baked, horse.material, mount.idleClip, mount.walkClip,
                mount.runClip, mount.walkClipSpeed, mount.runClipSpeed, Random.value, false, seat);
            if (figure.animation != null)
                figure.animation.Mounted = true;
            SeatRider(figure, mount);
            return;
        }
        var animal = Instantiate(mount.prefab, figure.visual);
        animal.transform.localPosition = Vector3.zero;
        animal.transform.localRotation = Quaternion.identity;
        animal.transform.localScale = Vector3.one * mount.scale;
        foreach (var collider in animal.GetComponentsInChildren<Collider>())
            collider.enabled = false;
        if (mount.coat != null)
            foreach (var renderer in animal.GetComponentsInChildren<Renderer>())
            {
                var materials = renderer.sharedMaterials;
                for (int m = 0; m < materials.Length; m++)
                    materials[m] = mount.coat;
                renderer.sharedMaterials = materials;
            }
        figure.mountFace = animal.GetComponentInChildren<SkinnedMeshRenderer>();
        figure.seat = FindDeep(animal.transform, mount.seatBone);
        figure.rider = rider;
        var animator = animal.GetComponentInChildren<Animator>();
        if (animator != null)
        {
            // the graph drives it, not the pack's controller
            animator.runtimeAnimatorController = null;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            if (mount.Animated)
                figure.mountAnimation = new FigureAnimation(animator, mount.idleClip, mount.walkClip, mount.runClip,
                    mount.walkClipSpeed, mount.runClipSpeed, Random.value, null);
            else
                animator.enabled = false;
        }
        if (figure.animation != null)
            figure.animation.Mounted = true;
        SeatRider(figure, mount);
    }

    /// <summary>
    /// A body skinned on the GPU: the baked mesh on a plain MeshRenderer, with its own copy of the Baked Figure
    /// material wearing the look's texture, colour and finish (a side's outfit, or a mount's coat).
    /// </summary>
    static (MeshFilter filter, MeshRenderer renderer, Material material) BakedBody(BakedFigure baked, Material look,
        Transform parent, float scale, string label)
    {
        var body = new GameObject(label + " (baked)");
        body.transform.SetParent(parent, false);
        body.transform.localScale = Vector3.one * scale;
        var filter = body.AddComponent<MeshFilter>();
        filter.sharedMesh = baked.mesh;
        var renderer = body.AddComponent<MeshRenderer>();
        var material = new Material(baked.material) { name = baked.material.name + " (" + label + ")" };
        Wear(look, material);
        renderer.sharedMaterial = material;
        return (filter, renderer, material);
    }

    /// <summary>Every clip a unit type's figure can be asked to play.</summary>
    static IEnumerable<AnimationClip> Clips(UnitType type)
    {
        yield return type.idleClip;
        yield return type.walkClip;
        yield return type.runClip;
        yield return type.shootClip;
        foreach (var clip in type.attackClips) yield return clip;
        foreach (var clip in type.hitClips) yield return clip;
        foreach (var clip in type.knockbackClips) yield return clip;
        foreach (var clip in type.deathClips) yield return clip;
    }

    static IEnumerable<AnimationClip> Clips(MountType mount)
    {
        yield return mount.idleClip;
        yield return mount.walkClip;
        yield return mount.runClip;
        yield return mount.hitClip;
        yield return mount.chargeClip;
        yield return mount.deathClip;
    }

    readonly HashSet<UnityEngine.Object> staleBakes = new HashSet<UnityEngine.Object>();

    /// <summary>Whether a bake has everything its owner plays; says so once per type when it doesn't (re-bake it).</summary>
    bool Usable(BakedFigure baked, UnityEngine.Object owner, IEnumerable<AnimationClip> clips)
    {
        if (baked.Covers(clips))
            return true;
        if (staleBakes.Add(owner))
            Debug.LogWarning($"{owner.name}'s bake is missing a clip or its texture, so its figures are skinned on the CPU: run Tools > Battle > Bake Figures.", owner);
        return false;
    }

    static readonly string[] AlbedoNames ={ "_BaseMap", "_Albedo_Map", "_MainTex", "_BaseColorMap", "_Albedo" };
    static readonly string[] TintNames = { "_BaseColor", "_Color" };

    /// <summary>Copies a material's albedo texture, tint, smoothness, metallic and emission onto a Baked Figure material.</summary>
    static void Wear(Material look, Material material)
    {
        if (look == null)
            return;
        Texture albedo = null;
        foreach (var name in AlbedoNames)
            if (look.HasTexture(name) && look.GetTexture(name) != null)
            {
                albedo = look.GetTexture(name);
                break;
            }
        if (albedo == null)
            foreach (var name in look.GetTexturePropertyNames())
            {
                var texture = look.GetTexture(name);
                string lower = name.ToLowerInvariant();
                if (texture != null && !lower.Contains("normal") && !lower.Contains("bump") && !lower.Contains("emission") && !lower.Contains("mask"))
                {
                    albedo = texture;
                    break;
                }
            }
        if (albedo != null)
            material.SetTexture("_BaseMap", albedo);
        foreach (var name in TintNames)
            if (look.HasColor(name))
            {
                material.SetColor("_BaseColor", look.GetColor(name));
                break;
            }
        if (look.HasFloat("_Smoothness"))
            material.SetFloat("_Smoothness", look.GetFloat("_Smoothness"));
        if (look.HasFloat("_Metallic"))
            material.SetFloat("_Metallic", look.GetFloat("_Metallic"));
        // the Quirky Series SoftSurface shader adds its colour (texture × tint) as emission at this strength
        if (look.HasFloat("_Emission"))
            material.SetFloat("_Emission", look.GetFloat("_Emission"));
    }

    /// <summary>Keeps the rider on the mount's back as the mount's stride lifts and drops it.</summary>
    void SeatRider(Figure figure, MountType mount)
    {
        if (figure.seat == null || figure.rider == null || figure.dismounted)
            return;
        figure.rider.position = figure.seat.position + figure.visual.rotation * mount.riderOffset;
        figure.rider.rotation = figure.visual.rotation;
    }

    void LateUpdate()
    {
        if (sim == null)
            return;
        // after the animation pass, so the seat bone is where this frame's stride put it
        for (int i = 0; i < figures.Count && i < sim.units.Count; i++)
            if (figures[i].root != null && figures[i].seat != null)
                SeatRider(figures[i], sim.units[i].type.mount);
    }

    /// <summary>Parents a prop to a bone of the body, with its colliders off.</summary>
    static void Attach(Transform body, GameObject prefab, string bone, Vector3 position, Vector3 rotation)
    {
        if (prefab == null)
            return;
        var holder = FindDeep(body, bone);
        if (holder == null)
        {
            Debug.LogWarning("No bone called " + bone + " on " + body.name + " for " + prefab.name + ".", body);
            return;
        }
        var prop = Instantiate(prefab, holder);
        prop.transform.localPosition = position;
        prop.transform.localRotation = Quaternion.Euler(rotation);
        foreach (var collider in prop.GetComponentsInChildren<Collider>())
            collider.enabled = false;
    }

    static Transform FindDeep(Transform parent, string childName)
    {
        if (parent.name == childName)
            return parent;
        for (int i = 0; i < parent.childCount; i++)
        {
            var found = FindDeep(parent.GetChild(i), childName);
            if (found != null)
                return found;
        }
        return null;
    }

    void ShowUnits()
    {
        var action = ActionCentre();
        for (int i = 0; i < figures.Count; i++)
        {
            var figure = figures[i];
            if (figure.root == null)
                continue;
            var unit = sim.units[i];

            if (!unit.Alive)
            {
                bool dyingAnimated = figure.animation != null && unit.type.deathClips.Length > 0;
                if (!figure.seenDeath)
                {
                    figure.seenDeath = true;
                    Play(death);
                    if (dyingAnimated)
                        figure.animation.Play(Pick(unit.type.deathClips), 0.15f, 0f, true);
                    if (figure.seat != null)
                        Unseat(figure, unit.type.mount);
                }
                figure.animation?.Update(Time.deltaTime, 0f);
                figure.mountAnimation?.Update(Time.deltaTime, 0f);
                // the killing blow's flash fades as the body falls
                ShowFlash(figure);
                float dead = sim.Time - unit.diedTime;
                SetCameraWeight(figure.root, figure.cameraWeight * (1f - dead / cameraForgetTime));
                if (dead > Mathf.Max(fallTime + corpseTime, cameraForgetTime))
                {
                    figure.animation?.Dispose();
                    figure.animation = null;
                    figure.mountAnimation?.Dispose();
                    figure.mountAnimation = null;
                    Destroy(figure.root.gameObject);
                    figure.root = null;
                    continue;
                }
                float fall = Mathf.Clamp01(dead / (dyingAnimated ? deathLandTime : fallTime));
                if (fall >= 1f && !figure.landed)
                {
                    figure.landed = true;
                    Emit(dust, figure.root.position + figure.root.forward * -0.6f, dustColour, 6);
                }
                figure.visual.localPosition = Vector3.zero;
                // without a death clip the figure just tips over
                figure.visual.localRotation = dyingAnimated ? Quaternion.identity : Quaternion.Euler(-90f * fall * fall, 0f, 0f);
                figure.visual.gameObject.SetActive(dead <= fallTime + corpseTime);
                continue;
            }

            if (unit.lastAttackTime != figure.seenAttackTime)
            {
                figure.seenAttackTime = unit.lastAttackTime;
                if (unit.lastAttackRanged)
                    Play(arrowShot);
                if (figure.animation != null)
                {
                    var type = unit.type;
                    // a blow fits inside the time until the next one
                    var clip = unit.lastAttackRanged ? type.shootClip : Pick(type.attackClips);
                    float interval = unit.lastAttackRanged ? type.rangedInterval : type.meleeInterval;
                    if (clip != null)
                        figure.animation.Play(clip, 0.12f, Mathf.Min(clip.length, interval * 0.95f));
                }
            }

            float targetYaw = Mathf.Atan2(unit.facing.x, unit.facing.y) * Mathf.Rad2Deg;
            figure.yaw = Mathf.MoveTowardsAngle(figure.yaw, targetYaw, turnSpeed * Time.deltaTime);
            var position = new Vector3(unit.position.x, sim.HeightAt(unit.position), unit.position.y);
            var before = figure.root.localPosition;
            bool wasPlaced = figure.placed;
            figure.root.localPosition = figure.placed
                ? Vector3.Lerp(figure.root.localPosition, position, 1f - Mathf.Exp(-followSharpness * Time.deltaTime))
                : position;
            figure.placed = true;
            figure.root.localRotation = Quaternion.Euler(0f, figure.yaw, 0f);
            FrameFigure(figure, unit, action);

            // idle, walk or run by how fast the figure is actually going
            if (figure.animation != null && Time.deltaTime > 0f)
            {
                var moved = figure.root.localPosition - before;
                moved.y = 0f;
                float measured = wasPlaced ? moved.magnitude / Time.deltaTime : 0f;
                figure.speed = Mathf.Lerp(figure.speed, measured, 1f - Mathf.Exp(-speedSmoothing * Time.deltaTime));
                figure.animation.Update(Time.deltaTime, figure.speed);
                figure.mountAnimation?.Update(Time.deltaTime, figure.speed);
            }

            // riders kick up dust
            if (unit.type.IsCavalry && Time.deltaTime > 0f)
            {
                float moving = (figure.root.localPosition - before).magnitude / Time.deltaTime;
                if (moving > unit.type.speed * 0.5f)
                {
                    figure.dustDebt += cavalryDust * Time.deltaTime;
                    int puffs = Mathf.FloorToInt(figure.dustDebt);
                    figure.dustDebt -= puffs;
                    if (puffs > 0)
                        Emit(dust, figure.root.position - figure.root.forward * 0.5f, dustColour, puffs);
                }
            }

            // an unanimated figure jabs forward instead of swinging
            float lunge = 0f;
            if (figure.animation == null && unit.lastAttackTime >= 0f && !unit.lastAttackRanged)
            {
                float since = (sim.Time - unit.lastAttackTime) / lungeTime;
                if (since < 1f)
                    lunge = Mathf.Sin(since * Mathf.PI) * lungeDistance;
            }
            figure.visual.localPosition = new Vector3(0f, 0f, lunge) + KnockOffset(figure);
            ShowFlash(figure);
        }
    }

    /// <summary>Shows what happened in the last sim step: shakes, squashes, dust and the big moments.</summary>
    void ShowEvents()
    {
        foreach (var e in sim.events)
        {
            var at = World(e.position, 0.9f);
            switch (e.kind)
            {
                case BattleSim.EventKind.Contact:
                    // the first blow between the lines: a thud down into the ground
                    Jolt(Vector3.down * contactJolt);
                    Play(contact);
                    // usually the moment started as the lines closed; this catches lines that met some other way
                    if (!contactMomentSeen)
                    {
                        contactMomentSeen = true;
                        Moment(at, contactSlowMotion);
                    }
                    break;
                case BattleSim.EventKind.Charge:
                {
                    bool showing = Time.unscaledTime < momentUntil && (focusUnit == e.unit || focusOther == e.other);
                    var along = transform.TransformDirection(new Vector3(e.position.x - e.unit.position.x, 0f, e.position.y - e.unit.position.y)).normalized;
                    // pushed the way the riders were going; bigger for the charge a moment is showing
                    if (showing || (Time.unscaledTime >= nextChargeJoltAt && OnScreen(at)))
                    {
                        nextChargeJoltAt = Time.unscaledTime + chargeJoltGap;
                        Jolt((along + Vector3.down * 0.4f) * chargeJolt * (showing ? 1.6f : 1f));
                    }
                    Play(charge);
                    // the mount puts its weight into it
                    if (e.unit.id < figures.Count && figures[e.unit.id].mountAnimation != null && e.unit.type.mount.chargeClip != null)
                        figures[e.unit.id].mountAnimation.Play(e.unit.type.mount.chargeClip, 0.06f);
                    Squash(e.other, 3f);
                    Flinch(e.other, true);
                    Strike(e.other, e.unit, hitStrengths.z);
                    ShowNumber(e.other, e.damage, true);
                    Emit(dust, World(e.position, 0.2f), dustColour, 14);
                    Emit(hits, at, hitColour, 8);
                    // a freeze goes on top of the moment's slow motion
                    if (showing && chargeFreeze > 0f)
                        MMFreezeFrameEvent.Trigger(chargeFreeze, 0f);
                    break;
                }
                case BattleSim.EventKind.BracedCharge:
                    Play(meleeHit);
                    Squash(e.unit, 2f);
                    Strike(e.unit, e.other, hitStrengths.w);
                    ShowNumber(e.other, e.damage, false);
                    Emit(hits, at, sparkColour, 10);
                    break;
                case BattleSim.EventKind.Hit:
                    Play(meleeHit);
                    Squash(e.other, e.rear ? 1.6f : 1f);
                    Flinch(e.other, false);
                    Strike(e.other, e.unit, e.rear ? hitStrengths.x : 1f);
                    // a blow from behind is big and gold
                    ShowNumber(e.other, e.damage, e.rear);
                    Emit(hits, at, hitColour, e.rear ? 6 : 3);
                    break;
                case BattleSim.EventKind.ArrowHit:
                    Play(arrowHit);
                    Squash(e.other, 0.6f);
                    Flinch(e.other, false);
                    Strike(e.other, e.unit, hitStrengths.y);
                    ShowNumber(e.other, e.damage, false);
                    Emit(hits, at, hitColour, 2);
                    break;
                case BattleSim.EventKind.ArrowMiss:
                    Emit(dust, World(e.position, 0.05f), dustColour, 2);
                    break;
                case BattleSim.EventKind.End:
                    // the last one falls, slowly, close up
                    Jolt(Vector3.down * endJolt);
                    Moment(World(e.position, 0f), endSlowMotion, null, null, true);
                    break;
            }
        }
    }

    Vector3 World(Vector2 point, float lift) => transform.TransformPoint(new Vector3(point.x, sim.HeightAt(point) + lift, point.y));

    /// <summary>Plays a hit reaction, unless the figure is busy with another action; a charge's knockback always plays.</summary>
    void Flinch(BattleSim.Unit unit, bool knockback)
    {
        if (unit == null || !unit.Alive || unit.id >= figures.Count)
            return;
        // a mount shies at the blow too
        var mount = figures[unit.id].mountAnimation;
        if (mount != null && mount.Action == null && unit.type.mount.hitClip != null)
            mount.Play(unit.type.mount.hitClip, 0.08f);
        var animation = figures[unit.id].animation;
        if (animation == null || (!knockback && animation.Action != null))
            return;
        var clips = knockback && unit.type.knockbackClips.Length > 0 ? unit.type.knockbackClips : unit.type.hitClips;
        var clip = Pick(clips);
        if (clip != null)
            // a knockback staggers the whole body back, as the charge shoves the unit; a flinch is upper body while moving
            animation.Play(clip, knockback ? 0.08f : 0.12f, knockback ? Mathf.Min(clip.length, simSettings.chargeStagger + 0.3f) : 0f, false, knockback);
    }

    /// <summary>The mount falls, with its dead face on, and the rider drops to the ground beside it.</summary>
    void Unseat(Figure figure, MountType mount)
    {
        figure.dismounted = true;
        if (figure.mountAnimation != null && mount.deathClip != null)
            figure.mountAnimation.Play(mount.deathClip, 0.1f, 0f, true);
        if (figure.mountFace != null && !string.IsNullOrEmpty(mount.deadFace))
        {
            int shape = figure.mountFace.sharedMesh.GetBlendShapeIndex(mount.deadFace);
            if (shape >= 0)
                figure.mountFace.SetBlendShapeWeight(shape, 100f);
        }
        if (figure.bakedMount != null && figure.bakedMountDead != null)
            figure.bakedMount.sharedMesh = figure.bakedMountDead;
        if (figure.rider != null)
        {
            figure.rider.localPosition = new Vector3(mount.fallClear, 0f, 0f);
            figure.rider.localRotation = Quaternion.identity;
        }
    }

    static AnimationClip Pick(AnimationClip[] clips) => clips != null && clips.Length > 0 ? clips[Random.Range(0, clips.Length)] : null;

    void DisposeAnimations()
    {
        foreach (var figure in figures)
        {
            figure.animation?.Dispose();
            figure.animation = null;
            figure.mountAnimation?.Dispose();
            figure.mountAnimation = null;
        }
    }

    void OnDestroy()
    {
        DisposeAnimations();
        if (upperBodyMask != null)
            Destroy(upperBodyMask);
        foreach (var material in numberMaterials)
            Destroy(material);
    }

    static void AddFlash(Figure figure, Material material)
    {
        if (material == null || !material.HasFloat(EmissionId))
            return;
        figure.flashMaterials.Add(material);
        figure.flashRest.Add(material.GetFloat(EmissionId));
        figure.flashTint.Add(material.HasColor(TintId) ? material.GetColor(TintId) : Color.white);
    }

    static readonly int EmissionId = Shader.PropertyToID("_Emission");
    static readonly int TintId = Shader.PropertyToID("_BaseColor");

    /// <summary>
    /// A blow lands on a unit: its body flashes (emission, as Feel's Barbarians demo springs it) and is knocked a
    /// little along the blow, then eases back. Strength 1 is a normal hit.
    /// </summary>
    void Strike(BattleSim.Unit target, BattleSim.Unit from, float strength)
    {
        if (target == null || target.id >= figures.Count || from == null)
            return;
        var figure = figures[target.id];
        if (figure.root == null)
            return;
        figure.flash = Mathf.Max(figure.flash, strength);
        var along = target.position - from.position;
        if (along.sqrMagnitude < 0.0001f || !target.Alive)
            return;
        var world = transform.TransformDirection(new Vector3(along.x, 0f, along.y).normalized);
        figure.knockDirection = figure.root.InverseTransformDirection(world);
        figure.knockStrength = strength;
        figure.knockTime = sim.Time;
    }

    /// <summary>Where the last knock has the body now: snapped out along the blow, then eased back.</summary>
    Vector3 KnockOffset(Figure figure)
    {
        if (figure.knockTime < 0f || hitKnock <= 0f)
            return Vector3.zero;
        float t = (sim.Time - figure.knockTime) / hitKnockTime;
        if (t >= 1f)
        {
            figure.knockTime = -1f;
            return Vector3.zero;
        }
        // out in the first fifth, back over the rest with an ease
        float shape = t < 0.2f ? t / 0.2f : 1f - Mathf.SmoothStep(0f, 1f, (t - 0.2f) / 0.8f);
        return figure.knockDirection * (hitKnock * figure.knockStrength * shape);
    }

    /// <summary>Fades a figure's flash and sets its materials' emission to match.</summary>
    void ShowFlash(Figure figure)
    {
        if (figure.flash <= 0f || figure.flashMaterials.Count == 0)
            return;
        figure.flash = Mathf.Max(0f, figure.flash - Time.deltaTime / hitFlashTime * Mathf.Max(1f, figure.flash));
        // squared, so it's a bright pop that drops away quickly rather than a slow fade
        // a charge (2) or blow from behind stands out, but capped so it doesn't blow the figure out to white
        float peak = Mathf.Min(figure.flash, 1.3f);
        float fraction = peak * peak;
        for (int i = 0; i < figure.flashMaterials.Count; i++)
        {
            var material = figure.flashMaterials[i];
            material.SetFloat(EmissionId, figure.flashRest[i] + hitFlash * fraction);
            // brightened towards the side's colour: red for the player's soldiers taking damage, white for the enemy's
            var towards = figure.side == playerSide ? takenFlash : dealtFlash;
            var tint = figure.flashTint[i] * (Color.white + towards * (hitFlashBright * fraction));
            tint.a = figure.flashTint[i].a;
            material.SetColor(TintId, tint);
        }
    }

    void Squash(BattleSim.Unit unit, float strength)
    {
        if (unit == null || unit.id >= figures.Count)
            return;
        var spring = figures[unit.id].spring;
        if (spring != null && unit.Alive)
            spring.Bump(new Vector3(1f, -1.4f, 1f) * hitSquash * strength);
    }

    /// <summary>Knocks the camera this far (world metres, in this direction) and lets it spring back.</summary>
    void Jolt(Vector3 push)
    {
        if (jolts == null || push.sqrMagnitude < 0.0001f)
            return;
        jolts.ImpulseDefinition.ImpulseDuration = joltTime;
        jolts.GenerateImpulseWithVelocity(push);
    }

    static bool OnScreen(Vector3 point)
    {
        var camera = Camera.main;
        if (camera == null)
            return true;
        var view = camera.WorldToViewportPoint(point);
        return view.z > 0f && view.x > 0.05f && view.x < 0.95f && view.y > 0.05f && view.y < 0.95f;
    }

    /// <summary>
    /// Starts the big moments a little before they happen, so the camera is there in time: the two lines about to
    /// meet, and the battle's first cavalry charge about to land.
    /// </summary>
    void WatchForMoments()
    {
        if (sim.Winner != BattleSim.Running)
            return;
        if (!contactMomentSeen)
        {
            // the nearest soldiers of the two lines
            float nearest = float.MaxValue;
            foreach (var a in sim.units)
            {
                if (a.side != 0 || !a.Alive || a.type.role != UnitType.Role.Line)
                    continue;
                foreach (var b in sim.units)
                {
                    if (b.side != 1 || !b.Alive || b.type.role != UnitType.Role.Line)
                        continue;
                    nearest = Mathf.Min(nearest, (a.position - b.position).magnitude - a.type.radius - b.type.radius);
                }
            }
            if (nearest <= contactWarnGap)
            {
                contactMomentSeen = true;
                Moment(LineCentre(), contactSlowMotion);
            }
        }
        for (int i = 0; i < figures.Count && i < sim.units.Count; i++)
        {
            var unit = sim.units[i];
            if (!unit.type.IsCavalry)
                continue;
            float left = sim.ChargeDistanceLeft(unit);
            if (left < 0f)
            {
                figures[i].chargeSeen = false;
                continue;
            }
            if (figures[i].chargeSeen || left > chargeWarnGap)
                continue;
            figures[i].chargeSeen = true;
            if (chargeMomentsSeen < chargeMoments && Moment(FigurePosition(unit), chargeSlowMotion, unit, unit.target))
                chargeMomentsSeen++;
        }
    }

    /// <summary>The middle of both battle lines, where they're about to meet.</summary>
    Vector3 LineCentre()
    {
        Vector2 sum = Vector2.zero;
        int count = 0;
        foreach (var unit in sim.units)
            if (unit.Alive && unit.type.role == UnitType.Role.Line)
            {
                sum += unit.position;
                count++;
            }
        return World(count > 0 ? sum / count : Vector2.zero, 0f);
    }

    Vector3 FigurePosition(BattleSim.Unit unit) =>
        unit.id < figures.Count && figures[unit.id].root != null ? figures[unit.id].root.position : World(unit.position, 0f);

    /// <summary>
    /// Slows time and cuts to the moment camera over a point (following the point between two units if given),
    /// unless another moment ended too recently. True if it started.
    /// </summary>
    bool Moment(Vector3 at, Vector2 scaleAndTime, BattleSim.Unit follow = null, BattleSim.Unit other = null, bool always = false)
    {
        if (scaleAndTime.y <= 0f || (!always && Time.unscaledTime < nextMomentAt))
            return false;
        momentUntil = Time.unscaledTime + scaleAndTime.y;
        nextMomentAt = momentUntil + momentGap;
        MMTimeScaleEvent.Trigger(MMTimeScaleMethods.For, scaleAndTime.x, scaleAndTime.y, true, slowLerpSpeed, false);
        focusUnit = follow;
        focusOther = other;
        focus.position = at;
        return true;
    }

    /// <summary>Keeps the moment camera on the moment while it lasts, and off otherwise.</summary>
    void ShowMoment()
    {
        bool on = Time.unscaledTime < momentUntil;
        if (on && focusUnit != null)
            focus.position = focusOther != null ? Vector3.Lerp(FigurePosition(focusUnit), FigurePosition(focusOther), 0.5f) : FigurePosition(focusUnit);
        if (momentCamera != null && momentCamera.enabled != on)
            momentCamera.enabled = on;
    }

    /// <summary>Where the fighting is: the middle of the units fighting, shooting or charging (or of all of them before any are).</summary>
    Vector3 ActionCentre()
    {
        Vector3 busy = Vector3.zero, all = Vector3.zero;
        int busyCount = 0, allCount = 0;
        for (int i = 0; i < figures.Count && i < sim.units.Count; i++)
        {
            var unit = sim.units[i];
            if (!unit.Alive || figures[i].root == null)
                continue;
            var at = figures[i].root.position;
            all += at;
            allCount++;
            if (unit.Busy && !unit.fleeing)
            {
                busy += at;
                busyCount++;
            }
        }
        return busyCount > 0 ? busy / busyCount : allCount > 0 ? all / allCount : transform.position;
    }

    /// <summary>
    /// Leans the camera's framing towards the clash: a unit fighting, shooting or charging counts fully, an idle
    /// one less, and one far from the fighting (out on a flank, or running) not at all, so the view stays wide on
    /// the armies without a lone rider stretching it.
    /// </summary>
    void FrameFigure(Figure figure, BattleSim.Unit unit, Vector3 action)
    {
        if (cameraGroup == null)
            return;
        float wanted = unit.fleeing ? 0f : unit.Busy ? 1f : cameraIdleWeight;
        var offset = figure.root.position - action;
        offset.y = 0f;
        float far = offset.magnitude;
        if (far > cameraOutlierDistance)
            wanted *= Mathf.Clamp01(1f - (far - cameraOutlierDistance) / 6f);
        figure.cameraWeight = Mathf.MoveTowards(figure.cameraWeight, wanted, cameraWeightRate * Time.unscaledDeltaTime);
        SetCameraWeight(figure.root, figure.cameraWeight, false);
    }

    void SetCameraWeight(Transform member, float weight, bool removeAtZero = true)
    {
        if (cameraGroup == null)
            return;
        int index = cameraGroup.FindMember(member);
        if (index < 0)
            return;
        if (weight <= 0f && removeAtZero)
        {
            cameraGroup.Targets.RemoveAt(index);
            return;
        }
        var target = cameraGroup.Targets[index];
        target.Weight = Mathf.Max(0f, weight);
        cameraGroup.Targets[index] = target;
    }

    ParticleSystem MakeParticles(string name, Vector2 lifetime, Vector2 speed, Vector2 size, float gravity)
    {
        var holder = new GameObject(name);
        holder.transform.SetParent(transform, false);
        // the emission hemisphere points up
        holder.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
        var system = holder.AddComponent<ParticleSystem>();
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = system.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifetime.x, lifetime.y);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speed.x, speed.y);
        main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
        main.gravityModifier = gravity;
        main.maxParticles = 600;
        main.playOnAwake = false;
        var emission = system.emission;
        emission.enabled = false;
        var shape = system.shape;
        shape.shapeType = ParticleSystemShapeType.Hemisphere;
        shape.radius = 0.25f;
        var fade = system.colorOverLifetime;
        fade.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.4f), new GradientAlphaKey(0f, 1f) });
        fade.color = gradient;
        var grow = system.sizeOverLifetime;
        grow.enabled = true;
        grow.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 1.4f));
        var drag = system.limitVelocityOverLifetime;
        drag.enabled = true;
        drag.drag = 2.5f;
        var renderer = holder.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = particleMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        system.Play();
        return system;
    }

    void Emit(ParticleSystem system, Vector3 position, Color colour, int count)
    {
        if (system == null || count <= 0 || stressNoEffects)
            return;
        var emit = new ParticleSystem.EmitParams { position = position, startColor = colour, applyShapeToPosition = true };
        system.Emit(emit, count);
    }

    void ShowArrows()
    {
        if (arrowMesh == null || arrowMaterial == null)
            return;
        while (arrows.Count < sim.projectiles.Count)
        {
            var arrow = new GameObject("Arrow");
            arrow.transform.SetParent(figureRoot, false);
            arrow.transform.localScale = arrowScale;
            arrow.AddComponent<MeshFilter>().sharedMesh = arrowMesh;
            var renderer = arrow.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = arrowMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            arrows.Add(arrow.transform);
        }
        for (int i = 0; i < arrows.Count; i++)
        {
            bool flying = i < sim.projectiles.Count;
            if (arrows[i].gameObject.activeSelf != flying)
                arrows[i].gameObject.SetActive(flying);
            if (!flying)
                continue;
            var shot = sim.projectiles[i];
            arrows[i].localPosition = ArrowPoint(shot, shot.age);
            var ahead = ArrowPoint(shot, shot.age + 0.02f) - arrows[i].localPosition;
            if (ahead.sqrMagnitude > 0.000001f)
                arrows[i].localRotation = Quaternion.LookRotation(ahead);
        }
    }

    Vector3 ArrowPoint(BattleSim.Projectile shot, float age)
    {
        float t = Mathf.Clamp01(age / shot.duration);
        Vector2 flat = Vector2.Lerp(shot.start, shot.end, t);
        float length = (shot.end - shot.start).magnitude;
        // starts at bow height, peaks mid-flight, lands low on the target
        float height = Mathf.Lerp(sim.HeightAt(shot.start) + arrowStartHeight, sim.HeightAt(shot.end) + arrowStartHeight * 0.6f, t)
            + 4f * t * (1f - t) * length * arrowArc;
        return new Vector3(flat.x, height, flat.y);
    }

    readonly List<AudioSource> voicePool = new List<AudioSource>();
    readonly List<bool> voiceKept = new List<bool>();
    int nextVoice;

    /// <summary>Plays a sound on the next voice in turn, each voice with its own pitch.</summary>
    void Play(BattleSound sound)
    {
        if (audioSource == null || sound == null || !sound.Pick(out var clip, out float pitch))
            return;
        if (voicePool.Count == 0)
        {
            for (int i = 0; i < voices; i++)
            {
                var voice = gameObject.AddComponent<AudioSource>();
                voice.playOnAwake = false;
                voice.outputAudioMixerGroup = audioSource.outputAudioMixerGroup;
                voice.spatialBlend = audioSource.spatialBlend;
                voice.priority = audioSource.priority;
                voicePool.Add(voice);
                voiceKept.Add(false);
            }
        }
        // a free voice if there is one, else the next in turn that isn't holding a kept sound
        int chosen = -1;
        for (int i = 0; i < voicePool.Count && chosen < 0; i++)
        {
            int v = (nextVoice + i) % voicePool.Count;
            if (!voicePool[v].isPlaying) chosen = v;
        }
        for (int i = 0; i < voicePool.Count && chosen < 0; i++)
        {
            int v = (nextVoice + i) % voicePool.Count;
            if (!voiceKept[v]) chosen = v;
        }
        if (chosen < 0)
            return;
        nextVoice = (chosen + 1) % voicePool.Count;
        voiceKept[chosen] = sound.keep;
        var next = voicePool[chosen];
        next.Stop();
        next.clip = clip;
        next.pitch = pitch;
        next.volume = audioSource.volume * sound.volume;
        next.Play();
    }

    void OnDisable()
    {
        // leave no slow motion behind
        MMTimeScaleEvent.Trigger(MMTimeScaleMethods.Reset, 1f, 0f, false, 0f, false);
        if (momentCamera != null)
            momentCamera.enabled = false;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = Color.white;
        Gizmos.DrawWireCube(Vector3.zero, new Vector3(fieldSize.x, 0.1f, fieldSize.y));
        if (spawnA != null)
        {
            Gizmos.color = new Color(0.2f, 0.5f, 1f);
            Gizmos.DrawWireCube(transform.InverseTransformPoint(spawnA.position), new Vector3(spawnSize.x, 0.1f, spawnSize.y));
        }
        if (spawnB != null)
        {
            Gizmos.color = new Color(1f, 0.35f, 0.25f);
            Gizmos.DrawWireCube(transform.InverseTransformPoint(spawnB.position), new Vector3(spawnSize.x, 0.1f, spawnSize.y));
        }
    }
}
