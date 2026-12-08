using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;
using UnityEngine;
using RoadSafety.World;
using RoadSafety.AI;
using RoadSafety.AI.BehaviorDesignerTasks;

// Behavior Designer tasks of the evaluation pedestrians (PNJ behaviours 1, 2 and 4).
// They appear in the Behavior Designer editor under Tasks > Custom > Pedestrians.
// Conditionals answer a question, Actions do something; the Actions used under a
// Utility Selector return their "fonction d'utilité" in GetUtility().
namespace RoadSafety.AI.Pedestrians
{
    // ======================================================================== bases

    public abstract class PedestrianConditional : Conditional
    {
        protected PedestrianAgent agent;
        public override void OnAwake() => agent = GetComponent<PedestrianAgent>();
    }

    public abstract class PedestrianAction : Action
    {
        protected PedestrianAgent agent;
        public override void OnAwake() => agent = GetComponent<PedestrianAgent>();

        public override void OnStart()
        {
            if (agent == null) return;
            agent.currentTask = FriendlyName;
        }

        /// <summary>Utility clamped to 0..1 and shown above the pedestrian's head.</summary>
        protected float Report(float u)
        {
            u = UtilityFunctions.Score(agent, FriendlyName, u); // US 5.3: central utility function
            if (agent != null) agent.ReportUtility(FriendlyName, u);
            return u;
        }

        /// <summary>
        /// U = curve(raw / max) × conditions (each 0 or 1). The curve shows in the Behavior Designer
        /// inspector (field "curve") and live in RoadSafety > IA > Courbes des fonctions utilitaires.
        /// </summary>
        protected float CurveU(SharedAnimationCurve curve, System.Func<AnimationCurve> fallback, float raw, float max, string input, params UtilityCondition[] conditions)
        {
            if (agent == null || curve == null) return 0f;
            // trees saved before the curve existed load it empty: use the default curve (and keep it, so it shows in the inspector)
            if (curve.Value == null || curve.Value.length == 0) curve.Value = fallback();
            float x = max > 0f ? Mathf.Clamp01(raw / max) : 0f;
            float u = Mathf.Clamp01(curve.Value.Evaluate(x));
            foreach (UtilityCondition c in conditions) if (!c.Ok) u = 0f;
            u = Report(u);
            UtilityCurveView.Report(agent, FriendlyName, curve.Value, x, raw, input, new System.Collections.Generic.List<UtilityCondition>(conditions), u, max);
            return u;
        }

        protected float DistanceFromStartKerb()
        {
            if (agent == null || agent.startKerb == null) return 0f;
            Vector3 d = agent.transform.position - agent.startKerb.position; d.y = 0f;
            return d.magnitude;
        }

        protected float CarDistance() => agent == null ? 99f : Mathf.Max(0f, agent.PlayerDistance);

        /// <summary>Temps avant l'arrivée du joueur (s) = d / V. Entrée commune des options liées au joueur.</summary>
        protected float SecondsToArrive() => agent == null ? 99f : agent.SecondsToArrive;

        /// <summary>Axe X des courbes "temps avant l'arrivée du joueur" : 0 à 8 s.</summary>
        public const float ArriveAxis = 8f;
        public const string ArriveInput = "temps avant l'arrivée du joueur = distance / vitesse (s)";
        public const string CrossedInput = "mètres déjà traversés (m)";
    }

    // ======================================================================== conditionals

    [TaskCategory("Custom/Pedestrians")]
    [TaskDescription("Success while the pedestrian is on the road (crossing).")]
    public class IsOnRoad : PedestrianConditional
    {
        public override TaskStatus OnUpdate() => agent != null && agent.onRoad ? TaskStatus.Success : TaskStatus.Failure;
    }

    [TaskCategory("Custom/Pedestrians")]
    [TaskDescription("Success once the pedestrian has crossed and left (behind the bus).")]
    public class IsGone : PedestrianConditional
    {
        public override TaskStatus OnUpdate() => agent != null && agent.gone ? TaskStatus.Success : TaskStatus.Failure;
    }

    [TaskCategory("Custom/Pedestrians")]
    [TaskDescription("Success if the player's car is about to run into the pedestrian.")]
    public class CarAboutToHitMe : PedestrianConditional
    {
        public override TaskStatus OnUpdate() => agent != null && agent.CarAboutToHitMe() ? TaskStatus.Success : TaskStatus.Failure;
    }

