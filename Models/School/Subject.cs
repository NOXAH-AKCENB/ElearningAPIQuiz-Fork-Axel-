namespace ElearningAPI.Models.School
{
    public class Subject
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; } = default!;
        public string? Description { get; set; }
        /// <summary>"" = commune aux deux systèmes ; "fr" ou "en" = propre à un sous-système.</summary>
        public string System { get; set; } = "";
    }
}
