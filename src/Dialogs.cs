using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

internal enum TargetConflictAction {
 Error,
 AutoRename,
 MergeOverwrite,
 Skip,
 Cancel
}

internal enum FileOverwriteAction {
 Yes,
 YesToAll,
 AutoRename,
 No,
 NoToAll,
 Cancel
}

internal enum TypeConflictAction {
 AutoRename,
 Skip,
 Cancel
}

internal static class Dialogs {
 internal static string FormatBytes(long bytes){
  if(bytes<0)bytes=0;
  string[] units={"B","KB","MB","GB","TB"};
  double v=bytes;
  int idx=0;
  while(v>=1024.0&&idx<units.Length-1){v/=1024.0;idx++;}
  return idx==0?(bytes+" B"):v.ToString(v>=100?"0":v>=10?"0.0":"0.00")+" "+units[idx];
 }

 internal static string FormatTime(TimeSpan ts){
  if(ts<TimeSpan.Zero)ts=TimeSpan.Zero;
  if(ts.TotalHours>=1.0)return string.Format("{0:D2}:{1:D2}:{2:D2}",(int)ts.TotalHours,ts.Minutes,ts.Seconds);
  return string.Format("{0:D2}:{1:D2}",ts.Minutes,ts.Seconds);
 }

 // Unified password prompt for both SSE (.enc) and traditional encrypted archives (ZIP/7z/RAR/Split).
 // Keeps single TextBox + single CheckBox + IME hint label layout for backwards GUI automation compatibility.
 internal static string AskPassword(string path,bool isEnc,string errorHint){
  string title=isEnc
   ?Language.T("SSE 解密","SSE 復号","SSE Decryption")
   :Language.T("输入解压密码","パスワード入力","Enter Password");
  string okText=isEnc
   ?Language.T("解密","復号","Decrypt")
   :Language.T("确定","OK","OK");
  bool hasErr=!string.IsNullOrEmpty(errorHint);
  using(var f=new Form{
    Text=title,
    Width=540,
    Height=hasErr?270:245,
    StartPosition=FormStartPosition.CenterScreen,
    FormBorderStyle=FormBorderStyle.FixedDialog,
    MinimizeBox=false,
    MaximizeBox=false,
    TopMost=true
   }){
   var pathLbl=new Label{Text=path,UseMnemonic=false,AutoEllipsis=true,Left=15,Top=8,Height=38,Width=495};
   var t=new TextBox{Left=15,Top=50,Width=495,PasswordChar='●',ImeMode=ImeMode.NoControl};
   var show=new CheckBox{Left=15,Top=82,Width=495,Text=Language.T("显示密码（启用输入法）","パスワードを表示（IME を有効にする）","Show password (enable IME)")};
   show.CheckedChanged+=delegate{t.PasswordChar=show.Checked?'\0':'●';t.Focus();};
   var hint=new Label{
    Left=15,Top=110,Width=495,Height=38,
    Text=Language.T("输入中文密码时请勾选显示密码","日本語や中国語を入力するには「パスワードを表示」にチェックしてください。","Select Show password to enter Chinese or Japanese text.")
   };
   var controls=new List<Control>{pathLbl,t,show,hint};
   int btnTop=154;
   if(hasErr){
    var errLbl=new Label{Left=15,Top=146,Width=495,Height=24,ForeColor=Color.Firebrick,Text=errorHint,UseMnemonic=false,AutoEllipsis=true};
    controls.Add(errLbl);
    btnTop=178;
   }
   var ok=new Button{Left=305,Top=btnTop,Width=96,Height=30,Text=okText,DialogResult=DialogResult.OK};
   var cancel=new Button{Left=410,Top=btnTop,Width=100,Height=30,Text=Language.T("取消","キャンセル","Cancel"),DialogResult=DialogResult.Cancel};
   controls.Add(ok);controls.Add(cancel);
   f.Controls.AddRange(controls.ToArray());
   f.AcceptButton=ok;f.CancelButton=cancel;
   f.Shown+=delegate{t.Focus();};
   return f.ShowDialog()==DialogResult.OK?t.Text:null;
  }
 }

