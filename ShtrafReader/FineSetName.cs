namespace ShtrafReader;

public class FineSetName : IFineSetName
{
    public Dictionary<string, string> SetName(IReadOnlyList<FineRecord> fines)
    {
        Dictionary<string, string> nameCarFines = new Dictionary<string, string>();
        
        foreach (var fine in fines)
        {
            if (nameCarFines.ContainsKey(fine.VehicleNumber))
                continue;

            Console.Write($"Введите имя владельца {fine.VehicleNumber}: ");
            var name = Console.ReadLine();

            if (!string.IsNullOrWhiteSpace(name))
                nameCarFines.Add(fine.VehicleNumber, name.Trim());
        }
        return nameCarFines;
    }
}