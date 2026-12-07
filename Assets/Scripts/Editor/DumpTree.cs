using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace RoadSafety.EditorTools
{
    public static class DumpTree
    {
        [MenuItem("RoadSafety/Niveau/Arbre du joueur")]
        private static void Dump()
        {
            var sb = new StringBuilder();
            var p = GameObject.Find("Player");
            if (p != null) Walk(p.transform, 0, sb);
            File.WriteAllText(Path.Combine(Directory.GetCurrentDirectory(), "Logs", "player_tree.txt"), sb.ToString());
            Debug.Log("[Arbre] Logs/player_tree.txt");
        }

        private static void Walk(Transform t, int d, StringBuilder sb)
        {
            if (d > 5) return;
            var r = t.GetComponent<Renderer>();
            string b = r != null ? $" R({r.bounds.size.x:0.00},{r.bounds.size.y:0.00},{r.bounds.size.z:0.00}) {(r.enabled && t.gameObject.activeInHierarchy ? "on" : "off")}" : "";
            sb.AppendLine(new string(' ', d * 2) + t.name + $" lp({t.localPosition.x:0.00},{t.localPosition.y:0.00},{t.localPosition.z:0.00})" + b);
            foreach (Transform c in t) Walk(c, d + 1, sb);
        }
    }
}
