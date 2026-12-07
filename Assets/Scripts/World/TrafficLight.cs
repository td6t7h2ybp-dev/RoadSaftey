using System;
using UnityEngine;
using RoadSafety.AI;
using RoadSafety.Core;

namespace RoadSafety.World
{
    public enum LightColor
    {
        Red,
        Amber,
        Green
    }

    /// <summary>
    /// Traffic light of a crossroads (US 2.1). Two groups: the main road (the child's road)
    /// and the side road, always opposite. The colours change in a loop:
    /// main green → main amber → all red → side green → side amber → all red → ...
    /// When the child comes near, <see cref="SkipToAmber"/> is called so the child always
    /// meets a red light and can practise stopping.
    /// The cycle is run by a Behavior Designer tree (one branch per phase).
    /// It makes NO decision itself: its brain is the Behavior Designer tree BT_TrafficLight
    /// (Assets/_Project/BehaviorTrees, built in Tools > Behavior Designer), plugged into the
    /// External Behavior field of its Behavior Tree component. This script is only the body:
    /// it moves and animates, and answers the questions the tree's tasks ask.
    /// </summary>
    public class TrafficLight : MonoBehaviour
    {
        [Serializable]
        public class LampSet
        {
            public Renderer red;
            public Renderer amber;
            public Renderer green;
        }

        [Header("Durations (seconds)")]
        [SerializeField, Min(0.5f)] private float mainGreenTime = 8f;
        [SerializeField, Min(0.5f)] private float amberTime = 2f;
        [SerializeField, Min(0f)] private float allRedTime = 1.2f;
        [SerializeField, Min(0.5f)] private float sideGreenTime = 5f;

        [Header("Lamps")]
        [SerializeField] private LampSet[] mainHeads = new LampSet[0];
        [SerializeField] private LampSet[] sideHeads = new LampSet[0];
        [SerializeField] private Material offMaterial;
        [SerializeField] private Material redMaterial;
        [SerializeField] private Material amberMaterial;
        [SerializeField] private Material greenMaterial;

        private int phase;
        private float timer;
        private BehaviorDesigner.Runtime.BehaviorTree bdTree;
        private Material orange;

        /// <summary>Current phase (0 main green, 1 main amber, 2 all red, 3 side green, 4 side amber, 5 all red).</summary>
        public int Phase => phase;

        /// <summary>Behavior Designer task "Hold Phase": keeps the current colours; when the time is up, moves to the next phase.</summary>
        public NodeState Hold(int p)
        {
            timer += Time.deltaTime;
            if (timer >= Duration(p))
            {
                SetPhase((p + 1) % 6);
                return NodeState.Success;
            }
            return NodeState.Running;
        }

        // ---- used by the utility tasks of BT_TrafficLight ----

        /// <summary>Seconds spent in the current phase.</summary>
        public float PhaseTime => timer;

        /// <summary>Planned length (s) of the current phase.</summary>
        public float PhaseDuration => Duration(phase);

        /// <summary>Keeps the current colours one more tick (counts the time).</summary>
        public NodeState KeepPhase()
        {
            timer += Time.deltaTime;
            return NodeState.Running;
        }

        /// <summary>Moves to the next phase (green -> amber -> all red -> side green -> ...).</summary>
        public NodeState NextPhase()
        {
            SetPhase((phase + 1) % 6);
            return NodeState.Success;
        }

        /// <summary>True in the two all-red phases (2 and 5), when nobody may drive.</summary>
        public bool AllRed => phase == 2 || phase == 5;

        public LightColor Main { get; private set; } = LightColor.Green;
        public LightColor Side { get; private set; } = LightColor.Red;

        /// <summary>Raised when the main-road colour changes.</summary>
        public event Action<LightColor> MainChanged;

        public void Configure(LampSet[] main, LampSet[] side, Material off, Material red, Material amber, Material green)
        {
            mainHeads = main;
            sideHeads = side;
            offMaterial = off;
            redMaterial = red;
            amberMaterial = amber;
            greenMaterial = green;
        }

        private void Awake()
        {
            // a clear orange (the old amber looked yellow-red next to the golden light)
            if (amberMaterial != null)
            {
                orange = new Material(amberMaterial) { name = "M_Lamp_Orange (runtime)" };
                Color baseOrange = new Color(1f, 0.5f, 0.02f);
                if (orange.HasProperty("_BaseColor")) orange.SetColor("_BaseColor", baseOrange);
                if (orange.HasProperty("_EmissionColor")) orange.SetColor("_EmissionColor", new Color(1f, 0.42f, 0f) * 4f);
                orange.EnableKeyword("_EMISSION");
            }
        }

        private void Start() => SetPhase(0);

        /// <summary>If the main road is green, start the change to red now.</summary>
        public void SkipToAmber()
        {
            if (phase == 0)
                SetPhase(1);
        }

        /// <summary>
        /// Makes sure the child meets a red light (US 2.1): a green light turns amber now,
        /// and a red light that is about to end stays red a little longer
        /// (the side road gets its green again).
        /// </summary>
        public void TurnRedSoon(float minRedSeconds = 6f)
        {
            if (phase == 0)
            {
                SetPhase(1);
                return;
            }
            if (phase == 1)
                return;

            float remaining = Duration(phase) - timer;
            for (int p = phase + 1; p < 6; p++)
                remaining += Duration(p);
            if (remaining < minRedSeconds)
                SetPhase(3);
        }

        private float Duration(int p)
        {
            float d;
            switch (p)
            {
                case 0: d = mainGreenTime; break;
                case 1: d = Mathf.Max(amberTime, 3f); break;
                case 3: d = sideGreenTime; break;
                case 4: d = Mathf.Max(amberTime, 3f); break;
                default: d = allRedTime; break;
            }
            return d * LevelSession.LightTimeScale;
        }

        private void Update()
        {
            if (bdTree == null) bdTree = GetComponent<BehaviorDesigner.Runtime.BehaviorTree>();
            GameManager.MiseAJourUtilitaire(bdTree); // mise à jour utilitaire par le GameManager
        }

        private void SetPhase(int p)
        {
            phase = p;
            timer = 0f;
            LightColor oldMain = Main;
            Main = p == 0 ? LightColor.Green : p == 1 ? LightColor.Amber : LightColor.Red;
            Side = p == 3 ? LightColor.Green : p == 4 ? LightColor.Amber : LightColor.Red;
            Apply(mainHeads, Main);
            Apply(sideHeads, Side);
            if (Main != oldMain)
                MainChanged?.Invoke(Main);
        }

        private void Apply(LampSet[] heads, LightColor color)
        {
            if (heads == null)
                return;
            foreach (LampSet head in heads)
            {
                if (head == null)
                    continue;
                Set(head.red, color == LightColor.Red ? redMaterial : offMaterial);
                Set(head.amber, color == LightColor.Amber ? (orange != null ? orange : amberMaterial) : offMaterial);
                Set(head.green, color == LightColor.Green ? greenMaterial : offMaterial);
            }
        }

        private static void Set(Renderer lamp, Material material)
        {
            if (lamp != null && material != null)
                lamp.sharedMaterial = material;
        }
    }
}