    [TaskCategory("Custom/Pedestrians")]
    [TaskDescription("Success if the main-road traffic light (the cars' light) shows this colour.")]
    public class LightIs : PedestrianConditional
    {
        public LightColor color = LightColor.Red;
        public override TaskStatus OnUpdate() => agent != null && agent.LightIs(color) ? TaskStatus.Success : TaskStatus.Failure;
    }

    [TaskCategory("Custom/Pedestrians")]
    [TaskDescription("Success during the first seconds after the cars' light went from red to green.")]
    public class LightJustTurnedGreen : PedestrianConditional
    {
        public SharedFloat window = 1f;
        public override TaskStatus OnUpdate() =>
            agent != null && Time.time - agent.greenAt < window.Value ? TaskStatus.Success : TaskStatus.Failure;
    }

    [TaskCategory("Custom/Pedestrians")]
    [TaskDescription("Success once the pedestrian has waited on the kerb at least this long (temps écoulé).")]
    public class WaitedAtLeast : PedestrianConditional
    {
        public SharedFloat seconds = 1.5f;
        public override TaskStatus OnUpdate() => agent != null && agent.waited >= seconds.Value ? TaskStatus.Success : TaskStatus.Failure;
    }

    // ---------- conditions of the evaluation slide (in blue), one node each

    [TaskCategory("Custom/Pedestrians/Conditions")]
    [TaskDescription("Piéton dans zone: Success while the pedestrian stands in the crossing zone (on the kerb at the crosswalk).")]
    public class PedestrianInZone : PedestrianConditional
    {
        public SharedFloat radius = 3f;
        public override TaskStatus OnUpdate() =>
            agent != null && agent.startKerb != null && (agent.transform.position - agent.startKerb.position).sqrMagnitude < radius.Value * radius.Value
                ? TaskStatus.Success : TaskStatus.Failure;
    }

    [TaskCategory("Custom/Pedestrians/Conditions")]
    [TaskDescription("Aléatoire: Success when the pedestrian's random roll (re-rolled while waiting) is below the chance.")]
    public class RandomChance : PedestrianConditional
    {
        public SharedFloat chance = 0.5f;
        public override TaskStatus OnUpdate() => agent != null && agent.roll < chance.Value ? TaskStatus.Success : TaskStatus.Failure;
    }

    [TaskCategory("Custom/Pedestrians/Conditions")]
    [TaskDescription("Vitesse player > 50: Success when the player's car goes faster than this (in % of its top speed).")]
    public class PlayerSpeedAbove : PedestrianConditional
    {
        public SharedFloat percent = 50f;
        public override TaskStatus OnUpdate() => PedestrianAgent.PlayerSpeedPercent > percent.Value ? TaskStatus.Success : TaskStatus.Failure;
    }

    [TaskCategory("Custom/Pedestrians/Conditions")]
    [TaskDescription("Player éloigné: Success when the player's car is on the main road and between min and max metres before the pedestrian.")]
    public class PlayerIsFar : PedestrianConditional
    {
        public SharedFloat min = 22f;
        public SharedFloat max = 130f;
        public override TaskStatus OnUpdate()
        {
            if (agent == null) return TaskStatus.Failure;
            float d = agent.PlayerDistance;
            return PedestrianAgent.PlayerOnMainRoad && d > min.Value && d < max.Value ? TaskStatus.Success : TaskStatus.Failure;
        }
    }

    // ======================================================================== plain actions

    [TaskCategory("Custom/Pedestrians")]
    [TaskDescription("Walks / runs to a point. Running until there, then Success.")]
    public class MoveToPoint : PedestrianAction
    {
        public PedestrianPoint point = PedestrianPoint.FarKerb;
        public SharedFloat speed = 1.2f;
        public SharedBool startled = false;
        private Transform target;

        public override void OnStart()
        {
            base.OnStart();
            target = agent.Point(point);
            agent.startled = startled.Value;
            agent.stateTime = 0f;
        }

        public override TaskStatus OnUpdate()
        {
            if (target == null) return TaskStatus.Failure;
            return agent.MoveTo(target.position, speed.Value) ? TaskStatus.Success : TaskStatus.Running;
        }

        public override void OnEnd()
        {
            if (agent != null) agent.startled = false;
        }
    }

