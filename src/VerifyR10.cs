using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

// Comprehensive R10 verification covering all 8 new extraction capabilities + legacy ZIP encoding repair.
class VerifyR10 {
 static int passed=0,failed=0;
 static string binDir,passR09Dir,sfxPath,workDir;

 static void Assert(string id,bool ok,string detail=""){
  if(ok){
   passed++;
   Console.WriteLine("PASS "+id+(string.IsNullOrEmpty(detail)?"":" — "+detail));
  }else{
   failed++;
   Console.WriteLine("FAIL "+id+" — "+detail+" | errors="+string.Join(" ; ",Gut.errors.ToArray()));
  }
  Console.Out.Flush();
  Gut.errors.Clear();
  Gut.seen.Clear();
  Gut.sessionPasswords.Clear();
  Gut.ResetControlState();
  Gut.prompt=Gut.Ask;
  Gut.passwordPrompt=null;
  Gut.conflictHandler=delegate(string t,bool d){return TargetConflictAction.Error;};
  Gut.fileOverwriteHandler=delegate(string e,string inc){return FileOverwriteAction.Cancel;};
  Gut.typeConflictHandler=Dialogs.AskTypeConflict;
 }

 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string lpFileName,uint dwDesiredAccess,uint dwShareMode,IntPtr lpSecurityAttributes,uint dwCreationDisposition,uint dwFlagsAndAttributes,IntPtr hTemplateFile);

 static void WriteAds(string path,string content){
  using(var h=CreateFileW(path,0x40000000u,0,IntPtr.Zero,2u,0,IntPtr.Zero)){
   if(h.IsInvalid)throw new IOException("CreateFileW ADS failed: "+path);
   using(var fs=new FileStream(h,FileAccess.Write)){
    byte[] b=new UTF8Encoding(false).GetBytes(content);
    fs.Write(b,0,b.Length);
   }
  }
 }

 static string Sha256(string path){
  using(var s=LongPath.OpenRead(path))
  using(var h=SHA256.Create())
   return BitConverter.ToString(h.ComputeHash(s)).Replace("-","");
 }

 static void Run7z(string args){
  var si=new ProcessStartInfo(Path.Combine(binDir,"7z.exe"),args){
   UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,
   StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
  };
  using(var p=Process.Start(si)){
   var o=p.StandardOutput.ReadToEndAsync();
   var e=p.StandardError.ReadToEndAsync();
   p.WaitForExit();
   System.Threading.Tasks.Task.WaitAll(o,e);
   if(p.ExitCode!=0)throw new Exception("7z setup failed: "+args+"\n"+o.Result+"\n"+e.Result);
  }
 }

 // Pure C# minimal USTAR TAR writer (files & symlinks) - zero external Python dependency.
 sealed class TarSpec {
  public string Name;
  public byte[] Data;
  public string LinkTarget; // non-null -> symlink ('2')
 }

 static void WriteTar(string tarPath,TarSpec[] items){
  using(var fs=File.Create(tarPath)){
   foreach(var it in items){
    byte[] hdr=new byte[512];
    byte[] nameB=Encoding.ASCII.GetBytes(it.Name);
    Buffer.BlockCopy(nameB,0,hdr,0,Math.Min(100,nameB.Length));
    byte[] modeB=Encoding.ASCII.GetBytes("0000644\0");
    Buffer.BlockCopy(modeB,0,hdr,100,modeB.Length);
    byte[] uidB=Encoding.ASCII.GetBytes("0000000\0");
    Buffer.BlockCopy(uidB,0,hdr,108,uidB.Length);
    Buffer.BlockCopy(uidB,0,hdr,116,uidB.Length);
    long sz=(it.LinkTarget==null&&it.Data!=null)?it.Data.Length:0;
    byte[] sizeB=Encoding.ASCII.GetBytes(Convert.ToString(sz,8).PadLeft(11,'0')+"\0");
    Buffer.BlockCopy(sizeB,0,hdr,124,12);
    byte[] mtimeB=Encoding.ASCII.GetBytes("14500000000\0");
    Buffer.BlockCopy(mtimeB,0,hdr,136,12);
    for(int i=148;i<156;i++)hdr[i]=(byte)' ';
    hdr[156]=(byte)(it.LinkTarget!=null?'2':'0');
    if(it.LinkTarget!=null){
     byte[] linkB=Encoding.ASCII.GetBytes(it.LinkTarget);
     Buffer.BlockCopy(linkB,0,hdr,157,Math.Min(100,linkB.Length));
    }
    byte[] magicB=Encoding.ASCII.GetBytes("ustar\0");
    Buffer.BlockCopy(magicB,0,hdr,257,6);
    hdr[263]=(byte)'0';hdr[264]=(byte)'0';
    int sum=0;for(int i=0;i<512;i++)sum+=hdr[i];
    byte[] chkB=Encoding.ASCII.GetBytes(Convert.ToString(sum,8).PadLeft(6,'0')+"\0 ");
    Buffer.BlockCopy(chkB,0,hdr,148,8);
    fs.Write(hdr,0,512);
    if(sz>0){
     fs.Write(it.Data,0,it.Data.Length);
     int pad=(int)((512-(sz%512))%512);
     if(pad>0)fs.Write(new byte[pad],0,pad);
    }
   }
   fs.Write(new byte[1024],0,1024);
  }
 }

 static void WriteMultiZip(string zipPath,KeyValuePair<string,byte[]>[] entries){
  using(var ms=new MemoryStream())
  using(var bw=new BinaryWriter(ms)){
   var offsets=new List<uint>();
   var names=new List<byte[]>();
   var crcs=new List<uint>();
   foreach(var kv in entries){
    byte[] nb=new UTF8Encoding(false).GetBytes(kv.Key);
    uint crc=Crc32(kv.Value);
    offsets.Add((uint)ms.Position);
    names.Add(nb);crcs.Add(crc);
    bw.Write((uint)0x04034B50);
    bw.Write((ushort)20);bw.Write((ushort)0x0800);bw.Write((ushort)0);
    bw.Write((ushort)0);bw.Write((ushort)0);
    bw.Write(crc);bw.Write((uint)kv.Value.Length);bw.Write((uint)kv.Value.Length);
    bw.Write((ushort)nb.Length);bw.Write((ushort)0);
    bw.Write(nb);bw.Write(kv.Value);
   }
   uint cdOffset=(uint)ms.Position;
   for(int i=0;i<entries.Length;i++){
    byte[] nb=names[i];byte[] val=entries[i].Value;
    bw.Write((uint)0x02014B50);
    bw.Write((ushort)20);bw.Write((ushort)20);bw.Write((ushort)0x0800);bw.Write((ushort)0);
    bw.Write((ushort)0);bw.Write((ushort)0);
    bw.Write(crcs[i]);bw.Write((uint)val.Length);bw.Write((uint)val.Length);
    bw.Write((ushort)nb.Length);bw.Write((ushort)0);bw.Write((ushort)0);
    bw.Write((ushort)0);bw.Write((ushort)0);bw.Write((uint)0);bw.Write(offsets[i]);
    bw.Write(nb);
   }
   uint cdSize=(uint)ms.Position-cdOffset;
   bw.Write((uint)0x06054B50);
   bw.Write((ushort)0);bw.Write((ushort)0);
   bw.Write((ushort)entries.Length);bw.Write((ushort)entries.Length);
   bw.Write(cdSize);bw.Write(cdOffset);bw.Write((ushort)0);
   File.WriteAllBytes(zipPath,ms.ToArray());
  }
 }

 static string TreeDigest(string dir){
  if(!LongPath.DirExists(dir))return "absent";
  var items=new List<string>();
  Action<string> scan=null;
  scan=delegate(string cur){
   foreach(var e in LongPath.EnumerateDirect(cur)){
    if(e.IsDirectory)scan(e.FullPath);
    else items.Add(e.FullPath.Substring(dir.Length).ToLowerInvariant()+":"+Sha256(e.FullPath));
   }
  };
  scan(dir);
  items.Sort(StringComparer.Ordinal);
  return string.Join("|",items.ToArray());
 }

 static void WriteLegacyZip(string zipPath,string entryName,Encoding encoding,byte[] payload){
  byte[] nameBytes=encoding.GetBytes(entryName);
  uint crc=Crc32(payload);
  using(var ms=new MemoryStream())
  using(var bw=new BinaryWriter(ms)){
   // Local file header (flag bit11 = 0 -> legacy non-UTF8)
   bw.Write((uint)0x04034B50);
   bw.Write((ushort)20);
   bw.Write((ushort)0);
   bw.Write((ushort)0);
   bw.Write((ushort)0);
   bw.Write((ushort)0);
   bw.Write(crc);
   bw.Write((uint)payload.Length);
   bw.Write((uint)payload.Length);
   bw.Write((ushort)nameBytes.Length);
   bw.Write((ushort)0);
   bw.Write(nameBytes);
   bw.Write(payload);
   uint cdOffset=(uint)ms.Position;
   // Central directory header
   bw.Write((uint)0x02014B50);
   bw.Write((ushort)20);
   bw.Write((ushort)20);
   bw.Write((ushort)0);
   bw.Write((ushort)0);
   bw.Write((ushort)0);
   bw.Write((ushort)0);
   bw.Write(crc);
   bw.Write((uint)payload.Length);
   bw.Write((uint)payload.Length);
   bw.Write((ushort)nameBytes.Length);
   bw.Write((ushort)0);
   bw.Write((ushort)0);
   bw.Write((ushort)0);
   bw.Write((ushort)0);
   bw.Write((uint)0);
   bw.Write((uint)0);
   bw.Write(nameBytes);
   uint cdSize=(uint)ms.Position-cdOffset;
   // EOCD
   bw.Write((uint)0x06054B50);
   bw.Write((ushort)0);
   bw.Write((ushort)0);
   bw.Write((ushort)1);
   bw.Write((ushort)1);
   bw.Write(cdSize);
   bw.Write(cdOffset);
   bw.Write((ushort)0);
   File.WriteAllBytes(zipPath,ms.ToArray());
  }
 }

 static uint Crc32(byte[] data){
  uint crc=0xFFFFFFFF;
  for(int i=0;i<data.Length;i++){
   crc^=data[i];
   for(int b=0;b<8;b++)crc=(crc&1)!=0?(crc>>1)^0xEDB88320:(crc>>1);
  }
  return ~crc;
 }

 static string MakeSub(string name){
  string d=Path.Combine(workDir,name);
  Directory.CreateDirectory(d);
  return d;
 }

 [STAThread] static int Main(string[] args){
  try{return RunAll(args);}
  catch(Exception ex){
   Console.WriteLine("UNHANDLED "+ex.GetType().FullName+": "+ex.Message);
   Console.WriteLine(ex.StackTrace);
   return 2;
  }
 }
 static int RunAll(string[] args){
  LongPath.EnableDotNetLongPaths();
  binDir=Path.GetFullPath(args[0]);
  passR09Dir=Path.GetFullPath(args[1]);
  sfxPath=Path.GetFullPath(args[2]);
  workDir=Path.GetFullPath(args[3]);
  Gut.home=binDir;
  Directory.CreateDirectory(workDir);

  string refFile=Path.Combine(workDir,"ref.txt");
  File.WriteAllText(refFile,"GalUnzipTools-R10-Verification-Payload-"+Guid.NewGuid(),Encoding.UTF8);
  string refHash=Sha256(refFile);

  // =========================================================================
  // 1. Traditional encrypted archives (7z header/content, ZIP AES/ZipCrypto, RAR3/RAR5, encrypted split, nested password reuse)
  // =========================================================================
  {
   string d=MakeSub("01-crypto");
   string cnPw="中文密码テスト#99";
   string asciiPw="Pass!2026_Gal";

   // 1a. 7z encrypted header + Unicode Chinese/Japanese password
   string f7zHdr=Path.Combine(d,"hdr7z.7z");
   Run7z("a -mhe=on -p\""+cnPw+"\" -sccUTF-8 \""+f7zHdr+"\" \""+refFile+"\"");
   Gut.passwordPrompt=delegate(string p,bool enc,string h){return cnPw;};
   Gut.Extract(f7zHdr,false);
   Assert("C01_7z_HeaderEncrypted_UnicodePw",Gut.errors.Count==0&&File.Exists(Path.Combine(d,"hdr7z","ref.txt"))&&Sha256(Path.Combine(d,"hdr7z","ref.txt"))==refHash);

   // 1b. 7z content-only encrypted + Unicode password
   string f7zBody=Path.Combine(d,"body7z.7z");
   Run7z("a -p\""+cnPw+"\" -sccUTF-8 \""+f7zBody+"\" \""+refFile+"\"");
   Gut.passwordPrompt=delegate(string p,bool enc,string h){return cnPw;};
   Gut.Extract(f7zBody,false);
   Assert("C02_7z_ContentEncrypted_UnicodePw",Gut.errors.Count==0&&File.Exists(Path.Combine(d,"body7z","ref.txt"))&&Sha256(Path.Combine(d,"body7z","ref.txt"))==refHash);

   // 1c. ZIP AES-256 encrypted
   string fZipAes=Path.Combine(d,"aes.zip");
   Run7z("a -tzip -mem=AES256 -p\""+asciiPw+"\" -sccUTF-8 \""+fZipAes+"\" \""+refFile+"\"");
   Gut.passwordPrompt=delegate(string p,bool enc,string h){return asciiPw;};
   Gut.Extract(fZipAes,false);
   Assert("C03_ZIP_AES256",Gut.errors.Count==0&&File.Exists(Path.Combine(d,"aes","ref.txt"))&&Sha256(Path.Combine(d,"aes","ref.txt"))==refHash);

   // 1d. ZIP ZipCrypto encrypted
   string fZipCrypto=Path.Combine(d,"zc.zip");
   Run7z("a -tzip -mem=ZipCrypto -p\""+asciiPw+"\" -sccUTF-8 \""+fZipCrypto+"\" \""+refFile+"\"");
   Gut.passwordPrompt=delegate(string p,bool enc,string h){return asciiPw;};
   Gut.Extract(fZipCrypto,false);
   Assert("C04_ZIP_ZipCrypto",Gut.errors.Count==0&&File.Exists(Path.Combine(d,"zc","ref.txt"))&&Sha256(Path.Combine(d,"zc","ref.txt"))==refHash);

   // 1e. RAR3 & RAR5 real fixtures (both header-encrypted and content-encrypted) verified by exact tree SHA-256 against 7z reference
   foreach(string rf in new[]{"rar3-comment-hpsw.rar","rar3-comment-psw.rar","rar5-hpsw.rar","rar5-psw.rar"}){
    string sub=MakeSub("01-crypto\\"+Path.GetFileNameWithoutExtension(rf));
    string copy=Path.Combine(sub,rf);
    File.Copy(Path.Combine(passR09Dir,rf),copy);
    string refOut=Path.Combine(sub,"ref_7z");
    Run7z("x -ppassword -o\""+refOut+"\" -- \""+copy+"\"");
    Gut.passwordPrompt=delegate(string p,bool enc,string h){return "password";};
    Gut.Extract(copy,false);
    string outDir=Path.Combine(sub,Path.GetFileNameWithoutExtension(rf));
    Assert("C05_"+rf,Gut.errors.Count==0&&TreeDigest(outDir)==TreeDigest(refOut)&&Directory.GetFiles(outDir).Length==2);
   }

   // 1f. Wrong password cleans up & does not publish destination
   string fBad=Path.Combine(d,"bad_hdr.7z");
   File.Copy(f7zHdr,fBad);
   Gut.passwordPrompt=delegate(string p,bool enc,string h){return "definitely-wrong";};
   Gut.Extract(fBad,false);
   Assert("C06_WrongPassword_Blocked",Gut.errors.Any(x=>x.Contains("密码错误"))&&!Directory.Exists(Path.Combine(d,"bad_hdr")));

   // 1g. Cancel password prompt cleans up & preserves archive
   string fCan=Path.Combine(d,"can_hdr.7z");
   File.Copy(f7zHdr,fCan);
   Gut.passwordPrompt=delegate(string p,bool enc,string h){return null;};
   Gut.Extract(fCan,false);
   Assert("C07_CancelPassword_Clean",Gut.errors.Any(x=>x.Contains("取消"))&&!Directory.Exists(Path.Combine(d,"can_hdr"))&&File.Exists(fCan));

   // 1h. Deep nested encrypted archive with SAME password -> prompted ONLY ONCE (session password reuse!)
   string fInner=Path.Combine(d,"inner_enc.7z");
   Run7z("a -mhe=on -p\""+cnPw+"\" -sccUTF-8 \""+fInner+"\" \""+refFile+"\"");
   string fOuter=Path.Combine(d,"outer_enc.7z");
   Run7z("a -mhe=on -p\""+cnPw+"\" -sccUTF-8 \""+fOuter+"\" \""+fInner+"\"");
   int promptCalls=0;
   Gut.passwordPrompt=delegate(string p,bool enc,string h){promptCalls++;return cnPw;};
   Gut.Extract(fOuter,true);
   string deepFile=Path.Combine(d,"outer_enc","inner_enc","ref.txt");
   Assert("C08_DeepNested_SessionPasswordReuse",Gut.errors.Count==0&&promptCalls==1&&File.Exists(deepFile)&&Sha256(deepFile)==refHash,"promptCalls="+promptCalls);

   // 1i. Encrypted multivolume (.7z.001 + -mhe=on)
   string subVol=MakeSub("01-crypto\\encvol");
   byte[] big=new byte[140000];new Random(7).NextBytes(big);
   string bigPath=Path.Combine(subVol,"big.bin");
   File.WriteAllBytes(bigPath,big);
   string bigHash=Sha256(bigPath);
   Run7z("a -mx=0 -v64k -mhe=on -p\""+cnPw+"\" -sccUTF-8 \""+Path.Combine(subVol,"ev.7z")+"\" \""+bigPath+"\"");
   File.Delete(bigPath);
   Gut.passwordPrompt=delegate(string p,bool enc,string h){return cnPw;};
   Gut.Extract(Path.Combine(subVol,"ev.7z.002"),false);
   Assert("C09_Encrypted_MultiVolume_7z",Gut.errors.Count==0&&File.Exists(Path.Combine(subVol,"ev","big.bin"))&&Sha256(Path.Combine(subVol,"ev","big.bin"))==bigHash);
  }

  // =========================================================================
  // 2. Full formats (Lizard, LZ5, Zstd, Compound tar, LZ4 filename preservation, SFX .exe, Deep PE protection, disguised ext)
  // =========================================================================
  {
   string d2=MakeSub("02-formats");
   // 2a. Lizard & LZ5 (7-Zip ZS native formats previously blocked)
   string liz2=Path.Combine(d2,"game_liz.liz");
   string lz52=Path.Combine(d2,"game_lz5.lz5");
   Run7z("a -tlizard \""+liz2+"\" \""+refFile+"\"");
   Run7z("a -tlz5 \""+lz52+"\" \""+refFile+"\"");
   Gut.Extract(liz2,false);
   Assert("F01_Lizard",Gut.errors.Count==0&&Sha256(Directory.GetFiles(Path.Combine(d2,"game_liz"))[0])==refHash);
   Gut.Extract(lz52,false);
   Assert("F02_LZ5",Gut.errors.Count==0&&Sha256(Directory.GetFiles(Path.Combine(d2,"game_lz5"))[0])==refHash);

   // 2b. Compound .tar.zst and .tar.lz5
   string fTar=Path.Combine(d2,"pack.tar");
   Run7z("a -ttar \""+fTar+"\" \""+refFile+"\"");
   string fTarZst=Path.Combine(d2,"pack.tar.zst");
   Run7z("a -tzstd \""+fTarZst+"\" \""+fTar+"\"");
   Gut.Extract(fTarZst,false);
   Assert("F03_Compound_TarZst",Gut.errors.Count==0&&File.Exists(Path.Combine(d2,"pack","ref.txt"))&&Sha256(Path.Combine(d2,"pack","ref.txt"))==refHash);

   string fTarLz5=Path.Combine(d2,"pack2.tar.lz5");
   Run7z("a -tlz5 \""+fTarLz5+"\" \""+fTar+"\"");
   Gut.Extract(fTarLz5,false);
   Assert("F04_Compound_TarLz5",Gut.errors.Count==0&&File.Exists(Path.Combine(d2,"pack2","ref.txt"))&&Sha256(Path.Combine(d2,"pack2","ref.txt"))==refHash);

   // 2c. Single-file LZ4 preserves extension when meaningful (readme.txt.lz4 -> readme.txt), keeps payload.bin for bare a.lz4
   string fLz4Named=Path.Combine(d2,"readme.txt.lz4");
   Run7z("a -tlz4 \""+fLz4Named+"\" \""+refFile+"\"");
   Gut.Extract(fLz4Named,false);
   Assert("F05_LZ4_PreserveRealName",Gut.errors.Count==0&&File.Exists(Path.Combine(d2,"readme.txt","readme.txt"))&&Sha256(Path.Combine(d2,"readme.txt","readme.txt"))==refHash);

   // 2d. SFX .exe extraction (Level 1 + Deep recursion) AND plain PE .exe NOT unpacked in deep recursion!
   string fSfx=Path.Combine(d2,"game_sfx.exe");
   Run7z("a \"-sfx"+sfxPath+"\" \""+fSfx+"\" \""+refFile+"\"");
   Gut.Extract(fSfx,false);
   Assert("F06_SFX_Level1",Gut.errors.Count==0&&File.Exists(Path.Combine(d2,"game_sfx","ref.txt"))&&Sha256(Path.Combine(d2,"game_sfx","ref.txt"))==refHash);

   // Put SFX .exe AND a plain PE .exe (7z.exe copy) inside an outer zip and run Deep Extract!
   string mixDir=MakeSub("02-formats\\deep_exe_src");
   File.Copy(fSfx,Path.Combine(mixDir,"nested_sfx.exe"));
   string plainExe=Path.Combine(mixDir,"GameMain.exe");
   File.Copy(Path.Combine(binDir,"7z.exe"),plainExe);
   string plainExeHash=Sha256(plainExe);
   string deepOuter=Path.Combine(d2,"deep_exe.zip");
   Run7z("a \""+deepOuter+"\" \""+Path.Combine(mixDir,"nested_sfx.exe")+"\" \""+plainExe+"\"");
   Gut.Extract(deepOuter,true);
   bool sfxUnpacked=File.Exists(Path.Combine(d2,"deep_exe","nested_sfx","ref.txt"))&&Sha256(Path.Combine(d2,"deep_exe","nested_sfx","ref.txt"))==refHash;
   bool plainIntact=File.Exists(Path.Combine(d2,"deep_exe","GameMain.exe"))&&!Directory.Exists(Path.Combine(d2,"deep_exe","GameMain"))&&Sha256(Path.Combine(d2,"deep_exe","GameMain.exe"))==plainExeHash;
   Assert("F07_Deep_SFX_Unpacked_And_PlainPE_Preserved",Gut.errors.Count==0&&sfxUnpacked&&plainIntact,"sfx="+sfxUnpacked+" peIntact="+plainIntact);

   // 2e. Disguised archive extension in deep mode (.7z renamed to .dat)
   string fDisguised=Path.Combine(mixDir,"secret.dat");
   Run7z("a -t7z \""+fDisguised+"\" \""+refFile+"\"");
   string outerDisguised=Path.Combine(d2,"disguised.zip");
   Run7z("a \""+outerDisguised+"\" \""+fDisguised+"\"");
   Gut.Extract(outerDisguised,true);
   Assert("F08_Deep_DisguisedExt_Magic",Gut.errors.Count==0&&File.Exists(Path.Combine(d2,"disguised","secret","ref.txt"))&&Sha256(Path.Combine(d2,"disguised","secret","ref.txt"))==refHash);
  }

  // =========================================================================
  // 3. Extended multivolumes (.tar.001, generic .bin.001/.002, .enc.001/.002)
  // =========================================================================
  {
   string d=MakeSub("03-volumes");
   byte[] big=new byte[140000];new Random(99).NextBytes(big);
   string rawPath=Path.Combine(d,"raw.bin");
   File.WriteAllBytes(rawPath,big);
   string rawHash=Sha256(rawPath);

   // 3a. .tar.001 / .002 / .003
   string dTar=MakeSub("03-volumes\\tarvol");
   Run7z("a -ttar -v64k \""+Path.Combine(dTar,"pack.tar")+"\" \""+rawPath+"\"");
   Gut.Extract(Path.Combine(dTar,"pack.tar.002"),false);
   Assert("V01_Tar_NumericSplit",Gut.errors.Count==0&&File.Exists(Path.Combine(dTar,"pack","raw.bin"))&&Sha256(Path.Combine(dTar,"pack","raw.bin"))==rawHash);

   // 3b. Generic binary split .bin.001 / .bin.002 -> merges directly back to file
   string dBin=MakeSub("03-volumes\\binvol");
   byte[] p1=big.Take(70000).ToArray();
   byte[] p2=big.Skip(70000).ToArray();
   File.WriteAllBytes(Path.Combine(dBin,"movie.bin.001"),p1);
   File.WriteAllBytes(Path.Combine(dBin,"movie.bin.002"),p2);
   Gut.Extract(Path.Combine(dBin,"movie.bin.002"),false);
   Assert("V02_GenericBinarySplit",Gut.errors.Count==0&&File.Exists(Path.Combine(dBin,"movie.bin"))&&Sha256(Path.Combine(dBin,"movie.bin"))==rawHash);

   // 3c. Split SSE .enc.001 / .enc.002 -> merges AND decrypts SSE automatically!
   string dEncVol=MakeSub("03-volumes\\encsplit");
   string sseSrc=Path.Combine(dEncVol,"secret_gal.txt");
   File.Copy(refFile,sseSrc);
   string ssePw="分卷SSE密码テスト";
   if(Console.InputEncoding.GetPreamble().Length!=0)try{Console.InputEncoding=new UTF8Encoding(false);}catch{}
   var jp=new Process{StartInfo=new ProcessStartInfo(Path.Combine(binDir,@"jre\bin\java.exe"),"-Dfile.encoding=UTF-8 -jar \""+Path.Combine(binDir,"ssefenc.jar")+"\" enc \""+sseSrc+"\""){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true}};
   jp.Start();
   var jo=jp.StandardOutput.ReadToEndAsync();var je=jp.StandardError.ReadToEndAsync();
   byte[] pwBytes=new UTF8Encoding(false).GetBytes(ssePw+"\n"+ssePw+"\n");
   jp.StandardInput.BaseStream.Write(pwBytes,0,pwBytes.Length);jp.StandardInput.Close();jp.WaitForExit();
   System.Threading.Tasks.Task.WaitAll(jo,je);
   File.Delete(sseSrc);
   byte[] encAll=File.ReadAllBytes(sseSrc+".enc");
   File.Delete(sseSrc+".enc");
   int half=encAll.Length/2;
   File.WriteAllBytes(Path.Combine(dEncVol,"secret_gal.txt.enc.001"),encAll.Take(half).ToArray());
   File.WriteAllBytes(Path.Combine(dEncVol,"secret_gal.txt.enc.002"),encAll.Skip(half).ToArray());
   Gut.passwordPrompt=delegate(string p,bool isEnc,string h){return ssePw;};
   Gut.Extract(Path.Combine(dEncVol,"secret_gal.txt.enc.002"),false);
   string sseOut=Path.Combine(dEncVol,"secret_gal.txt","secret_gal.txt");
   Assert("V03_Split_SSE_ENC_MergeAndDecrypt",Gut.errors.Count==0&&File.Exists(sseOut)&&Sha256(sseOut)==refHash);

   // 3d. Self-extracting RAR volume resolution (part1.exe + part2.rar & classic .exe + .r00)
   string dSfxVol=MakeSub("03-volumes\\sfxresolve");
   File.WriteAllBytes(Path.Combine(dSfxVol,"gal.part1.exe"),new byte[]{1,2});
   File.WriteAllBytes(Path.Combine(dSfxVol,"gal.part2.rar"),new byte[]{3,4});
   var rPart=Volumes.Resolve(Path.Combine(dSfxVol,"gal.part2.rar"));
   rPart.Check();
   File.WriteAllBytes(Path.Combine(dSfxVol,"old.exe"),new byte[]{1,2});
   File.WriteAllBytes(Path.Combine(dSfxVol,"old.r00"),new byte[]{3,4});
   var rOld=Volumes.Resolve(Path.Combine(dSfxVol,"old.r00"));
   rOld.Check();
   Assert("V04_SFX_Volume_ResolveAndCheck",
    rPart.Multi&&rPart.IsSfxVolume&&rPart.Entry.EndsWith("gal.part1.exe")&&rPart.Stem=="gal"&&
    rOld.Multi&&rOld.IsSfxVolume&&rOld.Entry.EndsWith("old.exe")&&rOld.Stem=="old");
  }

  // =========================================================================
  // 4. Security & compatibility: ADS skipped, safe relative symlink works, escaping symlink blocked, ZipSlip blocked, cross-platform odd names sanitized
  // =========================================================================
  {
   string d=MakeSub("04-security");
   // 4a. WIM with NTFS Alternate Data Stream -> extracted cleanly with -sns-
   string adsSrc=Path.Combine(d,"ads_src.txt");
   File.WriteAllText(adsSrc,"ads-content");
   WriteAds(adsSrc+":Zone.Identifier","[ZoneTransfer]\r\nZoneId=3");
   string adsWim=Path.Combine(d,"ads.wim");
   Run7z("a -twim -sns \""+adsWim+"\" \""+adsSrc+"\"");
   Gut.Extract(adsWim,false);
   Assert("S01_ADS_SkippedCleanly",Gut.errors.Count==0&&File.Exists(Path.Combine(d,"ads","ads_src.txt"))&&File.ReadAllText(Path.Combine(d,"ads","ads_src.txt"))=="ads-content");

   // 4b. Safe relative symlink in TAR (non-admin materialized) & escaping symlink blocked (pure C#, no Python needed)
   string safeTar=Path.Combine(d,"safe_link.tar");
   string evilTar=Path.Combine(d,"evil_link.tar");
   string slipZip=Path.Combine(d,"zipslip.zip");
   string oddZip=Path.Combine(d,"odd_names.zip");
   WriteTar(safeTar,new[]{
    new TarSpec{Name="sub/real.txt",Data=Encoding.ASCII.GetBytes("link-ok")},
    new TarSpec{Name="sub/alias.txt",LinkTarget="real.txt"}
   });
   WriteTar(evilTar,new[]{
    new TarSpec{Name="bad.txt",LinkTarget="../../Windows/win.ini"}
   });
   WriteMultiZip(slipZip,new[]{
    new KeyValuePair<string,byte[]>("../escape.txt",Encoding.ASCII.GetBytes("bad"))
   });
   WriteMultiZip(oddZip,new[]{
    new KeyValuePair<string,byte[]>("folder/con.txt",Encoding.ASCII.GetBytes("1")),
    new KeyValuePair<string,byte[]>("folder/a:b.txt",Encoding.ASCII.GetBytes("2")),
    new KeyValuePair<string,byte[]>("folder/tail .txt",Encoding.ASCII.GetBytes("3"))
   });

   Gut.Extract(safeTar,false);
   string aliasFile=Path.Combine(d,"sub","alias.txt");
   Assert("S02_SafeRelativeSymlink_Allowed",Gut.errors.Count==0&&File.Exists(aliasFile)&&File.ReadAllText(aliasFile)=="link-ok");

   Gut.Extract(evilTar,false);
   Assert("S03_EscapingSymlink_Blocked",Gut.errors.Any(x=>x.Contains("越界链接"))&&!Directory.Exists(Path.Combine(d,"evil_link")));

   Gut.Extract(slipZip,false);
   Assert("S04_ZipSlip_Blocked",Gut.errors.Any(x=>x.Contains("不安全路径"))&&!File.Exists(Path.Combine(workDir,"escape.txt")));

   Gut.Extract(oddZip,false);
   Assert("S05_CrossPlatformOddNames_Sanitized",Gut.errors.Count==0&&Directory.Exists(Path.Combine(d,"folder"))&&Directory.GetFiles(Path.Combine(d,"folder")).Length==3);
  }

  // =========================================================================
  // 5. Long path (>260 chars, ~330 chars)
  // =========================================================================
  {
   string d=MakeSub("05-longpath");
   string seg="长路径测试_日本語フォルダ_0123456789_ABCDEFGHIJ";
   string deepDir=d;
   for(int i=0;i<6;i++)deepDir=LongPath.Combine(deepDir,seg+"_"+i);
   LongPath.CreateDirectory(deepDir);
   string lpFile=LongPath.Combine(deepDir,"payload_long.txt");
   LongPath.CopyFile(refFile,lpFile,true);
   string lpArc=Path.Combine(d,"longtest.7z");
   Run7z("a \""+lpArc+"\" \""+LongPath.Combine(d,seg+"_0")+"\"");
   LongPath.DeleteRecursive(LongPath.Combine(d,seg+"_0"));
   Gut.Extract(lpArc,false);
   Assert("L01_LongPath_Over300Chars",Gut.errors.Count==0&&LongPath.FileExists(lpFile)&&lpFile.Length>280&&Sha256(lpFile)==refHash,"len="+lpFile.Length);
  }

  // =========================================================================
  // 6. Legacy non-UTF-8 ZIP encoding auto-repair (GBK on JP system, Shift-JIS preserved, unflagged UTF-8 repaired)
  // =========================================================================
  {
   string d=MakeSub("06-zipenc");
   byte[] payload=Encoding.UTF8.GetBytes("galgame-encoding-ok");

   // 6a. GBK (CP936) legacy ZIP
   string gbkZip=Path.Combine(d,"gbk_game.zip");
   WriteLegacyZip(gbkZip,"中文游戏目录/角色立绘档案.txt",Encoding.GetEncoding(936),payload);
   Gut.Extract(gbkZip,false);
   string gbkOut=Path.Combine(d,"中文游戏目录","角色立绘档案.txt");
   Assert("E01_LegacyZip_GBK_AutoRepaired",Gut.errors.Count==0&&File.Exists(gbkOut)&&File.ReadAllText(gbkOut)=="galgame-encoding-ok");

   // 6b. Shift-JIS (CP932) legacy ZIP
   string sjisZip=Path.Combine(d,"sjis_game.zip");
   WriteLegacyZip(sjisZip,"日本語ゲーム/キャラクター設定.txt",Encoding.GetEncoding(932),payload);
   Gut.Extract(sjisZip,false);
   string sjisOut=Path.Combine(d,"日本語ゲーム","キャラクター設定.txt");
   Assert("E02_LegacyZip_ShiftJIS_Intact",Gut.errors.Count==0&&File.Exists(sjisOut)&&File.ReadAllText(sjisOut)=="galgame-encoding-ok");

   // 6c. Unflagged UTF-8 legacy ZIP
   string utfZip=Path.Combine(d,"utf_unflagged.zip");
   WriteLegacyZip(utfZip,"混合目录_テスト/数据ファイル.txt",new UTF8Encoding(false),payload);
   Gut.Extract(utfZip,false);
   string utfOut=Path.Combine(d,"混合目录_テスト","数据ファイル.txt");
   Assert("E03_LegacyZip_UnflaggedUTF8_Repaired",Gut.errors.Count==0&&File.Exists(utfOut)&&File.ReadAllText(utfOut)=="galgame-encoding-ok");
  }

  // =========================================================================
  // 7. Destination conflict strategies (AutoRename, MergeOverwrite + per-file Yes/No/AutoRename, Skip, Cancel)
  // =========================================================================
  {
   string d=MakeSub("07-conflict");
   string srcDir=Path.Combine(d,"src_pkg");
   Directory.CreateDirectory(srcDir);
   string pkgDir=Path.Combine(srcDir,"MyGame");
   Directory.CreateDirectory(pkgDir);
   File.WriteAllText(Path.Combine(pkgDir,"a.txt"),"NEW_A");
   File.WriteAllText(Path.Combine(pkgDir,"b.txt"),"NEW_B");
   string pkgZip=Path.Combine(d,"MyGame.zip");
   Run7z("a \""+pkgZip+"\" \""+pkgDir+"\"");

   // Prepare pre-existing destination
   string existingDir=Path.Combine(d,"MyGame");
   Directory.CreateDirectory(existingDir);
   File.WriteAllText(Path.Combine(existingDir,"a.txt"),"OLD_A");
   File.WriteAllText(Path.Combine(existingDir,"b.txt"),"OLD_B");
   File.WriteAllText(Path.Combine(existingDir,"keep.txt"),"KEEP");

   // 7a. AutoRename -> MyGame (2), existing untouched
   Gut.conflictHandler=delegate(string t,bool isDir){return TargetConflictAction.AutoRename;};
   Gut.Extract(pkgZip,false);
   Assert("K01_Conflict_AutoRename",
    Gut.errors.Count==0&&File.ReadAllText(Path.Combine(existingDir,"a.txt"))=="OLD_A"&&File.ReadAllText(Path.Combine(d,"MyGame (2)","a.txt"))=="NEW_A");

   // 7b. MergeOverwrite with per-file NoToAll (skip existing)
   Gut.conflictHandler=delegate(string t,bool isDir){return TargetConflictAction.MergeOverwrite;};
   Gut.fileOverwriteHandler=delegate(string e,string inc){return FileOverwriteAction.NoToAll;};
   Gut.Extract(pkgZip,false);
   Assert("K02_Conflict_Merge_SkipAll",
    Gut.errors.Count==0&&File.ReadAllText(Path.Combine(existingDir,"a.txt"))=="OLD_A"&&File.ReadAllText(Path.Combine(existingDir,"keep.txt"))=="KEEP");

   // 7c. MergeOverwrite with per-file AutoRename
   Gut.conflictHandler=delegate(string t,bool isDir){return TargetConflictAction.MergeOverwrite;};
   Gut.fileOverwriteHandler=delegate(string e,string inc){return FileOverwriteAction.AutoRename;};
   Gut.Extract(pkgZip,false);
   Assert("K03_Conflict_Merge_FileAutoRename",
    Gut.errors.Count==0&&File.ReadAllText(Path.Combine(existingDir,"a.txt"))=="OLD_A"&&File.ReadAllText(Path.Combine(existingDir,"a (2).txt"))=="NEW_A");

   // 7d. MergeOverwrite with per-file YesToAll (overwrite existing)
   Gut.conflictHandler=delegate(string t,bool isDir){return TargetConflictAction.MergeOverwrite;};
   Gut.fileOverwriteHandler=delegate(string e,string inc){return FileOverwriteAction.YesToAll;};
   Gut.Extract(pkgZip,false);
   Assert("K04_Conflict_Merge_OverwriteAll",
    Gut.errors.Count==0&&File.ReadAllText(Path.Combine(existingDir,"a.txt"))=="NEW_A"&&File.ReadAllText(Path.Combine(existingDir,"b.txt"))=="NEW_B"&&File.ReadAllText(Path.Combine(existingDir,"keep.txt"))=="KEEP");

   // 7e. Skip -> leaves no staging dirs behind
   Gut.conflictHandler=delegate(string t,bool isDir){return TargetConflictAction.Skip;};
   Gut.Extract(pkgZip,false);
   bool noStage=Directory.GetDirectories(d,".gut-*").Length==0;
   Assert("K05_Conflict_Skip_CleanStage",Gut.errors.Count==0&&noStage);
  }

  // =========================================================================
  // 8. Runtime control: Background mode, Pause -> Resume, and Mid-extraction Cancel with automatic staging cleanup
  // =========================================================================
  {
   string d=MakeSub("08-control");
   // Create a ~96 MB compressible LZMA2 7z archive so extraction runs long enough (~0.5-1.5s) to exercise Pause/Resume and mid-extraction Cancel reliably.
   string bigSrc=Path.Combine(d,"heavy.bin");
   byte[] block=new byte[1024*1024];
   var rnd=new Random(12345);
   using(var fs=File.Create(bigSrc)){
    for(int i=0;i<96;i++){
     // Semi-compressible pattern: fast to build, takes noticeable CPU time to LZMA2-decode
     for(int k=0;k<block.Length;k+=64){
      int v=rnd.Next();
      block[k]=(byte)v;block[k+1]=(byte)(v>>8);block[k+2]=(byte)(i&255);
     }
     fs.Write(block,0,block.Length);
    }
   }
   string heavyHash=Sha256(bigSrc);
   string heavyArc=Path.Combine(d,"heavy.7z");
   Run7z("a -mx=3 -mmt=1 \""+heavyArc+"\" \""+bigSrc+"\"");
   File.Delete(bigSrc);

   // 8a. Background + Pause + Resume completes intact
   var worker1=new Thread(delegate(){Gut.Extract(heavyArc,false);});
   worker1.Start();
   for(int w=0;w<100&&worker1.IsAlive&&Directory.GetDirectories(d,".gut-*").Length==0;w++)Thread.Sleep(10);
   Gut.SetBackground(true);
   Gut.SetPaused(true);
   Thread.Sleep(300);
   Gut.SetPaused(false);
   worker1.Join();
   bool pauseOk=Gut.errors.Count==0&&File.Exists(Path.Combine(d,"heavy","heavy.bin"))&&Sha256(Path.Combine(d,"heavy","heavy.bin"))==heavyHash;
   Assert("P01_Background_Pause_Resume",pauseOk);

   // 8b. Mid-extraction Cancel stops cleanly and removes .gut-* staging folder
   string heavyArc2=Path.Combine(d,"heavy_cancel.7z");
   File.Copy(heavyArc,heavyArc2);
   var worker2=new Thread(delegate(){Gut.Extract(heavyArc2,false);});
   worker2.Start();
   for(int w=0;w<200&&worker2.IsAlive&&Directory.GetDirectories(d,".gut-*").Length==0;w++)Thread.Sleep(5);
   Thread.Sleep(30);
   Gut.RequestCancel();
   worker2.Join();
   bool noLeftover=Directory.GetDirectories(d,".gut-*").Length==0;
   bool noOutput=!Directory.Exists(Path.Combine(d,"heavy_cancel"));
   bool cancelRecorded=Gut.errors.Any(x=>x.Contains("取消"));
   Assert("P02_MidExtract_Cancel_CleansStaging",noLeftover&&noOutput&&cancelRecorded,"noLeftover="+noLeftover+" noOutput="+noOutput);
  }

  // =========================================================================
  // 9. Independent Audit Regressions (A01-A07: type conflicts both ways & top-level,
  //    deep merge ignoring pre-existing old archives, smart preserving inner TAR,
  //    plain numeric extensions / save pairs, partial skip & mid-merge cancel)
  // =========================================================================
  {
   // A01: Incoming file vs existing directory during merge with YesToAll -> NEVER deletes existing dir
   foreach(var mode in new[]{TypeConflictAction.Skip,TypeConflictAction.AutoRename,TypeConflictAction.Cancel}){
    string d=MakeSub("09-audit\\A01_"+mode);
    string inFile=Path.Combine(d,"save");File.WriteAllText(inFile,"incoming-file-payload");
    string zip=Path.Combine(d,"game.zip");Run7z("a \""+zip+"\" \""+inFile+"\"");File.Delete(inFile);
    string slotDir=Path.Combine(d,"game","save");Directory.CreateDirectory(slotDir);
    string slotFile=Path.Combine(slotDir,"slot1.dat");File.WriteAllText(slotFile,"precious-save-data");
    string slotHash=Sha256(slotFile);
    Gut.conflictHandler=delegate(string t,bool isDir){return TargetConflictAction.MergeOverwrite;};
    Gut.fileOverwriteHandler=delegate(string e,string inc){return FileOverwriteAction.YesToAll;};
    Gut.typeConflictHandler=delegate(string ex,bool exIsDir,string inc){return exIsDir?mode:TypeConflictAction.Cancel;};
    Gut.Extract(zip,false);
    bool intact=Directory.Exists(slotDir)&&File.Exists(slotFile)&&Sha256(slotFile)==slotHash;
    bool modeOk=mode==TypeConflictAction.Skip?(Gut.errors.Count==0&&!File.Exists(Path.Combine(d,"game","save (2)")))
     :mode==TypeConflictAction.AutoRename?(Gut.errors.Count==0&&File.Exists(Path.Combine(d,"game","save (2)"))&&File.ReadAllText(Path.Combine(d,"game","save (2)"))=="incoming-file-payload")
     :(Gut.errors.Any(x=>x.Contains("取消"))&&Directory.GetDirectories(d,".gut-*").Length==0);
    Assert("A01_TypeConflict_DirVsFile_"+mode,intact&&modeOk);
   }

   // A02: Reverse conflict: incoming directory vs existing file during merge with YesToAll -> NEVER deletes existing file
   foreach(var mode in new[]{TypeConflictAction.Skip,TypeConflictAction.AutoRename,TypeConflictAction.Cancel}){
    string d=MakeSub("09-audit\\A02_"+mode);
    string srcRoot=Path.Combine(d,"src_in","save");Directory.CreateDirectory(srcRoot);
    File.WriteAllText(Path.Combine(srcRoot,"inner.dat"),"from-incoming-dir");
    string sibling=Path.Combine(d,"src_in","meta.txt");File.WriteAllText(sibling,"meta");
    string zip=Path.Combine(d,"game.zip");Run7z("a \""+zip+"\" \""+srcRoot+"\" \""+sibling+"\"");
    string gameDir=Path.Combine(d,"game");Directory.CreateDirectory(gameDir);
    string oldFile=Path.Combine(gameDir,"save");File.WriteAllText(oldFile,"precious-single-file");
    string oldHash=Sha256(oldFile);
    Gut.conflictHandler=delegate(string t,bool isDir){return TargetConflictAction.MergeOverwrite;};
    Gut.fileOverwriteHandler=delegate(string e,string inc){return FileOverwriteAction.YesToAll;};
    Gut.typeConflictHandler=delegate(string ex,bool exIsDir,string inc){return !exIsDir?mode:TypeConflictAction.Cancel;};
    Gut.Extract(zip,false);
    bool intact=File.Exists(oldFile)&&Sha256(oldFile)==oldHash;
    string renamedInner=Path.Combine(gameDir,"save (2)","inner.dat");
    bool modeOk=mode==TypeConflictAction.Skip?(Gut.errors.Count==0&&!Directory.Exists(Path.Combine(gameDir,"save (2)")))
     :mode==TypeConflictAction.AutoRename?(Gut.errors.Count==0&&File.Exists(renamedInner)&&File.ReadAllText(renamedInner)=="from-incoming-dir")
     :(Gut.errors.Any(x=>x.Contains("取消"))&&Directory.GetDirectories(d,".gut-*").Length==0);
    Assert("A02_TypeConflict_FileVsDir_"+mode,intact&&modeOk);
   }

   // A03: Top-level type conflicts (existing file vs incoming dir; existing dir vs incoming split file)
   {
    string d=MakeSub("09-audit\\A03_top");
    string fData=Path.Combine(d,"a.txt");File.WriteAllText(fData,"new-dir-content");
    string pkg=Path.Combine(d,"target.zip");Run7z("a \""+pkg+"\" \""+fData+"\"");File.Delete(fData);
    string existingFile=Path.Combine(d,"target");File.WriteAllText(existingFile,"existing-top-file");
    string topHash=Sha256(existingFile);
    Gut.conflictHandler=delegate(string t,bool isDir){return TargetConflictAction.MergeOverwrite;};
    Gut.typeConflictHandler=delegate(string ex,bool exIsDir,string inc){return TypeConflictAction.AutoRename;};
    Gut.Extract(pkg,false);
    bool fileSafe=File.Exists(existingFile)&&Sha256(existingFile)==topHash&&File.ReadAllText(Path.Combine(d,"target (2)","a.txt"))=="new-dir-content";

    // Reverse top-level: existing dir "blob.bin" vs incoming generic split file "blob.bin"
    string existingDir=Path.Combine(d,"blob.bin");Directory.CreateDirectory(existingDir);
    string keepInDir=Path.Combine(existingDir,"keep.dat");File.WriteAllText(keepInDir,"keep-top-dir");
    string dirHash=Sha256(keepInDir);
    File.WriteAllBytes(Path.Combine(d,"blob.bin.001"),Encoding.ASCII.GetBytes("PART1-"));
    File.WriteAllBytes(Path.Combine(d,"blob.bin.002"),Encoding.ASCII.GetBytes("PART2"));
    Gut.conflictHandler=delegate(string t,bool isDir){return TargetConflictAction.MergeOverwrite;};
    Gut.typeConflictHandler=delegate(string ex,bool exIsDir,string inc){return TypeConflictAction.AutoRename;};
    Gut.Extract(Path.Combine(d,"blob.bin.002"),false);
    bool dirSafe=Directory.Exists(existingDir)&&Sha256(keepInDir)==dirHash&&File.ReadAllText(Path.Combine(d,"blob (2).bin"))=="PART1-PART2";
    Assert("A03_TopLevel_TypeConflict_BothWaysProtected",fileSafe&&dirSafe,"fileSafe="+fileSafe+" dirSafe="+dirSafe);
   }

   // A04: Deep merge ignores pre-existing old archives while still recursing newly written nested archives
   {
    string d=MakeSub("09-audit\\A04_deepmerge");
    string freshSrc=Path.Combine(d,"fresh.txt");File.WriteAllText(freshSrc,"fresh-inner");
    string freshZip=Path.Combine(d,"fresh.zip");Run7z("a \""+freshZip+"\" \""+freshSrc+"\"");File.Delete(freshSrc);
    string newTxt=Path.Combine(d,"new.txt");File.WriteAllText(newTxt,"new-file");
    string gameZip=Path.Combine(d,"game.zip");Run7z("a \""+gameZip+"\" \""+newTxt+"\" \""+freshZip+"\"");
    File.Delete(newTxt);File.Delete(freshZip);

    string gameDir=Path.Combine(d,"game");Directory.CreateDirectory(gameDir);
    string oldSrc=Path.Combine(d,"old.txt");File.WriteAllText(oldSrc,"do-not-touch");
    string oldZip=Path.Combine(gameDir,"old.zip");Run7z("a \""+oldZip+"\" \""+oldSrc+"\"");File.Delete(oldSrc);
    string oldZipHash=Sha256(oldZip);

    Gut.conflictHandler=delegate(string t,bool isDir){return TargetConflictAction.MergeOverwrite;};
    Gut.fileOverwriteHandler=delegate(string e,string inc){return FileOverwriteAction.YesToAll;};
    Gut.Extract(gameZip,true);
    bool oldUntouched=!Directory.Exists(Path.Combine(gameDir,"old"))&&Sha256(oldZip)==oldZipHash;
    bool newExtracted=File.ReadAllText(Path.Combine(gameDir,"new.txt"))=="new-file"&&File.ReadAllText(Path.Combine(gameDir,"fresh","fresh.txt"))=="fresh-inner";
    Assert("A04_DeepMerge_IgnoresOldArchive_RecursesNew",Gut.errors.Count==0&&oldUntouched&&newExtracted,"oldUntouched="+oldUntouched+" newExtracted="+newExtracted);
   }

   // A05: Smart extract preserves inner .tar inside .zip (does NOT cross a layer); Deep extracts it and keeps inner.tar
   {
    string d=MakeSub("09-audit\\A05_smarttar");
    string note=Path.Combine(d,"note.txt");File.WriteAllText(note,"inside-tar-note");
    string innerTar=Path.Combine(d,"inner.tar");Run7z("a -ttar \""+innerTar+"\" \""+note+"\"");
    string innerTarHash=Sha256(innerTar);
    string outerZip=Path.Combine(d,"outer.zip");Run7z("a \""+outerZip+"\" \""+innerTar+"\"");
    File.Delete(note);File.Delete(innerTar);

    Gut.Extract(outerZip,false);
    bool smartOk=Gut.errors.Count==0&&File.Exists(Path.Combine(d,"outer","inner.tar"))&&Sha256(Path.Combine(d,"outer","inner.tar"))==innerTarHash&&!File.Exists(Path.Combine(d,"outer","note.txt"));

    string outerDeep=Path.Combine(d,"outer_deep.zip");File.Copy(outerZip,outerDeep);
    Gut.Extract(outerDeep,true);
    bool deepOk=Gut.errors.Count==0&&File.Exists(Path.Combine(d,"outer_deep","inner.tar"))&&File.ReadAllText(Path.Combine(d,"outer_deep","inner","note.txt"))=="inside-tar-note";
    Assert("A05_SmartPreservesInnerTar_DeepExtractsAndKeeps",smartOk&&deepOk,"smart="+smartOk+" deep="+deepOk);
   }

   // A06: Plain numeric files (save.2025) and ordinary save pairs (slot.001 + slot.002) are NOT misdetected in deep mode
   {
    string d=MakeSub("09-audit\\A06_numeric");
    string s1=Path.Combine(d,"save.2025");File.WriteAllText(s1,"year-save");
    string s2=Path.Combine(d,"slot.001");File.WriteAllText(s2,"save-slot-1");
    string s3=Path.Combine(d,"slot.002");File.WriteAllText(s3,"save-slot-2");
    string h1=Sha256(s1),h2=Sha256(s2),h3=Sha256(s3);
    string dataZip=Path.Combine(d,"data.zip");Run7z("a \""+dataZip+"\" \""+s1+"\" \""+s2+"\" \""+s3+"\"");
    File.Delete(s1);File.Delete(s2);File.Delete(s3);
    Gut.Extract(dataZip,true);
    bool allIntact=Gut.errors.Count==0
     &&Sha256(Path.Combine(d,"data","save.2025"))==h1
     &&Sha256(Path.Combine(d,"data","slot.001"))==h2
     &&Sha256(Path.Combine(d,"data","slot.002"))==h3
     &&!File.Exists(Path.Combine(d,"data","slot"));
    Assert("A06_DeepPlainNumericAndSavePairsNotMisdetected",allIntact);
   }

   // A07: Partial skip during deep merge (skipped nested archive does NOT recurse) & mid-merge cancel cleanup
   {
    string d=MakeSub("09-audit\\A07_partial");
    string tmp=Path.Combine(d,"tmp");Directory.CreateDirectory(tmp);
    File.WriteAllText(Path.Combine(tmp,"in_skip.txt"),"new-skip");
    string skipZipNew=Path.Combine(tmp,"skip_pkg.zip");Run7z("a \""+skipZipNew+"\" \""+Path.Combine(tmp,"in_skip.txt")+"\"");
    File.WriteAllText(Path.Combine(tmp,"in_over.txt"),"new-over");
    string overZipNew=Path.Combine(tmp,"over_pkg.zip");Run7z("a \""+overZipNew+"\" \""+Path.Combine(tmp,"in_over.txt")+"\"");
    File.WriteAllText(Path.Combine(tmp,"a.txt"),"NEW_A");
    File.WriteAllText(Path.Combine(tmp,"b.txt"),"NEW_B");
    string bundle=Path.Combine(d,"bundle.zip");
    Run7z("a \""+bundle+"\" \""+skipZipNew+"\" \""+overZipNew+"\" \""+Path.Combine(tmp,"a.txt")+"\" \""+Path.Combine(tmp,"b.txt")+"\"");

    string dst=Path.Combine(d,"bundle");Directory.CreateDirectory(dst);
    File.WriteAllText(Path.Combine(dst,"a.txt"),"OLD_A");
    File.WriteAllText(Path.Combine(dst,"b.txt"),"OLD_B");
    File.WriteAllText(Path.Combine(tmp,"old_in.txt"),"old-content");
    string skipZipOld=Path.Combine(dst,"skip_pkg.zip");Run7z("a \""+skipZipOld+"\" \""+Path.Combine(tmp,"old_in.txt")+"\"");
    string overZipOld=Path.Combine(dst,"over_pkg.zip");Run7z("a \""+overZipOld+"\" \""+Path.Combine(tmp,"old_in.txt")+"\"");
    string skipZipOldHash=Sha256(skipZipOld);

    // Partial skip: skip b.txt and skip_pkg.zip, overwrite a.txt and over_pkg.zip
    Gut.conflictHandler=delegate(string t,bool isDir){return TargetConflictAction.MergeOverwrite;};
    Gut.fileOverwriteHandler=delegate(string ex,string inc){
     string leaf=LongPath.FileName(ex);
     if(leaf.Equals("b.txt",StringComparison.OrdinalIgnoreCase)||leaf.Equals("skip_pkg.zip",StringComparison.OrdinalIgnoreCase))
      return FileOverwriteAction.No;
     return FileOverwriteAction.Yes;
    };
    Gut.Extract(bundle,true);
    bool partialOk=Gut.errors.Count==0
     &&File.ReadAllText(Path.Combine(dst,"a.txt"))=="NEW_A"
     &&File.ReadAllText(Path.Combine(dst,"b.txt"))=="OLD_B"
     &&Sha256(skipZipOld)==skipZipOldHash
     &&!Directory.Exists(Path.Combine(dst,"skip_pkg"))
     &&File.ReadAllText(Path.Combine(dst,"over_pkg","in_over.txt"))=="new-over";

    // Mid-merge cancel: cancel on second file -> existing untouched file preserved & staging cleaned
    string dst2=Path.Combine(d,"bundle_mid");Directory.CreateDirectory(dst2);
    string b2=Path.Combine(d,"bundle_mid.zip");File.Copy(bundle,b2);
    File.WriteAllText(Path.Combine(dst2,"a.txt"),"KEEP_A");
    File.WriteAllText(Path.Combine(dst2,"b.txt"),"KEEP_B");
    string keepBHash=Sha256(Path.Combine(dst2,"b.txt"));
    int hit=0;
    Gut.conflictHandler=delegate(string t,bool isDir){return TargetConflictAction.MergeOverwrite;};
    Gut.fileOverwriteHandler=delegate(string ex,string inc){return ++hit==1?FileOverwriteAction.No:FileOverwriteAction.Cancel;};
    Gut.Extract(b2,false);
    bool midCancelOk=Gut.errors.Any(x=>x.Contains("取消"))&&Sha256(Path.Combine(dst2,"b.txt"))==keepBHash&&Directory.GetDirectories(d,".gut-*").Length==0;
    Assert("A07_Merge_PartialSkip_And_MidCancel",partialOk&&midCancelOk,"partial="+partialOk+" midCancel="+midCancelOk);
   }
  }

  Console.WriteLine("SUMMARY PASS="+passed+" FAIL="+failed);
  return failed==0?0:1;
 }
}
