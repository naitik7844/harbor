using Harbor.Core;

namespace Harbor.Core.Tests;

public class DockBlurTests
{
    private static byte[] Solid(int width, int height, byte b, byte g, byte r, byte a = 255)
    {
        var pixels = new byte[width * height * DockBlur.BytesPerPixel];
        for (var i = 0; i < pixels.Length; i += DockBlur.BytesPerPixel)
        {
            pixels[i] = b;
            pixels[i + 1] = g;
            pixels[i + 2] = r;
            pixels[i + 3] = a;
        }

        return pixels;
    }

    [Fact]
    public void Blur_keeps_a_uniform_image_and_writes_opaque_alpha()
    {
        var pixels = Solid(9, 5, 40, 90, 200, a: 0);
        var scratch = new byte[pixels.Length];

        DockBlur.Blur(pixels, scratch, 9, 5, 2, 3);

        for (var i = 0; i < pixels.Length; i += DockBlur.BytesPerPixel)
        {
            Assert.Equal(40, pixels[i]);
            Assert.Equal(90, pixels[i + 1]);
            Assert.Equal(200, pixels[i + 2]);
            Assert.Equal(255, pixels[i + 3]);
        }
    }

    [Fact]
    public void Blur_spreads_an_impulse_symmetrically()
    {
        const int width = 11;
        const int height = 11;
        var pixels = Solid(width, height, 0, 0, 0);
        var center = ((height / 2) * width + width / 2) * DockBlur.BytesPerPixel;
        pixels[center] = 255;
        pixels[center + 1] = 255;
        pixels[center + 2] = 255;
        var scratch = new byte[pixels.Length];

        DockBlur.Blur(pixels, scratch, width, height, 2, 3);

        int Red(int x, int y) => pixels[(y * width + x) * DockBlur.BytesPerPixel + 2];
        Assert.InRange(Red(5, 5), 1, 254);
        Assert.True(Red(5, 4) > 0);
        Assert.Equal(Red(5, 4), Red(5, 6));
        Assert.Equal(Red(5, 4), Red(4, 5));
        Assert.Equal(Red(5, 4), Red(6, 5));
        Assert.Equal(0, Red(0, 0));
        Assert.Equal(0, Red(10, 10));
    }

    [Fact]
    public void Blur_clamps_edges_instead_of_darkening_them()
    {
        var pixels = new byte[5 * DockBlur.BytesPerPixel];
        for (var x = 0; x < 5; x++)
        {
            pixels[x * DockBlur.BytesPerPixel + 2] = x < 2 ? (byte)200 : (byte)0;
        }

        var scratch = new byte[pixels.Length];
        DockBlur.Blur(pixels, scratch, 5, 1, radius: 1, passes: 1);

        // The edge pixel is repeated outside the image, so the first pixel stays 200 rather than
        // averaging toward black.
        Assert.Equal(200, pixels[0 * DockBlur.BytesPerPixel + 2]);
        Assert.Equal(133, pixels[1 * DockBlur.BytesPerPixel + 2]);
        Assert.Equal(66, pixels[2 * DockBlur.BytesPerPixel + 2]);
        Assert.Equal(0, pixels[3 * DockBlur.BytesPerPixel + 2]);
        Assert.Equal(0, pixels[4 * DockBlur.BytesPerPixel + 2]);
        Assert.Equal(255, pixels[DockBlur.BytesPerPixel + 3]);
    }

    [Fact]
    public void Blur_with_zero_radius_or_passes_is_a_no_op()
    {
        var pixels = Solid(4, 3, 10, 20, 30);
        pixels[0] = 99;
        var copy = (byte[])pixels.Clone();
        var scratch = new byte[pixels.Length];

        DockBlur.Blur(pixels, scratch, 4, 3, radius: 0, passes: 3);
        Assert.Equal(copy, pixels);

        DockBlur.Blur(pixels, scratch, 4, 3, radius: 2, passes: 0);
        Assert.Equal(copy, pixels);
    }

    [Fact]
    public void Expand_places_the_capture_and_replicates_its_edges()
    {
        var capture = new byte[2 * 2 * DockBlur.BytesPerPixel];
        byte[] values = [10, 20, 30, 40];
        for (var i = 0; i < 4; i++)
        {
            capture[i * DockBlur.BytesPerPixel] = values[i];
            capture[i * DockBlur.BytesPerPixel + 3] = 255;
        }

        var destination = new byte[6 * 6 * DockBlur.BytesPerPixel];
        DockBlur.Expand(capture, 2, 2, offsetX: 2, offsetY: 2, destination, 6, 6);

        byte At(int x, int y) => destination[(y * 6 + x) * DockBlur.BytesPerPixel];
        Assert.Equal(10, At(0, 0));
        Assert.Equal(10, At(0, 2));
        Assert.Equal(20, At(4, 0));
        Assert.Equal(10, At(2, 2));
        Assert.Equal(20, At(3, 2));
        Assert.Equal(30, At(2, 4));
        Assert.Equal(40, At(3, 3));
        Assert.Equal(40, At(5, 5));
        Assert.Equal(255, destination[(5 * 6 + 5) * DockBlur.BytesPerPixel + 3]);
    }

