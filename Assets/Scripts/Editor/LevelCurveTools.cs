using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using RoadSafety.World;

namespace RoadSafety.EditorTools
{
    /// <summary>
    /// One-time level tools (run from the menu, the result is saved in the open scene):
    ///   RoadSafety > Niveau > Courber la route      bends the whole straight street into a winding road
    ///   RoadSafety > Niveau > Voitures réelles       gives every AI car a real 3D model (Kenney kits)
    /// Nothing is generated while the game runs: everything ends up as normal objects in Main.unity
    /// that can be moved by hand afterwards.
    /// </summary>
    public static class LevelCurveTools
    {
        // ------------------------------------------------------------------ shape of the road
        // A town route that really turns: straight streets joined by corners (degrees, radius in m).
        // Positive = turns right. The first stretch stays straight so the player starts calmly.
        private static readonly (float straight, float turn, float radius)[] Route =
        {
            // a "staircase" through town: the road always moves on, it never comes back near itself
            (40f,  90f, 35f),   // right at the first corner
            (60f, -90f, 35f),   // left: on again
            (50f, -60f, 40f),   // gentle left bend
            (60f,  60f, 40f),   // and back
            (50f,  90f, 35f),   // right
            (60f, -90f, 35f),   // left
            (80f,   0f, 35f),
        };
        private const float LongPiece = 12f;      // longer than this along the road: bent piece by piece
        private const string MeshFolder = "Assets/Art/RouteCourbe";

        /// <summary>Heading (degrees) of the road at distance d after the start of the street.</summary>
        private static float Heading(float z, float zStart)
        {
            float d = z - zStart, h = 0f;
            if (d <= 0f) return 0f;
            foreach (var seg in Route)
            {
                if (d <= seg.straight) return h;
                d -= seg.straight;
                float arc = Mathf.Abs(seg.turn) * Mathf.Deg2Rad * seg.radius;
                if (arc > 0f && d <= arc) return h + seg.turn * (d / arc);
                d -= arc;
                h += seg.turn;
            }
            return h;
        }

