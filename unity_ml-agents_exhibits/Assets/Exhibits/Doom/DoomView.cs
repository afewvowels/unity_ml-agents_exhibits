using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Draws a DoomWorld: floors, walls, the exit, health pickups, enemies and the agent.
/// The level changes every episode, so pieces are pooled and re-laid each time.
/// Everything is placed relative to this object (one area). World (x, y) -> local (x, height, y).
/// Assign materials in the Inspector; any left empty use Unity's default.
/// </summary>
public class DoomView : MonoBehaviour
{
    [Header("The agent's model (a child of this area)")]
    public Transform agent;

    [Header("Materials")]
    public Material floorMaterial;
    public Material wallMaterial;
    public Material exitMaterial;
    [Tooltip("The exit while enemies are still alive. Leave empty to just dim it.")]
    public Material exitLockedMaterial;
    public Material pickupMaterial;
    public Material enemyMaterial;
    public Material shotMaterial;

    public float wallHeight = 2f;

    Transform root;
    readonly List<GameObject> floors = new List<GameObject>(), walls = new List<GameObject>();
    readonly List<GameObject> enemies = new List<GameObject>(), pickups = new List<GameObject>();
    GameObject exit;
    LineRenderer shot;
    float shotTimer;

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
            if (m) go.GetComponent<Renderer>().sharedMaterial = m;
            pool.Add(go);
        }
        pool[i].SetActive(true);
        return pool[i];
    }

    static void HideFrom(List<GameObject> pool, int count)
    {
        for (int i = count; i < pool.Count; i++) pool[i].SetActive(false);
    }

    public void Rebuild(DoomWorld w)
    {
        EnsureRoot();
        float s = DoomWorld.SquareSize;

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
            if (exitMaterial) exit.GetComponent<Renderer>().sharedMaterial = exitMaterial;
        }
        exit.transform.localPosition = new Vector3(w.exit.x, 0.05f, w.exit.y);
        exit.transform.localScale = new Vector3(DoomWorld.ExitRadius * 2f, 0.05f, DoomWorld.ExitRadius * 2f);

        for (int i = 0; i < w.pickups.Count; i++)
        {
            var t = Piece(pickups, i, PrimitiveType.Cube, "Health", pickupMaterial).transform;
            t.localPosition = new Vector3(w.pickups[i].p.x, 0.4f, w.pickups[i].p.y);
            t.localScale = Vector3.one * DoomWorld.PickupRadius * 1.6f;
        }
        HideFrom(pickups, w.pickups.Count);

        for (int i = 0; i < w.enemies.Count; i++)
        {
            var t = Piece(enemies, i, PrimitiveType.Capsule, "Enemy", enemyMaterial).transform;
            t.localScale = new Vector3(DoomWorld.EnemyRadius * 2f, 0.9f, DoomWorld.EnemyRadius * 2f);
        }
        HideFrom(enemies, w.enemies.Count);

        if (!shot)
        {
            var go = new GameObject("Shot");
            go.transform.SetParent(root, false);
            shot = go.AddComponent<LineRenderer>();
            shot.useWorldSpace = false;
            shot.positionCount = 2;
            shot.startWidth = shot.endWidth = 0.06f;
            if (shotMaterial) shot.sharedMaterial = shotMaterial;
        }
        shot.enabled = false;
        Sync(w);
    }

    public void Sync(DoomWorld w)
    {
        if (exit)
        {
            var r = exit.GetComponent<Renderer>();
            if (exitLockedMaterial && exitMaterial) r.sharedMaterial = w.ExitOpen ? exitMaterial : exitLockedMaterial;
            exit.transform.localScale = new Vector3(DoomWorld.ExitRadius * 2f, w.ExitOpen ? 0.05f : 0.02f, DoomWorld.ExitRadius * 2f);
        }
        if (agent)
        {
            agent.localPosition = new Vector3(w.agentPos.x, 0f, w.agentPos.y);
            agent.localRotation = Quaternion.Euler(0f, w.heading * Mathf.Rad2Deg, 0f);
        }
        for (int i = 0; i < w.enemies.Count && i < enemies.Count; i++)
        {
            var e = w.enemies[i];
            enemies[i].SetActive(e.alive);
            if (e.alive) enemies[i].transform.localPosition = new Vector3(e.p.x, 0.9f, e.p.y);
        }
        for (int i = 0; i < w.pickups.Count && i < pickups.Count; i++)
        {
            pickups[i].SetActive(!w.pickups[i].taken);
            pickups[i].transform.localRotation = Quaternion.Euler(0f, Time.time * 90f, 0f);
        }

        if (w.fired && shot)
        {
            shot.enabled = true;
            shot.SetPosition(0, new Vector3(w.agentPos.x, 1f, w.agentPos.y));
            shot.SetPosition(1, new Vector3(w.shotEnd.x, 1f, w.shotEnd.y));
            shotTimer = 0.08f;
        }
    }

    void Update()
    {
        if (shot && shot.enabled && (shotTimer -= Time.deltaTime) <= 0f) shot.enabled = false;
    }
}
