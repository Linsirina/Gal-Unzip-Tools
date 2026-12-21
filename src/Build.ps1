$ErrorActionPreference='Stop'
Set-Location "$PSScriptRoot\.."
$base=(Resolve-Path ..\..\..).Path
$b="$base\Gal-Unzip-Tools\bin-v1.2.0"
$s="$base\7zip-smart-extract-plus\python-menu\sse"
$cs="$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if(!(Test-Path $b)){New-Item -Type Directory $b | Out-Null}
if(!(Test-Path "$b\jre")){
 Copy-Item "$s/runtime/*" "$b/jre" -Recurse
 Copy-Item "$s/release/*/ssefenc.jar","$s/release/*/License" $b -Recurse
 foreach($n in '7z.exe','7z.dll','License.txt'){Copy-Item "$base/7-Zip-Zstandard/$n" $b}
}
'10' | Set-Content "$b\depth.txt" -Encoding ascii
Copy-Item .\THIRD_PARTY_NOTICE.md $b -Force
Copy-Item .\src\卸载.cmd $b -Force
'v1.2.0' | Set-Content "$b\GUT-001.marker"
 & $cs /nologo /optimize+ /target:winexe /win32icon:.\src\7z.ico "/out:$b\Gut.exe" .\src\Gut.cs .\src\Volumes.cs .\src\Language.cs .\src\Version.cs
if($LASTEXITCODE){throw 'compile'}
& $cs /nologo /main:Test /out:Test.exe .\src\Gut.cs .\src\Volumes.cs .\src\Language.cs .\src\Version.cs .\src\Test.cs
if($LASTEXITCODE){throw 'test compile'}
$files=Get-ChildItem $b -File -Recurse | Where-Object {$_.Name -notin 'Remove.ps1','GUT-001.marker'} | ForEach-Object {$_.FullName.Substring($b.Length+1)}
$dirs=Get-ChildItem $b -Directory -Recurse | Sort-Object {$_.FullName.Length} -Descending | ForEach-Object {$_.FullName.Substring($b.Length+1)}
('$GutFiles=@('''+($files -join "','")+''')'),('$GutDirs=@('''+($dirs -join "','")+''')'),(Get-Content src/Remove.ps1 -Raw) | Set-Content "$b\Remove.ps1" -Encoding utf8BOM
Get-ChildItem $b -File -Recurse | ForEach-Object { (Get-FileHash -LiteralPath $_.FullName).Hash+'  '+$_.FullName.Substring($b.Length+1) } | Set-Content payload.sha256
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip="$base\Gal-Unzip-Tools\payload-v1.2.0.zip"
if(Test-Path $zip){[IO.File]::Delete($zip)}
[IO.Compression.ZipFile]::CreateFromDirectory($b,$zip)
& $cs /nologo /optimize+ /target:winexe /win32icon:.\src\7z.ico /platform:x64 /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "/resource:$zip,payload" /out:Gal-Unzip-Tools-v1.2.0-win-x64-Setup.exe .\src\Setup.cs .\src\Language.cs .\src\Version.cs
if($LASTEXITCODE){throw 'setup compile'}