 // Top-level destination conflict dialog (only shown when destination already exists).
 internal static TargetConflictAction AskTargetConflict(string targetPath,bool isDir){
  TargetConflictAction chosen=TargetConflictAction.Cancel;
  using(var f=new Form{
    Text=Language.T("目标已存在 · Gal Unzip Tools","出力先が既に存在します · Gal Unzip Tools","Destination Already Exists · Gal Unzip Tools"),
    ClientSize=new Size(500,192),
    StartPosition=FormStartPosition.CenterScreen,
    FormBorderStyle=FormBorderStyle.FixedDialog,
    MinimizeBox=false,MaximizeBox=false,TopMost=true
   }){
   var header=new Label{
    Left=18,Top=14,Width=464,Height=24,
    Font=new Font("Microsoft YaHei UI",10,FontStyle.Bold),
    Text=isDir
     ?Language.T("目标文件夹已存在，请选择处理方式：","出力先フォルダーが既に存在します。処理方法を選択してください：","Destination folder already exists. Choose how to proceed:")
     :Language.T("目标文件已存在，请选择处理方式：","出力先ファイルが既に存在します。処理方法を選択してください：","Destination file already exists. Choose how to proceed:")
   };
   var pathLbl=new Label{Left=18,Top=44,Width=464,Height=42,UseMnemonic=false,AutoEllipsis=true,Text=targetPath};
   var tip=new Label{
    Left=18,Top=92,Width=464,Height=32,ForeColor=Color.DimGray,
    Text=Language.T("自动重命名将保存为新序号名称，不改动现有文件；覆盖/合并将在文件同名时进一步确认。",
     "自動リネームは別名で保存し既存ファイルを変更しません。上書き/結合は同名ファイル時に確認します。",
     "Auto Rename saves with a new numbered name without modifying existing files. Overwrite/Merge asks on file conflicts.")
   };
   var btnRename=new Button{Left=18,Top=142,Width=124,Height=32,Text=Language.T("自动重命名","自動リネーム","Auto Rename")};
   var btnMerge=new Button{Left=150,Top=142,Width=124,Height=32,Text=isDir?Language.T("覆盖 / 合并","上書き / 結合","Overwrite / Merge"):Language.T("覆盖替换","上書き置換","Overwrite")};
   var btnSkip=new Button{Left=282,Top=142,Width=94,Height=32,Text=Language.T("跳过","スキップ","Skip")};
   var btnCancel=new Button{Left=384,Top=142,Width=98,Height=32,Text=Language.T("取消","キャンセル","Cancel")};
   btnRename.Click+=delegate{chosen=TargetConflictAction.AutoRename;f.DialogResult=DialogResult.OK;f.Close();};
   btnMerge.Click+=delegate{chosen=TargetConflictAction.MergeOverwrite;f.DialogResult=DialogResult.OK;f.Close();};
   btnSkip.Click+=delegate{chosen=TargetConflictAction.Skip;f.DialogResult=DialogResult.OK;f.Close();};
   btnCancel.Click+=delegate{chosen=TargetConflictAction.Cancel;f.DialogResult=DialogResult.Cancel;f.Close();};
   f.Controls.AddRange(new Control[]{header,pathLbl,tip,btnRename,btnMerge,btnSkip,btnCancel});
   f.AcceptButton=btnRename;f.CancelButton=btnCancel;
   f.ShowDialog();
   return chosen;
  }
 }

