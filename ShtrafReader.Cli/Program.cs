using System.Globalization;
using ShtrafReader;

Console.InputEncoding = new System.Text.UTF8Encoding(false);
Console.OutputEncoding = new System.Text.UTF8Encoding(false);
if (args is ["-h" or "--help"])
{
    Console.WriteLine("dotnet run --project ShtrafReader.Cli -- [путь к PDF] [ещё PDF ...]");
    Console.WriteLine("Оконный интерфейс: dotnet run --project ShtrafReader.Desktop");
    return 0;
}
var paths = args.Length > 0 ? args : [Path.Combine(AppContext.BaseDirectory, "Samples", "sample.pdf")];
var errors = 0;
var index = 0;
Console.WriteLine("№ | Номер штрафа | Номер машины | Дата нарушения | Сумма, руб. | Страница PDF");
foreach (var path in paths)
{
    try
    {
        var fines = new PdfFineReader().Read(path);
        if (fines.Count == 0) throw new InvalidDataException("Не найдено постановлений с текстовым слоем.");
        foreach (var fine in fines)
            Console.WriteLine($"{++index} | {fine.FineNumber} | {fine.VehicleNumber} | {fine.ViolationDate?.ToString("dd.MM.yyyy")} | {fine.Amount?.ToString("F2", CultureInfo.InvariantCulture)} | {fine.PageNumber}");
    }
    catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
    {
        errors++;
        Console.Error.WriteLine($"Не удалось прочитать файл «{path}». {error.Message}");
    }
}
return errors > 0 ? 1 : 0;



