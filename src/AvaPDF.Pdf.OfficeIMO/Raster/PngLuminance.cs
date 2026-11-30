using System.IO.Compression;
using System.Text;

namespace AvaPDF.Pdf.OfficeIMO.Raster;

/// <summary>
/// Minimal PNG reader for page thumbnails: greyscale at 1/2/4/8 bits or 8-bit RGB/RGBA, no interlacing.
/// The built-in renderer downsamples uniform pages to 1-bit greyscale, so sub-byte depths are needed.
/// Anything else is reported as unreadable so the caller can fall back to "cannot decide".
/// </summary>
internal static class PngLuminance
{
    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static bool TryRead(byte[] png, out byte[] luminance, out int width, out int height)
    {
        luminance = [];
        width = 0;
        height = 0;

        if (png.Length < 33 || !png.AsSpan(0, Signature.Length).SequenceEqual(Signature))
        {
            return false;
        }

        var position = Signature.Length;
        var headerFound = false;
        byte colorType = 0;
        byte bitDepth = 0;
        var compressed = new MemoryStream();

        while (position + 8 <= png.Length)
        {
            var length = ReadBigEndianInt32(png, position);
            if (length < 0 || position + 12 + length > png.Length)
            {
                return false;
            }

            var type = Encoding.ASCII.GetString(png, position + 4, 4);
            var dataStart = position + 8;

            switch (type)
            {
                case "IHDR":
                    width = ReadBigEndianInt32(png, dataStart);
                    height = ReadBigEndianInt32(png, dataStart + 4);
                    bitDepth = png[dataStart + 8];
                    colorType = png[dataStart + 9];
                    var interlace = png[dataStart + 12];
                    if (width <= 0 || height <= 0 || interlace != 0 || !IsSupported(colorType, bitDepth))
                    {
                        return false;
                    }

                    headerFound = true;
                    break;
                case "IDAT":
                    compressed.Write(png, dataStart, length);
                    break;
            }

            if (type == "IEND")
            {
                break;
            }

            position = dataStart + length + 4;
        }

        return headerFound && TryDecode(compressed, colorType, bitDepth, width, height, out luminance);
    }

    private static bool IsSupported(byte colorType, byte bitDepth) => colorType switch
    {
        0 => bitDepth is 1 or 2 or 4 or 8,
        2 or 6 => bitDepth == 8,
        _ => false
    };

    private static bool TryDecode(
        MemoryStream compressed,
        byte colorType,
        byte bitDepth,
        int width,
        int height,
        out byte[] luminance)
    {
        luminance = [];
        var channels = colorType switch
        {
            0 => 1,
            2 => 3,
            _ => 4
        };

        var bitsPerPixel = channels * bitDepth;
        var stride = ((width * bitsPerPixel) + 7) / 8;
        var filterStride = Math.Max(1, bitsPerPixel / 8);
        var expected = (stride + 1) * height;
        var raw = new byte[expected];

        try
        {
            compressed.Position = 0;
            using var inflate = new ZLibStream(compressed, CompressionMode.Decompress, leaveOpen: true);
            var filled = 0;
            while (filled < expected)
            {
                var count = inflate.Read(raw, filled, expected - filled);
                if (count == 0)
                {
                    break;
                }

                filled += count;
            }

            if (filled < expected)
            {
                return false;
            }
        }
        catch (InvalidDataException)
        {
            return false;
        }

        var pixels = new byte[stride * height];
        if (!TryUnfilter(raw, pixels, stride, height, filterStride))
        {
            return false;
        }

        luminance = new byte[width * height];
        for (var y = 0; y < height; y++)
        {
            var rowStart = y * stride;
            var targetStart = y * width;
            if (bitDepth == 8)
            {
                for (var x = 0; x < width; x++)
                {
                    var offset = rowStart + (x * channels);
                    luminance[targetStart + x] = channels == 1
                        ? pixels[offset]
                        : (byte)((pixels[offset] * 0.299) + (pixels[offset + 1] * 0.587) + (pixels[offset + 2] * 0.114));
                }
            }
            else
            {
                var maximum = (1 << bitDepth) - 1;
                for (var x = 0; x < width; x++)
                {
                    var bitOffset = x * bitDepth;
                    var value = (pixels[rowStart + (bitOffset / 8)] >> (8 - bitDepth - (bitOffset % 8))) & maximum;
                    luminance[targetStart + x] = (byte)(value * 255 / maximum);
                }
            }
        }

        return true;
    }

    private static bool TryUnfilter(byte[] raw, byte[] pixels, int stride, int height, int filterStride)
    {
        for (var y = 0; y < height; y++)
        {
            var filter = raw[y * (stride + 1)];
            if (filter > 4)
            {
                return false;
            }

            var source = (y * (stride + 1)) + 1;
            var target = y * stride;
            for (var x = 0; x < stride; x++)
            {
                var value = raw[source + x];
                var left = x >= filterStride ? pixels[target + x - filterStride] : (byte)0;
                var up = y > 0 ? pixels[target - stride + x] : (byte)0;
                var upLeft = y > 0 && x >= filterStride ? pixels[target - stride + x - filterStride] : (byte)0;
                pixels[target + x] = filter switch
                {
                    0 => value,
                    1 => (byte)(value + left),
                    2 => (byte)(value + up),
                    3 => (byte)(value + ((left + up) / 2)),
                    _ => (byte)(value + Paeth(left, up, upLeft))
                };
            }
        }

        return true;
    }

    private static byte Paeth(byte left, byte up, byte upLeft)
    {
        var estimate = left + up - upLeft;
        var toLeft = Math.Abs(estimate - left);
        var toUp = Math.Abs(estimate - up);
        var toUpLeft = Math.Abs(estimate - upLeft);
        return toLeft <= toUp && toLeft <= toUpLeft ? left : toUp <= toUpLeft ? up : upLeft;
    }

    private static int ReadBigEndianInt32(byte[] data, int offset) =>
        (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];
}
