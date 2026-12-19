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
    throw new IOException("磁盘空间不足，可用 "+free+" 字节，需预留 "+reserve+" 字节");
   if(actual>capacity-used || pending>capacity-used-actual)
    throw new IOException("累计解压体积超限，已用 "+used+" 字节，预算 "+capacity+" 字节");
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
  using(var f=new Form{Text="SSE 解密",Width=490,Height=215,StartPosition=FormStartPosition.CenterScreen,TopMost=true}){
   var t=new TextBox{Left=15,Top=50,Width=440,PasswordChar='●',ImeMode=ImeMode.NoControl};
   var show=new CheckBox{Left=15,Top=90,Width=210,Text="显示密码（启用输入法）"};
   show.CheckedChanged+=delegate{t.PasswordChar=show.Checked?'\0':'●';t.Focus();};
   var ok=new Button{Left=290,Top=125,Text="解密",DialogResult=DialogResult.OK};
   var cancel=new Button{Left=380,Top=125,Text="取消",DialogResult=DialogResult.Cancel};
   f.Controls.AddRange(new Control[]{t,new Label{Text=path,UseMnemonic=false,Left=15,Top=8,Height=40,Width=440},show,new Label{Left=230,Top=94,AutoSize=true,Text="输入中文密码时请勾选"},ok,cancel});
   f.AcceptButton=ok;f.CancelButton=cancel;
   return f.ShowDialog()==DialogResult.OK?t.Text:null;
  }
 }
 static string Q(string s){return "\""+s+"\"";}
 internal static string Run(string args,string password=null,string destination=null){
  bool java=password!=null;
  byte[] data=null;
  if(java){
   if(password.IndexOfAny(new[]{'\r','\n','\0'})>=0 || password.Length==0)throw new Exception("密码为空或包含非法换行/空字符");
   try{data=utf.GetBytes(password+"\n");}catch{throw new Exception("密码编码失败");}
  }
  var si=new ProcessStartInfo(Path.Combine(home,java?@"jre\bin\java.exe":"7z.exe"),args){
   WorkingDirectory=home,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
   RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8};
  using(var p=new Process{StartInfo=si}){
   try{p.Start();}catch{throw new Exception(java?"SSE 启动失败":"7-Zip 启动失败");}
   var output=p.StandardOutput.ReadToEndAsync();var err=p.StandardError.ReadToEndAsync();
   if(java)try{p.StandardInput.BaseStream.Write(data,0,data.Length);}catch{throw new Exception("密码管道传递失败");}finally{Array.Clear(data,0,data.Length);}
   p.StandardInput.Close();if(destination==null)p.WaitForExit();else Guard(p,destination);
   int n=p.ExitCode;
   if(n!=0){
    if(!java)throw new Exception("7-Zip "+n+" "+err.Result.Trim());
    throw new Exception(n==3?"密码错误或 ENC 无效 (3)":n==6||n==7?"ENC 损坏 ("+n+")":n==1?"SSE 启动或参数失败":"SSE 解包失败 "+n);
   }
   return output.Result;
  }
 }
 static void Validate(string name){
  foreach(string part in name.Replace('/','\\').TrimEnd('\\').Split('\\'))
   if(part.Length==0||part.TrimEnd(' ','.')!=part||part.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
     Regex.IsMatch(part,@"^(con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³]) *(\.|$)",RegexOptions.IgnoreCase))
    throw new Exception("不安全路径 "+name);
 }
 static void Archive(string file,string dir){
  string list=Run("l -slt -sccUTF-8 -spd -- "+Q(file));
  string type=Regex.Match(list,@"(?m)^Type = (\S+)").Groups[1].Value;
  if(!Regex.IsMatch(type,@"(?i)^(7z|zip|rar5?|tar|gzip|xz|lz4|bzip2|zstd|cab|wim|iso|lzh|arj|cpio|lzma|lzip|z|nsis|chm|udf|ar|rpm|deb)$"))throw new Exception("未启用格式 "+type);
  if(Regex.IsMatch(list,@"(?im)^(Symbolic Link|Hard Link|Copy Link) = [^\r\n]+|^(Anti|Alternate Stream|Encrypted) = \+|^(Mode|Attributes) = (.* )?l[rwx-]"))throw new Exception("拒绝链接、加密条目或特殊流");
  foreach(Match m in Regex.Matches(list,@"(?m)^Path = ([^\r\n]+)").Cast<Match>().Skip(1))Validate(m.Groups[1].Value);
  if(budget!=null){
   long estimate=Regex.Matches(list,@"(?m)^Size = (\d+)").Cast<Match>().Sum(m=>long.Parse(m.Groups[1].Value));
   budget.Check(dir,estimate,0);
  }
  Run("x -aou -sccUTF-8 -spd -o"+Q(dir)+" -- "+Q(file),null,budget==null?null:dir);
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
  if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new Exception("拒绝重解析点");
  if(File.Exists(path)){yield return path;yield break;}
  foreach(var child in Directory.GetFileSystemEntries(path))
   foreach(var file in Walk(child))yield return file;
 }
 static string Magic(string path){
  byte[] h=new byte[6];using(var f=File.OpenRead(path))f.Read(h,0,6);
  return BitConverter.ToString(h).Replace("-","");
 }
 internal static void Extract(string path,bool deep,int depth=1){
  string stage=null;
  try{
   path=Path.GetFullPath(path);
   if(!seen.Add(path))return;
   string sig=Magic(path);
   bool enc=sig.StartsWith("5353454645")||Regex.IsMatch(path,@"(?i)\.enc$");
   if(depth>1&&!enc&&!Regex.IsMatch(sig,"^(504B0304|377ABCAF271C|52617221|04224D18|FD377A585A00|1F8B08|28B52FFD|425A68)")&&
    !Regex.IsMatch(path,@"(?i)\.(zip|7z|rar|tar|gz|tgz|xz|txz|bz2|lz4|tlz4|zst[d]?|cab|wim|iso|lzh|arj|cpio|lzma|lz|z|rpm|deb)$"))return;
   if(depth>1&&Regex.IsMatch(path,@"(?i)\.(docx|xlsx|pptx|apk|jar|od[tps]|epub)$"))return;
   if(depth>limit)throw new Exception("超过最大深度 "+limit);
   string parent=Path.GetDirectoryName(path);
   string stem=Regex.Replace(Path.GetFileNameWithoutExtension(path),@"(?i)\.tar$","");
   if(stem=="")stem="output";
   Validate(stem);
   string pwd=null;
   if(enc){
    pwd=prompt(path);if(pwd==null)throw new OperationCanceledException("用户取消");
   }
   budget=null;
   if(deep){
    string volume=Path.GetPathRoot(parent);
    if(!budgets.TryGetValue(volume,out budget))budgets[volume]=budget=new Budget(Available(parent));
    budget.Check(parent,0,0);
   }
   stage=Path.Combine(parent,".gut-"+Guid.NewGuid().ToString("N"));
   Directory.CreateDirectory(stage);
   if(enc && new FileInfo(path).Length<8)throw new Exception("ENC 损坏：头部截断");
   if(enc)Run("-Dfile.encoding=UTF-8 -jar ssefenc.jar dec --no-repair -o "+Q(stage)+" "+Q(path),pwd,budget==null?null:stage);
   else Archive(path,stage);
   var items=Directory.GetFileSystemEntries(stage);
   if(items.Length==0)throw new Exception("无输出");
   Walk(stage).Count();
   bool single=items.Length==1&&Directory.Exists(items[0]);
   string target=Path.Combine(parent,single?Path.GetFileName(items[0]):stem);
   if(File.Exists(target)||Directory.Exists(target))throw new Exception("目标已存在 "+target);
   Directory.Move(single?items[0]:stage,target);
   if(single)Directory.Delete(stage);
   stage=null;
   if(deep)foreach(var file in Walk(target).ToArray())Extract(file,true,depth+1);
  }catch(Exception e){
   errors.Add("第 "+depth+" 层 "+path+" — "+e.Message+(stage!=null&&Directory.Exists(stage)?"\n未完成，隔离目录 "+stage:""));
  }
 }
 [STAThread] static int Main(string[] a){
  if(a.Length<2)return 1;
  int value;string config=Path.Combine(home,"depth.txt");
  if(File.Exists(config)&&int.TryParse(File.ReadAllText(config),out value)&&value>0&&value<=100)limit=value;
  foreach(string path in a.Skip(1))Extract(path,a[0]=="deep");
  if(errors.Count>0)MessageBox.Show(string.Join("\n",errors),"Gal Unzip Tools");
  return errors.Count==0?0:1;
 }
}