        [MenuItem("RoadSafety/Niveau/Courber la route")]
        public static void BendRoad()
        {
            if (Object.FindFirstObjectByType<RoadPath>() != null)
            {
                EditorUtility.DisplayDialog("Courber la route", "La route est déjà courbée (un RoadPath existe dans la scène).", "OK");
                return;
            }
            if (!EditorUtility.DisplayDialog("Courber la route",
                    "Toute la rue droite de la scène ouverte va être courbée (bâtiments, trottoirs, passages, PNJ, voitures).\n" +
                    "Faites une sauvegarde avant. Continuer ?", "Courber", "Annuler"))
                return;

            var scene = EditorSceneManager.GetActiveScene();
            var roots = scene.GetRootGameObjects();
            movedUnits.Clear();
            movedRoad.Clear();

            // 1. how long is the street?
            float zMin = float.MaxValue, zMax = float.MinValue;
            foreach (GameObject r in roots)
                foreach (Renderer rd in r.GetComponentsInChildren<Renderer>(true))
                {
                    Bounds b = rd.bounds;
                    if (Mathf.Abs(b.center.x) > 25f || b.size.x > 200f) continue;
                    zMin = Mathf.Min(zMin, b.min.z);
                    zMax = Mathf.Max(zMax, b.max.z);
                }
            if (zMin > zMax) { Debug.LogError("[Courber] Aucune rue trouvée."); return; }
            float zStart = Mathf.Max(zMin, -60f);
            routeStart = zStart;
            streetMin = zMin; streetMax = zMax;
            zMin -= 40f; zMax += 80f;

            // 2. the centre line (the start of the street stays where it is)
            var pathGo = new GameObject("RoutePrincipale (RoadPath)");
            Undo.RegisterCreatedObjectUndo(pathGo, "Courber la route");
            var path = pathGo.AddComponent<RoadPath>();
            path.step = 1f;
            int n0 = Mathf.CeilToInt(-zMin), n1 = Mathf.CeilToInt(zMax);
            var fwd = new List<Vector3>(); var fwdH = new List<float>();
            Vector3 p = Vector3.zero;
            for (int i = 0; i <= n1; i++)
            {
                float z = i, h = Heading(z, zStart);
                fwd.Add(p); fwdH.Add(h);
                p += Quaternion.Euler(0f, Heading(z + 0.5f, zStart), 0f) * Vector3.forward;
            }
            var back = new List<Vector3>(); var backH = new List<float>();
            p = Vector3.zero;
            for (int i = 1; i <= n0; i++)
            {
                p -= Quaternion.Euler(0f, Heading(-i + 0.5f, zStart), 0f) * Vector3.forward;
                back.Add(p); backH.Add(Heading(-i, zStart));
            }
            back.Reverse(); backH.Reverse();
            path.startZ = -n0;
            path.points = back.Concat(fwd).ToList();
            path.headings = backH.Concat(fwdH).ToList();
            RoadPath.Invalidate();

            // 3. bend every object of the scene
            Directory.CreateDirectory(MeshFolder);
            var report = new List<string>();
            int moved = 0, bent = 0;
            foreach (GameObject r in roots)
            {
                if (r == pathGo) continue;
                try { Process(r.transform, path, report, ref moved, ref bent); }
                catch (System.Exception e) { report.Add($"  ERREUR sur {r.name} : {e.Message}"); Debug.LogException(e); }
            }

            int hidden = 0;
            // 1. what would fold behind the inside of a corner (houses, walls, props far from the road) goes
            foreach (var u in movedRoad)
            {
                if (u.t == null) continue;
                bool farBackdrop = Mathf.Abs(u.x) > 32f && u.t.GetComponentInChildren<Renderer>(true) != null
                                   && u.t.GetComponentInChildren<Light>(true) == null && u.t.GetComponentInChildren<Camera>(true) == null;
                if (!farBackdrop && !InsideCorner(u.x, u.z)) continue;
                if (u.t.GetComponentInChildren<RoadSafety.AI.Pedestrians.PedestrianAgent>(true) != null) continue; // never a scenario
                Undo.RecordObject(u.t.gameObject, "Courber la route");
                u.t.gameObject.SetActive(false);
                hidden++;
            }
            // 2. houses that still overlap a neighbour
            hidden += CullOverlaps(movedRoad, path, report);
            int added = FillStreets(path, report);
            report.Insert(0, $"  {added} maisons ajoutées pour remplir les rues");
            movedRoad.Clear();
            StretchGround(roots, path, report);
            movedUnits.Clear();

            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Courber] Route courbée : {moved} objets déplacés, {bent} bandes recourbées, {hidden} bâtiments cachés dans les coins, {added} maisons ajoutées le long des rues.\n" + string.Join("\n", report));
            EditorUtility.DisplayDialog("Courber la route",
                $"Terminé : {moved} objets déplacés, {bent} bandes recourbées.\n\n" +
                "Il reste à refaire le NavMesh des piétons (Bake) puis à sauvegarder la scène.", "OK");
        }

        private static void Process(Transform t, RoadPath path, List<string> report, ref int moved, ref int bent)
        {
            if (t.GetComponent<RectTransform>() != null || t.GetComponent<Canvas>() != null) return;
            Light l = t.GetComponent<Light>();
            if (l != null && l.type == LightType.Directional) return;
            if (t.GetComponent<Camera>() != null && t.parent == null && t.GetComponentInChildren<Renderer>() == null) { MoveUnit(t, t.position, path); moved++; return; }

            if (!SubtreeBounds(t, out Bounds b))
            {
                if (t.childCount > 0)
                    foreach (Transform c in t.Cast<Transform>().ToList()) Process(c, path, report, ref moved, ref bent);
                else { MoveUnit(t, t.position, path); moved++; }
                return;
            }

            if (b.size.z <= LongPiece) { MoveUnit(t, b.center, path); moved++; return; }

            // long: bend its own strip (if any) and look at the children one by one
            Renderer own = t.GetComponent<Renderer>();
            if (own != null)
            {
                Bounds ob = own.bounds;
                bool hugeGround = ob.size.x > 150f && ob.size.y < 2f;
                if (IsBoxLike(t) && Mathf.Abs(ob.center.x) + ob.extents.x < 26f) { BendStrip(t, path); bent++; }
                else if (!hugeGround && t.childCount == 0 && Mathf.Max(ob.size.x, ob.size.z) < 45f)
                {
                    // a big building or its roof, a lawn (school, mosque, garden...): moves and turns as one piece
                    MoveUnit(t, ob.center, path); moved++;
                }
                else if (!hugeGround && t.childCount == 0)
                {
                    // a long flat/thin straight piece far from the road would cut across the bends: it goes
                    Undo.RecordObject(t.gameObject, "Courber la route");
                    t.gameObject.SetActive(false);
                    report.Add($"  caché (long et loin de la route) : {Path(t)}");
                }
            }
            if (t.childCount > 0)
                foreach (Transform c in t.Cast<Transform>().ToList()) Process(c, path, report, ref moved, ref bent);
            else if (own == null)
            {
                // long collider without renderer (walls at the road edges)
                if (IsBoxLike(t)) { BendStrip(t, path); bent++; }
                else report.Add($"  laissé droit : {Path(t)}");
            }
        }

