using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Draws a DoomV2World: floors, walls, the exit, pickups, chasers, imps, fireballs, rockets,
/// explosions, shots and the agent. The level changes every episode, so pieces are pooled.
/// Everything is placed relative to this object (one area). World (x, y) -> local (x, height, y).
/// Exhibits > Create Scene > Doom V2 fills in the materials; any left empty use Unity's default.
/// </summary>
public class DoomV2View : MonoBehaviour
{
    [Header("The agent's model (a child of this area)")]
    public Transform agent;
    [Tooltip("Shown while the power-up is running (a child of the agent).")]
    public GameObject powerGlow;

    [Header("Materials")]
    public Material floorMaterial;
    public Material wallMaterial;
    public Material exitMaterial;
    [Tooltip("The exit while enemies are still alive.")]
    public Material exitLockedMaterial;
    public Material chaserMaterial;
    public Material impMaterial;
    public Material fireballMaterial;
    public Material rocketMaterial;
    public Material explosionMaterial;
    public Material healthMaterial;
    public Material shotgunMaterial;
    public Material rocketPickupMaterial;
    public Material powerMaterial;
    public Material shotMaterial;

    public float wallHeight = 2f;

    Transform root;
    readonly List<GameObject> floors = new List<GameObject>(), walls = new List<GameObject>();
    readonly List<GameObject> enemies = new List<GameObject>(), pickups = new List<GameObject>();
    readonly List<GameObject> fireballs = new List<GameObject>(), rockets = new List<GameObject>();
    readonly List<GameObject> booms = new List<GameObject>();
    readonly List<float> boomTimers = new List<float>();
    readonly List<LineRenderer> shots = new List<LineRenderer>();
    float shotTimer;
    GameObject exit;

    void EnsureRoot()
    {
        if (root) return;
        root = new GameObject("Level").transform;
        root.SetParent(transform, false);
    }

