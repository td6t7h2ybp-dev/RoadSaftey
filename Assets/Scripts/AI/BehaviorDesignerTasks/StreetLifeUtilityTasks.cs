using System.Collections.Generic;
using BehaviorDesigner.Runtime.Tasks;
using UnityEngine;

// Options des arbres de la vie de la rue : visiteurs du café, enfants au passage zébré, habitants.
// Chaque arbre = Entry -> Utility Selector -> ces options. U = courbe(entrée) × conditions (0/1).
// Chaque action fait un pas puis rend Success : le Utility Selector réévalue les courbes à chaque image.
namespace RoadSafety.AI.BehaviorDesignerTasks
{
    // ===================================================================== visiteurs du café (BT_CafeVisitor)

    [TaskCategory("Fonctions utilitaires/Café")]
    [TaskName("Saluer la voiture qui klaxonne")]
    [TaskDescription("U = droite(secondes de salut restantes /2 s) de 0,95 à 1 × [klaxon entendu].")]
    public class CafeWaveU : CurveUtilityAction<CafeVisitor>
    {
        public CafeWaveU() { curve = Curves.Line(0.95f, 1f); inputMax = 2f; }
        protected override string InputName => "secondes de salut restantes";
        protected override float Input() => agent.WaveLeft;
        protected override void Conditions(List<UtilityCondition> c) => c.Add(new UtilityCondition("klaxon entendu (pas dans le café)", agent.HornHeard()));
        public override TaskStatus OnUpdate() => Status.Of(agent.Wave());
    }

    [TaskCategory("Fonctions utilitaires/Café")]
    [TaskName("Boire un café à l'intérieur")]
    [TaskDescription("U = droite(secondes restantes /20 s) de 0,8 à 0,95 × [dans le café].")]
    public class CafeInsideU : CurveUtilityAction<CafeVisitor>
    {
        public CafeInsideU() { curve = Curves.Line(0.8f, 0.95f); inputMax = 20f; }
        protected override string InputName => "secondes restantes dans le café";
        protected override float Input() => agent.StageLeft;
        protected override void Conditions(List<UtilityCondition> c) => c.Add(new UtilityCondition("dans le café", agent.IsInside()));
        public override TaskStatus OnUpdate() => Status.Of(agent.Inside());
    }

    [TaskCategory("Fonctions utilitaires/Café")]
    [TaskName("Sortir du café et s'en aller")]
    [TaskDescription("U = droite(secondes restantes /10 s) de 0,85 à 0,95 × [vient de boire un café].")]
    public class CafeLeaveU : CurveUtilityAction<CafeVisitor>
    {
        public CafeLeaveU() { curve = Curves.Line(0.85f, 0.95f); inputMax = 10f; }
        protected override string InputName => "secondes restantes";
        protected override float Input() => agent.StageLeft;
        protected override void Conditions(List<UtilityCondition> c) => c.Add(new UtilityCondition("vient de boire un café", agent.IsLeaving()));
        public override TaskStatus OnUpdate() => Status.Of(agent.Leave());
    }

    [TaskCategory("Fonctions utilitaires/Café")]
    [TaskName("Entrer prendre un café")]
    [TaskDescription("U = logistique(soif) : monte fort quand la soif approche 1 × [veut un café] × [pas encore à l'intérieur].")]
    public class CafeGoInU : CurveUtilityAction<CafeVisitor>
    {
        public CafeGoInU() { curve = Curves.Logistic(0.8f, 15f); inputMax = 1f; }
        protected override string InputName => "soif (0..1)";
        protected override float Input() => agent.Thirst;
        protected override void Conditions(List<UtilityCondition> c)
        {
            c.Add(new UtilityCondition("veut un café", agent.WantsCoffee()));
            c.Add(new UtilityCondition("pas encore à l'intérieur", !agent.IsInside() && !agent.IsLeaving()));
        }
        public override TaskStatus OnUpdate() => Status.Of(agent.GoIn());
    }

