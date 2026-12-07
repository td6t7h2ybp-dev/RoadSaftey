using System.Collections.Generic;
using UnityEngine;
using RoadSafety.AI;
using RoadSafety.AI.Pedestrians;
using RoadSafety.Core;
using RoadSafety.Player;

namespace RoadSafety.World
{
    /// <summary>
    /// Makes the town honest about where things come from:
    ///   - every other car that drives off the main street (side street, avenues) gets a real street
    ///     under its route: an asphalt strip, and the houses standing on its route are taken away,
    ///     so a car never drives out of a building;
    ///   - every person of the street gets a body the player's car can bump into (CrashFeedback),
    ///     so the car can't drive through people.
    /// Built in code at the start of the level (GameManager) and in the editor preview.
    /// </summary>
    public static class TrafficStreets
    {
        public const string RootName = "RuesDesVoitures";
        private const float MainHalfWidth = 6.5f;   // main road + kerb: already a street
        private const float StreetHalfWidth = 4.5f; // two lanes
        private const float MaxHouseSize = 30f;     // bigger than this is not one house (ground, whole blocks)

        public static void Apply()
        {
            if (GameObject.Find(RootName) != null) return;
            new GameObject(RootName);
            // Cars whose route leaves the main street (old side street, avenues of the town) drive
            // through the houses of the bent street: they are taken out. The cars of the main street
            // stay, and only ever appear out of sight (NpcCar), never out of a wall.
            int off = 0;
            foreach (NpcCar car in Object.FindObjectsByType<NpcCar>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                car.GetPath(out Vector3 a, out Vector3 b);
                if (Mathf.Abs(a.x) <= MainHalfWidth && Mathf.Abs(b.x) <= MainHalfWidth) continue;
                EditorPreviewLog.SetActive(car.gameObject, false);
                off++;
            }
            Debug.Log($"[Rues] {off} voiture(s) hors de la rue principale retirée(s).");

            // the only bus of the street is the parked one of the bus scenario: a moving car that got
            // a bus model ("Voitures réelles") goes back to its own car model
            foreach (NpcCar car in Object.FindObjectsByType<NpcCar>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                Transform real = car.transform.Find("Model_Real");
                if (real == null) continue;
                bool bus = false;
                foreach (Transform t in real.GetComponentsInChildren<Transform>(true))
                    if (t.name.ToLowerInvariant().Contains("bus")) { bus = true; break; }
                if (!bus) continue;
                EditorPreviewLog.SetActive(real.gameObject, false);
                Transform model = car.transform.Find("Model");
                if (model != null)
                    foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true)) EditorPreviewLog.SetEnabled(r, true);
                Debug.Log($"[Rues] {car.name} n'est plus un bus (un seul bus : celui à l'arrêt).");
            }
        }

        /// <summary>
        /// The evaluation scenarios (old man, hesitant walker, child, pedestrian behind the bus) were placed
        /// on the old straight street: their positions are road coordinates. When a scenario stands away
        /// from the real (bent) road, every object of its group is moved onto the road at the same place.
        /// </summary>
        public static void PlaceScenarios()
        {
            if (RoadPath.Active == null) return;
            foreach (PedestrianAgent a in Object.FindObjectsByType<PedestrianAgent>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (a.kind == PedestrianKind.BehindTheBus) continue; // stays with its bus
                if (a.startKerb == null || a.farKerb == null) continue;
                Vector3 road = RoadPath.ToRoad(a.transform.position);
                if (Mathf.Abs(road.x) < 7.5f) continue; // already by the road
                float side = road.x >= 0f ? 1f : -1f;
                Move(a.startKerb, RoadPath.ToWorld(new Vector3(side * 5.6f, a.startKerb.position.y, road.z)));
                Move(a.farKerb, RoadPath.ToWorld(new Vector3(-side * 5.6f, a.farKerb.position.y, road.z)));
                Move(a.transform, RoadPath.ToWorld(new Vector3(side * 6.4f, a.transform.position.y, road.z)));
                var nav = a.GetComponent<UnityEngine.AI.NavMeshAgent>();
                if (nav != null && nav.isOnNavMesh) nav.Warp(a.transform.position);
                Debug.Log($"[Scénarios] {a.name} placé au bord de la vraie route (z = {road.z:0}).");
            }
        }

        private static void Move(Transform t, Vector3 world)
        {
            Vector3 p = t.position; Quaternion q = t.rotation;
            EditorPreviewLog.Record(() => { if (t != null) t.SetPositionAndRotation(p, q); });
            t.position = world;
        }

        /// <summary>Gives every person of the street a body the player's car bumps into.</summary>
        public static void GiveBodies()
        {
            foreach (Townsperson t in Object.FindObjectsByType<Townsperson>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Body(t.gameObject);
            foreach (CafeVisitor v in Object.FindObjectsByType<CafeVisitor>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Body(v.gameObject);
            foreach (PedestrianAgent p in Object.FindObjectsByType<PedestrianAgent>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Body(p.gameObject);
        }

        private static void Body(GameObject go)
        {
            if (go.GetComponent<NpcBody>() != null) return;
            go.AddComponent<NpcBody>();
            go.layer = 2; // Ignore Raycast: nobody's ray checks see these bodies, only the car's own trigger
            var cap = go.AddComponent<CapsuleCollider>();
            cap.isTrigger = true; // people are never pushed; the car stops (CrashFeedback)
            cap.radius = 0.3f;
            cap.height = 1.7f;
            cap.center = new Vector3(0f, 0.85f, 0f);
            Bounds b = BoundsOf(go.transform);
            if (b.size.y > 0.5f && b.size.y < 4f)
            {
                cap.height = b.size.y;
                cap.center = go.transform.InverseTransformPoint(b.center);
                cap.center = new Vector3(0f, cap.center.y, 0f);
            }
        }

        // ------------------------------------------------------------------ helpers

        private static bool IsBuildingPart(Renderer r)
        {
            Material m = r.sharedMaterial;
            if (m == null) return false;
            string n = m.name;
            if (!(n.StartsWith("M_Wall") || n.StartsWith("M_Door") || n.StartsWith("M_Window") || n.StartsWith("M_Roof") || n.StartsWith("M_Balcony")))
                return false;
            return r.GetComponentInParent<Vehicle>() == null && r.GetComponentInParent<CarInterior>() == null
                   && r.GetComponentInParent<Townsperson>() == null && r.GetComponentInParent<PedestrianAgent>() == null;
        }

        /// <summary>The biggest group above this part that is still one house.</summary>
        private static Transform HouseOf(Transform part)
        {
            Transform best = null;
            for (Transform t = part; t != null; t = t.parent)
            {
                if (t.GetComponentInChildren<Vehicle>(true) != null || t.GetComponentInChildren<Townsperson>(true) != null
                    || t.GetComponentInChildren<PedestrianAgent>(true) != null || t.GetComponentInChildren<Camera>(true) != null)
                    break;
                Bounds b = BoundsOf(t);
                if (b.size.x > MaxHouseSize || b.size.z > MaxHouseSize) break;
                best = t;
            }
            return best;
        }

        private static bool OnARoute(Bounds b, List<List<Vector3>> routes)
        {
            Vector3 c = RoadPath.ToRoad(b.center);
            float r = Mathf.Max(b.extents.x, b.extents.z) * 0.6f; // a bit forgiving with corners
            foreach (List<Vector3> route in routes)
                for (int i = 0; i < route.Count - 1; i++)
                {
                    Vector2 a = new Vector2(route[i].x, route[i].z), d = new Vector2(route[i + 1].x, route[i + 1].z) - a;
                    Vector2 p = new Vector2(c.x, c.z);
                    float t = Mathf.Clamp01(Vector2.Dot(p - a, d) / Mathf.Max(1e-4f, d.sqrMagnitude));
                    if ((a + d * t - p).magnitude < StreetHalfWidth + r) return true;
                }
            return false;
        }

        private static Bounds BoundsOf(Transform t)
        {
            Renderer[] rs = t.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(t.position, Vector3.zero);
            Bounds b = rs[0].bounds;
            for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
            return b;
        }

        private static Material FindAsphalt()
        {
            foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                if (r.sharedMaterial != null && r.sharedMaterial.name.StartsWith("M_Asphalt"))
                    return r.sharedMaterial;
            var m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "M_AsphaltStreet" };
            m.color = new Color(0.3f, 0.3f, 0.32f);
            return m;
        }

        /// <summary>A flat asphalt ribbon along a route (road coordinates), following the bent town.</summary>
        private static void Strip(List<Vector3> route, Transform parent, Material mat)
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            float v = 0f;
            for (int i = 0; i < route.Count; i++)
            {
                Vector3 p = route[i];
                Vector3 next = route[Mathf.Min(i + 1, route.Count - 1)], prev = route[Mathf.Max(i - 1, 0)];
                Vector3 dir = next - prev; dir.y = 0f; dir.Normalize();
                Vector3 side = new Vector3(dir.z, 0f, -dir.x) * StreetHalfWidth;
                verts.Add(RoadPath.ToWorld(new Vector3(p.x, 0.03f, p.z) - side));
                verts.Add(RoadPath.ToWorld(new Vector3(p.x, 0.03f, p.z) + side));
                if (i > 0) v += Vector3.Distance(route[i], route[i - 1]);
                uvs.Add(new Vector2(0f, v / 4f));
                uvs.Add(new Vector2(StreetHalfWidth / 2f, v / 4f));
                if (i > 0)
                {
                    int k = verts.Count - 4;
                    tris.AddRange(new[] { k, k + 2, k + 1, k + 1, k + 2, k + 3 });
                }
            }
            var mesh = new Mesh { name = "RueVoitures" };
            mesh.hideFlags = HideFlags.DontSave;
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var go = new GameObject("Rue");
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        }
    }

    /// <summary>Marks a person of the street that the player's car bumps into.</summary>
    public class NpcBody : MonoBehaviour { }
}
