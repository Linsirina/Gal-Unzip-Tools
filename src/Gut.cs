using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Security.Cryptography;
using System.Threading;

class Gut {
 // Live UI state sampled by Dialogs.RunProgressLoop; never blocks worker pipes.
 internal static volatile string current="",phase="",currentFile="";
 internal static volatile int percent=-1,currentTotalFiles=0,currentDoneFiles=0;
 internal static long currentTotalBytes=0,currentDoneBytes=0;
 internal static volatile bool asking,finished,paused,cancelled,backgroundMode;

 static readonly object procLock=new object();
 static Process activeProcess;
 static bool processSuspended;
 static readonly ManualResetEventSlim pauseGate=new ManualResetEventSlim(true);

 static void Display(bool deep){Dialogs.RunProgressLoop(deep);}
 static void Phase(string text){
  percent=-1;phase=text;currentFile="";
  currentDoneFiles=0;currentTotalFiles=0;
  Interlocked.Exchange(ref currentTotalBytes,0);
  Interlocked.Exchange(ref currentDoneBytes,0);
 }

 internal static void SetPaused(bool value){
  lock(procLock){
   paused=value;
   if(value){
    pauseGate.Reset();
    if(activeProcess!=null&&!processSuspended){
     if(LongPath.SuspendProcess(activeProcess))processSuspended=true;
    }
   }else{
    if(activeProcess!=null&&processSuspended){
     LongPath.ResumeProcess(activeProcess);
     processSuspended=false;
    }
    pauseGate.Set();
   }
  }
 }

 internal static void SetBackground(bool value){
  lock(procLock){
   backgroundMode=value;
   try{
    if(activeProcess!=null&&!activeProcess.HasExited)
     activeProcess.PriorityClass=value?ProcessPriorityClass.Idle:ProcessPriorityClass.Normal;
   }catch{}
   try{
    Process.GetCurrentProcess().PriorityClass=value?ProcessPriorityClass.BelowNormal:ProcessPriorityClass.Normal;
   }catch{}
  }
 }

 internal static void RequestCancel(){
  lock(procLock){
   cancelled=true;
   paused=false;
   pauseGate.Set();
   try{
    if(activeProcess!=null&&!activeProcess.HasExited){
     if(processSuspended){LongPath.ResumeProcess(activeProcess);processSuspended=false;}
     activeProcess.Kill();
    }
   }catch{}
  }
 }

 internal static void ResetControlState(){
  lock(procLock){
   cancelled=false;paused=false;backgroundMode=false;
   activeProcess=null;processSuspended=false;pauseGate.Set();
  }
 }

 static void CheckCancelOrPause(){
  if(cancelled)throw new OperationCanceledException(Language.T("用户取消","キャンセルしました","Cancelled by user"));
  while(paused&&!cancelled)pauseGate.Wait(100);
  if(cancelled)throw new OperationCanceledException(Language.T("用户取消","キャンセルしました","Cancelled by user"));
 }

 static async System.Threading.Tasks.Task<string> ReadProgress(StreamReader input){
  var sb=new StringBuilder();
  char[] chunk=new char[2048];
  int value=0,digits=0,n;
  var lineBuf=new StringBuilder();
  while((n=await input.ReadAsync(chunk,0,chunk.Length).ConfigureAwait(false))>0){
   for(int i=0;i<n;i++){
    char c=chunk[i];
    if(c>='0'&&c<='9'){
     if(++digits<=3)value=value*10+c-'0';
    }else{
     if(c=='%'&&digits>0&&digits<=3&&value<=100)percent=value;
     value=digits=0;
    }
    if(c=='\r'||c=='\n'){
     if(lineBuf.Length>0){
      string line=lineBuf.ToString().Trim();
      lineBuf.Length=0;
      if(line.StartsWith("- ",StringComparison.Ordinal)){
       string fname=line.Substring(2).Trim();
       if(fname.Length>0){
        currentFile=fname;
        currentDoneFiles++;
       }
      }else{
       int dash=line.IndexOf(" - ",StringComparison.Ordinal);
       if(dash>0&&line.IndexOf('%')>=0&&line.IndexOf('%')<dash){
        string fname=line.Substring(dash+3).Trim();
        if(fname.Length>0)currentFile=fname;
       }
      }
     }
    }else if(lineBuf.Length<512){
     lineBuf.Append(c);
    }
   }
  }
  return sb.ToString();
 }

 internal static string home=AppDomain.CurrentDomain.BaseDirectory;
 static UTF8Encoding utf=new UTF8Encoding(false,true);
 // Backwards-compatible prompt hook for SSE tests (Test.cs / VerifyGUI.ps1).
 internal static Func<string,string> prompt=Ask;
 // General archive password hook (path, isEnc, errorHint) -> password or null on cancel.
 internal static Func<string,bool,string,string> passwordPrompt=null;
 // Top-level destination conflict handler. Interactive default asks user; tests can override.
 internal static Func<string,bool,TargetConflictAction> conflictHandler=Dialogs.AskTargetConflict;
 // Per-file overwrite handler during merge. Interactive default asks user; tests can override.
 internal static Func<string,string,FileOverwriteAction> fileOverwriteHandler=Dialogs.AskFileOverwrite;
 // File <-> directory type mismatch handler. Never allows overwrite or recursive deletion.
 internal static Func<string,bool,string,TypeConflictAction> typeConflictHandler=Dialogs.AskTypeConflict;

 internal static List<string> errors=new List<string>();
 internal static HashSet<string> seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
 internal static List<string> sessionPasswords=new List<string>();
 internal static int limit=10;

 static void RememberPassword(string pwd){
  if(string.IsNullOrEmpty(pwd))return;
  if(!sessionPasswords.Contains(pwd))sessionPasswords.Add(pwd);
 }

 internal static string Ask(string path){
  return Dialogs.AskPassword(path,true,null);
 }

 static string PromptForPassword(string path,bool isEnc,string errorHint,out bool isCustomHook){
  asking=true;
  try{
   if(passwordPrompt!=null){
    isCustomHook=true;
    return passwordPrompt(path,isEnc,errorHint);
   }
   if(isEnc&&prompt!=Ask){
    isCustomHook=true;
    return prompt(path);
   }
   isCustomHook=false;
   return Dialogs.AskPassword(path,isEnc,errorHint);
  }finally{asking=false;}
 }

