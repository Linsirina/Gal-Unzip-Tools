using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Collections.Generic;

// Canonical entry and output name for a volume set. No renaming or joining on disk.
internal sealed class Volumes {
 internal string Entry,Stem,Expected,Next;
 internal bool Multi,KnownNumeric,IsSfxVolume;
 string prefix,kind;
 int width;
 const RegexOptions CI=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
 static readonly HashSet<string> KnownSplitExts=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
  "7z","zip","rar","tar","gz","gzip","xz","bz2","bzip2","lz4","zst","zstd","liz","lizard","lz5",
  "cab","wim","iso","udf","dmg","lzh","lha","arj","cpio","lzma","lz","enc","rpm","deb","xar","pkg","vhd","vhdx","vmdk","vdi","img"
 };

 static readonly Regex ArchiveFirstPartMagic=new Regex(
  @"^(504B0304|504B0506|377ABCAF271C|526172211A07|04224D18|05224D18|06224D18|FD377A585A00|1F8B08|28B52FFD|425A68|4D534346|4D5357494D00|4C5A4950|78617221|EDABEEDB|1F9D|5353454645)",
  RegexOptions.CultureInvariant);

 static string Index(int i,int width){return i.ToString("D"+width,System.Globalization.CultureInfo.InvariantCulture);}

 static bool HasKnownArchiveMagic(string path){
  try{
   byte[] h=new byte[8];
   using(var f=LongPath.OpenRead(path)){
    int got=f.Read(h,0,h.Length);
    if(got<=0)return false;
    string sig=BitConverter.ToString(h,0,got).Replace("-","");
    return ArchiveFirstPartMagic.IsMatch(sig);
   }
  }catch{return false;}
 }

 // userSelected=true at depth 1 (explicit user right-click); false during depth>1 automatic deep scan.
 internal static Volumes Resolve(string path,bool userSelected=true){
  var set=new Volumes{Entry=path};
  string dir=LongPath.DirName(path);
  string file=LongPath.FileName(path);

  // 1. Compound tar numeric split: e.g., game.tar.gz.001
  var m=Regex.Match(file,@"^(.+)\.(tar\.(?:gz|gzip|xz|bz2|bzip2|lz4|zst|zstd|liz|lizard|lz5|lz|lzma|z))\.([0-9]{3,8})$",CI);
  if(m.Success){
   set.kind="numeric";set.KnownNumeric=true;
   string fullExt=m.Groups[2].Value;
   int lastDot=fullExt.LastIndexOf('.');
   set.Expected=lastDot>=0?fullExt.Substring(lastDot+1):fullExt;
   set.width=m.Groups[3].Length;
   set.prefix=LongPath.Combine(dir,m.Groups[1].Value+"."+fullExt+".");
   set.Entry=set.prefix+Index(1,set.width);
   set.Multi=true;set.Stem=m.Groups[1].Value;
   return set;
  }

  // 2. Single-extension numeric split: e.g., game.7z.001, game.tar.001, movie.mp4.001, data.001
  m=Regex.Match(file,@"^(.+)\.([0-9]{3,8})$",CI);
  if(m.Success){
   string baseName=m.Groups[1].Value;
   string numStr=m.Groups[2].Value;
   int numVal;
   if(int.TryParse(numStr,out numVal)&&numVal>=1){
    int dot=baseName.LastIndexOf('.');
    string ext=dot>0?baseName.Substring(dot+1):"";
    bool known=dot>0&&KnownSplitExts.Contains(ext);
    string pfx=LongPath.Combine(dir,baseName+".");
    string first=pfx+Index(1,numStr.Length);
    string second=pfx+Index(2,numStr.Length);
    bool activate=false;
    if(known){
     // Known archive formats always activate numeric volume checking (preserves missing-part diagnostics).
     activate=true;
    }else{
     // Unknown numeric suffix (e.g., save.2025, slot.001): require real companion volume evidence (part1 + part2).
     bool hasCompanion=LongPath.FileExists(first)&&LongPath.FileExists(second);
     if(hasCompanion){
      // At depth 1 (explicit user click), allow generic binary split merging.
      // During deep auto-scan (depth > 1), also require part1 to carry archive/SSE magic so game saves (save.001 + save.002) are never merged.
      activate=userSelected||HasKnownArchiveMagic(first);
     }
    }
    if(activate){
     set.kind="numeric";
     set.KnownNumeric=known;
     set.Expected=known?ext:null;
     set.width=numStr.Length;
     set.prefix=pfx;
     set.Entry=first;
     set.Multi=true;
     set.Stem=known?baseName.Substring(0,dot):baseName;
     return set;
    }
   }
  }

  // 3. RAR partN.rar or self-extracting part1.exe + part2.rar
  m=Regex.Match(file,@"^(.+)\.part([0-9]{1,8})\.(rar|exe)$",CI);
  if(m.Success){
   string stem=m.Groups[1].Value;
   string numStr=m.Groups[2].Value;
   string tailExt=m.Groups[3].Value;
   int w=numStr.Length;
   string pfx=LongPath.Combine(dir,stem+".part");
   if(!numStr.StartsWith("0")){
    int maxWidth=w;w=1;
    for(int i=maxWidth;i>=1;i--){
     string r1=pfx+Index(1,i)+".rar";
     string e1=pfx+Index(1,i)+".exe";
     if(LongPath.FileExists(r1)||LongPath.FileExists(e1)){w=i;break;}
    }
   }
   string firstRar=pfx+Index(1,w)+".rar";
   string firstExe=pfx+Index(1,w)+".exe";
   string secondRar=pfx+Index(2,w)+".rar";
   bool isExePart=tailExt.Equals("exe",StringComparison.OrdinalIgnoreCase);
   if(isExePart){
    int numVal;
    if(!int.TryParse(numStr,out numVal)||numVal!=1||!LongPath.FileExists(secondRar))return set;
    set.Entry=firstExe;set.IsSfxVolume=true;
   }else{
    if(!LongPath.FileExists(firstRar)&&LongPath.FileExists(firstExe)){
     set.Entry=firstExe;set.IsSfxVolume=true;
    }else{
     set.Entry=firstRar;
    }
   }
   set.kind="part";set.width=w;set.prefix=pfx;
   set.Multi=true;set.Stem=stem;
   return set;
  }

  // 4. Spanned ZIP: .z01 / .z02 ... + .zip
  m=Regex.Match(file,@"^(.+)\.(z[0-9]{2,6}|zip)$",CI);
  if(m.Success){
   string root=LongPath.Combine(dir,m.Groups[1].Value);
   set.Entry=root+".zip";
   if(m.Groups[2].Value.Length==3 && m.Groups[2].Value.Equals("zip",StringComparison.OrdinalIgnoreCase)
     && !LongPath.FileExists(root+".z01") && !LongPath.FileExists(root+".z02"))return set;
   set.kind="zip";set.prefix=root+".z";
   set.Multi=true;set.Stem=m.Groups[1].Value;
   return set;
  }

  // 5. Classic RAR (.rar/.r00/.r01...) and Classic SFX RAR (.exe/.r00/.r01...)
  m=Regex.Match(file,@"^(.+)\.([r-y][0-9]{2}|rar|exe)$",CI);
  if(m.Success){
   string stem=m.Groups[1].Value;
   string ext=m.Groups[2].Value;
   string root=LongPath.Combine(dir,stem);
   bool isRar=ext.Equals("rar",StringComparison.OrdinalIgnoreCase);
   bool isExe=ext.Equals("exe",StringComparison.OrdinalIgnoreCase);
   if(isExe){
    if(!LongPath.FileExists(root+".r00")&&!LongPath.FileExists(root+".r01"))return set;
    set.Entry=root+".exe";set.IsSfxVolume=true;
   }else if(isRar){
    if(!LongPath.FileExists(root+".r00")&&!LongPath.FileExists(root+".r01"))return set;
    set.Entry=root+".rar";
   }else{
    if(char.ToLowerInvariant(ext[0])!='r'&&!LongPath.FileExists(root+".r00"))return set;
    if(!LongPath.FileExists(root+".rar")&&LongPath.FileExists(root+".exe")){
     set.Entry=root+".exe";set.IsSfxVolume=true;
    }else{
     set.Entry=root+".rar";
    }
   }
   set.kind="old";set.prefix=root+".";
   set.Multi=true;set.Stem=stem;
   return set;
  }

  return set;
 }

 internal static IOException Missing(string name){
  return new IOException(Language.T("缺少分卷，请将所有分卷放在同一目录：","不足している分割ファイルを同じフォルダーに置いてください：","Missing volume. Put all parts in the same folder: ")+LongPath.FileName(name));
 }
 internal static IOException Incomplete(string detail){
  return new IOException(Language.T("分卷缺失或压缩包损坏，请检查尾卷和所有编号。","分割ファイルの不足または破損です。最終巻と連番を確認してください。","Missing volume or damaged archive. Check the last part and numbering.")+" "+detail);
 }

 internal void Check(){
  if(!Multi)return;
  if(!LongPath.FileExists(Entry))throw Missing(Entry);
  if(LongPath.IsReparsePoint(Entry))throw new IOException(Language.T("拒绝分卷链接","リンクは使用できません","Linked volume rejected"));
  string dir=LongPath.DirName(Entry);
  string start=LongPath.FileName(prefix);
  string pattern=kind=="old"?@"^([r-y])([0-9]{2})$":kind=="part"?@"^([0-9]{1,8})\.(rar|exe)$":@"^([0-9]{2,8})$";
  var numbers=new SortedSet<int>();
  foreach(var item in LongPath.EnumerateDirect(dir)){
   if(item.IsDirectory)continue;
   string name=item.Name;
   if(!name.StartsWith(start,StringComparison.OrdinalIgnoreCase))continue;
   var m=Regex.Match(name.Substring(start.Length),pattern,CI);
   if(!m.Success)continue;
   int n;
   if(kind=="old"){
    n=(char.ToLowerInvariant(m.Groups[1].Value[0])-'r')*100+int.Parse(m.Groups[2].Value);
   }else{
    n=int.Parse(m.Groups[1].Value);
    if(n==0||Index(n,kind=="zip"?2:width)!=m.Groups[1].Value)continue;
    if(kind=="part"&&m.Groups[2].Value.Equals("exe",StringComparison.OrdinalIgnoreCase)&&n!=1)continue;
   }
   if(item.IsReparsePoint)throw new IOException(Language.T("拒绝分卷链接","リンクは使用できません","Linked volume rejected"));
   numbers.Add(n);
  }
  int want=kind=="old"?0:1;
  foreach(int n in numbers){
   if(n!=want)throw Missing(Part(want));
   want++;
  }
  if(numbers.Count==0)throw Missing(Part(want));
  Next=LongPath.FileName(Part(want));
 }

 string Part(int n){
  if(kind=="old")return prefix+(char)('r'+n/100)+Index(n%100,2);
  if(kind=="part")return prefix+Index(n,width)+(n==1&&IsSfxVolume?".exe":".rar");
  return prefix+Index(n,kind=="zip"?2:width);
 }

 static bool MatchesExpected(string inner,string expected){
  if(string.IsNullOrEmpty(expected))return true;
  string e=expected.ToLowerInvariant();
  string t=inner.ToLowerInvariant();
  if(t==e)return true;
  if(e=="rar"&&(t=="rar"||t=="rar5"))return true;
  if((e=="gz"||e=="gzip")&&t=="gzip")return true;
  if((e=="bz2"||e=="bzip2")&&t=="bzip2")return true;
  if((e=="zst"||e=="zstd")&&t=="zstd")return true;
  if((e=="liz"||e=="lizard")&&t=="lizard")return true;
  if(e=="lz"&&t=="lzip")return true;
  if(e=="lha"&&t=="lzh")return true;
  if((e=="iso"||e=="img")&&(t=="iso"||t=="udf"||t=="fat"||t=="ntfs"||t=="ext"||t=="gpt"||t=="mbr"||t=="apfs"||t=="hfs"))return true;
  return false;
 }

 internal string VerifyListing(string list,string type){
  string header=Regex.Split(list,@"(?m)^----------\r?$")[0];
  var missing=Regex.Match(header,@"(?im)^ERROR = Missing volume\s*:\s*([^\r\n]+)");
  if(missing.Success)throw Missing(missing.Groups[1].Value);
  if(Multi && Regex.IsMatch(header,@"(?im)^ERROR(S:| = )|Unexpected end of archive"))throw Incomplete(Next??"");
  if(type!="Split"){
   if(kind=="numeric"&&!string.IsNullOrEmpty(Expected)&&!MatchesExpected(type,Expected))throw Incomplete(Next??"");
   return type;
  }
  var types=Regex.Matches(header,@"(?m)^Type = (\S+)");
  if(kind!="numeric")throw Incomplete(Next??"");
  if(types.Count>=2){
   string inner=types[1].Groups[1].Value;
   if(!string.IsNullOrEmpty(Expected)&&!MatchesExpected(inner,Expected))throw Incomplete(inner);
   return inner;
  }
  if(KnownNumeric && !string.Equals(Expected,"enc",StringComparison.OrdinalIgnoreCase))throw Incomplete(Next??"");
  return "Split";
 }
}
