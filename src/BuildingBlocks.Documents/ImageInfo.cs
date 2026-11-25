namespace BuildingBlocks.Documents;

/// <summary>LH: the pixel size of a PNG or JPEG logo, read from its header - the DOCX and XLSX drawings need the logo's
/// aspect ratio. Returns null for anything else (the caller then uses a square box).</summary>
public static class ImageInfo
{
    public static (int Width, int Height)? Size(byte[] bytes)
    {
        // PNG: 8-byte signature, then the IHDR chunk - width and height are big-endian at offsets 16 and 20.
        if (bytes.Length >= 24 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
        {
            return (BigEndian(bytes, 16), BigEndian(bytes, 20));
        }

        // JPEG: walk the markers to the first start-of-frame (C0-C3, C5-C7, C9-CB, CD-CF).
        if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xD8)
        {
            int i = 2;
            while (i + 9 < bytes.Length)
            {
                if (bytes[i] != 0xFF)
                {
                    i++;
                    continue;
                }

                byte marker = bytes[i + 1];
                if (marker is 0xD8 or 0x01 or >= 0xD0 and <= 0xD7 or 0xFF)
                {
                    i += marker == 0xFF ? 1 : 2;
                    continue;
                }

                int length = (bytes[i + 2] << 8) | bytes[i + 3];
                if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                {
                    int h = (bytes[i + 5] << 8) | bytes[i + 6];
                    int w = (bytes[i + 7] << 8) | bytes[i + 8];
                    return w > 0 && h > 0 ? (w, h) : null;
                }

                i += 2 + length;
            }
        }

        return null;
    }

    /// <summary>The box (width, height) that fits the image inside <paramref name="maxWidth"/> × <paramref name="maxHeight"/>
    /// keeping its aspect ratio. Any unit.</summary>
    public static (long Width, long Height) Fit(byte[] bytes, long maxWidth, long maxHeight)
    {
        if (Size(bytes) is not (int w, int h) || w <= 0 || h <= 0)
        {
            long side = Math.Min(maxWidth, maxHeight);
            return (side, side);
        }

        double scale = Math.Min((double)maxWidth / w, (double)maxHeight / h);
        return ((long)Math.Round(w * scale), (long)Math.Round(h * scale));
    }

    private static int BigEndian(byte[] b, int o) => (b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3];
}
