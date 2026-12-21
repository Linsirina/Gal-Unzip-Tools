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
 static bool PickLanguage(){
  using(var f=new Form{Text="Gal Unzip Tools · Language",Width=435,Height=205,StartPosition=FormStartPosition.CenterScreen,FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false}){
   var list=new ComboBox{Left=20,Top=51,Width=375,DropDownStyle=ComboBoxStyle.DropDownList};
   var ok=new Button{Left=174,Top=101,Width=105,Height=32,DialogResult=DialogResult.OK};
   var cancel=new Button{Left=290,Top=101,Width=105,Height=32,DialogResult=DialogResult.Cancel};
   string[] codes={"auto","zh","ja","en"};
   string detected=Language.Detect();
   string name=detected=="zh"?"简体中文":detected=="ja"?"日本語":"English";
   list.Items.AddRange(new object[]{"7-Zip · Auto ("+name+")","简体中文","日本語","English"});
   list.SelectedIndexChanged+=delegate{
    Language.Select(codes[list.SelectedIndex]);
    ok.Text=Language.T("下一步","次へ","Next");
    cancel.Text=Language.T("取消","キャンセル","Cancel");
    f.Text="Gal Unzip Tools · "+Language.T("选择语言","言語の選択","Choose language");
   };
   list.SelectedIndex=Array.IndexOf(codes,Language.Mode);
   f.Controls.AddRange(new Control[]{list,new Label{Text="选择语言   /   言語の選択   /   Language",AutoSize=true,Left=18,Top=20},ok,cancel});
   f.AcceptButton=ok;f.CancelButton=cancel;
   return f.ShowDialog()==DialogResult.OK;
  }
 }
 [STAThread]
 static int Main(string[] args){
  bool quiet=args.Contains("/quiet");
  string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GalUnzipTools");
  try{
   Language.Load(root);Application.EnableVisualStyles();
   if(!quiet&&!PickLanguage())return 1;
   if(!quiet&&MessageBox.Show(string.Format(Language.T("将安装到 {0}，并添加智能解压、深层解压两个右键菜单。","{0} にインストールし、スマート解凍と再帰解凍を右クリックメニューに追加します。","Install to {0} and add Smart Extract and Deep Extract to the context menu?"),root),"Gal Unzip Tools 1.2.0",MessageBoxButtons.OKCancel)!=DialogResult.OK)return 1;
   if(Directory.Exists(root)){
    if((File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0||!File.Exists(Path.Combine(root,"GUT-001.marker")))throw new Exception(Language.T("已有非本组件目录","別のフォルダーが既に存在します","Installation folder belongs to another application"));
    foreach(var dir in Directory.GetDirectories(root))Check(dir);
   }
   foreach(string mode in new[]{"smart","deep","menu","01smart","02deep"})
    using(var k=Registry.CurrentUser.OpenSubKey(verbs+mode))
     if(k!=null&&(string)k.GetValue("GUT")!=root)throw new Exception(Language.T("菜单键冲突","メニュー登録の競合","Menu key conflict"));
   using(var k=Registry.CurrentUser.OpenSubKey(arp))
    if(k!=null&&(string)k.GetValue("InstallLocation")!=root)throw new Exception(Language.T("卸载键冲突","アンインストール登録の競合","Uninstall key conflict"));
   using(var mutex=new System.Threading.Mutex(false,"Local\\GalUnzipTools.Install")){
    if(!mutex.WaitOne(0))throw new Exception(Language.T("另一安装正在运行","別のインストールが進行中です","Another installation is running"));
    try{Install(root);}finally{mutex.ReleaseMutex();}
   }
   if(!quiet)MessageBox.Show(Language.T("安装完成。Windows 11 请在“显示更多选项”中选择智能解压或深层解压。","インストールが完了しました。Windows 11 では「その他のオプションを確認」からスマート解凍または再帰解凍を選択してください。","Installation complete. On Windows 11, select Show more options to access Smart Extract and Deep Extract."));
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
  if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException(Language.T("备份拒绝链接 ","リンクはバックアップできません ","Cannot back up link ")+p);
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
     if((string)old.GetValue("GUT")!=root)throw new IOException(Language.T("菜单键冲突 ","メニュー登録の競合 ","Menu key conflict ")+key);
    }
    Registry.CurrentUser.DeleteSubKeyTree(key,false);
   }
   foreach(string mode in new[]{"smart","deep"}){
    using(var item=Registry.CurrentUser.CreateSubKey(verbs+(mode=="smart"?"01smart":"02deep"))){
     item.SetValue("GUT",root);
     item.SetValue("MUIVerb",Language.Menu(mode=="deep"));
     item.SetValue("Icon",icon);
     item.SetValue("MultiSelectModel","Document");
     using(var cmd=item.CreateSubKey("command"))
      cmd.SetValue("","\""+root+"\\Gut.exe\" "+mode+" \"%1\"");
    }
   }
   using(var k=Registry.CurrentUser.CreateSubKey(arp)){
    k.SetValue("LanguageMode",Language.Mode);k.SetValue("DisplayName","Gal Unzip Tools");k.SetValue("DisplayVersion","1.2.0");k.SetValue("InstallLocation",root);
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
   if(issues.Count!=0)throw new IOException(Language.T("回滚异常，检查 ","復元に失敗しました。確認してください ","Rollback failed. Check ")+backup+" "+string.Join(" ",issues),failure);
   throw new IOException(Language.T("安装失败，已保留原状态。","インストールに失敗しました。元の状態を維持しました。","Installation failed. Previous state preserved. ")+failure.Message,failure);
  }finally{
   if(Directory.Exists(next))Directory.Delete(next,true);
  }
  if(moved)try{Directory.Delete(backup,true);}catch(Exception e){MessageBox.Show(Language.T("升级成功，备份清理失败 ","更新は完了しましたが、バックアップを削除できません ","Upgrade complete. Could not remove backup ")+backup+" "+e.Message);}
 } static void Check(string dir){
  if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)throw new Exception(Language.T("目录含链接","フォルダーにリンクが含まれています","Folder contains links"));
  foreach(var d in Directory.GetDirectories(dir))Check(d);
 }
}











