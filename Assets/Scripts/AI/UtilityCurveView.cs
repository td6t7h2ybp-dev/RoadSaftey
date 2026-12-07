using System.Collections.Generic;
using UnityEngine;
using RoadSafety.AI.BehaviorDesignerTasks;

namespace RoadSafety.AI
{
    /// <summary>
    /// Keeps the last evaluation of every utility option (curve, input, conditions, U) so the editor
    /// window RoadSafety > IA > Courbes des fonctions utilitaires can draw them. Nothing is shown in the
    /// game itself: the curves are a tool for the developer / the teacher, not for the child.
    /// </summary>
    public static class UtilityCurveView
    {
        public class Entry
        {
            public AnimationCurve Curve;
            public float X, Raw, U;
            /// <summary>Real value of the input at x = 1 (the right end of the X axis), in the input's unit.</summary>
            public float XMax = 1f;
            public string Input;
            public readonly List<UtilityCondition> Conditions = new List<UtilityCondition>();
        }

        private static readonly Dictionary<Object, Dictionary<string, Entry>> data = new Dictionary<Object, Dictionary<string, Entry>>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => data.Clear();

        /// <summary>Called by every CurveUtilityAction each time its utility is computed.</summary>
        public static void Report(Object agent, string option, AnimationCurve curve, float x, float raw, string input,
            List<UtilityCondition> conditions, float u, float xMax = 1f)
        {
            if (agent == null) return;
            if (!data.TryGetValue(agent, out Dictionary<string, Entry> options))
                data[agent] = options = new Dictionary<string, Entry>();
            string key = option ?? "?";
            if (!options.TryGetValue(key, out Entry e))
                options[key] = e = new Entry();
            e.Curve = curve; e.X = x; e.Raw = raw; e.U = u; e.Input = input; e.XMax = xMax;
            e.Conditions.Clear();
            e.Conditions.AddRange(conditions);
        }

        /// <summary>Forgets the options of an agent (its tree was rebuilt).</summary>
        public static void Forget(Object agent) { if (agent != null) data.Remove(agent); }

        /// <summary>The options last evaluated for the agent on this GameObject, or null.</summary>
        public static IReadOnlyDictionary<string, Entry> For(GameObject go)
        {
            if (go == null) return null;
            foreach (KeyValuePair<Object, Dictionary<string, Entry>> kv in data)
                if (kv.Key is Component c && c != null && c.gameObject == go)
                    return kv.Value;
            return null;
        }
    }
}
