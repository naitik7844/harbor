namespace Harbor.Core;

/// <summary>
/// Software frosted-glass pipeline for the Dock's backdrop sample. All buffers hold BGRA32
/// pixels (4 bytes per pixel, alpha ignored on input and written as opaque on output). The
/// helpers work on caller-owned arrays so the live capture can reuse its buffers every frame
/// without allocations.
/// </summary>
public static class DockBlur
{
    public const int BytesPerPixel = 4;

    /// <summary>
    /// Copies the captured screen rectangle into a larger destination buffer, replicating the
    /// nearest edge pixel wherever the capture does not reach (the screen edge or a clamp). The
    /// capture's top-left lands at (<paramref name="offsetX"/>, <paramref name="offsetY"/>).
    /// </summary>
    public static void Expand(
        byte[] capture,
        int captureWidth,
        int captureHeight,
        int offsetX,
        int offsetY,
        byte[] destination,
        int width,
        int height)
    {
        if (captureWidth <= 0 || captureHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(captureWidth));
        }

        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        if (capture.Length < captureWidth * captureHeight * BytesPerPixel
            || destination.Length < width * height * BytesPerPixel)
        {
            throw new ArgumentException("Buffer is smaller than the requested image.");
        }

        var sourceStride = captureWidth * BytesPerPixel;
        var destinationStride = width * BytesPerPixel;
        for (var y = 0; y < height; y++)
        {
            var sourceY = Math.Clamp(y - offsetY, 0, captureHeight - 1);
            var sourceRow = sourceY * sourceStride;
            var destinationRow = y * destinationStride;
            for (var x = 0; x < width; x++)
            {
                var sourceX = Math.Clamp(x - offsetX, 0, captureWidth - 1);
                var source = sourceRow + sourceX * BytesPerPixel;
                var target = destinationRow + x * BytesPerPixel;
                destination[target] = capture[source];
                destination[target + 1] = capture[source + 1];
                destination[target + 2] = capture[source + 2];
                destination[target + 3] = capture[source + 3];
            }
        }
    }

    /// <summary>
    /// Blurs <paramref name="pixels"/> in place with repeated separable box blurs and edge
    /// clamping, which approximates a Gaussian blur. <paramref name="scratch"/> must be at least
    /// as large as the image; the result ends up back in <paramref name="pixels"/>. Blurred output
    /// is opaque (alpha 255). A non-positive radius or pass count leaves the pixels untouched.
    /// </summary>
    public static void Blur(byte[] pixels, byte[] scratch, int width, int height, int radius, int passes = 3)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        var bytes = width * height * BytesPerPixel;
        if (pixels.Length < bytes || scratch.Length < bytes)
        {
            throw new ArgumentException("Buffer is smaller than the requested image.");
        }

        if (radius <= 0 || passes <= 0)
        {
            return;
        }

        var count = 2 * radius + 1;
        var lut = new byte[256 * count + 1];
        for (var i = 0; i < lut.Length; i++)
        {
            lut[i] = (byte)Math.Min(255, i / count);
        }

        var sumsB = new int[width];
        var sumsG = new int[width];
        var sumsR = new int[width];
        for (var pass = 0; pass < passes; pass++)
        {
            Horizontal(pixels, scratch, width, height, radius, lut);
            Vertical(scratch, pixels, width, height, radius, lut, sumsB, sumsG, sumsR);
        }
    }

    /// <summary>
    /// Boosts (or removes, at 0) saturation around each pixel's luminance. 1 leaves colours
    /// unchanged. Channels are clamped to 0..255.
    /// </summary>
    public static void Saturate(byte[] pixels, int width, int height, double amount)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        var bytes = width * height * BytesPerPixel;
        if (pixels.Length < bytes)
        {
            throw new ArgumentException("Buffer is smaller than the requested image.");
        }

        if (double.IsNaN(amount) || amount < 0)
        {
            amount = 0;
        }

        var fixedAmount = (int)Math.Round(amount * 256.0);
        if (fixedAmount == 256)
        {
            return;
        }

        for (var i = 0; i < bytes; i += BytesPerPixel)
        {
            var b = pixels[i];
            var g = pixels[i + 1];
            var r = pixels[i + 2];
            var gray = (r * 77 + g * 150 + b * 29) >> 8;
            pixels[i] = ClampToByte(gray + (((b - gray) * fixedAmount) >> 8));
            pixels[i + 1] = ClampToByte(gray + (((g - gray) * fixedAmount) >> 8));
            pixels[i + 2] = ClampToByte(gray + (((r - gray) * fixedAmount) >> 8));
            pixels[i + 3] = 255;
        }
    }

    /// <summary>
    /// Scales every colour channel by <paramref name="factor"/> (1 leaves colours unchanged) to
    /// lift the blurred backdrop before the glass tint is composited, keeping the frosted glass
    /// luminous instead of muddy. Channels are clamped to 0..255 and alpha is written opaque.
    /// </summary>
    public static void Brighten(byte[] pixels, int width, int height, double factor)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        var bytes = width * height * BytesPerPixel;
        if (pixels.Length < bytes)
        {
            throw new ArgumentException("Buffer is smaller than the requested image.");
        }

        if (double.IsNaN(factor) || factor <= 0)
        {
            factor = 1;
        }

        var fixedFactor = (int)Math.Round(factor * 256.0);
        if (fixedFactor == 256)
        {
            for (var i = 0; i < bytes; i += BytesPerPixel)
            {
                pixels[i + 3] = 255;
            }

            return;
        }

        for (var i = 0; i < bytes; i += BytesPerPixel)
        {
            pixels[i] = ClampToByte((pixels[i] * fixedFactor) >> 8);
            pixels[i + 1] = ClampToByte((pixels[i + 1] * fixedFactor) >> 8);
            pixels[i + 2] = ClampToByte((pixels[i + 2] * fixedFactor) >> 8);
            pixels[i + 3] = 255;
        }
    }

    /// <summary>Copies a sub-rectangle out of a BGRA32 image.</summary>
    public static void Crop(
        byte[] source,
        int sourceWidth,
        int x,
        int y,
        byte[] destination,
        int width,
        int height)
    {
        if (sourceWidth <= 0 || width <= 0 || height <= 0 || x < 0 || y < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        if (x + width > sourceWidth
            || source.Length < sourceWidth * (y + height) * BytesPerPixel
            || destination.Length < width * height * BytesPerPixel)
        {
            throw new ArgumentException("Buffer is smaller than the requested image.");
        }

        var sourceStride = sourceWidth * BytesPerPixel;
        var destinationStride = width * BytesPerPixel;
        for (var row = 0; row < height; row++)
        {
            Buffer.BlockCopy(
                source,
                (y + row) * sourceStride + x * BytesPerPixel,
                destination,
                row * destinationStride,
                destinationStride);
        }
    }

    private static void Horizontal(byte[] source, byte[] destination, int width, int height, int radius, byte[] lut)
    {
        var stride = width * BytesPerPixel;
        for (var y = 0; y < height; y++)
        {
            var row = y * stride;
            var sumB = 0;
            var sumG = 0;
            var sumR = 0;
            for (var k = -radius; k <= radius; k++)
            {
                var index = row + Math.Clamp(k, 0, width - 1) * BytesPerPixel;
                sumB += source[index];
                sumG += source[index + 1];
                sumR += source[index + 2];
            }

            for (var x = 0; x < width; x++)
            {
                var target = row + x * BytesPerPixel;
                destination[target] = lut[sumB];
                destination[target + 1] = lut[sumG];
                destination[target + 2] = lut[sumR];
                destination[target + 3] = 255;

                var add = row + Math.Clamp(x + radius + 1, 0, width - 1) * BytesPerPixel;
                var remove = row + Math.Clamp(x - radius, 0, width - 1) * BytesPerPixel;
                sumB += source[add] - source[remove];
                sumG += source[add + 1] - source[remove + 1];
                sumR += source[add + 2] - source[remove + 2];
            }
        }
    }

    private static void Vertical(
        byte[] source,
        byte[] destination,
        int width,
        int height,
        int radius,
        byte[] lut,
        int[] sumsB,
        int[] sumsG,
        int[] sumsR)
    {
        var stride = width * BytesPerPixel;
        Array.Clear(sumsB);
        Array.Clear(sumsG);
        Array.Clear(sumsR);
        for (var k = -radius; k <= radius; k++)
        {
            var row = Math.Clamp(k, 0, height - 1) * stride;
            for (var x = 0; x < width; x++)
            {
                var index = row + x * BytesPerPixel;
                sumsB[x] += source[index];
                sumsG[x] += source[index + 1];
                sumsR[x] += source[index + 2];
            }
        }

        for (var y = 0; y < height; y++)
        {
            var targetRow = y * stride;
            for (var x = 0; x < width; x++)
            {
                var target = targetRow + x * BytesPerPixel;
                destination[target] = lut[sumsB[x]];
                destination[target + 1] = lut[sumsG[x]];
                destination[target + 2] = lut[sumsR[x]];
                destination[target + 3] = 255;
            }

            var addRow = Math.Clamp(y + radius + 1, 0, height - 1) * stride;
            var removeRow = Math.Clamp(y - radius, 0, height - 1) * stride;
            for (var x = 0; x < width; x++)
            {
                var add = addRow + x * BytesPerPixel;
                var remove = removeRow + x * BytesPerPixel;
                sumsB[x] += source[add] - source[remove];
                sumsG[x] += source[add + 1] - source[remove + 1];
                sumsR[x] += source[add + 2] - source[remove + 2];
            }
        }
    }

    private static byte ClampToByte(int value)
        => value < 0 ? (byte)0 : value > 255 ? (byte)255 : (byte)value;
}