        private static bool SubtreeBounds(Transform t, out Bounds b)
        {
            b = default; bool any = false;
            foreach (Renderer r in t.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            foreach (Collider c in t.GetComponentsInChildren<Collider>(true))
            {
                if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
            }
            return any;
        }

        private static float routeStart, streetMin, streetMax;

        /// <summary>True if road coordinates (x, z) fall behind the inside of a corner (they would fold over the bend).</summary>
        private static bool InsideCorner(float x, float z)
        {
            float d = z - routeStart;
            foreach (var seg in Route)
            {
                d -= seg.straight;
                float arc = Mathf.Abs(seg.turn) * Mathf.Deg2Rad * seg.radius;
                if (seg.turn != 0f)
                {
                    bool inner = seg.turn > 0f ? x > 0f : x < 0f;
                    // the inside of the bend, plus a margin before and after it
                    if (inner && d > -Mathf.Abs(x) && d < arc + Mathf.Abs(x) && Mathf.Abs(x) > seg.radius * 0.75f) return true;
                }
                d -= arc;
            }
            return false;
        }

        private static readonly List<(Transform t, float x)> movedUnits = new List<(Transform, float)>();
        private static readonly List<(Transform t, float x, float z)> movedRoad = new List<(Transform, float, float)>();

        /// <summary>
        /// In the inside of a corner the houses get squeezed together: keep the ones nearest the road
        /// and hide a house that would overlap another (it leaves a little square at the corner).
        /// </summary>
        /// <summary>A footprint on the ground: an oriented rectangle (centre, two axes, half sizes).</summary>
        private struct Footprint
        {
            public Vector2 c, u, v; public float hu, hv;
            public bool Overlaps(Footprint o)
            {
                foreach (Vector2 ax in new[] { u, v, o.u, o.v })
                {
                    float d = Mathf.Abs(Vector2.Dot(o.c - c, ax));
                    float ra = hu * Mathf.Abs(Vector2.Dot(u, ax)) + hv * Mathf.Abs(Vector2.Dot(v, ax));
                    float rb = o.hu * Mathf.Abs(Vector2.Dot(o.u, ax)) + o.hv * Mathf.Abs(Vector2.Dot(o.v, ax));
                    if (d > ra + rb) return false;
                }
                return true;
            }
        }

        private static Footprint FootprintOf(Transform t, float shrink)
        {
            Bounds lb = FrameBounds(t, t.rotation); // bounds in the object's own (turned) frame
            Vector3 c = t.position + t.rotation * lb.center;
            Vector3 r = t.rotation * Vector3.right, f = t.rotation * Vector3.forward;
            return new Footprint { c = new Vector2(c.x, c.z), u = new Vector2(r.x, r.z).normalized, v = new Vector2(f.x, f.z).normalized,
                                   hu = lb.extents.x * shrink, hv = lb.extents.z * shrink };
        }

        private static Footprint FootprintAt(Vector3 centre, Quaternion rot, float halfAcross, float halfAlong)
        {
            Vector3 r = rot * Vector3.right, f = rot * Vector3.forward;
            return new Footprint { c = new Vector2(centre.x, centre.z), u = new Vector2(r.x, r.z).normalized, v = new Vector2(f.x, f.z).normalized, hu = halfAcross, hv = halfAlong };
        }

        private static int CullOverlaps(List<(Transform t, float x, float z)> units, RoadPath path, List<string> report)
        {
            var kept = new List<Footprint>();
            int hidden = 0;
            foreach (var u in units.OrderBy(u => Mathf.Abs(u.x)))
            {
                if (u.t == null || !u.t.gameObject.activeSelf || !SubtreeBounds(u.t, out Bounds b)) continue;
                if (b.size.y < 4f || Mathf.Abs(u.x) < 6.5f) continue;
                Footprint fp = FootprintOf(u.t, 0.85f);
                if (fp.hu < 1.5f || fp.hv < 1.5f) continue;
                if (kept.Any(k => k.Overlaps(fp)))
                {
                    Undo.RecordObject(u.t.gameObject, "Courber la route");
                    u.t.gameObject.SetActive(false);
                    hidden++;
                    report.Add($"  caché (chevauche un voisin dans un virage) : {Path(u.t)}");
                }
                else kept.Add(fp);
            }
            return hidden;
        }

        /// <summary>
        /// Real towns have no holes along the street: where there is room on a side of the road, a copy of one
        /// of the street's own houses is placed, facing the road and turned with the bends.
        /// </summary>
        private static int FillStreets(RoadPath path, List<string> report)
        {
            // the houses that can be copied: plain street-front buildings, without scripts
            var sources = new List<(Transform t, Bounds local, Quaternion rel, float side, float x)>();
            foreach (var u in movedRoad)
            {
                if (u.t == null || !u.t.gameObject.activeInHierarchy) continue;
                if (u.t.GetComponentsInChildren<MonoBehaviour>(true).Length > 0) continue;
                if (!SubtreeBounds(u.t, out Bounds b)) continue;
                float ax = Mathf.Abs(u.x);
                if (b.size.y < 4f || ax < 9f || ax > 26f) continue;
                Quaternion frame = path.RotationAt(u.z);
                Bounds lb = FrameBounds(u.t, frame);       // x across the road, z along it
                if (lb.size.x < 4f || lb.size.z < 4f || lb.size.z > 22f) continue;
                Quaternion rel = Quaternion.Inverse(frame) * u.t.rotation;
                sources.Add((u.t, lb, rel, Mathf.Sign(u.x), ax));
            }
            if (sources.Count == 0) return 0;
            report.Insert(0, "  modèles (largeur x profondeur) : " + string.Join(", ", sources.Take(6).Select(x => $"{x.local.size.z:0}x{x.local.size.x:0}")));

            // what must stay free: crossings, lights, scenario people, bus stops...
            var keepClear = new List<Vector3>();
            foreach (var c in Object.FindObjectsByType<RoadSafety.AI.Pedestrians.PedestrianAgent>(FindObjectsInactive.Include, FindObjectsSortMode.None)) keepClear.Add(c.transform.position);
            foreach (var c in Object.FindObjectsByType<TrafficLight>(FindObjectsInactive.Include, FindObjectsSortMode.None)) keepClear.Add(c.transform.position);
            foreach (var c in Object.FindObjectsByType<StopLine>(FindObjectsInactive.Include, FindObjectsSortMode.None)) keepClear.Add(c.transform.position);
            foreach (var c in Object.FindObjectsByType<CrosswalkRule>(FindObjectsInactive.Include, FindObjectsSortMode.None)) keepClear.Add(c.transform.position);

            // what is already there: real footprints on the ground (turned with each object)
            var occupied = new List<Footprint>();
            var occName = new List<string>();
            foreach (var u in movedRoad)
            {
                if (u.t == null || !u.t.gameObject.activeInHierarchy) continue;
                if (u.t.GetComponentInChildren<RoadSafety.World.Vehicle>(true) != null || u.t.GetComponentInChildren<RoadSafety.AI.NpcCar>(true) != null) continue; // cars move
                if (!SubtreeBounds(u.t, out Bounds ob) || (ob.size.y < 1.5f && ob.size.x < 15f && ob.size.z < 15f)) continue;
                string pn = Path(u.t);
                bool keep = pn.Contains("Boulevard") || pn.Contains("Garden") || pn.Contains("Bab_Gate") || pn.Contains("Lawn");
                if (!keep && (Mathf.Max(ob.size.x, ob.size.z) > 30f || pn.Contains("Palm") || pn.Contains("Tree") || pn.Contains("Kid"))) continue;
                occupied.Add(FootprintOf(u.t, 0.8f));
                occName.Add(pn);
            }

            var group = new GameObject("Rues - maisons ajoutées").transform;
            Undo.RegisterCreatedObjectUndo(group.gameObject, "Courber la route");
            int added = 0, pick = 0, nCorner = 0, nClear = 0, nOverlap = 0;
            var blockers = new Dictionary<string, int>();
            foreach (float side in new[] { -1f, 1f })
            {
                float z = streetMin + 20f;
                while (z < streetMax - 20f)
                {
                    var src = sources[pick % sources.Count];
                    float width = src.local.size.z, depth = src.local.size.x;
                    float zc = z + width * 0.5f;
                    float xc = side * Mathf.Max(11.5f + depth * 0.5f, src.x);
                    Vector3 centre = path.ToWorldPoint(new Vector3(xc, 0f, zc));
                    bool corner = InsideCorner(xc, zc);
                    bool clear = keepClear.Any(k => Vector3.Distance(new Vector3(k.x, 0f, k.z), new Vector3(centre.x, 0f, centre.z)) < 9f);
                    if (corner) nCorner++; else if (clear) nClear++;
                    bool free = !corner && !clear;
                    if (free)
                    {
                        Transform copy = Object.Instantiate(src.t.gameObject, group).transform;
                        copy.name = src.t.name + " (rue)";
                        Quaternion turn = side == src.side ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f);
                        Quaternion here = path.RotationAt(zc) * turn;
                        copy.rotation = here * src.rel;
                        // put the copy's centre (not its pivot) on the spot
                        Vector3 offset = here * src.local.center;
                        copy.position = new Vector3(centre.x - offset.x, src.t.position.y, centre.z - offset.z);
                        Footprint here2 = FootprintAt(centre, path.RotationAt(zc), depth * 0.5f * 0.95f, width * 0.5f * 0.95f);
                        int hit = occupied.FindIndex(o => o.Overlaps(here2));
                        if (hit >= 0 && hit < occName.Count) { blockers.TryGetValue(occName[hit], out int c0); blockers[occName[hit]] = c0 + 1; }
                        if (hit >= 0) { nOverlap++; Object.DestroyImmediate(copy.gameObject); z += 2f; continue; }
                        Undo.RegisterCreatedObjectUndo(copy.gameObject, "Courber la route");
                        occupied.Add(here2); occName.Add("(maison ajoutée)");
                        added++; pick++;
                        z += width + 0.3f;
                    }
                    else z += 2f;
                }
            }
            foreach (var kv in blockers.OrderByDescending(k => k.Value).Take(8)) report.Insert(0, $"    bloqué {kv.Value}x par {kv.Key}");
            report.Insert(0, $"  remplissage : {sources.Count} modèles, rue z {streetMin:0}..{streetMax:0}, refusés coin {nCorner} / passage {nClear} / chevauchement {nOverlap}");
            return added;
        }

