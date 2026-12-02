using System.Globalization;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Writer;

namespace ShtrafReader;

public static class PdfStampExporter
{
    // Координаты от верхнего левого угла, в пунктах PDF. Свободное поле рядом с датой.
    public const double Left = 100, Top = 83, Width = 155, Height = 38;
    public static DateTimeOffset CurrentStampTime() => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,
        TimeZoneInfo.FindSystemTimeZoneById("Europe/Samara"));

    public static void Export(string outputPath, FineEntry entry, DateTimeOffset createdAt)
    {
        if (Path.GetFullPath(outputPath).Equals(Path.GetFullPath(entry.SourcePath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Сохраните PDF со штампом под другим именем. Исходный файл изменять нельзя.");
        if (!new PdfFineReader().Read(entry.SourcePath).Any(x => x.FineNumber == entry.FineNumber &&
                x.VehicleNumber == entry.VehicleNumber && x.PageNumber == entry.PageNumber))
            throw new InvalidDataException("Исходный PDF не соответствует выбранному штрафу.");

        using var source = PdfDocument.Open(entry.SourcePath);
        var originalPage = source.GetPage(entry.PageNumber);
        var bottom = originalPage.Height - Top - Height;
        if (originalPage.Width < Left + Width || bottom < 0 || originalPage.Rotation.Value != 0)
            throw new InvalidDataException("Размер или поворот страницы не подходит для штампа.");
        bool Intersects(PdfRectangle r) => r.Right > Left - 2 && r.Left < Left + Width + 2 &&
            r.Top > bottom - 2 && r.Bottom < bottom + Height + 2;
        if (originalPage.Letters.Any(l => !string.IsNullOrWhiteSpace(l.Value) && Intersects(l.BoundingBox)) ||
            originalPage.GetImages().Any(i => Intersects(i.BoundingBox)))
            throw new InvalidDataException("Место для штампа занято текстом или изображением. PDF не изменён.");

        using var builder = new PdfDocumentBuilder();
        var fontPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf");
        if (!File.Exists(fontPath)) fontPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "segoeui.ttf");
        var font = builder.AddTrueTypeFont(File.ReadAllBytes(fontPath));
        var boldPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arialbd.ttf");
        var labelFont = File.Exists(boldPath) ? builder.AddTrueTypeFont(File.ReadAllBytes(boldPath)) : font;
        for (var number = 1; number <= source.NumberOfPages; number++)
        {
            var page = builder.AddPage(source, number, new PdfDocumentBuilder.AddPageOptions { KeepAnnotations = true });
            if (number != entry.PageNumber) continue;
            page.NewContentStreamAfter();
            page.SetStrokeColor(51, 93, 135).SetTextAndFillColor(57, 111, 154);
            page.DrawRectangle(new PdfPoint(Left, bottom), Width, Height, 0.75, false);
            var firstLine = entry.StampNumber;
            var lineOrigin = new PdfPoint(Left + 70, bottom + 22);
            if (!System.Text.RegularExpressions.Regex.IsMatch(firstLine, @"^ШТ[0-9]{11}$"))
                throw new InvalidDataException("Штрафу не присвоен корректный номер штампа.");
            var numberSize = 9.0;
            var measuredWidth = page.MeasureText(firstLine, numberSize, lineOrigin, font).Max(l => l.BoundingBox.Right) - lineOrigin.X;
            var availableWidth = Width - 70 - 3;
            if (measuredWidth > availableWidth) numberSize *= (availableWidth - 0.3) / measuredWidth;
            page.AddText("Входящий №", 10.3, new PdfPoint(Left + 2, bottom + 22), labelFont);
            page.AddText(firstLine, numberSize, lineOrigin, font);
            page.DrawLine(new PdfPoint(Left + 70, bottom + 20), new PdfPoint(Left + Width - 2, bottom + 20), 0.45);
            page.AddText("от", 10.3, new PdfPoint(Left + 2, bottom + 10), labelFont);
            page.AddText(createdAt.ToString("dd", CultureInfo.InvariantCulture), 9.3, new PdfPoint(Left + 22, bottom + 10), font);
            page.AddText(".", 9.3, new PdfPoint(Left + 44, bottom + 10), labelFont);
            page.AddText(createdAt.ToString("MM", CultureInfo.InvariantCulture), 9.3, new PdfPoint(Left + 58, bottom + 10), font);
            page.AddText(".", 9.3, new PdfPoint(Left + 79, bottom + 10), labelFont);
            page.AddText(createdAt.ToString("yyyy", CultureInfo.InvariantCulture), 9.3, new PdfPoint(Left + 99, bottom + 10), font);
            foreach (var (start, end) in new[] { (14, 42), (50, 77), (86, 137) })
                page.DrawLine(new PdfPoint(Left + start, bottom + 8), new PdfPoint(Left + end, bottom + 8), 0.45);
            page.AddText("г.", 9.3, new PdfPoint(Left + 141, bottom + 10), font);
            page.ResetColor();
        }
        var temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outputPath))!, $".{Guid.NewGuid():N}.pdf");
        try
        {
            File.WriteAllBytes(temporary, builder.Build());
            File.Move(temporary, outputPath, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

