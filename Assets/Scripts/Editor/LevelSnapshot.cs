using System.IO;
using UnityEditor;
using UnityEngine;
using RoadSafety.World;

namespace RoadSafety.EditorTools
{
    /// <summary>RoadSafety > Niveau > Photo vue du dessus : saves Logs/level_top.png (whole route seen from above).</summary>
    public static class LevelSnapshot
    {
        [MenuItem("RoadSafety/Niveau/Photo vue du dessus")]
        public static void TopView()
        {
            var path = Object.FindFirstObjectByType<RoadPath>();
            float minX = -60, maxX = 60, minZ = -60, maxZ = 300;
            if (path != null && path.points.Count > 1)
            {
                minX = minZ = float.MaxValue; maxX = maxZ = float.MinValue;
                foreach (Vector3 p in path.points) { minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x); minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z); }
            }
            minX -= 40; maxX += 40; minZ -= 40; maxZ += 40;
            var go = new GameObject("TopCam") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            cam.orthographic = true;
            float w = maxX - minX, h = maxZ - minZ;
            cam.orthographicSize = Mathf.Max(h, w) * 0.5f;
            cam.transform.position = new Vector3((minX + maxX) * 0.5f, 400f, (minZ + maxZ) * 0.5f);
            cam.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            cam.nearClipPlane = 1f; cam.farClipPlane = 1000f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.2f, 0.2f, 0.25f);
            var rt = new RenderTexture(2048, 2048, 24);
            cam.targetTexture = rt;
            bool fog = RenderSettings.fog; RenderSettings.fog = false;
            cam.Render();
            RenderSettings.fog = fog;
            RenderTexture.active = rt;
            var tex = new Texture2D(2048, 2048, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 2048, 2048), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            string file = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/level_top.png"));
            File.WriteAllBytes(file, tex.EncodeToPNG());
            Object.DestroyImmediate(tex); cam.targetTexture = null; Object.DestroyImmediate(rt); Object.DestroyImmediate(go);
            Debug.Log("[Photo] " + file);
        }
    }
}
