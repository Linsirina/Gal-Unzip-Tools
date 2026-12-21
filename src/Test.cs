using System;
using System.IO;
using System.Linq;
using System.Text;
class Test {
 static string Dialog(string path,string secret){
  using(var timer=new System.Windows.Forms.Timer{Interval=180}){
   timer.Tick+=delegate{
    var form=System.Windows.Forms.Application.OpenForms.Cast<System.Windows.Forms.Form>().FirstOrDefault();
    if(form==null)return;
    timer.Stop();
    if(secret==null){((System.Windows.Forms.Button)form.CancelButton).PerformClick();return;}
    var box=form.Controls.OfType<System.Windows.Forms.TextBox>().Single();
    if(box.PasswordChar=='\0')throw new Exception("mask");
    var show=form.Controls.OfType<System.Windows.Forms.CheckBox>().Single();
    show.Checked=true;
    box.Text="X";box.SelectAll();box.SelectedText=secret;
    if(!form.Controls.Cast<System.Windows.Forms.Control>().Any(c=>c.Text=="输入中文密码时请勾选显示密码"))throw new Exception("hint");
    ((System.Windows.Forms.Button)form.AcceptButton).PerformClick();
   };
   timer.Start();return Gut.Ask(path);
  }
 }
 static Random r=new Random();
 static string Mix(string chars){return new string(Enumerable.Range(0,9).Select(i=>chars[r.Next(chars.Length)]).ToArray());}
 static bool Same(string file){return File.Exists(file)&&File.ReadAllBytes(file).SequenceEqual(File.ReadAllBytes("data.txt"));}
 static void Check(string id,bool ok){
  Console.WriteLine(id+" "+(ok?"PASS":"FAIL")+" "+string.Join(" ",Gut.errors));
  if(!ok)Environment.ExitCode=1;
  Gut.errors.Clear();
 }
 static void Add(string name,string files){
  Gut.Run("a -sccUTF-8 \""+Path.GetFullPath(name)+"\" "+string.Join(" ",files.Split(' ').Select(x=>"\""+Path.GetFullPath(x)+"\"")));
 }
 [STAThread] static void Main(string[] a){
  LongPath.EnableDotNetLongPaths();
  Gut.home=Path.GetFullPath(a[0]);
  Gut.conflictHandler=delegate(string target,bool isDir){return TargetConflictAction.Error;};
  Directory.CreateDirectory("中文 日本語 & [1]");Directory.SetCurrentDirectory("中文 日本語 & [1]");
  File.WriteAllText("data.txt","GUT 验证 "+Guid.NewGuid());
  Directory.CreateDirectory("Game");File.Copy("data.txt","Game/game.txt");
  Add("one.7z","Game");Directory.Move("Game","input");Gut.Extract("one.7z",false);
  Check("T01/T14",Same("Game/game.txt"));
  Add("two.zip","data.txt one.7z");Gut.Extract("two.zip",false);Check("T02",Same("two/data.txt")&&File.Exists("two/one.7z"));
  Add("a.lz4","data.txt");Gut.Extract("a.lz4",false);Check("T04",Same("a/payload.bin"));
  Add("multi.7z","two.zip a.lz4");Gut.Extract("multi.7z",true);Check("T03",Same("multi/two/Game/game.txt")&&Same("multi/a/payload.bin"));
  Add("one.zip","input");Directory.CreateDirectory("bad");File.WriteAllText("bad/broken.zip","invalid");
  Add("partial.zip","bad/broken.zip a.lz4");Gut.Extract("partial.zip",true);
  Check("T13",Gut.errors.Any(x=>x.Contains("2 层")&&x.Contains("broken.zip"))&&Same("partial/a/payload.bin"));
  Add("Game.zip","data.txt");Gut.Extract("Game.zip",false);Check("T12",Gut.errors.Any(x=>x.Contains("已存在"))&&Same("Game/game.txt"));
  Gut.limit=1;Add("depth.zip","two.zip");Gut.Extract("depth.zip",true);
  Check("depth",Gut.errors.Any(x=>x.Contains("超过最大深度"))&&File.Exists("depth/two.zip")&&File.Exists("depth.zip"));
  Gut.limit=10;
  var original=Gut.Available;
  Gut.budgets.Clear();Gut.Available=x=>100;
  Add("space.zip","data.txt");Gut.Extract("space.zip",true);
  Check("free",Gut.errors.Any(x=>x.Contains("磁盘空间不足"))&&!Directory.Exists("space"));
  Gut.budgets.Clear();int calls=0;
  Gut.Available=x=>++calls==1?(256L<<20)+new FileInfo("data.txt").Length:1L<<30;
  Add("first.zip","data.txt");Add("second.zip","data.txt");
  Gut.Extract("first.zip",true);Gut.Extract("second.zip",true);
  Check("cumulative",Gut.errors.Any(x=>x.Contains("累计解压体积"))&&Same("first/data.txt")&&!Directory.Exists("second"));
  Gut.Available=original;Gut.budgets.Clear();
  Add("bundle.tar","data.txt");Add("bundle.tar.gz","bundle.tar");Gut.Extract("bundle.tar.gz",false);Check("TAR",Same("bundle/data.txt"));
  string cn="天地玄黄宇宙洪荒日月盈昃";
  foreach(string id in new[]{"T05","T08","JP","T09","T10"}){
   string pw=id=="T05"?Guid.NewGuid().ToString():Mix(cn);
   if(id=="JP")pw=Mix("ひらがなカタカナさくら");
   if(id=="T09")pw+=Mix("さくらあいうえお");
   if(id=="T10")pw+=Mix("ABCD")+" 8&\"!全角＃한글";
   string file=Path.GetFullPath(id+".txt");File.Copy("data.txt",file);
   var old=Gut.home;
   if(Console.InputEncoding.GetPreamble().Length!=0)try{Console.InputEncoding=new UTF8Encoding(false);}catch{}
   var p=new System.Diagnostics.Process();
   p.StartInfo=new System.Diagnostics.ProcessStartInfo(Path.Combine(old,@"jre\bin\java.exe"),"-Dfile.encoding=UTF-8 -jar \""+Path.Combine(old,"ssefenc.jar")+"\" enc \""+file+"\""){UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
   p.Start();
   var po=p.StandardOutput.ReadToEndAsync();var pe=p.StandardError.ReadToEndAsync();
   var bytes=new UTF8Encoding(false).GetBytes(pw+"\n"+pw+"\n");p.StandardInput.BaseStream.Write(bytes,0,bytes.Length);p.StandardInput.Close();p.WaitForExit();
   System.Threading.Tasks.Task.WaitAll(po,pe);
   Console.WriteLine(id+" SSE enc exit "+p.ExitCode);
   File.Delete(file);Gut.sessionPasswords.Clear();Gut.prompt=x=>Dialog(x,pw);Gut.Extract(file+".enc",false);Check(id,Same(file+"/"+id+".txt")&&Gut.errors.Count==0);
   if(id=="T05"){
    File.Copy(file+".enc","wrong.enc");Gut.sessionPasswords.Clear();Gut.prompt=x=>Guid.NewGuid().ToString();Gut.Extract("wrong.enc",false);
    Check("T06",Gut.errors.Any(x=>x.Contains("密码错误"))&&!Directory.Exists("wrong"));
    File.Copy(file+".enc","cancel.enc");Gut.sessionPasswords.Clear();Gut.prompt=x=>Dialog(x,null);Gut.Extract("cancel.enc",false);Check("T07-dialog",Gut.errors.Any(x=>x.Contains("取消"))&&!Directory.Exists("cancel"));
    File.Copy(file+".enc","runtime.enc");Gut.sessionPasswords.Clear();Gut.prompt=x=>pw;
    int reads=0;Gut.Available=x=>x.EndsWith("-sse")||++reads<=2?1L<<30:1;
    Gut.Extract("runtime.enc",true);
    Check("runtime protection",Gut.errors.Any(x=>x.Contains("磁盘空间不足"))&&File.Exists("runtime.enc")&&!Directory.Exists("runtime"));
    Gut.Available=original;Gut.budgets.Clear();
    Add("nested.zip",id+".txt.enc");Gut.sessionPasswords.Clear();Gut.prompt=x=>Dialog(x,pw);Gut.Extract("nested.zip",true);Check("nested ENC",Same("nested/T05.txt/T05.txt"));
   }
  }
 }
}
