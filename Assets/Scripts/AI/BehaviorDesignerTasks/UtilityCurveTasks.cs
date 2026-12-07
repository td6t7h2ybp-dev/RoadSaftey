using System.Collections.Generic;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;
using UnityEngine;
using RoadSafety.World;

// Utility-function tasks with a CURVE (course "Fonction utilitaire").
// Each option placed under a Utility Selector computes:
//
//     U = curve( normalised input )  ×  conditions (each 0 or 1)
//
// - the curve is a SharedAnimationCurve: it shows (and can be edited) in the Behavior Designer
//   inspector when the task is selected; its default shape is the logistic / linear curve of the course;
// - the conditions are listed by name (e.g. "feu rouge pour les voitures");
// - the score goes through UtilityFunctions.Score (the central utility function, US 5.3) and is
//   drawn live by UtilityCurveView (F2 in Play mode): curve, current point, conditions, U.
namespace RoadSafety.AI.BehaviorDesignerTasks
{
    public struct UtilityCondition
    {
        public string Label;
        public bool Ok;
        public UtilityCondition(string label, bool ok) { Label = label; Ok = ok; }
    }

    /// <summary>Ready-made curve shapes on 0..1 (normalised input) used as defaults.</summary>
    public static class Curves
    {
        /// <summary>Samples the logistic U = 1 / (1 + e^(-b (x - mid))) on 0..1.</summary>
        public static AnimationCurve Logistic(float mid, float b)
        {
            var keys = new Keyframe[21];
            for (int i = 0; i <= 20; i++)
            {
                float x = i / 20f;
                keys[i] = new Keyframe(x, UtilityFunctions.Logistic(x, 1f, b, -mid, 0f));
            }
            var c = new AnimationCurve(keys);
            for (int i = 0; i < keys.Length; i++) c.SmoothTangents(i, 0f);
            return c;
        }

        /// <summary>Straight line from (0, a) to (1, b).</summary>
        public static AnimationCurve Line(float a, float b) => AnimationCurve.Linear(0f, a, 1f, b);

        /// <summary>
        /// Gaussian bell sampled on 0..1 : U = peak · e^(-((x - centre) / width)²).
        /// Used for "the right moment" decisions (e.g. step out when the player arrives in about 3 s).
        /// </summary>
        public static AnimationCurve Gauss(float centre, float width, float peak)
        {
            var keys = new Keyframe[41];
            for (int i = 0; i <= 40; i++)
            {
                float x = i / 40f, z = (x - centre) / Mathf.Max(0.001f, width);
                keys[i] = new Keyframe(x, peak * Mathf.Exp(-z * z));
            }
            var c = new AnimationCurve(keys);
            for (int i = 0; i < keys.Length; i++) c.SmoothTangents(i, 0f);
            return c;
        }

        /// <summary>Bell: low near 0, high in the middle, low again near 1.</summary>
        public static AnimationCurve Bell(float peakX, float peak) =>
            new AnimationCurve(new Keyframe(0f, 0.05f), new Keyframe(peakX, peak), new Keyframe(1f, 0.05f));
    }

    /// <summary>
    /// An action of a Utility Selector whose utility is a curve of one game value times named conditions.
    /// </summary>
    public abstract class CurveUtilityAction<T> : AgentAction<T> where T : Component
    {
        [UnityEngine.Tooltip("Utility curve: x = input / Input Max (0..1), y = utility (0..1).")]
        public SharedAnimationCurve curve;
        [UnityEngine.Tooltip("Value of the input that maps to x = 1 on the curve.")]
        public SharedFloat inputMax = 1f;

        private readonly List<UtilityCondition> conditions = new List<UtilityCondition>();

        protected abstract string InputName { get; }
        protected abstract float Input();
        protected virtual void Conditions(List<UtilityCondition> c) { }

        public override float GetUtility()
        {
            if (agent == null || curve == null || curve.Value == null) return 0f;
            float raw = Input();
            float x = inputMax.Value > 0f ? Mathf.Clamp01(raw / inputMax.Value) : 0f;
            float u = Mathf.Clamp01(curve.Value.Evaluate(x));
            conditions.Clear();
            Conditions(conditions);
            foreach (UtilityCondition c in conditions)
                if (!c.Ok) u = 0f;
            u = UtilityFunctions.Score(agent, FriendlyName, u);
            UtilityCurveView.Report(agent, FriendlyName, curve.Value, x, raw, InputName, conditions, u, inputMax.Value);
            return u;
        }
    }

