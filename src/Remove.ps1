$ErrorActionPreference='Stop'
$arp='Software\Microsoft\Windows\CurrentVersion\Uninstall\GalUnzipTools'
$language=[Microsoft.Win32.Registry]::GetValue("HKEY_CURRENT_USER\$arp",'LanguageMode','auto')
if(!$language -or $language -eq 'auto'){
 $language=[Microsoft.Win32.Registry]::GetValue('HKEY_CURRENT_USER\Software\7-Zip','Lang','')
 if(!$language){$language=[Globalization.CultureInfo]::CurrentUICulture.Name}
}
function Get-GutMessage($zh,$ja,$en){
 if($language -match '^zh([-_]|$)'){return $zh}
 if($language -match '^ja([-_]|$)'){return $ja}
 return $en
}
trap {Write-Host (Get-GutMessage '卸载失败' 'アンインストールに失敗しました' 'Uninstall failed') $_.Exception.Message; exit 1}
$root=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) GalUnzipTools
if($PSScriptRoot -ne $root -or !(Test-Path -LiteralPath "$root\GUT-001.marker")){throw (Get-GutMessage '安装位置无效' 'インストール先が無効です' 'Invalid installation')}
function Confirm-GutDirectory($dir){
 if((Get-Item -LiteralPath $dir -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw (Get-GutMessage '检测到链接' 'リンクが検出されました' 'Link detected')}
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
Write-Host (Get-GutMessage 'Gal Unzip Tools 卸载完成。' 'Gal Unzip Tools のアンインストールが完了しました。' 'Gal Unzip Tools uninstalled.')



