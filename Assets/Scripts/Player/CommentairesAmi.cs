using System.Collections.Generic;
using UnityEngine;
using RoadSafety.AI.Pedestrians;
using RoadSafety.Core;
using RoadSafety.World;

namespace RoadSafety.Player
{
    /// <summary>
    /// Compliments when the player stops to let a pedestrian of the scenarios cross
    /// (old man, distracted pedestrian, child, pedestrian behind the bus).
    ///
    /// Who speaks:
    ///   - the old man thanks the driver himself ("شكرًا! أنت سائق لطيف"), the bubble points at him;
    ///   - for the sudden dangers (child, phone, bus) the friend says "well done, you slowed down in time".
    ///
    /// A compliment is given only when the stop was really for that pedestrian:
    ///   - the car was driving a moment ago (not parked since the start),
    ///   - the pedestrian is on the road, in front of the car, in the car's lane area,
    ///   - the car is not simply waiting at a red light.
    /// Compliments wait until the friend has finished talking, so they never cut each other.
    /// </summary>
    public class CommentairesAmi : MonoBehaviour
    {
        [Tooltip("Pause after the previous line before the compliment (s).")]
        [SerializeField, Min(0f)] private float delai = 0.6f;
        [Tooltip("Max distance in front of the car to count a stop for a pedestrian (m).")]
        [SerializeField, Min(5f)] private float distanceArret = 25f;
        [Tooltip("Max sideways distance between the pedestrian and the car's path (m).")]
        [SerializeField, Min(1f)] private float largeur = 7f;
        [Tooltip("The car must have been driving within this many seconds before the stop.")]
        [SerializeField, Min(1f)] private float rouleIlYa = 6f;

        private readonly Queue<(Transform who, string line)> enAttente = new Queue<(Transform, string)>();
        private readonly HashSet<PedestrianAgent> dejaFelicite = new HashSet<PedestrianAgent>();
        private readonly HashSet<PedestrianAgent> dejaPrevenu = new HashSet<PedestrianAgent>();
        [Tooltip("The friend warns about a danger when the car is this far from it (m).")]
        [SerializeField] private float distancePrevenir = 40f;
        private float prochainCompliment;
        private float roulaitA = -99f;

        // places of the road the friend warns about before the car gets there (road Z, line)
        private readonly List<(float z, string line)> lieux = new List<(float, string)>();
        private readonly HashSet<int> lieuxDits = new HashSet<int>();
        private float prochaineVoiture;

        private void Start()
        {
            foreach (TrafficLight l in FindObjectsByType<TrafficLight>(FindObjectsSortMode.None)) lieux.Add((RoadPath.Z(l.transform.position), Lines.WarnLight));
            foreach (CrosswalkRule c in FindObjectsByType<CrosswalkRule>(FindObjectsSortMode.None)) lieux.Add((RoadPath.Z(c.transform.position), Lines.WarnCrosswalk));
            foreach (FinishLine f in FindObjectsByType<FinishLine>(FindObjectsSortMode.None)) lieux.Add((RoadPath.Z(f.transform.position) - 15f, Lines.WarnFinish));
            // bends: where the road turns more than 25° over the next 25 m
            RoadPath path = RoadPath.Active;
            if (path != null)
            {
                float lastBend = float.MinValue;
                for (float z = path.startZ; z < path.EndZ - 25f; z += 2f)
                {
                    float turn = Mathf.Abs(Mathf.DeltaAngle(path.RotationAt(z).eulerAngles.y, path.RotationAt(z + 25f).eulerAngles.y));
                    if (turn > 25f && z - lastBend > 40f) { lieux.Add((z, Lines.WarnCurve)); lastBend = z; }
                }
            }
        }

        /// <summary>Warns about every place of the road before the car reaches it, and about oncoming cars.</summary>
        private void PrevenirLieux(CarController voiture)
        {
            if (voiture == null || voiture.Speed < 0.5f) return;
            float zCar = RoadPath.Z(voiture.transform.position);
            for (int i = 0; i < lieux.Count; i++)
            {
                float d = lieux[i].z - zCar;
                if (d < -5f) { lieuxDits.Remove(i); continue; }
                if (d > 18f && d < 45f && !lieuxDits.Contains(i))
                {
                    lieuxDits.Add(i);
                    Ajouter(null, lieux[i].line);
                    prochainCompliment = Time.time;
                }
            }
            // an oncoming car close ahead
            if (Time.time < prochaineVoiture) return;
            foreach (RoadSafety.AI.NpcCar car in FindObjectsByType<RoadSafety.AI.NpcCar>(FindObjectsSortMode.None))
            {
                float d = RoadPath.Z(car.transform.position) - zCar;
                if (d > 15f && d < 35f && Vector3.Dot(car.transform.forward, voiture.transform.forward) < -0.5f)
                {
                    Ajouter(null, Lines.WarnCarAhead);
                    prochaineVoiture = Time.time + 25f;
                    break;
                }
            }
        }

