using RoadSafety.Core;
using UnityEngine;
using RoadSafety.World;

namespace RoadSafety.AI
{
    /// <summary>
    /// One of the other cars (taxi, louage...), driven by a behaviour tree with a
    /// utility choice at the end (US 4.3, slide 4 "Fonction utilitaire + BT").
    /// It makes NO decision itself: its brain is the Behavior Designer tree BT_OtherCar
    /// (Assets/_Project/BehaviorTrees, built in Tools > Behavior Designer), plugged into the
    /// External Behavior field of its Behavior Tree component. This script is only the body:
    /// it moves and animates, and answers the questions the tree's tasks ask.
    /// It drives on a straight path and starts again from the beginning at the end.
    /// Kinematic: it never pushes the player's car; the player bumps into it instead.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class NpcCar : Vehicle
    {
        [SerializeField] private Vector3 pathStart;
        [SerializeField] private Vector3 pathEnd;
        private Vector3 roadPos;
        private bool roadPosSet;
        [SerializeField, Min(0.5f)] private float cruiseSpeed = 6f;
        [SerializeField, Min(0.1f)] private float acceleration = 2.5f;
        [SerializeField, Min(0.1f)] private float deceleration = 6f;
        [SerializeField, Min(1f)] private float lookAhead = 10f;
        [SerializeField, Min(0.5f)] private float halfLength = 2.2f;

        private Rigidbody body;
        private BehaviorDesigner.Runtime.BehaviorTree bdTree; // its Behavior Designer tree (custom tasks in AI/BehaviorDesignerTasks)


        private float speed;
        private float targetSpeed;
        private float obstacleDistance;
        private float lineDistance;

        public override float Speed => speed;

        /// <summary>Name of the last action chosen by the tree (shown as a gizmo label in the Editor).</summary>
        public string Decision { get; private set; } = "";

        public void Configure(Vector3 start, Vector3 end, float speedMs)
        {
            pathStart = start;
            pathEnd = end;
            cruiseSpeed = speedMs;
        }

        /// <summary>True once the car is well behind the player (out of sight): it can come back ahead.</summary>
        private bool PassedPlayer(Vector3 roadNow, Vector3 dir)
        {
            RoadSafety.Player.CarController player = RoadSafety.Player.CarController.Player;
            if (player == null) return false;
            Vector3 p = RoadSafety.World.RoadPath.ToRoad(player.transform.position);
            return Vector3.Dot(roadNow - p, dir) > 45f && !Seen(roadNow);
        }

        /// <summary>A point of its lane up the road from the player that the camera does not see.</summary>
        private Vector3 HiddenStart(Vector3 dir)
        {
            RoadSafety.Player.CarController player = RoadSafety.Player.CarController.Player;
            if (player == null) return pathStart;
            Vector3 p = RoadSafety.World.RoadPath.ToRoad(player.transform.position);
            float startAlong = Vector3.Dot(pathStart, dir), endAlong = Vector3.Dot(pathEnd, dir);
            for (float d = 70f; d <= 160f; d += 15f)
            {
                Vector3 c = pathStart + dir * (Vector3.Dot(p, dir) - d - startAlong);
                float along = Vector3.Dot(c, dir);
                if (along < startAlong) break; // past the start of its road: use the start
                if (along > endAlong) continue;
                c.y = pathStart.y;
                if (!Seen(c)) return c;
            }
            return pathStart;
        }

        private static bool Seen(Vector3 roadPoint)
        {
            Camera cam = Camera.main;
            if (cam == null) return false;
            Vector3 v = cam.WorldToViewportPoint(RoadSafety.World.RoadPath.ToWorld(roadPoint) + Vector3.up);
            return v.z > 0f && v.z < 120f && v.x > -0.1f && v.x < 1.1f && v.y > -0.1f && v.y < 1.1f;
        }

        /// <summary>Start and end of the route, in road coordinates.</summary>
        public void GetPath(out Vector3 start, out Vector3 end) { start = pathStart; end = pathEnd; }

        public float CruiseSpeed
        {
            get => cruiseSpeed;
            set => cruiseSpeed = value;
        }

        private void Awake()
        {
            body = GetComponent<Rigidbody>();
            body.isKinematic = true;
            body.interpolation = RigidbodyInterpolation.Interpolate;
        }

        private void Start()
        {
            speed = cruiseSpeed;
        }


        private void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            if (bdTree == null) bdTree = GetComponent<BehaviorDesigner.Runtime.BehaviorTree>();
            GameManager.MiseAJourUtilitaire(bdTree); // mise à jour utilitaire par le GameManager
            float rate = targetSpeed < speed ? deceleration : acceleration;
            speed = Mathf.MoveTowards(speed, targetSpeed, rate * dt);

            // pathStart / pathEnd are road coordinates: on the winding road the car follows the bends
            Vector3 dir = (pathEnd - pathStart).normalized;
            if (!roadPosSet) { roadPos = RoadSafety.World.RoadPath.ToRoad(body.position); roadPosSet = true; }
            Vector3 next = roadPos + dir * speed * dt;
            if (Vector3.Dot(next - pathEnd, dir) > 0f || PassedPlayer(next, dir))
            {
                // End of its trip: it comes back further up the road, somewhere the player can't see,
                // so a car never appears out of a wall or out of nowhere (teleport, no interpolation).
                roadPos = HiddenStart(dir);
                Vector3 w0 = RoadSafety.World.RoadPath.ToWorld(roadPos);
                body.position = w0;
                transform.position = w0;
                body.MoveRotation(RoadSafety.World.RoadPath.Rotation(roadPos.z) * Quaternion.LookRotation(dir, Vector3.up));
                return;
            }
            roadPos = next;
            Vector3 world = RoadSafety.World.RoadPath.ToWorld(new Vector3(next.x, pathStart.y, next.z));
            body.MovePosition(world);
            body.MoveRotation(RoadSafety.World.RoadPath.Rotation(next.z) * Quaternion.LookRotation(dir, Vector3.up));
        }

