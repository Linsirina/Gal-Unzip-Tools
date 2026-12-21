using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Security.Cryptography;

class Gut {
 // One extraction at a time per process. The UI samples state, never blocks the pipes.
 static volatile string current="",phase="";
 static volatile int percent=-1;
 static volatile bool asking,finished;
 static void Phase(string text){percent=-1;phase=text;}
 static async System.Threading.Tasks.Task<string> ReadProgress(StreamReader input){
  char[] chunk=new char[2048];
  int value=0,digits=0,n;
  while((n=await input.ReadAsync(chunk,0,chunk.Length).ConfigureAwait(false))>0){
   for(int i=0;i<n;i++){
    char c=chunk[i];
    if(c>='0'&&c<='9'){
     if(++digits<=3)value=value*10+c-'0';
    }else{
     if(c=='%'&&digits>0&&digits<=3&&value<=100)percent=value;
     value=digits=0;
    }
   }
  }
  return "";
 }
 static void Display(bool deep){
  using(var context=new ApplicationContext())
  using(var timer=new Timer{Interval=100})
  using(var form=new Form{Text=(Language.Menu(deep))+" · Gal Unzip Tools",
    StartPosition=FormStartPosition.CenterScreen,ClientSize=new System.Drawing.Size(490,133),
    FormBorderStyle=FormBorderStyle.FixedSingle,MaximizeBox=false,BackColor=System.Drawing.Color.White}){
   var title=new Label{Left=20,Top=16,Width=356,Height=26,Font=new System.Drawing.Font("Microsoft YaHei UI",11,System.Drawing.FontStyle.Bold)};
   var amount=new Label{Left=381,Top=19,Width=88,Height=23,TextAlign=System.Drawing.ContentAlignment.TopRight};
   var line=new Label{Left=21,Top=54,Width=448,Height=22,UseMnemonic=false,AutoEllipsis=true};
   var bar=new ProgressBar{Left=22,Top=90,Width=446,Height=17,MarqueeAnimationSpeed=28};
   form.Controls.AddRange(new Control[]{title,line,amount,bar});
   form.FormClosing+=delegate(object sender,FormClosingEventArgs e){
    if(!finished&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;form.WindowState=FormWindowState.Minimized;}
   };
   var delay=Stopwatch.StartNew();
   timer.Tick+=delegate{
    if(finished){context.ExitThread();return;}
    if(asking){form.Hide();delay.Restart();return;}
    if(delay.ElapsedMilliseconds<300)return;
    int pct=percent;
    title.Text=phase;line.Text=current;
    bar.Style=pct<0?ProgressBarStyle.Marquee:ProgressBarStyle.Continuous;
    if(pct>=0)bar.Value=pct;
    amount.Text=pct<0?Language.T("处理中","処理中","Working"):pct+"%";
    if(!form.Visible)form.Show();
   };
   timer.Start();Application.Run(context);
  }
 }
 internal static string home=AppDomain.CurrentDomain.BaseDirectory;
 static UTF8Encoding utf=new UTF8Encoding(false,true);
 internal static Func<string,string> prompt=Ask;
 internal static List<string> errors=new List<string>();
 static HashSet<string> seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
 internal static int limit=10;
 // One budget per destination volume, shared across branches in this invocation.
 [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
 static extern bool GetDiskFreeSpaceEx(string dir,out long available,out long total,out long unused);
 internal static Func<string,long> Available=delegate(string dir){
  long free,total,unused;
  if(!GetDiskFreeSpaceEx(dir,out free,out total,out unused))throw new System.ComponentModel.Win32Exception();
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
 static long Size(string dir){return Walk(dir).Sum(f=>new FileInfo(f).Length);}
 static void Guard(Process p,string dir){
  try{
   while(!p.WaitForExit(250)){
    budget.Check(dir,0,0);
    try{budget.Check(dir,0,Size(dir));}
    catch(FileNotFoundException){} // backend renamed a temporary file
   }
  }catch{
   if(!p.HasExited){p.Kill();p.WaitForExit();}
   throw;
  }finally{
   budget.used=checked(budget.used+Size(dir));
  }
  budget.Check(dir,0,0);
 }
 internal static string Ask(string path){
  using(var f=new Form{Text=Language.T("SSE 解密","SSE 復号","SSE Decryption"),Width=540,Height=245,StartPosition=FormStartPosition.CenterScreen,TopMost=true}){
   var t=new TextBox{Left=15,Top=50,Width=490,PasswordChar='●',ImeMode=ImeMode.NoControl};
   var show=new CheckBox{Left=15,Top=82,Width=490,Text=Language.T("显示密码（启用输入法）","パスワードを表示（IME を有効にする）","Show password (enable IME)")};
   show.CheckedChanged+=delegate{t.PasswordChar=show.Checked?'\0':'●';t.Focus();};
   var ok=new Button{Left=300,Top=151,Width=96,Height=30,Text=Language.T("解密","復号","Decrypt"),DialogResult=DialogResult.OK};
   var cancel=new Button{Left=405,Top=151,Width=100,Height=30,Text=Language.T("取消","キャンセル","Cancel"),DialogResult=DialogResult.Cancel};
   f.Controls.AddRange(new Control[]{t,new Label{Text=path,UseMnemonic=false,Left=15,Top=8,Height=40,Width=490},show,new Label{Left=15,Top=112,Width=490,Height=36,Text=Language.T("输入中文密码时请勾选显示密码","日本語や中国語を入力するには「パスワードを表示」にチェックしてください。","Select Show password to enter Chinese or Japanese text.")},ok,cancel});
   f.AcceptButton=ok;f.CancelButton=cancel;
   return f.ShowDialog()==DialogResult.OK?t.Text:null;
  }
 }
 static string Q(string s){return "\""+s+"\"";}
 [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
 static extern bool CreateHardLink(string link,string original,IntPtr unused);
 // JRE 21 on Windows may replace characters outside the ANSI code page in argv.
 // Use Unicode filesystem calls and pass only ASCII relative names to the JVM.
 static void Decrypt(string path,string stage,string password){
  string work=stage+"-sse";
  string alias=Path.Combine(work,"input.enc"),jar=Path.Combine(work,"ssefenc.jar");
  string source=Path.Combine(home,"ssefenc.jar");
  if(!File.Exists(source))throw new IOException(Language.T("SSE 组件缺失","SSE が見つかりません","SSE component missing"));
  if(Directory.Exists(work))throw new IOException(Language.T("临时目录已存在","一時フォルダーが既に存在します","Temporary directory already exists"));
  Directory.CreateDirectory(work);
  bool linked=false,copiedJar=false;
  try{
   File.Copy(source,jar);copiedJar=true;
   if(!CreateHardLink(alias,path,IntPtr.Zero)){
    long length=new FileInfo(path).Length;
    if(Available(work)<length+(budget==null?0:budget.reserve))throw new IOException(Language.T("无法创建硬链接，临时副本空间不足","ハードリンクを作成できず、一時コピー用の空き容量も不足しています","Cannot create a hard link. Insufficient space for a temporary copy."));
    File.Copy(path,alias);
   }
   linked=true;
   Phase(Language.T("正在解密 ENC","ENC を復号中","Decrypting ENC"));
   Run("-Dfile.encoding=UTF-8 -Dstderr.encoding=UTF-8 -jar ssefenc.jar dec --no-repair -o ../"+Path.GetFileName(stage)+" input.enc",password,budget==null?null:stage,work);
  }finally{
   if(linked)File.Delete(alias);
   if(copiedJar)File.Delete(jar);
   if(Directory.GetFileSystemEntries(work).Length==0)Directory.Delete(work);
  }
 }
 internal static string Run(string args,string password=null,string destination=null,string cwd=null){
  bool java=password!=null;
  byte[] data=null;
  if(java){
   if(password.IndexOfAny(new[]{'\r','\n','\0'})>=0 || password.Length==0)throw new Exception(Language.T("密码为空或包含非法换行/空字符","パスワードが空か、改行またはヌル文字を含んでいます","Password is empty or contains a line break or null character"));
   try{data=utf.GetBytes(password+"\n");}catch{throw new Exception(Language.T("密码编码失败","パスワードの文字変換に失敗しました","Password encoding failed"));}
  }
  var si=new ProcessStartInfo(Path.Combine(home,java?@"jre\bin\java.exe":"7z.exe"),args){
   WorkingDirectory=cwd??home,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
   RedirectStandardOutput=true,RedirectStandardError=true,StandardErrorEncoding=Encoding.UTF8,StandardOutputEncoding=Encoding.UTF8};
  using(var p=new Process{StartInfo=si}){
   // .NET Framework can emit a preamble when it creates StandardInput.
   // Keep a redirected UTF-8 console from prepending BOM to an SSE password.
   if(java && Console.InputEncoding.GetPreamble().Length!=0){
    try{Console.InputEncoding=new UTF8Encoding(false);}
    catch(IOException){throw new Exception(Language.T("密码管道无法切换至无 BOM 编码","BOM なしの入力に切り替えられません","Cannot switch password input to BOM-free encoding"));}
   }
   try{p.Start();}catch{throw new Exception(java?Language.T("SSE 启动失败","SSE を起動できません","Could not start SSE"):Language.T("7-Zip 启动失败","7-Zip を起動できません","Could not start 7-Zip"));}
   bool unpack=args.StartsWith("x ");
   var output=java||unpack?ReadProgress(p.StandardOutput):p.StandardOutput.ReadToEndAsync();
   var err=p.StandardError.ReadToEndAsync();
   if(java)try{p.StandardInput.BaseStream.Write(data,0,data.Length);}catch{throw new Exception(Language.T("密码管道传递失败","パスワードの転送に失敗しました","Password transfer failed"));}finally{Array.Clear(data,0,data.Length);}
   p.StandardInput.Close();if(destination==null)p.WaitForExit();else Guard(p,destination);
   System.Threading.Tasks.Task.WaitAll(output,err);
   int n=p.ExitCode;
   if(n!=0){
    if(!java){
     if(args.StartsWith("l ")){
      var missing=Regex.Match(output.Result,@"(?im)^ERROR = Missing volume\s*:\s*([^\r\n]+)");
      if(missing.Success)throw Volumes.Missing(missing.Groups[1].Value);
     }
     throw new Exception("7-Zip "+n+" "+err.Result.Trim());
    }
    throw new Exception(n==3?Language.T("密码错误或 ENC 无效 (3)","パスワードが違うか、ENC が無効です (3)","Incorrect password or invalid ENC (3)"):n==6||n==7?Language.T("ENC 损坏 (","ENC の破損 (","Damaged ENC (")+n+")":n==1?(err.Result.IndexOf("file not found",StringComparison.OrdinalIgnoreCase)>=0?Language.T("SSE 无法访问输入文件，请检查路径","入力ファイルにアクセスできません。パスを確認してください","SSE cannot access the input file. Check its path."):Language.T("SSE 启动或参数失败 (1)","SSE の起動または引数のエラー (1)","SSE startup or argument error (1)")):Language.T("SSE 解包失败 ","SSE 復号エラー ","SSE extraction failed ")+n);
   }
   return output.Result;
  }
 }
 static void Validate(string name){
  foreach(string part in name.Replace('/','\\').TrimEnd('\\').Split('\\'))
   if(part.Length==0||part.TrimEnd(' ','.')!=part||part.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
     Regex.IsMatch(part,@"^(con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³]) *(\.|$)",RegexOptions.IgnoreCase))
    throw new Exception(Language.T("不安全路径 ","安全でないパス ","Unsafe path ")+name);
 }
 static void Archive(string file,string dir,Volumes set=null){
  string list;
  try{list=Run("l -slt -sccUTF-8 -spd -- "+Q(file));}
  catch(Exception e){
   if(set==null||!set.Multi||!e.Message.StartsWith("7-Zip "))throw;
   throw Volumes.Incomplete((set.Next==null?"":set.Next+" ")+e.Message);
  }
  string type=Regex.Match(list,@"(?m)^Type = (\S+)").Groups[1].Value;
  type=(set??Volumes.Resolve(file)).VerifyListing(list,type);
  if(!Regex.IsMatch(type,@"(?i)^(7z|zip|rar5?|tar|gzip|xz|lz4|bzip2|zstd|cab|wim|iso|lzh|arj|cpio|lzma|lzip|z|nsis|chm|udf|ar|rpm|deb)$"))throw new Exception(Language.T("未启用格式 ","未対応の形式 ","Unsupported format ")+type);
  if(Regex.IsMatch(list,@"(?im)^(Symbolic Link|Hard Link|Copy Link) = [^\r\n]+|^(Anti|Alternate Stream|Encrypted) = \+|^(Mode|Attributes) = (.* )?l[rwx-]"))throw new Exception(Language.T("拒绝链接、加密条目或特殊流","リンク、暗号化項目、特殊ストリームは展開できません","Links, encrypted entries and special streams are blocked"));
  foreach(Match m in Regex.Matches(list,@"(?m)^Path = ([^\r\n]+)").Cast<Match>().Skip(1))Validate(m.Groups[1].Value);
  if(budget!=null){
   long estimate=Regex.Matches(list.Substring(Math.Max(0,list.IndexOf("----------",StringComparison.Ordinal))),@"(?m)^Size = (\d+)").Cast<Match>().Sum(m=>long.Parse(m.Groups[1].Value));
   budget.Check(dir,estimate,0);
  }
  Phase(Language.T("正在解压","解凍中","Extracting"));
  Run("x -bsp1 -bso0 -bb0 -aou -sccUTF-8 -spd -o"+Q(dir)+" -- "+Q(file),null,budget==null?null:dir);
  var files=Directory.GetFiles(dir);
  if(files.Length==1 && type=="lz4"){
   string dest=Path.Combine(dir,"payload.bin");
   if(files[0]!=dest)File.Move(files[0],dest);
   files[0]=dest;
  }
  if(files.Length==1 && type!="tar" && Regex.IsMatch(file,@"(?i)(\.tar\.(gz|xz|bz2|lz4|zst[d]?)|\.t(gz|xz|bz2|lz4|zstd))$")){
   string tmp=dir+".tar";
   File.Move(files[0],tmp);
   Archive(tmp,dir);
   File.Delete(tmp);
  }
 }
 static IEnumerable<string> Walk(string path){
  if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new Exception(Language.T("拒绝重解析点","再解析ポイントは許可されていません","Reparse points are blocked"));
  if(File.Exists(path)){yield return path;yield break;}
  foreach(var child in Directory.GetFileSystemEntries(path))
   foreach(var file in Walk(child))yield return file;
 }
 static string Magic(string path){
  byte[] h=new byte[6];using(var f=File.OpenRead(path))f.Read(h,0,6);
  return BitConverter.ToString(h).Replace("-","");
 }
 internal static void Extract(string path,bool deep,int depth=1){
  string stage=null;System.Threading.Mutex gate=null;bool acquired=false;
  try{
   path=Path.GetFullPath(path);
   var set=Volumes.Resolve(path);

   path=set.Entry;
   if(!seen.Add(path))return;
   if(set.Multi){
    // Explorer may launch a process per selected volume.
    using(var hash=SHA256.Create()){
     string id=BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(path.ToUpperInvariant())));
     gate=new System.Threading.Mutex(false,@"Local\GalUnzipTools.Vol."+id);
    }
    try{acquired=gate.WaitOne(0);}catch(System.Threading.AbandonedMutexException){acquired=true;}
    if(!acquired)return;
    set.Check();
   }
   string sig=Magic(path);
   bool enc=sig.StartsWith("5353454645")||Regex.IsMatch(path,@"(?i)\.enc$");
   if(depth>1&&!set.Multi&&!enc&&!Regex.IsMatch(sig,"^(504B0304|377ABCAF271C|52617221|04224D18|FD377A585A00|1F8B08|28B52FFD|425A68)")&&
    !Regex.IsMatch(path,@"(?i)\.(zip|7z|rar|tar|gz|tgz|xz|txz|bz2|lz4|tlz4|zst[d]?|cab|wim|iso|lzh|arj|cpio|lzma|lz|z|rpm|deb)$"))return;
   if(depth>1&&Regex.IsMatch(path,@"(?i)\.(docx|xlsx|pptx|apk|jar|od[tps]|epub)$"))return;
   if(depth>limit)throw new Exception(Language.T("超过最大深度 ","最大階層数を超えました ","Maximum depth exceeded ")+limit);
   string parent=Path.GetDirectoryName(path);
   string stem=set.Stem??Regex.Replace(Path.GetFileNameWithoutExtension(path),@"(?i)\.tar$","");
   if(stem=="")stem="output";
   Validate(stem);
   current=string.Format(Language.T("第 {0} 层","第 {0} 階層","Level {0}"),depth)+"   ·   "+Path.GetFileName(path);
   Phase(enc?Language.T("准备解密 ENC","ENC 復号の準備中","Preparing to decrypt ENC"):Language.T("正在检查压缩包","アーカイブを確認中","Checking archive"));
   string pwd=null;
   if(enc){
    asking=true;try{pwd=prompt(path);}finally{asking=false;}if(pwd==null)throw new OperationCanceledException(Language.T("用户取消","キャンセルしました","Cancelled by user"));
   }
   budget=null;
   if(deep){
    string volume=Path.GetPathRoot(parent);
    if(!budgets.TryGetValue(volume,out budget))budgets[volume]=budget=new Budget(Available(parent));
    budget.Check(parent,0,0);
   }
   stage=Path.Combine(parent,".gut-"+Guid.NewGuid().ToString("N"));
   Directory.CreateDirectory(stage);
   if(enc && new FileInfo(path).Length<8)throw new Exception(Language.T("ENC 损坏：头部截断","ENC ヘッダーが不完全です","Truncated ENC header"));
   if(enc)Decrypt(path,stage,pwd);
   else Archive(path,stage,set);
   Phase(Language.T("正在检查解压结果","解凍結果を確認中","Checking extracted files"));
   var items=Directory.GetFileSystemEntries(stage);
   if(items.Length==0)throw new Exception(Language.T("无输出","ファイルが出力されませんでした","No files were extracted"));
   Walk(stage).Count();
   bool single=items.Length==1&&Directory.Exists(items[0]);
   string target=Path.Combine(parent,single?Path.GetFileName(items[0]):stem);
   if(File.Exists(target)||Directory.Exists(target))throw new Exception(Language.T("目标已存在 ","出力先が既に存在します ","Destination already exists ")+target);
   Directory.Move(single?items[0]:stage,target);
   if(single)Directory.Delete(stage);
   stage=null;
   if(deep)foreach(var file in Walk(target).ToArray()){Phase(Language.T("正在查找嵌套压缩包","入れ子のアーカイブを検索中","Looking for nested archives"));Extract(file,true,depth+1);}
  }catch(Exception e){
   errors.Add(string.Format(Language.T("第 {0} 层","第 {0} 階層","Level {0}"),depth)+" "+path+" — "+e.Message+(stage!=null&&Directory.Exists(stage)?Language.T("\n未完成，隔离目录 ","\n未完了。一時フォルダー ","\nIncomplete. Staging folder ")+stage:""));
  }finally{if(gate!=null){if(acquired)gate.ReleaseMutex();gate.Dispose();}}
 }
 [STAThread] static int Main(string[] a){
  if(a.Length<2)return 1;
  int value;string config=Path.Combine(home,"depth.txt");
  if(File.Exists(config)&&int.TryParse(File.ReadAllText(config),out value)&&value>0&&value<=100)limit=value;
  Language.Load(home);Language.Refresh(home);Phase(Language.T("准备中","準備中","Preparing"));Application.EnableVisualStyles();
  var ui=new System.Threading.Thread(()=>Display(a[0]=="deep"));
  ui.SetApartmentState(System.Threading.ApartmentState.STA);
  ui.Start();
  try{foreach(string path in a.Skip(1))Extract(path,a[0]=="deep");}
  finally{finished=true;ui.Join();}
  if(errors.Count>0)MessageBox.Show(string.Join("\n",errors),"Gal Unzip Tools");
  return errors.Count==0?0:1;
 }
}









