using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// One maze: owns the MazeWorld and draws it. Walls are one generated mesh, the floor is a quad whose
/// texture has one pixel per cell (start, goal and the agent's trail of visits), and the goal marker
/// moves to the goal cell. The maze is centred on this transform; one cell is cellSize metres.
/// Nothing here has a collider: MazeWorld does all the collision in plain math.
/// </summary>
public class MazeArea : MonoBehaviour
{
    [Tooltip("Metres per cell.")]
    public float cellSize = 2f;
    public float wallHeight = 1.1f;
    [Tooltip("0 = a different random seed per area.")]
    public int seed = 0;

    [Header("Parts (set by Exhibits > Create Scene > Maze)")]
    public MeshFilter walls;
    public Renderer floor;
    public Transform goalMarker;
    [Tooltip("Spins and bobs above the goal pad.")]
    public Transform goalGem;

    [Header("Floor colours")]
    public Color floorColor = new Color(0.86f, 0.84f, 0.79f);
    public Color trailColor = new Color(0.45f, 0.62f, 0.95f);
    public Color startColor = new Color(0.62f, 0.85f, 0.6f);
    public Color goalColor = new Color(1f, 0.82f, 0.3f);
    [Tooltip("Tint the cells the agent has been through (its memory), deeper for more visits.")]
    public bool showTrail = true;

    MazeWorld world;
    Mesh wallMesh;
    Texture2D floorTex;
    Material floorMat;

    public MazeWorld World
    {
        get
        {
            if (world == null) world = new MazeWorld(seed != 0 ? seed : Random.Range(1, int.MaxValue));
            return world;
        }
    }

    /// <summary>Maze coordinates (cells) to this area's local space (metres).</summary>
    public Vector3 ToLocal(float x, float y)
    {
        float half = World.Size * 0.5f;
        return new Vector3((x - half) * cellSize, 0f, (y - half) * cellSize);
    }

    public Vector3 ToWorld(float x, float y) => transform.TransformPoint(ToLocal(x, y));

    public void NewMaze(int size, float braid)
    {
        World.Generate(size, braid);
        BuildWalls();
        BuildFloor();
        if (goalMarker)
        {
            World.CellCentre(World.Goal, out float gx, out float gy);
            goalMarker.localPosition = ToLocal(gx, gy);
        }
    }

    /// <summary>Call when the agent enters a cell, to update its trail.</summary>
    public void MarkVisit(int cell)
    {
        if (!floorTex || !showTrail) return;
        int n = World.Size;
        floorTex.SetPixel(cell % n, cell / n, CellColor(cell));
        floorTex.Apply(false);
    }

    void Update()
    {
        if (goalGem)
        {
            goalGem.localRotation = Quaternion.Euler(45f, Time.time * 90f, 45f);
            goalGem.localPosition = new Vector3(0f, 0.9f + 0.12f * Mathf.Sin(Time.time * 2.5f), 0f);
        }
    }

    Color CellColor(int c)
    {
        if (c == World.Goal) return goalColor;
        int v = World.Visits[c];
        if (showTrail && v > 0) return Color.Lerp(floorColor, trailColor, Mathf.Min(v, 4) / 4f * 0.85f + 0.15f);
        if (c == World.Start) return startColor;
        return floorColor;
    }

    void BuildFloor()
    {
        if (!floor) return;
        int n = World.Size;
        if (!floorTex || floorTex.width != n)
        {
            if (floorTex) Destroy(floorTex);
            floorTex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        }
        for (int c = 0; c < n * n; c++) floorTex.SetPixel(c % n, c / n, CellColor(c));
        floorTex.Apply(false);
        if (!floorMat) floorMat = floor.material; // per-area instance
        floorMat.mainTexture = floorTex;
        floorMat.color = Color.white;
        var t = floor.transform;
        t.localPosition = new Vector3(0f, 0f, 0f);
        t.localRotation = Quaternion.Euler(90f, 0f, 0f); // quad faces up; texture x = east, y = north
        t.localScale = new Vector3(n * cellSize, n * cellSize, 1f);
    }

