param(
 [string]$HostName='localhost', [int]$Port=5432,
 [string]$AdminUser='postgres', [string]$Database='finereader', [string]$OperatorUser='finereader',
 [string]$PostgresBin=''
)
$ErrorActionPreference='Stop'
if($Database -notmatch '^[a-zA-Z][a-zA-Z0-9_]{0,62}$' -or $OperatorUser -notmatch '^[a-zA-Z][a-zA-Z0-9_]{0,62}$'){throw 'Используйте латинские буквы, цифры и _ в именах базы и пользователя.'}
if(!$PostgresBin){
 $found=Get-Command psql.exe -ErrorAction SilentlyContinue
 if($found){$PostgresBin=Split-Path $found.Source}else{
  $versions=Get-ChildItem 'C:\Program Files\PostgreSQL' -Directory -ErrorAction SilentlyContinue | Sort-Object Name -Descending
  foreach($v in $versions){if(Test-Path (Join-Path $v.FullName 'bin\psql.exe')){$PostgresBin=Join-Path $v.FullName 'bin';break}}
 }
}
$Database=$Database.ToLowerInvariant();$OperatorUser=$OperatorUser.ToLowerInvariant()
$psql=Join-Path $PostgresBin 'psql.exe';$createdb=Join-Path $PostgresBin 'createdb.exe'
if(!(Test-Path $psql)){throw 'Не найден PostgreSQL. Установите PostgreSQL на сервер и повторите запуск.'}
function Read-PlainPassword([string]$Prompt){
 $secure=Read-Host $Prompt -AsSecureString
 $ptr=[Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
 try{return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr)}finally{[Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr)}
}
$previousPassword=$env:PGPASSWORD;$previousEncoding=$env:PGCLIENTENCODING
try{
 $env:PGPASSWORD=Read-PlainPassword "Пароль администратора PostgreSQL ($AdminUser)"
 $env:PGCLIENTENCODING='UTF8'
 $exists=& $psql -X -h $HostName -p $Port -U $AdminUser -d postgres -At -v ON_ERROR_STOP=1 -c "SELECT 1 FROM pg_database WHERE datname='$Database'"
 if($LASTEXITCODE -ne 0){throw 'Не удалось подключиться к PostgreSQL.'}
 if($exists -ne '1'){
  & $createdb -h $HostName -p $Port -U $AdminUser --encoding=UTF8 $Database
  if($LASTEXITCODE -ne 0){throw 'Не удалось создать базу.'}
 }
 & $psql -X -h $HostName -p $Port -U $AdminUser -d $Database -v ON_ERROR_STOP=1 -f (Join-Path $PSScriptRoot 'schema.sql')
 if($LASTEXITCODE -ne 0){throw 'Не удалось подготовить таблицы.'}
 $roleExists=& $psql -X -h $HostName -p $Port -U $AdminUser -d $Database -At -v ON_ERROR_STOP=1 -c "SELECT 1 FROM pg_roles WHERE rolname='$OperatorUser'"
 if($roleExists -ne '1'){
  $operatorPassword=Read-PlainPassword "Новый пароль для сотрудника $OperatorUser"
  if([string]::IsNullOrWhiteSpace($operatorPassword)){throw 'Пароль не должен быть пустым.'}
  $escapedPassword=$operatorPassword.Replace("'","''")
  $sql="CREATE ROLE $OperatorUser LOGIN PASSWORD '$escapedPassword'; GRANT finereader_operator TO $OperatorUser;"
 }else{
  Write-Host 'Учётная запись уже существует; её пароль не изменён.'
  $sql="GRANT finereader_operator TO $OperatorUser;"
 }
 $sql | & $psql -X -h $HostName -p $Port -U $AdminUser -d $Database -v ON_ERROR_STOP=1
 if($LASTEXITCODE -ne 0){throw 'Не удалось выдать права сотруднику.'}
 Write-Host "Готово. Сервер: $HostName; порт: $Port; база: $Database; пользователь: $OperatorUser"
 Write-Host 'В FineReader нажмите «Подключение» и введите эти параметры.'
}finally{
 $env:PGPASSWORD=$previousPassword;$env:PGCLIENTENCODING=$previousEncoding
 $operatorPassword=$null;$escapedPassword=$null;$sql=$null
}

