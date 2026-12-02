param([string]$HostName='localhost',[int]$Port=5432,[string]$User='finereader',[string]$Database='finereader',[string]$PostgresBin='',[string]$OutputDirectory="$PSScriptRoot\backups")
$ErrorActionPreference='Stop'
if(!$PostgresBin){
 $command=Get-Command pg_dump.exe -ErrorAction SilentlyContinue
 if($command){$PostgresBin=Split-Path $command.Source}else{
  foreach($v in (Get-ChildItem 'C:\Program Files\PostgreSQL' -Directory | Sort-Object Name -Descending)){
   if(Test-Path (Join-Path $v.FullName 'bin\pg_dump.exe')){$PostgresBin=Join-Path $v.FullName 'bin';break}
  }
 }
}
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$target=Join-Path $OutputDirectory ($Database+'_'+(Get-Date -Format 'yyyyMMdd_HHmmss')+'.dump')
$secure=Read-Host 'Пароль PostgreSQL' -AsSecureString
$ptr=[Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
$previous=$env:PGPASSWORD
try{
 $env:PGPASSWORD=[Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr)
 & (Join-Path $PostgresBin 'pg_dump.exe') -h $HostName -p $Port -U $User -d $Database -Fc -f $target
 if($LASTEXITCODE -ne 0){throw 'Резервная копия не создана.'}
 Write-Host "Резервная копия: $target"
}finally{$env:PGPASSWORD=$previous;[Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr)}
