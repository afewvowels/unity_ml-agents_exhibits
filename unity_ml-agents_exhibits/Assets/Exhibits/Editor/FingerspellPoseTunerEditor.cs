using System.IO;
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(FingerspellPoseTuner))]
public class FingerspellPoseTunerEditor : Editor
{
    public override void OnInspectorGUI()
    {
        var t = (FingerspellPoseTuner)target;
        if (t.Set == null) t.Reload();

        if (t.Set != null && t.Set.shapes.Count > 0)
        {
            var names = new string[t.Set.shapes.Count];
            for (int i = 0; i < names.Length; i++) names[i] = t.Set.shapes[i].letter;

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("◀", GUILayout.Width(40))) { Undo.RecordObject(t, "Letter"); t.Switch(t.index - 1); }
            int pick = EditorGUILayout.Popup(t.index, names);
            if (pick != t.index) { Undo.RecordObject(t, "Letter"); t.Switch(pick); }
            if (GUILayout.Button("▶", GUILayout.Width(40))) { Undo.RecordObject(t, "Letter"); t.Switch(t.index + 1); }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.HelpBox($"Overlap between digits: {t.OverlapMm:0.0} mm " +
                                    "(a tucked thumb, as in M, N and T, is fine; the agent is only penalised beyond the target's own).",
                                    t.OverlapMm > 5f ? MessageType.Warning : MessageType.Info);
        }

        EditorGUI.BeginChangeCheck();
        DrawDefaultInspector();
        if (EditorGUI.EndChangeCheck()) t.Apply();

        EditorGUILayout.Space();
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Revert to file")) t.Reload();
        if (GUILayout.Button("Save to Handshapes.json"))
        {
            t.Commit();
            string path = AssetDatabase.GetAssetPath(t.handshapesJson);
            File.WriteAllText(path, t.Set.ToJson());
            AssetDatabase.ImportAsset(path);
            Debug.Log($"[Fingerspell] Saved '{t.shape.letter}' to {path}. Copy the JSON to the website too " +
                      "(games-src/fingerspell) and retrain or fine-tune.");
        }
        EditorGUILayout.EndHorizontal();
        EditorGUILayout.HelpBox("Angles are degrees. Joint limits are in FingerspellHand.cs; values outside them are clamped.\n" +
                                "Edits to every letter are kept while you switch between them; Save writes them all. Revert to file throws away unsaved edits.",
                                MessageType.None);
    }
}
