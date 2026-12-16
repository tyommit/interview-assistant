using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using Interview;
internal class ViewChecks {
 static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("OK "+name);}
 static void Click(Button b){if(!b.IsEnabled)throw new Exception("inactive "+b.Name);b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
 static void Until(Func<bool> ready){
  var loop=new DispatcherFrame();
  var wait=System.Diagnostics.Stopwatch.StartNew();
  var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(10)};
  timer.Tick+=(s,e)=>{if(ready()||wait.ElapsedMilliseconds>4500)loop.Continue=false;};
  timer.Start(); Dispatcher.PushFrame(loop);timer.Stop(); if(!ready())throw new Exception("timeout while waiting for control");
 }
 [STAThread] static int Main(){
  try{
   var app=new Application();SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
   var view=new MainView((session,model,demo,token)=>Task.FromResult(0));
   var pause=view.Window.FindName("Pause") as Button;
   Check(pause!=null && pause.Visibility==Visibility.Visible && !pause.IsEnabled,"separate pause control visible while idle, inactive until start");
#if ENGLISH
   EnglishStartup(view.Window);
#else
   LanguageSwitch();
   RepeatModes();
   AnswerPresentation();
   Exercise();
   ImmediateCompletion();
#endif
   return 0;
  }catch(Exception e){Console.WriteLine("FAIL "+e);return 1;}
 }
 static void EnglishStartup(Window w){
  Func<string,Button> button=name=>(Button)w.FindName(name);
  Func<string,string> label=name=>((TextBlock)w.FindName(name)).Text;
  Check(button("Start").Content.ToString()=="Start Zoom"&&button("Language").Content.ToString()=="Русский","English build starts with English controls");
  Check(label("Status")=="Stopped"&&label("MicState")=="Microphone off"&&label("QuestionTitle")=="QUESTION","English build idle with microphone off");
  Check(label("Answer").Contains("Test GPT")&&label("Info").Contains("No API key"),"English build startup instructions");
  Click(button("Language"));
  Check(button("Start").Content.ToString()=="Начать Zoom"&&label("MicState")=="Микрофон выключен","English build switches to Russian");
  Click(button("Language"));
  Check(button("Start").Content.ToString()=="Start Zoom"&&label("Status")=="Stopped","English build switches back without starting");
  w.Close();
 }
 static void LanguageSwitch(){
  Session live=null;
  int runs=0;
  bool keySaved=false;
  var view=new MainView((session,model,demo,token)=>{
   runs++;live=session;
   session.State(demo?"Проверка":"Слушаю Zoom");
   return Task.Delay(-1,token);
  },()=>keySaved);
  var w=view.Window;
  Func<string,Button> button=name=>(Button)w.FindName(name);
  Func<string,string> label=name=>((TextBlock)w.FindName(name)).Text;
  var language=button("Language");
  Check(language!=null&&language.IsEnabled&&language.Content.ToString()=="English","Russian build offers English before start");
  Click(button("Filter"));Click(button("Detail"));Click(button("MicKey"));Click(button("Pin"));
  Click(language);
  Check(runs==0&&language.Content.ToString()=="Русский"&&button("Start").Content.ToString()=="Start Zoom","language changes without audio or a model request");
  Check(!w.Topmost&&button("Pin").Content.ToString()=="Always on top"&&label("MicState").Contains("F3"),"language switch preserves pin and voice settings");
  Check(button("Filter").Content.ToString().Contains("All questions")&&button("Detail").Content.ToString().Contains("Extended answer"),"language switch preserves filter and answer length");
  Check(label("Info").Contains("API key")&&button("MicAuto").ToolTip.ToString().Contains("muted"),"English key setup and independent microphone warning");
  Check(label("QuestionTitle")=="QUESTION"&&label("Answer").Contains("Test GPT")&&label("Status")=="Stopped","English idle labels");
  keySaved=true;
  Click(language);Click(language);
  Check(label("Info").Contains("consent")&&!label("Info").Contains("No API key")&&runs==0,"changing language refreshes the setup notice after the key is saved");
  Click(button("Start"));Until(()=>label("Status")=="Listening to Zoom");
  Check(live.English&&!language.IsEnabled&&live.AllQuestions()&&live.Expanded()&&label("MicState").Contains("F3"),"session locks language and preserves options");
  live.Outcome("Вопрос оборвался. Жду продолжение…");Until(()=>label("Result").Contains("continue"));
  live.State("Слышу речь");Until(()=>label("Status")=="Speech detected");
  Check(label("Result").Contains("speech"),"English status and outcome while listening");
  live.Text("Savepoint","Direct answer: Roll back to the savepoint.",true);
  Until(()=>label("Answer")=="Roll back to the savepoint.");
  Click(button("Pause"));Until(()=>label("Status")=="Paused");
  Check(!language.IsEnabled&&button("Pause").Content.ToString().Contains("Resume")&&label("MicState")=="Microphone off","pause keeps language and disarms microphone");
  Click(button("Pause"));Until(()=>label("Status")=="Listening to Zoom");
  Check(live.English&&live.Prior.Contains("Direct answer: Roll back")&&runs==2,"English resume preserves original history");
  Click(button("Start"));Until(()=>label("Status")=="Stopped");
  Check(language.IsEnabled&&label("MicState")=="Microphone off","language available again after stop");
  Click(language);
  Check(label("Answer")=="Roll back to the savepoint."&&label("Status")=="Остановлено"&&runs==2,"switch back without translating or losing a displayed answer");
  Click(language);Click(button("Test"));Until(()=>label("Status")=="Testing");
  Check(label("Question").Contains("difference")&&label("QuestionTitle")=="TEST QUESTION"&&!language.IsEnabled,"demo uses the selected language");
  Click(button("Start"));Until(()=>label("Status")=="Stopped");
  w.Close();
  var failure=new MainView((session,model,demo,token)=>{throw new Failure("Доступ к OpenAI отклонён. Проверьте ключ и права на выбранную модель.");});
  w=failure.Window;
  Click(button("Language"));Click(button("Start"));Until(()=>label("Status")=="Error");
  Check(label("Info").Contains("access")&&label("Answer")==label("Info"),"English model access failure");
  w.Close();
 }
 static void RepeatModes(){
  Session last=null;
  var view=new MainView((session,model,test,token)=>{
   last=session;session.State(test?"Проверка":"Слушаю Zoom");return Task.Delay(-1,token);
  });
  var w=view.Window;
  var off=w.FindName("MicOff") as Button;
  var manual=w.FindName("MicKey") as Button;
  var auto=w.FindName("MicAuto") as Button;
  var hint=w.FindName("MicState") as TextBlock;
  var start=(Button)w.FindName("Start");var pause=(Button)w.FindName("Pause");
  var status=(TextBlock)w.FindName("Status");
  Check(off!=null&&manual!=null&&auto!=null&&hint!=null,"three explicit voice repeat modes");
  Check(hint.Text.Contains("выключен")&&manual.Content.ToString().Contains("F3"),"microphone off at startup");
  var source=(TextBlock)w.FindName("Source");var result=(TextBlock)w.FindName("Result");
  Click(auto);Check(!source.Text.Contains("без микрофона")&&result.Text.Contains("Авто")&&result.Text.Contains("OpenAI")&&hint.Text.Contains("старта"),"idle auto explains future microphone access");
  Click(off);Check(source.Text.Contains("без микрофона")&&hint.Text.Contains("выключен"),"idle off restores source and privacy hint");
  Click(manual);Check(hint.Text.Contains("F3"),"manual mode explains hold to speak");
  Check(result.Text.Contains("F3")&&result.Text.Contains("OpenAI")&&hint.Text.Contains("старта"),"idle manual explains hold after start");
  Click(start);Until(()=>status.Text=="Слушаю Zoom");
  Check(hint.Text.Contains("F3")&&last!=null,"manual available when Zoom is ready");
  Click(auto);Check(hint.Text.Contains("повтор")&&auto.IsEnabled,"auto mode waits for repeat");
  Click(pause);Until(()=>status.Text=="Пауза");
  Check(!manual.IsEnabled&&!auto.IsEnabled&&hint.Text.Contains("выключен"),"pause disables voice capture");
  Click(pause);Until(()=>status.Text=="Слушаю Zoom");
  Check(hint.Text.Contains("повтор"),"resume keeps selected mode");
  Click(off);Check(hint.Text.Contains("выключен"),"can disable microphone during call");
  Click(auto);Click(start);Until(()=>status.Text=="Остановлено");
  Check(hint.Text.Contains("выключен"),"stop disarms auto mode");
  Click(manual);Click((Button)w.FindName("Test"));Until(()=>status.Text=="Проверка");
  Check(!manual.IsEnabled&&!auto.IsEnabled&&hint.Text.Contains("выключен"),"demo never captures microphone");
  Click(start);Until(()=>status.Text=="Остановлено");w.Close();
 }
 static void AnswerPresentation(){
  Session live=null;
  var view=new MainView((session,model,test,token)=>{
   live=session;session.State("ready");return Task.Delay(-1,token);
  });
  var w=view.Window;var start=(Button)w.FindName("Start");var pause=(Button)w.FindName("Pause");
  var status=(TextBlock)w.FindName("Status");var body=(TextBlock)w.FindName("Answer");var title=(TextBlock)w.FindName("Question");
  Click(start);Until(()=>status.Text=="ready");
  int step=0;
  Action<string,string,bool> send=(q,a,final)=>{
   var mark="frame "+(++step);
   live.Text(q,a,final);live.State(mark);Until(()=>status.Text==mark);
  };
  send("Old","example",true);
  foreach(var prefix in new[]{"Пр","Прямой ответ","Прямой ответ:  "}){
   send("New",prefix,false);
   Check(title.Text=="Old"&&body.Text=="example","no flashing incomplete opening label "+step);
  }
  send("New","Прямой ответ: waitpid()",false);
  Check(title.Text=="New"&&body.Text=="waitpid()","first real token visible with original case");
  send("New","Прямой ответ: waitpid()\n  x = y",true);
  Check(body.Text=="waitpid()\n  x = y","leading label only, preserve indentation");
  foreach(var example in new[]{"мА — миллиамперы","имя_поля = 1","файл.txt","нужно проверить IP."}){
   send("Next","Я бы сказал так: "+example,false);
   Check(body.Text==example,"spoken introduction hidden without changing case "+step);
  }
  send("","",false);
  Check(title.Text=="New"&&body.Text=="waitpid()\n  x = y","restore cleaned answer after cancellation");
  Click(pause);Until(()=>status.Text=="Пауза");
  Click(pause);Until(()=>status.Text=="ready");
  Check(body.Text=="waitpid()\n  x = y"&&live.Prior.Contains("Прямой ответ: waitpid()"),"clean view on resume, original context intact");
  foreach(var example in new[]{"мА — миллиамперы","имя_поля = 1","файл.txt","нужно проверить IP."}){
   send("Next","Прямой ответ: "+example,true);
   Check(body.Text==example,"original final case "+step);
  }
  const string code="    x = 1\n    y = 2";
  foreach(var gap in new[]{"\n"," \r\n"," "}){
   send("Code","Прямой ответ:"+gap+code,true);
   Check(body.Text==code,"first and second lines retain indentation "+step);
  }
  foreach(var raw in new[]{"Я бы использовал JOIN.","Прямой ответ зависит от версии.","Текст. Прямой ответ: пример","Прямой ответ:","Прямой ответ:443","Ответ: строка","Прямой путь"}){
   send("Other",raw,true);Check(body.Text==raw,"preserve unrelated or incomplete text "+step);
  }
  Click(start);Until(()=>status.Text=="Остановлено");w.Close();
 }
 static void ImmediateCompletion(){
  // The reader can queue the last text before the caller starts awaiting the run.
  foreach(bool disconnect in new[]{false,true}){
   var view=new MainView((session,model,test,token)=>{
    session.Text("Last","final before exit",true);
    var completed=new TaskCompletionSource<bool>();
    if(disconnect)completed.SetException(new IOException("disconnect"));
    else completed.SetResult(true);
    return completed.Task;
   });
   var w=view.Window;
   var start=(Button)w.FindName("Start");
   var status=(TextBlock)w.FindName("Status");
   Click((Button)w.FindName(disconnect?"Start":"Test"));
   Until(()=>disconnect?status.Text.Contains("Повтор"):status.Text!="Подготовка");
   Check(((TextBlock)w.FindName("Answer")).Text=="final before exit"&&
     (disconnect||status.Text=="Тест пройден"),disconnect?"final survives immediate disconnect":"final visible before test completion");
   if(disconnect){Click(start);Until(()=>status.Text=="Остановлено");}
   w.Close();
  }
 }
 static void Exercise(){
  var ready=new ManualResetEventSlim();var cancelled=new ManualResetEventSlim();
  var release=new TaskCompletionSource<bool>();var attempt=0;int active=0;
  Session last=null;bool overlap=false;
  Func<Session,string,bool,CancellationToken,Task> runner=async (session,model,test,token)=>{
   if(Interlocked.Increment(ref active)!=1)overlap=true;
   try{
    Interlocked.Increment(ref attempt);last=session;
    using(token.Register(()=>cancelled.Set())){
     session.State("Слушаю Zoom");ready.Set();
     await release.Task;
    }
   }finally{Interlocked.Decrement(ref active);}
  };
  var view=new MainView(runner);
  var w=view.Window;
  var start=(Button)w.FindName("Start");var pause=(Button)w.FindName("Pause");
  var state=(TextBlock)w.FindName("Status");var answer=(TextBlock)w.FindName("Answer");
  Click(start);Until(()=>ready.IsSet&&state.Text=="Слушаю Zoom");
  Check(pause.IsEnabled && start.IsEnabled,"stop and pause available at once");
  var old=last;
  var filter=w.FindName("Filter") as Button;
  Check(filter!=null && filter.IsEnabled,"filter switch available during live speech");
  var result=w.FindName("Result") as TextBlock;
  Check(result!=null && result.Visibility==Visibility.Visible,"response outcome visible");
  Click(filter);
  Check(filter.Content.ToString().Contains("Все вопросы"),"can ask broader questions without restart");
  old.Text("Q1","answer 1",true);Until(()=>answer.Text=="answer 1");
  var detail=w.FindName("Detail") as Button;
  Check(detail!=null&&detail.IsEnabled&&detail.Content.ToString()=="Обычный ответ  ⇄"&&!old.Expanded(),"normal answer is the default");
  Click(detail);
  Check(detail.Content.ToString()=="Расширенный ответ  ⇄"&&old.Expanded()&&old.AllQuestions()&&answer.Text=="answer 1",
   "detail changes without resetting the filter or answer");
  old.Text("Q2","unfinished",false);Until(()=>answer.Text=="unfinished");
  old.Text("late","queued",true);Click(pause);
  Check(cancelled.Wait(500)&&!pause.IsEnabled&&start.IsEnabled,"pause cancels transport and blocks premature resume");
  Check(answer.Text=="answer 1","pause immediately hides draft before shutdown finishes");
  release.SetResult(true);Until(()=>pause.IsEnabled);
  Check(state.Text.Contains("Пауза")&&answer.Text=="answer 1","no late callbacks or unfinished text on pause");
  ready.Reset();cancelled.Reset();release=new TaskCompletionSource<bool>();
  Click(pause);Until(()=>ready.IsSet&&state.Text=="Слушаю Zoom");
  Check(last!=old&&last.Prior.Contains("answer 1")&&!last.Prior.Contains("unfinished")&&!last.Prior.Contains("queued"),"fresh session, prior complete answer only");
  old.Text("stale","obsolete",true);old.State("stale");
  last.Text("Q2","answer 2",true);Until(()=>answer.Text=="answer 2");
  Check(state.Text=="Слушаю Zoom","stale status not applied");
  old.Text("delayed","old after new",true);last.State("next");Until(()=>state.Text=="next");
  Check(answer.Text=="answer 2","old final delivered after new final cannot overwrite it");
  release.SetException(new IOException("test transient"));
  Until(()=>state.Text.Contains("Повтор")||state.Text.Contains("Переподключ"));
  ready.Reset();release=new TaskCompletionSource<bool>();
  Until(()=>ready.IsSet&&state.Text=="Слушаю Zoom");
  Check(attempt==3&&last.Prior.Contains("answer 2")&&!overlap,"connection recovers with context, no concurrent capture");
  Check(last.Expanded()&&last.AllQuestions(),"detail survives pause and reconnect");
  Click(detail);
  Check(!last.Expanded()&&last.AllQuestions()&&answer.Text=="answer 2","back to regular answer while listening");
  Click(pause);Click(start);release.SetResult(true);
  Until(()=>start.IsEnabled&&!pause.IsEnabled);
  Check(state.Text=="Остановлено","stop during pause teardown");
  ready.Reset();release=new TaskCompletionSource<bool>();
  Click(start);Until(()=>ready.IsSet&&state.Text=="Слушаю Zoom");
  Check(string.IsNullOrEmpty(last.Prior),"new meeting clears context");
  release.SetException(new IOException("test retry"));
  Until(()=>state.Text.Contains("Повтор")||state.Text.Contains("Переподключ"));
  Click(pause);Until(()=>state.Text.Contains("Пауза")&&pause.IsEnabled);
  Click(start);Until(()=>state.Text=="Остановлено"&&!pause.IsEnabled);
  Check(attempt==4 && active==0,"pause cancels retry, stop from paused");
  ready.Reset();release=new TaskCompletionSource<bool>();
  Click(start);Until(()=>ready.IsSet&&state.Text=="Слушаю Zoom");
  last.Text("first","complete",true);
  last.Text("second","partial",false);
  last.Text("","",false);
  last.State("done");
  Until(()=>state.Text=="done");
  Check(answer.Text=="complete","incomplete reply restores last full text");
  last.Text("third","draft",false);Until(()=>answer.Text=="draft");
  Click(start);
  Check(answer.Text=="complete","stop immediately hides draft before shutdown finishes");
  release.SetResult(true);
  Until(()=>state.Text=="Остановлено");
  Check(answer.Text=="complete","stop rolls back unfinished response");
  ready.Reset();release=new TaskCompletionSource<bool>();
  Click(start);Until(()=>ready.IsSet&&state.Text=="Слушаю Zoom");
  release.SetException(new System.Runtime.InteropServices.COMException("device changed",unchecked((int)0x88890004)));
  Until(()=>state.Text.Contains("Повтор")||state.Text=="Ошибка");
  Check(state.Text.Contains("Повтор"),"retry when audio device changes");
  Click(start);Until(()=>state.Text=="Остановлено");
 }
}