    [TaskCategory("Fonctions utilitaires/Café")]
    [TaskName("Se promener sur le trottoir")]
    [TaskDescription("U = droite décroissante(soif) de 0,5 à 0,3 × [dehors].")]
    public class CafeStrollU : CurveUtilityAction<CafeVisitor>
    {
        public CafeStrollU() { curve = Curves.Line(0.5f, 0.3f); inputMax = 1f; }
        protected override string InputName => "soif (0..1)";
        protected override float Input() => agent.Thirst;
        protected override void Conditions(List<UtilityCondition> c) => c.Add(new UtilityCondition("dehors", agent.IsOutside()));
        public override TaskStatus OnUpdate() => Status.Of(agent.Stroll());
    }

    [TaskCategory("Fonctions utilitaires/Café")]
    [TaskName("Regarder les vitrines")]
    [TaskDescription("U = droite(curiosité) de 0 à 1 × [dehors].")]
    public class CafeLookU : CurveUtilityAction<CafeVisitor>
    {
        public CafeLookU() { curve = Curves.Line(0f, 1f); inputMax = 1f; }
        protected override string InputName => "curiosité (0..1)";
        protected override float Input() => agent.LookUtility();
        protected override void Conditions(List<UtilityCondition> c) => c.Add(new UtilityCondition("dehors", agent.IsOutside()));
        public override TaskStatus OnUpdate() => Status.Of(agent.LookAround());
    }

    // ===================================================================== enfants au passage zébré (BT_SchoolKid)

    [TaskCategory("Fonctions utilitaires/Enfant au passage")]
    [TaskName("Reculer : une voiture fonce !")]
    [TaskDescription("U = droite(part de la route traversée) de 1 à 0,9 × [en train de traverser et une voiture fonce].")]
    public class KidDangerU : CurveUtilityAction<Pedestrian>
    {
        public KidDangerU() { curve = Curves.Line(1f, 0.9f); inputMax = 1f; }
        protected override string InputName => "part de la route traversée (0..1)";
        protected override float Input() => agent.Crossed;
        protected override void Conditions(List<UtilityCondition> c) => c.Add(new UtilityCondition("une voiture fonce pendant la traversée", agent.CarRushesWhileCrossing()));
        public override TaskStatus OnUpdate() => Status.Of(agent.BeginStepBack());
    }

    [TaskCategory("Fonctions utilitaires/Enfant au passage")]
    [TaskName("Courir au trottoir")]
    [TaskDescription("U = 0,95 × [en train de reculer].")]
    public class KidRunBackU : CurveUtilityAction<Pedestrian>
    {
        public KidRunBackU() { curve = Curves.Line(0.95f, 0.95f); inputMax = 3f; }
        protected override string InputName => "secondes depuis le recul";
        protected override float Input() => agent.StateTime;
        protected override void Conditions(List<UtilityCondition> c) => c.Add(new UtilityCondition("en train de reculer", agent.InState(PedestrianState.SteppingBack)));
        public override TaskStatus OnUpdate() => Status.Of(agent.StepBack());
    }

    [TaskCategory("Fonctions utilitaires/Enfant au passage")]
    [TaskName("Traverser sur le passage zébré")]
    [TaskDescription("U = droite(part de la route traversée) de 0,6 à 0,8 × [en train de traverser].")]
    public class KidCrossU : CurveUtilityAction<Pedestrian>
    {
        public KidCrossU() { curve = Curves.Line(0.6f, 0.8f); inputMax = 1f; }
        protected override string InputName => "part de la route traversée (0..1)";
        protected override float Input() => agent.Crossed;
        protected override void Conditions(List<UtilityCondition> c) => c.Add(new UtilityCondition("en train de traverser", agent.InState(PedestrianState.Crossing)));
        public override TaskStatus OnUpdate() => Status.Of(agent.Cross());
    }