    // ===================================================================== traffic light (BT_TrafficLight)

    [TaskCategory("Fonctions utilitaires/Feu tricolore")]
    [TaskName("Garder la couleur actuelle")]
    [TaskDescription("U = courbe(temps écoulé / durée de la phase). Élevée au début de la couleur, tombe à 0 à la fin. Garde la couleur.")]
    public class KeepPhaseU : CurveUtilityAction<TrafficLight>
    {
        public KeepPhaseU() { curve = Curves.Logistic(0.9f, -14f); }
        protected override string InputName => "temps écoulé / durée de la phase";
        protected override float Input() => agent.PhaseDuration > 0f ? agent.PhaseTime / agent.PhaseDuration : 1f;
        public override TaskStatus OnUpdate() => Status.Of(agent.KeepPhase());
    }

    [TaskCategory("Fonctions utilitaires/Feu tricolore")]
    [TaskName("Passer à la couleur suivante")]
    [TaskDescription("U = courbe(temps écoulé / durée) × [aucun piéton sur le passage pendant le tout rouge]. Monte à la fin de la phase. Passe à la couleur suivante (vert → orange → rouge).")]
    public class NextPhaseU : CurveUtilityAction<TrafficLight>
    {
        public NextPhaseU() { curve = Curves.Logistic(0.95f, 25f); }
        protected override string InputName => "temps écoulé / durée de la phase";
        protected override float Input() => agent.PhaseDuration > 0f ? agent.PhaseTime / agent.PhaseDuration : 1f;
        protected override void Conditions(List<UtilityCondition> c)
        {
            // the all-red phase lasts until the last pedestrian has left the zebra crossing
            c.Add(new UtilityCondition("aucun piéton sur le passage (tout rouge)", !agent.AllRed || !Townsperson.AnyoneOnTheRoad()));
        }
        public override TaskStatus OnUpdate() => Status.Of(agent.NextPhase());
    }

    // ===================================================================== other cars (BT_OtherCar)

    [TaskCategory("Fonctions utilitaires/Voitures")]
    [TaskName("Rouler normalement")]
    [TaskDescription("U = courbe(distance à la prochaine ligne d'arrêt) × [voie libre]. Plus la ligne est loin, plus on roule normalement.")]
    public class CruiseU : CurveUtilityAction<NpcCar>
    {
        public CruiseU() { curve = Curves.Logistic(0.3f, 12f); inputMax = 40f; }
        protected override string InputName => "distance à la prochaine ligne d'arrêt (m)";
        protected override float Input() => agent.NextLineDistance(out bool _);
        protected override void Conditions(List<UtilityCondition> c)
        {
            agent.NextLineDistance(out bool blocked);
            c.Add(new UtilityCondition("voie libre (feu vert, pas de piéton)", !blocked || agent.NextLineDistance(out _) > 30f));
        }
        public override TaskStatus OnUpdate() => Status.Of(agent.Cruise());
    }

    [TaskCategory("Fonctions utilitaires/Voitures")]
    [TaskName("Ralentir à l'approche du feu")]
    [TaskDescription("U = courbe en cloche(distance à la ligne) × [feu rouge ou piéton]. Maximale 15 à 25 m avant le feu. Ralentit.")]
    public class SlowDownU : CurveUtilityAction<NpcCar>
    {
        public SlowDownU() { curve = Curves.Bell(0.5f, 0.85f); inputMax = 40f; }
        protected override string InputName => "distance à la prochaine ligne d'arrêt (m)";
        protected override float Input() => agent.NextLineDistance(out bool _);
        protected override void Conditions(List<UtilityCondition> c)
        {
            agent.NextLineDistance(out bool blocked);
            c.Add(new UtilityCondition("feu rouge ou piéton à la ligne", blocked));
        }
        public override TaskStatus OnUpdate() => Status.Of(agent.SlowDown());
    }

