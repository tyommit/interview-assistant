using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Windows.Shapes;
using System.Windows.Media.Imaging;
[assembly:AssemblyVersion("1.3.5.0")]
[assembly:AssemblyFileVersion("1.3.5.0")]
namespace Interview {
internal sealed partial class MainView{
 readonly Window w;
 readonly TextBlock question,answer,state,info,timer,source,qTitle;
 readonly ScrollViewer qs,ans;
 readonly Button start,test,model;
 readonly Border meter;
 readonly Ellipse dot;
 readonly DispatcherTimer tick=new DispatcherTimer();
 readonly Stopwatch clock=new Stopwatch();
 readonly Stopwatch signal=new Stopwatch();
 const string primary="gpt-realtime-2.1",mini="gpt-realtime-2.1-mini";
 const string note="Звук Zoom и включённые повторы передаются в OpenAI. Нужно согласие участников. Расходуются API-кредиты.";
 const string placeholder="Откройте встречу в Zoom и нажмите «Начать Zoom». Для проверки без звонка нажмите «Тест GPT».";
 CancellationTokenSource current;
 bool isTest,hasAnswer,closed,isMini;
 int count,peak;
 volatile bool allQuestions;
 volatile bool expanded;
 void DetailMode(bool more){
  expanded=more;
  var detail=Btn("Detail");
  detail.Content=more?"Расширенный ответ  ⇄":"Обычный ответ  ⇄";
  detail.ToolTip=more?"5–7 фраз с примером или исключением. Нажмите, чтобы вернуться к обычным ответам со следующего запроса.":
   "3–4 фразы. Нажмите для расширенных ответов со следующего запроса.";
 }
 readonly TextBlock result;
 void FilterMode(bool all){
  allQuestions=all;
  Btn("Filter").Content=all?"Все вопросы  ⇄":"Только технические  ⇄";
  Label("AnswerTitle").Text=all?"ОТВЕТ GPT":"ТЕХНИЧЕСКИЙ ОТВЕТ";
  result.Text=all?"Все вопросы. Задайте вопрос с телефона и сделайте паузу.":"Технические вопросы и уточнения. Бытовые вопросы пропускаются.";
 }
 internal void UseAll(){FilterMode(true);}
 internal Window Window{get{return w;}}
 T Find<T>(string name) where T:class {return (T)w.FindName(name);}
 Button Btn(string name){return Find<Button>(name);}
 TextBlock Label(string name){return Find<TextBlock>(name);}
 static Brush Color(string name){return (Brush)new BrushConverter().ConvertFromString(name);}
 internal MainView():this((session,modelName,demo,token)=>Task.Run(()=>session.Run(modelName,demo,token))) {physicalKeys=true;}
 internal MainView(Func<Session,string,bool,CancellationToken,Task> runner){
  execute=runner;
  using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Window.xaml"))w=(Window)XamlReader.Load(stream);
  question=Label("Question");answer=Label("Answer");state=Label("Status");info=Label("Info");timer=Label("Timer");source=Label("Source");qTitle=Label("QuestionTitle");
  qs=Find<ScrollViewer>("QScroll");ans=Find<ScrollViewer>("AScroll");
  pause=Btn("Pause");start=Btn("Start");test=Btn("Test");model=Btn("Model");dot=Find<Ellipse>("Dot");meter=Find<Border>("Meter");
  result=Label("Result");Btn("Filter").Click+=(o,e)=>FilterMode(!allQuestions);
  DetailMode(false);Btn("Detail").Click+=(o,e)=>DetailMode(!expanded);
  SetupVoice();
  info.Text=note;answer.Text=placeholder;answer.Foreground=Color("#B8C9DF");
  if(!File.Exists(Keys.FileName)){info.Text="Ключ API не найден в профиле Windows. Сначала выполните настройку ключа.";info.Foreground=Color("#FFB9A6");}
  Find<Grid>("DragBar").MouseLeftButtonDown+=(o,e)=>{
   if(e.ChangedButton==MouseButton.Left&&e.LeftButton==MouseButtonState.Pressed&&!e.Handled)w.DragMove();
  };
  Btn("Exit").Click+=(o,e)=>w.Close();
  Btn("Min").Click+=(o,e)=>w.WindowState=WindowState.Minimized;
  Btn("Pin").Click+=(o,e)=>{w.Topmost=!w.Topmost;Btn("Pin").Content=w.Topmost?"Поверх окон  ✓":"Поверх окон";Btn("Pin").Foreground=Color(w.Topmost?"#77E4C6":"#ADBDCF");};
  Btn("Smaller").Click+=(o,e)=>answer.FontSize=Math.Max(16,answer.FontSize-2);
  Btn("Larger").Click+=(o,e)=>answer.FontSize=Math.Min(38,answer.FontSize+2);
  Btn("Clear").Click+=(o,e)=>{savedQ=savedA=null;Blank(mode!=Mode.Idle);if(mode==Mode.Paused)answer.Text="Пауза. Звук не передаётся.";};
  model.Click+=(o,e)=>{isMini=!isMini;model.Content=isMini?"GPT Realtime 2.1 Mini  ⇄":"GPT Realtime 2.1  ⇄";};
  start.Click+=(o,e)=>{if(mode!=Mode.Idle)Stop();else Begin(false);};
  pause.Click+=(o,e)=>TogglePause();
  w.SourceInitialized+=(o,e)=>{
   hwnd=new System.Windows.Interop.WindowInteropHelper(w).Handle;
   System.Windows.Interop.HwndSource.FromHwnd(hwnd).AddHook(WindowMessage);
  };
  test.Click+=(o,e)=>{if(mode==Mode.Idle)Begin(true);};
  w.Closing+=(o,e)=>{closed=true;Stop();tick.Stop();};
  w.PreviewKeyDown+=(o,e)=>{
   if(e.Key==Key.Escape&&mode!=Mode.Idle){Stop();e.Handled=true;}
   if(e.Key==Key.F2&&!globalKey&&!e.IsRepeat&&Keyboard.Modifiers==ModifierKeys.None){TogglePause();e.Handled=true;}
  };
  tick.Interval=TimeSpan.FromMilliseconds(90);tick.Tick+=(o,e)=>Refresh();
 }
 void Blank(bool active){
  hasAnswer=false;question.Text=isTest&&active?Session.TestQuestion:"Здесь появится суть вопроса собеседника";
  qTitle.Text=active&&isTest?"ТЕСТОВЫЙ ВОПРОС":"ВОПРОС";
  answer.Text=active?(isTest?"Проверяю голосовой запрос и текстовый ответ…":(allQuestions?"Жду вопроса из Zoom…":"Жду технического вопроса…")):placeholder;
  answer.Foreground=Color("#B8C9DF");qs.ScrollToTop();ans.ScrollToTop();
 }
 void Refresh(){
  timer.Text=string.Format("{0:00}:{1:00}",(int)clock.Elapsed.TotalMinutes,clock.Elapsed.Seconds);
  int p=Interlocked.Exchange(ref peak,0);
  if(p>12)signal.Restart();
  meter.Width=Math.Max(meter.Width*.62,Math.Min(92,p<13?0:92*Math.Sqrt(p/15000.0)));
  if(!isTest&&signal.IsRunning){
   source.Text=signal.Elapsed.TotalSeconds>15?"Нет звука Zoom":ZoomLabel;
  }
 }
 void Status(string text,string color){state.Text=text;dot.Fill=Color(color);}
 // Framework wraps a rejected WebSocket upgrade in a WebException.
 static int HttpStatus(Exception error){
  for(var cause=error;cause!=null;cause=cause.InnerException){
   var web=cause as System.Net.WebException;
   var response=web==null?null:web.Response as System.Net.HttpWebResponse;
   if(response!=null)return (int)response.StatusCode;
  }
  return 0;
 }
 static string Explain(Exception ex){
  if(ex is Failure||ex is RetryableFailure)return ex.Message;
  int status=HttpStatus(ex);
  if(status==401)return "OpenAI отклонил ключ (401). Проверьте API-ключ выбранного проекта.";
  if(status==403)return "OpenAI отказал в доступе (403). Проверьте права проекта и доступ к модели.";
  if(status==429)return "Лимит запросов OpenAI (429). Проверьте квоту и повторите позже.";
  if(status!=0)return "Ошибка подключения к OpenAI (HTTP "+status+"). Проверьте доступ к Realtime.";
  if(ex is CryptographicException)return "Ключ зашифрован для другого профиля Windows или повреждён. Сохраните его заново.";
  if(ex is COMException)return "Windows не подключила звук ("+ex.HResult.ToString("X")+"). Перезапустите Zoom и повторите.";
  if(ex is System.Net.WebSockets.WebSocketException)return "Не удалось удержать связь с OpenAI. Проверьте сеть и доступ к Realtime, затем запустите снова.";
  if(ex is TimeoutException)return "Нет ответа от звуковой службы Windows. Запустите Zoom и повторите.";
  if(ex is IOException)return "Передача прервалась. Проверьте Zoom и подключение к сети.";
  return "Не удалось завершить сеанс. "+ex.GetType().Name+" ("+ex.HResult.ToString("X")+").";
 }
 // One meeting can contain multiple connections. Only the dispatcher mutates its state.
 enum Mode { Idle, Running, Pausing, Paused, Stopping }
 Mode mode;
 readonly Button pause;
 readonly Func<Session,string,bool,CancellationToken,Task> execute;
 readonly System.Collections.Generic.Queue<string[]> recent=new System.Collections.Generic.Queue<string[]>();
 string savedQ,savedA;
 Session active;
 IntPtr hwnd;
 bool globalKey;
 const int F2Id=0x5B21;
 [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint key);
 [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd,int id);
 void Shortcut(bool enable){
  if(enable && !globalKey && hwnd!=IntPtr.Zero)globalKey=RegisterHotKey(hwnd,F2Id,0x4000,0x71);
  if(!enable && globalKey){UnregisterHotKey(hwnd,F2Id);globalKey=false;}
 }
 IntPtr WindowMessage(IntPtr h,int msg,IntPtr id,IntPtr key,ref bool handled){
  if(msg==0x00FF&&physicalKeys&&globalRepeat&&listener!=null&&listener.Tracking)
   F3Release.Read(key,listener); // leave WM_INPUT cleanup to WPF / DefWindowProc
  if(msg==0x312 && id.ToInt32()==F2Id && globalKey){handled=true;TogglePause();}
  if(msg==0x312 && id.ToInt32()==F3Id && globalRepeat){handled=true;PressRepeat();}
  return IntPtr.Zero;
 }
 void Controls(){
  bool idle=mode==Mode.Idle, paused=mode==Mode.Paused;
  VoiceControls();
  model.IsEnabled=test.IsEnabled=idle;
  start.IsEnabled=mode!=Mode.Stopping;
  start.Content=idle?"Начать Zoom":"Стоп  ·  Esc";
  start.Background=Color(idle?"#6FE4C1":"#FFBFA9");
  pause.IsEnabled=paused||mode==Mode.Running;
  pause.Content=(paused?"Продолжить":"Пауза")+((globalKey||idle)?"  ·  F2":"");
  pause.Background=Color(paused?"#6FE4C1":"#473A2B");
  pause.Foreground=Color(paused?"#08261F":"#FFE1A4");
  pause.ToolTip=idle?"Пауза станет доступна после запуска":(globalKey?"F2 работает и при активном окне Zoom.":"F2 доступна только в окне помощника.");
 }
 void TogglePause(){
  if(mode==Mode.Paused){Begin(isTest,true);return;}
  if(mode!=Mode.Running)return;
  mode=Mode.Pausing;
  DetachVoice();
  active=null;
  Freeze();Restore();Controls();Status("Включаю паузу","#FAB879");
  current.Cancel();
 }
 void Freeze(){
  clock.Stop();tick.Stop();signal.Stop();meter.Width=0;peak=0;
 }
 void Restore(){
  if(savedA==null){Blank(true);return;}
  hasAnswer=true;question.Text=savedQ;answer.Text=savedA;answer.Foreground=Brushes.White;
 }
 void Paused(string reason){
  result.Text="Получено ответов — "+count+". Передача звука остановлена.";
  mode=Mode.Paused;Freeze();Restore();Controls();
  Status("Пауза","#FFD48D");source.Text="Захват выключен";
  if(!hasAnswer)answer.Text="Пауза. Звук не передаётся.";
  info.Foreground=Color("#FFD69C");
  info.Text=reason??(isTest?"Продолжить — заново воспроизвести синтетический вопрос. Звук Zoom не используется.":
    "Чтобы вернуться к встрече, нажмите «Продолжить». Последние технические ответы сохранены в памяти.");
 }
 void Stop(){
  if(mode==Mode.Idle||mode==Mode.Stopping)return;
  active=null;mode=Mode.Stopping;DetachVoice();Shortcut(false);Freeze();Restore();Controls();
  Status("Останавливаю","#FAB879");
  if(current!=null)current.Cancel();else Finish(null,false);
 }
 DispatcherOperation OnUI(Session part,Action action){
  if(w.Dispatcher.HasShutdownStarted)return null;
  return w.Dispatcher.BeginInvoke(new Action(()=>{
   if(!closed&&mode==Mode.Running&&active==part)action();
  }));
 }
 void Finish(string failure,bool passed){
  DetachVoice();voiceMode=VoiceMode.Off;
  Freeze();Shortcut(false);recent.Clear();Restore();mode=Mode.Idle;Controls();
  if(failure!=null){
   Status("Ошибка","#FF967B");info.Text=failure;info.Foreground=Color("#FFB9A6");
   if(!hasAnswer){answer.Text=failure;question.Text="Подключение остановлено";}
  }else{
   Status(passed?"Тест пройден":"Остановлено",passed?"#6FE4C1":"#8EA6C0");
   if(!hasAnswer)Blank(false);
   info.Text=note;info.Foreground=Color("#A8BBD1");
  }
  source.Text=passed?"Звук Zoom не передавался":"Ответов за сеанс — "+count;
  result.Text=passed?"Тест GPT завершён.":"Прослушивание остановлено. Ответов — "+count+".";
  savedQ=savedA=null;
 }
 static bool Transient(Exception e){
  int status=HttpStatus(e);
  if(status!=0)return status==408||status==429||(status>=500&&status<600);
  if(e is COMException && e.HResult==unchecked((int)0x88890004))return true; // AUDCLNT_E_DEVICE_INVALIDATED
  var ws=e as System.Net.WebSockets.WebSocketException;
  if(ws!=null)return ws.WebSocketErrorCode!=System.Net.WebSockets.WebSocketError.NotAWebSocket;
  return e is TimeoutException || e is RetryableFailure || e.GetType()==typeof(IOException);
 }
 static readonly string[] openings={"Прямой ответ:","Я бы сказал так:"};
 // Text callbacks contain cumulative drafts. Hold only a possible opening,
 // then render the body without modifying the model's conversation history.
 static string DisplayBody(string raw,bool final){
  if(string.IsNullOrEmpty(raw))return raw;
  foreach(var opening in openings){
   if(!final&&opening.StartsWith(raw,StringComparison.OrdinalIgnoreCase))return null;
   if(raw.Length<=opening.Length||!raw.StartsWith(opening,StringComparison.OrdinalIgnoreCase)
    ||!char.IsWhiteSpace(raw[opening.Length]))continue;
   // Remove one separator or the label's own line, never an identifier or code indentation.
   int i=opening.Length;
   while(i<raw.Length&&(raw[i]==' '||raw[i]=='\t'))i++;
   int start=opening.Length+1;
   if(i<raw.Length&&(raw[i]=='\r'||raw[i]=='\n')){
    start=i+1;
    if(raw[i]=='\r'&&start<raw.Length&&raw[start]=='\n')start++;
   }
   var body=raw.Substring(start);
   return string.IsNullOrWhiteSpace(body)?(final?raw:null):body;
  }
  return raw;
 }
 void Display(string q,string a,bool final){
  if(!final && string.IsNullOrEmpty(q) && string.IsNullOrEmpty(a)){Restore();return;}
  var shown=DisplayBody(a,final);
  if(!final&&string.IsNullOrEmpty(shown))return;
  if(!hasAnswer||question.Text!=q){ans.ScrollToTop();qs.ScrollToTop();}
  hasAnswer=true;question.Text=q;answer.Text=shown;answer.Foreground=Brushes.White;
  if(!final)return;
  savedQ=q;savedA=shown;count++;
  recent.Enqueue(new[]{q,a});
  while(recent.Count>3)recent.Dequeue();
 }
 async void Begin(bool demo,bool resume=false){
  if(current!=null||mode!=(resume?Mode.Paused:Mode.Idle))return;
  var run=new CancellationTokenSource();current=run;mode=Mode.Running;
  isTest=demo;
  if(!resume){count=0;recent.Clear();savedQ=savedA=null;clock.Reset();Blank(true);}
  else Restore();
  peak=0;meter.Width=0;Shortcut(true);Controls();
  var chosen=isMini?mini:primary;
  source.Text=demo?"Синтез речи  ·  без Zoom":ZoomLabel;
  info.Text=demo?"Тест использует синтетическую речь и API-кредиты. Звук из Zoom не захватывается.":note;
  info.Foreground=Color("#A8BBD1");
  Status("Подготовка","#FAB879");clock.Start();signal.Restart();tick.Start();
  string failure=null,retryFailure=null;
  int retries=0;
  try{
   while(!run.IsCancellationRequested){
    var session=new Session();active=session;
    if(!demo)AttachVoice(session);
    result.Text="Подключение к GPT…";
    session.AllQuestions=()=>allQuestions;
    session.Expanded=()=>expanded;
    session.Outcome=detail=>OnUI(session,()=>result.Text=detail);
    if(!demo&&recent.Count>0)session.Prior=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(recent.ToArray());
    session.State=s=>OnUI(session,()=>{
     if(s=="Слышу речь")result.Text="GPT обнаружил речь. Сделайте паузу после вопроса.";
     else if(s=="Обрабатываю")result.Text="Конец реплики обнаружен. Жду ответ GPT…";
     else if(s=="Слушаю Zoom"){
      if(!demo&&!voiceReady){voiceReady=true;ActivateVoice();}
      if(result.Text=="Подключение к GPT…")result.Text="Подключено. Индикатор справа показывает уровень звука Zoom.";
     }
     Status(s,s.Contains("Подключ")||s.Contains("Готовлю")?"#FAB879":"#6FE4C1");
    });
    session.Level=level=>OnUI(session,()=>peak=Math.Max(peak,level));
    DispatcherOperation lastFinal=null;
    session.Text=(q,a,final)=>{
     var update=OnUI(session,()=>Display(q,a,final));
     if(final)lastFinal=update;
    };
    var uptime=Stopwatch.StartNew();
    Exception error=null;
    try{await execute(session,chosen,demo,run.Token);}
    catch(Exception e){error=e;}
    // A short run may already be complete while its final UI update is still queued.
    if(lastFinal!=null&&!run.IsCancellationRequested)await lastFinal.Task;
    if(run.IsCancellationRequested||error==null)break;
    if(demo||!Transient(error)){failure=Explain(error);break;}
    active=null;
    DetachVoice();VoiceControls();
    if(uptime.Elapsed.TotalMinutes>=1)retries=0;
    if(retries>=4){retryFailure=Explain(error);break;}
    if(!run.IsCancellationRequested){
     Restore();signal.Stop();peak=0;meter.Width=0;
     source.Text="Захват выключен";
     result.Text="Связь прервалась. После подключения повторите последний вопрос, если ответа нет.";
     int seconds=1<<retries++;
     Status("Повтор через "+seconds+" с  ·  "+retries+"/4","#FFD48D");
     await Task.Delay(seconds*1000,run.Token);
     if(run.IsCancellationRequested)break;
     signal.Restart();source.Text=ZoomLabel;
    }
   }
  }catch(Exception e){if(!run.IsCancellationRequested)failure=Explain(e);}
  finally{
   active=null;
   DetachVoice();
   bool passed=demo&&!run.IsCancellationRequested&&hasAnswer&&failure==null;
   current=null;run.Dispose();
   if(!closed){
    if(mode==Mode.Pausing)Paused(null);
    else if(retryFailure!=null&&mode==Mode.Running)Paused(retryFailure+" Для повтора нажмите «Продолжить».");
    else Finish(failure,passed);
   }
  }
 }

}
internal static class EntryPoint {
 [STAThread] public static int Main(string[] args){
  try{
   var app=new Application();var view=new MainView();if(args.Contains("--all"))view.UseAll();
   if(args.Length>0&&args[0]=="--preview"){
    var root=(FrameworkElement)view.Window.Content;
    // Keep inherited fonts and the window's implicit control styles during off-screen rendering.
    root.Width=760; root.Height=540; ((Border)root).Background=view.Window.Background;
    root.Measure(new Size(root.Width,root.Height));root.Arrange(new Rect(0,0,root.Width,root.Height));root.UpdateLayout();
    var bmp=new RenderTargetBitmap((int)root.Width,(int)root.Height,96,96,PixelFormats.Pbgra32);
    bmp.Render(root);var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
    using(var f=File.Create("preview.png"))enc.Save(f);return 0;
   }
   return app.Run(view.Window);
  }catch(Exception e){
   if(args.Length>0){Console.Error.WriteLine(e);return 1;}
   MessageBox.Show("Не удалось запустить приложение. "+e.GetType().Name+" "+e.HResult.ToString("X"),"Interview Assistant");
   return 1;
  }
 }
}
}