    [Fact]
    public void Crop_copies_the_requested_window_and_rejects_out_of_bounds()
    {
        const int sourceWidth = 4;
        const int sourceHeight = 3;
        var source = new byte[sourceWidth * sourceHeight * DockBlur.BytesPerPixel];
        for (var y = 0; y < sourceHeight; y++)
        {
            for (var x = 0; x < sourceWidth; x++)
            {
                source[(y * sourceWidth + x) * DockBlur.BytesPerPixel] = (byte)(y * 10 + x);
            }
        }

        var destination = new byte[2 * 2 * DockBlur.BytesPerPixel];
        DockBlur.Crop(source, sourceWidth, x: 1, y: 1, destination, width: 2, height: 2);

        byte At(int x, int y) => destination[(y * 2 + x) * DockBlur.BytesPerPixel];
        Assert.Equal(11, At(0, 0));
        Assert.Equal(12, At(1, 0));
        Assert.Equal(21, At(0, 1));
        Assert.Equal(22, At(1, 1));

        Assert.Throws<ArgumentException>(() => DockBlur.Crop(source, sourceWidth, 3, 1, destination, 2, 2));
        Assert.Throws<ArgumentException>(() => DockBlur.Crop(source, sourceWidth, 0, 2, destination, 2, 2));
    }

    [Fact]
    public void Saturate_keeps_neutral_grey_and_unit_amount_unchanged()
    {
        var grey = Solid(2, 2, 100, 100, 100);
        DockBlur.Saturate(grey, 2, 2, 1.6);
        for (var i = 0; i < grey.Length; i += DockBlur.BytesPerPixel)
        {
            Assert.Equal(100, grey[i]);
            Assert.Equal(100, grey[i + 1]);
            Assert.Equal(100, grey[i + 2]);
        }

        var colour = Solid(2, 2, 50, 100, 150);
        var copy = (byte[])colour.Clone();
        DockBlur.Saturate(colour, 2, 2, 1.0);
        Assert.Equal(copy, colour);
    }

    [Fact]
    public void Brighten_lifts_colour_and_clamps_highlights()
    {
        var pixels = Solid(2, 1, 50, 100, 200, a: 0);
        pixels[4] = 250;
        pixels[5] = 255;
        pixels[6] = 255;

        DockBlur.Brighten(pixels, 2, 1, 1.5);

        Assert.Equal(75, pixels[0]);
        Assert.Equal(150, pixels[1]);
        Assert.Equal(255, pixels[2]);
        Assert.Equal(255, pixels[3]);
        Assert.Equal(255, pixels[4]);
        Assert.Equal(255, pixels[5]);
        Assert.Equal(255, pixels[6]);
        Assert.Equal(255, pixels[7]);
    }

    [Fact]
    public void Brighten_with_unit_or_invalid_factor_only_writes_opaque_alpha()
    {
        var pixels = Solid(1, 1, 50, 100, 150, a: 0);
        var copy = (byte[])pixels.Clone();

        DockBlur.Brighten(pixels, 1, 1, 1.0);

        Assert.Equal(copy[0], pixels[0]);
        Assert.Equal(copy[1], pixels[1]);
        Assert.Equal(copy[2], pixels[2]);
        Assert.Equal(255, pixels[3]);

        pixels[3] = 0;
        DockBlur.Brighten(pixels, 1, 1, double.NaN);
        Assert.Equal(copy[0], pixels[0]);
        Assert.Equal(255, pixels[3]);
    }

    [Fact]
    public void Saturate_removes_or_boosts_colour_and_clamps_channels()
    {
        var colour = Solid(1, 1, 50, 100, 150);
        DockBlur.Saturate(colour, 1, 1, 0.0);
        Assert.Equal(colour[0], colour[1]);
        Assert.Equal(colour[1], colour[2]);
        Assert.Equal(255, colour[3]);

        var boosted = Solid(1, 1, 50, 100, 150);
        DockBlur.Saturate(boosted, 1, 1, 2.0);
        Assert.True(boosted[2] > 150);
        Assert.True(boosted[0] < 50);
        Assert.Equal(0, boosted[0]);
        Assert.InRange(boosted[1], (byte)0, (byte)255);
        Assert.InRange(boosted[2], (byte)0, (byte)255);
        Assert.Equal(255, boosted[3]);
    }
}
