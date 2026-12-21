$ErrorActionPreference='Stop'
Set-Location "$PSScriptRoot\.."
$token=[guid]::NewGuid().ToString('N')
$work=(New-Item -Type Directory "../../R10-test-$token").FullName
$root="$work\GalUnzipTools"
$prefix="Software\GUTtest$token"
$cu=[Microsoft.Win32.Registry]::CurrentUser
function Convert-GutTestKeys($text){
 $text.Replace('Software\Classes\*\shell\GalUnzipTools.',"$prefix\Verb.").Replace('Software\Microsoft\Windows\CurrentVersion\Uninstall\GalUnzipTools',"$prefix\ARP")
}
if($cu.OpenSubKey($prefix)){throw 'collision'}
$cs="$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
try{
 foreach($ver in 'v1.1.0','v1.2.0','R10'){
  $dir=if($ver -eq 'R10'){'./src'}else{"../$ver/src"}
  foreach($unit in 'Language','Setup'){
   $source=Convert-GutTestKeys (Get-Content "$dir/$unit.cs" -Raw)
   $source.Replace('Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)',('@"'+$work+'"')) | Set-Content "$work\$unit.cs" -Encoding utf8BOM
  }
  & $cs /nologo /utf8output /codepage:65001 /optimize+ /platform:x64 /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "/resource:..\..\payload-$ver.zip,payload" "/out:$work\$ver.exe" "$work\Setup.cs" "$work\Language.cs"
  if($LASTEXITCODE){throw "compile $ver"}
 }
 foreach($ver in 'v1.1.0','v1.2.0','R10','R10'){
  & "$work\$ver.exe" /quiet
  if($LASTEXITCODE){throw "setup $ver"}
  $k=$cu.OpenSubKey("$prefix\ARP",$true)
  # Strictly 3 subkeys: ARP + Verb.01smart + Verb.02deep (NO extra context menu buttons!)
  if($cu.OpenSubKey($prefix).SubKeyCount -ne 3){throw "subkey count != 3 at $ver"}
  if($ver -eq 'v1.1.0'){
   $k.SetValue('LanguageMode','ja')
   '15' | Set-Content "$root\depth.txt" -Encoding ascii
  }elseif($ver -eq 'R10'){
   if($k.GetValue('DisplayVersion') -ne '1.3.0' -or $k.GetValue('DisplayName') -ne 'Gal Unzip Tools' -or (Get-Content "$root\depth.txt") -ne '15'){throw 'settings'}
   if($cu.OpenSubKey("$prefix\Verb.01smart").GetValue('MUIVerb') -ne 'スマート解凍' -or $cu.OpenSubKey("$prefix\Verb.02deep").GetValue('MUIVerb') -ne '再帰解凍'){throw 'menu'}
  }
  $k.Close()
  "$ver install PASS (exact 2 context verbs verified)"
 }
 $ps=Convert-GutTestKeys (Get-Content "$root\Remove.ps1" -Raw)
 $ps.Replace("Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) GalUnzipTools",("'"+$root+"'")) | Set-Content "$root\Remove.ps1" -Encoding utf8BOM
 'x' | & $env:ComSpec /d /c "$root\卸载.cmd"
 if($LASTEXITCODE -or (Test-Path $root) -or $cu.OpenSubKey($prefix).SubKeyCount){throw 'cleanup'}
 'Uninstall PASS'
}finally{
 try{$cu.DeleteSubKeyTree($prefix,$false)}catch{}
 Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
