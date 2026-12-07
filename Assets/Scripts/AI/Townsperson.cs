using RoadSafety.Core;
using System.Collections.Generic;
using UnityEngine;
using RoadSafety.Player;
using RoadSafety.World;

namespace RoadSafety.AI
{
    public enum TownMood
    {
        Walking,
        Chatting,
        Resting,
        Talking,
        Seated,
        Waving
    }

    /// <summary>
    /// A person of the town, to make the street feel alive (US 4.2 / US 4.3).
    /// Three kinds:
    ///   Walker      : walks along the pavement, stops to chat with a neighbour, rests a moment;
    ///   GroupTalker : stands with friends (in front of a shop, the mosque...) and talks in turn;
    ///   Seated      : sits at the café or on a bench, talks in turn and drinks tea.
    /// Everyone waves at the car when the child honks (a friendly horn, US 1.4).
    ///
    /// It makes NO decision itself: its brain is the Behavior Designer tree BT_Townsperson (townspeople and café customers)
    /// (Assets/_Project/BehaviorTrees, built in Tools > Behavior Designer), plugged into the
    /// External Behavior field of its Behavior Tree component. This script is only the body:
    /// it moves and animates, and answers the questions the tree's tasks ask.
    /// People never step onto the road: they stay on the pavement.
    /// </summary>
    public class Townsperson : MonoBehaviour
    {
        public enum Kind
        {
            Walker,
            GroupTalker,
            Seated,
            Crosser   // walks the pavement and crosses at the zebra crossing when the cars' light is red
        }

        [SerializeField] private Kind kind = Kind.Walker;

        [Header("Walker: back and forth between A and B on the pavement")]
        [SerializeField] private Vector3 pathA;
        [SerializeField] private Vector3 pathB;
        [SerializeField, Min(0.1f)] private float walkSpeed = 1.2f;

        [Header("Crosser: pavement -> kerb -> (zebra, only when the cars have a red light) -> far kerb -> pavement")]
        [Tooltip("4 points: pavement start, kerb, far kerb, pavement end. The road is between points 1 and 2.")]
        [SerializeField] private Vector3[] crossPath = new Vector3[0];

        [Header("Group or seated: who they talk with")]
        [Tooltip("Centre of the group or of the table (empty = keep facing forward).")]
        [SerializeField] private Transform lookAt;
        [SerializeField, Min(0)] private int turn;
        [SerializeField, Min(1)] private int groupSize = 2;

        [Header("Body (animated in code)")]
        [SerializeField] private Transform legL;
        [SerializeField] private Transform legR;
        [SerializeField] private Transform armL;
        [SerializeField] private Transform armR;
        [SerializeField] private Transform upper;
        [SerializeField] private GameObject talkBubble;

        public static readonly List<Townsperson> All = new List<Townsperson>();

        public TownMood Mood { get; private set; }
        public Kind Role => kind;

        private BehaviorDesigner.Runtime.BehaviorTree bdTree; // its Behavior Designer tree (custom tasks in AI/BehaviorDesignerTasks)


        private DriverControls controls;

        private float social;      // 0..1, wish to talk to someone
        private float tired;       // 0..1
        private int direction = 1; // +1 towards B, -1 towards A
        private float walkPhase;
        private float offset;      // so that people don't move in sync
        private float restUntil;
        private float waveUntil;
        private float cooldownUntil;

        private Townsperson partner;
        private bool chatLeader;
        private float chatStart;
        private float chatUntil;

        public void Configure(Kind role, Vector3 a, Vector3 b, Transform target, int turnIndex, int size,
            Transform legLeft, Transform legRight, Transform armLeft, Transform armRight, Transform body, GameObject bubble)
        {
            kind = role;
            pathA = a;
            pathB = b;
            lookAt = target;
            turn = turnIndex;
            groupSize = Mathf.Max(1, size);
            legL = legLeft;
            legR = legRight;
            armL = armLeft;
            armR = armRight;
            upper = body;
            talkBubble = bubble;
        }


        private void OnEnable()
        {
            All.Add(this);
            offset = Random.Range(0f, 10f);
            social = Random.Range(0f, 0.6f);
            tired = Random.Range(0f, 0.3f);
        }

        private void OnDisable()
        {
            All.Remove(this);
            EndChat();
            if (controls != null)
                controls.Honked -= OnHonk;
            controls = null;
        }

