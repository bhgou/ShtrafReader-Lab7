using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FineReader.Data;

namespace ShtrafReader.Desktop;
internal sealed record SavedConnection(DatabaseSettings Settings,string? EncryptedPassword);
internal static class ConnectionPreferences
{
 private static string FilePath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ShtrafReader","database.json");
 public static bool Exists=>File.Exists(FilePath);
 public static (DatabaseSettings Settings,string Password,bool Remember) Load()
 {
  if(!File.Exists(FilePath)) return (new DatabaseSettings(),"",false);
  try
  {
   var saved=JsonSerializer.Deserialize<SavedConnection>(File.ReadAllText(FilePath));
   if(saved==null)return(new DatabaseSettings(),"",false);
   string password="";
   if(saved.EncryptedPassword!=null) password=Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(saved.EncryptedPassword),null,DataProtectionScope.CurrentUser));
   return(saved.Settings,password,saved.EncryptedPassword!=null);
  }
  catch(Exception e) when(e is IOException or JsonException or CryptographicException or FormatException)
  {return(new DatabaseSettings(),"",false);}
 }
 public static void Save(DatabaseSettings settings,string password,bool remember)
 {
  var secret=remember?Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(password),null,DataProtectionScope.CurrentUser)):null;
  Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
  File.WriteAllText(FilePath,JsonSerializer.Serialize(new SavedConnection(settings,secret),new JsonSerializerOptions{WriteIndented=true}));
 }
}

