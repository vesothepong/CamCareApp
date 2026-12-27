using CamCare.Application.Features.Chat;

namespace CamCare.Api.Endpoints;

/// <summary>Reads the form field 'photo' (at most 5 MB) and hands its bytes on. The handler checks what is in it.</summary>
internal static class PhotoForm
{
    public static async Task<IResult> ReadAsync(IFormFile? photo, bool required, Func<byte[]?, Task<IResult>> next, CancellationToken ct)
    {
        if (photo is null || photo.Length == 0)
        {
            return required
                ? Results.ValidationProblem(new Dictionary<string, string[]> { ["photo"] = ["Attach a photo as the form field 'photo'."] })
                : await next(null);
        }

        if (photo.Length > PhotoCleaner.MaxBytes)
        {
            return Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "A photo can be at most 5 MB.", extensions: new Dictionary<string, object?> { ["code"] = "photo.too_large" });
        }

        using var buffer = new MemoryStream((int)photo.Length);
        await photo.CopyToAsync(buffer, ct);
        return await next(buffer.ToArray());
    }
}