    [TaskCategory("Fonctions utilitaires/Enfant au passage")]
    [TaskName("Commencer à traverser")]
    [TaskDescription("U = logistique(secondes d'attente /3 s) × [attend au bord] × [toutes les voitures sont arrêtées].")]
    public class KidStartCrossingU : CurveUtilityAction<Pedestrian>
    {
        public KidStartCrossingU() { curve = Curves.Logistic(0.33f, 15f); inputMax = 3f; }
        protected override string InputName => "secondes d'attente au bord";
        protected override float Input() => agent.WaitTime;
        protected override void Conditions(List<UtilityCondition> c)
        {
            c.Add(new UtilityCondition("attend au bord", agent.InState(PedestrianState.Waiting)));
            c.Add(new UtilityCondition("toutes les voitures sont arrêtées", agent.SafeToCross()));
        }
        public override TaskStatus OnUpdate() => Status.Of(agent.BeginCrossing());
    }

    [TaskCategory("Fonctions utilitaires/Enfant au passage")]
    [TaskName("Aller au bord du trottoir")]
    [TaskDescription("U = 0,7 × [marche vers le bord].")]
    public class KidWalkToKerbU : CurveUtilityAction<Pedestrian>
    {
        public KidWalkToKerbU() { curve = Curves.Line(0.7f, 0.7f); inputMax = 5f; }
        protected override string InputName => "secondes de marche";
        protected override float Input() => agent.StateTime;
        protected override void Conditions(List<UtilityCondition> c) => c.Add(new UtilityCondition("marche vers le bord", agent.InState(PedestrianState.WalkingToKerb)));
        public override TaskStatus OnUpdate() => Status.Of(agent.WalkToKerb());
    }

    [TaskCategory("Fonctions utilitaires/Enfant au passage")]
    [TaskName("Remercier le conducteur et partir")]
    [TaskDescription("U = 0,9 × [a traversé].")]
    public class KidThankU : CurveUtilityAction<Pedestrian>
    {
        public KidThankU() { curve = Curves.Line(0.9f, 0.9f); inputMax = 3f; }
        protected override string InputName => "secondes depuis la traversée";
        protected override float Input() => agent.StateTime;
        protected override void Conditions(List<UtilityCondition> c) => c.Add(new UtilityCondition("a traversé", agent.HasCrossed()));
        public override TaskStatus OnUpdate() => Status.Of(agent.ThankAndLeave());
    }

    [TaskCategory("Fonctions utilitaires/Enfant au passage")]
    [TaskName("Attendre, la main levée")]
    [TaskDescription("U = droite décroissante(secondes d'attente /3 s) de 0,5 à 0,2. Option par défaut.")]
    public class KidWaitU : CurveUtilityAction<Pedestrian>
    {
        public KidWaitU() { curve = Curves.Line(0.5f, 0.2f); inputMax = 3f; }
        protected override string InputName => "secondes d'attente au bord";
        protected override float Input() => agent.WaitTime;
        public override TaskStatus OnUpdate() => Status.Of(agent.Wait());
    }

    // ===================================================================== habitants (BT_Townsperson)

    public abstract class TownsU : CurveUtilityAction<Townsperson>
    {
        protected static UtilityCondition Free(Townsperson t) =>
            new UtilityCondition("libre (pas assis, pas en groupe, pas en discussion)", !t.IsSeated() && !t.IsGroupTalker() && !t.HasPartner());
    }

    [TaskCategory("Fonctions utilitaires/Habitants")]
    [TaskName("Saluer la voiture qui klaxonne")]
    [TaskDescription("U = droite(envie de parler) de 0,95 à 1 × [klaxon entendu].")]
    public class TownWaveU : TownsU
    {
        public TownWaveU() { curve = Curves.Line(0.95f, 1f); inputMax = 1f; }
        protected override string InputName => "envie de parler (0..1)";
        protected override float Input() => agent.Social;
        protected override void Conditions(List<UtilityCondition> c) => c.Add(new UtilityCondition("klaxon entendu", agent.HornHeard()));
        public override TaskStatus OnUpdate() => Status.Of(agent.Wave());
    }

