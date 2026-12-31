using Amas.Domain.Common;

namespace Amas.Domain.Core;

// An independent publishing configuration. Catalog images and inventory are never modified.
public sealed class CombinationOption : AuditableEntity
{
    public List<CombinationOptionImage> Images { get; } = [];
    public string Kind { get; set; } = "product";
    public Guid? ProductId { get; set; }
    public Product? Product { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? PackagingType { get; set; }
    public string VisualMode { get; set; } = "image";
    public string Icon { get; set; } = "box";
    public string? ImageUrl { get; set; }
    public string? ImageStoragePath { get; set; }
    public string? ImageContentType { get; set; }
    public long? ImageSizeBytes { get; set; }
    public bool IsActive { get; set; }
    public int SortOrder { get; set; }
    public Guid Revision { get; set; } = Guid.NewGuid();
}
