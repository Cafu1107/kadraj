using Kadraj.Video;

namespace Kadraj.Effects;

/// <summary>
/// Brightens a dark picture. Measures each frame's average brightness and picks a gamma curve that
/// lifts it towards a normal level: shadows gain the most, highlights stay put and nothing clips.
/// The curve moves slowly, so walking past the camera doesn't make the picture pump.
/// </summary>
public sealed class LowLight
{
    const double Target = 0.42;        // average brightness of a well-lit room
    const double StrongestGamma = 0.5; // beyond this, sensor noise shows more than the face does
    const double Smoothing = 0.08;     // share of the way per frame: about a second to settle at 30 fps

    double _gamma = 1;
    bool _started;
    int _step = Steps;
    byte[]? _curve;

    const int Steps = 100;

    /// <summary>The table to run every channel through, or null when the picture is bright enough.</summary>
    public byte[]? Update(VideoFrame frame)
    {
        double wanted = GammaFor(MeanBrightness(frame));
        _gamma = _started ? _gamma + (wanted - _gamma) * Smoothing : wanted;
        _started = true;

        // Rebuild the table only when the change is large enough to see.
        int step = (int)Math.Round(_gamma * Steps);
        if (step != _step)
        {
            _step = step;
            _curve = step >= Steps ? null : Curve(step / (double)Steps);
        }
        return _curve;
    }

    /// <summary>Forgets the measured light, so switching it on again starts at the right level.</summary>
    public void Reset()
    {
        _gamma = 1;
        _started = false;
        _step = Steps;
        _curve = null;
    }

    internal static double GammaFor(double mean)
    {
        if (mean >= Target) return 1;
        return Math.Max(StrongestGamma, Math.Log(Target) / Math.Log(Math.Max(mean, 0.001)));
    }

    /// <summary>0..1 over a sparse grid. Pure black is skipped: it is the bars around a portrait picture.</summary>
    internal static double MeanBrightness(VideoFrame frame)
    {
        const int spacing = 8;
        var pixels = frame.Pixels;
        long sum = 0, count = 0;
        for (int y = spacing / 2; y < frame.Height; y += spacing)
        {
            int row = y * frame.Stride;
            for (int x = spacing / 2; x < frame.Width; x += spacing)
            {
                int i = row + x * 4;
                int b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
                if ((b | g | r) == 0) continue;
                sum += (19 * b + 183 * g + 54 * r) >> 8;
                count++;
            }
        }
        return count == 0 ? 1 : sum / (255.0 * count);
    }

    static byte[] Curve(double gamma)
    {
        var table = new byte[256];
        for (int i = 0; i < 256; i++) table[i] = (byte)Math.Round(Math.Pow(i / 255.0, gamma) * 255);
        return table;
    }
}