    [TaskCategory("Custom/Pedestrians")]
    [TaskDescription("Steps onto the road (starts crossing).")]
    public class StepOntoRoad : PedestrianAction
    {
        public override TaskStatus OnUpdate()
        {
            agent.onRoad = true;
            return TaskStatus.Success;
        }
    }

    [TaskCategory("Custom/Pedestrians")]
    [TaskDescription("Off the road again. swapKerbs = true if they reached the other side (it becomes home).")]
    public class LeaveRoad : PedestrianAction
    {
        public SharedBool swapKerbs = true;
        [UnityEngine.Tooltip("Instead: swap only if they ended up on the far kerb (after running to the nearest kerb).")]
        public SharedBool swapIfAtFarKerb = false;
        public override TaskStatus OnUpdate()
        {
            bool atFar = agent.farKerb != null && (agent.transform.position - agent.farKerb.position).sqrMagnitude < 0.25f;
            if (swapIfAtFarKerb.Value ? atFar : swapKerbs.Value) agent.SwapKerbs();
            agent.onRoad = false;
            agent.waited = 0f;
            return TaskStatus.Success;
        }
    }

    [TaskCategory("Custom/Pedestrians")]
    [TaskDescription("Stands on the kerb: counts the waiting time and rolls a new random number now and then.")]
    public class WaitOnKerb : PedestrianAction
    {
        public SharedFloat rerollEvery = 1.5f;
        public SharedFloat walkSpeed = 1.2f;
        private float timer;

        public override TaskStatus OnUpdate()
        {
            agent.waited += Time.deltaTime;
            timer += Time.deltaTime;
            if (timer >= rerollEvery.Value) { timer = 0f; agent.Reroll(); }
            if (agent.MoveTo(agent.startKerb.position, walkSpeed.Value)) agent.Face(agent.farKerb.position, 4f);
            return TaskStatus.Success;
        }
    }

    [TaskCategory("Custom/Pedestrians")]
    [TaskDescription("Marks the pedestrian as gone (crossed and leaving).")]
    public class MarkGone : PedestrianAction
    {
        public override TaskStatus OnUpdate()
        {
            agent.onRoad = false;
            agent.gone = true;
            agent.stateTime = 0f;
            return TaskStatus.Success;
        }
    }

    [TaskCategory("Custom/Pedestrians")]
    [TaskDescription("Waits out of sight, then comes back behind the bus once the player is far away. Running until then.")]
    public class RespawnBehindBus : PedestrianAction
    {
        public SharedFloat afterSeconds = 8f;
        public SharedFloat playerAwayDistance = 45f;

        public override TaskStatus OnUpdate()
        {
            bool away = Mathf.Abs(agent.PlayerDistance) > playerAwayDistance.Value;
            if (agent.stateTime < afterSeconds.Value || !away) return TaskStatus.Running;
            agent.transform.position = agent.hideSpot.position;
            agent.SnapToGround();
            agent.gone = false;
            agent.roll = 0f;
            return TaskStatus.Success;
        }
    }


    // ========================================================================
    // Options of the 4 evaluation scenarios.
    // Every option: U = curve(real game value) × conditions (0/1). The "danger" inputs are always
    // relative to the PLAYER: t = distance / speed of the player's car (seconds before he reaches me).
    // Faster player => the same t comes at a bigger distance => the NPC reacts earlier (the teacher's "d, V").
    // Each option does one step per tick and returns Success: the Utility Selector re-scores every frame,
    // so if the player brakes (t grows) or speeds up (t falls) the NPC changes its mind immediately.
    // The full list per scenario is in ScenarioTrees.cs.
    // ========================================================================

    // ------------------------------------------------------------------------ 1 - distracted pedestrian

    [TaskCategory("Custom/Pedestrians/1 Distracted")]
    [TaskName("Descendre sans regarder (FU)")]
    [TaskDescription("U = cloche gaussienne(t = temps avant l'arrivée du joueur, 0-8 s), max 0,90 à t = 3 s × [au bord] × [feu vert voitures] × [attend depuis 3 s] × [pas déjà fait]. " +
                     "Descend sur la route SANS regarder quand le joueur arrive dans ~3 s : assez tôt pour qu'il puisse freiner, assez tard pour le surprendre.")]
    public class StepOutWithoutLooking : PedestrianAction
    {
        public SharedFloat minWaitSeconds = 3f;
        public SharedAnimationCurve curve = Curves.Gauss(3f / ArriveAxis, 1.5f / ArriveAxis, 0.9f);