    readonly List<Vector3> verts = new List<Vector3>();
    readonly List<Vector3> norms = new List<Vector3>();
    readonly List<int> tris = new List<int>();
    readonly List<(float ax, float ay, float bx, float by)> segs = new List<(float, float, float, float)>(2);

    void BuildWalls()
    {
        if (!walls) return;
        verts.Clear(); norms.Clear(); tris.Clear();
        int n = World.Size;
        float t = MazeWorld.WallHalf;
        for (int j = 0; j <= n; j++)
            for (int i = 0; i <= n; i++)
            {
                World.OwnedWalls(i, j, segs);
                foreach (var s in segs)
                {
                    // the wall, thickened and lengthened by WallHalf so the corners close
                    Vector3 a = ToLocal(Mathf.Min(s.ax, s.bx) - t, Mathf.Min(s.ay, s.by) - t);
                    Vector3 b = ToLocal(Mathf.Max(s.ax, s.bx) + t, Mathf.Max(s.ay, s.by) + t);
                    AddBox(new Vector3(a.x, 0f, a.z), new Vector3(b.x, wallHeight, b.z));
                }
            }
        if (!wallMesh)
        {
            wallMesh = new Mesh { name = "MazeWalls" };
            wallMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        }
        wallMesh.Clear();
        wallMesh.SetVertices(verts);
        wallMesh.SetNormals(norms);
        wallMesh.SetTriangles(tris, 0);
        wallMesh.RecalculateBounds();
        walls.sharedMesh = wallMesh;
        walls.transform.localPosition = Vector3.zero;
        walls.transform.localRotation = Quaternion.identity;
        walls.transform.localScale = Vector3.one;
    }

    void AddBox(Vector3 min, Vector3 max)
    {
        // six faces, four vertices each, so the normals are flat
        Face(new Vector3(min.x, max.y, min.z), new Vector3(min.x, max.y, max.z), new Vector3(max.x, max.y, max.z), new Vector3(max.x, max.y, min.z), Vector3.up);
        Face(new Vector3(min.x, min.y, min.z), new Vector3(max.x, min.y, min.z), new Vector3(max.x, min.y, max.z), new Vector3(min.x, min.y, max.z), Vector3.down);
        Face(new Vector3(min.x, min.y, max.z), new Vector3(max.x, min.y, max.z), new Vector3(max.x, max.y, max.z), new Vector3(min.x, max.y, max.z), Vector3.forward);
        Face(new Vector3(max.x, min.y, min.z), new Vector3(min.x, min.y, min.z), new Vector3(min.x, max.y, min.z), new Vector3(max.x, max.y, min.z), Vector3.back);
        Face(new Vector3(max.x, min.y, max.z), new Vector3(max.x, min.y, min.z), new Vector3(max.x, max.y, min.z), new Vector3(max.x, max.y, max.z), Vector3.right);
        Face(new Vector3(min.x, min.y, min.z), new Vector3(min.x, min.y, max.z), new Vector3(min.x, max.y, max.z), new Vector3(min.x, max.y, min.z), Vector3.left);
    }

    void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
    {
        int k = verts.Count;
        verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);
        for (int i = 0; i < 4; i++) norms.Add(normal);
        // wound so the face is seen from the normal side (in Unity, Cross(b - a, c - a) points at the viewer)
        if (Vector3.Dot(Vector3.Cross(b - a, c - a), normal) > 0f)
        {
            tris.Add(k); tris.Add(k + 1); tris.Add(k + 2);
            tris.Add(k); tris.Add(k + 2); tris.Add(k + 3);
        }
        else
        {
            tris.Add(k); tris.Add(k + 2); tris.Add(k + 1);
            tris.Add(k); tris.Add(k + 3); tris.Add(k + 2);
        }
    }

    void OnDestroy()
    {
        if (wallMesh) Destroy(wallMesh);
        if (floorTex) Destroy(floorTex);
        if (floorMat) Destroy(floorMat);
    }
}