        private void Update()
        {
            if (controls == null && DriverControls.Instance != null)
            {
                controls = DriverControls.Instance;
                controls.Honked += OnHonk;
            }
            if (bdTree == null) bdTree = GetComponent<BehaviorDesigner.Runtime.BehaviorTree>();
            GameManager.MiseAJourUtilitaire(bdTree); // mise à jour utilitaire par le GameManager
            if (talkBubble != null && Mood != TownMood.Chatting && Mood != TownMood.Talking && Mood != TownMood.Seated)
                talkBubble.SetActive(false);
        }

        // ---------- horn ----------

        private void OnHonk()
        {
            CarController car = CarController.Player;
            if (car == null || Vector3.Distance(car.transform.position, transform.position) > 18f)
                return;
            waveUntil = Time.time + Random.Range(1.4f, 2.2f);
        }

        // ---------- questions and utilities used by the Behavior Designer tasks ----------

        public bool HornHeard() => Time.time < waveUntil;
        public bool IsSeated() => kind == Kind.Seated;
        public bool IsGroupTalker() => kind == Kind.GroupTalker;
        public bool IsCrosser()
        {
            if (kind != Kind.Crosser) return false;
            if (crossPath == null || crossPath.Length != 4) AutoCrossPath();
            return crossPath.Length == 4;
        }

        /// <summary>
        /// A Crosser placed by hand in the scene (Kind = Crosser, Cross Path left empty) uses the
        /// zebra crossing of the crossroads nearest to it: pavement here -> kerb -> far kerb -> far pavement.
        /// </summary>
        private void AutoCrossPath()
        {
            Vector3 p = RoadSafety.World.RoadPath.ToRoad(transform.position); // road coordinates
            float[] zebras = { 24.5f, 35.5f };
            float z = Mathf.Abs(p.z - zebras[0]) < Mathf.Abs(p.z - zebras[1]) ? zebras[0] : zebras[1];
            float side = p.x >= 0f ? 1f : -1f;
            float y = p.y;
            crossPath = new[]
            {
                new Vector3(side * 7.4f, y, p.z), new Vector3(side * 5.4f, y, z),
                new Vector3(-side * 5.4f, y, z), new Vector3(-side * 7.4f, y, p.z)
            };
            crossIndex = 1; crossStep = 1;
            transform.position = RoadSafety.World.RoadPath.ToWorld(crossPath[0]); // start on the pavement, never on the road
        }
        public bool HasPartner() => partner != null;
        public float GreetUtility() => FindPartner() != null ? social : 0f;
        public float RestUtility() => Time.time < restUntil ? 1f : tired * 0.8f;
        public float Social => social;
        public float Tired => tired;

        public NodeState Wave()
        {
            Mood = TownMood.Waving;
            CarController car = CarController.Player;
            if (car != null && kind != Kind.Seated)
                Face(car.transform.position, 6f);
            float t = Time.time * 10f;
            SetLimb(armR, -155f, Mathf.Sin(t) * 22f);
            SetLimb(armL, 0f, 0f);
            if (kind != Kind.Seated)
                StandStill();
            return NodeState.Running;
        }

        // ---------- seated / group ----------

        public NodeState SitAndTalk()
        {
            Mood = TownMood.Seated;
            if (lookAt != null)
                Face(lookAt.position, 3f);
            SetLimb(legL, -90f, 0f);
            SetLimb(legR, -90f, 0f);
            bool speaking = SpeakingTurn(2.6f);
            if (speaking)
                Gesture();
            else
                SipTea();
            ShowBubble(speaking);
            return NodeState.Running;
        }

        public NodeState GroupTalk()
        {
            Mood = TownMood.Talking;
            if (lookAt != null)
                Face(lookAt.position, 3f);
            StandStill();
            bool speaking = SpeakingTurn(2.2f);
            if (speaking)
                Gesture();
            else
                Listen();
            ShowBubble(speaking);
            return NodeState.Running;
        }

        private bool SpeakingTurn(float seconds)
        {
            // the whole group uses the same clock, so only one person speaks at a time
            float groupPhase = lookAt != null ? lookAt.position.z * 0.37f : 0f;
            int current = Mathf.FloorToInt((Time.time + groupPhase) / seconds) % groupSize;
            return current == turn;
        }

        // ---------- crosser (pedestrians at the traffic lights) ----------

        private int crossIndex = 1;      // next point of crossPath
        private int crossStep = 1;       // +1 forwards, -1 back the same way
        private float crossPauseUntil;
        private static TrafficLight lights;
        private const float RoadHeight = 0.02f;

        public void SetCrossPath(Vector3 pavementStart, Vector3 kerb, Vector3 farKerb, Vector3 pavementEnd)
        {
            kind = Kind.Crosser;
            crossPath = new[] { pavementStart, kerb, farKerb, pavementEnd };
        }