        public override float GetUtility()
        {
            if (agent == null) return 0f;
            return CurveU(curve, () => Curves.Gauss(3f / ArriveAxis, 1.5f / ArriveAxis, 0.9f), SecondsToArrive(), ArriveAxis, ArriveInput,
                PedConditions.AtKerb(agent),
                PedConditions.Green(agent),
                new UtilityCondition("attend depuis 3 s (temps écoulé)", agent.waited >= minWaitSeconds.Value),
                new UtilityCondition("pas déjà fait pour ce passage du joueur", !agent.passDone));
        }

        public override TaskStatus OnUpdate()
        {
            agent.onRoad = true;
            agent.passDone = true;
            Debug.Log($"[Piéton distrait] Descend SANS regarder : le joueur arrive dans {agent.SecondsToArrive:0.0} s.");
            return TaskStatus.Success;
        }
    }

    [TaskCategory("Custom/Pedestrians/1 Distracted")]
    [TaskName("Traverser au rouge pour les voitures (FU)")]
    [TaskDescription("U = logistique croissante(secondes d'attente, 0-10 s), 0,5 à 1,5 s × [au bord] × [feu rouge voitures] × [le joueur arrive]. Traversée normale, quand c'est permis.")]
    public class CrossOnRedForCars : PedestrianAction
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

    [TaskCategory("Custom/Pedestrians/1 Distracted")]
    [TaskName("Attendre en regardant son téléphone (FU)")]
    [TaskDescription("U = droite(secondes d'attente, 0-15 s) de 0,50 à 0,35 × [au bord]. Option de repos : toujours disponible au trottoir.")]
    public class WaitScrollingPhone : WaitOnKerb
    {
        public SharedAnimationCurve curve = Curves.Line(0.5f, 0.35f);
        public override float GetUtility() => CurveU(curve, () => Curves.Line(0.5f, 0.35f), agent != null ? agent.waited : 0f, 15f, "secondes d'attente au trottoir (s)",
            PedConditions.AtKerb(agent));
    }

    [TaskCategory("Custom/Pedestrians/1 Distracted")]
    [TaskName("Hésiter et revenir au trottoir (FU)")]
    [TaskDescription("U = constante 0,97 × [sur la route] × [entre 0,5 et 2,2 m traversés] × [moins de 2 hésitations]. " +
                     "Le piéton hésitant fait un ou deux pas sur la route, s'arrête, regarde la voiture et revient au trottoir, puis repart : " +
                     "le joueur doit ralentir et attendre qu'il ait vraiment traversé.")]
    public class HesitateU : PedestrianAction
    {
        public SharedFloat backSpeed = 1.1f;
        public SharedAnimationCurve curve = Curves.Line(0.97f, 0.97f);
        private float pauseUntil;

        public override float GetUtility() => CurveU(curve, () => Curves.Line(0.97f, 0.97f), agent != null ? agent.Crossed : 0f, agent != null ? agent.RoadWidth : 8f, CrossedInput,
            PedConditions.OnRoad(agent),
            new UtilityCondition("entre 0,5 et 2,2 m traversés", agent != null && agent.Crossed > 0.5f && agent.Crossed < 2.2f),
            new UtilityCondition("moins de 2 hésitations", agent != null && agent.hesitations < 2));

        public override void OnStart()
        {
            base.OnStart();
            pauseUntil = Time.time + 0.8f; // stops and looks first
            Debug.Log("[Piéton hésitant] S'arrête sur la route et hésite...");
        }

        public override TaskStatus OnUpdate()
        {
            if (PedestrianAgent.Car != null) agent.Face(PedestrianAgent.Car.transform.position, 5f);
            if (Time.time < pauseUntil) { agent.StopMoving(); return TaskStatus.Success; }
            if (!agent.MoveTo(agent.startKerb.position, backSpeed.Value)) return TaskStatus.Success;
            agent.onRoad = false;
            agent.waited = 1.5f;      // he tries again soon
            agent.passDone = false;
            agent.hesitations++;
            return TaskStatus.Success;
        }
    }

    // ------------------------------------------------------------------------ 2 - unpredictable child

