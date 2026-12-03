namespace ElearningAPI.Models.School
{
    public class Level
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; } = default!;
        public int Order { get; set; }
        public string? Description { get; set; }

        public const string SystemFr = "fr";
        public const string SystemEn = "en";
        /// <summary>Sous-système éducatif : « fr » (francophone) ou « en » (anglophone, GCE).</summary>
        public string System { get; set; } = SystemFr;
    }
}