        /// <summary>True while the cars on the main road have a red light (pedestrians may cross).</summary>
        public static bool PedestriansMayCross()
        {
            if (lights == null) lights = FindFirstObjectByType<TrafficLight>();
            return lights != null && lights.Main == LightColor.Red;
        }

        /// <summary>Standing at the kerb, the next step is the zebra crossing and the cars still have green/amber.</summary>
        public bool WaitingAtKerb() =>
            IsCrosser() && OnRoadLeg() && AtPoint(crossPath[crossIndex - crossStep]) && !PedestriansMayCross();

        private bool OnRoadLeg() => (crossIndex == 2 && crossStep > 0) || (crossIndex == 1 && crossStep < 0);

        private bool AtPoint(Vector3 p)
        {
            Vector3 d = p - transform.position; d.y = 0f;
            return d.magnitude < 0.25f;
        }

        // ---- questions asked by the crosser's utility functions (BT_Crosser) ----

        private float waitedAtKerb;

        /// <summary>Is any pedestrian still on a zebra crossing of the crossroads? (the light waits for them)</summary>
        public static bool AnyoneOnTheRoad()
        {
            foreach (Townsperson t in All)
                if (t.OnTheRoad()) return true;
            return false;
        }

        /// <summary>Standing on the kerb, the zebra crossing is the next step.</summary>
        public bool AtKerbBeforeRoad() => IsCrosser() && OnRoadLeg() && AtPoint(crossPath[crossIndex - crossStep]);

        /// <summary>Already on the zebra crossing (keeps crossing whatever the light does).</summary>
        public bool OnTheRoad() => IsCrosser() && OnRoadLeg() && !AtPoint(crossPath[crossIndex - crossStep]);

        public float WaitedAtKerb => waitedAtKerb;

        /// <summary>Metres left to walk to the kerb of the zebra crossing (0 when there).</summary>
        public float DistanceToKerb()
        {
            if (!IsCrosser()) return 0f;
            Vector3 k = crossStep > 0 ? crossPath[1] : crossPath[2];
            Vector3 d = k - RoadSafety.World.RoadPath.ToRoad(transform.position); d.y = 0f;
            return d.magnitude;
        }

        /// <summary>Metres left on the zebra crossing to the far kerb.</summary>
        public float DistanceToFarKerb()
        {
            if (!IsCrosser()) return 0f;
            Vector3 d = crossPath[crossIndex] - RoadSafety.World.RoadPath.ToRoad(transform.position); d.y = 0f;
            return d.magnitude;
        }

        /// <summary>Distance (m) to the closest car still moving towards this crossing, 60 if none.</summary>
        public float NearestCarDistance()
        {
            float best = 60f;
            float z = crossPath != null && crossPath.Length == 4 ? crossPath[1].z : RoadSafety.World.RoadPath.Z(transform.position);
            foreach (Vehicle v in Vehicle.All)
            {
                Vector3 vr = RoadSafety.World.RoadPath.ToRoad(v.transform.position);
                if (Mathf.Abs(v.Speed) < 0.5f || Mathf.Abs(vr.x) > 6f) continue;
                float dz = z - vr.z;
                Vector3 roadFwd = RoadSafety.World.RoadPath.Forward(v.transform.position);
                bool coming = Vector3.Dot(v.transform.forward, roadFwd * Mathf.Sign(dz)) > 0.5f;
                if (coming) best = Mathf.Min(best, Mathf.Abs(dz));
            }
            return best;
        }

        private float lookStart = -10f;

        /// <summary>Looks left then right (towards the traffic) for about 1 s; Success when done.</summary>
        public NodeState LookBothWays()
        {
            StandStill();
            if (Time.time - lookStart > 3f) lookStart = Time.time; // a new look every time it stands at the kerb
            float t = Time.time - lookStart;
            Vector3 p = transform.position;
            Vector3 fwd = RoadSafety.World.RoadPath.Forward(p);
            Face(p + (t < 0.5f ? -fwd : fwd), 8f);
            return t >= 1f ? NodeState.Success : NodeState.Running;
        }

        /// <summary>Waits on the kerb (counts the waiting time used by the "Cross" utility).</summary>
        public NodeState WaitAtKerb()
        {
            waitedAtKerb += Time.deltaTime;
            return WaitForGreenMan();
        }

        /// <summary>Walks along the pavement; fails at the kerb (never steps onto the road by itself).</summary>
        public NodeState WalkPavement()
        {
            if (AtKerbBeforeRoad()) return NodeState.Failure;
            return CrossAtLights();
        }

        /// <summary>Steps onto the zebra crossing / keeps crossing.</summary>
        public NodeState CrossRoad()
        {
            waitedAtKerb = 0f;
            return CrossAtLights();
        }

