using System.Collections.Generic;
using System.Reflection;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;
using UnityEngine;
using BDTask = BehaviorDesigner.Runtime.Tasks.Task;

// The 4 evaluation scenarios, each = ONE Behavior Designer tree:
//
//     Entry -> Utility Selector -> options (each U = curve(input) × conditions)
//
// The tree is built here at start so that every scenario uses exactly the reviewed set of options
// (the old trees saved in the scene had redundant options). Select the pedestrian in Play mode and open
// Tools > Behavior Designer > Editor to see the tree, and RoadSafety > IA > Courbes des fonctions utilitaires
// to see every curve with its real axes.
//
// Input used by every danger option: t = distance / speed of the player's car (s).
namespace RoadSafety.AI.Pedestrians
{
    public static class ScenarioTrees
    {
        /// <summary>The options of the Utility Selector of one scenario, in display order.</summary>
        public static List<BDTask> Options(PedestrianAgent a)
        {
            switch (a.kind)
            {
                case PedestrianKind.DistractedPhone:
                    return new List<BDTask>
                    {
                        new WaitScrollingPhone(),        // repos        : 0,50 -> 0,35 selon l'attente
                        new CrossOnRedForCars(),         // permis       : feu rouge voitures
                        new StepOutWithoutLooking(),     // le scénario  : cloche, max à t = 3 s
                        new HesitateU(),                 // piéton hésitant : deux pas, s'arrête, revient
                        new KeepCrossingU { speed = 1.0f },
                        new FleeDangerU(),               // dernier moment : t < 1,5 s
                    };

                case PedestrianKind.UnpredictableChild:
                    return new List<BDTask>
                    {
                        new WaitOnKerbU(),               // repos (il gigote)
                        new StartCrossingU(),            // permis       : feu rouge voitures
                        new ChildDashOutU(),             // le scénario  : cloche, max à t = 4 s
                        new HurryToFarKerb(),            // continuer    : monte avec les mètres traversés
                        new TurnBack(),                  // demi-tour    : monte quand t < 3 s
                    };

                case PedestrianKind.BehindTheBus:
                    return new List<BDTask>
                    {
                        new StayHiddenBehindBus(),       // repos 0,40
                        new SurgeOutFromBus(),           // le scénario  : cloche, max à t = 2,5 s, si V ≥ 3 m/s
                        new KeepCrossingU { speed = 1.6f, leaveAfter = true },
                        new FleeDangerU(),               // dernier moment : t < 1,5 s
                    };

                default: // OldMan
                    return new List<BDTask>
                    {
                        new WaitOnKerbU(),               // s'arrête au feu d'en face
                        new OldManCrossU(),              // traverse lentement au feu
                        new RaiseHandToCars(),           // lève la main + voix quand t < 4 s
                        new MakeRemarkU(),               // remarque (voix) après un klaxon
                    };
            }
        }

        /// <summary>Replaces the tree of the pedestrian by Entry -> Utility Selector -> Options().</summary>
        public static void Build(PedestrianAgent agent, BehaviorTree tree)
        {
            if (agent == null || tree == null) return;
            List<BDTask> options = Options(agent);

            tree.DisableBehavior();
            BehaviorSource source = tree.GetBehaviorSource();

            // tasks created in code need their NodeData (Behavior Designer uses it while running)
            var selector = new UtilitySelector { ID = 1, FriendlyName = "Utility Selector – " + agent.kind, NodeData = new NodeData() };
            int id = 2;
            for (int i = 0; i < options.Count; i++)
            {
                BDTask t = options[i];
                t.ID = id++;
                t.FriendlyName = NameOf(t);
                t.NodeData = new NodeData();
                selector.AddChild(t, i);
            }

            source.EntryTask = new EntryTask { ID = 0, FriendlyName = "Entry", NodeData = new NodeData() };
            source.RootTask = selector;
            source.DetachedTasks = null;
            source.HasSerialized = true; // do not reload the old tree saved in the scene
            tree.RestartWhenComplete = true;
            tree.EnableBehavior();
            UtilityCurveView.Forget(agent);
            UtilityFunctions.Forget(agent); // only the new options in the curve window
            Debug.Log($"[{agent.name}] Arbre FU construit : {options.Count} options ({agent.kind}).");
        }

        /// <summary>The [TaskName] shown in Behavior Designer (it is also the key of the utility in the curve window).</summary>
        private static string NameOf(BDTask t)
        {
            foreach (CustomAttributeData a in t.GetType().GetCustomAttributesData())
                if (a.AttributeType.Name == "TaskNameAttribute" && a.ConstructorArguments.Count > 0)
                    return a.ConstructorArguments[0].Value as string ?? t.GetType().Name;
            return t.GetType().Name;
        }
    }
}