    [TaskCategory("Fonctions utilitaires/Habitants")]
    [TaskName("S'asseoir, parler et boire du thé")]
    [TaskDescription("U = droite(envie de parler) de 0,8 à 0,9 × [a une chaise].")]
    public class TownSitU : TownsU
    {
        public TownSitU() { curve = Curves.Line(0.8f, 0.9f); inputMax = 1f; }
        protected override string InputName => "envie de parler (0..1)";
        protected override float Input() => agent.Social;
        protected override void Conditions(List<UtilityCondition> c) => c.Add(new UtilityCondition("a une chaise", agent.IsSeated()));
        public override TaskStatus OnUpdate() => Status.Of(agent.SitAndTalk());
    }

    [TaskCategory("Fonctions utilitaires/Habitants")]
    [TaskName("Parler chacun son tour (groupe)")]
    [TaskDescription("U = droite(envie de parler) de 0,8 à 0,9 × [avec des amis].")]
    public class TownGroupU : TownsU
    {
        public TownGroupU() { curve = Curves.Line(0.8f, 0.9f); inputMax = 1f; }
        protected override string InputName => "envie de parler (0..1)";
        protected override float Input() => agent.Social;
        protected override void Conditions(List<UtilityCondition> c) => c.Add(new UtilityCondition("avec des amis", agent.IsGroupTalker()));
        public override TaskStatus OnUpdate() => Status.Of(agent.GroupTalk());
    }

    [TaskCategory("Fonctions utilitaires/Habitants")]
    [TaskName("Discuter avec le voisin")]
    [TaskDescription("U = droite(envie de parler) de 0,85 à 0,9 × [a un voisin pour parler].")]
    public class TownChatU : TownsU
    {
        public TownChatU() { curve = Curves.Line(0.85f, 0.9f); inputMax = 1f; }
        protected override string InputName => "envie de parler (0..1)";
        protected override float Input() => agent.Social;
        protected override void Conditions(List<UtilityCondition> c) => c.Add(new UtilityCondition("a un voisin pour parler", agent.HasPartner()));
        public override TaskStatus OnUpdate() => Status.Of(agent.Chat());
    }

    [TaskCategory("Fonctions utilitaires/Habitants")]
    [TaskName("Se balader")]
    [TaskDescription("U = droite décroissante(fatigue) de 0,5 à 0,2 × [libre].")]
    public class TownWalkU : TownsU
    {
        public TownWalkU() { curve = Curves.Line(0.5f, 0.2f); inputMax = 1f; }
        protected override string InputName => "fatigue (0..1)";
        protected override float Input() => agent.Tired;
        protected override void Conditions(List<UtilityCondition> c) => c.Add(Free(agent));
        public override TaskStatus OnUpdate() => Status.Of(agent.Walk());
    }

    [TaskCategory("Fonctions utilitaires/Habitants")]
    [TaskName("Aller saluer un voisin")]
    [TaskDescription("U = logistique(envie de parler, si un voisin est proche) × [libre].")]
    public class TownGreetU : TownsU
    {
        public TownGreetU() { curve = Curves.Logistic(0.5f, 10f); inputMax = 1f; }
        protected override string InputName => "envie de parler avec un voisin proche (0..1)";
        protected override float Input() => agent.GreetUtility();
        protected override void Conditions(List<UtilityCondition> c) => c.Add(Free(agent));
        public override TaskStatus OnUpdate() => Status.Of(agent.StartChat());
    }

    [TaskCategory("Fonctions utilitaires/Habitants")]
    [TaskName("Se reposer un moment")]
    [TaskDescription("U = logistique(fatigue) × [libre].")]
    public class TownRestU : TownsU
    {
        public TownRestU() { curve = Curves.Logistic(0.6f, 10f); inputMax = 1f; }
        protected override string InputName => "fatigue (0..1)";
        protected override float Input() => agent.RestUtility();
        protected override void Conditions(List<UtilityCondition> c) => c.Add(Free(agent));
        public override TaskStatus OnUpdate() => Status.Of(agent.Rest());
    }
}
