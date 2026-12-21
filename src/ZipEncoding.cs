using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

// Detects legacy non-UTF-8 ZIP filename encodings (Shift-JIS / GBK / Big5 / EUC-KR / unflagged UTF-8)
// from the Central Directory and renames garbled paths in the staging directory back to true Unicode.
internal static class ZipEncoding {
 const uint SigEocd=0x06054B50;
 const uint SigZip64Locator=0x07064B50;
 const uint SigZip64Eocd=0x06064B50;
 const uint SigCentralDir=0x02014B50;

 sealed class RawEntry {
  public byte[] NameBytes;
  public byte HostOs;
  public bool IsDir;
 }

 static uint ReadU32(byte[] b,int o){return BitConverter.ToUInt32(b,o);}
 static ushort ReadU16(byte[] b,int o){return BitConverter.ToUInt16(b,o);}
 static long ReadI64(byte[] b,int o){return BitConverter.ToInt64(b,o);}

 static List<RawEntry> ReadLegacyEntries(string zipPath){
  var entries=new List<RawEntry>();
  using(var fs=LongPath.OpenRead(zipPath)){
   long len=fs.Length;
   if(len<22)return entries;
   int tailLen=(int)Math.Min(len,65557L);
   byte[] tail=new byte[tailLen];
   fs.Seek(len-tailLen,SeekOrigin.Begin);
   int read=0;
   while(read<tailLen){
    int n=fs.Read(tail,read,tailLen-read);
    if(n<=0)break;
    read+=n;
   }
   int eocdPos=-1;
   for(int i=read-22;i>=0;i--){
    if(tail[i]==0x50&&tail[i+1]==0x4B&&tail[i+2]==0x05&&tail[i+3]==0x06){
     int commentLen=ReadU16(tail,i+20);
     if(i+22+commentLen==read){eocdPos=i;break;}
    }
   }
   if(eocdPos<0)return entries;
   long cdSize=ReadU32(tail,eocdPos+12);
   long cdOffset=ReadU32(tail,eocdPos+16);
   // Handle ZIP64 EOCD if needed
   if(cdOffset==0xFFFFFFFFL||cdSize==0xFFFFFFFFL){
    int locPos=eocdPos-20;
    if(locPos>=0&&ReadU32(tail,locPos)==SigZip64Locator){
     long z64Off=ReadI64(tail,locPos+8);
     if(z64Off>=0&&z64Off+56<=len){
      byte[] z64=new byte[56];
      fs.Seek(z64Off,SeekOrigin.Begin);
      if(fs.Read(z64,0,56)==56&&ReadU32(z64,0)==SigZip64Eocd){
       cdSize=ReadI64(z64,40);
       cdOffset=ReadI64(z64,48);
      }
     }
    }
   }
   if(cdOffset<0||cdSize<=0||cdOffset+cdSize>len||cdSize>64L*1024*1024)return entries;
   byte[] cd=new byte[(int)cdSize];
   fs.Seek(cdOffset,SeekOrigin.Begin);
   int got=0;
   while(got<cd.Length){
    int n=fs.Read(cd,got,cd.Length-got);
    if(n<=0)break;
    got+=n;
   }
   int pos=0;
   while(pos+46<=got){
    if(ReadU32(cd,pos)!=SigCentralDir)break;
    byte hostOs=cd[pos+5];
    ushort flags=ReadU16(cd,pos+8);
    int nameLen=ReadU16(cd,pos+28);
    int extraLen=ReadU16(cd,pos+30);
    int commentLen=ReadU16(cd,pos+32);
    if(pos+46+nameLen>got)break;
    bool utf8Flag=(flags&0x0800)!=0;
    if(!utf8Flag&&nameLen>0){
     bool hasHigh=false;
     for(int i=0;i<nameLen;i++)if(cd[pos+46+i]>=0x80){hasHigh=true;break;}
     if(hasHigh){
      byte[] raw=new byte[nameLen];
      Buffer.BlockCopy(cd,pos+46,raw,0,nameLen);
      bool isDir=raw[nameLen-1]==(byte)'/'||raw[nameLen-1]==(byte)'\\';
      entries.Add(new RawEntry{NameBytes=raw,HostOs=hostOs,IsDir=isDir});
     }
    }
    pos+=46+nameLen+extraLen+commentLen;
   }
  }
  return entries;
 }

 static bool TryStrictDecode(Encoding enc,List<RawEntry> entries,out List<string> decoded){
  decoded=new List<string>(entries.Count);
  try{
   Encoding strict=Encoding.GetEncoding(enc.CodePage,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);
   foreach(var e in entries)decoded.Add(strict.GetString(e.NameBytes));
   return true;
  }catch{
   decoded=null;
   return false;
  }
 }

