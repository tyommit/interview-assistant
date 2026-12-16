using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Interview;

internal static class MicChecks {
 sealed class Endpoint : IMMDeviceEnumerator,IMMDevice,IAudioClient,ICapture {
  internal int starts,stops,remaining,releases;
  internal IntPtr packet;
  internal bool loopback;
  internal Action starting=delegate{},acquired=delegate{},poll=delegate{},stopping=delegate{};
  public void EnumAudioEndpoints(){throw new NotSupportedException();}
  public void GetDefaultAudioEndpoint(int flow,int role,out IMMDevice device){
   if(flow!=1||role!=1)throw new Exception("expected default Windows capture device");
   device=this;
  }
  public void Activate(ref Guid iid,uint context,IntPtr options,out IAudioClient result){
   if(iid!=typeof(IAudioClient).GUID||options!=IntPtr.Zero)throw new Exception("wrong capture activation");
   result=this;
  }
  public void Initialize(int share,uint flags,long duration,long period,IntPtr fmt,IntPtr session){
   if(share!=0||(flags&0x80020000)!=(loopback?0x80020000:0x80000000)||duration<=0||duration>3000000||period!=0)
    throw new Exception("expected bounded shared capture with rate conversion and correct loopback flag");
   if(Marshal.ReadInt16(fmt)!=1||Marshal.ReadInt16(fmt,2)!=1||Marshal.ReadInt32(fmt,4)!=24000||
    Marshal.ReadInt32(fmt,8)!=48000||Marshal.ReadInt16(fmt,12)!=2||Marshal.ReadInt16(fmt,14)!=16)
    throw new Exception("wrong microphone PCM format");
  }
  public void GetService(ref Guid iid,out object result){
   if(iid!=typeof(ICapture).GUID)throw new Exception("wrong capture service");
   result=this;
  }
  public void Start(){starts++;starting();}
  public void Stop(){stops++;stopping();}
  public void GetNextPacketSize(out uint size){poll();size=remaining>0?240u:0u;}
  public void GetBuffer(out IntPtr data,out uint size,out uint flags,out ulong position,out ulong time){
   data=packet;size=240;flags=data==IntPtr.Zero?2u:0u;position=time=0;remaining--;acquired();
  }
  public void ReleaseBuffer(uint size){if(size!=240)throw new Exception("wrong release size");releases++;}
  public void GetBufferSize(out uint n){throw new NotSupportedException();}
  public void GetStreamLatency(out long n){throw new NotSupportedException();}
  public void GetCurrentPadding(out uint n){throw new NotSupportedException();}
  public void IsFormatSupported(){throw new NotSupportedException();}
  public void GetMixFormat(out IntPtr fmt){throw new NotSupportedException();}
  public void GetDevicePeriod(out long def,out long min){throw new NotSupportedException();}
  public void Reset(){throw new NotSupportedException();}
  public void SetEventHandle(IntPtr h){throw new NotSupportedException();}
 }
 static void Capture(){
  var endpoint=new Endpoint();
  int received=0;
  using(IMicInput mic=new Microphone(CancellationToken.None,()=>endpoint)){
   mic.Read(b=>received++,CancellationToken.None);
   Check(endpoint.starts==1&&received==0,"shared PCM mic starts once and empty Read returns");
   endpoint.remaining=1000;
   mic.Read(b=>{
    if(b.Length!=480||Audio.Peak(b)!=0)throw new Exception("incorrect silent PCM");
    received++;
   },CancellationToken.None);
   Check(received>0&&received<1000&&endpoint.releases==received,"bounded mic drain releases every packet");
  }
  Check(endpoint.stops==1,"disposing mic stops the Windows stream");
 }
 static void Expect<T>(Action action) where T:Exception {
  try{action();}catch(T){return;}
  throw new Exception("expected "+typeof(T).Name);
 }
 static void PacketOwnership(){
  var original=Tone(10);
  var source=(byte[])original.Clone();
  var pin=GCHandle.Alloc(source,GCHandleType.Pinned);
  bool ok=true;
  try{
   foreach(bool loopback in new[]{false,true})
   foreach(bool fail in new[]{false,true}){
    var endpoint=new Endpoint{remaining=1,packet=pin.AddrOfPinnedObject(),loopback=loopback};
    byte[] observed=null;
    Action<byte[]> receive=b=>{
     if(endpoint.releases!=1||!b.SequenceEqual(original))throw new Exception("packet changed before handoff");
     observed=b;
     if(fail)throw new InvalidOperationException("test receiver");
    };
    Action read=()=>{
     if(loopback){
      using(var stream=new Audio.StreamIn(endpoint,true,CancellationToken.None))stream.Read(receive);
     }else{
      using(var mic=new Microphone(CancellationToken.None,()=>endpoint))mic.Read(receive,CancellationToken.None);
     }
    };
    if(fail)Expect<InvalidOperationException>(read);else read();
    bool kept=observed!=null&&observed.SequenceEqual(original);
    bool cleared=observed!=null&&observed.All(b=>b==0);
    Console.WriteLine("Packet loopback={0}, receiver throws={1}, cleared={2}",loopback,fail,cleared);
    ok&=endpoint.stops==1&&source.SequenceEqual(original)&&(loopback?kept:cleared);
   }
  }finally{pin.Free();}
  Check(ok,"clear only the managed microphone copy after success or receiver failure");
 }
 static void Interrupted(){
  using(var stop=new CancellationTokenSource()){
   var endpoint=new Endpoint{acquired=stop.Cancel,remaining=1};
   using(var mic=new Microphone(stop.Token,()=>endpoint)){
    Expect<OperationCanceledException>(()=>mic.Read(b=>{throw new Exception("PCM after stop");},CancellationToken.None));
    Check(endpoint.releases==1&&endpoint.stops==1,"cancelling mic during a packet releases and stops immediately");
   }
   Check(endpoint.stops==1,"disposal after mic cancellation is idempotent");
  }
  var lost=new Endpoint{poll=()=>{throw new COMException("device lost");}};
  using(var mic=new Microphone(CancellationToken.None,()=>lost)){
   Expect<COMException>(()=>mic.Read(b=>{},CancellationToken.None));
   Check(lost.stops==1,"device loss stops the mic and propagates the error");
  }
  var output=new Endpoint{remaining=1};
  using(var mic=new Microphone(CancellationToken.None,()=>output)){
   Expect<InvalidOperationException>(()=>mic.Read(b=>{throw new InvalidOperationException();},CancellationToken.None));
   Check(output.releases==1&&output.stops==1,"mic stops if the consumer fails");
  }
  using(var lifetime=new CancellationTokenSource())
  using(var read=new CancellationTokenSource()){
   var empty=new Endpoint{poll=read.Cancel};
   using(var mic=new Microphone(lifetime.Token,()=>empty)){
    Expect<OperationCanceledException>(()=>mic.Read(b=>{},read.Token));
    Check(empty.stops==1,"cancelling an empty mic poll closes the stream");
   }
  }
  var gone=new Endpoint{poll=()=>{throw new COMException("gone");},stopping=()=>{throw new InvalidComObjectException();}};
  using(var mic=new Microphone(CancellationToken.None,()=>gone))
   Expect<COMException>(()=>mic.Read(b=>{},CancellationToken.None));
  Check(gone.stops==1,"a disconnected COM object cannot mask the original mic failure");
 }
 static void CancelOpening(){
  Expect<OperationCanceledException>(()=>new Microphone(new CancellationToken(true),
   ()=>{throw new Exception("enumerated mic after cancellation");}));
  using(var stop=new CancellationTokenSource()){
   var endpoint=new Endpoint{starting=stop.Cancel};
   Expect<OperationCanceledException>(()=>new Microphone(stop.Token,()=>endpoint));
   Check(endpoint.starts==1&&endpoint.stops==1,"cancel before or during mic startup cannot leave capture running");
  }
  var denied=new Endpoint{starting=()=>{throw new UnauthorizedAccessException();}};
  Expect<UnauthorizedAccessException>(()=>new Microphone(CancellationToken.None,()=>denied));
  Check(denied.stops==1,"mic startup failure releases and propagates permission denial");
 }
 static void Check(bool ok,string name){
  if(!ok)throw new Exception(name);
  Console.WriteLine("OK "+name);
 }
 // 200 Hz, signed PCM16 mono at 24 kHz. No Windows audio or speech service is used.
 static byte[] Tone(int ms,int amplitude=1500){
  var data=new byte[48*ms];
  for(int i=0;i<data.Length;i+=2){
   short sample=(short)(amplitude*Math.Sin(Math.PI*i/120));
   data[i]=(byte)sample;data[i+1]=(byte)(sample>>8);
  }
  return data;
 }
 static void Manual(){
  var phrase=new MicPhrase(false);
  byte[] first=Tone(300),gap=new byte[48000],last=Tone(220,900);
  phrase.Feed(first);phrase.Feed(gap);
  Check(!phrase.Finished,"held F3 keeps a pause inside the phrase");
  phrase.Feed(last);
  var result=phrase.Finish();
  Check(phrase.Finished&&result!=null&&result.SequenceEqual(first.Concat(gap).Concat(last)),
   "F3 release keeps both words and the original PCM");
  phrase.Feed(first);
  Check(phrase.Finish()==null,"a finished phrase cannot be submitted twice");
 }
 static void CancelPhrase(){
  // Retain the original array to distinguish overwriting PCM from just dropping its reference.
  var field=typeof(MicPhrase).GetFields(BindingFlags.Instance|BindingFlags.NonPublic)
   .Single(f=>f.FieldType==typeof(byte[]));
  foreach(bool automatic in new[]{false,true}){
   var phrase=new MicPhrase(automatic);
   byte[] pcm=Tone(325);
   phrase.Feed(pcm);
   var buffer=(byte[])field.GetValue(phrase);
   if(!buffer.Take(pcm.Length).SequenceEqual(pcm))throw new Exception("missing test audio");
   Expect<OperationCanceledException>(()=>{using(phrase){throw new OperationCanceledException();}});
   Check(buffer.All(b=>b==0),"cancel clears retained microphone PCM, auto="+automatic);
   phrase.Dispose();
   phrase.Feed(pcm);
   Check(phrase.Finished&&phrase.Finish()==null,"discarded mic audio cannot be submitted, auto="+automatic);
  }
 }
 static void RejectNoise(){
  var click=new byte[48000];click[207]=128;
  foreach(bool automatic in new[]{true,false}){
   foreach(byte[] noise in new[]{new byte[48000],click,Tone(80),Tone(1200,40)}){
    var phrase=new MicPhrase(automatic);
    phrase.Feed(noise);
    if(phrase.Finish()!=null)throw new Exception("accepted noise or an 80 ms sound");
   }
  }
  Console.WriteLine("OK mic drops silence, single impulse, short sound and quiet background");
 }
 static byte[] Hum(int ms,int hz){
  var data=new byte[ms*48];
  var random=new Random(hz);
  for(int i=0;i<data.Length;i+=2){
   double phase=Math.PI*i*hz/24000;
   int sample=(int)(900*Math.Sin(phase)+280*Math.Cos(2*phase)+165*Math.Sin(3*phase)+random.Next(-180,181));
   data[i]=(byte)sample;data[i+1]=(byte)(sample>>8);
  }
  return data;
 }
 static bool AutomaticEdge(byte[] before,int pause,byte[] after){
  using(var mic=new MicPhrase(true)){
   var words=before.Concat(new byte[pause*48]).Concat(after).ToArray();
   mic.Feed(words);mic.Feed(new byte[620*48]);
   bool open=!mic.Finished;
   mic.Feed(new byte[20*48]);
   bool closed=mic.Finished;
   var output=mic.Finish();
   bool exact=output!=null&&words.Concat(new byte[120*48]).SequenceEqual(output);
   Console.WriteLine("Auto edge {0}+{1}+{2} ms, open at 620={3}, closed at 640={4}, output={5}, expected={6} ms",
    before.Length/48,pause,after.Length/48,open,closed,output==null?0:output.Length/48,words.Length/48+120);
   return open&&closed&&exact;
  }
 }
 static void AutomaticEdges(){
  bool ok=AutomaticEdge(Tone(240),200,Tone(40,330));
  ok&=AutomaticEdge(Tone(40),160,Tone(240));
  ok&=AutomaticEdge(Tone(240),620,Tone(40,330));
  ok&=AutomaticEdge(Tone(20,330),180,Tone(240));
  Check(ok,"keep brief onsets and endings across pauses with exact PCM and stop time");
 }
 static void AutomaticNoise(){
  var clicks=new byte[1440*48];
  for(int i=0;i<8;i++)clicks[i*180*48+1]=64;
  using(var speech=new MicPhrase(true)){
   var word=Tone(240).Concat(new byte[160*48]).Concat(Tone(20,330)).ToArray();
   speech.Feed(word);speech.Feed(new byte[620*48]);
   Check(!speech.Finished,"a short quiet ending still gets the full pause");
   speech.Feed(new byte[20*48]);
   Check(speech.Finished&&word.Concat(new byte[120*48]).SequenceEqual(speech.Finish()),
    "preserve the final sound and the 120 ms PCM tail");
  }
  using(var speech=new MicPhrase(true)){
   speech.Feed(Tone(240));speech.Feed(clicks);
   Check(speech.Finished,"isolated clicks cannot keep a completed phrase open indefinitely");
  }
  bool separate=true,bounded=true;
  foreach(int hz in new[]{50,60}){
   var mixed=new byte[1440*48];
   for(int i=0;i<mixed.Length;i+=2){
    int value=(int)(900*Math.Sin(Math.PI*i*hz/24000));
    if(i%(180*48)==10*48)value=16384;
    mixed[i]=(byte)value;mixed[i+1]=(byte)(value>>8);
   }
   using(var speech=new MicPhrase(true)){
    var word=Tone(240);
    speech.Feed(word);speech.Feed(mixed);
    Check(speech.Finished&&word.SequenceEqual(speech.Finish().Take(word.Length)),
     "mid-frame clicks over "+hz+" Hz hum cannot keep the phrase open");
   }
   using(var split=new MicPhrase(true)){
    split.Feed(Tone(100));split.Feed(mixed);split.Feed(Tone(60));split.Feed(new byte[640*48]);
    var result=split.Finish();
    Console.WriteLine("Short words across "+hz+" Hz clicks, output ms="+(result==null?0:result.Length/48));
    separate&=result==null;
   }
   using(var later=new MicPhrase(true)){
    var word=Tone(240);
    later.Feed(mixed);later.Feed(word);later.Feed(new byte[640*48]);
    var result=later.Finish();
    Console.WriteLine("Word directly after "+hz+" Hz clicks, output ms="+(result==null?0:result.Length/48));
    bounded&=result!=null&&result.SequenceEqual(mixed.Skip(mixed.Length-160*48).Concat(word).Concat(new byte[120*48]));
   }
  }
  Check(separate,"clicks cannot join short sounds across an extended noise gap");
  Check(bounded,"repeated clicks cannot anchor the whole idle wait in pre-roll");
  foreach(var noise in new[]{Hum(1440,50),Hum(1440,60),clicks}){
   using(var quiet=new MicPhrase(true)){
    quiet.Feed(noise);
    Check(quiet.Finish()==null,"automatic noise alone cannot produce a repeat");
   }
   using(var later=new MicPhrase(true)){
    later.Feed(noise);later.Feed(new byte[800*48]);
    Check(!later.Finished,"noise leaves the automatic window open for speech");
    var word=Tone(280);
    var tail=Hum(620,60);
    later.Feed(word);later.Feed(tail);
    Check(!later.Finished,"620 ms of hum keeps a pause open");
    later.Feed(Hum(20,60));
    var expected=new byte[160*48].Concat(word).Concat(tail.Take(120*48));
    Check(later.Finished&&expected.SequenceEqual(later.Finish()),
     "640 ms of hum ends the repeat and keeps the original onset and 120 ms tail");
   }
  }
 }
 static void Limit(){
  var excess=Tone(8200);
  foreach(bool automatic in new[]{false,true}){
   var phrase=new MicPhrase(automatic);
   phrase.Feed(excess);
   Check(phrase.Finished,"8 s limit reached inside a packet, auto="+automatic);
   var result=phrase.Finish();
   Check(result!=null&&result.SequenceEqual(excess.Take(384000)),"mic takes at most eight seconds, auto="+automatic);
  }
  var silent=new MicPhrase(true);silent.Feed(new byte[384000]);
  Check(silent.Finished&&silent.Finish()==null,"automatic wait expires even in silence");
 }
 static void Automatic(){
  using(var slow=new MicPhrase(true)){
   slow.Feed(Tone(420));slow.Feed(new byte[580*48]);
   Check(!slow.Finished,"preserve natural 580 ms pause after the first word");
   slow.Feed(Tone(480,2600));slow.Feed(new byte[700*48]);
   Check(slow.Finished&&Audio.Peak(slow.Finish())==2600,"automatic repeat includes second part before 700 ms end");
  }
  var phrase=new MicPhrase(true);
  phrase.Feed(new byte[48000]);phrase.Feed(Tone(60));phrase.Feed(new byte[48000]);
  Check(!phrase.Finished,"brief noise before speech does not close the automatic window");
  byte[] words=Tone(280).Concat(new byte[9600]).Concat(Tone(300,2200)).ToArray();
  phrase.Feed(words);
  Check(!phrase.Finished,"a 200 ms pause does not split speech");
  phrase.Feed(new byte[48000].Concat(Tone(300,30000)).ToArray());
  Check(phrase.Finished,"automatic mic stops during silence before a second speaker");
  var result=phrase.Finish();
  Check(result!=null&&result.Length<words.Length+48*800&&Audio.Peak(result)==2200,
   "long leading silence and next phrase stay out of automatic PCM");
  var fragmented=new MicPhrase(true);
  var source=new byte[48000].Concat(Tone(60)).Concat(new byte[48000])
   .Concat(words).Concat(new byte[48000]).Concat(Tone(300,30000)).ToArray();
  for(int i=0;i<source.Length;i+=733){
   var chunk=new byte[Math.Min(733,source.Length-i)];
   Buffer.BlockCopy(source,i,chunk,0,chunk.Length);fragmented.Feed(chunk);
  }
  Check(fragmented.Finished&&result.SequenceEqual(fragmented.Finish()),
   "mic detection and PCM are independent of packet boundaries");
 }
 internal static void Run(){
  CancelPhrase();
  Capture();
  PacketOwnership();
  Interrupted();
  CancelOpening();
  Automatic();
  Limit();
  RejectNoise();
  AutomaticEdges();
  AutomaticNoise();
  Manual();
 }
}
