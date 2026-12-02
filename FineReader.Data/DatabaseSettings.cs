using Npgsql;
namespace FineReader.Data;
public sealed record DatabaseSettings(string Host="localhost", int Port=5432, string Database="finereader", string Username="finereader", bool RequireTls=false)
{
 public string ConnectionString(string password) => new NpgsqlConnectionStringBuilder
 {
  Host=Host, Port=Port, Database=Database, Username=Username, Password=password,
  SslMode=RequireTls ? SslMode.Require : SslMode.Prefer,
  Timeout=8, CommandTimeout=60, MaxPoolSize=10,
  ApplicationName=$"FineReader/{Environment.UserName}@{Environment.MachineName}"
 }.ConnectionString;
}
public sealed class DataConflictException() : Exception("Запись уже изменена другим сотрудником. Таблица обновлена; проверьте данные и повторите изменение.");
