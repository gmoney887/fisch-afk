using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using OpenCvSharp;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace FischMacroCS.Vision;

internal sealed class AppraisalTextReader
{
    private readonly OcrEngine _engine = OcrEngine.TryCreateFromLanguage(new Language("en"))
        ?? throw new InvalidOperationException("Install English optical character recognition in Windows language settings to read appraisal results.");

    internal sealed record Word(string Text, Rect Bounds);
    internal Word[][] Read(Mat region, double scale, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        scale = Math.Min(scale, OcrEngine.MaxImageDimension / (double)Math.Max(region.Width, region.Height));
        using var enlarged = new Mat();
        Cv2.Resize(region, enlarged, default, scale, scale, InterpolationFlags.Cubic);
        using var pixels = new Mat();
        Cv2.CvtColor(enlarged, pixels, ColorConversionCodes.BGR2BGRA);
        var bytes = new byte[checked(pixels.Width * pixels.Height * 4)];
        Marshal.Copy(pixels.Data, bytes, 0, bytes.Length);
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(bytes.AsBuffer(), BitmapPixelFormat.Bgra8,
            pixels.Width, pixels.Height, BitmapAlphaMode.Ignore);
        var result = _engine.RecognizeAsync(bitmap).AsTask(cancellation).GetAwaiter().GetResult();
        var lines = result.Lines.Select(line => line.Words.Select(word =>
        {
            var b = word.BoundingRect;
            return new Word(word.Text, new Rect((int)(b.X / scale), (int)(b.Y / scale),
                (int)Math.Ceiling(b.Width / scale), (int)Math.Ceiling(b.Height / scale)));
        }).ToArray()).ToArray();
        return Level(lines, result.TextAngle ?? 0, region.Size());
    }

    // Slanted scenery can make Windows OCR take the whole picture for tilted. It then turns it level
    // and gives the words' places in the turned picture: a few degrees put the first menu option where
    // the second one is. The game's text is always level, so turn the places back around the middle.
    internal static Word[][] Level(Word[][] lines, double degrees, Size image)
    {
        if (Math.Abs(degrees) < .2) return lines;
        Word[][] Turn(double angle)
        {
            double sin = Math.Sin(angle * Math.PI / 180), cos = Math.Cos(angle * Math.PI / 180);
            return lines.Select(line => line.Select(word =>
            {
                var b = word.Bounds;
                double x = b.X + b.Width / 2.0 - image.Width / 2.0, y = b.Y + b.Height / 2.0 - image.Height / 2.0;
                return word with { Bounds = new Rect((int)Math.Round(image.Width / 2.0 + x * cos - y * sin - b.Width / 2.0),
                    (int)Math.Round(image.Height / 2.0 + x * sin + y * cos - b.Height / 2.0), b.Width, b.Height) };
            }).ToArray()).ToArray();
        }
        static double Slope(Word[][] turned) => turned.Where(l => l.Length > 1).Sum(l =>
            Math.Abs(l[^1].Bounds.Y + l[^1].Bounds.Height / 2.0 - l[0].Bounds.Y - l[0].Bounds.Height / 2.0));
        // Whichever direction makes the lines level is the one that undoes it.
        return new[] { lines, Turn(degrees), Turn(-degrees) }.MinBy(Slope)!;
    }
}
