namespace ShtrafReader;

public sealed record FineRecord(string FineNumber, string VehicleNumber, int PageNumber,
    DateOnly? ResolutionDate = null, decimal? Amount = null, DateOnly? ViolationDate = null);
