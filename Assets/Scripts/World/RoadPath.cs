using System.Collections.Generic;
using UnityEngine;

namespace RoadSafety.World
{
    /// <summary>
    /// The winding main road. The level was designed on a straight road (along +Z, centre at X = 0);
    /// "road coordinates" keep that design: Z = distance along the road, X = distance from the centre line
    /// (left negative, right positive). This component maps road coordinates to the world and back, so all
    /// the game rules (scenarios, t = d / V curves, lights, NPC cars) work unchanged on a curved road.
    ///
    /// If the scene has no RoadPath, the road is the old straight one: road coordinates = world coordinates.
    /// The curve is made once in the editor (RoadSafety > Niveau > Courber la route) and saved in Main.unity.
    /// </summary>
    [DisallowMultipleComponent]
    public class RoadPath : MonoBehaviour
    {
        [Tooltip("Road Z of the first point.")]
        public float startZ;
        [Tooltip("Distance between two points of the centre line (m).")]
        public float step = 1f;
        [Tooltip("Centre line in the world, one point every 'step' metres of road.")]
        public List<Vector3> points = new List<Vector3>();
        [Tooltip("Heading of the road (degrees, 0 = +Z) at each point.")]
        public List<float> headings = new List<float>();

        private static RoadPath instance;
        private static bool searched;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { instance = null; searched = false; }

        private void OnEnable() { instance = this; searched = true; }
        private void OnDisable() { if (instance == this) { instance = null; searched = false; } }

        /// <summary>The road of the scene, or null for the old straight road.</summary>
        public static RoadPath Active
        {
            get
            {
                if (instance == null && !searched)
                {
                    searched = true;
                    instance = FindFirstObjectByType<RoadPath>();
                }
                if (instance != null && instance.points.Count < 2) return null;
                return instance;
            }
        }

        public static void Invalidate() { instance = null; searched = false; }

        public float EndZ => startZ + (points.Count - 1) * step;

        // ------------------------------------------------------------------ road -> world

        /// <summary>Centre point and heading (degrees) at road Z (extended straight past both ends).</summary>
        public void Sample(float z, out Vector3 centre, out float heading)
        {
            float f = (z - startZ) / step;
            int last = points.Count - 1;
            if (f <= 0f)
            {
                heading = headings[0];
                centre = points[0] + Quaternion.Euler(0f, heading, 0f) * Vector3.forward * (f * step);
                return;
            }
            if (f >= last)
            {
                heading = headings[last];
                centre = points[last] + Quaternion.Euler(0f, heading, 0f) * Vector3.forward * ((f - last) * step);
                return;
            }
            int i = Mathf.FloorToInt(f);
            float t = f - i;
            centre = Vector3.Lerp(points[i], points[i + 1], t);
            heading = Mathf.LerpAngle(headings[i], headings[i + 1], t);
        }

        /// <summary>World position of road coordinates (x across, y height, z along).</summary>
        public Vector3 ToWorldPoint(Vector3 road)
        {
            Sample(road.z, out Vector3 c, out float h);
            Quaternion q = Quaternion.Euler(0f, h, 0f);
            return c + q * new Vector3(road.x, 0f, 0f) + Vector3.up * road.y;
        }

        /// <summary>Rotation of the road at road Z (turns a road-space direction into the world).</summary>
        public Quaternion RotationAt(float z)
        {
            Sample(z, out _, out float h);
            return Quaternion.Euler(0f, h, 0f);
        }

        // ------------------------------------------------------------------ world -> road

        private int hint;

