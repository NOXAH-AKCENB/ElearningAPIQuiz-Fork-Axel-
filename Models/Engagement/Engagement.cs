using ElearningAPI.Models.School;

namespace ElearningAPI.Models.Engagement
{
    /// <summary>Badge débloqué par un élève (le catalogue des badges est dans BadgeService).</summary>
    public class StudentBadge
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public Guid StudentId { get; set; }
        public string Code { get; set; } = default!;
        public DateTime UnlockedAt { get; set; } = DateTime.UtcNow;
    }

    /// <summary>Date d'un examen réel (BEPC, Probatoire, BAC…) pour le compte à rebours.</summary>
    public class ExamEvent
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; } = default!;
        public DateTime Date { get; set; }
        /// <summary>Classe concernée ; vide = toutes les classes.</summary>
        public Guid? LevelId { get; set; }
        public Level? Level { get; set; }
    }

    /// <summary>Abonnement Web Push d'un appareil (rappels de révision).</summary>
    public class PushSubscription
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public Guid UserId { get; set; }
        public string Endpoint { get; set; } = default!;
        public string P256dh { get; set; } = default!;
        public string Auth { get; set; } = default!;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    /// <summary>Réglage clé/valeur de l'application (ex. clés VAPID générées au premier démarrage).</summary>
    public class AppSetting
    {
        public string Key { get; set; } = default!;
        public string Value { get; set; } = "";
    }
}
