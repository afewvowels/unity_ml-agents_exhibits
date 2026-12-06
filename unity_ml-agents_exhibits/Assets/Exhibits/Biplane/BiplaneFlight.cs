using UnityEngine;

/// <summary>
/// Arcade biplane flight model in plain math (no Rigidbody).
/// The plane always flies where its nose points. The stick sets pitch and roll rates (scaled by
/// airspeed), banking turns the plane about world up, climbing bleeds speed and diving adds it.
/// No stalls: speed is clamped to minSpeed..maxSpeed.
///
/// Keep this in step with flightStep() in sim/biplane/biplane_core.js, which the web exhibit runs.
/// </summary>
[System.Serializable]
public class BiplaneFlight
{
    public float minSpeed = 15f;      // m/s
    public float maxSpeed = 55f;
    [Tooltip("Control authority is 100% at this speed (50% at half, up to 130%).")]
    public float cruiseSpeed = 30f;
    [Tooltip("m/s^2 at full throttle.")]
    public float thrustAccel = 12f;
    [Tooltip("Drag = dragK * speed^2. Full throttle levels out at 40 m/s, half at about 28.")]
    public float dragK = 0.0075f;
    public float gravity = 9.81f;
    [Tooltip("Degrees per second at cruise speed.")]
    public float maxPitchRate = 80f;
    public float maxRollRate = 180f;
    [Tooltip("Stick travel per second: 4 means -1 to 1 takes half a second.")]
    public float controlRate = 4f;
    [Tooltip("Throttle travel per second (0 to 1).")]
    public float throttleRate = 1f;
    [Tooltip("1 = a banked plane turns like a coordinated real one.")]
    public float turnFactor = 1f;

    // State, in the course's local space
    [System.NonSerialized] public Vector3 pos, prevPos;
    [System.NonSerialized] public Quaternion rot = Quaternion.identity;
    [System.NonSerialized] public float speed, throttle, elevator, aileron;

    public Vector3 Forward => rot * Vector3.forward;

    public void Reset(Vector3 position, Quaternion rotation, float startSpeed, float startThrottle)
    {
        pos = prevPos = position;
        rot = rotation;
        speed = Mathf.Clamp(startSpeed, minSpeed, maxSpeed);
        throttle = startThrottle;
        elevator = aileron = 0f;
    }

    /// <summary>One step. Actions -1..1: pitch (+ = nose up), roll (+ = right wing down), throttle (-1 idle, 1 full).</summary>
    public void Step(float aPitch, float aRoll, float aThrottle, float dt)
    {
        elevator = Mathf.MoveTowards(elevator, Mathf.Clamp(aPitch, -1f, 1f), controlRate * dt);
        aileron = Mathf.MoveTowards(aileron, Mathf.Clamp(aRoll, -1f, 1f), controlRate * dt);
        throttle = Mathf.MoveTowards(throttle, (Mathf.Clamp(aThrottle, -1f, 1f) + 1f) * 0.5f, throttleRate * dt);

        float authority = Mathf.Clamp(speed / cruiseSpeed, 0.5f, 1.3f);
        float pitchDeg = elevator * maxPitchRate * authority * dt;
        float rollDeg = aileron * maxRollRate * authority * dt;
        // Nose up is a negative turn about +x; right wing down is a negative turn about +z.
        Quaternion r = rot * Quaternion.AngleAxis(-pitchDeg, Vector3.right) * Quaternion.AngleAxis(-rollDeg, Vector3.forward);

        // Banking turns the plane about world up (the lift vector leaning over).
        float bankSin = -(r * Vector3.right).y;
        float yawRad = turnFactor * gravity * bankSin / Mathf.Max(speed, 1f) * dt;
        r = Quaternion.AngleAxis(yawRad * Mathf.Rad2Deg, Vector3.up) * r;
        rot = Quaternion.Normalize(r);

        Vector3 fwd = rot * Vector3.forward;
        float accel = throttle * thrustAccel - dragK * speed * speed - gravity * fwd.y;
        speed = Mathf.Clamp(speed + accel * dt, minSpeed, maxSpeed);

        prevPos = pos;
        pos += fwd * (speed * dt);
    }
}
