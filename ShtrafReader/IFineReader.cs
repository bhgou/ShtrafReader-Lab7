namespace ShtrafReader;

public interface IFineReader
{
    /// <summary>Возвращает записи в порядке документа. Номера страниц начинаются с единицы.</summary>
    IReadOnlyList<FineRecord> Read(string filePath);
}