 // Per-file overwrite confirmation dialog matching 7-Zip's OverwriteDialog.
 internal static FileOverwriteAction AskFileOverwrite(string existingPath,string incomingPath){
  long oldSize,newSize;DateTime oldTime,newTime;bool d1,r1,d2,r2;
  LongPath.TryGetInfo(existingPath,out oldSize,out oldTime,out d1,out r1);
  LongPath.TryGetInfo(incomingPath,out newSize,out newTime,out d2,out r2);
  FileOverwriteAction chosen=FileOverwriteAction.Cancel;
  using(var f=new Form{
    Text=Language.T("确认替换文件","ファイルの上書き確認","Confirm File Replace"),
    ClientSize=new Size(520,248),
    StartPosition=FormStartPosition.CenterScreen,
    FormBorderStyle=FormBorderStyle.FixedDialog,
    MinimizeBox=false,MaximizeBox=false,TopMost=true
   }){
   var header=new Label{
    Left=18,Top=14,Width=484,Height=22,
    Font=new Font("Microsoft YaHei UI",10,FontStyle.Bold),
    Text=Language.T("目标文件夹已包含同名文件，是否替换？","出力先フォルダーに同じ名前のファイルが存在します。置き換えますか？","Destination folder already contains this file. Replace it?")
   };
   var pathLbl=new Label{Left=18,Top=40,Width=484,Height=34,UseMnemonic=false,AutoEllipsis=true,Text=existingPath};
   string fmtTimeOld=oldTime==DateTime.MinValue?"-":oldTime.ToString("yyyy-MM-dd HH:mm:ss");
   string fmtTimeNew=newTime==DateTime.MinValue?"-":newTime.ToString("yyyy-MM-dd HH:mm:ss");
   var oldBox=new Label{
    Left=18,Top=80,Width=484,Height=36,BorderStyle=BorderStyle.FixedSingle,Padding=new Padding(6,4,6,4),
    Text=Language.T("现有文件：","既存ファイル：","Existing file: ")+FormatBytes(oldSize)+"   |   "+Language.T("修改时间：","更新日時：","Modified: ")+fmtTimeOld
   };
   var newBox=new Label{
    Left=18,Top=122,Width=484,Height=36,BorderStyle=BorderStyle.FixedSingle,Padding=new Padding(6,4,6,4),
    Text=Language.T("新解压文件：","新しいファイル：","Incoming file: ")+FormatBytes(newSize)+"   |   "+Language.T("修改时间：","更新日時：","Modified: ")+fmtTimeNew
   };
   var bYes=new Button{Left=18,Top=172,Width=110,Height=28,Text=Language.T("是(覆盖)","はい(上書き)","Yes")};
   var bYesAll=new Button{Left=136,Top=172,Width=110,Height=28,Text=Language.T("全部是","すべてはい","Yes to All")};
   var bRename=new Button{Left=254,Top=172,Width=124,Height=28,Text=Language.T("自动重命名","自動リネーム","Auto Rename")};
   var bNo=new Button{Left=18,Top=206,Width=110,Height=28,Text=Language.T("否(跳过)","いいえ(スキップ)","No")};
   var bNoAll=new Button{Left=136,Top=206,Width=110,Height=28,Text=Language.T("全部否","すべていいえ","No to All")};
   var bCancel=new Button{Left=386,Top=206,Width=116,Height=28,Text=Language.T("取消","キャンセル","Cancel")};
   bYes.Click+=delegate{chosen=FileOverwriteAction.Yes;f.Close();};
   bYesAll.Click+=delegate{chosen=FileOverwriteAction.YesToAll;f.Close();};
   bRename.Click+=delegate{chosen=FileOverwriteAction.AutoRename;f.Close();};
   bNo.Click+=delegate{chosen=FileOverwriteAction.No;f.Close();};
   bNoAll.Click+=delegate{chosen=FileOverwriteAction.NoToAll;f.Close();};
   bCancel.Click+=delegate{chosen=FileOverwriteAction.Cancel;f.Close();};
   f.Controls.AddRange(new Control[]{header,pathLbl,oldBox,newBox,bYes,bYesAll,bRename,bNo,bNoAll,bCancel});
   f.AcceptButton=bYes;f.CancelButton=bCancel;
   f.ShowDialog();
   return chosen;
  }
 }

