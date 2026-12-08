using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using RoadSafety.AI;
using RoadSafety.AI.BehaviorDesignerTasks;

namespace RoadSafety.EditorTools
{
    /// <summary>
    /// RoadSafety > IA > Courbes des fonctions utilitaires
    /// Editor window (not part of the game): select a car, the traffic light or a pedestrian in the
    /// Hierarchy during Play mode to see, for each option of its Utility Selector, the curve,
    /// the current point, the input value, every condition (✓ / ✗) and the utility U.
    /// The option the Utility Selector runs (highest U) is framed in green.
    /// </summary>
    public class UtilityCurveWindow : EditorWindow
    {
        private Vector2 scroll;

        [MenuItem("RoadSafety/IA/Courbes des fonctions utilitaires")]
        public static void Open() => GetWindow<UtilityCurveWindow>("Courbes FU");

        private void OnInspectorUpdate() { if (Application.isPlaying) Repaint(); }
        private void OnSelectionChange() => Repaint();

        private void OnGUI()
        {
            GameObject go = Selection.activeGameObject;
            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("Lance le jeu (Play), puis sélectionne une voiture, le feu ou un piéton dans la Hierarchy.", MessageType.Info);
                return;
            }
            IReadOnlyDictionary<string, UtilityCurveView.Entry> options = UtilityCurveView.For(go);
            if (options == null)
            {
                EditorGUILayout.HelpBox("Sélectionne un objet qui a un Utility Selector (voiture, feu tricolore, piéton).", MessageType.Info);
                return;
            }

            EditorGUILayout.LabelField("Fonctions utilitaires : " + go.name, EditorStyles.boldLabel);
            float best = -1f;
            foreach (UtilityCurveView.Entry e in options.Values) best = Mathf.Max(best, e.U);

            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (KeyValuePair<string, UtilityCurveView.Entry> kv in options)
            {
                UtilityCurveView.Entry e = kv.Value;
                bool chosen = best > 0f && Mathf.Approximately(e.U, best);
                EditorGUILayout.Space(6);
                var style = new GUIStyle(EditorStyles.boldLabel);
                if (chosen) style.normal.textColor = new Color(0.45f, 0.85f, 0.3f);
                EditorGUILayout.LabelField((chosen ? "▶ " : "") + kv.Key + "    U = " + e.U.ToString("0.00"), style);

                Rect r = GUILayoutUtility.GetRect(position.width - 30f, 190f);
                DrawCurve(r, e, chosen);

                EditorGUILayout.LabelField("Entrée x : " + e.Input + " = " + Fmt(e.Raw) + "   (axe X de 0 à " + Fmt(e.XMax) + ")");
                EditorGUILayout.LabelField("Courbe : U = " + Mathf.Clamp01(e.Curve != null ? e.Curve.Evaluate(e.X) : 0f).ToString("0.00") +
                                           "   ×  conditions  =>  U final = " + e.U.ToString("0.00"));
                foreach (UtilityCondition c in e.Conditions)
                    EditorGUILayout.LabelField((c.Ok ? "✓ " : "✗ ") + c.Label);
            }
            EditorGUILayout.EndScrollView();
        }

        private static string Fmt(float v) => v >= 98f ? "∞ (ne vient pas)" : v.ToString(v < 10f ? "0.0" : "0");

        // styles are created lazily: EditorStyles only exists inside OnGUI
        private static GUIStyle tick, tickRight, tickCenter;
        private static GUIStyle Tick => tick ?? (tick = new GUIStyle(EditorStyles.miniLabel) { fontSize = 9, normal = { textColor = new Color(0.8f, 0.8f, 0.8f) } });
        private static GUIStyle TickRight => tickRight ?? (tickRight = new GUIStyle(Tick) { alignment = TextAnchor.MiddleRight });
        private static GUIStyle TickCenter => tickCenter ?? (tickCenter = new GUIStyle(Tick) { alignment = TextAnchor.UpperCenter });

        /// <summary>
        /// Curve with real axes: X = the game value in its own unit (0 .. XMax), Y = utility 0 .. 1,
        /// graduations on both axes and the current point with its coordinates.
        /// </summary>
        private static void DrawCurve(Rect full, UtilityCurveView.Entry e, bool chosen)
        {
            EditorGUI.DrawRect(full, new Color(0.12f, 0.14f, 0.18f));
            const float left = 38f, bottom = 30f, top = 8f, right = 14f;
            var r = new Rect(full.x + left, full.y + top, full.width - left - right, full.height - top - bottom);

            // grid + graduations
            for (int i = 0; i <= 4; i++)
            {
                float y = r.yMax - i / 4f * r.height;
                EditorGUI.DrawRect(new Rect(r.x, y, r.width, 1f), new Color(1f, 1f, 1f, i == 0 ? 0.5f : 0.08f));
                GUI.Label(new Rect(full.x, y - 7f, left - 4f, 14f), (i / 4f).ToString("0.00"), TickRight);
            }
            for (int i = 0; i <= 5; i++)
            {
                float x = r.x + i / 5f * r.width;
                EditorGUI.DrawRect(new Rect(x, r.y, 1f, r.height), new Color(1f, 1f, 1f, i == 0 ? 0.5f : 0.08f));
                GUI.Label(new Rect(x - 25f, r.yMax + 2f, 50f, 14f), Fmt(e.XMax * i / 5f), TickCenter);
            }
            GUI.Label(new Rect(r.x, r.yMax + 14f, r.width, 14f), "x : " + e.Input, TickCenter);
            GUI.Label(new Rect(full.x + 2f, full.y, 40f, 14f), "U", Tick);

            Handles.color = chosen ? new Color(0.45f, 0.85f, 0.3f) : new Color(0.4f, 0.7f, 0.95f);
            Handles.DrawSolidRectangleWithOutline(full, Color.clear, Handles.color);
            if (e.Curve == null) return;

            var pts = new Vector3[101];
            for (int i = 0; i <= 100; i++)
            {
                float t = i / 100f;
                float y = Mathf.Clamp01(e.Curve.Evaluate(t));
                pts[i] = new Vector3(r.x + t * r.width, r.yMax - y * r.height);
            }
            Handles.color = new Color(1f, 0.8f, 0.16f);
            Handles.DrawAAPolyLine(3f, pts);

            float cy = Mathf.Clamp01(e.Curve.Evaluate(e.X));
            Vector3 p = new Vector3(r.x + e.X * r.width, r.yMax - cy * r.height);
            Handles.color = new Color(1f, 1f, 1f, 0.4f);
            Handles.DrawLine(new Vector3(p.x, r.y), new Vector3(p.x, r.yMax));
            Handles.color = new Color(1f, 0.3f, 0.3f);
            Handles.DrawSolidDisc(p, Vector3.forward, 5f);
            var lbl = new Rect(Mathf.Min(p.x + 6f, r.xMax - 110f), Mathf.Max(r.y, p.y - 16f), 110f, 14f);
            GUI.Label(lbl, "(" + Fmt(e.Raw) + " ; " + cy.ToString("0.00") + ")", Tick);
        }
    }
}