    [TaskCategory("Custom/Pedestrians/2 Child")]
    [TaskName("S'élancer sur la route (FU)")]
    [TaskDescription("U = cloche gaussienne(t = temps avant l'arrivée du joueur, 0-8 s), max 0,85 à t = 4 s × [au bord] × [feu vert voitures] × [attend depuis 2 s] × [pas déjà fait]. " +
                     "L'enfant s'élance quand le joueur arrive dans ~4 s.")]
    public class ChildDashOutU : PedestrianAction
    {
        public SharedFloat minWaitSeconds = 2f;
        public SharedAnimationCurve curve = Curves.Gauss(4f / ArriveAxis, 1.5f / ArriveAxis, 0.85f);

        public override float GetUtility() => CurveU(curve, () => Curves.Gauss(4f / ArriveAxis, 1.5f / ArriveAxis, 0.85f), SecondsToArrive(), ArriveAxis, ArriveInput,
            PedConditions.AtKerb(agent),
            PedConditions.Green(agent),
            new UtilityCondition("attend depuis 2 s (temps écoulé)", agent != null && agent.waited >= minWaitSeconds.Value),
            new UtilityCondition("pas déjà fait pour ce passage du joueur", agent != null && !agent.passDone));

        public override TaskStatus OnUpdate()
        {
            agent.onRoad = true;
            agent.passDone = true;
            Debug.Log($"[Enfant] S'élance sur la route : le joueur arrive dans {agent.SecondsToArrive:0.0} s.");
            return TaskStatus.Success;
        }
    }

    [TaskCategory("Custom/Pedestrians/2 Child")]
    [TaskName("Courir jusqu'au trottoir d'en face (FU)")]
    [TaskDescription("U = droite(mètres déjà traversés, 0 à largeur de la route) de 0,35 à 0,95 × [sur la route]. Plus il a avancé, plus il veut finir.")]
    public class HurryToFarKerb : PedestrianAction
    {
        public SharedFloat runSpeed = 2.6f;
        public SharedAnimationCurve curve = Curves.Line(0.35f, 0.95f);

        public override float GetUtility() => CurveU(curve, () => Curves.Line(0.35f, 0.95f), agent != null ? agent.Crossed : 0f, agent != null ? agent.RoadWidth : 8f, CrossedInput,
            PedConditions.OnRoad(agent),
            new UtilityCondition("pas déjà décidé de faire demi-tour", agent != null && agent.crossCommit != -1));

        public override TaskStatus OnUpdate()
        {
            // past 40 % of the road the child commits to finishing (no zig-zag in the middle of the road)
            if (agent.Crossed > agent.RoadWidth * 0.4f) agent.crossCommit = 1;
            if (!agent.MoveTo(agent.farKerb.position, runSpeed.Value)) return TaskStatus.Success; // un pas, puis réévaluation
            agent.SwapKerbs();
            agent.onRoad = false;
            agent.waited = 0f;
            agent.crossCommit = 0;
            return TaskStatus.Success;
        }
    }

    [TaskCategory("Custom/Pedestrians/2 Child")]
    [TaskName("Faire demi-tour (FU)")]
    [TaskDescription("U = logistique décroissante(t = temps avant l'arrivée du joueur, 0-8 s), 0,5 à t = 3 s × [sur la route] × [moins de la moitié traversée]. " +
                     "Si le joueur continue vite, l'enfant panique et fait demi-tour. S'il ralentit, t grandit et l'enfant finit de traverser.")]
    public class TurnBack : PedestrianAction
    {
        public SharedFloat runSpeed = 2.6f;
        public SharedAnimationCurve curve = Curves.Logistic(3f / ArriveAxis, -14f);

        public override float GetUtility() => CurveU(curve, () => Curves.Logistic(3f / ArriveAxis, -14f), SecondsToArrive(), ArriveAxis, ArriveInput,
            PedConditions.OnRoad(agent),
            new UtilityCondition("pas déjà décidé de finir la traversée", agent != null && agent.crossCommit != 1),
            new UtilityCondition("moins de la moitié de la route traversée", agent != null && (agent.crossCommit == -1 || agent.Crossed < agent.RoadWidth * 0.4f)));

        public override void OnStart()
        {
            base.OnStart();
            Debug.Log("[Enfant] DEMI-TOUR au milieu de la route !");
        }