 // Safe dialog for file <-> directory type mismatch. Never allows recursive deletion or overwrite.
 internal static TypeConflictAction AskTypeConflict(string existingPath,bool existingIsDir,string incomingPath){
  TypeConflictAction chosen=TypeConflictAction.Cancel;
  using(var f=new Form{
    Text=Language.T("类型冲突 · Gal Unzip Tools","種別の競合 · Gal Unzip Tools","Type Conflict · Gal Unzip Tools"),
    ClientSize=new Size(510,196),
    StartPosition=FormStartPosition.CenterScreen,
    FormBorderStyle=FormBorderStyle.FixedDialog,
    MinimizeBox=false,MaximizeBox=false,TopMost=true
   }){
   var header=new Label{
    Left=18,Top=14,Width=474,Height=24,
    Font=new Font("Microsoft YaHei UI",10,FontStyle.Bold),
    Text=existingIsDir
     ?Language.T("已有同名文件夹，但新解压项是文件（禁止覆盖删除目录）：","同名のフォルダーが存在しますが、展開項目はファイルです（フォルダー削除不可）：","A folder with this name exists, but the incoming item is a file:")
     :Language.T("已有同名文件，但新解压项是文件夹（禁止覆盖删除文件）：","同名のファイルが存在しますが、展開項目はフォルダーです（ファイル削除不可）：","A file with this name exists, but the incoming item is a folder:")
   };
   var pathLbl=new Label{Left=18,Top=44,Width=474,Height=42,UseMnemonic=false,AutoEllipsis=true,Text=existingPath};
   var tip=new Label{
    Left=18,Top=92,Width=474,Height=34,ForeColor=Color.DimGray,
    Text=Language.T("为防止误删已有数据，类型不一致时仅支持自动重命名、跳过或取消，不会覆盖或删除现有内容。",
     "既存データの誤削除を防ぐため、種別が異なる場合は自動リネーム・スキップ・キャンセルのみ選択できます。",
     "To prevent accidental data loss, mismatched file/folder conflicts only allow Auto Rename, Skip, or Cancel.")
   };
   var btnRename=new Button{Left=18,Top=144,Width=150,Height=32,Text=Language.T("自动重命名","自動リネーム","Auto Rename")};
   var btnSkip=new Button{Left=180,Top=144,Width=145,Height=32,Text=Language.T("跳过","スキップ","Skip")};
   var btnCancel=new Button{Left=337,Top=144,Width=155,Height=32,Text=Language.T("取消","キャンセル","Cancel")};
   btnRename.Click+=delegate{chosen=TypeConflictAction.AutoRename;f.DialogResult=DialogResult.OK;f.Close();};
   btnSkip.Click+=delegate{chosen=TypeConflictAction.Skip;f.DialogResult=DialogResult.OK;f.Close();};
   btnCancel.Click+=delegate{chosen=TypeConflictAction.Cancel;f.DialogResult=DialogResult.Cancel;f.Close();};
   f.Controls.AddRange(new Control[]{header,pathLbl,tip,btnRename,btnSkip,btnCancel});
   f.AcceptButton=btnRename;f.CancelButton=btnCancel;
   f.ShowDialog();
   return chosen;
  }
 }

 internal static void ShowErrors(List<string> errors){
  string text=string.Join("\r\n\r\n",errors.ToArray());
  using(var f=new Form{
    Text="Gal Unzip Tools · "+Language.T("处理结果提示","処理結果","Extraction Notices"),
    ClientSize=new Size(600,320),
    StartPosition=FormStartPosition.CenterScreen,
    MinimizeBox=false,
    TopMost=true
   }){
   var box=new TextBox{
    Left=14,Top=14,Width=572,Height=252,
    Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both,WordWrap=true,
    BackColor=Color.White,Font=new Font("Microsoft YaHei UI",9),
    Anchor=AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right,
    Text=text
   };
   var copy=new Button{
    Left=374,Top=276,Width=102,Height=30,
    Anchor=AnchorStyles.Bottom|AnchorStyles.Right,
    Text=Language.T("复制全部","すべてコピー","Copy All")
   };
   var ok=new Button{
    Left=484,Top=276,Width=102,Height=30,
    Anchor=AnchorStyles.Bottom|AnchorStyles.Right,
    Text=Language.T("确定","OK","OK"),DialogResult=DialogResult.OK
   };
   copy.Click+=delegate{try{Clipboard.SetText(text);}catch{}};
   f.Controls.AddRange(new Control[]{box,copy,ok});
   f.AcceptButton=ok;f.CancelButton=ok;
   f.ShowDialog();
  }
 }

