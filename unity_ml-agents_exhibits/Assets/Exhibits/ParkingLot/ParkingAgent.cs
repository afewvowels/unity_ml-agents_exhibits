using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Parking Lot driver: find the highlighted spot in a procedural lot and park in it, nose in or
/// tail in, without bumping the parked cars (too much).
///
/// Same arcade bicycle model as Infinite Road (plain math, no Rigidbody), slowed down to parking
/// speeds, but turning about the REAR axle like a real car, so the nose swings wide and the tail
/// cuts in. Reversing steers the way a real car does. Hitting something stops the car dead.
///
/// Actions (continuous, 2):  [0] steer -1..1 (+ = right)   [1] throttle -1..1 (- = brake / reverse)
/// Observations (31), all in the car's own frame:
///   speed, steer,
///   next two route points (x, z), spot centre (x, z), direction into the spot (x, z),
///   route distance, corners inside the spot (0..1), alignment with the spot (0..1),
///   bumps used (0..1), touching something (0/1),
///   16 rays all round (clear distance from the car's outline, 0..1 over rayRange)
///
/// Behavior Parameters:
///   Behavior Name: ParkingLot
///   Vector Observation > Space Size: 31, Stacked Vectors: 1
///   Actions > Continuous Actions: 2, Discrete Branches: 0
/// Decision Requester: Decision Period 5, Take Actions Between Decisions ticked.
/// Max Step: 3000 (a minute).
/// Heuristic: W/S throttle and brake/reverse, A/D steer (arrow keys work too).
///
/// Ending: a clean park (all four corners in, square, stopped) pays 1 + a quickness bonus. A partial
/// park (it has moved, then sits still for 0.5 s with part of the car on the spot) pays
/// (fraction of the car inside)^2 x 0.5 at difficulty 0, down to x 0.1, and only below difficulty
/// 0.35 (the on-ramp); after that a half-in stop just sits there.
///
/// Maniac (reckless) mode also makes the front a wedge: parked cars it hits are launched into the air
/// (see Plow) and stop being obstacles, so it can plow straight through a row.
///
/// Curriculum (config/ParkingLot.yaml) sets: difficulty.
/// config/ParkingLotReckless.yaml also sets reckless = 1: bumps are free, there's no bump limit and
/// hurrying pays 4x as much, so it learns to park like a maniac. Same build, same observations.
/// Exhibits > Create Scene > Parking Lot builds the whole scene and prefab.
/// </summary>
public class ParkingAgent : Agent
{
    public ParkingWorld world;
    public ParkingView view;

    [Header("Car handling")]
    public float maxSpeed = 10f;          // m/s (36 km/h): has to slow down for the turns
    public float acceleration = 6f;       // m/s^2
    public float brakeDecel = 14f;        // m/s^2
    public float reverseMaxSpeed = 5f;    // m/s
    [Tooltip("Pull-away in reverse (m/s^2). As brisk as forward: at half, random driving drifted forward and " +
             "never once backed into a spot (0% vs 29% from the reverse-in starts in the Python copy).")]
    public float reverseAcceleration = 6f;
    [Tooltip("Rolling resistance: fraction of speed lost per second when coasting.")]
    public float drag = 0.3f;
    public float maxSteerAngle = 35f;     // degrees at the front wheels (turning radius ~3.7 m)
    [Tooltip("How fast the wheels turn toward the requested steer (full lock per second).")]
    public float steerRate = 2.5f;
    public float wheelBase = 2.6f;
    public float maxLateralAccel = 7f;    // grip: at full speed the tightest turn is ~14 m across
    [Tooltip("Optional: front wheel transforms to turn visually.")]
    public Transform[] frontWheels;

    [Header("Senses")]
    public int rays = 16;
    public float rayRange = 12f;