        public override TaskStatus OnUpdate()
        {
            agent.crossCommit = -1; // once he turns back he goes all the way back to the kerb
            if (!agent.MoveTo(agent.startKerb.position, runSpeed.Value)) return TaskStatus.Success;
            agent.onRoad = false;
            agent.waited = 0f;
            agent.crossCommit = 0;
            return TaskStatus.Success;
        }
    }

    // ------------------------------------------------------------------------ 4 - behind the bus

    [TaskCategory("Custom/Pedestrians/4 Bus")]
    [TaskName("Rester caché derrière le bus (FU)")]
    [TaskDescription("U = constante 0,40 (t = temps avant l'arrivée du joueur, 0-8 s) × [caché, pas sur la route]. Option de repos.")]
    public class StayHiddenBehindBus : PedestrianAction
    {
        public SharedAnimationCurve curve = Curves.Line(0.4f, 0.4f);

        public override float GetUtility() => CurveU(curve, () => Curves.Line(0.4f, 0.4f), SecondsToArrive(), ArriveAxis, ArriveInput,
            new UtilityCondition("caché derrière le bus (pas sur la route)", agent != null && !agent.onRoad));

        public override TaskStatus OnUpdate()
        {
            if (agent.gone) return TaskStatus.Success; // parti de l'autre côté : il revient quand le joueur est loin
            if (agent.MoveTo(agent.hideSpot.position, 1.9f)) agent.Face(agent.farKerb.position, 4f);
            return TaskStatus.Success;
        }
    }

    [TaskCategory("Custom/Pedestrians/4 Bus")]
    [TaskName("Surgir de derrière le bus (FU)")]
    [TaskDescription("U = cloche gaussienne(t = distance / vitesse du joueur, 0-8 s), max 0,95 à t = 2,5 s × [caché] × [vitesse du joueur ≥ 3 m/s] × [pas déjà fait]. " +
                     "Le bus s'active selon d ET V : plus le joueur roule vite, plus le piéton surgit loin.")]
    public class SurgeOutFromBus : PedestrianAction
    {
        [UnityEngine.Tooltip("Vitesse minimale du joueur (m/s) pour activer le bus (la voiture va jusqu'à 9 m/s).")]
        public SharedFloat minPlayerSpeed = 3f;
        public SharedAnimationCurve curve = Curves.Gauss(2.5f / ArriveAxis, 1f / ArriveAxis, 0.95f);

        public override float GetUtility() => CurveU(curve, () => Curves.Gauss(2.5f / ArriveAxis, 1f / ArriveAxis, 0.95f), SecondsToArrive(), ArriveAxis, ArriveInput,
            new UtilityCondition("caché derrière le bus (pas sur la route)", agent != null && !agent.onRoad && !agent.gone),
            new UtilityCondition("vitesse du joueur ≥ 3 m/s (V↑)", PedestrianAgent.Car != null && PedestrianAgent.Car.Speed >= minPlayerSpeed.Value),
            new UtilityCondition("pas déjà fait pour ce passage du joueur", agent != null && !agent.passDone));

        public override TaskStatus OnUpdate()
        {
            agent.onRoad = true;
            agent.passDone = true;
            Debug.Log($"[Piéton du bus] Surgit : joueur à {agent.PlayerDistance:0} m, {PedestrianAgent.Car.Speed:0.0} m/s (t = {agent.SecondsToArrive:0.0} s).");
            return TaskStatus.Success;
        }
    }

    // ------------------------------------------------------------------------ 3 - old man

    [TaskCategory("Custom/Pedestrians/3 Old man")]
    [TaskName("Traverser lentement (FU)")]
    [TaskDescription("U = droite(mètres déjà traversés, 0 à largeur de la route) de 0,60 à 0,65 × [sur la route, ou au bord avec feu rouge pour les voitures]. " +
                     "Il ne part qu'au feu (il s'arrête au feu d'en face), puis traverse à son rythme.")]
    public class OldManCrossU : PedestrianAction
    {
        public SharedFloat speed = 0.7f; // slow, but a real elderly walking pace (0.45 looked frozen)
        public SharedAnimationCurve curve = Curves.Line(0.6f, 0.65f);

