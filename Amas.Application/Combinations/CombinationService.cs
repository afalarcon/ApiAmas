using Amas.Application.Abstractions;
using Amas.Application.Common;
using Amas.Domain.Core;

namespace Amas.Application.Combinations;

public sealed class CombinationService(ICombinationRepository repository, IProductRepository products, IImageStorage storage)
{
    public async Task<Result<CombinationPageDto>> ListAsync(string kind, bool publicOnly, string? packagingType, int page, int pageSize, CancellationToken ct)
    {
        if (kind is not ("product" or "packaging") || page is < 1 or > 10000 || pageSize is < 1 or > 48 ||
            (packagingType is not null && !CombinationRules.PackagingTypes.Contains(packagingType)))
            return Result<CombinationPageDto>.Failure("Los filtros o el tamaño de página no son válidos.");

        var items = await repository.ListAsync(kind, publicOnly, packagingType, (page - 1) * pageSize, pageSize + 1, ct);
        return Result<CombinationPageDto>.Success(new(items.Take(pageSize).Select(x => Map(x, publicOnly)).ToList(), page, pageSize, items.Count > pageSize));
    }

    public async Task<Result<CombinationOptionDto>> SaveAsync(Guid? id, SaveCombinationOption request, CombinationImageFile? image, CancellationToken ct, GalleryEdit? gallery = null)
    {
        if (request.Kind is not ("product" or "packaging") || request.SortOrder is < 0 or > 100000 ||
            request.VisualMode is not ("icon" or "image") || !CombinationRules.Icons.Contains(request.Icon))
            return Result<CombinationOptionDto>.Failure("Revisa el tipo, la presentación y el orden de la opción.");

        var item = id.HasValue ? await repository.GetAsync(id.Value, ct) : new CombinationOption();
        if (item is null) return Result<CombinationOptionDto>.Failure("La opción no existe.");
        if (id.HasValue && (request.Revision != item.Revision || request.Kind != item.Kind || request.ProductId != item.ProductId))
            return Result<CombinationOptionDto>.Failure(CombinationRules.Conflict);

        string name;
        if (request.Kind == "product")
        {
            if (!request.ProductId.HasValue || request.VisualMode != "image")
                return Result<CombinationOptionDto>.Failure("Selecciona un producto y su fotografía individual.");
            var product = await products.GetByIdAsync(request.ProductId.Value, ct);
            if (product is null || (request.IsActive && !product.IsActive))
                return Result<CombinationOptionDto>.Failure("El producto no existe o está inactivo.");
            if (await repository.ProductConfiguredAsync(product.Id, id, ct))
                return Result<CombinationOptionDto>.Failure(CombinationRules.Conflict);
            name = product.Name;
        }
        else
        {
            if (request.ProductId.HasValue || string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 140 ||
                !CombinationRules.PackagingTypes.Contains(request.PackagingType ?? ""))
                return Result<CombinationOptionDto>.Failure("Indica un nombre de hasta 140 caracteres y el tipo de empaque.");
            name = request.Name.Trim();
        }

        if (gallery is null && image is not null && request.Kind == "product")
        {
            if (item.Images.Count > 1) return Result<CombinationOptionDto>.Failure(CombinationRules.Conflict);
            gallery = new("new", [image]);
        }
        if (gallery is not null)
        {
            var error = await ApplyGallery(item, gallery, request.IsActive, ct);
            if (error is not null) return Result<CombinationOptionDto>.Failure(error);
        }
        else if (image is not null)
        {
            var error = await ApplyGallery(item, new("new", [image]), request.IsActive, ct, packaging: true);
            if (error is not null) return Result<CombinationOptionDto>.Failure(error);
        }
        if (request.IsActive && request.VisualMode == "image" && item.ImageUrl is null)
            return Result<CombinationOptionDto>.Failure("Carga una imagen antes de publicar esta opción.");

        item.Kind = request.Kind;
        item.ProductId = request.ProductId;
        item.Name = name;
        item.PackagingType = request.Kind == "packaging" ? request.PackagingType : null;
        item.VisualMode = request.VisualMode;
        item.Icon = request.Icon;
        item.IsActive = request.IsActive;
        item.SortOrder = request.SortOrder;
        item.Revision = Guid.NewGuid();
        if (!id.HasValue) await repository.AddAsync(item, ct);
        if (!await repository.SaveAsync(ct)) return Result<CombinationOptionDto>.Failure(CombinationRules.Conflict);
        return Result<CombinationOptionDto>.Success(Map(item, false));
    }