    [Header("Episode")]
    [Tooltip("Difficulty used without a trainer (testing, exhibit). The curriculum overrides it while training.")]
    [Range(0f, 1f)] public float defaultDifficulty = 1f;
    [Tooltip("How far the car may stick out of the spot, at difficulty 0 and 1 (metres).")]
    public Vector2 parkMargin = new Vector2(0.5f, 0.25f);
    [Tooltip("How far off square with the spot the car may be, at difficulty 0 and 1 (degrees).")]
    public Vector2 parkAngle = new Vector2(25f, 12f);
    [Tooltip("Slower than this (m/s) counts as stopped.")]
    public float parkSpeed = 0.4f;
    [Header("Partial parks")]
    [Tooltip("Once it has moved, stopping with any part of the car on the spot for this long ends the episode, " +
             "paying (fraction of the car inside the spot)^2 x partialWeight: a consolation prize.")]
    public int stopHoldSteps = 25;        // 0.5 s
    [Tooltip("Most a partial park can pay, at difficulty 0 and 1 (a clean park pays 1 + the quick bonus). " +
             "Kept well below a clean park, or it stops crooked/short and calls it done.")]
    public Vector2 partialWeight = new Vector2(0.5f, 0.1f);
    [Tooltip("Partial parks only end the episode below this difficulty (the on-ramp). Above it, stopping " +
             "half in just sits there, so it has to finish the job (or back out and try again).")]
    public float partialUntil = 0.35f;
    public float stopSpeed = 0.3f;
    [Tooltip("It has to have gone faster than this (m/s) before a stop counts (lined-up starts already overlap the spot).")]
    public float movedSpeed = 1f;
    public int maxBumps = 3;
    [Tooltip("Reckless driver (no bump costs, no bump limit, big hurry bonus). The 'reckless' environment parameter overrides it while training.")]
    public bool defaultReckless = false;
    [Tooltip("Hurry bonus used instead of Quick Bonus when reckless.")]
    public float recklessQuickBonus = 2f;

    [Header("Maniac wedge")]
    [Tooltip("When reckless, the car's front is a wedge: parked cars it hits ride up it and are launched " +
             "(they stop being obstacles), and the car plows on. Walls still stop it. " +
             "The car's footprint stays the same rectangle, so a careful brain still fits.")]
    public float launchUp = 3f;           // m/s straight up, plus launchUpPerSpeed x speed
    public float launchUpPerSpeed = 1f;
    [Tooltip("Share of the car's speed the launched car carries forward.")]
    public float launchCarry = 1.2f;
    [Tooltip("Speed the car keeps after each car it plows through.")]
    [Range(0f, 1f)] public float plowKeep = 0.8f;
    readonly System.Collections.Generic.List<int> plowHits = new System.Collections.Generic.List<int>();

    [Header("Rewards")]
    public float parkBonus = 1f;
    [Tooltip("Extra for parking, scaled by how much of Max Step is left.")]
    public float quickBonus = 0.5f;
    public float stepPenalty = -0.0002f;
    public float contactPenalty = -0.002f;
    public float bumpPenalty = -0.1f;
    [Tooltip("Extra bump penalty at full speed (scales with impact speed).")]
    public float bumpSpeedPenalty = -0.3f;
    public float crashPenalty = -0.5f;
    [Tooltip("Sitting still too long. As bad as a crash, so trying something always beats freezing. " +
             "(At -0.3, parking-05 froze in ~42% of BusyRow episodes rather than risk bumping a neighbour.)")]
    public float freezePenalty = -1f;
    [Tooltip("Steps without beating its best shaping score before the episode ends.")]
    public int stuckSteps = 1000;
    [Tooltip("Shaping per metre of driving distance to the spot. A fixed rate, so backing up a few metres to " +
             "set up a better approach costs next to nothing. (It used to be 0.6 spread over the start distance, " +
             "which made reversing from a close start cost ~0.5, so parking-04 froze instead.)")]
    public float routePerMetre = 0.015f;
    [Tooltip("Distance beyond which the route shaping stops growing (metres).")]
    public float routeCap = 60f;

