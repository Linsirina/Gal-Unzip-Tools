using System;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
class VerifyLanguage {
 static object Call(Type t,string name,params object[] args){
  return t.GetMethod(name,BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,args);
 }
 static void Check(bool ok){if(!ok)throw new Exception("Language mismatch");}
 [STAThread] static void Main(){
  Application.EnableVisualStyles();
  Check(Language.Normalize("zh-tw")=="zh" && Language.Normalize("zh-cn")=="zh" && Language.Normalize("ja")=="ja" && Language.Normalize("fr")=="en" && Language.Normalize("-")=="en");
  Console.WriteLine("Mapping PASS");
  foreach(string code in new[]{"zh","ja","en"}){
   using(var timer=new Timer{Interval=180}){
    int step=0;
    timer.Tick+=delegate{
     Form f=Application.OpenForms.Cast<Form>().FirstOrDefault(x=>x.Visible);
     if(f==null)return;
     if(step==0){
      var box=f.Controls.OfType<ComboBox>().Single();
      box.SelectedIndex=code=="zh"?1:code=="ja"?2:3;
      Console.WriteLine(f.Text+" "+box.Text);
      step=1;((Button)f.AcceptButton).PerformClick();
     }else if(step==1){
      Check(f.Text==Language.T("SSE 解密","SSE 復号","SSE Decryption"));
      var hint=f.Controls.OfType<Label>().Last();
      Check(hint.GetPreferredSize(hint.Size).Height<=hint.Height);
      Console.WriteLine(f.Text+" "+hint.Text);
      ((Button)f.CancelButton).PerformClick();
     }else{
      Check(f.Text.StartsWith(Language.Menu(true)));
      Console.WriteLine(f.Text+" "+f.Controls.OfType<Label>().First().Text);
      timer.Stop();
      typeof(Gut).GetField("finished",BindingFlags.Static|BindingFlags.NonPublic).SetValue(null,true);
     }
    };
    timer.Start();
    Check((bool)Call(typeof(Setup),"PickLanguage"));
    Check(Language.Code==code);
    Check(Gut.Ask("test.enc")==null);
    typeof(Gut).GetField("finished",BindingFlags.Static|BindingFlags.NonPublic).SetValue(null,false);
    Call(typeof(Gut),"Phase",Language.T("正在解压","解凍中","Extracting"));
    step=2;
    Call(typeof(Gut),"Display",true);
    Console.WriteLine(code+" "+Language.Menu(false)+" / "+Language.Menu(true)+" PASS");
   }
  }
 }
}

