$ErrorActionPreference='Stop'
Set-Location "$PSScriptRoot\.."
$base=(Resolve-Path ..\..\..).Path
$b="$base\Gal-Unzip-Tools\bin-R04"
$s="$base\7zip-smart-extract-plus\python-menu\sse"
$cs="$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if(!(Test-Path $b)){New-Item -Type Directory $b | Out-Null}
if(!(Test-Path "$b\jre")){
 Copy-Item "$s/runtime/*" "$b/jre" -Recurse
 Copy-Item "$s/release/*/ssefenc.jar","$s/release/*/License" $b -Recurse
 foreach($n in '7z.exe','7z.dll','License.txt'){Copy-Item "$base/7-Zip-Zstandard/$n" $b}
}
'10' | Set-Content "$b\depth.txt" -Encoding ascii
Copy-Item .\src\卸载.cmd $b -Force
'R04' | Set-Content "$b\GUT-001.marker"
$previous="$base\Gal-Unzip-Tools\bin-R01\Gut.exe"
if((Test-Path $previous) -and (Get-FileHash $previous).Hash -eq '630F3E6819F1C13433EB9EAC335EE6406627696899360A463A8BC56C9040F56F' -and (Get-FileHash src/Gut.cs).Hash -eq (Get-FileHash ../GUT-001-R01/src/Gut.cs).Hash){
 Copy-Item $previous "$b\Gut.exe" -Force
}else{
 & $cs /nologo /target:winexe "/out:$b\Gut.exe" .\src\Gut.cs
if($LASTEXITCODE){throw 'compile'}
}
& $cs /nologo /main:Test /out:Test.exe .\src\Gut.cs .\src\Test.cs
if($LASTEXITCODE){throw 'test compile'}
$files=Get-ChildItem $b -File -Recurse | Where-Object {$_.Name -notin 'Remove.ps1','GUT-001.marker'} | ForEach-Object {$_.FullName.Substring($b.Length+1)}
$dirs=Get-ChildItem $b -Directory -Recurse | Sort-Object {$_.FullName.Length} -Descending | ForEach-Object {$_.FullName.Substring($b.Length+1)}
('$GutFiles=@('''+($files -join "','")+''')'),('$GutDirs=@('''+($dirs -join "','")+''')'),(Get-Content src/Remove.ps1 -Raw) | Set-Content "$b\Remove.ps1" -Encoding utf8BOM
Get-ChildItem $b -File -Recurse | ForEach-Object { (Get-FileHash -LiteralPath $_.FullName).Hash+'  '+$_.FullName.Substring($b.Length+1) } | Set-Content payload.sha256
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip="$base\Gal-Unzip-Tools\payload-R04.zip"
if(Test-Path $zip){[IO.File]::Delete($zip)}
[IO.Compression.ZipFile]::CreateFromDirectory($b,$zip)
& $cs /nologo /target:winexe /platform:x64 /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "/resource:$zip,payload" /out:GUT-001-R04-Setup.exe .\src\Setup.cs
if($LASTEXITCODE){throw 'setup compile'}







