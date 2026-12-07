using System.IO;
using UnityEditor;
using UnityEngine;

namespace RoadSafety.EditorTools
{
    /// <summary>Copies the realistic Mixamo people from Downloads into Resources/Models/People (Humanoid).</summary>
    public static class ImportPeople
    {
        [MenuItem("RoadSafety/Niveau/Importer les personnages")]
        private static void Import()
        {
            string dl = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile), "Downloads");
            string dst = "Assets/Art/Resources/Models/People";
            int n = 0;
            foreach (var f in new[] { "Ch01_nonPBR.fbx", "Ch13_nonPBR.fbx", "Ch17_nonPBR.fbx", "Ch41_nonPBR.fbx", "Remy.fbx" })
            {
                string from = Path.Combine(dl, f), to = Path.Combine(dst, f);
                if (!File.Exists(from) || File.Exists(to)) continue;
                File.Copy(from, to); n++;
            }
            AssetDatabase.Refresh();
            foreach (var f in new[] { "Ch01_nonPBR.fbx", "Ch13_nonPBR.fbx", "Ch17_nonPBR.fbx", "Ch41_nonPBR.fbx", "Remy.fbx" })
            {
                var imp = AssetImporter.GetAtPath(dst + "/" + f) as ModelImporter;
                if (imp == null) continue;
                imp.materialLocation = ModelImporterMaterialLocation.External;
                imp.SaveAndReimport();
                imp.ExtractTextures(dst + "/Textures");
            }
            AssetDatabase.Refresh();
            Debug.Log($"[Personnages] {n} personnages copiés dans {dst}");
        }
    }
}
