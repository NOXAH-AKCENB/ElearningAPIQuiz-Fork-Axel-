public class GuestEpreuveAttempt
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string IpAddress { get; set; } = string.Empty;
    public Guid EpreuveId { get; set; }
    public DateTime ViewedAt { get; set; } = DateTime.UtcNow;
}
