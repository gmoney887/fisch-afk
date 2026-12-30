using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

/// <summary>The recorded search field and prompt through the real Windows text recognition.</summary>
public class OpenableTextOcrTests
{
    private static Mat Fixture(string name) => Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    [Theory]
    [InlineData("openable_workshop_presents.png", 331, 18, "workshop present", "workshop")]
    [InlineData("crate_inventory_current.png", 0, 0, "crate", "crates")]
    [InlineData("crate_wrong-filter.png", 0, 0, "crates", "crate")] // With the cursor behind it.
    public void TheRecordedSearchFieldIsRead(string file, int middle, int header, string shown, string other)
    {
        using var source = Fixture(file);
        foreach (int height in new[] { 1369, 1353, 1080, 1009 })
        {
            using var screen = middle > 0 ? new Mat(1369, 2400, MatType.CV_8UC3, new Scalar(30, 20, 20)) : source.Clone();
            if (middle > 0) using (var place = new Mat(screen, new Rect(1200 - middle, 932, source.Width, source.Height))) source.CopyTo(place);
            using var frame = new Mat();
            double scale = height / (double)screen.Height;
            Cv2.Resize(screen, frame, new Size((int)Math.Round(screen.Width * scale), height), 0, 0, InterpolationFlags.Area);
            using var templates = new Core.CrateVision(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Workflows"));
            var top = middle > 0 ? new Point(0, (int)((932 + header) * scale)) : templates.Find(frame, "bag")!.Value;
            var reader = new AppraisalTextReader();
            var seen = new List<string>();
            AppraisalTextReader.Word[][] Read(Mat image, double enlarge)
            {
                var lines = reader.Read(image, enlarge, default);
                seen.Add(string.Join(' ', lines.SelectMany(l => l).Select(w => w.Text)));
                return lines;
            }
            using var right = new OpenableText(shown, Read);
            using var wrong = new OpenableText(other, Read);
            Assert.True(right.Filtered(frame, top), $"{height}: {string.Join(" | ", seen)}");
            Assert.False(wrong.Filtered(frame, top), $"{height}: {string.Join(" | ", seen)}");
        }
    }

    [Theory]
    [InlineData(1369)]
    [InlineData(1080)]
    [InlineData(1009)]
    public void TheRecordedPromptAsksToOpen(int height)
    {
        using var source = Fixture("crate_ui_15.png");
        using var frame = new Mat();
        Cv2.Resize(source, frame, new Size((int)Math.Round(source.Width * height / 1369.0), height), 0, 0, InterpolationFlags.Area);
        var reader = new AppraisalTextReader();
        var seen = new List<string>();
        using var text = new OpenableText("present", (image, scale) =>
        {
            var lines = reader.Read(image, scale, default);
            seen.Add(string.Join(" / ", lines.Select(l => string.Join(' ', l.Select(w => w.Text)))));
            return lines;
        });
        Assert.True(text.AsksToOpen(frame), string.Join(" | ", seen));
    }
}
