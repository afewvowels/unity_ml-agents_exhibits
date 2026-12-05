using UnityEngine;

/// <summary>
/// Cube Guy's world: a top-down 2D simulation on the floor plane (x right, z forward).
/// Plain C# on purpose, with no Unity physics, so the exact same rules can be copied
/// line for line into JavaScript for the website. Keep the two in step!
///
/// Cube Guy and the ball are circles for collisions (he is drawn as a cube).
/// One Step() = one decision = 1/50 s of game time.
/// </summary>
[System.Serializable]
public class CubeGuyWorld
{
    // ---- Rules (mirror these in JS) ----
    public const float Dt = 0.02f;            // seconds per step
    public const float ArenaHalf = 5f;        // arena is 10 x 10, walls on the edges
    public const float Bevel = 1.2f;          // each corner is cut off by a 45-degree wall this far along both sides
    public const float AgentRadius = 0.5f;
    public const float BallRadius = 0.35f;
    public const float GoalRadius = 1.5f;     // the ball's centre inside this circle scores
    public const float Accel = 20f;           // forward push, units / s^2
    public const float BackAccel = 10f;       // reversing is slower
    public const float StrafeAccel = 14f;     // sliding sideways
    public const float TurnRate = 3.5f;       // radians / s (about 200 degrees)
    public const float AgentDrag = 3f;        // velocity *= exp(-drag * dt); top speed = Accel / AgentDrag
    public const float BallDrag = 0.8f;       // the ball rolls much further
    public const float AgentMass = 4f;
    public const float BallMass = 1f;
    public const float Restitution = 0.5f;    // bounciness between Cube Guy and the ball
    public const float WallBounce = 0.6f;     // the ball off the walls (Cube Guy just stops)
    public const float MaxSpeed = 7f;         // for normalising observations

    // ---- State ----
    public Vector2 agentPos, agentVel;
    public float heading;                     // radians, 0 = facing +z, positive turns right
    public Vector2 ballPos, ballVel;
    public Vector2 goalPos;
    public bool scored;

    public Vector2 Forward => new Vector2(Mathf.Sin(heading), Mathf.Cos(heading));
    public Vector2 Right => new Vector2(Mathf.Cos(heading), -Mathf.Sin(heading));

    public void Reset(Vector2 agent, float agentHeading, Vector2 ball, Vector2 goal)
    {
        agentPos = agent; agentVel = Vector2.zero; heading = agentHeading;
        ballPos = ball; ballVel = Vector2.zero;
        goalPos = goal;
        scored = false;
    }

