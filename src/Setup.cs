using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Linq;
using Microsoft.Win32;
using System.Windows.Forms;
class Setup {
 const string verbs=@"Software\Classes\*\shell\GalUnzipTools.";
 const string arp=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\GalUnzipTools";
 // Resolve installed 7-Zip resources again on every upgrade.
 static string MenuIcon(string root){
  var dirs=new System.Collections.Generic.List<string>();
  foreach(string product in new[]{"7-Zip-Zstandard","7-Zip"}){
   foreach(var hive in new[]{RegistryHive.CurrentUser,RegistryHive.LocalMachine})
    foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32})
     try{
      using(var baseKey=RegistryKey.OpenBaseKey(hive,view))
      using(var k=baseKey.OpenSubKey(@"Software\"+product))
       if(k!=null)foreach(string value in new[]{"Path64","Path","Path32"}){
        string dir=k.GetValue(value) as string;
        if(!string.IsNullOrWhiteSpace(dir))dirs.Add(dir.Trim('"'));
       }
     }catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
   foreach(var folder in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86})
    dirs.Add(Path.Combine(Environment.GetFolderPath(folder),product));
  }
  try{
   using(var reference=Registry.CurrentUser.OpenSubKey(@"Software\Classes\*\shell\SmartExtract7ZipZS")){
    string raw=reference==null?null:reference.GetValue("Icon") as string;
    if(raw!=null && raw.EndsWith(",0")){
     string path=raw.Substring(0,raw.Length-2).Trim().Trim('"');
     if(path.EndsWith(@"\7zG.exe",StringComparison.OrdinalIgnoreCase)&&Path.IsPathRooted(path)&&File.Exists(path))
      return Location(path);
    }
   }
  }catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
  foreach(string name in new[]{"7zG.exe","7zFM.exe"})
   foreach(string dir in dirs){
    if(!Path.IsPathRooted(dir))continue;
    string path=Path.Combine(dir,name);
    if(File.Exists(path))return Location(path);
   }
  return Location(Path.Combine(root,"7z.dll"));
 }
 static string Location(string path){return "\""+path+"\",0";}
 static int Main(string[] args){
  bool quiet=args.Contains("/quiet");
  string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GalUnzipTools");
  try{
   if(!quiet&&MessageBox.Show("仅限本地验收。安装到 "+root+" 并注册智能解压、深层解压两个传统菜单？","Gal Unzip Tools 0.1 R04",MessageBoxButtons.OKCancel)!=DialogResult.OK)return 1;
   if(Directory.Exists(root)){
    if((File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0||!File.Exists(Path.Combine(root,"GUT-001.marker")))throw new Exception("已有非本组件目录");
    foreach(var dir in Directory.GetDirectories(root))Check(dir);
   }
   foreach(string mode in new[]{"smart","deep","menu","01smart","02deep"})
    using(var k=Registry.CurrentUser.OpenSubKey(verbs+mode))
     if(k!=null&&(string)k.GetValue("GUT")!=root)throw new Exception("菜单键冲突");
   using(var k=Registry.CurrentUser.OpenSubKey(arp))
    if(k!=null&&(string)k.GetValue("InstallLocation")!=root)throw new Exception("卸载键冲突");
   using(var mutex=new System.Threading.Mutex(false,"Local\\GalUnzipTools.Install")){
    if(!mutex.WaitOne(0))throw new Exception("另一安装正在运行");
    try{Install(root);}finally{mutex.ReleaseMutex();}
   }
   if(!quiet)MessageBox.Show("安装完成。Windows 11 请在“显示更多选项”中选择智能解压或深层解压。");
   return 0;
  }catch(Exception ex){if(quiet)Console.Error.WriteLine(ex);else MessageBox.Show(ex.Message);return 2;}
 }
 // Snapshot the owned trees, preserving registry types and unexpanded strings.
 class Snapshot {
  string[] names;object[] values;RegistryValueKind[] kinds;
  System.Collections.Generic.Dictionary<string,Snapshot> children=new System.Collections.Generic.Dictionary<string,Snapshot>();
  public Snapshot(RegistryKey key){
   names=key.GetValueNames();kinds=names.Select(key.GetValueKind).ToArray();
   values=names.Select(n=>key.GetValue(n,null,RegistryValueOptions.DoNotExpandEnvironmentNames)).ToArray();
   foreach(var n in key.GetSubKeyNames())using(var sub=key.OpenSubKey(n))children[n]=new Snapshot(sub);
  }
  public void Write(RegistryKey key){
   for(int i=0;i<names.Length;i++)key.SetValue(names[i],values[i],kinds[i]);
   foreach(var kv in children)using(var sub=key.CreateSubKey(kv.Key))kv.Value.Write(sub);
  }
 }
 static void CopyTree(string src,string dst){
  CheckLink(src);
  Directory.CreateDirectory(dst);
  foreach(var f in Directory.GetFiles(src)){
   CheckLink(f);File.Copy(f,Path.Combine(dst,Path.GetFileName(f)));
  }
  foreach(var d in Directory.GetDirectories(src))CopyTree(d,Path.Combine(dst,Path.GetFileName(d)));
 }
 static void CheckLink(string p){
  if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException("备份拒绝链接 "+p);
 }
 static void Install(string root){
  string token=Guid.NewGuid().ToString("N"),next=root+".new-"+token,backup=root+".backup-"+token;
  var keys=new[]{verbs+"smart",verbs+"deep",verbs+"menu",verbs+"01smart",verbs+"02deep",arp};
  var saved=new Snapshot[keys.Length];
  for(int i=0;i<keys.Length;i++)using(var k=Registry.CurrentUser.OpenSubKey(keys[i]))if(k!=null)saved[i]=new Snapshot(k);
  bool moved=false,published=false;
  try{
   if(Directory.Exists(root))CopyTree(root,next);else Directory.CreateDirectory(next);
   using(var zip=new ZipArchive(Assembly.GetExecutingAssembly().GetManifestResourceStream("payload"))){
    foreach(var e in zip.Entries){
     string dest=Path.Combine(next,e.FullName);
     Directory.CreateDirectory(Path.GetDirectoryName(dest));
     if(e.Name==""||e.Name=="depth.txt"&&File.Exists(dest))continue;
     if(File.Exists(dest))File.Delete(dest);
     e.ExtractToFile(dest);
    }
   }
   if(Directory.Exists(root)){Directory.Move(root,backup);moved=true;}
   Directory.Move(next,root);published=true;
   string icon=MenuIcon(root);
   // Only replace owned keys. Older releases registered two independent verbs.
   foreach(string name in new[]{"smart","deep","menu","01smart","02deep"}){
    string key=verbs+name;
    using(var old=Registry.CurrentUser.OpenSubKey(key)){
     if(old==null)continue;
     if((string)old.GetValue("GUT")!=root)throw new IOException("菜单键冲突 "+key);
    }
    Registry.CurrentUser.DeleteSubKeyTree(key,false);
   }
   foreach(string mode in new[]{"smart","deep"}){
    using(var item=Registry.CurrentUser.CreateSubKey(verbs+(mode=="smart"?"01smart":"02deep"))){
     item.SetValue("GUT",root);
     item.SetValue("MUIVerb",mode=="smart"?"智能解压":"深层解压");
     item.SetValue("Icon",icon);
     item.SetValue("MultiSelectModel","Document");
     using(var cmd=item.CreateSubKey("command"))
      cmd.SetValue("","\""+root+"\\Gut.exe\" "+mode+" \"%1\"");
    }
   }
   using(var k=Registry.CurrentUser.CreateSubKey(arp)){
    k.SetValue("DisplayName","Gal Unzip Tools (本地候选版)");k.SetValue("DisplayVersion","0.1 R04");k.SetValue("InstallLocation",root);
    k.SetValue("UninstallString","\""+Environment.SystemDirectory+"\\WindowsPowerShell\\v1.0\\powershell.exe\" -NoProfile -ExecutionPolicy Bypass -File \""+root+"\\Remove.ps1\"");
   }
#if TEST_ROLLBACK
   throw new IOException("rollback test");
#endif
  }catch(Exception failure){
   var issues=new System.Collections.Generic.List<string>();
   if(published)try{Directory.Move(root,next);}catch(Exception e){issues.Add(e.Message);}
   if(moved)try{Directory.Move(backup,root);}catch(Exception e){issues.Add(e.Message);}
   if(published)for(int i=0;i<keys.Length;i++)try{
    Registry.CurrentUser.DeleteSubKeyTree(keys[i],false);
    if(saved[i]!=null)using(var k=Registry.CurrentUser.CreateSubKey(keys[i]))saved[i].Write(k);
   }catch(Exception e){issues.Add(e.Message);}
   if(issues.Count!=0)throw new IOException("回滚异常，检查 "+backup+" "+string.Join(" ",issues),failure);
   throw new IOException("安装失败，已保留原状态。"+failure.Message,failure);
  }finally{
   if(Directory.Exists(next))Directory.Delete(next,true);
  }
  if(moved)try{Directory.Delete(backup,true);}catch(Exception e){MessageBox.Show("升级成功，备份清理失败 "+backup+" "+e.Message);}
 } static void Check(string dir){
  if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)throw new Exception("目录含链接");
  foreach(var d in Directory.GetDirectories(dir))Check(d);
 }
}




