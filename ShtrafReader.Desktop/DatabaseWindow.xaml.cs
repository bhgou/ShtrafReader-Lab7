using System.Windows;
using FineReader.Data;
using Npgsql;
namespace ShtrafReader.Desktop;
public partial class DatabaseWindow : Window
{
 public PostgresFineStore? Store {get;private set;}
 public DatabaseSettings? Settings {get;private set;}
 public DatabaseWindow()
 {
  InitializeComponent();
  var saved=ConnectionPreferences.Load();
  Server.Text=saved.Settings.Host;Port.Text=saved.Settings.Port.ToString();Database.Text=saved.Settings.Database;Username.Text=saved.Settings.Username;
  Password.Password=saved.Password;Remember.IsChecked=saved.Remember;Tls.IsChecked=saved.Settings.RequireTls;
 }
 private async void ConnectClicked(object sender,RoutedEventArgs e)
 {
  if(!int.TryParse(Port.Text,out var port)||port is <1 or >65535||string.IsNullOrWhiteSpace(Server.Text)||string.IsNullOrWhiteSpace(Database.Text)||string.IsNullOrWhiteSpace(Username.Text))
  {Message.Text="Заполните сервер, базу, пользователя и корректный порт.";return;}
  Fields.IsEnabled=ConnectButton.IsEnabled=false;Message.Text="Подключаемся…";
  PostgresFineStore? candidate=null;
  try
  {
   var settings=new DatabaseSettings(Server.Text.Trim(),port,Database.Text.Trim(),Username.Text.Trim(),Tls.IsChecked==true);
   candidate=new PostgresFineStore(settings.ConnectionString(Password.Password));
   await candidate.VerifySchemaAsync();
   ConnectionPreferences.Save(settings,Password.Password,Remember.IsChecked==true);
   Store=candidate;Settings=settings;DialogResult=true;
  }
  catch(Exception error)
  {
   if(candidate!=null)await candidate.DisposeAsync();
   Message.Text=error is PostgresException {SqlState:"42P01" or "3F000"}?"База ещё не подготовлена. Администратору нужно выполнить schema.sql.":error.Message;
  }
  finally{Fields.IsEnabled=ConnectButton.IsEnabled=true;}
 }
}
