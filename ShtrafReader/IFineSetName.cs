namespace ShtrafReader;

public interface IFineSetName
{
    public Dictionary<string,string> SetName(IReadOnlyList<FineRecord> fines);
}