        public override float GetUtility() => CurveU(curve, () => Curves.Line(0.6f, 0.65f), agent != null ? agent.Crossed : 0f, agent != null ? agent.RoadWidth : 8f, CrossedInput,
            new UtilityCondition("sur la route, ou au bord avec feu rouge voitures et joueur à plus de 4 s",
                agent != null && (agent.onRoad || (PedConditions.AtKerb(agent).Ok && agent.waited >= 1f
                                   && (PedConditions.Red(agent).Ok
                                       || (agent.PlayerDistance > 8f && agent.PlayerDistance < 60f))))));
            // he is old and slow: he starts crossing as soon as the car comes near, the driver has to stop for him

        public override TaskStatus OnUpdate()
        {
            agent.onRoad = true;
            if (!agent.MoveTo(agent.farKerb.position, speed.Value)) return TaskStatus.Success;
            agent.SwapKerbs();
            agent.onRoad = false;
            agent.waited = 0f;
            return TaskStatus.Success;
        }
    }

    [TaskCategory("Custom/Pedestrians/3 Old man")]
    [TaskName("Lever la main : attendez-moi ! (FU)")]
    [TaskDescription("U = logistique décroissante(t = temps avant l'arrivée du joueur, 0-8 s), 0,5 à t = 4 s × [sur la route] × [la voiture vient vers lui]. " +
                     "S'arrête, se tourne vers la voiture, lève la main et dit « attendez ! » (voix). Si le joueur s'arrête, t → ∞ et il reprend sa traversée.")]
    public class RaiseHandToCars : PedestrianAction
    {
        public SharedAnimationCurve curve = Curves.Logistic(0.5f, -12f);

        public override float GetUtility() => CurveU(curve, () => Curves.Logistic(0.5f, -12f), SecondsToArrive(), ArriveAxis, ArriveInput,
            PedConditions.OnRoad(agent),
            new UtilityCondition("la voiture du joueur vient vers lui", agent != null && agent.PlayerDrivingTowardsMe));

        public override TaskStatus OnUpdate()
        {
            agent.StopMoving();
            agent.handUntil = Time.time + 0.25f;
            if (PedestrianAgent.Car != null) agent.Face(PedestrianAgent.Car.transform.position, 6f);
            if (!agent.waitVoiceDone) { agent.waitVoiceDone = true; agent.SayWait(); }
            return TaskStatus.Success;
        }
    }

    [TaskCategory("Custom/Pedestrians/3 Old man")]
    [TaskDescription("Success if the player honked in the last moments while close to the old man.")]
    public class WasHonkedAt : PedestrianConditional
    {
        public SharedFloat within = 0.6f;
        public SharedFloat maxDistance = 30f;
        public override TaskStatus OnUpdate()
        {
            if (agent == null) return TaskStatus.Failure;
            bool recent = Time.time - agent.honkedAt < within.Value;
            return recent && agent.honkDistance < maxDistance.Value ? TaskStatus.Success : TaskStatus.Failure;
        }
    }

    [TaskCategory("Custom/Pedestrians/3 Old man")]
    [TaskDescription("Stops, turns to the driver, wags his hand and makes a remark (voice only). One step per tick.")]
    public class MakeRemark : PedestrianAction
    {
        public override TaskStatus OnUpdate()
        {
            if (agent.remarkFor != agent.honkedAt && Time.time >= agent.remarkUntil)
            {
                agent.remarkFor = agent.honkedAt;
                agent.remarkUntil = Time.time + Mathf.Max(1.5f, agent.SayRemark());
                Debug.Log("[Vieux monsieur] Le conducteur a klaxonné : il fait une remarque.");
            }
            agent.StopMoving();
            if (PedestrianAgent.Car != null) agent.Face(PedestrianAgent.Car.transform.position, 6f);
            return TaskStatus.Success;
        }
    }

    // ------------------------------------------------------------------------ removed options
    // Kept only so that trees saved in the scene with them still load. They are no longer in any tree
    // (teacher's review: redundant with the options above) and always score 0.

    [TaskCategory("Custom/Pedestrians/Retiré")]
    [TaskName("(retiré) Continuer à son rythme")]
    [TaskDescription("Retiré : remplacé par « Traverser lentement (FU) ». U = 0.")]
    public class ShuffleOnSlowly : PedestrianAction
    {
        public override float GetUtility() => 0f;
        public override TaskStatus OnUpdate() => TaskStatus.Success;
    }
}
