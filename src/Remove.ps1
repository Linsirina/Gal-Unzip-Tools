$ErrorActionPreference='Stop'
$root=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) GalUnzipTools
if($PSScriptRoot -ne $root -or !(Test-Path -LiteralPath "$root\GUT-001.marker")){throw 'Invalid installation'}
function Confirm-GutDirectory($dir){
 if((Get-Item -LiteralPath $dir -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Link detected'}
 foreach($sub in [IO.Directory]::GetDirectories($dir)){Confirm-GutDirectory $sub}
}
Confirm-GutDirectory $root
foreach($mode in 'smart','deep','menu','01smart','02deep'){
 $key="Software\Classes\*\shell\GalUnzipTools.$mode"
 if([Microsoft.Win32.Registry]::GetValue("HKEY_CURRENT_USER\$key",'GUT','') -eq $root){[Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree($key,$false)}
}
$arp='Software\Microsoft\Windows\CurrentVersion\Uninstall\GalUnzipTools'
foreach($name in $GutFiles){
 $path=Join-Path $root $name
 if([IO.File]::Exists($path)){[IO.File]::Delete($path)}
}
foreach($dir in $GutDirs){
 $path=Join-Path $root $dir
 if([IO.Directory]::Exists($path) -and ![IO.Directory]::GetFileSystemEntries($path).Length){[IO.Directory]::Delete($path)}
}
[IO.File]::Delete("$root\GUT-001.marker")
[IO.File]::Delete("$root\Remove.ps1")
if(![IO.Directory]::GetFileSystemEntries($root).Length){[IO.Directory]::Delete($root)}
if([Microsoft.Win32.Registry]::GetValue("HKEY_CURRENT_USER\$arp",'InstallLocation','') -eq $root){[Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree($arp,$false)}
Write-Host "Gal Unzip Tools 卸载完成。保留其他文件。"


