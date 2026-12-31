namespace Amas.Domain.Core;

public sealed class CombinationOptionImage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OptionId { get; set; }
    public required string Url { get; set; }
    public string? StoragePath { get; set; }
    public string? ContentType { get; set; }
    public long? SizeBytes { get; set; }
    public int Position { get; set; }
}
