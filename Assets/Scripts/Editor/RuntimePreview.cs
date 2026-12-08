using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using RoadSafety.Core;
using RoadSafety.Player;
using RoadSafety.UI;
using RoadSafety.World;

namespace RoadSafety.EditorTools
{
    /// <summary>
    /// Aperçu du jeu dans l'éditeur : sans appuyer sur Play, la scène montre la version actuelle du jeu
    /// (intérieur de la voiture vu par le conducteur, ami passager, HUD restylé, rue méditerranéenne,
    /// oiseaux et chats) au lieu de l'ancienne scène brute.
    ///
    /// Tout ce qui est ajouté est marqué DontSave et retiré avant chaque sauvegarde, avant Play et
    /// avant une recompilation, puis reconstruit : Main 1.unity n'est jamais modifié par l'aperçu.
    /// Menu : RoadSafety > Aperçu du jeu dans l'éditeur (cocher / décocher).
    /// </summary>
    [InitializeOnLoad]
    public static class RuntimePreview
    {
        private const string MenuPath = "RoadSafety/Aperçu du jeu dans l'éditeur";
        private const string PrefKey = "RoadSafety.RuntimePreview.On";

        private static readonly List<Object> Added = new List<Object>();
        private static bool built;

        private static bool On
        {
            get => EditorPrefs.GetBool(PrefKey, true);
            set => EditorPrefs.SetBool(PrefKey, value);
        }

        static RuntimePreview()
        {
            EditorSceneManager.sceneOpened += (s, m) => Rebuild();
            EditorSceneManager.sceneSaving += (s, p) => Remove();
            EditorSceneManager.sceneSaved += s => EditorApplication.delayCall += Rebuild;
            EditorSceneManager.sceneClosing += (s, r) => Remove();
            AssemblyReloadEvents.beforeAssemblyReload += Remove;
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.ExitingEditMode) Remove();
                else if (state == PlayModeStateChange.EnteredEditMode) EditorApplication.delayCall += Rebuild;
            };
            EditorApplication.delayCall += Rebuild;
        }

        [MenuItem(MenuPath)]
        private static void Toggle()
        {
            On = !On;
            Rebuild();
        }

        [MenuItem(MenuPath, true)]
        private static bool ToggleValidate()
        {
            Menu.SetChecked(MenuPath, On);
            return !EditorApplication.isPlayingOrWillChangePlaymode;
        }

        [MenuItem("RoadSafety/Rafraîchir l'aperçu du jeu")]
        private static void Refresh() => Rebuild();

        private static void Rebuild()
        {
            Remove();
            if (!On || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                return;
            Build();
        }

        private static void Build()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded || Object.FindAnyObjectByType<GameManager>() == null)
                return; // only the game level

            var beforeGo = new HashSet<int>();
            var beforeComp = new HashSet<int>();
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    beforeGo.Add(t.gameObject.GetInstanceID());
                    foreach (Component c in t.GetComponents<Component>())
                        if (c != null) beforeComp.Add(c.GetInstanceID());
                }

            built = true;
            Step("rue", StreetLook.Apply);
            Step("animaux", () => StreetLife.Apply());
            Step("scénarios", TrafficStreets.PlaceScenarios);
            Step("rues des voitures", TrafficStreets.Apply);

            CarInterior interior = null;
            Step("intérieur", () =>
            {
                interior = CarInterior.Ensure();
                if (interior != null) interior.EditorBuildPreview();
            });
            Step("HUD", () =>
            {
                HUDController hud = Object.FindAnyObjectByType<HUDController>(FindObjectsInactive.Include);
                if (hud != null) hud.UseInCarFriend();
            });
            Step("caméra", () => PlaceCamera(interior));

            // everything new: never saved, removed when the preview is taken away
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    GameObject go = t.gameObject;
                    if (!beforeGo.Contains(go.GetInstanceID()))
                    {
                        go.hideFlags |= HideFlags.DontSave;
                        if (t.parent == null || beforeGo.Contains(t.parent.gameObject.GetInstanceID()))
                            Added.Add(go);
                        continue;
                    }
                    foreach (Component c in go.GetComponents<Component>())
                        if (c != null && !beforeComp.Contains(c.GetInstanceID()))
                        {
                            c.hideFlags |= HideFlags.DontSave;
                            Added.Add(c);
                        }
                }

            SceneView.RepaintAll();
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        private static void PlaceCamera(CarInterior interior)
        {
            if (interior == null || interior.Eye == null) return;
            Camera cam = Camera.main;
            if (cam == null) return;
            Transform ct = cam.transform;
            Vector3 p = ct.position; Quaternion r = ct.rotation; float fov = cam.fieldOfView, near = cam.nearClipPlane;
            EditorPreviewLog.Record(() => { if (cam != null) { cam.transform.SetPositionAndRotation(p, r); cam.fieldOfView = fov; cam.nearClipPlane = near; } });
            interior.GetLook(out float yaw, out float pitch);
            float carYaw = interior.transform.eulerAngles.y;
            ct.SetPositionAndRotation(interior.Eye.position, Quaternion.Euler(0f, carYaw + yaw, 0f) * Quaternion.Euler(pitch, 0f, 0f));
            cam.nearClipPlane = 0.02f;
            cam.fieldOfView = 84f;
        }

        private static void Remove()
        {
            if (!built) return;
            built = false;
            EditorPreviewLog.RevertAll();
            for (int i = Added.Count - 1; i >= 0; i--)
                if (Added[i] != null)
                {
                    try { Object.DestroyImmediate(Added[i]); }
                    catch (System.Exception e) { Debug.LogWarning("[Aperçu] " + e.Message); }
                }
            Added.Clear();
        }

        private static void Step(string what, System.Action a)
        {
            try { a(); }
            catch (System.Exception e) { Debug.LogWarning("[Aperçu] " + what + " : " + e.Message); }
        }
    }
}