        /// <summary>Bounds of an object's renderers in a road frame centred on its pivot.</summary>
        private static Bounds FrameBounds(Transform t, Quaternion frame)
        {
            bool any = false; Bounds b = default;
            // only the standing parts (walls, volumes): flat yards, shadows and signs do not take room
            var rs = t.GetComponentsInChildren<Renderer>(true).Where(r => !(r is ParticleSystemRenderer) && r.bounds.size.y > 2.5f).ToList();
            if (rs.Count == 0) rs = t.GetComponentsInChildren<Renderer>(true).ToList();
            foreach (Renderer r in rs)
            {
                Bounds wb = r.bounds;
                for (int k = 0; k < 8; k++)
                {
                    Vector3 c = wb.center + Vector3.Scale(wb.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                    Vector3 lc = Quaternion.Inverse(frame) * (c - t.position);
                    if (!any) { b = new Bounds(lc, Vector3.zero); any = true; } else b.Encapsulate(lc);
                }
            }
            return b;
        }

        /// <summary>The big flat ground (left straight) is stretched to lie under the whole winding route.</summary>
        private static void StretchGround(GameObject[] roots, RoadPath path, List<string> report)
        {
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            foreach (Vector3 p in path.points) { minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x); minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z); }
            Vector3 centre = new Vector3((minX + maxX) * 0.5f, 0f, (minZ + maxZ) * 0.5f);
            float sizeX = maxX - minX + 160f, sizeZ = maxZ - minZ + 160f;
            foreach (GameObject r in roots)
                foreach (Renderer rd in r.GetComponentsInChildren<Renderer>(true))
                {
                    Bounds b = rd.bounds;
                    if (b.size.y > 2f || b.size.x < 150f || b.size.z < 150f) continue; // only huge flat grounds
                    if (rd.name.Contains("Sea")) continue;
                    Transform t = rd.transform;
                    Undo.RecordObject(t, "Courber la route");
                    Vector3 s = t.localScale;
                    float fx = Mathf.Max(1f, sizeX / b.size.x), fz = Mathf.Max(1f, sizeZ / b.size.z);
                    t.localScale = new Vector3(s.x * fx, s.y, s.z * fz);
                    Vector3 c = rd.bounds.center;
                    t.position += new Vector3(centre.x - c.x, 0f, centre.z - c.z);
                    report.Add($"  sol agrandi pour couvrir la route : {Path(t)}");
                }
        }

        /// <summary>Moves and turns a whole object with the road, keeping its shape (rigid move around its centre).</summary>
        private static void MoveUnit(Transform t, Vector3 centre, RoadPath path)
        {
            movedUnits.Add((t, centre.x));
            movedRoad.Add((t, centre.x, centre.z));
            Undo.RecordObject(t, "Courber la route");
            Vector3 cw = path.ToWorldPoint(centre);
            cw.y = centre.y;
            Quaternion q = path.RotationAt(centre.z);
            t.position = cw + q * (t.position - centre);
            t.rotation = q * t.rotation;
        }

        private static bool IsBoxLike(Transform t)
        {
            var mf = t.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
                return mf.sharedMesh.vertexCount <= 24 || mf.sharedMesh.name.StartsWith("Cube") || mf.sharedMesh.name.StartsWith("Plane") || mf.sharedMesh.name.StartsWith("Quad");
            return mf == null && t.GetComponent<BoxCollider>() != null;
        }

        /// <summary>
        /// A long straight strip (road, pavement, kerb, wall) becomes the same strip following the bends:
        /// same object, same name, same material and scripts; only its mesh and collider change.
        /// </summary>
        private static void BendStrip(Transform t, RoadPath path)
        {
            Renderer rd = t.GetComponent<Renderer>();
            Collider col = t.GetComponent<Collider>();
            Bounds b = rd != null ? rd.bounds : col.bounds;
            float x0 = b.min.x, x1 = b.max.x, y0 = b.min.y, y1 = b.max.y, z0 = b.min.z, z1 = b.max.z;
            bool flat = y1 - y0 < 0.05f;

            var verts = new List<Vector3>(); var uvs = new List<Vector2>(); var tris = new List<int>();
            int steps = Mathf.Max(2, Mathf.CeilToInt((z1 - z0) / 2f));
            void Face(System.Func<float, Vector3>[] edge, bool uvAcross)
            {
                // a ribbon between two edges along the road
                int start = verts.Count;
                for (int i = 0; i <= steps; i++)
                {
                    float z = Mathf.Lerp(z0, z1, i / (float)steps);
                    for (int e = 0; e < 2; e++)
                    {
                        Vector3 rp = edge[e](z);
                        verts.Add(path.ToWorldPoint(rp));
                        float u = uvAcross ? Mathf.InverseLerp(x0, x1, rp.x) : Mathf.InverseLerp(y0, y1, rp.y);
                        uvs.Add(new Vector2(u, (z - z0) / Mathf.Max(0.01f, z1 - z0)));
                    }
                }
                for (int i = 0; i < steps; i++)
                {
                    int a = start + i * 2;
                    tris.AddRange(new[] { a, a + 2, a + 1, a + 1, a + 2, a + 3 });
                }
            }
            Face(new System.Func<float, Vector3>[] { z => new Vector3(x0, y1, z), z => new Vector3(x1, y1, z) }, true);   // top
            if (!flat)
            {
                Face(new System.Func<float, Vector3>[] { z => new Vector3(x1, y1, z), z => new Vector3(x1, y0, z) }, false); // right side
                Face(new System.Func<float, Vector3>[] { z => new Vector3(x0, y0, z), z => new Vector3(x0, y1, z) }, false); // left side
            }

            var mesh = new Mesh { name = t.name + "_Courbe" };
            if (verts.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(verts); mesh.SetUVs(0, uvs); mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            string assetPath = AssetDatabase.GenerateUniqueAssetPath($"{MeshFolder}/{Sanitize(t.name)}.asset");
            AssetDatabase.CreateAsset(mesh, assetPath);

            Undo.RecordObject(t, "Courber la route");
            // the children keep their place in the world while the strip's own transform is reset
            var kids = t.Cast<Transform>().ToList();
            foreach (Transform k in kids) Undo.SetTransformParent(k, null, "Courber la route");
            Transform parent = t.parent;
            t.SetParent(null, true);
            t.position = Vector3.zero; t.rotation = Quaternion.identity; t.localScale = Vector3.one;
            t.SetParent(parent, true);
            foreach (Transform k in kids) Undo.SetTransformParent(k, t, "Courber la route");

            var mf = t.GetComponent<MeshFilter>();
            if (mf != null) { Undo.RecordObject(mf, "Courber la route"); mf.sharedMesh = mesh; }
            if (col != null)
            {
                bool trigger = col.isTrigger;
                PhysicsMaterial pm = col.sharedMaterial;
                if (!(col is MeshCollider)) Undo.DestroyObjectImmediate(col);
                MeshCollider mc = t.GetComponent<MeshCollider>();
                if (mc == null) mc = Undo.AddComponent<MeshCollider>(t.gameObject); // (no ?? on Unity objects)
                mc.sharedMesh = mesh;
                mc.convex = false;
                mc.isTrigger = false;          // a non-convex mesh collider cannot be a trigger
                mc.sharedMaterial = pm;
                if (trigger) Debug.LogWarning($"[Courber] {Path(t)} était un trigger : remplacé par un collider plein, à vérifier.");
                if (mf == null && t.GetComponent<MeshRenderer>() == null) { }
            }
        }

        private static string Sanitize(string s) => string.Concat(s.Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_'));

        private static string Path(Transform t) => t.parent == null ? t.name : Path(t.parent) + "/" + t.name;

        // ------------------------------------------------------------------ real car models

        private static readonly string[] CarFolders =
        {
            "Assets/Art/Imported/KenneyToyCar",
            "Assets/Art/Imported/KenneyCars",
            "Assets/Art/Resources/Models/Cars",
        };

        [MenuItem("RoadSafety/Niveau/Remplir les rues")]
        private static void RefillStreets()
        {
            var path = Object.FindFirstObjectByType<RoadPath>();
            if (path == null) { Debug.LogWarning("[Remplir] pas de RoadPath"); return; }
            var old = GameObject.Find("Rues - maisons ajoutées");
            if (old != null) Undo.DestroyObjectImmediate(old);
            movedRoad.Clear();
            foreach (var root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (!root.activeInHierarchy || root.GetComponent<RoadPath>() != null) continue;
                foreach (Transform c in root.transform)
                {
                    AddUnit(c, path);
                    foreach (Transform g in c) AddUnit(g, path);
                }
            }
            streetMin = path.startZ + 15f; streetMax = path.EndZ - 45f;
            var report = new List<string>();
            int added = FillStreets(path, report);
            movedRoad.Clear();
            Debug.Log($"[Remplir] {added} maisons ajoutées\n" + string.Join("\n", report));
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        }

        private static void AddUnit(Transform t, RoadPath path)
        {
            if (!t.gameObject.activeInHierarchy || t.GetComponentInChildren<Renderer>() == null) return;
            Vector3 r = path.ToRoadPoint(t.position);
            movedRoad.Add((t, r.x, r.z));
        }

        [MenuItem("RoadSafety/Niveau/Voitures d'origine (annuler Voitures réelles)")]
        public static void OriginalCars()
        {
            var cars = Object.FindObjectsByType<RoadSafety.AI.NpcCar>(FindObjectsInactive.Include, FindObjectsSortMode.InstanceID);
            int n = 0;
            foreach (var car in cars)
            {
                Transform real = car.transform.Find("Model_Real");
                if (real != null) { Undo.DestroyObjectImmediate(real.gameObject); n++; }
                Transform styled = car.transform.Find("Model");
                if (styled != null)
                    foreach (Renderer r in styled.GetComponentsInChildren<Renderer>(true)) { Undo.RecordObject(r, "Voitures d'origine"); r.enabled = true; }
            }
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            Debug.Log($"[Voitures d'origine] {n} voitures remises avec leur modèle d'origine.");
        }

        [MenuItem("RoadSafety/Niveau/Voitures réelles")]
        public static void RealCars()
        {
            var models = new List<GameObject>();
            bool real = AssetDatabase.IsValidFolder("Assets/Art/Resources/Models/Sketchfab");
            if (real)
                foreach (string guid in AssetDatabase.FindAssets("sf_car t:GameObject", new[] { "Assets/Art/Resources/Models/Sketchfab" }))
                    models.Add(AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid)));
            if (models.Count == 0)
            foreach (string folder in CarFolders)
            {
                if (!AssetDatabase.IsValidFolder(folder)) continue;
                foreach (string guid in AssetDatabase.FindAssets("t:GameObject", new[] { folder }))
                {
                    string ap = AssetDatabase.GUIDToAssetPath(guid);
                    string file = System.IO.Path.GetFileNameWithoutExtension(ap);
                    if (file.StartsWith("wheel") || file.StartsWith("track") || file.StartsWith("tree") || file.StartsWith("item")
                        || file.StartsWith("debris") || file.StartsWith("cone") || file.StartsWith("box") || file.StartsWith("supports")
                        || file.StartsWith("gate") || file.StartsWith("smoke") || file.Contains("tractor") || file.Contains("monster")) continue;
                    var go = AssetDatabase.LoadAssetAtPath<GameObject>(ap);
                    if (go != null) models.Add(go);
                }
            }
            if (models.Count == 0) { EditorUtility.DisplayDialog("Voitures réelles", "Aucun modèle de voiture trouvé.", "OK"); return; }

            var cars = Object.FindObjectsByType<RoadSafety.AI.NpcCar>(FindObjectsInactive.Include, FindObjectsSortMode.InstanceID);
            int i = 0;
            foreach (var car in cars)
            {
                Transform old = car.transform.Find("Model_Real");
                if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
                GameObject src = models[(i * 7 + 3) % models.Count];
                i++;
                var holder = new GameObject("Model_Real").transform;
                Undo.RegisterCreatedObjectUndo(holder.gameObject, "Voitures réelles");
                holder.SetParent(car.transform, false);
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(src, holder);
                if (!src.name.StartsWith("sf_")) inst.transform.localRotation = Quaternion.Euler(0f, 180f, 0f) * inst.transform.localRotation; // Kenney models face -Z, the cars drive along +Z
                foreach (Collider c in inst.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
                Bounds lb = LocalBounds(holder, inst);
                if (lb.size.z < 1e-3f) continue;
                bool big = src.name.Contains("truck") || src.name.Contains("van") || src.name.Contains("delivery") || src.name.Contains("bus") || car.name.Contains("Louage");
                float length = big ? 5.2f : 4.2f;
                inst.transform.localScale *= length / lb.size.z;
                lb = LocalBounds(holder, inst);
                inst.transform.localPosition -= new Vector3(lb.center.x, lb.min.y, lb.center.z);
                Transform styled = car.transform.Find("Model");
                if (styled != null)
                    foreach (Renderer r in styled.GetComponentsInChildren<Renderer>(true)) { Undo.RecordObject(r, "Voitures réelles"); r.enabled = false; }
            }
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            Debug.Log($"[Voitures réelles] {cars.Length} voitures avec un vrai modèle ({models.Count} modèles différents).");
        }

        private static Bounds LocalBounds(Transform space, GameObject go)
        {
            bool any = false; Bounds b = default;
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                Bounds wb = r.bounds;
                for (int k = 0; k < 8; k++)
                {
                    Vector3 c = wb.center + Vector3.Scale(wb.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                    Vector3 lc = space.InverseTransformPoint(c);
                    if (!any) { b = new Bounds(lc, Vector3.zero); any = true; } else b.Encapsulate(lc);
                }
            }
            return b;
        }
    }
}
