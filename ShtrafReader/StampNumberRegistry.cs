using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Globalization;

namespace ShtrafReader;

internal sealed class StampNumberRegistry(string path)
{
    public string GetOrAssign(string fineNumber, string? preferred = null)
    {
        var fullPath = Path.GetFullPath(path);
        var mutexName = "ShtrafReaderStamps_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fullPath.ToUpperInvariant())));
        using var mutex = new Mutex(false, mutexName);
        var acquired = false;
        try
        {
            try { acquired = mutex.WaitOne(TimeSpan.FromSeconds(10)); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new IOException("Реестр номеров штампов занят. Повторите действие.");
            var numbers = File.Exists(fullPath)
                ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(fullPath))
                    ?? throw new InvalidDataException("Реестр номеров штампов повреждён.")
                : new Dictionary<string, string>();
            if (numbers.Values.Any(x => !Valid(x)) || numbers.Values.Distinct().Count() != numbers.Count)
                throw new InvalidDataException("Реестр содержит некорректные номера штампов.");
            string number;
            if (!string.IsNullOrEmpty(preferred))
            {
                if (!Valid(preferred)) throw new InvalidDataException("Некорректный номер штампа в проекте.");
                if (numbers.Any(x => x.Key != fineNumber && x.Value == preferred))
                    throw new InvalidDataException($"Номер штампа {preferred} уже присвоен другому штрафу.");
                number = preferred;
            }
            else if (numbers.TryGetValue(fineNumber, out var existing)) return existing;
            else
            {
                do
                {
                    var value = (long)RandomNumberGenerator.GetInt32(100_000) * 1_000_000 + RandomNumberGenerator.GetInt32(1_000_000);
                    number = "ШТ" + value.ToString("D11", CultureInfo.InvariantCulture);
                } while (numbers.ContainsValue(number));
            }
            if (numbers.GetValueOrDefault(fineNumber) == number) return number;
            numbers[fineNumber] = number;
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            var temp = fullPath + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(numbers, new JsonSerializerOptions { WriteIndented = true }));
                File.Move(temp, fullPath, true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            return number;
        }
        finally { if (acquired) mutex.ReleaseMutex(); }
    }
    private static bool Valid(string? value) => value != null && Regex.IsMatch(value, @"^ШТ[0-9]{11}$");
}