 static int ScoreDecoded(int codePage,List<RawEntry> entries,List<string> decoded){
  int score=0;
  for(int idx=0;idx<entries.Count;idx++){
   byte[] raw=entries[idx].NameBytes;
   string text=decoded[idx];
   // Structural byte bonuses tailored per East Asian codepage
   if(codePage==936){
    for(int i=0;i<raw.Length;i++){
     byte b=raw[i];
     if(b<0x80)continue;
     if(i+1<raw.Length){
      byte b2=raw[i+1];
      if(b>=0xB0&&b<=0xD7&&b2>=0xA1&&b2<=0xFE)score+=6; // GB2312 Level-1 common Simplified Chinese
      else if(b>=0xA1&&b<=0xA9&&b2>=0xA1&&b2<=0xFE)score+=2; // GB2312 punctuation
      else if(b>=0xD8&&b<=0xF7&&b2>=0xA1&&b2<=0xFE)score+=1; // GB2312 Level-2
      else if(b>=0x81&&b<=0xA0)score-=5; // GBK rare/extension block (common Shift-JIS mojibake)
      else if(b2<0xA1)score-=4; // GBK extension with low trail byte
      i++;
     }
    }
   }else if(codePage==932){
    for(int i=0;i<raw.Length;i++){
     byte b=raw[i];
     if(b<0x80)continue;
     if(b>=0xA1&&b<=0xDF){score-=7;continue;} // Halfwidth katakana (classic GBK-as-SJIS mojibake)
     if(i+1<raw.Length){
      byte b2=raw[i+1];
      int word=(b<<8)|b2;
      if(word>=0x829F&&word<=0x82F1)score+=8; // Hiragana
      else if(word>=0x8340&&word<=0x8396)score+=8; // Fullwidth Katakana
      else if(word>=0x8140&&word<=0x81AC)score+=3; // Japanese punctuation
      else if(word>=0x889F&&word<=0x9872)score+=5; // JIS Level-1 Kanji
      else if(word>=0x989F&&word<=0xEAA4)score+=1; // JIS Level-2 Kanji
      else score-=4;
      i++;
     }
    }
   }else if(codePage==950){
    for(int i=0;i<raw.Length;i++){
     byte b=raw[i];
     if(b<0x80)continue;
     if(i+1<raw.Length){
      byte b2=raw[i+1];
      if(b>=0xA4&&b<=0xC6&&((b2>=0x40&&b2<=0x7E)||(b2>=0xA1&&b2<=0xFE)))score+=5; // Big5 common Traditional Chinese
      else if(b>=0xA1&&b<=0xA3)score+=2;
      else score-=3;
      i++;
     }
    }
   }else if(codePage==949){
    for(int i=0;i<raw.Length;i++){
     byte b=raw[i];
     if(b<0x80)continue;
     if(i+1<raw.Length){
      byte b2=raw[i+1];
      if(b>=0xB0&&b<=0xC8&&b2>=0xA1&&b2<=0xFE)score+=7; // KS X 1001 Hangul syllables
      else if(b>=0xCA&&b<=0xFD&&b2>=0xA1&&b2<=0xFE)score+=2;
      else score-=4;
      i++;
     }
    }
   }
   // Unicode character sanity penalties
   foreach(char ch in text){
    if(ch<0x80)continue;
    if(ch>=0xFF61&&ch<=0xFF9F)score-=4; // Halfwidth katakana penalty
    else if(ch>=0x3040&&ch<=0x30FF)score+=4; // Kana bonus
    else if(ch>=0xAC00&&ch<=0xD7A3)score+=4; // Hangul bonus
    else if(ch>=0xE000&&ch<=0xF8FF)score-=10; // Private Use Area
    else if(ch==0xFFFD||char.IsControl(ch))score-=20;
    else if(ch>=0x0400&&ch<=0x04FF&&codePage!=1251&&codePage!=866)score-=3; // Stray Cyrillic in CJK decode
    else if(ch>=0x2500&&ch<=0x257F)score-=3; // Box-drawing chars (common mojibake)
   }
  }
  return score;
 }

 static string SanitizeSegment(string seg){
  if(string.IsNullOrEmpty(seg))return "_";
  var sb=new StringBuilder(seg.Length);
  foreach(char c in seg){
   if(c<32||c=='<'||c=='>'||c==':'||c=='"'||c=='|'||c=='?'||c=='*')sb.Append('_');
   else sb.Append(c);
  }
  string s=sb.ToString().TrimEnd(' ','.');
  if(s.Length==0||s=="."||s=="..")return "_";
  return s;
 }

 static string NormalizeRel(string rel){
  var parts=rel.Replace('/','\\').Split(new[]{'\\'},StringSplitOptions.RemoveEmptyEntries);
  var clean=new List<string>(parts.Length);
  foreach(string p in parts){
   if(p=="."||p=="..")return null;
   clean.Add(SanitizeSegment(p));
  }
  return clean.Count==0?null:string.Join("\\",clean.ToArray());
 }

