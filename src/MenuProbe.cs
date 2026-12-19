using System;
using System.Runtime.InteropServices;
using System.Text;
public static class MenuProbe {
 [ComImport,Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface Item { void BindToHandler(IntPtr ctx,ref Guid handler,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out Context c); }
 [ComImport,Guid("000214e4-0000-0000-c000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface Context {
  [PreserveSig]int QueryContextMenu(IntPtr menu,uint idx,uint first,uint last,uint flags);
  void InvokeCommand(ref InvokeInfo info);
 }
 [ComImport,Guid("000214f4-0000-0000-c000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface Context2 {
  [PreserveSig]int QueryContextMenu(IntPtr menu,uint idx,uint first,uint last,uint flags);
  void InvokeCommand(ref InvokeInfo info);
  void GetCommandString(UIntPtr id,uint flags,IntPtr reserved,IntPtr name,uint max);
  [PreserveSig]int HandleMenuMsg(uint msg,IntPtr wp,IntPtr lp);
 }
 [StructLayout(LayoutKind.Sequential)]struct InvokeInfo {
  public int size,mask; public IntPtr hwnd,verb,parameters,directory;public int show,hot; public IntPtr icon;
 }
 [DllImport("shell32",CharSet=CharSet.Unicode,PreserveSig=false)]
 static extern void SHCreateItemFromParsingName(string name,IntPtr ctx,ref Guid iid,out Item item);
 [DllImport("user32")]static extern IntPtr CreatePopupMenu();
 [DllImport("user32")]static extern bool DestroyMenu(IntPtr menu);
 [DllImport("user32")]static extern IntPtr GetSubMenu(IntPtr menu,int index);
 [DllImport("user32")]static extern int GetMenuItemCount(IntPtr menu);
 [DllImport("user32")]static extern uint GetMenuItemID(IntPtr menu,int index);
 [DllImport("user32",CharSet=CharSet.Unicode)]static extern int GetMenuString(IntPtr menu,int pos,StringBuilder s,int max,int flags);
 static string Text(IntPtr menu,int i){
  var s=new StringBuilder(256);GetMenuString(menu,i,s,256,1024);return s.ToString().Replace("&","");
 }
 public static string Run(string file,int index){
  Guid iid=typeof(Item).GUID,handler=new Guid("3981E225-F559-11D3-8E3A-00C04F6837D5"),cid=typeof(Context).GUID;
  Item item;Context c;SHCreateItemFromParsingName(file,IntPtr.Zero,ref iid,out item);
  item.BindToHandler(IntPtr.Zero,ref handler,ref cid,out c);
  var m=CreatePopupMenu();
  try{
   Marshal.ThrowExceptionForHR(c.QueryContextMenu(m,0,1,0x7fff,0));
   int smart=-1,deep=-1;
   for(int i=0;i<GetMenuItemCount(m);i++){
    string name=Text(m,i);
    if(name=="Gal Unzip Tools")return "Unexpected cascade";
    if(name!="智能解压" && name!="深层解压")continue;
    if(GetSubMenu(m,i)!=IntPtr.Zero)return "Unexpected submenu";
    Console.WriteLine(i+" "+name);
    if(name=="智能解压"){if(smart!=-1)return "Duplicate";smart=i;}
    else{if(deep!=-1)return "Duplicate";deep=i;}
   }
   return smart>=0 && deep==smart+1?"Flat PASS":"Check order";  }finally{DestroyMenu(m);Marshal.ReleaseComObject(c);Marshal.ReleaseComObject(item);}
 }
}
class Entry {
 [STAThread] static int Main(string[] args){
  try{Console.OutputEncoding=new UTF8Encoding(false);
   string s=MenuProbe.Run(args[0],int.Parse(args[1]));Console.WriteLine(s);return s.StartsWith("Flat PASS")?0:1;
  }catch(Exception e){Console.WriteLine(e);return 2;}
 }
}


