using System.Collections.Generic;
using UnityEngine;

// US 5.3 – "Les actions passent par une fonction utilitaire centralisée."
//
// Every Utility Selector option in the game (other cars, pedestrians, townspeople,
// café visitors, the player's hint tree) returns its score through UtilityFunctions.Score().
// The curves are the ones from the course "Fonction utilitaire":
//   - Normalize : any game number -> 0..1 so that unrelated things can be compared
//   - Linear    : U = (max - x) / max
//   - Polynomial: U = ((max - x) / max)^n   (n controls how strong the reaction is)
//   - Logistic  : U = a / (1 + e^(-b (x + c))) + d
//   - Combine   : multi-parameter decision, a product of normalised needs
namespace RoadSafety.AI
{
    public static class UtilityFunctions
    {
        // ------------------------------------------------------------------ curves

        /// <summary>Maps value from [min, max] to [0, 1] (normalisation, Remarque 2).</summary>
        public static float Normalize(float value, float min, float max)
        {
            if (Mathf.Approximately(max, min)) return value >= max ? 1f : 0f;
            return Mathf.Clamp01((value - min) / (max - min));
        }

        /// <summary>U = (max - x) / max : importance grows linearly as x gets closer to 0.</summary>
        public static float Linear(float x, float max) =>
            max <= 0f ? 0f : Mathf.Clamp01((max - x) / max);

        /// <summary>U = ((max - x) / max)^n : same, the exponent n sets how severe the reaction is.</summary>
        public static float Polynomial(float x, float max, float n) =>
            Mathf.Pow(Linear(x, max), n);

        /// <summary>
        /// Logistic function U = a / (1 + e^(-b (x + c))) + d.
        /// With b &lt; 0 the curve falls as x grows (important when close),
        /// with b &gt; 0 it rises (important when far). The middle of the curve is at x = -c.
        /// Course example: a = 1, b = -0.4, c = -20, d = 0.
        /// </summary>
        public static float Logistic(float x, float a = 1f, float b = -0.4f, float c = -20f, float d = 0f) =>
            Mathf.Clamp01(a / (1f + Mathf.Exp(-b * (x + c))) + d);

        /// <summary>Bell shape made of two logistics: important at mid distance only.</summary>
        public static float Band(float x, float near, float far, float steepness = 0.6f) =>
            Mathf.Clamp01(Logistic(x, 1f, steepness, -near) * Logistic(x, 1f, -steepness, -far));

        /// <summary>1 or 0 (a yes/no condition used inside a product).</summary>
        public static float Bool(bool condition) => condition ? 1f : 0f;

        /// <summary>Multi-parameter decision: product of the normalised factors (each 0..1).</summary>
        public static float Combine(params float[] factors)
        {
            float u = 1f;
            foreach (float f in factors) u *= Mathf.Clamp01(f);
            return u;
        }

        // ------------------------------------------------------------------ central entry point

        private static readonly Dictionary<Object, Dictionary<string, float>> last =
            new Dictionary<Object, Dictionary<string, float>>();

        /// <summary>
        /// THE utility function every action goes through: clamps the score to 0..1,
        /// remembers it (debug view / F1) and returns it to the Utility Selector.
        /// </summary>
        public static float Score(Object owner, string option, float value)
        {
            float u = float.IsNaN(value) ? 0f : Mathf.Clamp01(value);
            if (owner != null)
            {
                if (!last.TryGetValue(owner, out Dictionary<string, float> table))
                    last[owner] = table = new Dictionary<string, float>();
                table[option] = u;
            }
            return u;
        }

        /// <summary>Forgets the scores of an agent (its tree was rebuilt: old options must not win any more).</summary>
        public static void Forget(Object owner) { if (owner != null) last.Remove(owner); }

        /// <summary>The last scores of one agent (for debug drawing).</summary>
        public static IReadOnlyDictionary<string, float> LastScores(Object owner) =>
            owner != null && last.TryGetValue(owner, out Dictionary<string, float> t) ? t : null;

        /// <summary>The option with the best last score for this agent.</summary>
        public static string Best(Object owner)
        {
            IReadOnlyDictionary<string, float> t = LastScores(owner);
            if (t == null) return null;
            string best = null; float bu = -1f;
            foreach (KeyValuePair<string, float> kv in t)
                if (kv.Value > bu) { bu = kv.Value; best = kv.Key; }
            return best;
        }
    }
}
