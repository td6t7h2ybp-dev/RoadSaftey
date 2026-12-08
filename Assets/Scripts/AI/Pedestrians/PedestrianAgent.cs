using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using RoadSafety.Core;
using RoadSafety.Player;
using RoadSafety.World;

namespace RoadSafety.AI.Pedestrians
{
    public enum PedestrianKind { DistractedPhone, UnpredictableChild, BehindTheBus, OldMan }

    public enum PedestrianPoint { StartKerb, FarKerb, NearestKerb, HideSpot, Exit }

    /// <summary>
    /// Body and memory of an evaluation pedestrian (PNJ behaviours 1, 2 and 4).
    /// It makes NO decision: the Behavior Designer tree on the same object (Behavior Tree
    /// component, made of the tasks in PedestrianTasks.cs) decides everything and calls this
    /// component to move, remember and animate.
    /// Select the pedestrian and open Tools > Behavior Designer > Editor to see / edit its tree.
    /// </summary>
    [DisallowMultipleComponent]
    public class PedestrianAgent : MonoBehaviour
    {
        [Header("Who")]
        public PedestrianKind kind;

        [Header("Points")]
        public Transform startKerb;
        public Transform farKerb;
        public Transform hideSpot;
        public Transform exitPoint;

        [Header("Vitesse")]
        [Tooltip("Multiplie toutes les vitesses de marche de ce piéton (1 = vitesse de l'arbre, 2 = deux fois plus vite).")]
        [Range(0.5f, 3f)] public float multiplicateurVitesse = 1f;

        [Header("Apparition")]
        [Tooltip("Le piéton n'apparaît qu'une fois que le joueur a attaché sa ceinture (début du jeu).")]
        public bool apparaitApresCeinture;
        [Tooltip("Il commence à traverser quelques secondes après la ceinture, sans attendre le feu rouge.")]
        public bool traverseApresCeinture;
        [Tooltip("Secondes après la ceinture avant de traverser.")]
        [Range(0f, 10f)] public float delaiApresCeinture = 2f;

        [Header("Niveaux (difficulté)")]
        [Tooltip("Premier niveau où ce scénario apparaît.")]
        [Range(1, 3)] public int niveauMin = 1;
        [Tooltip("Dernier niveau où ce scénario apparaît.")]
        [Range(1, 3)] public int niveauMax = 3;

        [Header("Voice")]
        [Tooltip("Resources path of the remark the old man makes when the player honks at him.")]
        public string remarkVoice = "Audio/VO/oldman_remark";
        [Tooltip("Resources path of what the old man says when he raises his hand (\"wait, I'm crossing!\"). Record it and put it here.")]
        public string waitVoice = "Audio/VO/oldman_wait";

        [Header("Arbre de fonctions utilitaires")]
        [Tooltip("Au lancement, remplace l'arbre Behavior Designer par l'arbre FU du scénario (Entry -> Utility Selector -> options). " +
                 "Voir ScenarioTrees.cs pour la liste des options de chaque scénario.")]
        public bool construireArbreFU = true;

        // ---------- memory (read / written by the Behavior Designer tasks)
        [System.NonSerialized] public bool onRoad;
        [System.NonSerialized] public bool startled;
        [System.NonSerialized] public bool gone;
        [System.NonSerialized] public float waited;      // seconds on the kerb ("temps écoulé")
        [System.NonSerialized] public float roll;        // "aléatoire" 0..1
        [System.NonSerialized] public float stateTime;
        [System.NonSerialized] public float greenAt = -99f;
        [System.NonSerialized] public float honkedAt = -99f;   // last time the player honked nearby
        [System.NonSerialized] public bool raisingHand;        // old man: "wait, I'm crossing"
        [System.NonSerialized] public bool remarking;          // old man: telling the driver off
        [System.NonSerialized] public float handUntil = -99f;    // the hand stays up while the option keeps being chosen
        [System.NonSerialized] public float startledUntil = -99f;
        [System.NonSerialized] public float remarkUntil = -99f;  // speaking until then
        [System.NonSerialized] public float remarkFor = -99f;    // honk the last remark answered
        [System.NonSerialized] public float honkDistance = 999f; // distance of the car when it honked
        [System.NonSerialized] public bool passDone;            // the scenario's event already happened for this pass of the player
        [System.NonSerialized] public bool waitVoiceDone;
        [System.NonSerialized] public string currentTask = "-";
        /// <summary>Child on the road: 0 not decided, 1 committed to finish crossing, -1 committed to go back (no zig-zag).</summary>
        [System.NonSerialized] public int crossCommit;
        [System.NonSerialized] public int hesitations;   // hesitating crosser: times he went back to the kerb on this crossing
        public readonly Dictionary<string, float> utilities = new Dictionary<string, float>();

