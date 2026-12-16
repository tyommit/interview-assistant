using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
#if !PORTABLE_DESKTOP
using System.Windows.Input;
using System.Windows.Controls;
#endif
using System.Runtime.InteropServices;

namespace Interview {
internal enum VoiceMode { Off, Key, Auto }

// Each physical press or mode change invalidates the previous capture. One
// worker owns activation, packet reads and release on the same MTA thread.
internal sealed class VoiceRepeat {
 sealed class Command {
  internal readonly VoiceMode Mode;
  internal readonly Func<bool> Down,Unmodified;
  internal volatile bool Released,Cancelled,Finished;
  internal int? ReleaseTime;
  internal bool Modified {get{return Cancelled||(Unmodified!=null&&!Unmodified());}}
  internal Command(VoiceMode mode,Func<bool> down=null,Func<bool> unmodified=null){
   Mode=mode;Down=down;Unmodified=unmodified;
  }
 }
 volatile Command selected=new Command(VoiceMode.Off);
 internal object Revision {get{return selected;}}
 readonly object gate=new object();
 CancellationTokenSource attempt;
 bool submitting;
 // A physical shortcut must end with an explicit release from Windows.
 // Injected polling-only sources can still run without a window.
 internal bool RequireRelease;
 internal void KeyReleased(int? time=null){
  var cmd=selected;
  if(cmd.Down==null||cmd.Released)return;
  cmd.ReleaseTime=time;
  cmd.Released=true;
 }
 internal void KeyCancelled(){var cmd=selected;if(cmd.Down!=null)cmd.Cancelled=true;}
 internal bool Tracking {get{var cmd=selected;return cmd.Down!=null&&!cmd.Finished&&!cmd.Released&&!cmd.Cancelled;}}
 internal const string BusyPress="F3 пропущена во время отправки. Нажмите F3 ещё раз";
 const string ModifiedPress="Запись отменена. Повторите с F3 без других клавиш";
 const string MicUnavailable="Микрофон недоступен. Проверьте вход";
 Command used;
 long lastWindow;
 internal Func<CancellationToken,IMicInput> Open=ct=>new Microphone(ct);
 internal Action<object,string,bool> Feedback=delegate{};
 internal void Select(VoiceMode value){
  lock(gate){
   selected=new Command(value);
   if(attempt!=null)attempt.Cancel();
  }
 }
 internal void Press(Func<bool> down,Func<bool> unmodified=null){
  Command blocked;
  lock(gate){
   if(selected.Mode!=VoiceMode.Key||!down())return;
   if(!submitting){selected=new Command(VoiceMode.Key,down,unmodified);return;}
   // The worker cannot observe a release while waiting for the previous send.
   // Retire its UI ticket without arming a capture or cancelling that send.
   selected=blocked=new Command(VoiceMode.Key);
  }
  Feedback(blocked,BusyPress,false);
 }
 internal void Run(Realtime api,CancellationToken ct){
  Func<long> window=()=>api.RepeatWindow;
  while(!ct.IsCancellationRequested){
   Poll(window,api.RepeatAsync,ct,api.ManualSender);
   ct.WaitHandle.WaitOne(selected.Mode==VoiceMode.Off?60:12);
  }
 }
 internal void Poll(Func<long> window,Func<byte[],long,CancellationToken,Task<bool>> send,CancellationToken ct,
  Func<Func<byte[],long,CancellationToken,Task<bool>>> beginManual=null){
  var cmd=selected;
  if(cmd.Mode==VoiceMode.Off)return;
  bool auto=cmd.Mode==VoiceMode.Auto;
  long id=auto?window():0;
  if(auto){
   if(id<=0||lastWindow==id)return;
   lastWindow=id;
  }else{
   if(cmd.Down==null||cmd==used)return;
   // Consume even a press released before this poll. A later key state alone
   // must never authorize a second capture without a fresh shortcut event.
   used=cmd;
   if(cmd.Modified){cmd.Finished=true;Feedback(cmd,ModifiedPress,false);return;}
   if(cmd.Released||!cmd.Down()){cmd.Finished=true;return;}
   if(beginManual!=null)send=beginManual();
  }
  ct.ThrowIfCancellationRequested();
  using(var current=CancellationTokenSource.CreateLinkedTokenSource(ct)){
   lock(gate){
    if(selected!=cmd)return;
    attempt=current;
   }
   try{Capture(cmd,id,window,send,current.Token);}
   catch(OperationCanceledException){if(ct.IsCancellationRequested||!current.IsCancellationRequested)throw;}
   finally{cmd.Finished=true;lock(gate){attempt=null;submitting=false;}}
  }
 }
 void Capture(Command cmd,long id,Func<long> window,Func<byte[],long,CancellationToken,Task<bool>> send,CancellationToken ct){
  bool auto=cmd.Mode==VoiceMode.Auto;
  var packets=auto||!RequireRelease?null:new List<KeyValuePair<int,int>>();
  byte[] audio=null;
  string note=null;
  try{
   Feedback(cmd,"Открываю микрофон…",true);
   var watch=Stopwatch.StartNew();
   using(var speech=new MicPhrase(auto))
   using(var input=Open(ct)){
    ct.ThrowIfCancellationRequested();
    bool released=false;
    // A modifier invalidates the whole phrase. Only a plain key-up can submit.
    Func<bool> keepRecording=()=>{
     if(auto)return true;
     if(released||note!=null)return false;
     if(cmd.Modified){note=ModifiedPress;return false;}
     if(cmd.Released||!cmd.Down()){released=true;return false;}
     return true;
    };
#if PORTABLE_DESKTOP
    var microphone=input as IReadyMicInput;
    bool ready=microphone==null||microphone.WaitReady(ct,()=>selected==cmd&&watch.ElapsedMilliseconds<8000&&
     (auto?window()==id:keepRecording()));
    ct.ThrowIfCancellationRequested();
#endif
    if(selected!=cmd || (auto?window()!=id:!keepRecording()))return;
#if PORTABLE_DESKTOP
    // The ready marker may also arrive just after the last deadline check.
    if(!ready||watch.ElapsedMilliseconds>=8000){note=MicUnavailable;return;}
#endif
    Feedback(cmd,auto?"Слушаю один повтор":"Говорите, затем отпустите F3",true);
    Action<byte[]> receive=packet=>{
     if(selected!=cmd||ct.IsCancellationRequested||!keepRecording())return;
     if(packets!=null)packets.Add(new KeyValuePair<int,int>(Environment.TickCount,packet.Length));
     speech.Feed(packet);
    };
    while(!released&&note==null&&!speech.Finished&&watch.ElapsedMilliseconds<8000){
     ct.ThrowIfCancellationRequested();
     if(selected!=cmd||(auto&&window()!=id))return;
     if(!keepRecording())break;
     input.Read(receive,ct);
     if(!released&&note==null&&!speech.Finished)ct.WaitHandle.WaitOne(8);
    }
    ct.ThrowIfCancellationRequested();
    if(!auto&&keepRecording())note="Лимит 8 с. Повторите короче";
    else if(note==null){
     audio=speech.Finish();
     if(audio==null&&!auto)note="Нет речи. Удерживайте F3";
    }
   }
  }catch(OperationCanceledException){throw;}
  catch(Exception e){
   if(!(e is COMException || e is InvalidComObjectException || e is InvalidCastException ||
        e is UnauthorizedAccessException || e is InvalidOperationException ||
        e is System.IO.IOException || e is TimeoutException || e is NotSupportedException))throw;
   if(audio!=null)Array.Clear(audio,0,audio.Length);
   audio=null;note=MicUnavailable;
  }finally{
   if(!ct.IsCancellationRequested&&selected==cmd)Feedback(cmd,note,false);
  }
  if(audio==null)return;
  try{
   ct.ThrowIfCancellationRequested();
   if(auto&&window()!=id)return;
   if(!auto&&RequireRelease&&!cmd.Released){
    // GetAsyncKeyState can change before the UI receives the break event.
    // The device is closed. Never accept another packet while waiting.
    var closing=Stopwatch.StartNew();
    while(!cmd.Released&&!cmd.Cancelled&&selected==cmd&&closing.ElapsedMilliseconds<250){
     if(ct.WaitHandle.WaitOne(5))ct.ThrowIfCancellationRequested();
    }
    if(!cmd.Released&&!cmd.Cancelled){
     if(selected==cmd)Feedback(cmd,"Нет подтверждения отпускания F3. Повторите",false);
     return;
    }
   }
   if(packets!=null&&cmd.ReleaseTime.HasValue){
    // The UI may process a break after the worker has read a later packet.
    // Discard that packet and any sharing the coarse Windows tick of release.
    int length=0;
    foreach(var packet in packets){
     if(unchecked(packet.Key-cmd.ReleaseTime.Value)>=0)break;
     length+=packet.Value;
    }
    length&=~1;
    if(length<audio.Length){
     // Verify the minimum voiced duration again on just the authorized prefix.
     byte[] prefix=new byte[length];
     Buffer.BlockCopy(audio,0,prefix,0,length);
     Array.Clear(audio,0,audio.Length);
     audio=prefix;
     using(var verified=new MicPhrase(false)){
      verified.Feed(prefix);
      var safe=verified.Finish();
      if(safe==null){
       if(selected==cmd)Feedback(cmd,"Фраза слишком короткая. Повторите с F3",false);
       return;
      }
      Array.Clear(safe,0,safe.Length);
     }
    }
   }
   lock(gate){
    if(selected!=cmd||cmd.Cancelled)return;
    submitting=true;
   }
   bool sent=send(audio,id,ct).GetAwaiter().GetResult();
   if(!ct.IsCancellationRequested&&selected==cmd){
    if(sent)Feedback(cmd,"Повтор отправлен в OpenAI",false);
    else if(!auto)Feedback(cmd,"Дождитесь ответа на предыдущий повтор",false);
   }
  }finally{Array.Clear(audio,0,audio.Length);}
 }
}

#if !PORTABLE_DESKTOP
// RegisterHotKey reports a press only. While the user has selected global F3
// in a live session, WM_INPUT supplies the missing release edge. This path can
// only stop an existing hold. It never starts a recording or stores key data.
internal static class F3Release {
 [StructLayout(LayoutKind.Sequential)]
 struct Device {
  internal ushort Page,Usage;
  internal uint Flags;
  internal IntPtr Target;
 }
 // RAWINPUTHEADER is 24 bytes on the supported Windows x64 target.
 [StructLayout(LayoutKind.Explicit,Size=48)]
 struct Packet {
  [FieldOffset(0)] internal uint Type;
  [FieldOffset(24)] internal ushort Make;
  [FieldOffset(26)] internal ushort Flags;
  [FieldOffset(30)] internal ushort Key;
 }
 [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(ref Device device,uint count,uint size);
 [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr data,uint command,out Packet packet,ref uint size,uint header);
 [DllImport("user32.dll")] static extern int GetMessageTime();
 internal static bool Listen(IntPtr hwnd){
  if(IntPtr.Size!=8)return false;
  var keyboard=new Device{Page=1,Usage=6,Flags=hwnd==IntPtr.Zero?1u:0x100u,Target=hwnd};
  return RegisterRawInputDevices(ref keyboard,1,(uint)Marshal.SizeOf(typeof(Device)));
 }
 internal static void Read(IntPtr data,VoiceRepeat voice){
  int time=GetMessageTime();
  Packet packet;
  uint size=(uint)Marshal.SizeOf(typeof(Packet));
  uint bytes=GetRawInputData(data,0x10000003,out packet,ref size,24);
  if(bytes==uint.MaxValue||bytes<40){voice.KeyCancelled();return;}
  if(packet.Type!=1)return;
  if(packet.Make==0xff){voice.KeyCancelled();return;}
  Transition(voice,packet.Key,(packet.Flags&1)!=0,time);
 }
 internal static void Transition(VoiceRepeat voice,int key,bool up){Transition(voice,key,up,null);}
 internal static void Transition(VoiceRepeat voice,int key,bool up,int? time){
  if(key==0x72&&up)voice.KeyReleased(time);
  else if(!up&&((key>=0x10&&key<=0x12)||(key>=0xa0&&key<=0xa5)||key==0x5b||key==0x5c))
   voice.KeyCancelled();
 }
}

internal sealed partial class MainView {
 readonly bool physicalKeys;
 const int F3Id=0x5B22;
 [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
 static bool Down(int key){return (GetAsyncKeyState(key)&0x8000)!=0;}
 static bool Unmodified(){return !Down(0x10)&&!Down(0x11)&&!Down(0x12)&&!Down(0x5B)&&!Down(0x5C);}
 internal Func<bool> RepeatHeld=()=>Down(0x72);
 bool globalRepeat,voiceReady;
 VoiceMode voiceMode;
 VoiceRepeat listener;
 string ZoomLabel {get{return voiceMode==VoiceMode.Off?L("Zoom  ·  без микрофона","Zoom  ·  Mic off"):L("Звук Zoom","Zoom audio");}}
 void SetupVoice(){
  w.PreviewKeyUp+=(o,e)=>{
   if(!globalRepeat&&listener!=null&&e.Key==Key.F3)listener.KeyReleased(e.Timestamp);
  };
  w.Deactivated+=(o,e)=>{if(!globalRepeat&&listener!=null)listener.KeyCancelled();};
  Btn("MicOff").Click+=(o,e)=>ChooseVoice(VoiceMode.Off);
  Btn("MicKey").Click+=(o,e)=>ChooseVoice(VoiceMode.Key);
  Btn("MicAuto").Click+=(o,e)=>ChooseVoice(VoiceMode.Auto);
  w.PreviewKeyDown+=(o,e)=>{
   if(!globalRepeat&&listener!=null&&Keyboard.Modifiers!=ModifierKeys.None)listener.KeyCancelled();
   if(e.Key==Key.F3 && !e.IsRepeat && !globalRepeat && voiceMode==VoiceMode.Key &&
      voiceReady && Keyboard.Modifiers==ModifierKeys.None){
    e.Handled=true;PressRepeat();
   }
  };
  VoiceControls();
 }
 void ChooseVoice(VoiceMode selected){
  if(voiceMode==selected || (mode!=Mode.Idle&&(mode!=Mode.Running||isTest)))return;
  voiceMode=selected;
  ActivateVoice();
  if(mode==Mode.Running)source.Text=ZoomLabel;
  else IdleVoiceHint();
 }
 void IdleVoiceHint(){
  source.Text=voiceMode==VoiceMode.Off?ZoomLabel:L("Захват выключен","Capture off");
  result.Text=voiceMode==VoiceMode.Auto?
   L("Авто может отправить одну фразу в OpenAI, даже если микрофон в Zoom выключен.","Auto may send one phrase to OpenAI even when you are muted in Zoom."):
   voiceMode==VoiceMode.Key?
   L("Удерживайте F3 во время повтора. Отпустите, чтобы передать фразу в OpenAI.","Hold F3 and repeat the question. Release to send your voice to OpenAI."):
   L("Подсказки по звуку из Zoom. Микрофон компьютера выключен для помощника.","Using Zoom audio only. The assistant's microphone is off.");
 }
 void PressRepeat(){
  if(listener!=null&&voiceReady&&mode==Mode.Running&&voiceMode==VoiceMode.Key&&Unmodified())
   listener.Press(RepeatHeld,Unmodified);
 }
 void AttachVoice(Session session){
  var worker=new VoiceRepeat{RequireRelease=physicalKeys};
  listener=worker;
  worker.Feedback=(revision,msg,recording)=>{
   OnUI(session,()=>{
    if(listener!=worker||!voiceReady||worker.Revision!=revision||voiceMode==VoiceMode.Off)return;
    if(!recording&&(msg=="Повтор отправлен в OpenAI"||msg=="Дождитесь ответа на предыдущий повтор"||msg==VoiceRepeat.BusyPress)){
     result.Text=Message(msg);ShowMic(ReadyHint(),false);
    }else ShowMic(Message(msg)??ReadyHint(),recording);
   });
  };
  session.RepeatCapture=worker.Run;
 }
 void DetachVoice(){
  voiceReady=false;
  if(listener!=null){listener.Select(VoiceMode.Off);listener=null;}
  RegisterRepeat(false);
 }
 void RegisterRepeat(bool needed){
  if(!needed&&globalRepeat){
   if(physicalKeys)F3Release.Listen(IntPtr.Zero);
   UnregisterHotKey(hwnd,F3Id);globalRepeat=false;
  }
  if(needed&&!globalRepeat&&hwnd!=IntPtr.Zero&&RegisterHotKey(hwnd,F3Id,0x4000,0x72)){
   if(!physicalKeys||F3Release.Listen(hwnd))globalRepeat=true;
   else UnregisterHotKey(hwnd,F3Id); // use WPF key-up in the foreground only
  }
 }
 void ActivateVoice(){
  if(listener!=null)listener.Select(voiceReady?voiceMode:VoiceMode.Off);
  RegisterRepeat(voiceReady&&voiceMode==VoiceMode.Key);
  VoiceControls();
 }
 string ReadyHint(){
  if(mode==Mode.Idle)return voiceMode==VoiceMode.Key?L("F3 доступна после старта","F3 available after start"):L("Авто включится после старта","Auto enabled after start");
  if(voiceMode==VoiceMode.Key)
   return voiceReady&&!globalRepeat?L("F3 только в окне помощника","F3 only in this window"):L("Удерживайте F3 для повтора","Hold F3 to repeat");
  return L("Жду повтор после вопроса","Waiting for a repeat");
 }
 void ShowMic(string msg,bool recording){
  var label=Label("MicState");
  label.Text=msg;
  label.Foreground=Color(recording?"#FFD48D":"#B1C4D8");
 }
 void VoiceControls(){
  bool enabled=mode==Mode.Idle||(mode==Mode.Running&&!isTest);
  var show=enabled?voiceMode:VoiceMode.Off;
  StyleChoice(Btn("MicOff"),enabled,show==VoiceMode.Off);
  StyleChoice(Btn("MicKey"),enabled,show==VoiceMode.Key);
  StyleChoice(Btn("MicAuto"),enabled,show==VoiceMode.Auto);
  ShowMic(show==VoiceMode.Off?L("Микрофон выключен","Microphone off"):!voiceReady&&mode!=Mode.Idle?L("Ожидаю подключения","Waiting for connection"):ReadyHint(),false);
 }
 static void StyleChoice(Button button,bool enabled,bool selected){
  button.IsEnabled=enabled;
  button.Background=Color(selected?"#294D4C":"#23303F");
  button.Foreground=Color(selected?"#8AF3D6":"#C4D3E1");
 }
}
#endif
}
