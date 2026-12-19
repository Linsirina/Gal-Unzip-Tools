using System;
using System.Globalization;
using Microsoft.Win32;

internal static class Language {
 internal const string Arp=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\GalUnzipTools";
 internal static string Mode="auto";
 internal static string Code="zh";
 internal static string Normalize(string tag){
  string t=(tag??"").Trim().ToLowerInvariant().Replace('_','-');
  if(t=="zh"||t.StartsWith("zh-"))return "zh";
  if(t=="ja"||t.StartsWith("ja-"))return "ja";
  return "en";
 }
 internal static string Detect(){
  string value=null;
  try{using(var key=Registry.CurrentUser.OpenSubKey(@"Software\7-Zip"))
   if(key!=null)value=key.GetValue("Lang") as string;
  }catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
  return Normalize(string.IsNullOrEmpty(value)?CultureInfo.CurrentUICulture.Name:value);
 }
 internal static void Select(string mode){
  Mode=(mode=="zh"||mode=="ja"||mode=="en")?mode:"auto";
  Code=Mode=="auto"?Detect():Mode;
 }
 internal static void Load(string root){
  string stored=null;
  try{using(var key=Registry.CurrentUser.OpenSubKey(Arp))
   if(key!=null&&string.Equals(key.GetValue("InstallLocation") as string,root.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))
    stored=key.GetValue("LanguageMode") as string;
  }catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
  Select(stored);
 }
 internal static string T(string zh,string ja,string en){return Code=="zh"?zh:Code=="ja"?ja:en;}
 internal static string Menu(bool deep){
  return deep?T("深层解压","再帰解凍","Deep Extract"):T("智能解压","スマート解凍","Smart Extract");
 }
 // Classic verbs are static registry strings. Refresh only our own labels on launch.
 internal static void Refresh(string root){
  foreach(string mode in new[]{"01smart","02deep"}){
   try{
    string name=@"Software\Classes\*\shell\GalUnzipTools."+mode;
    string label=Menu(mode=="02deep");
    using(var k=Registry.CurrentUser.OpenSubKey(name,true)){
     if(k!=null && string.Equals(k.GetValue("GUT") as string,root.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)
       && (string)k.GetValue("MUIVerb")!=label)k.SetValue("MUIVerb",label);
    }
   }catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}catch(System.IO.IOException){}
  }
 }
}
