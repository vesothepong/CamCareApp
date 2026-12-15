using CamCare.Domain.Common;

namespace CamCare.Application.Features.Chat;

/// <summary>A photo that passed the checks, with its metadata removed.</summary>
public sealed record CleanPhoto(byte[] Bytes, string MimeType);

/// <summary>
/// Checks that an upload really is a JPEG or PNG (by its bytes, not its name) and removes the metadata phones add:
/// GPS location, camera details, dates, comments. Photos from inside a home must not reveal where that home is.
/// The JPEG orientation is kept (in a fresh, minimal header), so photos are not shown sideways.
/// The app sends photos already resized; the server only checks the size.
/// </summary>
public static class PhotoCleaner
{
    public const int MaxBytes = 5 * 1024 * 1024;

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    // PNG chunks that carry text, dates or EXIF data. Everything else (image data, colour information) is kept.
    private static readonly HashSet<string> PngDropped = ["tEXt", "zTXt", "iTXt", "eXIf", "tIME"];

    public static CleanPhoto Clean(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            throw Invalid();
        }

        if (bytes.Length > MaxBytes)
        {
            throw new DomainException("photo.too_large", $"A photo can be at most {MaxBytes / (1024 * 1024)} MB. The app should resize it first.");
        }

        if (bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return new CleanPhoto(CleanJpeg(bytes), "image/jpeg");
        }

        if (bytes.AsSpan().StartsWith(PngSignature))
        {
            return new CleanPhoto(CleanPng(bytes), "image/png");
        }

        throw new DomainException("photo.type", "Send a JPEG or PNG photo.");
    }

    private static byte[] CleanJpeg(byte[] input)
    {
        using var output = new MemoryStream(input.Length);
        output.Write(input, 0, 2); // SOI
        var orientation = 1;
        var orientationWritten = false;
        var i = 2;
        while (true)
        {
            if (i + 4 > input.Length || input[i] != 0xFF)
            {
                throw Invalid();
            }

            var marker = input[i + 1];
            if (marker == 0xFF)
            {
                i++; // fill byte
                continue;
            }

            var length = (input[i + 2] << 8) | input[i + 3];
            if (length < 2 || i + 2 + length > input.Length)
            {
                throw Invalid();
            }

            if (marker == 0xE1)
            {
                // APP1: EXIF (and XMP). Read the orientation, drop everything else.
                orientation = ReadExifOrientation(input.AsSpan(i + 4, length - 2)) ?? orientation;
            }
            else if (marker is (>= 0xE3 and <= 0xED) or 0xEF or 0xFE)
            {
                // APP3 to APP13 (IPTC, which can hold a location), APP15 and comments: dropped.
            }
            else
            {
                // Before the first segment that describes the image itself, put back the orientation if it matters.
                if (marker != 0xE0 && !orientationWritten)
                {
                    WriteOrientation(output, orientation);
                    orientationWritten = true;
                }

                output.Write(input, i, 2 + length);
                if (marker == 0xDA)
                {
                    // Start of scan: the compressed image follows to the end of the file.
                    var rest = i + 2 + length;
                    output.Write(input, rest, input.Length - rest);
                    return output.ToArray();
                }
            }

            i += 2 + length;
        }
    }

    private static int? ReadExifOrientation(ReadOnlySpan<byte> app1)
    {
        if (app1.Length < 14 || !app1[..6].SequenceEqual("Exif\0\0"u8))
        {
            return null;
        }

        var tiff = app1[6..];
        bool big;
        if (tiff[0] == 'M' && tiff[1] == 'M') { big = true; }
        else if (tiff[0] == 'I' && tiff[1] == 'I') { big = false; }
        else { return null; }

        int U16(ReadOnlySpan<byte> s, int at) => big ? (s[at] << 8) | s[at + 1] : s[at] | (s[at + 1] << 8);
        long U32(ReadOnlySpan<byte> s, int at) => big
            ? ((long)s[at] << 24) | ((long)s[at + 1] << 16) | ((long)s[at + 2] << 8) | s[at + 3]
            : s[at] | ((long)s[at + 1] << 8) | ((long)s[at + 2] << 16) | ((long)s[at + 3] << 24);

        var ifd = U32(tiff, 4);
        if (ifd < 8 || ifd + 2 > tiff.Length)
        {
            return null;
        }

        var count = U16(tiff, (int)ifd);
        for (var n = 0; n < count; n++)
        {
            var entry = (int)ifd + 2 + (n * 12);
            if (entry + 12 > tiff.Length)
            {
                return null;
            }

            if (U16(tiff, entry) == 0x0112)
            {
                var value = U16(tiff, entry + 8);
                return value is >= 1 and <= 8 ? value : null;
            }
        }

        return null;
    }

    // A minimal EXIF header that holds only the orientation (big-endian TIFF, one entry).
    private static void WriteOrientation(MemoryStream output, int orientation)
    {
        if (orientation == 1)
        {
            return;
        }

        byte[] app1 =
        [
            0xFF, 0xE1, 0x00, 0x22,
            (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0x00, 0x00,
            (byte)'M', (byte)'M', 0x00, 0x2A, 0x00, 0x00, 0x00, 0x08,
            0x00, 0x01,
            0x01, 0x12, 0x00, 0x03, 0x00, 0x00, 0x00, 0x01, 0x00, (byte)orientation, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00,
        ];
        output.Write(app1);
    }

    private static byte[] CleanPng(byte[] input)
    {
        using var output = new MemoryStream(input.Length);
        output.Write(PngSignature);
        var i = PngSignature.Length;
        while (i + 12 <= input.Length)
        {
            var length = (input[i] << 24) | (input[i + 1] << 16) | (input[i + 2] << 8) | input[i + 3];
            if (length < 0 || i + 12L + length > input.Length)
            {
                throw Invalid();
            }

            var type = System.Text.Encoding.ASCII.GetString(input, i + 4, 4);
            if (!PngDropped.Contains(type))
            {
                output.Write(input, i, 12 + length);
            }

            i += 12 + length;
            if (type == "IEND")
            {
                return output.ToArray();
            }
        }

        throw Invalid();
    }

    private static DomainException Invalid() => new("photo.invalid", "This photo file is damaged or not a real image.");
}
