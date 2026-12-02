using System.Globalization;
using System.Security.Cryptography;
using Npgsql;
using NpgsqlTypes;
using ShtrafReader;

namespace FineReader.Data;

public sealed class PostgresFineStore : IAsyncDisposable
{
 private readonly NpgsqlDataSource data;
 public const int MaximumPdfBytes=30*1024*1024;
 public PostgresFineStore(string connectionString) => data=NpgsqlDataSource.Create(connectionString);
 public async Task InitializeSchemaAsync()
 {
  using var stream=typeof(PostgresFineStore).Assembly.GetManifestResourceStream("FineReader.Schema.sql")!;
  using var reader=new StreamReader(stream);
  await using var cmd=data.CreateCommand(await reader.ReadToEndAsync());
  await cmd.ExecuteNonQueryAsync();
 }
 public async Task VerifySchemaAsync()
 {
  await using var cmd=data.CreateCommand("SELECT version FROM finereader.schema_version WHERE id=1");
  if(Convert.ToInt32(await cmd.ExecuteScalarAsync())!=1) throw new InvalidDataException("Неподдерживаемая версия базы FineReader.");
 }
 public async Task<IReadOnlyList<FineEntry>> ReadAsync()
 {
  await using var cmd=data.CreateCommand("""
   SELECT f.fine_number,f.vehicle_number,f.page_number,f.resolution_date,f.amount,f.violation_date,
    d.file_name,v.owner,f.is_paid,f.stamp_created_at,f.stamp_number,f.version,v.version
   FROM finereader.fines f JOIN finereader.documents d ON d.id=f.document_id
    JOIN finereader.vehicles v ON v.number=f.vehicle_number ORDER BY f.stamp_number
   """);
  await using var r=await cmd.ExecuteReaderAsync();
  var entries=new List<FineEntry>();
  while(await r.ReadAsync())
   entries.Add(new FineEntry(new FineRecord(r.GetString(0),r.GetString(1),r.GetInt32(2),r.IsDBNull(3)?null:r.GetFieldValue<DateOnly>(3),r.GetDecimal(4),r.GetFieldValue<DateOnly>(5)),
    r.GetString(6),r.GetString(7),r.GetBoolean(8),new DateTimeOffset(r.GetDateTime(9)),FormatStamp(r.GetInt64(10)),r.GetInt64(11),r.GetInt64(12)));
  return entries;
 }
 public static string FormatStamp(long number)=>"ШТ"+number.ToString("D11",CultureInfo.InvariantCulture);
 public async Task<ImportResult> ImportAsync(IEnumerable<string> paths, IProgress<(int Done,int Total)>? progress=null)
 {
  var files=paths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
  var added=0;var duplicates=0;var errors=new List<string>();
  for(var i=0;i<files.Length;i++)
  {
   var path=files[i];
   var temp=Path.Combine(Path.GetTempPath(),"FineReader-import-"+Guid.NewGuid().ToString("N"));
   try
   {
    if(!Path.GetExtension(path).Equals(".pdf",StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Поддерживаются только PDF.");
    if(new FileInfo(path).Length>MaximumPdfBytes) throw new InvalidDataException("PDF превышает 30 МБ.");
    var bytes=await File.ReadAllBytesAsync(path);
    if(bytes.Length>MaximumPdfBytes) throw new InvalidDataException("PDF превышает 30 МБ.");
    Directory.CreateDirectory(temp);
    var snapshot=Path.Combine(temp,"original.pdf");
    await File.WriteAllBytesAsync(snapshot,bytes);
    var fines=await Task.Run(()=>new PdfFineReader().Read(snapshot));
    if(fines.Count==0) throw new InvalidDataException("Не найдены постановления. Нужен PDF с текстовым слоем.");
    foreach(var fine in fines)
    {
     try
     {
      var inserted=await InsertAsync(fine,Path.GetFileName(path),snapshot,bytes,Path.Combine(temp,"stamped.pdf"));
      if(inserted) added++; else duplicates++;
     }
     catch(Exception error) when(error is IOException or InvalidDataException or ArgumentException)
     {errors.Add($"{Path.GetFileName(path)} ({fine.FineNumber}): {error.Message}");}
    }
   }
   catch(Exception error) when(error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
   {errors.Add($"{Path.GetFileName(path)}: {error.Message}");}
   finally {if(Directory.Exists(temp)) Directory.Delete(temp,true);}
   progress?.Report((i+1,files.Length));
  }
  return new ImportResult(added,duplicates,errors);
 }
 private async Task<bool> InsertAsync(FineRecord fine,string name,string path,byte[] original,string stampedPath)
 {
  if(fine.Amount==null || fine.ViolationDate==null) throw new InvalidDataException("Не распознаны дата нарушения или сумма.");
  await using var connection=await data.OpenConnectionAsync();
  await using var tx=await connection.BeginTransactionAsync();
  // Транзакционный счётчик: при ошибке PDF номер тоже откатывается. Импорты сериализуются только на время создания одного штампа.
  await using var counter=new NpgsqlCommand("SELECT last_number FROM finereader.counter WHERE id=1 FOR UPDATE",connection,tx);
  var last=Convert.ToInt64(await counter.ExecuteScalarAsync());
  await using(var existing=new NpgsqlCommand("SELECT vehicle_number,violation_date,resolution_date,amount,page_number FROM finereader.fines WHERE fine_number=$1",connection,tx))
  {
   existing.Parameters.AddWithValue(fine.FineNumber);
   await using var r=await existing.ExecuteReaderAsync();
   if(await r.ReadAsync())
   {
    var same=r.GetString(0)==fine.VehicleNumber && r.GetFieldValue<DateOnly>(1)==fine.ViolationDate &&
     (r.IsDBNull(2)?(DateOnly?)null:r.GetFieldValue<DateOnly>(2))==fine.ResolutionDate && r.GetDecimal(3)==fine.Amount && r.GetInt32(4)==fine.PageNumber;
    if(!same) throw new InvalidDataException("Постановление уже есть в базе с другими данными.");
    return false;
   }
  }
  if(last>=99999999999) throw new InvalidDataException("Исчерпан диапазон номеров штампов.");
  var number=last+1;
  await using var clock=new NpgsqlCommand("SELECT clock_timestamp()",connection,tx);
  var utc=new DateTimeOffset((DateTime)(await clock.ExecuteScalarAsync())!);
  var local=TimeZoneInfo.ConvertTime(utc,TimeZoneInfo.FindSystemTimeZoneById("Europe/Samara"));
  await Task.Run(()=>PdfStampExporter.Export(stampedPath,new FineEntry(fine,path,StampNumber:FormatStamp(number)),local));
  var stamped=await File.ReadAllBytesAsync(stampedPath);
  await using(var vehicle=new NpgsqlCommand("INSERT INTO finereader.vehicles(number) VALUES($1) ON CONFLICT DO NOTHING",connection,tx))
  {vehicle.Parameters.AddWithValue(fine.VehicleNumber);await vehicle.ExecuteNonQueryAsync();}
  var hash=Convert.ToHexString(SHA256.HashData(original));
  await using(var doc=new NpgsqlCommand("INSERT INTO finereader.documents(sha256,file_name,original_pdf) VALUES($1,$2,$3) ON CONFLICT DO NOTHING",connection,tx))
  {doc.Parameters.AddWithValue(hash);doc.Parameters.AddWithValue(name);doc.Parameters.AddWithValue(original);await doc.ExecuteNonQueryAsync();}
  await using var insert=new NpgsqlCommand("""
   INSERT INTO finereader.fines(fine_number,vehicle_number,document_id,page_number,violation_date,resolution_date,amount,stamp_number,stamp_created_at,stamped_pdf)
   VALUES($1,$2,(SELECT id FROM finereader.documents WHERE sha256=$3),$4,$5,$6,$7,$8,$9,$10)
   """,connection,tx);
  insert.Parameters.AddWithValue(fine.FineNumber);insert.Parameters.AddWithValue(fine.VehicleNumber);insert.Parameters.AddWithValue(hash);
  insert.Parameters.AddWithValue(fine.PageNumber);insert.Parameters.AddWithValue(fine.ViolationDate.Value);
  insert.Parameters.Add(new NpgsqlParameter{NpgsqlDbType=NpgsqlDbType.Date,Value=(object?)fine.ResolutionDate??DBNull.Value});
  insert.Parameters.AddWithValue(fine.Amount.Value);insert.Parameters.AddWithValue(number);insert.Parameters.AddWithValue(utc);insert.Parameters.AddWithValue(stamped);
  await insert.ExecuteNonQueryAsync();
  await using var update=new NpgsqlCommand("UPDATE finereader.counter SET last_number=$1 WHERE id=1",connection,tx);
  update.Parameters.AddWithValue(number);await update.ExecuteNonQueryAsync();
  await tx.CommitAsync();
  return true;
 }
 public async Task SetPaidAsync(FineEntry entry,bool paid)
 {
  await using var cmd=data.CreateCommand("UPDATE finereader.fines SET is_paid=$1,version=version+1,updated_at=clock_timestamp() WHERE fine_number=$2 AND version=$3");
  cmd.Parameters.AddWithValue(paid);cmd.Parameters.AddWithValue(entry.FineNumber);cmd.Parameters.AddWithValue(entry.Version);
  if(await cmd.ExecuteNonQueryAsync()!=1) throw new DataConflictException();
 }
 public async Task AssignOwnerAsync(FineEntry entry,string owner)
 {
  await using var cmd=data.CreateCommand("UPDATE finereader.vehicles SET owner=$1,version=version+1,updated_at=clock_timestamp() WHERE number=$2 AND version=$3");
  cmd.Parameters.AddWithValue(owner.Trim());cmd.Parameters.AddWithValue(entry.VehicleNumber);cmd.Parameters.AddWithValue(entry.OwnerVersion);
  if(await cmd.ExecuteNonQueryAsync()!=1) throw new DataConflictException();
 }
 public async Task<byte[]> GetPdfAsync(string fineNumber,bool stamped)
 {
  var sql=stamped?"SELECT stamped_pdf FROM finereader.fines WHERE fine_number=$1":
   "SELECT d.original_pdf FROM finereader.fines f JOIN finereader.documents d ON d.id=f.document_id WHERE f.fine_number=$1";
  await using var cmd=data.CreateCommand(sql);cmd.Parameters.AddWithValue(fineNumber);
  return (byte[]?)await cmd.ExecuteScalarAsync()??throw new InvalidDataException("PDF не найден в базе.");
 }
 public ValueTask DisposeAsync()=>data.DisposeAsync();
}