 // Full-featured progress dialog with Background, Pause/Continue, Cancel, speed, ETA, file count, and active filename.
 internal static void RunProgressLoop(bool deep){
  using(var context=new ApplicationContext())
  using(var timer=new Timer{Interval=120})
  using(var form=new Form{
    Text=Language.Menu(deep)+" · Gal Unzip Tools",
    StartPosition=FormStartPosition.CenterScreen,
    ClientSize=new Size(536,240),
    FormBorderStyle=FormBorderStyle.FixedSingle,
    MaximizeBox=false,
    BackColor=Color.White
   }){
   var title=new Label{Left=18,Top=14,Width=400,Height=26,Font=new Font("Microsoft YaHei UI",11,FontStyle.Bold)};
   var amount=new Label{Left=422,Top=17,Width=96,Height=24,Font=new Font("Microsoft YaHei UI",10,FontStyle.Bold),TextAlign=ContentAlignment.TopRight};
   var archiveLine=new Label{Left=19,Top=46,Width=498,Height=20,UseMnemonic=false,AutoEllipsis=true,ForeColor=Color.FromArgb(40,40,40)};
   var fileLine=new Label{Left=19,Top=68,Width=498,Height=20,UseMnemonic=false,AutoEllipsis=true,ForeColor=Color.DimGray};
   var bar=new ProgressBar{Left=19,Top=96,Width=498,Height=18,MarqueeAnimationSpeed=28};

   var leftStats=new Label{Left=19,Top=124,Width=246,Height=54,Font=new Font("Microsoft YaHei UI",8.5f),ForeColor=Color.FromArgb(64,64,64)};
   var rightStats=new Label{Left=271,Top=124,Width=246,Height=54,Font=new Font("Microsoft YaHei UI",8.5f),ForeColor=Color.FromArgb(64,64,64),TextAlign=ContentAlignment.TopRight};

   var btnBg=new Button{Left=19,Top=192,Width=118,Height=30,Text=Language.T("后台运行","バックグラウンド","Background")};
   var btnPause=new Button{Left=270,Top=192,Width=118,Height=30,Text=Language.T("暂停","一時停止","Pause")};
   var btnCancel=new Button{Left=399,Top=192,Width=118,Height=30,Text=Language.T("取消","キャンセル","Cancel")};

   Action confirmCancel=delegate{
    if(Gut.cancelled||Gut.finished)return;
    bool wasPaused=Gut.paused;
    if(!wasPaused)Gut.SetPaused(true);
    try{
     var ans=MessageBox.Show(
      form,
      Language.T("确定要取消当前解压吗？未完成的临时文件将被自动清理。","現在の解凍をキャンセルしますか？未完了の一時ファイルは自動的に削除されます。","Cancel extraction now? Incomplete temporary files will be cleaned up."),
      "Gal Unzip Tools",
      MessageBoxButtons.YesNo,
      MessageBoxIcon.Question
     );
     if(ans==DialogResult.Yes){
      btnCancel.Enabled=false;
      btnPause.Enabled=false;
      Gut.RequestCancel();
     }else if(!wasPaused){
      Gut.SetPaused(false);
     }
    }catch{
     if(!wasPaused&&!Gut.cancelled)Gut.SetPaused(false);
    }
   };

   btnBg.Click+=delegate{
    bool bg=!Gut.backgroundMode;
    Gut.SetBackground(bg);
    btnBg.Text=bg
     ?Language.T("前台运行","フォアグラウンド","Foreground")
     :Language.T("后台运行","バックグラウンド","Background");
   };

   btnPause.Click+=delegate{
    bool next=!Gut.paused;
    Gut.SetPaused(next);
    btnPause.Text=next
     ?Language.T("继续","再開","Continue")
     :Language.T("暂停","一時停止","Pause");
   };

   btnCancel.Click+=delegate{confirmCancel();};

   form.FormClosing+=delegate(object sender,FormClosingEventArgs e){
    if(!Gut.finished&&e.CloseReason==CloseReason.UserClosing){
     e.Cancel=true;
     confirmCancel();
    }
   };

   form.Controls.AddRange(new Control[]{title,amount,archiveLine,fileLine,bar,leftStats,rightStats,btnBg,btnPause,btnCancel});

   var showDelay=Stopwatch.StartNew();
   var elapsed=Stopwatch.StartNew();
   bool lastPaused=false;

   timer.Tick+=delegate{
    if(Gut.finished){context.ExitThread();return;}
    if(Gut.asking){
     if(elapsed.IsRunning)elapsed.Stop();
     if(form.Visible)form.Hide();
     showDelay.Restart();
     return;
    }
    bool isPaused=Gut.paused;
    if(isPaused&&!lastPaused)elapsed.Stop();
    else if(!isPaused&&lastPaused)elapsed.Start();
    else if(!isPaused&&!elapsed.IsRunning)elapsed.Start();
    lastPaused=isPaused;

    if(showDelay.ElapsedMilliseconds<250)return;

    int pct=Gut.percent;
    string ph=isPaused?Language.T("已暂停","一時停止中","Paused"):Gut.phase;
    title.Text=ph;
    archiveLine.Text=Gut.current;
    string cf=Gut.currentFile;
    fileLine.Text=string.IsNullOrEmpty(cf)?"":(Language.T("文件：","ファイル：","File: ")+cf);

    if(pct<0){
     bar.Style=isPaused?ProgressBarStyle.Continuous:ProgressBarStyle.Marquee;
     amount.Text=isPaused?Language.T("已暂停","一時停止","Paused"):Language.T("处理中","処理中","Working");
    }else{
     bar.Style=ProgressBarStyle.Continuous;
     bar.Value=Math.Max(0,Math.Min(100,pct));
     amount.Text=pct+"%";
    }

    long totalBytes=Gut.currentTotalBytes;
    long doneBytes=pct>=0&&totalBytes>0?(long)(totalBytes*(pct/100.0)):Gut.currentDoneBytes;
    int totalFiles=Gut.currentTotalFiles;
    int doneFiles=Gut.currentDoneFiles;
    double sec=elapsed.Elapsed.TotalSeconds;
    string etaStr="--:--";
    string speedStr="--";
    if(sec>=0.5&&doneBytes>0){
     double bps=doneBytes/sec;
     speedStr=FormatBytes((long)bps)+"/s";
     if(totalBytes>doneBytes&&bps>1.0){
      etaStr=FormatTime(TimeSpan.FromSeconds((totalBytes-doneBytes)/bps));
     }
    }else if(sec>=0.8&&pct>1&&pct<100){
     double rem=sec*(100.0-pct)/pct;
     etaStr=FormatTime(TimeSpan.FromSeconds(rem));
    }

    string fileStat=totalFiles>0?(doneFiles+" / "+totalFiles):(doneFiles>0?doneFiles.ToString():"-");
    string sizeStat=totalBytes>0?(FormatBytes(doneBytes)+" / "+FormatBytes(totalBytes)):(doneBytes>0?FormatBytes(doneBytes):"-");

    leftStats.Text=
     Language.T("已用时间：","経過時間：","Elapsed: ")+FormatTime(elapsed.Elapsed)+"\n"+
     Language.T("剩余时间：","残り時間：","Remaining: ")+etaStr+"\n"+
     Language.T("文件数：","ファイル数：","Files: ")+fileStat;

    rightStats.Text=
     Language.T("数据量：","サイズ：","Size: ")+sizeStat+"\n"+
     Language.T("速度：","速度：","Speed: ")+speedStr+"\n"+
     (Gut.backgroundMode?Language.T("模式：后台低优先级","モード：バックグラウンド","Mode: Background"):"");

    btnPause.Text=isPaused?Language.T("继续","再開","Continue"):Language.T("暂停","一時停止","Pause");
    if(!form.Visible)form.Show();
   };

   timer.Start();
   Application.Run(context);
  }
 }
}
