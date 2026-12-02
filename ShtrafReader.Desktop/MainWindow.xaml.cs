using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using FineReader.Data;
using Microsoft.Win32;
using ShtrafReader;

namespace ShtrafReader.Desktop;
public partial class MainWindow : Window
{
 private PostgresFineStore? store;
 private IReadOnlyList<FineEntry> entries=[];
 private readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(5)};
 private bool busy,refreshing;
 private int revision;
 private string connectionLabel="База не подключена";
 public MainWindow()
 {
  InitializeComponent();
  Title="FineReader — общая база";
  timer.Tick+=async(_,_)=>await RefreshFromDatabase(false);
  Loaded+=async(_,_)=>
  {
   RefreshRows();
   var saved=ConnectionPreferences.Load();
   if(ConnectionPreferences.Exists)
   {
    try
    {
     SetBusy(true);
     var candidate=new PostgresFineStore(saved.Settings.ConnectionString(saved.Password));
     try {await candidate.VerifySchemaAsync();}
     catch {await candidate.DisposeAsync();throw;}
     store=candidate;SetConnectionLabel(saved.Settings);
    }
    catch(Exception error){Status.Text="Не удалось подключиться: "+error.Message;}
    finally{SetBusy(false);}
    if(store!=null)await RefreshFromDatabase(true);
   }
   if(store==null)await Connect();
   timer.Start();
  };
  Closing+=(_,e)=>{if(busy){e.Cancel=true;Status.Text="Дождитесь завершения операции с базой.";}};
  Closed+=async(_,_)=>{timer.Stop();if(store!=null)await store.DisposeAsync();};
 }
 private void SetConnectionLabel(DatabaseSettings settings)
 {
  connectionLabel=$"{settings.Host}:{settings.Port} / {settings.Database}";
  ConnectionStatus.Text=connectionLabel;
 }
 private async Task Connect()
 {
  if(busy)return;
  timer.Stop();
  var dialog=new DatabaseWindow{Owner=this};
  if(dialog.ShowDialog()==true && dialog.Store!=null && dialog.Settings!=null)
  {
   var previous=store;store=dialog.Store;revision++;entries=[];RefreshRows();
   if(previous!=null)await previous.DisposeAsync();
   SetConnectionLabel(dialog.Settings);
   await RefreshFromDatabase(true);
   Status.Text="Общая база подключена. Все изменения сохраняются автоматически.";
  }
  timer.Start();RefreshRows();
 }
 private async void ConnectClicked(object sender,RoutedEventArgs e)=>await Connect();
 private async void RefreshClicked(object sender,RoutedEventArgs e)=>await RefreshFromDatabase(true);
 private async Task RefreshFromDatabase(bool manual)
 {
  if(store==null||busy||refreshing||(!manual&&OwnerInput.IsKeyboardFocusWithin))return;
  var requestRevision=revision;var source=store;refreshing=true;
  if(manual)SetBusy(true);
  try
  {
   var loaded=await source.ReadAsync();
   if(source!=store||requestRevision!=revision||(!manual&&busy))return;
   entries=loaded;RefreshRows();ConnectionStatus.Text=connectionLabel;
   if(manual)Status.Text=$"Получено штрафов: {entries.Count}. Данные сохранены в общей базе.";
  }
  catch(Exception error)
  {
   if(source!=store)return;
   ConnectionStatus.Text="Нет связи с базой";
   if(manual)ShowError(error);
  }
  finally{refreshing=false;if(manual)SetBusy(false);}
 }
 private async void AddFiles(object sender,RoutedEventArgs e)
 {
  if(store==null)return;
  var dialog=new OpenFileDialog{Filter="Постановления PDF (*.pdf)|*.pdf",Multiselect=true,Title="Добавить PDF в общую базу"};
  if(dialog.ShowDialog(this)==true)await ImportFiles(dialog.FileNames);
 }
 private async void AddFolder(object sender,RoutedEventArgs e)
 {
  if(store==null)return;
  var dialog=new OpenFolderDialog{Title="Импортировать папку PDF в общую базу"};
  if(dialog.ShowDialog(this)!=true)return;
  try{await ImportFiles(Directory.GetFiles(dialog.FolderName).Where(p=>Path.GetExtension(p).Equals(".pdf",StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToArray());}
  catch(Exception error){ShowError(error);}
 }
 private void FilesDragOver(object sender,DragEventArgs e)
 {e.Effects=!busy&&store!=null&&e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;}
 private async void FilesDropped(object sender,DragEventArgs e)
 {if(!busy&&store!=null&&e.Data.GetData(DataFormats.FileDrop) is string[] files)await ImportFiles(files);}
 private async Task ImportFiles(string[] files)
 {
  if(busy||store==null)return;
  if(files.Length==0){Status.Text="В выбранной папке нет PDF.";return;}
  SetBusy(true);revision++;ErrorsPanel.Visibility=Visibility.Collapsed;
  Status.Text="Импортируем PDF и создаём штампы…";
  try
  {
   var progress=new Progress<(int Done,int Total)>(p=>Status.Text=$"Импорт и автоштамп: {p.Done} из {p.Total} PDF…");
   var result=await store.ImportAsync(files,progress);
   entries=await store.ReadAsync();RefreshRows();
   Status.Text=$"Добавлено со штампом: {result.Added}. Уже в базе: {result.Duplicates}. Ошибок: {result.Errors.Count}. Всё сохранено.";
   ErrorDetails.Text=string.Join(Environment.NewLine,result.Errors);
   ErrorsPanel.Header=$"Не удалось импортировать: {result.Errors.Count} — показать причины";
   ErrorsPanel.Visibility=result.Errors.Count>0?Visibility.Visible:Visibility.Collapsed;
   ErrorsPanel.IsExpanded=result.Errors.Count>0;
  }
  catch(Exception error){ShowError(error);}
  finally{SetBusy(false);}
 }
 private void SetBusy(bool value)
 {
  busy=value;
  ConnectionActions.IsEnabled=!value;
  Actions.IsEnabled=OwnerPanel.IsEnabled=Table.IsEnabled=Search.IsEnabled=!value&&store!=null;
  ExportButton.IsEnabled=!value&&entries.Count>0;
  Progress.Visibility=value?Visibility.Visible:Visibility.Collapsed;
 }
 private void RefreshRows()
 {
  var selected=(Table.SelectedItem as FineEntry)?.FineNumber;
  var query=Search.Text.Trim();
  var visible=entries.Where(x=>query.Length==0||$"{x.FineNumber} {x.VehicleNumber} {x.Owner} {x.FileName} {x.StampNumber}".Contains(query,StringComparison.OrdinalIgnoreCase)).ToArray();
  Table.ItemsSource=visible;Table.SelectedItem=visible.FirstOrDefault(x=>x.FineNumber==selected);
  Summary.Text=$"Штрафов: {entries.Count}      Машин: {entries.Select(x=>x.VehicleNumber).Distinct().Count()}      {entries.Sum(x=>x.Amount??0):N2} ₽";
  if(query.Length>0)Summary.Text+=$"   /   найдено {visible.Length}";
  EmptyState.Visibility=visible.Length==0?Visibility.Visible:Visibility.Collapsed;
  EmptyTitle.Text=store==null?"Подключите общую базу":entries.Count==0?"Добавьте PDF в базу":"Совпадений нет";
  EmptyHint.Text=store==null?"Нажмите «Подключение» справа вверху":entries.Count==0?"Штамп и следующий номер создадутся автоматически":"Измените поисковый запрос";
  if(!busy)SetBusy(false);
 }
 private void SearchChanged(object sender,TextChangedEventArgs e){if(Table!=null)RefreshRows();}
 private void SelectionChanged(object sender,SelectionChangedEventArgs e)
 {
  if(OwnerInput==null)return;
  var entry=Table.SelectedItem as FineEntry;
  SelectedVehicle.Text=entry?.VehicleNumber??"Выберите строку";OwnerInput.Text=entry?.Owner??"";
  OwnerInput.IsEnabled=ApplyButton.IsEnabled=entry!=null;
 }
 private async void ApplyOwner(object sender,RoutedEventArgs e)
 {
  if(busy||store==null||Table.SelectedItem is not FineEntry entry)return;
  var name=OwnerInput.Text;SetBusy(true);revision++;
  try{await store.AssignOwnerAsync(entry,name);entries=await store.ReadAsync();RefreshRows();Status.Text=$"ФИО для {entry.VehicleNumber} сохранено в общей базе.";}
  catch(Exception error){await RecoverAfterWrite(error);}
  finally{SetBusy(false);}
 }
 private async void PaidClicked(object sender,RoutedEventArgs e)
 {
  e.Handled=true;
  if(busy||store==null||sender is not CheckBox{DataContext:FineEntry entry} checkbox){RefreshRows();return;}
  var paid=checkbox.IsChecked==true;SetBusy(true);revision++;
  try{await store.SetPaidAsync(entry,paid);entries=await store.ReadAsync();RefreshRows();Status.Text=$"{entry.FineNumber}: {(paid?"оплачено":"не оплачено")}. Сохранено в общей базе.";}
  catch(Exception error){await RecoverAfterWrite(error);}
  finally{SetBusy(false);}
 }
 private async Task RecoverAfterWrite(Exception error)
 {
  try{if(store!=null)entries=await store.ReadAsync();}catch{ }
  RefreshRows();ShowError(error);
 }
 private async void Export(object sender,RoutedEventArgs e)
 {
  if(busy||entries.Count==0)return;
  var dialog=new SaveFileDialog{Filter="Книга Excel (*.xlsx)|*.xlsx",DefaultExt=".xlsx",AddExtension=true,FileName=$"Штрафы_{DateTime.Now:yyyy-MM-dd}.xlsx"};
  if(dialog.ShowDialog(this)!=true)return;
  SetBusy(true);
  try{if(store!=null)entries=await store.ReadAsync();var snapshot=entries.ToArray();await Task.Run(()=>ExcelExporter.Export(dialog.FileName,snapshot));Status.Text=$"Выгружено {snapshot.Length} штрафов: {dialog.FileName}";RefreshRows();}
  catch(Exception error){ShowError(error);}finally{SetBusy(false);}
 }
 private async void DownloadPdf(object sender,RoutedEventArgs e)
 {
  e.Handled=true;
  if(busy||store==null||sender is not Button{DataContext:FineEntry entry})return;
  var dialog=new SaveFileDialog{Filter="Документ PDF (*.pdf)|*.pdf",DefaultExt=".pdf",AddExtension=true,FileName=entry.StampNumber+".pdf",Title="Скачать PDF со штампом из базы"};
  if(dialog.ShowDialog(this)!=true)return;
  SetBusy(true);
  try{var bytes=await store.GetPdfAsync(entry.FineNumber,true);await File.WriteAllBytesAsync(dialog.FileName,bytes);Status.Text="PDF со штампом сохранён: "+dialog.FileName;}
  catch(Exception error){ShowError(error);}finally{SetBusy(false);}
 }
 private async void OpenPdf(object sender,MouseButtonEventArgs e)
 {
  for(var node=e.OriginalSource as DependencyObject;node!=null;node=System.Windows.Media.VisualTreeHelper.GetParent(node))if(node is CheckBox or Button)return;
  if(busy||store==null||Table.SelectedItem is not FineEntry entry||ItemsControl.ContainerFromElement(Table,e.OriginalSource as DependencyObject) is not DataGridRow)return;
  SetBusy(true);
  try
  {
   var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ShtrafReader","pdf-cache");Directory.CreateDirectory(folder);
   var path=Path.Combine(folder,entry.StampNumber+"-original.pdf");
   await File.WriteAllBytesAsync(path,await store.GetPdfAsync(entry.FineNumber,false));
   Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
  }
  catch(Exception error){ShowError(error);}finally{SetBusy(false);}
 }
 private void ShowError(Exception error)
 {
  Status.Text=error is DataConflictException?error.Message:"Операция не подтверждена базой. "+error.Message;
  MessageBox.Show(this,Status.Text,"FineReader",MessageBoxButton.OK,MessageBoxImage.Error);
 }
}