 // Fix garbled filenames inside stage after 7z extraction of a legacy non-UTF-8 ZIP.
 internal static void FixExtracted(string zipPath,string stage){
  List<RawEntry> entries;
  try{entries=ReadLegacyEntries(zipPath);}catch{return;}
  if(entries.Count==0)return;

  int oem=(int)LongPath.GetOEMCP();
  int acp=(int)LongPath.GetACP();

  Encoding bestEnc=null;
  List<string> bestDecoded=null;

  // 1. Check strict unflagged UTF-8 first
  List<string> utfDecoded;
  if(TryStrictDecode(Encoding.UTF8,entries,out utfDecoded)){
   bestEnc=Encoding.UTF8;
   bestDecoded=utfDecoded;
  }else{
   int[] candidates=new[]{932,936,950,949};
   int bestScore=int.MinValue;
   int sysScore=int.MinValue;
   foreach(int cp in candidates){
    Encoding enc;
    try{enc=Encoding.GetEncoding(cp);}catch{continue;}
    List<string> dec;
    if(!TryStrictDecode(enc,entries,out dec))continue;
    int sc=ScoreDecoded(cp,entries,dec);
    if(cp==oem||cp==acp)sysScore=Math.Max(sysScore,sc);
    if(sc>bestScore){bestScore=sc;bestEnc=enc;bestDecoded=dec;}
   }
   // Only intervene when best encoding clearly beats system OEM/ACP encoding
   if(bestEnc==null||bestEnc.CodePage==oem||bestEnc.CodePage==acp)return;
   if(sysScore!=int.MinValue&&bestScore<=sysScore+4)return;
   if(bestScore<=0)return;
  }

  // Build old -> new relative path mappings.
  // Handles both same-depth renames and flat-to-nested renames (when a legacy codepage swallows '/' as a trail byte).
  var sysEncs=new List<Encoding>();
  try{sysEncs.Add(Encoding.GetEncoding(oem));}catch{}
  if(acp!=oem)try{sysEncs.Add(Encoding.GetEncoding(acp));}catch{}

  var fileMoves=new List<KeyValuePair<string,string>>();
  var dirMap=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
  var cleanupDirs=new HashSet<string>(StringComparer.OrdinalIgnoreCase);

  for(int i=0;i<entries.Count;i++){
   string goodRel=NormalizeRel(bestDecoded[i]);
   if(goodRel==null)continue;
   string[] goodParts=goodRel.Split('\\');
   foreach(var sysEnc in sysEncs){
    string oldRaw=sysEnc.GetString(entries[i].NameBytes);
    string oldRel=NormalizeRel(oldRaw);
    if(oldRel==null||oldRel.Equals(goodRel,StringComparison.OrdinalIgnoreCase))continue;
    string fullOld=LongPath.Combine(stage,oldRel);
    if(!LongPath.Exists(fullOld))continue;
    string[] oldParts=oldRel.Split('\\');
    if(oldParts.Length==goodParts.Length){
     for(int depth=oldParts.Length;depth>=1;depth--){
      string oPrefix=string.Join("\\",oldParts,0,depth);
      string gPrefix=string.Join("\\",goodParts,0,depth);
      if(!oPrefix.Equals(gPrefix,StringComparison.OrdinalIgnoreCase)&&!dirMap.ContainsKey(oPrefix))
       dirMap[oPrefix]=gPrefix;
     }
    }else if(!entries[i].IsDir&&LongPath.FileExists(fullOld)){
     // Path separator was swallowed by legacy multibyte decoder -> relocate file directly to true nested path.
     fileMoves.Add(new KeyValuePair<string,string>(oldRel,goodRel));
     string oldParent=LongPath.DirName(oldRel);
     while(!string.IsNullOrEmpty(oldParent)){
      cleanupDirs.Add(oldParent);
      oldParent=LongPath.DirName(oldParent);
     }
    }
    break;
   }
  }

  foreach(var mv in fileMoves){
   string src=LongPath.Combine(stage,mv.Key);
   string dst=LongPath.Combine(stage,mv.Value);
   if(!LongPath.FileExists(src)||LongPath.Exists(dst))continue;
   try{
    string dstParent=LongPath.DirName(dst);
    if(!string.IsNullOrEmpty(dstParent)&&!LongPath.DirExists(dstParent))LongPath.CreateDirectory(dstParent);
    LongPath.Move(src,dst);
   }catch{}
  }

  if(dirMap.Count>0){
   var ordered=dirMap.OrderByDescending(kv=>kv.Key.Count(c=>c=='\\')).ThenByDescending(kv=>kv.Key.Length).ToList();
   foreach(var kv in ordered){
    string src=LongPath.Combine(stage,kv.Key);
    if(!LongPath.Exists(src))continue;
    string parentRel=LongPath.DirName(kv.Key);
    string newLeaf=LongPath.FileName(kv.Value);
    string dst=string.IsNullOrEmpty(parentRel)?LongPath.Combine(stage,newLeaf):LongPath.Combine(LongPath.Combine(stage,parentRel),newLeaf);
    if(src.Equals(dst,StringComparison.OrdinalIgnoreCase))continue;
    if(LongPath.Exists(dst))continue;
    try{LongPath.Move(src,dst);}catch{}
   }
  }

  foreach(string relDir in cleanupDirs.OrderByDescending(s=>s.Length)){
   string full=LongPath.Combine(stage,relDir);
   try{if(LongPath.DirExists(full)&&LongPath.EnumerateDirect(full).Count==0)LongPath.DeleteDirectoryEmpty(full);}catch{}
  }
 }
}
