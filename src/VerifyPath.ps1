$ErrorActionPreference='Stop'
Set-Location "$PSScriptRoot\.."
$root=Join-Path $pwd ('evidence\中文 测试目录-' + [guid]::NewGuid().ToString('N').Substring(0,6) + '\GalUnzipTools')
Copy-Item ../../bin-v1.3.0 $root -Recurse
$script=Join-Path $root Remove.ps1
$lines=Get-Content -LiteralPath $script
$lines=$lines -replace '^\$root=Join-Path .*GalUnzipTools$',('$root='''+$root+'''')
$lines | Set-Content -LiteralPath $script -Encoding utf8BOM
'keep' | Set-Content "$root\个人文件.txt"
'x' | & $env:ComSpec /d /c "$root\卸载.cmd"
if($LASTEXITCODE -or @(Get-ChildItem $root -Force).Count -ne 1 -or (Get-Content "$root\个人文件.txt") -ne 'keep'){throw 'cleanup'}
Remove-Item (Split-Path $root) -Recurse -Force
'Unicode and spaces, unrelated file preserved PASS'