        // ---------- conditions ----------

        public bool ObstacleAhead()
        {
            Vector3 origin = body.position + transform.forward * halfLength + Vector3.up * 1f;
            const int mask = ~(1 << 2); // ignore "Ignore Raycast" (road-edge walls)
            if (Physics.SphereCast(origin, 0.7f, transform.forward, out RaycastHit hit, lookAhead, mask, QueryTriggerInteraction.Collide))
            {
                if (hit.collider.attachedRigidbody != body && !hit.collider.transform.IsChildOf(transform))
                {
                    obstacleDistance = hit.distance;
                    return true;
                }
            }
            return false;
        }

        public bool BlockedLineAhead()
        {
            lineDistance = float.MaxValue;
            foreach (StopLine line in StopLine.All)
            {
                if (Vector3.Dot(line.transform.forward, transform.forward) < 0.7f)
                    continue;
                Measure(line.transform.position, out float ahead, out float sideways);
                if (ahead > lookAhead + 12f || Mathf.Abs(sideways) > line.HalfWidth)
                    continue;
                // Front of the car already on the line, or too close to stop safely: go on.
                float room = ahead - halfLength;
                if (room < 0.3f || room < speed * speed / (2f * deceleration))
                    continue;
                if (line.IsBlocked && ahead < lineDistance)
                    lineDistance = ahead;
            }
            return lineDistance < float.MaxValue;
        }

        public float SlowDownUtility()
        {
            // Logistic curve (course "Fonction utilitaire"): ~0 at 25 m, 0.5 at 12 m, ~1 at the line.
            float best = 0f;
            foreach (StopLine line in StopLine.All)
            {
                if (Vector3.Dot(line.transform.forward, transform.forward) < 0.7f)
                    continue;
                Measure(line.transform.position, out float ahead, out float sideways);
                if (ahead < 0f || ahead > 25f || Mathf.Abs(sideways) > line.HalfWidth)
                    continue;
                best = Mathf.Max(best, UtilityFunctions.Logistic(ahead, a: 1f, b: -0.4f, c: -12f, d: 0f));
            }
            return best;
        }

