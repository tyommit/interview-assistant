using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Interview {
internal interface IMicInput : IDisposable {
 void Read(Action<byte[]> receive,CancellationToken ct);
}

#if !PORTABLE_DESKTOP
[ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceEnumerator {
 void EnumAudioEndpoints();
 void GetDefaultAudioEndpoint(int flow,int role,out IMMDevice device);
}
[ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDevice {
 void Activate(ref Guid iid,uint context,IntPtr options,out IAudioClient result);
}
internal sealed class Microphone : IMicInput {
 [ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
 class MMDeviceEnumerator {}
 readonly Audio.StreamIn stream;
 readonly CancellationToken lifetime;
 internal Microphone(CancellationToken ct):this(ct,()=>(IMMDeviceEnumerator)new MMDeviceEnumerator()){}
 internal Microphone(CancellationToken ct,Func<IMMDeviceEnumerator> enumerate){
  lifetime=ct;
  ct.ThrowIfCancellationRequested();
  var devices=enumerate();
  IMMDevice device=null;
  try{
   const int capture=1,multimedia=1;
   ct.ThrowIfCancellationRequested();
   devices.GetDefaultAudioEndpoint(capture,multimedia,out device);
   ct.ThrowIfCancellationRequested();
   Guid guid=typeof(IAudioClient).GUID;
   IAudioClient client;
   const uint clsctxAll=23;
   device.Activate(ref guid,clsctxAll,IntPtr.Zero,out client);
   stream=new Audio.StreamIn(client,false,ct);
  }finally{
   Audio.Release(device);
   Audio.Release(devices);
  }
 }
 // Keep WASAPI acquisition, polling and disposal on the same capture thread.
 public void Read(Action<byte[]> receive,CancellationToken ct){
  try{
   if(ct==lifetime||!lifetime.CanBeCanceled)stream.Read(receive,ct);
   else if(!ct.CanBeCanceled)stream.Read(receive,lifetime);
   else using(var linked=CancellationTokenSource.CreateLinkedTokenSource(lifetime,ct))
    stream.Read(receive,linked.Token);
  }catch{Dispose();throw;}
 }
 public void Dispose(){stream.Dispose();}
}

#endif
internal sealed class MicPhrase : IDisposable {
 const int BytesPerMs=48,Frame=20*BytesPerMs,MinFrames=8,Threshold=220;
 const int MinRun=3,WordGap=200*BytesPerMs;
 byte[] data=new byte[8000*BytesPerMs];
 readonly bool automatic;
 bool shortEnding;
 int used,voiced,start,lastVoice,lastRun,run,humRun;
 internal MicPhrase(bool automatic){this.automatic=automatic;start=automatic?-1:0;}
 internal bool Finished {get;private set;}
 // Goertzel power over one complete mains cycle (480 or 400 samples at 24 kHz).
 // No PCM changes or filter state across frame boundaries.
 static double BinPower(byte[] data,int end,int count,int harmonic){
  double coefficient=2*Math.Cos(2*Math.PI*harmonic/count),a=0,b=0;
  for(int i=end-2*count;i<end;i+=2){
   double next=BitConverter.ToInt16(data,i)+coefficient*a-b;
   b=a;a=next;
  }
  return 2*(a*a+b*b-coefficient*a*b)/(count*count);
 }
 static double Power(byte[] data,int end,int count){
  long sum=0,squares=0;
  for(int i=end-2*count;i<end;i+=2){
   int x=BitConverter.ToInt16(data,i);
   sum+=x;squares+=x*x;
  }
  return (squares*count-sum*sum)/(double)(count*count);
 }
 static bool Hum(byte[] data,int end,int count,double power){
  if(power<=0)return false;
  double fundamental=BinPower(data,end,count,1);
  // Only discount the first three harmonics if the mains fundamental itself
  // accounts for at least a quarter of the AC power.
  if(fundamental<power*.25)return false;
  return power-fundamental-BinPower(data,end,count,2)-BinPower(data,end,count,3)<Threshold*Threshold;
 }
 // end points just past the 20 ms PCM16 mono frame.
 internal static bool IsHum(byte[] data,int end){
  if(end<Frame||end>data.Length)throw new ArgumentOutOfRangeException("end");
  return HasMains(data,end,Power(data,end,Frame/2));
 }
 static bool HasMains(byte[] data,int end,double power){
  const int cycle50=24000/50,cycle60=24000/60;
  return Hum(data,end,cycle50,power)||Hum(data,end,cycle60,Power(data,end,cycle60));
 }
 bool ActiveFrame(){
  // RMS after subtracting DC.
  double power=Power(data,used,Frame/2);
  bool loud=power>=Threshold*Threshold;
  if(!automatic)return loud;
  if(loud&&HasMains(data,used,power)){
   humRun++;
   return false;
  }
  // A brief low-frequency ending can resemble mains hum for one or two
  // frames. Only preserve it next to confirmed speech, never start from it.
  if(humRun>0&&humRun<MinRun&&voiced>=MinFrames&&!shortEnding&&power<Threshold*Threshold/4){
   lastVoice=used-Frame;
   shortEnding=true;
  }
  humRun=0;
  if(!loud)return false;
  // A narrow impulse cannot occupy both outer 5 ms quarters of a frame.
  const int quarter=Frame/8;
  return Power(data,used-Frame+quarter*2,quarter)>=.05*power&&Power(data,used,quarter)>=.05*power;
 }
 internal void Feed(byte[] pcm){
  for(int offset=0;!Finished&&offset<pcm.Length;){
   int n=Math.Min(Frame-used%Frame,pcm.Length-offset);
   Buffer.BlockCopy(pcm,offset,data,used,n);
   used+=n;offset+=n;
   if(used%Frame!=0)continue;
   if(ActiveFrame()){
    // Require sustained runs to qualify, but keep shorter sounds at either
    // edge of the phrase. A click crossing a boundary cannot qualify a run.
    if(start<0)start=Math.Max(0,used-Frame-160*BytesPerMs);
    if(!automatic||++run>=MinRun){
     if(run==MinRun&&voiced<MinFrames){
      // Only sustained audio can renew the qualifying count. Keep a nearby
      // short onset, but never let isolated clicks anchor a long idle wait.
      int onset=used-MinRun*Frame;
      if(onset-lastRun>=WordGap)voiced=0;
      if(onset-Math.Max(start,lastRun)>=640*BytesPerMs)start=onset-160*BytesPerMs;
     }
     voiced+=run==MinRun?MinRun:1;
     lastRun=used;
     shortEnding=false;
    }
    if(!shortEnding)lastVoice=used;
   }else{
    // At most one short extension per sustained run. Repeated clicks against
    // mains hum may pass the frame checks but must not hold the window open.
    if(voiced>=MinFrames&&run>0&&run<MinRun)shortEnding=true;
    run=0;
    if(voiced<MinFrames){
     if(used-lastVoice>=WordGap){voiced=0;if(automatic)start=-1;}
    }else if(automatic&&used-lastVoice>=640*BytesPerMs)Finished=true;
   }
   if(used==data.Length)Finished=true;
  }
 }
 internal byte[] Finish(){
  try{
   if(data==null||voiced<MinFrames)return null;
   int end=automatic?Math.Min(used,lastVoice+120*BytesPerMs):used;
   var result=new byte[(end-start)&~1];
   Buffer.BlockCopy(data,start,result,0,result.Length);
   return result;
  }finally{Dispose();}
 }
 public void Dispose(){
  Finished=true;
  if(data==null)return;
  Array.Clear(data,0,used);
  data=null;
 }
}

#if !PORTABLE_DESKTOP
[ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioClient {
 void Initialize(int share, uint flags, long duration, long period, IntPtr fmt, IntPtr session);
 void GetBufferSize(out uint frames);
 void GetStreamLatency(out long latency);
 void GetCurrentPadding(out uint pad);
 void IsFormatSupported();
 void GetMixFormat(out IntPtr fmt);
 void GetDevicePeriod(out long def, out long min);
 void Start(); void Stop(); void Reset(); void SetEventHandle(IntPtr handle);
 void GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)]out object result);
}
[ComImport,Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ICapture {
 void GetBuffer(out IntPtr data, out uint size, out uint flags, out ulong position, out ulong time);
 void ReleaseBuffer(uint size);
 void GetNextPacketSize(out uint size);
}
[ComImport,Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IOperation {
 void GetActivateResult(out int hr,[MarshalAs(UnmanagedType.IUnknown)]out object iface);
}
[ComVisible(true),Guid("41D949AB-9862-444A-80F6-C261334DA5EB"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface ICompletion {
 [PreserveSig] int ActivateCompleted(IOperation operation);
}
[ComVisible(true),Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IAgileObject {}
[ComVisible(true),ClassInterface(ClassInterfaceType.None)]
public sealed class Completion : ICompletion, IAgileObject {
 readonly TaskCompletionSource<bool> ready=new TaskCompletionSource<bool>();
 object result;
 Exception error;
 void ReleaseResult(){
  if(result!=null&&Marshal.IsComObject(result))Marshal.ReleaseComObject(result);
 }
 internal IAudioClient Wait(CancellationToken ct){
  try{
   if(!ready.Task.Wait(6000,ct))throw new TimeoutException("Windows не ответила на запрос звука.");
   ct.ThrowIfCancellationRequested();
   if(error!=null)throw error;
   return (IAudioClient)result;
  }catch{
   // If Windows completed first we own the result, otherwise the late callback releases it.
   if(!ready.TrySetResult(false))ReleaseResult();
   throw;
  }
 }
 public int ActivateCompleted(IOperation op) {
  try {int hr;op.GetActivateResult(out hr,out result);Marshal.ThrowExceptionForHR(hr);}
  catch(Exception e){error=e;}
  if(!ready.TrySetResult(true))ReleaseResult();
  return 0;
 }
}
static class Audio {
 [DllImport("Mmdevapi.dll", CharSet=CharSet.Unicode,ExactSpelling=true)]
 static extern int ActivateAudioInterfaceAsync(string name, ref Guid id,IntPtr prop,ICompletion handler,out IOperation op);
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
 struct Entry {
  public uint size,usage,pid; public IntPtr heap; public uint module,threads,parent; public int priority; public uint flags;
  [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string name;
 }
 [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint flags,uint pid);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool Process32First(IntPtr h,ref Entry entry);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool Process32Next(IntPtr h,ref Entry entry);
 [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
 internal static int[] ZoomRoots(){
  var roots=new Dictionary<int,int>();
  var h=CreateToolhelp32Snapshot(2,0);
  if(h==new IntPtr(-1))throw new Exception("Windows не вернула список процессов.");
  try {
   var ent=new Entry();ent.size=(uint)Marshal.SizeOf(ent);
   for(bool more=Process32First(h,ref ent);more;more=Process32Next(h,ref ent)){
    if(string.Equals(ent.name,"Zoom.exe",StringComparison.OrdinalIgnoreCase)){
     try {using(var p=Process.GetProcessById((int)ent.pid)){
       if(p.SessionId==Process.GetCurrentProcess().SessionId)roots[p.Id]=(int)ent.parent;
     }}catch(ArgumentException){}
    }
   }
  }finally{CloseHandle(h);}
  return roots.Keys.Where(k=>!roots.ContainsKey(roots[k])).OrderBy(k=>k).ToArray();
 }
 internal static IAudioClient Activate(int pid,CancellationToken ct){
  ct.ThrowIfCancellationRequested();
  IntPtr blob=Marshal.AllocHGlobal(12), prop=Marshal.AllocHGlobal(24);
  IOperation op=null;
  var cb=new Completion();
  try {
   Marshal.WriteInt32(blob,0,1);Marshal.WriteInt32(blob,4,pid);Marshal.WriteInt32(blob,8,0);
   for(int k=0;k<24;k+=4)Marshal.WriteInt32(prop,k,0);
   Marshal.WriteInt16(prop,65);Marshal.WriteInt32(prop,8,12);Marshal.WriteIntPtr(prop,16,blob);
   Guid iid=typeof(IAudioClient).GUID;
   Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback",ref iid,prop,cb,out op));
   return cb.Wait(ct);
  }finally{
   if(op!=null)Marshal.ReleaseComObject(op);
   Marshal.FreeHGlobal(blob);Marshal.FreeHGlobal(prop);
   GC.KeepAlive(cb);
  }
 }
 internal static void Release(object value){
  try{if(value!=null&&Marshal.IsComObject(value))Marshal.ReleaseComObject(value);}
  catch(InvalidComObjectException){}
  catch(COMException){}
 }
 internal sealed class StreamIn : IDisposable {
  IAudioClient client;
  ICapture cap;
  readonly bool clearMicPackets;
  internal StreamIn(int pid,CancellationToken ct=default(CancellationToken)):this(Activate(pid,ct),true,ct){}
  internal StreamIn(IAudioClient source,bool loopback,CancellationToken ct){
   client=source;
   clearMicPackets=!loopback;
   try{
    ct.ThrowIfCancellationRequested();
    // Shared mode with automatic conversion to PCM16 mono, 24 kHz. Request a 150 ms buffer.
    uint flags=loopback?0x80020000u:0x80000000u;
    var wave=new byte[]{1,0,1,0,192,93,0,0,128,187,0,0,2,0,16,0,0,0};
    var fmt=Marshal.AllocHGlobal(wave.Length);
    try{Marshal.Copy(wave,0,fmt,wave.Length);client.Initialize(0,flags,1500000,0,fmt,IntPtr.Zero);}
    finally{Marshal.FreeHGlobal(fmt);}
    ct.ThrowIfCancellationRequested();
    object o;var guid=typeof(ICapture).GUID;client.GetService(ref guid,out o);cap=(ICapture)o;
    ct.ThrowIfCancellationRequested();
    client.Start();
    ct.ThrowIfCancellationRequested();
   }catch{Dispose();throw;}
  }
  internal void Read(Action<byte[]> receive,CancellationToken ct=default(CancellationToken)){
   ReadPackets(cap,receive,ct,clearMicPackets);
  }
  internal static void ReadPackets(ICapture source,Action<byte[]> receive,CancellationToken ct,bool clearMicPackets=false){
   uint n,flags;ulong pos,time; IntPtr data;
   for(int i=0;i<80;i++){
    ct.ThrowIfCancellationRequested();
    source.GetNextPacketSize(out n);
    ct.ThrowIfCancellationRequested();
    if(n==0)break;
    source.GetBuffer(out data,out n,out flags,out pos,out time);
    byte[] b=null;
    try {
     try{
      ct.ThrowIfCancellationRequested();
      b=new byte[n*2];
      if((flags&2)==0 && data!=IntPtr.Zero)Marshal.Copy(data,b,0,b.Length);
     }finally{source.ReleaseBuffer(n);}
     ct.ThrowIfCancellationRequested();
     if(n>0)receive(b);
    }finally{
     // MicPhrase copies synchronously. Loopback callers can retain their blocks.
     if(clearMicPackets&&b!=null)Array.Clear(b,0,b.Length);
    }
   }
  }
  public void Dispose(){
   if(client==null)return;
   try{client.Stop();}catch(COMException){}catch(InvalidComObjectException){}
   Release(cap);cap=null;
   Release(client);client=null;
  }
 }
#else
static class Audio {
#endif
 internal static int Peak(byte[] b){
  int peak=0;
  for(int i=0;i+1<b.Length;i+=2)peak=Math.Max(peak,Math.Abs((int)BitConverter.ToInt16(b,i)));
  return peak;
 }
}
}
