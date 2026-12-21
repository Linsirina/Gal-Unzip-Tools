param([string]$Fixtures=(Join-Path $PSScriptRoot '../../../volumes-R08'))
$ErrorActionPreference='Stop'
$Fixtures=(Resolve-Path $Fixtures).Path
$bin=(Resolve-Path "$PSScriptRoot/../../../bin-v1.3.0").Path
$z="$bin\7z.exe"
$work=(New-Item -ItemType Directory "$Fixtures/R10-测试 日文 $([guid]::NewGuid().ToString('N').Substring(0,6))").FullName
$flags=[Reflection.BindingFlags]'Static,NonPublic'
$t=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$bin\Gut.exe")).GetType('Gut')
$t.GetField('home',$flags).SetValue($null,$bin)
$errors=$t.GetField('errors',$flags).GetValue($null)
function Expand-Case([string]$path,[bool]$deep){
 $t.GetMethod('Extract',$flags).Invoke($null,@($path,$deep,[int]1))
}
function Assert-Case($test,$label){
 if(!$test){throw "$label $($errors -join ' ')"}; "PASS $label"
}
function Get-TreeDigest($dir){
 if(!(Test-Path -LiteralPath $dir)){return 'absent'}
 (Get-ChildItem -LiteralPath $dir -Recurse -File | Sort-Object FullName | ForEach-Object { $_.FullName.Substring($dir.Length)+':'+(Get-FileHash -LiteralPath $_.FullName).Hash }) -join '|'
}
function Invoke-ZipTool([string[]]$params){
 & $z @params | Out-Null
 if($LASTEXITCODE){throw "7z failed $params"}
}
Push-Location $work
try{
 $bytes=[byte[]]::new(160000);[Random]::new(22).NextBytes($bytes)
 [IO.File]::WriteAllBytes("$work/data.bin",$bytes)
 foreach($fmt in '7z','zip'){Invoke-ZipTool @('a','-mx=0','-v64k',"game.$fmt",'data.bin')}
 $cases=@(
  '7z|game.7z.001|game.7z.002|game.7z.003|game',
  'zip|game.zip.001|game.zip.002|game.zip.003|game',
  'z01|spanned.z01|spanned.z02|spanned.zip|commons-compress',
  'rar3|rar3-vols.part1.rar|rar3-vols.part2.rar|rar3-vols.part3.rar|vols',
  'rar5|rar5-vols.part1.rar|rar5-vols.part2.rar|rar5-vols.part3.rar|vols',
  'classic|rar3-old.rar|rar3-old.r00|rar3-old.r01|vols')
 foreach($row in $cases){
  $id,$first,$middle,$last,$out=$row.Split('|')
  $parts=@($first,$middle,$last)
  $src=if($id -in '7z','zip'){$work}else{$Fixtures}
  $ref="$work/ref-$id"
  Invoke-ZipTool @('x',"$src/$first","-o$ref")
  if($out -ne 'game'){$ref="$ref/$out"}
  $expected=Get-TreeDigest $ref
  if(!$expected -or $expected -eq 'absent'){throw "bad ref $id"}
  foreach($mode in 'smart','deep','nested','first-gap','mid-gap','tail-gap'){
   $errors.Clear()
   $dir=(New-Item -Type Directory "$work/$id-$mode").FullName
   $omit=switch($mode){'first-gap'{$first};'mid-gap'{$middle};'tail-gap'{$last};default{''}}
   foreach($p in $parts){if($p -ne $omit){Copy-Item -LiteralPath "$src/$p" -Destination $dir}}
   if($mode -eq 'nested'){
    Invoke-ZipTool @('a',"$dir/outer.zip","$dir/*")
    Expand-Case "$dir/outer.zip" $true
    $dir="$dir/outer"
   }elseif($omit){
    $chosen=if($omit -eq $last){$middle}else{$last}
    Expand-Case "$dir/$chosen" $true
    $message=$errors -join ' '
    Assert-Case ($message -match '缺少分卷|分卷缺失' -and !(Test-Path "$dir/$out")) "$id $mode $($message.Split([char]10)[0])"
    continue
   }else{
    $chosen=if($mode -eq 'smart'){$middle}else{$last}
    Expand-Case "$dir/$chosen" ($mode -eq 'deep')
    foreach($p in $parts){Expand-Case "$dir/$p" ($mode -eq 'deep')}
   }
   Assert-Case (!$errors.Count -and (Get-TreeDigest "$dir/$out") -eq $expected) "$id $mode tree SHA256 and dedup"
   foreach($p in $parts){if((Get-FileHash -LiteralPath "$dir/$p").Hash -ne (Get-FileHash -LiteralPath "$src/$p").Hash){throw "changed $p"}}
  }
 }
 $errors.Clear()
 $dir=(New-Item -Type Directory "$work/mix").FullName
 Copy-Item game.7z.001,game.7z.003 "$dir/"
 Copy-Item "$Fixtures/rar5-vols.part*.rar" "$dir/"
 Copy-Item data.bin "$dir/sound.s01"
 Invoke-ZipTool @('a','mixed.zip',"$dir/*")
 Expand-Case "$work/mixed.zip" $true
 Assert-Case ($errors.Count -eq 1 -and $errors[0].Contains('2 层') -and $errors[0].Contains('game.7z.002') -and (Get-TreeDigest "$work/mixed/vols") -eq (Get-TreeDigest "$work/ref-rar5/vols") -and (Test-Path mixed/game.7z.003) -and (Test-Path mixed/sound.s01)) 'missing nested 7z, sibling RAR and ordinary file preserved'
 $errors.Clear()
 $dir=(New-Item -Type Directory "$work/padded").FullName
 foreach($n in 1..3){Copy-Item "$Fixtures/rar5-vols.part$n.rar" "$dir/中文.part0$n.rar"}
 Expand-Case "$dir/中文.part02.rar" $true
 Assert-Case (!$errors.Count -and (Get-TreeDigest "$dir/vols") -eq (Get-TreeDigest "$work/ref-rar5/vols")) 'RAR5 part02 padded Unicode name'
 $errors.Clear()
 $dir=(New-Item -Type Directory "$work/long").FullName
 Invoke-ZipTool @('a','-mx=0','-v12k',"$dir/big.7z",'data.bin')
 Expand-Case "$dir/big.7z.010" $false
 Assert-Case (!$errors.Count -and (Get-FileHash "$dir/big/data.bin").Hash -eq (Get-FileHash data.bin).Hash) '7z .010 resolves .001'
 foreach($mode in 'smart','deep'){
  foreach($row in $cases){
   $id,$first,$middle,$last,$out=$row.Split('|')
   $src=if($id -in '7z','zip'){$work}else{$Fixtures}
   $dir=(New-Item -Type Directory "$work/GUI-$mode-$id").FullName
   foreach($part in $first,$middle,$last){Copy-Item "$src/$part" $dir}
   $chosen=if($mode -eq 'smart'){$last}else{$middle}
   $p=Start-Process "$bin\Gut.exe" -ArgumentList "$mode ""$dir\$chosen""" -PassThru
   if(!$p.WaitForExit(20000)){throw "Timeout $id"}
   $ref=if($out -eq 'game'){"$work/ref-$id"}else{"$work/ref-$id/$out"}
   Assert-Case ($p.ExitCode -eq 0 -and (Get-TreeDigest "$dir/$out") -eq (Get-TreeDigest $ref)) "WinEXE $mode $id SHA256"
  }
 }
}finally{Pop-Location; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue}
