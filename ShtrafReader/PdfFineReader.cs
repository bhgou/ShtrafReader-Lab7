using System.Text.RegularExpressions;
using System.Globalization;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.Exceptions;

namespace ShtrafReader;

public sealed class PdfFineReader : IFineReader
{
    // Только заголовок постановления: повтор номера в квитанции не является новым штрафом.
    private static readonly Regex ResolutionPattern = new(
        @"\bПОСТАНОВЛЕНИЕ\s*(?:№\s*)?(?<fineNumber>[0-9]{20})(?![0-9])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex VehiclePattern = new(
        @"государственный\s+регистрационный\s+знак\s*[:№]?\s*" +
        @"(?<plate>[АВЕКМНОРСТУХABEKMHOPCTYX]\s*[0-9]{3}\s*[АВЕКМНОРСТУХABEKMHOPCTYX]{2}\s*[0-9]{2,3})(?![0-9А-ЯA-Z])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex DatePattern = new(@"^\s*(?<date>\d{2}\.\d{2}\.\d{4})(?!\d)");
    private static readonly Regex ViolationDatePattern = new(
        @"(?<date>\d{2}\.\d{2}\.\d{4})\s+в\s+\d{2}:\d{2}:\d{2}\s+по\s+адресу",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex AmountPattern = new(
        @"административного\s+штрафа\s+в\s+размере\s+(?<amount>\d+(?:[ \u00a0\u202f]\d{3})*(?:[.,]\d{1,2})?)\s*руб",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex FinePattern = new(
        @"^[ \t]*Номер[ \t]+штрафа[ \t]*:[ \t]*(?<fineNumber>[0-9]+)[ \t]*\r?\n" +
        @"[ \t]*Номер[ \t]+машины[ \t]*:[ \t]*(?<plate>[А-ЯA-Z][0-9]{3}[А-ЯA-Z]{2})" +
        @"[ \t]*(?<region>[0-9]{2,3})[ \t]*\r?$",
        RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public IReadOnlyList<FineRecord> Read(string filePath)
    {
        // Проверяем путь и тип файла до открытия PDF.
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("Укажите путь к PDF-файлу.", nameof(filePath));
        if (!Path.GetExtension(filePath).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Поддерживаются только PDF-файлы.", nameof(filePath));

        try
        {
            using var file = File.OpenRead(filePath);
            if (file.Length == 0)
                throw new InvalidDataException("PDF-файл пуст.");
            using var document = PdfDocument.Open(file);
            var fines = new List<FineRecord>();

            foreach (var page in document.GetPages())
            {
                var text = ContentOrderTextExtractor.GetText(page);
                var resolutions = ResolutionPattern.Matches(text);
                for (var index = 0; index < resolutions.Count; index++)
                {
                    var resolution = resolutions[index];
                    var start = resolution.Index + resolution.Length;
                    var end = index + 1 < resolutions.Count ? resolutions[index + 1].Index : text.Length;
                    var section = text.Substring(start, end - start);
                    var vehicle = VehiclePattern.Match(section);
                    if (!vehicle.Success)
                        throw new InvalidDataException(
                            $"На странице {page.Number} найдено постановление {resolution.Groups["fineNumber"].Value}, но не найден госномер.");

                    var dateMatch = DatePattern.Match(section);
                    var amountMatch = AmountPattern.Match(section);
                    var violationMatch = ViolationDatePattern.Match(section[..vehicle.Index]);
                    if (!violationMatch.Success || !DateOnly.TryParseExact(violationMatch.Groups["date"].Value,
                            "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var violationDate))
                        throw new InvalidDataException($"На странице {page.Number} не распознана дата нарушения.");
                    if (!dateMatch.Success || !DateOnly.TryParseExact(dateMatch.Groups["date"].Value,
                            "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                        throw new InvalidDataException($"На странице {page.Number} не распознана дата постановления.");
                    var amountText = string.Concat(amountMatch.Groups["amount"].Value.Where(c => !char.IsWhiteSpace(c))).Replace(',', '.');
                    if (!amountMatch.Success || !decimal.TryParse(amountText, NumberStyles.AllowDecimalPoint,
                            CultureInfo.InvariantCulture, out var amount) || amount <= 0)
                        throw new InvalidDataException($"На странице {page.Number} не распознана полная сумма штрафа.");
                    fines.Add(new FineRecord(resolution.Groups["fineNumber"].Value,
                        NormalizePlate(vehicle.Groups["plate"].Value), page.Number, date, amount, violationDate));
                }

                // Поддерживаем короткую запись номера штрафа и машины.
                foreach (Match match in FinePattern.Matches(text))
                {
                    var fineNumber = match.Groups["fineNumber"].Value;
                    var vehicleNumber = NormalizePlate(match.Groups["plate"].Value) +
                                        match.Groups["region"].Value;
                    fines.Add(new FineRecord(fineNumber, vehicleNumber, page.Number));
                }
            }

            return fines;
        }
        catch (PdfDocumentEncryptedException error)
        {
            throw new InvalidDataException("PDF защищён паролем.", error);
        }
        catch (PdfDocumentFormatException error)
        {
            throw new InvalidDataException("Файл повреждён или имеет неподдерживаемый формат PDF.", error);
        }
    }

    private static string NormalizePlate(string plate)
    {
        const string latin = "ABEKMHOPCTYX";
        const string cyrillic = "АВЕКМНОРСТУХ";
        return string.Concat(plate.ToUpperInvariant().Where(c => !char.IsWhiteSpace(c)).Select(c =>
        {
            var index = latin.IndexOf(c);
            return index < 0 ? c : cyrillic[index];
        }));
    }
}
