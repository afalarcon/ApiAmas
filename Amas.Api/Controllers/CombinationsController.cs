using Amas.Api.Contracts;
using Amas.Application.Combinations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Amas.Api.Controllers;

[ApiController]
[Route("api/v1/combinations")]
public sealed class CombinationsController(CombinationService service) : ControllerBase
{
    [HttpGet("options")]
    public async Task<IActionResult> PublicOptions([FromQuery] string kind = "product", [FromQuery] string? packagingType = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 12, CancellationToken cancellationToken = default)
    {
        var result = await service.ListAsync(kind, true, packagingType, page, pageSize, cancellationToken);
        return result.Succeeded ? Ok(ApiResponse<CombinationPageDto>.Success(result.Data!)) : BadRequest(ApiResponse.Failure(result.Error!));
    }

    [HttpGet("admin/options")]
    [Authorize(Policy = "combinations.read")]
    public async Task<IActionResult> AdminOptions([FromQuery] string kind = "product", [FromQuery] int page = 1, [FromQuery] int pageSize = 12, CancellationToken cancellationToken = default)
    {
        var result = await service.ListAsync(kind, false, null, page, pageSize, cancellationToken);
        return result.Succeeded ? Ok(ApiResponse<CombinationPageDto>.Success(result.Data!)) : BadRequest(ApiResponse.Failure(result.Error!));
    }

    [HttpPost("admin/options")]
    [Authorize(Policy = "combinations.write")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(CombinationRules.MaxPhotos * CombinationRules.MaxImageBytes + 65536)]
    public Task<IActionResult> Create([FromForm] CombinationOptionForm form, CancellationToken cancellationToken) => Save(null, form, cancellationToken);

    [HttpPut("admin/options/{id:guid}")]
    [Authorize(Policy = "combinations.write")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(CombinationRules.MaxPhotos * CombinationRules.MaxImageBytes + 65536)]
    public Task<IActionResult> Update(Guid id, [FromForm] CombinationOptionForm form, CancellationToken cancellationToken) => Save(id, form, cancellationToken);

    [HttpDelete("admin/options/{id:guid}")]
    [Authorize(Policy = "combinations.write")]
    public async Task<IActionResult> Delete(Guid id, [FromQuery] Guid revision, CancellationToken cancellationToken)
    {
        var result = await service.DeleteAsync(id, revision, cancellationToken);
        if (result.Succeeded) return Ok(ApiResponse<bool>.Success(true));
        if (result.Error == CombinationRules.Conflict) return Conflict(ApiResponse.Failure(result.Error));
        return NotFound(ApiResponse.Failure(result.Error!));
    }

    private async Task<IActionResult> Save(Guid? id, CombinationOptionForm form, CancellationToken ct)
    {
        if (form.Images.Count > CombinationRules.MaxPhotos ||
            (form.GalleryOrder is null && form.Images.Count > 0) ||
            (form.GalleryOrder is not null && (form.Kind != "product" || form.Image is not null)))
            return BadRequest(ApiResponse.Failure("Galería no válida."));
        var uploads = new List<CombinationImageFile>();
        try
        {
            foreach (var upload in form.Images)
                uploads.Add(new(upload.FileName, upload.ContentType, upload.Length, upload.OpenReadStream()));
            return await SaveFiles(id, form, uploads, ct);
        }
        finally
        {
            foreach (var upload in uploads) await upload.Content.DisposeAsync();
        }
    }

    private async Task<IActionResult> SaveFiles(Guid? id, CombinationOptionForm form, List<CombinationImageFile> files, CancellationToken ct)
    {
        GalleryEdit? gallery = form.GalleryOrder is null ? null : new(form.GalleryOrder, files);
        await using var stream = form.Image?.OpenReadStream();
        var file = form.Image is null ? null : new CombinationImageFile(form.Image.FileName, form.Image.ContentType, form.Image.Length, stream!);
        var result = await service.SaveAsync(id, new(form.Kind, form.ProductId, form.Name, form.PackagingType, form.VisualMode, form.Icon, form.IsActive, form.SortOrder, form.Revision), file, ct, gallery);
        if (result.Succeeded) return Ok(ApiResponse<CombinationOptionDto>.Success(result.Data!));
        if (result.Error == CombinationRules.Conflict) return Conflict(ApiResponse.Failure(result.Error));
        return BadRequest(ApiResponse.Failure(result.Error!));
    }
}

public sealed class CombinationOptionForm
{
    public string Kind { get; init; } = "product";
    public Guid? ProductId { get; init; }
    public string? Name { get; init; }
    public string? PackagingType { get; init; }
    public string VisualMode { get; init; } = "image";
    public string Icon { get; init; } = "box";
    public bool IsActive { get; init; }
    public int SortOrder { get; init; }
    public Guid? Revision { get; init; }
    public string? GalleryOrder { get; init; }
    public List<IFormFile> Images { get; init; } = [];
    public IFormFile? Image { get; init; }
}