        /// <summary>Tous les piétons des scénarios actifs (les autres voitures les laissent passer).</summary>
        public static readonly List<PedestrianAgent> All = new List<PedestrianAgent>();
        private void OnEnable() => All.Add(this);
        private void OnDisable() => All.Remove(this);

        private BehaviorDesigner.Runtime.BehaviorTree tree;
        private Transform legL, legR, armL, armR, upper;
        private Vector3 upperRest;
        private float walkPhase;
        private bool moving;
        private bool hitCounted;
        private TrafficLight trafficLight;
        private LightColor lastMain = LightColor.Green;
        private TrafficLight hooked;
        private DriverControls controls;
        private AudioSource voice;

        public void Configure(PedestrianKind who, Transform start, Transform far, Transform hide = null, Transform exit = null)
        {
            kind = who;
            startKerb = start;
            farKerb = far;
            hideSpot = hide;
            exitPoint = exit;
        }

        // ------------------------------------------------------------------ lifecycle

        private void Awake()
        {
            tree = GetComponent<BehaviorDesigner.Runtime.BehaviorTree>();
            legL = transform.Find("Leg_L");
            legR = transform.Find("Leg_R");
            upper = transform.Find("Upper");
            armL = transform.Find("Upper/Arm_L");
            armR = transform.Find("Upper/Arm_R");
            if (upper != null) upperRest = upper.localPosition;
            roll = Random.value;
        }

        private void Start()
        {
            // difficulté croissante : chaque scénario n'apparaît qu'à ses niveaux
            int niveau = LevelSession.Level;
            if (niveau < niveauMin || niveau > niveauMax)
            {
                (transform.parent != null ? transform.parent.gameObject : gameObject).SetActive(false);
                return;
            }
            if (kind == PedestrianKind.DistractedPhone) AddPhone();
            if (kind == PedestrianKind.BehindTheBus && hideSpot != null)
            {
                transform.position = hideSpot.position;
                SnapToGround();
            }
            HookLight();
            if (startKerb != null && farKerb != null)
            {
                Vector3 w = farKerb.position - startKerb.position; w.y = 0f;
                RoadWidth = Mathf.Max(2f, w.magnitude);
            }
            voice = gameObject.AddComponent<AudioSource>();
            voice.spatialBlend = 0.6f;
            voice.minDistance = 6f;
            voice.maxDistance = 60f;
            if (tree == null)
                Debug.LogWarning($"[{name}] n'a pas d'arbre Behavior Designer.");

        }

        private void OnDestroy()
        {
            if (hooked != null) hooked.MainChanged -= OnLightChanged;
            if (controls != null) controls.Honked -= OnHonk;
        }

        private void OnHonk()
        {
            if (Time.time < remarkUntil + 2f) return; // already telling the driver off
            honkedAt = Time.time;
            honkDistance = Car != null ? Vector3.Distance(Car.transform.position, transform.position) : 999f;
        }

        /// <summary>Plays the recorded remark (voice only, no text on screen).</summary>
        public float SayRemark() => Say(remarkVoice);

        /// <summary>Plays "wait, I'm crossing!" when the old man raises his hand.</summary>
        public float SayWait() => Say(waitVoice);

        private readonly HashSet<string> missingVoices = new HashSet<string>();

        private float Say(string path)
        {
            AudioClip clip = Resources.Load<AudioClip>(path);
            if (clip == null && missingVoices.Add(path))
                Debug.LogWarning($"[{name}] voix introuvable : Resources/{path} (enregistre-la pour l'entendre).");
            if (clip != null && voice != null && AudioPrefs.SfxOn)
            {
                voice.Stop();
                voice.clip = clip;
                voice.Play();
                return clip.length;
            }
            return 2.5f;
        }

