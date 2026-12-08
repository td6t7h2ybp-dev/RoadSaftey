using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using RoadSafety.AI.Pedestrians;

namespace RoadSafety.EditorTools
{
    // Ponctuel : piéton distrait au début du parcours (apparaît après la ceinture),
    // personne âgée plus loin, sauvegarde puis se supprime.
    public static class Ceinture
    {
        [MenuItem("RoadSafety/Personne âgée après la ceinture")]
        static void Executer()
        {
            if (Application.isPlaying) return;
            void Z(string chemin, float z)
            {
                GameObject go = GameObject.Find(chemin);
                if (go == null) return;
                Undo.RecordObject(go.transform, "Placer");
                Vector3 p = go.transform.position; p.z = z; go.transform.position = p;
            }
            Z("NPC Scenarios/3_OldMan", -25f);
            Z("NPC Scenarios/1_DistractedPedestrian", 52f);
            Z("NPC Scenarios/2_UnpredictableChild", 78f);
            foreach (PedestrianAgent a in Object.FindObjectsByType<PedestrianAgent>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                Undo.RecordObject(a, "Apparition");
                a.apparaitApresCeinture = a.kind == PedestrianKind.OldMan;
                a.traverseApresCeinture = a.kind == PedestrianKind.OldMan;
                a.delaiApresCeinture = 2f;
                EditorUtility.SetDirty(a);
            }
            var scene = EditorSceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.MoveAssetToTrash("Assets/Scripts/Editor/Ceinture.cs");
            Debug.Log("[Ceinture] Personne âgée à z -25 (traverse 2 s après la ceinture), piéton distrait à z 52 (après le feu), enfant à z 78.");
        }
    }
}
