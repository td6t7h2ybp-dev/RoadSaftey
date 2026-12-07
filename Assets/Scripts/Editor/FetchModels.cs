using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

namespace RoadSafety.EditorTools
{
    /// <summary>
    /// Downloads the Sketchfab models listed in Logs/dl.txt (or the clipboard), "file|url" per line,
    /// into Resources/Models/Sketchfab. Runs in the background (the Editor stays usable), resumes a
    /// cut download where it stopped (HTTP Range) and retries, so a slow connection still gets there.
    /// </summary>
    public static class FetchModels
    {
        private const string Dst = "Assets/Art/Resources/Models/Sketchfab";
        private const int MaxTries = 40;

        private class Job { public string file, url, part; public int tries; public UnityWebRequest req; public bool done, failed; }
        private static readonly List<Job> jobs = new List<Job>();

        [MenuItem("RoadSafety/Niveau/Telecharger modeles Sketchfab")]
        private static void Fetch()
        {
            string list = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "dl.txt");
            string text = File.Exists(list) ? File.ReadAllText(list) : GUIUtility.systemCopyBuffer;
            if (string.IsNullOrEmpty(text) || !text.Contains("|http")) { Debug.LogWarning("[Sketchfab] rien a telecharger"); return; }
            Directory.CreateDirectory(Dst);
            Directory.CreateDirectory("Temp/SketchfabDl");
            foreach (string line in text.Split('\n'))
            {
                int bar = line.IndexOf('|');
                if (bar < 0) continue;
                string file = line.Substring(0, bar).Trim();
                if (jobs.Exists(j => j.file == file && !j.done && !j.failed)) continue;
                var job = new Job { file = file, url = line.Substring(bar + 1).Trim(), part = Path.Combine("Temp/SketchfabDl", file + ".part") };
                if (File.Exists(job.part)) File.Delete(job.part);
                jobs.Add(job);
                Debug.Log($"[Sketchfab] {file} : telechargement en arriere-plan...");
            }
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        private static double lastStatus;
        private static void WriteStatus()
        {
            if (EditorApplication.timeSinceStartup - lastStatus < 2) return;
            lastStatus = EditorApplication.timeSinceStartup;
            var sb = new System.Text.StringBuilder();
            foreach (Job j in jobs)
            {
                long have = File.Exists(j.part) ? new FileInfo(j.part).Length : 0;
                ulong live = j.req != null ? j.req.downloadedBytes : 0;
                sb.AppendLine($"{j.file} done={j.done} failed={j.failed} tries={j.tries} bytes={have + (long)live}");
            }
            File.WriteAllText("Logs/dl_status.txt", sb.ToString());
        }

        private static void Start(Job j)
        {
            long have = File.Exists(j.part) ? new FileInfo(j.part).Length : 0;
            j.req = UnityWebRequest.Get(j.url);
            j.req.timeout = 0;
            if (have > 0) j.req.SetRequestHeader("Range", "bytes=" + have + "-");
            j.req.SendWebRequest();
        }

        private static void Tick()
        {
            bool any = false;
            foreach (Job j in jobs)
            {
                if (j.done || j.failed) continue;
                any = true;
                if (j.req == null) { Start(j); continue; }
                if (!j.req.isDone) continue;

                // keep whatever arrived, even from a cut request, then resume from there
                byte[] data = j.req.downloadHandler != null ? j.req.downloadHandler.data : null;
                long code = j.req.responseCode;
                if (data != null && data.Length > 0 && (code == 200 || code == 206))
                {
                    using (var fs = new FileStream(j.part, code == 200 ? FileMode.Create : FileMode.Append))
                        fs.Write(data, 0, data.Length);
                }
                bool ok = j.req.result == UnityWebRequest.Result.Success || code == 416;
                string err = j.req.error;
                j.req.Dispose();
                j.req = null;

                if (ok)
                {
                    string target = Path.Combine(Dst, j.file);
                    if (File.Exists(target)) File.Delete(target);
                    File.Move(j.part, target);
                    j.done = true;
                    Debug.Log($"[Sketchfab] {j.file} ok ({new FileInfo(target).Length / 1048576f:0.0} Mo)");
                    AssetDatabase.ImportAsset(target);
                }
                else if (++j.tries >= MaxTries || code == 403)
                {
                    j.failed = true;
                    Debug.LogWarning($"[Sketchfab] {j.file}: abandon ({err}, code {code}). Lien expire ? Relancer avec un nouveau lien.");
                }
                else
                {
                    long have = File.Exists(j.part) ? new FileInfo(j.part).Length : 0;
                    Debug.Log($"[Sketchfab] {j.file}: coupe ({err}), reprise a {have / 1048576f:0.0} Mo (essai {j.tries})");
                }
            }
            WriteStatus();
            if (!any)
            {
                EditorApplication.update -= Tick;
                jobs.RemoveAll(j => j.done || j.failed);
            }
        }
    }
}
