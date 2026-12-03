namespace ElearningAPI.Helpers
{
    /// <summary>
    /// Année scolaire : le changement de classe n'est possible qu'entre deux années, pendant une fenêtre
    /// configurable (SchoolYear:ChangeFrom / ChangeUntil, « MM-jj » ; par défaut du 1er juillet au 30 septembre).
    /// </summary>
    public static class SchoolYear
    {
        private static (int m, int d) Parse(string? s, (int, int) fallback)
        {
            var p = (s ?? "").Split('-');
            return p.Length == 2 && int.TryParse(p[0], out var m) && int.TryParse(p[1], out var d) && m is >= 1 and <= 12 && d is >= 1 and <= 31
                ? (m, d) : fallback;
        }

        public static bool ChangeWindowOpen(IConfiguration cfg, DateTime? now = null)
        {
            var today = (now ?? DateTime.UtcNow).Date;
            var (fm, fd) = Parse(cfg["SchoolYear:ChangeFrom"], (7, 1));
            var (um, ud) = Parse(cfg["SchoolYear:ChangeUntil"], (9, 30));
            var from = new DateTime(today.Year, fm, Math.Min(fd, DateTime.DaysInMonth(today.Year, fm)));
            var until = new DateTime(today.Year, um, Math.Min(ud, DateTime.DaysInMonth(today.Year, um)));
            return from <= until ? today >= from && today <= until : today >= from || today <= until;
        }

        public static string WindowLabel(IConfiguration cfg)
        {
            var (fm, fd) = Parse(cfg["SchoolYear:ChangeFrom"], (7, 1));
            var (um, ud) = Parse(cfg["SchoolYear:ChangeUntil"], (9, 30));
            return $"{fd:00}/{fm:00} – {ud:00}/{um:00}";
        }
    }
}
