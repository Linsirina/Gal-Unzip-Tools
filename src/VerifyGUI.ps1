param([string]$HomeDir, [string]$PromptTitle='SSE 解密')
$ErrorActionPreference='Stop'
Add-Type @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public class OwnWindow {
 public delegate bool Callback(IntPtr w,IntPtr x);
 [DllImport("user32")] static extern bool EnumChildWindows(IntPtr root,Callback cb,IntPtr data);
 [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr w,StringBuilder buf,int n);
 [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr w,int m,IntPtr a,string b);
 public static void Submit(IntPtr w,string pw){
  IntPtr field=IntPtr.Zero;
  EnumChildWindows(w,delegate(IntPtr c,IntPtr x){
   var b=new StringBuilder(256);GetClassName(c,b,256);
   if(b.ToString().Contains("EDIT"))field=c;
   return true;
  },IntPtr.Zero);
  if(field==IntPtr.Zero)throw new Exception("No field");
  SendMessage(field,12,IntPtr.Zero,pw);
  SendMessage(w,0x100,(IntPtr)13,null);
 }
 [DllImport("user32")] public static extern bool PostMessage(IntPtr h,int msg,IntPtr wp,IntPtr lp);
}
"@
$dir=Join-Path $PSScriptRoot "../evidence/GUI-$([guid]::NewGuid().ToString('N'))"
New-Item -Type Directory $dir | Out-Null
Push-Location $dir
try{
 $pw=-join (1..8 | ForEach-Object {[char](Get-Random -Minimum 19968 -Maximum 25000)})
 $OutputEncoding=[Text.UTF8Encoding]::new($false)
 'gui' | Set-Content sample.txt
 $pw,$pw | & "$HomeDir/jre/bin/java.exe" -jar "$HomeDir/ssefenc.jar" enc sample.txt *> $null
 if($LASTEXITCODE){throw 'enc'}
 foreach($mode in 'smart','deep'){
  $folder=(New-Item -ItemType Directory "教师 中文 日本語 $mode").FullName
  $f="$folder\教师测试.enc"
  Copy-Item sample.txt.enc $f
  $p=Start-Process "$HomeDir/Gut.exe" -ArgumentList "$mode ""$f""" -PassThru
  for($i=0;$i -lt 60;$i++){Start-Sleep -Milliseconds 100;$p.Refresh();if($p.MainWindowTitle -eq $PromptTitle){break}}
  if($p.MainWindowTitle -ne $PromptTitle){throw 'no prompt'}
  [OwnWindow]::Submit($p.MainWindowHandle,$pw)
  [void][OwnWindow]::PostMessage($p.MainWindowHandle,0x100,[IntPtr]13,[IntPtr]::Zero)
  $visible=$false
  for($i=0;$i -lt 180 -and !$p.HasExited;$i++){
   $p.Refresh()
   if($p.MainWindowTitle -like '*Gal Unzip Tools*'){$visible=$true}
   Start-Sleep -Milliseconds 70
  }
  "Progress visible $mode = $visible"
  if(!$p.WaitForExit(1000)){$p.Refresh();$title=$p.MainWindowTitle;$p.CloseMainWindow() | Out-Null;throw "timeout $title"}
  if($p.ExitCode -or (Get-Content "$folder\教师测试\sample.txt") -ne 'gui'){throw "bad $mode"}
  "$mode GUI SSE non-ANSI name PASS"
 }
}finally{Pop-Location}