    public async Task<Result<bool>> DeleteAsync(Guid id, Guid revision, CancellationToken ct)
    {
        var item = await repository.GetAsync(id, ct);
        if (item is null) return Result<bool>.Failure("La opción no existe.");
        if (revision == Guid.Empty || item.Revision != revision)
            return Result<bool>.Failure(CombinationRules.Conflict);
        // Only the combinator configuration is removed. Catalog entities and media are retained.
        repository.Remove(item);
        return await repository.SaveAsync(ct)
            ? Result<bool>.Success(true)
            : Result<bool>.Failure(CombinationRules.Conflict);
    }

    private static CombinationOptionDto Map(CombinationOption item, bool publicOnly) => new(
        item.Id, item.Kind, item.ProductId, item.Product?.Name ?? item.Name, item.PackagingType,
        item.VisualMode, item.Icon, publicOnly && item.VisualMode == "icon" ? null : item.ImageUrl,
        item.IsActive, item.SortOrder, item.Revision,
        item.Images.OrderBy(x => x.Position).Select(x => new CombinationPhotoDto(x.Id, x.Url)).ToList());

    // Order is authoritative. Only IDs owned by this option or sequential new uploads are valid.
    private async Task<string?> ApplyGallery(CombinationOption item, GalleryEdit edit, bool active,
        CancellationToken ct, bool packaging = false)
    {
        string[] tokens = edit.Order == "empty" ? [] : edit.Order.Split(',');
        if (tokens.Length > CombinationRules.MaxPhotos || tokens.Count(t => t == "new") != edit.Files.Count)
            return "Revisa el orden y la cantidad de fotos.";
        if (active && tokens.Length == 0) return "Conserva al menos una foto para publicar.";

        var existing = item.Images.ToDictionary(x => x.Id);
        var ordered = new List<CombinationOptionImage?>();
        foreach (var token in tokens)
        {
            if (token == "new") ordered.Add(null);
            else if (Guid.TryParse(token, out var id) && existing.Remove(id, out var photo)) ordered.Add(photo);
            else return CombinationRules.Conflict;
        }

        var pending = new Queue<(byte[] Data, string Extension, string Type)>();
        foreach (var file in edit.Files)
        {
            if (file.SizeBytes is <= 0 or > CombinationRules.MaxImageBytes) return "Cada imagen debe pesar como máximo 2 MB.";
            var bytes = new byte[(int)file.SizeBytes];
            if (await file.Content.ReadAtLeastAsync(bytes, bytes.Length, false, ct) != bytes.Length ||
                await file.Content.ReadAsync(new byte[1], ct) != 0) return "Tamaño de imagen no válido.";
            var format = DetectFormat(bytes);
            if (format is null || format.Value.ContentType != file.ContentType)
                return "La imagen debe ser un archivo PNG, JPEG o WEBP válido.";
            pending.Enqueue((bytes, format.Value.Extension, format.Value.ContentType));
        }

        item.Images.RemoveAll(x => existing.ContainsKey(x.Id));
        for (var i = 0; i < ordered.Count; i++)
        {
            if (ordered[i] is null)
            {
                var upload = pending.Dequeue();
                using var stream = new MemoryStream(upload.Data, writable: false);
                StoredImageFile stored;
                try
                {
                    stored = await storage.SaveAsync(new ImageStorageRequest($"combinations/{item.Id:N}",
                        $"image{upload.Extension}", upload.Type, stream.Length, stream), ct);
                }
                catch (InvalidOperationException) { return "No fue posible almacenar la imagen."; }
                var photo = new CombinationOptionImage { OptionId = item.Id, Url = stored.Url,
                    StoragePath = stored.StoragePath, ContentType = stored.ContentType, SizeBytes = stored.SizeBytes };
                if (!packaging) item.Images.Add(photo);
                ordered[i] = photo;
            }
            ordered[i]!.Position = i;
        }
        // Preserve the cover for clients that only read ImageUrl.
        var cover = ordered.FirstOrDefault();
        item.ImageUrl = cover?.Url;
        item.ImageStoragePath = cover?.StoragePath;
        item.ImageContentType = cover?.ContentType;
        item.ImageSizeBytes = cover?.SizeBytes;
        return null;
    }

    private static (string ContentType, string Extension)? DetectFormat(byte[] bytes)
    {
        if (bytes.Length >= 8 && bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return ("image/png", ".png");
        if (bytes.Length >= 3 && bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255) return ("image/jpeg", ".jpg");
        if (bytes.Length >= 12 && System.Text.Encoding.ASCII.GetString(bytes, 0, 4) == "RIFF" && System.Text.Encoding.ASCII.GetString(bytes, 8, 4) == "WEBP") return ("image/webp", ".webp");
        return null;
    }
}