 // One budget per destination volume, shared across branches in this invocation.
 [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
 static extern bool GetDiskFreeSpaceEx(string dir,out long available,out long total,out long unused);
 internal static Func<string,long> Available=delegate(string dir){
  long free,total,unused;
  string query=LongPath.DirExists(dir)?dir:LongPath.PathRoot(dir);
  if(!GetDiskFreeSpaceEx(LongPath.Ext(query),out free,out total,out unused)){
   if(!GetDiskFreeSpaceEx(query,out free,out total,out unused))
    throw new System.ComponentModel.Win32Exception();
  }
  return free;
 };

 internal class Budget {
  internal long used,capacity,reserve;
  internal Budget(long free){
   reserve=Math.Min(4L<<30,Math.Max(256L<<20,free/50));
   capacity=Math.Max(0,free-reserve);
  }
  internal void Check(string dir,long pending,long actual){
   long free=Available(dir);
   if(free<reserve || pending>free-reserve)
    throw new IOException(string.Format(Language.T("磁盘空间不足，可用 {0} 字节，需预留 {1} 字节","ディスク容量不足。空き {0} バイト、必要な予備領域 {1} バイト","Low disk space. Available {0} bytes, reserve {1} bytes"),free,reserve));
   if(actual>capacity-used || pending>capacity-used-actual)
    throw new IOException(string.Format(Language.T("累计解压体积超限，已用 {0} 字节，预算 {1} 字节","展開サイズの上限を超えました。使用済み {0} バイト、上限 {1} バイト","Extraction limit exceeded. Used {0} bytes, limit {1} bytes"),used,capacity));
  }
 }
 internal static Dictionary<string,Budget> budgets=new Dictionary<string,Budget>(StringComparer.OrdinalIgnoreCase);
 static Budget budget;

 static long Size(string dir){
  long sum=0;
  foreach(var f in Walk(dir,dir))try{sum+=LongPath.FileLength(f);}catch{}
  return sum;
 }

 static void Guard(Process p,string dir){
  try{
   while(!p.WaitForExit(200)){
    CheckCancelOrPause();
    if(budget!=null){
     budget.Check(dir,0,0);
     try{
      long sz=Size(dir);
      Interlocked.Exchange(ref currentDoneBytes,sz);
      budget.Check(dir,0,sz);
     }catch(FileNotFoundException){}
    }else if(dir!=null&&LongPath.DirExists(dir)){
     try{Interlocked.Exchange(ref currentDoneBytes,Size(dir));}catch{}
    }
   }
  }catch{
   if(!p.HasExited){
    LongPath.ResumeProcess(p);
    try{p.Kill();p.WaitForExit();}catch{}
   }
   throw;
  }finally{
   if(budget!=null&&dir!=null&&LongPath.DirExists(dir))
    budget.used=checked(budget.used+Size(dir));
  }
  if(budget!=null)budget.Check(dir,0,0);
 }

 static string Q(string s){return "\""+s+"\"";}

 sealed class ProcResult {
  public int ExitCode;
  public string Output;
  public string Error;
 }

 static ProcResult RunProcess(bool java,string args,string stdinPassword,string monitorDir,string cwd){
  CheckCancelOrPause();
  byte[] data=null;
  if(stdinPassword!=null){
   if(stdinPassword.IndexOfAny(new[]{'\r','\n','\0'})>=0 || (java&&stdinPassword.Length==0))
    throw new Exception(Language.T("密码为空或包含非法换行/空字符","パスワードが空か、改行またはヌル文字を含んでいます","Password is empty or contains a line break or null character"));
   try{data=utf.GetBytes(stdinPassword+"\n");}
   catch{throw new Exception(Language.T("密码编码失败","パスワードの文字変換に失敗しました","Password encoding failed"));}
  }
  string exe=Path.Combine(home,java?@"jre\bin\java.exe":"7z.exe");
  var si=new ProcessStartInfo(exe,args){
   WorkingDirectory=cwd??home,UseShellExecute=false,CreateNoWindow=true,
   RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
   StandardErrorEncoding=Encoding.UTF8,StandardOutputEncoding=Encoding.UTF8
  };
  using(var p=new Process{StartInfo=si}){
   if(stdinPassword!=null && Console.InputEncoding.GetPreamble().Length!=0){
    try{Console.InputEncoding=new UTF8Encoding(false);}
    catch(IOException){throw new Exception(Language.T("密码管道无法切换至无 BOM 编码","BOM なしの入力に切り替えられません","Cannot switch password input to BOM-free encoding"));}
   }
   try{p.Start();}
   catch{throw new Exception(java?Language.T("SSE 启动失败","SSE を起動できません","Could not start SSE"):Language.T("7-Zip 启动失败","7-Zip を起動できません","Could not start 7-Zip"));}
   lock(procLock){
    activeProcess=p;
    processSuspended=false;
    if(backgroundMode)try{p.PriorityClass=ProcessPriorityClass.Idle;}catch{}
    if(paused&&LongPath.SuspendProcess(p))processSuspended=true;
    if(cancelled)try{if(processSuspended){LongPath.ResumeProcess(p);processSuspended=false;}p.Kill();}catch{}
   }
   try{
    bool unpack=args.StartsWith("x ",StringComparison.Ordinal);
    var output=java||unpack?ReadProgress(p.StandardOutput):p.StandardOutput.ReadToEndAsync();
    var err=p.StandardError.ReadToEndAsync();
    if(data!=null){
     try{p.StandardInput.BaseStream.Write(data,0,data.Length);}
     catch{if(!cancelled)throw new Exception(Language.T("密码管道传递失败","パスワードの転送に失敗しました","Password transfer failed"));}
     finally{Array.Clear(data,0,data.Length);}
    }
    try{p.StandardInput.Close();}catch{}
    if(monitorDir!=null)Guard(p,monitorDir);
    else{
     while(!p.WaitForExit(150))CheckCancelOrPause();
    }
    System.Threading.Tasks.Task.WaitAll(output,err);
    CheckCancelOrPause();
    return new ProcResult{ExitCode=p.ExitCode,Output=output.Result,Error=err.Result};
   }finally{
    lock(procLock){if(activeProcess==p){activeProcess=null;processSuspended=false;}}
   }
  }
 }

 // Preserved signature for Test.cs compatibility.
 internal static string Run(string args,string password=null,string destination=null,string cwd=null){
  bool java=password!=null;
  var res=RunProcess(java,args,password,destination,cwd);
  if(res.ExitCode!=0){
   if(!java){
    if(args.StartsWith("l ",StringComparison.Ordinal)){
     var missing=Regex.Match(res.Output,@"(?im)^ERROR = Missing volume\s*:\s*([^\r\n]+)");
     if(missing.Success)throw Volumes.Missing(missing.Groups[1].Value);
    }
    throw new Exception("7-Zip "+res.ExitCode+" "+res.Error.Trim());
   }
   throw FormatSseError(res.ExitCode,res.Error);
  }
  return res.Output;
 }

 static Exception FormatSseError(int n,string errText){
  if(n==3)return new Exception(Language.T("密码错误或 ENC 无效 (3)","パスワードが違うか、ENC が無効です (3)","Incorrect password or invalid ENC (3)"));
  if(n==6||n==7)return new Exception(Language.T("ENC 损坏 (","ENC の破損 (","Damaged ENC (")+n+")");
  if(n==1){
   if(errText.IndexOf("file not found",StringComparison.OrdinalIgnoreCase)>=0)
    return new Exception(Language.T("SSE 无法访问输入文件，请检查路径","入力ファイルにアクセスできません。パスを確認してください","SSE cannot access the input file. Check its path."));
   return new Exception(Language.T("SSE 启动或参数失败 (1)","SSE の起動または引数のエラー (1)","SSE startup or argument error (1)"));
  }
  return new Exception(Language.T("SSE 解包失败 ","SSE 復号エラー ","SSE extraction failed ")+n+(string.IsNullOrWhiteSpace(errText)?"":" "+errText.Trim()));
 }

 static void ClearDirContents(string dir){
  if(!LongPath.DirExists(dir))return;
  foreach(var e in LongPath.EnumerateDirect(dir))LongPath.DeleteRecursive(e.FullPath);
 }

 // JRE 21 on Windows may replace characters outside the ANSI code page in argv.
 // Use Unicode filesystem calls and pass only ASCII relative names to the JVM.
 static void DecryptSse(string path,string stage,int depth){
  string source=Path.Combine(home,"ssefenc.jar");
  if(!File.Exists(source))throw new IOException(Language.T("SSE 组件缺失","SSE が見つかりません","SSE component missing"));
  string work=stage+"-sse";
  string alias=LongPath.Combine(work,"input.enc"),jar=LongPath.Combine(work,"ssefenc.jar");
  if(LongPath.DirExists(work))throw new IOException(Language.T("临时目录已存在","一時フォルダーが既に存在します","Temporary directory already exists"));
  LongPath.CreateDirectory(work);
  bool linked=false,copiedJar=false;
  try{
   LongPath.CopyFile(source,jar,true);copiedJar=true;
   if(!LongPath.TryCreateHardLink(alias,path)){
    long length=LongPath.FileLength(path);
    if(Available(work)<length+(budget==null?0:budget.reserve))
     throw new IOException(Language.T("无法创建硬链接，临时副本空间不足","ハードリンクを作成できず、一時コピー用の空き容量も不足しています","Cannot create a hard link. Insufficient space for a temporary copy."));
    LongPath.CopyFile(path,alias,true);
   }
   linked=true;

   string sseArgs="-Dfile.encoding=UTF-8 -Dstderr.encoding=UTF-8 -jar ssefenc.jar dec --no-repair -o ../"+LongPath.FileName(stage)+" input.enc";

   // For interactive deep extraction, try cached passwords first (skip when custom test hook is active on depth 1).
   bool customHookActive=(passwordPrompt!=null)||(prompt!=Ask);
   if(!customHookActive&&sessionPasswords.Count>0){
    foreach(string cached in sessionPasswords.ToArray()){
     Phase(Language.T("正在解密 ENC","ENC を復号中","Decrypting ENC"));
     var tryRes=RunProcess(true,sseArgs,cached,stage,work);
     if(tryRes.ExitCode==0)return;
     ClearDirContents(stage);
     if(tryRes.ExitCode!=3)throw FormatSseError(tryRes.ExitCode,tryRes.Error);
    }
   }

   string errHint=null;
   for(int attempt=0;attempt<20;attempt++){
    bool isCustom;
    string pwd=PromptForPassword(path,true,errHint,out isCustom);
    if(pwd==null)throw new OperationCanceledException(Language.T("用户取消","キャンセルしました","Cancelled by user"));
    Phase(Language.T("正在解密 ENC","ENC を復号中","Decrypting ENC"));
    var res=RunProcess(true,sseArgs,pwd,stage,work);
    if(res.ExitCode==0){
     RememberPassword(pwd);
     return;
    }
    ClearDirContents(stage);
    if(res.ExitCode==3&&!isCustom){
     errHint=Language.T("密码错误或 ENC 无效，请重试","パスワードが違うか ENC が無効です。再入力してください","Incorrect password or invalid ENC. Please try again.");
     continue;
    }
    throw FormatSseError(res.ExitCode,res.Error);
   }
   throw new Exception(Language.T("密码错误次数过多","パスワードの入力エラー回数が上限を超えました","Too many incorrect password attempts"));
  }finally{
   if(linked)LongPath.DeleteFile(alias);
   if(copiedJar)LongPath.DeleteFile(jar);
   if(LongPath.DirExists(work)&&LongPath.EnumerateDirect(work).Count==0)LongPath.DeleteDirectoryEmpty(work);
  }
 }

 static bool IsPasswordErrorText(string err,string output){
  string all=(err??"")+"\n"+(output??"");
  return Regex.IsMatch(all,@"(?i)Cannot open encrypted archive|Wrong password|Data Error in encrypted file|CRC Failed in encrypted file|Enter password");
 }

 sealed class ArchiveEntry {
  public string Path;
  public long Size;
  public bool IsFolder;
  public bool Encrypted;
  public bool IsAltStream;
  public bool IsAnti;
  public string LinkTarget;
  public bool IsSymLink;
 }

 sealed class ParsedArchive {
  public string Header;
  public string Type;
  public bool HeaderEncrypted;
  public bool HasEncryptedEntry;
  public long TotalSize;
  public int FileCount;
  public List<ArchiveEntry> Entries=new List<ArchiveEntry>();
  public List<ArchiveEntry> SafeLinks=new List<ArchiveEntry>();
 }

 static bool IsSafeRelativePath(string raw,out string[] cleanParts){
  cleanParts=null;
  if(string.IsNullOrEmpty(raw))return false;
  string norm=raw.Replace('/','\\');
  if(norm.StartsWith("\\",StringComparison.Ordinal))return false;
  if(norm.Length>=2&&norm[1]==':')return false;
  var parts=norm.Split(new[]{'\\'},StringSplitOptions.RemoveEmptyEntries);
  if(parts.Length==0)return false;
  foreach(string p in parts){
   if(p==".."||p==".")return false;
  }
  cleanParts=parts;
  return true;
 }

 // Check if a symlink/hardlink target stays strictly inside the archive extraction root.
 static bool IsSafeLinkTarget(string entryPath,string target,bool isSymLink){
  if(string.IsNullOrEmpty(target))return false;
  string t=target.Replace('/','\\');
  if(t.StartsWith("\\",StringComparison.Ordinal))return false;
  if(t.Length>=2&&t[1]==':')return false;
  var stack=new List<string>();
  if(isSymLink){
   string[] entryParts=entryPath.Replace('/','\\').Split(new[]{'\\'},StringSplitOptions.RemoveEmptyEntries);
   for(int i=0;i<entryParts.Length-1;i++)stack.Add(entryParts[i]);
  }
  foreach(string seg in t.Split(new[]{'\\'},StringSplitOptions.RemoveEmptyEntries)){
   if(seg==".")continue;
   if(seg==".."){
    if(stack.Count==0)return false;
    stack.RemoveAt(stack.Count-1);
   }else{
    stack.Add(seg);
   }
  }
  return stack.Count>0;
 }

 static ParsedArchive ParseListing(string list){
  var parsed=new ParsedArchive();
  string[] sections=Regex.Split(list,@"(?m)^----------\r?$");
  parsed.Header=sections[0];
  var typeMatch=Regex.Match(parsed.Header,@"(?m)^Type = (\S+)");
  parsed.Type=typeMatch.Success?typeMatch.Groups[1].Value:"";
  parsed.HeaderEncrypted=Regex.IsMatch(parsed.Header,@"(?im)^Encrypted = \+");
  if(sections.Length<2)return parsed;

  string body=sections[1];
  string[] blocks=Regex.Split(body,@"(?:\r?\n){2,}");
  foreach(string block in blocks){
   if(string.IsNullOrWhiteSpace(block))continue;
   var entry=new ArchiveEntry();
   string mode="",attrs="";
   foreach(string rawLine in block.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
    int eq=rawLine.IndexOf(" = ",StringComparison.Ordinal);
    if(eq<=0)continue;
    string key=rawLine.Substring(0,eq).Trim();
    string val=rawLine.Substring(eq+3);
    if(key=="Path")entry.Path=val;
    else if(key=="Size"){long sz;if(long.TryParse(val.Trim(),out sz)&&sz>0)entry.Size=sz;}
    else if(key=="Folder")entry.IsFolder=val.Trim()=="+";
    else if(key=="Encrypted")entry.Encrypted=val.Trim()=="+";
    else if(key=="Alternate Stream")entry.IsAltStream=val.Trim()=="+";
    else if(key=="Anti")entry.IsAnti=val.Trim()=="+";
    else if(key=="Symbolic Link"&&!string.IsNullOrEmpty(val)){entry.LinkTarget=val;entry.IsSymLink=true;}
    else if((key=="Hard Link"||key=="Copy Link")&&!string.IsNullOrEmpty(val)){entry.LinkTarget=val;entry.IsSymLink=false;}
    else if(key=="Mode")mode=val;
    else if(key=="Attributes")attrs=val;
   }
   if(string.IsNullOrEmpty(entry.Path))continue;
   if(entry.IsAltStream||entry.IsAnti)continue;
   if(!entry.IsSymLink&&string.IsNullOrEmpty(entry.LinkTarget)){
    if(Regex.IsMatch(mode,@"(?i)(^| )l[rwx-]")||Regex.IsMatch(attrs,@"(?i)(^| )l[rwx-]"))entry.IsSymLink=true;
   }
   if(entry.Encrypted)parsed.HasEncryptedEntry=true;
   parsed.Entries.Add(entry);
   if(!entry.IsFolder){
    parsed.FileCount++;
    parsed.TotalSize+=entry.Size;
   }
  }
  return parsed;
 }

 static void ValidateEntries(ParsedArchive parsed){
  foreach(var e in parsed.Entries){
   string[] parts;
   if(!IsSafeRelativePath(e.Path,out parts))
    throw new Exception(Language.T("不安全路径 ","安全でないパス ","Unsafe path ")+e.Path);
   if(!string.IsNullOrEmpty(e.LinkTarget)){
    if(!IsSafeLinkTarget(e.Path,e.LinkTarget,e.IsSymLink))
     throw new Exception(Language.T("拒绝越界链接 ","範囲外のリンクは許可されていません ","Out-of-bounds link blocked: ")+e.Path+" -> "+e.LinkTarget);
    parsed.SafeLinks.Add(e);
   }else if(e.IsSymLink){
    // Symlink flag without resolvable target metadata: block conservatively only if unknown
    parsed.SafeLinks.Add(e);
   }
  }
 }

 static bool IsSymlinkPrivilegeOnlyError(string err){
  if(string.IsNullOrWhiteSpace(err))return false;
  var errLines=err.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
   .Select(l=>l.Trim())
   .Where(l=>l.StartsWith("ERROR:",StringComparison.OrdinalIgnoreCase))
   .ToList();
  return errLines.Count>0 && errLines.All(l=>l.IndexOf("Cannot create symbolic link",StringComparison.OrdinalIgnoreCase)>=0);
 }

 static void MaterializeSafeSymlinks(string stage,List<ArchiveEntry> safeLinks){
  foreach(var link in safeLinks){
   if(!link.IsSymLink||string.IsNullOrEmpty(link.LinkTarget))continue;
   string linkFull=LongPath.Combine(stage,link.Path.Replace('/','\\'));
   // If symlink already succeeded (e.g. Developer Mode / Admin), keep it as-is.
   if(LongPath.IsReparsePoint(linkFull))continue;
   // Resolve target inside stage
   string linkDir=LongPath.DirName(linkFull);
   string targetCandidate=LongPath.FullPath(LongPath.Combine(linkDir,link.LinkTarget.Replace('/','\\')));
   string stageRoot=LongPath.FullPath(stage).TrimEnd('\\');
   if(!targetCandidate.StartsWith(stageRoot+"\\",StringComparison.OrdinalIgnoreCase))continue;
   if(LongPath.FileExists(targetCandidate)&&!LongPath.IsReparsePoint(targetCandidate)){
    try{
     if(budget!=null)budget.Check(stage,LongPath.FileLength(targetCandidate),0);
     LongPath.CopyFile(targetCandidate,linkFull,true);
    }catch{}
   }else if(LongPath.FileExists(linkFull)&&LongPath.FileLength(linkFull)==0){
    try{LongPath.DeleteFile(linkFull);}catch{}
   }
  }
 }

 static string SanitizeNameForOutput(string name){
  if(string.IsNullOrEmpty(name))return "output";
  var sb=new StringBuilder(name.Length);
  char[] invalid=Path.GetInvalidFileNameChars();
  foreach(char c in name)sb.Append(Array.IndexOf(invalid,c)>=0?'_':c);
  string s=sb.ToString().TrimEnd(' ','.');
  if(s.Length==0||s=="."||s=="..")return "output";
  if(Regex.IsMatch(s,@"^(con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³]) *(\.|$)",RegexOptions.IgnoreCase))s="_"+s;
  return s;
 }

 // Non-archive binary/document formats skipped during deep recursion (depth > 1),
 // while still allowed when explicitly right-clicked by the user at depth 1.
 static readonly HashSet<string> DeepBlockedTypes=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
  "PE","ELF","MachO","COFF","TE","Mub","FLV","SWF","SWFc","Base64","IHex","Compound","APM","MBR","GPT"
 };