    // State (lot space). pos is the REAR AXLE.
    Vector2 pos;
    float heading;      // degrees, 0 = +Z, positive = right
    float speed;
    float steer;
    bool contact;
    int bumps;
    float difficulty, margin, angleTol;
    bool reckless;
    float phi, bestPhi;
    bool hasMoved;
    bool outcomeRecorded;
    int stoppedSteps;
    readonly Vector2[] carCorners = new Vector2[4];
    int bestStep;
    int seenVersion = -1;

    public float Speed => speed;
    public int Bumps => bumps;
    public int Parks { get; private set; }
    public int Crashes { get; private set; }
    public int PartialParks { get; private set; }
    /// <summary>How the last episode ended: 1 = a clean park, 0..1 = coverage squared for a partial one.</summary>
    public float LastParkQuality { get; private set; }
    public float Difficulty => difficulty;
    public bool Reckless => reckless;
    public Vector2 Centre => pos + Forward(heading) * ParkingWorld.AxleToCentre;
    public float Heading => heading;
    public float SteerAngle => steer * maxSteerAngle;

    public const int ObservationSize = 15; // + rays

    public override void Initialize()
    {
        if (!world) Debug.LogError("[ParkingLot] Assign the ParkingWorld.", this);
        var bp = GetComponent<BehaviorParameters>();
        if (bp)
        {
            int obsSize = ObservationSize + rays;
            if (bp.BrainParameters.VectorObservationSize != obsSize)
                Debug.LogError($"[ParkingLot] Vector Observation Space Size should be {obsSize}.", this);
            if (bp.BrainParameters.ActionSpec.NumContinuousActions != 2 || bp.BrainParameters.ActionSpec.NumDiscreteActions != 0)
                Debug.LogError("[ParkingLot] Actions should be 2 continuous (steer, throttle) and no discrete branches.", this);
        }
        if (MaxStep <= 0) Debug.LogWarning("[ParkingLot] Set Max Step to about 3000.", this);
    }

    public override void OnEpisodeBegin()
    {
        // An episode that ran out of Max Step never went through Record()
        if (CompletedEpisodes > 0 && !outcomeRecorded) Record("Timeout");
        outcomeRecorded = false;

        var env = Academy.Instance.EnvironmentParameters;
        difficulty = env.GetWithDefault("difficulty", defaultDifficulty);
        reckless = env.GetWithDefault("reckless", defaultReckless ? 1f : 0f) > 0.5f;
        world.Generate(difficulty);
        world.Spawn(difficulty, out pos, out heading);
        speed = 0f; steer = 0f; contact = false; bumps = 0;
        hasMoved = false; stoppedSteps = 0;
        margin = Mathf.Lerp(parkMargin.x, parkMargin.y, difficulty);
        angleTol = Mathf.Lerp(parkAngle.x, parkAngle.y, difficulty);

        phi = Potential();
        bestPhi = phi; bestStep = 0;
        ApplyTransform();
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        Vector2 centre = Centre;
        float route = world.Route(centre, out Vector2 w1, out Vector2 w2, heading);
        var s = world.TargetSpot;

        sensor.AddObservation(speed / maxSpeed);
        sensor.AddObservation(steer);
        AddPoint(sensor, ToCar(w1 - centre));
        AddPoint(sensor, ToCar(w2 - centre));
        AddPoint(sensor, ToCar(s.center - centre));
        Vector2 into = ToCar(s.into);
        sensor.AddObservation(into.x);
        sensor.AddObservation(into.y);
        sensor.AddObservation(Mathf.Min(route / 50f, 2f));
        sensor.AddObservation(CornersInside() / 4f);
        sensor.AddObservation(Alignment());
        sensor.AddObservation(Mathf.Min(bumps / (float)maxBumps, 1f));
        sensor.AddObservation(contact ? 1f : 0f);

        float hw = world.carWidth * 0.5f, hl = world.carLength * 0.5f;
        for (int i = 0; i < rays; i++)
        {
            float a = 2f * Mathf.PI * i / rays;
            float lx = Mathf.Sin(a), lz = Mathf.Cos(a);   // car frame: x right, z forward
            float edge = Mathf.Min(Mathf.Abs(lx) > 1e-6f ? hw / Mathf.Abs(lx) : 1e9f,
                                   Mathf.Abs(lz) > 1e-6f ? hl / Mathf.Abs(lz) : 1e9f);
            float t = world.Ray(centre, FromCar(new Vector2(lx, lz)), rayRange + edge) - edge;
            sensor.AddObservation(Mathf.Clamp(t, 0f, rayRange) / rayRange);
        }
    }