        public NodeState WaitForGreenMan()
        {
            Mood = TownMood.Resting;
            StandStill();
            // looks at the light / the cars while waiting
            if (lights != null) Face(new Vector3(lights.transform.position.x, transform.position.y, lights.transform.position.z), 3f);
            return NodeState.Running;
        }

        public NodeState CrossAtLights()
        {
            if (Time.time < crossPauseUntil) { Mood = TownMood.Resting; StandStill(); return NodeState.Running; }
            Mood = TownMood.Walking;
            Vector3 goal = crossPath[crossIndex]; // road coordinates
            float speed = OnRoadLeg() ? walkSpeed * 1.25f : walkSpeed; // a bit quicker on the road
            float keepY = transform.position.y;
            if (RoadSafety.World.RoadPath.StepTowards(transform, goal, speed * Time.deltaTime, out Vector3 toGoal))
            {
                if (crossIndex == 3 || crossIndex == 0)
                {
                    crossStep = -crossStep; // end of the pavement: come back the same way
                    crossPauseUntil = Time.time + Random.Range(2f, 6f);
                }
                crossIndex += crossStep;
                return NodeState.Success;
            }
            Vector3 pos = transform.position;
            // step down from the kerb onto the road (|x| < 5 m) and back up on the far side
            float ground = Mathf.Abs(RoadSafety.World.RoadPath.X(pos)) < 5f ? RoadHeight : crossPath[crossIndex].y;
            pos.y = Mathf.MoveTowards(keepY, ground, 1.5f * Time.deltaTime);
            transform.position = pos;
            Face(transform.position + toGoal, 6f);
            walkPhase += Time.deltaTime * speed * 5f;
            float swing = Mathf.Sin(walkPhase) * 28f;
            SetLimb(legL, swing, 0f);
            SetLimb(legR, -swing, 0f);
            SetLimb(armL, -swing * 0.7f, 0f);
            SetLimb(armR, swing * 0.7f, 0f);
            if (upper != null) upper.localRotation = Quaternion.identity;
            return NodeState.Running;
        }

        // ---------- walker ----------

        public NodeState Walk()
        {
            Mood = TownMood.Walking;
            social = Mathf.Clamp01(social + Time.deltaTime * 0.06f);
            tired = Mathf.Clamp01(tired + Time.deltaTime * 0.012f);

            // pathA / pathB are road coordinates: the walk follows the bends of the pavement
            Vector3 target = direction > 0 ? pathB : pathA;
            Vector3 along = (pathB - pathA).normalized * direction;
            Vector3 keepRight = Vector3.Cross(Vector3.up, along) * 0.35f; // walk on your right, like the cars
            Vector3 goal = target + keepRight;

            if (RoadSafety.World.RoadPath.StepTowards(transform, goal, walkSpeed * Time.deltaTime, out Vector3 toGoal))
            {
                direction = -direction;
                return NodeState.Success;
            }
            Face(transform.position + toGoal, 6f);

            walkPhase += Time.deltaTime * walkSpeed * 5f;
            float swing = Mathf.Sin(walkPhase) * 28f;
            SetLimb(legL, swing, 0f);
            SetLimb(legR, -swing, 0f);
            SetLimb(armL, -swing * 0.7f, 0f);
            SetLimb(armR, swing * 0.7f, 0f);
            if (upper != null)
                upper.localRotation = Quaternion.identity;
            return NodeState.Running;
        }

        public NodeState Rest()
        {
            Mood = TownMood.Resting;
            if (restUntil < Time.time)
                restUntil = Time.time + Random.Range(2.5f, 4.5f);
            StandStill();
            tired = Mathf.Clamp01(tired - Time.deltaTime * 0.25f);
            if (Time.time >= restUntil - 0.05f)
            {
                tired = 0f;
                restUntil = 0f;
                return NodeState.Success;
            }
            return NodeState.Running;
        }

        private Townsperson FindPartner()
        {
            if (kind != Kind.Walker || partner != null || Time.time < cooldownUntil || social < 0.5f)
                return null;
            Townsperson best = null;
            float bestDistance = 3.2f;
            foreach (Townsperson other in All)
            {
                if (other == this || other.kind != Kind.Walker || other.partner != null || Time.time < other.cooldownUntil)
                    continue;
                if (other.social < 0.35f || other.Mood == TownMood.Waving)
                    continue;
                float d = Vector3.Distance(other.transform.position, transform.position);
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = other;
                }
            }
            return best;
        }

