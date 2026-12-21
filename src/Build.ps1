$ErrorActionPreference='Stop'
Set-Location "$PSScriptRoot\.."
$base=(Resolve-Path ..\..\..).Path
$b="$base\Gal-Unzip-Tools\bin-v1.3.0"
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
'R10' | Set-Content "$b\GUT-001.marker"

$coreSources=@(
 '.\src\Gut.cs',
 '.\src\Dialogs.cs',
 '.\src\Volumes.cs',
 '.\src\LongPath.cs',
 '.\src\ZipEncoding.cs',
 '.\src\Language.cs',
 '.\src\Version.cs'
)

& $cs /nologo /utf8output /codepage:65001 /optimize+ /platform:x64 /target:winexe /win32icon:.\src\7z.ico /win32manifest:.\src\Gut.manifest "/out:$b\Gut.exe" @coreSources
if($LASTEXITCODE){throw 'compile Gut.exe failed'}

& $cs /nologo /utf8output /codepage:65001 /platform:x64 /main:Test /out:Test.exe @coreSources .\src\Test.cs
if($LASTEXITCODE){throw 'compile Test.exe failed'}

& $cs /nologo /utf8output /codepage:65001 /platform:x64 /main:VerifyR10 /out:VerifyR10.exe @coreSources .\src\VerifyR10.cs
if($LASTEXITCODE){throw 'compile VerifyR10.exe failed'}

$files=Get-ChildItem $b -File -Recurse | Where-Object {$_.Name -notin 'Remove.ps1','GUT-001.marker'} | ForEach-Object {$_.FullName.Substring($b.Length+1)}
$dirs=Get-ChildItem $b -Directory -Recurse | Sort-Object {$_.FullName.Length} -Descending | ForEach-Object {$_.FullName.Substring($b.Length+1)}
('$GutFiles=@('''+($files -join "','")+''')'),('$GutDirs=@('''+($dirs -join "','")+''')'),(Get-Content src/Remove.ps1 -Raw) | Set-Content "$b\Remove.ps1" -Encoding utf8BOM
Get-ChildItem $b -File -Recurse | ForEach-Object { (Get-FileHash -LiteralPath $_.FullName).Hash+'  '+$_.FullName.Substring($b.Length+1) } | Set-Content payload.sha256

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip="$base\Gal-Unzip-Tools\payload-v1.3.0.zip"
if(Test-Path $zip){[IO.File]::Delete($zip)}
[IO.Compression.ZipFile]::CreateFromDirectory($b,$zip)

& $cs /nologo /utf8output /codepage:65001 /optimize+ /target:winexe /win32icon:.\src\7z.ico /platform:x64 /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "/resource:$zip,payload" /out:Gal-Unzip-Tools-v1.3.0-Setup.exe .\src\Setup.cs .\src\Language.cs .\src\Version.cs
if($LASTEXITCODE){throw 'compile Setup.exe failed'}
Write-Host "Build R10 succeeded: $b\Gut.exe, Test.exe, Gal-Unzip-Tools-v1.3.0-Setup.exe"
