using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;
using UnityEngine;
using RoadSafety.World;
using RoadSafety.AI.BehaviorDesignerTasks;

// Options shared by several of the 4 scenario trees. Each tree = Entry -> Utility Selector -> options.
// Each option: U = curve(real game value) × conditions (0/1). A condition that is false gives U = 0,
// so the option is never chosen. Most options do one step per tick and return Success: the tree restarts
// and the Utility Selector re-scores every frame (the danger can always win, the player's braking can always
// calm things down).
namespace RoadSafety.AI.Pedestrians
{
    public static class PedConditions
    {
        public static UtilityCondition OnRoad(PedestrianAgent a) => new UtilityCondition("sur la route", a != null && a.onRoad);
        public static UtilityCondition AtKerb(PedestrianAgent a) => new UtilityCondition("au bord du trottoir (pas sur la route)", a != null && !a.onRoad && !a.gone);
        public static UtilityCondition Red(PedestrianAgent a) => new UtilityCondition("feu rouge pour les voitures (ou 2 s après la ceinture)", a != null && (a.LightIs(LightColor.Red) || a.PretApresCeinture));
        public static UtilityCondition PlayerComing(PedestrianAgent a) => new UtilityCondition("le joueur arrive (< 90 m)", a != null && a.PlayerApproaching);
        public static UtilityCondition Green(PedestrianAgent a) => new UtilityCondition("feu vert pour les voitures", a != null && a.LightIs(LightColor.Green));
        /// <summary>Normal pedestrians look before stepping off the kerb: the player must be at least this many seconds away (or stopped).</summary>
        public static UtilityCondition SafeGap(PedestrianAgent a, float seconds) =>
            new UtilityCondition($"le joueur est à plus de {seconds:0} s (il regarde avant de traverser)", a != null && a.SecondsToArrive >= seconds);
        public static UtilityCondition CarComing(PedestrianAgent a) => new UtilityCondition("la voiture du joueur vient vers moi", a != null && a.PlayerDrivingTowardsMe);
    }

    [TaskName("Reculer, surpris (FU)")]
    [TaskCategory("Fonctions utilitaires/Piétons")]
    [TaskDescription("U = logistique décroissante(t = temps avant l'arrivée du joueur, 0-8 s), 0,5 à t = 1,5 s × [sur la route] × [la voiture vient vers moi]. " +
                     "Le piéton voit la voiture au dernier moment et court au trottoir le plus proche. Si le joueur freine, t grandit et il reprend sa traversée.")]
    public class FleeDangerU : PedestrianAction
    {
        public PedestrianPoint point = PedestrianPoint.NearestKerb;
        public SharedFloat speed = 3.4f;
        [UnityEngine.Tooltip("Arrivé au trottoir d'en face : il devient son trottoir de départ.")]
        public SharedBool swapIfAtFarKerb = true;
        public SharedAnimationCurve curve = Curves.Logistic(1.5f / PedestrianAction.ArriveAxis, -30f);

        public override float GetUtility() => CurveU(curve, () => Curves.Logistic(1.5f / ArriveAxis, -30f), SecondsToArrive(), ArriveAxis, ArriveInput,
            PedConditions.OnRoad(agent), PedConditions.CarComing(agent));

        public override TaskStatus OnUpdate()
        {
            Transform t = agent.Point(point);
            agent.startledUntil = Time.time + 0.3f;
            agent.passDone = true;
            if (t == null || !agent.MoveTo(t.position, speed.Value)) return TaskStatus.Success; // un pas, puis réévaluation
            bool atFar = agent.farKerb != null && (agent.transform.position - agent.farKerb.position).sqrMagnitude < 0.25f;
            if (agent.kind == PedestrianKind.BehindTheBus && atFar) { agent.gone = true; agent.stateTime = 0f; } // he goes away, comes back behind the bus later
            else if (swapIfAtFarKerb.Value && atFar) agent.SwapKerbs();
            agent.onRoad = false;
            agent.waited = 0f;
            return TaskStatus.Success;
        }
    }

