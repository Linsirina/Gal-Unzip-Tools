using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Collections.Generic;

// Canonical entry and output name for a set. No renaming or joining on disk.
internal sealed class Volumes {
 internal string Entry,Stem,Expected;
 internal bool Multi;
 string prefix,kind;
 int width;
 const RegexOptions CI=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
 static string Index(int i,int width){return i.ToString("D"+width,System.Globalization.CultureInfo.InvariantCulture);}
 internal static Volumes Resolve(string path){
  var set=new Volumes{Entry=path};
  var m=Regex.Match(path,@"^(.+)\.(7z|zip|rar)\.([0-9]{3,8})$",CI);
  if(m.Success){
   set.kind="numeric";set.Expected=m.Groups[2].Value;
   set.width=m.Groups[3].Length;
   set.prefix=m.Groups[1].Value+"."+set.Expected+".";
   set.Entry=set.prefix+Index(1,set.width);
  }else if((m=Regex.Match(path,@"^(.+)\.part([0-9]{1,8})\.rar$",CI)).Success){
   set.kind="part";set.width=m.Groups[2].Length;
   set.prefix=m.Groups[1].Value+".part";
   // part10 may belong to part1, part01 or part001. Prefer matching padding.
   if(!m.Groups[2].Value.StartsWith("0")){
    int maxWidth=set.width;set.width=1;
    for(int i=maxWidth;i>=1;i--)if(File.Exists(set.prefix+Index(1,i)+".rar")){set.width=i;break;}
   }
   set.Entry=set.prefix+Index(1,set.width)+".rar";
  }else if((m=Regex.Match(path,@"^(.+)\.(z[0-9]{2,6}|zip)$",CI)).Success){
   string root=m.Groups[1].Value;
   set.Entry=root+".zip";
   if(m.Groups[2].Value.Length==3 && m.Groups[2].Value.Equals("zip",StringComparison.OrdinalIgnoreCase)
     && !File.Exists(root+".z01") && !File.Exists(root+".z02"))return set;
   set.kind="zip";set.prefix=root+".z";
  }else if((m=Regex.Match(path,@"^(.+)\.([r-y][0-9]{2}|rar)$",CI)).Success){
   string root=m.Groups[1].Value;
   // .s01 etc. are also common game data names. Only follow them in an old RAR set.
   if(char.ToLowerInvariant(m.Groups[2].Value[0])!='r'&&!File.Exists(root+".r00"))return set;
   set.Entry=root+".rar";
   if(m.Groups[2].Value.Length==3 && m.Groups[2].Value.Equals("rar",StringComparison.OrdinalIgnoreCase)
     && !File.Exists(root+".r00") && !File.Exists(root+".r01"))return set;
   set.kind="old";set.prefix=root+".";
  }else return set;
  set.Multi=true;set.Stem=Path.GetFileName(m.Groups[1].Value);
  return set;
 }
 internal static IOException Missing(string name){
  return new IOException(Language.T("缺少分卷，请将所有分卷放在同一目录：","不足している分割ファイルを同じフォルダーに置いてください：","Missing volume. Put all parts in the same folder: ")+Path.GetFileName(name));
 }
 internal static IOException Incomplete(string detail){
  return new IOException(Language.T("分卷缺失或压缩包损坏，请检查尾卷和所有编号。","分割ファイルの不足または破損です。最終巻と連番を確認してください。","Missing volume or damaged archive. Check the last part and numbering.")+" "+detail);
 }
 internal string Next;
 internal void Check(){
  if(!Multi)return;
  if(!File.Exists(Entry))throw Missing(Entry);
  if((File.GetAttributes(Entry)&FileAttributes.ReparsePoint)!=0)throw new IOException(Language.T("拒绝分卷链接","リンクは使用できません","Linked volume rejected"));
  string dir=Path.GetDirectoryName(Entry);
  string start=Path.GetFileName(prefix);
  string pattern=kind=="old"?@"^([r-y])([0-9]{2})$":kind=="part"?@"^([0-9]{1,8})\.rar$":@"^([0-9]{2,8})$";
  var numbers=new SortedSet<int>();
  foreach(string f in Directory.EnumerateFiles(dir)){
   string name=Path.GetFileName(f);
   if(!name.StartsWith(start,StringComparison.OrdinalIgnoreCase))continue;
   var m=Regex.Match(name.Substring(start.Length),pattern,CI);
   if(!m.Success)continue;
   int n;
   if(kind=="old")n=(char.ToLowerInvariant(m.Groups[1].Value[0])-'r')*100+int.Parse(m.Groups[2].Value);
   else{
    n=int.Parse(m.Groups[1].Value);
    if(n==0||Index(n,kind=="zip"?2:width)!=m.Groups[1].Value)continue;
   }
   if((File.GetAttributes(f)&FileAttributes.ReparsePoint)!=0)throw new IOException(Language.T("拒绝分卷链接","リンクは使用できません","Linked volume rejected"));
   numbers.Add(n);
  }
  int want=kind=="old"?0:1;
  foreach(int n in numbers){
   if(n!=want)throw Missing(Part(want));
   want++;
  }
  if(numbers.Count==0)throw Missing(Part(want));
  Next=Path.GetFileName(Part(want));
 }
 string Part(int n){
  if(kind=="old")return prefix+(char)('r'+n/100)+Index(n%100,2);
  return prefix+Index(n,kind=="zip"?2:width)+(kind=="part"?".rar":"");
 }
 internal string VerifyListing(string list,string type){
  string header=Regex.Split(list,@"(?m)^----------\r?$")[0];
  var missing=Regex.Match(header,@"(?im)^ERROR = Missing volume\s*:\s*([^\r\n]+)");
  if(missing.Success)throw Missing(missing.Groups[1].Value);
  if(Multi && Regex.IsMatch(header,@"(?im)^ERROR(S:| = )|Unexpected end of archive"))throw Incomplete(Next??"");
  if(type!="Split"){if(kind=="numeric")throw Incomplete(Next??"");return type;}
  var types=Regex.Matches(header,@"(?m)^Type = (\S+)");
  if(kind!="numeric"||types.Count!=2)throw Incomplete(Next??"");
  string inner=types[1].Groups[1].Value;
  if(!string.Equals(inner=="Rar5"?"rar":inner,Expected,StringComparison.OrdinalIgnoreCase))throw Incomplete(inner);
  return inner;
 }
}

