using System.Text.Json;

namespace ShtrafReader;

public sealed record FineEntry(FineRecord Fine, string SourcePath, string Owner = "", bool IsPaid = false,
    DateTimeOffset? StampCreatedAt = null, string StampNumber = "", long Version = 0, long OwnerVersion = 0)
{
    public bool CanStamp => StampCreatedAt == null;
    public string FineNumber => Fine.FineNumber;
    public string VehicleNumber => Fine.VehicleNumber;
    public DateTime? Date => Fine.ViolationDate?.ToDateTime(TimeOnly.MinValue);
    public decimal? Amount => Fine.Amount;
    public int PageNumber => Fine.PageNumber;
    public string FileName => Path.GetFileName(SourcePath);
}

public sealed record ImportResult(int Added, int Duplicates, IReadOnlyList<string> Errors);

public sealed class FineWorkspace
{
    private readonly List<FineEntry> entries = [];
    private readonly Dictionary<string, string> owners;
    private readonly string ownerFile;
    private readonly StampNumberRegistry stampNumbers;
    public IReadOnlyList<FineEntry> Entries => entries;

    public FineWorkspace(string ownerFile)
    {
        this.ownerFile = ownerFile;
        stampNumbers = new StampNumberRegistry(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(ownerFile))!, "stamp-numbers.json"));
        owners = File.Exists(ownerFile)
            ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(ownerFile))
                ?? throw new InvalidDataException("Файл ФИО пуст или повреждён.")
            : [];
    }

    public ImportResult Import(IEnumerable<string> paths, Action<int, int>? progress = null)
    {
        var files = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var added = 0;
        var duplicates = 0;
        var errors = new List<string>();
        for (var i = 0; i < files.Length; i++)
        {
            var path = files[i];
            try
            {
                if (!Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Поддерживаются только PDF.");
                var fines = new PdfFineReader().Read(path);
                if (fines.Count == 0) throw new InvalidDataException("Постановления не найдены. Нужен PDF с текстовым слоем.");
                foreach (var fine in fines)
                {
                    var existing = entries.FirstOrDefault(x => x.FineNumber == fine.FineNumber);
                    if (existing != null)
                    {
                        if (existing.Fine.VehicleNumber == fine.VehicleNumber && existing.Fine.ResolutionDate == fine.ResolutionDate &&
                            existing.Amount == fine.Amount && existing.Fine.ViolationDate == null && fine.ViolationDate != null)
                        {
                            entries[entries.IndexOf(existing)] = existing with { Fine = fine, SourcePath = Path.GetFullPath(path) };
                            added++;
                            continue;
                        }
                        if (existing.Fine.VehicleNumber != fine.VehicleNumber || existing.Fine.ResolutionDate != fine.ResolutionDate || existing.Amount != fine.Amount || existing.Fine.ViolationDate != fine.ViolationDate)
                            errors.Add($"{Path.GetFileName(path)}: постановление {fine.FineNumber} уже загружено с другими данными.");
                        else duplicates++;
                        continue;
                    }
                    entries.Add(new FineEntry(fine, Path.GetFullPath(path), owners.GetValueOrDefault(fine.VehicleNumber, ""),
                        StampNumber: stampNumbers.GetOrAssign(fine.FineNumber)));
                    added++;
                }
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                errors.Add($"{Path.GetFileName(path)}: {error.Message}");
            }
            progress?.Invoke(i + 1, files.Length);
        }
        return new ImportResult(added, duplicates, errors);
    }

    public void AssignOwner(string vehicle, string owner)
    {
        if (!entries.Any(x => x.VehicleNumber == vehicle)) throw new ArgumentException("Выберите машину из таблицы.");
        var updated = new Dictionary<string, string>(owners);
        if (string.IsNullOrWhiteSpace(owner)) updated.Remove(vehicle);
        else updated[vehicle] = owner.Trim();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(ownerFile))!);
        var temporary = ownerFile + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(updated, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, ownerFile, true);
        owners.Clear();
        foreach (var pair in updated) owners.Add(pair.Key, pair.Value);
        for (var i = 0; i < entries.Count; i++)
            if (entries[i].VehicleNumber == vehicle) entries[i] = entries[i] with { Owner = owner.Trim() };
    }

    public void Clear() => entries.Clear();

    public void SetPaid(string fineNumber, bool isPaid)
    {
        var index = entries.FindIndex(x => x.FineNumber == fineNumber);
        if (index < 0) throw new ArgumentException("Штраф не найден.");
        entries[index] = entries[index] with { IsPaid = isPaid };
    }

    public void RecordStamp(string fineNumber, DateTimeOffset createdAt)
    {
        var index = entries.FindIndex(x => x.FineNumber == fineNumber);
        if (index < 0) throw new ArgumentException("Штраф не найден.");
        if (!entries[index].CanStamp) throw new InvalidOperationException("Штамп для этого штрафа уже создан.");
        entries[index] = entries[index] with { StampCreatedAt = createdAt };
    }

    public void CreateStamp(string fineNumber, string outputPath, DateTimeOffset createdAt)
    {
        var entry = entries.FirstOrDefault(x => x.FineNumber == fineNumber)
            ?? throw new ArgumentException("Штраф не найден.");
        if (!entry.CanStamp) throw new InvalidOperationException("Штамп для этого штрафа уже создан.");
        PdfStampExporter.Export(outputPath, entry, createdAt);
        RecordStamp(fineNumber, createdAt);
    }

    public void SaveProject(string path)
    {
        var project = new ProjectData(1, entries.Select(x => new ProjectEntry(x.Fine, x.SourcePath, x.Owner, x.IsPaid, x.StampCreatedAt, x.StampNumber)).ToArray(), new(owners));
        var temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $".{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(project, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public void OpenProject(string path)
    {
        ProjectData project;
        try
        {
            project = JsonSerializer.Deserialize<ProjectData>(File.ReadAllText(path))
                ?? throw new InvalidDataException("Файл проекта пуст.");
        }
        catch (JsonException error) { throw new InvalidDataException("Файл проекта повреждён.", error); }
        if (project.Version != 1 || project.Entries == null || project.Owners == null)
            throw new InvalidDataException("Неподдерживаемый формат проекта.");
        var loaded = new List<FineEntry>();
        var numbers = new HashSet<string>();
        foreach (var entry in project.Entries)
        {
            if (entry?.Fine == null || string.IsNullOrWhiteSpace(entry.Fine.FineNumber) ||
                string.IsNullOrWhiteSpace(entry.Fine.VehicleNumber) || entry.Fine.PageNumber < 1 ||
                string.IsNullOrWhiteSpace(entry.SourcePath) || !Path.IsPathFullyQualified(entry.SourcePath) ||
                entry.Owner == null || !numbers.Add(entry.Fine.FineNumber))
                throw new InvalidDataException("В проекте есть некорректные или повторные записи.");
            if (project.Owners.GetValueOrDefault(entry.Fine.VehicleNumber, "") != entry.Owner)
                throw new InvalidDataException("В проекте не совпадают назначения ФИО.");
            var fine = entry.Fine;
            // Старые проекты содержат только дату постановления. Восстанавливаем дату нарушения из оригинала.
            if (fine.ViolationDate == null && File.Exists(entry.SourcePath))
            {
                try
                {
                    var source = new PdfFineReader().Read(entry.SourcePath).FirstOrDefault(x => x.FineNumber == fine.FineNumber && x.VehicleNumber == fine.VehicleNumber);
                    if (source != null) fine = fine with { ViolationDate = source.ViolationDate };
                }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException) { }
            }
            loaded.Add(new FineEntry(fine, entry.SourcePath, entry.Owner, entry.IsPaid, entry.StampCreatedAt,
                stampNumbers.GetOrAssign(fine.FineNumber, entry.StampNumber)));
        }
        if (project.Owners.Any(x => string.IsNullOrWhiteSpace(x.Key) || x.Value == null))
            throw new InvalidDataException("В проекте некорректные ФИО.");
        // Заменяем состояние только после полной проверки файла.
        entries.Clear();
        entries.AddRange(loaded);
        owners.Clear();
        foreach (var pair in project.Owners) owners.Add(pair.Key, pair.Value);
    }

    private sealed record ProjectData(int Version, ProjectEntry[] Entries, Dictionary<string, string> Owners);
    private sealed record ProjectEntry(FineRecord Fine, string SourcePath, string Owner, bool IsPaid = false,
        DateTimeOffset? StampCreatedAt = null, string? StampNumber = null);
}