        private bool visible = true;
        private bool arbreConstruit;
        [System.NonSerialized] public float ceintureDepuis = -1f;   // secondes depuis la ceinture (-1 : pas encore)

        /// <summary>Le joueur a attaché sa ceinture depuis assez longtemps pour que je traverse.</summary>
        public bool PretApresCeinture => traverseApresCeinture && ceintureDepuis >= delaiApresCeinture;

        /// <summary>Montre ou cache le piéton (tous ses rendus, habits compris).</summary>
        private void Montrer(bool oui)
        {
            if (visible == oui) return;
            visible = oui;
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true)) r.enabled = oui;
        }

        private void Update()
        {
            // début du jeu : il attend que le joueur ait attaché sa ceinture pour apparaître
            if (apparaitApresCeinture)
            {
                bool ceinture = DriverControls.Instance != null && DriverControls.Instance.SeatbeltOn;
                Montrer(ceinture && !(kind == PedestrianKind.BehindTheBus && gone));
                if (!ceinture) { waited = 0f; ceintureDepuis = -1f; return; }
            }
            else Montrer(!(kind == PedestrianKind.BehindTheBus && gone));
            if (DriverControls.Instance != null && DriverControls.Instance.SeatbeltOn)
                ceintureDepuis = ceintureDepuis < 0f ? 0f : ceintureDepuis + Time.deltaTime;
            stateTime += Time.deltaTime;
            moving = false;
            raisingHand = Time.time < handUntil;
            remarking = Time.time < remarkUntil;
            startled = Time.time < startledUntil;
            UpdatePass();
            if (controls == null && DriverControls.Instance != null)
            {
                controls = DriverControls.Instance;
                controls.Honked += OnHonk;
            }

            // the FU tree is built on the first frame, once Behavior Designer has loaded the tree saved in the scene
            // (building it earlier lets Behavior Designer reload the old tree over it)
            if (construireArbreFU && !arbreConstruit && tree != null)
            {
                arbreConstruit = true;
                ScenarioTrees.Build(this, tree);
            }

            GameManager.MiseAJourUtilitaire(tree); // mise à jour utilitaire par le GameManager
            LogDecision();
            SnapshotScores();

            CheckHit();
            Animate();
        }

        // ------------------------------------------------------------------ world (asked by the tasks)

        public static CarController Car => CarController.Player;

        public TrafficLight Light => trafficLight != null ? trafficLight : (trafficLight = FindFirstObjectByType<TrafficLight>());

        public bool LightIs(LightColor c) => Light != null && Light.Main == c;

        public static float PlayerSpeedPercent =>
            Car == null || Car.MaxSpeed <= 0f ? 0f : Mathf.Abs(Car.Speed) / Car.MaxSpeed * 100f;

        /// <summary>How far the player's car is before me (the road runs along +Z). Negative: already past.</summary>
        public float PlayerDistance => Car == null ? float.MaxValue : RoadSafety.World.RoadPath.Z(transform.position) - RoadSafety.World.RoadPath.Z(Car.transform.position);

        /// <summary>Le joueur arrive vers moi (sur la route principale, entre 0 et 90 m) : les scénarios ne démarrent qu'avec lui.</summary>
        public bool PlayerApproaching => PlayerOnMainRoad && PlayerDistance > 0f && PlayerDistance < 90f;

        /// <summary>
        /// Temps avant que la voiture du joueur arrive à mon niveau (s) = distance / vitesse.
        /// C'est l'entrée principale des courbes : elle dépend de la distance d ET de la vitesse V du joueur
        /// (plus il roule vite, plus le moment arrive tôt). 99 = il ne vient pas (arrêté, déjà passé, ailleurs).
        /// </summary>
        public float SecondsToArrive
        {
            get
            {
                if (Car == null || !PlayerOnMainRoad) return 99f;
                float d = PlayerDistance, v = Car.Speed;
                return d > 0f && v > 0.5f ? Mathf.Min(99f, d / v) : 99f;
            }
        }

        /// <summary>The player's car is driving towards me.</summary>
        public bool PlayerDrivingTowardsMe => Car != null && PlayerOnMainRoad && PlayerDistance > 0f && Car.Speed > 1f;

        /// <summary>Width of the road between my two kerbs (m).</summary>
        [System.NonSerialized] public float RoadWidth = 8f;

        /// <summary>Metres already crossed from the kerb I started from.</summary>
        public float Crossed
        {
            get
            {
                if (startKerb == null) return 0f;
                Vector3 d = transform.position - startKerb.position; d.y = 0f;
                return d.magnitude;
            }
        }

        [Tooltip("Écrit dans la Console chaque changement de décision (option choisie, U, t, d, V).")]
        public bool journalDecisions = true;
        private string lastDecision;

        /// <summary>Console timeline: which option won, its utility and the player's d, V and t = d / V.</summary>
        private void LogDecision()
        {
            if (!journalDecisions) return;
            string best = RoadSafety.AI.UtilityFunctions.Best(this);
            if (best == null || best == lastDecision) return;
            lastDecision = best;
            var scores = RoadSafety.AI.UtilityFunctions.LastScores(this);
            float u = scores != null && scores.TryGetValue(best, out float v) ? v : 0f;
            float speed = Car != null ? Car.Speed : 0f;
            string t = SecondsToArrive >= 98f ? "∞" : SecondsToArrive.ToString("0.0");
            string line = $"[FU {kind}] -> {best}  U={u:0.00} | t={t} s  d={PlayerDistance:0} m  V={speed:0.0} m/s  route={onRoad}";
            Debug.Log(line);
            WriteTimeline(line);
        }

        // Editor only: the same timeline (plus every score twice a second while the player is near) in Logs/FU_timeline.txt
        private float nextSnapshot;
        private static bool timelineReset;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetTimeline() => timelineReset = false;

        private void SnapshotScores()
        {
            if (!journalDecisions || Time.time < nextSnapshot) return;
            float d = PlayerDistance;
            if (d < -15f || d > 70f) return;
            nextSnapshot = Time.time + 0.5f;
            var scores = RoadSafety.AI.UtilityFunctions.LastScores(this);
            if (scores == null) return;
            var sb = new System.Text.StringBuilder();
            sb.Append($"    {kind} t={(SecondsToArrive >= 98f ? "∞" : SecondsToArrive.ToString("0.0"))} d={d:0} V={(Car != null ? Car.Speed : 0f):0.0} route={onRoad} passé={passDone} traversé={Crossed:0.0}/{RoadWidth:0.0} m vers_en_face={(farKerb != null ? Vector3.Distance(transform.position, farKerb.position) : -1f):0.0} m :");
            foreach (var kv in scores) sb.Append($"  {kv.Key}={kv.Value:0.00}");
            WriteTimeline(sb.ToString());
        }

        private static void WriteTimeline(string line)
        {
#if UNITY_EDITOR
            try
            {
                string path = System.IO.Path.Combine(Application.dataPath, "../Logs/FU_timeline.txt");
                if (!timelineReset) { timelineReset = true; System.IO.File.WriteAllText(path, ""); }
                System.IO.File.AppendAllText(path, $"{Time.time,7:0.00}  {line}\n");
            }
            catch (System.Exception) { }
#endif
        }

        /// <summary>
        /// A "pass" = the player driving past me once. Once the player is well past (or far away again),
        /// the scenario can happen again; the bus pedestrian goes back behind the bus out of sight.
        /// </summary>
        private void UpdatePass()
        {
            float d = PlayerDistance;
            bool playerAway = d < -20f || d > 120f;
            if (passDone && playerAway && !onRoad) { passDone = false; waitVoiceDone = false; }

            if (kind == PedestrianKind.BehindTheBus && gone && stateTime > 6f && Mathf.Abs(d) > 45f && hideSpot != null)
            {
                transform.position = hideSpot.position;
                SnapToGround();
                if (startKerb != null && hideSpot != null && farKerb != null &&
                    (hideSpot.position - farKerb.position).sqrMagnitude < (hideSpot.position - startKerb.position).sqrMagnitude)
                    SwapKerbs(); // back on the bus side
                gone = false;
                onRoad = false;
            }
        }

        public static bool PlayerOnMainRoad => Car != null && Mathf.Abs(RoadSafety.World.RoadPath.X(Car.transform.position)) < 7f;

        public bool CarAboutToHitMe()
        {
            if (Car == null || Car.Speed < 1.2f) return false;
            Vector3 me = RoadSafety.World.RoadPath.ToRoad(transform.position), car = RoadSafety.World.RoadPath.ToRoad(Car.transform.position);
            float dz = me.z - car.z;
            return Mathf.Abs(me.x) < 6.2f && dz > 0f && dz < 3.5f + Car.Speed * 0.35f && Mathf.Abs(me.x - car.x) < 1.6f;
        }

        public Transform Point(PedestrianPoint p)
        {
            switch (p)
            {
                case PedestrianPoint.StartKerb: return startKerb;
                case PedestrianPoint.FarKerb: return farKerb;
                case PedestrianPoint.HideSpot: return hideSpot;
                case PedestrianPoint.Exit: return exitPoint;
                default:
                    if (startKerb == null || farKerb == null) return startKerb;
                    return (transform.position - startKerb.position).sqrMagnitude < (transform.position - farKerb.position).sqrMagnitude ? startKerb : farKerb;
            }
        }

        public void Reroll() => roll = Random.value;

        /// <summary>Made it to the other side: that side becomes home.</summary>
        public void SwapKerbs() { (startKerb, farKerb) = (farKerb, startKerb); hesitations = 0; }

        public void ReportUtility(string option, float value) => utilities[option] = value;

        // ------------------------------------------------------------------ traffic light memory

        private void HookLight()
        {
            if (hooked != null || Light == null) return;
            hooked = Light;
            lastMain = hooked.Main;
            hooked.MainChanged += OnLightChanged;
        }

        private void OnLightChanged(LightColor c)
        {
            if (lastMain == LightColor.Red && c == LightColor.Green)
            {
                greenAt = Time.time;
                Reroll(); // the child's mood at that moment
            }
            lastMain = c;
        }

        // ------------------------------------------------------------------ movement

        // ---- NavMesh: every movement goes through the NavMeshAgent (baked NavMeshSurface "Pedestrian NavMesh")
        private NavMeshAgent nav;
        private Vector3 navTarget = new Vector3(float.NaN, 0f, 0f);
        private bool warnedOffMesh;
        private float stalledFor;

        public NavMeshAgent Nav
        {
            get
            {
                if (nav == null)
                {
                    nav = GetComponent<NavMeshAgent>();
                    if (nav == null) nav = gameObject.AddComponent<NavMeshAgent>();
                    nav.radius = 0.3f;
                    nav.height = 1.8f;
                    nav.acceleration = 30f;
                    nav.angularSpeed = 540f;
                    nav.stoppingDistance = 0.05f;
                    nav.autoBraking = true;
                    nav.obstacleAvoidanceType = ObstacleAvoidanceType.LowQualityObstacleAvoidance;
                }
                return nav;
            }
        }

        /// <summary>Walks on the NavMesh towards target at speed. True once arrived.</summary>
        public bool MoveTo(Vector3 target, float speed)
        {
            // on the road: straight line to the kerb (the NavMesh would route round by another crossing)
            if (onRoad) return MoveStraight(target, speed);
            if (straightMode) EndStraight();

            NavMeshAgent a = Nav;
            if (!a.isOnNavMesh)
            {
                SnapToGround();
                if (!a.isOnNavMesh)
                {
                    // no NavMesh here (the street was bent after it was baked): walk in a straight line
                    if (!warnedOffMesh) { warnedOffMesh = true; Debug.LogWarning($"[{name}] is not on the NavMesh: walking in straight lines."); }
                    return MoveStraight(target, speed);
                }
            }
            a.isStopped = false;
            a.speed = speed * multiplicateurVitesse;
            if (float.IsNaN(navTarget.x) || (navTarget - target).sqrMagnitude > 0.01f)
            {
                navTarget = target;
                a.SetDestination(target);
            }
            if (a.pathPending) { moving = true; return false; }
            if (a.pathStatus == NavMeshPathStatus.PathInvalid)
            {
                // no way there on the NavMesh: give up on this move instead of waiting forever
                navTarget.x = float.NaN;
                return true;
            }
            // arrived: path end reached, or close enough on the ground (kerb points are not always exactly on the NavMesh)
            Vector3 flat = target - transform.position; flat.y = 0f;
            bool arrived = a.remainingDistance <= a.stoppingDistance + 0.08f || flat.sqrMagnitude < 0.35f * 0.35f;
            // stalled close to the target (kerb point slightly off the NavMesh, someone in the way): count it as arrived
            if (!arrived && flat.sqrMagnitude < 2.0f * 2.0f && a.velocity.sqrMagnitude < 0.05f * 0.05f)
            {
                stalledFor += Time.deltaTime;
                if (stalledFor > 0.6f) arrived = true;
            }
            else stalledFor = 0f;
            if (arrived)
            {
                stalledFor = 0f;
                a.isStopped = true;
                a.velocity = Vector3.zero;
                navTarget.x = float.NaN;
                return true;
            }
            moving = true;
            walkPhase += Time.deltaTime * speed * 5.5f;
            return false;
        }

        private bool straightMode;

        private bool MoveStraight(Vector3 target, float speed)
        {
            NavMeshAgent a = Nav;
            if (!straightMode)
            {
                straightMode = true;
                if (a.isOnNavMesh) { a.isStopped = true; a.velocity = Vector3.zero; }
                a.updatePosition = false;
                a.updateRotation = false;
                navTarget.x = float.NaN;
            }
            Vector3 pos = transform.position;
            Vector3 goal = new Vector3(target.x, pos.y, target.z);
            float step = speed * multiplicateurVitesse * Time.deltaTime;
            Face(goal, 12f);
            if ((goal - pos).sqrMagnitude <= step * step || (goal - pos).sqrMagnitude < 0.05f * 0.05f)
            {
                transform.position = goal;
                EndStraight();
                return true;
            }
            transform.position = Vector3.MoveTowards(pos, goal, step);
            a.nextPosition = transform.position;
            moving = true;
            walkPhase += Time.deltaTime * speed * 5.5f;
            return false;
        }

        private void EndStraight()
        {
            if (!straightMode) return;
            straightMode = false;
            NavMeshAgent a = Nav;
            a.updatePosition = true;
            a.updateRotation = true;
            if (NavMesh.SamplePosition(transform.position, out NavMeshHit hit, 3f, NavMesh.AllAreas)) a.Warp(hit.position);
            navTarget.x = float.NaN;
        }

        /// <summary>Stops the NavMeshAgent where it is.</summary>
        public void StopMoving()
        {
            if (nav != null && nav.isOnNavMesh) { nav.isStopped = true; nav.velocity = Vector3.zero; }
            navTarget.x = float.NaN;
        }

        /// <summary>Puts the pedestrian on the closest NavMesh point (used after a teleport).</summary>
        public void SnapToGround()
        {
            NavMeshAgent a = Nav;
            if (NavMesh.SamplePosition(transform.position, out NavMeshHit hit, 3f, NavMesh.AllAreas))
                a.Warp(hit.position);
            navTarget.x = float.NaN;
        }

        public void Face(Vector3 target, float sharpness = 10f)
        {
            Vector3 dir = target - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude > 0.0001f)
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir), 1f - Mathf.Exp(-sharpness * Time.deltaTime));
        }

        // ------------------------------------------------------------------ hit by the player

        private void CheckHit()
        {
            if (Car == null) return;
            Vector3 d = RoadSafety.World.RoadPath.ToRoad(transform.position) - RoadSafety.World.RoadPath.ToRoad(Car.transform.position);
            bool touching = Mathf.Abs(d.z) < 2.3f && Mathf.Abs(d.x) < 1.1f && Mathf.Abs(Car.Speed) > 0.8f;
            if (touching && !hitCounted)
            {
                hitCounted = true;
                Debug.Log($"[{name}] The player's car hit me!");
                GameMessages.Say(Lines.HitPedestrian);
                if (ProgressionManager.Instance != null)
                    ProgressionManager.Instance.LoseHeart(Mistake.HitPedestrian); // Arabic: it is read on the end screen
            }
            if (!touching && d.sqrMagnitude > 64f) hitCounted = false;
        }

        // ------------------------------------------------------------------ look

        private void AddPhone()
        {
            Transform body = transform.Find(RiggedNpc.BodyName);
            Transform hand = FindDeep(body, "RightHand") ?? FindDeep(body, "R_Hand");
            bool rigged = hand != null;
            if (!rigged) hand = transform.Find("Upper/Arm_R");
            if (hand == null) return;

            GameObject p = GameObject.CreatePrimitive(PrimitiveType.Cube);
            p.name = "Smartphone";
            Destroy(p.GetComponent<Collider>());
            if (rigged)
            {
                p.transform.SetParent(hand, true);
                p.transform.position = hand.position + transform.forward * 0.05f;
                p.transform.rotation = Quaternion.LookRotation(-transform.forward, Vector3.up) * Quaternion.Euler(-30f, 0f, 0f);
                Vector3 s = hand.lossyScale;
                p.transform.localScale = new Vector3(0.075f / Mathf.Max(1e-4f, s.x), 0.14f / Mathf.Max(1e-4f, s.y), 0.012f / Mathf.Max(1e-4f, s.z));
            }
            else
            {
                p.transform.SetParent(hand, false);
                p.transform.localPosition = new Vector3(0f, -0.5f, 0.06f);
                p.transform.localScale = new Vector3(0.08f, 0.15f, 0.015f);
            }
            var r = p.GetComponent<Renderer>();
            var m = new Material(r.sharedMaterial);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", new Color(0.05f, 0.05f, 0.07f));
            if (m.HasProperty("_EmissionColor")) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", new Color(0.3f, 0.55f, 1f) * 0.6f); }
            r.sharedMaterial = m;
        }

        private static Transform FindDeep(Transform root, string bone)
        {
            if (root == null) return null;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == bone || t.name.EndsWith(":" + bone) || t.name.StartsWith("CC_Base_" + bone)) return t;
            return null;
        }

        private void Animate()
        {
            float swing = moving ? Mathf.Sin(walkPhase) * 32f : 0f;
            if (legL != null) legL.localRotation = Quaternion.Euler(swing, 0f, 0f);
            if (legR != null) legR.localRotation = Quaternion.Euler(-swing, 0f, 0f);
            if (armL != null) armL.localRotation = Quaternion.Euler(-swing * 0.8f, 0f, 0f);

            Quaternion right = Quaternion.Euler(swing * 0.8f, 0f, 0f);
            if (startled) right = Quaternion.Euler(-150f, 0f, 20f);                                  // hands up, surprised
            else if (remarking) right = Quaternion.Euler(-110f + Mathf.Sin(Time.time * 9f) * 18f, 0f, 15f); // wagging his hand at the driver
            else if (raisingHand) right = Quaternion.Euler(-160f, 0f, 0f);                            // "wait, I'm crossing"
            else if (kind == PedestrianKind.DistractedPhone) right = Quaternion.Euler(-80f, 0f, -25f); // phone in front of the face
            else if (kind == PedestrianKind.UnpredictableChild && !onRoad && !moving)
                right = Quaternion.Euler(-20f + Mathf.Sin(Time.time * 6f) * 25f, 0f, 0f);         // fidgeting
            if (armR != null) armR.localRotation = right;

            float bob = moving ? Mathf.Abs(Mathf.Sin(walkPhase)) * 0.05f : 0f;
            if (kind == PedestrianKind.UnpredictableChild && !onRoad && !moving) bob = Mathf.Abs(Mathf.Sin(Time.time * 5f)) * 0.08f;
            if (startled && stateTime < 0.3f) bob = 0.25f * (1f - stateTime / 0.3f);
            if (kind == PedestrianKind.OldMan) bob *= 0.4f;                                         // a slow, heavy step
            if (upper != null)
            {
                upper.localPosition = upperRest + Vector3.up * bob;
                upper.localRotation = kind == PedestrianKind.OldMan ? Quaternion.Euler(12f, 0f, 0f) : Quaternion.identity; // stooped
            }
        }
    }
}