        private void Update()
        {
            CarController voiture = CarController.Player;
            if (voiture != null && Mathf.Abs(voiture.Speed) > 2f) roulaitA = Time.time;

            SurveillerPietons(voiture);
            PrevenirLieux(voiture);

            PassengerFriend ami = PassengerFriend.Current;
            bool occupe = ami != null && ami.IsTalking;
            if (occupe) prochainCompliment = Time.time + delai;
            if (enAttente.Count > 0 && !occupe && Time.time >= prochainCompliment)
            {
                var (who, line) = enAttente.Dequeue();
                if (who != null) GameMessages.SayFrom(who, line);
                else GameMessages.Say(line);
                prochainCompliment = Time.time + delai + 2.5f;
            }
        }

        private void SurveillerPietons(CarController voiture)
        {
            if (voiture == null) return;
            bool arrete = Mathf.Abs(voiture.Speed) < 0.5f;
            bool vientDeRouler = Time.time - roulaitA < rouleIlYa;
            bool auFeuRouge = AttendAuFeu(voiture);

            foreach (PedestrianAgent p in PedestrianAgent.All)
            {
                if (p == null || !p.isActiveAndEnabled) continue;
                Prevenir(p);
                if (!p.onRoad) { dejaFelicite.Remove(p); continue; }
                if (dejaFelicite.Contains(p)) continue;

                Vector3 rel = p.transform.position - voiture.transform.position;
                float devant = Vector3.Dot(rel, voiture.transform.forward);
                float cote = Mathf.Abs(Vector3.Dot(rel, voiture.transform.right));
                bool pourLui = devant > 1.5f && devant < distanceArret && cote < largeur;

                if (arrete && vientDeRouler && pourLui && !auFeuRouge)
                {
                    dejaFelicite.Add(p);
                    if (p.kind == PedestrianKind.OldMan)
                        Ajouter(p.transform, Lines.PedestrianThanks);   // the old man thanks the driver himself
                    else
                        Ajouter(null, Lines.SlowedDown);                 // the friend: "well done, you slowed down in time"
                }
            }
        }

        /// <summary>Before each danger the friend says what is coming (once each time the car comes by).</summary>
        private void Prevenir(PedestrianAgent p)
        {
            float d = p.PlayerDistance;
            if (d < -10f || d > distancePrevenir + 25f) { dejaPrevenu.Remove(p); return; }
            if (d < 12f || d > distancePrevenir || dejaPrevenu.Contains(p)) return;
            dejaPrevenu.Add(p);
            string line;
            switch (p.kind)
            {
                case PedestrianKind.OldMan: line = Lines.WarnOldMan; break;
                case PedestrianKind.DistractedPhone: line = Lines.WarnPhone; break;
                case PedestrianKind.UnpredictableChild: line = Lines.WarnChild; break;
                default: line = Lines.WarnBus; break;
            }
            enAttente.Clear(); // the warning comes first: it is about what happens next
            Ajouter(null, line);
            prochainCompliment = Time.time; // say it now if the friend is free
        }

        /// <summary>The car is waiting at a red light (then the stop is for the light, not for the pedestrian).</summary>
        private static bool AttendAuFeu(CarController voiture)
        {
            TrafficLight feu = Object.FindFirstObjectByType<TrafficLight>();
            if (feu == null || feu.Main == LightColor.Green) return false;
            float d = RoadPath.Z(feu.transform.position) - RoadPath.Z(voiture.transform.position);
            return d > -2f && d < 25f;
        }

        private void Ajouter(Transform who, string phrase)
        {
            if (enAttente.Count < 3 && !enAttente.Contains((who, phrase))) enAttente.Enqueue((who, phrase));
            prochainCompliment = Mathf.Max(prochainCompliment, Time.time + delai);
        }
    }
}