    [TaskName("Continuer de traverser (FU)")]
    [TaskCategory("Fonctions utilitaires/Piétons")]
    [TaskDescription("U = droite(mètres déjà traversés, 0 à largeur de la route) de 0,50 à 0,65 × [sur la route]. Avance vers le trottoir d'en face.")]
    public class KeepCrossingU : PedestrianAction
    {
        public SharedFloat speed = 1.15f;
        [UnityEngine.Tooltip("Piéton du bus : une fois en face il s'en va (il revient derrière le bus quand le joueur est loin).")]
        public SharedBool leaveAfter = false;
        public SharedAnimationCurve curve = Curves.Line(0.5f, 0.65f);

        public override float GetUtility() => CurveU(curve, () => Curves.Line(0.5f, 0.65f), agent != null ? agent.Crossed : 0f, agent != null ? agent.RoadWidth : 8f, CrossedInput,
            PedConditions.OnRoad(agent));

        public override TaskStatus OnUpdate()
        {
            if (!agent.MoveTo(agent.farKerb.position, speed.Value)) return TaskStatus.Success;
            agent.onRoad = false;
            agent.waited = 0f;
            if (leaveAfter.Value) { agent.gone = true; agent.stateTime = 0f; }
            else agent.SwapKerbs();
            return TaskStatus.Success;
        }
    }

    [TaskName("Commencer à traverser au rouge (FU)")]
    [TaskCategory("Fonctions utilitaires/Piétons")]
    [TaskDescription("U = logistique croissante(secondes d'attente, 0-10 s), 0,5 à 1,5 s × [au bord] × [feu rouge pour les voitures] × [le joueur arrive]. Descend sur la route.")]
    public class StartCrossingU : PedestrianAction
    {
        public SharedAnimationCurve curve = Curves.Logistic(0.15f, 25f);

        public override float GetUtility() => CurveU(curve, () => Curves.Logistic(0.15f, 25f), agent != null ? agent.waited : 0f, 10f, "secondes d'attente au trottoir (s)",
            PedConditions.AtKerb(agent), PedConditions.Red(agent), PedConditions.PlayerComing(agent), PedConditions.SafeGap(agent, 3f));

        public override TaskStatus OnUpdate()
        {
            agent.onRoad = true;
            return TaskStatus.Success;
        }
    }

    [TaskName("Attendre au bord du trottoir (FU)")]
    [TaskCategory("Fonctions utilitaires/Piétons")]
    [TaskDescription("U = droite(secondes d'attente, 0-15 s) de 0,45 à 0,35 × [au bord du trottoir]. Option de repos : attend au feu et compte le temps.")]
    public class WaitOnKerbU : WaitOnKerb
    {
        public SharedAnimationCurve curve = Curves.Line(0.45f, 0.35f);

        public override float GetUtility() => CurveU(curve, () => Curves.Line(0.45f, 0.35f), agent != null ? agent.waited : 0f, 15f, "secondes d'attente au trottoir (s)",
            PedConditions.AtKerb(agent));
    }

    [TaskName("Faire une remarque au conducteur (FU)")]
    [TaskCategory("Fonctions utilitaires/Piétons")]
    [TaskDescription("U = logistique décroissante(secondes depuis le klaxon, 0-3 s), 0,5 à 0,9 s × [la voiture était à < 30 m quand elle a klaxonné]. " +
                     "Le vieux monsieur s'arrête, se tourne vers le conducteur et fait une remarque (voix). Pendant qu'il parle, x = 0.")]
    public class MakeRemarkU : MakeRemark
    {
        public SharedFloat maxDistance = 30f;
        public SharedAnimationCurve curve = Curves.Logistic(0.3f, -15f);

        public override float GetUtility()
        {
            if (agent == null) return 0f;
            float since = Time.time < agent.remarkUntil ? 0f : Time.time - agent.honkedAt;
            return CurveU(curve, () => Curves.Logistic(0.3f, -15f), since, 3f, "secondes depuis le klaxon (s)",
                new UtilityCondition("klaxon quand la voiture était à < 30 m", agent.honkDistance < maxDistance.Value));
        }
    }

    [TaskName("(retiré) S'en aller puis revenir derrière le bus")]
    [TaskCategory("Fonctions utilitaires/Piétons/Retiré")]
    [TaskDescription("Retiré (revue du professeur). Le retour derrière le bus est fait par PedestrianAgent quand le joueur est loin. U = 0.")]
    public class WalkAwayAndComeBackU : PedestrianAction
    {
        public override float GetUtility() => 0f;
        public override TaskStatus OnUpdate() => TaskStatus.Success;
    }
}