    [TaskCategory("Fonctions utilitaires/Voitures")]
    [TaskName("S'arrêter à la ligne")]
    [TaskDescription("U = courbe logistique(distance à la ligne) × [feu rouge ou piéton]. Vaut 1 près de la ligne. S'arrête à la ligne.")]
    public class StopAtLineU : CurveUtilityAction<NpcCar>
    {
        public StopAtLineU() { curve = Curves.Logistic(0.3f, -14f); inputMax = 40f; }
        protected override string InputName => "distance à la prochaine ligne d'arrêt (m)";
        protected override float Input() => agent.NextLineDistance(out bool _);
        protected override void Conditions(List<UtilityCondition> c)
        {
            agent.NextLineDistance(out bool blocked);
            c.Add(new UtilityCondition("feu rouge ou piéton à la ligne", blocked));
        }
        public override TaskStatus OnUpdate() => Status.Of(agent.StopAtLine());
    }

    [TaskCategory("Fonctions utilitaires/Voitures")]
    [TaskName("Freiner (obstacle devant)")]
    [TaskDescription("U = courbe(distance à l'obstacle devant). Vaut 1 tout près. Freine.")]
    public class BrakeU : CurveUtilityAction<NpcCar>
    {
        public BrakeU() { curve = Curves.Logistic(0.15f, -30f); inputMax = 60f; }
        protected override string InputName => "distance à l'obstacle devant (m)";
        protected override float Input() => agent.ObstacleDistance();
        public override TaskStatus OnUpdate() => Status.Of(agent.Brake());
    }

    // ===================================================================== pedestrians at the lights (BT_Crosser)

    [TaskCategory("Fonctions utilitaires/Piétons")]
    [TaskName("Déjà sur le passage piéton ?")]
    [TaskDescription("Réussit si le piéton est déjà sur le passage piéton.")]
    public class IsOnTheRoad : AgentConditional<Townsperson>
    {
        public override TaskStatus OnUpdate() => Status.Of(agent.OnTheRoad());
    }

    [TaskCategory("Fonctions utilitaires/Piétons")]
    [TaskName("Arrivé au bord du trottoir ?")]
    [TaskDescription("Réussit si le piéton est au bord du trottoir et que le passage piéton est la prochaine étape.")]
    public class IsAtTheKerb : AgentConditional<Townsperson>
    {
        public override TaskStatus OnUpdate() => Status.Of(agent.AtKerbBeforeRoad());
    }

    [TaskCategory("Fonctions utilitaires/Piétons")]
    [TaskName("Finir de traverser")]
    [TaskDescription("Continue de traverser jusqu'au trottoir d'en face.")]
    public class FinishCrossing : AgentAction<Townsperson>
    {
        public override TaskStatus OnUpdate() => Status.Of(agent.CrossRoad());
    }

    [TaskCategory("Fonctions utilitaires/Piétons")]
    [TaskName("Marcher sur le trottoir")]
    [TaskDescription("Marche sur le trottoir jusqu'au bord ou jusqu'au bout du trottoir.")]
    public class WalkThePavement : AgentAction<Townsperson>
    {
        public override TaskStatus OnUpdate() => Status.Of(agent.WalkPavement());
    }

    [TaskCategory("Fonctions utilitaires/Piétons")]
    [TaskName("Attendre au bord du trottoir")]
    [TaskDescription("U = courbe(secondes d'attente). Commence à 0,6 et baisse doucement (impatience). Attend en regardant le feu.")]
    public class WaitAtKerbU : CurveUtilityAction<Townsperson>
    {
        public WaitAtKerbU() { curve = Curves.Line(0.6f, 0.3f); inputMax = 30f; }
        protected override string InputName => "secondes d'attente au trottoir";
        protected override float Input() => agent.WaitedAtKerb;
        protected override void Conditions(List<UtilityCondition> c) =>
            c.Add(new UtilityCondition("au bord du trottoir", agent.AtKerbBeforeRoad()));
        public override TaskStatus OnUpdate() => Status.Of(agent.WaitAtKerb());
    }

    [TaskCategory("Fonctions utilitaires/Piétons")]
    [TaskName("Traverser sur le passage piéton")]
    [TaskDescription("U = courbe logistique(distance de la voiture la plus proche) × [feu rouge pour les voitures]. Traverse sur le passage piéton.")]
    public class CrossNowU : CurveUtilityAction<Townsperson>
    {
        public CrossNowU() { curve = Curves.Logistic(0.25f, 18f); inputMax = 60f; }
        protected override string InputName => "voiture la plus proche (m)";
        protected override float Input() => agent.NearestCarDistance();
        protected override void Conditions(List<UtilityCondition> c)
        {
            c.Add(new UtilityCondition("au bord du trottoir", agent.AtKerbBeforeRoad()));
            c.Add(new UtilityCondition("feu rouge pour les voitures", Townsperson.PedestriansMayCross()));
        }
        public override TaskStatus OnUpdate() => Status.Of(agent.CrossRoad());
    }

