namespace ElearningAPI.DTOs.School
{
    public class UpdateSubjectDto
    {
        public string Name { get; set; } = default!;
        public string? Description { get; set; }
        public string? System { get; set; }
    }
}
