namespace Amas.Application.Combinations;

public sealed record CombinationOptionDto(
    Guid Id, string Kind, Guid? ProductId, string Name, string? PackagingType,
    string VisualMode, string Icon, string? ImageUrl, bool IsActive, int SortOrder, Guid Revision,
    IReadOnlyList<CombinationPhotoDto> Images);

public sealed record CombinationPhotoDto(Guid Id, string Url);
public sealed record GalleryEdit(string Order, IReadOnlyList<CombinationImageFile> Files);

public sealed record CombinationPageDto(IReadOnlyList<CombinationOptionDto> Items, int Page, int PageSize, bool HasMore);

public sealed record SaveCombinationOption(
    string Kind, Guid? ProductId, string? Name, string? PackagingType,
    string VisualMode, string Icon, bool IsActive, int SortOrder, Guid? Revision);

public sealed record CombinationImageFile(string FileName, string ContentType, long SizeBytes, Stream Content);

public static class CombinationRules
{
    public const int MaxPhotos = 8;
    public const long MaxImageBytes = 2 * 1024 * 1024;
    public const string Conflict = "La configuración cambió o el producto ya está configurado. Actualiza la lista antes de guardar.";
    public static readonly string[] PackagingTypes = ["caja", "bolsa", "acetato"];
    public static readonly string[] Icons = ["box", "gift-box", "bag", "gift-bag", "acetate-box", "acetate-case"];
}