        /// <summary>Road coordinates of a world point (x across, y unchanged, z along).</summary>
        public Vector3 ToRoadPoint(Vector3 world)
        {
            int n = points.Count;
            int best = Mathf.Clamp(hint, 0, n - 2);
            float bestD = float.MaxValue;
            // local search around the last hit first (cheap), then a full search if it looks wrong
            for (int pass = 0; pass < 2; pass++)
            {
                int from = pass == 0 ? Mathf.Max(0, hint - 40) : 0;
                int to = pass == 0 ? Mathf.Min(n - 2, hint + 40) : n - 2;
                for (int i = from; i <= to; i++)
                {
                    float d = DistSqToSegment(world, points[i], points[i + 1]);
                    if (d < bestD) { bestD = d; best = i; }
                }
                if (pass == 0 && best > from && best < to) break;
            }
            hint = best;
            Vector3 a = points[best], b = points[best + 1];
            Vector3 ab = b - a; ab.y = 0f;
            Vector3 ap = world - a; ap.y = 0f;
            float len2 = Mathf.Max(1e-6f, ab.sqrMagnitude);
            float t = Vector3.Dot(ap, ab) / len2;
            if (best > 0 && best < n - 2) t = Mathf.Clamp01(t);
            float z = startZ + (best + t) * step;
            Vector3 right = Vector3.Cross(Vector3.up, ab.normalized);
            Vector3 foot = a + ab * t;
            Vector3 off = world - foot; off.y = 0f;
            float x = Vector3.Dot(off, right);
            return new Vector3(x, world.y, z);
        }

        private static float DistSqToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector2 P = new Vector2(p.x, p.z), A = new Vector2(a.x, a.z), B = new Vector2(b.x, b.z);
            Vector2 ab = B - A;
            float t = Mathf.Clamp01(Vector2.Dot(P - A, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
            return (A + ab * t - P).sqrMagnitude;
        }

        // ------------------------------------------------------------------ helpers used by the game

        /// <summary>Road coordinates of a world point (identity on the old straight road).</summary>
        public static Vector3 ToRoad(Vector3 world)
        {
            RoadPath p = Active;
            return p == null ? world : p.ToRoadPoint(world);
        }

        /// <summary>World position of road coordinates (identity on the old straight road).</summary>
        public static Vector3 ToWorld(Vector3 road)
        {
            RoadPath p = Active;
            return p == null ? road : p.ToWorldPoint(road);
        }

        /// <summary>Distance along the road (the old world Z).</summary>
        public static float Z(Vector3 world) => ToRoad(world).z;

        /// <summary>Distance from the centre line (the old world X).</summary>
        public static float X(Vector3 world) => ToRoad(world).x;

        /// <summary>Direction of travel of the road at a world point (the old +Z).</summary>
        public static Vector3 Forward(Vector3 world)
        {
            RoadPath p = Active;
            return p == null ? Vector3.forward : p.RotationAt(p.ToRoadPoint(world).z) * Vector3.forward;
        }

        /// <summary>Road rotation at road Z (identity on the old straight road).</summary>
        public static Quaternion Rotation(float roadZ)
        {
            RoadPath p = Active;
            return p == null ? Quaternion.identity : p.RotationAt(roadZ);
        }

        /// <summary>
        /// Moves a walker one step towards a goal given in ROAD coordinates, following the bends
        /// (on a straight road this is a plain straight step). True once arrived; worldDir = direction walked.
        /// </summary>
        public static bool StepTowards(Transform t, Vector3 roadGoal, float maxStep, out Vector3 worldDir, float arriveDistance = 0.2f)
        {
            Vector3 r = ToRoad(t.position);
            Vector3 to = roadGoal - r; to.y = 0f;
            if (to.magnitude < arriveDistance) { worldDir = Vector3.zero; return true; }
            Vector3 nr = r + Vector3.ClampMagnitude(to, maxStep);
            Vector3 w = ToWorld(new Vector3(nr.x, 0f, nr.z));
            worldDir = w - t.position; worldDir.y = 0f;
            if (worldDir.sqrMagnitude < 1e-8f) worldDir = Rotation(nr.z) * to;
            t.position = new Vector3(w.x, t.position.y, w.z);
            return false;
        }

        /// <summary>A road-space direction turned into the world at a world point.</summary>
        public static Vector3 DirectionToWorld(Vector3 worldAt, Vector3 roadDirection)
        {
            RoadPath p = Active;
            return p == null ? roadDirection : p.RotationAt(p.ToRoadPoint(worldAt).z) * roadDirection;
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.8f, 0.1f);
            for (int i = 0; i + 1 < points.Count; i++) Gizmos.DrawLine(points[i] + Vector3.up * 0.3f, points[i + 1] + Vector3.up * 0.3f);
        }
    }
}