    [TaskCategory("Fonctions utilitaires/Piétons")]
    [TaskName("Regarder à gauche et à droite")]
    [TaskDescription("Avant de traverser : tourne la tête vers les voitures qui arrivent des deux côtés (1 s), puis réussit.")]
    public class LookBothWays : AgentAction<Townsperson>
    {
        public override TaskStatus OnUpdate() => Status.Of(agent.LookBothWays());
    }

    [TaskCategory("Fonctions utilitaires/Voitures")]
    [TaskName("Piéton sur le passage devant ?")]
    [TaskDescription("Réussit si un piéton traverse sur un passage piéton à moins de 18 m devant la voiture.")]
    public class PedestrianCrossingAhead : AgentConditional<NpcCar>
    {
        public override TaskStatus OnUpdate() => Status.Of(agent.PedestrianCrossingAhead(18f));
    }

    [TaskCategory("Fonctions utilitaires/Voitures")]
    [TaskName("Laisser passer le piéton")]
    [TaskDescription("S'arrête avant le passage piéton et attend que le piéton ait traversé.")]
    public class GiveWayToPedestrian : AgentAction<NpcCar>
    {
        public override TaskStatus OnUpdate() => Status.Of(agent.GiveWay());
    }

    // ===================================================================== options so that each tree is ONE Utility Selector

    [TaskCategory("Fonctions utilitaires/Voitures")]
    [TaskName("Laisser passer le piéton (FU)")]
    [TaskDescription("U = courbe logistique(distance au piéton sur le passage) × [un piéton traverse devant]. Vaut 1 tout près du passage. S'arrête et attend.")]
    public class GiveWayU : CurveUtilityAction<NpcCar>
    {
        public GiveWayU() { curve = Curves.Logistic(0.5f, -16f); inputMax = 30f; }
        protected override string InputName => "distance au piéton qui traverse (m)";
        protected override float Input() => agent.PedestrianCrossingAhead(30f) ? agent.CrossingDistance : 30f;
        protected override void Conditions(List<UtilityCondition> c) =>
            c.Add(new UtilityCondition("un piéton traverse devant", agent.PedestrianCrossingAhead(30f)));
        public override TaskStatus OnUpdate() => Status.Of(agent.GiveWay());
    }

    [TaskCategory("Fonctions utilitaires/Piétons")]
    [TaskName("Marcher sur le trottoir (FU)")]
    [TaskDescription("U = courbe(distance au bord du trottoir) × [pas encore au bord, pas sur la route]. Élevée loin du passage, baisse en arrivant au bord.")]
    public class WalkPavementU : CurveUtilityAction<Townsperson>
    {
        public WalkPavementU() { curve = Curves.Line(0.3f, 0.8f); inputMax = 40f; }
        protected override string InputName => "distance au bord du trottoir (m)";
        protected override float Input() => agent.DistanceToKerb();
        protected override void Conditions(List<UtilityCondition> c)
        {
            c.Add(new UtilityCondition("pas arrivé au bord du trottoir", !agent.AtKerbBeforeRoad()));
            c.Add(new UtilityCondition("pas sur la route", !agent.OnTheRoad()));
        }
        public override TaskStatus OnUpdate() => Status.Of(agent.WalkPavement());
    }

    [TaskCategory("Fonctions utilitaires/Piétons")]
    [TaskName("Finir de traverser (FU)")]
    [TaskDescription("U = courbe(distance qui reste jusqu'au trottoir d'en face) × [déjà sur le passage]. Toujours très élevée sur la route : on ne s'arrête jamais au milieu.")]
    public class FinishCrossingU : CurveUtilityAction<Townsperson>
    {
        public FinishCrossingU() { curve = Curves.Line(0.95f, 1f); inputMax = 12f; }
        protected override string InputName => "distance au trottoir d'en face (m)";
        protected override float Input() => agent.DistanceToFarKerb();
        protected override void Conditions(List<UtilityCondition> c) =>
            c.Add(new UtilityCondition("déjà sur le passage piéton", agent.OnTheRoad()));
        public override TaskStatus OnUpdate() => Status.Of(agent.CrossRoad());
    }
}