    static void AddPoint(VectorSensor sensor, Vector2 local)
    {
        sensor.AddObservation(Mathf.Clamp(local.x / 25f, -2f, 2f));
        sensor.AddObservation(Mathf.Clamp(local.y / 25f, -2f, 2f));
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        var a = actions.ContinuousActions;
        bool bumped = Drive(Mathf.Clamp(a[0], -1f, 1f), Mathf.Clamp(a[1], -1f, 1f), Time.fixedDeltaTime, out float impact);

        AddReward(stepPenalty);
        if (contact && !reckless) AddReward(contactPenalty);

        // Potential-based shaping: rewards getting closer and squaring up, and gives it all back for
        // backing away, so the only way to collect it is to actually park.
        float now = Potential();
        AddReward(now - phi);
        phi = now;

        if (bumped)
        {
            bumps++;
            if (view) view.Bump(Centre);
            if (!reckless) AddReward(bumpPenalty + bumpSpeedPenalty * impact / maxSpeed);
            if (!reckless && bumps >= maxBumps)
            {
                Crashes++;
                AddReward(crashPenalty);
                Record("Crash");
                EndEpisode();
                return;
            }
        }

        // A clean park ends it at once. Otherwise, once it has moved, stopping for half a second with
        // any of the car on the spot ends it too, for (fraction inside)^2 x a small consolation weight
        // (0.5 -> 0.1 with difficulty, no quick bonus), so finishing the job always pays far more.
        // (When it paid the full park reward x coverage^2, a crooked or slightly short stop paid nearly
        // as much as a clean park, and the parking-03 brain sometimes settled for it.)
        if (Mathf.Abs(speed) > movedSpeed) hasMoved = true;
        bool clean = CornersInside() == 4 && Mathf.Abs(speed) < parkSpeed && Alignment() >= Mathf.Cos(angleTol * Mathf.Deg2Rad);
        float coverage = 0f;
        if (!clean && difficulty < partialUntil && hasMoved && Mathf.Abs(speed) < stopSpeed)
        {
            coverage = Coverage();
            stoppedSteps = coverage > 0f ? stoppedSteps + 1 : 0;
        }
        else stoppedSteps = 0;

        if (clean || stoppedSteps >= stopHoldSteps)
        {
            float quality = clean ? 1f : coverage * coverage;
            if (clean) Parks++; else PartialParks++;
            Record(clean ? "Clean park" : "Partial park", clean ? 1f : coverage);
            LastParkQuality = quality;
            float timeLeft = MaxStep > 0 ? 1f - StepCount / (float)MaxStep : 0f;
            if (clean) AddReward(parkBonus + (reckless ? recklessQuickBonus : quickBonus) * timeLeft);
            else AddReward(quality * Mathf.Lerp(partialWeight.x, partialWeight.y, difficulty));
            if (view) view.Parked();
            EndEpisode();
            return;
        }

        if (now > bestPhi + 0.01f) { bestPhi = now; bestStep = StepCount; }
        else if (StepCount - bestStep > stuckSteps)
        {
            AddReward(freezePenalty);
            Record("Stuck");
            EndEpisode();
            return;
        }

        ApplyTransform();
    }

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var a = actionsOut.ContinuousActions;
        float s = 0f, th = 0f;
#if ENABLE_INPUT_SYSTEM
        var k = Keyboard.current;
        if (k != null)
        {
            if (k.aKey.isPressed || k.leftArrowKey.isPressed) s -= 1f;
            if (k.dKey.isPressed || k.rightArrowKey.isPressed) s += 1f;
            if (k.wKey.isPressed || k.upArrowKey.isPressed) th += 1f;
            if (k.sKey.isPressed || k.downArrowKey.isPressed) th -= 1f;
        }
#else
        s = Input.GetAxisRaw("Horizontal");
        th = Input.GetAxisRaw("Vertical");
#endif
        a[0] = s;
        a[1] = th;
    }

    // ---------- Car model ----------

    /// <summary>Moves the car one step. Returns true on a new bump (wasn't touching anything before).</summary>
    bool Drive(float steerInput, float throttle, float dt, out float impact)
    {
        impact = 0f;
        steer = Mathf.MoveTowards(steer, steerInput, steerRate * dt);

        if (throttle >= 0f)
            speed += throttle * (speed < 0f ? brakeDecel : acceleration) * dt;
        else
            speed += throttle * (speed > 0f ? brakeDecel : reverseAcceleration) * dt;

        speed -= speed * drag * dt;
        speed = Mathf.Clamp(speed, -reverseMaxSpeed, maxSpeed);

        float yawRate = speed * Mathf.Tan(steer * maxSteerAngle * Mathf.Deg2Rad) / wheelBase;
        float gripLimit = maxLateralAccel / Mathf.Max(Mathf.Abs(speed), 1f);
        yawRate = Mathf.Clamp(yawRate, -gripLimit, gripLimit);
        float newHeading = heading + yawRate * Mathf.Rad2Deg * dt;
        Vector2 newPos = pos + Forward(newHeading) * speed * dt;

        Box2 moved = world.CarBox(newPos, newHeading);
        if (world.Blocked(moved))
        {
            if (reckless && !world.HitsWall(moved))
            {
                world.OverlappingParked(moved, plowHits);
                if (plowHits.Count > 0)
                {
                    impact = Mathf.Abs(speed);
                    Plow(moved, newHeading);
                    speed *= Mathf.Pow(plowKeep, plowHits.Count);
                    pos = newPos;
                    heading = newHeading;
                    contact = false;
                    return true;   // counts as a bump for the stats (free when reckless)
                }
            }
            impact = Mathf.Abs(speed);
            speed = 0f;
            bool wasTouching = contact;
            contact = true;
            return !wasTouching;
        }
        pos = newPos;
        heading = newHeading;
        contact = false;
        return false;
    }

    /// <summary>
    /// Launches every parked car in plowHits off the wedge: up the ramp and over, carrying the car's
    /// speed and flipping end over end; one clipped off-centre is flung sideways and rolls.
    /// </summary>
    void Plow(in Box2 me, float h)
    {
        Vector2 fwd = Forward(h);
        Vector2 right = new Vector2(fwd.y, -fwd.x);
        float dir = speed >= 0f ? 1f : -1f;
        float a = Mathf.Abs(speed);
        foreach (int i in plowHits)
        {
            Vector2 rel = world.parked[i].c - me.c;
            bool upTheRamp = Vector2.Dot(rel, fwd) * dir > 0f;            // hit with the leading end
            float side = Mathf.Clamp(Vector2.Dot(rel, right) / 2f, -1f, 1f);
            Vector2 horiz = fwd * speed * launchCarry + right * side * (2f + a * 0.5f);
            float up = launchUp + a * launchUpPerSpeed * (upTheRamp ? 1f : 0.4f);
            Vector3 pitchAxis = new Vector3(right.x, 0f, right.y) * dir;
            Vector3 rollAxis = new Vector3(fwd.x, 0f, fwd.y);
            Vector3 spin = pitchAxis * (180f + a * 60f) * Random.Range(0.7f, 1.3f)
                         - rollAxis * side * (200f + a * 40f)
                         + Vector3.up * Random.Range(-90f, 90f);
            world.Launch(i, new Vector3(horiz.x, up, horiz.y), spin);
        }
    }

    float Alignment() =>
        Mathf.Abs(Mathf.Cos((heading - ParkingWorld.HeadingOf(world.TargetSpot.into)) * Mathf.Deg2Rad));

    int CornersInside()
    {
        Box2 spot = world.TargetBox(margin);
        Box2 car = world.CarBox(pos, heading);
        int n = 0;
        for (int i = 0; i < 4; i++)
            if (spot.Contains(car.Corner(i))) n++;
        return n;
    }

    static readonly string[] Outcomes = { "Clean park", "Partial park", "Crash", "Stuck", "Timeout" };

    /// <summary>
    /// TensorBoard stats under "Parking/": the share of episodes ending each way, how much of the car
    /// was in the spot on partial parks, and bumps per episode.
    /// </summary>
    void Record(string outcome, float coverage = -1f)
    {
        outcomeRecorded = true;
        var stats = Academy.Instance.StatsRecorder;
        foreach (var o in Outcomes)
            stats.Add("Parking/" + o, o == outcome ? 1f : 0f);
        if (outcome == "Partial park") stats.Add("Parking/Partial coverage", coverage);
        // Clean parks by kind of start, so a weak spot shows up (e.g. "Tight" starts that need reversing)
        if (!string.IsNullOrEmpty(world.LastStart))
            stats.Add("Parking by start/" + world.LastStart, outcome == "Clean park" ? 1f : 0f);
        stats.Add("Parking/Bumps per episode", bumps);
    }

    /// <summary>Fraction of the car's footprint inside the target spot (no margin).</summary>
    float Coverage()
    {
        Box2 car = world.CarBox(pos, heading);
        carCorners[0] = car.Corner(0); carCorners[1] = car.Corner(1);   // Corner bits: 1 = right, 2 = front,
        carCorners[2] = car.Corner(3); carCorners[3] = car.Corner(2);   // so 0,1,3,2 goes round the outside
        return world.TargetBox(0f).ClipArea(carCorners) / (world.carLength * world.carWidth);
    }

    float Potential()
    {
        Vector2 centre = Centre;
        float dist = world.Route(centre, out _, out _, heading);
        // Distance only. Bonuses for squaring up and for corners inside the spot made backing out of a
        // crooked half-park cost extra, which taught it to sit there; the clean-park check already
        // demands square and fully in.
        return -routePerMetre * Mathf.Min(dist, routeCap);
    }

    static Vector2 Forward(float deg)
    {
        float h = deg * Mathf.Deg2Rad;
        return new Vector2(Mathf.Sin(h), Mathf.Cos(h));
    }

    Vector2 ToCar(Vector2 v)
    {
        float h = heading * Mathf.Deg2Rad, c = Mathf.Cos(h), s = Mathf.Sin(h);
        return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
    }

    Vector2 FromCar(Vector2 v)
    {
        float h = heading * Mathf.Deg2Rad, c = Mathf.Cos(h), s = Mathf.Sin(h);
        return new Vector2(v.x * c + v.y * s, -v.x * s + v.y * c);
    }

    void ApplyTransform()
    {
        Vector2 c = Centre;
        Transform wt = world.transform;
        transform.SetPositionAndRotation(
            wt.TransformPoint(new Vector3(c.x, 0f, c.y)),
            wt.rotation * Quaternion.Euler(0f, heading, 0f));

        if (frontWheels != null)
            foreach (var w in frontWheels)
                if (w != null) w.localRotation = Quaternion.Euler(0f, steer * maxSteerAngle, 0f);

        if (view && seenVersion != world.Version)
        {
            seenVersion = world.Version;
            view.Redraw();
        }
    }

    void OnDrawGizmosSelected()
    {
        if (world == null || world.spots.Count == 0) return;
        Transform wt = world.transform;
        Vector3 W(Vector2 p) => wt.TransformPoint(new Vector3(p.x, 0.3f, p.y));
        world.Route(Centre, out Vector2 w1, out Vector2 w2, heading);
        Gizmos.color = Color.magenta;
        Gizmos.DrawLine(W(Centre), W(w1));
        Gizmos.DrawLine(W(w1), W(w2));
        Gizmos.DrawLine(W(w2), W(world.TargetSpot.center));
        Gizmos.DrawSphere(W(w1), 0.3f);
        Gizmos.DrawSphere(W(w2), 0.3f);
    }
}