    /// <param name="move">0 none, 1 forward, 2 back</param>
    /// <param name="turn">0 none, 1 left, 2 right</param>
    /// <param name="strafe">0 none, 1 slide left, 2 slide right</param>
    public void Step(int move, int turn, int strafe = 0)
    {
        // Steering and thrust
        if (turn == 1) heading -= TurnRate * Dt;
        else if (turn == 2) heading += TurnRate * Dt;
        if (heading > Mathf.PI) heading -= 2f * Mathf.PI;
        else if (heading < -Mathf.PI) heading += 2f * Mathf.PI;

        float thrust = move == 1 ? Accel : move == 2 ? -BackAccel : 0f;
        agentVel += Forward * (thrust * Dt);
        float slide = strafe == 1 ? -StrafeAccel : strafe == 2 ? StrafeAccel : 0f;
        agentVel += Right * (slide * Dt);

        // Friction
        agentVel *= Mathf.Exp(-AgentDrag * Dt);
        ballVel *= Mathf.Exp(-BallDrag * Dt);

        // Move
        agentPos += agentVel * Dt;
        ballPos += ballVel * Dt;

        // Cube Guy bumps the ball
        Vector2 d = ballPos - agentPos;
        float dist = d.magnitude;
        float minDist = AgentRadius + BallRadius;
        if (dist < minDist && dist > 1e-5f)
        {
            Vector2 n = d / dist;
            float overlap = minDist - dist;
            float total = AgentMass + BallMass;
            agentPos -= n * (overlap * BallMass / total);
            ballPos += n * (overlap * AgentMass / total);

            float closing = Vector2.Dot(ballVel - agentVel, n);
            if (closing < 0f)
            {
                float j = -(1f + Restitution) * closing / (1f / AgentMass + 1f / BallMass);
                agentVel -= n * (j / AgentMass);
                ballVel += n * (j / BallMass);
            }
        }

        // Walls
        float a = ArenaHalf - AgentRadius;
        if (agentPos.x < -a) { agentPos.x = -a; if (agentVel.x < 0f) agentVel.x = 0f; }
        if (agentPos.x > a) { agentPos.x = a; if (agentVel.x > 0f) agentVel.x = 0f; }
        if (agentPos.y < -a) { agentPos.y = -a; if (agentVel.y < 0f) agentVel.y = 0f; }
        if (agentPos.y > a) { agentPos.y = a; if (agentVel.y > 0f) agentVel.y = 0f; }

        float b = ArenaHalf - BallRadius;
        if (ballPos.x < -b) { ballPos.x = -b; if (ballVel.x < 0f) ballVel.x = -ballVel.x * WallBounce; }
        if (ballPos.x > b) { ballPos.x = b; if (ballVel.x > 0f) ballVel.x = -ballVel.x * WallBounce; }
        if (ballPos.y < -b) { ballPos.y = -b; if (ballVel.y < 0f) ballVel.y = -ballVel.y * WallBounce; }
        if (ballPos.y > b) { ballPos.y = b; if (ballVel.y > 0f) ballVel.y = -ballVel.y * WallBounce; }

        // Bevelled corners, so the ball can't get wedged
        Corner(ref agentPos, ref agentVel, AgentRadius, 0f);
        Corner(ref ballPos, ref ballVel, BallRadius, WallBounce);

        if ((ballPos - goalPos).sqrMagnitude < GoalRadius * GoalRadius) scored = true;
    }

    const float InvSqrt2 = 0.70710678f;
    /// <summary>Distance from the centre to each corner's bevel, measured along the diagonal.</summary>
    public const float BevelLine = (2f * ArenaHalf - Bevel) * InvSqrt2;

    static void Corner(ref Vector2 p, ref Vector2 v, float radius, float bounce)
    {
        // The diagonal pointing into the corner this circle is nearest to
        Vector2 n = new Vector2(p.x >= 0f ? InvSqrt2 : -InvSqrt2, p.y >= 0f ? InvSqrt2 : -InvSqrt2);
        float past = Vector2.Dot(p, n) - BevelLine + radius;
        if (past > 0f)
        {
            p -= n * past;
            float into = Vector2.Dot(v, n);
            if (into > 0f) v -= n * (into * (1f + bounce));   // bounce 0 just stops
        }
    }

    Vector2 ToLocal(Vector2 v) => new Vector2(Vector2.Dot(v, Right), Vector2.Dot(v, Forward));

    public const int ObservationSize = 14;

    /// <summary>14 numbers, mostly from Cube Guy's point of view (x = his right, y = ahead).</summary>
    public void Observe(float[] o)
    {
        const float span = ArenaHalf * 2f;
        Vector2 ball = ToLocal(ballPos - agentPos) / span;
        Vector2 goal = ToLocal(goalPos - agentPos) / span;
        Vector2 ballToGoal = ToLocal(goalPos - ballPos) / span;
        Vector2 vel = ToLocal(agentVel) / MaxSpeed;
        Vector2 bvel = ToLocal(ballVel) / MaxSpeed;
        Vector2 where = agentPos / ArenaHalf;       // where the walls are
        int i = 0;
        o[i++] = ball.x; o[i++] = ball.y;
        o[i++] = goal.x; o[i++] = goal.y;
        o[i++] = ballToGoal.x; o[i++] = ballToGoal.y;
        o[i++] = vel.x; o[i++] = vel.y;
        o[i++] = bvel.x; o[i++] = bvel.y;
        o[i++] = where.x; o[i++] = where.y;
        o[i++] = Mathf.Sin(heading); o[i++] = Mathf.Cos(heading);
    }
}
