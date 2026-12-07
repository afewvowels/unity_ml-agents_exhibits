using UnityEngine;

/// <summary>
/// Edit-mode pose tuner for Handshapes.json (scene Assets/Scenes/FingerspellPoses.unity).
/// Pick a letter, drag the angles in the Inspector and the hand follows; Save writes them back to the JSON.
/// The first draft of the 26 letters was made by eye from drawings, so check them against a good ASL
/// reference, especially the look-alikes (M/N/T, A/S/E, K/V, G/H, R).
/// Retrain (or at least fine-tune with -InitFrom) after changing shapes: the brain learned the old ones.
/// </summary>
[ExecuteAlways]
public class FingerspellPoseTuner : MonoBehaviour
{
    public TextAsset handshapesJson;
    public FingerspellView view;
    public int index = 1;
    [Tooltip("The shape being edited (a copy; Save writes it to the JSON).")]
    public Handshape shape = new Handshape();

    public HandshapeSet Set { get; private set; }
    public float OverlapMm { get; private set; }

    readonly float[] q = new float[FingerspellHand.JointCount];
    FingerspellHand.Pose pose;

    void OnEnable()
    {
        // After a script reload, keep the letter being edited rather than reverting it to the file
        if (!handshapesJson) return;
        Set = HandshapeSet.Parse(handshapesJson.text);
        if (shape != null && index >= 0 && index < Set.shapes.Count && shape.letter == Set.shapes[index].letter)
        {
            Commit();
            Apply();
        }
        else Load(index);
    }

    public void Reload()
    {
        if (!handshapesJson) return;
        Set = HandshapeSet.Parse(handshapesJson.text);
        Load(index);
    }

    /// <summary>Switch letters, keeping the current letter's edits in memory (Save writes them all).</summary>
    public void Switch(int i)
    {
        Commit();
        Load(i);
    }

    public void Load(int i)
    {
        if (Set == null || Set.shapes.Count == 0) return;
        index = (i % Set.shapes.Count + Set.shapes.Count) % Set.shapes.Count;
        shape = JsonUtility.FromJson<Handshape>(JsonUtility.ToJson(Set.shapes[index]));
        Apply();
    }

    /// <summary>Copy the edited shape into the set (Save writes the set to disk).</summary>
    public void Commit()
    {
        if (Set == null || shape == null || index < 0 || index >= Set.shapes.Count) return;
        Set.shapes[index] = JsonUtility.FromJson<Handshape>(JsonUtility.ToJson(shape));
        Set.Prepare();
    }

    void OnValidate() => Apply();

    public void Apply()
    {
        if (!view || shape == null) return;
        if (pose.segA == null) pose = FingerspellHand.Pose.Make();
        shape.ToAngles(q);
        for (int j = 0; j < q.Length; j++) q[j] = Mathf.Clamp(q[j], FingerspellHand.Low[j], FingerspellHand.High[j]);
        FingerspellHand.Solve(q, ref pose);
        OverlapMm = FingerspellHand.Overlap(pose) * 1000f;
        view.Show(pose, pose);
    }
}