        // ---------- inputs of the utility curves (BT_OtherCar) ----------

        /// <summary>Distance (m) to the next stop line ahead in this lane, 60 if none; blocked = red light or pedestrians.</summary>
        public float NextLineDistance(out bool blocked)
        {
            float best = 60f; blocked = false;
            foreach (StopLine line in StopLine.All)
            {
                if (Vector3.Dot(line.transform.forward, transform.forward) < 0.7f) continue;
                Measure(line.transform.position, out float ahead, out float sideways);
                if (ahead < halfLength * 0.5f || Mathf.Abs(sideways) > line.HalfWidth || ahead >= best) continue;
                best = ahead; blocked = line.IsBlocked;
            }
            lineDistance = best; // used by StopAtLine()
            return best;
        }

        /// <summary>Distance (m) to whatever is in front (car, child, ball), 60 if nothing within the look-ahead.</summary>
        public float ObstacleDistance() => ObstacleAhead() ? obstacleDistance : 60f;

        /// <summary>Speed as a fraction of the cruise speed (0..1).</summary>
        public float SpeedRatio => cruiseSpeed > 0f ? Mathf.Clamp01(speed / cruiseSpeed) : 0f;

        private float crossingDistance;
        public float CrossingDistance => crossingDistance;

        /// <summary>A pedestrian is on a zebra crossing less than `range` metres in front of this car.</summary>
        public bool PedestrianCrossingAhead(float range)
        {
            crossingDistance = float.MaxValue;
            foreach (Townsperson t in Townsperson.All)
            {
                if (!t.OnTheRoad()) continue;
                Measure(t.transform.position, out float ahead, out float _);
                if (ahead > 0f && ahead < range && ahead < crossingDistance) crossingDistance = ahead;
            }
            // les piétons des scénarios (personne âgée, piéton distrait, enfant, piéton du bus)
            foreach (RoadSafety.AI.Pedestrians.PedestrianAgent p in RoadSafety.AI.Pedestrians.PedestrianAgent.All)
            {
                if (p == null || !p.onRoad || p.gone) continue;
                Measure(p.transform.position, out float ahead, out float sideways);
                if (ahead > 0f && ahead < range && Mathf.Abs(sideways) < 6f && ahead < crossingDistance) crossingDistance = ahead;
            }
            // l'écolier du passage zébré
            foreach (Pedestrian k in Pedestrian.All)
            {
                if (k == null || !k.IsOnRoad) continue;
                Measure(k.transform.position, out float ahead, out float sideways);
                if (ahead > 0f && ahead < range && Mathf.Abs(sideways) < 6f && ahead < crossingDistance) crossingDistance = ahead;
            }
            return crossingDistance < float.MaxValue;
        }

        /// <summary>Stops a few metres before the pedestrian and waits.</summary>
        public NodeState GiveWay()
        {
            Decision = "Give way";
            float d = crossingDistance - halfLength - 3f;
            targetSpeed = d > 0.3f ? Mathf.Min(cruiseSpeed, d * 0.8f) : 0f;
            return NodeState.Running;
        }

        // ---------- actions ----------

        public NodeState Brake()
        {
            Decision = "Brake";
            targetSpeed = obstacleDistance > 3f ? (obstacleDistance - 3f) * 0.8f : 0f;
            return NodeState.Running;
        }

        public NodeState StopAtLine()
        {
            Decision = "Stop at line";
            float d = lineDistance - halfLength - 0.5f;
            targetSpeed = d > 0.3f ? Mathf.Min(cruiseSpeed, d * 0.9f) : 0f;
            return NodeState.Running;
        }

        public NodeState Cruise()
        {
            Decision = "Cruise";
            targetSpeed = cruiseSpeed;
            return NodeState.Running;
        }

        public NodeState SlowDown()
        {
            Decision = "Slow down";
            targetSpeed = cruiseSpeed * 0.55f;
            return NodeState.Running;
        }

#if UNITY_EDITOR
        private void OnDrawGizmos()
        {
            // pas d'étiquette de décision dans la scène
        }
#endif
    }
}