    GameObject Piece(List<GameObject> pool, int i, PrimitiveType type, string name, Material m)
    {
        while (pool.Count <= i)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name + " " + (pool.Count + 1);
            go.transform.SetParent(root, false);
            Destroy(go.GetComponent<Collider>());
            pool.Add(go);
        }
        pool[i].SetActive(true);
        if (m) pool[i].GetComponent<Renderer>().sharedMaterial = m;
        return pool[i];
    }

    static void HideFrom(List<GameObject> pool, int count)
    {
        for (int i = count; i < pool.Count; i++) pool[i].SetActive(false);
    }

    public void Rebuild(DoomV2World w)
    {
        EnsureRoot();
        float s = DoomV2World.SquareSize;

        for (int i = 0; i < w.squares.Count; i++)
        {
            var f = Piece(floors, i, PrimitiveType.Cube, "Floor", floorMaterial).transform;
            f.localPosition = new Vector3(w.squares[i].x, -0.05f, w.squares[i].y);
            f.localScale = new Vector3(s, 0.1f, s);
        }
        HideFrom(floors, w.squares.Count);

        for (int i = 0; i < w.walls.Count; i++)
        {
            var seg = w.walls[i];
            var t = Piece(walls, i, PrimitiveType.Cube, "Wall", wallMaterial).transform;
            Vector2 a = new Vector2(seg.x, seg.y), b = new Vector2(seg.z, seg.w);
            Vector2 mid = (a + b) / 2f;
            float len = (b - a).magnitude + 0.2f;
            bool alongX = Mathf.Abs(b.x - a.x) > Mathf.Abs(b.y - a.y);
            t.localPosition = new Vector3(mid.x, wallHeight / 2f, mid.y);
            t.localScale = alongX ? new Vector3(len, wallHeight, 0.2f) : new Vector3(0.2f, wallHeight, len);
        }
        HideFrom(walls, w.walls.Count);

        if (!exit)
        {
            exit = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            exit.name = "Exit";
            exit.transform.SetParent(root, false);
            Destroy(exit.GetComponent<Collider>());
        }
        exit.transform.localPosition = new Vector3(w.exit.x, 0.05f, w.exit.y);

        for (int i = 0; i < w.pickups.Count; i++)
        {
            var p = w.pickups[i];
            Material m = p.kind == DoomV2World.Health ? healthMaterial : p.kind == DoomV2World.Shotgun ? shotgunMaterial
                       : p.kind == DoomV2World.Rocket ? rocketPickupMaterial : powerMaterial;
            var t = Piece(pickups, i, p.kind == DoomV2World.Power ? PrimitiveType.Sphere : PrimitiveType.Cube, "Pickup", m).transform;
            t.localPosition = new Vector3(p.p.x, 0.45f, p.p.y);
            // Guns are long and thin, health and the power-up are chunky
            t.localScale = p.kind == DoomV2World.Shotgun || p.kind == DoomV2World.Rocket
                ? new Vector3(0.2f, 0.2f, 0.75f) : Vector3.one * DoomV2World.PickupRadius * 1.6f;
        }
        HideFrom(pickups, w.pickups.Count);

        for (int i = 0; i < w.enemies.Count; i++)
        {
            var e = w.enemies[i];
            var t = Piece(enemies, i, e.imp ? PrimitiveType.Cylinder : PrimitiveType.Capsule, e.imp ? "Imp" : "Chaser",
                          e.imp ? impMaterial : chaserMaterial).transform;
            t.localScale = e.imp ? new Vector3(DoomV2World.EnemyRadius * 2f, 0.6f, DoomV2World.EnemyRadius * 2f)
                                 : new Vector3(DoomV2World.EnemyRadius * 2f, 0.9f, DoomV2World.EnemyRadius * 2f);
        }
        HideFrom(enemies, w.enemies.Count);
        HideFrom(fireballs, 0); HideFrom(rockets, 0); HideFrom(booms, 0);
        foreach (var l in shots) l.enabled = false;
        Sync(w);
    }

    LineRenderer Shot(int i)
    {
        while (shots.Count <= i)
        {
            var go = new GameObject("Shot " + (shots.Count + 1));
            go.transform.SetParent(root, false);
            var l = go.AddComponent<LineRenderer>();
            l.useWorldSpace = false;
            l.positionCount = 2;
            l.startWidth = l.endWidth = 0.05f;
            if (shotMaterial) l.sharedMaterial = shotMaterial;
            shots.Add(l);
        }
        return shots[i];
    }

    public void Sync(DoomV2World w)
    {
        if (exit)
        {
            var r = exit.GetComponent<Renderer>();
            if (exitMaterial && exitLockedMaterial) r.sharedMaterial = w.ExitOpen ? exitMaterial : exitLockedMaterial;
            exit.transform.localScale = new Vector3(DoomV2World.ExitRadius * 2f, w.ExitOpen ? 0.05f : 0.02f, DoomV2World.ExitRadius * 2f);
        }
        if (agent)
        {
            agent.localPosition = new Vector3(w.agentPos.x, 0f, w.agentPos.y);
            agent.localRotation = Quaternion.Euler(0f, w.heading * Mathf.Rad2Deg, 0f);
        }
        if (powerGlow) powerGlow.SetActive(w.power > 0f);

        for (int i = 0; i < w.enemies.Count && i < enemies.Count; i++)
        {
            var e = w.enemies[i];
            enemies[i].SetActive(e.alive);
            if (e.alive) enemies[i].transform.localPosition = new Vector3(e.p.x, e.imp ? 1.1f : 0.9f, e.p.y);
        }
        for (int i = 0; i < w.pickups.Count && i < pickups.Count; i++)
        {
            pickups[i].SetActive(!w.pickups[i].taken);
            pickups[i].transform.localRotation = Quaternion.Euler(0f, Time.time * 90f, 0f);
        }

        for (int i = 0; i < w.fireballs.Count; i++)
        {
            var t = Piece(fireballs, i, PrimitiveType.Sphere, "Fireball", fireballMaterial).transform;
            t.localPosition = new Vector3(w.fireballs[i].p.x, 1f, w.fireballs[i].p.y);
            t.localScale = Vector3.one * DoomV2World.FireballRadius * 2f;
        }
        HideFrom(fireballs, w.fireballs.Count);
        for (int i = 0; i < w.rockets.Count; i++)
        {
            var t = Piece(rockets, i, PrimitiveType.Capsule, "Rocket", rocketMaterial).transform;
            Vector2 v = w.rockets[i].v;
            t.localPosition = new Vector3(w.rockets[i].p.x, 1f, w.rockets[i].p.y);
            t.localRotation = Quaternion.LookRotation(new Vector3(v.x, 0f, v.y)) * Quaternion.Euler(90f, 0f, 0f);
            t.localScale = new Vector3(0.15f, 0.25f, 0.15f);
        }
        HideFrom(rockets, w.rockets.Count);

        foreach (var at in w.explosions)
        {
            int k = booms.FindIndex(b => !b.activeSelf);
            if (k < 0) { k = booms.Count; boomTimers.Add(0f); }
            var t = Piece(booms, k, PrimitiveType.Sphere, "Explosion", explosionMaterial).transform;
            t.localPosition = new Vector3(at.x, 0.8f, at.y);
            boomTimers[k] = 0.35f;
        }

        if (w.fired >= 0)
        {
            for (int i = 0; i < w.shots.Count; i++)
            {
                var l = Shot(i);
                l.enabled = true;
                l.SetPosition(0, new Vector3(w.agentPos.x, 1f, w.agentPos.y));
                l.SetPosition(1, new Vector3(w.shots[i].x, 1f, w.shots[i].y));
            }
            for (int i = w.shots.Count; i < shots.Count; i++) shots[i].enabled = false;
            shotTimer = 0.08f;
        }
    }

    void Update()
    {
        if (shotTimer > 0f && (shotTimer -= Time.deltaTime) <= 0f) foreach (var l in shots) l.enabled = false;
        for (int k = 0; k < booms.Count; k++)
        {
            if (!booms[k].activeSelf) continue;
            boomTimers[k] -= Time.deltaTime;
            // Swell to the splash radius, then vanish
            float grow = 1f - Mathf.Clamp01(boomTimers[k] / 0.35f);
            booms[k].transform.localScale = Vector3.one * DoomV2World.Splash * 2f * Mathf.Lerp(0.3f, 1f, grow);
            if (boomTimers[k] <= 0f) booms[k].SetActive(false);
        }
    }
}
