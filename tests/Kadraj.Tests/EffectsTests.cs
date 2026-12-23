using System.Windows.Media;
using System.Windows.Media.Imaging;
using Kadraj.Effects;
using Kadraj.Video;
using Xunit;

namespace Kadraj.Tests;

public class ColorFilterTests
{
    [Fact]
    public void The_normal_filter_changes_nothing() => Assert.True(ColorFilter.Create(new EffectSettings()).IsIdentity);

    [Fact]
    public void Every_preset_exists_and_keeps_brighter_pixels_brighter()
    {
        foreach (var (id, _, _) in ColorFilter.Presets)
        {
            var filter = ColorFilter.Create(new EffectSettings { Filter = id });
            Assert.Equal(id == "normal", filter.IsIdentity); // a typo in the switch would silently mean "normal"
            foreach (var table in new[] { filter.R, filter.G, filter.B })
                for (int i = 1; i < 256; i++) Assert.True(table[i] >= table[i - 1], $"{id} at {i}");
        }
    }

    [Theory]
    [InlineData("mono")]
    [InlineData("noir")]
    public void Black_and_white_filters_remove_all_colour(string id) =>
        Assert.Equal(0, ColorFilter.Create(new EffectSettings { Filter = id }).Saturation);

    [Fact]
    public void Sliders_at_their_ends_stay_in_range()
    {
        var dark = ColorFilter.Create(new EffectSettings { Brightness = -1, Contrast = 1, Saturation = -1 });
        var light = ColorFilter.Create(new EffectSettings { Brightness = 1, Contrast = 1, Saturation = 1 });
        Assert.Equal(0, dark.R[0]);
        Assert.Equal(0, dark.Saturation);
        Assert.Equal(255, light.R[255]);
        Assert.Equal(512, light.Saturation);
    }
}

public class CompositorTests
{
    static readonly uint Red = 0xFFFF0000, Blue = 0xFF0000FF, Black = 0xFF000000;

    /// <summary>Left half red, right half blue.</summary>
    static BitmapSource TwoColours(int width, int height)
    {
        var pixels = new uint[width * height];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = i % width < width / 2 ? Red : Blue;
        return BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
    }

    static uint At(VideoFrame frame, int x, int y) => BitConverter.ToUInt32(frame.Pixels, y * frame.Stride + x * 4);

    static VideoFrame Compose(EffectSettings settings, BitmapSource source, int width, int height) =>
        new Compositor(settings, new Segmenter()).Compose(source, width, height);

    [Fact]
    public void An_image_of_the_same_size_passes_through_untouched()
    {
        var frame = Compose(new EffectSettings(), TwoColours(16, 8), 16, 8);
        Assert.Equal(Red, At(frame, 0, 0));
        Assert.Equal(Blue, At(frame, 15, 7));
    }

    [Fact]
    public void Mirror_swaps_left_and_right()
    {
        var frame = Compose(new EffectSettings { Mirror = true }, TwoColours(16, 8), 16, 8);
        Assert.Equal(Blue, At(frame, 0, 4));
        Assert.Equal(Red, At(frame, 15, 4));
    }

    [Fact]
    public void Fit_adds_black_bars_and_fill_does_not()
    {
        var portrait = TwoColours(8, 16);
        var fit = Compose(new EffectSettings { Fill = false }, portrait, 32, 16);
        Assert.Equal(Black, At(fit, 0, 8));
        Assert.Equal(Black, At(fit, 31, 8));
        Assert.Equal(Red, At(fit, 13, 8));
        Assert.Equal(Blue, At(fit, 18, 8));

        var fill = Compose(new EffectSettings { Fill = true }, portrait, 32, 16);
        Assert.Equal(Red, At(fill, 0, 8));
        Assert.Equal(Blue, At(fill, 31, 8));
    }

    [Fact]
    public void Black_and_white_gives_equal_channels()
    {
        var frame = Compose(new EffectSettings { Filter = "mono" }, TwoColours(16, 8), 16, 8);
        for (int i = 0; i < frame.Pixels.Length; i += 4)
        {
            Assert.Equal(frame.Pixels[i], frame.Pixels[i + 1]);
            Assert.Equal(frame.Pixels[i], frame.Pixels[i + 2]);
        }
    }

    [Fact]
    public void New_settings_apply_to_the_next_frame()
    {
        var compositor = new Compositor(new EffectSettings(), new Segmenter());
        Assert.Equal(Red, At(compositor.Compose(TwoColours(16, 8), 16, 8), 0, 0));
        compositor.Settings = new EffectSettings { Mirror = true };
        Assert.Equal(Blue, At(compositor.Compose(TwoColours(16, 8), 16, 8), 0, 0));
    }
}

public class BackgroundReplacerTests
{
    /// <summary>A grey room with a person (mask 255) in the left half.</summary>
    static (VideoFrame Frame, PersonMask Mask) Scene(int width = 64, int height = 32)
    {
        var frame = new VideoFrame();
        frame.Resize(width, height);
        Array.Fill(frame.Pixels, (byte)120);
        var alpha = new byte[width * height];
        for (int i = 0; i < alpha.Length; i++) alpha[i] = (byte)(i % width < width / 2 ? 255 : 0);
        return (frame, new PersonMask(alpha, width, height));
    }

    [Fact]
    public void Every_built_in_backdrop_replaces_the_room_but_not_the_person()
    {
        foreach (var (id, _, _) in BackgroundReplacer.Modes)
        {
            if (id is "none" or "blur") continue;
            var (frame, mask) = Scene();
            new BackgroundReplacer().Apply(frame, new EffectSettings { Background = id }, mask);
            Assert.Equal(120, frame.Pixels[0]);
            int right = 16 * frame.Stride + 60 * 4;
            Assert.False(frame.Pixels[right] == 120 && frame.Pixels[right + 1] == 120 && frame.Pixels[right + 2] == 120, id);
        }
    }

    [Fact]
    public void Blurring_an_even_background_leaves_it_even()
    {
        var (frame, mask) = Scene();
        new BackgroundReplacer().Apply(frame, new EffectSettings { Background = "blur", BlurStrength = 1 }, mask);
        for (int i = 0; i < frame.Pixels.Length; i += 4) Assert.InRange(frame.Pixels[i], 118, 121);
    }

    [Fact]
    public void A_missing_picture_keeps_the_real_background()
    {
        var (frame, mask) = Scene();
        new BackgroundReplacer().Apply(frame, new EffectSettings { Background = "image", BackgroundImagePath = @"Z:\none.png" }, mask);
        Assert.All(frame.Pixels, b => Assert.Equal(120, b));
    }
}
