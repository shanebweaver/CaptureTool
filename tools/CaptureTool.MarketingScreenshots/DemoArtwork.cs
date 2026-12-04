using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace CaptureTool.MarketingScreenshots;

// Original, deterministic vector artwork rendered locally. No downloads, private
// captures, clocks, external fonts, or generated-image service are needed.
internal static class DemoArtwork
{
    internal static string[] Create(string directory)
    {
        Directory.CreateDirectory(directory);
        string[] names = ["Coastal weekend", "Trail notes", "Studio palette"];
        string[] titles = ["A little room to explore.", "Take the scenic route.", "Make something bright."];
        string[] descriptions = ["A quiet coast. A fresh perspective.", "Good paths start with curiosity.", "Small ideas, endless possibilities."];
        Color[] accents = [Color.FromArgb(24, 113, 125), Color.FromArgb(75, 107, 73), Color.FromArgb(137, 89, 115)];
        var paths = new List<string>();
        for (int index = 0; index < names.Length; index++)
        {
            using var bitmap = new Bitmap(1200, 800, PixelFormat.Format32bppArgb);
            using var graphics = Graphics.FromImage(bitmap);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            graphics.Clear(Color.FromArgb(235, 239, 238));
            Fill(graphics, Color.White, 0, 0, 1200, 88);
            Text(graphics, "FIELD NOTES", 42, 28, 24, Color.FromArgb(34, 56, 61), bold: true);
            Text(graphics, "Places     Ideas     Collections", 780, 32, 19, Color.FromArgb(79, 96, 98));
            Text(graphics, $"COLLECTION 0{index + 1}  /  {names[index].ToUpperInvariant()}", 240, 118, 17, accents[index], bold: true);
            Fill(graphics, Color.FromArgb(215, 225, 223), 247, 168, 720, 480);
            Fill(graphics, Color.FromArgb(255, 253, 246), 240, 160, 720, 480);
            Text(graphics, titles[index], 274, 188, 35, Color.FromArgb(29, 58, 62), bold: true);
            Text(graphics, descriptions[index], 276, 240, 20, Color.FromArgb(78, 101, 103));

            var landscape = new Rectangle(272, 292, 656, 272);
            using (var sky = new LinearGradientBrush(landscape, Color.FromArgb(192, 224, 223), Color.FromArgb(240, 235, 206), 90))
                graphics.FillRectangle(sky, landscape);
            using (var sun = new SolidBrush(Color.FromArgb(255, 243, 197))) graphics.FillEllipse(sun, 752, 318, 70, 70);
            using (var distant = new SolidBrush(Color.FromArgb(124, 170, 173)))
                graphics.FillPolygon(distant, [new(272, 442), new(390, 340), new(499, 440), new(618, 363), new(776, 455), new(928, 393), new(928, 564), new(272, 564)]);
            using (var near = new SolidBrush(accents[index]))
                graphics.FillPolygon(near, [new(272, 491), new(429, 405), new(568, 487), new(706, 426), new(928, 516), new(928, 564), new(272, 564)]);
            using (var water = new SolidBrush(Color.FromArgb(147, 199, 194)))
                graphics.FillPolygon(water, [new(272, 542), new(466, 495), new(632, 519), new(750, 499), new(928, 541), new(928, 564), new(272, 564)]);
            Text(graphics, "SLOW DOWN. LOOK AROUND.", 274, 591, 16, accents[index], bold: true);
            Text(graphics, "01 / 03", 850, 591, 16, accents[index]);
            Text(graphics, "Keep the moments that matter.", 240, 692, 22, Color.FromArgb(69, 91, 94));
            Text(graphics, "A sample collection for Capture Tool", 240, 729, 16, Color.FromArgb(100, 119, 121));
            string path = Path.Combine(directory, names[index] + ".png");
            bitmap.Save(path, ImageFormat.Png);
            paths.Add(path);
        }
        return [.. paths];
    }

    internal static void CreateContactSheet(string output, IReadOnlyList<Screenshot> images)
    {
        const int columns = 3, cellWidth = 560, cellHeight = 450, gutter = 24, header = 90;
        int rows = (images.Count + columns - 1) / columns;
        using var sheet = new Bitmap(gutter + columns * (cellWidth + gutter), header + rows * (cellHeight + gutter));
        using var graphics = Graphics.FromImage(sheet);
        graphics.Clear(Color.FromArgb(235, 239, 241));
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        Text(graphics, "Capture Tool / Website screenshots", gutter, 20, 28, Color.FromArgb(28, 43, 53), bold: true);
        Text(graphics, "Home  /  Crop selection  /  Edited image", gutter, 57, 17, Color.FromArgb(78, 95, 105));
        for (int index = 0; index < images.Count; index++)
        {
            var item = images[index];
            int x = gutter + index % columns * (cellWidth + gutter);
            int y = header + index / columns * (cellHeight + gutter);
            Fill(graphics, Color.White, x, y, cellWidth, cellHeight);
            using var image = Image.FromFile(Path.Combine(output, item.File));
            float scale = Math.Min((cellWidth - 16f) / image.Width, (cellHeight - 56f) / image.Height);
            float width = image.Width * scale, height = image.Height * scale;
            graphics.DrawImage(image, x + (cellWidth - width) / 2, y + 8, width, height);
            string label = item.Scene switch { "home" => "Home", "crop" => "Crop selection", _ => "Edited image" };
            Text(graphics, $"{label} / {item.Theme}", x + 16, y + cellHeight - 38, 20, Color.FromArgb(28, 43, 53), bold: true);
        }
        sheet.Save(Path.Combine(output, "contact-sheet.png"), ImageFormat.Png);
    }

    private static void Fill(Graphics graphics, Color color, int x, int y, int width, int height)
    {
        using var brush = new SolidBrush(color);
        graphics.FillRectangle(brush, x, y, width, height);
    }

    private static void Text(Graphics graphics, string text, int x, int y, int size, Color color, bool bold = false)
    {
        using var font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(color);
        graphics.DrawString(text, font, brush, x, y);
    }
}
