using UnityEngine;

/// <summary>
/// Builds Cube Guy's body: a 1 x 1 x 1 cube whose FRONT (+z, the way he drives) shows the
/// whole face texture, while the other five sides sample a plain corner of it.
/// Put it on the Cube Guy object (it replaces the MeshFilter's mesh).
/// </summary>
[ExecuteAlways]
[RequireComponent(typeof(MeshFilter))]
public class CubeGuyBody : MonoBehaviour
{
    [Tooltip("Part of the texture used for the plain sides (a corner of cubeface.png is plain green).")]
    public Rect plainArea = new Rect(0.02f, 0.02f, 0.04f, 0.04f);

    void OnEnable() => Build();
    void OnValidate() => Build();

    void Build()
    {
        var mesh = new Mesh { name = "CubeGuyBody" };
        var verts = new System.Collections.Generic.List<Vector3>();
        var norms = new System.Collections.Generic.List<Vector3>();
        var uvs = new System.Collections.Generic.List<Vector2>();
        var tris = new System.Collections.Generic.List<int>();

        void Face(Vector3 n, Vector3 up, bool front)
        {
            Vector3 right = Vector3.Cross(n, up);           // "right" as seen from outside the face
            Vector3 c = n * 0.5f, r = right * 0.5f, u = up * 0.5f;
            int i = verts.Count;
            verts.Add(c - r - u); verts.Add(c - r + u); verts.Add(c + r + u); verts.Add(c + r - u);
            for (int k = 0; k < 4; k++) norms.Add(n);
            if (front)
            {
                uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(0, 1)); uvs.Add(new Vector2(1, 1)); uvs.Add(new Vector2(1, 0));
            }
            else
            {
                uvs.Add(new Vector2(plainArea.xMin, plainArea.yMin)); uvs.Add(new Vector2(plainArea.xMin, plainArea.yMax));
                uvs.Add(new Vector2(plainArea.xMax, plainArea.yMax)); uvs.Add(new Vector2(plainArea.xMax, plainArea.yMin));
            }
            // Clockwise as seen from outside (Unity's front faces)
            tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
            tris.Add(i); tris.Add(i + 2); tris.Add(i + 3);
        }

        Face(Vector3.forward, Vector3.up, true);    // the face
        Face(Vector3.back, Vector3.up, false);
        Face(Vector3.right, Vector3.up, false);
        Face(Vector3.left, Vector3.up, false);
        Face(Vector3.up, Vector3.forward, false);
        Face(Vector3.down, Vector3.back, false);

        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        GetComponent<MeshFilter>().sharedMesh = mesh;
    }
}
