// Small hand-built JPEG and PNG files with the metadata a phone adds, for the photo checks.
/// <summary>Tiny hand-built images with the metadata a phone would add.</summary>
internal static class TestImages
{
    public static readonly byte[] ScanData = [0x12, 0x34, 0x56, 0x78, 0x9A, 0xBC, 0xFF, 0x00, 0xDE, 0xF0];

    public static byte[] JpegWithGps(int orientation)
    {
        var s = new List<byte> { 0xFF, 0xD8 };
        Segment(s, 0xE0, [.. "JFIF\0"u8, 1, 1, 0, 0, 1, 0, 1, 0, 0]);

        // EXIF (little-endian, like iPhones): Make = "iPhone", Orientation, and a GPS pointer, followed by "GPS-SECRET".
        var tiff = new List<byte> { (byte)'I', (byte)'I', 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00, 0x03, 0x00 };
        tiff.AddRange([0x0F, 0x01, 0x02, 0x00, 0x07, 0x00, 0x00, 0x00, 0x32, 0x00, 0x00, 0x00]); // Make, ASCII, 7, offset 50
        tiff.AddRange([0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, (byte)orientation, 0x00, 0x00, 0x00]);
        tiff.AddRange([0x25, 0x88, 0x04, 0x00, 0x01, 0x00, 0x00, 0x00, 0x39, 0x00, 0x00, 0x00]); // GPS IFD pointer
        tiff.AddRange([0x00, 0x00, 0x00, 0x00]);
        tiff.AddRange("iPhone\0"u8.ToArray());
        tiff.AddRange("GPS-SECRET 11.5564N 104.9282E"u8.ToArray());
        Segment(s, 0xE1, [.. "Exif\0\0"u8, .. tiff]);
        Segment(s, 0xED, "Photoshop 3.0\0IPTC-PLACE Phnom Penh"u8.ToArray());
        Segment(s, 0xFE, "COMMENT from the camera"u8.ToArray());
        Segment(s, 0xDB, [0x00, .. Enumerable.Repeat((byte)1, 64)]);
        Segment(s, 0xC0, [0x08, 0x00, 0x01, 0x00, 0x01, 0x01, 0x01, 0x11, 0x00]);
        Segment(s, 0xDA, [0x01, 0x01, 0x00, 0x00, 0x3F, 0x00]);
        s.AddRange(ScanData);
        s.AddRange([0xFF, 0xD9]);
        return [.. s];
    }

    public static byte[] PngWithText()
    {
        var s = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        Chunk(s, "IHDR", [0, 0, 0, 1, 0, 0, 0, 1, 8, 2, 0, 0, 0]);
        Chunk(s, "tEXt", "Location\0Phnom Penh, St 51"u8.ToArray());
        Chunk(s, "IDAT", [0x78, 0x9C, 0x63, 0x60, 0x00, 0x00, 0x00, 0x04, 0x00, 0x01]);
        Chunk(s, "IEND", []);
        return [.. s];
    }

    private static void Segment(List<byte> s, byte marker, byte[] payload)
    {
        var length = payload.Length + 2;
        s.AddRange([0xFF, marker, (byte)(length >> 8), (byte)length]);
        s.AddRange(payload);
    }

    private static void Chunk(List<byte> s, string type, byte[] data)
    {
        s.AddRange([(byte)(data.Length >> 24), (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length]);
        s.AddRange(System.Text.Encoding.ASCII.GetBytes(type));
        s.AddRange(data);
        s.AddRange([0, 0, 0, 0]); // CRC (not checked here)
    }
}
