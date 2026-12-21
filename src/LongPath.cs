using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

// Long-path (>260 chars) safe Win32 filesystem wrapper and process pause/resume helpers.
internal static class LongPath {
 const uint INVALID_FILE_ATTRIBUTES=0xFFFFFFFF;
 const uint FILE_ATTRIBUTE_DIRECTORY=0x10;
 const uint FILE_ATTRIBUTE_READONLY=0x01;
 const uint FILE_ATTRIBUTE_REPARSE_POINT=0x400;
 const uint GENERIC_READ=0x80000000;
 const uint FILE_SHARE_READ=1;
 const uint FILE_SHARE_WRITE=2;
 const uint FILE_SHARE_DELETE=4;
 const uint OPEN_EXISTING=3;
 const uint FILE_FLAG_BACKUP_SEMANTICS=0x02000000;
 const uint MOVEFILE_REPLACE_EXISTING=0x1;
 const uint MOVEFILE_COPY_ALLOWED=0x2;

 [StructLayout(LayoutKind.Sequential)]
 struct FILETIME { public uint dwLowDateTime; public uint dwHighDateTime; }

 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
 struct WIN32_FIND_DATA {
  public uint dwFileAttributes;
  public FILETIME ftCreationTime;
  public FILETIME ftLastAccessTime;
  public FILETIME ftLastWriteTime;
  public uint nFileSizeHigh;
  public uint nFileSizeLow;
  public uint dwReserved0;
  public uint dwReserved1;
  [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)]
  public string cFileName;
  [MarshalAs(UnmanagedType.ByValTStr,SizeConst=14)]
  public string cAlternateFileName;
 }

 [StructLayout(LayoutKind.Sequential)]
 struct WIN32_FILE_ATTRIBUTE_DATA {
  public uint dwFileAttributes;
  public FILETIME ftCreationTime;
  public FILETIME ftLastAccessTime;
  public FILETIME ftLastWriteTime;
  public uint nFileSizeHigh;
  public uint nFileSizeLow;
 }

 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern uint GetFileAttributesW(string path);

 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern bool SetFileAttributesW(string path,uint attrs);

 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern bool GetFileAttributesExW(string path,int level,out WIN32_FILE_ATTRIBUTE_DATA data);

 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern bool CreateDirectoryW(string path,IntPtr security);

 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern bool RemoveDirectoryW(string path);

 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern bool DeleteFileW(string path);

 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern bool MoveFileExW(string existing,string target,uint flags);

 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern bool CopyFileW(string existing,string target,bool failIfExists);

 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern bool CreateHardLinkW(string link,string original,IntPtr unused);

 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern IntPtr FindFirstFileW(string fileName,out WIN32_FIND_DATA data);

 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern bool FindNextFileW(IntPtr handle,out WIN32_FIND_DATA data);

 [DllImport("kernel32.dll",SetLastError=true)]
 static extern bool FindClose(IntPtr handle);

 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern SafeFileHandle CreateFileW(string fileName,uint access,uint share,IntPtr sec,uint disp,uint flags,IntPtr template);

 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle,StringBuilder path,uint length,uint flags);

 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern uint GetFullPathNameW(string fileName,uint bufLen,StringBuilder buffer,IntPtr filePart);

 [DllImport("kernel32.dll")]
 internal static extern uint GetACP();

 [DllImport("kernel32.dll")]
 internal static extern uint GetOEMCP();

 [DllImport("ntdll.dll")]
 static extern int NtSuspendProcess(IntPtr processHandle);

 [DllImport("ntdll.dll")]
 static extern int NtResumeProcess(IntPtr processHandle);

 internal static void EnableDotNetLongPaths(){
  try{
   Type appContext=Type.GetType("System.AppContext");
   if(appContext==null)return;
   var method=appContext.GetMethod("SetSwitch",new[]{typeof(string),typeof(bool)});
   if(method==null)return;
   method.Invoke(null,new object[]{"Switch.System.IO.UseLegacyPathHandling",false});
   method.Invoke(null,new object[]{"Switch.System.IO.BlockLongPaths",false});
  }catch{}
 }

 internal static string StripPrefix(string path){
  if(string.IsNullOrEmpty(path))return path;
  if(path.StartsWith(@"\\?\UNC\",StringComparison.OrdinalIgnoreCase))return @"\\"+path.Substring(8);
  if(path.StartsWith(@"\\?\",StringComparison.Ordinal))return path.Substring(4);
  return path;
 }

 internal static string FullPath(string path){
  if(string.IsNullOrEmpty(path))return path;
  string clean=StripPrefix(path).Replace('/','\\');
  if(clean.Length<240){
   try{return Path.GetFullPath(clean);}catch{}
  }
  uint needed=GetFullPathNameW(clean,0,null,IntPtr.Zero);
  if(needed==0)return clean;
  var sb=new StringBuilder((int)needed+4);
  uint len=GetFullPathNameW(clean,(uint)sb.Capacity,sb,IntPtr.Zero);
  return len>0?StripPrefix(sb.ToString(0,(int)len)):clean;
 }

 internal static string Ext(string path){
  if(string.IsNullOrEmpty(path))return path;
  if(path.StartsWith(@"\\?\",StringComparison.Ordinal))return path;
  string full=FullPath(path);
  if(full.StartsWith(@"\\",StringComparison.Ordinal))return @"\\?\UNC\"+full.Substring(2);
  return @"\\?\"+full;
 }

 internal static string Combine(string a,string b){
  if(string.IsNullOrEmpty(a))return b;
  if(string.IsNullOrEmpty(b))return a;
  return a.TrimEnd('\\','/')+"\\"+b.TrimStart('\\','/');
 }

 internal static string DirName(string path){
  if(string.IsNullOrEmpty(path))return "";
  string p=StripPrefix(path).Replace('/','\\').TrimEnd('\\');
  int i=p.LastIndexOf('\\');
  if(i<0)return "";
  if(i==2&&p[1]==':')return p.Substring(0,3);
  return p.Substring(0,i);
 }

 internal static string FileName(string path){
  if(string.IsNullOrEmpty(path))return "";
  string p=StripPrefix(path).Replace('/','\\').TrimEnd('\\');
  int i=p.LastIndexOf('\\');
  return i<0?p:p.Substring(i+1);
 }

 internal static string FileNameWithoutExt(string path){
  string name=FileName(path);
  int dot=name.LastIndexOf('.');
  return dot>0?name.Substring(0,dot):name;
 }

 internal static string PathRoot(string path){
  string full=FullPath(path);
  if(full.Length>=3&&full[1]==':'&&full[2]=='\\')return full.Substring(0,3);
  if(full.StartsWith(@"\\",StringComparison.Ordinal)){
   int s=full.IndexOf('\\',2);
   if(s>0){
    int e=full.IndexOf('\\',s+1);
    return e>0?full.Substring(0,e+1):full+"\\";
   }
  }
  return Path.GetPathRoot(full);
 }

 internal static uint RawAttributes(string path){
  return GetFileAttributesW(Ext(path));
 }

 internal static bool Exists(string path){
  return RawAttributes(path)!=INVALID_FILE_ATTRIBUTES;
 }

 internal static bool DirExists(string path){
  uint a=RawAttributes(path);
  return a!=INVALID_FILE_ATTRIBUTES&&(a&FILE_ATTRIBUTE_DIRECTORY)!=0;
 }

 internal static bool FileExists(string path){
  uint a=RawAttributes(path);
  return a!=INVALID_FILE_ATTRIBUTES&&(a&FILE_ATTRIBUTE_DIRECTORY)==0;
 }

 internal static bool IsReparsePoint(string path){
  uint a=RawAttributes(path);
  return a!=INVALID_FILE_ATTRIBUTES&&(a&FILE_ATTRIBUTE_REPARSE_POINT)!=0;
 }

 internal static bool TryGetInfo(string path,out long size,out DateTime lastWriteLocal,out bool isDir,out bool isReparse){
  size=0;lastWriteLocal=DateTime.MinValue;isDir=false;isReparse=false;
  WIN32_FILE_ATTRIBUTE_DATA data;
  if(!GetFileAttributesExW(Ext(path),0,out data))return false;
  isDir=(data.dwFileAttributes&FILE_ATTRIBUTE_DIRECTORY)!=0;
  isReparse=(data.dwFileAttributes&FILE_ATTRIBUTE_REPARSE_POINT)!=0;
  size=((long)data.nFileSizeHigh<<32)|data.nFileSizeLow;
  long ft=((long)data.ftLastWriteTime.dwHighDateTime<<32)|data.ftLastWriteTime.dwLowDateTime;
  if(ft>0)try{lastWriteLocal=DateTime.FromFileTime(ft);}catch{}
  return true;
 }

 internal static long FileLength(string path){
  long size;DateTime dt;bool isDir,isReparse;
  if(!TryGetInfo(path,out size,out dt,out isDir,out isReparse))throw new FileNotFoundException(path);
  return size;
 }

 internal static void CreateDirectory(string path){
  string full=FullPath(path).TrimEnd('\\');
  if(DirExists(full))return;
  string parent=DirName(full);
  if(!string.IsNullOrEmpty(parent)&&!string.Equals(parent,full,StringComparison.OrdinalIgnoreCase)&&!DirExists(parent))
   CreateDirectory(parent);
  if(!CreateDirectoryW(Ext(full),IntPtr.Zero)){
   int err=Marshal.GetLastWin32Error();
   if(err!=183||!DirExists(full))throw new IOException(new Win32Exception(err).Message+" "+full);
  }
 }

 internal static bool TryCreateHardLink(string link,string original){
  return CreateHardLinkW(Ext(link),Ext(original),IntPtr.Zero);
 }

 internal static void CopyFile(string src,string dst,bool overwrite){
  string parent=DirName(dst);
  if(!string.IsNullOrEmpty(parent)&&!DirExists(parent))CreateDirectory(parent);
  if(overwrite&&FileExists(dst))ClearReadOnly(dst);
  if(!CopyFileW(Ext(src),Ext(dst),!overwrite))
   throw new IOException(new Win32Exception(Marshal.GetLastWin32Error()).Message+" "+dst);
 }

 internal static void Move(string src,string dst,bool replaceExisting=false){
  string parent=DirName(dst);
  if(!string.IsNullOrEmpty(parent)&&!DirExists(parent))CreateDirectory(parent);
  if(replaceExisting&&FileExists(dst))ClearReadOnly(dst);
  uint flags=MOVEFILE_COPY_ALLOWED|(replaceExisting?MOVEFILE_REPLACE_EXISTING:0);
  if(!MoveFileExW(Ext(src),Ext(dst),flags))
   throw new IOException(new Win32Exception(Marshal.GetLastWin32Error()).Message+" "+src+" -> "+dst);
 }

 internal static void ClearReadOnly(string path){
  uint a=RawAttributes(path);
  if(a!=INVALID_FILE_ATTRIBUTES&&(a&FILE_ATTRIBUTE_READONLY)!=0)
   SetFileAttributesW(Ext(path),a&~FILE_ATTRIBUTE_READONLY);
 }

 internal static void DeleteFile(string path){
  if(!FileExists(path))return;
  ClearReadOnly(path);
  if(!DeleteFileW(Ext(path))){
   int err=Marshal.GetLastWin32Error();
   if(err!=2&&err!=3)throw new IOException(new Win32Exception(err).Message+" "+path);
  }
 }

 internal static void DeleteDirectoryEmpty(string path){
  if(!DirExists(path))return;
  ClearReadOnly(path);
  if(!RemoveDirectoryW(Ext(path))){
   int err=Marshal.GetLastWin32Error();
   if(err!=2&&err!=3)throw new IOException(new Win32Exception(err).Message+" "+path);
  }
 }

 internal static void DeleteRecursive(string path){
  uint a=RawAttributes(path);
  if(a==INVALID_FILE_ATTRIBUTES)return;
  if((a&FILE_ATTRIBUTE_REPARSE_POINT)!=0){
   ClearReadOnly(path);
   if((a&FILE_ATTRIBUTE_DIRECTORY)!=0)RemoveDirectoryW(Ext(path));
   else DeleteFileW(Ext(path));
   return;
  }
  if((a&FILE_ATTRIBUTE_DIRECTORY)==0){DeleteFile(path);return;}
  foreach(var entry in EnumerateDirect(path))DeleteRecursive(entry.FullPath);
  DeleteDirectoryEmpty(path);
 }

 internal struct EntryInfo {
  public string Name;
  public string FullPath;
  public bool IsDirectory;
  public bool IsReparsePoint;
  public long Size;
 }

 internal static List<EntryInfo> EnumerateDirect(string dir){
  var list=new List<EntryInfo>();
  string basePath=FullPath(dir).TrimEnd('\\');
  string pattern=Ext(basePath)+"\\*";
  WIN32_FIND_DATA data;
  IntPtr h=FindFirstFileW(pattern,out data);
  if(h==new IntPtr(-1))return list;
  try{
   do{
    string name=data.cFileName;
    if(name=="."||name=="..")continue;
    list.Add(new EntryInfo{
     Name=name,
     FullPath=basePath+"\\"+name,
     IsDirectory=(data.dwFileAttributes&FILE_ATTRIBUTE_DIRECTORY)!=0,
     IsReparsePoint=(data.dwFileAttributes&FILE_ATTRIBUTE_REPARSE_POINT)!=0,
     Size=((long)data.nFileSizeHigh<<32)|data.nFileSizeLow
    });
   }while(FindNextFileW(h,out data));
  }finally{FindClose(h);}
  return list;
 }

 internal static FileStream OpenRead(string path){
  var handle=CreateFileW(Ext(path),GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,IntPtr.Zero,OPEN_EXISTING,0,IntPtr.Zero);
  if(handle.IsInvalid)throw new IOException(new Win32Exception(Marshal.GetLastWin32Error()).Message+" "+path);
  return new FileStream(handle,FileAccess.Read);
 }

 // Resolve real target of a symlink/reparse point to ensure it stays inside allowedRoot.
 internal static bool IsReparseInside(string path,string allowedRoot){
  try{
   using(var h=CreateFileW(Ext(path),0,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,IntPtr.Zero,OPEN_EXISTING,FILE_FLAG_BACKUP_SEMANTICS,IntPtr.Zero)){
    if(h.IsInvalid)return false;
    var sb=new StringBuilder(4096);
    uint len=GetFinalPathNameByHandleW(h,sb,(uint)sb.Capacity,0);
    if(len==0||len>=sb.Capacity)return false;
    string resolved=StripPrefix(sb.ToString(0,(int)len)).TrimEnd('\\');
    string root=FullPath(allowedRoot).TrimEnd('\\');
    return resolved.Equals(root,StringComparison.OrdinalIgnoreCase)
     || resolved.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase);
   }
  }catch{return false;}
 }

 internal static bool SuspendProcess(Process p){
  try{return p!=null&&!p.HasExited&&NtSuspendProcess(p.Handle)==0;}catch{return false;}
 }

 internal static bool ResumeProcess(Process p){
  try{return p!=null&&!p.HasExited&&NtResumeProcess(p.Handle)==0;}catch{return false;}
 }
}