 // Single-stream compression wrappers allowed to auto-unwrap an inner .tar stream.
 // Multi-file containers (zip/7z/rar/cab/wim/iso/etc.) must NEVER auto-unwrap an inner .tar in Smart mode.
 static readonly HashSet<string> SingleStreamCompressors=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
  "gzip","xz","bzip2","zstd","lz4","lz5","lizard","lzip","lzma","lzma86","Z"
 };

 static readonly Regex CompoundTarRegex=new Regex(
  @"(?i)(\.tar\.(gz|gzip|xz|bz2|bzip2|lz4|zst|zstd|lz|lzma|liz|lizard|lz5|z)|\.t(gz|pz|xz|bz|bz2|lz|lz4|liz|lz5|zst|zstd|az))$",
  RegexOptions.CultureInvariant);

 static bool HasUstarMagic(string path){
  try{
   using(var fs=LongPath.OpenRead(path)){
    if(fs.Length<263)return false;
    byte[] buf=new byte[5];
    fs.Seek(257,SeekOrigin.Begin);
    if(fs.Read(buf,0,5)!=5)return false;
    return buf[0]=='u'&&buf[1]=='s'&&buf[2]=='t'&&buf[3]=='a'&&buf[4]=='r';
   }
  }catch{return false;}
 }

 static string Archive(string file,string dir,int depth,Volumes set=null){
  string knownPwd=null;
  string list=null;
  bool customHook=false;

  // Step 1: List archive with empty password first (prevents hanging on encrypted headers).
  var listRes=RunProcess(false,"l -slt -p\"\" -sccUTF-8 -spd -- "+Q(file),null,null,null);
  if(listRes.ExitCode==0){
   list=listRes.Output;
  }else if(IsPasswordErrorText(listRes.Error,listRes.Output)){
   // Encrypted headers (e.g., 7z -mhe, RAR3/RAR5 -hp): try cached passwords, then prompt with retry.
   foreach(string cached in sessionPasswords.ToArray()){
    var tryRes=RunProcess(false,"l -slt -sccUTF-8 -spd -- "+Q(file),cached,null,null);
    if(tryRes.ExitCode==0){knownPwd=cached;list=tryRes.Output;break;}
   }
   string errHint=null;
   for(int attempt=0;list==null&&attempt<20;attempt++){
    string pwd=PromptForPassword(file,false,errHint,out customHook);
    if(pwd==null)throw new OperationCanceledException(Language.T("用户取消","キャンセルしました","Cancelled by user"));
    var tryRes=RunProcess(false,"l -slt -sccUTF-8 -spd -- "+Q(file),pwd,null,null);
    if(tryRes.ExitCode==0){
     knownPwd=pwd;list=tryRes.Output;RememberPassword(pwd);break;
    }
    if(IsPasswordErrorText(tryRes.Error,tryRes.Output)&&!customHook){
     errHint=Language.T("密码错误，请重新输入","パスワードが正しくありません。再入力してください","Incorrect password. Please try again.");
     continue;
    }
    if(IsPasswordErrorText(tryRes.Error,tryRes.Output))
     throw new Exception(Language.T("密码错误或无法打开加密压缩包","パスワードが間違っているか、暗号化アーカイブを開けません","Incorrect password or cannot open encrypted archive"));
    throw new Exception("7-Zip "+tryRes.ExitCode+" "+tryRes.Error.Trim());
   }
   if(list==null)throw new Exception(Language.T("密码错误次数过多","パスワードの入力エラー回数が上限を超えました","Too many incorrect password attempts"));
  }else{
   var missing=Regex.Match(listRes.Output+"\n"+listRes.Error,@"(?im)^ERROR = Missing volume\s*:\s*([^\r\n]+)");
   if(missing.Success)throw Volumes.Missing(missing.Groups[1].Value);
   // Some encrypted-content RAR archives return ExitCode 2 on `l -slt -p""` even though they printed the full listing.
   if(Regex.IsMatch(listRes.Output,@"(?m)^Type = \S+")&&listRes.Output.IndexOf("----------",StringComparison.Ordinal)>=0&&!Regex.IsMatch(listRes.Output,@"(?im)^ERROR = ")){
    list=listRes.Output;
   }else{
    if(set!=null&&set.Multi)throw Volumes.Incomplete((set.Next==null?"":set.Next+" ")+"7-Zip "+listRes.ExitCode+" "+listRes.Error.Trim());
    throw new Exception("7-Zip "+listRes.ExitCode+" "+listRes.Error.Trim());
   }
  }

  var parsed=ParseListing(list);
  string type=(set??Volumes.Resolve(file,depth==1)).VerifyListing(list,parsed.Type);
  if(string.IsNullOrEmpty(type))
   throw new Exception(Language.T("无法识别压缩包格式","アーカイブ形式を認識できません","Unrecognized archive format"));

  // Deep recursion guard: never unpack plain executables/libraries/documents (e.g. Game.exe = PE).
  if(depth>1&&DeepBlockedTypes.Contains(type))return null;

  ValidateEntries(parsed);

  if(budget!=null)budget.Check(dir,parsed.TotalSize,0);

  Phase(Language.T("正在解压","解凍中","Extracting"));
  currentTotalFiles=parsed.FileCount;
  Interlocked.Exchange(ref currentTotalBytes,parsed.TotalSize);

  bool needPwd=parsed.HeaderEncrypted||parsed.HasEncryptedEntry||knownPwd!=null;
  string extractArgs="x -sns- -bb1 -bsp1 -bso1 -aou -sccUTF-8 -spd -o"+Q(dir)+" -- "+Q(file);
  ProcResult xRes=null;

  if(!needPwd){
   xRes=RunProcess(false,extractArgs,null,dir,null);
   if(xRes.ExitCode!=0&&IsPasswordErrorText(xRes.Error,xRes.Output)){
    ClearDirContents(dir);
    needPwd=true;
   }
  }

  if(needPwd){
   bool extracted=false;
   if(knownPwd!=null){
    xRes=RunProcess(false,extractArgs,knownPwd,dir,null);
    if(xRes.ExitCode==0||(xRes.ExitCode==2&&IsSymlinkPrivilegeOnlyError(xRes.Error))){
     extracted=true;
    }else if(IsPasswordErrorText(xRes.Error,xRes.Output)){
     ClearDirContents(dir);knownPwd=null;
    }
   }
   if(!extracted&&knownPwd==null){
    foreach(string cached in sessionPasswords.ToArray()){
     xRes=RunProcess(false,extractArgs,cached,dir,null);
     if(xRes.ExitCode==0||(xRes.ExitCode==2&&IsSymlinkPrivilegeOnlyError(xRes.Error))){
      extracted=true;knownPwd=cached;break;
     }
     ClearDirContents(dir);
     if(!IsPasswordErrorText(xRes.Error,xRes.Output))break;
    }
   }
   string errHint=null;
   for(int attempt=0;!extracted&&attempt<20;attempt++){
    string pwd=PromptForPassword(file,false,errHint,out customHook);
    if(pwd==null)throw new OperationCanceledException(Language.T("用户取消","キャンセルしました","Cancelled by user"));
    Phase(Language.T("正在解压","解凍中","Extracting"));
    currentTotalFiles=parsed.FileCount;
    Interlocked.Exchange(ref currentTotalBytes,parsed.TotalSize);
    xRes=RunProcess(false,extractArgs,pwd,dir,null);
    if(xRes.ExitCode==0||(xRes.ExitCode==2&&IsSymlinkPrivilegeOnlyError(xRes.Error))){
     RememberPassword(pwd);extracted=true;break;
    }
    ClearDirContents(dir);
    if(IsPasswordErrorText(xRes.Error,xRes.Output)&&!customHook){
     errHint=Language.T("密码错误，请重新输入","パスワードが正しくありません。再入力してください","Incorrect password. Please try again.");
     continue;
    }
    if(IsPasswordErrorText(xRes.Error,xRes.Output))
     throw new Exception(Language.T("密码错误","パスワードが正しくありません","Incorrect password"));
    throw new Exception("7-Zip "+xRes.ExitCode+" "+xRes.Error.Trim());
   }
   if(!extracted)throw new Exception(Language.T("密码错误次数过多","パスワードの入力エラー回数が上限を超えました","Too many incorrect password attempts"));
  }

  if(xRes.ExitCode!=0){
   if(xRes.ExitCode==2&&IsSymlinkPrivilegeOnlyError(xRes.Error)&&parsed.SafeLinks.Count>0){
    MaterializeSafeSymlinks(dir,parsed.SafeLinks);
   }else{
    throw new Exception("7-Zip "+xRes.ExitCode+" "+xRes.Error.Trim());
   }
  }else if(parsed.SafeLinks.Count>0){
   MaterializeSafeSymlinks(dir,parsed.SafeLinks);
  }

  // Legacy non-UTF-8 ZIP mojibake auto-fix (Shift-JIS / GBK / Big5 / EUC-KR / unflagged UTF-8).
  if(type.Equals("zip",StringComparison.OrdinalIgnoreCase)){
   ZipEncoding.FixExtracted(file,dir);
  }

  var direct=LongPath.EnumerateDirect(dir);
  var files=direct.Where(e=>!e.IsDirectory).ToList();

  // Single-file LZ4 frame naming: preserve meaningful extension (e.g. readme.txt.lz4 -> readme.txt),
  // fall back to payload.bin only when the raw name has no extension (e.g. a.lz4 -> payload.bin, compatible with T04).
  if(direct.Count==1&&files.Count==1&&type.Equals("lz4",StringComparison.OrdinalIgnoreCase)){
   string leaf=files[0].Name;
   if(leaf.IndexOf('.')<0){
    string dest=LongPath.Combine(dir,"payload.bin");
    if(!files[0].FullPath.Equals(dest,StringComparison.OrdinalIgnoreCase)){
     LongPath.Move(files[0].FullPath,dest);
     files[0]=new LongPath.EntryInfo{Name="payload.bin",FullPath=dest,IsDirectory=false};
    }
   }
  }

  // Compound tar unpacking ONLY for single-stream compressors (.tar.gz/.tgz/.tbz2/.txz/.tzst/.tlz4/.tliz/.tlz5/.tlz/.taz).
  // Never unwrap an inner .tar inside multi-file containers (zip/7z/rar) in Smart mode.
  if(direct.Count==1&&files.Count==1&&SingleStreamCompressors.Contains(type)
    &&(CompoundTarRegex.IsMatch(file)||HasUstarMagic(files[0].FullPath))){
   string tmp=dir+".tar";
   LongPath.Move(files[0].FullPath,tmp);
   try{Archive(tmp,dir,depth);}
   finally{LongPath.DeleteFile(tmp);}
  }

  // Split of an .enc file (e.g. game.enc.001 + .002): automatically proceed to SSE decrypt.
  if(type.Equals("Split",StringComparison.OrdinalIgnoreCase)&&direct.Count==1&&files.Count==1){
   string merged=files[0].FullPath;
   if(Magic(merged).StartsWith("5353454645",StringComparison.OrdinalIgnoreCase)||merged.EndsWith(".enc",StringComparison.OrdinalIgnoreCase)){
    string tmpEnc=dir+".merged.enc";
    LongPath.Move(merged,tmpEnc);
    try{DecryptSse(tmpEnc,dir,depth);}
    finally{LongPath.DeleteFile(tmpEnc);}
   }
  }

  return type;
 }

 static IEnumerable<string> Walk(string path,string root){
  if(LongPath.IsReparsePoint(path)){
   if(!LongPath.IsReparseInside(path,root))
    throw new Exception(Language.T("拒绝越界重解析点","範囲外の再解析ポイントは許可されていません","Out-of-bounds reparse point blocked"));
   // Do not traverse into symlinked directories to prevent cycles.
   yield break;
  }
  if(LongPath.FileExists(path)){yield return path;yield break;}
  foreach(var child in LongPath.EnumerateDirect(path)){
   if(child.IsReparsePoint){
    if(!LongPath.IsReparseInside(child.FullPath,root))
     throw new Exception(Language.T("拒绝越界重解析点","範囲外の再解析ポイントは許可されていません","Out-of-bounds reparse point blocked"));
    continue;
   }
   if(child.IsDirectory){
    foreach(var f in Walk(child.FullPath,root))yield return f;
   }else{
    yield return child.FullPath;
   }
  }
 }

 static string Magic(string path){
  try{
   byte[] h=new byte[8];
   using(var f=LongPath.OpenRead(path)){
    int got=f.Read(h,0,h.Length);
    if(got<=0)return "";
    return BitConverter.ToString(h,0,got).Replace("-","");
   }
  }catch{return "";}
 }

 static readonly Regex DeepSkipExtRegex=new Regex(
  @"(?i)\.(docx|xlsx|pptx|doc|xls|ppt|od[tps]|epub|apk|jar|xpi|appx|nupkg|vsix|crx|dll|sys|ocx|pdb|so|dylib|pak|asar)$",
  RegexOptions.CultureInvariant);

 static readonly Regex DeepArchiveExtRegex=new Regex(
  @"(?i)\.(zip|zipx|7z|rar|tar|gz|gzip|tgz|tpz|xz|txz|bz2|bzip2|tbz|tbz2|lz4|tlz4|zst|zstd|tzst|tzstd|liz|lizard|tliz|lz5|tlz5|lz|tlz|lzma|lzma86|z|taz|cab|wim|swm|esd|iso|udf|dmg|lzh|lha|arj|cpio|rpm|deb|xar|pkg|xip|vhd|vhdx|vmdk|vdi|qcow|qcow2|squashfs|ppmd|chm|nsis)$",
  RegexOptions.CultureInvariant);

 static readonly Regex DeepArchiveMagicRegex=new Regex(
  @"^(504B0304|504B0506|377ABCAF271C|526172211A07|04224D18|05224D18|06224D18|FD377A585A00|1F8B08|28B52FFD|425A68|4D534346|4D5357494D00|4C5A4950|78617221|EDABEEDB|1F9D)",
  RegexOptions.CultureInvariant);

 static bool IsDeepExeSfx(string path){
  // Quick probe: only unpack .exe inside deep recursion when 7z identifies an embedded archive (not plain PE).
  try{
   var res=RunProcess(false,"l -slt -p\"\" -sccUTF-8 -spd -- "+Q(path),null,null,null);
   if(IsPasswordErrorText(res.Error,res.Output))return true;
   var m=Regex.Match(res.Output,@"(?m)^Type = (\S+)");
   if(!m.Success)return false;
   string t=m.Groups[1].Value;
   return !DeepBlockedTypes.Contains(t);
  }catch{return false;}
 }

 static string NextAvailablePath(string desired,bool isDir){
  string dir=LongPath.DirName(desired);
  string name=LongPath.FileName(desired);
  string stem=name,ext="";
  if(!isDir){
   int dot=name.LastIndexOf('.');
   if(dot>0){stem=name.Substring(0,dot);ext=name.Substring(dot);}
  }
  for(int i=2;i<10000;i++){
   string cand=LongPath.Combine(dir,stem+" ("+i+")"+ext);
   if(!LongPath.Exists(cand))return cand;
  }
  return LongPath.Combine(dir,stem+"-"+Guid.NewGuid().ToString("N").Substring(0,6)+ext);
 }

 static TypeConflictAction ResolveTypeConflict(string existingPath,bool existingIsDir,string incomingPath){
  // If headless test code replaced conflictHandler/fileOverwriteHandler without providing typeConflictHandler,
  // do NOT hang on a GUI dialog and NEVER delete existing directory/file; report a safe error and skip.
  bool headlessOverride=(conflictHandler!=Dialogs.AskTargetConflict||fileOverwriteHandler!=Dialogs.AskFileOverwrite)
   &&typeConflictHandler==Dialogs.AskTypeConflict;
  if(headlessOverride){
   errors.Add(Language.T("类型冲突，拒绝覆盖现有目录或文件：","種別の競合のため既存のフォルダーまたはファイルの上書きを拒否しました：","Type conflict: refused to overwrite existing folder or file: ")+existingPath);
   return TypeConflictAction.Skip;
  }
  asking=true;
  try{return typeConflictHandler(existingPath,existingIsDir,incomingPath);}
  finally{asking=false;}
 }

 static void MergeDirectory(string srcDir,string dstDir,ref FileOverwriteAction sticky,List<string> writtenFiles){
  LongPath.CreateDirectory(dstDir);
  foreach(var entry in LongPath.EnumerateDirect(srcDir)){
   CheckCancelOrPause();
   string dst=LongPath.Combine(dstDir,entry.Name);
   if(entry.IsDirectory&&!entry.IsReparsePoint){
    if(LongPath.FileExists(dst)){
     // Incoming directory vs existing file: NEVER delete existing file and NEVER inherit YesToAll.
     var act=ResolveTypeConflict(dst,false,entry.FullPath);
     if(act==TypeConflictAction.Cancel)throw new OperationCanceledException(Language.T("用户取消","キャンセルしました","Cancelled by user"));
     if(act==TypeConflictAction.Skip){
      LongPath.DeleteRecursive(entry.FullPath);
      continue;
     }
     dst=NextAvailablePath(dst,true);
    }
    MergeDirectory(entry.FullPath,dst,ref sticky,writtenFiles);
    LongPath.DeleteDirectoryEmpty(entry.FullPath);
   }else{
    if(LongPath.DirExists(dst)){
     // Incoming file vs existing directory: NEVER delete existing directory and NEVER inherit YesToAll.
     var act=ResolveTypeConflict(dst,true,entry.FullPath);
     if(act==TypeConflictAction.Cancel)throw new OperationCanceledException(Language.T("用户取消","キャンセルしました","Cancelled by user"));
     if(act==TypeConflictAction.Skip){
      LongPath.DeleteRecursive(entry.FullPath);
      continue;
     }
     dst=NextAvailablePath(dst,false);
     LongPath.Move(entry.FullPath,dst,false);
     if(!entry.IsReparsePoint)writtenFiles.Add(dst);
    }else if(LongPath.FileExists(dst)){
     var act=ResolveFileConflict(dst,entry.FullPath,ref sticky);
     if(act==FileOverwriteAction.Cancel)throw new OperationCanceledException(Language.T("用户取消","キャンセルしました","Cancelled by user"));
     if(act==FileOverwriteAction.No||act==FileOverwriteAction.NoToAll){
      LongPath.DeleteRecursive(entry.FullPath);
      continue;
     }
     if(act==FileOverwriteAction.AutoRename){
      dst=NextAvailablePath(dst,false);
      LongPath.Move(entry.FullPath,dst,false);
     }else{
      LongPath.Move(entry.FullPath,dst,true);
     }
     if(!entry.IsReparsePoint)writtenFiles.Add(dst);
    }else{
     LongPath.Move(entry.FullPath,dst,false);
     if(!entry.IsReparsePoint)writtenFiles.Add(dst);
    }
   }
  }
 }

 static FileOverwriteAction ResolveFileConflict(string existing,string incoming,ref FileOverwriteAction sticky){
  if(sticky==FileOverwriteAction.YesToAll||sticky==FileOverwriteAction.NoToAll)return sticky;
  asking=true;
  FileOverwriteAction act;
  try{act=fileOverwriteHandler(existing,incoming);}
  finally{asking=false;}
  if(act==FileOverwriteAction.YesToAll||act==FileOverwriteAction.NoToAll)sticky=act;
  return act;
 }

 static string CommitOutput(string sourcePath,string stageToClean,string target,bool isDir,List<string> writtenFiles){
  if(!LongPath.Exists(target)){
   LongPath.Move(sourcePath,target,false);
   if(stageToClean!=null&&LongPath.DirExists(stageToClean))LongPath.DeleteDirectoryEmpty(stageToClean);
   writtenFiles.AddRange(Walk(target,target));
   return target;
  }

  bool existingIsDir=LongPath.DirExists(target);
  bool typeMismatch=(existingIsDir!=isDir);

  // Top-level file <-> directory mismatch: never allow overwrite or recursive deletion.
  if(typeMismatch){
   if(conflictHandler!=Dialogs.AskTargetConflict){
    asking=true;
    TargetConflictAction peek;
    try{peek=conflictHandler(target,isDir);}
    finally{asking=false;}
    if(peek==TargetConflictAction.Error)
     throw new Exception(Language.T("目标已存在 ","出力先が既に存在します ","Destination already exists ")+target);
    if(peek==TargetConflictAction.Cancel){
     LongPath.DeleteRecursive(stageToClean??sourcePath);
     throw new OperationCanceledException(Language.T("用户取消","キャンセルしました","Cancelled by user"));
    }
    if(peek==TargetConflictAction.Skip){
     LongPath.DeleteRecursive(stageToClean??sourcePath);
     return null;
    }
    if(peek==TargetConflictAction.AutoRename){
     string renamed=NextAvailablePath(target,isDir);
     LongPath.Move(sourcePath,renamed,false);
     if(stageToClean!=null&&LongPath.DirExists(stageToClean))LongPath.DeleteDirectoryEmpty(stageToClean);
     writtenFiles.AddRange(Walk(renamed,renamed));
     return renamed;
    }
    // Even if caller requested MergeOverwrite on a type mismatch, force safe TypeConflict handling.
   }
   var tc=ResolveTypeConflict(target,existingIsDir,sourcePath);
   if(tc==TypeConflictAction.Cancel){
    LongPath.DeleteRecursive(stageToClean??sourcePath);
    throw new OperationCanceledException(Language.T("用户取消","キャンセルしました","Cancelled by user"));
   }
   if(tc==TypeConflictAction.Skip){
    LongPath.DeleteRecursive(stageToClean??sourcePath);
    return null;
   }
   string renamedTop=NextAvailablePath(target,isDir);
   LongPath.Move(sourcePath,renamedTop,false);
   if(stageToClean!=null&&LongPath.DirExists(stageToClean))LongPath.DeleteDirectoryEmpty(stageToClean);
   writtenFiles.AddRange(Walk(renamedTop,renamedTop));
   return renamedTop;
  }

  asking=true;
  TargetConflictAction action;
  try{action=conflictHandler(target,isDir);}
  finally{asking=false;}

  if(action==TargetConflictAction.Error){
   throw new Exception(Language.T("目标已存在 ","出力先が既に存在します ","Destination already exists ")+target);
  }
  if(action==TargetConflictAction.Cancel){
   LongPath.DeleteRecursive(stageToClean??sourcePath);
   throw new OperationCanceledException(Language.T("用户取消","キャンセルしました","Cancelled by user"));
  }
  if(action==TargetConflictAction.Skip){
   LongPath.DeleteRecursive(stageToClean??sourcePath);
   return null;
  }
  if(action==TargetConflictAction.AutoRename){
   string renamed=NextAvailablePath(target,isDir);
   LongPath.Move(sourcePath,renamed,false);
   if(stageToClean!=null&&LongPath.DirExists(stageToClean))LongPath.DeleteDirectoryEmpty(stageToClean);
   writtenFiles.AddRange(Walk(renamed,renamed));
   return renamed;
  }
  // MergeOverwrite (same type guaranteed: dir+dir or file+file)
  FileOverwriteAction sticky=(FileOverwriteAction)(-1);
  if(isDir){
   MergeDirectory(sourcePath,target,ref sticky,writtenFiles);
   LongPath.DeleteRecursive(stageToClean??sourcePath);
   return target;
  }else{
   var act=ResolveFileConflict(target,sourcePath,ref sticky);
   if(act==FileOverwriteAction.Cancel){
    LongPath.DeleteRecursive(stageToClean??sourcePath);
    throw new OperationCanceledException(Language.T("用户取消","キャンセルしました","Cancelled by user"));
   }
   if(act==FileOverwriteAction.No||act==FileOverwriteAction.NoToAll){
    LongPath.DeleteRecursive(stageToClean??sourcePath);
    return null;
   }
   if(act==FileOverwriteAction.AutoRename){
    string renamed=NextAvailablePath(target,false);
    LongPath.Move(sourcePath,renamed,false);
    if(stageToClean!=null&&LongPath.DirExists(stageToClean))LongPath.DeleteDirectoryEmpty(stageToClean);
    writtenFiles.Add(renamed);
    return renamed;
   }
   LongPath.Move(sourcePath,target,true);
   if(stageToClean!=null&&LongPath.DirExists(stageToClean))LongPath.DeleteDirectoryEmpty(stageToClean);
   writtenFiles.Add(target);
   return target;
  }
 }

 internal static void Extract(string path,bool deep,int depth=1){
  string stage=null;Mutex gate=null;bool acquired=false;
  try{
   CheckCancelOrPause();
   path=LongPath.FullPath(path);
   var set=Volumes.Resolve(path,depth==1);
   path=set.Entry;
   if(!seen.Add(path))return;

   if(set.Multi){
    // Explorer may launch a process per selected volume.
    using(var hash=SHA256.Create()){
     string id=BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(path.ToUpperInvariant())));
     gate=new Mutex(false,@"Local\GalUnzipTools.Vol."+id);
    }
    try{acquired=gate.WaitOne(0);}catch(AbandonedMutexException){acquired=true;}
    if(!acquired)return;
    set.Check();
   }

   string sig=Magic(path);
   bool enc=!set.Multi&&(sig.StartsWith("5353454645",StringComparison.OrdinalIgnoreCase)||Regex.IsMatch(path,@"(?i)\.enc$"));

   if(depth>1){
    if(DeepSkipExtRegex.IsMatch(path))return;
    if(!set.Multi&&!enc){
     bool maybe=DeepArchiveExtRegex.IsMatch(path)||DeepArchiveMagicRegex.IsMatch(sig)||HasUstarMagic(path);
     if(!maybe&&path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)&&sig.StartsWith("4D5A",StringComparison.OrdinalIgnoreCase)){
      maybe=IsDeepExeSfx(path);
     }
     if(!maybe)return;
    }
   }

   if(depth>limit)throw new Exception(Language.T("超过最大深度 ","最大階層数を超えました ","Maximum depth exceeded ")+limit);

   string parent=LongPath.DirName(path);
   string rawStem=set.Stem??Regex.Replace(LongPath.FileNameWithoutExt(path),@"(?i)\.tar$","");
   string stem=SanitizeNameForOutput(rawStem);

   current=string.Format(Language.T("第 {0} 层","第 {0} 階層","Level {0}"),depth)+"   ·   "+LongPath.FileName(path);
   Phase(enc?Language.T("准备解密 ENC","ENC 復号の準備中","Preparing to decrypt ENC"):Language.T("正在检查压缩包","アーカイブを確認中","Checking archive"));

   budget=null;
   if(deep){
    string volume=LongPath.PathRoot(parent);
    if(!budgets.TryGetValue(volume,out budget))budgets[volume]=budget=new Budget(Available(parent));
    budget.Check(parent,0,0);
   }

   stage=LongPath.Combine(parent,".gut-"+Guid.NewGuid().ToString("N"));
   LongPath.CreateDirectory(stage);

   if(enc){
    if(LongPath.FileLength(path)<8)throw new Exception(Language.T("ENC 损坏：头部截断","ENC ヘッダーが不完全です","Truncated ENC header"));
    DecryptSse(path,stage,depth);
   }else{
    string extractedType=Archive(path,stage,depth,set);
    if(extractedType==null){
     // Skipped non-archive executable/document during deep recursion
     LongPath.DeleteRecursive(stage);stage=null;return;
    }
   }

   CheckCancelOrPause();
   Phase(Language.T("正在检查解压结果","解凍結果を確認中","Checking extracted files"));
   var items=LongPath.EnumerateDirect(stage);
   if(items.Count==0)throw new Exception(Language.T("无输出","ファイルが出力されませんでした","No files were extracted"));

   // Validate all extracted paths remain inside stage (and no escaping reparse points)
   Walk(stage,stage).Count();

   bool singleDir=items.Count==1&&items[0].IsDirectory&&!items[0].IsReparsePoint;
   bool singleFile=items.Count==1&&!items[0].IsDirectory&&!items[0].IsReparsePoint
    &&set.Multi&&!set.KnownNumeric; // Generic binary .001/.002 merge produces a single restored file directly
   string sourceToMove=singleDir?items[0].FullPath:singleFile?items[0].FullPath:stage;
   string targetName=singleDir?items[0].Name:singleFile?items[0].Name:stem;
   string target=LongPath.Combine(parent,targetName);
   string stageToClean=(singleDir||singleFile)?stage:null;

   var writtenFiles=new List<string>();
   string finalTarget=CommitOutput(sourceToMove,stageToClean,target,!singleFile,writtenFiles);
   stage=null;

   // Only recurse into files actually written by this extraction, never pre-existing unrelated files in merged dirs.
   if(deep&&finalTarget!=null&&writtenFiles.Count>0){
    foreach(var file in writtenFiles.ToArray()){
     CheckCancelOrPause();
     Phase(Language.T("正在查找嵌套压缩包","入れ子のアーカイブを検索中","Looking for nested archives"));
     Extract(file,true,depth+1);
    }
   }
  }catch(OperationCanceledException ce){
   if(stage!=null&&LongPath.DirExists(stage))try{LongPath.DeleteRecursive(stage);stage=null;}catch{}
   // Record cancellation only on user-cancel of individual password prompt if not global abort, or always for test visibility.
   errors.Add(string.Format(Language.T("第 {0} 层","第 {0} 階層","Level {0}"),depth)+" "+path+" — "+ce.Message);
  }catch(Exception e){
   if(cancelled&&stage!=null&&LongPath.DirExists(stage))try{LongPath.DeleteRecursive(stage);stage=null;}catch{}
   errors.Add(string.Format(Language.T("第 {0} 层","第 {0} 階層","Level {0}"),depth)+" "+path+" — "+e.Message+(stage!=null&&LongPath.DirExists(stage)?Language.T("\n未完成，隔离目录 ","\n未完了。一時フォルダー ","\nIncomplete. Staging folder ")+stage:""));
  }finally{
   if(depth==1)budget=null;
   if(gate!=null){if(acquired)gate.ReleaseMutex();gate.Dispose();}
  }
 }

 [STAThread] static int Main(string[] a){
  if(a.Length<2)return 1;
  LongPath.EnableDotNetLongPaths();
  ResetControlState();
  int value;string config=Path.Combine(home,"depth.txt");
  if(File.Exists(config)&&int.TryParse(File.ReadAllText(config),out value)&&value>0&&value<=100)limit=value;
  Language.Load(home);Language.Refresh(home);Phase(Language.T("准备中","準備中","Preparing"));Application.EnableVisualStyles();
  var ui=new Thread(()=>Dialogs.RunProgressLoop(a[0]=="deep"));
  ui.SetApartmentState(ApartmentState.STA);
  ui.Start();
  try{
   foreach(string path in a.Skip(1)){
    if(cancelled)break;
    Extract(path,a[0]=="deep");
   }
  }finally{
   finished=true;ui.Join();
   sessionPasswords.Clear();
  }
  if(errors.Count>0&&!cancelled)Dialogs.ShowErrors(errors);
  return errors.Count==0?0:1;
 }
}
