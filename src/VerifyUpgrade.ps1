$ErrorActionPreference='Stop'
Set-Location "$PSScriptRoot\.."
$token=[guid]::NewGuid().ToString('N')
$work=(New-Item -Type Directory "../../v1.2.0-test-$token").FullName
$root="$work\GalUnzipTools"
$prefix="Software\GUTtest$token"
$cu=[Microsoft.Win32.Registry]::CurrentUser
function Convert-GutTestKeys($text){
 $text.Replace('Software\Classes\*\shell\GalUnzipTools.',"$prefix\Verb.").Replace('Software\Microsoft\Windows\CurrentVersion\Uninstall\GalUnzipTools',"$prefix\ARP")
}
if($cu.OpenSubKey($prefix)){throw 'collision'}
$cs="$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
foreach($ver in 'v1.1.0','v1.2.0'){
 $dir=if($ver -eq 'v1.1.0'){'../v1.1.0/src'}else{'./src'}
 foreach($unit in 'Language','Setup'){
  $source=Convert-GutTestKeys (Get-Content "$dir/$unit.cs" -Raw)
  $source.Replace('Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)',('@"'+$work+'"')) | Set-Content "$work\$unit.cs" -Encoding utf8BOM
 }
 & $cs /nologo /optimize+ /platform:x64 /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "/resource:..\..\payload-$ver.zip,payload" "/out:$work\$ver.exe" "$work\Setup.cs" "$work\Language.cs"
 if($LASTEXITCODE){throw 'compile'}
}
foreach($ver in 'v1.1.0','v1.2.0','v1.2.0'){
 & "$work\$ver.exe" /quiet
 if($LASTEXITCODE){throw 'setup'}
 $k=$cu.OpenSubKey("$prefix\ARP",$true)
 if($cu.OpenSubKey($prefix).SubKeyCount -ne 3){throw 'count'}
 if($ver -eq 'v1.1.0'){
  $k.SetValue('LanguageMode','ja')
  '15' | Set-Content "$root\depth.txt" -Encoding ascii
 }else{
  if($k.GetValue('DisplayVersion') -ne '1.2.0' -or $k.GetValue('DisplayName') -ne 'Gal Unzip Tools' -or (Get-Content "$root\depth.txt") -ne '15'){throw 'settings'}
  if($cu.OpenSubKey("$prefix\Verb.01smart").GetValue('MUIVerb') -ne 'スマート解凍' -or $cu.OpenSubKey("$prefix\Verb.02deep").GetValue('MUIVerb') -ne '再帰解凍'){throw 'menu'}
 }
 $k.Close()
 "$ver install PASS"
}
$ps=Convert-GutTestKeys (Get-Content "$root\Remove.ps1" -Raw)
$ps.Replace("Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) GalUnzipTools",("'"+$root+"'")) | Set-Content "$root\Remove.ps1" -Encoding utf8BOM
'x' | & $env:ComSpec /d /c "$root\卸载.cmd"
if($LASTEXITCODE -or (Test-Path $root) -or $cu.OpenSubKey($prefix).SubKeyCount){throw 'cleanup'}
$cu.DeleteSubKey($prefix)
'Uninstall PASS'