        public NodeState StartChat()
        {
            Townsperson other = FindPartner();
            if (other == null)
                return NodeState.Failure;
            float length = Random.Range(5f, 8f);
            partner = other;
            other.partner = this;
            chatLeader = true;
            other.chatLeader = false;
            chatStart = other.chatStart = Time.time;
            chatUntil = other.chatUntil = Time.time + length;
            return NodeState.Success;
        }

        public NodeState Chat()
        {
            Mood = TownMood.Chatting;
            if (partner == null || !partner.isActiveAndEnabled)
            {
                EndChat();
                return NodeState.Failure;
            }
            if (Time.time >= chatUntil)
            {
                EndChat();
                return NodeState.Success;
            }
            Vector3 toPartner = partner.transform.position - transform.position;
            toPartner.y = 0f;
            if (chatLeader && toPartner.magnitude > 1.3f)
            {
                // walk up to the neighbour first
                transform.position += Vector3.ClampMagnitude(toPartner.normalized * (toPartner.magnitude - 1.2f), walkSpeed * Time.deltaTime);
                Face(partner.transform.position, 6f);
                walkPhase += Time.deltaTime * walkSpeed * 5f;
                float swing = Mathf.Sin(walkPhase) * 28f;
                SetLimb(legL, swing, 0f);
                SetLimb(legR, -swing, 0f);
                chatUntil += Time.deltaTime;
                partner.chatUntil = chatUntil;
                ShowBubble(false);
                return NodeState.Running;
            }
            Face(partner.transform.position, 5f);
            StandStill();
            bool leaderSpeaks = Mathf.FloorToInt((Time.time - chatStart) / 1.7f) % 2 == 0;
            bool speaking = leaderSpeaks == chatLeader;
            if (speaking)
                Gesture();
            else
                Listen();
            ShowBubble(speaking);
            return NodeState.Running;
        }

        private void EndChat()
        {
            if (partner != null && partner.partner == this)
            {
                partner.partner = null;
                partner.social = 0f;
                partner.cooldownUntil = Time.time + 15f;
                partner.ShowBubble(false);
            }
            partner = null;
            social = 0f;
            cooldownUntil = Time.time + 15f;
            ShowBubble(false);
        }

        // ---------- body ----------

        private void Face(Vector3 point, float speed)
        {
            Vector3 flat = point - transform.position;
            flat.y = 0f;
            if (flat.sqrMagnitude < 0.0001f)
                return;
            Quaternion target = Quaternion.LookRotation(flat, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, target, 1f - Mathf.Exp(-speed * Time.deltaTime));
        }

        private void StandStill()
        {
            SetLimb(legL, 0f, 0f);
            SetLimb(legR, 0f, 0f);
        }

        private void Gesture()
        {
            float t = (Time.time + offset) * 5f;
            SetLimb(armR, -55f + Mathf.Sin(t) * 18f, -12f);
            SetLimb(armL, -25f + Mathf.Sin(t * 0.7f + 1f) * 12f, 8f);
            if (upper != null)
                upper.localRotation = Quaternion.Euler(Mathf.Sin(t * 0.5f) * 3f, Mathf.Sin(t * 0.4f) * 6f, 0f);
        }

        private void Listen()
        {
            SetLimb(armR, 0f, 0f);
            SetLimb(armL, 0f, 0f);
            if (upper != null)
                upper.localRotation = Quaternion.Euler(Mathf.Max(0f, Mathf.Sin((Time.time + offset) * 2.2f)) * 5f, 0f, 0f); // nods
        }

        private void SipTea()
        {
            // every few seconds, the glass goes up to the mouth
            float cycle = Mathf.Repeat(Time.time + offset, 6f);
            float lift = cycle < 1.2f ? Mathf.Sin(cycle / 1.2f * Mathf.PI) : 0f;
            SetLimb(armR, -40f - lift * 80f, -10f * lift);
            SetLimb(armL, -40f, 0f);
            if (upper != null)
                upper.localRotation = Quaternion.identity;
        }

        // The "..." bubble above people who chat is not shown any more: their talking gestures are enough.
        private void ShowBubble(bool on)
        {
            if (talkBubble != null && talkBubble.activeSelf)
                talkBubble.SetActive(false);
        }

        private static void SetLimb(Transform limb, float pitch, float roll)
        {
            if (limb != null)
                limb.localRotation = Quaternion.Euler(pitch, 0f, roll);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => All.Clear();

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            if (kind != Kind.Walker)
                return;
            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(pathA + Vector3.up * 0.2f, pathB + Vector3.up * 0.2f);
            if (Application.isPlaying)
                UnityEditor.Handles.Label(transform.position + Vector3.up * 2.2f, Mood.ToString());
        }
#endif
    }
}
